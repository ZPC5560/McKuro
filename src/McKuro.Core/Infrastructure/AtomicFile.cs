using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace McKuro.Core.Infrastructure;

/// <summary>
/// 崩溃安全的原子落盘工具：先写入同目录一次性临时文件并 <c>Flush(flushToDisk: true)</c> 刷盘，
/// 再以 <see cref="File.Move(string, string, bool)"/> 原子替换目标文件。
/// 当 <c>privateMode = true</c> 且位于非 Windows 平台时，创建文件/目录即收紧为 0600/0700 权限。
/// </summary>
public static class AtomicFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static void WriteAllText(string path, string content, bool privateMode = false)
        => WriteAllBytes(path, Utf8NoBom.GetBytes(content), privateMode);

    public static Task WriteAllTextAsync(
        string path,
        string content,
        CancellationToken ct = default,
        bool privateMode = false)
        => WriteAllBytesAsync(path, Utf8NoBom.GetBytes(content), ct, privateMode);

    public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes, bool privateMode = false)
    {
        var fullPath = Path.GetFullPath(path);
        EnsureParentDirectory(fullPath, privateMode);
        var tempPath = GetTempPath(fullPath);
        try
        {
            using (var fs = new FileStream(tempPath, CreateTempStreamOptions(privateMode, asyncIo: false)))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            FinalizeAtomicReplace(tempPath, fullPath, privateMode);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    public static async Task WriteAllBytesAsync(
        string path,
        ReadOnlyMemory<byte> bytes,
        CancellationToken ct = default,
        bool privateMode = false)
    {
        var fullPath = Path.GetFullPath(path);
        EnsureParentDirectory(fullPath, privateMode);
        var tempPath = GetTempPath(fullPath);
        try
        {
            await using (var fs = new FileStream(tempPath, CreateTempStreamOptions(privateMode, asyncIo: true)))
            {
                await fs.WriteAsync(bytes, ct).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }
            FinalizeAtomicReplace(tempPath, fullPath, privateMode);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>流式直写源生成 JSON 到临时文件并刷盘后原子替换，避免大对象分配中间字符串与字节数组。</summary>
    public static void WriteJson<T>(string path, T value, JsonTypeInfo<T> typeInfo, bool privateMode = false)
    {
        var fullPath = Path.GetFullPath(path);
        EnsureParentDirectory(fullPath, privateMode);
        var tempPath = GetTempPath(fullPath);
        try
        {
            using (var fs = new FileStream(tempPath, CreateTempStreamOptions(privateMode, asyncIo: false)))
            {
                JsonSerializer.Serialize(fs, value, typeInfo);
                fs.Flush(flushToDisk: true);
            }
            FinalizeAtomicReplace(tempPath, fullPath, privateMode);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>将损坏文件改名隔离为 <c>&lt;name&gt;.corrupt-yyyyMMddHHmmss</c>（冲突时递增后缀），失败静默。</summary>
    public static string? Quarantine(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(path);
        var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
        var baseTarget = $"{fullPath}.corrupt-{stamp}";
        var target = baseTarget;
        for (var i = 1; File.Exists(target); i++)
        {
            target = $"{baseTarget}-{i}";
        }

        try
        {
            File.Move(fullPath, target);
            return target;
        }
        catch
        {
            return null;
        }
    }

    private static string GetTempPath(string fullPath)
    {
        var dir = Path.GetDirectoryName(fullPath)!;
        var file = Path.GetFileName(fullPath);
        return Path.Combine(dir, $".{file}.{Guid.NewGuid():N}.tmp");
    }

    private static FileStreamOptions CreateTempStreamOptions(bool privateMode, bool asyncIo)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 65536,
            Options = asyncIo ? FileOptions.Asynchronous : FileOptions.None,
        };
        if (privateMode && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        return options;
    }

    private static void EnsureParentDirectory(string fullPath, bool privateMode)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(dir) || Directory.Exists(dir))
        {
            return;
        }

        if (privateMode && !OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static void FinalizeAtomicReplace(string tempPath, string fullPath, bool privateMode)
    {
        if (privateMode && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(tempPath, fullPath, overwrite: true);

        if (privateMode && !OperatingSystem.IsWindows() && new FileInfo(fullPath).LinkTarget is null)
        {
            File.SetUnixFileMode(fullPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 临时文件清理失败不掩盖原始异常
        }
    }
}
