using McKuro.Core.Services.Game;

namespace McKuro.Tests;

/// <summary>
/// macOS 原生版（Mac App Store WutheringWaves.app）接入的纯逻辑测试：
/// Info.plist 解析、.app 定位、版本对比、App Store JSON 解析、启动参数拆分。
/// 这些逻辑与操作系统无关，Windows/Linux CI 也能跑。
/// </summary>
public sealed class MacAppStoreGameManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "McKuro-macapp-" + Guid.NewGuid().ToString("N"));

    public MacAppStoreGameManagerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* ignore */ }
    }

    private string CreateFakeBundle(string name = "WutheringWaves.app",
        string bundleId = MacAppStoreGameManager.WavesBundleIdentifier,
        string shortVersion = "4.0.0", string buildVersion = "187355607",
        string executable = "Client-Mac-Shipping", bool receipt = true, bool withExe = true)
    {
        var app = Path.Combine(_root, name);
        var contents = Path.Combine(app, "Contents");
        Directory.CreateDirectory(Path.Combine(contents, "MacOS"));
        if (receipt) Directory.CreateDirectory(Path.Combine(contents, "_MASReceipt"));
        if (withExe) File.WriteAllText(Path.Combine(contents, "MacOS", executable), "fixture");
        var plist = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n"
            + "<plist version=\"1.0\"><dict>"
            + "<key>CFBundleIdentifier</key><string>" + bundleId + "</string>"
            + "<key>CFBundleShortVersionString</key><string>" + shortVersion + "</string>"
            + "<key>CFBundleVersion</key><string>" + buildVersion + "</string>"
            + "<key>CFBundleExecutable</key><string>" + executable + "</string>"
            + "</dict></plist>";
        File.WriteAllText(Path.Combine(contents, "Info.plist"), plist);
        return app;
    }

    [Fact]
    public void ReadInstallation_ParsesInfoPlist_AndDetectsAppStoreReceipt()
    {
        var app = CreateFakeBundle();
        var info = MacAppStoreGameManager.ReadInstallation(app);
        Assert.NotNull(info);
        Assert.Equal(app, info!.AppBundlePath);
        Assert.Equal(MacAppStoreGameManager.WavesBundleIdentifier, info.BundleIdentifier);
        Assert.Equal("4.0.0", info.ShortVersion);
        Assert.Equal("187355607", info.BuildVersion);
        Assert.Equal("Client-Mac-Shipping", info.ExecutableName);
        Assert.True(info.IsAppStoreBuild);
    }

    [Fact]
    public void ReadInstallation_WithoutReceipt_IsNotAppStoreBuild()
    {
        var app = CreateFakeBundle(receipt: false);
        var info = MacAppStoreGameManager.ReadInstallation(app);
        Assert.NotNull(info);
        Assert.False(info!.IsAppStoreBuild);
    }

    [Fact]
    public void ReadInstallation_NonBundleDirectory_ReturnsNull()
    {
        var dir = Path.Combine(_root, "not-an-app");
        Directory.CreateDirectory(dir);
        Assert.Null(MacAppStoreGameManager.ReadInstallation(dir));
        Assert.Null(MacAppStoreGameManager.ReadInstallation(Path.Combine(_root, "missing.app")));
    }

    [Fact]
    public void IsExpectedBundleAt_ValidatesBundleIdAndExecutable()
    {
        var app = CreateFakeBundle();
        Assert.True(MacAppStoreGameManager.IsExpectedBundleAt(app));

        var other = CreateFakeBundle("Other.app", bundleId: "com.example.other");
        Assert.False(MacAppStoreGameManager.IsExpectedBundleAt(other));

        var noExe = CreateFakeBundle("NoExe.app", withExe: false);
        Assert.False(MacAppStoreGameManager.IsExpectedBundleAt(noExe));
        Assert.False(MacAppStoreGameManager.IsExpectedBundleAt(null));
    }

    [Fact]
    public void ResolveAppBundlePath_AcceptsBundleOrParentDirectory()
    {
        var app = CreateFakeBundle();
        Assert.Equal(app, MacAppStoreGameManager.ResolveAppBundlePath(app));
        Assert.Equal(app, MacAppStoreGameManager.ResolveAppBundlePath(_root));

        var unrelated = Path.Combine(_root, "unrelated");
        Directory.CreateDirectory(unrelated);
        Assert.Null(MacAppStoreGameManager.ResolveAppBundlePath(unrelated));
        Assert.Null(MacAppStoreGameManager.ResolveAppBundlePath(null));
    }

    [Fact]
    public void ResolveInstallation_OnlyUsesConfiguredPath_WhenSet()
    {
        var app = CreateFakeBundle();
        var unrelated = Path.Combine(_root, "unrelated");
        Directory.CreateDirectory(unrelated);

        var configured = new MacAppStoreGameManager(() => app);
        var info = configured.ResolveInstallation();
        Assert.NotNull(info);
        Assert.Equal(app, info!.AppBundlePath);

        // 配置了非鸣潮目录时不回退自动发现（避免测试夹具/Windows 路径被 /Applications 的真实安装劫持）
        var wrong = new MacAppStoreGameManager(() => unrelated);
        Assert.Null(wrong.ResolveInstallation());
    }

    [Fact]
    public void Launch_WithMissingBundle_ReturnsNotFound()
    {
        var manager = new MacAppStoreGameManager(() => Path.Combine(_root, "missing.app"));
        var result = manager.Launch();
        Assert.Equal(MacGameLaunchOutcome.NotFound, result.Outcome);
        Assert.NotNull(result.Message);
    }

    [Fact]
    public void Launch_UsesInjectedStarter_AndSplitsArguments()
    {
        var app = CreateFakeBundle();
        string? seenApp = null;
        IReadOnlyList<string>? seenArgs = null;
        var manager = new MacAppStoreGameManager(() => app,
            launchOverride: (bundle, args, _) =>
            {
                seenApp = bundle;
                seenArgs = args;
                return System.Diagnostics.Process.GetCurrentProcess();
            });
        var result = manager.Launch(MacAppStoreGameManager.SplitArguments("-dx11 -windowed \"-name=my game\""));
        Assert.Equal(MacGameLaunchOutcome.Launched, result.Outcome);
        Assert.Equal(app, seenApp);
        Assert.Equal(["-dx11", "-windowed", "-name=my game"], seenArgs);
    }

    [Fact]
    public void Launch_RejectsControlCharactersInArguments()
    {
        var app = CreateFakeBundle();
        var manager = new MacAppStoreGameManager(() => app,
            launchOverride: (_, _, _) => System.Diagnostics.Process.GetCurrentProcess());
        var result = manager.Launch(["-bad\narg"]);
        Assert.Equal(MacGameLaunchOutcome.Failed, result.Outcome);
    }

    [Theory]
    [InlineData("-dx11 -windowed", 2)]
    [InlineData("\"-a b\" c", 2)]
    [InlineData("   ", 0)]
    [InlineData("", 0)]
    public void SplitArguments_HandlesQuotesAndEmpty(string text, int count)
        => Assert.Equal(count, MacAppStoreGameManager.SplitArguments(text).Count);

    [Theory]
    [InlineData("4.0.0", "4.0.1", true)]
    [InlineData("4.0.1", "4.0.1", false)]
    [InlineData("4.0.9", "4.0.10", true)]
    [InlineData("4.0.10", "4.0.9", false)]
    [InlineData("4.1", "4.0.99", false)]
    [InlineData("v4.0.0", "4.0.1", true)]
    [InlineData("", "4.0.1", false)]
    [InlineData(null, "4.0.1", false)]
    [InlineData("4.0.0", null, false)]
    public void IsNewerVersion_ComparesNumericSegments(string? installed, string? store, bool expected)
        => Assert.Equal(expected, MacAppStoreGameManager.IsNewerVersion(installed, store));

    [Fact]
    public void ParseLookupResponse_ReadsStoreVersionAndUrl()
    {
        const string json = """
            {"resultCount":1,"results":[{"trackId":6475033368,"trackName":"Wuthering Waves","version":"4.0.1",
            "trackViewUrl":"https://apps.apple.com/us/app/wuthering-waves/id6475033368?uo=4",
            "currentVersionReleaseDate":"2026-12-23T03:18:56Z","releaseNotes":"New Content"}]}
            """;
        var release = MacAppStoreGameManager.ParseLookupResponse(json);
        Assert.NotNull(release);
        Assert.Equal("4.0.1", release!.Version);
        Assert.Equal("6475033368", release.TrackId);
        Assert.Equal("https://apps.apple.com/us/app/wuthering-waves/id6475033368?uo=4", release.TrackViewUrl);
    }

    [Theory]
    [InlineData("{\"resultCount\":0,\"results\":[]}")]
    [InlineData("{\"resultCount\":1,\"results\":[]}")]
    [InlineData("{\"resultCount\":1,\"results\":[{\"trackId\":1}]}")]
    [InlineData("not json")]
    [InlineData("")]
    public void ParseLookupResponse_InvalidOrEmpty_ReturnsNull(string json)
        => Assert.Null(MacAppStoreGameManager.ParseLookupResponse(json));

    [Fact]
    public async Task CheckForUpdateAsync_NoInstallation_Fails()
    {
        var manager = new MacAppStoreGameManager(() => Path.Combine(_root, "missing.app"), new HttpClient());
        var result = await manager.CheckForUpdateAsync();
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Message);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WithBundleAndStubHttp_DetectsNewerStoreVersion()
    {
        var app = CreateFakeBundle(shortVersion: "4.0.0");
        using var http = new HttpClient(new StubHandler("""
            {"resultCount":1,"results":[{"trackId":6475033368,"trackName":"Wuthering Waves","version":"4.0.1",
            "trackViewUrl":"https://apps.apple.com/us/app/wuthering-waves/id6475033368?uo=4"}]}
            """));
        var manager = new MacAppStoreGameManager(() => app, http);
        var result = await manager.CheckForUpdateAsync();
        Assert.True(result.Succeeded, result.Message);
        Assert.True(result.HasUpdate);
        Assert.Equal("4.0.0", result.Installation!.ShortVersion);
        Assert.Equal("4.0.1", result.StoreRelease!.Version);

        using var sameHttp = new HttpClient(new StubHandler("""
            {"resultCount":1,"results":[{"trackId":6475033368,"trackName":"Wuthering Waves","version":"4.0.0"}]}
            """));
        var same = await new MacAppStoreGameManager(() => app, sameHttp).CheckForUpdateAsync();
        Assert.True(same.Succeeded);
        Assert.False(same.HasUpdate);
    }

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            });
    }
}
