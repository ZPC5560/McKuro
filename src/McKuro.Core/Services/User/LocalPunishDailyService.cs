using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Core.Services.User;

/// <summary>战双渠道本地 SDK 凭证位置与查询端点（对齐 Haiyu WithPunishBundle / pc-launcher-sdk-haru-api）。</summary>
public sealed record PunishSdkChannel(GameServerType ServerType, string GameId, string PkgId, string SdkBase);

/// <summary>战双本地启动器凭证对应的一名指挥官。</summary>
public sealed class LocalPunishPlayer
{
    public required string ChannelGameId { get; init; }
    public required string PkgId { get; init; }
    public required string KuroUid { get; init; }
    public string Username { get; init; } = "";
    public string Phone { get; init; } = "";
    public required string RoleId { get; init; }
    public string RoleName { get; init; } = "";
    public string ServerId { get; init; } = "";
    public string Region { get; init; } = "";
    public int Level { get; init; }

    /// <summary>含渠道容器、区服键与角色 ID 的稳定绑定键，跨渠道/跨服绝不串号。</summary>
    public string BindKey => $"{ChannelGameId}:{PkgId}:{KuroUid}|{RoleId}|{Region}";
}

/// <summary>战双 PC 启动器 SDK 返回的单角色实时数据。</summary>
public sealed class LocalPunishRoleData
{
    public required string RoleId { get; init; }
    public string RoleName { get; init; } = "";
    public string ServerName { get; init; } = "";
    public int Level { get; init; }
    public int ActionPoint { get; init; }
    public int ActionPointTotal { get; init; }
    public long? ActionPointFullTimeSec { get; init; }
    public bool? DormQuestUnlocked { get; init; }
    public int? DormQuestAchievedCount { get; init; }
    public bool? ActivenessUnlocked { get; init; }
    public int? Activeness { get; init; }
    public int? ActivenessTotal { get; init; }
    public bool? BossSingleUnlocked { get; init; }
    public bool? BossSingleLevelTypeSelected { get; init; }
    public int? BossSingleRewardCount { get; init; }
    public int? BossSingleRewardCountTotal { get; init; }
    public long? BossSingleEndTimeSec { get; init; }
    public bool? ArenaUnlocked { get; init; }
    public int? ArenaRewardCount { get; init; }
    public int? ArenaRewardCountTotal { get; init; }
    public long? ArenaEndTimeSec { get; init; }

    internal PunishDailyData ToDaily(LocalPunishPlayer? player, string? owner)
    {
        if (player is not null && player.RoleId != RoleId)
            throw new ArgumentException("本地每日数据不属于选中的指挥官", nameof(player));
        var blackCards = CoreStrings.T("Punish.BlackCards", "黑卡");
        var cage = Progress(CoreStrings.T("Punish.BossSingle", "幻痛囚笼"), BossSingleUnlocked,
            BossSingleRewardCount, BossSingleRewardCountTotal, BossSingleEndTimeSec, blackCards,
            BossSingleLevelTypeSelected is false);
        var arena = Progress(CoreStrings.T("Punish.Arena", "纷争战区"), ArenaUnlocked,
            ArenaRewardCount, ArenaRewardCountTotal, ArenaEndTimeSec, blackCards);
        return new PunishDailyData
        {
            GameId = (int)KuroGameType.Punish,
            FromLauncher = true,
            UserId = owner ?? (player is null ? null : $"local:{player.ChannelGameId}:{player.PkgId}:{player.KuroUid}"),
            ServerId = player?.ServerId, RoleId = RoleId, RoleName = RoleName, ServerName = ServerName,
            Level = Level > 0 ? Level : null,
            Serum = new() { Current = ActionPoint, Total = ActionPointTotal, RefreshTimeStamp = ActionPointFullTimeSec },
            Activity = Progress(CoreStrings.T("Punish.Active", "每日活跃"), ActivenessUnlocked, Activeness, ActivenessTotal),
            Dorm = Progress(CoreStrings.T("Punish.DormCompleted", "已完成委托"), DormQuestUnlocked, DormQuestAchievedCount, null),
            Challenges = [cage, arena],
        };

        static PunishProgress? Progress(string name, bool? unlocked, int? current, int? total,
            long? end = null, string? unit = null, bool unselected = false)
        {
            if (unlocked is false) return new() { Name = name, Status = 1, Value = CoreStrings.T("Punish.Locked", "尚未解锁") };
            if (unselected) return new() { Name = name, Status = 2, Value = CoreStrings.T("Punish.NoZone", "未选区"), RefreshTimeStamp = end };
            if (unlocked is null && current is null) return null;
            return new() { Name = name, Current = current, Total = total is > 0 ? total : null, Unit = unit, RefreshTimeStamp = end };
        }
    }
}

