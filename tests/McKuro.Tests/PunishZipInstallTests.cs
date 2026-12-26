using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

/// <summary>7.0.0 的同版本 zipConfig：两个真实 ZIP（含空文件）和一个散件，所有响应均来自内存。</summary>
public sealed class PunishZipInstallTests : IDisposable
{
    private const string Exe = "PGR.exe";
    private const string Extra = "Data/Loose file";
    private const string Data = "Data/content";
    private const string Empty = "Data/.gitkeep";
    private const string Version = "7.0.0";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("McKuro-PGR-zip-");
    private readonly Server _server = new();
    private readonly HttpClient _http;
    private readonly PunishFullInstaller _installer;
    private readonly PunishVersionProbe _probe;
    private readonly string _parent;
    private long _available = 1L << 30;
    private string Cache => Path.Combine(_parent, ".McKuro-PGR");
    private string Packages => Path.Combine(Cache, "packages");
    private string Files => Path.Combine(Cache, "files");

    public PunishZipInstallTests()
    {
        _parent = _root.CreateSubdirectory("空目录").FullName;
        _http = new HttpClient(_server);
        _probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(_http));
        var settings = new SettingsService(_root.FullName, NullLogger<SettingsService>.Instance);
        _installer = new PunishFullInstaller(_probe, new DownloadEngine(_http), new UpdateInstaller(), settings)
        {
            AvailableSpace = _ => _available,
        };
    }

    public void Dispose()
    {
        _http.Dispose();
        _root.Delete(true);
    }

    private Task<PunishInstallPlan> Prepare() => _installer.PrepareAsync(_server.Channel, _parent);

    private static string Md5(byte[] data) => Convert.ToHexStringLower(MD5.HashData(data));
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
    private static JsonObject Row(string name, byte[] data) => new() { ["dest"] = name, ["size"] = data.Length, ["md5"] = Md5(data) };

    private static byte[] Archive(params (string Path, string Text)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            foreach (var (path, text) in entries)
            {
                using var stream = zip.CreateEntry(path).Open();
                stream.Write(Bytes(text));
            }
        }
        return buffer.ToArray();
    }

    private sealed class Server : HttpMessageHandler
    {
        internal GameServerType Channel = GameServerType.Official;
        internal readonly byte[] First = Archive((Exe, "abc"), (Empty, ""));
        internal byte[] Second = Archive((Data, "xyz"));
        internal readonly ConcurrentQueue<string> Assets = new();
        internal readonly List<string> Lists = [];
        internal Action<JsonObject>? EditZip;
        internal Action<JsonObject>? EditConfig;
        internal bool NoZip, WrongManifestHash, ExtraSpace, WrongPackageHash, DuplicateConfig;
        internal CancellationTokenSource? CancelAtSecondChunk;
        internal Action? AfterLoose;
        internal int Size => First.Length + Second.Length + 5;
        internal string FullMd5 => Md5(FullBody());
        private static byte[] FullBody() => Bytes(new JsonObject
        {
            ["resource"] = new JsonArray(Row(Exe, "abc"u8.ToArray()), Row(Empty, []), Row(Data, "xyz"u8.ToArray()), Row(Extra, "hello"u8.ToArray())),
        }.ToJsonString());

        private byte[] ZipBody(string origin)
        {
            var loose = Row(Extra, Bytes("hello"));
            loose["fromFolder"] = origin;
            var first = Row("0.krzip", First);
            if (WrongPackageHash) first["md5"] = new string('0', 32);
            first["chunkInfos"] = new JsonArray(
                new JsonObject { ["start"] = 0, ["end"] = 7, ["md5"] = Md5(First[..8]) },
                new JsonObject { ["start"] = 8, ["end"] = First.Length - 1, ["md5"] = Md5(First[8..]) });
            var body = new JsonObject
            {
                ["resource"] = new JsonArray(first, loose, Row("1.krzip", Second)),
                ["zipInfos"] = new JsonArray(
                    new JsonObject { ["dest"] = "0.krzip", ["entries"] = new JsonArray(Row(Exe, Bytes("abc")), Row(Empty, [])) },
                    new JsonObject { ["dest"] = "1.krzip", ["entries"] = new JsonArray(Row(Data, Bytes("xyz"))) }),
                ["deleteFiles"] = new JsonArray(),
            };
            EditZip?.Invoke(body);
            return Bytes(body.ToJsonString() + (ExtraSpace ? " " : ""));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var profile = GameCatalog.Default.ResolveChannel(KuroGame.Punish, Channel);
            var host = Channel is GameServerType.Official or GameServerType.Bilibili
                ? "https://zspms-alicdn-gamestarter.kurogame.com/" : "https://zspms-akcdn-gamestarter.pgr-game.com/";
            var prefix = $"launcher/game/{profile.GameId}/{profile.LauncherAppId}/7.0.0/";
            var full = prefix + "index-id/default/";
            var origin = prefix + "payload-id/zip/";
            var zip = full + "7.0.0/";
            var payload = ZipBody(origin);
            var url = request.RequestUri!.AbsoluteUri;
            static Task<HttpResponseMessage> Respond(byte[] data, HttpStatusCode status = HttpStatusCode.OK) =>
                Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(data) });
            if (url == profile.IndexUrl)
            {
                Lists.Add("master");
                var master = JsonNode.Parse($$$"""
                    {"config":{"keyFileCheckList":["PGR.exe"]},"cdnList":[{"url":"{{{host}}}","P":1}],
                     "bundles":{"default":{"resourcePacks":["default"]}},
                     "resourcePacks":{"default":{"version":"7.0.0","size":11,"unCompressSize":11,"indexFileMd5":"{{{FullMd5}}}",
                       "indexFile":"{{{full}}}indexFile.json","baseUrl":"{{{origin}}}","patchType":"patch",
                       "patchConfig":[{"version":"4.9.0","indexFile":"never.json"}],
                       "zipConfig":{"version":"7.0.0","indexFile":"{{{zip}}}indexFile.json","baseUrl":"{{{zip}}}resources",
                         "indexFileMd5":"{{{(WrongManifestHash ? new string('0', 32) : Md5(payload))}}}","size":{{{Size}}},"unCompressSize":6}
                     }} }
                    """)!;
                var pack = master["resourcePacks"]!["default"]!.AsObject();
                if (NoZip) pack.Remove("zipConfig");
                EditConfig?.Invoke(pack);
                var json = master.ToJsonString();
                if (DuplicateConfig) json = json.Replace("\"zipConfig\":", "\"zipConfig\":null,\"zipConfig\":");
                return Respond(Bytes(json));
            }
            if (url == host + full + "indexFile.json") { Lists.Add("full"); return Respond(FullBody()); }
            if (url == host + zip + "indexFile.json") { Lists.Add("zip"); return Respond(payload); }
            if (url == host + zip + "resources/0.krzip")
            {
                var range = request.Headers.Range!.Ranges.Single();
                Assets.Enqueue($"0.krzip@{range.From}");
                if (range.From == 8 && CancelAtSecondChunk is { } cancel)
                {
                    cancel.Cancel();
                    ct.ThrowIfCancellationRequested();
                }
                return Respond(First[(int)range.From!.Value..((int)range.To!.Value + 1)], HttpStatusCode.PartialContent);
            }
            if (url == host + zip + "resources/1.krzip") { Assets.Enqueue("1.krzip"); return Respond(Second); }
            if (!url.StartsWith(host + origin, StringComparison.Ordinal)) throw new InvalidOperationException("Unexpected route");
            var path = Uri.UnescapeDataString(url[(host + origin).Length..]);
            Assets.Enqueue(path);
            if (path == Extra) AfterLoose?.Invoke();
            return Respond(Bytes(path switch { Exe => "abc", Extra => "hello", Data => "xyz", Empty => "", _ => throw new InvalidOperationException() }));
        }
    }

    private sealed class Observer(Action<DownloadProgress> observed) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => observed(value);
    }

    [Fact]
    public async Task Zip_PreflightUsesDeclaredDownloadInsteadOfExpandedBytes()
    {
        // 只用旧版公开 API，确认切换前的散件实现确实会报错量。
        var plan = await Prepare();
        Assert.Equal(_server.Size, plan.DownloadBytes);
        Assert.Equal(11, plan.TotalBytes);
    }

    [Fact]
    public async Task Zip_RechecksSpaceAtConfirmationBeforeCreatingCache()
    {
        var original = await Prepare();
        _available = original.RequiredBytes - 1;
        Assert.False((await Prepare()).HasSpace);
        await Assert.ThrowsAsync<IOException>(() => _installer.InstallAsync(original));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_parent));
        Assert.Empty(_server.Assets);
        _available++;
        await _installer.InstallAsync(original);
        Assert.True(Directory.Exists(original.FinalRoot));
    }

    [Theory]
    [InlineData("disappears")]
    [InlineData("appears")]
    [InlineData("changes")]
    public async Task Zip_ChangedRouteOrDigestInvalidatesConfirmation(string change)
    {
        _server.NoZip = change == "appears";
        var plan = await Prepare();
        _server.NoZip = change == "disappears";
        _server.ExtraSpace = change == "changes";
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_parent));
        Assert.Empty(_server.Assets);
    }

    [Fact]
    public async Task Zip_CanceledChunkResumesOnlyMissingRangesAndIsolatesIdentity()
    {
        var first = await Prepare();
        using var stop = new CancellationTokenSource();
        _server.CancelAtSecondChunk = stop;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _installer.InstallAsync(first, ct: stop.Token));
        Assert.False(Directory.Exists(first.FinalRoot));
        var part = Path.Combine(Packages, "0.krzip.part");
        var before = File.ReadAllBytes(part);
        Assert.Equal(_server.First[..8], before[..8]);
        _server.Assets.Clear();
        _server.CancelAtSecondChunk = null;
        _server.ExtraSpace = true;
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        _server.ExtraSpace = false;
        _server.Channel = GameServerType.Bilibili;
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        _server.Channel = GameServerType.Official;
        _server.NoZip = true;
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        Assert.Equal(before, File.ReadAllBytes(part));
        Assert.Empty(_server.Assets);
        _server.NoZip = false;
        var next = await Prepare();
        Assert.Equal(first.DownloadBytes, next.DownloadBytes); // 分片不当成已验整包
        await _installer.InstallAsync(next);
        Assert.Equal(new[] { "0.krzip@8", "1.krzip", Extra }, _server.Assets);
        Assert.Equal("abc", File.ReadAllText(Path.Combine(first.FinalRoot, Exe)));
    }

    [Fact]
    public async Task Zip_CancelBeforeExtractionReusesVerifiedArchiveAndPriorOutput()
    {
        using var stop = new CancellationTokenSource();
        var plan = await Prepare();
        var progress = new Observer(p => { if (p.Phase == DownloadPhase.Stage && p.FileIndex == 1) stop.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _installer.InstallAsync(plan, progress, stop.Token));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.Equal("abc", File.ReadAllText(Path.Combine(Files, Exe)));
        Assert.Equal("1.krzip", Path.GetFileName(Assert.Single(Directory.EnumerateFiles(Packages))));
        _server.Assets.Clear();
        var next = await Prepare();
        Assert.Equal((1, 1, 5L), (next.RequiredArchives, next.LooseFiles, next.DownloadBytes));
        var package = Path.Combine(Packages, "1.krzip");
        var broken = _server.Second.ToArray();
        broken[0] ^= 1;
        File.WriteAllBytes(package, broken);
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(next));
        Assert.Empty(_server.Assets);
        File.WriteAllBytes(package, _server.Second);
        await _installer.InstallAsync(next);
        Assert.Equal(Extra, Assert.Single(_server.Assets));
        Assert.Equal("xyz", File.ReadAllText(Path.Combine(next.FinalRoot, Data)));
    }

    [Theory]
    [InlineData("bad-file")]
    [InlineData("traversal")]
    [InlineData("not-zip")]
    public async Task Zip_BadOutputStopsUntilOriginalsAreReconfirmed(string fault)
    {
        _server.Second = fault switch
        {
            "bad-file" => Archive((Data, "bad")),
            "traversal" => Archive((Data, "xyz"), ("../foreign", "no")),
            _ => Bytes("not an archive"),
        };
        var first = await Prepare();
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(first));
        Assert.Equal(new[] { "0.krzip@0", "0.krzip@8", "1.krzip" }, _server.Assets);
        Assert.False(Directory.Exists(first.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Files, Data)));
        Assert.Empty(Directory.EnumerateFiles(_parent, "foreign", SearchOption.AllDirectories));
        _server.Assets.Clear();
        // 即使流量更小也不能把原来的 ZIP 授权当作散文件授权。
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(first));
        var retry = await Prepare();
        Assert.Empty(_server.Assets);
        Assert.Equal((1, 0, 2, 8L), (retry.FallbackPackages, retry.RequiredArchives, retry.LooseFiles, retry.DownloadBytes));
        await _installer.InstallAsync(retry);
        Assert.Equal(new[] { Data, Extra }.Order(), _server.Assets.Order());
        Assert.Equal("xyz", File.ReadAllText(Path.Combine(first.FinalRoot, Data)));
    }

    [Fact]
    public async Task Zip_WholePackageDigestRequiredEvenWithMatchingChunks()
    {
        _server.WrongPackageHash = true;
        var plan = await Prepare();
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        Assert.Equal(new[] { "0.krzip@0", "0.krzip@8" }, _server.Assets);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Files));
        Assert.False(Directory.Exists(plan.FinalRoot));
    }

    [Fact]
    public async Task Zip_FinalRescanRejectsDamagedOutputAfterExtraction()
    {
        _server.AfterLoose = () => File.WriteAllText(Path.Combine(Files, Exe), "bad");
        var plan = await Prepare();
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Files, PunishReceipt.FileName)));
        _server.AfterLoose = null;
        _server.Assets.Clear();
        var next = await Prepare();
        Assert.Equal((1, 0, (long)_server.First.Length), (next.RequiredArchives, next.LooseFiles, next.DownloadBytes));
        await _installer.InstallAsync(next);
        Assert.Equal(new[] { "0.krzip@0", "0.krzip@8" }, _server.Assets);
    }

    [Fact]
    public async Task Zip_InterruptedPublicationRevalidatesWithoutDownloadingAgain()
    {
        var plan = await Prepare();
        var blocker = Path.Combine(_parent, "occupied.txt");
        _server.AfterLoose = () => File.WriteAllText(blocker, "unrelated");
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        Assert.Equal("unrelated", File.ReadAllText(blocker));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Files, PunishReceipt.FileName)));
        File.Delete(blocker);
        _server.Assets.Clear();
        var next = await Prepare();
        Assert.Equal((0, 0, 0L), (next.RequiredArchives, next.LooseFiles, next.DownloadBytes));
        await _installer.InstallAsync(next);
        Assert.Empty(_server.Assets);
        Assert.Equal("xyz", File.ReadAllText(Path.Combine(next.FinalRoot, Data)));
    }

    [Fact]
    public async Task Zip_LegacyLooseSessionKeepsOriginalRouteWithoutFetchingZip()
    {
        _server.NoZip = true;
        var full = await _probe.LoadFullReleaseAsync(GameServerType.Official);
        var target = PunishInstallTarget.Inspect(_parent, full);
        using (target.Begin()) File.WriteAllText(Path.Combine(target.StagingRoot, Exe), "abc");
        _server.NoZip = false;
        var plan = await Prepare();
        Assert.Equal((0, 3, 8L), (plan.TotalArchives, plan.LooseFiles, plan.DownloadBytes));
        await _installer.InstallAsync(plan);
        Assert.DoesNotContain("zip", _server.Lists);
        Assert.Equal(new[] { Data, Empty, Extra }.Order(), _server.Assets.Order());
        Assert.Equal("abc", File.ReadAllText(Path.Combine(plan.FinalRoot, Exe)));
    }

    [Theory]
    [InlineData(GameServerType.Official, "10012")]
    [InlineData(GameServerType.Bilibili, "10011")]
    [InlineData(GameServerType.Global, "50015")]
    [InlineData(GameServerType.Tw, "50016")]
    public async Task FreshZip_UsesReleaseAndPublishesOnlyVerifiedFiles(GameServerType server, string id)
    {
        _server.Channel = server;
        var plan = await Prepare();
        Assert.Equal(new[] { "master", "full", "zip" }, _server.Lists);
        Assert.Empty(_server.Assets);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_parent));
        Assert.Equal((4, 11L, (long)_server.Size), (plan.FileCount, plan.TotalBytes, plan.DownloadBytes));
        Assert.Equal((2, 2, 1, 0), (plan.TotalArchives, plan.RequiredArchives, plan.LooseFiles, plan.FallbackPackages));
        Assert.Equal((64L << 20) + 6 * 4096 + 11 + Math.Max(_server.First.Length, _server.Second.Length), plan.RequiredBytes);
        Assert.Equal(Path.Combine(_parent, "PGR-" + id), plan.FinalRoot);
        var progress = new ConcurrentQueue<DownloadProgress>();
        await _installer.InstallAsync(plan, new Observer(progress.Enqueue));
        Assert.Equal(new[] { "0.krzip@0", "0.krzip@8", "1.krzip", Extra }, _server.Assets);
        var downloads = progress.Where(p => p.Phase == DownloadPhase.Download).ToArray();
        Assert.All(downloads, p => Assert.Equal(plan.DownloadBytes, p.BytesTotal));
        Assert.Equal(plan.DownloadBytes, downloads.Last().BytesDownloaded);
        Assert.Collection(progress.Where(p => p.Phase == DownloadPhase.Stage),
            first => Assert.Equal(100d * _server.First.Length / plan.DownloadBytes, first.DisplayPercent, 6),
            second => Assert.Equal(100d * (_server.Size - 5) / plan.DownloadBytes, second.DisplayPercent, 6));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Packages));
        Assert.Equal(5, Directory.GetFiles(plan.FinalRoot, "*", SearchOption.AllDirectories).Length);
        Assert.Equal("abc", File.ReadAllText(Path.Combine(plan.FinalRoot, Exe)));
        Assert.Equal("xyz", File.ReadAllText(Path.Combine(plan.FinalRoot, Data)));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(plan.FinalRoot, Extra)));
        Assert.Empty(File.ReadAllBytes(Path.Combine(plan.FinalRoot, Empty)));
        Assert.EndsWith("\n" + _server.FullMd5, File.ReadAllText(Path.Combine(plan.FinalRoot, PunishReceipt.FileName)), StringComparison.Ordinal);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Current, Version, Version) { RecordSource = PunishRecordSource.McKuroReceipt },
            await _probe.CheckAsync(server, plan.FinalRoot));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("folder")]
    [InlineData("base")]
    [InlineData("bad-hash")]
    [InlineData("object")]
    [InlineData("null")]
    [InlineData("maximum")]
    [InlineData("size")]
    [InlineData("output")]
    [InlineData("zero")]
    [InlineData("digest")]
    public async Task InvalidZipConfig_StopsBeforePayload(string error)
    {
        _server.EditConfig = pack =>
        {
            var zip = pack["zipConfig"]!;
            switch (error)
            {
                case "version": zip["version"] = "4.9.0"; break;
                case "folder": zip["indexFile"] = zip["indexFile"]!.ToString().Replace("index-id", "other"); break;
                case "base": zip["baseUrl"] = "https://invalid.example/resources"; break;
                case "bad-hash": zip["indexFileMd5"] = "broken"; break;
                case "object": pack["zipConfig"] = new JsonArray(); break;
                case "null": pack["zipConfig"] = null; break;
                case "maximum": zip["ext"] = new JsonObject { ["maxFileSize"] = 1 }; break;
                case "size": zip["size"] = _server.Size + 1; break;
                case "output": zip["unCompressSize"] = 11; break; // 不能含散件
                case "zero": zip["size"] = 0; break;
            }
        };
        _server.WrongManifestHash = error == "digest";
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        Assert.Equal(error is "size" or "output" or "digest" or "maximum" ? 3 : 2, _server.Lists.Count);
        Assert.Empty(_server.Assets);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_parent));
    }

    [Fact]
    public async Task Zip_DuplicateRouteIsRejectedWithoutChangingVersionChecks()
    {
        _server.DuplicateConfig = true;
        var probe = await _probe.CheckAsync(GameServerType.Official, null);
        Assert.Equal(PunishVersionStatus.NoDirectory, probe.Status);
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        Assert.Equal(new[] { "master", "master" }, _server.Lists);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_parent));
    }

    [Theory]
    [InlineData("omitted-empty")]
    [InlineData("delete")]
    [InlineData("wrong-origin")]
    [InlineData("unsafe-path")]
    [InlineData("duplicate")]
    [InlineData("wrong-hash")]
    [InlineData("missing-archive")]
    [InlineData("group")]
    public async Task ZipManifest_MustExactlyCoverFullRelease(string fault)
    {
        _server.EditZip = body =>
        {
            var entries = body["zipInfos"]![0]!["entries"]!.AsArray();
            switch (fault)
            {
                case "omitted-empty": entries.RemoveAt(1); break;
                case "delete": body["deleteFiles"]!.AsArray().Add("unrelated"); break;
                case "wrong-origin": body["resource"]![1]!["fromFolder"] = "other/zip/"; break;
                case "unsafe-path": entries[0]!["dest"] = "../PGR.exe"; break;
                case "duplicate": entries.Add(entries[1]!.DeepClone()); break;
                case "wrong-hash": entries[0]!["md5"] = Md5(Bytes("bad")); break;
                case "missing-archive": body["zipInfos"]!.AsArray().RemoveAt(1); break;
                case "group": body.Remove("zipInfos"); body["groupInfos"] = new JsonArray(); break;
            }
        };
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        Assert.Equal(new[] { "master", "full", "zip" }, _server.Lists);
        Assert.Empty(_server.Assets);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_parent));
    }
}
