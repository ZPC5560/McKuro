using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace McKuro.Core.Services.Update;

/// <summary>应用更新信息(来自 GitHub Release)。</summary>
public sealed class AppUpdateInfo
{
    public required string Version { get; init; }
    public required string AssetName { get; init; }
    public required long AssetSize { get; init; }
    public required string DownloadUrl { get; init; }

    /// <summary>
    /// 发布方提供的 sha256(小写 hex);未提供时为 null。
    /// 无摘要时下载包无法校验(启用加速镜像时包还来自第三方),<b>不得自动安装</b>,见 <see cref="HasChecksum"/>。
    /// </summary>
    public string? Sha256 { get; init; }

    /// <summary>
    /// 是否有可用于校验下载包的 sha256。为 false 时调用方必须让用户明确确认后才能安装,
    /// 不能走"发现新版直接静默升级"(<c>AppUpdateAutoInstall</c>)路径。
    /// <para>TODO: 长期应对发布包签名(Authenticode 或 minisign)并用内置公钥校验;
    /// 目前摘要与安装包来自同一 GitHub 渠道,只能防传输损坏与镜像篡改。</para>
    /// </summary>
    public bool HasChecksum => !string.IsNullOrWhiteSpace(Sha256);

    /// <summary>该更新条目是否已通过离线 ECDSA P-256 签名清单校验。</summary>
    public bool IsSignatureVerified { get; init; }

    /// <summary>
    /// 官方直连下载地址(未经加速模板改写的原始 URL)。加速模板生效时与 <see cref="DownloadUrl"/>
    /// 不同,供镜像下载失败后回退直连;未加速时为 null(与 <see cref="DownloadUrl"/> 相同,无需回退)。
    /// </summary>
    public string? DirectUrl { get; init; }

    /// <summary>Release 页面地址(供 UI「查看发布说明」跳转);可能为 null。</summary>
    public string? ReleaseUrl { get; init; }

    /// <summary>
    /// 该版本的发布说明(已按当前界面语言拆好中英文并结构化);发布方没写正文时为
    /// <see cref="ReleaseNotes.Empty"/>。
    /// <para>
    /// 在服务层解析而不是界面层:检查更新的两个通道(API / HTML 回退)拿到的正文形态不同,
    /// 结构化解析放在一处才能保证「换通道不换渲染结果」,也让界面只负责摆片段。
    /// </para>
    /// </summary>
    public ReleaseNotes Notes { get; init; } = ReleaseNotes.Empty;
}

/// <summary>
/// 应用自更新服务(对齐 Haiyu 的 IUpdateService + UpdateAppViewModel):
/// 检查 GitHub Releases 最新版、下载安装包;版本比较复用 GameUpdater.IsVersionOlder 语义。
/// 资产规则:<see cref="PickAsset"/>——先按当前平台过滤(win/osx 各自的 zip 优先,
/// Windows 回退 setup exe 静默安装;Linux 无自动更新资产不提示),防止跨平台误下(如 Windows 下到 osx 包)。
/// 检查通道:API 优先(匿名限 60 次/小时/IP),失败自动回退 HTML 通道(302 取 tag +
/// expanded_assets 取资产),共享 IP 配额耗尽或部分网络 api.github.com 不可达时仍可更新。
/// </summary>
public sealed class AppUpdateService
{
    private readonly HttpClient _http;

    internal UpdateManifestVerifier? ManifestVerifier { get; set; }

    /// <summary>
    /// 域前置开启时检查请求所用客户端的工厂(每次检查新建、用完即弃;检查有 5 分钟缓存限频,
    /// 不跨检查复用连接池可接受)。默认按 <see cref="GitHubIpFronting.CreateHandler"/> 构建;
    /// 单元测试注入假工厂以离线验证"检查通道遵循域前置开关"的路由契约。
    /// </summary>
    internal Func<IWebProxy?, HttpClient>? FrontingClientFactory { get; set; }

