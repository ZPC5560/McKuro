using System.Runtime.ExceptionServices;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>需要下载的文件列表。</summary>
public sealed class UpdateDiff
{
    public List<GameFileEntry> ToDownload { get; } = [];
    public long TotalBytes => ToDownload.Sum(f => f.Size);
    public bool HasChanges => ToDownload.Count > 0;
}

/// <summary>本地文件校验进度(供 UI 显示"校验文件 x/N")。</summary>
public readonly record struct DiffProgress(int Checked, int Total, string CurrentFile);

/// <summary>
/// 更新安装器:对比本地文件与清单,计算差异,并将(预下载的)文件原子化安装到游戏目录。
/// 暂存文件校验通过才同卷覆盖,不在整个安装期间保留旧文件。
/// </summary>
public sealed class UpdateInstaller
{
    public const string BackupDirName = ".McKuro_backup";

    /// <summary>
    /// 计算需要下载/更新的文件(缺失或 MD5 不一致)。
    /// 文件彼此独立,使用 <see cref="Parallel.ForEachAsync"/> 并行读盘校验(纯 IO 密集,
    /// SSD/机械盘数万文件均显著加速),保留 MD5 校验失败列入下载、跳过列表与取消语义。
    /// </summary>
    /// <param name="manifest">服务端清单。</param>
    /// <param name="gameRootDir">游戏根目录。</param>
    /// <param name="skipPaths">跳过校验的相对路径集合(OrdinalIgnoreCase,使用正斜杠);命中则视为无需下载。</param>
    /// <param name="progress">校验进度回调(节流,避免几万文件高频回调阻塞 UI)。</param>
    /// <param name="maxDegreeOfParallelism">并行度;默认 min(Environment.ProcessorCount, 8)。</param>
    /// <param name="fastVerify">
    /// 快速校验(对齐 Haiyu 1.4.3):对带分片信息的文件只校验「大小 + 若干采样分片」,
    /// 跳过其余分片的读盘。采样数按分片数成比例放大,详见 <see cref="FastVerify.SampleCountFor"/>。
    /// <para>
    /// <b>更新路径</b>传入用户设置;<b>修复路径必须传 false</b>(对齐 Haiyu 重校验步骤的
    /// <c>forceFullVerify: true</c>)—— 采样会漏过未采样分片的损坏,修复若用它
    /// 可能"修完仍进不去游戏"。无分片信息或采样分片缺哈希的文件始终回退全文件 MD5。
    /// </para>
    /// </param>
    public UpdateDiff ComputeDiff(
        GameManifest manifest,
        string gameRootDir,
        IReadOnlySet<string>? skipPaths = null,
        IProgress<DiffProgress>? progress = null,
        CancellationToken ct = default,
        int? maxDegreeOfParallelism = null,
        bool fastVerify = false) =>
        ComputeDiffCore(manifest, gameRootDir, skipPaths, progress, ct, maxDegreeOfParallelism, fastVerify, null);

