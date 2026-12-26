using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;

namespace McKuro.Core.Services.Game;

/// <summary>只读预检结果。确认时重新取索引并核对身份，不接受调用者构造的文件清单。</summary>
public sealed class PunishInstallPlan
{
    internal PunishInstallPlan(string parent, PunishRelease release, PunishInstallTarget target,
        long downloadBytes, long requiredBytes, long availableBytes)
    {
        Parent = parent;
        FinalRoot = target.FinalRoot;
        Server = release.Channel.ServerType;
        Version = release.Version;
        IndexMd5 = release.IndexMd5;
        FileCount = release.Manifest.Files.Count;
        TotalBytes = release.Manifest.Files.Sum(f => f.Size);
        DownloadBytes = downloadBytes;
        RequiredBytes = requiredBytes;
        AvailableBytes = availableBytes;
    }

    internal string Parent { get; }
    internal string IndexMd5 { get; }
    public GameServerType Server { get; }
    public string FinalRoot { get; }
    public string Version { get; }
    public int FileCount { get; }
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

    private void CheckLocation(string parent, string? source = null)
    {
        if (!Path.IsPathFullyQualified(parent)) throw new InvalidDataException("必须选择绝对路径");
        var current = settings.Current;
        var target = ArchivePathGuard.PrefixOf(parent);
        foreach (var root in current.Punish.ChannelDirectories.Values.Append(current.GameRootDir).Append(source))
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            var game = ArchivePathGuard.PrefixOf(root);
            if (target.StartsWith(game, ArchivePathGuard.PathComparison) || game.StartsWith(target, ArchivePathGuard.PathComparison))
                throw new InvalidDataException("战双安装位置不能与已关联的游戏目录重叠");
        }
    }

    public async Task<PunishInstallPlan> PrepareAsync(GameServerType server, string parent, CancellationToken ct = default,
        IProgress<DownloadProgress>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        CheckLocation(parent);
        var release = await probe.LoadFullReleaseAsync(server, ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var target = PunishInstallTarget.Inspect(parent, release, ct);
            var diff = Scan(target, release, progress, ct);
            return Measure(parent, release, target, diff, ct);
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
            var release = await probe.LoadFullReleaseAsync(plan.Server, ct).ConfigureAwait(false);
            if (release.Version != plan.Version || !string.Equals(release.IndexMd5, plan.IndexMd5, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("正式清单已变更，请重新预检");

            await Task.Run(async () =>
            {
                var target = PunishInstallTarget.Inspect(plan.Parent, release, ct);
                if (target.FinalRoot != plan.FinalRoot) throw new InvalidDataException("目标目录已变更");
                CheckLocation(plan.Parent);
                if (InstallSpace.Describe(plan.RequiredBytes, AvailableSpace(plan.Parent)) is { } error) throw new IOException(error);
                ct.ThrowIfCancellationRequested();
                using var lease = target.Begin(ct);
                var diff = Scan(target, release, progress, ct);
                var current = Measure(plan.Parent, release, target, diff, ct);
                if (!current.HasSpace) throw new IOException(InstallSpace.Describe(current.RequiredBytes, current.AvailableBytes));
                if (current.DownloadBytes > plan.DownloadBytes) throw new InvalidDataException("缓存已变更，请重新预检");
                if (diff.HasChanges)
                {
                    await DownloadAsync(diff.ToDownload, target.StagingRoot, progress, ct).ConfigureAwait(false);
                    if (Scan(target, release, progress, ct, verifyDownloaded: true).HasChanges)
                        throw new InvalidDataException("全量复检未通过");
                }
                // 到此才发布目录。提交开始后即使同时收到取消，也以实际落位结果为准。
                CheckLocation(plan.Parent);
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

    private PunishInstallPlan Measure(string parent, PunishRelease release, PunishInstallTarget target,
        UpdateDiff diff, CancellationToken ct)
    {
        // 缓存与最终目录同卷改名，不计第二份完整游戏。只抵扣普通 .part 已占空间，
        // 不据其长度断言下载完整；另按每个待补文件 4 KiB 及 64 MiB 预留文件系统开销。
        long required = (64L << 20) + 4096L * diff.ToDownload.Count;
        foreach (var file in diff.ToDownload)
        {
            ct.ThrowIfCancellationRequested();
            required = checked(required + (target.HasCache ? InstallSpace.Remaining(target.StagingRoot, file) : file.Size));
        }
        return new PunishInstallPlan(parent, release, target, diff.TotalBytes, required, AvailableSpace(parent));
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
