using System.Diagnostics;
using System.IO.Compression;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;

namespace McKuro.Core.Services.Game;

/// <summary>
/// 执行库洛官方 patch index 的分阶段安装。
/// krdiff/krpdiff 由随程序提供的 hpatchz 执行,普通资源与 krzip 使用托管实现。
/// </summary>
public sealed class PatchInstaller
{
    private readonly ILogger<PatchInstaller> _logger;
    private readonly UpdateInstaller _fileInstaller;

    internal Func<bool>? UseManagedDiffProvider { get; }

    /// <summary>测试注入用托管执行器（默认 null 走真实 ManagedDiffEngine）。</summary>
    internal Func<string, string, string, CancellationToken, Task>? ManagedDiffOverride { get; set; }

    private readonly ISettingsService? _settings;

    public PatchInstaller(UpdateInstaller fileInstaller, ILogger<PatchInstaller>? logger = null,
        ISettingsService? settings = null, Func<bool>? useManagedDiffProvider = null)
    {
        _fileInstaller = fileInstaller;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<PatchInstaller>.Instance;
        _settings = settings;
        UseManagedDiffProvider = useManagedDiffProvider ?? (() => _settings?.Current.UseManagedDiff == true);
    }

    /// <summary>
    /// 按补丁计划安装。
    /// </summary>
    /// <param name="onGameFolderModified">
    /// 第一次开始写游戏目录<b>之前</b>回调一次(启动原地 hpatchz、提交分组、解压 krzip、移动普通资源)。
    /// 调用方据此在取消时判断"游戏目录是否可能已被半改写";返回值里的
    /// <see cref="PatchInstallResult.GameFolderModified"/> 给出同样的信息(失败结果也带)。
    /// </param>
    public Task<PatchInstallResult> InstallAsync(
        GamePatchPlan plan,
        string stagingDir,
        string gameRootDir,
        IReadOnlyList<GameFileEntry> patchFiles,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default,
        Action? onGameFolderModified = null) =>
        InstallPreparedAsync(plan, stagingDir, gameRootDir, patchFiles, progress, ct, new PatchSession(), onGameFolderModified);

    internal async Task<PatchInstallResult> InstallPreparedAsync(GamePatchPlan plan, string stagingDir, string gameRootDir,
        IReadOnlyList<GameFileEntry> patchFiles, IProgress<DownloadProgress>? progress, CancellationToken ct,
        PatchSession session, Action? onGameFolderModified, Func<bool>? useManagedDiff = null)
    {
        var modified = false;
        void MarkModified()
        {
            if (!modified)
            {
                modified = true;
                onGameFolderModified?.Invoke();
            }
        }

        var result = await InstallCoreAsync(plan, stagingDir, gameRootDir, patchFiles, progress, MarkModified, session, ct,
                useManagedDiff ?? UseManagedDiffProvider)
            .ConfigureAwait(false);
        return modified ? result.WithGameFolderModified() : result;
    }

