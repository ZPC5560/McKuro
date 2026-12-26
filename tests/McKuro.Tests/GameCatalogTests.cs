using System.Text.Json;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class GameCatalogTests
{
    // 依据 Haiyu KuroGameApiConfig 中的七渠道快照。测试数据不从生产常量派生，URL 不进入用例名。
    private const string Cn = "https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/";
    private const string CnBackup = "https://prod-volcdn-gamestarter.kurogame.xyz/launcher/game/";
    private const string Global = "https://prod-alicdn-gamestarter.kurogame.com/launcher/game/";
    private const string GlobalBackup = "https://prod-volcdn-gamestarter.kurogame.net/launcher/game/";

    [Fact]
    public void WavesOfficial_MatchesSnapshot()
    {
        const string path = "10003_oLNgHF1CESo51DGHN2odtp40e3oI1HfZ/G152/official/index.json";
        AssertChannel(KuroGame.Waves, GameServerType.Official, "G152", "10003", "10003", "official", "zh-Hans",
            Cn + path, CnBackup + path);
        Assert.Equal(Cn + path, KuroEndpoints.CnResourcePackIndex);
        Assert.Equal(Cn + path, KuroEndpoints.ResourcePackIndexForServerType(GameServerType.Official));
        Assert.Equal(Cn + "G152/10003_Y8xXrXk65DqFHEDgApn3cpK5lfczpFx5/index.json",
            KuroEndpoints.ForServerType(GameServerType.Official));
    }

    [Fact]
    public void WavesBilibili_MatchesSnapshot()
    {
        const string path = "10004_IY6xmlAusbImBjWrpPj1OwNuirXEO44x/G152/bilibili/index.json";
        AssertChannel(KuroGame.Waves, GameServerType.Bilibili, "G152", "10004", "10004", "bilibili", "zh-Hans",
            Cn + path, CnBackup + path);
        Assert.Equal(Cn + path, KuroEndpoints.BilibiliResourcePackIndex);
        Assert.Equal(Cn + path, KuroEndpoints.ResourcePackIndexForServerType(GameServerType.Bilibili));
        Assert.Equal(Cn + "G152/10004_j5GWFuUFlb8N31Wi2uS3ZAVHcb7ZGN7y/index.json",
            KuroEndpoints.ForServerType(GameServerType.Bilibili));
    }

    [Fact]
    public void WavesGlobal_MatchesSnapshot()
    {
        const string path = "50004_P7xcUZnEr1AXIGON25E6KjpOgTlVrg6e/G153/official/index.json";
        AssertChannel(KuroGame.Waves, GameServerType.Global, "G153", "50004", "50004", "official", "zh-Hant",
            Global + path, GlobalBackup + path);
        Assert.Equal(Global + path, KuroEndpoints.GlobalResourcePackIndex);
        Assert.Equal(Global + path, KuroEndpoints.ResourcePackIndexForServerType(GameServerType.Global));
        Assert.Equal(Global + "G153/50004_obOHXFrFanqsaIEOmuKroCcbZkQRBC7c/index.json",
            KuroEndpoints.ForServerType(GameServerType.Global));
    }

    [Fact]
    public void PunishOfficial_UsesSharedLauncher()
    {
        const string path = "10003_oLNgHF1CESo51DGHN2odtp40e3oI1HfZ/G148/official/index.json";
        AssertChannel(KuroGame.Punish, GameServerType.Official, "G148", "10012", "10003", "official", "zh-Hans",
            Cn + path, CnBackup + path);
        Assert.Equal(Cn + "G148/10012_RnIUKs3r59Csliu3N0rl5uRWWBOFDaJL/index.json",
            KuroEndpoints.ForPunishServerType(GameServerType.Official));
    }

    [Fact]
    public void PunishBilibili_UsesOwnLauncher()
    {
        const string path = "10011_q7Lm2Xv9Pz4RaK8tNy5BcH3WsF6EjD0G/G148/bilibili/index.json";
        AssertChannel(KuroGame.Punish, GameServerType.Bilibili, "G148", "10011", "10011", "bilibili", "zh-Hans",
            Cn + path, CnBackup + path);
        Assert.Equal(Cn + "G148/10011_qYQv6TyyyhCKD3ox3gssyolNPwMoCPZt/index.json",
            KuroEndpoints.ForPunishServerType(GameServerType.Bilibili));
    }

    [Fact]
    public void PunishGlobal_UsesEnglishChannel()
    {
        const string path = "50004_P7xcUZnEr1AXIGON25E6KjpOgTlVrg6e/G143/en/index.json";
        AssertChannel(KuroGame.Punish, GameServerType.Global, "G143", "50015", "50004", "en", "en",
            Global + path, GlobalBackup + path);
        Assert.Equal(Global + "G143/50015_LWdk9D2Ep9mpJmqBZZkcPBU2YNraEWBQ/index.json",
            KuroEndpoints.ForPunishServerType(GameServerType.Global));
    }

    [Fact]
    public void PunishTw_UsesTaiwanChannel()
    {
        const string path = "50004_P7xcUZnEr1AXIGON25E6KjpOgTlVrg6e/G279/tw/index.json";
        AssertChannel(KuroGame.Punish, GameServerType.Tw, "G279", "50016", "50004", "tw", "zh-Hant",
            Global + path, GlobalBackup + path);
    }

    private static void AssertChannel(KuroGame game, GameServerType server, string gameId, string resId,
        string launcherAppId, string serverCode, string language, string primary, string backup)
    {
        var channel = GameCatalog.Default.ResolveChannel(game, server);
        Assert.Equal(server, channel.ServerType);
        Assert.Equal(gameId, channel.GameId);
        Assert.Equal(resId, channel.ResId);
        Assert.Equal(launcherAppId, channel.LauncherAppId);
        Assert.Equal(serverCode, channel.ServerCode);
        Assert.Equal(language, channel.Language);
        Assert.Equal(primary, channel.IndexUrl);
        Assert.Equal(backup, channel.BackupIndexUrl);
        Assert.Contains($"/{launcherAppId}_{channel.LauncherAppKey}/", primary, StringComparison.Ordinal);
        Assert.Equal(primary, KuroEndpoints.ForGame(game, server));
    }

    [Fact]
    public void UnifiedLauncherSnapshot_MatchesBothOfficialPairsAndExcludesReservations()
    {
        // 方案 §6.2 已解码的脱敏字段；只对照数据，不读本机启动器或推断运行期覆盖规则。
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Official", "launcher.json")));
        var launcher = json.RootElement;
        var games = launcher.GetProperty("games");
        IGameCatalog catalog = new GameCatalog();
        var channels = catalog.Games.SelectMany(profile => profile.Channels.Values).ToArray();
        Assert.Equal(new[] { KuroGame.Waves, KuroGame.Punish }, catalog.Games.Select(profile => profile.Game));
        var reservation = Assert.Single(launcher.GetProperty("reservationGames").EnumerateArray());
        Assert.DoesNotContain(channels, c => c.GameId == reservation.GetProperty("gameId").GetString());
        Assert.Equal(catalog.Games.Count, games.GetArrayLength());
        foreach (var game in games.EnumerateArray())
        {
            var profile = Assert.Single(catalog.Games, p => p.GameIdentity == game.GetProperty("gameIdentity").GetString());
            var channel = Assert.Single(channels, c => c.GameId == game.GetProperty("gameId").GetString()
                && c.ResId == game.GetProperty("resId").GetString());
            Assert.Same(channel, catalog.ResolveChannel(profile.Game, GameServerType.Official));
            Assert.Equal(launcher.GetProperty("appId").GetString(), channel.LauncherAppId);
            Assert.Equal(game.GetProperty("gameExeName").GetString(), profile.ExeName);
        }
    }

    [Fact]
    public void Profiles_ExposeOnlySupportedChannelsAndCapabilities()
    {
        var waves = GameCatalog.Default.Get(KuroGame.Waves);
        Assert.Equal("HD", waves.DefaultBundleName);
        Assert.True(waves.HasResourceLevels);
        Assert.True(waves.SupportsPackageType);
        Assert.Equal("Client/Saved/LauncherBridge/PackageState.json", waves.PackageStatePath);
        Assert.Equal(new[] { GameServerType.Official, GameServerType.Bilibili, GameServerType.Global },
            waves.Channels.Keys.Order());

        var punish = GameCatalog.Default.Get(KuroGame.Punish);
        Assert.Equal("default", punish.DefaultBundleName);
        Assert.False(punish.HasResourceLevels);
        Assert.False(punish.SupportsPackageType);
        Assert.Null(punish.PackageStatePath);
        Assert.Equal(new[] { GameServerType.Official, GameServerType.Bilibili, GameServerType.Global, GameServerType.Tw },
            punish.Channels.Keys.Order());
    }

    [Fact]
    public void WavesUnknownAndWeGame_PreserveLegacyFallbacks()
    {
        Assert.Equal(GameServerType.Official, GameCatalog.Default.ResolveChannel(KuroGame.Waves, GameServerType.Unknown).ServerType);
        Assert.Equal(KuroEndpoints.CnResourcePackIndex, KuroEndpoints.ResourcePackIndexForServerType(GameServerType.Unknown));
        Assert.Equal(KuroEndpoints.CnIndex, KuroEndpoints.ForServerType(GameServerType.Unknown));
        Assert.Equal(KuroEndpoints.CnIndex, KuroEndpoints.ForServerType(GameServerType.WeGame));
        Assert.Null(KuroEndpoints.ResourcePackIndexForServerType(GameServerType.WeGame));
    }

    [Theory]
    [InlineData(KuroGame.Waves, GameServerType.Tw)]
    [InlineData(KuroGame.Waves, GameServerType.WeGame)]
    [InlineData(KuroGame.Punish, GameServerType.Unknown)]
    [InlineData(KuroGame.Punish, GameServerType.WeGame)]
    [InlineData(KuroGame.Waves, (GameServerType)99)]
    [InlineData(KuroGame.Punish, (GameServerType)99)]
    public void UnsupportedChannels_NeverResolveToOfficial(KuroGame game, GameServerType server)
    {
        Assert.Null(GameCatalog.Default.Get(game).FindChannel(server));
        Assert.Throws<NotSupportedException>(() => GameCatalog.Default.ResolveChannel(game, server));
        Assert.Throws<NotSupportedException>(() => KuroEndpoints.ForGame(game, server));
    }

    [Fact]
    public void UnregisteredGame_NeverFallsBackToWaves()
    {
        const KuroGame invalid = (KuroGame)99;
        Assert.Throws<NotSupportedException>(() => GameCatalog.Default.Get(invalid));
        Assert.Throws<NotSupportedException>(() => KuroEndpoints.ForGame(invalid, GameServerType.Official));
    }

    [Fact]
    public void Tw_DoesNotChangePersistedServerValuesOrUseLegacyEndpoints()
    {
        Assert.Equal(0, (int)GameServerType.Official);
        Assert.Equal(1, (int)GameServerType.Bilibili);
        Assert.Equal(2, (int)GameServerType.WeGame);
        Assert.Equal(3, (int)GameServerType.Global);
        Assert.Equal(4, (int)GameServerType.Unknown);
        Assert.Equal(5, (int)GameServerType.Tw);
        Assert.Null(KuroEndpoints.ResourcePackIndexForServerType(GameServerType.Tw));
        Assert.Throws<NotSupportedException>(() => KuroEndpoints.ForServerType(GameServerType.Tw));
        Assert.Throws<NotSupportedException>(() => KuroEndpoints.ForPunishServerType(GameServerType.Tw));
    }

    [Fact]
    public void PunishPaths_RequireRootPgrAndIgnoreWavesClientAndSdk()
    {
        var root = Directory.CreateTempSubdirectory("mckuro-catalog-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Client", "Binaries", "Win64", "ThirdParty", "KrPcSdk_Global"));
            File.WriteAllText(Path.Combine(root, "Wuthering Waves.exe"), "");
            File.WriteAllText(Path.Combine(root, "Client", "Binaries", "Win64", "Client-Win64-Shipping.exe"), "");
            var waves = new GamePathResolver(() => root);
            Assert.True(waves.IsGameInstalled);
            Assert.Equal(GameServerType.Global, waves.DetectServerType());

            var punish = new GamePathResolver(GameCatalog.Default.Get(KuroGame.Punish), () => root);
            Assert.False(punish.IsGameInstalled);
            Assert.Null(punish.ClientExePath);
            Assert.Null(punish.LogDir);
            Assert.Null(punish.ClientLogPath);
            Assert.Null(punish.LocalStorageDbPath);
            Assert.Equal(GameServerType.Unknown, punish.DetectServerType());
            var pgr = Path.Combine(root, "PGR.exe");
            File.WriteAllText(pgr, "");
            Assert.Equal(pgr, punish.RootExePath);
            Assert.True(punish.IsGameInstalled);

            var legacy = new GamePathResolver(() => root, "PGR.exe");
            Assert.True(legacy.IsGameInstalled);
            Assert.Null(legacy.ClientExePath);
            Assert.Equal(GameServerType.Unknown, legacy.DetectServerType());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void InjectedProfile_FollowsRootChangesWithoutGuessingExecutable()
    {
        var profile = GameCatalog.Default.Get(KuroGame.Punish) with { ExeName = "Fixture.exe" };
        string? root = null;
        var paths = new GamePathResolver(profile, () => root);
        Assert.Null(paths.RootExePath);
        Assert.False(paths.IsGameInstalled);
        root = "first";
        Assert.Equal(Path.Combine("first", "Fixture.exe"), paths.RootExePath);
        root = "second";
        Assert.Equal(Path.Combine("second", "Fixture.exe"), paths.RootExePath);
        Assert.Null(paths.ClientExePath);
    }
}
