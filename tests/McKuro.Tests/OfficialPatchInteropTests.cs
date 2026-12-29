using System.Collections.Concurrent;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class OfficialPatchInteropTests : IDisposable
{
    private const GameServerType Server = GameServerType.Official;
    private const string Index = "https://test.invalid/index.json";
    private const string State = "launcherDownload/launcherDownloadConfig.json";
    private const string Installed = "launcherDownloadConfig.json";
    private const string Common = "launcherDownload/common/4.0.0/Client/a.pak";
    private const string Hd = "launcherDownload/hd/4.0.0/Client/b.pak";
    private const string Optional = "launcherDownload/hd/4.0.0/Client/Saved/Resources/c.pak";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"McKuro-interop-{Guid.NewGuid():N}");
    private readonly FakeCdn _cdn = new();
    private readonly HttpClient _http;
    private readonly GameUpdater _updater;
    private string Game(string path) => Path.Combine(_dir, "game", path);

    public OfficialPatchInteropTests()
    {
        _http = new HttpClient(_cdn);
        Put(GamePathResolver.ExeRootName, "root");
        Put(GamePathResolver.ExeClientRelative, "game");
        Put(Installed, """{"appId":"10003","state":"","bundles":{"HD":{"version":"3.8.0","resourcePacks":["common","hd"]},"SD":{"version":"3.7.1"}}}""");
        foreach (var name in new[] { "common", "hd" })
        {
            Put($"launcherDownloadConfig/{name}.json", JsonSerializer.Serialize(new { packName = name, version = "3.8.0" }));
        }
        _updater = NewUpdater();
        _cdn.Serve(released: false);
    }

    public void Dispose()
    {
        _http.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private void Put(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Game(path))!);
        File.WriteAllText(Game(path), contents);
    }

    private JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(Game(path)))!;

    private GameUpdater NewUpdater(McKuro.Core.Services.Settings.ISettingsService? settings = null) => new(new GameManifestLoader(_http), new DownloadEngine(_http, maxConcurrency: 2),
        new UpdateInstaller(), new GamePathResolver(() => Game("")), Path.Combine(_dir, "data"),
        settings: settings, indexUrlProvider: _ => Index, packIndexUrlProvider: _ => Index);

    private void SeedOfficial(bool full = true)
    {
        // 独立构造官方格式,不调用被测的状态写入器,不创建 McKuro 元数据。
        Put(State, """
            {"appId":"10003","version":"4.0.0","isPreDownload":true,"state":"download_completed",
             "packStates":{"common":{"version":"4.0.0","cacheDirName":"4.0.0"},"hd":{"version":"4.0.0","cacheDirName":"4.0.0"}},
             "bundleStates":{"HD":{"isPreDownload":true,"isPreDownloadComplete":true,"state":"download_completed"}}}
            """);
        Put(Common, "aaa");
        Put(Hd, "bbb");
        if (full)
        {
            Put(Optional, "ccc");
        }
    }

    [Fact]
    public async Task PreloadPublishesOfficialLayoutOnlyAfterSuccess()
    {
        Put(State, """{"appId":"10003","bundleStates":{"SD":{"state":"paused"}},"extra":42}""");
        var check = await _updater.CheckUpdateAsync(Server);
        Assert.True(check.HasPredownload);
        _cdn.Responses.Remove("/patch/hd/Client/b.pak");
        Assert.False((await _updater.PreDownloadAsync(Server)).Success);
        Assert.False(Read(State)["bundleStates"]!["HD"]!["isPreDownloadComplete"]!.GetValue<bool>());
        Assert.True((await _updater.CheckUpdateAsync(Server)).HasPredownload);
        _cdn.Serve(released: false);
        _cdn.Payloads.Clear();
        var result = await _updater.PreDownloadAsync(Server);
        Assert.True(result.Success, result.Message);
        Assert.Equal("/patch/hd/Client/b.pak", Assert.Single(_cdn.Payloads));
        Assert.Equal("aaa", File.ReadAllText(Game(Common)));
        Assert.Equal("bbb", File.ReadAllText(Game(Hd)));
        Assert.Equal("ccc", File.ReadAllText(Game(Optional)));
        var usage = GameResourceScanner.Scan(Game(""));
        var cached = Assert.Single(usage.PredownloadDirs);
        Assert.Equal("4.0.0", cached.Name);
        Assert.Equal(9, cached.Bytes);
        Assert.Equal(3, cached.FileCount);
        Assert.Equal(_cdn.Responses["/hd.json"], File.ReadAllText(Game("launcherDownload/hd/4.0.0/gameResources.json")));
        var state = Read(State);
        Assert.Equal("10003", state["appId"]!.GetValue<string>());
        Assert.Equal("download_completed", state["state"]!.GetValue<string>());
        Assert.True(state["isPreDownload"]!.GetValue<bool>());
        Assert.True(state["bundleStates"]!["HD"]!["isPreDownloadComplete"]!.GetValue<bool>());
        Assert.Equal("paused", state["bundleStates"]!["SD"]!["state"]!.GetValue<string>());
        Assert.Equal(42, state["extra"]!.GetValue<int>());
        foreach (var name in new[] { "common", "hd" })
        {
            Assert.Equal("4.0.0", state["packStates"]![name]!["version"]!.GetValue<string>());
            Assert.Equal("4.0.0", state["packStates"]![name]!["cacheDirName"]!.GetValue<string>());
            Assert.Equal("3.8.0", Read($"launcherDownloadConfig/{name}.json")["version"]!.GetValue<string>());
        }
        Assert.Equal("3.8.0", Read(Installed)["bundles"]!["HD"]!["version"]!.GetValue<string>());
        Assert.False(File.Exists(Game("Client/a.pak")));
        Assert.False((await _updater.CheckUpdateAsync(Server)).HasPredownload);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfficialPreloadInstallsWithoutPayloadRequests(bool full)
    {
        SeedOfficial(full);
        var check = await _updater.CheckUpdateAsync(Server);
        Assert.True(check.PredownloadCompleted);
        Assert.Equal(full ? PredownloadSpec.Full : PredownloadSpec.Minimal, check.CompletedSpec);
        Assert.Equal(full ? 90L : 87L, check.PredownloadInfo!.InstalledSize.For(check.CompletedSpec));
        Assert.False(check.HasPredownload);
        Assert.False(check.HasUpdate);
        Assert.Equal("3.8.0", check.InstalledVersion);
        _cdn.Serve(released: true);
        Assert.True((await _updater.CheckUpdateAsync(Server)).HasUpdate);
        Assert.Null(await _updater.GetUpdateSpecOptionsAsync(Server));
        var result = await _updater.InstallAsync(Server);
        Assert.True(result.Success, result.Message);
        Assert.Empty(_cdn.Payloads);
        Assert.Equal("aaa", File.ReadAllText(Game("Client/a.pak")));
        Assert.Equal("bbb", File.ReadAllText(Game("Client/b.pak")));
        Assert.Equal(full, File.Exists(Game("Client/Saved/Resources/c.pak")));
        Assert.False(File.Exists(Game(State)));
        var bundles = Read(Installed)["bundles"]!;
        Assert.Equal("4.0.0", bundles["HD"]!["version"]!.GetValue<string>());
        Assert.Equal("3.7.1", bundles["SD"]!["version"]!.GetValue<string>());
        Assert.Equal(new[] { "common", "hd" }, bundles["HD"]!["resourcePacks"]!.Deserialize<string[]>());
        Assert.Equal("4.0.0", Read("launcherDownloadConfig/common.json")["version"]!.GetValue<string>());
        Assert.Equal("4.0.0", Read("launcherDownloadConfig/hd.json")["version"]!.GetValue<string>());
        Assert.False((await _updater.CheckUpdateAsync(Server)).HasUpdate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReleasedUpdateOnlySkipsChoiceForCompleteUnmarkedCache(bool full)
    {
        SeedOfficial(full);
        var state = Read(State);
        state["bundleStates"]!["HD"]!["isPreDownloadComplete"] = false;
        Put(State, state.ToJsonString());
        _cdn.Serve(released: true);
        Assert.True((await _updater.CheckUpdateAsync(Server)).HasUpdate);

        var options = await _updater.GetUpdateSpecOptionsAsync(Server);
        Assert.Empty(_cdn.Payloads);
        if (full)
        {
            Assert.Null(options);
        }
        else
        {
            Assert.NotNull(options);
            Assert.Equal("4.0.0", options.TargetVersion);
            Assert.True(options.SupportsMinimal);
        }

        // 用户选了全量:已有文件复用,只下缺失的可选文件,绝不能默认为精简。
        var result = await _updater.InstallAsync(Server, spec: PredownloadSpec.Full);
        Assert.True(result.Success, result.Message);
        Assert.Equal(full ? Array.Empty<string>() : ["/patch/hd/Client/Saved/Resources/c.pak"], _cdn.Payloads.ToArray());
        Assert.Equal("ccc", File.ReadAllText(Game("Client/Saved/Resources/c.pak")));
        Assert.Null(await NewUpdater().DetectOptionalResourcesMissingAsync(Server));
    }

    [Fact]
    public async Task MinimalInstallTopUpOnlyDownloadsMissingOmittedFilesOnInstalledVersion()
    {
        SeedOfficial(full: false);
        _cdn.Serve(released: true);
        Assert.True((await _updater.CheckUpdateAsync(Server)).HasUpdate);
        Assert.Null(await _updater.GetUpdateSpecOptionsAsync(Server));
        var installed = await _updater.InstallAsync(Server);
        Assert.True(installed.Success, installed.Message);
        Assert.Empty(_cdn.Payloads);

        const string optionalPath = "Client/Saved/Resources/c.pak";
        File.Delete(Game("Client/a.pak"));
        var restarted = NewUpdater();
        Assert.Equal("4.0.0", restarted.GetInstalledVersion());
        var plan = await restarted.DetectOptionalResourcesMissingAsync(Server);
        Assert.NotNull(plan);
        Assert.Equal(optionalPath, Assert.Single(plan.TargetPaths).Replace('\\', '/'));
        Assert.Equal(3, plan.DownloadBytes);

        var index = JsonNode.Parse(_cdn.Responses["/index.json"])!;
        index["resourcePacks"]!["common"]!["version"] = "4.1.0";
        index["resourcePacks"]!["hd"]!["version"] = "4.1.0";
        _cdn.Responses["/index.json"] = index.ToJsonString();
        Assert.Null(await restarted.DetectOptionalResourcesMissingAsync(Server));
        Assert.True((await restarted.TopUpOptionalResourcesAsync(Server)).Success);
        Assert.Empty(_cdn.Payloads);
        Assert.False(File.Exists(Game(optionalPath)));

        _cdn.Serve(released: true);
        var toppedUp = await restarted.TopUpOptionalResourcesAsync(Server);
        Assert.True(toppedUp.Success, toppedUp.Message);
        Assert.Equal("/full/" + optionalPath, Assert.Single(_cdn.Payloads));
        Assert.Equal("ccc", File.ReadAllText(Game(optionalPath)));
        Assert.False(File.Exists(Game("Client/a.pak")));
        Assert.Equal("4.0.0", restarted.GetInstalledVersion());
        Assert.Null(await restarted.DetectOptionalResourcesMissingAsync(Server));
    }

    private void SeedLegacy()
    {
        const string flat = "DiffData/4.0.0/";
        Put(flat + "predownload.json", JsonSerializer.Serialize(new
        {
            version = "4.0.0", sourceVersion = "3.8.0", serverType = 0, completed = true,
            packs = new[] { "common", "hd" }.Select(name => new { packName = name, patchIndexUrl = $"https://test.invalid/{name}.json" }),
        }));
        Put(flat + "Client/a.pak", "aaa");
        Put(flat + "Client/b.pak", "bbb");
        Put(flat + "Client/Saved/Resources/c.pak", "ccc");
        Put(flat + "unrelated", "keep");
    }

    [Theory]
    [InlineData("check")]
    [InlineData("preload")]
    [InlineData("install")]
    public async Task ChangingDirectoryDuringRequest_OnlyConsumesTheOriginalPreload(string operation)
    {
        Assert.True((await _updater.CheckUpdateAsync(Server)).Success);
        SeedLegacy();
        _cdn.Serve(released: operation == "install");
        var original = Game("");
        var other = Path.Combine(_dir, "other");
        foreach (var file in Directory.EnumerateFiles(original, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(other, Path.GetRelativePath(original, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        var before = Directory.EnumerateFiles(other, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
        var selected = original;
        var updater = new GameUpdater(new GameManifestLoader(_http), new DownloadEngine(_http, maxConcurrency: 2),
            new UpdateInstaller(), new GamePathResolver(() => selected), Path.Combine(_dir, "data"),
            indexUrlProvider: _ => Index, packIndexUrlProvider: _ => Index);
        _cdn.BeforeSend = () => selected = other;

        if (operation == "install")
        {
            var install = await updater.InstallAsync(Server);
            Assert.True(install.Success, install.Message);
            Assert.Equal("aaa", File.ReadAllText(Game("Client/a.pak")));
        }
        else if (operation == "preload")
        {
            var preload = await updater.PreDownloadAsync(Server);
            Assert.True(preload.Success, preload.Message);
            Assert.Equal(Game("launcherDownload"), preload.StagingDir);
        }
        else
        {
            Assert.True((await updater.CheckUpdateAsync(Server)).PredownloadCompleted);
        }

        Assert.Equal(other, selected);
        Assert.Equal(before.Keys.Order(), Directory.EnumerateFiles(other, "*", SearchOption.AllDirectories).Order());
        foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.False(File.Exists(Game("DiffData/4.0.0/predownload.json")));
        Assert.Empty(_cdn.Payloads);

        // 只固定本次操作。之后的检查应使用新选择的目录。
        Assert.Null(updater.GetInstalledVersion());
        Assert.Equal("3.8.0", (await updater.CheckUpdateAsync(Server)).InstalledVersion);
        Assert.Equal("3.8.0", updater.GetInstalledVersion());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyProtocol_KeepsStagingAndCleanupInTheOriginalDirectory(bool install)
    {
        var selected = Game("");
        var other = Path.Combine(_dir, "other");
        var sentinel = Path.Combine(other, "DiffData", "install_tmp", "old", "keep");
        Directory.CreateDirectory(Path.GetDirectoryName(sentinel)!);
        File.WriteAllText(sentinel, "keep");
        var updater = new GameUpdater(new GameManifestLoader(_http), new DownloadEngine(_http),
            new UpdateInstaller(), new GamePathResolver(() => selected), Path.Combine(_dir, "data"),
            indexUrlProvider: _ => Index);
        Assert.True(updater.TrySetInstalledVersion("3.8.0"));
        var config = new { patchConfig = new[] { new { version = "3.8.0", indexFile = "common.json", baseUrl = "patch/common" } } };
        _cdn.Responses["/index.json"] = JsonSerializer.Serialize(new
        {
            @default = new { version = "4.0.0", cdnList = new[] { new { url = "https://test.invalid/", P = 1 } }, resourcesBasePath = "full/", config },
            predownload = new { version = "4.0.0", config },
            gameResourceList = JsonNode.Parse(_cdn.Responses["/common.json"]),
        });
        _cdn.BeforeSend = () => selected = other;

        if (install)
        {
            var result = await updater.InstallAsync(Server);
            Assert.True(result.Success, result.Message);
            Assert.Equal("aaa", File.ReadAllText(Game("Client/a.pak")));
        }
        else
        {
            var result = await updater.PreDownloadAsync(Server);
            Assert.True(result.Success, result.Message);
            Assert.Equal(Path.Combine(Game(""), "DiffData", "4.0.0"), result.StagingDir);
            Assert.Equal("aaa", File.ReadAllText(Game("DiffData/4.0.0/Client/a.pak")));
        }
        Assert.Equal(other, selected);
        Assert.Equal(sentinel, Assert.Single(Directory.GetFiles(other, "*", SearchOption.AllDirectories)));
        Assert.Equal("keep", File.ReadAllText(sentinel));
    }

    [Theory]
    [InlineData("launcherDownload")]
    [InlineData("launcherDownload/common/4.0.0")]
    [InlineData("launcherDownload/hd/4.0.0")]
    public async Task DeniedCachePreservesLegacyAndRetriesWithoutDownload(string blocked)
    {
        if (!OperatingSystem.IsWindows()) return;
        SeedLegacy();
        Put("launcherDownload/common/4.0.0/gameResources.json", _cdn.Responses["/common.json"]);
        Put("launcherDownload/hd/4.0.0/gameResources.json", _cdn.Responses["/hd.json"]);
        // 仅限本用例创建的随机临时目录。禁止创建子目录/文件,不限制读取及恢复权限。
        var dir = new DirectoryInfo(Game(blocked));
        using var identity = WindowsIdentity.GetCurrent();
        var original = dir.GetAccessControl(AccessControlSections.Access);
        var restricted = dir.GetAccessControl(AccessControlSections.Access);
        restricted.AddAccessRule(new FileSystemAccessRule(identity.User!,
            FileSystemRights.CreateDirectories | FileSystemRights.CreateFiles, AccessControlType.Deny));
        dir.SetAccessControl(restricted);
        try
        {
            var check = await _updater.CheckUpdateAsync(Server);
            Assert.True(check.Success);
            Assert.False(check.HasPredownload);
            Assert.False(check.PredownloadCompleted);
            Assert.Contains("McKuro", check.PredownloadSyncError);
            Assert.False(check.HasUpdate);
            Assert.False(check.NotInstalled);
            var direct = await _updater.PreDownloadAsync(Server);
            Assert.False(direct.Success);
            Assert.Equal(check.PredownloadSyncError, direct.Message);
            _cdn.Serve(released: true);
            var install = await _updater.InstallAsync(Server);
            Assert.False(install.Success);
            Assert.Equal(check.PredownloadSyncError, install.Message);
            Assert.False(_updater.HasIncompleteInstall());
            Assert.Equal("3.8.0", Read(Installed)["bundles"]!["HD"]!["version"]!.GetValue<string>());
            _cdn.Serve(released: false);
            Assert.False(File.Exists(Game(State)));
            Assert.Equal("aaa", File.ReadAllText(Game("DiffData/4.0.0/Client/a.pak")));
            Assert.Equal("bbb", File.ReadAllText(Game("DiffData/4.0.0/Client/b.pak")));
            Assert.True(File.Exists(Game("DiffData/4.0.0/predownload.json")));
            Assert.Empty(_cdn.Payloads);
        }
        finally
        {
            var restore = dir.GetAccessControl(AccessControlSections.Access);
            restore.SetSecurityDescriptorBinaryForm(original.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            dir.SetAccessControl(restore);
        }
        var retry = await _updater.CheckUpdateAsync(Server);
        Assert.Null(retry.PredownloadSyncError);
        Assert.True(retry.PredownloadCompleted);
        Assert.False(retry.HasPredownload);
        Assert.True(Read(State)["bundleStates"]!["HD"]!["isPreDownloadComplete"]!.GetValue<bool>());
        Assert.Equal("aaa", File.ReadAllText(Game(Common)));
        Assert.Equal("bbb", File.ReadAllText(Game(Hd)));
        Assert.False(File.Exists(Game("DiffData/4.0.0/predownload.json")));
        Assert.Empty(_cdn.Payloads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyFlatPreloadIsAdoptedOnce(bool released)
    {
        const string flat = "DiffData/4.0.0/";
        _cdn.Serve(released);
        SeedLegacy();
        Put(Hd, "bad");
        if (released)
        {
            Assert.True((await _updater.CheckUpdateAsync(Server)).HasUpdate);
            Assert.Null(await _updater.GetUpdateSpecOptionsAsync(Server));
            var result = await _updater.InstallAsync(Server);
            Assert.True(result.Success, result.Message);
            Assert.Equal("bbb", File.ReadAllText(Game("Client/b.pak")));
            Assert.False(File.Exists(Game(flat + "predownload.json")));
            Assert.Empty(_cdn.Payloads);
            return;
        }
        Assert.True((await _updater.CheckUpdateAsync(Server)).PredownloadCompleted);
        Assert.False(File.Exists(Game(flat + "Client/a.pak")));
        Assert.Equal("keep", File.ReadAllText(Game(flat + "unrelated")));
        Assert.Equal("aaa", File.ReadAllText(Game(Common)));
        Assert.Equal("bbb", File.ReadAllText(Game(Hd)));
        Assert.True(Read(State)["bundleStates"]!["HD"]!["isPreDownloadComplete"]!.GetValue<bool>());
        Assert.True((await _updater.CheckUpdateAsync(Server)).PredownloadCompleted);
        Assert.Empty(_cdn.Payloads);
    }

    [Theory]
    [InlineData("wrongChannel")]
    [InlineData("wrongVersion")]
    [InlineData("wrongBundle")]
    [InlineData("missingFile")]
    [InlineData("malformed")]
    [InlineData("moving")]
    public async Task InvalidCacheNeverHidesPreload(string reason)
    {
        SeedOfficial();
        var state = Read(State);
        switch (reason)
        {
            case "wrongChannel": state["appId"] = "50004"; break;
            case "wrongVersion": state["packStates"]!["hd"]!["version"] = "3.9.0"; break;
            case "wrongBundle": state["bundleStates"]!.AsObject().Remove("HD"); break;
            case "missingFile": File.Delete(Game(Hd)); break;
            case "moving": state["packStates"]!["common"]!["isMoving"] = true; break;
        }
        var json = reason == "malformed" ? "{" : state.ToJsonString();
        Put(State, json);
        var check = await _updater.CheckUpdateAsync(Server);
        Assert.True(check.HasPredownload);
        Assert.False(check.PredownloadCompleted);
        Assert.Equal(json, File.ReadAllText(Game(State)));
        Assert.Empty(_cdn.Payloads);
    }

    [Fact]
    public async Task FuturePreloadIsNotReplacedByOlderIndex()
    {
        SeedOfficial();
        var state = Read(State);
        state["packStates"]!["common"]!["version"] = "4.1.0";
        Put(State, state.ToJsonString());
        Assert.True((await _updater.CheckUpdateAsync(Server)).HasPredownload);
        Assert.False((await _updater.PreDownloadAsync(Server)).Success);
        Assert.Equal(state.ToJsonString(), File.ReadAllText(Game(State)));
        Assert.Empty(_cdn.Payloads);
    }

    [Fact]
    public async Task SeparatePacksCanStageSameNamedDiffGroups()
    {
        await _updater.CheckUpdateAsync(Server);
        foreach (var name in new[] { "common", "hd" })
        {
            var body = Encoding.UTF8.GetBytes(name);
            var entry = new { dest = "one.krpdiff", size = body.Length, md5 = Convert.ToHexStringLower(MD5.HashData(body)) };
            _cdn.Responses[$"/{name}.json"] = JsonSerializer.Serialize(new
            {
                resource = new[] { entry }, groupInfos = new[] { new { dest = entry.dest, dstFiles = new[] { new { dest = $"Client/{name}.pak" } } } },
            });
            _cdn.Responses[$"/patch/{name}/one.krpdiff"] = name;
        }
        var result = await _updater.PreDownloadAsync(Server);
        Assert.True(result.Success, result.Message);
        Assert.Equal("common", File.ReadAllText(Game("launcherDownload/common/4.0.0/one.krpdiff")));
        Assert.Equal("hd", File.ReadAllText(Game("launcherDownload/hd/4.0.0/one.krpdiff")));
        Assert.True((await _updater.CheckUpdateAsync(Server)).PredownloadCompleted);
        Assert.Equal(2, _cdn.Payloads.Count);
    }

    [Fact]
    public async Task LowSpaceKeepsOfficialPreloadAndNeverStartsFullFallback()
    {
        SeedOfficial();
        _cdn.Serve(released: true);
        var original = File.ReadAllText(Game(State));
        var patch = JsonNode.Parse(_cdn.Responses["/common.json"])!;
        patch["groupInfos"] = JsonNode.Parse("""[{"dest":"all.krpdiff","dstFiles":[{"dest":"a.pak","size":1000000000000000}]}]""");
        patch["resource"]!.AsArray().Add(JsonNode.Parse("""{"dest":"all.krpdiff","size":3,"md5":"bad"}"""));
        Put("launcherDownload/common/4.0.0/all.krpdiff", "pkg");
        _cdn.Responses["/common.json"] = patch.ToJsonString();
        var result = await _updater.InstallAsync(Server);
        Assert.False(result.Success);
        Assert.Contains("游戏盘空间不足", result.Message);
        Assert.Empty(_cdn.Payloads);
        Assert.False(_updater.HasIncompleteInstall());
        Assert.Equal(original, File.ReadAllText(Game(State)));
        Assert.Equal("aaa", File.ReadAllText(Game(Common)));
        Assert.Equal("3.8.0", Read(Installed)["bundles"]!["HD"]!["version"]!.GetValue<string>());
    }

    [Fact]
    public async Task UpdateReusesVerifiedFilesAndRepairsOnlyCorruption()
    {
        SeedOfficial();
        Put(Hd, "bad");
        _cdn.Serve(released: true);
        var result = await _updater.InstallAsync(Server);
        Assert.True(result.Success, result.Message);
        Assert.Equal("/patch/hd/Client/b.pak", Assert.Single(_cdn.Payloads));
        Assert.Equal("bbb", File.ReadAllText(Game("Client/b.pak")));
    }

    [Fact]
    public async Task PartialOfficialUpdateDownloadsOnlyMissingPayload()
    {
        SeedOfficial();
        var state = Read(State);
        state["bundleStates"]!["HD"]!["isPreDownloadComplete"] = false;
        Put(State, state.ToJsonString());
        File.Delete(Game(Hd));
        _cdn.Serve(released: true);
        _cdn.Responses.Remove("/patch/hd/Client/b.pak");
        var failed = await _updater.InstallAsync(Server);
        Assert.False(failed.Success);
        Assert.False(_updater.HasIncompleteInstall());
        Assert.Equal("3.8.0", Read(Installed)["bundles"]!["HD"]!["version"]!.GetValue<string>());
        Assert.Equal("/patch/hd/Client/b.pak", Assert.Single(_cdn.Payloads));
        Assert.Equal("aaa", File.ReadAllText(Game(Common)));
        _cdn.Serve(released: true);
        _cdn.Payloads.Clear();
        var retried = await _updater.InstallAsync(Server);
        Assert.True(retried.Success, retried.Message);
        Assert.Equal("/patch/hd/Client/b.pak", Assert.Single(_cdn.Payloads));
        Assert.Equal("4.0.0", Read(Installed)["bundles"]!["HD"]!["version"]!.GetValue<string>());
    }

    [Fact]
    public async Task WrongSourceCannotPublishPartialBundle()
    {
        var index = JsonNode.Parse(_cdn.Responses["/index.json"])!;
        index["predownload"]!["resourcePacks"]!["hd"]!["patchConfig"]![0]!["version"] = "3.7.0";
        _cdn.Responses["/index.json"] = index.ToJsonString();
        var check = await _updater.CheckUpdateAsync(Server);
        Assert.True(check.Success);
        Assert.False(check.PredownloadCompleted);
        Assert.False((await _updater.PreDownloadAsync(Server)).Success);
        Assert.False(File.Exists(Game(State)));
        Assert.Empty(_cdn.Payloads);
    }

    [Fact]
    public async Task OfficialCompletionClearsInterruptedInstallOnlyAfterBundleCommit()
    {
        _cdn.Serve(released: true);
        Directory.CreateDirectory(Path.Combine(_dir, "db"));
        using var db = new McKuro.Core.Infrastructure.AppDatabase(Path.Combine(_dir, "db"));
        // 只释放当前夹具数据库的连接池,确保 Windows 上退出用例时临时目录可立即删除。
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(db.Connection);
        var root = GameUpdater.NormalizeRoot(Game(""));
        db.SetInstalledVersion(root, "3.8.0");
        db.SetIncompleteInstall(root);
        var updater = new GameUpdater(new GameManifestLoader(_http), new DownloadEngine(_http), new UpdateInstaller(),
            new GamePathResolver(() => Game("")), Path.Combine(_dir, "db"), db, indexUrlProvider: _ => Index, packIndexUrlProvider: _ => Index);
        Put("launcherDownloadConfig/common.json", """{"packName":"common","version":"4.0.0"}""");
        Put("launcherDownloadConfig/hd.json", """{"packName":"hd","version":"4.0.0"}""");
        Assert.True((await updater.CheckUpdateAsync(Server)).NotInstalled);
        Put(Installed, """{"appId":"10003","bundles":{"HD":{"version":"4.0.0","state":"","resourcePacks":["common","hd"]}}}""");
        var result = await updater.CheckUpdateAsync(Server);
        Assert.False(result.HasUpdate);
        Assert.False(result.NotInstalled);
        Assert.False(db.HasIncompleteInstall(root));
        Assert.Equal("4.0.0", db.GetInstalledVersion(root));
        Assert.Empty(_cdn.Payloads);
    }

    [Fact]
    public async Task OfficialUpdateAdvancesStaleMcKuroVersion()
    {
        _cdn.Serve(released: true);
        var before = await _updater.CheckUpdateAsync(Server);
        Assert.Equal("3.8.0", before.InstalledVersion);
        Assert.True(before.HasUpdate);
        Put("launcherDownloadConfig/common.json", """{"packName":"common","version":"4.0.0"}""");
        Assert.True((await _updater.CheckUpdateAsync(Server)).HasUpdate);
        Put("launcherDownloadConfig/hd.json", """{"packName":"hd","version":"4.0.0"}""");
        var after = await _updater.CheckUpdateAsync(Server);
        Assert.Equal("4.0.0", after.InstalledVersion);
        Assert.False(after.HasUpdate);
        Assert.Empty(_cdn.Payloads);
    }

    private sealed class MemorySettings(McKuro.Core.Services.Settings.AppSettings value) : McKuro.Core.Services.Settings.ISettingsService
    {
        public McKuro.Core.Services.Settings.AppSettings Current { get; } = value;
        public void Save() { }
        public Task SaveAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Reload() { }
    }

    [Fact]
    public async Task PackageTypeSync_MinimalInstallThenTopUp_WritesStateOnlyWhenLanded()
    {
        var settings = new McKuro.Core.Services.Settings.AppSettings { SyncPackageTypeToGame = true, ResourceLevel = "hd" };
        var svc = new MemorySettings(settings);
        SeedOfficial(full: false);
        _cdn.Serve(released: true);
        await _updater.CheckUpdateAsync(Server);
        var updater = NewUpdater(svc);
        var stateRel = "Client/Saved/LauncherBridge/PackageState.json";
        var store = new PackageStateStore();

        // 1) 精简安装落地 -> PackageState 为 min，启动命令带 -krpkg=min
        Assert.True((await updater.InstallAsync(Server, spec: PredownloadSpec.Minimal)).Success);
        Assert.Equal(GamePackageType.Minimal, await store.ReadAsync(Game(""), stateRel, "HD"));
        Assert.Contains("-krpkg=min", updater.BuildLaunchCommandLine());
        Assert.Equal("min", settings.PackageTypePreference);

        // 2) 偏好改为全量但尚未补齐 -> 偏好记录为 max，PackageState 仍是 min（绝不写未落地规格）
        Assert.False(await updater.ApplyPackageTypePreferenceAsync(PredownloadSpec.Full));
        Assert.Equal("max", settings.PackageTypePreference);
        Assert.Equal(GamePackageType.Minimal, await store.ReadAsync(Game(""), stateRel, "HD"));
        // 未落地时启动参数仍按实际落地 min 下发，避免缺资源启动崩溃
        Assert.Contains("-krpkg=min", updater.BuildLaunchCommandLine());

        // 3) 关闭灰度开关 -> 不写状态、不附加 -krpkg
        settings.SyncPackageTypeToGame = false;
        Assert.DoesNotContain("-krpkg", updater.BuildLaunchCommandLine());
        settings.SyncPackageTypeToGame = true;

        // 4) 补全可选资源 -> 清精简记录并写 max，重启后命令带 -krpkg=max
        Assert.True((await updater.TopUpOptionalResourcesAsync(Server)).Success);
        Assert.Equal(GamePackageType.Full, await store.ReadAsync(Game(""), stateRel, "HD"));
        Assert.Equal(GamePackageType.Full, updater.GetLandedPackageTypeSync());
        Assert.Contains("-krpkg=max", NewUpdater(svc).BuildLaunchCommandLine());

        // 5) 实测场景：游戏目录 PackageState.json 因 ACL 权限只读无法写入时，启动参数仍按本地落地规格下发
        settings.ResourceLevel = "hd";
        var landedUpdater = NewUpdater(svc);
        Assert.Equal(GamePackageType.Full, landedUpdater.GetLandedPackageTypeSync());
        Assert.True(await landedUpdater.ApplyPackageTypePreferenceAsync(PredownloadSpec.Full));
    }

    private sealed class FakeCdn : HttpMessageHandler
    {
        internal Action? BeforeSend { get; set; }
        internal Dictionary<string, string> Responses { get; } = [];
        internal ConcurrentQueue<string> Payloads { get; } = new();

        internal void Serve(bool released)
        {
            var bundles = new { HD = new { resourcePacks = new[] { "common", "hd" } } };
            var names = new[] { "common", "hd" };
            var target = names.ToDictionary(name => name, name => new
            {
                version = "4.0.0", indexFile = name + ".json", baseUrl = "full/",
                unCompressSize = 45,
                patchConfig = new[] { new { version = "3.8.0", indexFile = name + ".json", baseUrl = "patch/" + name } },
            });
            Responses["/index.json"] = JsonSerializer.Serialize(new
            {
                cdnList = new[] { new { url = "https://test.invalid/", P = 1 } }, bundles,
                resourcePacks = released ? (object)target : names.ToDictionary(n => n, n => new { version = "3.8.0", indexFile = n + ".json" }),
                predownload = released ? null : new { bundles, resourcePacks = target },
            });
            object Entry(string name, string dest, string body)
            {
                Responses[$"/patch/{name}/{dest}"] = body;
                Responses[$"/full/{dest}"] = body;
                return new { dest, size = body.Length, md5 = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(body))) };
            }
            Responses["/common.json"] = JsonSerializer.Serialize(new { resource = new[] { Entry("common", "Client/a.pak", "aaa") } });
            Responses["/hd.json"] = JsonSerializer.Serialize(new
            {
                resource = new[] { Entry("hd", "Client/b.pak", "bbb"), Entry("hd", "Client/Saved/Resources/c.pak", "ccc") },
                tagGroups = new { min = new { exclude_prefixes = new[] { "Client/Saved/Resources/" } } },
            });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            BeforeSend?.Invoke();
            var path = request.RequestUri!.AbsolutePath;
            if (!path.EndsWith(".json", StringComparison.Ordinal))
            {
                Payloads.Enqueue(path);
            }
            return Task.FromResult(Responses.TryGetValue(path, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
