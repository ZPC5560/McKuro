using System.Text;

namespace McKuro.Core.Services.Game;

/// <summary>战双独立安装：只接管本次发行与安装方式的私有断点，整目录落位前不触碰最终路径。</summary>
internal sealed class PunishInstallTarget
{
    private const string CacheName = ".McKuro-PGR";
    private const string SessionName = "session";
    private const string LockName = "install.lock";
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly string _parent;
    private readonly string _cache;
    private readonly byte[] _session;
    private readonly byte[] _receipt;
    private readonly HashSet<string> _files = new(Paths);
    private readonly HashSet<string> _directories = new(Paths);
    private readonly HashSet<string>? _packages;
    private FileStream? _lease;

    internal string StagingRoot { get; }
    internal string PackageRoot => Path.Combine(_cache, "packages");
    internal string FinalRoot { get; }
    internal bool HasCache { get; private set; }

    private PunishInstallTarget(string parent, PunishRelease release, PunishUpdateScan? copy, string? source)
    {
        _parent = parent;
        _cache = Path.Combine(parent, CacheName);
        StagingRoot = Path.Combine(_cache, "files");
        FinalRoot = Path.Combine(parent, $"PGR-{release.Channel.ResId}");
        var identity = PunishReceipt.Content(release);
        _session = Encoding.UTF8.GetBytes("McKuro-PGR/1\n" + identity);
        _receipt = Encoding.UTF8.GetBytes(identity);
        if (copy is not null)
        {
            var pathId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(source!)));
            _session = Encoding.UTF8.GetBytes($"McKuro-PGR/copy/1\n{identity}\n{copy.Preview.InstalledVersion}\n{copy.Patch.IndexFileMd5}\n{pathId}");
            _packages = copy.Patch.DiffGroups.Select(g => g.Package.Path)
                .Concat(copy.Patch.ZipPackages.Select(z => z.Package.Path)).ToHashSet(StringComparer.Ordinal);
        }
        else if (release.InstallZip is { } zip)
        {
            _session = Encoding.UTF8.GetBytes($"McKuro-PGR/zip/1\n{identity}\n{zip.IndexFileMd5!.ToLowerInvariant()}");
            _packages = zip.ZipPackages.Select(z => z.Package.Path).ToHashSet(StringComparer.Ordinal);
        }

        foreach (var entry in release.Manifest.Files)
        {
            var path = GameFilePath.CombineUnderRoot(StagingRoot, entry.Path);
            if (path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || !_files.Add(path))
                throw new InvalidDataException($"战双资源路径冲突：{entry.Path}");
            while (Path.GetDirectoryName(path) is { } dir && !Paths.Equals(dir, StagingRoot) && _directories.Add(dir))
                path = dir;
        }
        var receipt = Path.Combine(StagingRoot, PunishReceipt.FileName);
        if (_files.Count == 0 || _files.Contains(receipt) || _directories.Contains(receipt) || _files.Overlaps(_directories))
            throw new InvalidDataException("战双清单为空或与安装路径冲突");
    }

    // 这里只选清单，不读取断点内容。先排除重定向，之后仍须 Inspect 逐字核对身份并检查全部暂存文件。
    internal static bool IsLooseResume(string parent)
    {
        var root = NormalizeParent(parent);
        return CheckParent(root) && !Entries(Path.Combine(root, CacheName)).Any(i => i.Name == "packages");
    }

    private static string NormalizeParent(string parent)
    {
        if (string.IsNullOrWhiteSpace(parent) || !Path.IsPathFullyQualified(parent) || parent.Contains('\0'))
            throw new InvalidDataException("请选择已存在的绝对路径作为战双安装父目录");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        if (Directory.GetParent(root) is null)
            throw new InvalidDataException("不能直接安装到磁盘根目录");
        return root;
    }

    internal static PunishInstallTarget Inspect(string parent, PunishRelease release, CancellationToken ct = default,
        PunishUpdateScan? copy = null, string? source = null)
    {
        var target = new PunishInstallTarget(NormalizeParent(parent), release, copy, source);
        if (target.CheckParent())
        {
            target.CheckSession();
            target.CheckFiles(committing: false, ct);
            target.HasCache = true;
        }
        return target;
    }

    /// <summary>调用者持有独占句柄直到提交或中断。锁在 files 之外，不随游戏目录移动。</summary>
    internal IDisposable Begin(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var resume = CheckParent();
        if (resume)
            CheckSession();
        if (resume != HasCache) throw new IOException("安装目录发生变化，请重新预检");
        if (!resume)
        {
            Directory.CreateDirectory(_cache);
            if (!CheckParent() || Entries(_cache).Any())
                throw new IOException("战双暂存目录已被占用");
        }

        var lease = new FileStream(Path.Combine(_cache, LockName), resume ? FileMode.Open : FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (!resume)
            {
                Directory.CreateDirectory(StagingRoot);
                if (_packages is not null) Directory.CreateDirectory(PackageRoot);
                WriteNew(Path.Combine(_cache, SessionName), _session);
            }
            CheckLockedLayout();
            if (resume) CheckFiles(committing: false, ct);
            return _lease = lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>由调用者完成内容校验；此处只复核清单边界及完整性，不再哈希。</summary>
    internal void Commit() => Commit(default);

    internal void Commit(CancellationToken ct)
    {
        if (_lease is not { CanRead: true }) throw new IOException("未持有战双安装锁");
        CheckLockedLayout();
        var hasReceipt = CheckFiles(committing: true, ct);
        CheckLockedLayout(); // 大清单遍历期间，父目录或断点可能已被外部修改。
        ct.ThrowIfCancellationRequested();
        // 失败包、未再选用的断点不跟随副本发布，也不永久占用目标盘。只清理会话已核验的文件。
        if (_packages is not null)
        {
            CheckPackages(clear: true);
            ct.ThrowIfCancellationRequested();
        }
        if (!hasReceipt)
            WriteNew(Path.Combine(StagingRoot, PunishReceipt.FileName), _receipt);
        Directory.Move(StagingRoot, FinalRoot);
    }

    internal void RecheckCache(CancellationToken ct, bool packagesOnly = false)
    {
        ct.ThrowIfCancellationRequested();
        if (_lease is not { CanRead: true }) throw new IOException("未持有战双安装锁");
        CheckLockedLayout();
        if (!packagesOnly) CheckFiles(committing: false, ct);
    }

    private void CheckLockedLayout()
    {
        if (!CheckParent()) throw new InvalidDataException("战双暂存目录已丢失");
        CheckSession();
    }

    private bool CheckParent() => CheckParent(_parent);

    private static bool CheckParent(string root)
    {
        var parent = new DirectoryInfo(root);
        if (!parent.Exists) throw new InvalidDataException("战双安装父目录不存在");
        for (var dir = parent; dir is not null; dir = dir.Parent)
        {
            RejectLink(dir);
            if (dir.Name.Equals(CacheName, StringComparison.OrdinalIgnoreCase)
                || File.Exists(Path.Combine(dir.FullName, GameCatalog.WavesExeName))
                || File.Exists(Path.Combine(dir.FullName, GameCatalog.PunishExeName))
                || File.Exists(Path.Combine(dir.FullName, GamePathResolver.ExeClientRelative)))
                throw new InvalidDataException("不能在游戏目录或安装缓存中嵌套安装");
        }

        var found = false;
        foreach (var item in Entries(root))
        {
            if (item is not DirectoryInfo { Name: CacheName })
                throw new InvalidDataException("请选择空目录，不能覆盖已有安装或其他内容");
            found = true;
        }
        return found;
    }

    private void CheckSession()
    {
        var count = 0;
        foreach (var item in Entries(_cache))
        {
            if (item is FileInfo { Name: SessionName } marker)
                RequireContent(marker, _session);
            else if (_packages is not null && item is DirectoryInfo { Name: "packages" })
                CheckPackages();
            else if (item is not (FileInfo { Name: LockName, Length: 0 } or DirectoryInfo { Name: "files" }))
                throw new InvalidDataException($"战双断点中有未知内容：{item.Name}");
            count++;
        }
        if (count != (_packages is null ? 3 : 4)) throw new InvalidDataException("战双安装断点不完整");
    }

    private void CheckPackages(bool clear = false)
    {
        foreach (var item in Entries(PackageRoot))
        {
            // 异常退出时可能留有上次的合成临时目录。绝不复用、递归清理或发布它。
            if (item is DirectoryInfo && item.Name.StartsWith("work-", StringComparison.Ordinal)
                && Guid.TryParseExact(item.Name[5..], "N", out _)) continue;
            if (item is FileInfo file && (_packages!.Contains(item.Name)
                || (item.Name.EndsWith(".part", StringComparison.Ordinal) && _packages.Contains(item.Name[..^5]))
                || (item.Name.EndsWith(".fallback", StringComparison.Ordinal) && file.Length == 0
                    && _packages.Contains(item.Name[..^9]))))
            {
                if (clear) file.Delete();
                continue;
            }
            throw new InvalidDataException("战双更新缓存中有非预期内容");
        }
    }

    // 可能已写入回执但未能移动目录。即使回执相符，也不能跳过文件检查或直接视为安装成功。
    private bool CheckFiles(bool committing, CancellationToken ct)
    {
        var missing = committing ? new HashSet<string>(_files, Paths) : null;
        var receipt = Path.Combine(StagingRoot, PunishReceipt.FileName);
        var hasReceipt = false;
        Visit(StagingRoot);
        if (missing?.Count > 0) throw new InvalidDataException("战双暂存文件不完整");
        return hasReceipt;

        void Visit(string directory)
        {
            foreach (var item in Entries(directory))
            {
                ct.ThrowIfCancellationRequested();
                var path = item.FullName;
                if (item is DirectoryInfo && _directories.Contains(path))
                    Visit(path);
                else if (item is FileInfo file && Paths.Equals(path, receipt))
                {
                    RequireContent(file, _receipt);
                    hasReceipt = true;
                }
                else if (item is FileInfo && (missing?.Remove(path) ?? _files.Contains(path)))
                    continue;
                else if (item is FileInfo && path.EndsWith(".part", StringComparison.Ordinal) && _files.Contains(path[..^5]))
                {
                    if (!committing) continue;
                    // 分包安装中断时可能尚未清理旧片段，仅整轮复检通过后允许丢弃。
                    if (_packages is null || !File.Exists(path[..^5])) throw new InvalidDataException("战双暂存中有残留断点");
                    item.Delete();
                }
                else
                    throw new InvalidDataException($"战双暂存中有非预期内容：{item.Name}");
            }
        }
    }

    private static IEnumerable<FileSystemInfo> Entries(string directory)
    {
        foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            RejectLink(item);
            yield return item;
        }
    }

    private static void RejectLink(FileSystemInfo item)
    {
        if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"战双安装路径不能包含链接或重解析点：{item.Name}");
    }

    private static void RequireContent(FileInfo file, byte[] expected)
    {
        if (file.Length != expected.Length || !File.ReadAllBytes(file.FullName).AsSpan().SequenceEqual(expected))
            throw new InvalidDataException("战双断点或回执与当前游戏、渠道、版本或索引不符");
    }

    private static void WriteNew(string path, byte[] content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }
}
