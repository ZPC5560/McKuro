using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McKuro.Companion;

namespace McKuro.Companion.Tests;

public sealed class PhoneLoginServerTests
{
    [Fact]
    public async Task QrPinsCertificateAndDeliversOnlyLoginFields()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        PhoneLoginRequest? received = null;
        await using var server = await StartAsync((login, _) =>
        {
            received = login;
            return Task.FromResult(true);
        });
        var qr = JsonElement.Parse(server.QrPayload);
        Assert.Equal(9, qr.GetPropertyCount());
        Assert.Equal(1, qr.GetProperty("v").GetInt32());
        Assert.Equal("mckuro-login", qr.GetProperty("type").GetString());
        Assert.Equal("127.0.0.1", qr.GetProperty("host").GetString());
        Assert.Equal(3, qr.GetProperty("gameId").GetInt32());
        Assert.Equal(Environment.MachineName, qr.GetProperty("name").GetString());
        Assert.InRange(qr.GetProperty("expires").GetInt64(), before + 120, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 120);
        Assert.Matches("^[0-9a-f]{64}$", qr.GetProperty("cert").GetString());
        Assert.Matches("^[0-9a-f]{64}$", qr.GetProperty("nonce").GetString());
        using var client = CreateClient(qr);
        using var response = await client.PostAsync("/login", Body(qr));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(await server.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.NotNull(received);
        Assert.Equal("sample-token", received.Token);
        Assert.Equal("sample-device", received.Did);
        Assert.Equal("123", received.Uid);
        Assert.DoesNotContain(received.Token, received.ToString(), StringComparison.Ordinal);
        AssertPortReleased(qr);
    }

