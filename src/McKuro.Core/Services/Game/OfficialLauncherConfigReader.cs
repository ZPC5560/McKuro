using System.Text;
using System.Text.Json;
using McKuro.Core.Models.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Core.Services.Game;

/// <summary>
/// 读取并解码官方统一启动器 <c>Assets/KRApp.conf</c>（UTF-8 Base64 → 逐字节 XOR 0x63 → UTF-8 JSON），
/// 并将匹配到的游戏条目按白名单与安全规则覆盖到本地渠道预设上。
/// <para>
/// 安全约束：原始文本最大 8 MiB；禁止重复 JSON 字段；不跟随符号链接/ReparsePoint；
/// URL 仅允许官方 CDN 域白名单 HTTPS；渠道 ServerCode 必须与预设完全一致。
/// </para>
/// </summary>
public sealed class OfficialLauncherConfigReader
{
    public const int MaxRawBytes = 8 * 1024 * 1024;
    private const byte XorKey = 0x63;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] AllowedHosts =
    [
        "prod-cn-alicdn-gamestarter.kurogame.com",
        "prod-volcdn-gamestarter.kurogame.xyz",
        "prod-alicdn-gamestarter.kurogame.com",
        "prod-volcdn-gamestarter.kurogame.net",
    ];

    private readonly ILogger<OfficialLauncherConfigReader> _logger;

    public OfficialLauncherConfigReader(ILogger<OfficialLauncherConfigReader>? logger = null)
    {
        _logger = logger ?? NullLogger<OfficialLauncherConfigReader>.Instance;
    }

    /// <summary><c>Assets/KRApp.conf</c> 相对路径。</summary>
    public static string ConfigRelativePath => Path.Combine("Assets", "KRApp.conf");

    /// <summary>
    /// 从版本目录、其直接父目录（容器）、Assets 目录或 <c>KRApp.conf</c> 完整文件路径读取配置。
    /// 文件不存在、超限、重定向或解码/校验失败返回 <see langword="null"/>；取消抛 <see cref="OperationCanceledException"/>。
    /// </summary>
    public async Task<OfficialLauncherBootstrap?> ReadAsync(
        string launcherDirectory, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(launcherDirectory))
        {
            return null;
        }

        try
        {
            var candidates = ResolveCandidatePaths(launcherDirectory);
            foreach (var (configPath, versionDir) in candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (versionDir is null || !IsSafeNonReparseDirectory(versionDir))
                {
                    continue;
                }
                string? configParent = Path.GetDirectoryName(configPath);
                if (!IsSafeNonReparseDirectory(configParent))
                {
                    continue;
                }

                var info = new FileInfo(configPath);
                info.Refresh();
                if (!info.Exists || IsReparse(info) || info.Length <= 0 || info.Length > MaxRawBytes)
                {
                    continue;
                }

                var buffer = new byte[(int)Math.Min(info.Length, MaxRawBytes)];
                int total = 0;
                await using (var stream = new FileStream(
                    configPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                {
                    ct.ThrowIfCancellationRequested();
                    if (stream.Length > MaxRawBytes)
                    {
                        continue;
                    }

                    while (total < buffer.Length)
                    {
                        int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct)
                            .ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }
                        total += read;
                    }

                    if (total == buffer.Length)
                    {
                        // 确认流确实在 buffer.Length 处结束，防止读取期间被继续写入而静默截断。
                        var extra = new byte[1];
                        if (await stream.ReadAsync(extra.AsMemory(0, 1), ct).ConfigureAwait(false) > 0)
                        {
                            continue;
                        }
                    }
                }

                var decoded = Decode(buffer.AsSpan(0, total));
                if (decoded is null)
                {
                    continue;
                }

                return decoded with
                {
                    SourceDirectory = Path.GetFullPath(versionDir),
                    ConfigFilePath = Path.GetFullPath(configPath),
                };
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // 不记录异常消息（可能含文件内容/路径片段），只记异常类型名。
            _logger.LogWarning("KRApp.conf read aborted ({ErrorType})", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>从文件原始字节解码（UTF-8 Base64 文本，允许首尾或中间空白换行）。失败返回 null。</summary>
    public OfficialLauncherBootstrap? Decode(ReadOnlySpan<byte> utf8OrBase64Bytes)
    {
        if (utf8OrBase64Bytes.Length == 0 || utf8OrBase64Bytes.Length > MaxRawBytes)
        {
            return null;
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(utf8OrBase64Bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        return Decode(text);
    }

    /// <summary>从文件原始文本解码（UTF-8 Base64 文本，允许首尾或中间空白换行）。失败返回 null。</summary>
    public OfficialLauncherBootstrap? Decode(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxRawBytes * 4 / 3 + 8)
        {
            return null;
        }

        try
        {
            Span<char> cleaned = text.Length <= 32768 ? stackalloc char[text.Length] : new char[text.Length];
            int cleanedLen = 0;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    continue;
                }
                if (cleanedLen >= cleaned.Length)
                {
                    return null;
                }
                cleaned[cleanedLen++] = c;
            }

            if (cleanedLen == 0 || cleanedLen % 4 != 0)
            {
                return null;
            }

            byte[] compressed = Convert.FromBase64CharArray(cleaned.ToArray(), 0, cleanedLen);
            if (compressed.Length == 0 || compressed.Length > MaxRawBytes)
            {
                return null;
            }

            byte[] plain = new byte[compressed.Length];
            for (int i = 0; i < compressed.Length; i++)
            {
                plain[i] = (byte)(compressed[i] ^ XorKey);
            }

            return ParseJson(plain);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // JsonDocument / GetString 遇到不完整 UTF-16 转义等结构问题
            return null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>按本地预设的 GameId + ResId 匹配渠道并执行字段级安全覆盖。</summary>
    public static ResolvedChannelConfig? ResolveChannel(
        OfficialLauncherBootstrap? bootstrap, GameProfile? profile, GameServerType server)
    {
        if (bootstrap is null || profile is null)
        {
            return null;
        }
        var fallback = profile.FindChannel(server);
        return fallback is null ? null : ResolveChannel(bootstrap, profile, fallback);
    }

    /// <summary>按给定 <paramref name="fallbackChannel"/> 的 GameId + ResId 唯一匹配并覆盖（静态方法，兼容实例与类型名调用）。</summary>
    public static ResolvedChannelConfig? ResolveChannel(
        OfficialLauncherBootstrap? bootstrap,
        GameProfile? profile,
        GameChannelProfile? fallbackChannel)
    {
        if (bootstrap is null || fallbackChannel is null)
        {
            return null;
        }

        OfficialGameEntry? matched = null;
        int matchCount = 0;
        foreach (var game in bootstrap.Games)
        {
            if (game is null)
            {
                continue;
            }
            if (string.Equals(game.GameId, fallbackChannel.GameId, StringComparison.Ordinal)
                && string.Equals(game.ResId, fallbackChannel.ResId, StringComparison.Ordinal))
            {
                matchCount++;
                matched = game;
            }
        }

        // 必须恰好一条命中：0 条（无匹配）或多于 1 条（重复/歧义）一律返回 null，绝不取第一条。
        if (matchCount != 1 || matched is null)
        {
            return null;
        }

        // ServerCode 防跨服映射：格式必须为 1~32 位小写字母/数字/连字符，且与预设 serverCode 完全一致。
        if (!IsValidServerCode(matched.ServerCode)
            || !string.Equals(matched.ServerCode, fallbackChannel.ServerCode, StringComparison.Ordinal))
        {
            return null;
        }

        var indexUrl = IsAllowedOfficialUrl(matched.ConfigUrl) ? matched.ConfigUrl! : fallbackChannel.IndexUrl;
        var backupUrl = IsAllowedOfficialUrl(matched.BackUpConfigUrl) ? matched.BackUpConfigUrl! : fallbackChannel.BackupIndexUrl;
        var launcherAppId = bootstrap.AppId is not null && IsAsciiDigits(bootstrap.AppId, 1, 10)
            ? bootstrap.AppId
            : fallbackChannel.LauncherAppId;
        var launcherAppKey = IsValidAppKey(matched.AppKey) ? matched.AppKey! : fallbackChannel.LauncherAppKey;
        var exeName = IsSafeFileName(matched.GameExeName)
            ? matched.GameExeName!
            : profile?.ExeName ?? "Wuthering Waves.exe";
        var defaultBundle = IsValidBundleName(matched.DefaultBundleName)
            ? matched.DefaultBundleName!
            : IsValidBundleName(profile?.DefaultBundleName) ? profile!.DefaultBundleName : "default";
        var packageStatePath = IsSafeRelativePath(matched.PackageStatePath) ? matched.PackageStatePath : null;

        return new ResolvedChannelConfig(
            matched.GameId,
            matched.ResId,
            launcherAppId,
            launcherAppKey,
            matched.ServerCode!,
            indexUrl,
            backupUrl,
            fallbackChannel.Language,
            exeName,
            defaultBundle,
            packageStatePath,
            matched.KeyFileCheckList,
            matched.Bundles);
    }

    /// <summary>只提供预设渠道时的便捷重载（不需要 GameProfile）。</summary>
    public static ResolvedChannelConfig? ResolveChannel(
        OfficialLauncherBootstrap? bootstrap, GameChannelProfile? fallbackChannel) =>
        ResolveChannel(bootstrap, null, fallbackChannel);

    // ---------------- 解码与模型映射 ----------------

    private static OfficialLauncherBootstrap? ParseJson(byte[] plainUtf8)
    {
        string json;
        try
        {
            json = StrictUtf8.GetString(plainUtf8);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        if (json.Length > 0 && json[0] == '\uFEFF')
        {
            json = json[1..];
        }

        // 先严格解析 JsonDocument 拒绝重复属性与超深嵌套，再做源生成反序列化。
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowDuplicateProperties = false,
            MaxDepth = 32,
        });

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var dto = JsonSerializer.Deserialize(json, OfficialLauncherConfigJsonContext.Default.OfficialLauncherConfigDto);
        if (dto is null
            || string.IsNullOrWhiteSpace(dto.AppId)
            || string.IsNullOrWhiteSpace(dto.AppKey)
            || string.IsNullOrWhiteSpace(dto.LauncherIdentity)
            || dto.Games is null)
        {
            return null;
        }

        var games = new List<OfficialGameEntry>(dto.Games.Count);
        foreach (var item in dto.Games)
        {
            // games 数组中出现非对象/null 元素属于畸形结构，拒绝整份配置。
            if (item is null)
            {
                return null;
            }

            // 个别未关注的预约游戏缺少 gameId/resId：跳过该条目而不拖垮整份文件。
            if (string.IsNullOrWhiteSpace(item.GameId) || string.IsNullOrWhiteSpace(item.ResId))
            {
                continue;
            }

            games.Add(new OfficialGameEntry(
                item.GameId,
                item.ResId,
                item.PkgId,
                item.GameIdentity,
                item.AppKey,
                item.ServerCode,
                item.GameExeName,
                IsSafeRelativePath(item.GameDirName) ? item.GameDirName : null,
                item.GameName,
                item.GameStatus,
                item.ConfigUrl,
                item.BackUpConfigUrl,
                item.DefaultBundleName,
                item.PackageStatePath,
                item.KeyFileCheckList,
                item.Bundles));
        }

        return new OfficialLauncherBootstrap(
            dto.AppId,
            dto.AppKey,
            dto.LauncherConfigUrl,
            dto.LauncherBackUpConfigUrl,
            dto.LauncherIdentity,
            dto.DefaultActiveGameId,
            games);
    }

    // ---------------- 路径解析与文件安全 ----------------

    private static List<(string ConfigPath, string? VersionDir)> ResolveCandidatePaths(string input)
    {
        var result = new List<(string, string?)>();
        string full = Path.GetFullPath(input);

        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fileName = Path.GetFileName(trimmed);
        bool isConfFilePath = fileName.Equals("KRApp.conf", StringComparison.OrdinalIgnoreCase)
            || File.Exists(full);

        if (isConfFilePath)
        {
            string? parent = Path.GetDirectoryName(full);
            if (parent is not null)
            {
                string? versionDir = Path.GetFileName(parent).Equals("Assets", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(parent)
                    : parent;
                result.Add((full, versionDir));
            }
            return result;
        }

        if (!Directory.Exists(full) || !IsSafeNonReparseDirectory(full))
        {
            return result;
        }

        // 1. 传入 Assets 目录本身：父目录即版本目录。
        string dirName = Path.GetFileName(trimmed);
        if (dirName.Equals("Assets", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(full) is { } assetParent)
        {
            result.Add((Path.Combine(full, "KRApp.conf"), assetParent));
        }

        // 2. 传入版本目录本身：<dir>/Assets/KRApp.conf。
        result.Add((Path.Combine(full, ConfigRelativePath), full));

        // 3. 传入直接父目录（容器）：只枚举直属一级普通子目录（非 ReparsePoint），不递归。
        var children = new List<string>();
        try
        {
            foreach (string child in Directory.EnumerateDirectories(full))
            {
                var childInfo = new DirectoryInfo(child);
                if (!IsReparse(childInfo))
                {
                    children.Add(child);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result;
        }

        // 优先可解析的最新版本号，其次名称字典序降序。
        foreach (string child in children
            .OrderByDescending(c => ParseVersionOrNull(Path.GetFileName(c)) ?? new Version(0, 0))
            .ThenByDescending(c => Path.GetFileName(c), StringComparer.OrdinalIgnoreCase))
        {
            result.Add((Path.Combine(child, ConfigRelativePath), child));
        }

        return result;
    }

    private static Version? ParseVersionOrNull(string name) =>
        Version.TryParse(name, out var v) ? v : null;

    private static bool IsReparse(FileSystemInfo info)
    {
        try
        {
            return info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool IsSafeNonReparseDirectory(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return false;
        }
        var info = new DirectoryInfo(dir);
        return !IsReparse(info);
    }

    // ---------------- 覆盖字段校验 ----------------

    private static bool IsValidServerCode(string? code)
    {
        if (string.IsNullOrEmpty(code) || code.Length is < 1 or > 32)
        {
            return false;
        }
        foreach (char c in code)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllowedOfficialUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048)
        {
            return false;
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return false;
        }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort || uri.Port != 443)
        {
            return false;
        }
        if (uri.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        bool hostAllowed = false;
        foreach (string host in AllowedHosts)
        {
            if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                hostAllowed = true;
                break;
            }
        }
        if (!hostAllowed)
        {
            return false;
        }

        // 检查原始字符串中的路径段，防止 Uri 规范化把 ../ 折叠后绕过检测。
        string raw = value.Trim();
        int schemeSep = raw.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep < 0)
        {
            return false;
        }
        int pathStart = raw.IndexOf('/', schemeSep + 3);
        if (pathStart >= 0)
        {
            int pathEnd = raw.Length;
            int q = raw.IndexOfAny(['?', '#'], pathStart);
            if (q >= 0)
            {
                pathEnd = q;
            }
            string rawPath = raw[pathStart..pathEnd];
            if (rawPath.Contains('\\', StringComparison.Ordinal))
            {
                return false;
            }
            foreach (string segment in rawPath.Split('/'))
            {
                string decodedSegment = Uri.UnescapeDataString(segment);
                if (decodedSegment is ".." or "."
                    || decodedSegment.Contains('/', StringComparison.Ordinal)
                    || decodedSegment.Contains('\\', StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsAsciiDigits(string value, int minLength, int maxLength)
    {
        if (value.Length < minLength || value.Length > maxLength)
        {
            return false;
        }
        foreach (char c in value)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsValidAppKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length is < 16 or > 64)
        {
            return false;
        }
        foreach (char c in key)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c is '_' or '-';
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsSafeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }
        foreach (char c in name)
        {
            if (c is '/' or '\\' or ':' || char.IsControl(c))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsValidBundleName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length is < 1 or > 32)
        {
            return false;
        }
        foreach (char c in name)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c is '_' or '-';
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        if (path[0] is '/' or '\\' || path.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }
        if (Path.IsPathRooted(path))
        {
            return false;
        }
        foreach (char c in path)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }
        string[] segments = path.Split(['/', '\\'], StringSplitOptions.None);
        foreach (string segment in segments)
        {
            if (segment.Length == 0 || segment == "..")
            {
                return false;
            }
        }
        return true;
    }
}
