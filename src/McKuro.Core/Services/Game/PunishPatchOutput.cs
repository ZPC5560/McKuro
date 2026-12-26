using System.IO.Compression;
using System.Security.Cryptography;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>只处理一个已验包。调用方独占并清理本包的工作目录，旧安装永远不是引擎的工作目录。</summary>
internal static class PunishPatchOutput
{
    internal static async Task ApplyAsync(string? oldRoot, string stagingRoot, string scratchRoot, string packagePath,
        GamePatchGroup? group, GamePatchPackage? zip, Func<string, string, string, CancellationToken, Task<bool>>? applyGroup,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if ((group is null) == (zip is null)) throw new ArgumentException("必须指定且只指定一个战双补丁包");
        var old = oldRoot is null ? null : ArchivePathGuard.PrefixOf(oldRoot);
        var stage = ArchivePathGuard.PrefixOf(stagingRoot);
        var scratch = ArchivePathGuard.PrefixOf(scratchRoot);
        if (Overlaps(stage, scratch) || old is not null && (Overlaps(old, stage) || Overlaps(old, scratch)))
            throw new IOException("战双旧安装、暂存和补丁工作目录不能重叠");
        CheckRoot(scratchRoot);
        if (Directory.EnumerateFileSystemEntries(scratchRoot).Any()) throw new IOException("战双补丁工作目录非空");

        var files = group?.DestinationFiles ?? zip!.Entries;
        var expected = files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var path = file.Path;
            for (var slash = path.LastIndexOf('/'); slash >= 0; slash = path.LastIndexOf('/'))
            {
                path = path[..slash];
                if (!directories.Add(path)) break;
            }
        }