    internal UpdateDiff ComputeDiffCore(GameManifest manifest, string gameRootDir, IReadOnlySet<string>? skipPaths,
        IProgress<DiffProgress>? progress, CancellationToken ct, int? maxDegreeOfParallelism, bool fastVerify, PatchSession? session,
        bool requireWholeFileMd5 = false)
    {
        var diff = new UpdateDiff();
        var total = manifest.Files.Count;
        int checkedCount = 0;
        long lastReportTicks = DateTime.UtcNow.Ticks;
        var exceptionToThrow = (Exception?)null;

        Parallel.ForEach(
            manifest.Files,
            new ParallelOptions
            {
                CancellationToken = ct,
                // 纯 IO 并行;上限 8 防止机械盘上过度争用反而变慢
                MaxDegreeOfParallelism = maxDegreeOfParallelism ?? Math.Min(Environment.ProcessorCount, 8),
            },
            entry =>
            {
                ct.ThrowIfCancellationRequested();
                // 用户配置的跳过校验文件:直接忽略(对齐 Haiyu SkipVerifyFiles)
                if (skipPaths is not null && skipPaths.Contains(entry.Path))
                {
                    Interlocked.Increment(ref checkedCount);
                    return;
                }

                try
                {
                    var localPath = GameFilePath.CombineUnderRoot(gameRootDir, entry.Path);
                    if (requireWholeFileMd5 ? !FileDownloader.VerifyLocalFile(localPath, entry)
                        : session?.Matches(localPath, entry) != true && !IsLocalFileIntact(localPath, entry, fastVerify, ct))
                    {
                        lock (diff.ToDownload)
                        {
                            diff.ToDownload.Add(entry);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // 并行下不允许异常逃逸到其他迭代:记录首个异常,统一在结束后抛出
                    // (保留旧语义:任一文件校验失败即整体失败,如路径越界 InvalidDataException)
                    Interlocked.CompareExchange(ref exceptionToThrow, ex, null);
                }

                var now = DateTime.UtcNow.Ticks;
                var count = Interlocked.Increment(ref checkedCount);
                // 节流:最多每 100ms 报一次,避免几万文件高频回调阻塞 UI(并发下 CAS 竞争,线程安全)
                if (progress is not null)
                {
                    var last = Volatile.Read(ref lastReportTicks);
                    if (now - last >= TimeSpan.TicksPerMillisecond * 100
                        && Interlocked.CompareExchange(ref lastReportTicks, now, last) == last)
                    {
                        progress.Report(new DiffProgress(count, total, entry.Path));
                    }
                }
            });

        if (exceptionToThrow is not null)
        {
            ExceptionDispatchInfo.Capture(exceptionToThrow).Throw();
        }

        progress?.Report(new DiffProgress(total, total, ""));
        return diff;
    }

    /// <summary>
    /// 判断本地文件是否与清单条目一致(ComputeDiff 的单个文件判定入口)。
    /// <para>
    /// 快速校验只在「开关开启 + 采样分片齐全」时生效。
    /// <b>⚠ 该分支只证明被采样的分片完好</b>:长度对、采样片对,但其余分片损坏时,
    /// 本方法返回 <c>true</c>(判为完好),与全文件 MD5 的结论不同 —— 这是性能与完整性的
    /// 已知取舍,不是"等价于全量校验"(实测官方校验索引:按比例采样后仍有约 40% 字节不被校验;
    /// 分片数 ≤ <see cref="FastVerify.FullCoverageChunkLimit"/> 的小文件则是全查,无此缺口)。
    /// 详见 <see cref="FastVerify"/> 的类型注释。
    /// </para>
    /// <para>
    /// 其余情况(未开启 / 无分片信息 / 采样分片缺哈希)一律回退到
    /// <see cref="FileDownloader.LocalFileMatches"/> —— 与下载侧「已存在即跳过」共用同一份判据,
    /// 两侧结论必然一致(不会出现"校验说无需下载、下载器却拒绝跳过"的死锁观感)。
    /// </para>
    /// </summary>
    /// <param name="fastVerify">是否启用快速校验。</param>
    public static bool IsLocalFileIntact(
        string localPath,
        GameFileEntry entry,
        bool fastVerify = false,
        CancellationToken ct = default)
    {
        // 仅当采样分片齐全时才走快速路径。注意:该路径只覆盖被采样的分片,
        // 未采样分片的损坏不会被发现(见类型注释中的实测统计)。
        if (fastVerify && FastVerify.CanFastVerify(entry))
        {
            return FastVerify.VerifyFileFast(localPath, entry, ct: ct);
        }

        // 回退:与开启快速校验之前完全相同 —— 无任何文件级依据(size 与 md5 皆空)时
        // 不得声称完好;否则按长度 + 全文件 MD5 判定。判定实现单点在
        // FileDownloader.LocalFileMatches,与下载侧「已存在即跳过」共用,两侧结论必然一致。
        return FileDownloader.LocalFileMatches(localPath, entry, ct);
    }

    /// <summary>
    /// 将暂存目录(预下载)中的文件安装到游戏目录。
    /// 文件彼此独立,使用 <see cref="Parallel.ForEach"/> 并行「校验→替换」,
    /// 移动前目录创建幂等;单个文件失败不中断其余文件(失败列表与顺序版语义一致)。
    /// </summary>
    /// <param name="stagingDir">预下载暂存目录(文件按相对路径存放)。</param>
    /// <param name="manifest">安装所用清单。</param>
    /// <returns>(安装文件数, 失败列表)</returns>
    /// <remarks>目前只有单元测试调用;生产路径的补丁安装走 <see cref="InstallFilesFromStaging"/>(由 PatchInstaller 调用)。</remarks>
    public (int Installed, List<string> Failures) InstallFromStaging(
        string stagingDir,
        string gameRootDir,
        GameManifest manifest)
    {
        var failures = new List<string>();
        int installed = 0;

        Parallel.ForEach(
            manifest.Files,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) },
            entry =>
            {
                try
                {
                    var stagedPath = GameFilePath.CombineUnderRoot(stagingDir, entry.StagedPath);
                    if (!File.Exists(stagedPath))
                    {
                        return;
                    }

                    var destPath = GameFilePath.CombineUnderRoot(gameRootDir, entry.Path);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destDir))
                    {
                        Directory.CreateDirectory(destDir);
                    }

                    // 校验暂存文件:与其它判定点共用同一份判据(单点实现,避免三处漂移)。
                    // 用 HasIntegrityData 做前置条件:真的一条依据都没有时"无从校验",
                    // 既不谎报校验通过,也不凭空判它损坏(否则会下载完却拒绝安装)。
                    // 有 size 时会顺带做长度校验 —— 旧写法在 md5 为空时连大小都不查。
                    if (entry.HasIntegrityData && !FileDownloader.LocalFileMatches(stagedPath, entry))
                    {
                        lock (failures)
                        {
                            failures.Add($"{entry.Path}: 暂存文件校验失败");
                        }
                        return;
                    }

                    File.Move(stagedPath, destPath, overwrite: true);
                    Interlocked.Increment(ref installed);
                }
                catch (Exception ex)
                {
                    lock (failures)
                    {
                        failures.Add($"{entry.Path}: {ex.Message}");
                    }
                }
            });

        return (installed, failures);
    }

    /// <summary>安装指定普通资源,跳过 krdiff/krpdiff/krzip 等补丁包。</summary>
    public (int Installed, List<string> Failures) InstallFilesFromStaging(
        string stagingDir,
        string gameRootDir,
        IReadOnlyList<GameFileEntry> entries) => InstallPreparedFiles(stagingDir, gameRootDir, entries, null);

    internal (int Installed, List<string> Failures) InstallPreparedFiles(
        string stagingDir, string gameRootDir, IReadOnlyList<GameFileEntry> entries, PatchSession? session)
    {
        var failures = new List<string>();
        int installed = 0;

        Parallel.ForEach(
            entries,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) },
            entry =>
            {
                try
                {
                    var stagedPath = GameFilePath.CombineUnderRoot(stagingDir, entry.StagedPath);
                    if (!File.Exists(stagedPath))
                    {
                        if (session is not null) lock (failures) failures.Add($"{entry.Path}: 暂存文件不存在");
                        return;
                    }

                    var destPath = GameFilePath.CombineUnderRoot(gameRootDir, entry.Path);
                    var destDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(destDir))
                    {
                        Directory.CreateDirectory(destDir);
                    }
                    if (session?.Matches(stagedPath, entry) != true && entry.HasIntegrityData && !FileDownloader.LocalFileMatches(stagedPath, entry))
                    {
                        lock (failures)
                        {
                            failures.Add($"{entry.Path}: 暂存文件校验失败");
                        }
                        return;
                    }
                    File.Move(stagedPath, destPath, overwrite: true);
                    Interlocked.Increment(ref installed);
                }
                catch (Exception ex)
                {
                    lock (failures)
                    {
                        failures.Add($"{entry.Path}: {ex.Message}");
                    }
                }
            });

        return (installed, failures);
    }

    /// <summary>
    /// 保留旧版显式备份接口。正式安装不调用:改名仍会占有旧文件的数据块。
    /// </summary>
    public static void BackupFile(string filePath, string gameRootDir)
    {
        try
        {
            var backupDir = GameFilePath.CombineUnderRoot(gameRootDir, BackupDirName);
            var relative = Path.GetRelativePath(gameRootDir, filePath);
            var dest = GameFilePath.CombineUnderRoot(backupDir, relative);
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir))
            {
                Directory.CreateDirectory(destDir);
            }
            File.Move(filePath, dest, overwrite: true);
        }
        catch (Exception)
        {
            // 备份失败不阻断安装(原文件仍在原处,随后被新文件覆盖)
        }
    }

    /// <summary>删除游戏目录中不在清单内的文件(可选清理)。</summary>
    /// <remarks>
    /// <b>⚠ 目前只有单元测试调用,不要直接接入生产流程。</b>"不在清单内"包括其它画质资源包
    /// (sd/hd/uhd 互相不在对方清单里)、存档、日志与官方启动器标记 —— 接入前必须先把
    /// 所有已安装画质包的清单并入 <paramref name="manifest"/>,否则会删掉几十 GB 合法资源。
    /// </remarks>
    public int RemoveObsolete(GameManifest manifest, string gameRootDir)
    {
        var manifestPaths = manifest.Files
            .Select(f => f.Path.Replace('/', Path.DirectorySeparatorChar))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        int removed = 0;
        foreach (var file in Directory.EnumerateFiles(gameRootDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(gameRootDir, file);
            if (IsUnderTopLevelDir(relative, BackupDirName))
            {
                continue;
            }
            // 预下载暂存与补丁临时目录都在游戏目录的工作区里(DiffData/ 及其下的 install_tmp/),
            // 它们不在游戏清单内,但删除会丢掉已预载的几十 GB,因此与备份目录一样跳过。
            // .McKuro_patch 是与之并列的分组差分临时目录,同样跳过。
            // 必须按目录边界判断:单纯 StartsWith("DiffData") 也会匹配 DiffDataX/ 这类无关目录。
            if (IsUnderTopLevelDir(relative, GamePathResolver.DiffDataDirName)
                || IsUnderTopLevelDir(relative, OfficialPatchCache.DirectoryName)
                || IsUnderTopLevelDir(relative, OfficialLauncherRecordService.PackVersionDirName)
                || relative.Equals(OfficialLauncherRecordService.InstalledConfigFileName, StringComparison.OrdinalIgnoreCase)
                || IsUnderTopLevelDir(relative, GamePathResolver.PatchTempDirName))
            {
                continue;
            }
            if (manifestPaths.Contains(relative))
            {
                continue;
            }
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (Exception)
            {
                // 忽略
            }
        }
        return removed;
    }

    /// <summary>相对路径是否位于顶层目录 <paramref name="dirName"/> 之内(要求目录分隔符边界)。</summary>
    private static bool IsUnderTopLevelDir(string relative, string dirName)
    {
        var normalized = relative.Replace('\\', '/');
        return normalized.StartsWith(dirName + "/", StringComparison.OrdinalIgnoreCase);
    }
}
