using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using McKuro.Core.Models.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Core.Services.Game;

/// <summary>清单加载结果。</summary>
public sealed class ManifestLoadResult
{
    internal string? BundleName { get; init; }
    internal IReadOnlyList<OfficialPackVersion> InstalledPacks { get; init; } = [];
    public required bool Success { get; init; }
    public string? Message { get; init; }
    public GameManifest? Manifest { get; init; }
    public string? ServerVersion { get; init; }
    public bool HasPredownload { get; init; }
    public string? PredownloadVersion { get; init; }

    /// <summary>预下载节点完整数据(含 patchConfig 与 config;index.json 有预下载时非 null)。</summary>
    public KuroUpdateData? Predownload { get; init; }

    /// <summary>默认节点(用于取 CDN 列表拼预下载资源 URL)。</summary>
    public KuroUpdateData? DefaultData { get; init; }

    /// <summary>预下载下载体积(预下载节点的 config.patchConfig 最新项 size;0 表示未知)。</summary>
    public long PredownloadDownloadBytes { get; init; }

    /// <summary>预下载所需磁盘空间(ext.requiredDiskSpace;0 表示未知)。</summary>
    public long PredownloadDiskBytes { get; init; }
}

/// <summary>
/// 游戏更新清单加载器:
/// 支持两类来源——1) 通用 GameManifest JSON;2) 库洛官方 index.json 协议(自动适配)。
/// </summary>
public sealed class GameManifestLoader
{
    private readonly HttpClient _http;
    private readonly ILogger _logger;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        TypeInfoResolver = GameJsonContext.Default,
    };

    public GameManifestLoader(HttpClient http, ILogger? logger = null)
    {
        _http = http;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// 从库洛官方 index.json 加载当前版本清单。
    /// </summary>
    /// <param name="indexUrl">index.json 地址(不同服务器渠道)。</param>
    /// <param name="preDownload">为 true 时加载预下载清单。</param>
    public async Task<ManifestLoadResult> LoadKuroAsync(
        string indexUrl,
        bool preDownload = false,
        CancellationToken ct = default)
    {
        try
        {
            using var indexResponse = await _http.GetAsync(indexUrl, ct).ConfigureAwait(false);
            indexResponse.EnsureSuccessStatusCode();
            var indexJson = await indexResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var index = JsonSerializer.Deserialize(indexJson, GameJsonContext.Default.KuroIndex);
            if (index is null)
            {
                return Fail("解析 index.json 失败");
            }

            var updateData = preDownload ? index.Predownload : index.Default;
            if (updateData is null)
            {
                return new ManifestLoadResult
                {
                    Success = false,
                    Message = preDownload ? "当前无预下载内容" : "index.json 缺少 default 节点",
                };
            }

            // cdnList 里有地址、却没有一个是 HTTPS:拒绝继续。清单提供校验所有游戏文件用的 MD5,
            // 走明文 HTTP 时中间人可以连清单带文件一起替换(包括游戏主程序)。
            var declaredCdns = updateData.CdnList ?? [];
            if (declaredCdns.Any(c => !string.IsNullOrWhiteSpace(c.Url))
                && !declaredCdns.Any(c => IsHttpsUrl(c.Url)))
            {
                return Fail(CoreStrings.T("Core.Manifest.InsecureCdn", "CDN 地址不是 HTTPS,已拒绝下载"));
            }
            var cdnUrl = (await SelectCdnAsync(updateData.CdnList, updateData.Resources, ct).ConfigureAwait(false))?.TrimEnd('/') ?? "";
            var resourceJsonUrl = !string.IsNullOrWhiteSpace(cdnUrl) && !string.IsNullOrWhiteSpace(updateData.Resources)
                ? cdnUrl + "/" + updateData.Resources.TrimStart('/')
                : null;
            var fileList = index.GameResourceList?.Resource ?? [];

            // 首选「完整校验索引」indexFile.json(参考 Haiyu GetVerificationResourceAsync)。
            // 它是 resource.json 的严格超集:实测鸣潮 CN 两者同为 915 条且 dest/md5/size 全等,
            // 但校验索引额外带 chunkInfos(分片哈希)—— 分片续传与快速校验都依赖它。
            // 取不到(404/网络)或官方没给 indexFileMd5 时回退 resource.json,再回退 index.json 内嵌清单;
            // 但**给了 MD5 却对不上**按篡改处理直接失败 —— 不能悄悄换成同一 CDN 上没有哈希锁定的 resource.json。
            var (verificationList, verificationTampered) = await TryLoadVerificationIndexAsync(
                updateData.Config,
                cdnUrl,
                ct).ConfigureAwait(false);
            if (verificationTampered)
            {
                return Fail(CoreStrings.T("Core.Manifest.IndexMd5Mismatch", "完整校验索引 MD5 校验失败(内容可能被篡改或 CDN 缓存异常),已停止更新"));
            }
            if (verificationList is { Count: > 0 })
            {
                fileList = verificationList;
            }
            else if (!string.IsNullOrEmpty(resourceJsonUrl))
            {
                // 完整文件清单在 resource.json 中(默认清单与预下载节点各有自己的 resource.json)
                try
                {
                    using var resourceResponse = await _http.GetAsync(resourceJsonUrl, ct).ConfigureAwait(false);
                    resourceResponse.EnsureSuccessStatusCode();
                    var resourceJson = await resourceResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var resourceList = JsonSerializer.Deserialize(resourceJson, GameJsonContext.Default.KuroGameResourceList);
                    if (resourceList?.Resource is { Count: > 0 })
                    {
                        fileList = resourceList.Resource;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    // resource.json 不可用时退回 index.json 内嵌清单
                }
            }

            var basePath = (updateData.ResourcesBasePath ?? "").TrimStart('/');
            var manifest = new GameManifest
            {
                Version = updateData.Version ?? "",
                KeyFiles = index.KeyFileCheckList ?? [],
            };
            foreach (var file in fileList)
            {
                if (string.IsNullOrWhiteSpace(file.Dest))
                {
                    continue;
                }

                var entry = new GameFileEntry
                {
                    Path = NormalizePath(file.Dest),
                    Size = file.Size ?? 0,
                    Md5 = file.Md5 ?? "",
                    // 下载地址 = CDN + resourcesBasePath + dest
                    Url = string.IsNullOrEmpty(cdnUrl) ? null : JoinUrl(cdnUrl, basePath, file.Dest),
                };
                CopyChunks(entry, file.ChunkInfos);
                manifest.Files.Add(entry);
            }

            // 预下载体积:预下载节点无 cdnList,resource.json 拿不到全量清单,
            // 改用 config.patchConfig 最新项(官方"预下载"显示值)或 config 本身
            var (pdDownload, pdDisk) = ExtractPredownloadSizes(index.Predownload);

            return new ManifestLoadResult
            {
                Success = true,
                Manifest = manifest,
                ServerVersion = manifest.Version,
                HasPredownload = index.Predownload is not null,
                PredownloadVersion = index.Predownload?.Version,
                PredownloadDownloadBytes = pdDownload,
                PredownloadDiskBytes = pdDisk,
                Predownload = index.Predownload,
                DefaultData = index.Default,
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail($"获取更新清单失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 尝试加载「完整校验索引」<c>indexFile.json</c>(对齐 Haiyu <c>GetVerificationResourceAsync</c>)。
    /// <para>
    /// 该索引是 <c>resource.json</c> 的严格超集:实测鸣潮 CN 两者同为 915 条、dest/md5/size 全等,
    /// 但校验索引额外有 76 条带 <c>chunkInfos</c>。分片续传(<c>DownloadByChunksAsync</c>)与
    /// 快速校验都依赖分片哈希,只有这份索引能让它们真正生效。
    /// </para>
    /// <para>
    /// 路径缺失/网络异常/解析失败返回 <c>(null, false)</c>,由调用方回退 <c>resource.json</c>。
    /// <b>官方给了 indexFileMd5 而下载内容对不上</b>时返回 <c>(null, true)</c>:这是篡改信号,
    /// 调用方必须失败,不能回退到同一 CDN 上没有哈希锁定的 resource.json(它提供校验所有游戏文件的 MD5)。
    /// </para>
    /// </summary>
    private async Task<(List<KuroFileInfo>? Files, bool Md5Mismatch)> TryLoadVerificationIndexAsync(
        KuroConfig? config,
        string cdnUrl,
        CancellationToken ct)
    {
        if (config is null
            || string.IsNullOrWhiteSpace(config.IndexFile)
            || string.IsNullOrWhiteSpace(cdnUrl))
        {
            return (null, false);
        }

        try
        {
            var url = cdnUrl + "/" + config.IndexFile.TrimStart('/');
            using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);

            // 官方给了 indexFileMd5 就校验:索引错一个字节会导致"该下的不下、不该下的下"。
            if (!string.IsNullOrWhiteSpace(config.IndexFileMd5)
                && !HashMatches(payload, config.IndexFileMd5))
            {
                _logger.LogWarning("完整校验索引 MD5 不符,按篡改处理(不回退 resource.json)");
                return (null, true);
            }

            var list = JsonSerializer.Deserialize(payload, GameJsonContext.Default.KuroGameResourceList);
            var files = list?.Resource;
            if (files is not { Count: > 0 })
            {
                return (null, false);
            }

            _logger.LogInformation(
                "使用完整校验索引: {Count} 个文件,其中 {Chunked} 个带分片信息",
                files.Count,
                files.Count(f => f.ChunkInfos is { Count: > 0 }));
            return (files, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "完整校验索引不可用,回退 resource.json");
            return (null, false);
        }
    }

    /// <summary>
    /// 用「/」拼接 URL 片段,并保证片段之间恰好一个斜杠。
    /// <para>
    /// <b>必须这样做</b>:官方 index.json 的 <c>resourcesBasePath</c> <b>没有</b>结尾斜杠
    /// (实测值 <c>.../zcRdpyNBiSNVKeMUrEhfyRZmOEZArRGE/zip</c>),而 <c>dest</c> <b>没有</b>
    /// 开头斜杠(实测值 <c>Wuthering Waves.exe</c>);直接字符串相加会拼出
    /// <c>.../zipWuthering Waves.exe</c>(404)。旧实现依赖"路径自带斜杠"这一错误假设,
    /// 而单元测试的夹具恰好带斜杠,所以一直没暴露。
    /// </para>
    /// </summary>
    private static string JoinUrl(params string?[] segments)
    {
        var parts = segments
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToList();
        if (parts.Count == 0)
        {
            return "";
        }

        // 首段保留其原有形态(可能是 https://host,不能把 // 折叠掉)
        var head = parts[0].TrimEnd('/');
        var tail = parts.Skip(1).Select(p => p.Trim('/'));
        return string.Join('/', new[] { head }.Concat(tail));
    }

    /// <summary>从预下载节点提取下载体积与所需磁盘空间(优先最新 patchConfig,回退 config)。</summary>
    private static (long Download, long Disk) ExtractPredownloadSizes(KuroUpdateData? predownload)    {
        if (predownload?.Config is null)
        {
            return (0, 0);
        }
        var cfg = predownload.Config;
        // 最新补丁为 patchConfig 最后一项
        KuroPatchConfig? latest = cfg.PatchConfig is { Count: > 0 } ? cfg.PatchConfig[^1] : null;
        var download = latest?.Size ?? cfg.Size ?? 0;
        var disk = latest?.Ext?.RequiredDiskSpace ?? 0;
        if (disk <= 0 && latest?.UnCompressSize is { } un and > 0)
        {
            disk = un;
        }
        return (download, disk);
    }

    // ---- 新版协议:按资源等级(pack)拆分资源 ----

    /// <summary>
    /// 加载新版协议的 index.json(<c>.../launcher/game/{appKey}/G152/official/index.json</c>),
    /// 解析出各资源包(resourcePacks)与资源等级组合(bundles)。
    /// 网络/HTTP 失败时抛出,由调用方(ResourceLevelService)转换为可读提示。
    /// </summary>
    /// <remarks>
    /// 该端点实测**始终返回 gzip 压缩体**(即使请求未带 Accept-Encoding),因此这里按字节读取后
    /// 自行按 gzip 魔数解压,不依赖调用方 HttpClient 的 AutomaticDecompression 配置。
    /// </remarks>
    public async Task<KuroResourcePackIndex?> LoadResourcePackIndexAsync(
        string indexUrl,
        CancellationToken ct = default)
    {
        var payload = await LoadResourcePackPayloadAsync(indexUrl, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(payload, GameJsonContext.Default.KuroResourcePackIndex);
    }

    // 两款游戏共用分包协议的传输层。indexFileMd5 针对解压后的原始字节，而非传输体或重写后的 JSON。
    internal async Task<byte[]> LoadResourcePackPayloadAsync(string indexUrl, CancellationToken ct)
    {
        using var response = await _http.GetAsync(indexUrl, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return DecompressIfNeeded(payload, response);
    }

    /// <summary>
    /// 若响应体是 gzip/zlib 压缩体则解压,否则原样返回。
    /// <para>
    /// 只按压缩魔数判断,不看 <c>Content-Encoding</c>:该端点在未启用 AutomaticDecompression 的
    /// HttpClient 下会同时带回 <c>Content-Encoding: gzip</c> 与压缩体(此时头存在≠已解压);
    /// 而启用 AutomaticDecompression 时 .NET 会移除该头并已解压(魔数不匹配 → 不重复解压)。
    /// 两种情形都由魔数判定正确。
    /// </para>
    /// </summary>
    private static byte[] DecompressIfNeeded(byte[] payload, HttpResponseMessage response)
    {
        _ = response;
        if (payload.Length < 2)
        {
            return payload;
        }

        // gzip 魔数 0x1F 0x8B
        if (payload[0] == 0x1F && payload[1] == 0x8B)
        {
            try
            {
                using var input = new System.IO.MemoryStream(payload);
                using var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
                using var output = new System.IO.MemoryStream();
                gzip.CopyTo(output);
                return output.ToArray();
            }
            catch (Exception)
            {
                // 解压失败:原样返回,由 JSON 解析器给出可读错误
                return payload;
            }
        }

        // zlib 头(0x78 0x01/0x5E/0x9C/0xDA)
        bool isZlib = payload[0] == 0x78
            && payload.Length > 2
            && payload[1] is 0x01 or 0x5E or 0x9C or 0xDA;
        if (!isZlib)
        {
            return payload;
        }

        try
        {
            using var zinput = new System.IO.MemoryStream(payload);
            using var zstream = new System.IO.Compression.ZLibStream(zinput, System.IO.Compression.CompressionMode.Decompress);
            using var zout = new System.IO.MemoryStream();
            zstream.CopyTo(zout);
            return zout.ToArray();
        }
        catch (Exception)
        {
            return payload;
        }
    }

    /// <summary>
    /// 读取「正式版本更新」的差分计划:各资源包从 <paramref name="installedVersion"/> 升到当前版本的补丁清单。
    /// <para>
    /// <b>为什么要单独解析:</b>新版协议没有旧协议那种 <c>default.config.patchConfig</c> 顶层补丁表,
    /// 差分配置挪到了每个资源包自己的 <c>patchConfig[]</c> 里。不接这条,正式更新就只能逐文件对齐完整清单
    /// —— 实测 3.7.1→3.8.0 差分包只有 12.08 GiB,而按完整清单补齐要重下几十 GB。
    /// </para>
    /// <para>
    /// 任一包匹配不到本地版本的差分项时返回 null(<b>不做部分差分</b>):少打一个包的差分,
    /// 装完就会缺文件,后续校验必然失败并回退——白下一遍。
    /// </para>
    /// </summary>
    /// <returns>可用差分计划;本地版本没有对应差分项时为 null(调用方回退完整清单)。</returns>
    /// <param name="spec">下载规格:精简时后续 <see cref="LoadPatchAsync"/> 要带同一个规格做分组过滤。</param>
    public async Task<UpdatePatchPlan?> LoadUpdatePatchPlanAsync(
        string packIndexUrl,
        string bundleName,
        string? installedVersion,
        CancellationToken ct = default,
        PredownloadSpec spec = PredownloadSpec.Full)
    {
        if (!IsHttpsUrl(packIndexUrl) || string.IsNullOrWhiteSpace(installedVersion))
        {
            return null;
        }

        var index = await LoadResourcePackIndexAsync(packIndexUrl, ct).ConfigureAwait(false);
        if (index?.ResourcePacks is not { Count: > 0 } || index.Bundles is null)
        {
            return null;
        }

        var cdn = index.CdnList?
            .Where(c => IsHttpsUrl(c.Url))
            .OrderBy(c => c.P == 0 ? int.MaxValue : c.P)
            .FirstOrDefault()?.Url;
        if (string.IsNullOrWhiteSpace(cdn))
        {
            return null;
        }

        var packs = new List<PredownloadPackPlan>();
        var loadedPatches = new List<KuroPatchIndex>();
        var installedSize = new InstalledSizeEstimate(0, 0);
        long bytes = 0;
        string? target = null;
        foreach (var packName in ResourceLevelPlanner.ResolvePackNames(index, bundleName))
        {
            if (!index.ResourcePacks.TryGetValue(packName, out var pack))
            {
                return null;
            }

            // 精确匹配本地版本:官方只给「从某个具体版本升到本包版本」的差分清单,
            // 拿别的版本硬套会合不出正确的文件。
            var match = (pack.PatchConfig ?? []).FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.Version)
                && string.Equals(p.Version, installedVersion, StringComparison.OrdinalIgnoreCase));
            if (match is null || string.IsNullOrWhiteSpace(match.IndexFile))
            {
                _logger.LogInformation(
                    "包 {Pack} 没有从 {From} 升到 {To} 的差分项,回退完整清单",
                    packName, installedVersion, pack.Version);
                return null;
            }

            var patchUrl = cdn.TrimEnd('/') + "/" + match.IndexFile.TrimStart('/');
            packs.Add(new PredownloadPackPlan
            {
                PackName = packName,
                Version = pack.Version ?? "",
                PatchIndexUrl = patchUrl,
                BaseUrl = cdn.TrimEnd('/') + "/" + (match.BaseUrl ?? "").TrimStart('/'),
                IndexFileMd5 = match.IndexFileMd5,
            });
            bytes += match.Size ?? 0;

            // 顺带取一次补丁清单,算两档体积:界面要在下载前给出「全量 X GB / 精简 Y GB」的对比。
            // 清单早已在内存里(下载阶段还要再解析一次),这里多读一次换来的是用户能看到真实差别。
            var patchList = await LoadPatchIndexOnlyAsync(patchUrl, match.IndexFileMd5, ct, packs[^1]).ConfigureAwait(false);
            installedSize = PredownloadPlanner.AddInstalledSize(installedSize, pack.UnCompressSize, patchList);
            if (patchList is not null)
            {
                loadedPatches.Add(patchList);
            }

            if (!string.IsNullOrWhiteSpace(pack.Version)
                && (target is null || CompareVersion(pack.Version, target) > 0))
            {
                target = pack.Version;
            }
        }

        if (packs.Count == 0 || target is null)
        {
            return null;
        }

        var full = loadedPatches.Sum(p => PredownloadPlanner.DownloadBytes(p, PredownloadSpec.Full));
        var minimal = loadedPatches.Sum(p => PredownloadPlanner.DownloadBytes(p, PredownloadSpec.Minimal));
        _logger.LogInformation(
            "差分更新计划:v{From} → v{To} 包={Packs} 全量≈{Full} 精简≈{Minimal}",
            installedVersion, target, string.Join("+", packs.Select(p => p.PackName)), full, minimal);
        return new UpdatePatchPlan
        {
            TargetVersion = target,
            SourceVersion = installedVersion,
            InstalledSize = installedSize,
            Packs = packs,
            // 下载字节按所选规格;拿不到清单时退回 patchConfig 声明的 size(量级够 UI 用)。
            DownloadBytes = loadedPatches.Count > 0 ? (spec == PredownloadSpec.Minimal ? minimal : full) : bytes,
            FullBytes = loadedPatches.Count > 0 ? full : bytes,
            MinimalBytes = loadedPatches.Count > 0 ? minimal : bytes,
            // 规格随计划一起带下去:下载与安装两处都要按同一判据过滤,
            // 否则会出现"按精简算的体积、却按全量下载"的错配。
            Spec = spec,
        };
    }

    /// <summary>
    /// 生成「补齐精简版缺失的可选资源」的下载计划。
    /// <para>
    /// <b>用途:</b>用户当初选了精简预下载(或精简更新),之后想把一次性备齐 ——
    /// 那些被 <c>tagGroups.min.exclude_prefixes</c> 排除掉的分组(官方命名为
    /// <c>Client/Saved/Resources/Option_Pack_*</c>)可以单独检出并下载。
    /// 实测 3.8.0 国服 HD:26 个可选包,common 2.91 GiB + hd 1.88 GiB。
    /// </para>
    /// <para>
    /// <b>为什么走差分清单而不是完整清单</b>:这些包在完整清单里也存在,但按完整清单比对
    /// 会把「本来就该在的常规文件」一起算进来。差分清单的分组结构天然把它们分开了:
    /// 被精简丢弃的分组,其 dstFiles 就是进游戏后要补的那些文件。
    /// </para>
    /// <para>
    /// <b>本地版本无差分项时返回 null</b>:此时无法定向补;调用方应提示用户
    /// 「进游戏后由客户端按进度自动补充」而不是盲目下几十 GB。
    /// </para>
    /// </summary>
    /// <returns>补全计划(含要下载的分组与字节数);无法定向补时为 null。</returns>
    public Task<ResourceTopUpPlan?> LoadResourceTopUpPlanAsync(
        string packIndexUrl,
        string bundleName,
        string? installedVersion,
        CancellationToken ct = default) => LoadResourceTopUpPlanAsync(packIndexUrl, bundleName, installedVersion, null, ct);

    internal async Task<ResourceTopUpPlan?> LoadResourceTopUpPlanAsync(
        string packIndexUrl, string bundleName, string? installedVersion, LauncherRefresh? refresh, CancellationToken ct)
    {
        if (!IsHttpsUrl(packIndexUrl) || string.IsNullOrWhiteSpace(installedVersion))
        {
            return null;
        }

        var index = await (refresh?.IndexAsync(this, packIndexUrl, ct) ?? LoadResourcePackIndexAsync(packIndexUrl, ct))
            .ConfigureAwait(false);
        if (index?.ResourcePacks is not { Count: > 0 } || index.Bundles is null)
        {
            return null;
        }

        var cdn = index.CdnList?
            .Where(c => IsHttpsUrl(c.Url))
            .OrderBy(c => c.P == 0 ? int.MaxValue : c.P)
            .FirstOrDefault()?.Url;
        if (string.IsNullOrWhiteSpace(cdn))
        {
            return null;
        }

        var packs = new List<PredownloadPackPlan>();
        var targets = new List<string>();
        long bytes = 0;
        var fileCount = 0;
        foreach (var packName in ResourceLevelPlanner.ResolvePackNames(index, bundleName))
        {
            if (!index.ResourcePacks.TryGetValue(packName, out var pack))
            {
                continue;
            }

            var match = (pack.PatchConfig ?? []).FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.Version)
                && string.Equals(p.Version, installedVersion, StringComparison.OrdinalIgnoreCase));
            if (match is null || string.IsNullOrWhiteSpace(match.IndexFile))
            {
                continue;
            }

            var patchUrl = cdn.TrimEnd('/') + "/" + match.IndexFile.TrimStart('/');
            var patch = await LoadPatchIndexOnlyAsync(patchUrl, match.IndexFileMd5, ct).ConfigureAwait(false);
            if (patch is null)
            {
                continue;
            }

            var prefixes = PredownloadPlanner.ExcludePrefixes(patch);
            var dropped = PredownloadPlanner.DroppedGroupDests(patch, prefixes);
            if (dropped.Count == 0)
            {
                continue;
            }

            // 只挑被精简丢弃的差分包作为下载项。
            var entries = (patch.Resource ?? [])
                .Where(r => r.Dest is not null
                    && dropped.Contains(r.Dest.Replace('\\', '/')))
                .Select(r => new GameFileEntry
                {
                    Path = NormalizePath(r.Dest!),
                    Size = r.Size ?? 0,
                    Md5 = r.Md5 ?? "",
                    Url = cdn.TrimEnd('/') + "/" +
                        (string.IsNullOrWhiteSpace(r.FromFolder)
                            ? (match.BaseUrl ?? "").TrimStart('/') + "/" + r.Dest!.TrimStart('/')
                            : r.FromFolder.TrimStart('/') + r.Dest!.TrimStart('/')),
                })
                .ToList();

            if (entries.Count == 0)
            {
                continue;
            }

            packs.Add(new PredownloadPackPlan
            {
                PackName = packName,
                PatchIndexUrl = patchUrl,
                BaseUrl = cdn.TrimEnd('/') + "/" + (match.BaseUrl ?? "").TrimStart('/'),
                IndexFileMd5 = match.IndexFileMd5,
            });
            bytes += entries.Sum(e => e.Size);
            fileCount += entries.Count;

            // 记录「差分应用后应落地的目标文件」—— 检测缺不缺要看它们,不是看差分包。
            foreach (var group in patch.GroupInfos ?? [])
            {
                if (group?.Dest is null || !dropped.Contains(group.Dest.Replace('\\', '/')))
                {
                    continue;
                }
                foreach (var dst in group.DstFiles ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(dst.Dest))
                    {
                        targets.Add(NormalizePath(dst.Dest!));
                    }
                }
            }
        }

        if (packs.Count == 0)
        {
            return null;
        }

        _logger.LogInformation(
            "可选资源补全计划:包={Packs} 文件={Files} 下载≈{Bytes}",
            string.Join("+", packs.Select(p => p.PackName)), fileCount, bytes);
        return new ResourceTopUpPlan
        {
            Packs = packs,
            FileCount = fileCount,
            DownloadBytes = bytes,
            TargetPaths = targets,
        };
    }

    /// <summary>只取补丁清单(不做 URL 拼装),供体积预估用。</summary>
    private async Task<KuroPatchIndex?> LoadPatchIndexOnlyAsync(
        string patchIndexUrl,
        string? indexFileMd5,
        CancellationToken ct,
        PredownloadPackPlan? plan = null)
    {
        try
        {
            using var response = await _http.GetAsync(patchIndexUrl, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            payload = DecompressIfNeeded(payload, response);
            if (!string.IsNullOrWhiteSpace(indexFileMd5) && !HashMatches(payload, indexFileMd5))
            {
                return null;
            }
            var parsed = JsonSerializer.Deserialize(payload, GameJsonContext.Default.KuroPatchIndex);
            if (plan is not null && parsed is not null)
            {
                plan.IndexBytes = payload;
            }
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "读取补丁清单失败(仅用于体积预估)");
            return null;
        }
    }

    /// <summary>
    /// 从新版协议端点加载「当前正式版本」的完整清单(common + 当前资源等级包)。
    /// <para>
    /// <b>为什么主更新也必须读这条通道:</b>官方自 3.8 起把新版本发布到新版协议端点
    /// (<c>.../{appKey}/G152/official/index.json</c>)的 <c>resourcePacks</c> 上,
    /// 而旧协议端点(<c>.../10003_Y8xXrXk.../index.json</c>)<b>仍停留在 3.7.1</b>。
    /// 实测(2026-11-12,3.8.0 正式发布当天):旧端点 <c>default.config.version</c> 还是 3.7.1,
    /// 新端点四个包全部是 3.8.0 —— 只读旧端点就会永远报「已是最新」,用户看到官方启动器提示更新、
    /// 我们却没有。
    /// </para>
    /// <para>
    /// 合并口径:当前等级组合(<see cref="ResourceLevelPlanner.ResolvePackNames"/>)的所有包并集。
    /// 实测 <c>common</c> 524 条 + <c>hd</c> 104 条,覆盖主清单的全部文件;不含其它等级
    /// (<c>uhd</c>/<c>sd</c>)的文件,这与官方「切换等级才下该等级包」的行为一致。
    /// </para>
    /// </summary>
    /// <param name="packIndexUrl">新版协议 index.json 地址。</param>
    /// <param name="bundleName">资源等级组合名(HD/SD/UHD)。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>没有 resourcePacks 时返回 null,调用方回退旧协议端点。</returns>
    public Task<ManifestLoadResult?> LoadResourcePackManifestAsync(
        string packIndexUrl,
        string bundleName,
        CancellationToken ct = default) => LoadResourcePackManifestCoreAsync(packIndexUrl, bundleName, null, ct);

    internal async Task<ManifestLoadResult?> LoadResourcePackManifestCoreAsync(
        string packIndexUrl, string bundleName, LauncherRefresh? refresh, CancellationToken ct)
    {
        if (!IsHttpsUrl(packIndexUrl))
        {
            return null;
        }

        KuroResourcePackIndex? index;
        try
        {
            index = await (refresh?.IndexAsync(this, packIndexUrl, ct) ?? LoadResourcePackIndexAsync(packIndexUrl, ct))
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取新版协议 index.json 失败");
            return null;
        }

        if (index?.ResourcePacks is not { Count: > 0 } || index.Bundles is null)
        {
            return null;
        }

        var cdn = index.CdnList?
            .Where(c => IsHttpsUrl(c.Url))
            .OrderBy(c => c.P == 0 ? int.MaxValue : c.P)
            .FirstOrDefault()?.Url;
        if (string.IsNullOrWhiteSpace(cdn))
        {
            return null;
        }

        var manifest = new GameManifest();
        var version = "";
        var installedPacks = new List<OfficialPackVersion>();
        foreach (var packName in ResourceLevelPlanner.ResolvePackNames(index, bundleName))
        {
            // 未发布的等级仍允许资源面板预览 common,但绝不能据此登记为完整组合。
            if (!index.Bundles.ContainsKey(bundleName) && !index.ResourcePacks.ContainsKey(packName))
            {
                continue;
            }
            if (!ResourceLevelService.IsSafePackName(packName) || !index.ResourcePacks.TryGetValue(packName, out var pack)
                || !GamePathResolver.IsSafeVersionSegment(pack.Version))
            {
                return null;
            }
            installedPacks.Add(new OfficialPackVersion(packName, pack.Version!));

            // 组合清单只使用文件列表,不要向画质面板共享的索引回写大小和文件数。
            var load = await LoadResourcePackCoreAsync(pack, cdn, null, updateStats: false, ct).ConfigureAwait(false);
            if (!load.Success || load.Manifest is null || load.Manifest.Files.Count == 0)
            {
                _logger.LogWarning("加载资源包 {Pack} 清单失败: {Message}", packName, load.Message);
                return null;
            }

            foreach (var file in load.Manifest.Files)
            {
                manifest.Files.Add(file);
            }

            if (!string.IsNullOrWhiteSpace(pack.Version)
                && (version.Length == 0 || CompareVersion(pack.Version, version) > 0))
            {
                version = pack.Version;
            }
        }

        if (manifest.Files.Count == 0 || string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        manifest.Version = version;
        // 关键校验文件取自根节点 config(新版协议把 keyFileCheckList 放在 config 里)。
        manifest.KeyFiles = index.Config?.KeyFileCheckList ?? [];
        _logger.LogInformation(
            "新版协议清单:v{Version} 包={Packs} 文件={Count}",
            version,
            string.Join("+", ResourceLevelPlanner.ResolvePackNames(index, bundleName)),
            manifest.Files.Count);
        return new ManifestLoadResult
        {
            Success = true,
            Manifest = manifest,
            ServerVersion = version,
            BundleName = index.Bundles.ContainsKey(bundleName) ? bundleName : null,
            InstalledPacks = installedPacks,
            // 新版协议没有 default/predownload 那种 KuroUpdateData 节点:差分信息在各包 patchConfig 里,
            // 由 GameUpdater 的分级预载通道处理,这里保持 null。
            DefaultData = null,
        };
    }

    /// <summary>
    /// 读取「分级预下载」信息:目标版本、该等级由哪些包组成、全量与精简各自的体积/所需空间。
    /// <para>
    /// <b>必须读新版协议端点</b>(<c>.../{appKey}/G152/official/index.json</c>):旧协议端点自 3.8 起
    /// 不再提供 <c>predownload</c> 节点,只能从新版协议拿到预载内容。新版协议的 <c>predownload</c>
    /// 只有 <c>bundles</c> + <c>resourcePacks</c>(无版本号/无 cdnList),版本号在每个包自己的
    /// <c>version</c> 里 —— 这也是它不能复用 <see cref="KuroUpdateData"/> 的原因。
    /// </para>
    /// <para>
    /// 体积口径:<b>下载字节</b>按补丁清单的 <c>resource</c> 逐条累加(与真正要下的一致);
    /// <b>所需空间</b> = 下载字节 + 最大单文件,复现官方启动器「所需空间」显示值
    /// (实测国服 3.8.0 HD:12.08 GiB 下载 / 13.48 GiB 预留)。
    /// </para>
    /// </summary>
    /// <param name="packIndexUrl">新版协议 index.json 地址(<see cref="KuroEndpoints.ResourcePackIndexForServerType"/>)。</param>
    /// <param name="bundleName">资源等级组合名(HD/SD/UHD)。</param>
    /// <param name="installedVersion">本地已装版本,用于在 patchConfig 里精确匹配差分包。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>没有预载节点时返回 null(调用方据此判定"当前无可预载")。</returns>
    public Task<PredownloadInfo?> LoadPredownloadInfoAsync(
        string packIndexUrl,
        string bundleName,
        string? installedVersion,
        CancellationToken ct = default) => LoadPredownloadInfoAsync(packIndexUrl, bundleName, installedVersion, null, ct);

    internal async Task<PredownloadInfo?> LoadPredownloadInfoAsync(
        string packIndexUrl, string bundleName, string? installedVersion, LauncherRefresh? refresh, CancellationToken ct)
    {
        if (!IsHttpsUrl(packIndexUrl))
        {
            return null;
        }

        var index = await (refresh?.IndexAsync(this, packIndexUrl, ct) ?? LoadResourcePackIndexAsync(packIndexUrl, ct))
            .ConfigureAwait(false);
        var node = index?.Predownload;
        if (node?.ResourcePacks is not { Count: > 0 })
        {
            return null;
        }

        var packNames = ResourceLevelPlanner.ResolvePackNames(
            new KuroResourcePackIndex { Bundles = node.Bundles, ResourcePacks = node.ResourcePacks },
            bundleName);
        var cdn = index!.CdnList?
            .Where(c => IsHttpsUrl(c.Url))
            .OrderBy(c => c.P == 0 ? int.MaxValue : c.P)
            .FirstOrDefault()?.Url;
        if (string.IsNullOrWhiteSpace(cdn))
        {
            return null;
        }

        long full = 0;
        long minimal = 0;
        long fullDisk = 0;
        long minimalDisk = 0;
        var installedSize = new InstalledSizeEstimate(0, 0);
        string? version = null;
        var packs = new List<PredownloadPackPlan>();
        foreach (var packName in packNames)
        {
            if (!ResourceLevelService.IsSafePackName(packName) || !node.ResourcePacks.TryGetValue(packName, out var pack)
                || !GamePathResolver.IsSafeVersionSegment(pack.Version))
            {
                return null;
            }

            // 版本号:各包 version 一致(实测都是目标版本);取最高值兜底不一致的服务端数据。
            if (!string.IsNullOrWhiteSpace(pack.Version)
                && (version is null || CompareVersion(pack.Version, version) > 0))
            {
                version = pack.Version;
            }

            // 预下载用包内 patchConfig 与本地版本精确匹配的那一项(下载的是差异包,不是整包)。
            var (patch, packPlan) = await LoadPredownloadPatchListAsync(pack, packName, cdn, installedVersion, ct)
                .ConfigureAwait(false);
            if (patch is null || packPlan is null)
            {
                // 少一个包不能把其余包登记为整个组合已完成。
                return null;
            }

            packs.Add(packPlan);
            installedSize = PredownloadPlanner.AddInstalledSize(installedSize, pack.UnCompressSize, patch);
            full += PredownloadPlanner.DownloadBytes(patch, PredownloadSpec.Full);
            minimal += PredownloadPlanner.DownloadBytes(patch, PredownloadSpec.Minimal);
            // 所需空间用的「最大单文件」取 <b>全局最大</b>(跨包取 max),不是各包相加:
            // 峰值占用是「已下的部分 + 正在落位的那个文件」,同一时刻只有一个大文件在写。
            // 实测校验:12.08 + 1.40 = 13.48 GiB 与官方启动器一致;按包相加会得到 14.37。
            fullDisk = Math.Max(fullDisk, PredownloadPlanner.LargestFileBytes(patch, PredownloadSpec.Full));
            minimalDisk = Math.Max(minimalDisk, PredownloadPlanner.LargestFileBytes(patch, PredownloadSpec.Minimal));
        }

        if (version is null || packs.Count == 0)
        {
            return null;
        }

        return new PredownloadInfo
        {
            TargetVersion = version,
            BundleName = bundleName,
            PackNames = packNames,
            Packs = packs,
            InstalledSize = installedSize,
            FullBytes = full,
            MinimalBytes = minimal,
            // 所需空间 = 本次下载 + 最大单文件(多包时按包累加,保守且与官方同量级)。
            FullDiskBytes = full + fullDisk,
            MinimalDiskBytes = minimal + minimalDisk,
        };
    }

    /// <summary>
    /// 读取某个预载资源包「与本地版本精确匹配」的补丁清单(差异清单)。
    /// <para>
    /// 匹配不到时返回 null:官方只给"从某个具体版本升到目标版本"的补丁,不能把最新项
    /// 当成任意本地版本的补丁(那会算出完全错误的体积,直接开下还可能合不出差分)。
    /// </para>
    /// </summary>
    private async Task<(KuroPatchIndex? Patch, PredownloadPackPlan? Plan)> LoadPredownloadPatchListAsync(
        KuroResourcePack pack,
        string packName,
        string cdnUrl,
        string? installedVersion,
        CancellationToken ct)
    {
        var configs = pack.PatchConfig;
        var chosen = configs?.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p.Version)
            && !string.IsNullOrWhiteSpace(installedVersion)
            && string.Equals(p.Version, installedVersion, StringComparison.OrdinalIgnoreCase));
        // 这份计划还会用于实际安装,不能把其他来源版本的差分登记成已完成。
        if (chosen is null || string.IsNullOrWhiteSpace(chosen.IndexFile))
        {
            return (null, null);
        }

        var url = cdnUrl.TrimEnd('/') + "/" + chosen.IndexFile.TrimStart('/');
        var plan = new PredownloadPackPlan
        {
            PackName = packName,
            Version = pack.Version ?? "",
            PatchIndexUrl = url,
            // 下载前缀 = CDN + patchConfig.baseUrl(预载补丁的 baseUrl 形如 .../<包>/3.7.1/resources)。
            BaseUrl = cdnUrl.TrimEnd('/') + "/" + (chosen.BaseUrl ?? "").TrimStart('/'),
            IndexFileMd5 = chosen.IndexFileMd5,
        };

        var parsed = await LoadPatchIndexOnlyAsync(url, chosen.IndexFileMd5, ct, plan).ConfigureAwait(false);
        return (parsed, plan);
    }

    /// <summary>版本号数值比较(段数补齐,缺失按 0);都非法时退回字符串比较。</summary>
    private static int CompareVersion(string a, string b)
    {
        static int[] Parse(string v) => v.Split('.').Select(s => int.TryParse(s, out var n) ? n : -1).ToArray();
        var pa = Parse(a);
        var pb = Parse(b);
        var len = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < len; i++)
        {
            var av = i < pa.Length ? pa[i] : 0;
            var bv = i < pb.Length ? pb[i] : 0;
            if (av != bv)
            {
                return av.CompareTo(bv);
            }
        }
        return 0;
    }

    /// <summary>
    /// 加载单个资源包的清单(indexFile.json),返回包内全部文件。
    /// 下载地址 = <c>{cdn}{baseUrl}{dest}</c>(baseUrl 以 zip/ 结尾,清单内无分片信息)。
    /// 同时回填 <see cref="KuroResourcePack.FileCount"/>/<see cref="KuroResourcePack.TotalBytes"/>。
    /// </summary>
    public Task<ManifestLoadResult> LoadResourcePackAsync(
        KuroResourcePack pack,
        string cdnUrl,
        string? expectedVersion = null,
        CancellationToken ct = default) => LoadResourcePackCoreAsync(pack, cdnUrl, expectedVersion, updateStats: true, ct);

    private async Task<ManifestLoadResult> LoadResourcePackCoreAsync(
        KuroResourcePack pack, string cdnUrl, string? expectedVersion, bool updateStats, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pack.IndexFile))
        {
            return Fail("资源包缺少 indexFile");
        }
        // 调用方(ResourceLevelService/官方记录)直接从 cdnList 取第一个地址,这里统一把关。
        if (!IsHttpsUrl(cdnUrl))
        {
            return Fail(CoreStrings.T("Core.Manifest.InsecureCdn", "CDN 地址不是 HTTPS,已拒绝下载"));
        }

        try
        {
            var indexUrl = cdnUrl.TrimEnd('/') + "/" + pack.IndexFile.TrimStart('/');
            var payload = await LoadResourcePackPayloadAsync(indexUrl, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(pack.IndexFileMd5) && !HashMatches(payload, pack.IndexFileMd5))
            {
                return Fail("资源包清单 MD5 校验失败");
            }

            var parsed = JsonSerializer.Deserialize(payload, GameJsonContext.Default.KuroPatchIndex);
            var files = parsed?.Resource ?? [];
            var baseUrl = (pack.BaseUrl ?? "").TrimStart('/');
            var cdn = cdnUrl.TrimEnd('/');

            var manifest = new GameManifest { Version = pack.Version ?? expectedVersion ?? "" };
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file.Dest))
                {
                    continue;
                }

                var entry = new GameFileEntry
                {
                    Path = NormalizePath(file.Dest),
                    Size = file.Size ?? 0,
                    Md5 = file.Md5 ?? "",
                    Url = cdn + "/" + baseUrl + file.Dest,
                };
                CopyChunks(entry, file.ChunkInfos);
                manifest.Files.Add(entry);
            }

            if (updateStats)
            {
                pack.FileCount = manifest.Files.Count;
                pack.TotalBytes = manifest.Files.Sum(f => f.Size);
            }
            return new ManifestLoadResult
            {
                Success = true,
                Manifest = manifest,
                ServerVersion = manifest.Version,
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail($"获取资源包清单失败: {ex.Message}");
        }
    }

    /// <summary>从通用 GameManifest JSON 地址加载。</summary>
    /// <remarks>目前只有单元测试调用,不做 HTTPS/MD5 锁定;接入生产前需补上与 <see cref="LoadKuroAsync"/> 相同的校验。</remarks>
    public async Task<ManifestLoadResult> LoadGenericAsync(
        string manifestUrl,
        CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(manifestUrl, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var manifest = await JsonSerializer.DeserializeAsync(
                stream,
                GameJsonContext.Default.GameManifest,
                ct).ConfigureAwait(false);
            if (manifest is null)
            {
                return Fail("解析清单失败");
            }

            return new ManifestLoadResult
            {
                Success = true,
                Manifest = manifest,
                ServerVersion = manifest.Version,
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail($"获取清单失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 加载官方补丁清单(indexFile.json)。补丁清单只列出"需要更新的差异/zip 文件",
    /// 不做全量 MD5 校验 —— 对齐 Haiyu 的预下载逻辑(patchConfig → indexFile → 差异下载)。
    /// 下载 URL = CDN + entry.FromFolder + entry.Dest(Haiyu GetBaseUrl 用 FromFolder)。
    /// </summary>
    public async Task<ManifestLoadResult> LoadPatchAsync(
        string patchIndexUrl,
        string? baseUrl = null,
        string? indexFileMd5 = null,
        CancellationToken ct = default,
        PredownloadSpec spec = PredownloadSpec.Full)
    {
        if (!IsHttpsUrl(patchIndexUrl))
        {
            return Fail(CoreStrings.T("Core.Manifest.InsecureCdn", "CDN 地址不是 HTTPS,已拒绝下载"));
        }

        try
        {
            using var response = await _http.GetAsync(patchIndexUrl, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            payload = DecompressIfNeeded(payload, response);
            if (!string.IsNullOrWhiteSpace(indexFileMd5) && !HashMatches(payload, indexFileMd5))
            {
                return Fail("补丁清单 MD5 校验失败");
            }
            return BuildPatch(payload, baseUrl, indexFileMd5, spec);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Fail($"获取补丁清单失败: {ex.Message}");
        }
    }

    internal ManifestLoadResult BuildPatch(byte[] payload, string? baseUrl, string? indexFileMd5, PredownloadSpec spec)
    {
        try
        {
            var patch = JsonSerializer.Deserialize(payload, GameJsonContext.Default.KuroPatchIndex);
            if (patch is null)
            {
                return Fail("解析补丁清单失败");
            }

            // 精简规格的取舍判据统一由 PredownloadPlanner 给出 —— 体积预估与实际下载必须同源,
            // 否则会出现「预演说 7.30 GB、实际却下了 12 GB」这类无法解释的偏差。
            var excludedPrefixes = spec == PredownloadSpec.Minimal
                ? PredownloadPlanner.ExcludePrefixes(patch)
                : System.Array.Empty<string>();
            var droppedGroupDests = PredownloadPlanner.DroppedGroupDests(patch, excludedPrefixes);
            if (droppedGroupDests.Count > 0)
            {
                _logger.LogInformation(
                    "精简预下载:剔除 {Count} 个分组(排除前缀 {Prefixes})",
                    droppedGroupDests.Count,
                    string.Join(",", excludedPrefixes));
            }

            var effectiveBase = (baseUrl ?? "").TrimEnd('/') + "/";
            var manifest = new GameManifest { Version = "" };
            var plan = new GamePatchPlan { BaseUrl = effectiveBase, IndexFileMd5 = indexFileMd5 };
            var packageCache = new Dictionary<string, GameFileEntry>(StringComparer.OrdinalIgnoreCase);

            GameFileEntry PackageEntry(KuroPatchEntry e, string? folder)
            {
                var key = NormalizePath(e.Dest ?? "");
                if (packageCache.TryGetValue(key, out var cached))
                {
                    return cached;
                }
                var folderPath = (folder ?? "").Trim('/');
                var relative = string.IsNullOrEmpty(folderPath) ? key : folderPath + "/" + key;
                var urlBase = folderPath.StartsWith("launcher/", StringComparison.OrdinalIgnoreCase)
                    ? effectiveBase[..Math.Max(0, effectiveBase.IndexOf("launcher/", StringComparison.OrdinalIgnoreCase))]
                    : effectiveBase;
                var entry = new GameFileEntry
                {
                    Path = key,
                    Size = e.Size ?? 0,
                    Md5 = e.Md5 ?? "",
                    Url = IsAbsoluteUrl(relative) ? relative : urlBase + relative,
                };
                CopyChunks(entry, e.ChunkInfos);
                packageCache[key] = entry;
                manifest.Files.Add(entry);
                return entry;
            }

            void AddOrdinary(KuroPatchEntry e) => PackageEntry(e, e.FromFolder);
            foreach (var e in patch.Resource ?? [])
            {
                if (e?.Dest is null)
                {
                    continue;
                }
                // 精简规格下被整组剔除的差分/资源包:连下载都不发起。
                if (!PredownloadPlanner.IsResourceKept(e, droppedGroupDests, excludedPrefixes))
                {
                    continue;
                }
                if (e.Dest.EndsWith(".krdiff", StringComparison.OrdinalIgnoreCase))
                {
                    plan.DiffPackages.Add(new GamePatchPackage { Package = PackageEntry(e, e.FromFolder) });
                }
                else if (e.Dest.EndsWith(".krpdiff", StringComparison.OrdinalIgnoreCase))
                {
                    // groupInfos carries the destination metadata; keep package available for download.
                    PackageEntry(e, e.FromFolder);
                }
                else if (e.Dest.EndsWith(".krzip", StringComparison.OrdinalIgnoreCase))
                {
                    plan.ZipPackages.Add(new GamePatchPackage { Package = PackageEntry(e, e.FromFolder) });
                }
                else
                {
                    AddOrdinary(e);
                }
            }

            foreach (var patchFile in patch.PatchInfos ?? [])
            {
                if (patchFile?.Dest is null)
                {
                    continue;
                }
                var package = new GamePatchPackage
                {
                    Package = PackageEntry(new KuroPatchEntry
                    {
                        Dest = patchFile.Dest,
                        Size = patchFile.Size,
                        Md5 = patchFile.Md5,
                        ChunkInfos = patchFile.ChunkInfos,
                        FromFolder = patchFile.FromFolder,
                    }, patchFile.FromFolder),
                };
                foreach (var e in patchFile.Entries ?? [])
                {
                    AddPatchEntry(package.Entries, e);
                }
                plan.DiffPackages.Add(package);
            }

            foreach (var group in patch.GroupInfos ?? [])
            {
                if (group?.Dest is null)
                {
                    continue;
                }
                if (droppedGroupDests.Contains(NormalizePath(group.Dest)))
                {
                    continue;
                }
                var packageEntry = packageCache.TryGetValue(NormalizePath(group.Dest), out var package)
                    ? package
                    : PackageEntry(new KuroPatchEntry { Dest = group.Dest }, null);
                var patchGroup = new GamePatchGroup { Package = packageEntry };
                foreach (var e in group.SrcFiles ?? [])
                {
                    AddPatchEntry(patchGroup.SourceFiles, e);
                }
                foreach (var e in group.DstFiles ?? [])
                {
                    AddPatchEntry(patchGroup.DestinationFiles, e);
                }
                plan.DiffGroups.Add(patchGroup);
            }

            foreach (var zip in patch.ZipInfos ?? [])
            {
                if (zip?.Dest is null)
                {
                    continue;
                }
                // zip 包自身没有 dstFiles,改按包内条目判:整包都落在排除前缀下才剔除。
                var zipDests = (zip.Entries ?? [])
                    .Where(x => !string.IsNullOrWhiteSpace(x.Dest))
                    .ToArray();
                if (zipDests.Length > 0 && zipDests.All(x => PredownloadPlanner.IsExcluded(x.Dest, excludedPrefixes)))
                {
                    continue;
                }
                var package = new GamePatchPackage
                {
                    Package = PackageEntry(new KuroPatchEntry
                    {
                        Dest = zip.Dest,
                        Size = zip.Size,
                        Md5 = zip.Md5,
                        ChunkInfos = zip.ChunkInfos,
                        FromFolder = zip.FromFolder,
                    }, zip.FromFolder),
                };
                foreach (var e in zip.Entries ?? [])
                {
                    AddPatchEntry(package.Entries, e);
                }
                plan.ZipPackages.Add(package);
            }

            plan.DeleteFiles.AddRange((patch.DeleteFiles ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(NormalizePath));
            manifest.PatchPlan = plan;
            return new ManifestLoadResult { Success = true, Manifest = manifest };
        }
        catch (Exception ex)
        {
            return Fail($"获取补丁清单失败: {ex.Message}");
        }

        static void AddPatchEntry(List<GamePatchEntry> target, KuroPatchEntry? source)
        {
            if (source?.Dest is null)
            {
                return;
            }
            var entry = new GamePatchEntry
            {
                Path = NormalizePath(source.Dest),
                Size = source.Size ?? 0,
                Md5 = source.Md5 ?? "",
            };
            CopyChunks(entry, source.ChunkInfos);
            target.Add(entry);
        }
    }

    /// <summary>轻量探测可用 CDN,失败时遵循官方 P 优先级回退。</summary>
    /// <summary>探测指定资源路径并返回最快可用 CDN；全部失败时回退官方 P 优先级。</summary>
    public async Task<string?> SelectCdnAsync(
        IEnumerable<KuroCdnData>? cdns,
        string? probePath,
        CancellationToken ct)
    {
        // 只接受 HTTPS:清单与 MD5 都来自 CDN,明文 HTTP 下中间人可整套替换(L5)。
        var candidates = cdns?
            .Where(c => IsHttpsUrl(c.Url))
            .OrderBy(c => c.P == 0 ? int.MaxValue : c.P)
            .ToArray() ?? [];
        if (candidates.Length == 0)
        {
            return null;
        }

        var probes = candidates.Select(async cdn =>
        {
            try
            {
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(2));
                var watch = Stopwatch.StartNew();
                var url = string.IsNullOrWhiteSpace(probePath)
                    ? cdn.Url
                    : cdn.Url.TrimEnd('/') + "/" + probePath.TrimStart('/');
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, probeCts.Token)
                    .ConfigureAwait(false);
                return response.IsSuccessStatusCode ? (Url: cdn.Url, Milliseconds: watch.ElapsedMilliseconds) : ((string Url, long Milliseconds)?)null;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return null;
            }
            catch (HttpRequestException)
            {
                return null;
            }
            catch (Exception)
            {
                return null;
            }
        });
        var results = await Task.WhenAll(probes).ConfigureAwait(false);
        return results
            .Where(r => r is not null)
            .Select(r => r!.Value)
            .OrderBy(r => r.Milliseconds)
            .Select(r => r.Url)
            .FirstOrDefault()
            ?? candidates[0].Url;
    }

    internal static void CopyChunks(GameFileEntry destination, IEnumerable<KuroChunkInfo>? chunks)
    {
        if (chunks is null)
        {
            return;
        }

        foreach (var chunk in chunks)
        {
            var start = chunk.Start ?? chunk.Offset ?? -1;
            var end = chunk.End ?? (start >= 0 && chunk.Size is > 0 ? start + chunk.Size.Value - 1 : -1);
            if (start < 0 || end < start)
            {
                continue;
            }
            destination.ChunkInfos.Add(new GameChunkInfo
            {
                Start = start,
                End = end,
                Md5 = chunk.Md5 ?? "",
            });
        }
    }

    private static void CopyChunks(GamePatchEntry destination, IEnumerable<KuroChunkInfo>? chunks)
    {
        if (chunks is null)
        {
            return;
        }

        foreach (var chunk in chunks)
        {
            var start = chunk.Start ?? chunk.Offset ?? -1;
            var end = chunk.End ?? (start >= 0 && chunk.Size is > 0 ? start + chunk.Size.Value - 1 : -1);
            if (start < 0 || end < start)
            {
                continue;
            }
            destination.ChunkInfos.Add(new GameChunkInfo
            {
                Start = start,
                End = end,
                Md5 = chunk.Md5 ?? "",
            });
        }
    }

    internal static bool HashMatches(byte[] payload, string expected)
    {
        var actual = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(payload));
        return string.Equals(actual, expected.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAbsoluteUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>是否为绝对 HTTPS 地址(CDN 基址只接受 HTTPS)。</summary>
    internal static bool IsHttpsUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;

    private static ManifestLoadResult Fail(string message) =>
        new() { Success = false, Message = message };

    private static string NormalizePath(string path)
    {
        if (!GameFilePath.IsSafeRelativePath(path))
        {
            throw new InvalidDataException($"资源路径越界: {path}");
        }
        return path.Replace('\\', '/');
    }
}

[JsonSerializable(typeof(KuroIndex))]
[JsonSerializable(typeof(KuroUpdateData))]
[JsonSerializable(typeof(KuroCdnData))]
[JsonSerializable(typeof(KuroConfig))]
[JsonSerializable(typeof(KuroPatchConfig))]
[JsonSerializable(typeof(KuroPatchExt))]
[JsonSerializable(typeof(KuroGameResourceList))]
[JsonSerializable(typeof(KuroFileInfo))]
[JsonSerializable(typeof(KuroChunkInfo))]
[JsonSerializable(typeof(KuroPatchIndex))]
[JsonSerializable(typeof(KuroPatchFile))]
[JsonSerializable(typeof(KuroPatchEntry))]
[JsonSerializable(typeof(KuroPatchGroup))]
[JsonSerializable(typeof(KuroPatchZip))]
[JsonSerializable(typeof(GameManifest))]
[JsonSerializable(typeof(GameFileEntry))]
[JsonSerializable(typeof(List<GameFileEntry>))]
[JsonSerializable(typeof(KuroResourcePackIndex))]
[JsonSerializable(typeof(KuroResourcePack))]
[JsonSerializable(typeof(KuroResourceBundle))]
[JsonSerializable(typeof(KuroResourcePackRootConfig))]
[JsonSerializable(typeof(KuroPredownloadNode))]
[JsonSerializable(typeof(KuroPatchTagGroups))]
[JsonSerializable(typeof(KuroPatchTagGroup))]
[JsonSerializable(typeof(PredownloadInfo))]
[JsonSerializable(typeof(Dictionary<string, KuroResourcePack>))]
[JsonSerializable(typeof(Dictionary<string, KuroResourceBundle>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class GameJsonContext : JsonSerializerContext;
