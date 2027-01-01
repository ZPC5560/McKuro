using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

[assembly: InternalsVisibleTo("McKuro.Companion.Tests")]

namespace McKuro.Companion;

public sealed class PhoneLoginRequest
{
    [JsonInclude, JsonRequired] internal string? Nonce { get; init; }
    public required string Token { get; init; }
    public required string Did { get; init; }
    public required string Uid { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, MaxDepth = 2,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(PhoneLoginRequest))]
internal sealed partial class PhoneLoginJsonContext : JsonSerializerContext;

public sealed class PhoneLoginServer : IAsyncDisposable
{
    private const int BodyLimit = 8192;
    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    private readonly CancellationTokenSource _stop;
    private long _expires;
    private int _claimed;

    private PhoneLoginServer(CancellationToken ct) => _stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

    public string QrPayload { get; private set; } = null!;
    public Task<bool> Completion { get; private set; } = null!;

    public static Task<PhoneLoginServer> StartAsync(int gameId, Func<PhoneLoginRequest, CancellationToken, Task<bool>> verify,
        CancellationToken ct) => StartAsync(gameId, verify, ct, LocalAddress(), TimeSpan.FromSeconds(120));

    internal static async Task<PhoneLoginServer> StartAsync(int gameId, Func<PhoneLoginRequest, CancellationToken, Task<bool>> verify,
        CancellationToken ct, IPAddress address, TimeSpan lifetime)
    {
        ct.ThrowIfCancellationRequested();
        if (gameId is not (2 or 3)) throw new ArgumentOutOfRangeException(nameof(gameId));
        ArgumentNullException.ThrowIfNull(verify);
        if (!IsPrivate(address) && !address.Equals(IPAddress.Loopback)) throw new ArgumentException("仅支持局域网 IPv4", nameof(address));
        var certificate = CreateCertificate(address);
        var server = new PhoneLoginServer(ct);
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateEmptyBuilder(new() { ApplicationName = typeof(PhoneLoginServer).Assembly.FullName });
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxRequestBodySize = BodyLimit;
                options.Limits.MaxRequestHeadersTotalSize = 8192;
                options.Limits.MaxConcurrentConnections = 8;
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
                options.Listen(address, 0, endpoint =>
                {
                    endpoint.Protocols = HttpProtocols.Http1;
                    if (OperatingSystem.IsWindows()) PhoneLoginTls.Configure(endpoint, certificate, server._stop.Token);
                    else endpoint.UseHttps(certificate);
                });
            });
            app = builder.Build();
            app.Run(context => server.ReceiveAsync(context, address, verify));
            await app.StartAsync(ct).ConfigureAwait(false);
            server._expires = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds();
            server._stop.CancelAfter(lifetime);
            server.QrPayload = new JsonObject
            {
                ["v"] = 1, ["type"] = "mckuro-login", ["host"] = address.ToString(),
                ["port"] = new Uri(app.Urls.Single()).Port,
                ["cert"] = Convert.ToHexStringLower(certificate.GetCertHash(HashAlgorithmName.SHA256)),
                ["nonce"] = server._nonce, ["gameId"] = gameId, ["name"] = Environment.MachineName,
                ["expires"] = server._expires,
            }.ToJsonString();
            server.Completion = server.FinishAsync(app, certificate);
            return server;
        }
        catch
        {
            server._stop.Dispose();
            certificate.Dispose();
            if (app is not null) await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task ReceiveAsync(HttpContext context, IPAddress address, Func<PhoneLoginRequest, CancellationToken, Task<bool>> verify)
    {
        var request = context.Request;
        var response = context.Response;
        var peer = context.Connection.RemoteIpAddress;
        response.Headers.CacheControl = "no-store";
        response.Headers.Connection = "close";
        if (!request.IsHttps || request.Headers.ContainsKey("Origin") || request.Host.Value != $"{address}:{context.Connection.LocalPort}"
            || !(address.Equals(IPAddress.Loopback) ? address.Equals(peer) : IsPrivate(peer)))
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (!HttpMethods.IsPost(request.Method) || context.Features.Get<IHttpRequestFeature>()?.RawTarget != "/login")
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (request.ContentLength is not (> 0 and <= BodyLimit) || request.Headers.ContainsKey("Content-Encoding")
            || !MediaTypeHeaderValue.TryParse(request.ContentType, out var type) || !string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
            || (type.CharSet is not null && !string.Equals(type.CharSet, "utf-8", StringComparison.OrdinalIgnoreCase)))
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, context.RequestAborted);
        var ct = linked.Token;
        PhoneLoginRequest? login;
        try
        {
            login = await JsonSerializer.DeserializeAsync(request.Body, PhoneLoginJsonContext.Default.PhoneLoginRequest, ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        if (login is null || !ValidHeader(login.Token, 4096) || !ValidHeader(login.Did, 128) || login.Uid is not { Length: > 0 and <= 19 }
            || !login.Uid.All(char.IsAsciiDigit) || !long.TryParse(login.Uid, NumberStyles.None, CultureInfo.InvariantCulture, out var uid) || uid <= 0)
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        if (ct.IsCancellationRequested || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= _expires || login.Nonce is not { Length: 64 }
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(login.Nonce), Encoding.UTF8.GetBytes(_nonce))
            || Interlocked.Exchange(ref _claimed, 1) != 0)
        {
            response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            var accepted = await verify(login, ct).WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            response.StatusCode = accepted ? StatusCodes.Status204NoContent : StatusCodes.Status403Forbidden;
            await response.CompleteAsync().ConfigureAwait(false);
            _result.TrySetResult(accepted);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _result.TrySetCanceled(ct);
            context.Abort();
        }
        catch (Exception ex)
        {
            _result.TrySetException(ex);
            if (!response.HasStarted) response.StatusCode = StatusCodes.Status500InternalServerError;
        }
    }

    private async Task<bool> FinishAsync(WebApplication app, X509Certificate2 certificate)
    {
        using (certificate)
        await using (app.ConfigureAwait(false))
        {
            try { return await _result.Task.WaitAsync(_stop.Token).ConfigureAwait(false); }
            finally
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await app.StopAsync(timeout.Token).ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!Completion.IsCompleted) await _stop.CancelAsync().ConfigureAwait(false);
        await ((Task)Completion).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    private static bool ValidHeader(string? value, int max) =>
        value is { Length: > 0 } && value.Length <= max && value.All(c => c is >= '!' and <= '~');

    private static IPAddress LocalAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
        .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Any(g => IsPrivate(g.Address)))
        .SelectMany(p => p.UnicastAddresses).Select(a => a.Address).FirstOrDefault(IsPrivate)
        ?? throw new InvalidOperationException("未找到可用的局域网 IPv4 地址");

    private static bool IsPrivate(IPAddress? address) =>
        address?.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    private static X509Certificate2 CreateCertificate(IPAddress address)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=McKuro Login", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(address);
        request.CertificateExtensions.Add(san.Build());
        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(3));
    }
}