    private async Task<PatchInstallResult> InstallCoreAsync(
        GamePatchPlan plan,
        string stagingDir,
        string gameRootDir,
        IReadOnlyList<GameFileEntry> patchFiles,
        IProgress<DownloadProgress>? progress,
        Action markModified,
        PatchSession session,
        CancellationToken ct,
        Func<bool>? useManagedDiff = null)
    {
        ct.ThrowIfCancellationRequested();
        var batches = InstallSpace.Batches(gameRootDir, plan.DiffGroups);
        long required;
        try { required = InstallSpace.PatchPeak(plan, batches, stagingDir); }
        catch (InvalidDataException ex) { return PatchInstallResult.Failed($"压缩包安装失败: {ex.Message}"); }
        if (InstallSpace.Check(gameRootDir, required) is { } shortage) return PatchInstallResult.Stop(shortage);
        if (plan.DiffPackages.Count > 0 || plan.DiffGroups.Count > 0)
        {
            var hpatchz = FindHpatchz();
            if (hpatchz is null)
            {
                return PatchInstallResult.Failed(
                    "当前更新包含 krdiff/krpdiff 差分包,但未找到 hpatchz.exe。请将 hpatchz.exe 放入 Assets\\HpatchzResource,或设置 MCKURO_HPATCHZ 环境变量。");
            }

            for (var i = 0; i < plan.DiffPackages.Count; i++)
            {
                var package = plan.DiffPackages[i];
                ct.ThrowIfCancellationRequested();
                ReportStage(progress, $"正在合成差分包 ({i + 1}/{plan.DiffPackages.Count})…", package.Package.Path,
                    plan.DiffPackages.Count > 0 ? (i + 1) * 100.0 / plan.DiffPackages.Count : null);
                var diffPath = GetStagedPath(stagingDir, package.Package.StagedPath);
                if (!File.Exists(diffPath))
                {
                    return PatchInstallResult.Failed($"差分包不存在: {package.Package.Path}");
                }
                if (InstallSpace.Check(gameRootDir, Math.Max(package.Package.Size, package.Entries.Sum(e => e.Size))) is { } error)
                {
                    return PatchInstallResult.Stop(error);
                }
                // krdiff 的输出目录就是游戏目录(原地改写):进程一启动就视为已动过游戏目录。
                markModified();
                var result = await ApplyDiffAsync(hpatchz, gameRootDir, diffPath, gameRootDir, ct).ConfigureAwait(false);
                if (!result.Success)
                {
                    return result;
                }
            }

            if (plan.DiffGroups.Count > 0)
            {
                var groupResult = await InstallGroupsAsync(batches, stagingDir, gameRootDir, progress, markModified, session,
                    (diff, output, token) => ApplyGroupDiffAsync(hpatchz, gameRootDir, diff, output, token, useManagedDiff?.Invoke() == true), ct)
                    .ConfigureAwait(false);
                if (!groupResult.Success)
                {
                    return groupResult;
                }
            }
        }

        for (var i = 0; i < plan.ZipPackages.Count; i++)
        {
            var zip = plan.ZipPackages[i];
            ct.ThrowIfCancellationRequested();
            ReportStage(progress, $"正在解压压缩包 ({i + 1}/{plan.ZipPackages.Count})…", zip.Package.Path,
                plan.ZipPackages.Count > 0 ? (i + 1) * 100.0 / plan.ZipPackages.Count : null);
            var zipPath = GetStagedPath(stagingDir, zip.Package.StagedPath);
            if (!File.Exists(zipPath))
            {
                return PatchInstallResult.Failed($"压缩包不存在: {zip.Package.Path}");
            }
            markModified();
            var result = await ExtractZipAsync(zipPath, gameRootDir, ct).ConfigureAwait(false);
            if (!result.Success)
            {
                return result;
            }
        }

        var ordinary = patchFiles
            .Where(f => !IsPatchPackage(f.Path))
            .ToArray();
        var installed = 0;
        if (ordinary.Length > 0)
        {
            ReportStage(progress, $"正在安装资源文件 ({ordinary.Length} 个)…");
            var deferred = ordinary.Where(session.Deferred.Contains).ToArray();
            if (deferred.Length > 0)
            {
                var bad = new System.Collections.Concurrent.ConcurrentBag<GameFileEntry>();
                var good = new System.Collections.Concurrent.ConcurrentBag<(GameFileEntry File, string Path, DateTime Written)>();
                await Parallel.ForEachAsync(deferred, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 },
                    (file, token) =>
                    {
                        var path = GetStagedPath(stagingDir, file.StagedPath);
                        var written = File.GetLastWriteTimeUtc(path);
                        token.ThrowIfCancellationRequested();
                        // 普通包的整文件 MD5 与目标清单可直接对照,不能把分片通过冒充整文件 MD5 通过。
                        if (string.IsNullOrWhiteSpace(file.Md5))
                        {
                            if (!FileDownloader.LocalFileMatches(path, file, token)) bad.Add(file);
                        }
                        else if (FileDownloader.VerifyLocalFile(path, file)) good.Add((file, path, written));
                        else bad.Add(file);
                        return ValueTask.CompletedTask;
                    }).ConfigureAwait(false);
                if (!bad.IsEmpty && await session.RepairAsync(stagingDir, bad.ToArray(), progress, ct).ConfigureAwait(false) is { } error)
                    return PatchInstallResult.Stop(error);
                foreach (var (file, path, written) in good) session.Remember(path, file.Size, file.Md5, written);
            }
            ct.ThrowIfCancellationRequested();
            markModified();
            var fileResult = await Task.Run(
                () => _fileInstaller.InstallPreparedFiles(stagingDir, gameRootDir, ordinary, session),
                ct).ConfigureAwait(false);
            if (fileResult.Failures.Count > 0)
            {
                return PatchInstallResult.Failed($"普通资源安装失败: {fileResult.Failures[0]}");
            }
            installed = fileResult.Installed;
            foreach (var file in deferred)
            {
                session.Transfer(GetStagedPath(stagingDir, file.StagedPath), SafeCombine(gameRootDir, file.Path));
            }
        }

