using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;

namespace McKuro.Core.Services.Game;

public sealed class PunishMaintenancePlan
{
    internal PunishMaintenancePlan(string root, bool preload, PunishRelease release, List<GameFileEntry> needed,
        List<GameFileEntry> transfers, long available, HashSet<string> skipPaths, bool deleteSkipped,
        int skippedCount, List<GameFileEntry> toDelete)
    {
        Root = root;
        Preload = preload;
        Release = release;
        Needed = needed;
        Transfers = transfers;
        AvailableBytes = available;
        SkipPaths = skipPaths;
        DeleteSkipped = deleteSkipped;
        SkippedCount = skippedCount;
        ToDelete = toDelete;
    }

    internal PunishRelease Release { get; }
    internal List<GameFileEntry> Needed { get; }
    internal List<GameFileEntry> Transfers { get; }
    public string Root { get; }
    public bool Preload { get; }
    public string Version => Release.Version;
    public GameServerType Server => Release.Channel.ServerType;
    internal HashSet<string> SkipPaths { get; }
    internal bool DeleteSkipped { get; }
    internal List<GameFileEntry> ToDelete { get; }
    public IEnumerable<string> DeletionPaths => ToDelete.Select(file => file.Path);
    public int SkippedCount { get; }
    public int FileCount => Needed.Count + ToDelete.Count;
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

    private HashSet<string> RepairSkipPaths() =>
        new(settings.Current.Punish.SkipVerifyFiles.Where(PunishGameSettings.CanSkipRepairFile), StringComparer.OrdinalIgnoreCase);

    public async Task<PunishMaintenancePlan> PrepareMaintenanceAsync(GameServerType server, string root,
        string version, bool preload, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        CheckMaintenanceRoot(server, root);
        var skipPaths = preload ? new HashSet<string>() : RepairSkipPaths();
        var deleteSkipped = !preload && settings.Current.Punish.AutoSkipVerifyDelete;
        var release = await probe.LoadMaintenanceReleaseAsync(server, root, version, preload, ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var toDelete = new List<GameFileEntry>();
            var skipped = 0;
            foreach (var file in release.Manifest.Files)
            {
                ct.ThrowIfCancellationRequested();
                var local = CheckedFile(root, file);
                if (!skipPaths.Contains(file.Path)) continue;
                skipped++;
                if (deleteSkipped && File.Exists(local)) toDelete.Add(file);
            }
            var diff = verifier.ComputeDiffCore(release.Manifest, root, skipPaths,
                progress is null ? null : new VerificationProgress(progress), ct, null, false, null, requireWholeFileMd5: true);
            var cache = CacheRoot(root, release);
            var transfers = new List<GameFileEntry>();
            foreach (var file in diff.ToDownload)
            {
                ct.ThrowIfCancellationRequested();
                if (!FileDownloader.VerifyLocalFile(CheckedFile(cache, file), file)) transfers.Add(file);
            }
            return new PunishMaintenancePlan(root, preload, release, diff.ToDownload, transfers, AvailableSpace(root),
                skipPaths, deleteSkipped, skipped, toDelete);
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
                if (!plan.Preload && (plan.DeleteSkipped != settings.Current.Punish.AutoSkipVerifyDelete
                    || !plan.SkipPaths.SetEquals(RepairSkipPaths())))
                    throw new InvalidOperationException(CoreStrings.T("Launcher.Punish.RepairChanged", "修复设置已改变，请重新检查"));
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
                    if (i % 100 == 0) Report(progress, "Core.Punish.VerifyCache", "正在复检缓存 {0}/{1}…", i, plan.Needed.Count);
                }
                if (plan.Preload) return;
                await RecheckAsync().ConfigureAwait(false);
                foreach (var file in plan.Needed) CheckedFile(plan.Root, file);
                // 全部文件先通过复检；开始逐文件原子替换后不在中途响应取消。
                ct.ThrowIfCancellationRequested();
                RequireGameClosed();
                var (count, failures) = verifier.InstallFilesFromStaging(cache, plan.Root, plan.Needed);
                if (count != plan.Needed.Count) throw new IOException(failures.Count > 0 ? failures[0] : "修复文件不完整");
                foreach (var file in plan.ToDelete)
                {
                    ct.ThrowIfCancellationRequested();
                    RequireGameClosed();
                    File.Delete(CheckedFile(plan.Root, file));
                }
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            downloads.Resume();
            Volatile.Write(ref _installing, 0);
        }
    }
}
