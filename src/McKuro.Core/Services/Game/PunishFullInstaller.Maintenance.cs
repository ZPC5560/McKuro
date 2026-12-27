using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

public sealed class PunishMaintenancePlan
{
    internal PunishMaintenancePlan(string root, bool preload, PunishRelease release, List<GameFileEntry> needed,
        List<GameFileEntry> transfers, long available)
    {
        Root = root;
        Preload = preload;
        Release = release;
        Needed = needed;
        Transfers = transfers;
        AvailableBytes = available;
    }

    internal PunishRelease Release { get; }
    internal List<GameFileEntry> Needed { get; }
    internal List<GameFileEntry> Transfers { get; }
    public string Root { get; }
    public bool Preload { get; }
    public string Version => Release.Version;
    public GameServerType Server => Release.Channel.ServerType;
    public int FileCount => Needed.Count;
    public long DownloadBytes => Transfers.Sum(f => f.Size);
    public long RequiredBytes => Transfers.Count == 0 ? 0 : checked(DownloadBytes + (64L << 20) + Transfers.Count * 4096L);
    public long AvailableBytes { get; }
    public bool HasSpace => RequiredBytes <= AvailableBytes;
}

public sealed partial class PunishFullInstaller
{
    // 预载、正式版修复及另存副本共用按渠道和版本隔离的散文件缓存。
    private static string CacheRoot(string root, PunishRelease release) =>
        Path.Combine(root, ".McKuro-PGR-cache", release.Channel.ResId, release.Version);

    private static string CheckedFile(string root, GameFileEntry file)
    {
        var path = GameFilePath.CombineUnderRoot(root, file.Path);
        for (var parent = new FileInfo(path).Directory; parent is not null; parent = parent.Parent)
            PunishUpdatePlanner.CheckEntry(parent);
        PunishUpdatePlanner.CheckEntry(new FileInfo(path));
        return path;
    }

    private void CheckMaintenanceRoot(GameServerType server, string root)
    {
        var profile = settings.Current.Punish;
        if (profile.ServerType != server || profile.GameRootDir != root || !Path.IsPathFullyQualified(root))
            throw new InvalidDataException("战双渠道或目录已变化");
        CheckLocation(root, installServer: server);
        PunishUpdatePlanner.CheckRoot(root);
    }

    public async Task<PunishMaintenancePlan> PrepareMaintenanceAsync(GameServerType server, string root,
        string version, bool preload, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        CheckMaintenanceRoot(server, root);
        var release = await probe.LoadMaintenanceReleaseAsync(server, root, version, preload, ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            foreach (var file in release.Manifest.Files)
            {
                ct.ThrowIfCancellationRequested();
                CheckedFile(root, file);
            }
            var diff = verifier.ComputeDiffCore(release.Manifest, root, null,
                progress is null ? null : new VerificationProgress(progress), ct, null, false, null, requireWholeFileMd5: true);
            var cache = CacheRoot(root, release);
            var transfers = new List<GameFileEntry>();
            foreach (var file in diff.ToDownload)
            {
                ct.ThrowIfCancellationRequested();
                if (!FileDownloader.VerifyLocalFile(CheckedFile(cache, file), file)) transfers.Add(file);
            }
            return new PunishMaintenancePlan(root, preload, release, diff.ToDownload, transfers, AvailableSpace(root));
        }, ct).ConfigureAwait(false);
    }

    public void SetMaintenancePaused(bool paused)
    {
        if (paused) downloads.Pause();
        else downloads.Resume();
    }

    public async Task RunMaintenanceAsync(PunishMaintenancePlan plan, IProgress<DownloadProgress>? progress,
        Func<bool> gameRunning, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _installing, 1) != 0) throw new InvalidOperationException("战双安装正在执行");
        try
        {
            async Task RecheckAsync()
            {
                await probe.CheckMaintenanceIndexAsync(plan, ct).ConfigureAwait(false);
                CheckMaintenanceRoot(plan.Server, plan.Root);
            }

            void RequireGameClosed()
            {
                if (gameRunning())
                    throw new InvalidOperationException(CoreStrings.T("Launcher.Punish.CloseGame", "请先退出战双再修复"));
            }

            CheckMaintenanceRoot(plan.Server, plan.Root);
            await RecheckAsync().ConfigureAwait(false);
            if (!plan.Preload) RequireGameClosed();
            if (InstallSpace.Describe(plan.RequiredBytes, AvailableSpace(plan.Root)) is { } error) throw new IOException(error);
            var cache = CacheRoot(plan.Root, plan.Release);
            foreach (var file in plan.Transfers)
            {
                ct.ThrowIfCancellationRequested();
                PunishUpdatePlanner.CheckEntry(new FileInfo(CheckedFile(cache, file) + ".part"));
            }
            await DownloadAsync(plan.Transfers, cache, progress, ct).ConfigureAwait(false);
            await Task.Run(async () =>
            {
                for (var i = 0; i < plan.Needed.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var file = plan.Needed[i];
                    if (!FileDownloader.VerifyLocalFile(CheckedFile(cache, file), file))
                        throw new InvalidDataException("战双缓存复检失败，请重试");
                    if (i % 100 == 0) Report(progress, "Core.Punish.VerifyCache", "正在复检缓存 {0}/{1}…", i, plan.FileCount);
                }
                if (plan.Preload) return;
                await RecheckAsync().ConfigureAwait(false);
                foreach (var file in plan.Needed) CheckedFile(plan.Root, file);
                // 全部文件先通过复检；开始逐文件原子替换后不在中途响应取消。
                ct.ThrowIfCancellationRequested();
                RequireGameClosed();
                var (count, failures) = verifier.InstallFilesFromStaging(cache, plan.Root, plan.Needed);
                if (count != plan.FileCount) throw new IOException(failures.Count > 0 ? failures[0] : "修复文件不完整");
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            downloads.Resume();
            Volatile.Write(ref _installing, 0);
        }
    }
}
