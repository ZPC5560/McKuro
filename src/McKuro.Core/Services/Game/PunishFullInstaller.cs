using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;

namespace McKuro.Core.Services.Game;

/// <summary>只读预检结果。确认时重新取索引并核对身份，不接受调用者构造的文件清单。</summary>
public sealed class PunishInstallPlan
{
    internal PunishInstallPlan(string parent, PunishRelease release, PunishInstallTarget target,
        long downloadBytes, long requiredBytes, long availableBytes, int looseFiles,
        int requiredArchives = 0, int fallbackPackages = 0, IReadOnlySet<string>? approvedDownloads = null)
    {
        Parent = parent;
        FinalRoot = target.FinalRoot;
        Server = release.Channel.ServerType;
        Version = release.Version;
        IndexMd5 = release.IndexMd5;
        ZipIndexMd5 = release.InstallZip?.IndexFileMd5;
        TotalArchives = release.InstallZip?.ZipPackages.Count ?? 0;
        RequiredArchives = requiredArchives;
        FallbackPackages = fallbackPackages;
        LooseFiles = looseFiles;
        ApprovedDownloads = approvedDownloads;
        FileCount = release.Manifest.Files.Count;
        TotalBytes = release.Manifest.Files.Sum(f => f.Size);
        DownloadBytes = downloadBytes;
        RequiredBytes = requiredBytes;
        AvailableBytes = availableBytes;
    }

    internal string Parent { get; }
    internal string IndexMd5 { get; }
    internal string? ZipIndexMd5 { get; }
    internal IReadOnlySet<string>? ApprovedDownloads { get; }
    public GameServerType Server { get; }
    public string FinalRoot { get; }
    public string Version { get; }
    public int FileCount { get; }
    public int TotalArchives { get; }
    /// <summary>需解压的包数，包含已校验的缓存包，不含回退。</summary>
    public int RequiredArchives { get; }
    public int FallbackPackages { get; }
    public int LooseFiles { get; }
    public long TotalBytes { get; }
    /// <summary>待补文件的总大小，是网络用量的估计上限，不把未校验的分片视为已完成。</summary>
    public long DownloadBytes { get; }
    public long RequiredBytes { get; }
    public long AvailableBytes { get; }
    public bool HasSpace => AvailableBytes >= RequiredBytes;
}

