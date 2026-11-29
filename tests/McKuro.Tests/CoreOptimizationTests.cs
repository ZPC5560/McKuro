using System.Collections.Frozen;
using McKuro.Core.Models.Game;
using McKuro.Core.Models.Tower;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Update;

namespace McKuro.Tests;

/// <summary>
/// Core 层网络、AOT 源生成正则、只读 Frozen 集合与同步表单编码优化的回归/等价性测试。
/// </summary>
public sealed class CoreOptimizationTests
{
    // ---------- KuroHttpClient.BuildPost 同步表单编码等价性 ----------

    private static async Task AssertMatchesFormUrlEncodedContentAsync(Dictionary<string, string>? form)
    {
        using var http = new HttpClient();
        var client = new KuroHttpClient(http);
        using var request = client.BuildPost(
            "https://api.kurobbs.com/test/endpoint",
            new Dictionary<string, string> { ["source"] = "android", ["X-Test"] = "1" },
            form);

        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri("https://api.kurobbs.com/test/endpoint"), request.RequestUri);
        Assert.NotNull(request.Content);
        Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", request.Content.Headers.ContentType?.CharSet);

        var actualBytes = await request.Content.ReadAsByteArrayAsync();
        var actualText = await request.Content.ReadAsStringAsync();

        using var reference = new FormUrlEncodedContent(form ?? []);
        var expectedBytes = await reference.ReadAsByteArrayAsync();
        var expectedText = await reference.ReadAsStringAsync();

