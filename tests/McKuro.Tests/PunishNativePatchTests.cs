using System.Net;
using System.Security.Cryptography;
using System.Text;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

/// <summary>不替换 ApplyGroup。Windows 用随应用交付的真实工具；其他系统必须在确认前改算原文件。</summary>
public sealed class PunishNativePatchTests : IDisposable
{
    // 只含下方两段自制 ASCII 数据，不含任何游戏资源。hdiffz 5.1.3 -c-zstd / -c-no -C-fadler64
    // 的 HDIFF13 数据 + 未压缩的库洛 HDIFF19 目录表（多出 oldRefSizes、newRefHashes）。
    // 每包只有一个新引用，逐文件校验值 = 新流的 fadler64。整包校验覆盖除自身槽位外的全部字节。
    private const string Changed = "SERJRkYxOSZ6c3RkJmZhZGxlcjY0AAEBAxYDFgGgBQHHCAAAAAAAADwACJFtlUqf2lvtcXn47bAIReYBAAAAAAAAAJW8PFDp4h/bAERhdGEvAERhdGEvc2NlbmUuZGF0AABEYXRhLwBEYXRhL3NjZW5lLmRhdAACAqAFxwiB5qLClo7v4fJxSERJRkYxMyZ6c3RkAMcIoAUCCgADAAAApweAFwAAkAHQAacHkAAgxwcotS/9YIcSbQAAKE5FVy0tAQB/g75oAQ==";
    private const string Added = "SERJRkYxOSYmZmFkbGVyNjQAAQEBAQMYAAABFwAAAAAAACQACAEAAAAAAAAAirhqWwE/KzABAAAAAAAAAGy8cp7TaJ6OAABFeHRyYS8ARXh0cmEvaGVsbG8udHh0AAIXsJXP4JXbqvEKSERJRkYxMyYAFwAAAAABAAAAFwAWbmV3IGZpbGUgd2l0aG91dCBzb3VyY2U=";
    private const string Exe = "inert";
    private const string Extra = "new file without source";
    private static readonly string Block = string.Concat(Enumerable.Repeat("0123456789ABCDEF", 128));
    private static readonly string Old = Block + "-OLD-" + Block;
    private static readonly string New = Block + string.Concat(Enumerable.Repeat("-NEW-", 1000)) + Block;
    private const string Cdn = "https://zspms-alicdn-gamestarter.kurogame.com/";
    private const string Prefix = "launcher/game/G148/10003/7.0.0/";
    private const string Host = Cdn + Prefix;
    private const string Branch = "fixture/default/";
    private const string Delta = Branch + "4.9.0/";
    private const string ChangeUrl = Host + Delta + "resources/change.krpdiff";
    private const string AddUrl = Host + Delta + "resources/add.krpdiff";
    private const string OriginUrl = Host + "other/zip/Data/scene.dat";
    private static string Md5(byte[] bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));
    private static string Row(string name, byte[] body) =>
        $$"""{"dest":"{{name}}","size":{{body.Length}},"md5":"{{Md5(body)}}"}""";

    private sealed class Payloads : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _data;
        internal readonly List<string> Gets = [];
        internal Action? OnAddRequest { get; set; }

        internal Payloads(bool inconsistent)
        {
            var first = Convert.FromBase64String(Changed);
            var second = Convert.FromBase64String(Added);
            // 破坏内部旧流校验字段，外部清单仍精确描述收到的包。不能只校验生成结果。
            if (inconsistent) first[43] ^= 1;
            var source = Row("Data/scene.dat", Encoding.ASCII.GetBytes(Old));
            var updated = Row("Data/scene.dat", Encoding.ASCII.GetBytes(New));
            var added = Row("Extra/hello.txt", Encoding.ASCII.GetBytes(Extra));
            var full = Encoding.UTF8.GetBytes($$"""{"resource":[{{Row("PGR.exe", Encoding.ASCII.GetBytes(Exe))}},{{updated}},{{added}}]}""");
            var patch = Encoding.UTF8.GetBytes($$"""
                {"resource":[{{Row("change.krpdiff", first)}},{{Row("add.krpdiff", second)}}],"applyTypes":["group"],"deleteFiles":[],
                 "groupInfos":[{"dest":"change.krpdiff","srcFiles":[{{source}}],"dstFiles":[{{updated}}]},
                               {"dest":"add.krpdiff","srcFiles":[],"dstFiles":[{{added}}]}]}
                """);
            var index = $$$"""
                {"config":{"keyFileCheckList":["PGR.exe"]},"cdnList":[{"url":"{{{Cdn}}}","P":1}],
                 "bundles":{"default":{"resourcePacks":["default"]}},"resourcePacks":{"default":{
                  "version":"7.0.0","size":9124,"unCompressSize":9124,"patchType":"patch","indexFile":"{{{Prefix + Branch}}}indexFile.json",
                  "indexFileMd5":"{{{Md5(full)}}}","baseUrl":"{{{Prefix}}}other/zip/","patchConfig":[{"version":"4.9.0",
                  "size":348,"unCompressSize":9119,"indexFileMd5":"{{{Md5(patch)}}}","indexFile":"{{{Prefix + Delta}}}indexFile.json",
                  "baseUrl":"{{{Prefix + Delta}}}resources"}]}} }
                """;
            _data = new()
            {
                [GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official).IndexUrl] = Encoding.UTF8.GetBytes(index),
                [Host + Branch + "indexFile.json"] = full,
                [Host + Delta + "indexFile.json"] = patch,
                [ChangeUrl] = first,
                [AddUrl] = second,
                [OriginUrl] = Encoding.ASCII.GetBytes(New),
            };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (!url.EndsWith(".json", StringComparison.Ordinal)) Gets.Add(url);
            if (url == AddUrl) OnAddRequest?.Invoke();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_data[url]) });
        }
    }

    private readonly DirectoryInfo _area = Directory.CreateTempSubdirectory("McKuro-PGR-native-");
    public void Dispose() => _area.Delete(recursive: true);

    [Theory]
    [InlineData("normal")]
    [InlineData("inconsistent")]
    [InlineData("resume")]
    public async Task BundledEngine_AppliesZstdAndEmptySourceOrRejectsInconsistentHeader(string scenario)
    {
        var source = _area.CreateSubdirectory("旧目录 1");
        var parent = _area.CreateSubdirectory("更新副本 2");
        var scene = Path.Combine(source.CreateSubdirectory("Data").FullName, "scene.dat");
        File.WriteAllText(scene, Old);
        File.WriteAllText(Path.Combine(source.FullName, "PGR.exe"), Exe);
        var record = Path.Combine(source.FullName, "launcherDownloadConfig.json");
        const string json = """{"appId":"10012","bundles":{"default":{"version":"4.9.0","resourcePacks":["default"]}}}""";
        File.WriteAllText(record, json);
        var marker = Path.Combine(source.CreateSubdirectory("launcherDownloadConfig").FullName, "default.json");
        const string pack = """{"packName":"default","version":"4.9.0"}""";
        File.WriteAllText(marker, pack);
        var handler = new Payloads(scenario == "inconsistent");
        using var client = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(client));
        var settings = new SettingsService(_area.FullName, NullLogger<SettingsService>.Instance);
        var installer = new PunishFullInstaller(probe, new DownloadEngine(client), new UpdateInstaller(), settings);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        Task<PunishCopyPlan> Prepare() => installer.PrepareCopyAsync(GameServerType.Official, source.FullName, parent.FullName, limit.Token);
        var plan = await Prepare();
        Assert.Empty(handler.Gets);
        Assert.Empty(parent.EnumerateFileSystemInfos());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal((2, 9119L), (plan.FallbackPackages, plan.DownloadBytes));
            return;
        }
        Assert.Equal((0, 348L), (plan.FallbackPackages, plan.DownloadBytes));
        var cache = Path.Combine(parent.FullName, ".McKuro-PGR");
        if (scenario == "inconsistent")
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan, ct: limit.Token));
            Assert.False(Directory.Exists(plan.FinalRoot));
            Assert.False(File.Exists(Path.Combine(cache, "files/Data/scene.dat")));
            Assert.True(File.Exists(Path.Combine(cache, "packages/change.krpdiff.fallback")));
            var next = await Prepare();
            Assert.Equal((1, 9096L + 149), (next.FallbackPackages, next.DownloadBytes));
            Assert.Equal(ChangeUrl, Assert.Single(handler.Gets));
            await installer.InstallCopyAsync(next, ct: limit.Token);
            Assert.Equal(new[] { ChangeUrl, AddUrl, OriginUrl }, handler.Gets);
        }
        else if (scenario == "resume")
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
            handler.OnAddRequest = stop.Cancel;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => installer.InstallCopyAsync(plan, ct: stop.Token));
            Assert.True(stop.IsCancellationRequested && !limit.IsCancellationRequested);
            Assert.False(Directory.Exists(plan.FinalRoot));
            Assert.Equal(New, File.ReadAllText(Path.Combine(cache, "files/Data/scene.dat")));
            Assert.Empty(Directory.EnumerateFiles(Path.Combine(cache, "packages"), "*.fallback"));
            handler.OnAddRequest = null;
            var next = await Prepare();
            Assert.Equal((0, 149L), (next.FallbackPackages, next.DownloadBytes));
            await installer.InstallCopyAsync(next, ct: limit.Token);
            Assert.Equal(new[] { ChangeUrl, AddUrl, AddUrl }, handler.Gets);
        }
        else
        {
            await installer.InstallCopyAsync(plan, ct: limit.Token);
            Assert.Equal(new[] { ChangeUrl, AddUrl }, handler.Gets);
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(cache, "packages")));
        Assert.Equal(Encoding.ASCII.GetBytes(New), File.ReadAllBytes(Path.Combine(plan.FinalRoot, "Data/scene.dat")));
        Assert.Equal(Encoding.ASCII.GetBytes(Extra), File.ReadAllBytes(Path.Combine(plan.FinalRoot, "Extra/hello.txt")));
        Assert.Equal(Exe, File.ReadAllText(Path.Combine(plan.FinalRoot, "PGR.exe")));
        Assert.False(File.Exists(Path.Combine(plan.FinalRoot, "launcherDownloadConfig.json")));
        var result = await probe.CheckAsync(plan.Server, plan.FinalRoot, limit.Token);
        Assert.Equal((PunishVersionStatus.Current, PunishRecordSource.McKuroReceipt), (result.Status, result.RecordSource));
        Assert.Equal(Old, File.ReadAllText(scene));
        Assert.Equal(Exe, File.ReadAllText(Path.Combine(source.FullName, "PGR.exe")));
        Assert.Equal(json, File.ReadAllText(record));
        Assert.Equal(pack, File.ReadAllText(marker));
        Assert.False(Directory.Exists(Path.Combine(source.FullName, "Extra")));
    }
}
