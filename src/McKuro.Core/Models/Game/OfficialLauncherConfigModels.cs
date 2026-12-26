using System.Text.Json;
using System.Text.Json.Serialization;

namespace McKuro.Core.Models.Game;

/// <summary>
/// 官方统一启动器 <c>Assets/KRApp.conf</c> 解码后的引导配置。
/// <para>
/// 原始文件为 UTF-8 Base64，解码后的字节逐字节 XOR 0x63 得到 UTF-8 JSON。
/// 本模型只保存解析后的结构化数据；<see cref="SourceDirectory"/> 与
/// <see cref="ConfigFilePath"/> 由文件入口 <c>ReadAsync</c> 填入，纯字节解码时为空串。
/// </para>
/// </summary>
public sealed record OfficialLauncherBootstrap(
    string AppId,
    string AppKey,
    string? LauncherConfigUrl,
    string? LauncherBackUpConfigUrl,
    string LauncherIdentity,
    string? DefaultActiveGameId,
    IReadOnlyList<OfficialGameEntry> Games)
{
    /// <summary>包含 <c>Assets/KRApp.conf</c> 的版本目录（完整路径）。</summary>
    public string SourceDirectory { get; init; } = "";

    /// <summary><c>KRApp.conf</c> 的完整文件路径。</summary>
    public string ConfigFilePath { get; init; } = "";
}

/// <summary>
/// <c>KRApp.conf</c> 根节点 <c>games[]</c> 中的一条游戏条目。
/// <para>
/// <see cref="ResId"/> 是游戏级资源 ID（如战双 <c>"10012"</c>、鸣潮 <c>"10003"</c>），
/// 不是外层启动器 <c>appId</c>（战双官服外层 appId 同样是 <c>"10003"</c>）。
/// </para>
/// </summary>
public sealed record OfficialGameEntry(
    string GameId,
    string ResId,
    string? PkgId,
    string? GameIdentity,
    string? AppKey,
    string? ServerCode,
    string? GameExeName,
    string? GameDirName,
    string? GameName,
    string? GameStatus,
    string? ConfigUrl,
    string? BackUpConfigUrl,
    string? DefaultBundleName,
    string? PackageStatePath,
    IReadOnlyList<string> KeyFileCheckList,
    IReadOnlyList<OfficialBundleOption> Bundles);

/// <summary>官方配置声明的画质/分包组合选项。</summary>
public sealed record OfficialBundleOption(
    string Name,
    IReadOnlyDictionary<string, string> DisplayNames,
    string? BundleDirName,
    IReadOnlyList<string> LaunchArguments);

/// <summary>
/// 官方配置条目覆盖本地渠道预设后的结果。
/// 仅通过安全校验的字段才会覆盖预设，其余字段保留预设值。
/// </summary>
public sealed record ResolvedChannelConfig(
    string GameId,
    string ResId,
    string LauncherAppId,
    string LauncherAppKey,
    string ServerCode,
    string IndexUrl,
    string BackupIndexUrl,
    string Language,
    string ExeName,
    string DefaultBundleName,
    string? PackageStatePath,
    IReadOnlyList<string> KeyFileCheckList,
    IReadOnlyList<OfficialBundleOption> Bundles);

// ---- 以下为源生成反序列化专用线协议 DTO（internal，避免扩散公开 API）----

