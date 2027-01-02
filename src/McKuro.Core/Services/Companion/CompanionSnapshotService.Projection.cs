using System.Globalization;
using System.Text.Json;
using McKuro.Core.Models.Companion;

namespace McKuro.Core.Services.Companion;

public sealed partial class CompanionSnapshotService
{
    // 仅允许游戏面板字段。缓存中的未知字段、计算属性、本地文件路径与账号凭证不属于同步协议。
    private static readonly HashSet<string> DataFields = new(StringComparer.Ordinal)
    {
        "role", "roleId", "roleName", "roleIconUrl", "rolePicUrl", "level", "breach", "chainUnlockNum", "starLevel",
        "attributeId", "attributeName", "attributeValue", "attributeType", "weaponTypeId", "weaponTypeName",
        "weapon", "weaponId", "weaponName", "weaponType", "weaponStarLevel", "weaponIcon", "weaponEffectName", "resonLevel",
        "chainList", "order", "name", "unlocked", "description", "iconUrl", "skillList", "skill", "id", "type",
        "phantomData", "equipPhantomList", "cost", "quality", "phantomProp", "phantomId", "fetterDetail", "num", "groupId",
        "mainProps", "subProps", "valid", "roleAttributeList", "sort",
        "body", "bodyId", "bodyName", "element", "effect", "grade", "fightAbility", "career", "weaponInfo",
        "overRunLevel", "resonanceList", "partner", "chipSuitList", "character", "show", "isOpen", "isUnlock",
        "chooseArea", "challengeArea", "challengeLevel", "groupName", "groupLevel", "prisonerCage", "fightHardZone", "areaInfo",
        "process", "operatorCount", "characterList", "groupList", "totalPoint", "totalChallengeTimes", "bossFightInfoList",
        "stageFightInfoList", "boss", "stageInfoList", "stageName", "point", "stageIconUrl", "pass",
        "modeId", "modeName", "teamList", "teamId", "teamName", "score", "difficulty", "difficultyName", "buffList",
        "roleList", "buffId", "buffName", "buffIcon", "picUrl", "maxScore", "maxStar", "star", "floor", "floorList",
        "challengeId", "challengeName", "allScore", "halfList", "halfType", "mode", "modePicUrl", "teams", "roles", "buffs",
        "passBoss", "bossCount", "round", "rank", "hasRecord", "desc",
        "difficultyList", "towerAreaList", "areaName", "challengeList",
    };

    private static CompanionRole ReadWavesRole(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("role", out var role) || role.ValueKind != JsonValueKind.Object)
            throw new JsonException("角色缓存缺少角色身份");
        var id = Number(role, "roleId") ?? throw new JsonException("角色缓存缺少角色编号");
        var name = Text(role, "roleName");
        if (string.IsNullOrWhiteSpace(name)) throw new JsonException("角色缓存缺少角色名称");
        var level = Number(value, "level");
        if (level is null or <= 0) level = Number(role, "level");
        var phantoms = Property(value, "phantomData");
        return new(id.ToString(CultureInfo.InvariantCulture), name, level is > 0 ? level : null,
            Number(role, "starLevel") is > 0 and var rarity ? rarity : null, Text(role, "attributeName"), HttpsUrl(Text(role, "roleIconUrl")),
            ProjectProperty(value, "weaponData"), phantoms is { } p ? ProjectProperty(p, "equipPhantomList") : null,
            ProjectProperty(value, "skillList"), ProjectProperty(value, "roleAttributeList"), ProjectProperty(value, "chainList"), null,
            HttpsUrl(Text(role, "rolePicUrl")), Number(role, "attributeId"));
    }

    private static JsonElement? ProjectProperty(JsonElement value, string name)
        => Property(value, name) is { } child ? Project(child) : null;

    private static JsonElement? Property(JsonElement value, string name)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var child)
            && child.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined ? child : null;

    private static string? Text(JsonElement value, string name)
        => Property(value, name) is { ValueKind: JsonValueKind.String } child ? child.GetString() : null;

    private static int? Number(JsonElement value, string name)
        => Property(value, name) is { ValueKind: JsonValueKind.Number } child && child.TryGetInt32(out var number) ? number : null;

    private static string? HttpsUrl(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 ? value : null;

    private static JsonElement Project(JsonElement value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) Write(value, writer);
        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    private static void Write(JsonElement value, Utf8JsonWriter writer)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject())
                {
                    if (!DataFields.Contains(property.Name)) continue;
                    writer.WritePropertyName(property.Name);
                    if ((property.Name.EndsWith("Url", StringComparison.Ordinal) || property.Name.EndsWith("Icon", StringComparison.Ordinal))
                        && property.Value.ValueKind == JsonValueKind.String)
                        writer.WriteStringValue(HttpsUrl(property.Value.GetString()));
                    else Write(property.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray()) Write(item, writer);
                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