/// <summary>
/// 战双本地 PC 启动器凭证读取与每日数据查询。
/// 只读 <c>KRSDKUserLauncherCache.json</c>，绝不写回本地游戏登录缓存。
/// </summary>
public sealed class LocalPunishDailyService
{
    public static readonly PunishSdkChannel[] Channels =
    [
        new(GameServerType.Official, "G148", "A1393", "https://pc-launcher-sdk-haru-api.kurogames.com"),
        new(GameServerType.Bilibili, "G148", "A1508", "https://pc-launcher-sdk-haru-api.kurogames.com"),
        new(GameServerType.Global, "G143", "A1728", "https://pc-launcher-sdk-haru-api.kurogames.net"),
        new(GameServerType.Tw, "G279", "A1760", "https://pc-launcher-sdk-haru-api.kurogames.net"),
    ];

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FailureRetryDelay = TimeSpan.FromSeconds(30);
    private readonly HttpClient _http;
    private readonly ISettingsService? _settings;
    private readonly string _roamingRoot;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<LocalPunishPlayer>? _cache;
    private DateTimeOffset _cachedAt;
    private DateTimeOffset _failedAt = DateTimeOffset.MinValue;

    public LocalPunishDailyService(HttpClient http, ISettingsService? settings = null,
        ILogger<LocalPunishDailyService>? logger = null, string? roamingRoot = null)
    {
        _http = http;
        _settings = settings;
        _logger = logger ?? NullLogger<LocalPunishDailyService>.Instance;
        _roamingRoot = roamingRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    }

