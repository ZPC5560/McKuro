using System.Text.Json;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Update;

namespace McKuro.Tests;

/// <summary>应用自更新测试(对齐 Haiyu UpdateAppViewModel)。</summary>
public class AppUpdateServiceTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.0.0", false)]
    [InlineData("1.0.0", "1.2.0", true)]
    [InlineData("1.4.0", "1.4.0.1", true)]
    [InlineData("1.4.1", "1.4.0.1", false)]
    [InlineData("1.2.0", "1.0.0", false)]
    [InlineData("1.5.0", "2.0.0", true)]
    public void IsNewer_Compares_Versions(string current, string remote, bool expected)
    {
        Assert.Equal(expected, AppUpdateService.IsNewer(current, remote));
    }

    /// <summary>
    /// 四段版本号必须完整保留:<c>Version.ToString(3)</c> 会把 1.3.3.1 截成 "1.3.3",
    /// 导致<b>已升级到 1.3.3.1 的用户仍被判为"有新版本"</b>,更新提示永远消不掉。
    /// </summary>
    [Theory]
    [InlineData(1, 3, 3, 0, "1.3.3")]      // 第四段为 0:保持既有三段展示
    [InlineData(1, 3, 3, 1, "1.3.3.1")]    // 补丁版:不得截断
    [InlineData(1, 3, 3, 2, "1.3.3.2")]
    [InlineData(1, 4, 0, 0, "1.4.0")]
    [InlineData(1, 4, 0, 1, "1.4.0.1")]
    [InlineData(2, 0, 0, 1, "2.0.0.1")]
    public void FormatVersion_Keeps_Four_Segments(int major, int minor, int build, int revision, string expected)
    {
        Assert.Equal(expected, AppUpdateService.FormatVersion(new Version(major, minor, build, revision)));
    }

    [Fact]
    public void FormatVersion_Null_Falls_Back()
    {
        Assert.Equal("1.0.0", AppUpdateService.FormatVersion(null));
    }

    /// <summary>
    /// 端到端回归:安装 1.3.3.1 后检查到的最新版仍是 1.3.3.1 → 必须判定"已是最新",
    /// 否则四段版本会陷入"提示更新 → 更新完仍提示"的循环。
    /// </summary>
    [Fact]
    public void Installed_Four_Segment_Version_Is_Not_Newer_Than_Itself()
    {
        var current = AppUpdateService.FormatVersion(new Version(1, 3, 3, 1));
        Assert.False(AppUpdateService.IsNewer(current, "1.3.3.1"));
        // 而旧版(1.3.3)应当收到 1.3.3.1 的更新提示
        Assert.True(AppUpdateService.IsNewer(AppUpdateService.FormatVersion(new Version(1, 3, 3, 0)), "1.3.3.1"));
    }

    [Fact]
    public void PickAsset_NoMatchingAsset_ReturnsNull()
    {
        Assert.Null(AppUpdateService.PickAsset(["README.txt", "source.zip"], "win"));
        Assert.Null(AppUpdateService.PickAsset([], "win"));
        Assert.Null(AppUpdateService.PickAsset([null, ""], "win"));
    }

    // v1.2.0 真实资产清单(全平台发布后,Windows 曾误选 osx 包 → PickAsset 平台过滤回归)
    private static readonly string[] V120Assets =
    [
        "mckuro-1.2.0-1.x86_64.rpm",
        "McKuro-linux-x64-1.2.0.tar.gz",
        "McKuro-osx-arm64-1.2.0.app.zip",
        "McKuro-osx-arm64-1.2.0.dmg",
        "McKuro-osx-arm64-1.2.0.zip",
        "McKuro-osx-x64-1.2.0.app.zip",
        "McKuro-osx-x64-1.2.0.dmg",
        "McKuro-osx-x64-1.2.0.zip",
        "McKuro-setup-1.2.0.exe",
        "McKuro-win-x64-1.2.0.zip",
        "mckuro_1.2.0_amd64.deb",
    ];

    [Fact]
    public void PickAsset_Windows_PrefersWinZip_IgnoresForeignPlatforms()
    {
        Assert.Equal("McKuro-win-x64-1.2.0.zip", AppUpdateService.PickAsset(V120Assets, "win"));
    }

    [Fact]
    public void PickAsset_Windows_FallsBackToSetupExe()
    {
        var names = new[] { "McKuro-osx-arm64-1.2.0.zip", "McKuro-setup-1.2.0.exe" };
        Assert.Equal("McKuro-setup-1.2.0.exe", AppUpdateService.PickAsset(names, "win"));
    }

    [Theory]
    [InlineData("arm64", "McKuro-osx-arm64-1.2.0.zip")]
    [InlineData("x64", "McKuro-osx-x64-1.2.0.zip")]
    public void PickAsset_Mac_PrefersFlatZipOverAppZip(string arch, string expected)
    {
        // .app.zip 解压会把 McKuro.app 嵌套进 Contents/MacOS,平铺 zip 才与安装目录布局一致
        Assert.Equal(expected, AppUpdateService.PickAsset(V120Assets, "osx", arch));
    }

    [Fact]
    public void PickAsset_Linux_HasNoAutoUpdateAsset()
    {
        // tar.gz 无法走 zip 解压替换流程 → 不提示自动更新(手动下载)
        Assert.Null(AppUpdateService.PickAsset(V120Assets, "linux"));
    }

    // 1.3.8.8 起 macOS 只发布 .dmg(CI 不再产出裸 zip / .app.zip)。
    // 若没有 dmg 回退,检查更新在两个通道都挑不到资产 → 静默当作"已是最新",macOS 更新彻底失效。
    private static readonly string[] V1388Assets =
    [
        "mckuro-1.3.8.8-1.x86_64.rpm",
        "McKuro-osx-arm64-1.3.8.8.dmg",
        "McKuro-osx-x64-1.3.8.8.dmg",
        "McKuro-setup-1.3.8.8.exe",
        "McKuro-win-x64-1.3.8.8.zip",
        "mckuro_1.3.8.8_amd64.deb",
    ];

    [Theory]
    [InlineData("arm64", "McKuro-osx-arm64-1.3.8.8.dmg")]
    [InlineData("x64", "McKuro-osx-x64-1.3.8.8.dmg")]
    public void PickAsset_Mac_FallsBackToDmg_WhenNoZipIsPublished(string arch, string expected)
    {
        Assert.Equal(expected, AppUpdateService.PickAsset(V1388Assets, "osx", arch));
    }

    [Fact]
    public void PickAsset_Mac_StillPrefersZip_WhenBothArePresent()
    {
        // 过渡期回归:老版本 tag 里 zip 与 dmg 并存时,仍走经过验证的 zip 替换流程
        Assert.Equal("McKuro-osx-arm64-1.2.0.zip", AppUpdateService.PickAsset(V120Assets, "osx", "arm64"));
    }

    [Fact]
    public void GitHub_Release_Json_Deserializes_With_SourceGen_Context()
    {
        var json = """
            {
              "tag_name": "v2.1.0",
              "assets": [
                {
                  "name": "McKuro-Setup-2.1.0.exe",
                  "size": 52428800,
                  "browser_download_url": "https://github.com/owner/repo/releases/download/v2.1.0/McKuro-Setup-2.1.0.exe"
                },
                {
                  "name": "McKuro-win-x64.zip",
                  "size": 1024,
                  "browser_download_url": "https://github.com/owner/repo/releases/download/v2.1.0/McKuro-win-x64.zip"
                }
              ]
            }
            """;
        var release = JsonSerializer.Deserialize(json, GitHubJsonContext.Default.GitHubRelease);
        Assert.NotNull(release);
        Assert.Equal("v2.1.0", release!.TagName);
        Assert.Equal(2, release.Assets!.Count);

        // 应优先选 exe 安装包
        var asset = release.Assets.FirstOrDefault(a =>
            a.Name?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true);
        Assert.NotNull(asset);
        Assert.Equal("McKuro-Setup-2.1.0.exe", asset!.Name);
    }

    [Fact]
    public async Task CheckAsync_Empty_Repo_Returns_Null()
    {
        var service = new AppUpdateService(new HttpClient());
        Assert.Null(await service.CheckAsync(""));
        Assert.Null(await service.CheckAsync("   "));
    }

    // ---------------- GitHub 资产摘要(自 v1.3.3.1 起取代 *.sha256 资产) ----------------

    /// <summary>资产自带摘要的标准形态是 <c>sha256:&lt;64hex&gt;</c>(API digest 与发布页文本同源)。</summary>
    [Theory]
    [InlineData("sha256:6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8",
        "6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8")]
    [InlineData("SHA256:6C63835CBD58FF667DED2AAD28E52D14C47CB071E828A4678B7AFF0FB22551B8",
        "6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8")] // 大写归一化
    [InlineData("  sha256:0eb7b65f217f3013f38671a51d0812b68ebea852f37c010366d8f6850160ca38  ",
        "0eb7b65f217f3013f38671a51d0812b68ebea852f37c010366d8f6850160ca38")] // 首尾空白
    public void ParseDigest_Accepts_Sha256_Prefixed_Hex(string digest, string expected)
    {
        Assert.Equal(expected, UpdateChecksum.ParseDigest(digest));
    }

    /// <summary>
    /// 无摘要/其它算法一律返回 null —— 调用方据此视为"发布方未提供摘要"跳过校验,
    /// 不得把 md5 等别的算法误当成 sha256(那会把正确下载包判成损坏并反复重下)。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sha256:")]                 // 只有前缀
    [InlineData("sha256:abc123")]           // 不足 64 位
    [InlineData("md5:d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8")] // 无算法前缀
    public void ParseDigest_Rejects_Missing_Or_Other_Algorithms(string? digest)
    {
        Assert.Null(UpdateChecksum.ParseDigest(digest));
    }

    [Fact]
    public void GitHub_Asset_Digest_Deserializes_Into_Model()
    {
        // 真实 v1.3.3 响应片段(摘要与实际发布页显示一致)
        var json = """
            {
              "tag_name": "v1.3.3",
              "assets": [
                {
                  "name": "McKuro-win-x64-1.3.3.zip",
                  "size": 134813171,
                  "browser_download_url": "https://github.com/o/r/releases/download/v1.3.3/McKuro-win-x64-1.3.3.zip",
                  "digest": "sha256:6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8"
                }
              ]
            }
            """;
        var release = JsonSerializer.Deserialize(json, GitHubJsonContext.Default.GitHubRelease);
        var asset = Assert.Single(release!.Assets!);
        Assert.Equal(
            "6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8",
            UpdateChecksum.ParseDigest(asset.Digest));
    }

    /// <summary>各平台资产名 → 该资产独有的摘要(用于断言摘要没有串行)。</summary>
    private static readonly (string Name, string Digest)[] HtmlDigestAssets =
    [
        ("McKuro-win-x64-1.3.3.zip", "1111111111111111111111111111111111111111111111111111111111111111"),
        ("McKuro-setup-1.3.3.exe", "2222222222222222222222222222222222222222222222222222222222222222"),
        ("McKuro-osx-arm64-1.3.3.zip", "3333333333333333333333333333333333333333333333333333333333333333"),
        ("McKuro-osx-x64-1.3.3.zip", "4444444444444444444444444444444444444444444444444444444444444444"),
    ];

    /// <summary>
    /// HTML 回退通道(匿名 API 限流时的常用路径)此前完全不解析摘要。
    /// 现按资产行取 GitHub 计算的 sha256 —— 必须取自**本资产所在行**,
    /// 取错行会把正确下载包判成损坏并反复重下。
    /// <para>直接覆盖解析器:Linux 上无自动更新资产(PickAsset 返回 null),走不到该分支。</para>
    /// </summary>
    [Fact]
    public void ParseHtmlAssetDigest_Scopes_Digest_To_Its_Own_Row()
    {
        var fragment = string.Join("\n", HtmlDigestAssets.Select(a =>
            $"""
             <li class="Box-row d-flex">
               <a href="/owner/repo/releases/download/v1.3.3/{a.Name}" rel="nofollow">{a.Name}</a>
               <span class="Truncate-text">sha256:{a.Digest}</span>
             </li>
             """));

        // 每个资产都取到自己的摘要(不含别的资产行)
        foreach (var (name, digest) in HtmlDigestAssets)
        {
            Assert.Equal(digest, AppUpdateService.ParseHtmlAssetDigest(fragment, "owner/repo", name));
        }

        // 未知资产 / 空片段 → null(视为无摘要,不阻断更新)
        Assert.Null(AppUpdateService.ParseHtmlAssetDigest(fragment, "owner/repo", "McKuro-linux-x64-1.3.3.tar.gz"));
        Assert.Null(AppUpdateService.ParseHtmlAssetDigest("", "owner/repo", "McKuro-win-x64-1.3.3.zip"));
    }

    /// <summary>
    /// 端到端:HTML 回退通道在 API 限流时被启用,且所选资产带摘要。
    /// Linux 无自动更新资产(设计如此)→ 该平台不产生更新信息,断言相应跳过。
    /// </summary>
    [Fact]
    public async Task Check_Via_Html_Fallback_Reads_Per_Asset_Digest()
    {
        var fragment = string.Join("\n", HtmlDigestAssets.Select(a =>
            $"""
             <li class="Box-row d-flex">
               <a href="/owner/repo/releases/download/v1.3.3/{a.Name}" rel="nofollow">{a.Name}</a>
               <span class="Truncate-text">sha256:{a.Digest}</span>
             </li>
             """));

        var service = new AppUpdateService(new HttpClient(new HtmlFallbackHandler(fragment)));
        var info = await service.CheckAsync("owner/repo", forceRefresh: true);

        if (info is null)
        {
            // Linux:无自动更新资产,通道按设计返回空
            return;
        }
        var picked = HtmlDigestAssets.FirstOrDefault(a => a.Name == info.AssetName);
        Assert.False(picked.Name is null, $"未预期的资产:{info.AssetName}");
        Assert.Equal(picked.Digest, info.Sha256);
    }

    /// <summary>
    /// API 通道返回 <c>digest</c> 时应据此校验(不再依赖已移除的 *.sha256 资产),
    /// 且 API 优先于 HTML 回退。
    /// </summary>
    [Fact]
    public async Task Check_Via_Api_Uses_Asset_Digest()
    {
        const string digest = "6c63835cbd58ff667ded2aad28e52d14c47cb071e828a4678b7aff0fb22551b8";
        var json = $$"""
            {"tag_name":"v9.9.9","assets":[{"name":"McKuro-win-x64-9.9.9.zip","size":1024,
              "browser_download_url":"https://github.com/o/r/releases/download/v9.9.9/McKuro-win-x64-9.9.9.zip",
              "digest":"sha256:{{digest}}"}]}
            """;
        var service = new AppUpdateService(new HttpClient(new StaticJsonHandler(json)));
        var info = await service.CheckAsync("owner/repo", forceRefresh: true);

        // Linux 无自动更新资产 → 结果为空;仅在 Windows/macOS 上断言摘要
        if (info is not null)
        {
            Assert.Equal("McKuro-win-x64-9.9.9.zip", info.AssetName);
            Assert.Equal(digest, info.Sha256);
        }
    }

    /// <summary>API 返回 403(限流)时提供 HTML 回退所需的两段响应。</summary>
    private sealed class HtmlFallbackHandler(string fragment) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri?.ToString() ?? "";
            if (uri.Contains("api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                // 匿名配额耗尽 → 触发 HTML 回退
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
            }
            if (uri.Contains("expanded_assets", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(fragment),
                });
            }
            // /releases/latest:302 到 tag 页(代码从最终 URL 解析 tag)
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(""),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://github.com/owner/repo/releases/tag/v1.3.3"),
            };
            return Task.FromResult(response);
        }
    }

    /// <summary>固定返回一段 Release JSON 的 handler(模拟 API 通道)。</summary>
    private sealed class StaticJsonHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json),
            });
    }

    // ---------------- 更新日志(发布说明)随检查结果一起返回 ----------------

    /// <summary>Release 正文里的本版更新日志:检查更新必须把它带回界面(而不是只报"有新版本")。</summary>
    private const string ReleaseBodyWithNotes = """
        ### Added

        - **新增更新日志展示**：检查更新时自动带出新版本的更新说明

        ---

        ## English

        ### Added

        - **Show release notes on update**: the checker now returns the new version's notes
        """;

    private static string CannedReleaseJsonWithNotes(string tag, string platformAsset)
        => System.Text.Json.JsonSerializer.Serialize(new
        {
            tag_name = tag,
            body = ReleaseBodyWithNotes,
            html_url = $"https://github.com/o/r/releases/tag/{tag}",
            assets = new[]
            {
                new
                {
                    name = platformAsset,
                    size = 1024,
                    browser_download_url = $"https://github.com/o/r/releases/download/{tag}/{platformAsset}",
                },
            },
        });

    /// <summary>当前平台能挑到的资产名(测试在三个平台的 CI 上都会跑)。</summary>
    private static string PlatformAsset(string version) =>
        OperatingSystem.IsWindows() ? $"McKuro-win-x64-{version}.zip"
        : OperatingSystem.IsMacOS() ? $"McKuro-osx-arm64-{version}.dmg"
        : // Linux 无自动更新资产:给一个 Windows 资产,断言在这种平台上前提不成立,直接跳过
          $"McKuro-win-x64-{version}.zip";

    [Collection(LauncherPredownloadCollection.Name)]
    public sealed class InterfaceLanguageTests
    {
        /// <summary>
        /// API 通道:Release 正文按界面语言解析成结构化的更新日志。
        /// 中文界面拿中文条目、英文界面拿英文条目 —— 这是「更新检测自动带出对应语言更新日志」的核心回归。
        /// </summary>
        [Theory]
        [InlineData("zh-Hans", "新增更新日志展示")]
        [InlineData("en-US", "Show release notes on update")]
        public async Task Check_Via_Api_Returns_ReleaseNotes_InInterfaceLanguage(string language, string expected)
        {
            var previous = McKuro.Core.Services.CoreStrings.CurrentLanguage;
            McKuro.Core.Services.CoreStrings.CurrentLanguage = language;
            try
            {
                var asset = PlatformAsset("9.9.9");
                var service = new AppUpdateService(
                    new HttpClient(new StaticJsonHandler(CannedReleaseJsonWithNotes("v9.9.9", asset))));
                var info = await service.CheckAsync("owner/repo", forceRefresh: true);

                // Linux 没有自动更新资产 → 不产生更新信息,该平台只验证「不炸」
                if (info is null)
                {
                    return;
                }
                Assert.False(info.Notes.IsEmpty, "检查更新应带回发布说明");
                Assert.Contains(expected, info.Notes.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
                // 双语版本两种语言都能切
                Assert.True(info.Notes.HasBothLanguages);
                Assert.NotNull(info.ReleaseUrl);
            }
            finally
            {
                McKuro.Core.Services.CoreStrings.CurrentLanguage = previous;
            }
        }
    }

    /// <summary>发布方没写正文时不能伪造更新日志:Notes 必须是空实例,界面据此隐藏区块。</summary>
    [Fact]
    public async Task Check_Via_Api_Without_Body_Returns_Empty_Notes()
    {
        var asset = PlatformAsset("9.9.9");
        var json = $$"""
            {"tag_name":"v9.9.9","assets":[{"name":"{{asset}}","size":1024,
              "browser_download_url":"https://github.com/o/r/releases/download/v9.9.9/{{asset}}"}]}
            """;
        var service = new AppUpdateService(new HttpClient(new StaticJsonHandler(json)));
        var info = await service.CheckAsync("owner/repo", forceRefresh: true);

        if (info is null)
        {
            return; // Linux:无自动更新资产
        }
        Assert.True(info.Notes.IsEmpty);
        Assert.Null(info.Notes.Primary);
    }

    /// <summary>
    /// HTML 回退通道(API 限流时的常用路径)自身没有 Release 正文,
    /// 必须改从 <c>releases.atom</c> 补齐 —— 否则限流时弹出的更新提示没有任何更新日志。
    /// </summary>
    [Fact]
    public async Task Check_Via_Html_Fallback_Fills_Notes_From_Atom()
    {
        var asset = PlatformAsset("9.9.9");
        var fragment = $"""
            <li class="Box-row d-flex">
              <a href="/owner/repo/releases/download/v9.9.9/{asset}">@{asset}</a>
              <span>sha256:{"a".PadRight(64, 'a')}</span>
            </li>
            """;
        var atom = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <feed xmlns="http://www.w3.org/2005/Atom">
              <entry>
                <link rel="alternate" type="text/html" href="https://github.com/owner/repo/releases/tag/v9.9.9"/>
                <title>McKuro v9.9.9</title>
                <content type="html">&lt;h3&gt;Added&lt;/h3&gt;&lt;ul&gt;&lt;li&gt;&lt;strong&gt;来自 atom 的条目&lt;/strong&gt;&lt;/li&gt;&lt;/ul&gt;</content>
              </entry>
            </feed>
            """;

        var service = new AppUpdateService(new HttpClient(new HtmlFallbackWithAtomHandler(fragment, atom.Replace("@", ""))));
        var info = await service.CheckAsync("owner/repo", forceRefresh: true);

        if (info is null)
        {
            return; // Linux:无自动更新资产
        }
        Assert.False(info.Notes.IsEmpty, "HTML 回退通道应从 releases.atom 补齐更新日志");
        Assert.Contains("来自 atom 的条目", info.Notes.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
    }

    /// <summary>API 403(限流)+ expanded_assets 片段 + releases.atom 摘要的三段式假服务端。</summary>
    private sealed class HtmlFallbackWithAtomHandler(string fragment, string atom) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri?.ToString() ?? "";
            if (uri.Contains("api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
            }
            if (uri.Contains("releases.atom", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(atom),
                });
            }
            if (uri.Contains("expanded_assets", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(fragment),
                });
            }
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(""),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://github.com/owner/repo/releases/tag/v9.9.9"),
            };
            return Task.FromResult(response);
        }
    }

    // 固定 Release 响应:断言只看"哪个客户端被命中",不依赖平台资产选择(Linux 无自动更新资产,结果为 null)
    private const string CannedReleaseJson =
        """{"tag_name":"v9.9.9","assets":[{"name":"McKuro-win-x64-9.9.9.zip","size":1024,"browser_download_url":"https://github.com/o/r/releases/download/v9.9.9/McKuro-win-x64-9.9.9.zip"}]}""";

    /// <summary>记录命中次数的假 handler,任何请求都返回罐头 Release JSON。</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public int Hits;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Hits);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(CannedReleaseJson),
            });
        }
    }

    [Fact]
    public async Task Check_FrontingDisabled_UsesSharedClient()
    {
        var shared = new RecordingHandler();
        var service = new AppUpdateService(new HttpClient(shared));
        try
        {
            await service.CheckAsync("owner/repo", forceRefresh: true);
            Assert.True(shared.Hits >= 1);
        }
        finally
        {
            GitHubIpFronting.Enabled = false; // 静态全局,测试后必须还原
        }
    }

    [Fact]
    public async Task Check_FrontingEnabled_RoutesCheckThroughFrontingClient()
    {
        // 回归:此前域前置仅下载通道生效,DNS 污染用户开开关后"检查更新"仍走系统 DNS
        GitHubIpFronting.Enabled = true;
        var shared = new RecordingHandler();
        var fronted = new RecordingHandler();
        var service = new AppUpdateService(new HttpClient(shared));
        service.FrontingClientFactory = _ => new HttpClient(fronted);
        try
        {
            await service.CheckAsync("owner/repo", forceRefresh: true);
            Assert.True(fronted.Hits >= 1, "检查请求应走域前置客户端");
            Assert.Equal(0, shared.Hits);
        }
        finally
        {
            GitHubIpFronting.Enabled = false;
        }
    }

    [Fact]
    public async Task Download_From_Local_Http_Server()
    {
        // 简易本地 HTTP 服务器模拟 GitHub asset 下载
        var payload = new byte[256 * 1024];
        new Random(42).NextBytes(payload);

        using var listener = new System.Net.HttpListener();
        var prefix = $"http://127.0.0.1:{GetFreePort()}/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var ctx = await listener.GetContextAsync();
                    ctx.Response.ContentLength64 = payload.Length;
                    await ctx.Response.OutputStream.WriteAsync(payload);
                    ctx.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        });

        var service = new AppUpdateService(new HttpClient());
        var destDir = Path.Combine(Path.GetTempPath(), "mckuro-upd-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = await service.DownloadAsync(prefix + "McKuro-Setup.exe", destDir);
            Assert.NotNull(path);
            Assert.True(File.Exists(path!));
            Assert.Equal(payload.Length, new FileInfo(path!).Length);
        }
        finally
        {
            listener.Stop();
            try { Directory.Delete(destDir, true); } catch { }
        }
    }

    [Fact]
    public async Task Download_CompletePart_416_IsAcceptedInsteadOfRetryingForever()
    {
        // .part 已完整但上次在改名前退出:续传请求 Range: bytes=<全长>- 得到 416,
        // 远端 Content-Range 总长与 .part 一致时应直接改名完成,而不是四次重试全失败。
        var payload = new byte[64 * 1024];
        new Random(7).NextBytes(payload);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();

        using var listener = new System.Net.HttpListener();
        var prefix = $"http://127.0.0.1:{GetFreePort()}/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var ctx = await listener.GetContextAsync();
                    if (ctx.Request.Headers["Range"] is { Length: > 0 })
                    {
                        ctx.Response.StatusCode = 416;
                        ctx.Response.Headers.Add("Content-Range", $"bytes */{payload.Length}");
                        ctx.Response.ContentLength64 = 0;
                    }
                    else
                    {
                        ctx.Response.ContentLength64 = payload.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload);
                    }
                    ctx.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        });

        var service = new AppUpdateService(new HttpClient()) { RetryDelay = (_, _) => Task.CompletedTask };
        var destDir = Path.Combine(Path.GetTempPath(), "mckuro-upd416-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destDir);
        File.WriteAllBytes(Path.Combine(destDir, "McKuro-Setup.exe.part"), payload);
        try
        {
            var path = await service.DownloadAsync(prefix + "McKuro-Setup.exe", destDir, expectedSha256: sha);
            Assert.NotNull(path);
            Assert.Equal(payload, File.ReadAllBytes(path!));
            Assert.False(File.Exists(path + ".part"));
        }
        finally
        {
            listener.Stop();
            try { Directory.Delete(destDir, true); } catch { }
        }
    }

    [Fact]
    public async Task Download_RequireChecksum_WithoutSha256_RefusesWithoutNetwork()
    {
        // 无摘要时不得自动安装:自动安装路径传 requireChecksum,连下载都不发起
        var handler = new RecordingHandler();
        var service = new AppUpdateService(new HttpClient(handler));
        var destDir = Path.Combine(Path.GetTempPath(), "mckuro-upd-nosha-" + Guid.NewGuid().ToString("N"));

        var path = await service.DownloadAsync("http://127.0.0.1:1/McKuro-Setup.exe", destDir,
            expectedSha256: null, requireChecksum: true);

        Assert.Null(path);
        Assert.False(Directory.Exists(destDir));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("abcdef", true)]
    public void UpdateInfo_HasChecksum_ReflectsSha256(string? sha, bool expected)
    {
        var info = new AppUpdateInfo { Version = "1.0.0", AssetName = "a.zip", AssetSize = 0, DownloadUrl = "https://x/a.zip", Sha256 = sha };
        Assert.Equal(expected, info.HasChecksum);
    }

    private static int GetFreePort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public void GraphicsComponents_Empty_Dir_Returns_Empty()
    {
        var paths = new GamePathResolver(() => Path.GetTempPath() + "\\no-such-dir-" + Guid.NewGuid().ToString("N"));
        var updater = new GameUpdater(null!, null!, null!, paths, Path.GetTempPath());
        Assert.Empty(updater.GetLocalGraphicsComponentVersions());
    }

    [Fact]
    public void GraphicsComponents_Missing_Dll_Reports_NotFound()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mckuro-gfx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var paths = new GamePathResolver(() => dir);
            var updater = new GameUpdater(null!, null!, null!, paths, Path.GetTempPath());
            var versions = updater.GetLocalGraphicsComponentVersions();
            Assert.Equal(3, versions.Count);
            Assert.All(versions, v => Assert.Equal("未找到文件", v.Version));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
