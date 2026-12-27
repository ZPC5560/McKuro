using System.Diagnostics;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>仅代表用户确认的源、目标、版本、清单和预算，不能向执行器注入文件或 URL。</summary>
public sealed class PunishCopyPlan
{
    internal PunishCopyPlan(string root, string parent, PunishUpdateScan scan, string finalRoot,
        long download, long required, long available, int fallback, IReadOnlySet<string> transfers)
    {
        SourceRoot = root;
        Parent = parent;
        FinalRoot = finalRoot;
        Server = scan.Full.Channel.ServerType;
        InstalledVersion = scan.Preview.InstalledVersion;
        RecordSource = scan.Preview.RecordSource;
        Version = scan.Full.Version;
        IndexMd5 = scan.Full.IndexMd5;
        PatchMd5 = scan.Patch.IndexFileMd5!;
        DownloadBytes = download;
        RequiredBytes = required;
        AvailableBytes = available;
        FallbackPackages = fallback;
        // 正式包禁止使用补丁后缀，两个命名空间不会重叠。路径只用于缩小授权，不用于构造下载。
        ApprovedDownloads = transfers;
    }

    internal string Parent { get; }
    internal string IndexMd5 { get; }
    internal string PatchMd5 { get; }
    internal IReadOnlySet<string> ApprovedDownloads { get; }
    public GameServerType Server { get; }
    public string SourceRoot { get; }
    public string FinalRoot { get; }
    public string InstalledVersion { get; }
    public PunishRecordSource RecordSource { get; }
    public string Version { get; }
    public long DownloadBytes { get; }
    public long RequiredBytes { get; }
    public long AvailableBytes { get; }
    public int FallbackPackages { get; }
    public bool HasSpace => RequiredBytes <= AvailableBytes;
}

public sealed partial class PunishFullInstaller
{
    private sealed record PackageJob(GameFileEntry Package, GamePatchGroup? Group, GamePatchPackage? Zip)
    {
        internal List<GamePatchEntry> Outputs => Group?.DestinationFiles ?? Zip!.Entries;
    }

    private sealed record PackageWork(List<PackageJob> Jobs, List<GameFileEntry> Copy, List<GameFileEntry> FetchFiles,
        IReadOnlySet<string> Downloads, int FallbackPackages, long DownloadBytes, long RequiredBytes);

    internal Func<string, string, string, CancellationToken, Task<bool>>? ApplyGroup { get; init; } =
        OperatingSystem.IsWindows() && File.Exists(PatchTool) ? RunGroupAsync : null;
    private static string PatchTool => Path.Combine(AppContext.BaseDirectory, "Assets", "HpatchzResource", "hpatchz.exe");

