using System.Diagnostics;
using System.Security.Cryptography;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>基于本地完整校验的预估，不含缓存抵扣、文件系统开销或整轮备份。不是可执行的写入计划。</summary>
public sealed record PunishUpdatePreview(string InstalledVersion, string Version, int TotalGroups, int PatchGroups,
    int FallbackGroups, int ReusedGroups, int RepairFiles, int ObsoleteFiles,
    long PatchBytes, long OriginBytes, long OutputPeakBytes, long AvailableBytes)
{
    public int TotalArchives { get; init; }
    public PunishRecordSource RecordSource { get; init; }
    public int RequiredArchives { get; init; }
    public long ArchiveBytes { get; init; }
    public long DownloadBytes => checked(PatchBytes + ArchiveBytes + OriginBytes);
    public long EstimatedPeakBytes => checked(DownloadBytes + OutputPeakBytes);
}

// 仅供本轮调用使用；不能把之前页面上的数值或从外部传入的清单当作执行依据。
internal sealed record PunishUpdateScan(PunishUpdatePreview Preview, PunishRelease Full, GamePatchPlan Patch,
    GamePatchPlan Selected, HashSet<string> Current, Func<CancellationToken, Task> RecheckSource);

/// <summary>按组检查旧源和新产物。只读本地文件，不打开下载器、补丁引擎或官方记录写入服务。</summary>
internal static class PunishUpdatePlanner
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    internal static void CheckRoot(string root, string exeName = GameCatalog.PunishExeName)
    {
        var directory = new DirectoryInfo(root);
        if (!directory.Exists || directory.Parent is null)
            throw new InvalidDataException("战双安装目录不存在或是磁盘根目录");
        for (var dir = directory; dir is not null; dir = dir.Parent)
        {
            CheckEntry(dir);
            if (dir.Name.Equals(".McKuro-PGR", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("暂存目录不是已完成的安装");
        }
        var exe = new FileInfo(Path.Combine(root, exeName));
        CheckEntry(exe);
        if (!exe.Exists || exe.Length == 0 || File.Exists(Path.Combine(root, GameCatalog.WavesExeName))
            || File.Exists(Path.Combine(root, GamePathResolver.ExeClientRelative)))
            throw new InvalidDataException("战双主程序缺失或目录混用");
        CheckEntry(new FileInfo(Path.Combine(root, PunishReceipt.FileName)));
        CheckEntry(new FileInfo(Path.Combine(root, OfficialLauncherRecordService.InstalledConfigFileName)));
        var packDir = Path.Combine(root, OfficialLauncherRecordService.PackVersionDirName);
        CheckEntry(new DirectoryInfo(packDir));
        CheckEntry(new FileInfo(Path.Combine(packDir, "default.json")));
    }

    internal static void CheckEntry(FileSystemInfo entry)
    {
        var attributes = entry.Attributes;
        if (attributes == (FileAttributes)(-1)) return; // 确实缺失，交由补齐计量。
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("战双预检不读取符号链接或目录联接");
        if (((attributes & FileAttributes.Directory) != 0) != (entry is DirectoryInfo))
            throw new InvalidDataException("战双本地文件和目录类型与清单不符");
    }

    internal static async Task<PunishUpdateScan> ScanAsync(string root, PunishInstallation installed, PunishRelease full,
        GamePatchPlan plan, Func<CancellationToken, Task> recheckSource, IProgress<DiffProgress>? progress, CancellationToken ct)
    {
        CheckRoot(root);
        var current = new HashSet<string>(Paths);
        var validSources = new Dictionary<string, long>(Paths);
        var sources = new Dictionary<string, GamePatchEntry>(Paths);
        foreach (var group in plan.DiffGroups)
            foreach (var source in group.SourceFiles) sources.TryAdd(source.Path, source);

        var files = full.Manifest.Files.ToDictionary(f => f.Path, Paths);
        var names = files.Keys.Union(sources.Keys, Paths).ToArray();
        var checkedDirs = new HashSet<string>(StringComparer.Ordinal);
        var timer = Stopwatch.StartNew();
        progress?.Report(new(0, names.Length, ""));
        for (var i = 0; i < names.Length; ++i)
        {
            ct.ThrowIfCancellationRequested();
            var name = names[i];
            var path = GameFilePath.CombineUnderRoot(root, name);
            // 仅检查清单列出的路径，先从根往下验证父目录，不跟随链接去读其他位置。
            for (var slash = name.IndexOf('/'); slash >= 0; slash = name.IndexOf('/', slash + 1))
            {
                var relative = name[..slash];
                if (checkedDirs.Add(relative)) CheckEntry(new DirectoryInfo(GameFilePath.CombineUnderRoot(root, relative)));
            }
            var file = new FileInfo(path);
            CheckEntry(file);
            files.TryGetValue(name, out var destination);
            sources.TryGetValue(name, out var source);
            // 同一路径既可能是旧源，又可能已经更新。即使两版长度相同也只读一遍、分别比对。
            if (file.Exists && (file.Length == source?.Size || file.Length == destination?.Size))
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var md5 = Convert.ToHexStringLower(await MD5.HashDataAsync(stream, ct).ConfigureAwait(false));
                if (destination is not null && stream.Length == destination.Size && md5.Equals(destination.Md5, StringComparison.OrdinalIgnoreCase))
                    current.Add(name);
                if (source is not null && stream.Length == source.Size && md5.Equals(source.Md5, StringComparison.OrdinalIgnoreCase))
                    validSources.Add(path, InstallSpace.ReusableBytes(path));
            }
            if (progress is not null && timer.ElapsedMilliseconds >= 100)
            {
                progress.Report(new(i + 1, names.Length, name));
                timer.Restart();
            }
        }
        progress?.Report(new(names.Length, names.Length, ""));
        ct.ThrowIfCancellationRequested();

        var selected = new GamePatchPlan();
        var covered = new HashSet<string>(Paths);
        var replaced = new HashSet<string>(Paths);
        int reused = 0, fallback = 0, repair = 0;
        long originBytes = 0;
        foreach (var group in plan.DiffGroups)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var dest in group.DestinationFiles) covered.Add(dest.Path);
            if (group.DestinationFiles.All(d => current.Contains(d.Path)))
            {
                reused++;
            }
            else if (group.SourceFiles.All(s => validSources.ContainsKey(GameFilePath.CombineUnderRoot(root, s.Path))))
            {
                // 四服均有空源组，它们不需要旧文件，仍可使用分组包。
                selected.DiffGroups.Add(group);
                foreach (var dest in group.DestinationFiles) replaced.Add(GameFilePath.CombineUnderRoot(root, dest.Path));
            }
            else
            {
                // 无法证明旧源完整时，仅计算该组尚未就绪的原始文件；不臆测补丁可以成功。
                fallback++;
                foreach (var dest in group.DestinationFiles)
                    if (!current.Contains(dest.Path)) originBytes = checked(originBytes + files[dest.Path].Size);
            }
        }
        // 历史 ZIP 与分组互斥。包内有任一未就绪目标就计入整个归档及全部解压输出，不把散文件再算入解压量。
        long archiveOutput = 0;
        foreach (var zip in plan.ZipPackages)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var entry in zip.Entries) covered.Add(entry.Path);
            if (zip.Entries.All(entry => current.Contains(entry.Path))) continue;
            selected.ZipPackages.Add(zip);
            archiveOutput = checked(archiveOutput + zip.Entries.Sum(entry => entry.Size));
        }
        foreach (var file in full.Manifest.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (covered.Contains(file.Path) || current.Contains(file.Path)) continue;
            repair++;
            originBytes = checked(originBytes + file.Size);
        }

        // 共享源只抵扣一次；只读输入、回退组、删除清单和分片缓存都不预先释放。
        var batches = InstallSpace.Batches(root, selected.DiffGroups,
            path => replaced.Contains(path) ? validSources.GetValueOrDefault(path) : 0);
        var result = new PunishUpdatePreview(installed.Version, full.Version, plan.DiffGroups.Count, selected.DiffGroups.Count,
            fallback, reused, repair, plan.DeleteFiles.Count, selected.DiffGroups.Sum(g => g.Package.Size), originBytes,
            plan.ZipPackages.Count > 0 ? archiveOutput : InstallSpace.PatchPeak(selected, batches), InstallSpace.Available(root))
        {
            RecordSource = installed.Source,
            TotalArchives = plan.ZipPackages.Count,
            RequiredArchives = selected.ZipPackages.Count,
            ArchiveBytes = selected.ZipPackages.Sum(zip => zip.Package.Size),
        };
        _ = result.EstimatedPeakBytes; // 拒绝无法用 long 表示的组合，不留给界面格式化时才溢出。
        return new(result, full, plan, selected, current, recheckSource);
    }
}
