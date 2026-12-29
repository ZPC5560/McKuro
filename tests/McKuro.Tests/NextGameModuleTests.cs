using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Examples;
using McKuro.Services;
using McKuro.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

/// <summary>可执行的第三款游戏接入示例。测试专用编号，不注册到正式启动器。</summary>
public sealed class NextGameModuleTests
{
    private const KuroGame Next = NextGameModule.Id;
    private sealed record TestModule(string Key, GameProfile Profile) : IGameModule;

    [Fact]
    public void ThirdModule_KeepsItsOwnPathReaderAndDownloadState()
    {
        var dir = Directory.CreateTempSubdirectory("mckuro-next-game-");
        try
        {
            var services = new ServiceCollection();
            AppServices.RegisterCore(services, dir.FullName, NullLoggerFactory.Instance, dir.FullName);
            services.AddSingleton<IGameModule>(new NextGameModule());
            using var provider = services.BuildServiceProvider();
            var settings = provider.GetRequiredService<ISettingsService>();
            var catalog = provider.GetRequiredService<IGameCatalog>();
            var games = provider.GetRequiredService<GameInstanceSet>();
            var next = games.Get(Next);
            var root = dir.CreateSubdirectory("example").FullName;
            File.WriteAllText(Path.Combine(root, "Example.exe"), "fixture");

            next.Module.GetSettings(settings.Current).GameRootDir = root;
            next.Downloader.Pause();
            Assert.Equal(new[] { KuroGame.Waves, KuroGame.Punish, Next }, catalog.Games.Select(p => p.Game));
            Assert.True(games.IsEnabled(Next, settings.Current));
            Assert.Same(games.Waves.Paths, provider.GetRequiredService<GamePathResolver>());
            Assert.Same(games.Waves.Downloader, provider.GetRequiredService<DownloadEngine>());
            Assert.Equal(Next, games.FindGame("example"));
            Assert.Null(games.FindGame("42"));
            Assert.IsAssignableFrom<IGameLauncher>(next.Module);
            var pages = next.Module.CreatePages(next).ToList();
            Assert.Equal(NavigationKeys.Account, Assert.Single(pages).Key);
            Assert.DoesNotContain(pages, page => page.Key == NavigationKeys.Gacha);
            Assert.Throws<NotSupportedException>(() => catalog.ResolveChannel(Next, GameServerType.Official));
            Assert.Throws<NotSupportedException>(() => games.Get((KuroGame)99));
            Assert.Throws<NotSupportedException>(() => GameCatalog.Default.Get(Next));

            foreach (var game in new[] { KuroGame.Waves, KuroGame.Punish })
            {
                settings.Current.SelectedGame = (int)game;
                var other = games.Get(game);
                Assert.NotSame(other.Loader, next.Loader);
                Assert.NotSame(other.Downloader, next.Downloader);
                Assert.False(other.Downloader.IsPaused);
                Assert.True(next.Downloader.IsPaused);
                Assert.True(next.Paths.IsGameInstalled);
                Assert.Null(next.Paths.ClientLogPath);
                Assert.Null(next.Paths.LocalStorageDbPath);
                Assert.NotSame(next.Module.GetSettings(settings.Current), other.Module.GetSettings(settings.Current));
                other.Module.GetSettings(settings.Current).GameRootDir = root;
                Assert.Null(other.Paths.GameRootDir);
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReloadAndRemoveModule_KeepItsDirectoryAccountsAndSelectionIsolated()
    {
        var dir = Directory.CreateTempSubdirectory("mckuro-module-settings-");
        try
        {
            var services = new ServiceCollection();
            AppServices.RegisterCore(services, dir.FullName, NullLoggerFactory.Instance, dir.FullName);
            services.AddSingleton<IGameModule>(new NextGameModule());
            using var provider = services.BuildServiceProvider();
            var games = provider.GetRequiredService<GameInstanceSet>();
            var store = provider.GetRequiredService<ISettingsService>();
            var module = games.Get(Next);
            var path = dir.CreateSubdirectory("module").FullName;
            module.ProfileSettings.GameRootDir = path;
            module.ProfileSettings.StartGameArguments = "--test";
            store.Current.SelectedGame = (int)Next;
            games.Waves.Accounts.AddOrUpdate(new() { UserId = "123", Token = "waves", DeviceId = "w", IsTokenLogin = true });
            module.Accounts.AddOrUpdate(new() { UserId = "123", Token = "module", DeviceId = "m", IsTokenLogin = true });
            Assert.False(module.Accounts.CanShare);
            Assert.Null(module.Accounts.OtherAccount);
            Assert.Equal("waves", games.Waves.Accounts.Current!.Token);
            Assert.Equal("waves", store.Current.KujiequToken);
            Assert.Empty(games.Punish.Accounts.GetAccounts());
            store.Current.WavesGameEnabled = store.Current.PunishGameEnabled = false;
            store.Save();
            store.Reload();
            Assert.Equal((int)Next, store.Current.SelectedGame);
            Assert.False(store.Current.WavesGameEnabled);
            Assert.False(store.Current.PunishGameEnabled);
            Assert.Equal(path, module.Paths.GameRootDir);
            Assert.Equal("--test", module.ProfileSettings.StartGameArguments);
            Assert.Equal("module", module.Accounts.Current!.Token);
            Assert.Equal(Next, games.Registry.ParseGame([games.Registry.Argument(Next)]));
            Assert.Null(games.Registry.ParseGame(["--game=example", "--game=waves"]));

            var withoutModule = new SettingsService(dir.FullName);
            Assert.Equal((int)KuroGame.Waves, withoutModule.Current.SelectedGame);
            Assert.Throws<ArgumentOutOfRangeException>(() => withoutModule.Current.ForGame(Next));
            withoutModule.Save();
            store.Reload();
            Assert.Equal(path, module.Paths.GameRootDir);
            Assert.Equal("module", module.Accounts.Current!.Token);
            module.Accounts.Remove("123");
            Assert.Null(module.Accounts.Current);
            Assert.Equal("waves", games.Waves.Accounts.Current!.Token);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RemovedChannels_ClearTheServerInTheLaunchRequest()
    {
        var dir = Directory.CreateTempSubdirectory("mckuro-module-channels-");
        try
        {
            var module = new NextGameModule();
            var oldProfile = module.Profile with { Channels = GameCatalog.Default.Get(KuroGame.Waves).Channels };
            var oldStore = new SettingsService(dir.FullName, catalog: new GameCatalog([.. GameCatalog.Default.Games, oldProfile]));
            var root = dir.CreateSubdirectory("module").FullName;
            var exe = Path.Combine(root, oldProfile.ExeName);
            File.WriteAllText(exe, "fixture");
            oldStore.Current.SelectedGame = (int)Next;
            oldStore.Current.ForGame(Next).GameRootDir = root;
            oldStore.Current.ForGame(Next).ServerType = GameServerType.Global;
            oldStore.Save();

            var services = new ServiceCollection();
            AppServices.RegisterCore(services, dir.FullName, NullLoggerFactory.Instance, dir.FullName);
            services.AddSingleton<IGameModule>(module);
            using var provider = services.BuildServiceProvider();
            var runtime = provider.GetRequiredService<GameInstanceSet>().Get(Next);
            GameLaunchRequest? launched = null;
            module.LaunchAsyncHandler = request => { launched = request; return Task.CompletedTask; };
            var launcher = new ModuleLauncherViewModel(runtime, module);
            launcher.SetPageActive(true);
            await launcher.LaunchCommand.ExecuteAsync(null);
            Assert.Equal(new GameLaunchRequest(Next, exe, root, GameServerType.Unknown, ""), launched);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void DuplicatePersistentId_IsRejectedBeforeAnyRuntimeStarts()
    {
        var module = new NextGameModule();
        var profile = module.Profile;
        Assert.Throws<ArgumentException>(() => new GameCatalog([profile, profile]));
        Assert.Throws<ArgumentException>(() => new GameRegistry([module, new TestModule("Other", profile)]));
        Assert.Throws<ArgumentException>(() => new GameRegistry([module,
            new TestModule("eXAmPLE", profile with { Game = (KuroGame)43, ExeName = "Other.exe" })]));
    }

    [Theory]
    [InlineData("other game", "Other.exe")]
    [InlineData("Example", "")]
    [InlineData("Example", "../Other.exe")]
    [InlineData("Example", @"C:\Other.exe")]
    public void InvalidCommandOrExecutable_IsRejectedAtRegistration(string key, string exe)
    {
        var profile = new NextGameModule().Profile with { ExeName = exe };
        Assert.Throws<ArgumentException>(() => new GameRegistry([new TestModule(key, profile)]));
    }
}
