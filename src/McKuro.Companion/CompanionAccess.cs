using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace McKuro.Companion;

public sealed class CompanionAccess
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly CompanionConfiguration _configuration;
    private string? _pairingCode;
    private DateTimeOffset _pairingExpiry;
    private int _attempts;

    public CompanionAccess(string dataDirectory, TimeProvider? clock = null)
    {
        _path = Path.Combine(dataDirectory, "companion.json");
        _clock = clock ?? TimeProvider.System;
        _configuration = File.Exists(_path)
            ? JsonSerializer.Deserialize(File.ReadAllText(_path), CompanionJsonContext.Default.CompanionConfiguration)
                ?? throw new InvalidDataException("手机同步设置为空")
            : new CompanionConfiguration { DeviceId = Guid.NewGuid().ToString("N") };
    }

    public string DeviceId => _configuration.DeviceId;
    public bool LanEnabled => _configuration.LanEnabled;
    public bool McpEnabled => _configuration.McpEnabled;
    public int PairedDeviceCount { get { lock (_gate) return _configuration.Clients.Count; } }

    public void Configure(bool lanEnabled, bool mcpEnabled)
    {
        lock (_gate)
        {
            _configuration.LanEnabled = lanEnabled;
            _configuration.McpEnabled = mcpEnabled;
            if (!lanEnabled) _pairingCode = null;
            Save();
        }
    }

    public (string Code, DateTimeOffset ExpiresAt) CreatePairingCode()
    {
        lock (_gate)
        {
            if (!LanEnabled) throw new InvalidOperationException("请先开启局域网同步");
            _pairingCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString(CultureInfo.InvariantCulture);
            _pairingExpiry = _clock.GetUtcNow().AddMinutes(5);
            _attempts = 0;
            return (_pairingCode, _pairingExpiry);
        }
    }

    public string? Pair(string code, string deviceName)
    {
        lock (_gate)
        {
            if (!LanEnabled || _pairingCode is null || _clock.GetUtcNow() >= _pairingExpiry || ++_attempts > 5)
                return null;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(_pairingCode)))
                return null;
            _pairingCode = null;
            return AddClient(deviceName, "mobile");
        }
    }

    public string CreateAgentToken()
    {
        lock (_gate)
        {
            if (!McpEnabled) throw new InvalidOperationException("请先开启 MCP 服务");
            _configuration.Clients.RemoveAll(c => c.Kind == "agent");
            return AddClient("Agent", "agent");
        }
    }

    public bool IsAuthorized(string? authorization, bool mcp)
    {
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        var token = authorization[7..];
        if (token.Length != 64) return false;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        lock (_gate)
        {
            var kind = mcp ? "agent" : "mobile";
            return _configuration.Clients.Any(c => c.Kind == kind &&
                CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(c.TokenHash)));
        }
    }

    public void RevokeAll()
    {
        lock (_gate)
        {
            _configuration.Clients.Clear();
            _pairingCode = null;
            Save();
        }
    }

    private string AddClient(string name, string kind)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80) throw new ArgumentException("设备名称长度须为 1 至 80", nameof(name));
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _configuration.Clients.Add(new CompanionClient(name, kind, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))));
        Save();
        return token;
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_configuration, CompanionJsonContext.Default.CompanionConfiguration));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, _path, true);
    }
}

internal sealed class CompanionConfiguration
{
    public required string DeviceId { get; set; }
    public bool LanEnabled { get; set; }
    public bool McpEnabled { get; set; }
    public List<CompanionClient> Clients { get; set; } = [];
}

internal sealed record CompanionClient(string Name, string Kind, string TokenHash);
internal sealed record PairRequest(string Code, string DeviceName);
internal sealed record PairResponse(string Token, string DeviceId, string DeviceName);
internal sealed record DiscoveryResponse(int ProtocolVersion, string DeviceId, string DeviceName, int Port);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CompanionConfiguration))]
[JsonSerializable(typeof(PairRequest))]
[JsonSerializable(typeof(PairResponse))]
[JsonSerializable(typeof(DiscoveryResponse))]
internal sealed partial class CompanionJsonContext : JsonSerializerContext;
