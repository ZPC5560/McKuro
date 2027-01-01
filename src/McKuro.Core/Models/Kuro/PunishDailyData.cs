using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace McKuro.Core.Models.Kuro;

// 库街区的 userId 可为整数；字符串 ID 不能转浮点或丢失前导零。
internal sealed class KuroScalarConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number when reader.TryGetInt64(out var n) => n.ToString(CultureInfo.InvariantCulture),
            _ => throw new JsonException(),
        };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>战双每日数据。缺失的计数和签到状态均为未知，不用 0 或 false 兜底。</summary>
public sealed class PunishDailyData
{
    [JsonIgnore] public bool FromLauncher { get; init; }
    [JsonIgnore] public int? Level { get; init; }
    [JsonPropertyName("gameId")] public int GameId { get; init; }
    [JsonPropertyName("userId"), JsonConverter(typeof(KuroScalarConverter))] public string? UserId { get; init; }
    [JsonPropertyName("serverId"), JsonConverter(typeof(KuroScalarConverter))] public string? ServerId { get; init; }
    [JsonPropertyName("roleId"), JsonConverter(typeof(KuroScalarConverter))] public string? RoleId { get; init; }
    [JsonPropertyName("hasSignIn")] public bool? HasSignIn { get; init; }
    [JsonPropertyName("signInTxt")] public string? SignInText { get; init; }
    [JsonPropertyName("serverName")] public string? ServerName { get; init; }
    [JsonPropertyName("roleName")] public string? RoleName { get; init; }
    [JsonPropertyName("serverTime")] public long? ServerTime { get; init; }
    [JsonPropertyName("actionRecoverSwitch")] public bool? ActionRecoverSwitch { get; init; }
    [JsonPropertyName("actionData")] public PunishProgress? Serum { get; init; }
    [JsonPropertyName("dormData")] public PunishProgress? Dorm { get; init; }
    [JsonPropertyName("activeData")] public PunishProgress? Activity { get; init; }
    [JsonPropertyName("bossData")] public List<PunishProgress?>? Challenges { get; init; }

    // 每日活跃可以超出奖励上限。奖励进度封顶，原始累计值仍留在 Activity.Current。
    [JsonIgnore] public int? ActivityProgress => Activity is { Current: { } current, Total: > 0 } activity
        ? Math.Min(current, activity.Total.Value) : Activity?.Current;
}

public sealed class PunishProgress
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("key")] public string? Unit { get; init; }
    [JsonPropertyName("value")] public string? Value { get; init; }
    [JsonPropertyName("cur")] public int? Current { get; init; }
    [JsonPropertyName("total")] public int? Total { get; init; }
    [JsonPropertyName("img")] public string? ImageUrl { get; init; }
    [JsonPropertyName("status")] public int? Status { get; init; }
    /// <summary>接口给定的血清回满或周期刷新时刻（Unix 秒；0/缺失表示无倒计时）。</summary>
    [JsonPropertyName("refreshTimeStamp")] public long? RefreshTimeStamp { get; init; }

    // 未选区等状态会返回 0/0 和可读文案；血清可超过自然恢复上限。
    public string? Display => Current >= 0 && Total > 0 ? $"{Current} / {Total}"
        : !string.IsNullOrWhiteSpace(Value) ? Value : null;
}
