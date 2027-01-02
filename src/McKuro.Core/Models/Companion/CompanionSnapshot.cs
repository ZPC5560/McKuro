using System.Text.Json;
using System.Text.Json.Serialization;

namespace McKuro.Core.Models.Companion;

public sealed record CompanionSnapshot(int SchemaVersion, DateTimeOffset GeneratedAt, List<CompanionGame> Games);
public sealed record CompanionGame(string Id, string Name, List<CompanionAccount> Accounts);

public sealed record CompanionAccount(string Key, string PlayerId, string? ServerId, string? Name)
{
    public CompanionSection Roles { get; set; } = CompanionSection.Missing("尚未在桌面端同步角色详情");
    public CompanionSection Daily { get; set; } = CompanionSection.Missing("尚未在桌面端读取每日数据");
    public CompanionSection Challenges { get; set; } = CompanionSection.Missing("没有已缓存的挑战记录");
    public CompanionSection Gacha { get; set; } = CompanionSection.Missing("没有已同步的抽卡记录");
    public CompanionSection PlayTime { get; set; } = CompanionSection.Missing("没有已记录的游玩会话");
}

public sealed record CompanionSection(string Status, string Source, DateTimeOffset? CapturedAt, string? Reason, JsonElement? Data)
{
    public static CompanionSection Missing(string reason) => new("unavailable", "desktop-cache", null, reason, null);
    public static CompanionSection Available(JsonElement data, DateTimeOffset capturedAt, string source, string? note = null)
        => new("available", source, capturedAt, note, data.Clone());
}

public sealed record CompanionRole(string Id, string Name, int? Level, int? Rarity, string? Element, string? IconUrl,
    JsonElement? Weapon, JsonElement? Echoes, JsonElement? Skills, JsonElement? Attributes, JsonElement? Chains, JsonElement? Details,
    string? PicUrl = null, int? AttributeId = null);
public sealed record CompanionMetric(string Id, string Name, int? Current, int? Total, string? Unit, long? RefreshAt);
public sealed record CompanionDaily(string? RoleName, int? Level, List<CompanionMetric> Metrics);
public sealed record CompanionGachaRecord(int PoolType, int ResourceId, int Quality, string Name, int Count, string Time,
    int? Pulls = null, bool? IsOffBanner = null);
public sealed record CompanionGachaPool(int PoolType, int TotalPulls, int FiveStarCount, int FourStarCount, int? CurrentPity = null);
public sealed record CompanionGacha(int TotalPulls, string? LastPullAt, List<CompanionGachaPool> Pools, List<CompanionGachaRecord> Records);
public sealed record CompanionPlayTime(int SessionCount, long TotalSeconds, string FirstSessionAt, string LastSessionAt);
public sealed record CompanionChallenge(string Mode, long? SeasonEndAt, DateTimeOffset CapturedAt, JsonElement Details);
public sealed record CompanionCapabilities(int SchemaVersion, string[] Games, string[] Sections, bool ReadOnly,
    bool IncludesCredentials, string[] Limitations);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CompanionSnapshot))]
[JsonSerializable(typeof(CompanionCapabilities))]
[JsonSerializable(typeof(List<CompanionAccount>))]
[JsonSerializable(typeof(List<CompanionRole>))]
[JsonSerializable(typeof(CompanionDaily))]
[JsonSerializable(typeof(CompanionGacha))]
[JsonSerializable(typeof(CompanionPlayTime))]
[JsonSerializable(typeof(List<CompanionChallenge>))]
public sealed partial class CompanionJsonContext : JsonSerializerContext;
