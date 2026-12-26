using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

/// <summary>临时旧源和合成 HTTP；不依赖已安装的游戏，不启动外部合成器。</summary>
public sealed partial class PunishUpdatePreviewTests : IDisposable
{
    private const string Cdn = "https://zspms-alicdn-gamestarter.kurogame.com/";
    private const string Base = "launcher/game/G148/10003/7.0.0/id/default/";
    private const string Old = Base + "4.9.0/";
    private const string Record = "launcherDownloadConfig.json";
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("McKuro-pgr-preview-");
    private readonly HttpClient _http;
    private readonly Server _handler = new();
    private readonly PunishVersionProbe _probe;
    private readonly string _root;

    private static string Md5(string text) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
    private static string Row(string path, string text) =>
        $$"""{"dest":"{{path}}","md5":"{{Md5(text)}}","size":{{text.Length}}}""";
    private static string Package(int i) => $"4.9.0_7.0.0_group_{i}_1796899899563.krpdiff";
    private static string Group(int i, string src, string dst) =>
        $$"""{"dest":"{{Package(i)}}","srcFiles":[{{src}}],"dstFiles":[{{dst}}]}""";

    // src 同名新旧、空源、坏一项整组退回、已完成，以及组外损坏共用一次预检。
    private static readonly string[] Targets =
    [
        Row("PGR.exe", "NEW"), Row("Data/add", "added"), Row("Data/game", "next"),
        Row("Data/ready", "ok"), Row("Data/done", "done"), Row("repair", "fixed"), Row("keep", "keep"),
    ];
    private static readonly string Full = "{\"resource\":[" + string.Join(',', Targets) + "]}";
    private static readonly string Patch = $$"""
        {"applyTypes":["group"],"deleteFiles":["obsolete"],
         "resource":[{{Row(Package(1),"pp")}},{{Row(Package(0),"p")}},{{Row(Package(2),"ppp")}},{{Row(Package(3),"pppp")}}],
         "groupInfos":[{{Group(0,Row("PGR.exe","old"),Targets[0])}},{{Group(1,"",Targets[1])}},
          {{Group(2,Row("Data/game","base"),Targets[2]+","+Targets[3])}},{{Group(3,Row("Data/done","prev"),Targets[4])}}]}
        """;

    private static JsonNode Index() => JsonNode.Parse($$$"""
        {"cdnList":[{"url":"{{{Cdn}}}","P":1}],"config":{"keyFileCheckList":["PGR.exe"]},
         "bundles":{"default":{"resourcePacks":["default"]}},
         "resourcePacks":{"default":{"version":"7.0.0","size":27,"unCompressSize":27,
          "indexFile":"{{{Base}}}indexFile.json","baseUrl":"launcher/game/G148/10003/7.0.0/other/zip/",
          "indexFileMd5":"{{{Md5(Full)}}}","patchType":"patch","patchConfig":[
            {"version":"4.9.0","size":10,"unCompressSize":18,"indexFile":"{{{Old}}}indexFile.json",
             "indexFileMd5":"{{{Md5(Patch)}}}","baseUrl":"{{{Old}}}resources","ext":{"requiredDiskSpace":99999}},
            {"version":"4.8.0","indexFile":"not-used.json"}]}},
         "predownload":{"resourcePacks":{"default":{"version":"9.0.0"}}
         }}
        """)!;

    private sealed class Server : HttpMessageHandler
    {
        internal readonly JsonNode Release = Index();
        internal string PatchBody = Patch;
        internal JsonNode Pack => Release["resourcePacks"]!["default"]!;
        internal JsonNode Source => Pack["patchConfig"]![0]!;
        internal List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Urls.Add(url);
            Assert.Equal(HttpMethod.Get, request.Method);
            var text = url switch
            {
                Cdn + Base + "indexFile.json" => Full,
                Cdn + Old + "indexFile.json" => PatchBody,
                _ when url == GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl => Release.ToJsonString(),
                _ => throw new InvalidOperationException($"预检不应请求 {url}"),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }
    }

