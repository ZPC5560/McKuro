using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

/// <summary>合成 HTTP + 实际下载器、目录、版本探测器；绝不发往真实 CDN。</summary>
public sealed class PunishFullInstallerTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("McKuro-pgr-full-");
    private readonly SettingsService _settings;
    private readonly FakeCdn _cdn = new();
    private readonly HttpClient _http;
    private readonly PunishVersionProbe _probe;
    private readonly PunishFullInstaller _installer;
    private long _available = 1L << 30;
    private string Parent => Path.Combine(_root.FullName, "独立目录 1");
    private string Staged => Path.Combine(Parent, ".McKuro-PGR", "files");

    public PunishFullInstallerTests()
    {
        Directory.CreateDirectory(Parent);
        _settings = new SettingsService(_root.FullName, NullLogger<SettingsService>.Instance);
        _http = new HttpClient(_cdn);
        _probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(_http));
        _installer = new PunishFullInstaller(_probe, new DownloadEngine(_http), new UpdateInstaller(), _settings)
        {
            AvailableSpace = _ => _available,
        };
    }

    public void Dispose()
    {
        _http.Dispose();
        _root.Delete(true);
    }

    private sealed class FakeCdn : HttpMessageHandler
    {
        internal bool Changed;
        internal bool WrongFileHash;
        internal bool FailExe;
        internal TaskCompletionSource? BlockExe;
        internal readonly ConcurrentQueue<string> Files = new();
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            const string host = "https://zspms-alicdn-gamestarter.kurogame.com/";
            const string prefix = "launcher/game/G148/10003/7.0.0/";
            var url = request.RequestUri!.AbsoluteUri;
            var manifest = $$"""
                {"resource":[
                  {"dest":"PGR.exe","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"},
                  {"dest":"PGR_Data/With Space.bin","size":4,"md5":"{{(WrongFileHash ? new string('0',32) : "e2fc714c4727ee9395f324cd2e7f331f")}}",
                   "chunkInfos":[{"start":0,"end":1,"md5":"187ef4436122d1cc2f40dc2b92f0eba0"},{"start":2,"end":3,"md5":"6865aeb3a9ed28f9a79ec454b259e5d0"}]},
                  {"dest":"PGR_Data/.gitkeep","size":0,"md5":"d41d8cd98f00b204e9800998ecf8427e"}
                ]}
                """ + (Changed ? " " : "");
            var hash = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(manifest)));
            static HttpResponseMessage Ok(string value, HttpStatusCode status = HttpStatusCode.OK) =>
                new(status) { Content = new StringContent(value) };
            if (url.EndsWith("/G148/official/index.json", StringComparison.Ordinal))
                return Ok($$$"""
                    {"config":{"keyFileCheckList":["PGR.exe"]},"cdnList":[{"url":"{{{host}}}","P":1}],
                     "bundles":{"default":{"resourcePacks":["default"]}},
                     "resourcePacks":{"default":{"version":"7.0.0","size":7,"unCompressSize":7,"indexFileMd5":"{{{hash}}}",
                       "indexFile":"{{{prefix}}}index-id/default/indexFile.json","baseUrl":"{{{prefix}}}data-id/zip/",
                       "patchType":"patch","patchConfig":[{"version":"4.9.0","indexFile":"unknown.json"}]}}
                    }
                    """);
            if (url == host + prefix + "index-id/default/indexFile.json") return Ok(manifest);
            const string data = host + prefix + "data-id/zip/";
            Assert.StartsWith(data, url);
            var range = request.Headers.Range?.Ranges.Single();
            var file = url[data.Length..];
            Files.Enqueue($"{file}@{range?.From}-{range?.To}");
            if (file == "PGR.exe")
            {
                Entered.TrySetResult();
                if (BlockExe != null) await BlockExe.Task.WaitAsync(ct);
                if (FailExe) return Ok("bad");
                return range?.From == 1 ? Ok("bc", HttpStatusCode.PartialContent) : Ok("abc");
            }
            if (file == "PGR_Data/.gitkeep") return Ok("");
            Assert.Equal("PGR_Data/With%20Space.bin", file);
            return Ok(range?.From == 0 ? "ab" : "cd", HttpStatusCode.PartialContent);
        }
    }

    private Task<PunishInstallPlan> Prepare() => _installer.PrepareAsync(GameServerType.Official, Parent);

    [Fact]
    public async Task PreflightIsReadOnly_CommitPublishesVerifiedFilesAndPrivateChannelReceipt()
    {
        var plan = await Prepare();
        Assert.Empty(_cdn.Files);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
        Assert.Equal(3, plan.FileCount);
        Assert.Equal(7, plan.DownloadBytes);
        Assert.Equal(7, plan.TotalBytes);
        Assert.Equal(7 + (64L << 20) + 3 * 4096, plan.RequiredBytes);
        Assert.Equal(Path.Combine(Parent, "PGR-10012"), plan.FinalRoot);
        await _installer.InstallAsync(plan);
        Assert.Contains("PGR_Data/With%20Space.bin@0-1", _cdn.Files);
        Assert.Contains("PGR_Data/With%20Space.bin@2-3", _cdn.Files);
        Assert.False(Directory.Exists(Staged));
        Assert.Equal("abc", File.ReadAllText(Path.Combine(plan.FinalRoot, "PGR.exe")));
        Assert.Equal("abcd", File.ReadAllText(Path.Combine(plan.FinalRoot, "PGR_Data/With Space.bin")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(plan.FinalRoot, "PGR_Data/.gitkeep")));
        Assert.Equal(4, Directory.EnumerateFiles(plan.FinalRoot, "*", SearchOption.AllDirectories).Count());
        Assert.False(File.Exists(Path.Combine(plan.FinalRoot, "launcherDownloadConfig.json")));
        Assert.Empty(_settings.Current.ForGame(KuroGame.Punish).GameRootDir);
        var result = await _probe.CheckAsync(GameServerType.Official, plan.FinalRoot);
        Assert.Equal(PunishVersionStatus.Current, result.Status);
        Assert.Equal("7.0.0", result.InstalledVersion);
        Assert.Equal(PunishRecordSource.McKuroReceipt, result.RecordSource);
        _cdn.Changed = true;
        Assert.Equal(PunishVersionStatus.Unknown, (await _probe.CheckAsync(GameServerType.Official, plan.FinalRoot)).Status);
        _cdn.Changed = false;
        File.WriteAllText(Path.Combine(plan.FinalRoot, "launcherDownloadConfig.json"), "{}");
        Assert.Equal(PunishVersionStatus.Unknown, (await _probe.CheckAsync(GameServerType.Official, plan.FinalRoot)).Status);
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
    }

    [Fact]
    public async Task ChangedIndexBeforeConfirmation_RejectsEvenSameVersionWithoutCreatingCache()
    {
        var plan = await Prepare();
        _cdn.Changed = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
        Assert.Empty(_cdn.Files);
    }

    [Fact]
    public async Task RechecksSpaceAndConfiguredWavesOverlapBeforeStartingWrites()
    {
        var plan = await Prepare();
        _available = plan.RequiredBytes - 1;
        var low = await Prepare();
        Assert.False(low.HasSpace);
        await Assert.ThrowsAsync<IOException>(() => _installer.InstallAsync(low));
        await Assert.ThrowsAsync<IOException>(() => _installer.InstallAsync(plan));
        _available++;
        _settings.Current.GameRootDir = _root.FullName;
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        _settings.Current.GameRootDir = Path.Combine(Parent, "reserved");
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        Assert.Empty(_cdn.Files);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
    }

    [Fact]
    public async Task EmptySubfolderInsideGameOrAnotherChannelIsRejectedBeforeAnyPayload()
    {
        var profile = _settings.Current.ForGame(KuroGame.Punish);
        profile.ServerType = GameServerType.Tw;
        profile.GameRootDir = Parent;
        profile.ServerType = GameServerType.Official;
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        profile.ServerType = GameServerType.Tw;
        profile.GameRootDir = "";
        profile.ServerType = GameServerType.Official;
        await File.WriteAllTextAsync(Path.Combine(_root.FullName, "PGR.exe"), "fixture");
        await Assert.ThrowsAsync<InvalidDataException>(Prepare);
        Assert.Empty(_cdn.Files);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
    }

    [Fact]
    public async Task MatchingChunksDoNotReplaceWholeFileMd5BeforeCommit()
    {
        _cdn.WrongFileHash = true;
        var plan = await Prepare();
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(plan));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Staged, ".McKuro-PGR.install")));
        Assert.Equal("abcd", File.ReadAllText(Path.Combine(Staged, "PGR_Data/With Space.bin")));
        Assert.Equal(4, (await Prepare()).DownloadBytes);
    }

    [Fact]
    public async Task FailedFileKeepsGoodCache_ResumeChecksBytesAndUsesRange()
    {
        _cdn.FailExe = true;
        var plan = await Prepare();
        await Assert.ThrowsAsync<IOException>(() => _installer.InstallAsync(plan));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Staged, ".McKuro-PGR.install")));
        Assert.Equal(3, (await Prepare()).DownloadBytes);
        File.WriteAllText(Path.Combine(Staged, "PGR.exe.part"), "a");
        var resumed = await Prepare();
        Assert.Equal(3, resumed.DownloadBytes);
        Assert.Equal((64L << 20) + 4096 + 2, resumed.RequiredBytes);
        _cdn.Files.Clear();
        _cdn.FailExe = false;
        await _installer.InstallAsync(resumed);
        Assert.Equal("PGR.exe@1-", Assert.Single(_cdn.Files));
        Assert.Equal("abc", File.ReadAllText(Path.Combine(resumed.FinalRoot, "PGR.exe")));
    }

    [Fact]
    public async Task ChangedCacheCannotIncreaseConfirmedDownload_SameLengthDamageIsRechecked()
    {
        _cdn.FailExe = true;
        var plan = await Prepare();
        await Assert.ThrowsAsync<IOException>(() => _installer.InstallAsync(plan));
        var resumed = await Prepare();
        File.WriteAllText(Path.Combine(Staged, "PGR_Data/With Space.bin"), "xxxx");
        _cdn.Files.Clear();
        await Assert.ThrowsAsync<InvalidDataException>(() => _installer.InstallAsync(resumed));
        Assert.Empty(_cdn.Files);
        Assert.Equal(7, (await Prepare()).DownloadBytes);
        Assert.False(Directory.Exists(plan.FinalRoot));
    }

    [Fact]
    public async Task CancelDuringQueueing_WaitsForOpenWriterBeforeReturningToCacheOwner()
    {
        using var started = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        using var writer = new HeldWriter(started);
        using var http = new HttpClient(writer);
        var engine = new DownloadEngine(http, 1);
        // 第二项入队时才取消：第一项已打开 .part，且 handler 尚未退出。
        var files = new CancelBetweenFiles(started, cancel);
        var batch = engine.DownloadManyAsync(files, "https://cdn.invalid/", Parent, ct: cancel.Token);
        try
        {
            Assert.True(cancel.IsCancellationRequested);
            Assert.False(batch.IsCompleted);
        }
        finally
        {
            writer.Release.TrySetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => batch);
        }
        Assert.True(writer.Exited);
        using var unlocked = File.Open(Path.Combine(Parent, "one.part"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(0, unlocked.Length);
    }

    private sealed class HeldWriter(ManualResetEventSlim started) : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Exited;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            started.Set();
            await Release.Task;
            Exited = true;
            ct.ThrowIfCancellationRequested();
            return new(HttpStatusCode.OK);
        }
    }

    private sealed class CancelBetweenFiles(ManualResetEventSlim started, CancellationTokenSource cancel)
        : IReadOnlyList<GameFileEntry>
    {
        private int _reads;
        public int Count => 2;
        public GameFileEntry this[int i] => new() { Path = i == 0 ? "one" : "two", Size = 1 };
        public IEnumerator<GameFileEntry> GetEnumerator()
        {
            yield return this[0];
            if (++_reads == 2) // 第一次遍历统计总量，第二次启动下载。
            {
                if (!started.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                cancel.Cancel();
            }
            yield return this[1];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public async Task CancelledDownload_ReleasesLeaseAndNeverPublishesUntilExplicitRetry()
    {
        _cdn.BlockExe = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var plan = await Prepare();
        using var cancel = new CancellationTokenSource();
        var running = _installer.InstallAsync(plan, ct: cancel.Token);
        await _cdn.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _installer.InstallAsync(plan));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Staged, ".McKuro-PGR.install")));
        _cdn.BlockExe.SetResult();
        await _installer.InstallAsync(await Prepare());
        Assert.Equal("abc", File.ReadAllText(Path.Combine(plan.FinalRoot, "PGR.exe")));
    }
}
