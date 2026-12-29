using System.Collections.Frozen;

namespace McKuro.Core.Services.Game;

/// <summary>分包索引的游戏、资源和启动器容器不是同一标识。GameId 也会随渠道而变。</summary>
public sealed record GameChannelProfile(
    GameServerType ServerType,
    string GameId,
    string ResId,
    string LauncherAppId,
    string LauncherAppKey,
    string ServerCode,
    string IndexUrl,
    string BackupIndexUrl,
    string Language);

public sealed record GameProfile
{
    public required KuroGame Game { get; init; }
    public required string DisplayName { get; init; }
    public required string GameIdentity { get; init; }
    /// <summary>可选的库街区游戏编号，与持久化编号、资源渠道编号相互独立。</summary>
    public int? CommunityGameId { get; init; }
    public required string ExeName { get; init; }
    public required string DefaultBundleName { get; init; }
    public required bool HasResourceLevels { get; init; }
    public required bool SupportsPackageType { get; init; }
    public string? PackageStatePath { get; init; }
    public required IReadOnlyDictionary<GameServerType, GameChannelProfile> Channels { get; init; }

    /// <summary>只有鸣潮保留未识别渠道按官服处理的约定。战双须显式选择渠道。</summary>
    public GameChannelProfile? FindChannel(GameServerType server)
    {
        if (Game == KuroGame.Waves && server == GameServerType.Unknown)
        {
            server = GameServerType.Official;
        }
        return Channels.TryGetValue(server, out var channel) ? channel : null;
    }
}

public interface IGameCatalog
{
    IReadOnlyList<GameProfile> Games { get; }
    GameProfile Get(KuroGame game);
    GameChannelProfile ResolveChannel(KuroGame game, GameServerType server);
}

/// <summary>内置游戏与分包渠道预设。只描述有明确索引的组合，不包含预约游戏和旧协议专用渠道。</summary>
public sealed class GameCatalog : IGameCatalog
{
    internal const string WavesExeName = "Wuthering Waves.exe";
    internal const string PunishExeName = "PGR.exe";

    private const string CnBase = "https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/";
    private const string CnBackup = "https://prod-volcdn-gamestarter.kurogame.xyz/launcher/game/";
    private const string GlobalBase = "https://prod-alicdn-gamestarter.kurogame.com/launcher/game/";
    private const string GlobalBackup = "https://prod-volcdn-gamestarter.kurogame.net/launcher/game/";

    private const string OfficialKey = "oLNgHF1CESo51DGHN2odtp40e3oI1HfZ";
    private const string BilibiliKey = "IY6xmlAusbImBjWrpPj1OwNuirXEO44x";
    private const string GlobalKey = "P7xcUZnEr1AXIGON25E6KjpOgTlVrg6e";
    private const string PunishBilibiliKey = "q7Lm2Xv9Pz4RaK8tNy5BcH3WsF6EjD0G";

    // 保留 KuroEndpoints 的编译期常量契约；运行时查表不反向调用兼容入口。
    internal const string CnOfficialAppKey = "10003_" + OfficialKey;
    internal const string CnResourcePackIndex = CnBase + CnOfficialAppKey + "/G152/official/index.json";
    internal const string BilibiliResourcePackIndex = CnBase + "10004_" + BilibiliKey + "/G152/bilibili/index.json";
    internal const string GlobalResourcePackIndex = GlobalBase + "50004_" + GlobalKey + "/G153/official/index.json";

    private static readonly GameProfile[] BuiltIns =
    [
        new GameProfile
        {
            Game = KuroGame.Waves,
            DisplayName = "鸣潮",
            GameIdentity = "Aki",
            CommunityGameId = (int)Models.Kuro.KuroGameType.Waves,
            ExeName = WavesExeName,
            DefaultBundleName = "HD",
            HasResourceLevels = true,
            SupportsPackageType = true,
            PackageStatePath = "Client/Saved/LauncherBridge/PackageState.json",
            Channels = Channels(
                Channel(GameServerType.Official, "G152", "10003", "10003", OfficialKey, "official", "zh-Hans"),
                Channel(GameServerType.Bilibili, "G152", "10004", "10004", BilibiliKey, "bilibili", "zh-Hans"),
                Channel(GameServerType.Global, "G153", "50004", "50004", GlobalKey, "official", "zh-Hant")),
        },
        new GameProfile
        {
            Game = KuroGame.Punish,
            DisplayName = "战双帕弥什",
            GameIdentity = "Haru",
            CommunityGameId = (int)Models.Kuro.KuroGameType.Punish,
            ExeName = PunishExeName,
            DefaultBundleName = "default",
            HasResourceLevels = false,
            SupportsPackageType = false,
            // 与 Haiyu WithPunishBundle 对齐：官服、国际和台服用统一容器，B 服用独立容器。
            Channels = Channels(
                Channel(GameServerType.Official, "G148", "10012", "10003", OfficialKey, "official", "zh-Hans"),
                Channel(GameServerType.Bilibili, "G148", "10011", "10011", PunishBilibiliKey, "bilibili", "zh-Hans"),
                Channel(GameServerType.Global, "G143", "50015", "50004", GlobalKey, "en", "en"),
                Channel(GameServerType.Tw, "G279", "50016", "50004", GlobalKey, "tw", "zh-Hant")),
        },
    ];

    public static GameCatalog Default { get; } = new();
    private readonly Dictionary<KuroGame, GameProfile> _profiles;
    public IReadOnlyList<GameProfile> Games { get; }

    public GameCatalog() : this(BuiltIns) { }

    public GameCatalog(IEnumerable<GameProfile> profiles)
    {
        // 同一持久化标识只能指向一个游戏，注册阶段即拒绝冲突。
        Games = profiles.ToArray();
        _profiles = Games.ToDictionary(profile => profile.Game);
    }

    public GameProfile Get(KuroGame game) => _profiles.TryGetValue(game, out var profile)
        ? profile : throw new NotSupportedException($"未注册的游戏: {game}");

    public GameChannelProfile ResolveChannel(KuroGame game, GameServerType server) =>
        Get(game).FindChannel(server)
        ?? throw new NotSupportedException($"游戏 {game} 不支持分包渠道 {server}");

    private static FrozenDictionary<GameServerType, GameChannelProfile> Channels(params GameChannelProfile[] channels) =>
        channels.ToFrozenDictionary(channel => channel.ServerType);

    private static GameChannelProfile Channel(GameServerType server, string gameId, string resId,
        string launcherAppId, string launcherAppKey, string serverCode, string language)
    {
        var (primary, backup) = server switch
        {
            GameServerType.Official or GameServerType.Bilibili => (CnBase, CnBackup),
            GameServerType.Global or GameServerType.Tw => (GlobalBase, GlobalBackup),
            _ => throw new NotSupportedException($"未配置分包主机: {server}"),
        };
        var path = $"{launcherAppId}_{launcherAppKey}/{gameId}/{serverCode}/index.json";
        return new GameChannelProfile(server, gameId, resId, launcherAppId, launcherAppKey, serverCode,
            primary + path, backup + path, language);
    }
}
