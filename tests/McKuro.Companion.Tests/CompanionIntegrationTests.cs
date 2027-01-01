using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using McKuro.Companion;

namespace McKuro.Companion.Tests;

public sealed class CompanionIntegrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "McKuroCompanionTest-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SwitchesDefaultOffAndPersistIndependently()
    {
        var access = new CompanionAccess(_directory);
        Assert.False(access.LanEnabled);
        Assert.False(access.McpEnabled);
        access.Configure(true, false);
        access = new CompanionAccess(_directory);
        Assert.True(access.LanEnabled);
        Assert.False(access.McpEnabled);
        access.Configure(false, true);
        access = new CompanionAccess(_directory);
        Assert.False(access.LanEnabled);
        Assert.True(access.McpEnabled);
    }

    [Fact]
    public void PairingExpiresIsSingleUseAndLimitsAttempts()
    {
        var clock = new TestClock();
        var access = new CompanionAccess(_directory, clock);
        access.Configure(true, true);
        var (expired, _) = access.CreatePairingCode();
        clock.Now = clock.Now.AddMinutes(6);
        Assert.Null(access.Pair(expired, "Phone"));
        var (locked, _) = access.CreatePairingCode();
        for (var i = 0; i < 5; i++) Assert.Null(access.Pair("000000", "Phone"));
        Assert.Null(access.Pair(locked, "Phone"));
        var (code, _) = access.CreatePairingCode();
        var token = access.Pair(code, "Phone");
        Assert.NotNull(token);
        Assert.Null(access.Pair(code, "Other phone"));
        Assert.True(access.IsAuthorized("Bearer " + token, false));
        Assert.False(access.IsAuthorized("Bearer " + token, true));
        Assert.DoesNotContain(token, File.ReadAllText(Path.Combine(_directory, "companion.json")), StringComparison.Ordinal);
        var agentToken = access.CreateAgentToken();
        Assert.True(access.IsAuthorized("Bearer " + agentToken, true));
        Assert.False(access.IsAuthorized("Bearer " + agentToken, false));
        access.RevokeAll();
        Assert.False(access.IsAuthorized("Bearer " + token, false));
        Assert.False(access.IsAuthorized("Bearer " + agentToken, true));
    }

    [Fact]
    public async Task BothServicesEnabled_CredentialsAreNotInterchangeable()
    {
        var port = FreeTcpPort();
        var access = new CompanionAccess(_directory);
        access.Configure(true, true);
        var mobile = access.Pair(access.CreatePairingCode().Code, "Phone");
        var agent = access.CreateAgentToken();
        await using var server = new CompanionServer(access, (_, _) => "{}", () => "{}", port, FreeUdpPort(),
            phoneSnapshot: () => """{"mobile":true}""");
        await server.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        client.DefaultRequestHeaders.Authorization = new("Bearer", agent);
        using var denied = await client.GetAsync("/api/v1/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", mobile);
        Assert.Equal("""{"mobile":true}""", await client.GetStringAsync("/api/v1/snapshot"));
        using var rejected = await client.PostAsync("/mcp", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    [Fact]
    public async Task LanDiscoveryPairAndSnapshotWorkWhileMcpRemainsUnavailable()
    {
        var port = FreeTcpPort();
        var udpPort = FreeUdpPort();
        var access = new CompanionAccess(_directory);
        access.Configure(true, false);
        await using var server = new CompanionServer(access, (_, _) => "{\"games\":[]}", () => "{\"readOnly\":true}", port, udpPort);
        await server.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        using (var denied = await client.GetAsync("/api/v1/snapshot")) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using (var disabled = await client.PostAsync("/mcp", new StringContent("{}"))) Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
        using var discovery = new UdpClient();
        await discovery.SendAsync(Encoding.UTF8.GetBytes(CompanionServer.DiscoveryRequest), new IPEndPoint(IPAddress.Loopback, udpPort));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var response = await discovery.ReceiveAsync(timeout.Token);
        using var discovered = JsonDocument.Parse(response.Buffer);
        Assert.Equal(access.DeviceId, discovered.RootElement.GetProperty("deviceId").GetString());
        Assert.Equal(port, discovered.RootElement.GetProperty("port").GetInt32());
        Assert.False(discovered.RootElement.TryGetProperty("token", out _));
        var (code, _) = access.CreatePairingCode();
        using var paired = await client.PostAsync("/api/v1/pair", new StringContent($$"""{"code":"{{code}}","deviceName":"Integration phone"}""", Encoding.UTF8, "application/json"));
        paired.EnsureSuccessStatusCode();
        using var pairing = JsonDocument.Parse(await paired.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairing.RootElement.GetProperty("token").GetString());
        Assert.Equal("{\"games\":[]}", await client.GetStringAsync("/api/v1/snapshot"));
        client.DefaultRequestHeaders.Add("Origin", "https://untrusted.example");
        using (var crossOrigin = await client.GetAsync("/api/v1/snapshot")) Assert.Equal(HttpStatusCode.Forbidden, crossOrigin.StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Host = "untrusted.example";
        using (var rebinding = await client.GetAsync("/api/v1/snapshot")) Assert.Equal(HttpStatusCode.Forbidden, rebinding.StatusCode);
        client.DefaultRequestHeaders.Host = null;
        access.RevokeAll();
        using var revoked = await client.GetAsync("/api/v1/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Fact]
    public async Task DiscoveryFailureStillReleasesBothListeningPorts()
    {
        var port = FreeTcpPort();
        var udpPort = FreeUdpPort();
        var access = new CompanionAccess(_directory);
        access.Configure(true, false);
        await using var server = new CompanionServer(access, (_, _) => "{}", () => "{}", port, udpPort);
        await server.StartAsync();
        var field = typeof(CompanionServer).GetField("_discoveryTask", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var actualDiscovery = (Task)field.GetValue(server)!;
        field.SetValue(server, Task.FromException(new IOException("Synthetic discovery failure")));
        await Assert.ThrowsAsync<IOException>(() => server.StopAsync());
        Assert.False(server.IsRunning);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => actualDiscovery);
        using var tcp = new TcpListener(IPAddress.Any, port);
        tcp.Start();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, udpPort));
    }

    [Fact]
    public async Task OfficialMcpHandshakeToolsAndPromptWorkWithoutLanSync()
    {
        var port = FreeTcpPort();
        var access = new CompanionAccess(_directory);
        access.Configure(false, true);
        var token = access.CreateAgentToken();
        await using var server = new CompanionServer(access,
            (game, account) => $$"""{"selectedGame":"{{game}}","selectedAccount":"{{account}}","games":[]}""",
            () => "{\"readOnly\":true}", port, FreeUdpPort());
        await server.StartAsync();
        Assert.Single(server.Addresses);
        Assert.Contains("127.0.0.1", server.Addresses[0], StringComparison.Ordinal);
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        using (var denied = await client.PostAsync("/mcp", new StringContent("{}"))) Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
        using (var disabled = await client.GetAsync("/api/v1/snapshot")) Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
        using var initialized = await RpcAsync(client, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"integration-test","version":"1"}}}""");
        Assert.Equal("McKuro", initialized.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2025-11-25");
        using var listed = await RpcAsync(client, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        Assert.Equal(2, listed.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength());
        using var called = await RpcAsync(client, """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"read_snapshot","arguments":{"gameId":"waves","accountKey":"sample"}}}""");
        var data = called.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        Assert.Contains("\"selectedGame\":\"waves\"", data, StringComparison.Ordinal);
        Assert.Contains("\"selectedAccount\":\"sample\"", data, StringComparison.Ordinal);
        using var prompt = await RpcAsync(client, """{"jsonrpc":"2.0","id":4,"method":"prompts/get","params":{"name":"cultivation_advisor"}}""");
        Assert.Equal(1, prompt.RootElement.GetProperty("result").GetProperty("messages").GetArrayLength());
        await server.StopAsync();
        Assert.False(server.IsRunning);
    }

    private static async Task<JsonDocument> RpcAsync(HttpClient client, string body)
    {
        using var response = await client.PostAsync("/mcp", new StringContent(body, Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync();
        if (text.StartsWith("event:", StringComparison.Ordinal))
            text = text.Split('\n').First(line => line.StartsWith("data:", StringComparison.Ordinal))[5..].Trim();
        return JsonDocument.Parse(text);
    }

    private static int FreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static int FreeUdpPort()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
