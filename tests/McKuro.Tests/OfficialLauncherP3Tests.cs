using System.Text;
using System.Text.Json;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace McKuro.Tests;

public sealed class OfficialLauncherP3Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mckuro-p3-" + Guid.NewGuid().ToString("N"));
    private const string AppKey = "oLNgHF1CESo51DGHN2odtp40e3oI1HfZ";

    public OfficialLauncherP3Tests() => Directory.CreateDirectory(_root);
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public void Catalog_DefaultOff_PreservesPresets_AndOverrideOnlyChangesMatchedEndpoints()
    {
        var decorator = new OfficialLauncherGameCatalog(GameCatalog.Default);
        var presetPunish = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official);
        var presetBili = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Bilibili);
        Assert.Equal(presetPunish.IndexUrl, decorator.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl);
        Assert.False(decorator.IsEnabled);

        var bootstrap = MakeBootstrap(punishConfigUrl: "https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/rotated/G148/official/index.json")
            with { SourceDirectory = @"C:\Official\3.2.0.2" };
        decorator.SetOfficialConfiguration(bootstrap, bootstrap.SourceDirectory, true);
        Assert.True(decorator.IsEnabled);
        var overridden = decorator.ResolveChannel(KuroGame.Punish, GameServerType.Official);
        Assert.Equal("https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/rotated/G148/official/index.json", overridden.IndexUrl);
        Assert.Equal(presetPunish.ResId, overridden.ResId);
        Assert.Equal("default", decorator.Get(KuroGame.Punish).DefaultBundleName);
        // 不在官方配置里的 B 服保持内置预设，绝不借用官服地址。
        Assert.Equal(presetBili, decorator.ResolveChannel(KuroGame.Punish, GameServerType.Bilibili));

        decorator.DisableOfficialConfiguration();
        Assert.Equal(presetPunish, decorator.ResolveChannel(KuroGame.Punish, GameServerType.Official));
    }

    [Fact]
    public async Task Locator_FindsLauncherFromContainerAndVersionDir_IgnoresReparseAndWrongChannel()
    {
        var versionDir = CreateOfficialLayout();
        var reader = new OfficialLauncherConfigReader();
        var registry = new FakeRegistry();
        var locator = new OfficialLauncherLocator(reader, registry, new FakeProcesses());

        // 用户传容器目录（含 launcher.exe）→ 自动在固定候选里找到 Assets\KRApp.conf 或版本子目录
        var viaVersion = await locator.LocateAsync(versionDir, [], default);
        Assert.NotNull(viaVersion);
        Assert.Equal(versionDir, viaVersion!.SourceDirectory, ignoreCase: true);

        // 注册表只登记了容器目录（SingleLauncherInstallPath 指向容器）→ 也能找到
        registry.Dirs.Add(Path.GetDirectoryName(versionDir)!);
        var viaContainer = await locator.LocateAsync(null, [], default);
        Assert.NotNull(viaContainer);

        var profile = GameCatalog.Default.Get(KuroGame.Punish);
        var channel = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official);
        var games = locator.FindInstalledGames(viaContainer!, profile, channel);
        var found = Assert.Single(games);
        Assert.Equal("7.0.0", found.InstalledVersion);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(versionDir)!, "Punishing Gray Raven Game"), found.GameDirectory, ignoreCase: true);

        // 鸣潮渠道绝不能把战双目录认成自己的，反之亦然。
        var wavesChannel = GameCatalog.Default.ResolveChannel(KuroGame.Waves, GameServerType.Official);
        Assert.False(OfficialLauncherLocator.IsMatchingGameDirectory(found.GameDirectory, GameCatalog.Default.Get(KuroGame.Punish), wavesChannel));
        Assert.Empty(locator.FindInstalledGames(viaContainer!, GameCatalog.Default.Get(KuroGame.Waves), wavesChannel));
    }

    [Fact]
    public async Task AssociateDirectory_OnlyWritesMatchingChannelSettings_NeverCrossContaminates()
    {
        var versionDir = CreateOfficialLayout();
        var registry = new FakeRegistry { Dirs = { Path.GetDirectoryName(versionDir)! } };
        var locator = new OfficialLauncherLocator(new OfficialLauncherConfigReader(), registry, new FakeProcesses());
        var settings = new MemorySettings();
        settings.Current.GameRootDir = @"C:\MyWavesKeepMe";
        var decorator = new OfficialLauncherGameCatalog(GameCatalog.Default);
        var service = new OfficialLauncherService(locator, new OfficialLauncherConfigReader(), decorator, settings);
        var bootstrap = await service.RefreshAsync();
        Assert.NotNull(bootstrap);

        var pgrDir = Path.Combine(Path.GetDirectoryName(versionDir)!, "Punishing Gray Raven Game");
        var wrong = service.AssociateDirectory(KuroGame.Waves, GameServerType.Official, pgrDir);
        Assert.Equal(OfficialAssociationStatus.WrongChannelOrGame, wrong.Status);
        Assert.Equal(@"C:\MyWavesKeepMe", settings.Current.GameRootDir);

        var ok = service.AssociateDirectory(KuroGame.Punish, GameServerType.Official, pgrDir);
        Assert.Equal(OfficialAssociationStatus.Associated, ok.Status);
        Assert.Equal(pgrDir, settings.Current.ForGame(KuroGame.Punish).GameRootDir, ignoreCase: true);
        Assert.Equal(GameServerType.Official, settings.Current.ForGame(KuroGame.Punish).ServerType);
        Assert.Equal(@"C:\MyWavesKeepMe", settings.Current.GameRootDir);
        Assert.Equal(1, settings.SaveCount);

        // moving 状态目录拒绝关联
        File.WriteAllText(Path.Combine(pgrDir, OfficialLauncherRecordService.InstalledConfigFileName),
            """{"appId":"10012","state":"moving","bundles":{"default":{"version":"7.0.0","state":"","resourcePacks":["default"]}}}""");
        var moving = service.AssociateDirectory(KuroGame.Punish, GameServerType.Official, pgrDir);
        Assert.Equal(OfficialAssociationStatus.NotConfirmed, moving.Status);
        Assert.Equal(1, settings.SaveCount);
    }

    [Fact]
    public async Task DuplicateChannelEntries_NeverSelectArbitraryInstallDirectory()
    {
        var versionDir = CreateOfficialLayout();
        var bootstrap = new OfficialLauncherConfigReader().Decode(ToBase64(BuildJson()))!;
        var dup = bootstrap with
        {
            SourceDirectory = versionDir,
            Games = [bootstrap.Games[1], bootstrap.Games[1] with { AppKey = "another_key_1234567890abcdef" }],
        };
        var locator = new OfficialLauncherLocator(new OfficialLauncherConfigReader(), new FakeRegistry(), new FakeProcesses());
        Assert.Empty(locator.FindInstalledGames(dup, GameCatalog.Default.Get(KuroGame.Punish),
            GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official)));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task WavesDiscovery_RespectsSelectedChannelExistingPathsAndAmbiguousInstalls()
    {
        var version = CreateOfficialLayout();
        File.Move(Path.Combine(version, "launcher.exe"), Path.Combine(version, "launcher_main.exe"));
        var container = Path.GetDirectoryName(version)!;
        var reader = new OfficialLauncherConfigReader();
        var locator = new OfficialLauncherLocator(reader, new FakeRegistry(), new FakeProcesses());
        var settings = new MemorySettings();
        settings.Current.OfficialLauncherDir = container;
        var service = new OfficialLauncherService(locator, reader, new OfficialLauncherGameCatalog(GameCatalog.Default), settings);

        string CreateWaves(string name)
        {
            var root = Directory.CreateDirectory(Path.Combine(container, name)).FullName;
            File.WriteAllText(Path.Combine(root, "Wuthering Waves.exe"), "MZ");
            File.WriteAllText(Path.Combine(root, "launcherDownloadConfig.json"),
                """{"appId":"10003","state":"","bundles":{"HD":{"version":"4.0.0","state":""}}}""");
            return root;
        }

        Assert.Null(await service.FindInstallationAsync(KuroGame.Waves));
        var waves = CreateWaves("Wuthering Waves Game");
        settings.Current.ServerType = GameServerType.Bilibili;
        Assert.Null(await service.FindInstallationAsync(KuroGame.Waves));
        settings.Current.ServerType = GameServerType.Unknown;
        var game = Assert.IsType<OfficialInstalledGame>(await service.FindInstallationAsync(KuroGame.Waves));
        Assert.Equal(waves, game.GameDirectory);
        Assert.Equal(GameServerType.Official, game.Server);
        Assert.Equal("4.0.0", game.InstalledVersion);
        Assert.Equal(0, settings.SaveCount);
        settings.Current.ServerType = GameServerType.Bilibili;
        var linked = service.AssociateDirectory(KuroGame.Waves, game.Server, waves);
        Assert.Equal(OfficialAssociationStatus.Associated, linked.Status);
        Assert.Equal(GameServerType.Official, settings.Current.ServerType);
        Assert.Equal(waves, settings.Current.GameRootDir);
        settings.Current.GameRootDir = Path.Combine(container, "My installation target");
        Assert.Null(await service.FindInstallationAsync(KuroGame.Waves));
        settings.Current.GameRootDir = "";
        settings.Current.WavesGameEnabled = false;
        Assert.Null(await service.FindInstallationAsync(KuroGame.Waves));
        settings.Current.WavesGameEnabled = true;
        CreateWaves("Second copy");
        Assert.Null(await service.FindInstallationAsync(KuroGame.Waves));
        Assert.Empty(settings.Current.GameRootDir);
    }

    private string CreateOfficialLayout()
    {
        var versionDir = Path.Combine(_root, "OfficialContainer", "3.2.0.2");
        Directory.CreateDirectory(Path.Combine(versionDir, "Assets"));
        File.WriteAllText(Path.Combine(versionDir, "launcher.exe"), "MZ");
        File.WriteAllText(Path.Combine(_root, "OfficialContainer", "launcher.exe"), "MZ");
        File.WriteAllText(Path.Combine(versionDir, "Assets", "KRApp.conf"), ToBase64(BuildJson()));

        var pgr = Path.Combine(_root, "OfficialContainer", "Punishing Gray Raven Game");
        Directory.CreateDirectory(pgr);
        File.WriteAllText(Path.Combine(pgr, "PGR.exe"), "MZ");
        File.WriteAllText(Path.Combine(pgr, "launcherDownloadConfig.json"),
            """{"appId":"10012","version":"7.0.0","state":"","bundles":{"default":{"version":"7.0.0","state":"","resourcePacks":["default"]}}}""");
        return versionDir;
    }

    internal static OfficialLauncherBootstrap MakeBootstrap(string? punishConfigUrl = null)
    {
        var reader = new OfficialLauncherConfigReader();
        var b = reader.Decode(ToBase64(BuildJson(punishUrl: punishConfigUrl)))!;
        return b;
    }

    private static string ToBase64(string json) => Convert.ToBase64String(XorBytes(json));

    private static byte[] XorBytes(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        for (var i = 0; i < bytes.Length; i++) bytes[i] ^= 99;
        return bytes;
    }

    private static string BuildJson(string? punishUrl = null) => $$"""
        {"appId":"10003","appKey":"{{AppKey}}","launcherIdentity":"Platform","defaultActiveGameId":"G152",
         "launcherConfigUrl":"https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/app/10003_{{AppKey}}/index.json",
         "games":[
           {"gameId":"G152","resId":"10003","appKey":"{{AppKey}}","serverCode":"official","gameExeName":"Wuthering Waves.exe",
            "gameDirName":"Wuthering Waves Game","defaultBundleName":"HD","packageStatePath":"Client/Saved/LauncherBridge/PackageState.json",
            "configUrl":"https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/10003_{{AppKey}}/G152/official/index.json",
            "backUpConfigUrl":"https://prod-volcdn-gamestarter.kurogame.xyz/launcher/game/10003_{{AppKey}}/G152/official/index.json",
            "keyFileCheckList":["Wuthering Waves.exe"],
            "bundles":[{"name":"HD","displayName":{"zh-Hans":"高清"},"bundleDirName":"Wuthering Waves Game","launchArgs":["-krqlv=hd"]}]},
           {"gameId":"G148","resId":"10012","appKey":"{{AppKey}}","serverCode":"official","gameExeName":"PGR.exe",
            "gameDirName":"Punishing Gray Raven Game","defaultBundleName":"","packageStatePath":"",
            "configUrl":"{{(punishUrl ?? "https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/10003_" + AppKey + "/G148/official/index.json")}}",
            "backUpConfigUrl":"https://prod-volcdn-gamestarter.kurogame.xyz/launcher/game/10003_{{AppKey}}/G148/official/index.json",
            "keyFileCheckList":"PGR.exe","bundles":null}
         ]}
        """;

    private sealed class FakeRegistry : IOfficialLauncherRegistrySource
    {
        public List<string> Dirs { get; } = [];
        public IReadOnlyList<string> ReadRegisteredLauncherDirectories() => Dirs;
    }

    private sealed class FakeProcesses : IOfficialProcessSource
    {
        public IReadOnlyList<string> GetRunningLauncherPaths() => [];
    }

    private sealed class MemorySettings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public int SaveCount { get; private set; }
        public void Save() => SaveCount++;
        public Task SaveAsync(CancellationToken ct = default) { Save(); return Task.CompletedTask; }
        public void Reload() { }
    }

    [Fact]
    public async Task SettingsRoundTrip_EndpointOverrideDefaultsOff_AndPersistsOnlyExplicitChoice()
    {
        var dir = Path.Combine(_root, "settings");
        var s1 = new SettingsService(dir, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        Assert.False(s1.Current.UseOfficialLauncherEndpoints);
        Assert.Equal("", s1.Current.OfficialLauncherDir);
        s1.Current.OfficialLauncherDir = @"C:\OfficialLauncher";
        s1.Current.UseOfficialLauncherEndpoints = true;
        s1.Save();
        var s2 = new SettingsService(dir, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        Assert.True(s2.Current.UseOfficialLauncherEndpoints);
        Assert.Equal(@"C:\OfficialLauncher", s2.Current.OfficialLauncherDir);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task PunishProbe_UsesOfficialOverriddenIndexUrl_WhenCatalogEnabled_AndNotWhenDisabled()
    {
        var versionDir = CreateOfficialLayout();
        var customUrl = "https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/rotated/G148/official/index.json";
        var bootstrap = MakeBootstrap(customUrl) with { SourceDirectory = versionDir };
        var catalog = new OfficialLauncherGameCatalog(GameCatalog.Default);
        var requested = new List<string>();
        using var http = new HttpClient(new StubHandler(requested));
        var probe = new PunishVersionProbe(catalog, new GameManifestLoader(http));
        var presetUrl = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl;
        // 1) 默认关闭：同一个 probe 实例请求内置预设 URL
        await probe.CheckAsync(GameServerType.Official, null, default);
        Assert.Equal(presetUrl, requested[0]);
        // 2) 运行中开启：无需新建 probe，下一次请求立即使用官方覆盖 URL
        catalog.SetOfficialConfiguration(bootstrap, versionDir, true);
        await probe.CheckAsync(GameServerType.Official, null, default);
        Assert.Equal(customUrl, requested[2]);
        Assert.Equal(bootstrap.Games[1].BackUpConfigUrl, requested[3]);
        // 3) 运行中关闭：立即回到内置预设，不残留覆盖状态
        catalog.DisableOfficialConfiguration();
        await probe.CheckAsync(GameServerType.Official, null, default);
        Assert.Equal(presetUrl, requested[4]);
        Assert.Equal(6, requested.Count);
    }

    private sealed class StubHandler(List<string> requested) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            requested.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }
    }
}