    /// <summary>
    /// 失败重试之间的退避等待(<c>attempt * 2</c> 秒)。单元测试注入"不等待"以跳过真实 sleep ——
    /// 4 次尝试的退避合计 12 秒,曾占满整个测试套件的墙钟时间。
    /// </summary>
    internal Func<TimeSpan, CancellationToken, Task> RetryDelay { get; set; } = Task.Delay;

    /// <summary>Releases 结果缓存(对齐 Haiyu 的 5 分钟 <c>_cacheInfo</c>):避免启动自动检查 +
    /// 用户手动点击在短时间内重复打满匿名 API 配额(60 次/小时/IP)。</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    /// <summary>releases/expanded_assets 片段里的单个资产行(每行含资产名与其 sha256 摘要)。</summary>
    private static readonly Regex HtmlAssetRow = new(
        @"<li[^>]*class=""[^""]*Box-row[^""]*""[\s\S]*?</li>",
        RegexOptions.IgnoreCase);

    private readonly SemaphoreSlim _cacheGate = new(1, 1);
    private AppUpdateInfo? _cached;
    private DateTime _cachedAt;

    public AppUpdateService(HttpClient http)
    {
        _http = http;
    }

    /// <summary>版本比较:当前版本低于远程版本(需更新);复用 GameUpdater 的数值比较语义。</summary>
    public static bool IsNewer(string currentVersion, string remoteVersion) =>
        McKuro.Core.Services.Game.GameUpdater.IsVersionOlder(currentVersion, remoteVersion);

    /// <summary>
    /// 把程序集版本渲染成展示与比较共用的字符串:保留全部有效段,只去掉第四段起的尾随 0
    /// (<c>1.3.3.0</c> → <c>"1.3.3"</c> 保持既有展示形态;<c>1.3.3.1</c> → <c>"1.3.3.1"</c> 不得截断)。
    /// <para>
    /// <b>四段版本号必须完整保留</b>:此前两处调用点都写 <c>Version.ToString(3)</c>,
    /// 四段版本(如 1.3.3.1)会被截断成 <c>"1.3.3"</c> —— 于是<b>已经装上新版的用户仍判定"有新版本"</b>,
    /// 更新提示永远消不掉(每次检查都提示更新到 1.3.3.1)。见 <see cref="IsNewer"/> 的缺段按 0 语义。
    /// </para>
    /// </summary>
    public static string FormatVersion(Version? version)
    {
        if (version is null)
        {
            return "1.0.0";
        }
        var parts = new List<int> { version.Major, version.Minor };
        if (version.Build >= 0)
        {
            parts.Add(version.Build);
        }
        if (version.Revision >= 0)
        {
            parts.Add(version.Revision);
        }
        // 只裁掉第三段之后的尾随 0:1.3.3.0 → 1.3.3,而 1.3.3.1 原样保留
        while (parts.Count > 3 && parts[^1] == 0)
        {
            parts.RemoveAt(parts.Count - 1);
        }
        return string.Join('.', parts);
    }