        var output = Directory.CreateDirectory(Path.Combine(scratchRoot, "output")).FullName;
        var buffer = new byte[64 * 1024];
        if (group is not null)
        {
            if (oldRoot is null || applyGroup is null) throw new InvalidDataException("战双分组差分旧源或引擎不可用");
            CheckRoot(oldRoot);
            var input = Directory.CreateDirectory(Path.Combine(scratchRoot, "input")).FullName;
            foreach (var source in group.SourceFiles)
            {
                ct.ThrowIfCancellationRequested();
                await using var stream = OpenRead(FilePath(oldRoot, source.Path, create: false));
                if (stream.Length != source.Size) throw new InvalidDataException($"战双旧源长度不符：{source.Path}");
                var copy = await CopyAsync(stream, input, source, buffer, ct).ConfigureAwait(false);
                await VerifyAsync(copy, source, ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            var applied = await applyGroup(input, packagePath, output, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (!applied) throw new InvalidDataException("战双分组差分合成失败");
        }
        else
        {
            await ExtractAsync(packagePath, output, expected, directories, buffer, ct).ConfigureAwait(false);
        }

        // 先检查整棵输出树，再提交任何文件。中途取消只会留下已验证的独立暂存文件。
        CheckRoot(output);
        await VerifyTreeAsync(new DirectoryInfo(output), "").ConfigureAwait(false);
        if (expected.Count != 0) throw new InvalidDataException("战双补丁输出不完整");
        Publish(output, stagingRoot, files, ct);

        async Task VerifyTreeAsync(DirectoryInfo directory, string prefix)
        {
            foreach (var item in directory.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                CheckItem(item);
                var path = prefix + item.Name;
                if (item is DirectoryInfo child && directories.Contains(path))
                    await VerifyTreeAsync(child, path + "/").ConfigureAwait(false);
                else if (item is FileInfo && expected.Remove(path, out var file))
                    await VerifyAsync(item.FullName, file, ct).ConfigureAwait(false);
                else
                    throw new InvalidDataException($"战双补丁输出中有非预期内容：{path}");
            }
        }
    }

    private static async Task ExtractAsync(string packagePath, string output, Dictionary<string, GamePatchEntry> files,
        HashSet<string> directories, byte[] buffer, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            // 不修剪、不归一化包内路径。只有与已验证清单逐字相同的文件或其空目录条目才可接受。
            var name = entry.FullName;
            var directory = name.EndsWith('/');
            var attributes = entry.ExternalAttributes;
            var unixType = (attributes >> 16) & 0xF000;
            if (!seen.Add(name) || (attributes & (int)FileAttributes.ReparsePoint) != 0
                || (unixType != 0 && unixType != (directory ? 0x4000 : 0x8000))
                || (!directory && (attributes & (int)FileAttributes.Directory) != 0))
                throw new InvalidDataException("战双压缩包包含重复条目、链接或异常类型");
            if (directory)
            {
                if (entry.Length != 0 || !directories.Contains(name[..^1]))
                    throw new InvalidDataException("战双压缩包目录条目无效");
                continue;
            }
            if (!files.TryGetValue(name, out var file) || entry.Length != file.Size)
                throw new InvalidDataException("战双压缩包条目或长度与清单不符");
            using var stream = entry.Open();
            await CopyAsync(stream, output, file, buffer, ct).ConfigureAwait(false);
        }
    }

    private static async Task<string> CopyAsync(Stream source, string root, GamePatchEntry file, byte[] buffer, CancellationToken ct)
    {
        var path = FilePath(root, file.Path, create: true);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        var remaining = file.Size;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) != 0)
        {
            if (read > remaining) throw new InvalidDataException($"战双补丁文件超出声明大小：{file.Path}");
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            remaining -= read;
        }
        if (remaining != 0) throw new InvalidDataException($"战双补丁文件被截断：{file.Path}");
        return path;
    }

    private static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
        128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task VerifyAsync(string path, GamePatchEntry file, CancellationToken ct)
    {
        await using var stream = OpenRead(path);
        if (stream.Length != file.Size || !Convert.ToHexStringLower(await MD5.HashDataAsync(stream, ct).ConfigureAwait(false))
            .Equals(file.Md5, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"战双补丁文件校验失败：{file.Path}");
    }

    private static void Publish(string output, string stagingRoot, List<GamePatchEntry> files, CancellationToken ct)
    {
        try
        {
            CheckRoot(stagingRoot);
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var target = FilePath(stagingRoot, file.Path, create: true);
                var part = new FileInfo(target + ".part");
                var hasPart = CheckItem(part, required: false);
                File.Move(GameFilePath.CombineUnderRoot(output, file.Path), target, overwrite: true);
                if (hasPart) File.Delete(part.FullName);
            }
        }
        catch (InvalidDataException ex)
        {
            // 暂存布局损坏不是补丁失败，不能改走会写入相同位置的原文件下载。
            throw new IOException("战双暂存目录已变更，无法写入补丁产物", ex);
        }
    }

    private static bool Overlaps(string a, string b) => a.StartsWith(b, ArchivePathGuard.PathComparison)
        || b.StartsWith(a, ArchivePathGuard.PathComparison);

    private static void CheckRoot(string root)
    {
        var parents = new Stack<DirectoryInfo>();
        for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent) parents.Push(dir);
        foreach (var dir in parents) CheckItem(dir);
    }

    private static string FilePath(string root, string relative, bool create)
    {
        var path = GameFilePath.CombineUnderRoot(root, relative);
        for (var slash = relative.IndexOf('/'); slash >= 0; slash = relative.IndexOf('/', slash + 1))
        {
            var dir = new DirectoryInfo(Path.Combine(root, relative[..slash]));
            if (!CheckItem(dir, required: !create)) Directory.CreateDirectory(dir.FullName);
        }
        CheckItem(new FileInfo(path), required: !create);
        return path;
    }

    private static bool CheckItem(FileSystemInfo item, bool required = true)
    {
        var attributes = item.Attributes;
        if (!required && attributes == (FileAttributes)(-1)) return false;
        if ((attributes & FileAttributes.ReparsePoint) != 0
            || ((attributes & FileAttributes.Directory) != 0) != (item is DirectoryInfo))
            throw new InvalidDataException($"战双补丁路径缺失、类型不符或包含链接：{item.Name}");
        return true;
    }
}
