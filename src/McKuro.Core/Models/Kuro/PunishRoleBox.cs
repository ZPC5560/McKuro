using System.Text.Json;
using System.Text.Json.Serialization;

namespace McKuro.Core.Models.Kuro;

public enum PunishRecord { PrisonerCage, Area, Transfinite, Stronghold }

public abstract class PunishBox
{
    [JsonConverter(typeof(KuroScalarConverter))] public string? UserId { get; init; }
    [JsonConverter(typeof(KuroScalarConverter))] public string? ServerId { get; init; }
    [JsonConverter(typeof(KuroScalarConverter))] public string? RoleId { get; init; }
    public bool? Show { get; init; }
}

public sealed class PunishRoster : PunishBox
{
    public List<PunishFrame>? CharacterList { get; init; }
}

public sealed class PunishFrame
{
    public int BodyId { get; init; }
    public string? BodyName { get; init; }
    public string? IconUrl { get; init; }
    public string? Element { get; init; }
    public string? Effect { get; init; }
    public string? Grade { get; init; }
    public int? FightAbility { get; init; }
    public int? Level { get; init; }
    public string? Career { get; init; }
}

public sealed class PunishFashion : PunishBox
{
    public List<PunishSkin>? FashionList { get; init; }
    [JsonPropertyName("rate")] public JsonElement RawRate { get; init; }
    [JsonIgnore] public decimal? Rate => RawRate.ValueKind is JsonValueKind.Number or JsonValueKind.String &&
        decimal.TryParse(RawRate.ToString().TrimEnd('%'), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var rate) && rate is >= 0 and <= 100 ? rate : null;
}

public sealed record PunishSkin(string? SkinName, string? SkinIcon);

public sealed class PunishBuild : PunishBox
{
    public PunishCharacter? Character { get; init; }
}

public sealed record PunishCharacter(PunishFrame? Body, PunishWeapon? WeaponInfo, PunishPartner? Partner,
    List<PunishGear>? ChipSuitList);
public sealed record PunishWeapon(PunishGear? Weapon, int? OverRunLevel, List<PunishGear>? ResonanceList);
public sealed record PunishPartner(PunishGear? Partner, int? Level, string? Grade);
public sealed record PunishGear(string? Name, string? IconUrl, int? Num);

public sealed class PunishBattleRecord : PunishBox
{
    public bool? IsOpen { get; init; }
    public bool? IsUnlock { get; init; }
    public bool? ChooseArea { get; init; }
    public string? ChallengeArea { get; init; }
    public string? ChallengeLevel { get; init; }
    public string? GroupName { get; init; }
    public string? GroupLevel { get; init; }
    public PunishFight? PrisonerCage { get; init; }
    public PunishBossFight? FightHardZone { get; init; }
    public PunishFight? AreaInfo { get; init; }
    public int? Process { get; init; }
    public int? OperatorCount { get; init; }
    public List<PunishFrame>? CharacterList { get; init; }
    public List<PunishGroup>? GroupList { get; init; }
}

public sealed record PunishFight(int? TotalPoint, int? TotalChallengeTimes,
    List<PunishBossFight>? BossFightInfoList, List<PunishStage>? StageFightInfoList);
public sealed record PunishBossFight(PunishGear? Boss, int? TotalPoint, List<PunishStage>? StageInfoList);
public sealed record PunishStage(string? StageName, int? Point, string? StageIconUrl);
public sealed record PunishGroup(string? GroupName, bool? Pass, bool? IsUnlock);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(KuroClientReturnCode<PunishRoster>))]
[JsonSerializable(typeof(KuroClientReturnCode<PunishBuild>))]
[JsonSerializable(typeof(KuroClientReturnCode<PunishFashion>))]
[JsonSerializable(typeof(KuroClientReturnCode<PunishBattleRecord>))]
internal sealed partial class PunishBoxJson : JsonSerializerContext;
