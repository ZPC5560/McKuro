using System.Text.Json;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

internal sealed record PunishRelease(GameChannelProfile Channel, string Version, string IndexMd5, GameManifest Manifest)
{
    // 仅改变获取文件的方式。回执和最终复检始终以正式散文件清单为准。
    internal GamePatchPlan? InstallZip { get; init; }
}

/// <summary>战双全新安装只接受正式包的纯文件清单，不把历史补丁当作整包，也不跳过损坏的行。</summary>
internal static class PunishFullManifest
{
    private const string EmptyMd5 = "d41d8cd98f00b204e9800998ecf8427e";

    internal static async Task<PunishRelease> LoadAsync(GameManifestLoader loader, GameChannelProfile channel,
        KuroResourcePackIndex index, KuroResourcePack pack, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // patchConfig 仅描述历史差分；任何安装路线都先加载包本身的完整清单。
        // 两个发布目录的随机 ID 可以不同，路径中的容器号是 LauncherAppId 而非本地记录的 ResId。
        var prefix = $"launcher/game/{channel.GameId}/{channel.LauncherAppId}/{pack.Version}/";
        if (index.Config?.KeyFileCheckList is not [GameCatalog.PunishExeName]
            || pack.Version is not { } version || pack.Size is not long size || size <= 0 || pack.UnCompressSize != size
            || pack.IndexFileMd5 is not { } hash || !IsMd5(hash)
            || !IsReleasePath(pack.IndexFile, prefix, "/default/indexFile.json")
            || !IsReleasePath(pack.BaseUrl, prefix, "/zip/"))
        {
            throw new InvalidDataException("战双正式包信息不完整或与所选渠道不符");
        }

        var (payload, cdn) = await LoadVerifiedAsync(loader, channel, index, pack.IndexFile!, hash, ct).ConfigureAwait(false);
        try
        {
            var manifest = Parse(payload, version, size, cdn + "/" + pack.BaseUrl, ct);
            return new(channel, version, hash.ToLowerInvariant(), manifest);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidDataException("无法解析战双整包清单", ex);
        }
    }

    internal static async Task<GamePatchPlan> LoadZipAsync(GameManifestLoader loader, PunishRelease full,
        KuroResourcePackIndex index, KuroResourcePack pack, JsonElement config, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        KuroPatchConfig? zip;
        try
        {
            zip = config.Deserialize(GameJsonContext.Default.KuroPatchConfig);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("战双压缩安装配置格式无效", ex);
        }

        // 路径只从已校验的正式清单推导。与历史 ZIP 不同，这里必须是本次发布版本。
        var prefix = pack.IndexFile![..^"indexFile.json".Length] + full.Version + "/";
        if (zip is null || zip.Version != full.Version || zip.IndexFile != prefix + "indexFile.json"
            || zip.BaseUrl != prefix + "resources" || zip.Size is not > 0 || zip.UnCompressSize is not > 0
            || zip.IndexFileMd5 is not { } hash || !IsMd5(hash))
            throw new InvalidDataException("战双压缩安装配置与正式包不符");

        var (payload, cdn) = await LoadVerifiedAsync(loader, full.Channel, index, zip.IndexFile, hash, ct)
            .ConfigureAwait(false);
        var plan = PunishPatchManifest.Parse(payload, full, zip, cdn + "/" + zip.BaseUrl + "/", ct, pack.BaseUrl,
            fullInstall: true);
        if (zip.Ext?.MaxFileSize is { } max && max != plan.ZipPackages.Max(z => z.Package.Size))
            throw new InvalidDataException("战双压缩安装的最大包大小与清单不符");
        return plan;
    }

