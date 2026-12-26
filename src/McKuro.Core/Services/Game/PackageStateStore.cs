using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace McKuro.Core.Services.Game;

/// <summary>包体类型（对应 PackageState.json 中 packageType 的 max/min）。</summary>
public enum GamePackageType
{
    /// <summary>全量包（max）。</summary>
    Full = 0,

    /// <summary>精简包（min）。</summary>
    Minimal = 1,
}

/// <summary>
/// 读写官方启动器的 PackageState.json（默认 <c>Client/Saved/LauncherBridge/PackageState.json</c>）。
/// <para>
/// 安全与兼容约束：路径必须解析在 gameRootDir 内，拒绝任意一级 ReparsePoint/符号链接；
/// 文件上限 1 MiB；已存在文件若损坏或超限则拒绝覆盖；保留其它 bundle、未知字段与原 schemaVersion；
/// 按全路径串行化写入并使用唯一临时文件原子替换。
/// </para>
/// </summary>
public sealed class PackageStateStore
{
    /// <summary>PackageState.json 最大允许字节数（1 MiB）。</summary>
    public const int MaxFileBytes = 1024 * 1024;

    private const string PackageTypeProperty = "packageType";
    private const string UpdatedAtProperty = "updatedAtUtc";
    private const string TiersProperty = "tiers";
    private const string SchemaVersionProperty = "schemaVersion";

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> PathLocks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>GamePackageType → JSON 取值（Full=max, Minimal=min, null=null）。</summary>
    public static string? ToValue(GamePackageType? type) => type switch
    {
        GamePackageType.Full => "max",
        GamePackageType.Minimal => "min",
        _ => null,
    };