internal sealed class OfficialLauncherConfigDto
{
    [JsonPropertyName("appId")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? AppId { get; set; }

    [JsonPropertyName("appKey")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? AppKey { get; set; }

    [JsonPropertyName("launcherConfigUrl")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? LauncherConfigUrl { get; set; }

    [JsonPropertyName("launcherBackUpConfigUrl")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? LauncherBackUpConfigUrl { get; set; }

    [JsonPropertyName("launcherIdentity")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? LauncherIdentity { get; set; }

    [JsonPropertyName("defaultActiveGameId")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? DefaultActiveGameId { get; set; }

    [JsonPropertyName("games")]
    public List<OfficialLauncherGameDto>? Games { get; set; }
}

internal sealed class OfficialLauncherGameDto
{
    [JsonPropertyName("gameId")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? GameId { get; set; }

    [JsonPropertyName("resId")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? ResId { get; set; }

    [JsonPropertyName("pkgId")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? PkgId { get; set; }

    [JsonPropertyName("gameIdentity")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? GameIdentity { get; set; }

    [JsonPropertyName("appKey")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? AppKey { get; set; }

    [JsonPropertyName("serverCode")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? ServerCode { get; set; }

    [JsonPropertyName("gameExeName")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? GameExeName { get; set; }

    [JsonPropertyName("gameDirName")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? GameDirName { get; set; }

    [JsonPropertyName("gameName")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? GameName { get; set; }

    [JsonPropertyName("gameStatus")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? GameStatus { get; set; }

    [JsonPropertyName("configUrl")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? ConfigUrl { get; set; }

    [JsonPropertyName("backUpConfigUrl")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? BackUpConfigUrl { get; set; }

    [JsonPropertyName("defaultBundleName")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? DefaultBundleName { get; set; }

    [JsonPropertyName("packageStatePath")]
    [JsonConverter(typeof(OfficialLenientStringConverter))]
    public string? PackageStatePath { get; set; }

    [JsonPropertyName("keyFileCheckList")]
    [JsonConverter(typeof(OfficialKeyFileCheckListConverter))]
    public List<string> KeyFileCheckList { get; set; } = [];

    [JsonPropertyName("bundles")]
    [JsonConverter(typeof(OfficialBundlesConverter))]
    public List<OfficialBundleOption> Bundles { get; set; } = [];
}

/// <summary>兼容 <c>keyFileCheckList</c> 为单个字符串、字符串数组或 null 的三种官方形态。</summary>
public sealed class OfficialKeyFileCheckListConverter : JsonConverter<List<string>>
{
    public override bool HandleNull => true;

    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return [];
        }
        if (reader.TokenType == JsonTokenType.String)
        {
            var single = reader.GetString();
            return string.IsNullOrWhiteSpace(single) ? [] : [single];
        }
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        using var doc = JsonDocument.ParseValue(ref reader);
        var result = new List<string>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } value
                && !string.IsNullOrWhiteSpace(value))
            {
                result.Add(value);
            }
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value)
        {
            writer.WriteStringValue(item);
        }
        writer.WriteEndArray();
    }
}

/// <summary>非关键字符串字段类型异常时按缺省处理（跳过值返回 null），避免未关注预约游戏拖垮整份配置。</summary>
public sealed class OfficialLenientStringConverter : JsonConverter<string?>
{
    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>
/// 解析 <c>bundles</c>：兼容 null/缺省（战双），并只保留包名合法、launchArgs 安全的组合。
/// </summary>
public sealed class OfficialBundlesConverter : JsonConverter<List<OfficialBundleOption>>
{
    private const int MaxLaunchArgs = 32;
    private const int MaxLaunchArgLength = 256;

    public override bool HandleNull => true;

    public override List<OfficialBundleOption> Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return [];
        }
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        using var doc = JsonDocument.ParseValue(ref reader);
        var result = new List<OfficialBundleOption>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (TryParseBundle(item, out var bundle))
            {
                result.Add(bundle);
            }
        }
        return result;
    }

    public override void Write(
        Utf8JsonWriter writer, List<OfficialBundleOption> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var bundle in value)
        {
            writer.WriteStartObject();
            writer.WriteString("name", bundle.Name);
            writer.WriteStartObject("displayName");
            foreach (var pair in bundle.DisplayNames)
            {
                writer.WriteString(pair.Key, pair.Value);
            }
            writer.WriteEndObject();
            writer.WriteString("bundleDirName", bundle.BundleDirName);
            writer.WriteStartArray("launchArgs");
            foreach (var arg in bundle.LaunchArguments)
            {
                writer.WriteStringValue(arg);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static bool TryParseBundle(JsonElement item, out OfficialBundleOption bundle)
    {
        bundle = default!;
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("name", out var nameEl)
            || nameEl.ValueKind != JsonValueKind.String
            || nameEl.GetString() is not { Length: > 0 } name
            || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var displayNames = new Dictionary<string, string>(StringComparer.Ordinal);
        if (item.TryGetProperty("displayName", out var displayEl)
            && displayEl.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (displayEl.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            foreach (var prop in displayEl.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { } text)
                {
                    displayNames[prop.Name] = text;
                }
            }
        }

        string? bundleDirName = null;
        if (item.TryGetProperty("bundleDirName", out var dirEl) && dirEl.ValueKind == JsonValueKind.String)
        {
            bundleDirName = dirEl.GetString();
        }

        var launchArgs = new List<string>();
        if (item.TryGetProperty("launchArgs", out var argsEl)
            && argsEl.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (argsEl.ValueKind != JsonValueKind.Array)
            {
                return false;
            }
            foreach (var argEl in argsEl.EnumerateArray())
            {
                if (argEl.ValueKind != JsonValueKind.String
                    || argEl.GetString() is not { Length: > 0 } arg
                    || arg.Length >= MaxLaunchArgLength
                    || launchArgs.Count >= MaxLaunchArgs)
                {
                    return false;
                }
                launchArgs.Add(arg);
            }
        }

        bundle = new OfficialBundleOption(name, displayNames, bundleDirName, launchArgs);
        return true;
    }
}

[JsonSourceGenerationOptions(MaxDepth = 32)]
[JsonSerializable(typeof(OfficialLauncherConfigDto))]
internal sealed partial class OfficialLauncherConfigJsonContext : JsonSerializerContext;
