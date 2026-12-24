using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>仅在本次安装中复用校验结果,不把完成标记或长度当作内容校验。</summary>
internal sealed class PatchSession
{
    private readonly Dictionary<string, (long Length, DateTime Written, string Md5)> _verified =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    internal HashSet<GameFileEntry> Deferred { get; } = [];
    internal DownloadEngine? Downloader { get; init; }

    internal void Remember(string path, long size, string md5, DateTime written)
    {
        if (size > 0 && !string.IsNullOrWhiteSpace(md5))
            _verified[path] = (size, written, md5);
    }

    internal bool Matches(string path, GameFileEntry entry)
    {
        if (!_verified.TryGetValue(path, out var proof) || proof.Length != entry.Size ||
            !string.Equals(proof.Md5, entry.Md5, StringComparison.OrdinalIgnoreCase)) return false;
        var info = new FileInfo(path);
        return info.Exists && info.Length == proof.Length && info.LastWriteTimeUtc == proof.Written;
    }

    internal void Transfer(string source, string target)
    {
        if (_verified.Remove(source, out var proof)) _verified[target] = proof;
    }

    internal async Task<string?> RepairAsync(string staging, IReadOnlyList<GameFileEntry> files,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var error = InstallSpace.Check(staging, files.Sum(f => InstallSpace.Remaining(staging, f)));
        if (error is not null) return error;
        if (Downloader is null) throw new InvalidOperationException("缺少补丁下载器");
        var (_, failures) = await Downloader.DownloadManyAsync(files, "", staging, progress, ct,
            skipExistingCheck: true).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return failures.FirstOrDefault();
    }
}