    internal static async Task<(byte[] Payload, string Cdn)> LoadVerifiedAsync(GameManifestLoader loader,
        GameChannelProfile channel, KuroResourcePackIndex index, string relative, string hash, CancellationToken ct)
    {
        var cdns = (index.CdnList ?? [])
            .Where(c => c?.Url is { Length: > 0 } && c.P >= 0)
            .OrderBy(c => c.P == 0 ? int.MaxValue : c.P)
            .Select(c => c.Url.TrimEnd('/').ToLowerInvariant())
            .Where(cdn => IsReleaseCdn(channel.ServerType, cdn))
            .Distinct(StringComparer.Ordinal);
        foreach (var cdn in cdns)
        {
            ct.ThrowIfCancellationRequested();
            byte[] payload;
            try
            {
                payload = await loader.LoadResourcePackPayloadAsync(cdn + "/" + relative, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                continue;
            }

            // 只在网络不可用时换源；收到的内容不符合索引时不能改走未锁定的清单。
            ct.ThrowIfCancellationRequested();
            if (!GameManifestLoader.HashMatches(payload, hash))
                throw new InvalidDataException("战双文件清单 MD5 校验失败");
            return (payload, cdn);
        }
        throw new InvalidDataException("战双文件清单没有可用的 CDN");
    }

    private static bool IsReleasePath(string? path, string prefix, string suffix) =>
        path is not null && path.Length > prefix.Length + suffix.Length
        && path.StartsWith(prefix, StringComparison.Ordinal) && path.EndsWith(suffix, StringComparison.Ordinal)
        && ResourceLevelService.IsSafePackName(path[prefix.Length..^suffix.Length]);

    private static bool IsReleaseCdn(GameServerType server, string cdn) => server switch
    {
        GameServerType.Official or GameServerType.Bilibili => cdn is
            "https://zspms-alicdn-gamestarter.kurogame.com" or "https://zspms-txcdn-gamestarter.kurogame.com"
            or "https://zspms-volcdn-gamestarter.kurogame.com",
        GameServerType.Global or GameServerType.Tw => cdn is
            "https://zspms-txcdn-gamestarter.pgr-game.com" or "https://zspms-volcdn-gamestarter.pgr-game.com"
            or "https://zspms-akcdn-gamestarter.pgr-game.com",
        _ => false,
    };

    private static GameManifest Parse(byte[] payload, string version, long size, string baseUrl, CancellationToken ct)
    {
        // 通用补丁模型会忽略未知字段、区分不了「字段缺失」和「显式为 null」。这里必须只允许 resource。
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1
            || !root.TryGetProperty("resource", out var files) || files.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("战双整包清单不是纯资源清单");

        var manifest = new GameManifest { Version = version, KeyFiles = [GameCatalog.PunishExeName] };
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasExe = false;
        foreach (var row in files.EnumerateArray())
        {
            ct.ThrowIfCancellationRequested();
            var file = ReadFile(row, baseUrl);
            if (!paths.Add(file.Path)) throw new InvalidDataException($"战双资源路径重复：{file.Path}");
            var path = file.Path;
            for (var slash = path.LastIndexOf('/'); slash >= 0; slash = path.LastIndexOf('/'))
            {
                path = path[..slash];
                if (!directories.Add(path)) break;
            }
            if (file.Size > size) throw new InvalidDataException("战双资源总量超出整包大小");
            size -= file.Size;
            if (file.Path == GameCatalog.PunishExeName && file.Size > 0) hasExe = true;
            manifest.Files.Add(file);
        }
        ct.ThrowIfCancellationRequested();
        if (!hasExe || size != 0 || paths.Overlaps(directories))
            throw new InvalidDataException("战双整包缺少主程序、大小不符或存在文件与目录冲突");
        return manifest;
    }

    internal static GameFileEntry ReadFile(JsonElement row, string baseUrl, string? packageSuffix = null,
        string? fromFolder = null)
    {
        if (row.ValueKind != JsonValueKind.Object
            || !row.TryGetProperty("dest", out var dest) || dest.ValueKind != JsonValueKind.String
            || dest.GetString() is not { } path || !IsResourcePath(path, packageSuffix)
            || !row.TryGetProperty("size", out var length) || length.ValueKind != JsonValueKind.Number
            || !long.TryParse(length.GetRawText(), out var size) || size < 0
            || !row.TryGetProperty("md5", out var hash) || hash.ValueKind != JsonValueKind.String
            || hash.GetString() is not { } md5 || !IsMd5(md5)
            || (size == 0 && !md5.Equals(EmptyMd5, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("战双资源路径、大小或 MD5 无效");

        var hasChunks = row.TryGetProperty("chunkInfos", out var chunks);
        // 仅 ZIP 清单的散文件允许 fromFolder，且必须等于同一正式包已验证的路径。
        if (fromFolder is not null && (!row.TryGetProperty("fromFolder", out var folder)
            || folder.ValueKind != JsonValueKind.String || folder.GetString() != fromFolder))
            throw new InvalidDataException($"战双散文件来源与正式包不符：{path}");
        if (row.EnumerateObject().Count() != (hasChunks ? 4 : 3) + (fromFolder is null ? 0 : 1))
            throw new InvalidDataException($"战双资源含重复或不支持的字段：{path}");
        var file = new GameFileEntry { Path = path, Url = baseUrl + path, Size = size, Md5 = md5 };
        if (hasChunks)
        {
            if (chunks.ValueKind != JsonValueKind.Array || chunks.EnumerateArray().Any(chunk => !IsChunk(chunk)))
                throw new InvalidDataException($"战双分片列表无效：{path}");
            var source = JsonSerializer.Deserialize(row.GetRawText(), GameJsonContext.Default.KuroFileInfo);
            if (source?.ChunkInfos is not { } list || list.Any(c => c is null || !IsMd5(c.Md5)))
                throw new InvalidDataException($"战双分片 MD5 无效：{path}");
            GameManifestLoader.CopyChunks(file, list);
            if (list.Count > 0 && (file.ChunkInfos.Count != list.Count || !FastVerify.HasCompleteChunkCoverage(file)))
                throw new InvalidDataException($"战双分片范围不完整：{path}");
        }
        return file;
    }

    // 保留历史 offset/size 兼容，但不能让混合或重复的坐标被通用读取器静默覆盖。
    private static bool IsChunk(JsonElement chunk) => chunk.ValueKind == JsonValueKind.Object
        && chunk.EnumerateObject().Count() == 3 && chunk.TryGetProperty("md5", out _)
        && ((chunk.TryGetProperty("start", out _) && chunk.TryGetProperty("end", out _))
            || (chunk.TryGetProperty("offset", out _) && chunk.TryGetProperty("size", out _)));

    internal static bool IsMd5(string? text) => text is { Length: 32 } && text.All(char.IsAsciiHexDigit);

    internal static bool IsResourcePath(string path, string? packageSuffix = null)
    {
        if (packageSuffix is not null && (path.Contains('/') || path.Length <= packageSuffix.Length
            || !path.EndsWith(packageSuffix, StringComparison.Ordinal))) return false;
        // dest 同时用作 Windows 相对路径和 CDN 后缀，不能允许两端有不同的解析结果。
        if (!GameFilePath.IsSafeRelativePath(path)
            || path.Any(c => c < ' ' || c is '\\' or ':' or '"' or '<' or '>' or '|' or '*' or '?' or '#' or '%'))
            return false;
        var segments = path.Split('/');
        if (segments.Length > 128 || segments[0].Equals(OfficialLauncherRecordService.InstalledConfigFileName, StringComparison.OrdinalIgnoreCase)
            || segments[0].Equals(OfficialLauncherRecordService.PackVersionDirName, StringComparison.OrdinalIgnoreCase)
            || segments[0].Equals(OfficialLauncherRecordService.LocalIndexFileName, StringComparison.OrdinalIgnoreCase)
            || segments[0].Equals(GamePathResolver.LauncherDownloadDirName, StringComparison.OrdinalIgnoreCase)
            || segments[0].Equals(GamePathResolver.DiffDataDirName, StringComparison.OrdinalIgnoreCase)
            || path.Equals(GamePathResolver.ExeClientRelative, StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var segment in segments)
        {
            if (segment.Length is 0 or > 255 || segment[^1] is ' ' or '.' || IsDeviceName(segment)
                || segment.StartsWith(".McKuro-PGR", StringComparison.OrdinalIgnoreCase)
                || segment.Equals(GameCatalog.WavesExeName, StringComparison.OrdinalIgnoreCase)
                || segment.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                || segment.EndsWith(".krdiff", StringComparison.OrdinalIgnoreCase)
                || (packageSuffix != ".krpdiff" && segment.EndsWith(".krpdiff", StringComparison.OrdinalIgnoreCase))
                || (packageSuffix != ".krzip" && segment.EndsWith(".krzip", StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        return true;
    }

    private static bool IsDeviceName(string segment)
    {
        var dot = segment.IndexOf('.');
        var stem = (dot < 0 ? segment : segment[..dot]).TrimEnd(' ');
        if (stem.Length is not (3 or 4 or 6 or 7)) return false;
        var name = stem.ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (name.Length == 4 && name[..3] is "COM" or "LPT" && name[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }
}
