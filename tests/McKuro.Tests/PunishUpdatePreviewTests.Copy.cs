using System.Collections.Concurrent;
using System.Net;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

public sealed partial class PunishUpdatePreviewTests
{
    private string Parent => Path.Combine(_temp.FullName, "独立副本");
    private string Cache => Path.Combine(Parent, ".McKuro-PGR");
    private string Files => Path.Combine(Cache, "files");
    private string Packages => Path.Combine(Cache, "packages");
    private const string Origin = Cdn + "launcher/game/G148/10003/7.0.0/other/zip/";
    private const string Delta = Cdn + Old + "resources/";
    private readonly ConcurrentQueue<string> _requested = new();
    private long _available = long.MaxValue;

    // 元数据和下载分开，预检一旦请求任何载荷即失败。真实下载器与临时目录，不启动游戏。
    private sealed class ContentHandler(ConcurrentQueue<string> requests, Action? onFirstPackage = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            var from = request.Headers.Range?.Ranges.Single().From;
            requests.Enqueue(url + (from is null ? "" : "@" + from));
            if (url == Delta + Package(0)) onFirstPackage?.Invoke();
            var content = url switch
            {
                Origin + "Data/game" => "next",
                Origin + "repair" => "fixed",
                Origin + "Data/add" => "added",
                Origin + "PGR.exe" => "NEW",
                _ when url == Delta + Package(0) => "p",
                _ when url == Delta + Package(1) => "pp",
                _ => throw new InvalidOperationException(url),
            };
            return Task.FromResult(new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            {
                Content = new StringContent(content[(int)(from ?? 0)..]),
            });
        }
    }

    private PunishFullInstaller Installer(HttpClient http, Func<string, string, string, CancellationToken, Task<bool>>? apply)
    {
        Directory.CreateDirectory(Parent);
        var settings = new SettingsService(_temp.FullName, NullLogger<SettingsService>.Instance);
        return new(_probe, new DownloadEngine(http), new UpdateInstaller(), settings)
        {
            AvailableSpace = _ => _available,
            ApplyGroup = apply,
        };
    }

    private static Task<bool> Generate(string input, string package, string output, CancellationToken ct)
    {
        if (Path.GetFileName(package) == Package(0))
        {
            var source = Assert.Single(Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories));
            Assert.Equal("old", File.ReadAllText(source));
            File.WriteAllText(source, "simulated engine edit");
            File.WriteAllText(Path.Combine(output, "PGR.exe"), "NEW");
        }
        else
        {
            Assert.Equal(Package(1), Path.GetFileName(package));
            Assert.Empty(Directory.EnumerateFileSystemEntries(input));
            Directory.CreateDirectory(Path.Combine(output, "Data"));
            File.WriteAllText(Path.Combine(output, "Data/add"), "added");
        }
        return Task.FromResult(true);
    }

    private Task<PunishCopyPlan> Prepare(PunishFullInstaller installer) =>
        installer.PrepareCopyAsync(GameServerType.Official, _root, Parent);

    [Fact]
    public async Task Copy_SameVersionDifferentRecord_RequiresFreshConfirmationBeforeWriting()
    {
        UseReceipt();
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, Generate);
        var first = await Prepare(installer);
        Assert.Equal(PunishRecordSource.McKuroReceipt, first.RecordSource);
        SetVersion();
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(first));
        Assert.Empty(_requested);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
        Assert.Equal(before, Snapshot());
        var second = await Prepare(installer);
        Assert.Equal(first.InstalledVersion, second.InstalledVersion);
        Assert.Equal(PunishRecordSource.OfficialBundleAndPack, second.RecordSource);
        await installer.InstallCopyAsync(second);
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(second.FinalRoot, "PGR.exe")));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task Copy_OfficialMoveStartsAfterFirstGroup_StopsAndResumesFromVerifiedOutput()
    {
        const string moving = """{"appId":"10012","packStates":{"default":{"isMoving":true}}}""";
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, (input, package, output, ct) =>
        {
            if (Path.GetFileName(package) == Package(0)) SetDownloadState(moving);
            return Generate(input, package, output, ct);
        });
        var plan = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan));
        Assert.Equal(Delta + Package(0), Assert.Single(_requested));
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(Files, "PGR.exe")));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.Empty(Directory.EnumerateFiles(Packages, "*.fallback"));
        Assert.Equal(moving, File.ReadAllText(At(DownloadState)));
        Assert.Equal("old", File.ReadAllText(At("PGR.exe")));

        File.Delete(At(DownloadState)); // 模拟官方流程收尾。
        _requested.Clear();
        var next = await Prepare(installer);
        Assert.Equal((0, 11L), (next.FallbackPackages, next.DownloadBytes));
        await installer.InstallCopyAsync(next);
        Assert.Equal(new[] { Delta + Package(1), Origin + "Data/game", Origin + "repair" }.Order(), _requested.Order());
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(next.FinalRoot, "PGR.exe")));
    }

    [Fact]
    public async Task Copy_MoveDuringDownload_KeepsVerifiedPackageWithoutRunningEngine()
    {
        using var http = new HttpClient(new ContentHandler(_requested, () => SetDownloadState("""{"appId":"10012","state":"moving"}""")));
        var applied = false;
        var installer = Installer(http, (input, package, output, ct) =>
        {
            applied = true;
            return Generate(input, package, output, ct);
        });
        var plan = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan));
        Assert.False(applied);
        Assert.Equal(Delta + Package(0), Assert.Single(_requested));
        Assert.Equal("p", File.ReadAllText(Path.Combine(Packages, Package(0))));
        Assert.False(Directory.Exists(plan.FinalRoot));
        File.Delete(At(DownloadState));
        var next = await Prepare(installer);
        Assert.Equal((0, 11L), (next.FallbackPackages, next.DownloadBytes));
        await installer.InstallCopyAsync(next);
        Assert.True(applied);
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(next.FinalRoot, "PGR.exe")));
    }

    [Fact]
    public async Task Copy_RepairDuringEngineFailure_DoesNotMarkGoodPackageForFallback()
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, (_, _, _, _) =>
        {
            SetDownloadState("""{"appId":"10012","state":"repairing"}""");
            return Task.FromResult(false);
        });
        var plan = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan));
        Assert.Equal(Delta + Package(0), Assert.Single(_requested));
        Assert.Equal(Package(0), Path.GetFileName(Assert.Single(Directory.EnumerateFiles(Packages))));
        Assert.False(Directory.Exists(plan.FinalRoot));
        File.Delete(At(DownloadState));
        var next = await Prepare(Installer(http, Generate));
        Assert.Equal((0, 11L), (next.FallbackPackages, next.DownloadBytes));
    }

    [Fact]
    public async Task Copy_ConfirmedGroupsAndLooseRepairs_PublishOnlyVerifiedReleaseWithoutEditingSource()
    {
        var before = Snapshot();
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, Generate);
        var plan = await Prepare(installer);
        Assert.Equal(12, plan.DownloadBytes);
        Assert.Equal((64L << 20) + 9 * 4096 + 27 + 1 + 3, plan.RequiredBytes); // 新版 + max(首包 1 + 输入 3, 次包 2)
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
        Assert.Empty(_requested);
        await installer.InstallCopyAsync(plan);
        Assert.Equal(before, Snapshot());
        Assert.Equal(new[] { Delta + Package(0), Delta + Package(1), Origin + "Data/game", Origin + "repair" }.Order(), _requested.Order());
        Assert.Empty(Directory.EnumerateFileSystemEntries(Packages));
        Assert.False(Directory.Exists(Files));
        Assert.Equal("PGR-10012", Path.GetFileName(plan.FinalRoot));
        Assert.Equal(8, Directory.GetFiles(plan.FinalRoot, "*", SearchOption.AllDirectories).Length);
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(plan.FinalRoot, "PGR.exe")));
        Assert.Equal("added", File.ReadAllText(Path.Combine(plan.FinalRoot, "Data/add")));
        Assert.Equal("next", File.ReadAllText(Path.Combine(plan.FinalRoot, "Data/game")));
        Assert.Equal("ok", File.ReadAllText(Path.Combine(plan.FinalRoot, "Data/ready")));
        Assert.Equal("done", File.ReadAllText(Path.Combine(plan.FinalRoot, "Data/done")));
        Assert.Equal("fixed", File.ReadAllText(Path.Combine(plan.FinalRoot, "repair")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(plan.FinalRoot, "keep")));
        Assert.Equal(PunishVersionStatus.Current, (await _probe.CheckAsync(plan.Server, plan.FinalRoot)).Status);
        Assert.Equal(PunishVersionStatus.UpdateAvailable, (await _probe.CheckAsync(plan.Server, _root)).Status);
        File.WriteAllText(Path.Combine(plan.FinalRoot, "keep"), "edit");
        Assert.Equal(before, Snapshot()); // 复用文件不能是硬链接
    }

    [Fact]
    public async Task Copy_BadSecondGroup_RequiresNewBudgetAndReusesFirstGroup()
    {
        var before = Snapshot();
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, async (input, package, output, ct) =>
        {
            await Generate(input, package, output, ct);
            if (Path.GetFileName(package) == Package(1)) File.WriteAllText(Path.Combine(output, "Data/add"), "wrong");
            return true;
        });
        var first = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(first));
        Assert.False(Directory.Exists(first.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Files, "Data/add")));
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(Files, "PGR.exe")));
        Assert.True(File.Exists(Path.Combine(Packages, Package(1) + ".fallback")));
        Assert.Equal(2, _requested.Count);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(first));
        var second = await Prepare(installer);
        Assert.Equal((1, 14L), (second.FallbackPackages, second.DownloadBytes));
        Assert.Equal(2, _requested.Count);
        _requested.Clear();
        await installer.InstallCopyAsync(second);
        Assert.Equal(new[] { Origin + "Data/add", Origin + "Data/game", Origin + "repair" }.Order(), _requested.Order());
        Assert.Equal("added", File.ReadAllText(Path.Combine(second.FinalRoot, "Data/add")));
        Assert.Empty(Directory.GetFiles(Packages));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task Copy_CanceledEngine_RechecksBothPackagesAndResumesOnlyMissingRange()
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        using var stop = new CancellationTokenSource();
        var installer = Installer(http, (_, _, _, _) => { stop.Cancel(); return Task.FromResult(false); });
        var plan = await Prepare(installer);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => installer.InstallCopyAsync(plan, ct: stop.Token));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.Equal(Package(0), Path.GetFileName(Assert.Single(Directory.GetFiles(Packages))));
        Assert.Equal(Delta + Package(0), Assert.Single(_requested)); // 未经应用验证不预取下一包
        _requested.Clear();
        // 第一个包仍可用，第二个包同长损坏，只有第一个字节能从 .part 续传。
        File.WriteAllText(Path.Combine(Packages, Package(1)), "xx");
        Put("unrelated", "p");
        File.CreateHardLink(Path.Combine(Packages, Package(1) + ".part"), At("unrelated"));
        installer = Installer(http, Generate);
        var next = await Prepare(installer);
        Assert.Equal((0, 11L), (next.FallbackPackages, next.DownloadBytes));
        await installer.InstallCopyAsync(next);
        Assert.Equal(new[] { Delta + Package(1) + "@1", Origin + "repair", Origin + "Data/game" }.Order(), _requested.Order());
        Assert.Equal("added", File.ReadAllText(Path.Combine(next.FinalRoot, "Data/add")));
        Assert.Equal("p", File.ReadAllText(At("unrelated")));
    }

    [Fact]
    public async Task Copy_MissingEngine_PreflightsOnlyOriginalsAndEnforcesSpaceAtConfirmation()
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, null);
        var first = await Prepare(installer);
        Assert.Equal((2, 17L), (first.FallbackPackages, first.DownloadBytes));
        _available = first.RequiredBytes - 1;
        var low = await Prepare(installer);
        Assert.False(low.HasSpace);
        await Assert.ThrowsAsync<IOException>(() => installer.InstallCopyAsync(low));
        await Assert.ThrowsAsync<IOException>(() => installer.InstallCopyAsync(first));
        Assert.Empty(_requested);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
        _available++;
        await installer.InstallCopyAsync(first);
        Assert.Equal(new[] { Origin + "PGR.exe", Origin + "Data/add", Origin + "Data/game", Origin + "repair" }.Order(), _requested.Order());
    }

    [Theory]
    [InlineData("patch")]
    [InlineData("source")]
    [InlineData("identity")]
    [InlineData("moving")]
    [InlineData("occupied")]
    public async Task Copy_ChangedAfterReview_StopsBeforePackageDownload(string change)
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, Generate);
        var plan = await Prepare(installer);
        switch (change)
        {
            case "patch":
                _handler.PatchBody += " ";
                _handler.Source["indexFileMd5"] = Md5(_handler.PatchBody);
                break;
            case "source": Put("PGR.exe", "bad"); break;
            case "identity": SetVersion(appId: "10000"); break;
            case "moving": SetDownloadState("""{"appId":"10012","state":"moving"}"""); break;
            case "occupied": File.WriteAllText(Path.Combine(Parent, "mine"), "unchanged"); break;
        }
        var before = Snapshot();
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan));
        Assert.Empty(_requested);
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.Equal(before, Snapshot());
        if (change == "moving") Assert.Empty(Directory.EnumerateFileSystemEntries(Parent));
        if (change == "occupied") Assert.Equal("unchanged", File.ReadAllText(Path.Combine(Parent, "mine")));
    }

    [Fact]
    public async Task Copy_CheaperButDifferentOriginalRequiresFreshConsent()
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, Generate);
        var first = await Prepare(installer);
        Put("repair", "fixed");
        Put("keep", "lost");
        // 5 B 的 repair 变成 4 B 的 keep，不能仅比较总量后悄悄改为另一项。
        var second = await Prepare(installer);
        Assert.Equal((12L, 11L), (first.DownloadBytes, second.DownloadBytes));
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(first));
        Assert.False(Directory.Exists(first.FinalRoot));
        Assert.Empty(_requested);
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("same-length")]
    public async Task Copy_ChangesWhileApplying_PreventReceiptAndPublication(string change)
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, async (input, package, output, ct) =>
        {
            if (Path.GetFileName(package) == Package(1))
            {
                if (change == "identity") SetVersion("7.0.0");
                else File.WriteAllText(Path.Combine(Files, "PGR.exe"), "bad");
            }
            return await Generate(input, package, output, ct);
        });
        var plan = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Files, ".McKuro-PGR.install")));
        Assert.Equal("added", File.ReadAllText(Path.Combine(Files, "Data/add")));
        Assert.Equal(change == "identity" ? "NEW" : "bad", File.ReadAllText(Path.Combine(Files, "PGR.exe")));
    }

    private sealed class FinalVerification(Action change) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            if (value.FileIndex == value.FileTotal && value.StagePercent == 100 && value.BytesTotal == 0) change();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Copy_InterruptedAfterVerification_ReusesOutputsWithoutPublishingParts(bool repairing)
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, Generate);
        var progress = new FinalVerification(() =>
        {
            // 排除旧目录与缓存扫描；仅在全部文件到齐后的最后一次校验中改变来源。
            if (!File.Exists(Path.Combine(Files, "repair"))) return;
            if (repairing) SetDownloadState("""{"appId":"10012","state":"repairing"}""");
            else SetVersion("7.0.0");
        });
        var plan = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(plan, progress));
        Assert.False(Directory.Exists(plan.FinalRoot));
        Assert.False(File.Exists(Path.Combine(Files, ".McKuro-PGR.install")));
        Assert.Equal("fixed", File.ReadAllText(Path.Combine(Files, "repair")));
        if (repairing) File.Delete(At(DownloadState));
        else SetVersion();
        _requested.Clear();
        File.WriteAllText(Path.Combine(Files, "PGR.exe.part"), "stale");
        var next = await Prepare(installer);
        Assert.Equal(0, next.DownloadBytes);
        await installer.InstallCopyAsync(next);
        Assert.Empty(_requested);
        Assert.False(File.Exists(Path.Combine(next.FinalRoot, "PGR.exe.part")));
        Assert.Equal("NEW", File.ReadAllText(Path.Combine(next.FinalRoot, "PGR.exe")));
    }

    [Fact]
    public async Task Copy_CacheRejectsDifferentSourceAndFullInstall_EvenWithIdenticalVersion()
    {
        using var http = new HttpClient(new ContentHandler(_requested));
        var installer = Installer(http, (_, _, _, _) => Task.FromResult(false));
        var first = await Prepare(installer);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallCopyAsync(first));
        _requested.Clear();
        var other = _temp.CreateSubdirectory("second").FullName;
        File.Copy(At("PGR.exe"), Path.Combine(other, "PGR.exe"));
        File.Copy(At(Record), Path.Combine(other, Record));
        Directory.CreateDirectory(Path.Combine(other, "launcherDownloadConfig"));
        File.Copy(At(Marker), Path.Combine(other, Marker));
        Assert.Equal(PunishVersionStatus.UpdateAvailable, (await _probe.CheckAsync(first.Server, other)).Status);
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.PrepareCopyAsync(first.Server, other, Parent));
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.PrepareAsync(first.Server, Parent));
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.PrepareCopyAsync(first.Server, _root, At("Data")));
        Assert.Empty(_requested);
        Assert.Equal("p", File.ReadAllText(Path.Combine(Packages, Package(0))));
    }
}
