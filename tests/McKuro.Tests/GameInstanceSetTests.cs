using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Examples;
using McKuro.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

public sealed class GameInstanceSetTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("McKuro-runtimes-");

    public void Dispose() => _dir.Delete(recursive: true);

    private sealed record OtherModule(string Key, GameProfile Profile) : IGameModule;

    [Fact]
    public void SameExecutableName_RequiresDistinctInstallDirectories()
    {
        var services = new ServiceCollection();
        AppServices.RegisterCore(services, _dir.FullName, NullLoggerFactory.Instance, _dir.FullName);
        var first = new NextGameModule();
        var second = new OtherModule("Other", first.Profile with { Game = (KuroGame)52, GameIdentity = "Other" });
        services.AddSingleton<IGameModule>(first);
        services.AddSingleton<IGameModule>(second);
        using var provider = services.BuildServiceProvider();
        var games = provider.GetRequiredService<GameInstanceSet>();
        var a = games.Get(first.Profile.Game);
        var b = games.Get(second.Profile.Game);
        foreach (var runtime in new[] { a, b })
        {
            var root = _dir.CreateSubdirectory(runtime.Module.Key).FullName;
            runtime.ProfileSettings.GameRootDir = root;
            File.WriteAllText(Path.Combine(root, runtime.Paths.GameExeName), "fixture");
        }
        Assert.True(a.Paths.IsGameInstalled);
        Assert.True(b.Paths.IsGameInstalled);

        b.ProfileSettings.GameRootDir = Path.Combine(a.ProfileSettings.GameRootDir, ".");
        Assert.Null(a.Paths.GameRootDir);
        Assert.Null(b.Paths.GameRootDir);
        b.ProfileSettings.GameRootDir = "";
        Assert.True(a.Paths.IsGameInstalled);
    }

    [Fact]
    public void ProductionContainer_IsolatesPathsAndPauseStateAcrossReloads()
    {
        using var services = (ServiceProvider)AppServices.BuildForTesting(_dir.FullName);
        var games = services.GetRequiredService<GameInstanceSet>();
        var settings = services.GetRequiredService<ISettingsService>();
        settings.Current.GameRootDir = "waves";
        settings.Current.ForGame(KuroGame.Punish).GameRootDir = "pgr";
        settings.Save();
        settings.Current.GameRootDir = "changed";
        settings.Current.ForGame(KuroGame.Punish).ServerType = GameServerType.Tw;
        Assert.Equal("changed", games.Waves.Paths.GameRootDir);
        Assert.Null(games.Punish.Paths.RootExePath);
        settings.Reload();
        Assert.Equal(Path.Combine("waves", "Wuthering Waves.exe"), games.Waves.Paths.RootExePath);
        Assert.Equal(Path.Combine("pgr", "PGR.exe"), games.Punish.Paths.RootExePath);
        Assert.Same(games.Punish.Paths.Profile, services.GetRequiredService<PunishVersionProbe>().Profile);
        Assert.Same(games.Waves.Paths, services.GetRequiredService<GamePathResolver>());
        Assert.Same(games.Waves.Loader, services.GetRequiredService<GameManifestLoader>());
        Assert.Same(games.Waves.Downloader, services.GetRequiredService<DownloadEngine>());
        Assert.NotSame(games.Waves.Loader, games.Punish.Loader);
        games.Waves.Downloader.Pause();
        Assert.True(games.Waves.Downloader.IsPaused);
        Assert.False(games.Punish.Downloader.IsPaused);
    }

    [Fact]
    public async Task ManuallyPastedPunishDirectory_CannotBeUsedForWavesInstallation()
    {
        using var services = (ServiceProvider)AppServices.BuildForTesting(_dir.FullName);
        var root = _dir.CreateSubdirectory("pgr");
        File.WriteAllText(Path.Combine(root.FullName, "PGR.exe"), "fixture");
        var settings = services.GetRequiredService<ISettingsService>().Current;
        settings.GameRootDir = root.FullName;
        settings.ForGame(KuroGame.Punish).GameRootDir = root.FullName;
        var games = services.GetRequiredService<GameInstanceSet>();
        Assert.True(games.Punish.Paths.IsGameInstalled);
        Assert.Null(games.Waves.Paths.GameRootDir);
        // 真实更新器会初始化数据库。仅释放当前夹具的连接池，以便在 Windows 删除临时目录。
        var db = services.GetRequiredService<McKuro.Core.Infrastructure.AppDatabase>();
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(db.Connection);
        Assert.False((await services.GetRequiredService<IGameUpdater>().InstallAsync(GameServerType.Official)).Success);
        Assert.Equal("PGR.exe", Assert.Single(root.EnumerateFileSystemInfos()).Name);
        Assert.Equal(root.FullName, settings.GameRootDir);
    }

    [Fact]
    public void ProductionContainer_BlocksWavesPathsInsideAnUnfinishedPunishInstall()
    {
        using var services = (ServiceProvider)AppServices.BuildForTesting(_dir.FullName);
        var games = services.GetRequiredService<GameInstanceSet>();
        var settings = services.GetRequiredService<ISettingsService>().Current;
        var cache = _dir.CreateSubdirectory(".McKuro-PGR");
        var files = cache.CreateSubdirectory("files");
        foreach (var root in new[] { _dir.FullName, cache.FullName, files.FullName })
        {
            settings.GameRootDir = root;
            Assert.Null(games.Waves.Paths.GameRootDir);
        }
        var installer = services.GetRequiredService<PunishFullInstaller>();
        Assert.Same(installer, services.GetRequiredService<PunishFullInstaller>());
        Assert.Empty(files.EnumerateFileSystemInfos());
    }

    [Fact]
    public void PunishProfile_CannotConstructWavesWriters()
    {
        using var services = (ServiceProvider)AppServices.BuildForTesting(_dir.FullName);
        var game = services.GetRequiredService<GameInstanceSet>().Punish;
        var installer = services.GetRequiredService<UpdateInstaller>();
        Assert.Throws<NotSupportedException>(() => new GameUpdater(game.Loader, game.Downloader, installer, game.Paths, _dir.FullName));
        Assert.Throws<NotSupportedException>(() => new ResourceLevelService(game.Loader, game.Downloader, game.Paths));
        Assert.Throws<NotSupportedException>(() => new OfficialLauncherRecordService(game.Paths, game.Loader));
    }
}
