using McKuro.Core.Infrastructure;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;

namespace McKuro.Services;

/// <summary>
/// 注册表决定游戏身份。切换页面只切换使用者，不重定向已经在运行的路径委托、暂停门或清单读取器。
/// 连接池可以共享，但每个游戏有独立的下载状态。战双不使用鸣潮更新器。
/// </summary>
internal sealed class GameInstanceSet
{
    internal sealed record Runtime(IGameModule Module, GamePathResolver Paths, GameManifestLoader Loader,
        DownloadEngine Downloader, ISettingsService Settings, KuroAccountService Accounts)
    {
        public KuroGame Game => Module.Profile.Game;
        public GameSettings ProfileSettings => Module.GetSettings(Settings.Current);
    }

    private readonly Dictionary<KuroGame, Runtime> _games = [];
    public GameRegistry Registry { get; }

    public Runtime Waves => Get(KuroGame.Waves);
    public Runtime Punish => Get(KuroGame.Punish);
    public Runtime Get(KuroGame game) => _games.TryGetValue(game, out var runtime)
        ? runtime : throw new NotSupportedException($"游戏未注册: {game}");

    public bool IsEnabled(KuroGame game, AppSettings settings)
        => Registry.IsEnabled(game, settings);

    public KuroGame? FindGame(string? key)
        => Registry.FindGame(key);

    public GameInstanceSet(GameRegistry registry, IGameCatalog catalog, ISettingsService settings, KuroAccountService accounts, HttpClient metadata,
        GameDownloadHttpClient downloads, ILoggerFactory logs)
    {
        Registry = registry;
        foreach (var module in registry.Modules)
        {
            var game = module.Profile.Game;
            var paths = new GamePathResolver(catalog.Get(game), () => ResolveRoot(module));
            var loader = new GameManifestLoader(metadata, logs.CreateLogger<GameManifestLoader>());
            var engine = new DownloadEngine(downloads.Client, settings.Current.DownloadConcurrency,
                logs.CreateLogger<DownloadEngine>());
            engine.SetSpeedLimit((long)settings.Current.LimitSpeedMbps * 1024 * 1024);
            _games.Add(game, new Runtime(module, paths, loader, engine, settings, accounts.ForManagement(game)));
        }

        string? ResolveRoot(IGameModule module)
        {
            var root = module.GetSettings(settings.Current).GameRootDir;
            return CanUseRoot(module.Profile, root) ? root : null;
        }
    }

    // 目录选择器与手填路径共用归属判断。程序同名时，只有配置指向同一目录才冲突。
    internal bool CanUseRoot(GameProfile profile, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        foreach (var other in _games.Values)
        {
            if (other.Game == profile.Game) continue;
            if (other.Paths.GameExeName.Equals(profile.ExeName, ArchivePathGuard.PathComparison))
            {
                var otherRoot = other.ProfileSettings.GameRootDir;
                if (!string.IsNullOrWhiteSpace(otherRoot)
                    && ArchivePathGuard.PrefixOf(root).Equals(ArchivePathGuard.PrefixOf(otherRoot), ArchivePathGuard.PathComparison))
                    return false;
            }
            else if (File.Exists(Path.Combine(root, other.Paths.GameExeName))) return false;
        }
        return profile.Game == KuroGame.Punish
            || (!Directory.Exists(Path.Combine(root, ".McKuro-PGR"))
                && !root.Split('/', '\\').Contains(".McKuro-PGR", StringComparer.OrdinalIgnoreCase));
    }
}