    [Fact]
    public async Task DeniedRequestsDoNotSpendNonceOrExposeCompanion()
    {
        var calls = 0;
        await using var server = await StartAsync((_, _) => Task.FromResult(Interlocked.Increment(ref calls) == 1));
        var qr = JsonElement.Parse(server.QrPayload);
        using var client = CreateClient(qr);
        using (var get = await client.GetAsync("/api/v1/snapshot")) Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        using (var get = await client.GetAsync("/login")) Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        using (var mcp = await client.PostAsync("/mcp", Body(qr))) Assert.Equal(HttpStatusCode.NotFound, mcp.StatusCode);
        using (var query = await client.PostAsync("/login?debug", Body(qr))) Assert.Equal(HttpStatusCode.NotFound, query.StatusCode);
        client.DefaultRequestHeaders.Add("Origin", "https://foreign.example");
        using (var origin = await client.PostAsync("/login", Body(qr))) Assert.Equal(HttpStatusCode.Forbidden, origin.StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Host = "foreign.example";
        using (var host = await client.PostAsync("/login", Body(qr))) Assert.Equal(HttpStatusCode.Forbidden, host.StatusCode);
        client.DefaultRequestHeaders.Host = null;
        using var wrong = await client.PostAsync("/login", Body(qr, new string('0', 64)));
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(0, calls);
        Assert.False(server.Completion.IsCompleted);
        using var accepted = await client.PostAsync("/login", Body(qr));
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.True(await server.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task MalformedOrOversizeBodiesAreRejectedBeforeVerification()
    {
        await using var server = await StartAsync((_, _) => throw new InvalidOperationException());
        var qr = JsonElement.Parse(server.QrPayload);
        using var client = CreateClient(qr);
        var body = await Body(qr).ReadAsStringAsync();
        string[] invalid =
        [
            "{", "null", "{}", body.Replace("sample-token", "", StringComparison.Ordinal),
            body.Replace("sample-device", @"bad\r\nheader", StringComparison.Ordinal),
            body.Replace("sample-token", new string('a', 4097), StringComparison.Ordinal),
            body.Replace("sample-device", new string('a', 129), StringComparison.Ordinal),
            body.Replace("\"123\"", "\"0\"", StringComparison.Ordinal),
            body.Replace("\"123\"", "\"123\\u0000\"", StringComparison.Ordinal),
            body.Replace("\"123\"", "123", StringComparison.Ordinal),
            body.Insert(1, "\"uid\":\"456\","), body.Insert(1, "\"other\":null,"),
        ];
        foreach (var payload in invalid)
        {
            using var rejected = await client.PostAsync("/login", new StringContent(payload, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        using var text = await client.PostAsync("/login", new StringContent(body));
        Assert.Equal(HttpStatusCode.BadRequest, text.StatusCode);
        using var large = await client.PostAsync("/login", new StringContent(new string('x', 8193), Encoding.UTF8, "application/json"));
        Assert.False(large.IsSuccessStatusCode);
        Assert.False(server.Completion.IsCompleted);
    }

    [Fact]
    public async Task ConcurrentReplayCannotStartAnotherVerificationEvenOnRejection()
    {
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await StartAsync((_, ct) =>
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            return finish.Task.WaitAsync(ct);
        });
        var qr = JsonElement.Parse(server.QrPayload);
        using var client = CreateClient(qr);
        var first = client.PostAsync("/login", Body(qr));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var replay = await client.PostAsync("/login", Body(qr));
        Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
        finish.SetResult(false);
        using var rejected = await first;
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Empty(await rejected.Content.ReadAsStringAsync());
        Assert.False(await server.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, calls);
        AssertPortReleased(qr);
    }

    [Fact]
    public async Task DisconnectCancelsInFlightVerification()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await StartAsync(async (_, ct) =>
        {
            started.SetResult(ct);
            await Task.Delay(Timeout.Infinite, ct);
            return true;
        });
        var qr = JsonElement.Parse(server.QrPayload);
        using var client = CreateClient(qr);
        using var disconnected = new CancellationTokenSource();
        var request = client.PostAsync("/login", Body(qr), disconnected.Token);
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        disconnected.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(token.IsCancellationRequested);
        AssertPortReleased(qr);
    }

    [Fact]
    public async Task CancellationAndExpiryStopListenerAndRefreshSecrets()
    {
        using var stop = new CancellationTokenSource();
        await using var first = await StartAsync((_, _) => throw new InvalidOperationException(), stop.Token);
        var initial = JsonElement.Parse(first.QrPayload);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        AssertPortReleased(initial);
        await using var second = await PhoneLoginServer.StartAsync(2, (_, _) => throw new InvalidOperationException(),
            CancellationToken.None, IPAddress.Loopback, TimeSpan.FromMilliseconds(200));
        var fresh = JsonElement.Parse(second.QrPayload);
        Assert.Equal(2, fresh.GetProperty("gameId").GetInt32());
        Assert.NotEqual(initial.GetProperty("nonce").GetString(), fresh.GetProperty("nonce").GetString());
        Assert.NotEqual(initial.GetProperty("cert").GetString(), fresh.GetProperty("cert").GetString());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        AssertPortReleased(fresh);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("203.0.113.5")]
    [InlineData("172.32.0.1")]
    [InlineData("169.254.1.1")]
    public async Task DoesNotBindNonPrivateAddresses(string address) =>
        await Assert.ThrowsAsync<ArgumentException>(() => PhoneLoginServer.StartAsync(3, (_, _) => Task.FromResult(true),
            CancellationToken.None, IPAddress.Parse(address), TimeSpan.FromSeconds(120)));

    private static void AssertPortReleased(JsonElement qr)
    {
        using var listener = new TcpListener(IPAddress.Loopback, qr.GetProperty("port").GetInt32());
        listener.Start();
    }

    private static Task<PhoneLoginServer> StartAsync(Func<PhoneLoginRequest, CancellationToken, Task<bool>> verify,
        CancellationToken ct = default) => PhoneLoginServer.StartAsync(3, verify, ct, IPAddress.Loopback, TimeSpan.FromSeconds(120));

    private static HttpClient CreateClient(JsonElement qr) => new(new HttpClientHandler
    {
        UseProxy = false,
        ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert is not null &&
            Convert.ToHexStringLower(cert.GetCertHash(HashAlgorithmName.SHA256)) == qr.GetProperty("cert").GetString(),
    })
    {
        BaseAddress = new Uri($"https://127.0.0.1:{qr.GetProperty("port").GetInt32()}"),
        Timeout = TimeSpan.FromSeconds(5),
    };

    private static StringContent Body(JsonElement qr, string? nonce = null) => new(
        $$"""{"nonce":"{{nonce ?? qr.GetProperty("nonce").GetString()}}","token":"sample-token","did":"sample-device","uid":"123"}""",
        Encoding.UTF8, "application/json");
}