        // deleteFiles 延后到目标版本完整清单校验成功后由 GameUpdater 执行。
        // 这样补丁应用失败时不会先破坏旧版本文件。
        return PatchInstallResult.Succeeded(installed);
    }

    public static bool IsPatchPackage(string path) =>
        path.EndsWith(".krdiff", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".krpdiff", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".krzip", StringComparison.OrdinalIgnoreCase);

    internal async Task<PatchInstallResult> InstallGroupsAsync(
        IReadOnlyList<PatchBatch> batches,
        string stagingDir,
        string gameRootDir,
        IProgress<DownloadProgress>? progress,
        Action markModified,
        PatchSession session,
        Func<string, string, CancellationToken, Task<PatchInstallResult>> apply,
        CancellationToken ct)
    {
        // 与 Haiyu 一致:分组差分输出位于游戏盘,避免预载目录在另一盘时耗尽错误磁盘。
        var tempRoot = Path.Combine(gameRootDir, GamePathResolver.PatchTempDirName, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var groups = batches.SelectMany(b => b.Groups).ToArray();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task<bool>? ahead = null;
        Task<bool> VerifyAsync(GameFileEntry file) => !session.Deferred.Contains(file)
            ? Task.FromResult(true)
            : Task.Run(() => FileDownloader.LocalFileMatches(GetStagedPath(stagingDir, file.StagedPath), file, stop.Token), stop.Token);
        try
        {
            var gi = 0;
            foreach (var batch in batches)
            {
                ct.ThrowIfCancellationRequested();
                if (batch.Groups.Length > 1 && InstallSpace.Check(gameRootDir, batch.Output) is { } shortage)
                    return PatchInstallResult.Stop(shortage);
                var generatedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var group in batch.Groups)
                {
                    ct.ThrowIfCancellationRequested();
                    var file = group.Package;
                    var diffPath = GetStagedPath(stagingDir, file.StagedPath);
                    if (session.Deferred.Contains(file))
                    {
                        ReportStage(progress, CoreStrings.F("Core.Updater.CheckPatch", "正在校验差分包 {0}/{1}…", gi + 1, groups.Length),
                            file.Path, gi * 100.0 / groups.Length);
                        var valid = await (ahead ?? VerifyAsync(file)).ConfigureAwait(false);
                        ahead = null;
                        if (!valid && await session.RepairAsync(stagingDir, [file], progress, ct).ConfigureAwait(false) is { } error)
                            return PatchInstallResult.Stop(error);
                    }
                    if (!File.Exists(diffPath)) return PatchInstallResult.Failed($"分组差分包不存在: {file.Path}");
                    // 只预读下一包,不让整个缓存的哈希挡在首组合成之前。补下坏包仍在前台串行处理。
                    if (++gi < groups.Length) ahead = VerifyAsync(groups[gi].Package);
                    ReportStage(progress, $"正在合成分组差分 ({gi}/{groups.Length})…", file.Path, (gi - 1) * 100.0 / groups.Length);
                    ct.ThrowIfCancellationRequested();
                    if (InstallSpace.Check(gameRootDir, group.DestinationFiles.Sum(f => f.Size)) is { } errorBeforeApply)
                        return PatchInstallResult.Stop(errorBeforeApply);
                    var result = await apply(diffPath, tempRoot, ct).ConfigureAwait(false);
                    if (!result.Success) return result;

                    foreach (var destination in group.DestinationFiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        var generated = SafeCombine(tempRoot, destination.Path);
                        var target = SafeCombine(gameRootDir, destination.Path);
                        var entry = new GameFileEntry { Path = destination.Path, Size = destination.Size, Md5 = destination.Md5 };
                        var written = File.GetLastWriteTimeUtc(generated);
                        if (!entry.HasIntegrityData || !FileDownloader.LocalFileMatches(generated, entry, ct))
                            return PatchInstallResult.Failed($"分组差分目标校验失败: {destination.Path}");
                        generatedFiles.Add(target, generated);
                        session.Remember(target, entry.Size, entry.Md5, written);
                    }
                }
                // 先逐个覆盖,全部成功后才删只作输入的旧文件。不能先清空原路径再移动。
                ct.ThrowIfCancellationRequested();
                markModified();
                foreach (var (target, generated) in generatedFiles)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(generated, target, overwrite: true);
                }
                foreach (var source in batch.Sources)
                    if (!generatedFiles.ContainsKey(source) && File.Exists(source)) File.Delete(source);
            }
            ReportStage(progress, $"正在合成分组差分 ({gi}/{groups.Length})…", stagePercent: 100);
            return PatchInstallResult.Succeeded(0);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (ahead is not null)
            {
                try { await ahead.ConfigureAwait(false); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (Exception ex) { _logger.LogDebug(ex, "未使用的差分预读失败"); }
            }
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "清理差分临时目录失败: {Path}", tempRoot);
            }
        }
    }

    /// <summary>
    /// 分组差分分派：P5 开启时优先使用托管 Waves.Diff（输出在独立临时目录，不触碰输入源与游戏目录），
    /// 若不支持该容器或托管合成失败，回退随附 hpatchz 覆盖同名产物。最终产物仍需通过原有逐文件 MD5 校验。
    /// </summary>
    internal async Task<PatchInstallResult> ApplyGroupDiffAsync(
        string hpatchz, string oldRoot, string diffPath, string outputRoot, CancellationToken ct, bool useManagedDiff)
    {
        if (useManagedDiff && ManagedDiffEngine.IsManagedDiffSupported(diffPath))
        {
            try
            {
                var managed = ManagedDiffOverride;
                if (managed is not null) await managed(oldRoot, diffPath, outputRoot, ct).ConfigureAwait(false);
                else await ManagedDiffEngine.ApplyToDirectoryAsync(oldRoot, diffPath, outputRoot, ct: ct).ConfigureAwait(false);
                return PatchInstallResult.Succeeded(0);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "托管差分引擎未成功（输出目录尚未提交到游戏目录），回退 hpatchz: {File}", Path.GetFileName(diffPath));
            }
        }
        return await ApplyDiffAsync(hpatchz, oldRoot, diffPath, outputRoot, ct).ConfigureAwait(false);
    }

    private static async Task<PatchInstallResult> ExtractZipAsync(
        string zipPath,
        string gameRootDir,
        CancellationToken ct)
    {
        try
        {
            await Task.Run(() =>
            {
                using var stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, useAsync: true);
                using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var destination = GameFilePath.CombineUnderRoot(gameRootDir, entry.FullName);
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destination);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    using var input = entry.Open();
                    using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.Read, 128 * 1024);
                    input.CopyTo(output);
                }
            }, ct).ConfigureAwait(false);
            return PatchInstallResult.Succeeded(0);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return PatchInstallResult.Failed($"压缩包安装失败: {ex.Message}");
        }
    }

    private static async Task<PatchInstallResult> ApplyDiffAsync(
        string hpatchz,
        string oldRoot,
        string diffPath,
        string newRoot,
        CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = hpatchz,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = oldRoot,
            },
        };
        process.StartInfo.ArgumentList.Add(oldRoot);
        process.StartInfo.ArgumentList.Add(diffPath);
        process.StartInfo.ArgumentList.Add(newRoot);
        process.StartInfo.ArgumentList.Add("-f");
        process.StartInfo.ArgumentList.Add("-d");

        try
        {
            if (!process.Start())
            {
                return PatchInstallResult.Failed($"无法启动差分引擎: {hpatchz}");
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode == 0
                ? PatchInstallResult.Succeeded(0)
                : PatchInstallResult.Failed($"差分引擎退出码: {process.ExitCode}");
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // 忽略退出竞态
            }
            throw;
        }
        catch (Exception ex)
        {
            return PatchInstallResult.Failed($"执行差分引擎失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 上报「非下载阶段」的进度(差分合成 / 解压 / 资源安装)。
    /// <para>
    /// <b>为什么会带百分比:</b>早先阶段只切文案、不动进度条,于是差分合成 39 个分组
    /// (整段在 80 GB 目录上跑 hpatchz,可持续数十分钟)期间进度条一直显示 0%,
    /// 用户看到的就是「点了安装更新,进度条不动」—— 实际上它正在干活。
    /// 现在阶段内给出「已完成/总数」的真实百分比,让「卡住」与「在跑」可区分。
    /// </para>
    /// </summary>
    /// <param name="stagePercent">阶段内完成度(0~100);null 表示该阶段无法量化(仍只切文案)。</param>
    private static void ReportStage(
        IProgress<DownloadProgress>? progress,
        string stageText,
        string? currentFile = null,
        double? stagePercent = null)
    {
        progress?.Report(new DownloadProgress
        {
            CurrentFile = currentFile ?? stageText,
            FileIndex = 0,
            FileTotal = 0,
            BytesDownloaded = 0,
            BytesTotal = 0,
            SpeedBps = 0,
            StageText = stageText,
            StagePercent = stagePercent,
        });
    }

    private static string? FindHpatchz()
    {
        var configured = Environment.GetEnvironmentVariable("MCKURO_HPATCHZ");
        var candidates = new[]
        {
            configured,
            Path.Combine(AppContext.BaseDirectory, "Assets", "HpatchzResource", "hpatchz.exe"),
            Path.Combine(AppContext.BaseDirectory, "hpatchz.exe"),
        };
        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    private static string GetStagedPath(string stagingDir, string relative) =>
        GameFilePath.CombineUnderRoot(stagingDir, relative);

    private static string SafeCombine(string root, string relative) =>
        GameFilePath.CombineUnderRoot(root, relative);
}

public sealed class PatchInstallResult
{
    public bool Success { get; private init; }
    public int Installed { get; private init; }
    public string? Message { get; private init; }

    /// <summary>
    /// 本次安装是否已经写入过游戏目录(原地 hpatchz 已启动 / 分组源文件已删 / krzip 已解压 / 普通资源已移入)。
    /// <para>
    /// 为 false 的失败(如缺 hpatchz.exe、空间预检失败、差分包缺失)没有动过游戏目录,
    /// 预载包仍可原样复用,调用方不应删除它;为 true 时目录可能已被半改写,同一份差分不能再应用。
    /// </para>
    /// </summary>
    public bool GameFolderModified { get; private init; }

    public static PatchInstallResult Succeeded(int installed) => new() { Success = true, Installed = installed };
    public static PatchInstallResult Failed(string message) => new() { Success = false, Message = message };
    internal bool StopWithoutFallback { get; private init; }
    internal static PatchInstallResult Stop(string message) => new() { Message = message, StopWithoutFallback = true };

    /// <summary>复制一份并标记 <see cref="GameFolderModified"/> = true。</summary>
    internal PatchInstallResult WithGameFolderModified() => new()
    {
        Success = Success,
        Installed = Installed,
        Message = Message,
        StopWithoutFallback = StopWithoutFallback,
        GameFolderModified = true,
    };
}
