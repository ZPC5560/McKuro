using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class OfficialLauncherConfigReaderTests
{
    private const string OfficialAppKey = "oLNgHF1CESo51DGHN2odtp40e3oI1HfZ";
    private const string CnHost = "https://prod-cn-alicdn-gamestarter.kurogame.com";
    private const string CnBackupHost = "https://prod-volcdn-gamestarter.kurogame.xyz";

    private static readonly GameCatalog Catalog = GameCatalog.Default;

    [Fact]
    public void ConfigRelativePath_PointsToAssetsKrAppConf()
    {
        Assert.Equal(Path.Combine("Assets", "KRApp.conf"), OfficialLauncherConfigReader.ConfigRelativePath);
    }

    // ---------------- 解码与结构 ----------------

    [Fact]
    public void Decode_RealStructureXoredBase64_ParsesWavesAndPunishEntries()
    {
        var reader = new OfficialLauncherConfigReader();
        byte[] raw = EncodeToFileBytes(RealisticJson());

        OfficialLauncherBootstrap? bootstrap = reader.Decode(raw);
        Assert.NotNull(bootstrap);
        Assert.Equal("10003", bootstrap.AppId);
        Assert.Equal(OfficialAppKey, bootstrap.AppKey);
        Assert.Equal("KR", bootstrap.LauncherIdentity);
        Assert.Equal("G152", bootstrap.DefaultActiveGameId);
        Assert.Equal(2, bootstrap.Games.Count);
        Assert.Equal("", bootstrap.SourceDirectory);
        Assert.Equal("", bootstrap.ConfigFilePath);

        var waves = bootstrap.Games.Single(g => g.GameId == "G152");
        Assert.Equal("10003", waves.ResId);
        Assert.Equal("Aki", waves.GameIdentity);
        Assert.Equal("Wuthering Waves Game", waves.GameDirName);
        Assert.Equal("Wuthering Waves.exe", waves.GameExeName);
        Assert.Equal("UHD", waves.DefaultBundleName);
        Assert.Equal(3, waves.Bundles.Count);
        Assert.Equal(["-krqlv=uhd"], waves.Bundles.Single(b => b.Name == "UHD").LaunchArguments);
        Assert.Equal("极致", waves.Bundles.Single(b => b.Name == "UHD").DisplayNames["zh-Hans"]);
        Assert.Contains("Wuthering Waves.exe", waves.KeyFileCheckList);

        var pgr = bootstrap.Games.Single(g => g.GameId == "G148");
        Assert.Equal("10012", pgr.ResId);
        Assert.Equal("Haru", pgr.GameIdentity);
        Assert.Equal("PGR.exe", pgr.GameExeName);
        Assert.Equal("Punishing Gray Raven Game", pgr.GameDirName);
        Assert.Empty(pgr.Bundles);
        Assert.Equal("PGR.exe", Assert.Single(pgr.KeyFileCheckList));
    }

    [Fact]
    public void Decode_TextOverloadWithSurroundingWhitespace_DecodesIdentically()
    {
        var reader = new OfficialLauncherConfigReader();
        string base64 = Convert.ToBase64String(Xor(Encoding.UTF8.GetBytes(RealisticJson())));
        string wrapped = "\r\n  " + string.Join("\n", Chunk(base64, 76)) + "\t ";

        var bootstrap = reader.Decode(wrapped);
        Assert.NotNull(bootstrap);
        Assert.Equal(2, bootstrap.Games.Count);
    }

    [Fact]
    public void Decode_TruncatedOrCorruptedBase64_ReturnsNull()
    {
        var reader = new OfficialLauncherConfigReader();
        string valid = Convert.ToBase64String(Xor(Encoding.UTF8.GetBytes(RealisticJson())));

        Assert.Null(reader.Decode(valid[..^5]));
        Assert.Null(reader.Decode(valid[..^2] + "!!"));
        Assert.Null(reader.Decode("not base64 at all"));
        Assert.Null(reader.Decode(ReadOnlySpan<byte>.Empty));
        Assert.Null(reader.Decode(""));
    }

    [Fact]
    public void Decode_InvalidUtf8OuterOrInner_ReturnsNull()
    {
        var reader = new OfficialLauncherConfigReader();

        // 外层文件字节本身不是合法 UTF-8
        byte[] badOuter = [0xFF, 0xFE, 0x80, 0x81];
        Assert.Null(reader.Decode(badOuter));

        // 外层是合法 Base64，但 XOR 99 解出来的 JSON 字符串内含非法 UTF-8 字节
        byte[] badPlainJson = [0x7B, 0x22, 0xFF, 0xFE, 0x22, 0x7D];
        byte[] badInnerFile = Encoding.ASCII.GetBytes(Convert.ToBase64String(Xor(badPlainJson)));
        Assert.Null(reader.Decode(badInnerFile));
    }

    [Fact]
    public void Decode_Over8MiB_ReturnsNull()
    {
        var reader = new OfficialLauncherConfigReader();
        byte[] oversized = new byte[OfficialLauncherConfigReader.MaxRawBytes + 1];
        Array.Fill(oversized, (byte)'A');

        Assert.Null(reader.Decode(oversized));
    }

    [Theory]
    [InlineData("{\"appId\":\"10003\",\"appId\":\"10004\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":[]}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":[{\"gameId\":\"G152\",\"gameId\":\"G153\",\"resId\":\"10003\"}]}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\"}", false)]
    [InlineData("{\"appId\":\"\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":[]}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\" \",\"launcherIdentity\":\"KR\",\"games\":[]}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"\",\"games\":[]}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":null}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":{}}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":\"bad\"}", false)]
    [InlineData("{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":[]}", true)]
    public void Decode_RootValidationAndDuplicateProperties_Enforced(string json, bool expectedValid)
    {
        var reader = new OfficialLauncherConfigReader();
        var bootstrap = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(json)));

        Assert.Equal(expectedValid, bootstrap is not null);
        if (expectedValid)
        {
            Assert.Empty(bootstrap!.Games);
        }
    }

    [Fact]
    public void Decode_DuplicateKeyInBundleDisplayName_IsRejected()
    {
        var reader = new OfficialLauncherConfigReader();
        string json = "{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":[{" +
                      "\"gameId\":\"G152\",\"resId\":\"10003\",\"bundles\":[{\"name\":\"HD\",\"displayName\":{\"zh-Hans\":\"a\",\"zh-Hans\":\"b\"}}]}]}";
        Assert.Null(reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(json))));
    }

    [Fact]
    public void Decode_EmptyGamesArray_ParsesButResolvesNothing()
    {
        var reader = new OfficialLauncherConfigReader();
        const string json = "{\"appId\":\"10003\",\"appKey\":\"k\",\"launcherIdentity\":\"KR\",\"games\":[]}";
        var bootstrap = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(json)));

        Assert.NotNull(bootstrap);
        Assert.Empty(bootstrap.Games);
        Assert.Null(OfficialLauncherConfigReader.ResolveChannel(
            bootstrap, Catalog.Get(KuroGame.Waves), GameServerType.Official));
    }

    [Fact]
    public void Decode_UnrelatedReservationGameWithOddFields_DoesNotBreakTargetResolution()
    {
        var reader = new OfficialLauncherConfigReader();
        string json = """
            {
              "appId": "10003",
              "appKey": "oLNgHF1CESo51DGHN2odtp40e3oI1HfZ",
              "launcherIdentity": "KR",
              "games": [
                { "gameId": "G999", "resId": "19999", "serverCode": "BAD CODE!!", "configUrl": "http://evil.invalid/x", "bundles": null },
                {
                  "gameId": "G152", "resId": "10003", "serverCode": "official",
                  "configUrl": "https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/x/G152/official/index.json",
                  "backUpConfigUrl": "https://prod-volcdn-gamestarter.kurogame.xyz/launcher/game/x/G152/official/index.json",
                  "gameExeName": "Wuthering Waves.exe", "defaultBundleName": "UHD"
                }
              ]
            }
            """;
        var bootstrap = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(json)));
        Assert.NotNull(bootstrap);

        var resolved = OfficialLauncherConfigReader.ResolveChannel(
            bootstrap, Catalog.Get(KuroGame.Waves), GameServerType.Official);
        Assert.NotNull(resolved);
        Assert.Equal("G152", resolved.GameId);
        Assert.Equal("UHD", resolved.DefaultBundleName);
    }

    // ---------------- 渠道匹配与覆盖 ----------------

    [Fact]
    public void ResolveChannel_WavesOfficialAndPunishOfficial_UniqueMatchesApplyOverrides()
    {
        var reader = new OfficialLauncherConfigReader();
        var bootstrap = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(RealisticJson())));
        Assert.NotNull(bootstrap);

        var wavesPreset = Catalog.Get(KuroGame.Waves);
        var waves = OfficialLauncherConfigReader.ResolveChannel(bootstrap, wavesPreset, GameServerType.Official);
        Assert.NotNull(waves);
        Assert.Equal("G152", waves.GameId);
        Assert.Equal("10003", waves.ResId);
        Assert.Equal("10003", waves.LauncherAppId);
        Assert.Equal(OfficialAppKey, waves.LauncherAppKey);
        Assert.Equal("official", waves.ServerCode);
        Assert.Equal(CnHost + "/launcher/game/10003_custom/official-new/index.json", waves.IndexUrl);
        Assert.Equal(CnBackupHost + "/launcher/game/10003_custom/official-new/index.json", waves.BackupIndexUrl);
        Assert.Equal("zh-Hans", waves.Language);
        Assert.Equal("Wuthering Waves.exe", waves.ExeName);
        Assert.Equal("UHD", waves.DefaultBundleName); // 官方非空 defaultBundleName="UHD" 覆盖预设 "HD"
        Assert.Equal("Client/Saved/LauncherBridge/PackageState.json", waves.PackageStatePath);
        Assert.Equal(3, waves.Bundles.Count);
        Assert.Equal(["-krqlv=sd"], waves.Bundles.Single(b => b.Name == "SD").LaunchArguments);

        var pgrPreset = Catalog.Get(KuroGame.Punish);
        var pgr = OfficialLauncherConfigReader.ResolveChannel(bootstrap, pgrPreset, GameServerType.Official);
        Assert.NotNull(pgr);
        Assert.Equal("G148", pgr.GameId);
        Assert.Equal("10012", pgr.ResId);
        Assert.Equal("10003", pgr.LauncherAppId);
        Assert.Equal("PGR.exe", pgr.ExeName);
        // 官方战双 defaultBundleName 是空串 ""，必须回退预设 "default" 且绝不置空
        Assert.Equal("default", pgr.DefaultBundleName);
        Assert.Null(pgr.PackageStatePath); // 官方战双 packageStatePath 为空串 -> null
        Assert.Empty(pgr.Bundles);
        Assert.Equal("PGR.exe", Assert.Single(pgr.KeyFileCheckList));
        Assert.Equal(pgrPreset.FindChannel(GameServerType.Official)!.IndexUrl, pgr.IndexUrl); // 合成 PGR configUrl 若为非白名单则回退
    }

    [Fact]
    public void ResolveChannel_PunishEmptyConfigUrl_FallsBackToPresetAndDefaultBundleNeverEmpty()
    {
        var pgrPreset = Catalog.Get(KuroGame.Punish).FindChannel(GameServerType.Official)!;
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G148", resId: "10012", serverCode: "official",
                configUrl: "", backUpConfigUrl: "", defaultBundleName: "", exeName: "PGR.exe"));

        var resolved = OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, pgrPreset);
        Assert.NotNull(resolved);
        Assert.Equal(pgrPreset.IndexUrl, resolved.IndexUrl);
        Assert.Equal(pgrPreset.BackupIndexUrl, resolved.BackupIndexUrl);
        Assert.Equal("default", resolved.DefaultBundleName);
        Assert.False(string.IsNullOrEmpty(resolved.DefaultBundleName));
    }

    [Fact]
    public void ResolveChannel_ZeroMatchOrMismatchedResId_ReturnsNull()
    {
        var wavesPreset = Catalog.Get(KuroGame.Waves).FindChannel(GameServerType.Official)!;
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G148", resId: "10012", serverCode: "official"));

        Assert.Null(OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, wavesPreset));

        // 证明双键是 gameId+resId：G148 只改 gameId 匹配但用 LauncherAppId("10003") 当 resId，不能命中战双 10012。
        var wrongKey = wavesPreset with { GameId = "G148", ResId = "10003" };
        Assert.Null(OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, wrongKey));
        Assert.Equal("10012", Assert.Single(bootstrap.Games).ResId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveChannel_DuplicateGameIdAndResId_ReturnsNull(bool differentServerCode)
    {
        var preset = Catalog.Get(KuroGame.Waves).FindChannel(GameServerType.Official)!;
        string secondServer = differentServerCode ? "bilibili" : "official";
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G152", resId: "10003", serverCode: "official"),
            Entry(gameId: "G152", resId: "10003", serverCode: secondServer));

        // 即使第二条 serverCode 不同，也要先按 gameId+resId 过滤后判 Count != 1，绝不取第一条。
        Assert.Null(OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, preset));
    }

    [Theory]
    [InlineData("bilibili")]
    [InlineData("Official")]
    [InlineData("official ")]
    [InlineData("off_icial")]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ResolveChannel_ServerCodeMismatchOrInvalidFormat_ReturnsNull(string serverCode)
    {
        var preset = Catalog.Get(KuroGame.Waves).FindChannel(GameServerType.Official)!;
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G152", resId: "10003", serverCode: serverCode));

        Assert.Null(OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, preset));
    }

    [Theory]
    [InlineData("http://prod-cn-alicdn-gamestarter.kurogame.com/launcher/a.json", true)]
    [InlineData("https://evil.com/launcher/a.json", true)]
    [InlineData("https://prod-cn-alicdn-gamestarter.kurogame.com.evil.com/a.json", true)]
    [InlineData("https://sub.prod-cn-alicdn-gamestarter.kurogame.com/a.json", true)]
    [InlineData("https://user:pass@prod-cn-alicdn-gamestarter.kurogame.com/a.json", true)]
    [InlineData("https://prod-cn-alicdn-gamestarter.kurogame.com:8443/a.json", true)]
    [InlineData("https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/../evil.json", true)]
    [InlineData("https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/%2e%2e/evil.json", true)]
    [InlineData("https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/a%2fb.json", true)]
    [InlineData("not-a-uri", true)]
    public void ResolveChannel_MaliciousUrls_FallBackToPreset(string badUrl, bool alsoTestBackup)
    {
        var preset = Catalog.Get(KuroGame.Waves).FindChannel(GameServerType.Official)!;
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G152", resId: "10003", serverCode: "official", configUrl: badUrl, backUpConfigUrl: badUrl));

        var resolved = OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, preset);
        Assert.NotNull(resolved);
        Assert.Equal(preset.IndexUrl, resolved.IndexUrl);
        if (alsoTestBackup)
        {
            Assert.Equal(preset.BackupIndexUrl, resolved.BackupIndexUrl);
        }
    }

    [Fact]
    public void ResolveChannel_ValidAlternateOfficialHostUrl_OverridesOnlyUrl()
    {
        var preset = Catalog.Get(KuroGame.Waves).FindChannel(GameServerType.Official)!;
        const string newUrl = "https://PROD-VOLCDN-GAMESTARTER.KUROGAME.XYZ/custom/path/index.json";
        const string newBackup = "https://prod-alicdn-gamestarter.kurogame.com/other/path/index.json";
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G152", resId: "10003", serverCode: "official", configUrl: newUrl, backUpConfigUrl: newBackup));

        var resolved = OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, preset);
        Assert.NotNull(resolved);
        Assert.Equal(newUrl, resolved.IndexUrl);
        Assert.Equal(newBackup, resolved.BackupIndexUrl);
    }

    [Fact]
    public void ResolveChannel_LauncherAppIdAndAppKeyAndExeNameSafetyRules()
    {
        var preset = Catalog.Get(KuroGame.Punish).FindChannel(GameServerType.Official)!;
        var pgrProfile = Catalog.Get(KuroGame.Punish);
        const string validKey = "AbCdEf123456_-XYZ7890";

        // 合法覆盖：appId 数字、game.appKey 合法、exeName 纯文件名
        var validBootstrap = BootstrapWithRootAppId(
            "50004",
            Entry(gameId: "G148", resId: "10012", serverCode: "official", appKey: validKey, exeName: "CustomPGR.exe"));
        var valid = OfficialLauncherConfigReader.ResolveChannel(validBootstrap, pgrProfile, preset);
        Assert.NotNull(valid);
        Assert.Equal("50004", valid.LauncherAppId);
        Assert.Equal(validKey, valid.LauncherAppKey);
        Assert.Equal("CustomPGR.exe", valid.ExeName);

        // 非法 game.appKey 回退预设 LauncherAppKey；root appId 非纯数字（但非空故解析成功）回退预设 LauncherAppId
        var invalidApp = BootstrapWithRootAppId(
            "10003A",
            Entry(gameId: "G148", resId: "10012", serverCode: "official", appKey: "short", exeName: "..\\evil.exe"));
        var fallback = OfficialLauncherConfigReader.ResolveChannel(invalidApp, pgrProfile, preset);
        Assert.NotNull(fallback);
        Assert.Equal(preset.LauncherAppId, fallback.LauncherAppId);
        Assert.Equal(preset.LauncherAppKey, fallback.LauncherAppKey);
        Assert.Equal("PGR.exe", fallback.ExeName);
    }

    [Theory]
    [InlineData("sub/dir/PGR.exe")]
    [InlineData("sub\\PGR.exe")]
    [InlineData("C:PGR.exe")]
    [InlineData("foo..bar.exe")]
    public void ResolveChannel_UnsafeExeName_FallsBackToProfileExeName(string exeName)
    {
        var profile = Catalog.Get(KuroGame.Punish);
        var preset = profile.FindChannel(GameServerType.Official)!;
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G148", resId: "10012", serverCode: "official", exeName: exeName));

        var resolved = OfficialLauncherConfigReader.ResolveChannel(bootstrap, profile, preset);
        Assert.NotNull(resolved);
        Assert.Equal("PGR.exe", resolved.ExeName);
        Assert.Equal(preset.Language, resolved.Language);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("../state.json", null)]
    [InlineData("a/../b.json", null)]
    [InlineData("/abs/state.json", null)]
    [InlineData("C:/abs/state.json", null)]
    [InlineData("Client/Saved/State.json", "Client/Saved/State.json")]
    public void ResolveChannel_PackageStatePath_SafetyRules(string path, string? expected)
    {
        var preset = Catalog.Get(KuroGame.Waves).FindChannel(GameServerType.Official)!;
        var bootstrap = BootstrapWithGames(
            Entry(gameId: "G152", resId: "10003", serverCode: "official", packageStatePath: path));

        var resolved = OfficialLauncherConfigReader.ResolveChannel(bootstrap, null, preset);
        Assert.NotNull(resolved);
        Assert.Equal(expected, resolved.PackageStatePath);
    }

    [Fact]
    public void ResolveChannel_KeyFileCheckList_AcceptsStringArrayAndString()
    {
        var reader = new OfficialLauncherConfigReader();
        string JsonFor(string keyListJson) => $$"""
            {"appId":"10003","appKey":"{{OfficialAppKey}}","launcherIdentity":"KR","games":[
              {"gameId":"G148","resId":"10012","serverCode":"official","keyFileCheckList":{{keyListJson}}}
            ]}
            """;

        var fromArray = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(JsonFor("[\"PGR.exe\",\"a.dll\"]"))));
        Assert.NotNull(fromArray);
        var arrayResolved = OfficialLauncherConfigReader.ResolveChannel(
            fromArray, Catalog.Get(KuroGame.Punish), GameServerType.Official);
        Assert.NotNull(arrayResolved);
        Assert.Equal(["PGR.exe", "a.dll"], arrayResolved.KeyFileCheckList);

        var fromString = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(JsonFor("\"PGR.exe\""))));
        Assert.NotNull(fromString);
        var strResolved = OfficialLauncherConfigReader.ResolveChannel(
            fromString, Catalog.Get(KuroGame.Punish), GameServerType.Official);
        Assert.NotNull(strResolved);
        Assert.Equal(["PGR.exe"], strResolved.KeyFileCheckList);
    }

    [Fact]
    public void ResolveChannel_BundlesNullIsLegal_AndInvalidLaunchArgsBundlesAreFiltered()
    {
        var reader = new OfficialLauncherConfigReader();
        string longArg = new('x', 256); // 长度 == 256 必须被拒（要求 < 256）
        string manyArgs = string.Join(",", Enumerable.Range(0, 33).Select(i => $"\"-p{i}\""));
        string json = $$"""
            {"appId":"10003","appKey":"{{OfficialAppKey}}","launcherIdentity":"KR","games":[
              {"gameId":"G152","resId":"10003","serverCode":"official","defaultBundleName":"HD","bundles":[
                {"name":"Good","displayName":{"zh-Hans":"好"},"bundleDirName":"Wuthering Waves Game","launchArgs":["-krqlv=hd","-a=b"]},
                {"name":"","launchArgs":["-x"]},
                {"name":"NonStringArg","launchArgs":["-ok",123]},
                {"name":"EmptyArg","launchArgs":["-ok",""]},
                {"name":"TooLongArg","launchArgs":["{{longArg}}"]},
                {"name":"TooManyArgs","launchArgs":[{{manyArgs}}]},
                {"name":"NotArrayArgs","launchArgs":"-krqlv=hd"}
              ]}
            ]}
            """;

        var bootstrap = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(json)));
        Assert.NotNull(bootstrap);
        var resolved = OfficialLauncherConfigReader.ResolveChannel(
            bootstrap, Catalog.Get(KuroGame.Waves), GameServerType.Official);
        Assert.NotNull(resolved);
        Assert.Equal("HD", resolved.DefaultBundleName);
        var kept = Assert.Single(resolved.Bundles);
        Assert.Equal("Good", kept.Name);
        Assert.Equal("好", kept.DisplayNames["zh-Hans"]);
        Assert.Equal("Wuthering Waves Game", kept.BundleDirName);
        Assert.Equal(["-krqlv=hd", "-a=b"], kept.LaunchArguments);

        // bundles: null 与缺省 bundles 都合法且产出空列表
        string nullBundles = $$"""
            {"appId":"10003","appKey":"{{OfficialAppKey}}","launcherIdentity":"KR","games":[
              {"gameId":"G152","resId":"10003","serverCode":"official","bundles":null}
            ]}
            """;
        var nullBundleBootstrap = reader.Decode(Encoding.UTF8.GetBytes(ToFileBase64(nullBundles)));
        Assert.NotNull(nullBundleBootstrap);
        Assert.Empty(Assert.Single(nullBundleBootstrap.Games).Bundles);
    }

    // ---------------- 文件入口 ReadAsync ----------------

    [Fact]
    public async Task ReadAsync_SupportsVersionDirAssetsDirConfFileAndContainer()
    {
        using var temp = new TempDir();
        string container = temp.Path;
        string versionDir = Path.Combine(container, "3.2.0.2");
        string assetsDir = Path.Combine(versionDir, "Assets");
        Directory.CreateDirectory(assetsDir);
        string confPath = Path.Combine(assetsDir, "KRApp.conf");
        await File.WriteAllBytesAsync(confPath, EncodeToFileBytes(RealisticJson()));

        var reader = new OfficialLauncherConfigReader();
        foreach (string input in new[] { versionDir, assetsDir, confPath })
        {
            var result = await reader.ReadAsync(input);
            Assert.NotNull(result);
            Assert.Equal(Path.GetFullPath(versionDir), result.SourceDirectory);
            Assert.Equal(Path.GetFullPath(confPath), result.ConfigFilePath);
            Assert.Equal(2, result.Games.Count);
        }

        // 容器目录下存在 launcher.exe，配置在直属一级版本子目录里
        await File.WriteAllBytesAsync(Path.Combine(container, "launcher.exe"), [0x4D, 0x5A]);
        var fromContainer = await reader.ReadAsync(container);
        Assert.NotNull(fromContainer);
        Assert.Equal(Path.GetFullPath(versionDir), fromContainer.SourceDirectory);
    }

    [Fact]
    public async Task ReadAsync_ContainerPicksNewestValidVersionAndSkipsBrokenOrDeepOnlyOnes()
    {
        using var temp = new TempDir();
        string oldDir = Path.Combine(temp.Path, "3.1.0.0", "Assets");
        string newDir = Path.Combine(temp.Path, "3.2.0.2", "Assets");
        string deepOnlyDir = Path.Combine(temp.Path, "nested", "3.9.9.9", "Assets");
        Directory.CreateDirectory(oldDir);
        Directory.CreateDirectory(newDir);
        Directory.CreateDirectory(deepOnlyDir);

        await File.WriteAllBytesAsync(Path.Combine(oldDir, "KRApp.conf"), EncodeToFileBytes(RealisticJson()));
        // 3.2.0.2 放损坏内容 -> 跳过它选有效的 3.1.0.0
        await File.WriteAllBytesAsync(Path.Combine(newDir, "KRApp.conf"), Encoding.ASCII.GetBytes("!!!bad base64!!!"));
        // 深度 2 的目录里放有效配置，绝不可被深度 1 枚举发现
        await File.WriteAllBytesAsync(Path.Combine(deepOnlyDir, "KRApp.conf"), EncodeToFileBytes(RealisticJson()));

        var reader = new OfficialLauncherConfigReader();
        var fromContainer = await reader.ReadAsync(temp.Path);
        Assert.NotNull(fromContainer);
        Assert.Equal(Path.GetFullPath(Path.Combine(temp.Path, "3.1.0.0")), fromContainer.SourceDirectory);

        // 修好 3.2.0.2 后，最新有效版本优先
        await File.WriteAllBytesAsync(Path.Combine(newDir, "KRApp.conf"), EncodeToFileBytes(RealisticJson()));
        var afterFix = await reader.ReadAsync(temp.Path);
        Assert.NotNull(afterFix);
        Assert.Equal(Path.GetFullPath(Path.Combine(temp.Path, "3.2.0.2")), afterFix.SourceDirectory);
    }

    [Fact]
    public async Task ReadAsync_MissingFileAndOversizedFile_ReturnNull()
    {
        using var temp = new TempDir();
        var reader = new OfficialLauncherConfigReader();

        Assert.Null(await reader.ReadAsync(temp.Path));
        Assert.Null(await reader.ReadAsync(Path.Combine(temp.Path, "nonexistent")));

        string versionDir = Path.Combine(temp.Path, "3.2.0.2");
        string assets = Path.Combine(versionDir, "Assets");
        Directory.CreateDirectory(assets);
        string confPath = Path.Combine(assets, "KRApp.conf");
        var big = new byte[OfficialLauncherConfigReader.MaxRawBytes + 4096];
        Array.Fill(big, (byte)'A');
        await File.WriteAllBytesAsync(confPath, big);

        Assert.Null(await reader.ReadAsync(versionDir));
    }

    [Fact]
    public async Task ReadAsync_ReparsePointFileOrDirectory_ReturnsNull()
    {
        using var temp = new TempDir();
        string realVersion = Path.Combine(temp.Path, "real-version");
        string realAssets = Path.Combine(realVersion, "Assets");
        Directory.CreateDirectory(realAssets);
        string realConf = Path.Combine(realAssets, "KRApp.conf");
        await File.WriteAllBytesAsync(realConf, EncodeToFileBytes(RealisticJson()));

        string linkVersion = Path.Combine(temp.Path, "link-version");
        string linkConf = Path.Combine(realVersion, "link.conf");
        try
        {
            File.CreateSymbolicLink(linkConf, realConf);
            Directory.CreateSymbolicLink(linkVersion, realVersion);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            // 运行环境禁止创建符号链接时无法构造重解析点样本
            return;
        }

        var reader = new OfficialLauncherConfigReader();

        // 直接指向符号链接文件拒绝
        Assert.Null(await reader.ReadAsync(linkConf));

        // 通过符号链接目录定位的 KRApp.conf 也拒绝
        Assert.Null(await reader.ReadAsync(linkVersion));

        // 容器目录下存在符号链接子目录时不跟随它（容器下只有链接子目录 -> null）
        string containerWithLinkOnly = Path.Combine(temp.Path, "container-link-only");
        Directory.CreateDirectory(containerWithLinkOnly);
        string linkedChild = Path.Combine(containerWithLinkOnly, "3.2.0.2");
        Directory.CreateSymbolicLink(linkedChild, realVersion);
        Assert.Null(await reader.ReadAsync(containerWithLinkOnly));
    }

    [Fact]
    public async Task ReadAsync_CancellationToken_ThrowsOperationCanceledException()
    {
        using var temp = new TempDir();
        var reader = new OfficialLauncherConfigReader();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => reader.ReadAsync(temp.Path, cts.Token));
    }

    // ---------------- 合成数据与辅助方法 ----------------

    private static string RealisticJson() => $$"""
        {
          "appId": "10003",
          "appKey": "{{OfficialAppKey}}",
          "launcherConfigUrl": "https://launcher.kurogame.com/config",
          "launcherBackUpConfigUrl": "https://backup.kurogame.com/config",
          "launcherIdentity": "KR",
          "defaultActiveGameId": "G152",
          "games": [
            {
              "gameId": "G152",
              "resId": "10003",
              "pkgId": "pkg-aki",
              "gameIdentity": "Aki",
              "appKey": "{{OfficialAppKey}}",
              "serverCode": "official",
              "gameExeName": "Wuthering Waves.exe",
              "gameDirName": "Wuthering Waves Game",
              "gameName": "鸣潮",
              "gameStatus": "online",
              "configUrl": "{{CnHost}}/launcher/game/10003_custom/official-new/index.json",
              "backUpConfigUrl": "{{CnBackupHost}}/launcher/game/10003_custom/official-new/index.json",
              "defaultBundleName": "UHD",
              "packageStatePath": "Client/Saved/LauncherBridge/PackageState.json",
              "keyFileCheckList": ["Wuthering Waves.exe", "Client.dll"],
              "bundles": [
                {"name":"UHD","displayName":{"zh-Hans":"极致"},"bundleDirName":"Wuthering Waves Game","launchArgs":["-krqlv=uhd"]},
                {"name":"HD","displayName":{"zh-Hans":"高清"},"bundleDirName":"Wuthering Waves Game","launchArgs":["-krqlv=hd"]},
                {"name":"SD","displayName":{"zh-Hans":"流畅"},"bundleDirName":"Wuthering Waves Game","launchArgs":["-krqlv=sd"]}
              ]
            },
            {
              "gameId": "G148",
              "resId": "10012",
              "pkgId": "pkg-haru",
              "gameIdentity": "Haru",
              "appKey": "{{OfficialAppKey}}",
              "serverCode": "official",
              "gameExeName": "PGR.exe",
              "gameDirName": "Punishing Gray Raven Game",
              "gameName": "战双帕弥什",
              "gameStatus": "online",
              "configUrl": "https://evil.example.com/should-fallback",
              "backUpConfigUrl": "",
              "defaultBundleName": "",
              "packageStatePath": "",
              "keyFileCheckList": "PGR.exe",
              "bundles": null
            }
          ]
        }
        """;

    private static OfficialGameEntry Entry(
        string gameId,
        string resId,
        string serverCode,
        string? configUrl = null,
        string? backUpConfigUrl = null,
        string? defaultBundleName = null,
        string? packageStatePath = null,
        string? appKey = null,
        string? exeName = null) =>
        new(gameId, resId, null, null, appKey, serverCode, exeName, null, null, null,
            configUrl, backUpConfigUrl, defaultBundleName, packageStatePath, [], []);

    private static OfficialLauncherBootstrap BootstrapWithGames(
        params OfficialGameEntry[] games) =>
        BootstrapWithRootAppId("10003", games);

    private static OfficialLauncherBootstrap BootstrapWithRootAppId(
        string rootAppId, params OfficialGameEntry[] games) =>
        new(rootAppId, OfficialAppKey, null, null, "KR", null, games);

    private static byte[] Xor(ReadOnlySpan<byte> bytes)
    {
        byte[] result = new byte[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            result[i] = (byte)(bytes[i] ^ 0x63);
        }
        return result;
    }

    private static string ToFileBase64(string json) =>
        Convert.ToBase64String(Xor(Encoding.UTF8.GetBytes(json)));

    private static byte[] EncodeToFileBytes(string json) =>
        Encoding.UTF8.GetBytes(ToFileBase64(json));

    private static IEnumerable<string> Chunk(string s, int size)
    {
        for (int i = 0; i < s.Length; i += size)
        {
            yield return s.Substring(i, Math.Min(size, s.Length - i));
        }
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "mckuro-krapp-tests-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    // 不递归跟随重解析点删除外部目标：先删顶层符号链接目录本身
                    foreach (string dir in Directory.EnumerateDirectories(Path, "*", SearchOption.TopDirectoryOnly))
                    {
                        if ((new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            Directory.Delete(dir);
                        }
                    }
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
                // 测试结束清理尽力而为
            }
            catch (UnauthorizedAccessException)
            {
                // 测试结束清理尽力而为
            }
        }
    }
}