    /// <summary>JSON 取值 → GamePackageType（忽略大小写与首尾空白；无法识别返回 null）。</summary>
    public static GamePackageType? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim() switch
        {
            var s when s.Equals("min", StringComparison.OrdinalIgnoreCase) => GamePackageType.Minimal,
            var s when s.Equals("max", StringComparison.OrdinalIgnoreCase) => GamePackageType.Full,
            _ => null,
        };
    }

    /// <summary>
    /// 纯词法解析目标全路径（不触碰磁盘）：要求 gameRootDir 非空、relativePath 为非空安全相对路径，
    /// 不含盘符/根路径/「..」段，且最终全路径严格位于 gameRootDir 之下。
    /// </summary>
    public static bool TryResolvePath(string? gameRootDir, string? relativePath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(gameRootDir) || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        if (relativePath[0] is '/' or '\\' || relativePath.Contains(':', StringComparison.Ordinal) || Path.IsPathRooted(relativePath))
        {
            return false;
        }

        foreach (char c in relativePath)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        string[] segments = relativePath.Split(['/', '\\'], StringSplitOptions.None);
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment == "..")
            {
                return false;
            }
        }

        try
        {
            string rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRootDir));
            string candidate = Path.GetFullPath(Path.Combine(rootFull, relativePath));
            string prefix = rootFull + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!candidate.StartsWith(prefix, comparison))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>读取指定 bundle 的 packageType；任何缺失/非法/IO/权限/JSON 损坏/重定向均返回 null。</summary>
    public Task<GamePackageType?> ReadAsync(
        string? gameRootDir, string? relativePath, string? bundleName, CancellationToken ct = default) =>
        ReadCoreAsync(gameRootDir, relativePath, bundleName, ct);

    private async Task<GamePackageType?> ReadCoreAsync(
        string? gameRootDir, string? relativePath, string? bundleName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(bundleName) || !TryResolvePath(gameRootDir, relativePath, out string fullPath))
        {
            return null;
        }

        string rootFull = Path.GetFullPath(gameRootDir!);
        string? parentDir = Path.GetDirectoryName(fullPath);
        SemaphoreSlim gate = PathLocks.GetOrAdd(fullPath, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (parentDir is null || !TryEnsureSafeDirectories(rootFull, parentDir, createMissing: false) || IsTargetReparseOrDirectory(fullPath))
            {
                return null;
            }

            byte[] bytes = await ReadBoundedBytesAsync(fullPath, ct).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return null;
            }

            JsonNode? rootNode = JsonNode.Parse(bytes);
            if (rootNode is not JsonObject root
                || root[TiersProperty] is not JsonObject tiers
                || tiers[bundleName] is not JsonObject bundleNode
                || bundleNode[PackageTypeProperty] is not JsonValue valueNode
                || !valueNode.TryGetValue<string>(out string? packageType))
            {
                return null;
            }

            return Parse(packageType);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>写入指定 bundle 的 packageType；保留其余 bundle 与未知字段；非法/损坏/重定向/IO 失败返回 false。</summary>
    public Task<bool> WriteAsync(
        string? gameRootDir, string? relativePath, string? bundleName, GamePackageType type, CancellationToken ct = default) =>
        WriteCoreAsync(gameRootDir, relativePath, bundleName, type, ct);

    private async Task<bool> WriteCoreAsync(
        string? gameRootDir, string? relativePath, string? bundleName, GamePackageType type, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsValidBundleName(bundleName) || ToValue(type) is not { } packageTypeValue
            || !TryResolvePath(gameRootDir, relativePath, out string fullPath))
        {
            return false;
        }

        string rootFull = Path.GetFullPath(gameRootDir!);
        string? parentDir = Path.GetDirectoryName(fullPath);
        if (parentDir is null)
        {
            return false;
        }

        SemaphoreSlim gate = PathLocks.GetOrAdd(fullPath, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        string? tempPath = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!TryEnsureSafeDirectories(rootFull, parentDir, createMissing: true) || IsTargetReparseOrDirectory(fullPath))
            {
                return false;
            }

            JsonObject root;
            if (File.Exists(fullPath))
            {
                byte[] existingBytes = await ReadBoundedBytesAsync(fullPath, ct).ConfigureAwait(false);
                if (existingBytes.Length == 0)
                {
                    // 已存在但为空/超限：视为不可信内容，拒绝覆盖
                    return false;
                }

                JsonNode? parsed = JsonNode.Parse(existingBytes);
                if (parsed is not JsonObject existingRoot)
                {
                    return false;
                }

                root = existingRoot;
            }
            else
            {
                root = new JsonObject();
            }

            ct.ThrowIfCancellationRequested();

            if (!root.ContainsKey(SchemaVersionProperty))
            {
                root[SchemaVersionProperty] = 1;
            }

            JsonObject tiers;
            if (root[TiersProperty] is null)
            {
                tiers = new JsonObject();
                root[TiersProperty] = tiers;
            }
            else if (root[TiersProperty] is JsonObject existingTiers)
            {
                tiers = existingTiers;
            }
            else
            {
                // tiers 字段类型异常（非对象），拒绝清空用户数据
                return false;
            }

            JsonObject targetBundle = tiers[bundleName!] as JsonObject ?? new JsonObject();
            targetBundle[PackageTypeProperty] = packageTypeValue;
            targetBundle[UpdatedAtProperty] = DateTime.UtcNow.ToString("O");
            tiers[bundleName!] = targetBundle;

            byte[] outputBytes = SerializeWithoutReflection(root);

            tempPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            await using (var stream = new FileStream(
                tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(outputBytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            // Move 前最后检查取消与重定向，保证取消时不产生半成品目标文件
            ct.ThrowIfCancellationRequested();
            if (IsTargetReparseOrDirectory(fullPath))
            {
                return false;
            }

            File.Move(tempPath, fullPath, overwrite: true);
            tempPath = null;
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // 临时文件尽力清理
                }
            }

            gate.Release();
        }
    }

    private static bool IsValidBundleName(string? bundleName)
    {
        if (string.IsNullOrEmpty(bundleName) || bundleName.Length is < 1 or > 32)
        {
            return false;
        }

        foreach (char c in bundleName)
        {
            if (c is '/' or '\\' || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(string path, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxFileBytes)
        {
            return [];
        }

        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MaxFileBytes)
        {
            return [];
        }

        byte[] buffer = new byte[MaxFileBytes + 1];
        int total = 0;
        while (total < buffer.Length)
        {
            ct.ThrowIfCancellationRequested();
            int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        if (total > MaxFileBytes)
        {
            return [];
        }

        Array.Resize(ref buffer, total);
        return buffer;
    }

    private static bool TryEnsureSafeDirectories(string rootFull, string targetDirFull, bool createMissing)
    {
        var current = new DirectoryInfo(targetDirFull);
        bool reachedRoot = false;
        while (current is not null)
        {
            if (current.Exists)
            {
                if ((current.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return false;
                }
            }
            else if (!createMissing)
            {
                return false;
            }

            if (current.FullName.Equals(rootFull, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                reachedRoot = true;
                break;
            }

            current = current.Parent;
        }

        if (!reachedRoot)
        {
            return false;
        }

        if (createMissing && !Directory.Exists(targetDirFull))
        {
            Directory.CreateDirectory(targetDirFull);
        }

        // 复核 gameRootDir 到目标父目录的每一级均为真实普通目录
        current = new DirectoryInfo(targetDirFull);
        while (current is not null)
        {
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            if (current.FullName.Equals(rootFull, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    private static bool IsTargetReparseOrDirectory(string fullPath)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(fullPath);
            return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static byte[] SerializeWithoutReflection(JsonNode root)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            WriteNode(writer, root);
        }

        return ms.ToArray();
    }

    private static void WriteNode(Utf8JsonWriter writer, JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, JsonNode?> pair in obj)
                {
                    writer.WritePropertyName(pair.Key);
                    if (pair.Value is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        WriteNode(writer, pair.Value);
                    }
                }

                writer.WriteEndObject();
                break;

            case JsonArray array:
                writer.WriteStartArray();
                foreach (JsonNode? item in array)
                {
                    if (item is null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        WriteNode(writer, item);
                    }
                }

                writer.WriteEndArray();
                break;

            case JsonValue value:
                if (value.TryGetValue<JsonElement>(out JsonElement element))
                {
                    element.WriteTo(writer);
                }
                else if (value.TryGetValue<string>(out string? text))
                {
                    writer.WriteStringValue(text);
                }
                else if (value.TryGetValue<bool>(out bool flag))
                {
                    writer.WriteBooleanValue(flag);
                }
                else if (value.TryGetValue<long>(out long longValue))
                {
                    writer.WriteNumberValue(longValue);
                }
                else if (value.TryGetValue<int>(out int intValue))
                {
                    writer.WriteNumberValue(intValue);
                }
                else if (value.TryGetValue<ulong>(out ulong ulongValue))
                {
                    writer.WriteNumberValue(ulongValue);
                }
                else if (value.TryGetValue<double>(out double doubleValue))
                {
                    writer.WriteNumberValue(doubleValue);
                }
                else if (value.TryGetValue<decimal>(out decimal decimalValue))
                {
                    writer.WriteNumberValue(decimalValue);
                }
                else
                {
                    writer.WriteNullValue();
                }

                break;
        }
    }
}