        Assert.Equal(expectedText, actualText);
        Assert.Equal(expectedBytes, actualBytes);
    }

    [Fact]
    public async Task BuildPost_NullForm_MatchesFormUrlEncodedContent()
    {
        await AssertMatchesFormUrlEncodedContentAsync(null);
    }

    [Fact]
    public async Task BuildPost_EmptyForm_MatchesFormUrlEncodedContent()
    {
        await AssertMatchesFormUrlEncodedContentAsync(new Dictionary<string, string>());
    }

    [Fact]
    public async Task BuildPost_EmptyAndNullValues_MatchesFormUrlEncodedContent()
    {
        await AssertMatchesFormUrlEncodedContentAsync(new Dictionary<string, string>
        {
            [""] = "",
            ["empty"] = "",
            ["nullVal"] = null!,
            ["normal"] = "ok",
        });
    }

    [Fact]
    public async Task BuildPost_ChineseSpacesAndSymbols_MatchesFormUrlEncodedContent()
    {
        await AssertMatchesFormUrlEncodedContentAsync(new Dictionary<string, string>
        {
            ["chinese"] = "鸣潮 今州 梦州 探索度",
            ["spaces"] = "hello world  multiple spaces",
            ["symbols"] = "a&b=c+d%20e%f#g?h/i:j@k",
            ["rfc3986"] = "-_.~!*'();,[]$<>\"\\",
            ["whitespace"] = "line1\r\nline2\tindent",
            ["emoji"] = "漂泊者🌟测试",
            ["key with space&=+%"] = "value+100%&done=true",
        });
    }

    [Fact]
    public void EncodeFormUrlEncoded_SpaceBecomesPlus_AndLiteralPercent20IsEscaped()
    {
        var encoded = KuroHttpClient.EncodeFormUrlEncoded(new Dictionary<string, string>
        {
            ["q"] = "a b",
            ["lit"] = "%20+&=",
        });

        Assert.Equal("q=a+b&lit=%2520%2B%26%3D", encoded);
    }

    [Fact]
    public void BuildPost_PreservesCustomHeaders()
    {
        using var http = new HttpClient();
        var client = new KuroHttpClient(http);
        using var request = client.BuildPost(
            "https://api.kurobbs.com/gamer/widget",
            new Dictionary<string, string>
            {
                ["source"] = "android",
                ["token"] = "tok-123",
                ["User-Agent"] = "okhttp/3.11.0",
            },
            new Dictionary<string, string> { ["gameId"] = "3" });

        Assert.Equal(["android"], request.Headers.GetValues("source"));
        Assert.Equal(["tok-123"], request.Headers.GetValues("token"));
        Assert.Equal("okhttp/3.11.0", request.Headers.UserAgent.ToString());
    }

    // ---------- ExploreRegionCatalog FrozenDictionary / FrozenSet 查找 ----------

    [Fact]
    public void ExploreRegionCatalog_ConfiguredCountries_UseFrozenAreaSetsAndPreserveOrder()
    {
        Assert.True(ExploreRegionCatalog.HasSubRegions(1));
        Assert.True(ExploreRegionCatalog.HasSubRegions(3));
        Assert.True(ExploreRegionCatalog.HasSubRegions(4));
        Assert.False(ExploreRegionCatalog.HasSubRegions(2));
        Assert.False(ExploreRegionCatalog.HasSubRegions(999));

        Assert.Equal(["Jinzhou", "Mengzhou"], ExploreRegionCatalog.SubRegionsOf(1).Select(r => r.Key));
        Assert.Equal(["Ragunna", "Septimont"], ExploreRegionCatalog.SubRegionsOf(3).Select(r => r.Key));
        Assert.Equal(["LahaiRoi", "IceSurface", "DarkPlain"], ExploreRegionCatalog.SubRegionsOf(4).Select(r => r.Key));
        Assert.Empty(ExploreRegionCatalog.SubRegionsOf(999));

        foreach (var countryId in new[] { 1, 3, 4 })
        {
            foreach (var sub in ExploreRegionCatalog.SubRegionsOf(countryId))
            {
                Assert.IsAssignableFrom<FrozenSet<int>>(sub.AreaIds);
                Assert.Equal(ExploreRegionCatalog.LabelKeyOf(sub.Key), sub.LabelKey);
            }
        }
    }

    [Theory]
    [InlineData(1, 2, "Jinzhou")]
    [InlineData(1, 14, "Jinzhou")]
    [InlineData(1, 46, "Mengzhou")]
    [InlineData(1, 44004, "Mengzhou")]
    [InlineData(1, 99999, ExploreRegionCatalog.OtherKey)]
    [InlineData(3, 16, "Ragunna")]
    [InlineData(3, 34, "Ragunna")]
    [InlineData(3, 33, "Septimont")]
    [InlineData(3, 36, "Septimont")]
    [InlineData(3, 99999, ExploreRegionCatalog.OtherKey)]
    [InlineData(4, 36102, "LahaiRoi")]
    [InlineData(4, 41006, "IceSurface")]
    [InlineData(4, 42004, "DarkPlain")]
    [InlineData(4, 99999, ExploreRegionCatalog.OtherKey)]
    [InlineData(2, 100, null)]
    public void ExploreRegionCatalog_SubRegionOf_ResolvesExpectedKey(int countryId, int areaId, string? expected)
    {
        Assert.Equal(expected, ExploreRegionCatalog.SubRegionOf(countryId, areaId));
    }

    [Fact]
    public void ExploreRegionCatalog_OrderOf_MatchesDeclarationOrderWithOtherLast()
    {
        Assert.Equal(0, ExploreRegionCatalog.OrderOf(4, "LahaiRoi"));
        Assert.Equal(1, ExploreRegionCatalog.OrderOf(4, "IceSurface"));
        Assert.Equal(2, ExploreRegionCatalog.OrderOf(4, "DarkPlain"));
        Assert.Equal(3, ExploreRegionCatalog.OrderOf(4, ExploreRegionCatalog.OtherKey));
        Assert.Equal(0, ExploreRegionCatalog.OrderOf(2, "Unconfigured"));
    }

    // ---------- GitHubIpFronting FrozenDictionary 大小写不敏感查找 ----------

    [Theory]
    [InlineData("github.com", "GITHUB.COM")]
    [InlineData("api.github.com", "API.GitHub.COM")]
    [InlineData("codeload.github.com", "CodeLoad.GitHub.Com")]
    [InlineData("avatars.githubusercontent.com", "AVATARS.GITHUBUSERCONTENT.COM")]
    [InlineData("github.githubassets.com", "GITHUB.GITHUBASSETS.COM")]
    public void GitHubIpFronting_Resolve_DirectHostsAreCaseInsensitive(string lower, string mixed)
    {
        var lowerIps = GitHubIpFronting.Resolve(lower);
        var mixedIps = GitHubIpFronting.Resolve(mixed);

        Assert.NotEmpty(lowerIps);
        Assert.Equal(lowerIps, mixedIps);
    }

    [Theory]
    [InlineData("release-assets.githubusercontent.com", "RELEASE-ASSETS.GITHUBUSERCONTENT.COM", "github.com")]
    [InlineData("objects.githubusercontent.com", "Objects.GitHubUserContent.Com", "github.com")]
    [InlineData("objects-origin.githubusercontent.com", "OBJECTS-ORIGIN.GITHUBUSERCONTENT.COM", "github.com")]
    [InlineData("github-releases.githubusercontent.com", "GITHUB-RELEASES.GITHUBUSERCONTENT.COM", "*.githubusercontent.com")]
    [InlineData("github-registry-files.githubusercontent.com", "GitHub-Registry-Files.GitHubUserContent.Com", "*.githubusercontent.com")]
    public void GitHubIpFronting_Resolve_AliasesAreCaseInsensitiveAndMatchFallback(
        string aliasLower, string aliasMixed, string expectedTarget)
    {
        var targetIps = GitHubIpFronting.Resolve(expectedTarget);
        var lowerIps = GitHubIpFronting.Resolve(aliasLower);
        var mixedIps = GitHubIpFronting.Resolve(aliasMixed);

        Assert.NotEmpty(targetIps);
        Assert.Equal(targetIps, lowerIps);
        Assert.Equal(targetIps, mixedIps);
    }

    [Fact]
    public void GitHubIpFronting_Resolve_WildcardSubdomainAndUnknownHost()
    {
        var wildcard = GitHubIpFronting.Resolve("*.githubusercontent.com");
        var customSub = GitHubIpFronting.Resolve("CUSTOM-CDN.GITHUBUSERCONTENT.COM");

        Assert.NotEmpty(wildcard);
        Assert.Equal(wildcard, customSub);
        Assert.Empty(GitHubIpFronting.Resolve("example.org"));
        Assert.Empty(GitHubIpFronting.Resolve("   "));
    }

    // ---------- GameUpdater.ExtractHistoricalVersions 源生成正则 ----------

    [Fact]
    public void ExtractHistoricalVersions_GeneratedRegex_ParsesMultiSegmentAndSortsNumerically()
    {
        var update = new KuroUpdateData
        {
            Version = "10.2.0",
            Config = new KuroConfig
            {
                PatchConfig =
                [
                    new KuroPatchConfig { IndexFile = "launcher/10.2.0/hash/10.2.0/2.0/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "launcher/10.2.0/hash/10.2.0/3.7.0.1/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "launcher/10.2.0/hash/10.2.0/10.1.0/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "launcher/10.2.0/hash/10.2.0/3.6.1/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "launcher/10.2.0/hash/10.2.0/3.6.1/indexFile.json" },
                ],
            },
        };

        var versions = GameUpdater.ExtractHistoricalVersions(update);

        Assert.Equal(["10.1.0", "3.7.0.1", "3.6.1", "2.0"], versions);
    }

    [Fact]
    public void ExtractHistoricalVersions_GeneratedRegex_IgnoresMalformedOrSingleVersionPaths()
    {
        var update = new KuroUpdateData
        {
            Version = "3.7.0",
            Config = new KuroConfig
            {
                PatchConfig =
                [
                    new KuroPatchConfig { IndexFile = "launcher/3.7.0/3.7.0/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "launcher/no-version-here/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "launcher/3.7.0/1.2.3.4.5/indexFile.json" },
                    new KuroPatchConfig { IndexFile = "" },
                    new KuroPatchConfig { IndexFile = null },
                ],
            },
        };

        Assert.Empty(GameUpdater.ExtractHistoricalVersions(update));
        Assert.Empty(GameUpdater.ExtractHistoricalVersions(null));
    }

    [Fact]
    public void ExtractHistoricalVersions_DeclaredVersionOverridesPathAndWhitespaceFallsBack()
    {
        var update = new KuroUpdateData
        {
            Version = "3.7.0",
            Config = new KuroConfig
            {
                PatchConfig =
                [
                    new KuroPatchConfig
                    {
                        IndexFile = "launcher/3.7.0/hash/1.0.0/indexFile.json",
                        Version = "3.6.5",
                    },
                    new KuroPatchConfig
                    {
                        IndexFile = "launcher/3.7.0/hash/3.7.0/2.4.0/indexFile.json",
                        Version = "   ",
                    },
                ],
            },
        };

        Assert.Equal(["3.6.5", "2.4.0"], GameUpdater.ExtractHistoricalVersions(update));
    }
}
