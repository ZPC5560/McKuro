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

/// <summary>战双小组件快照。缺失的计数和签到状态均为未知，不用 0 或 false 兜底。</summary>
public sealed class PunishDailyData
{
    [JsonPropertyName("gameId")] public int GameId { get; init; }
    [JsonPropertyName("userId"), JsonConverter(typeof(KuroScalarConverter))] public string? UserId { get; init; }
    [JsonPropertyName("serverId"), JsonConverter(typeof(KuroScalarConverter))] public string? ServerId { get; init; }
    [JsonPropertyName("roleId"), JsonConverter(typeof(KuroScalarConverter))] public string? RoleId { get; init; }
    [JsonPropertyName("hasSignIn")] public bool? HasSignIn { get; init; }
    [JsonPropertyName("actionData")] public PunishProgress? Serum { get; init; }
    [JsonPropertyName("dormData")] public PunishProgress? Dorm { get; init; }
    [JsonPropertyName("activeData")] public PunishProgress? Activity { get; init; }
    [JsonPropertyName("bossData")] public List<PunishProgress?>? Challenges { get; init; }
}

public sealed class PunishProgress
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("key")] public string? Unit { get; init; }
    [JsonPropertyName("value")] public string? Value { get; init; }
    [JsonPropertyName("cur")] public int? Current { get; init; }
    [JsonPropertyName("total")] public int? Total { get; init; }

    // 未选区等状态会返回 0/0 和可读文案；血清可超过自然恢复上限。
    public string? Display => Current >= 0 && Total > 0 ? $"{Current} / {Total}"
        : !string.IsNullOrWhiteSpace(Value) ? Value : null;
}