/// <summary>
/// 仅向独立目录发布完整新版（整包新装或从旧版另存）。不修改原目录或官方启动器的任何记录。
/// </summary>
public sealed partial class PunishFullInstaller(PunishVersionProbe probe, DownloadEngine downloads, UpdateInstaller verifier,
    ISettingsService settings)
{
    private int _installing;
    internal Func<string, long> AvailableSpace { get; init; } = InstallSpace.Available;

    private void CheckLocation(string parent, string? source = null, GameServerType? installServer = null)
    {
        if (!Path.IsPathFullyQualified(parent)) throw new InvalidDataException("必须选择绝对路径");
        var current = settings.Current;
        var target = ArchivePathGuard.PrefixOf(parent);
        // 全新安装允许复用当前渠道预选的父目录。空目录/私有断点仍由 PunishInstallTarget 逐次核验。
        var linked = current.Punish.ChannelDirectories
            .Where(pair => pair.Key != installServer || string.IsNullOrWhiteSpace(pair.Value)
                || !target.Equals(ArchivePathGuard.PrefixOf(pair.Value), ArchivePathGuard.PathComparison))
            .Select(pair => pair.Value);
        foreach (var root in linked.Append(current.GameRootDir).Append(source))
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            var game = ArchivePathGuard.PrefixOf(root);
            if (target.StartsWith(game, ArchivePathGuard.PathComparison) || game.StartsWith(target, ArchivePathGuard.PathComparison))
                throw new InvalidDataException("战双安装位置不能与已关联的游戏目录重叠");
        }
    }

    private async Task<(PunishRelease Release, PunishInstallTarget Target)> InspectInstallAsync(
        GameServerType server, string parent, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        CheckLocation(parent, installServer: server);
        var resumeLoose = await Task.Run(() => PunishInstallTarget.IsLooseResume(parent), ct).ConfigureAwait(false);
        var release = await probe.LoadFullReleaseAsync(server, ct, includeZip: !resumeLoose).ConfigureAwait(false);
        var target = PunishInstallTarget.Inspect(parent, release, ct);
        if (resumeLoose && !target.HasCache) throw new InvalidDataException("原散件断点已丢失，请重新预检");
        return (release, target);
    }

    public async Task<PunishInstallPlan> PrepareAsync(GameServerType server, string parent, CancellationToken ct = default,
        IProgress<DownloadProgress>? progress = null)
    {
        var (release, target) = await InspectInstallAsync(server, parent, ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var diff = Scan(target, release, progress, ct);
            return Measure(parent, release, target, diff, ct).Plan;
        }, ct).ConfigureAwait(false);
    }

    public async Task InstallAsync(PunishInstallPlan plan, IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!plan.HasSpace) throw new IOException(InstallSpace.Describe(plan.RequiredBytes, plan.AvailableBytes));
        if (Interlocked.Exchange(ref _installing, 1) != 0) throw new InvalidOperationException("战双安装正在执行");
        try
        {
            var (release, target) = await InspectInstallAsync(plan.Server, plan.Parent, ct).ConfigureAwait(false);
            if (release.Version != plan.Version || !string.Equals(release.IndexMd5, plan.IndexMd5, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(release.InstallZip?.IndexFileMd5, plan.ZipIndexMd5, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("正式清单已变更，请重新预检");

            await Task.Run(async () =>
            {
                if (target.FinalRoot != plan.FinalRoot) throw new InvalidDataException("目标目录已变更");
                CheckLocation(plan.Parent, installServer: plan.Server);
                if (InstallSpace.Describe(plan.RequiredBytes, AvailableSpace(plan.Parent)) is { } error) throw new IOException(error);
                ct.ThrowIfCancellationRequested();
                using var lease = target.Begin(ct);
                var diff = Scan(target, release, progress, ct);
                var (current, work) = Measure(plan.Parent, release, target, diff, ct);
                if (!current.HasSpace) throw new IOException(InstallSpace.Describe(current.RequiredBytes, current.AvailableBytes));
                if (current.DownloadBytes > plan.DownloadBytes || current.FallbackPackages > plan.FallbackPackages
                    || work is not null && (current.RequiredBytes > plan.RequiredBytes
                        || plan.ApprovedDownloads?.IsSupersetOf(work.Downloads) != true))
                    throw new InvalidDataException("下载内容或断点已变更，请重新预检");
                if (diff.HasChanges)
                {
                    if (work is not null)
                    {
                        var overall = progress is null ? null : new ZipProgress(progress, work);
                        await ApplyPackagesAsync(target, work, null, null, overall, ct).ConfigureAwait(false);
                        await DownloadStagedAsync(target, work.FetchFiles, target.StagingRoot, overall, ct).ConfigureAwait(false);
                        target.RecheckCache(ct);
                    }
                    else await DownloadAsync(diff.ToDownload, target.StagingRoot, progress, ct).ConfigureAwait(false);
                    if (Scan(target, release, progress, ct, verifyDownloaded: true).HasChanges)
                        throw new InvalidDataException("全量复检未通过");
                }
                // 到此才发布目录。提交开始后即使同时收到取消，也以实际落位结果为准。
                CheckLocation(plan.Parent, installServer: plan.Server);
                ct.ThrowIfCancellationRequested();
                target.Commit(ct);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _installing, 0);
        }
    }

    private async Task DownloadAsync(IReadOnlyList<GameFileEntry> files, string staging,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (files.Count == 0) return;
        downloads.SetConcurrency(Math.Clamp(settings.Current.DownloadConcurrency, 1, 32));
        downloads.SetSpeedLimit((long)settings.Current.LimitSpeedMbps * 1024 * 1024);
        var (count, failures) = await downloads.DownloadManyAsync(files, "", staging, progress, ct,
            skipExistingCheck: true).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (failures.Count != 0 || count != files.Count)
            throw new IOException(failures.Count == 0 ? "下载未完成" : failures[0]);
    }

    private UpdateDiff Scan(PunishInstallTarget target, PunishRelease release, IProgress<DownloadProgress>? progress,
        CancellationToken ct, bool verifyDownloaded = false)
    {
        ct.ThrowIfCancellationRequested();
        if (!target.HasCache && !verifyDownloaded)
        {
            var missing = new UpdateDiff();
            missing.ToDownload.AddRange(release.Manifest.Files);
            return missing;
        }

        // 分片用于续传；复用缓存与最终落位都以完整文件 MD5 为准，不跳过用户配置的路径。
        return verifier.ComputeDiffCore(release.Manifest, target.StagingRoot, null,
            progress is null ? null : new VerificationProgress(progress), ct, null, false, null, requireWholeFileMd5: true);
    }

    private (PunishInstallPlan Plan, PackageWork? Work) Measure(string parent, PunishRelease release, PunishInstallTarget target,
        UpdateDiff diff, CancellationToken ct)
    {
        if (release.InstallZip is { } zip)
        {
            var work = PlanPackages(target, diff.ToDownload, zip, null, ct);
            var plan = new PunishInstallPlan(parent, release, target, work.DownloadBytes, work.RequiredBytes,
                AvailableSpace(parent), work.FetchFiles.Count, work.Jobs.Count, work.FallbackPackages, work.Downloads);
            return (plan, work);
        }

        // 缓存与最终目录同卷改名，不计第二份完整游戏。只抵扣普通 .part 已占空间，
        // 不据其长度断言下载完整；另按每个待补文件 4 KiB 及 64 MiB 预留文件系统开销。
        long required = (64L << 20) + 4096L * diff.ToDownload.Count;
        foreach (var file in diff.ToDownload)
        {
            ct.ThrowIfCancellationRequested();
            required = checked(required + (target.HasCache ? InstallSpace.Remaining(target.StagingRoot, file) : file.Size));
        }
        return (new PunishInstallPlan(parent, release, target, diff.TotalBytes, required, AvailableSpace(parent),
            diff.ToDownload.Count), null);
    }

    // 下载器每个包单独计量。解压时保留累计下载进度，避免进度在每包后跳回零。
    private sealed class ZipProgress(IProgress<DownloadProgress> sink, PackageWork work) : IProgress<DownloadProgress>
    {
        private long _bytes;
        private int _files;

        public void Report(DownloadProgress value)
        {
            var stage = value.Phase == DownloadPhase.Stage;
            if (stage)
            {
                var package = work.Jobs[value.FileIndex].Package;
                if (work.Downloads.Contains(package.Path))
                {
                    _bytes += package.Size;
                    _files++;
                }
            }
            sink.Report(new DownloadProgress
            {
                CurrentFile = value.CurrentFile, StageText = value.StageText,
                StagePercent = work.DownloadBytes == 0 ? value.StagePercent : null,
                FileIndex = stage ? value.FileIndex : _files + value.FileIndex,
                FileTotal = stage ? value.FileTotal : work.Downloads.Count,
                BytesDownloaded = _bytes + value.BytesDownloaded, BytesTotal = work.DownloadBytes,
                SpeedBps = value.SpeedBps, CanPause = value.CanPause,
            });
        }
    }

    private sealed class VerificationProgress(IProgress<DownloadProgress> progress) : IProgress<DiffProgress>
    {
        public void Report(DiffProgress value) => progress.Report(new DownloadProgress
        {
            FileIndex = value.Checked, FileTotal = value.Total, CurrentFile = value.CurrentFile,
            BytesDownloaded = 0, BytesTotal = 0, SpeedBps = 0,
            StagePercent = 100d * value.Checked / Math.Max(1, value.Total),
        });
    }
}
