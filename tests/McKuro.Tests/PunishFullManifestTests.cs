using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class PunishFullManifestTests
{
    private const string Cn = "https://zspms-alicdn-gamestarter.kurogame.com/";
    private const string Tx = "https://zspms-txcdn-gamestarter.kurogame.com/";
    private const string Vol = "https://zspms-volcdn-gamestarter.kurogame.com/";
    private const string Global = "https://zspms-txcdn-gamestarter.pgr-game.com/";
    private const string CnIndexFile = "launcher/game/G148/10003/7.0.0/index-id/default/indexFile.json";
    private const string EmptyFile = "PGR_Data/Plugins/TQM64/dump/.gitkeep";
    private const string Files = """
        {"resource":[
          {"dest":"PGR.exe","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"},
          {"dest":"PGR_Data/With Space.bin","size":4,"md5":"e2fc714c4727ee9395f324cd2e7f331f","chunkInfos":[
            {"start":0,"end":1,"md5":"187ef4436122d1cc2f40dc2b92f0eba0"},
            {"start":2,"end":3,"md5":"6865aeb3a9ed28f9a79ec454b259e5d0"}]},
          {"dest":"PGR_Data/Plugins/TQM64/dump/.gitkeep","size":0,"md5":"d41d8cd98f00b204e9800998ecf8427e"}
        ]}
        """;

    private static string Md5(string body) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(body)));

    // 保留正式组合、不同发布目录和历史差分/预载的关系。所有 HTTP 都由内存 handler 接管。
    private static JsonNode Index(string channel = "G148/10003", string cdn = Cn) => JsonNode.Parse($$$"""
        {
          "config":{"keyFileCheckList":["PGR.exe"]},
          "cdnList":[{"url":"{{{cdn}}}","P":1}],
          "bundles":{"default":{"resourcePacks":["default"]}},
          "resourcePacks":{"default":{
            "version":"7.0.0","size":7,"unCompressSize":7,"indexFileMd5":"{{{Md5(Files)}}}",
            "indexFile":"launcher/game/{{{channel}}}/7.0.0/index-id/default/indexFile.json",
            "baseUrl":"launcher/game/{{{channel}}}/7.0.0/data_id/zip/",
            "patchType":"patch","patchConfig":[{"version":"6.9.0","indexFile":"patch/old.json"}]
          }},
          "predownload":{
            "resourcePacks":{"default":{"version":"8.0.0","indexFile":"next/indexFile.json"}}
          }
        }
        """)!;

    private sealed class Server : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        internal JsonNode Release { get; set; } = Index();
        internal JsonNode Pack => Release["resourcePacks"]!["default"]!;
        internal string Body { get; set; } = Files;
        internal Func<string, CancellationToken, HttpResponseMessage?>? Intercept { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            var json = url.EndsWith("/index.json", StringComparison.Ordinal) ? Release.ToJsonString() : Body;
            return Task.FromResult(Intercept?.Invoke(url, ct) ?? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json),
            });
        }

        internal async Task<PunishRelease> LoadAsync(GameServerType server = GameServerType.Official, CancellationToken ct = default)
        {
            using var client = new HttpClient(this);
            var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(client));
            return await probe.LoadFullReleaseAsync(server, ct);
        }
    }

    private static HttpResponseMessage Compressed(string body)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(body));
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(output.ToArray()) };
    }

    [Theory]
    [InlineData(GameServerType.Official, "G148/10003", Cn)]
    [InlineData(GameServerType.Bilibili, "G148/10011", Cn)]
    [InlineData(GameServerType.Global, "G143/50004", Global)]
    [InlineData(GameServerType.Tw, "G279/50004", Global)]
    public async Task FullRelease_UsesOnlySelectedFullIndexAndPreservesChunksAndEmptyFile(
        GameServerType server, string path, string cdn)
    {
        var channel = GameCatalog.Default.ResolveChannel(KuroGame.Punish, server);
        var http = new Server { Release = Index(path, cdn) };
        http.Intercept = (url, _) => Compressed(url == channel.IndexUrl ? http.Release.ToJsonString() : Files);

        var release = await http.LoadAsync(server);

        Assert.Equal(new[] { channel.IndexUrl, $"{cdn}launcher/game/{path}/7.0.0/index-id/default/indexFile.json" }, http.Requests);
        Assert.Equal(channel, release.Channel);
        Assert.Equal("7.0.0", release.Version);
        Assert.Equal(Md5(Files), release.IndexMd5);
        Assert.Equal("7.0.0", release.Manifest.Version);
        Assert.Equal("PGR.exe", Assert.Single(release.Manifest.KeyFiles));
        Assert.Null(release.Manifest.PatchPlan);
        Assert.Collection(release.Manifest.Files,
            exe => Assert.Equal(("PGR.exe", 3L, "900150983cd24fb0d6963f7d28e17f72"), (exe.Path, exe.Size, exe.Md5)),
            data =>
            {
                Assert.Equal("PGR_Data/With Space.bin", data.Path);
                Assert.Equal($"{cdn}launcher/game/{path}/7.0.0/data_id/zip/PGR_Data/With%20Space.bin", new Uri(data.Url!).AbsoluteUri);
                Assert.Collection(data.ChunkInfos,
                    c => Assert.Equal((0L, 1L, "187ef4436122d1cc2f40dc2b92f0eba0"), (c.Start, c.End, c.Md5)),
                    c => Assert.Equal((2L, 3L, "6865aeb3a9ed28f9a79ec454b259e5d0"), (c.Start, c.End, c.Md5)));
            },
            empty => Assert.Equal((EmptyFile, 0L, "d41d8cd98f00b204e9800998ecf8427e"), (empty.Path, empty.Size, empty.Md5)));
    }

    [Fact]
    public async Task UnavailableSources_UseSameChannelBackupAndCdnPriorityWithZeroLast()
    {
        var channel = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official);
        var http = new Server();
        http.Release["cdnList"] = JsonNode.Parse($$"""
            [{"P":0,"url":"{{Vol}}"},{"P":1,"url":"{{Global}}"},{"P":3,"url":"{{Tx}}"},{"P":2,"url":"{{Cn}}"}]
            """);
        http.Intercept = (url, _) => url == channel.IndexUrl || url == Tx + CnIndexFile
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : url == Cn + CnIndexFile ? throw new TaskCanceledException() : null;

        var release = await http.LoadAsync();

        Assert.Equal(new[] { channel.IndexUrl, channel.BackupIndexUrl, Cn + CnIndexFile, Tx + CnIndexFile, Vol + CnIndexFile }, http.Requests);
        Assert.Equal(Vol + "launcher/game/G148/10003/7.0.0/data_id/zip/PGR.exe", release.Manifest.Files[0].Url);
    }

    [Theory]
    [InlineData("http://zspms-alicdn-gamestarter.kurogame.com/")]
    [InlineData("https://zspms-alicdn-gamestarter.kurogame.com.invalid/")]
    [InlineData("https://bad@zspms-alicdn-gamestarter.kurogame.com/")]
    [InlineData(Cn + "untrusted/")]
    [InlineData(Cn + "?q=")]
    [InlineData(Global)]
    public async Task UntrustedOrOtherRegionCdn_IsNeverRequested(string cdn)
    {
        var http = new Server { Release = Index(cdn: cdn) };
        await Assert.ThrowsAsync<InvalidDataException>(() => http.LoadAsync());
        Assert.Equal(GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl, Assert.Single(http.Requests));
    }

    [Theory]
    [InlineData("MissingKeys")]
    [InlineData("OtherExe")]
    [InlineData("WrongBundle")]
    [InlineData("MissingMd5")]
    [InlineData("MalformedMd5")]
    [InlineData("MissingSize")]
    [InlineData("DifferentSizes")]
    [InlineData("MissingBase")]
    [InlineData("WrongGame")]
    [InlineData("ResId")]
    [InlineData("OtherVersion")]
    [InlineData("Traversal")]
    [InlineData("Query")]
    public async Task IncompleteOrForeignIndex_StopsBeforeCdn(string sample)
    {
        var http = new Server();
        switch (sample)
        {
            case "MissingKeys": http.Release["config"]!.AsObject().Remove("keyFileCheckList"); break;
            case "OtherExe": http.Release["config"]!["keyFileCheckList"]![0] = "Wuthering Waves.exe"; break;
            case "WrongBundle": http.Release["bundles"]!["default"]!["resourcePacks"]![0] = "common"; break;
            case "MissingMd5": http.Pack.AsObject().Remove("indexFileMd5"); break;
            case "MalformedMd5": http.Pack["indexFileMd5"] = new string('z', 32); break;
            case "MissingSize": http.Pack.AsObject().Remove("size"); break;
            case "DifferentSizes": http.Pack["unCompressSize"] = 8; break;
            case "MissingBase": http.Pack.AsObject().Remove("baseUrl"); break;
            case "WrongGame": http.Pack["indexFile"] = CnIndexFile.Replace("G148", "G152", StringComparison.Ordinal); break;
            case "ResId": http.Pack["baseUrl"] = "launcher/game/G148/10012/7.0.0/id/zip/"; break;
            case "OtherVersion": http.Pack["baseUrl"] = "launcher/game/G148/10003/7.0.1/id/zip/"; break;
            case "Traversal": http.Pack["baseUrl"] = "launcher/game/G148/10003/7.0.0/../zip/"; break;
            case "Query": http.Pack["indexFile"] = CnIndexFile + "?patch=1"; break;
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => http.LoadAsync());
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task HashMismatch_DoesNotFallBackOrTrustParseableJson()
    {
        var http = new Server { Body = Files + " " };
        http.Release["cdnList"]!.AsArray().Add(JsonNode.Parse($$"""{"P":2,"url":"{{Tx}}"}"""));
        await Assert.ThrowsAsync<InvalidDataException>(() => http.LoadAsync());
        Assert.Equal(new[] { GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl, Cn + CnIndexFile }, http.Requests);
    }

    [Theory]
    [InlineData("groupInfos")]
    [InlineData("patchInfos")]
    [InlineData("zipInfos")]
    [InlineData("deleteFiles")]
    [InlineData("applyTypes")]
    [InlineData("tagGroups")]
    [InlineData("unknown")]
    public async Task NonResourceFields_AreRejectedEvenWhenNull(string field)
    {
        var json = JsonNode.Parse(Files)!;
        json[field] = null;
        await RejectBodyAsync(json.ToJsonString());
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("dir\\..\\outside")]
    [InlineData("/rooted")]
    [InlineData("C:/other")]
    [InlineData("a//b")]
    [InlineData("a/./b")]
    [InlineData("a/dir./b")]
    [InlineData("dir/file ")]
    [InlineData("dir/NUL.bin")]
    [InlineData("dir/COM1")]
    [InlineData("dir/file:stream")]
    [InlineData("x%2fy")]
    [InlineData("x#y")]
    [InlineData("x?y")]
    [InlineData("data/test.KrPDiff")]
    [InlineData("x.krdiff")]
    [InlineData("x.krzip")]
    [InlineData("x.part")]
    [InlineData("x.PART/more")]
    [InlineData("LocalGameResources.json")]
    [InlineData("launcherDownloadConfig.json")]
    [InlineData("launcherDownloadConfig/default.json")]
    [InlineData("launcherDownload/default/7.0.0/data")]
    [InlineData("Wuthering Waves.exe")]
    [InlineData("Client/Binaries/Win64/Client-Win64-Shipping.exe")]
    [InlineData(".mckuro-pgr.install")]
    [InlineData(".McKuro-PGR/files/content")]
    [InlineData("pgr.EXE")]
    [InlineData("PGR.exe/data")]
    [InlineData("pgr_data")]
    public async Task UnsafeReservedOrConflictingPaths_RejectEntireList(string path)
    {
        var json = JsonNode.Parse(Files)!;
        json["resource"]![2]!["dest"] = path;
        await RejectBodyAsync(json.ToJsonString());
    }

    [Theory]
    [InlineData("Malformed")]
    [InlineData("Empty")]
    [InlineData("NullRow")]
    [InlineData("MissingExe")]
    [InlineData("EmptyExe")]
    [InlineData("MissingDest")]
    [InlineData("MissingSize")]
    [InlineData("NegativeSize")]
    [InlineData("MissingMd5")]
    [InlineData("BadMd5")]
    [InlineData("WrongEmptyHash")]
    [InlineData("FromFolder")]
    [InlineData("BadChunkHash")]
    [InlineData("ChunkGap")]
    [InlineData("TooSmall")]
    [InlineData("TooLarge")]
    public async Task InvalidResourceOrSize_RejectsEvenHashMatchedList(string sample)
    {
        var json = JsonNode.Parse(Files)!;
        var rows = json["resource"]!;
        var empty = rows[2]!;
        switch (sample)
        {
            case "Empty": json["resource"] = JsonNode.Parse("[]"); break;
            case "NullRow": rows.AsArray().Add(JsonNode.Parse("null")); break;
            case "MissingExe": rows[0]!["dest"] = "folder/PGR.exe"; break;
            case "EmptyExe": rows[0]!["dest"] = "some.bin"; empty["dest"] = "PGR.exe"; break;
            case "MissingDest": empty.AsObject().Remove("dest"); break;
            case "MissingSize": empty.AsObject().Remove("size"); break;
            case "NegativeSize": empty["size"] = -1; break;
            case "MissingMd5": rows[0]!.AsObject().Remove("md5"); break;
            case "BadMd5": rows[0]!["md5"] = new string('Q', 32); break;
            case "WrongEmptyHash": empty["md5"] = Md5("a"); break;
            case "FromFolder": rows[0]!["fromFolder"] = "patch/"; break;
            case "BadChunkHash": rows[1]!["chunkInfos"]![0]!["md5"] = "bad"; break;
            case "ChunkGap": rows[1]!["chunkInfos"]![1]!["start"] = 3; break;
            case "TooSmall": rows[0]!["size"] = 2; break;
            case "TooLarge": rows[0]!["size"] = long.MaxValue; break;
        }
        await RejectBodyAsync(sample == "Malformed" ? "{" : json.ToJsonString());
    }

    private static async Task RejectBodyAsync(string body)
    {
        var http = new Server { Body = body };
        http.Pack["indexFileMd5"] = Md5(body);
        await Assert.ThrowsAsync<InvalidDataException>(() => http.LoadAsync());
        Assert.Equal(new[] { GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl, Cn + CnIndexFile }, http.Requests);
    }

    [Theory]
    [InlineData(GameServerType.Unknown)]
    [InlineData(GameServerType.WeGame)]
    public async Task UnsupportedServer_NeverRequestsOfficialIndex(GameServerType server)
    {
        var http = new Server();
        await Assert.ThrowsAsync<InvalidDataException>(() => http.LoadAsync(server));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task PreCancelled_NeverRequestsIndex()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var http = new Server();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.LoadAsync(ct: cts.Token));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task UnavailableIndexes_ThrowInvalidDataWithoutCdn()
    {
        var channel = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official);
        var http = new Server { Intercept = (_, _) => throw new HttpRequestException() };
        await Assert.ThrowsAsync<InvalidDataException>(() => http.LoadAsync());
        Assert.Equal(new[] { channel.IndexUrl, channel.BackupIndexUrl }, http.Requests);
    }

    [Fact]
    public async Task CancelDuringCdnRequest_PropagatesAndSkipsBackup()
    {
        using var cts = new CancellationTokenSource();
        var http = new Server();
        http.Release["cdnList"]!.AsArray().Add(JsonNode.Parse($$"""{"P":2,"url":"{{Tx}}"}"""));
        http.Intercept = (url, token) =>
        {
            if (url != Cn + CnIndexFile) return null;
            cts.Cancel();
            Assert.True(token.IsCancellationRequested);
            token.ThrowIfCancellationRequested();
            return null;
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => http.LoadAsync(ct: cts.Token));
        Assert.Equal(new[] { GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl, Cn + CnIndexFile }, http.Requests);
    }
}
