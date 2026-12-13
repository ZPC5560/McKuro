using System.Net;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class GameUpdaterTests : IDisposable
{
    private const string Index = "https://example.test/Official/index.json";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "McKuro_refresh_" + Guid.NewGuid().ToString("N"));
    private readonly Handler _handler = new();
    private readonly HttpClient _http;
    private readonly GameManifestLoader _loader;
    private readonly IGameUpdater _updater;
    private readonly ResourceLevelService _levels;
    private readonly string _root;

    public GameUpdaterTests()
    {
        _root = Path.Combine(_dir, "game");
        Directory.CreateDirectory(_root);
        File.WriteAllBytes(Path.Combine(_root, GamePathResolver.ExeRootName), [1, 2, 3]);
        _http = new HttpClient(_handler);
        _loader = new GameManifestLoader(_http);
        var paths = new GamePathResolver(() => _root);
        var engine = new DownloadEngine(_http);
        static string PackUrl(GameServerType channel) => $"https://example.test/{channel}/index.json";
        _updater = new GameUpdater(_loader, engine, new UpdateInstaller(), paths, _dir,
            indexUrlProvider: _ => "https://example.test/legacy", packIndexUrlProvider: PackUrl);
        _levels = new ResourceLevelService(_loader, engine, paths, indexUrlProvider: PackUrl);
        Assert.True(_updater.TrySetInstalledVersion("1.0.0"));
    }

    [Fact]
    public async Task Navigation_SharesInFlightAndCompletedReads_WithoutChangingLevelSizes()
    {
        var refresh = new LauncherRefresh(GameServerType.Official);
        var gate = _handler.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = _updater.CheckUpdateAsync(refresh);
        var topUp = _updater.DetectOptionalResourcesMissingAsync(refresh);
        var levels = _levels.GetLevelOptionsAsync(refresh);
        gate.SetResult(true);
        Assert.Equal("2.0.0", (await check).ServerVersion);
        Assert.Null(await topUp);
        Assert.Equal(30, Assert.Single((await levels).Items).TotalBytes);
        Assert.Empty(await _levels.GetInstalledPacksAsync(refresh));
        Assert.Equal(30, Assert.Single((await _levels.GetLevelOptionsAsync(refresh)).Items).TotalBytes);
        Assert.Equal([Index, "https://example.test/common", "https://example.test/hd"], _handler.Urls);
    }

    [Fact]
    public async Task Navigation_SeparatesChannelsBundlesAndManualChecks()
    {
        var refresh = new LauncherRefresh(GameServerType.Official);
        Assert.Equal("2.0.0", (await _updater.CheckUpdateAsync(refresh)).ServerVersion);
        var other = await refresh.ManifestAsync(_loader, Index, "SD", default);
        Assert.Equal("common", Assert.Single(other!.Manifest!.Files).Path);
        Assert.Equal("3.0.0", (await _updater.CheckUpdateAsync(new LauncherRefresh(GameServerType.Global))).ServerVersion);
        _handler.Version = "4.0.0";
        Assert.Equal("4.0.0", (await _updater.CheckUpdateAsync(GameServerType.Official)).ServerVersion);
        Assert.Equal("4.0.0", (await _updater.CheckUpdateAsync(new LauncherRefresh(GameServerType.Official))).ServerVersion);
        Assert.Equal(3, _handler.Urls.Count(url => url == Index));
    }

    [Fact]
    public async Task Navigation_RetriesFailedRead_AndIsolatesCancellation()
    {
        var refresh = new LauncherRefresh(GameServerType.Official);
        _handler.Fail = true;
        Assert.Empty((await _levels.GetLevelOptionsAsync(refresh)).Items);
        _handler.Fail = false;
        var gate = _handler.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var cancel = _levels.GetLevelOptionsAsync(refresh, cts.Token);
        var keep = _levels.GetLevelOptionsAsync(refresh);
        cts.Cancel();
        gate.SetResult(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancel);
        Assert.Equal(30, Assert.Single((await keep).Items).TotalBytes);
        Assert.Equal(3, _handler.Urls.Count);
    }

    [Fact]
    public async Task Cleanup_SkipsSizeWalkOnlyWhenEmpty_FullScanStillMeasures()
    {
        var progress = new ScanProgress();
        var empty = await _updater.ScanResidueForCleanupAsync(progress: progress);
        Assert.False(empty.Report.HasResidue);
        Assert.Empty(progress.Visited);
        Assert.Equal(3, (await _updater.ScanResidueAsync()).ActualBytes);

        var backup = Directory.CreateDirectory(Path.Combine(_root, UpdateInstaller.BackupDirName));
        using (var file = File.Create(Path.Combine(backup.FullName, "old")))
        {
            file.SetLength(ResidueScanner.MinSizeBytes);
        }
        var cleanup = await _updater.ScanResidueForCleanupAsync(progress: progress);
        Assert.Equal(ResidueScanner.MinSizeBytes, cleanup.Report.ReclaimBytes);
        Assert.Equal(3 + ResidueScanner.MinSizeBytes, cleanup.ActualBytes);
        Assert.NotEmpty(progress.Visited);
    }

    private sealed class ScanProgress : IProgress<ResidueScanProgress>
    {
        public List<string> Visited { get; } = [];
        public void Report(ResidueScanProgress value) => Visited.Add(value.CurrentPath);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        public TaskCompletionSource<bool>? Gate { get; set; }
        public bool Fail { get; set; }
        public string Version { get; set; } = "2.0.0";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            lock (Urls) Urls.Add(uri.AbsoluteUri);
            if (Fail || uri.AbsolutePath == "/legacy") return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (Gate is { } gate) await gate.Task.WaitAsync(cancellationToken);
            var version = uri.AbsolutePath == "/Global/index.json" ? "3.0.0" : Version;
            var body = uri.AbsolutePath switch
            {
                "/common" or "/hd" => $$"""{ "resource": [ { "dest": "{{uri.AbsolutePath[1..]}}", "size": 1 } ] }""",
                _ => $$"""
                    {
                      "cdnList": [ { "url": "https://example.test/", "P": 1 } ],
                      "bundles": { "HD": { "resourcePacks": [ "common", "hd" ] } },
                      "resourcePacks": {
                        "common": { "version": "{{version}}", "indexFile": "common", "size": 10 },
                        "hd": { "version": "{{version}}", "indexFile": "hd", "size": 20 }
                      }
                    }
                    """,
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_dir, recursive: true);
    }
}