    /// <summary>优先按用户在战双设置里绑定的本地目录渠道挑凭证容器，并纳入其余有缓存的渠道。</summary>
    public IEnumerable<(PunishSdkChannel Channel, string PkgId, string Path)> EnumerateCacheFiles()
    {
        var ordered = Channels.AsEnumerable();
        var entries = new List<(PunishSdkChannel Channel, string PkgId)>();
        if (_settings is { } s)
        {
            var profile = s.Current.ForGame(KuroGame.Punish);
            var baseChannel = Channels.FirstOrDefault(c => c.ServerType == profile.ServerType) ?? Channels[0];
            var pkg = string.IsNullOrWhiteSpace(profile.SdkPkgId) ? baseChannel.PkgId : profile.SdkPkgId.Trim();
            entries.Add((baseChannel, pkg));
        }
        foreach (var channel in ordered)
            if (!entries.Any(e => e.PkgId == channel.PkgId)) entries.Add((channel, channel.PkgId));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (channel, pkgId) in entries)
        {
            var dir = Path.Combine(_roamingRoot, $"KR_{channel.GameId}", pkgId);
            var file = Path.Combine(dir, "KRSDKUserLauncherCache.json");
            if (seen.Add(file) && File.Exists(file))
                yield return (channel, pkgId, file);
        }
    }

    public async Task<List<LocalPunishPlayer>> GetPlayersAsync(CancellationToken ct = default)
    {
        var result = new List<LocalPunishPlayer>();
        foreach (var (channel, pkgId, file) in EnumerateCacheFiles())
        {
            List<LauncherCacheAccount>? accounts;
            try
            {
                var json = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
                accounts = JsonSerializer.Deserialize(json, LocalPunishJsonContext.Default.ListLauncherCacheAccount);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "读取战双本地启动器缓存失败: {File}", file);
                continue;
            }
            if (accounts is null) continue;
            foreach (var account in accounts)
            {
                ct.ThrowIfCancellationRequested();
                var uid = ((long)account.Id).ToString(CultureInfo.InvariantCulture);
                var oauth = LocalGameDailyDataService.XorDecrypt(account.OauthCode ?? "", 5);
                if (string.IsNullOrWhiteSpace(oauth)) continue;
                var players = await TryQueryPlayersAsync(channel, oauth, ct).ConfigureAwait(false);
                foreach (var p in players)
                {
                    if (p.PlayerId == 0 && string.IsNullOrWhiteSpace(p.RoleIdText)) continue;
                    result.Add(new LocalPunishPlayer
                    {
                        ChannelGameId = channel.GameId,
                        PkgId = pkgId,
                        KuroUid = uid,
                        Username = account.Username ?? "",
                        Phone = account.Phone ?? "",
                        RoleId = p.RoleIdText ?? p.PlayerId.ToString(CultureInfo.InvariantCulture),
                        RoleName = p.PlayerName ?? "",
                        ServerId = p.ServerId.ToString(CultureInfo.InvariantCulture),
                        Region = p.RegionKey,
                        Level = p.PlayerLevel,
                    });
                }
            }
        }
        return result.GroupBy(p => p.BindKey, StringComparer.Ordinal).Select(g => g.First()).ToList();
    }

    public async Task<List<LocalPunishPlayer>> GetPlayersCachedAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _cache is { } cached && DateTimeOffset.UtcNow - _cachedAt < CacheTtl)
            return cached;
        if (!forceRefresh && DateTimeOffset.UtcNow - _failedAt < FailureRetryDelay)
            return _cache ?? [];
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _cache is { } cached2 && DateTimeOffset.UtcNow - _cachedAt < CacheTtl)
                return cached2;
            var fresh = await GetPlayersAsync(ct).ConfigureAwait(false);
            if (fresh.Count > 0)
            {
                _cache = fresh;
                _cachedAt = DateTimeOffset.UtcNow;
                _failedAt = DateTimeOffset.MinValue;
                return fresh;
            }
            _failedAt = DateTimeOffset.UtcNow;
            return _cache ?? [];
        }
        finally
        {
            _gate.Release();
        }
    }

    public void InvalidateCache() => _cachedAt = _failedAt = DateTimeOffset.MinValue;

    public async Task<bool?> HasCredentialAsync(string kuroUid, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(kuroUid)) return null;
        var files = EnumerateCacheFiles().ToList();
        if (files.Count == 0) return false;
        var anyReadable = false;
        foreach (var (_, _, file) in files)
        {
            try
            {
                var accounts = JsonSerializer.Deserialize(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false),
                    LocalPunishJsonContext.Default.ListLauncherCacheAccount);
                if (accounts is null) continue;
                anyReadable = true;
                if (accounts.Any(a => ((long)a.Id).ToString(CultureInfo.InvariantCulture) == kuroUid)) return true;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "检查战双凭证存在性时读取失败");
            }
        }
        return anyReadable ? false : null;
    }

    public async Task<LocalPunishRoleData?> GetDailyDataForAsync(string bindKey, CancellationToken ct = default)
    {
        // BindKey 形如 KR_Gxxx:PkgId:KuroUid|RoleId|Region
        var firstColon = bindKey.IndexOf(':');
        var secondColon = bindKey.IndexOf(':', firstColon + 1);
        if (firstColon <= 0 || secondColon <= firstColon + 1) return null;
        var prefix = bindKey[..secondColon];
        var parts = bindKey[(secondColon + 1)..].Split('|');
        if (parts.Length != 3 || parts.Any(string.IsNullOrWhiteSpace)) return null;
        var (kuroUid, roleId, region) = (parts[0], parts[1], parts[2]);
        var match = Channels.FirstOrDefault(c => $"{c.GameId}:{c.PkgId}" == prefix);
        if (match is null) return null;
        var file = Path.Combine(_roamingRoot, $"KR_{match.GameId}", match.PkgId, "KRSDKUserLauncherCache.json");
        if (!File.Exists(file)) return null;
        try
        {
            var accounts = JsonSerializer.Deserialize(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false),
                LocalPunishJsonContext.Default.ListLauncherCacheAccount);
            var account = accounts?.FirstOrDefault(a => ((long)a.Id).ToString(CultureInfo.InvariantCulture) == kuroUid);
            if (account is null) return null;
            var oauth = LocalGameDailyDataService.XorDecrypt(account.OauthCode ?? "", 5);
            if (string.IsNullOrWhiteSpace(oauth)) return null;
            var roleJson = await PostSdkAsync(match.SdkBase, "game/queryRole",
                $"{{\"oauthCode\":{Escape(oauth)},\"playerId\":{Escape(roleId)},\"region\":{Escape(region)}}}", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(roleJson);
            if (Field(doc.RootElement, "code") is not { ValueKind: JsonValueKind.Number } code || code.GetInt32() != 0) return null;
            var data = Field(doc.RootElement, "data");
            if (data.ValueKind != JsonValueKind.Object) return null;
            // 优先精确匹配请求角色的条目（多服返回多条时不能盲取 Values.First）
            foreach (var prop in data.EnumerateObject())
            {
                if (!prop.Value.ValueKind.Equals(JsonValueKind.String)) continue;
                using var inner = JsonDocument.Parse(prop.Value.GetString()!);
                var item = JsonSerializer.Deserialize(inner.RootElement.GetRawText(), LocalPunishJsonContext.Default.PunishSdkRoleItem);
                if (item is null) continue;
                if (item.RoleId.ToString(CultureInfo.InvariantCulture) != roleId) continue;
                // SDK 使用区服名或角色 ID 作为外层键。外层键不能覆盖内层明确返回的身份。
                if (prop.Name != region && prop.Name != roleId) continue;
                if (item.ActionPoint is not >= 0 || item.ActionPointTotal is not > 0) return null;
                return Map(item, region);
            }
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "战双本地 SDK 查询角色数据失败");
            return null;
        }
    }

    private static long? UnixSeconds(long time) => time switch
    {
        <= 0 => null,
        >= 1_000_000_000_000 => time / 1000,
        _ => time,
    };

    private static LocalPunishRoleData Map(PunishSdkRoleItem r, string serverName) => new()
    {
        RoleId = r.RoleId.ToString(CultureInfo.InvariantCulture),
        RoleName = r.PlayerName ?? "",
        ServerName = serverName,
        Level = r.PlayerLevel,
        ActionPoint = r.ActionPoint!.Value,
        ActionPointTotal = r.ActionPointTotal!.Value,
        // nextExpired 是过期时间。回满、囚笼和战区时间在当前国服 SDK 均为 Unix 秒。
        ActionPointFullTimeSec = UnixSeconds(r.ActionPointFullTime),
        DormQuestUnlocked = r.DormQuestUnlocked,
        DormQuestAchievedCount = r.DormQuestAchievedCount,
        ActivenessUnlocked = r.ActivenessUnlocked,
        Activeness = r.Activeness,
        ActivenessTotal = r.ActivenessTotal,
        BossSingleUnlocked = r.BossSingleUnlocked,
        BossSingleLevelTypeSelected = r.BossSingleLevelTypeSelected,
        BossSingleRewardCount = r.BossSingleRewardCount,
        BossSingleRewardCountTotal = r.BossSingleRewardCountTotal,
        BossSingleEndTimeSec = UnixSeconds(r.BossSingleEndTime),
        ArenaUnlocked = r.ArenaUnlocked,
        ArenaRewardCount = r.ArenaRewardCount,
        ArenaRewardCountTotal = r.ArenaRewardCountTotal,
        ArenaEndTimeSec = UnixSeconds(r.ArenaEndTime),
    };

    private async Task<List<PunishSdkPlayerItem>> TryQueryPlayersAsync(PunishSdkChannel channel, string oauth, CancellationToken ct)
    {
        try
        {
            var json = await PostSdkAsync(channel.SdkBase, "game/queryPlayerInfo", $"{{\"oauthCode\":{Escape(oauth)}}}", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (Field(doc.RootElement, "code") is not { ValueKind: JsonValueKind.Number } code || code.GetInt32() != 0)
                return [];
            var data = Field(doc.RootElement, "data");
            if (data.ValueKind != JsonValueKind.Object) return [];
            var list = new List<PunishSdkPlayerItem>();
            foreach (var prop in data.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String) continue;
                using var inner = JsonDocument.Parse(prop.Value.GetString()!);
                var item = JsonSerializer.Deserialize(inner.RootElement.GetRawText(), LocalPunishJsonContext.Default.PunishSdkPlayerItem);
                if (item is not null)
                {
                    item.RegionKey = prop.Name;
                    list.Add(item);
                }
            }
            return list;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "战双 queryPlayerInfo 失败，跳过该凭证");
            return [];
        }
    }

    private async Task<string> PostSdkAsync(string sdkBase, string path, string body, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var url = $"{sdkBase}/{path}?_t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/139.0.0.0 Safari/537.36");
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "";
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (json.Contains("\"code\":1005", StringComparison.Ordinal) && attempt < 4)
            {
                await Task.Delay(200 * (attempt + 1), ct).ConfigureAwait(false);
                continue;
            }
            return json;
        }
        return "";
    }

    private static string Escape(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    private static JsonElement Field(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var v) ? v : default;
}

