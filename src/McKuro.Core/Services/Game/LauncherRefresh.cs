using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>一次启动页刷新共享的只读清单。只由本轮调用持有,不跨导航、手动检查或安装。</summary>
public sealed class LauncherRefresh(GameServerType serverType)
{
    public GameServerType ServerType { get; } = serverType;

    // 只有同一来源且取消范围一致的读取才能合并。索引和清单分别复用,画质面板不必等分包下载。
    private readonly Dictionary<(GameManifestLoader, string, CancellationToken), Task<KuroResourcePackIndex?>> _indexes = [];
    private readonly Dictionary<(GameManifestLoader, string, string, CancellationToken), Task<ManifestLoadResult?>> _manifests = [];

    internal Task<KuroResourcePackIndex?> IndexAsync(GameManifestLoader loader, string url, CancellationToken ct) =>
        Share(_indexes, (loader, url, ct), () => loader.LoadResourcePackIndexAsync(url, ct), ct);

    internal Task<ManifestLoadResult?> ManifestAsync(GameManifestLoader loader, string url, string bundle, CancellationToken ct) =>
        Share(_manifests, (loader, url, bundle, ct), () => loader.LoadResourcePackManifestCoreAsync(url, bundle, this, ct), ct);

    private static Task<T?> Share<TKey, T>(Dictionary<TKey, Task<T?>> requests, TKey key, Func<Task<T?>> start, CancellationToken ct)
        where TKey : notnull where T : class
    {
        ct.ThrowIfCancellationRequested();
        lock (requests)
        {
            // 失败或没有取得清单时允许同一轮后续调用重试,不影响正在等待的其它消费者。
            if (requests.TryGetValue(key, out var task)
                && (!task.IsCompleted || (task.IsCompletedSuccessfully && task.Result is not null)))
            {
                return task;
            }
            return requests[key] = start();
        }
    }
}