    public async Task<PunishCopyPlan> PrepareCopyAsync(GameServerType server, string root, string parent,
        CancellationToken ct = default, IProgress<DownloadProgress>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(root)) throw new InvalidDataException("请选择战双安装目录");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        CheckLocation(parent, root);
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        var scan = await probe.ScanUpdateAsync(server, root, progress is null ? null : new VerificationProgress(progress), ct)
            .ConfigureAwait(false);
        var plan = await Task.Run(() =>
        {
            var target = PunishInstallTarget.Inspect(parent, scan.Full, ct, scan, root);
            return PlanCopy(root, parent, scan, target, progress, ct).Plan;
        }, ct).ConfigureAwait(false);
        await scan.RecheckSource(ct).ConfigureAwait(false);
        return plan;
    }

    private (PunishCopyPlan Plan, PackageWork Packages) PlanCopy(string root, string parent, PunishUpdateScan scan, PunishInstallTarget target,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var missing = Scan(target, scan.Full, progress, ct).ToDownload;
        var cache = CacheRoot(root, scan.Full);
        var current = scan.Current.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(cache))
        {
            foreach (var file in missing)
            {
                ct.ThrowIfCancellationRequested();
                if (!current.Contains(file.Path) && FileDownloader.VerifyLocalFile(CheckedFile(cache, file), file))
                    current.Add(file.Path);
            }
        }
        var work = PlanPackages(target, missing, scan.Selected, current, ct);
        var plan = new PunishCopyPlan(root, parent, scan, target.FinalRoot, work.DownloadBytes, work.RequiredBytes,
            AvailableSpace(parent), work.FallbackPackages, work.Downloads);
        return (plan, work);
    }

    // 新装没有可复制的旧源。两条路线共用逐包预算和回退边界，不把暂存当成另一份完整安装。
    private PackageWork PlanPackages(PunishInstallTarget target, List<GameFileEntry> missing, GamePatchPlan selected,
        IReadOnlySet<string>? current, CancellationToken ct)
    {
        var needed = missing.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var generated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var jobs = new List<PackageJob>();
        var fetch = new List<GameFileEntry>();
        var fallback = 0;
        long scratch = 0;
        var candidates = selected.DiffGroups.Select(g => new PackageJob(g.Package, g, null))
            .Concat(selected.ZipPackages.Select(z => new PackageJob(z.Package, null, z)));
        foreach (var job in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (!job.Outputs.Any(e => needed.Contains(e.Path) && current?.Contains(e.Path) != true)) continue;
            var path = GameFilePath.CombineUnderRoot(target.PackageRoot, job.Package.Path);
            if ((job.Group is not null && ApplyGroup is null && !settings.Current.UseManagedDiff) || File.Exists(path + ".fallback"))
            {
                fallback++;
                continue;
            }
            jobs.Add(job);
            var cached = target.HasCache && FileDownloader.VerifyLocalFile(path, job.Package);
            if (!cached) fetch.Add(job.Package);
            // 逐包下载、验证、处理、释放。每次只有本包、它的旧源副本和一份独立输出。
            // 已在暂存区的同名产物也可能被重新合成，暂时需要两份；未就绪的已计入 missing。
            var extra = job.Group?.SourceFiles.Sum(e => e.Size) ?? 0L;
            if (!cached) extra = checked(extra + job.Package.Size);
            foreach (var entry in job.Outputs)
            {
                generated.Add(entry.Path);
                if (!needed.Contains(entry.Path)) extra = checked(extra + entry.Size);
            }
            scratch = Math.Max(scratch, extra);
        }
        var copy = new List<GameFileEntry>();
        var originals = new List<GameFileEntry>();
        foreach (var file in missing)
        {
            ct.ThrowIfCancellationRequested();
            if (generated.Contains(file.Path)) continue;
            (current?.Contains(file.Path) == true ? copy : originals).Add(file);
        }
        // 和原地预检不同：绝不抵扣原目录。不以未校验的 .part 减少确认量或已完成数。
        var packageBytes = fetch.Sum(f => f.Size);
        var download = checked(packageBytes + originals.Sum(f => f.Size));
        var required = checked(missing.Sum(f => f.Size) + scratch
            + (64L << 20) + 4096L * (missing.Count + jobs.Count));
        var transfers = fetch.Concat(originals).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        return new(jobs, copy, originals, transfers, fallback, download, required);
    }

    public async Task InstallCopyAsync(PunishCopyPlan plan, IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!plan.HasSpace) throw new IOException(InstallSpace.Describe(plan.RequiredBytes, plan.AvailableBytes));
        if (Interlocked.Exchange(ref _installing, 1) != 0) throw new InvalidOperationException("战双安装正在执行");
        try
        {
            CheckLocation(plan.Parent, plan.SourceRoot);
            var scan = await probe.ScanUpdateAsync(plan.Server, plan.SourceRoot,
                progress is null ? null : new VerificationProgress(progress), ct).ConfigureAwait(false);
            if (scan.Full.Version != plan.Version || scan.Preview.InstalledVersion != plan.InstalledVersion
                || scan.Preview.RecordSource != plan.RecordSource
                || scan.Full.IndexMd5 != plan.IndexMd5 || scan.Patch.IndexFileMd5 != plan.PatchMd5)
                throw new InvalidDataException("战双版本、安装记录或清单已变化，请重新预检");
            await Task.Run(async () =>
            {
                var target = PunishInstallTarget.Inspect(plan.Parent, scan.Full, ct, scan, plan.SourceRoot);
                if (target.FinalRoot != plan.FinalRoot) throw new InvalidDataException("战双副本位置已变化");
                CheckLocation(plan.Parent, plan.SourceRoot);
                if (InstallSpace.Describe(plan.RequiredBytes, AvailableSpace(plan.Parent)) is { } error) throw new IOException(error);
                using var lease = target.Begin(ct);
                var work = PlanCopy(plan.SourceRoot, plan.Parent, scan, target, progress, ct);
                if (!work.Plan.HasSpace) throw new IOException(InstallSpace.Describe(work.Plan.RequiredBytes, work.Plan.AvailableBytes));
                if (work.Plan.DownloadBytes > plan.DownloadBytes || work.Plan.FallbackPackages > plan.FallbackPackages
                    || !plan.ApprovedDownloads.IsSupersetOf(work.Plan.ApprovedDownloads))
                    throw new InvalidDataException("旧源或断点已变化，请重新确认下载量");

                await ApplyPackagesAsync(target, work.Packages, plan.SourceRoot, scan.RecheckSource, progress, ct).ConfigureAwait(false);
                await scan.RecheckSource(ct).ConfigureAwait(false);
                await CopyCurrentAsync(plan.SourceRoot, target.StagingRoot, work.Packages.Copy, scan, progress, ct).ConfigureAwait(false);
                if (work.Packages.FetchFiles.Count > 0) await scan.RecheckSource(ct).ConfigureAwait(false);
                await DownloadStagedAsync(target, work.Packages.FetchFiles, target.StagingRoot, progress, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                target.RecheckCache(ct);
                if (Scan(target, scan.Full, progress, ct, verifyDownloaded: true).HasChanges)
                    throw new InvalidDataException("战双副本完整性复检未通过");
                await scan.RecheckSource(ct).ConfigureAwait(false);
                CheckLocation(plan.Parent, plan.SourceRoot);
                target.Commit(ct);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _installing, 0);
        }
    }

    private async Task DownloadStagedAsync(PunishInstallTarget target, IReadOnlyList<GameFileEntry> files, string root,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (files.Count == 0) return;
        target.RecheckCache(ct, packagesOnly: root == target.PackageRoot);
        if (target.HasCache || root == target.PackageRoot)
        {
            // DownloadEngine 会原地修补 .part。先断开潜在的旧硬链接，不能从中间接改写原目录。
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var part = GameFilePath.CombineUnderRoot(root, file.Path) + ".part";
                var info = new FileInfo(part);
                if (!info.Exists) continue;
                if (info.Length > file.Size) { File.Delete(part); continue; }
                var work = Directory.CreateDirectory(Path.Combine(target.PackageRoot, "work-" + Guid.NewGuid().ToString("N")));
                var detached = Path.Combine(work.FullName, "resume");
                try
                {
                    await using (var input = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true))
                    await using (var output = new FileStream(detached, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                        await input.CopyToAsync(output, ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    File.Move(detached, part, overwrite: true);
                }
                finally { work.Delete(recursive: true); }
            }
        }
        await DownloadAsync(files, root, progress, ct).ConfigureAwait(false);
    }

    private async Task ApplyPackagesAsync(PunishInstallTarget target, PackageWork work, string? sourceRoot,
        Func<CancellationToken, Task>? recheckSource, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        for (var i = 0; i < work.Jobs.Count; ++i)
        {
            ct.ThrowIfCancellationRequested();
            if (recheckSource is not null) await recheckSource(ct).ConfigureAwait(false);
            var job = work.Jobs[i];
            var package = GameFilePath.CombineUnderRoot(target.PackageRoot, job.Package.Path);
            if (work.Downloads.Contains(job.Package.Path))
                await DownloadStagedAsync(target, [job.Package], target.PackageRoot, progress, ct).ConfigureAwait(false);
            // 不预取后续大包；首个坏包就能停止，不把后面几十 GB 都下完再要求用户重选。
            if (sourceRoot is null)
                Report(progress, "Core.Punish.ExtractArchive", "正在解压安装包 {0}/{1}…", i, work.Jobs.Count);
            else
                Report(progress, "Core.Punish.ApplyPackage", "正在处理更新包 {0}/{1}…", i, work.Jobs.Count);
            target.RecheckCache(ct, packagesOnly: true);
            PunishUpdatePlanner.CheckEntry(new FileInfo(package));
            if (!FileDownloader.VerifyLocalFile(package, job.Package))
                throw new InvalidDataException("资源包整文件 MD5 不匹配，请重新预检");
            // 下载与校验期间官方可能开始搬移。复核放在坏包处理之外，保留好包，不触发原件回退。
            if (recheckSource is not null) await recheckSource(ct).ConfigureAwait(false);
            var scratch = Path.Combine(target.PackageRoot, "work-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                await PunishPatchOutput.ApplyAsync(sourceRoot, target.StagingRoot, scratch, package,
                    job.Group, job.Zip, SelectApplyGroup(), ct).ConfigureAwait(false);
            }
            catch (InvalidDataException ex)
            {
                ct.ThrowIfCancellationRequested();
                if (recheckSource is not null) await recheckSource(ct).ConfigureAwait(false);
                target.RecheckCache(ct, packagesOnly: true);
                // 仅记录本包下次需要原文件，绝不在本次确认之外自动发起额外下载。
                using var marker = new FileStream(package + ".fallback", FileMode.CreateNew, FileAccess.Write, FileShare.None);
                throw new InvalidDataException("资源包未能生成正确文件，请重新预检并确认改用原文件", ex);
            }
            finally
            {
                Directory.Delete(scratch, recursive: true);
            }
            File.Delete(package);
        }
    }

    private static async Task CopyCurrentAsync(string root, string staging, List<GameFileEntry> files, PunishUpdateScan scan,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        PunishUpdatePlanner.CheckRoot(root);
        var timer = Stopwatch.StartNew();
        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i == 0 || timer.ElapsedMilliseconds >= 150)
            {
                Report(progress, "Core.Punish.CopyFiles", "正在复制已验证的文件 {0}/{1}…", i, files.Count);
                timer.Restart();
            }
            var file = files[i];
            var source = GameFilePath.CombineUnderRoot(scan.Current.Contains(file.Path) ? root : CacheRoot(root, scan.Full), file.Path);
            var final = GameFilePath.CombineUnderRoot(staging, file.Path);
            CheckParents(source);
            CheckParents(final);
            var info = new FileInfo(source);
            PunishUpdatePlanner.CheckEntry(info);
            if (!info.Exists || info.Length != file.Size) throw new InvalidDataException("旧文件已变化，请重新预检");
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            // 复制中断的片段不能冒充来自 CDN 的续传文件。
            var part = final + ".part";
            File.Delete(part);
            try
            {
                await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
                await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                    await input.CopyToAsync(output, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                File.Move(part, final, overwrite: true);
            }
            finally { File.Delete(part); }
        }

        static void CheckParents(string path)
        {
            for (var parent = new FileInfo(path).Directory; parent is not null; parent = parent.Parent)
                PunishUpdatePlanner.CheckEntry(parent);
        }
    }

    private static void Report(IProgress<DownloadProgress>? progress, string key, string fallback, int i, int total) =>
        progress?.Report(new DownloadProgress
        {
            CurrentFile = "", FileIndex = i, FileTotal = total, BytesDownloaded = 0, BytesTotal = 0, SpeedBps = 0,
            StageText = CoreStrings.F(key, fallback, i + 1, total), StagePercent = 100d * i / total,
        });

    private Func<string, string, string, CancellationToken, Task<bool>>? SelectApplyGroup()
    {
        var hasDefault = ApplyGroup is null || ReferenceEquals(ApplyGroup.Target, null) && ApplyGroup.Method.Name == nameof(RunGroupAsync);
        if (ApplyGroup is null && settings.Current.UseManagedDiff) return ApplyManagedThenHpatchzAsync;
        if (hasDefault && settings.Current.UseManagedDiff) return ApplyManagedThenHpatchzAsync;
        return ApplyGroup;
    }

    private async Task<bool> ApplyManagedThenHpatchzAsync(string input, string package, string output, CancellationToken ct)
    {
        if (settings.Current.UseManagedDiff && ManagedDiffEngine.IsManagedDiffSupported(package))
        {
            try
            {
                await ManagedDiffEngine.ApplyToDirectoryAsync(input, package, output, ct: ct).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { }
        }
        if (!OperatingSystem.IsWindows() || !File.Exists(PatchTool)) return false;
        return await RunGroupAsync(input, package, output, ct).ConfigureAwait(false);
    }

    private static async Task<bool> RunGroupAsync(string input, string package, string output, CancellationToken ct)
    {
        // 只运行随应用交付的工具；旧目录和正式游戏路径绝不交给外部程序。
        // 默认仅检查 new/copy；即使产物恰好正确，也不接受包内旧源或差分校验不一致。
        var start = new ProcessStartInfo(PatchTool, ["-C-all", "-f", input, package, output])
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = input,
        };
        if (OperatingSystem.IsWindows()) start.KillOnParentExit = true;
        ct.ThrowIfCancellationRequested();
        var exit = await Process.RunAsync(start, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return exit.ExitCode == 0;
    }
}