    /// <summary>检查指定 GitHub 仓库(owner/repo)的最新 Release:API 优先,失败回退 HTML 通道。
    /// 结果缓存 5 分钟(<paramref name="forceRefresh"/> 为真时绕过缓存,供用户手动点「检查更新」)。</summary>
    public async Task<AppUpdateInfo?> CheckAsync(
        string repo,
        CancellationToken ct = default,
        bool forceRefresh = false,
        string? accelerator = null)
    {
        var trimmed = repo.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        if (!forceRefresh && TryGetCached(out var cached))
        {
            return ApplyAccelerator(cached!, accelerator);
        }

        await _cacheGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 双检:并发调用(启动自动检查 + 用户手动点击)只发一次网络请求
            if (!forceRefresh && TryGetCached(out cached))
            {
                return ApplyAccelerator(cached!, accelerator);
            }

            AppUpdateInfo? info;
            try
            {
                info = await UseCheckClientAsync(http => CheckViaApiAsync(trimmed, http, ct), ct).ConfigureAwait(false)
                    ?? await UseCheckClientAsync(http => CheckViaHtmlAsync(trimmed, http, ct), ct).ConfigureAwait(false);
            }
            catch (UpdateSignatureVerificationException)
            {
                // 明确发现签名清单但验签失败:不得回退到无签名的 HTML 通道，直接拒绝本次更新
                return null;
            }

            _cached = info;
            _cachedAt = DateTime.UtcNow;
            return ApplyAccelerator(info, accelerator);
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    /// <summary>
    /// 把加速模板套到下载地址上(模板无效时原样返回)。
    /// 套用成功时把官方直连地址记进 <see cref="AppUpdateInfo.DirectUrl"/>,供镜像失败后回退。
    /// </summary>
    private static AppUpdateInfo? ApplyAccelerator(AppUpdateInfo? info, string? accelerator)
    {
        if (info is null || !GitHubIpFronting.IsValidAccelerator(accelerator))
        {
            return info;
        }
        var accelerated = GitHubIpFronting.ApplyAccelerator(accelerator, info.DownloadUrl);
        return string.Equals(accelerated, info.DownloadUrl, StringComparison.Ordinal)
            ? info
            : new AppUpdateInfo
            {
                Version = info.Version,
                AssetName = info.AssetName,
                AssetSize = info.AssetSize,
                DownloadUrl = accelerated,
                DirectUrl = info.DownloadUrl,
                Sha256 = info.Sha256,
                IsSignatureVerified = info.IsSignatureVerified,
                ReleaseUrl = info.ReleaseUrl,
                Notes = info.Notes,
            };
    }

    /// <summary>测试入口:私有 <see cref="ApplyAccelerator"/> 的直通转发(单测验证 DirectUrl 保留契约)。</summary>
    internal static AppUpdateInfo? ApplyAcceleratorForTest(AppUpdateInfo? info, string? accelerator)
        => ApplyAccelerator(info, accelerator);

    private bool TryGetCached(out AppUpdateInfo? info)
    {
        info = _cached;
        return info is not null && DateTime.UtcNow - _cachedAt <= CacheTtl;
    }

    /// <summary>清空缓存(测试与「强制刷新」用)。</summary>
    public void InvalidateCache()
    {
        _cached = null;
        _cachedAt = default;
    }

    /// <summary>
    /// 检查请求客户端选择:域前置关闭走注入的共享客户端(与既有行为一致);
    /// 开启时改走 GitHub IP 直连客户端——否则 DNS 污染用户打开开关后检查通道仍走系统 DNS,
    /// 救不了"检查更新一直转圈"(此前仅下载通道遵循该开关)。
    /// </summary>
    private async Task<T> UseCheckClientAsync<T>(Func<HttpClient, Task<T>> check, CancellationToken ct)
    {
        if (!GitHubIpFronting.Enabled)
        {
            return await check(_http).ConfigureAwait(false);
        }

        var factory = FrontingClientFactory
            ?? (proxy => new HttpClient(GitHubIpFronting.CreateHandler(proxy))
            {
                Timeout = TimeSpan.FromSeconds(60),
            });
        using var http = factory(McKuro.Core.Services.Infrastructure.SystemProxyDetector.Detect());
        return await check(http).ConfigureAwait(false);
    }

    /// <summary>标准通道:GitHub Releases API(匿名限 60 次/小时/IP)。</summary>
    private async Task<AppUpdateInfo?> CheckViaApiAsync(string trimmed, HttpClient http, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://api.github.com/repos/{trimmed}/releases/latest");
            request.Headers.TryAddWithoutValidation("User-Agent", "McKuro");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize(json, GitHubJsonContext.Default.GitHubRelease);
            if (release is null || string.IsNullOrWhiteSpace(release.TagName))
            {
                return null;
            }

            string? manifestUrl = null;
            string? signatureUrl = null;
            foreach (var candidate in release.Assets ?? [])
            {
                if (string.Equals(candidate.Name, "update.json", StringComparison.OrdinalIgnoreCase))
                {
                    manifestUrl = candidate.BrowserDownloadUrl;
                }
                if (string.Equals(candidate.Name, "update.json.sig", StringComparison.OrdinalIgnoreCase))
                {
                    signatureUrl = candidate.BrowserDownloadUrl;
                }
            }

            UpdateManifest? manifest = null;
            if (ManifestVerifier is not null && manifestUrl is not null && signatureUrl is not null)
            {
                try
                {
                    var manifestBytes = await http.GetByteArrayAsync(manifestUrl, ct).ConfigureAwait(false);
                    var signatureBytes = await http.GetByteArrayAsync(signatureUrl, ct).ConfigureAwait(false);
                    if (!ManifestVerifier.TryVerifyAndParse(manifestBytes, signatureBytes, out manifest))
                    {
                        throw new UpdateSignatureVerificationException("update.json 离线签名验证失败");
                    }
                }
                catch (UpdateSignatureVerificationException)
                {
                    throw;
                }
                catch
                {
                    throw new UpdateSignatureVerificationException("拉取或解析 update.json 签名清单失败");
                }
            }

            var picked = PickAsset(release.Assets?.Select(a => a.Name) ?? []);
            var asset = picked is null
                ? null
                : release.Assets!.FirstOrDefault(a => string.Equals(a.Name, picked, StringComparison.Ordinal));
            if (asset is null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            {
                return null;
            }

            var assetManifest = manifest?.Assets.GetValueOrDefault(asset.Name!);
            var verifiedEntry = assetManifest is not null
                && !string.IsNullOrWhiteSpace(assetManifest.Sha256)
                && assetManifest.Size >= 0
                ? assetManifest
                : null;

            return new AppUpdateInfo
            {
                Version = release.TagName.TrimStart('v', 'V'),
                AssetName = asset.Name!,
                AssetSize = verifiedEntry?.Size ?? asset.Size ?? 0,
                DownloadUrl = asset.BrowserDownloadUrl!,
                Sha256 = verifiedEntry?.Sha256
                         ?? UpdateChecksum.ParseSha256(release.Body, asset.Name!)
                         ?? UpdateChecksum.ParseDigest(asset.Digest)
                         ?? await FetchAssetSha256Async(release, asset.Name!, http, ct).ConfigureAwait(false),
                IsSignatureVerified = verifiedEntry is not null,
                ReleaseUrl = string.IsNullOrWhiteSpace(release.HtmlUrl) ? null : release.HtmlUrl,
                // Release 正文就是本版更新日志(见 .github/actions/sync-release-notes):
                // 按当前界面语言拆成中英文并结构化,界面直接渲染,不再把 Markdown 原文丢给用户。
                Notes = ReleaseNotesParser.Parse(release.Body, CoreStrings.CurrentLanguage),
            };
        }
        catch (UpdateSignatureVerificationException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed class UpdateSignatureVerificationException(string message) : Exception(message);

    /// <summary>
    /// 资产旁若附有 <c>&lt;资产名&gt;.sha256</c> 小文件则取用其摘要(发布方未在正文写摘要时的兜底)。
    /// 拉取失败一律返回 null(视为"无摘要",不阻断更新)。
    /// </summary>
    private async Task<string?> FetchAssetSha256Async(GitHubRelease release, string assetName, HttpClient http, CancellationToken ct)
    {
        var manifest = release.Assets?.FirstOrDefault(a =>
            string.Equals(a.Name, assetName + ".sha256", StringComparison.OrdinalIgnoreCase));
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.BrowserDownloadUrl))
        {
            return null;
        }
        try
        {
            var text = await http.GetStringAsync(manifest.BrowserDownloadUrl, ct).ConfigureAwait(false);
            return UpdateChecksum.ParseSingleSha256(text)
                   ?? UpdateChecksum.ParseSha256(text, assetName);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 从 releases/expanded_assets 片段中取指定资产的 GitHub 摘要行文本
    /// (<c>sha256:&lt;hex&gt;</c>,即 Release 页资产行「可复制」的那个值)。
    /// <para>
    /// 每个资产是独立的 <c>&lt;li class="Box-row"&gt;</c>,因此按行切分后在<b>同一行内</b>
    /// 同时找资产名与摘要 —— 避免把别的资产的摘要用到本资产上(错配会误判校验失败并反复重下)。
    /// 找不到返回 null(视为无摘要,不阻断更新)。
    /// </para>
    /// <para>internal 供单测直接覆盖(Linux 上无自动更新资产,走不到该分支)。</para>
    /// </summary>
    internal static string? ParseHtmlAssetDigest(string fragment, string repo, string assetName)
    {
        // 下载链接形如 href="/owner/repo/releases/download/<tag>/<asset>"
        var hrefFragment = $"/{repo}/releases/download/";
        foreach (Match row in HtmlAssetRow.Matches(fragment))
        {
            var html = row.Value;
            if (html.IndexOf(hrefFragment, StringComparison.OrdinalIgnoreCase) < 0
                || html.IndexOf(Uri.EscapeDataString(assetName), StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }
            var digest = UpdateChecksum.ParseDigest(
                Regex.Match(html, @"sha256\s*:\s*[0-9a-fA-F]{64}").Value);
            if (digest is not null)
            {
                return digest;
            }
        }
        return null;
    }

    /// <summary>
    /// HTML 回退通道:匿名 API 配额耗尽/不可达(共享 IP、部分网络对 api.github.com 不稳)时使用。
    /// GET github.com/{repo}/releases/latest 会 302 到最新 tag 页,取最终 URL 解析版本号;
    /// 再抓 releases/expanded_assets/{tag} 片段解析资产下载链接(该端点无 API 配额限制;
    /// 片段不含文件大小,AssetSize 报 0,UI 侧自动省略大小)。
    /// </summary>
    private async Task<AppUpdateInfo?> CheckViaHtmlAsync(string trimmed, HttpClient http, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{trimmed}/releases/latest");
            request.Headers.TryAddWithoutValidation("User-Agent", "McKuro");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var tagMatch = Regex.Match(response.RequestMessage?.RequestUri?.ToString() ?? "", @"/releases/tag/([^/?#]+)");
            if (!tagMatch.Success)
            {
                return null; // 无 Release 时 GitHub 直接 200 返回 releases 页,无 tag 段
            }
            var tag = Uri.UnescapeDataString(tagMatch.Groups[1].Value);

            var fragment = await http.GetStringAsync(
                $"https://github.com/{trimmed}/releases/expanded_assets/{Uri.EscapeDataString(tag)}", ct)
                .ConfigureAwait(false);
            var names = Regex.Matches(fragment, $"href=\"/{Regex.Escape(trimmed)}/releases/download/[^\"/]+/([^\"?]+)\"")
                .Select(m => Uri.UnescapeDataString(m.Groups[1].Value))
                .ToList();
            var asset = PickAsset(names);
            if (asset is null)
            {
                return null;
            }

            return new AppUpdateInfo
            {
                Version = tag.TrimStart('v', 'V'),
                AssetName = asset,
                AssetSize = 0,
                DownloadUrl = $"https://github.com/{trimmed}/releases/download/{tag}/{Uri.EscapeDataString(asset)}",
                // 该通道不含 Release 正文,但资产行自带 GitHub 计算的 sha256 摘要文本
                // ("sha256:<hex>",与 Release 页上可复制的值同源),据此校验下载包。
                Sha256 = ParseHtmlAssetDigest(fragment, trimmed, asset),
                ReleaseUrl = $"https://github.com/{trimmed}/releases/tag/{tag}",
                // 本通道的响应里没有 Release 正文 —— 更新日志另走不计配额的 releases.atom
                // (取不到时返回空发布说明,更新本身照常可用)。
                Notes = await FetchNotesViaAtomAsync(trimmed, tag, http, ct).ConfigureAwait(false),
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// HTML 回退通道的更新日志来源:请求 <c>/releases.atom</c>(公开摘要,不计 API 配额),
    /// 取出该版本的正文 HTML,反转成 Markdown 子集后交给统一解析器。
    /// <para>任何一步失败都返回 <see cref="ReleaseNotes.Empty"/> —— 更新日志拿不到不该让「检查更新」失败。</para>
    /// </summary>
    private static async Task<ReleaseNotes> FetchNotesViaAtomAsync(
        string repo, string tag, HttpClient http, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://github.com/{repo}/releases.atom");
            request.Headers.TryAddWithoutValidation("User-Agent", "McKuro");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return ReleaseNotes.Empty;
            }
            var atom = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var html = ReleaseNotesFeed.ExtractEntryHtml(atom, tag);
            if (html is null)
            {
                return ReleaseNotes.Empty;
            }
            return ReleaseNotesParser.Parse(
                ReleaseNotesFeed.ToMarkdown(html),
                McKuro.Core.Services.CoreStrings.CurrentLanguage);
        }
        catch (Exception)
        {
            return ReleaseNotes.Empty;
        }
    }

    /// <summary>
    /// 从资产名集合挑选当前平台可自动更新的资产(API 与 HTML 通道共用规则)。
    /// 命名约定:McKuro-win-x64-*.zip / McKuro-setup-*.exe / McKuro-osx-{arm64,x64}[-app].zip / McKuro-linux-x64-*.tar.gz。
    /// 规则:先按当前平台过滤(修复:Windows 曾误选 osx 包);zip 优先于 exe;
    /// mac 平铺 zip 优先于 .app.zip(后者解压会把 McKuro.app 嵌套进安装目录);
    /// Linux 无 zip 资产(tar.gz 需手动安装)→ 返回 null 不提示自动更新。
    /// platform/arch 参数仅供单测注入("win"/"osx"/"linux" + "x64"/"arm64")。
    /// </summary>
    public static string? PickAsset(IEnumerable<string?> names, string? platform = null, string? arch = null)
    {
        platform ??= System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows)
            ? "win"
            : System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.OSX)
                ? "osx"
                : "linux";
        arch ??= System.Runtime.InteropServices.RuntimeInformation.OSArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";

        var candidates = names
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Where(n => IsPlatformAsset(n!, platform, arch))
            .ToList();

        return candidates.FirstOrDefault(n => n!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                              && !n.Contains(".app.", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(n => n!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
               ?? (platform == "win"
                   ? candidates.FirstOrDefault(n => n!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                   // macOS 自 1.3.8.8 起只发布 .dmg(不再有裸 zip):没有这条回退,
                   // 检查更新会在两端都拿不到资产 → 静默返回"已是最新",macOS 更新通道等于断掉。
                   : platform == "osx"
                       ? candidates.FirstOrDefault(n => n!.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
                       : null);
    }

    private static bool IsPlatformAsset(string name, string platform, string arch) => platform switch
    {
        "win" => name.StartsWith("McKuro-win-", StringComparison.OrdinalIgnoreCase)
                 || name.StartsWith("McKuro-setup-", StringComparison.OrdinalIgnoreCase),
        "osx" => name.StartsWith($"McKuro-osx-{arch}", StringComparison.OrdinalIgnoreCase),
        _ => false, // linux:无自动更新资产
    };

    /// <summary>下载安装包到目标目录,返回本地路径;失败返回 null。
    /// 可靠性:独立长超时 HttpClient(共享客户端 60s 超时对大文件/慢速代理不够);
    /// 系统代理自动注入(macOS 上 DefaultProxy 不读系统设置);
    /// GitHub IP 域前置(见 <see cref="GitHubIpFronting"/>,默认关闭,应对 DNS 污染/解析不可达);
    /// 断点续传(.part 分块 + HTTP Range)+ 卡死重试(单次读取 60s 无数据即断,最多 4 次);
    /// <paramref name="fallbackUrl"/> 非空且与 <paramref name="url"/> 不同时,镜像整体失败后
    /// 自动改用该地址(通常是官方直链)再试一轮 —— 加速镜像不稳时不让更新卡死。
    /// <paramref name="expectedSha256"/> 非空时校验下载产物,摘要不符则丢弃并重试(见 <see cref="UpdateChecksum"/>)。
    /// <paramref name="requireChecksum"/> 为真且没有摘要时直接返回 null 不下载(自动安装路径应传 true,
    /// 见 <see cref="AppUpdateInfo.HasChecksum"/>)。</summary>
    public async Task<string?> DownloadAsync(
        string url,
        string destDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default,
        string? expectedSha256 = null,
        bool requireChecksum = false,
        string? fallbackUrl = null)
    {
        var primary = await DownloadCoreAsync(url, destDir, progress, ct, expectedSha256, requireChecksum).ConfigureAwait(false);
        if (primary is not null)
        {
            return primary;
        }
        if (string.IsNullOrWhiteSpace(fallbackUrl)
            || string.Equals(fallbackUrl, url, StringComparison.Ordinal))
        {
            return null;
        }
        System.Console.Error.WriteLine($"MCKURO-UPDATE dl: 加速源下载失败,回退直连重试: {fallbackUrl}");
        return await DownloadCoreAsync(fallbackUrl, destDir, progress, ct, expectedSha256, requireChecksum).ConfigureAwait(false);
    }

    /// <summary>单地址完整下载(重试/续传/校验),见 <see cref="DownloadAsync"/> 的可靠性说明。</summary>
    private async Task<string?> DownloadCoreAsync(
        string url,
        string destDir,
        IProgress<double>? progress,
        CancellationToken ct,
        string? expectedSha256,
        bool requireChecksum)
    {
        const int maxAttempts = 4;
        if (requireChecksum && string.IsNullOrWhiteSpace(expectedSha256))
        {
            System.Console.Error.WriteLine("MCKURO-UPDATE dl: 无 sha256 摘要且要求校验,拒绝下载");
            return null;
        }
        try
        {
            Directory.CreateDirectory(destDir);
            var fileName = Path.GetFileName(new Uri(url).AbsolutePath);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = "McKuro-Setup.exe";
            }
            var destPath = Path.Combine(destDir, fileName);
            var partPath = destPath + ".part";

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var resumeFrom = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
                    var detectedProxy = McKuro.Core.Services.Infrastructure.SystemProxyDetector.Detect();
                    System.Console.Error.WriteLine(
                        $"MCKURO-UPDATE dl: 第 {attempt}/{maxAttempts} 次 resume={resumeFrom} proxy={(detectedProxy is null ? "默认" : detectedProxy.ToString())} fronting={GitHubIpFronting.Enabled}");
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    if (resumeFrom > 0)
                    {
                        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(resumeFrom, null);
                    }
                    // 域前置 handler 内部已注入系统代理并设定连接池/超时参数
                    using var downloader = new HttpClient(GitHubIpFronting.CreateHandler(detectedProxy))
                    {
                        Timeout = TimeSpan.FromMinutes(15),
                    };
                    using var response = await downloader
                        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                        .ConfigureAwait(false);
                    // .part 已完整但上次在改名前退出:Range: bytes=<全长>- 会得到 416。
                    // 远端 Content-Range 报的总长与 .part 一致 → 直接进入校验/改名;
                    // 否则 .part 与远端不一致,删掉让下一轮从头下载(不删的话四次重试全是 416,且 .part 永远留着)。
                    var rangeNotSatisfiable = response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && resumeFrom > 0;
                    var partComplete = rangeNotSatisfiable
                        && response.Content.Headers.ContentRange?.Length == resumeFrom;
                    if (rangeNotSatisfiable && !partComplete)
                    {
                        try
                        {
                            File.Delete(partPath);
                        }
                        catch (Exception)
                        {
                            // 删除失败:下一轮仍会续传失败,最终返回 null
                        }
                    }
                    if (partComplete)
                    {
                        progress?.Report(1);
                    }
                    else
                    {
                        response.EnsureSuccessStatusCode();
                        var resumed = (int)response.StatusCode == 206 && resumeFrom > 0;
                        var total = response.Content.Headers.ContentLength.HasValue
                            ? response.Content.Headers.ContentLength.Value + (resumed ? resumeFrom : 0)
                            : -1;
                        if (!resumed)
                        {
                            resumeFrom = 0;
                        }

                        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        await using (var target = new FileStream(partPath, resumed ? FileMode.Append : FileMode.Create,
                            FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
                        {
                            var buffer = new byte[128 * 1024];
                            var downloaded = resumeFrom;
                            while (true)
                            {
                                // 单次读取 60 秒无数据视为连接卡死 → 抛出重试(断点续传)
                                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                                readCts.CancelAfter(TimeSpan.FromSeconds(60));
                                int read;
                                try
                                {
                                    read = await source.ReadAsync(buffer, readCts.Token).ConfigureAwait(false);
                                }
                                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                                {
                                    throw new TimeoutException("下载连接 60 秒无数据");
                                }
                                if (read == 0)
                                {
                                    break;
                                }
                                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                                downloaded += read;
                                progress?.Report(total > 0 ? (double)downloaded / total : 0);
                            }
                        }
                    }
                    // 完整性校验:仅在发布方提供摘要时执行。不符说明传输损坏或被篡改,
                    // 删除 .part 让下一轮从头下载(已下载字节不可信,不能续传)。
                    if (!string.IsNullOrWhiteSpace(expectedSha256))
                    {
                        var actual = await UpdateChecksum.ComputeSha256Async(partPath, ct).ConfigureAwait(false);
                        if (!UpdateChecksum.Matches(expectedSha256, actual))
                        {
                            System.Console.Error.WriteLine(
                                $"MCKURO-UPDATE dl: sha256 不符 期望={expectedSha256} 实际={actual ?? "计算失败"}");
                            try
                            {
                                File.Delete(partPath);
                            }
                            catch (Exception)
                            {
                                // 删除失败不影响重试判定,下一轮 Create 会覆盖
                            }
                            throw new InvalidDataException("下载包 sha256 校验失败");
                        }
                        System.Console.Error.WriteLine("MCKURO-UPDATE dl: sha256 校验通过");
                    }

                    File.Move(partPath, destPath, true);
                    return destPath;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return null;
                }
                catch (Exception ex)
                {
                    System.Console.Error.WriteLine(
                        $"MCKURO-UPDATE dl: 第 {attempt}/{maxAttempts} 次失败: {ex.GetType().Name} {ex.Message}");
                    if (attempt >= maxAttempts)
                    {
                        return null;
                    }
                    await RetryDelay(TimeSpan.FromSeconds(attempt * 2), CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>GitHub Releases API 响应模型(snake_case 字段)。</summary>
public sealed class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    /// <summary>Release 正文(Markdown);发布方常在此写 sha256 摘要。</summary>
    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("html_url")]
    public string? HtmlUrl { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAsset>? Assets { get; set; }
}

public sealed class GitHubAsset
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("size")]
    public long? Size { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; set; }

    /// <summary>
    /// GitHub 自动计算的资产摘要(<c>sha256:&lt;64hex&gt;</c>)。
    /// <para>
    /// 自 v1.3.3.1 起不再上传 <c>*.sha256</c> 摘要资产,改由本字段提供校验值
    /// (Release 页面上可复制的 sha256 文本即此字段)。旧资产无该字段时为 null,
    /// 此时回退 <c>*.sha256</c> 资产解析,保证 v1.3.3 及更早版本仍可校验。
    /// </para>
    /// </summary>
    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}

[JsonSerializable(typeof(GitHubRelease))]
[JsonSerializable(typeof(List<GitHubAsset>))]
public sealed partial class GitHubJsonContext : JsonSerializerContext;
