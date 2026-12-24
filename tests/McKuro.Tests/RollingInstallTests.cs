using System.Net;
using System.Security.Cryptography;
using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class RollingInstallTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mckuro-roll-").FullName;
    private readonly PatchInstaller _installer = new(new UpdateInstaller());
    private readonly GamePatchPlan _plan = new();
    private readonly PatchSession _session = new();
    private string FileAt(string name) => Path.Combine(_root, name);
    private string Stage => FileAt("stage");
    private static string Hash(string content) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(content)));

    public void Dispose() => Directory.Delete(_root, true);

    private GamePatchGroup Add(string source, string target, string output)
    {
        Directory.CreateDirectory(Stage);
        var file = new GameFileEntry { Path = target + ".krpdiff", Size = 3, Md5 = Hash("pkg"), Url = "https://test.invalid/" + target };
        File.WriteAllText(Path.Combine(Stage, file.Path), "pkg");
        var group = new GamePatchGroup { Package = file };
        group.SourceFiles.Add(new GamePatchEntry { Path = source, Size = 999 }); // 不可按声明抵扣空间
        group.DestinationFiles.Add(new GamePatchEntry { Path = target, Size = output.Length, Md5 = Hash(output) });
        _plan.DiffGroups.Add(group);
        return group;
    }

    private Task<PatchInstallResult> RunAsync(Action<string, string> apply, Action commit, CancellationToken ct = default,
        PatchSession? session = null) => _installer.InstallGroupsAsync(InstallSpace.Batches(_root, _plan.DiffGroups),
            Stage, _root, null, commit, session ?? _session, (path, output, _) =>
            {
                apply(Path.GetFileNameWithoutExtension(path), output);
                return Task.FromResult(PatchInstallResult.Succeeded(0));
            }, ct);

    [Fact]
    public async Task IndependentGroupsReleaseOldBytesBeforeNextOutput()
    {
        File.WriteAllText(FileAt("a"), "12345678");
        File.WriteAllText(FileAt("b"), "1234");
        Add("b", "b", "123456789");
        Add("a", "a", "new");
        var batches = InstallSpace.Batches(_root, _plan.DiffGroups);
        Assert.Equal(4, InstallSpace.PatchPeak(_plan, batches)); // max(3, 3-8+9)
        var calls = new List<string>();
        var result = await RunAsync((name, output) =>
        {
            calls.Add(name);
            if (name == "b") Assert.Equal("new", File.ReadAllText(FileAt("a")));
            File.WriteAllText(Path.Combine(output, name), name == "a" ? "new" : "123456789");
        }, () => { });
        Assert.True(result.Success, result.Message);
        Assert.Equal(new[] { "a", "b" }, calls);
        Assert.Equal("123456789", File.ReadAllText(FileAt("b")));
        Assert.False(Directory.Exists(FileAt(UpdateInstaller.BackupDirName)));
        var target = new GameFileEntry { Path = "a", Size = 3, Md5 = Hash("new") };
        Assert.True(_session.Matches(FileAt("a"), target));
        target.Md5 = Hash("bad");
        Assert.False(_session.Matches(FileAt("a"), target));
        target.Md5 = Hash("new");
        File.SetLastWriteTimeUtc(FileAt("a"), DateTime.UnixEpoch);
        Assert.False(_session.Matches(FileAt("a"), target));
    }

    [Fact]
    public async Task LinkedGroupsKeepInputsUntilAllOutputsVerify()
    {
        File.WriteAllText(FileAt("a"), "old");
        Add("a", "a", "new");
        Add("a", "b", "two");
        var batches = InstallSpace.Batches(_root, _plan.DiffGroups);
        Assert.Equal(3, Assert.Single(batches).Reclaimed);
        Assert.Equal(6, InstallSpace.PatchPeak(_plan, batches));
        var commits = 0;
        var result = await RunAsync((name, output) =>
        {
            Assert.Equal("old", File.ReadAllText(FileAt("a")));
            File.WriteAllText(Path.Combine(output, name), name == "a" ? "new" : "bad");
        }, () => commits++);
        Assert.False(result.Success);
        Assert.Contains("目标校验失败", result.Message);
        Assert.Equal(0, commits);
        Assert.Equal("old", File.ReadAllText(FileAt("a")));
        Assert.False(File.Exists(FileAt("b")));
        Assert.Empty(Directory.GetFileSystemEntries(FileAt(GamePathResolver.PatchTempDirName)));
    }

    [Fact]
    public async Task LaterFailurePreservesCommittedBatchAndUnchangedNextInput()
    {
        File.WriteAllText(FileAt("old"), "old");
        File.WriteAllText(FileAt("b"), "two");
        Add("old", "a", "new");
        Add("b", "b", "later");
        var commits = 0;
        var result = await RunAsync((name, output) =>
        {
            File.WriteAllText(Path.Combine(output, name), name == "a" ? "new" : "wrong");
        }, () => commits++);
        Assert.False(result.Success);
        Assert.Equal(1, commits);
        Assert.False(File.Exists(FileAt("old")));
        Assert.Equal("new", File.ReadAllText(FileAt("a")));
        Assert.Equal("two", File.ReadAllText(FileAt("b")));
        Assert.Empty(Directory.GetFileSystemEntries(FileAt(GamePathResolver.PatchTempDirName)));
    }

    [Fact]
    public void MissingOutputListCannotReleaseOldInput()
    {
        File.WriteAllText(FileAt("old"), "source");
        Add("old", "a", "new").DestinationFiles.Clear();
        Assert.Throws<InvalidDataException>(() => InstallSpace.Batches(_root, _plan.DiffGroups));
        Assert.Equal("source", File.ReadAllText(FileAt("old")));
    }

    [Fact]
    public async Task CancellationBeforeCommitLeavesOldFileAndCleansOutput()
    {
        File.WriteAllText(FileAt("a"), "old");
        Add("a", "a", "new");
        using var cancel = new CancellationTokenSource();
        var commits = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync((name, output) =>
        {
            File.WriteAllText(Path.Combine(output, name), "new");
            cancel.Cancel();
        }, () => commits++, cancel.Token));
        Assert.Equal(0, commits);
        Assert.Equal("old", File.ReadAllText(FileAt("a")));
        Assert.Empty(Directory.GetFileSystemEntries(FileAt(GamePathResolver.PatchTempDirName)));
    }

    [Fact]
    public async Task FirstGroupStartsBeforeLaterCorruptPackageIsRepaired()
    {
        var first = Add("a", "a", "one");
        var later = Add("b", "b", "two");
        File.WriteAllText(Path.Combine(Stage, later.Package.Path), "bad");
        var cdn = new FakePatchCdn();
        using var http = new HttpClient(cdn);
        var session = new PatchSession { Downloader = new DownloadEngine(http) };
        session.Deferred.UnionWith([first.Package, later.Package]);
        var result = await RunAsync((name, output) =>
        {
            if (name == "a") Assert.Empty(cdn.Requests);
            Assert.Equal("pkg", File.ReadAllText(Path.Combine(Stage, name + ".krpdiff")));
            File.WriteAllText(Path.Combine(output, name), name == "a" ? "one" : "two");
        }, () => { }, session: session);
        Assert.True(result.Success, result.Message);
        Assert.Equal("/b", Assert.Single(cdn.Requests));
        Assert.Equal("two", File.ReadAllText(FileAt("b")));
    }

    [Fact]
    public async Task PreflightRejectsCumulativeGrowthBeforeFirstWrite()
    {
        var size = InstallSpace.Available(_root) / 2 + 1024L * 1024 * 1024;
        foreach (var name in new[] { "a", "b" })
        {
            var group = Add(name, name, "any");
            group.DestinationFiles[0] = new GamePatchEntry { Path = name, Size = size };
        }
        var writes = 0;
        var result = await _installer.InstallAsync(_plan, Stage, _root, [], onGameFolderModified: () => writes++);
        Assert.False(result.Success);
        Assert.True(result.StopWithoutFallback);
        Assert.Contains("还差", result.Message);
        Assert.False(result.GameFolderModified);
        Assert.Equal(0, writes);
        Assert.False(Directory.Exists(FileAt(GamePathResolver.PatchTempDirName)));
    }

    [Fact]
    public void StreamingCountsPartOnceAndOrdersReplacementsBeforeGrowth()
    {
        File.WriteAllText(FileAt("old"), "12345678");
        File.WriteAllText(FileAt("old.part"), "1234");
        var files = new List<GameFileEntry> { new() { Path = "new", Size = 9 }, new() { Path = "old", Size = 8 } };
        Assert.Equal((13L, false), InstallSpace.PlanStreaming(_root, files, 13));
        Assert.Equal((5L, true), InstallSpace.PlanStreaming(_root, files, 5));
        Assert.Equal("old", files[0].Path);
        Assert.Null(InstallSpace.Describe(5, 5));
        Assert.Contains("还差 1 B", InstallSpace.Describe(5, 4));
    }

    [Fact]
    public async Task StagedAndStreamedReplacementDoNotRetainBackup()
    {
        Directory.CreateDirectory(Stage);
        File.WriteAllText(FileAt("a"), "old");
        File.WriteAllText(Path.Combine(Stage, "a"), "new");
        var entry = new GameFileEntry { Path = "a", Size = 3, Md5 = Hash("new"), Url = "https://test.invalid/a" };
        var result = await _installer.InstallAsync(_plan, Stage, _root, [entry]);
        Assert.True(result.Success, result.Message);
        Assert.Equal("new", File.ReadAllText(FileAt("a")));
        Assert.False(Directory.Exists(FileAt(UpdateInstaller.BackupDirName)));
        using var http = new HttpClient(new FakePatchCdn());
        entry.Md5 = Hash("pkg");
        var downloaded = await new DownloadEngine(http).DownloadManyAsync([entry], "", _root, streamingGameRoot: _root, serial: true);
        Assert.Empty(downloaded.Failures);
        Assert.Equal("pkg", File.ReadAllText(FileAt("a")));
        Assert.False(Directory.Exists(FileAt(UpdateInstaller.BackupDirName)));
    }

    private sealed class FakePatchCdn : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("pkg") });
        }
    }
}
