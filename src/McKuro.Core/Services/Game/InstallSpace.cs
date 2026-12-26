using System.IO.Compression;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>只有同批全部合成成功,才能释放该批旧输入。预检和执行必须共用分批规则。</summary>
internal sealed record PatchBatch(GamePatchGroup[] Groups, string[] Sources, long Output, long Reclaimed);

internal static class InstallSpace
{
    internal static long ReusableBytes(string path)
    {
        var file = new FileInfo(path);
        const FileAttributes uncertain = FileAttributes.Compressed | FileAttributes.SparseFile | FileAttributes.ReparsePoint;
        return file.Exists && (file.Attributes & uncertain) == 0 ? file.Length : 0;
    }

    internal static long Remaining(string root, GameFileEntry file)
    {
        var path = GameFilePath.CombineUnderRoot(root, file.StagedPath);
        return Math.Max(0, file.Size - ReusableBytes(path + ".part"));
    }

    internal static PatchBatch[] Batches(string root, IReadOnlyList<GamePatchGroup> groups,
        Func<string, long>? reclaimable = null)
    {
        // 以规范化后的游戏路径为键。共享源、跨组读写(含环)必须在同一提交边界内。
        var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < groups.Count; i++)
        {
            if (groups[i].DestinationFiles.Count == 0 && groups[i].SourceFiles.Count != 0)
                throw new InvalidDataException($"分组差分缺少目标清单: {groups[i].Package.Path}");
            foreach (var file in groups[i].SourceFiles)
                last[GameFilePath.CombineUnderRoot(root, file.Path)] = i;
            foreach (var file in groups[i].DestinationFiles)
            {
                var path = GameFilePath.CombineUnderRoot(root, file.Path);
                if (!targets.Add(path)) throw new InvalidDataException($"重复的分组差分目标: {file.Path}");
                last[path] = i;
            }
        }

        var batches = new List<PatchBatch>();
        for (var start = 0; start < groups.Count;)
        {
            var end = start;
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batch = new List<GamePatchGroup>();
            long output = 0;
            for (var i = start; i <= end; i++)
            {
                var group = groups[i];
                batch.Add(group);
                foreach (var file in group.SourceFiles)
                {
                    var path = GameFilePath.CombineUnderRoot(root, file.Path);
                    sources.Add(path);
                    end = Math.Max(end, last[path]);
                }
                foreach (var file in group.DestinationFiles)
                {
                    end = Math.Max(end, last[GameFilePath.CombineUnderRoot(root, file.Path)]);
                    output = checked(output + Math.Max(0, file.Size));
                }
            }
            batches.Add(new PatchBatch([.. batch], [.. sources], output, sources.Sum(reclaimable ?? ReusableBytes)));
            start = end + 1;
        }
        // 先做释放空间的批次(小输出优先),再做增长批次(大旧文件优先)。
        return batches.OrderBy(b => b.Output > b.Reclaimed)
            .ThenBy(b => b.Output <= b.Reclaimed ? b.Output : -b.Reclaimed).ToArray();
    }

    internal static long PatchPeak(GamePatchPlan plan, IReadOnlyList<PatchBatch> batches, string? staging = null)
    {
        // 没有输出明细的旧 krdiff 只能按包大小估算;不提前抵扣可能释放的压缩包。
        var used = plan.DiffPackages.Sum(ExpandedSize);
        var peak = used;
        foreach (var batch in batches)
        {
            used = checked(used + batch.Output);
            peak = Math.Max(peak, used);
            used -= batch.Reclaimed;
        }
        foreach (var zip in plan.ZipPackages)
        {
            var size = ExpandedSize(zip);
            if (staging is not null)
            {
                var path = GameFilePath.CombineUnderRoot(staging, zip.Package.StagedPath);
                if (File.Exists(path))
                {
                    using var archive = ZipFile.OpenRead(path);
                    size = archive.Entries.Sum(e => e.Length);
                }
            }
            used = checked(used + size);
        }
        return Math.Max(peak, used);

        static long ExpandedSize(GamePatchPackage package) => Math.Max(package.Package.Size, package.Entries.Sum(e => e.Size));
    }

    // 下载并发时不能假定任何一个替换先完成。余量紧张才切到有序串行,并在每次替换后重新量盘。
    internal static (long Required, bool Serial) PlanStreaming(string root, List<GameFileEntry> files, long available)
    {
        var upperBound = files.Sum(f => f.Size);
        if (upperBound <= available) return (upperBound, false);
        var work = files.Select(file => (File: file, Need: Remaining(root, file))).ToArray();
        var total = work.Sum(item => item.Need);
        if (total <= available) return (total, false);

        var ordered = work.Select(item => (item.File, item.Need, Old: ReusableBytes(GameFilePath.CombineUnderRoot(root, item.File.Path))))
            .OrderBy(x => x.Need > x.Old).ThenBy(x => x.Need <= x.Old ? x.Need : -x.Old);
        long used = 0, peak = 0;
        var index = 0;
        foreach (var item in ordered)
        {
            files[index++] = item.File;
            used = checked(used + item.Need);
            peak = Math.Max(peak, used);
            used -= item.Old;
        }
        return (peak, true);
    }

    internal static long Available(string root) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace;

    internal static string? Check(string root, long required) => Describe(required, Available(root));

    internal static string? Describe(long required, long available)
    {
        if (required <= available) return null;
        return CoreStrings.F("Core.Updater.InstallSpace", "游戏盘空间不足：需要 {0}，可用 {1}，还差 {2}。",
            GameUpdater.FormatBytes(required), GameUpdater.FormatBytes(available), GameUpdater.FormatBytes(required - available));
    }
}
