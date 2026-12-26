using Waves.Diff;

namespace McKuro.Core.Services.Game;

/// <summary>托管差分引擎不支持当前补丁容器（调用方可在未改游戏目录时安全回退 hpatchz）。</summary>
public sealed class ManagedDiffUnsupportedException(string message) : Exception(message);

/// <summary>
/// P5 托管差分引擎适配器（基于 Haiyu Waves.Diff）。
/// 仅接管输出到独立目录的分组差分（krpdiff / HDIFF19 目录型容器），不处理原地单文件 krdiff。
/// 所有分组差分都在独立的临时输出目录上执行并通过 MD5 校验后才提交，取消与失败不会污染游戏目录。
/// </summary>
public static class ManagedDiffEngine
{
    public static bool IsManagedDiffSupported(string diffPath)
    {
        try
        {
            var buffer = new byte[8];
            using var stream = new FileStream(diffPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Read(buffer, 0, 8) != 8) return false;
            return System.Text.Encoding.ASCII.GetString(buffer) == "HDIFF19&";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 在独立输出目录上执行 HDIFF19 分组差分；完成后目标产物（含子目录文件）位于 outputRoot。
    /// 若容器不是目录型 HDIFF19（如 file-root 或单文件头），抛出 <see cref="ManagedDiffUnsupportedException"/>。
    /// 由于输出到独立目录，失败或取消不会改动输入源目录与正式游戏目录。
    /// </summary>
    public static async Task ApplyToDirectoryAsync(
        string inputRoot,
        string diffPath,
        string outputRoot,
        IProgress<DownloadProgress>? progress = null,
        int packageIndex = 1,
        int packageTotal = 1,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsManagedDiffSupported(diffPath))
            throw new ManagedDiffUnsupportedException($"补丁不是支持的 HDIFF19 目录容器: {Path.GetFileName(diffPath)}");

        // 先做一次非写入头部预检，避免 file-root 容器跑到中途才抛 NotSupportedException。
        byte[] headMagic = new byte[8];
        await using (var fs = new FileStream(diffPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await fs.ReadExactlyAsync(headMagic, ct).ConfigureAwait(false);
        }
        string magic = System.Text.Encoding.ASCII.GetString(headMagic);
        if (magic != "HDIFF19&")
            throw new ManagedDiffUnsupportedException($"不支持的差分头: {magic}");

        Directory.CreateDirectory(outputRoot);
        // 使用 Strict（All = Old|New|Copy|Diff 四项内嵌校验），对齐战双 RunGroupAsync 的 hpatchz -C-all 语义；
        // 默认 Default 只校验 New|Copy，会漏掉差分自校验或旧源校验损坏的包。
        Action<Waves.Diff.DiffProgress>? progressReporter = progress is null ? null : p =>
        {
            // 外层分组进度由调用方按组号汇报；此处提供组内字节进度用于阶段进度百分比细化。
            var fraction = p.PatchTotalBytes > 0
                ? (double)Math.Min(1.0, (double)p.PatchedCurrentBytes / p.PatchTotalBytes)
                : p.IsCompleted ? 1.0 : 0.0;
            progress.Report(new DownloadProgress
            {
                CurrentFile = string.Empty,
                StageText = CoreStrings.F("Core.Updater.MergingGroup", "正在合成分组差分 ({0}/{1})…", packageIndex, packageTotal),
                StagePercent = (packageIndex - 1 + fraction) * 100.0 / Math.Max(1, packageTotal),
                BytesDownloaded = (long)Math.Min(long.MaxValue, p.PatchedCurrentBytes),
                BytesTotal = (long)Math.Min(long.MaxValue, p.PatchTotalBytes),
                SpeedBps = (long)Math.Max(0, p.SpeedValue),
                FileIndex = packageIndex - 1,
                FileTotal = packageTotal,
            });
        };

        try
        {
            await DiffPatcher.PatchDirectoryAsync(
                inputRoot, diffPath, outputRoot,
                DiffPatchOptions.Strict,
                progressReporter,
                ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        catch (NotSupportedException ex)
        {
            throw new ManagedDiffUnsupportedException($"托管差分不支持该容器变体: {ex.Message}");
        }
    }
}
