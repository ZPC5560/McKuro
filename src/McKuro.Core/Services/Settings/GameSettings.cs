using System.Text.Json.Serialization;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;

namespace McKuro.Core.Services.Settings;

/// <summary>单款游戏的安装与启动设置。通过 <see cref="AppSettings.ForGame"/> 取得。</summary>
public class GameSettings
{
    /// <summary>当前渠道的安装目录。战双须先选渠道,再读写目录。</summary>
    public virtual string GameRootDir { get; set; } = "";

    public GameServerType ServerType { get; set; } = GameServerType.Unknown;
    public string ResourceLevel { get; set; } = "";
    public string StartGameArguments { get; set; } = "";
    public string StartGameExeName { get; set; } = "";
    public List<string> SkipVerifyFiles { get; set; } = [];
    public bool AutoSkipVerifyDelete { get; set; } = true;

    /// <summary>PC 启动器 SDK 本地凭证所属包 ID（如战双官服 A1393）；空 = 按渠道预设。</summary>
    public string SdkPkgId { get; set; } = "";
}

/// <summary>扩展游戏独立的持久化配置。账号凭据沿用 KuroAccount 的加密转换器。</summary>
public sealed class ModuleGameSettings : GameSettings
{
    public bool Enabled { get; set; } = true;
    public List<KuroAccount> Accounts { get; set; } = [];
    public string CurrentUserId { get; set; } = "";
    public string RoleId { get; set; } = "";
}

/// <summary>战双保留上次选择的渠道,各渠道独立安装,不借用其他渠道的目录。</summary>
public sealed class PunishGameSettings : GameSettings
{
    public bool MinimizeOnLaunch { get; set; } = true;
    public string MinimizeLocationOnLaunch { get; set; } = "Taskbar";
    public string AfterGameExitAction { get; set; } = "ShowMainWindow";

    public PunishGameSettings()
    {
        ServerType = GameServerType.Official;
        AutoSkipVerifyDelete = false;
    }

    public static bool CanSkipRepairFile(string path) =>
        !string.Equals(path, GameCatalog.PunishExeName, StringComparison.OrdinalIgnoreCase)
        && PunishFullManifest.IsResourcePath(path);

    [JsonInclude]
    internal Dictionary<GameServerType, string> ChannelDirectories { get; set => field = value ?? []; } = [];

    [JsonInclude]
    internal Dictionary<GameServerType, PunishVersionChoice> VersionChoices { get; set; } = [];

    [JsonIgnore]
    public PunishVersionChoice? VersionChoice
    {
        get => VersionChoices.GetValueOrDefault(ServerType);
        set
        {
            var choices = new Dictionary<GameServerType, PunishVersionChoice>(VersionChoices);
            if (value is null) choices.Remove(ServerType);
            else choices[ServerType] = value;
            VersionChoices = choices;
        }
    }

    // 目录只保存到映射中,避免反序列化属性顺序影响目录所属渠道。
    [JsonIgnore]
    public override string GameRootDir
    {
        get => ChannelDirectories.GetValueOrDefault(ServerType) ?? "";
        // 后台保存可能正在枚举旧映射，切换目录时不要就地改写它。
        set
        {
            if (GameRootDir != value) VersionChoice = null;
            ChannelDirectories = new(ChannelDirectories) { [ServerType] = value };
        }
    }
}