public sealed class PunishSdkPlayerItem
{
    [JsonPropertyName("playerId")] public long PlayerId { get; set; }
    [JsonPropertyName("roleId")] public string? RoleIdText { get; set; }
    [JsonPropertyName("playerName")] public string? PlayerName { get; set; }
    [JsonPropertyName("playerLevel")] public int PlayerLevel { get; set; }
    [JsonPropertyName("serverId")] public long ServerId { get; set; }
    [JsonIgnore] public string RegionKey { get; set; } = "";
}

public sealed class PunishSdkRoleItem
{
    [JsonPropertyName("roleId")] public long RoleId { get; set; }
    [JsonPropertyName("playerName")] public string? PlayerName { get; set; }
    [JsonPropertyName("playerLevel")] public int PlayerLevel { get; set; }
    [JsonPropertyName("actionPoint")] public int? ActionPoint { get; set; }
    [JsonPropertyName("actionPointTotal")] public int? ActionPointTotal { get; set; }
    [JsonPropertyName("actionPointFullTime")] public long ActionPointFullTime { get; set; }
    [JsonPropertyName("dormQuestUnlocked")] public bool? DormQuestUnlocked { get; set; }
    [JsonPropertyName("dormQuestAchievedCount")] public int? DormQuestAchievedCount { get; set; }
    [JsonPropertyName("activenessUnlocked")] public bool? ActivenessUnlocked { get; set; }
    [JsonPropertyName("activeness")] public int? Activeness { get; set; }
    [JsonPropertyName("activenessTotal")] public int? ActivenessTotal { get; set; }
    [JsonPropertyName("bossSingleUnlocked")] public bool? BossSingleUnlocked { get; set; }
    [JsonPropertyName("bossSingleLevelTypeSelected")] public bool? BossSingleLevelTypeSelected { get; set; }
    [JsonPropertyName("bossSingleRewardCount")] public int? BossSingleRewardCount { get; set; }
    [JsonPropertyName("bossSingleRewardCountTotal")] public int? BossSingleRewardCountTotal { get; set; }
    [JsonPropertyName("bossSingleEndTime")] public long BossSingleEndTime { get; set; }
    [JsonPropertyName("arenaUnlocked")] public bool? ArenaUnlocked { get; set; }
    [JsonPropertyName("arenaRewardCount")] public int? ArenaRewardCount { get; set; }
    [JsonPropertyName("arenaRewardCountTotal")] public int? ArenaRewardCountTotal { get; set; }
    [JsonPropertyName("arenaEndTime")] public long ArenaEndTime { get; set; }
}

[JsonSerializable(typeof(List<LauncherCacheAccount>))]
[JsonSerializable(typeof(PunishSdkPlayerItem))]
[JsonSerializable(typeof(PunishSdkRoleItem))]
public sealed partial class LocalPunishJsonContext : JsonSerializerContext;
