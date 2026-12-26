using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;

namespace McKuro.Services;

/// <summary>
/// 注册表决定游戏身份。切换页面只切换使用者，不重定向已经在运行的路径委托、暂停门或清单读取器。
/// 连接池可以共享，但每个游戏有独立的下载状态。战双不使用鸣潮更新器。
/// </summary>
internal sealed class GameInstanceSet
{
    internal sealed record Runtime(GamePathResolver Paths, GameManifestLoader Loader, DownloadEngine Downloader);

    public Runtime Waves { get; }
    public Runtime Punish { get; }

    public GameInstanceSet(IGameCatalog catalog, ISettingsService settings, HttpClient metadata,
        GameDownloadHttpClient downloads, ILoggerFactory logs)
    {
        var punishExe = catalog.Get(KuroGame.Punish).ExeName;
        Waves = Create(KuroGame.Waves);
        Punish = Create(KuroGame.Punish);

        string? ResolveRoot(KuroGame game)
        {
            var root = settings.Current.ForGame(game).GameRootDir;
            // 旧版允许在设置中手填目录，绕过目录选择器。不能把已有战双目录当成待安装的鸣潮。
            if (game == KuroGame.Waves && !string.IsNullOrWhiteSpace(root)
                && (File.Exists(Path.Combine(root, punishExe)) || Directory.Exists(Path.Combine(root, ".McKuro-PGR"))
                    || root.Split('/', '\\').Contains(".McKuro-PGR", StringComparer.OrdinalIgnoreCase)))
            {
                return null;
            }
            return root;
        }

        Runtime Create(KuroGame game)
        {
            var paths = new GamePathResolver(catalog.Get(game), () => ResolveRoot(game));
            var loader = new GameManifestLoader(metadata, logs.CreateLogger<GameManifestLoader>());
            var engine = new DownloadEngine(downloads.Client, settings.Current.DownloadConcurrency,
                logs.CreateLogger<DownloadEngine>());
            engine.SetSpeedLimit((long)settings.Current.LimitSpeedMbps * 1024 * 1024);
            return new Runtime(paths, loader, engine);
        }
    }
}