    public PunishUpdatePreviewTests()
    {
        _root = _temp.CreateSubdirectory("PGR-10012").FullName;
        Directory.CreateDirectory(At("Data"));
        Put("PGR.exe", "old");
        Put("Data/game", "junk");
        Put("Data/ready", "ok");
        Put("Data/done", "done");
        Put("repair", "wrong");
        Put("keep", "keep");
        Put("obsolete", "untouched");
        Put("foreign", "unrelated");
        Put("PGR.exe.part", "NEW");
        SetVersion();
        _http = new HttpClient(_handler);
        _probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(_http));
    }

    public void Dispose()
    {
        _http.Dispose();
        _temp.Delete(recursive: true);
    }

    private string At(string path) => Path.Combine(_root, path);
    private void Put(string path, string contents) => File.WriteAllText(At(path), contents);
    private const string Marker = "launcherDownloadConfig/default.json";
    private const string DownloadState = "launcherDownload/launcherDownloadConfig.json";

    private void SetVersion(string version = "4.9.0", string appId = "10012", string state = "")
    {
        Put(Record, $$$"""
            {"appId":"{{{appId}}}","state":"{{{state}}}","version":"{{{version}}}","bundles":{
             "default":{"version":"{{{version}}}","state":"{{{state}}}","resourcePacks":["default"]}}
            }
            """);
        Directory.CreateDirectory(At("launcherDownloadConfig"));
        Put(Marker, $$"""{"packName":"default","version":"{{version}}"}""");
    }

    private void UseReceipt()
    {
        File.Delete(At(Record));
        File.Delete(At(Marker));
        Directory.Delete(At("launcherDownloadConfig"));
        Put(".McKuro-PGR.install", "G148\n10012\n4.9.0\n" + new string('a', 32));
    }

    private void SetDownloadState(string json)
    {
        Directory.CreateDirectory(At("launcherDownload"));
        Put(DownloadState, json);
    }

    private (string, string, DateTime)[] Snapshot() => Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(p => (p, File.Exists(p) ? File.ReadAllText(p) : "dir", File.GetLastWriteTimeUtc(p))).ToArray();
    private Task<PunishUpdatePreview> Preview(IProgress<DiffProgress>? progress = null, CancellationToken ct = default) =>
        _probe.PreviewUpdateAsync(GameServerType.Official, _root, progress, ct);
    private sealed class Inline(Action<DiffProgress> report) : IProgress<DiffProgress>
    {
        public void Report(DiffProgress value) => report(value);
    }

    [Fact]
    public async Task ExactOldVersion_UsesOneSnapshotAndCountsOnlyRequiredFilesWithoutWriting()
    {
        var before = Snapshot();
        var reports = new List<DiffProgress>();
        var result = await Preview(new Inline(reports.Add));
        Assert.Equal(new[] { GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl,
            Cdn + Base + "indexFile.json", Cdn + Old + "indexFile.json" }, _handler.Urls);
        Assert.Equal(("4.9.0", "7.0.0"), (result.InstalledVersion, result.Version));
        Assert.Equal((4, 2, 1, 1), (result.TotalGroups, result.PatchGroups, result.FallbackGroups, result.ReusedGroups));
        Assert.Equal(1, result.ObsoleteFiles);
        Assert.Equal(1, result.RepairFiles);
        Assert.Equal(3, result.PatchBytes); // 缺组 0 和空源组 1。
        Assert.Equal(9, result.OriginBytes); // 仅坏源组的 game(4) + 组外 repair(5)，不重复补 ready。
        Assert.Equal(12, result.DownloadBytes);
        Assert.Equal(5, result.OutputPeakBytes); // max(3, 3 - 3 + 5)
        Assert.Equal(17, result.EstimatedPeakBytes);
        Assert.Equal(0, reports[0].Checked);
        Assert.Equal((7, 7), (reports[^1].Checked, reports[^1].Total));
        Assert.Equal(before, Snapshot());
    }

    private JsonNode ArchiveManifest()
    {
        // 4.8.0 形状：ZIP 和散文件同列，解压大小仅含 entries；repair、keep 不在补丁清单中。
        var manifest = JsonNode.Parse($$"""
            {"resource":[{{Row("0.krzip","zip0")}},{{Targets[1]}},{{Row("1.krzip","zip1")}},{{Targets[2]}}],
             "zipInfos":[{"dest":"1.krzip","entries":[{{Targets[4]}}]},
                         {"dest":"0.krzip","entries":[{{Targets[0]}},{{Targets[3]}}]}],"deleteFiles":["obsolete"]}
            """)!;
        foreach (var index in new[] { 1, 3 })
            manifest["resource"]![index]!["fromFolder"] = _handler.Pack["baseUrl"]!.GetValue<string>();
        _handler.Source["size"] = 17;
        _handler.Source["unCompressSize"] = 9;
        return manifest;
    }

    private void SetPatch(JsonNode manifest)
    {
        _handler.PatchBody = manifest.ToJsonString();
        _handler.Source["indexFileMd5"] = Md5(_handler.PatchBody);
    }

    [Fact]
    public async Task Archives_CountWholeExtractionOnlyForIncompletePackages_AndVerifyLooseFiles()
    {
        SetPatch(ArchiveManifest());
        var before = Snapshot();
        var result = await Preview();
        Assert.Equal((2, 1, 0), (result.TotalArchives, result.RequiredArchives, result.TotalGroups));
        Assert.Equal((4L, 14L, 0L), (result.ArchiveBytes, result.OriginBytes, result.PatchBytes));
        Assert.Equal(3, result.RepairFiles);
        Assert.Equal(1, result.ObsoleteFiles);
        Assert.Equal((18L, 5L, 23L), (result.DownloadBytes, result.OutputPeakBytes, result.EstimatedPeakBytes));
        Assert.Equal(before, Snapshot());

        Put("PGR.exe", "NEW");
        Put("Data/game", "next");
        var ready = await Preview();
        Assert.Equal((2, 0, 2), (ready.TotalArchives, ready.RequiredArchives, ready.RepairFiles));
        Assert.Equal((0L, 0L, 10L), (ready.ArchiveBytes, ready.OutputPeakBytes, ready.EstimatedPeakBytes));
        Assert.Equal(6, _handler.Urls.Count);
    }

    [Theory]
    [InlineData("wrongFolder")]
    [InlineData("missingFolder")]
    [InlineData("carrierFolder")]
    [InlineData("zipAlias")]
    [InlineData("mixedGroups")]
    [InlineData("wrongOutput")]
    [InlineData("targetMismatch")]
    [InlineData("overlap")]
    [InlineData("looseMismatch")]
    [InlineData("wrongSize")]
    public async Task Archives_RejectAmbiguousRoutingOrOutputBeforeLocalScan(string fault)
    {
        var doc = ArchiveManifest();
        var loose = doc["resource"]![1]!;
        var first = doc["zipInfos"]![0]!;
        switch (fault)
        {
            case "wrongFolder": loose["fromFolder"] = "launcher/game/G148/10011/7.0.0/other/zip/"; break;
            case "missingFolder": loose.AsObject().Remove("fromFolder"); break;
            case "carrierFolder": doc["resource"]![0]!["fromFolder"] = loose["fromFolder"]!.DeepClone(); break;
            case "zipAlias": first["dest"] = "1.KRZIP"; break;
            case "mixedGroups": doc["groupInfos"] = new JsonArray(); break;
            case "wrongOutput": _handler.Source["unCompressSize"] = 18; break;
            case "targetMismatch": first["entries"]![0]!["md5"] = Md5("fail"); break;
            case "overlap": first["entries"]![0] = JsonNode.Parse(Targets[2]); break;
            case "looseMismatch": loose["md5"] = Md5("other"); break;
            case "wrongSize": _handler.Source["size"] = 8; break;
        }
        SetPatch(doc);
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(new Inline(_ => Assert.Fail("不应扫描"))));
        Assert.Equal(3, _handler.Urls.Count);
    }

    [Fact]
    public async Task SharedSourceBatch_OnlyCreditsValidatedReplacementsOnce()
    {
        var body = JsonNode.Parse(Patch)!;
        body["groupInfos"]![1]!["srcFiles"] = JsonNode.Parse($"[{Row("PGR.exe", "old")},{Row("input", "source-only")}]");
        SetPatch(body);
        Put("input", "source-only");
        Put("Data/game", "base");
        var before = Snapshot();
        var result = await Preview();
        // 第一批 game + ready 需 6，释放 4。第二批两个组共享 PGR.exe，必须同时持有 3 + 5。
        // 若提前抵扣 11 字节纯输入，或把 3 字节主程序抵扣两次，批次排序和峰值都会出错。
        Assert.Equal((3, 1, 0), (result.PatchGroups, result.ReusedGroups, result.FallbackGroups));
        Assert.Equal(10, result.OutputPeakBytes);
        Assert.Equal(21, result.EstimatedPeakBytes);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task AfterSyntheticApplyFailure_RecheckRecognizesOnlyTheVerifiedBatch()
    {
        // 仅在临时夹具上走真实分组提交器；注入合成字节，不运行外部 hpatchz。
        var full = await _probe.LoadFullReleaseAsync(GameServerType.Official);
        var groups = PunishPatchManifest.Parse(Encoding.UTF8.GetBytes(Patch), full,
            new KuroPatchConfig { Size = 10, UnCompressSize = 18 }, Cdn + Old + "resources/");
        var stage = _temp.CreateSubdirectory("stage").FullName;
        File.WriteAllText(Path.Combine(stage, Package(0)), "p");
        File.WriteAllText(Path.Combine(stage, Package(1)), "pp");
        var commits = 0;
        var result = await new PatchInstaller(new UpdateInstaller()).InstallGroupsAsync(
            InstallSpace.Batches(_root, groups.DiffGroups.Take(2).ToArray()), stage, _root, null,
            () => commits++, new PatchSession(), (package, output, _) =>
            {
                if (Path.GetFileName(package) == Package(0)) File.WriteAllText(Path.Combine(output, "PGR.exe"), "NEW");
                else
                {
                    Assert.Equal("NEW", File.ReadAllText(At("PGR.exe")));
                    Directory.CreateDirectory(Path.Combine(output, "Data"));
                    File.WriteAllText(Path.Combine(output, "Data/add"), "wrong");
                }
                return Task.FromResult(PatchInstallResult.Succeeded(0));
            }, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("目标校验失败", result.Message);
        Assert.Equal(1, commits);
        Assert.False(File.Exists(At("Data/add")));
        var before = Snapshot();
        var preview = await Preview();
        Assert.Equal((2, 1, 1), (preview.ReusedGroups, preview.PatchGroups, preview.FallbackGroups));
        Assert.Equal((2L, 9L), (preview.PatchBytes, preview.OriginBytes));
        Assert.Equal("4.9.0", preview.InstalledVersion);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task Recheck_UsesAllCurrentTargetsBeforeConsideringOldSourcesOrCachedPart()
    {
        Put("PGR.exe", "NEW");
        Put("Data/add", "added");
        Put("Data/game", "next");
        Put("repair", "fixed");
        var ready = await Preview();
        Assert.Equal((4, 0L, 0L), (ready.ReusedGroups, ready.DownloadBytes, ready.EstimatedPeakBytes));
        Assert.Equal(1, ready.ObsoleteFiles);
        Put("PGR.exe", "bad");
        var corrupt = await Preview();
        Assert.Equal((3, 1, 0), (corrupt.ReusedGroups, corrupt.FallbackGroups, corrupt.PatchGroups));
        Assert.Equal(3, corrupt.OriginBytes);
        Assert.Equal("untouched", File.ReadAllText(At("obsolete")));
        Assert.Equal("bad", File.ReadAllText(At("PGR.exe")));
    }

    [Theory]
    [InlineData("4.9.0.0", "10012", "")]
    [InlineData("4.9.0", "10003", "")]
    [InlineData("4.9.0", "10011", "")]
    [InlineData("4.9.0", "10012", "moving")]
    [InlineData("7.0.0", "10012", "")]
    [InlineData("7.1.0", "10012", "")]
    public async Task UncertainIdentityOrNoMatchingVersion_StopsBeforeCdn(string version, string appId, string state)
    {
        SetVersion(version, appId, state);
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview());
        Assert.Single(_handler.Urls);
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("route")]
    [InlineData("origin")]
    [InlineData("duplicate")]
    [InlineData("type")]
    [InlineData("hash")]
    public async Task UntrustedOrAmbiguousPatchConfig_NeverRequestsAFileList(string fault)
    {
        var source = _handler.Source;
        switch (fault)
        {
            case "route": source["indexFile"] = Old.Replace("10003", "10011") + "indexFile.json"; break;
            case "origin": source["baseUrl"] = Old.Replace("4.9.0", "4.8.0") + "resources"; break;
            case "duplicate": _handler.Pack["patchConfig"]!.AsArray().Add(source.DeepClone()); break;
            case "type": _handler.Pack["patchType"] = "zip"; break;
            case "hash": source["indexFileMd5"] = ""; break;
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview());
        Assert.Single(_handler.Urls);
    }

    [Fact]
    public async Task ExistingDirectoryAtFilePath_IsNotCountedAsOrdinaryRepair()
    {
        Directory.CreateDirectory(At("Data/add"));
        Put("Data/add/foreign", "keep");
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview());
        Assert.Equal(before, Snapshot());
        Assert.Equal(3, _handler.Urls.Count);
    }

    [Theory]
    [InlineData("emptyExe")]
    [InlineData("mixedGame")]
    [InlineData("wrongMarker")]
    public async Task MixedOrIncompleteDirectory_IsRejectedBeforeFetchingLists(string fault)
    {
        if (fault == "emptyExe") Put("PGR.exe", "");
        if (fault == "mixedGame") Put("Wuthering Waves.exe", "other");
        if (fault == "wrongMarker") Put(Marker, """{"packName":"default","version":"4.8.0"}""");
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview());
        Assert.Single(_handler.Urls);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task PatchHashMismatch_RejectsBeforeScanningTheDirectory()
    {
        _handler.Source["indexFileMd5"] = Md5("other");
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(new Inline(_ => Assert.Fail("不应开始扫描"))));
        Assert.Equal(3, _handler.Urls.Count);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task SameVersionOfficialRecordsAppearDuringScan_DiscardsReceiptPreview()
    {
        UseReceipt();
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(new Inline(p =>
        {
            if (p.Checked == p.Total) SetVersion();
        })));
        var next = await Preview();
        Assert.Equal(("4.9.0", PunishRecordSource.OfficialBundleAndPack), (next.InstalledVersion, next.RecordSource));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("moving")]
    [InlineData("repairing")]
    [InlineData("pack")]
    [InlineData("receipt")]
    [InlineData("broken")]
    [InlineData("absent-id")]
    [InlineData("unknown-state")]
    [InlineData("null-bundle")]
    [InlineData("wrong-dictionary")]
    [InlineData("channel")]
    [InlineData("duplicate")]
    [InlineData("case-collision")]
    [InlineData("malformed")]
    [InlineData("large")]
    public async Task UnstableOfficialRecords_StopBeforeManifestRequests(string fault)
    {
        if (fault == "receipt") UseReceipt();
        if (fault == "missing") File.Delete(At(Marker));
        else SetDownloadState(fault switch
        {
            "moving" or "receipt" => """{"appId":"10012","state":"moving"}""",
            "repairing" => """{"appId":"10012","bundleStates":{"DeFaUlt":{"state":"repairing"}}}""",
            "pack" => """{"appId":"10012","state":"download_completed","packStates":{"DEFAULT":{"isMoving":true}}}""",
            "broken" => "{",
            "absent-id" => """{"state":""}""",
            "unknown-state" => """{"appId":"10012","state":"unexpected"}""",
            "null-bundle" => """{"appId":"10012","bundleStates":{"default":null}}""",
            "wrong-dictionary" => """{"appId":"10012","packStates":[]}""",
            "channel" => """{"appId":"10011","state":"download_completed"}""",
            "duplicate" => """{"appId":"10012","state":"moving","state":""}""",
            "case-collision" => """{"appId":"10012","packStates":{"DEFAULT":{"isMoving":false},"default":{}}}""",
            "malformed" => """{"appId":"10012","packStates":{"default":{"isMoving":"false"}}}""",
            "large" => """{"appId":"10012"}""" + new string(' ', 1024 * 1024),
            _ => throw new ArgumentOutOfRangeException(nameof(fault)),
        });
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview());
        Assert.Single(_handler.Urls);
        Assert.Equal(before, Snapshot());
        var expected = fault switch
        {
            "missing" => PunishVersionStatus.MissingPackRecord,
            "moving" or "repairing" or "pack" or "receipt" => PunishVersionStatus.OfficialInstallPending,
            _ => PunishVersionStatus.Unknown,
        };
        var check = await _probe.CheckAsync(GameServerType.Official, _root);
        Assert.Equal(expected, check.Status);
        Assert.Null(check.InstalledVersion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompletedPredownload_NeverSuppliesOrReplacesInstalledVersion(bool receipt)
    {
        if (receipt) UseReceipt();
        SetDownloadState("""
            {"appId":"10012","version":"9.0.0","isPreDownload":true,"state":"download_completed",
             "bundleStates":{"default":{"state":"download_completed","isPreDownloadComplete":true}},
             "packStates":{"default":{"version":"9.0.0","cacheDirName":"not-a-path","isMoving":false}}}
            """);
        var before = Snapshot();
        var result = await Preview();
        Assert.Equal(("4.9.0", "7.0.0"), (result.InstalledVersion, result.Version));
        Assert.Equal(receipt ? PunishRecordSource.McKuroReceipt : PunishRecordSource.OfficialBundleAndPack, result.RecordSource);
        Assert.Equal(3, _handler.Urls.Count);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task LocalVersionChangesDuringScan_DiscardsPreview()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Preview(new Inline(p =>
        {
            if (p.Checked == p.Total) SetVersion("4.8.0");
        })));
        Assert.Contains("4.8.0", File.ReadAllText(At(Record)));
    }

    [Fact]
    public async Task CancellationDuringScan_PreservesAllFilesAndDoesNotSwitchToFullDownload()
    {
        using var cancel = new CancellationTokenSource();
        var before = Snapshot();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Preview(new Inline(_ => cancel.Cancel()), cancel.Token));
        Assert.Equal(before, Snapshot());
        Assert.Equal(3, _handler.Urls.Count);
    }
}
