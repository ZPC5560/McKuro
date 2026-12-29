using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

/// <summary>
/// 启动页预下载控件的真实 XAML/绑定/可视状态回归（无头）。
/// 验证编译期绑定与 IsVisible 同步：检测态只显示单个预下载按键；任务开始才切到进度卡；
/// 下载期间绿色「启动游戏」保持可见可用，进游戏自动暂停并显示「继续下载」。
/// </summary>
public sealed class LauncherPredownloadUiTests
{
    private sealed class Handler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    private sealed class FakeUpdater : IGameUpdater
    {
        public UpdateCheckResult Next { get; set; } = new()
        {
            Success = true, InstalledVersion = "3.8.0", ServerVersion = "3.8.0", HasPredownload = true,
            PredownloadVersion = "3.8.0", FilesToDownload = [],
            PredownloadInfo = new PredownloadInfo
            {
                TargetVersion = "3.8.0", BundleName = "HD",
                InstalledSize = new(101740324275L, 69612444748L),
                FullBytes = 12_080_000_000, MinimalBytes = 7_300_000_000,
                FullDiskBytes = 13_480_000_000, MinimalDiskBytes = 8_000_000_000,
            },
        };
        public int InstallCalls { get; private set; }
        public int PreDownloadCalls { get; private set; }
        public int LaunchCalls { get; private set; }
        public int CheckCalls { get; private set; }
        public TaskCompletionSource<UpdateCheckResult>? PendingCheck { get; set; }
        public PredownloadSpec? LastSpec { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<(bool Success, string? Message)> InstallAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default, PredownloadSpec spec = PredownloadSpec.Full)
        {
            InstallCalls++;
            await Task.Delay(200, ct);
            return (true, "done");
        }
        public Task<UpdateCheckResult> CheckUpdateAsync(LauncherRefresh refresh, CancellationToken ct = default)
            => CheckUpdateAsync(refresh.ServerType, ct);
        public Task<UpdateCheckResult> CheckUpdateAsync(GameServerType serverType, CancellationToken ct = default)
        {
            CheckCalls++;
            return PendingCheck?.Task ?? Task.FromResult(Next);
        }
        public async Task<(bool Success, string? StagingDir, string? Message)> PreDownloadAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default, PredownloadSpec spec = PredownloadSpec.Full)
        {
            PreDownloadCalls++;
            LastSpec = spec;
            Started.TrySetResult();
            progress?.Report(new DownloadProgress
            {
                CurrentFile = "chunk0.pak", FileIndex = 1, FileTotal = 10,
                BytesDownloaded = 4096, BytesTotal = 40960, SpeedBps = 1024 * 1024, CanPause = true,
            });
            await Done.Task.WaitAsync(ct);
            return (true, "staging", null);
        }
        public Task<(bool Success, string? Message)> RepairGameAsync(GameServerType serverType, IReadOnlySet<string>? skipPaths = null, bool deleteSkipped = false, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
            => Task.FromResult((false, (string?)null));
        public Task<UpdatePatchPlan?> GetUpdateSpecOptionsAsync(GameServerType serverType, CancellationToken ct = default) => Task.FromResult<UpdatePatchPlan?>(null);
        public Task<ResourceTopUpPlan?> DetectOptionalResourcesMissingAsync(GameServerType serverType, CancellationToken ct = default) => Task.FromResult<ResourceTopUpPlan?>(null);
        public Task<(bool Success, string? Message)> TopUpOptionalResourcesAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default) => Task.FromResult((false, (string?)null));
        public Task<(long DownloadBytes, long DiskBytes)> GetPredownloadEstimateAsync(GameServerType serverType, CancellationToken ct = default) => Task.FromResult((0L, 0L));
        public Task<PredownloadInfo?> GetPredownloadInfoAsync(GameServerType serverType, CancellationToken ct = default) => Task.FromResult<PredownloadInfo?>(null);
        public bool LaunchGame(out string? error) { LaunchCalls++; error = null; return true; }
        public string? ResolveLaunchExePath() => "Wuthering Waves.exe";
        public IReadOnlyList<LocalFileVersion> GetLocalGraphicsComponentVersions() => [];
        public Task<IReadOnlyList<LocalFileVersion>> GetLocalGraphicsComponentVersionsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LocalFileVersion>>([]);
        public string? GetInstalledVersion() => Next.InstalledVersion;
        public bool HasIncompleteInstall() => false;
        public bool TrySetInstalledVersion(string version) => true;
        public Task<IReadOnlyList<string>> GetKnownVersionsAsync(GameServerType serverType, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(["3.8.0"]);
        public Task<ResidueScanResult> ScanResidueAsync(CancellationToken ct = default, IProgress<ResidueScanProgress>? progress = null) => throw new NotSupportedException();
        public Task<ResidueScanResult> ScanResidueForCleanupAsync(CancellationToken ct = default, IProgress<ResidueScanProgress>? progress = null) => throw new NotSupportedException();
        public (long FreedBytes, int Failures) DeleteResidue(ResidueScanResult result) => (0, 0);
    }

    private sealed class ChannelHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public TaskCompletionSource DelayedResponse { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken FirstToken { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add(path);
            if (Requests.Count == 1)
            {
                FirstToken = ct;
                await DelayedResponse.Task;
            }
            var version = path.EndsWith("/G279/tw/index.json", StringComparison.Ordinal) ? "7.2.0" : "7.0.0";
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"bundles":{"default":{"resourcePacks":["default"]}},"resourcePacks":{"default":{"version":"VERSION"}}}"""
                    .Replace("VERSION", version, StringComparison.Ordinal)),
            };
        }
    }

    private sealed class UpdatePreviewHandler : HttpMessageHandler
    {
        private const string Prefix = "launcher/game/G148/10003/7.0.0/a/default/";
        private const string Exe = """{"dest":"PGR.exe","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"}""";
        private const string Package = "4.9.0_7.0.0_group_0_1796899899563.krpdiff";
        internal long ExtraSize { get; init; } = 5;
        private string Full => $$"""
            {"resource":[{{Exe}},{"dest":"extra.bin","size":{{ExtraSize}},"md5":"5d41402abc4b2a76b9719d911017c592"}]}
            """;
        private const string GroupPatch = $$"""
            {"resource":[{"dest":"{{Package}}","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"}],
             "applyTypes":["group"],"deleteFiles":["retired.bin"],
             "groupInfos":[{"dest":"{{Package}}","srcFiles":[],"dstFiles":[{{Exe}}]}]}
            """;
        internal byte[] Archive { get; init; } = "abc"u8.ToArray();
        private string ArchivePatch => $$"""
            {"resource":[{"dest":"0.krzip","size":{{Archive.Length}},"md5":"{{Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(Archive))}}"}],
             "deleteFiles":[],"zipInfos":[{"dest":"0.krzip","entries":[{{Exe}}]}]}
            """;
        internal bool OfferPreload { get; set; }
        internal bool UseArchive { get; set; }
        internal string Predownload { get; set; } = "null";
        private string Patch => UseArchive ? ArchivePatch : GroupPatch;

        internal int IndexCount;
        internal int ManifestCount;
        internal int AssetCount;
        internal int ArchiveCount;
        internal int OriginalCount;
        internal int ExtraCount;
        internal TaskCompletionSource? DelayExtra { get; set; }
        internal TaskCompletionSource? DelayNextIndex { get; set; }
        internal CancellationToken DelayedToken { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static HttpResponseMessage Ok(string text) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(text) };
            static string Hash(string text) => Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/index.json", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref IndexCount);
                if (DelayNextIndex is { } response)
                {
                    DelayNextIndex = null;
                    DelayedToken = ct;
                    await response.Task; // 即使取消也让旧请求迟到，验证返回结果和 finally 的归属。
                }
                if (OfferPreload)
                    return Ok($$$"""
                        {"cdnList":[{"url":"https://zspms-alicdn-gamestarter.kurogame.com/","P":1}],
                         "config":{"keyFileCheckList":["PGR.exe"]},"bundles":{"default":{"resourcePacks":["default"]}},
                         "resourcePacks":{"default":{"version":"4.9.0"}},
                         "predownload":{"resourcePacks":{"default":{"version":"7.0.0","size":8,"unCompressSize":8,
                           "indexFile":"{{{Prefix}}}indexFile.json","indexFileMd5":"{{{Hash(Full)}}}",
                           "baseUrl":"launcher/game/G148/10003/7.0.0/b/zip/"}} } }
                        """);
                return Ok($$$"""
                    {"cdnList":[{"url":"https://zspms-alicdn-gamestarter.kurogame.com/","P":1}],
                     "config":{"keyFileCheckList":["PGR.exe"]},"bundles":{"default":{"resourcePacks":["default"]}},
                     "predownload":{{{Predownload}}},
                     "resourcePacks":{"default":{"version":"7.0.0","size":{{{ExtraSize + 3}}},"unCompressSize":{{{ExtraSize + 3}}},
                       "indexFile":"{{{Prefix}}}indexFile.json","indexFileMd5":"{{{Hash(Full)}}}",
                       "baseUrl":"launcher/game/G148/10003/7.0.0/b/zip/","patchType":"patch",
                       "patchConfig":[{"version":"4.9.0","size":{{{(UseArchive ? Archive.Length : 3)}}},"unCompressSize":3,"indexFileMd5":"{{{Hash(Patch)}}}",
                         "indexFile":"{{{Prefix}}}4.9.0/indexFile.json","baseUrl":"{{{Prefix}}}4.9.0/resources"}]}}
                    }
                    """);
            }
            if (path == "/" + Prefix + "indexFile.json" || path == "/" + Prefix + "4.9.0/indexFile.json")
            {
                Interlocked.Increment(ref ManifestCount);
                return Ok(path == "/" + Prefix + "indexFile.json" ? Full : Patch);
            }
            Interlocked.Increment(ref AssetCount);
            if (path == "/" + Prefix + "4.9.0/resources/0.krzip")
            {
                Interlocked.Increment(ref ArchiveCount);
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Archive) };
            }
            if (path == "/launcher/game/G148/10003/7.0.0/b/zip/extra.bin")
            {
                Interlocked.Increment(ref ExtraCount);
                if (DelayExtra is { } delay) await delay.Task.WaitAsync(ct);
                return Ok("hello");
            }
            if (path == "/launcher/game/G148/10003/7.0.0/b/zip/PGR.exe")
            {
                Interlocked.Increment(ref OriginalCount);
                return Ok("abc");
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }
    }

    private static string CreatePunishInstallation(DirectoryInfo temp, string version, bool receipt = false)
    {
        var root = temp.CreateSubdirectory(receipt ? "PGR-10012" : version).FullName;
        File.WriteAllText(Path.Combine(root, "PGR.exe"), "old");
        File.WriteAllText(Path.Combine(root, "retired.bin"), "keep");
        if (receipt) File.WriteAllText(Path.Combine(root, ".McKuro-PGR.install"), $"G148\n10012\n{version}\n" + new string('a', 32));
        else AddOfficialRecords(root, version);
        return root;
    }

    private static void AddOfficialRecords(string root, string version)
    {
        File.WriteAllText(Path.Combine(root, OfficialLauncherRecordService.InstalledConfigFileName), $$$"""
            {"appId":"10012","bundles":{"default":{"version":"{{{version}}}","resourcePacks":["default"]}}
            }
            """);
        Directory.CreateDirectory(Path.Combine(root, "launcherDownloadConfig"));
        File.WriteAllText(Path.Combine(root, "launcherDownloadConfig/default.json"), $$"""{"packName":"default","version":"{{version}}"}""");
    }

    [AvaloniaFact]
    public async Task PunishUpdatePreview_OnlyOnClick_CanCancelAndShowsReadOnlyEstimate()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-preview-ui-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        var root = CreatePunishInstallation(temp, "4.9.0");
        settings.Current.ForGame(KuroGame.Punish).GameRootDir = root;
        var handler = new UpdatePreviewHandler();
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var installer = new PunishFullInstaller(probe, new DownloadEngine(http), new UpdateInstaller(), settings);
        var page = new PunishLauncherViewModel(settings, probe, installer);
        var updater = new FakeUpdater();
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true, page);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 820, Height = 860, Content = view };
        try
        {
            window.Show();
            var game = new GameSwitchProbe(vm);
            var preview = view.FindControl<Button>("PunishPreviewButton")!;
            var cancel = view.FindControl<Button>("PunishCancelPreviewButton")!;
            var summary = view.FindControl<TextBlock>("PunishPreviewSummary")!;
            var saveCopy = view.FindControl<Button>("PunishPrepareCopyButton")!;
            game.SelectedIndex = 1;
            await WaitUntilAsync(() => page.CanCheck && page.LocalVersion == "4.9.0");
            Assert.True(preview.IsEffectivelyVisible && preview.IsEffectivelyEnabled);
            Assert.Equal(1, handler.IndexCount);
            Assert.Equal(0, handler.ManifestCount);
            Assert.False(summary.IsEffectivelyVisible);
            Assert.False(saveCopy.IsEffectivelyVisible);

            handler.DelayNextIndex = delayed;
            Click(window, preview);
            Assert.True(cancel.IsEffectivelyVisible);
            Assert.False(view.FindControl<Button>("PunishCheckButton")!.IsEffectivelyEnabled);
            Assert.True(game.IsEffectivelyEnabled);
            Click(window, cancel);
            Assert.True(handler.DelayedToken.IsCancellationRequested);
            delayed.SetResult();
            await page.PreviewUpdateCommand.ExecutionTask!;
            Assert.Equal(LanguageService.Get("Launcher.Punish.PreviewCanceled"), summary.Text);
            Assert.Equal(0, handler.ManifestCount);
            Assert.False(saveCopy.IsEffectivelyVisible);

            Click(window, preview);
            await page.PreviewUpdateCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.True(summary.IsEffectivelyVisible);
            Assert.Contains("4.9.0 → 7.0.0", summary.Text, StringComparison.Ordinal);
            Assert.Contains("差分 1 组", summary.Text, StringComparison.Ordinal);
            Assert.Contains("组外需从正式包补齐 1 个文件，删除清单 1 项（不执行）", summary.Text, StringComparison.Ordinal);
            Assert.Contains("预计下载 8 B（差分 3 B + 原文件 5 B）", summary.Text, StringComparison.Ordinal);
            Assert.Contains("预计额外空间峰值 11 B（下载缓存 + 分批合成 3 B）", summary.Text, StringComparison.Ordinal);
            Assert.False(view.FindControl<Button>("PunishConfirmButton")!.IsEffectivelyVisible);
            Assert.False(view.FindControl<Button>("PunishPrepareButton")!.IsEffectivelyVisible);
            Assert.True(saveCopy.IsEffectivelyVisible && saveCopy.IsEffectivelyEnabled);
            Assert.False(view.FindControl<Button>("PunishConfirmCopyButton")!.IsEffectivelyVisible);
            Assert.False(page.CanConfirm);
            Assert.Equal(2, handler.ManifestCount);
            Assert.Equal(0, handler.AssetCount);
            Assert.Equal("old", File.ReadAllText(Path.Combine(root, "PGR.exe")));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(root, "retired.bin")));
            Assert.False(File.Exists(Path.Combine(root, "extra.bin")));
            Assert.Equal(0, updater.InstallCalls);
            Assert.Equal(0, updater.LaunchCalls);

            handler.UseArchive = true;
            Click(window, preview);
            await page.PreviewUpdateCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("共 1 个压缩包：需下载 1 个，可跳过 0 个", summary.Text, StringComparison.Ordinal);
            Assert.Contains("预计下载 8 B（压缩包 3 B + 散文件 5 B）", summary.Text, StringComparison.Ordinal);
            Assert.Contains("下载缓存 + 解压 3 B", summary.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("分批合成", summary.Text, StringComparison.Ordinal);
            Assert.Equal(0, handler.AssetCount);

            page.SetDirectory(CreatePunishInstallation(temp, "7.0.0"));
            Assert.False(preview.IsEffectivelyVisible);
            await WaitUntilAsync(() => page.CanCheck && page.LocalVersion == "7.0.0");
            Assert.False(preview.IsEffectivelyVisible);
            Assert.False(saveCopy.IsEffectivelyVisible);
            Assert.Empty(page.UpdatePreviewSummary);
            await page.PreviewUpdateCommand.ExecuteAsync(null);
            Assert.Equal(5, handler.IndexCount);
        }
        finally
        {
            vm.SetPageActive(false);
            delayed.TrySetResult();
            if (page.PreviewUpdateCommand.ExecutionTask is { } task) await task;
            window.Close();
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PunishUpdatePreview_LateResponsesCannotReplaceNewSelectionOrStopInstallPreflight()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-preview-late-");
        LanguageService.Load("zh-Hans");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        settings.Current.ForGame(KuroGame.Punish).GameRootDir = CreatePunishInstallation(temp, "4.8.0");
        var handler = new UpdatePreviewHandler();
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var installer = new PunishFullInstaller(probe, new DownloadEngine(http), new UpdateInstaller(), settings);
        var picker = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = new PunishLauncherViewModel(settings, probe, installer) { PickInstallFolder = () => picker.Task };
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            page.OnNavigatedTo();
            await WaitUntilAsync(() => page.CanCheck && page.ShowUpdatePreview);
            // 4.8.0 不适用仅为 4.9.0 发布的分组补丁；不应为此访问资源 CDN。
            await page.PreviewUpdateCommand.ExecuteAsync(null);
            Assert.Equal(LanguageService.Get("Launcher.Punish.PreviewRejected"), page.UpdatePreviewSummary);
            Assert.False(page.ShowCopy);
            Assert.Equal(2, handler.IndexCount);
            Assert.Equal(0, handler.ManifestCount);

            handler.DelayNextIndex = first;
            var oldChannel = page.PreviewUpdateCommand.ExecuteAsync(null);
            Assert.True(page.IsPreparing);
            page.ChannelIndex = 1;
            Assert.True(handler.DelayedToken.IsCancellationRequested);
            await WaitUntilAsync(() => page.CanCheck);
            Assert.False(page.ShowUpdatePreview);
            var preparing = page.PrepareInstallCommand.ExecuteAsync(null);
            Assert.True(page.IsPreparing);
            first.SetResult();
            await oldChannel;
            Assert.True(page.IsPreparing);
            Assert.Empty(page.UpdatePreviewSummary);
            picker.SetResult(null);
            await preparing;

            page.ChannelIndex = 0;
            await WaitUntilAsync(() => page.CanCheck && page.ShowUpdatePreview);
            handler.DelayNextIndex = second;
            var oldPage = page.PreviewUpdateCommand.ExecuteAsync(null);
            Assert.False(handler.DelayedToken.IsCancellationRequested);
            page.SetPageActive(false);
            Assert.True(handler.DelayedToken.IsCancellationRequested);
            Assert.False(page.ShowUpdatePreview);
            page.OnNavigatedTo();
            await WaitUntilAsync(() => page.CanCheck && page.ShowUpdatePreview);
            second.SetResult();
            await oldPage;
            Assert.Empty(page.UpdatePreviewSummary);
            Assert.Equal(LanguageService.Format("Launcher.NewVersion", "7.0.0"), page.VersionCard!.State);
            Assert.Empty(page.Status);
            Assert.Equal(0, handler.ManifestCount);
            Assert.Equal(0, handler.AssetCount);
        }
        finally
        {
            page.SetPageActive(false);
            first.TrySetResult();
            second.TrySetResult();
            picker.TrySetResult(null);
            if (page.PreviewUpdateCommand.ExecutionTask is { } preview) await preview;
            if (page.PrepareInstallCommand.ExecutionTask is { } preparing) await preparing;
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PunishSelectVersion_DialogReloadsAndOnlyVerifiesCurrentRelease()
    {
        LanguageService.Load("zh-Hans");
        var owner = new Window();
        try
        {
            owner.Show();
            IReadOnlyList<string> versions = [];
            var result = VersionSelectWindow.ShowAsync(owner, () => Task.FromResult(versions), "4.9.0", verifyLatestOnly: true);
            var dialog = Assert.Single(owner.OwnedWindows.OfType<VersionSelectWindow>());
            var verify = dialog.FindControl<Button>("VerifyButton")!;
            var skip = dialog.FindControl<Button>("SkipButton")!;
            Assert.False(verify.IsEnabled);
            Assert.False(skip.IsEnabled);
            versions = ["7.0.0", "4.9.0"];
            Click(dialog, dialog.FindControl<Button>("ReloadButton")!);
            var box = dialog.FindControl<ComboBox>("VersionBox")!;
            Assert.Equal("4.9.0", box.SelectedItem);
            Assert.False(verify.IsEnabled);
            Assert.True(skip.IsEnabled);
            box.SelectedIndex = 0;
            Assert.True(verify.IsEnabled);
            Click(dialog, skip);
            Assert.Equal(("7.0.0", false), await result);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task PunishSelectVersion_SkipsFileScanAndPersistsOnlyForCurrentChannelAndDirectory()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanSelectVersion);
        ui.Handler.Predownload = """{"resourcePacks":{"default":{"version":"7.1.0"}}}""";
        ui.VersionSelection = ("7.0.0", false);
        Click(ui.Window, ui.View.FindControl<Button>("LauncherMenuButton")!);
        ui.Window.UpdateLayout();
        var button = ui.View.FindControl<Button>("PunishSelectVersionButton")!;
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        Click(ui.Window, button);
        await ui.Launcher.SelectPunishVersionCommand.ExecutionTask!;
        Assert.False(ui.Launcher.IsGameMenuOpen);
        Assert.Equal(["7.0.0", "4.9.0"], ui.Versions);
        Assert.Equal("7.0.0", ui.Page.LocalVersion);
        Assert.False(ui.Page.ShowUpdatePreview);
        Assert.Equal("7.1.0", ui.Page.VersionCard!.Target);
        Assert.Equal(0, ui.Handler.ManifestCount);
        Assert.Equal(0, ui.Updater.CheckCalls);
        Assert.Contains("4.9.0", File.ReadAllText(Path.Combine(ui.Root, "launcherDownloadConfig", "default.json")), StringComparison.Ordinal);
        var saved = new SettingsService(Path.GetDirectoryName(ui.SettingsPath)!);
        var profile = Assert.IsType<PunishGameSettings>(saved.Current.ForGame(KuroGame.Punish));
        Assert.Equal("7.0.0", profile.VersionChoice!.Version);
        profile.ServerType = GameServerType.Tw;
        Assert.Null(profile.VersionChoice);
        profile.ServerType = GameServerType.Official;
        Assert.Equal("7.0.0", profile.VersionChoice!.Version);
        profile.GameRootDir = ui.Parent.FullName;
        Assert.Null(profile.VersionChoice);
        AddOfficialRecords(ui.Root, "5.0.0");
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Assert.Equal("5.0.0", ui.Page.LocalVersion);
    }

    [AvaloniaFact]
    public async Task PunishSelectVersion_VerifyChecksFilesAndRejectsLateChoices()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanSelectVersion);
        ui.VersionSelection = ("7.0.0", true);
        await ui.Launcher.SelectPunishVersionCommand.ExecuteAsync(null);
        Assert.Equal(1, ui.Handler.ManifestCount);
        Assert.Equal("4.9.0", ui.Page.LocalVersion);
        Assert.Equal(LanguageService.Format("Launcher.Punish.VerifyMismatch", 2), ui.Page.Status);
        File.WriteAllText(Path.Combine(ui.Root, "PGR.exe"), "abc");
        File.WriteAllText(Path.Combine(ui.Root, "extra.bin"), "hello");
        await ui.Launcher.SelectPunishVersionCommand.ExecuteAsync(null);
        Assert.Equal("7.0.0", ui.Page.LocalVersion);

        ui.VersionSelection = ("4.9.0", false);
        ui.Handler.DelayNextIndex = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delay = ui.Handler.DelayNextIndex;
        var selection = ui.Launcher.SelectPunishVersionCommand.ExecuteAsync(null);
        Assert.False(ui.Page.CanSelectVersion);
        ui.Page.ChannelIndex = 3;
        delay.SetResult();
        await selection;
        await WaitUntilAsync(() => ui.Page.CanCheck);
        Assert.Null(ui.Page.InstalledVersion);
        ui.Page.ChannelIndex = 0;
        await WaitUntilAsync(() => ui.Page.CanCheck);
        Assert.Equal("7.0.0", ui.Page.LocalVersion);
    }

    [AvaloniaFact]
    public async Task BackgroundPreloadAndCheck_KeepTheirOwnerWhenBrowsingTheOtherGame()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck);
        var vm = ui.Launcher;
        vm.ApplyStandaloneGameForTest(0);
        Assert.False(vm.IsPunishSelected);
        ui.Updater.PendingCheck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = vm.CheckUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        vm.ApplyStandaloneGameForTest(1);
        Assert.True(vm.IsPunishSelected);
        await WaitUntilAsync(() => ui.Page.CanCheck);
        var version = ui.Page.LocalVersion;
        var status = ui.Page.Status;
        ui.Updater.PendingCheck.SetResult(ui.Updater.Next);
        await check;
        Assert.Equal(version, ui.Page.LocalVersion);
        Assert.Equal(status, ui.Page.Status);
        Assert.False(vm.IsOperationRunning);
        Assert.False(vm.CanApplyWavesExitAction);

        vm.ApplyStandaloneGameForTest(0);
        Assert.True(vm.CanApplyWavesExitAction);
        vm.ConfirmPredownloadSpecAsync = _ => Task.FromResult<PredownloadSpec?>(PredownloadSpec.Full);
        var preload = vm.PreDownloadCommand.ExecuteAsync(null);
        await ui.Updater.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(vm.IsDownloading && vm.IsPredownloading);
        vm.ApplyStandaloneGameForTest(1);
        Assert.True(vm.IsPunishSelected);
        Assert.True(vm.IsDownloading);
        Assert.False(vm.IsOperationRunning);
        vm.ApplyStandaloneGameForTest(0);
        Assert.True(vm.IsOperationRunning);
        Assert.False(vm.CanStartOperation);
        vm.ApplyStandaloneGameForTest(1);
        ui.Updater.Done.SetResult();
        await preload;
        Assert.True(vm.IsPunishSelected);
        Assert.False(vm.IsOperationRunning);
        Assert.Equal(ui.Root, ui.Page.GameRootDir);
        Assert.Equal(1, ui.Updater.PreDownloadCalls);
        Assert.True(vm.PredownloadCompleted);
    }

    [AvaloniaFact]
    public async Task PunishMaintenance_PreloadCanPauseAndFeedsReleasedCopyWithoutTouchingOldGame()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck);
        ui.Profile.SkipVerifyFiles = ["extra.bin"];
        ui.Handler.OfferPreload = true;
        await ui.Page.CheckCommand.ExecuteAsync(null);
        ui.Window.UpdateLayout();
        var button = ui.View.FindControl<Button>("PunishPreloadButton")!;
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        Click(ui.Window, button);
        await ui.Page.PreparePreloadCommand.ExecutionTask!;
        Assert.True(ui.Page.CanConfirmMaintenance, ui.Page.InstallSummary);
        Assert.Equal(0, ui.Handler.AssetCount);
        ui.Handler.DelayExtra = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ui.Handler.ExtraCount == 1 && ui.Page.CanPauseMaintenance);
        Assert.True(ui.Page.CanLaunchPunish);
        ui.Page.PauseMaintenanceCommand.Execute(null);
        Assert.True(ui.Page.MaintenancePaused);
        ui.Launcher.ApplyStandaloneGameForTest(0);
        Assert.False(ui.Launcher.IsPunishSelected);
        Assert.True(ui.Page.IsInstalling && ui.Page.MaintenancePaused);
        Assert.False(ui.Launcher.IsOperationRunning);
        Assert.False(ui.Launcher.CanApplyWavesExitAction);
        ui.Launcher.ApplyStandaloneGameForTest(1);
        Assert.True(ui.Launcher.IsPunishSelected && ui.Launcher.IsOperationRunning);
        Assert.True(ui.Page.MaintenancePaused);
        ui.Page.PauseMaintenanceCommand.Execute(null);
        Assert.False(ui.Page.MaintenancePaused);
        ui.Handler.DelayExtra.SetResult();
        await run;
        Assert.Equal(LanguageService.Get("Launcher.PredownloadDone"), ui.Page.Status);
        Assert.Equal(LanguageService.Get("Launcher.Punish.RecheckPreload"), ui.Page.PreloadLabel);
        Assert.Equal("old", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        Assert.False(File.Exists(Path.Combine(ui.Root, "extra.bin")));
        Assert.Equal(2, ui.Handler.AssetCount);
        await ui.Page.PreparePreloadCommand.ExecuteAsync(null);
        Assert.False(ui.Page.CanConfirmMaintenance);
        Assert.Equal(2, ui.Handler.AssetCount);
        ui.Handler.OfferPreload = false;
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Assert.False(ui.Page.ShowPreload);
        await ui.PreviewAsync();
        await ui.PrepareAsync();
        await ui.Page.ConfirmCopyCommand.ExecuteAsync(null);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(ui.Target, "extra.bin")));
        Assert.Equal(2, ui.Handler.AssetCount);
    }

    [AvaloniaFact]
    public async Task PunishMaintenance_SkipsOnlyResourcesAndRequiresConfirmationToDelete()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck);
        AddOfficialRecords(ui.Root, "7.0.0");
        await ui.Page.CheckCommand.ExecuteAsync(null);
        var extra = Path.Combine(ui.Root, "extra.bin");
        File.WriteAllText(extra, "user");
        ui.Profile.SkipVerifyFiles = ["EXTRA.bin", "retired.bin", "PGR.exe"];
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        await ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        Assert.Equal("abc", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        Assert.Equal("user", File.ReadAllText(extra));
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        Assert.False(ui.Page.CanConfirmMaintenance);
        Assert.Equal(LanguageService.Format("Launcher.Punish.Skipped", 1), ui.Page.Status);
        ui.Profile.AutoSkipVerifyDelete = true;
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        Assert.Contains("extra.bin", ui.Page.InstallSummary);
        Assert.True(File.Exists(extra));
        ui.Profile.AutoSkipVerifyDelete = false;
        await ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        Assert.True(File.Exists(extra));
        ui.Profile.AutoSkipVerifyDelete = true;
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        await ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        Assert.False(File.Exists(extra));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(ui.Root, "retired.bin")));
        Assert.Equal("abc", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
    }

    [AvaloniaFact]
    public async Task PunishMaintenance_RepairsOnlyAfterConfirmationAndResumesCanceledDownload()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck);
        Assert.False(ui.Page.CanRepair);
        AddOfficialRecords(ui.Root, "7.0.0");
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Assert.True(ui.Page.CanRepair);
        ui.VersionSelection = ("7.0.0", true);
        await ui.Launcher.SelectPunishVersionCommand.ExecuteAsync(null);
        Assert.True(ui.Page.CanConfirmMaintenance, ui.Page.InstallSummary);
        Assert.Equal(1, ui.Handler.ManifestCount);
        Assert.Equal(0, ui.Handler.AssetCount);
        ui.Handler.DelayExtra = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ui.Handler.ExtraCount == 1 && ui.Handler.OriginalCount == 1);
        Assert.False(ui.Page.CanLaunchPunish);
        ui.Page.StopInstallCommand.Execute(null);
        await run;
        Assert.Equal("old", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        Assert.True(ui.Page.CanLaunchPunish);
        ui.Handler.DelayExtra.SetResult();
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        await ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        Assert.Equal(LanguageService.Get("Launcher.RepairDone"), ui.Page.Status);
        Assert.Equal("abc", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(ui.Root, "extra.bin")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(ui.Root, "retired.bin")));
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        Assert.False(ui.Page.CanConfirmMaintenance);
        Assert.Equal(LanguageService.Get("Launcher.Punish.FilesIntact"), ui.Page.Status);
    }

    [AvaloniaFact]
    public async Task PunishMaintenance_RejectsRunningGameAndRevalidatesTamperedCache()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck);
        AddOfficialRecords(ui.Root, "7.0.0");
        await ui.Page.CheckCommand.ExecuteAsync(null);
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        ui.Handler.DelayExtra = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => ui.Handler.ExtraCount == 1);
        ui.GameRunning = true;
        ui.Handler.DelayExtra.SetResult();
        await run;
        Assert.Contains(LanguageService.Get("Launcher.Punish.CloseGame"), ui.Page.InstallSummary, StringComparison.Ordinal);
        Assert.Equal("old", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        ui.GameRunning = false;
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        var cache = Path.Combine(ui.Root, ".McKuro-PGR-cache", "10012", "7.0.0", "extra.bin");
        File.WriteAllText(cache, "wrong");
        await ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        Assert.Equal("old", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        Assert.False(File.Exists(Path.Combine(ui.Root, "extra.bin")));
        await ui.Launcher.RepairPunishFromMenuCommand.ExecuteAsync(null);
        await ui.Page.ConfirmMaintenanceCommand.ExecuteAsync(null);
        Assert.Equal(LanguageService.Get("Launcher.RepairDone"), ui.Page.Status);
        Assert.Equal(1, ui.Handler.OriginalCount);
        Assert.Equal(2, ui.Handler.ExtraCount);
    }

    private sealed class CopyUi : IAsyncDisposable
    {
        private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("McKuro-copy-ui-");
        private readonly HttpClient _http;
        private readonly GameProcessMonitor _monitor = new(isAlive: _ => false, startTimer: false);
        internal readonly FakeUpdater Updater = new();
        internal readonly GameSettings Profile;
        internal readonly UpdatePreviewHandler Handler;
        internal readonly PunishLauncherViewModel Page;
        internal readonly LauncherViewModel Launcher;
        internal readonly LauncherView View;
        internal readonly Window Window;
        internal readonly string Root;
        internal readonly DirectoryInfo Parent;
        internal string Target => Path.Combine(Parent.FullName, "PGR-10012");
        internal string SettingsPath => Path.Combine(_temp.FullName, "profile", "settings.json");
        internal TaskCompletionSource<string?>? Picker;
        internal int Picks;
        internal volatile bool GameRunning;
        internal (string? Version, bool Verify) VersionSelection;
        internal IReadOnlyList<string>? Versions;
        internal Button Prepare => View.FindControl<Button>("PunishPrepareCopyButton")!;
        internal Button Confirm => View.FindControl<Button>("PunishConfirmCopyButton")!;
        internal TextBlock Summary => View.FindControl<TextBlock>("PunishCopyPlan")!;

        internal CopyUi(bool corruptOutput = false, bool withInstaller = true, long extraSize = 5, bool receipt = false,
            string language = "zh-Hans")
        {
            AppServices.Initialize(_temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            LanguageService.Load(language);
            Root = CreatePunishInstallation(_temp, "4.9.0", receipt);
            Parent = _temp.CreateSubdirectory("empty");
            var settings = new SettingsService(_temp.CreateSubdirectory("profile").FullName,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
            Profile = settings.Current.ForGame(KuroGame.Punish);
            Profile.GameRootDir = Root;
            settings.Save();

            // 包本身始终符合差分清单。坏包仅在解压产物与正式包比对时失败。
            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var file = zip.CreateEntry("PGR.exe").Open();
                file.Write(corruptOutput ? "bad"u8 : "abc"u8);
            }
            Handler = new UpdatePreviewHandler { UseArchive = true, Archive = bytes.ToArray(), ExtraSize = extraSize };
            _http = new HttpClient(Handler);
            var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(_http));
            var installer = withInstaller ? new PunishFullInstaller(probe, new DownloadEngine(_http), new UpdateInstaller(), settings) : null;
            Page = new PunishLauncherViewModel(settings, probe, installer)
            {
                GameRunning = () => GameRunning,
                PickVersion = async (reload, _) =>
                {
                    Versions = await reload();
                    return VersionSelection;
                },
                PickInstallFolder = () =>
                {
                    Picks++;
                    return Picker?.Task ?? Task.FromResult<string?>(Parent.FullName);
                },
            };
            Launcher = new LauncherViewModel(Updater, new DownloadEngine(_http), _monitor, withInstaller, Page);
            View = new LauncherView { DataContext = Launcher };
            Window = new Window { Width = 820, Height = 900, Content = View };
            Window.Show();
            Launcher.ApplyStandaloneGameForTest(1);
        }

        internal async Task PreviewAsync()
        {
            await WaitUntilAsync(() => Page.CanCheck && Page.ShowUpdatePreview);
            Click(Window, View.FindControl<Button>("PunishPreviewButton")!);
            await Page.PreviewUpdateCommand.ExecutionTask!;
            Assert.Contains("共 1 个压缩包", Page.UpdatePreviewSummary, StringComparison.Ordinal);
        }

        internal async Task PrepareAsync()
        {
            Assert.True(Prepare.IsEffectivelyVisible && Prepare.IsEffectivelyEnabled);
            Click(Window, Prepare);
            await Page.PrepareCopyCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
        }

        public async ValueTask DisposeAsync()
        {
            Page.StopInstallCommand.Execute(null);
            Picker?.TrySetResult(null);
            Handler.DelayExtra?.TrySetResult();
            if (Page.ConfirmCopyCommand.ExecutionTask is { } install) await install;
            Launcher.SetPageActive(false);
            if (Page.PrepareCopyCommand.ExecutionTask is { } prepare) await prepare;
            if (Page.PreviewUpdateCommand.ExecutionTask is { } preview) await preview;
            Window.Close();
            _monitor.Dispose();
            _http.Dispose();
            _temp.Delete(recursive: true);
        }
    }

    private static IEnumerable<string> LocateNotices(LauncherView view) =>
        view.FindControl<ScrollViewer>("PunishSurface")!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")
            .Where(s => s.Contains("可能要求修复", StringComparison.Ordinal) || s.Contains("may ask you to repair", StringComparison.Ordinal));

    [AvaloniaFact]
    public async Task PunishReceipt_ShowsUpdateCardWithoutVersionMenu()
    {
        var language = LanguageService.Current;
        try
        {
            await using var ui = new CopyUi(withInstaller: false, receipt: true, language: "en-US");
            await WaitUntilAsync(() => ui.Page.CanCheck && ui.Page.ShowUpdatePreview);
            Assert.Null(ui.View.FindControl<TextBlock>("PunishRecordSource"));
            Assert.True(ui.View.FindControl<Border>("LauncherVersionCard")!.IsEffectivelyVisible);
            Assert.Equal("7.0.0", ui.Launcher.VersionCard!.Target);
            Assert.Empty(LocateNotices(ui.View));
            Click(ui.Window, ui.View.FindControl<Button>("LauncherMenuButton")!);
            Assert.Null(ui.View.FindControl<Button>("PunishVersionButton"));
            Assert.False(ui.View.FindControl<Button>("PunishLaunchButton")!.IsEffectivelyVisible);
            Assert.False(ui.View.FindControl<Button>("PunishPrepareButton")!.IsEffectivelyVisible);
            Assert.DoesNotContain(ui.View.GetVisualDescendants().OfType<Button>(),
                b => b.IsEffectivelyVisible && (b.Command == ui.Launcher.CreateDesktopShortcutCommand
                    || b.Command == ui.Launcher.ForceExitGameCommand));
            Click(ui.Window, ui.View.FindControl<Button>("LauncherMenuButton")!);
            Assert.Equal("4.9.0", ui.Page.LocalVersion);
            AddOfficialRecords(ui.Root, "4.9.0");
            await ui.Page.CheckCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(LocateNotices(ui.View));
            Assert.Equal("4.9.0", ui.Page.LocalVersion);
            Assert.Equal(0, ui.Handler.ManifestCount);
            Assert.Equal(0, ui.Handler.AssetCount);
        }
        finally { LanguageService.Load(language); }
    }

    [AvaloniaFact]
    public async Task PunishCopy_RecordSourceChangeClearsStaleEstimateAndRequiresNewCheck()
    {
        await using var ui = new CopyUi(receipt: true);
        await ui.PreviewAsync();
        Assert.NotNull(ui.Launcher.VersionCard);
        Assert.Single(LocateNotices(ui.View)); // 另存期间保留定位提示。
        AddOfficialRecords(ui.Root, "4.9.0");
        await ui.PrepareAsync();
        Assert.False(ui.Page.ShowUpdatePreview || ui.Page.CanConfirmCopy || ui.Confirm.IsEffectivelyVisible);
        Assert.Null(ui.Launcher.VersionCard);
        Assert.Equal("—", ui.Page.LocalVersion);
        Assert.Null(ui.Page.InstalledVersion);
        Assert.Equal(LanguageService.Get("Launcher.Punish.PreviewChanged"), ui.Page.Status);
        Assert.Empty(ui.Parent.EnumerateFileSystemInfos());
        Assert.Equal(0, ui.Handler.AssetCount);

        await ui.Page.CheckCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(ui.Launcher.VersionCard);
        Assert.True(ui.Page.ShowUpdatePreview);
        Assert.Empty(LocateNotices(ui.View));
        Assert.False(ui.Page.CanConfirmCopy);
        File.WriteAllText(Path.Combine(ui.Root, "launcherDownloadConfig/default.json"), """{"packName":"default","version":"4.8.0"}""");
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(ui.Launcher.VersionCard);
        Assert.False(ui.Page.ShowUpdatePreview);
        Assert.Equal(LanguageService.Get("Launcher.Punish.Unknown"), ui.Page.Status);
    }

    [AvaloniaFact]
    public async Task Punish_AutoCheckIsSilentAndOnlyNewerPreloadShowsVersion()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck && ui.Page.ShowUpdatePreview);
        AddOfficialRecords(ui.Root, "7.0.0");
        ui.Page.OnNavigatedTo();
        await WaitUntilAsync(() => ui.Page.CanCheck && ui.Page.LocalVersion == "7.0.0");
        var card = ui.View.FindControl<Border>("LauncherVersionCard")!;
        Assert.False(card.IsEffectivelyVisible);
        Assert.False(ui.Page.ShowStatusBar);
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Assert.Equal(LanguageService.Get("Launcher.Latest"), ui.Page.Status);
        ui.Handler.Predownload = """{"resourcePacks":{"default":{"version":"7.1.0"}}}""";
        ui.Page.OnNavigatedTo();
        await WaitUntilAsync(() => ui.Page.CanCheck);
        Assert.True(card.IsEffectivelyVisible);
        Assert.Equal("7.1.0", ui.Launcher.VersionCard!.Target);
        Assert.Equal("7.0.0", ui.Page.ServerVersion);
        Assert.False(ui.Page.ShowStatusBar);
        ui.Window.UpdateLayout();
        var launch = ui.View.FindControl<Button>("PunishLaunchButton")!;
        Assert.Equal(new CornerRadius(26), launch.CornerRadius);
        Assert.Contains(launch.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "v7.0.0");
        ui.Handler.Predownload = """{"resourcePacks":{"default":{"version":"6.0.0"}}}""";
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Assert.False(card.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task PunishLaunchButton_ShowsReadableSessionStateAndVersion()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck && ui.Page.ShowUpdatePreview);
        var launch = ui.View.FindControl<Button>("PunishLaunchButton")!;
        var monitor = AppServices.PunishMonitor;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                ui.Window.RequestedThemeVariant = theme;
                foreach (var (state, key) in new[]
                {
                    (GameSessionState.Launching, "Launcher.StateLaunching"),
                    (GameSessionState.InGame, "Launcher.StateInGame"),
                    (GameSessionState.Idle, "Launcher.Launch"),
                })
                {
                    monitor.RaiseStateForTesting(state);
                    Dispatcher.UIThread.RunJobs();
                    ui.Window.UpdateLayout();
                    var labels = launch.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
                    Assert.Equal(state == GameSessionState.Idle, launch.IsEffectivelyEnabled);
                    Assert.Equal(1, launch.Opacity);
                    Assert.Contains(labels, t => t.Text == LanguageService.Get(key));
                    Assert.Contains(labels, t => t.Text == "v4.9.0");
                    Assert.All(labels, label =>
                    {
                        var brush = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(label.Foreground);
                        Assert.True(brush.Color is { A: 255, R: >= 210, G: >= 210, B: >= 210 }, $"{label.Text}: {brush.Color}");
                    });
                }
            }
        }
        finally { monitor.RaiseStateForTesting(GameSessionState.Idle); }
    }

    [AvaloniaFact]
    public async Task PunishStatus_AutoHidesAndRepeatingTheSameMessageShowsItAgain()
    {
        await using var ui = new CopyUi();
        await WaitUntilAsync(() => ui.Page.CanCheck && ui.Page.ShowUpdatePreview);
        var status = ui.View.FindControl<TextBlock>("PunishStatus")!;
        Assert.False(status.IsEffectivelyVisible);
        Assert.NotNull(ui.Page.VersionCard);
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Assert.True(status.IsEffectivelyVisible);
        var message = ui.Page.Status;
        Assert.Equal(LanguageService.Format("Launcher.NewVersion", "7.0.0"), message);
        await WaitUntilAsync(() => !status.IsEffectivelyVisible);
        Assert.True(ui.Page.ShowUpdatePreview);
        ui.Page.Status = message;
        Assert.True(status.IsEffectivelyVisible);
        ui.Page.SetPageActive(false);
        Assert.False(status.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task PunishCheck_MissingPackAndUnfinishedMoveWithdrawCopyUntilStable()
    {
        await using var ui = new CopyUi();
        await ui.PreviewAsync();
        await ui.PrepareAsync();
        Assert.True(ui.Page.CanConfirmCopy);
        var status = ui.View.FindControl<TextBlock>("PunishStatus")!;
        var manifests = ui.Handler.ManifestCount;
        File.Delete(Path.Combine(ui.Root, "launcherDownloadConfig/default.json"));
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("缺少分包版本记录", status.Text, StringComparison.Ordinal);
        Assert.False(ui.Page.CanConfirmCopy || ui.Confirm.IsEffectivelyVisible || ui.Page.ShowUpdatePreview);
        Assert.Equal("—", ui.Page.LocalVersion);
        AddOfficialRecords(ui.Root, "4.9.0");
        var cache = Directory.CreateDirectory(Path.Combine(ui.Root, "launcherDownload"));
        var download = Path.Combine(cache.FullName, "launcherDownloadConfig.json");
        File.WriteAllText(download, """{"appId":"10012","bundleStates":{"default":{"state":"moving"}}}""");
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("安装或修复尚未完成", status.Text, StringComparison.Ordinal);
        Assert.False(ui.Page.ShowUpdatePreview || ui.Page.ShowCopy || ui.Page.CanConfirmCopy);
        Assert.Equal("—", ui.Page.LocalVersion);
        File.Delete(download);
        await ui.Page.CheckCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("4.9.0", ui.Page.LocalVersion);
        Assert.True(ui.Page.ShowUpdatePreview);
        Assert.False(ui.Page.CanConfirmCopy || ui.Page.ShowCopy);
        Assert.Equal(manifests, ui.Handler.ManifestCount);
        Assert.Equal(0, ui.Handler.AssetCount);
        Assert.Empty(ui.Parent.EnumerateFileSystemInfos());
    }

    [AvaloniaFact]
    public async Task PunishCopy_CancelAfterNavigation_ResumesOnlyAfterConfirmationWithoutRelinking()
    {
        await using var ui = new CopyUi();
        var original = Directory.GetFiles(ui.Root, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        var entries = Directory.GetFileSystemEntries(ui.Root, "*", SearchOption.AllDirectories).Order().ToArray();
        var settings = File.ReadAllBytes(ui.SettingsPath);
        var game = new GameSwitchProbe(ui.Launcher);
        var cancel = ui.View.FindControl<Button>("PunishCancelPreviewButton")!;
        var progress = ui.View.FindControl<ProgressBar>("PunishCopyProgress")!;
        await WaitUntilAsync(() => ui.Page.CanCheck && ui.Page.ShowUpdatePreview);
        Assert.Empty(LocateNotices(ui.View));
        await ui.PreviewAsync();
        Assert.Equal(0, ui.Picks);
        Assert.Equal("另存新版…", ui.Prepare.Content);
        Assert.False(ui.Confirm.IsEffectivelyVisible);
        await ui.PrepareAsync();
        Assert.True(ui.Confirm.IsEffectivelyVisible && ui.Confirm.IsEffectivelyEnabled, ui.Summary.Text);
        Assert.Equal("确认生成副本", ui.Confirm.Content);
        Assert.Contains("库洛启动器", Assert.Single(LocateNotices(ui.View)), StringComparison.Ordinal);
        Assert.Contains($"4.9.0 → 7.0.0 · 预计下载 {ui.Handler.Archive.Length + 5} B", ui.Summary.Text, StringComparison.Ordinal);
        Assert.Contains("完整新版及缓存还需", ui.Summary.Text, StringComparison.Ordinal);
        // 副本预算包含文件系统预留量，不能沿用仅几百字节的原地估算。
        Assert.Contains(" MB，目标盘可用", ui.Summary.Text, StringComparison.Ordinal);
        Assert.Contains(ui.Target, ui.Summary.Text, StringComparison.Ordinal);
        Assert.False(ui.View.FindControl<TextBlock>("PunishPreviewSummary")!.IsEffectivelyVisible);
        Assert.Empty(ui.Parent.EnumerateFileSystemInfos());
        Assert.Equal(0, ui.Handler.AssetCount);
        Assert.False(ui.Page.ShowInstall || ui.Page.CanConfirm);

        // 等待解压成功、散文件尚未下载，切到其他页再返回，仍然能看到进度和取消入口。
        ui.Handler.DelayExtra = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var stages = new List<string>();
        ui.Page.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ui.Page.InstallSummary)) stages.Add(ui.Page.InstallSummary);
        };
        Click(ui.Window, ui.Confirm);
        await WaitUntilAsync(() => ui.Handler.ExtraCount == 1 || !ui.Page.IsInstalling);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ui.Page.IsInstalling, ui.Summary.Text);
        Assert.Contains("正在处理更新包 1/1…", stages);
        Assert.False(Directory.Exists(ui.Target));
        ui.Launcher.SetPageActive(false);
        Assert.True(ui.Launcher.IsOperationRunning);
        ui.Launcher.OnNavigatedTo();
        Dispatcher.UIThread.RunJobs();
        Assert.True(progress.IsEffectivelyVisible && cancel.IsEffectivelyVisible && cancel.IsEffectivelyEnabled);
        Assert.False(game.IsEffectivelyEnabled);
        Assert.Null(ui.View.FindControl<ComboBox>("PunishChannelPicker"));
        Assert.False(ui.View.FindControl<Button>("PunishCheckButton")!.IsEffectivelyEnabled);
        ui.Launcher.ApplyStandaloneGameForTest(0);
        ui.Page.ChannelIndex = 1;
        ui.Page.ClearDirectoryCommand.Execute(null);
        Assert.Equal(1, ui.Launcher.GameIndex);
        Assert.Equal(0, ui.Page.ChannelIndex);
        Assert.Equal(ui.Root, ui.Page.GameRootDir);
        Click(ui.Window, cancel);
        await ui.Page.ConfirmCopyCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(LanguageService.Get("Launcher.Punish.CopyStopped"), ui.Summary.Text);
        Assert.False(ui.Confirm.IsEffectivelyVisible);
        Assert.False(Directory.Exists(ui.Target));
        Assert.True(game.IsEffectivelyEnabled);
        await ui.Page.ConfirmCopyCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, ui.Handler.ExtraCount);

        await ui.PrepareAsync();
        Assert.Equal(2, ui.Picks);
        Assert.Contains("预计下载 5 B", ui.Summary.Text, StringComparison.Ordinal);
        Assert.Equal(1, ui.Handler.ExtraCount);
        Click(ui.Window, ui.Confirm);
        await WaitUntilAsync(() => ui.Handler.ExtraCount == 2 || !ui.Page.IsInstalling);
        Assert.True(ui.Page.IsInstalling, ui.Summary.Text);
        ui.Launcher.SetPageActive(false);
        ui.Handler.DelayExtra.SetResult();
        await ui.Page.ConfirmCopyCommand.ExecutionTask!;
        ui.Launcher.OnNavigatedTo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(LanguageService.Format("Launcher.Punish.CopyComplete", ui.Target), ui.View.FindControl<TextBlock>("PunishStatus")!.Text);
        Assert.Single(LocateNotices(ui.View)); // 原目录仍关联，提示针对刚生成的副本。
        Assert.False(ui.Prepare.IsEffectivelyVisible || ui.Confirm.IsEffectivelyVisible || progress.IsEffectivelyVisible);
        Assert.Equal(1, ui.Handler.ArchiveCount);
        Assert.Equal(0, ui.Handler.OriginalCount);
        Assert.Equal("abc", File.ReadAllText(Path.Combine(ui.Target, "PGR.exe")));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(ui.Target, "extra.bin")));
        Assert.False(File.Exists(Path.Combine(ui.Target, "retired.bin")));
        Assert.False(File.Exists(Path.Combine(ui.Target, OfficialLauncherRecordService.InstalledConfigFileName)));
        Assert.Equal(entries, Directory.GetFileSystemEntries(ui.Root, "*", SearchOption.AllDirectories).Order());
        foreach (var (path, bytes) in original) Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(ui.Root, ui.Page.GameRootDir);
        Assert.Equal("4.9.0", ui.Page.LocalVersion);
        Assert.Equal(settings, File.ReadAllBytes(ui.SettingsPath));
        Assert.Equal(0, ui.Updater.InstallCalls);
        Assert.Equal(0, ui.Updater.LaunchCalls);
    }

    [AvaloniaFact]
    public async Task PunishCopy_BadArchiveRequiresNewSelectionAndExplicitOriginalFileConsent()
    {
        await using var ui = new CopyUi(corruptOutput: true);
        await ui.PreviewAsync();
        await ui.PrepareAsync();
        Click(ui.Window, ui.Confirm);
        await ui.Page.ConfirmCopyCommand.ExecutionTask!;
        Assert.Equal(LanguageService.Get("Launcher.Punish.CopyRejected"), ui.Summary.Text);
        Assert.False(ui.Confirm.IsEffectivelyVisible);
        Assert.Equal(1, ui.Handler.ArchiveCount);
        Assert.False(Directory.Exists(ui.Target));
        var checks = ui.Handler.IndexCount;
        await ui.Page.ConfirmCopyCommand.ExecuteAsync(null);
        Assert.Equal(checks, ui.Handler.IndexCount);
        Assert.Equal(0, ui.Handler.OriginalCount);
        await ui.PrepareAsync();
        Assert.Equal(2, ui.Picks);
        Assert.Contains("预计下载 8 B", ui.Summary.Text, StringComparison.Ordinal);
        Assert.Contains("1 个更新包无法使用。确认后将改为下载对应原文件", ui.Summary.Text, StringComparison.Ordinal);
        Assert.Equal(0, ui.Handler.OriginalCount);
        Click(ui.Window, ui.Confirm);
        await ui.Page.ConfirmCopyCommand.ExecutionTask!;
        Assert.Equal(1, ui.Handler.OriginalCount);
        Assert.Equal(1, ui.Handler.ArchiveCount);
        Assert.Equal("abc", File.ReadAllText(Path.Combine(ui.Target, "PGR.exe")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(ui.Root, "PGR.exe")));
        Assert.Equal(ui.Root, ui.Page.GameRootDir);
    }

    [AvaloniaFact]
    public async Task PunishCopy_LatePickerCannotReviveApprovalAfterLeavingAndReturning()
    {
        await using var ui = new CopyUi();
        await ui.PreviewAsync();
        await ui.PrepareAsync();
        Assert.True(ui.Confirm.IsEffectivelyVisible);
        ui.Picker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(ui.Window, ui.Prepare);
        Assert.True(ui.Page.IsPreparing);
        Assert.False(ui.Page.CanConfirmCopy);
        ui.Launcher.SetPageActive(false);
        ui.Launcher.OnNavigatedTo();
        await ui.PreviewAsync();
        var checks = ui.Handler.IndexCount;
        ui.Picker.SetResult(ui.Parent.FullName);
        await ui.Page.PrepareCopyCommand.ExecutionTask!;
        await ui.Page.ConfirmCopyCommand.ExecuteAsync(null);
        Assert.Equal(checks, ui.Handler.IndexCount);
        Assert.True(ui.Prepare.IsEffectivelyVisible);
        Assert.False(ui.Confirm.IsEffectivelyVisible);
        Assert.Contains("共 1 个压缩包", ui.Page.UpdatePreviewSummary, StringComparison.Ordinal);
        Assert.Equal(0, ui.Handler.AssetCount);
        Assert.Empty(ui.Parent.EnumerateFileSystemInfos());
    }

    [AvaloniaFact]
    public async Task PunishCopy_InsufficientDestinationSpaceDoesNotAllowConfirmation()
    {
        await using var ui = new CopyUi(extraSize: 1L << 60);
        await ui.PreviewAsync();
        await ui.PrepareAsync();
        Assert.Contains(LanguageService.Get("Launcher.Punish.LowSpace"), ui.Summary.Text, StringComparison.Ordinal);
        Assert.False(ui.Confirm.IsEffectivelyVisible);
        await ui.Page.ConfirmCopyCommand.ExecuteAsync(null);
        Assert.Equal(0, ui.Handler.AssetCount);
        Assert.Empty(ui.Parent.EnumerateFileSystemInfos());
    }

    [AvaloniaFact]
    public async Task PunishCopy_WithoutInstallerKeepsPreviewReadOnly()
    {
        await using var ui = new CopyUi(withInstaller: false);
        await ui.PreviewAsync();
        Assert.Empty(LocateNotices(ui.View));
        Assert.False(ui.Prepare.IsEffectivelyVisible || ui.Confirm.IsEffectivelyVisible);
        await ui.Page.PrepareCopyCommand.ExecuteAsync(null);
        await ui.Page.ConfirmCopyCommand.ExecuteAsync(null);
        Assert.Equal(0, ui.Picks);
        Assert.Equal(0, ui.Handler.AssetCount);
    }

    private sealed class FullInstallHandler : HttpMessageHandler
    {
        internal int DownloadCount;
        internal int ManifestCount;
        internal TaskCompletionSource AllowDownload { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            const string cdn = "https://zspms-alicdn-gamestarter.kurogame.com/";
            const string prefix = "launcher/game/G148/10003/7.0.0/";
            const string manifest = """{"resource":[{"dest":"PGR.exe","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"}]}""";
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(manifest)));
            var url = request.RequestUri!.AbsoluteUri;
            static HttpResponseMessage Ok(string text) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(text) };
            if (url.EndsWith("/index.json", StringComparison.Ordinal)) return Ok($$$"""
                {"cdnList":[{"url":"{{{cdn}}}","P":1}],"config":{"keyFileCheckList":["PGR.exe"]},
                 "bundles":{"default":{"resourcePacks":["default"]}},
                 "resourcePacks":{"default":{"version":"7.0.0","size":3,"unCompressSize":3,
                   "indexFile":"{{{prefix}}}a/default/indexFile.json","indexFileMd5":"{{{hash}}}","baseUrl":"{{{prefix}}}b/zip/"}}
                }
                """);
            if (url == cdn + prefix + "a/default/indexFile.json")
            {
                Interlocked.Increment(ref ManifestCount);
                return Ok(manifest);
            }
            Assert.Equal(cdn + prefix + "b/zip/PGR.exe", url);
            Interlocked.Increment(ref DownloadCount);
            await AllowDownload.Task.WaitAsync(ct);
            return Ok("abc");
        }
    }

    private sealed class ArchiveInstallHandler : HttpMessageHandler
    {
        private const string Cdn = "https://zspms-alicdn-gamestarter.kurogame.com/";
        private const string Full = "launcher/game/G148/10003/7.0.0/a/default/";
        private const string Compressed = Full + "7.0.0/";
        private const string Origin = "launcher/game/G148/10003/7.0.0/b/zip/";
        private readonly byte[] _first = Archive("PGR.exe", "abc"u8.ToArray());
        // 包本身通过校验，但解压后的同长度文本与正式清单不同。
        private readonly byte[] _second = Archive("data.bin", "bad"u8.ToArray());
        private readonly byte[] _fullManifest;
        private readonly byte[] _zipManifest;
        private readonly byte[] _index;
        internal int ZipChecks;
        internal List<string> Assets { get; } = [];
        internal int DownloadBytes => _first.Length + _second.Length + 5;

        internal ArchiveInstallHandler()
        {
            var exe = Row("PGR.exe", "abc"u8.ToArray());
            var data = Row("data.bin", "xyz"u8.ToArray());
            var extra = "hello"u8.ToArray();
            _fullManifest = System.Text.Encoding.UTF8.GetBytes($$"""
                {"resource":[{{exe}},{{data}},{{Row("extra.bin", extra)}}]}
                """);
            _zipManifest = System.Text.Encoding.UTF8.GetBytes($$"""
                {"resource":[{{Row("0.krzip", _first)}},{{Row("1.krzip", _second)}},{{Row("extra.bin", extra, loose: true)}}],
                 "zipInfos":[{"dest":"0.krzip","entries":[{{exe}}]},{"dest":"1.krzip","entries":[{{data}}]}],"deleteFiles":[]}
                """);
            _index = System.Text.Encoding.UTF8.GetBytes($$$"""
                {"cdnList":[{"url":"{{{Cdn}}}","P":1}],"config":{"keyFileCheckList":["PGR.exe"]},
                 "bundles":{"default":{"resourcePacks":["default"]}},
                 "resourcePacks":{"default":{"version":"7.0.0","size":11,"unCompressSize":11,
                   "indexFile":"{{{Full}}}indexFile.json","indexFileMd5":"{{{Hash(_fullManifest)}}}","baseUrl":"{{{Origin}}}",
                   "zipConfig":{"version":"7.0.0","size":{{{DownloadBytes}}},"unCompressSize":6,
                     "indexFile":"{{{Compressed}}}indexFile.json","indexFileMd5":"{{{Hash(_zipManifest)}}}",
                     "baseUrl":"{{{Compressed}}}resources"}}
                }}
                """);
        }

        private static string Hash(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes));

        private static string Row(string name, byte[] bytes, bool loose = false)
        {
            var source = loose ? $"\"fromFolder\":\"{Origin}\"," : "";
            return $$"""{"dest":"{{name}}",{{source}}"size":{{bytes.Length}},"md5":"{{Hash(bytes)}}"}""";
        }

        private static byte[] Archive(string name, byte[] text)
        {
            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var file = zip.CreateEntry(name).Open();
                file.Write(text);
            }
            return bytes.ToArray();
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static Task<HttpResponseMessage> Ok(byte[] bytes) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new ByteArrayContent(bytes) });
            var url = request.RequestUri!.AbsoluteUri;
            if (url.EndsWith("/index.json", StringComparison.Ordinal)) return Ok(_index);
            if (url == Cdn + Full + "indexFile.json") return Ok(_fullManifest);
            if (url == Cdn + Compressed + "indexFile.json")
            {
                Interlocked.Increment(ref ZipChecks);
                return Ok(_zipManifest);
            }
            lock (Assets) Assets.Add(Path.GetFileName(url));
            return url switch
            {
                Cdn + Compressed + "resources/0.krzip" => Ok(_first),
                Cdn + Compressed + "resources/1.krzip" => Ok(_second),
                Cdn + Origin + "data.bin" => Ok("xyz"u8.ToArray()),
                Cdn + Origin + "extra.bin" => Ok("hello"u8.ToArray()),
                _ => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound)),
            };
        }
    }

    [AvaloniaFact]
    public async Task PunishFullInstall_BadArchiveRequiresNewPreflightAndExplicitOriginalFileConsent()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-install-zip-ui-");
        var parent = temp.CreateSubdirectory("empty");
        var target = Path.Combine(parent.FullName, "PGR-10012");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        var handler = new ArchiveInstallHandler();
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var installer = new PunishFullInstaller(probe, new DownloadEngine(http), new UpdateInstaller(), settings);
        var picks = 0;
        var page = new PunishLauncherViewModel(settings, probe, installer)
        {
            PickInstallFolder = () => { picks++; return Task.FromResult<string?>(parent.FullName); },
        };
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var vm = new LauncherViewModel(new FakeUpdater(), new DownloadEngine(http), monitor, true, page);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 820, Height = 960, Content = view };
        try
        {
            window.Show();
            var prepare = view.FindControl<Button>("PunishPrepareButton")!;
            var confirm = view.FindControl<Button>("PunishConfirmButton")!;
            var summary = view.FindControl<TextBlock>("PunishPlan")!;
            vm.ApplyStandaloneGameForTest(1);
            await WaitUntilAsync(() => page.CanCheck);
            Assert.False(confirm.IsEffectivelyVisible);
            Assert.Equal(0, handler.ZipChecks);
            Click(window, prepare);
            await page.PrepareInstallCommand.ExecutionTask!;
            Assert.True(confirm.IsEffectivelyVisible && confirm.IsEffectivelyEnabled, summary.Text);
            Assert.True(summary.IsEffectivelyVisible);
            Assert.Contains("安装后共 3 个文件，11 B", summary.Text, StringComparison.Ordinal);
            Assert.Contains("共 2 个压缩包，待处理 2 个", summary.Text, StringComparison.Ordinal);
            Assert.Contains($"待下载散文件 1 个，本次预计下载总量 {handler.DownloadBytes} B", summary.Text, StringComparison.Ordinal);
            Assert.Contains(" MB，可用 ", summary.Text, StringComparison.Ordinal);
            Assert.Contains(target, summary.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("无法使用", summary.Text, StringComparison.Ordinal);
            Assert.Empty(parent.EnumerateFileSystemInfos());
            Assert.Empty(handler.Assets);

            var stages = new List<string>();
            page.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(page.InstallSummary)) stages.Add(page.InstallSummary);
            };
            Click(window, confirm);
            await page.ConfirmInstallCommand.ExecutionTask!;
            Assert.Contains("正在解压安装包 1/2…", stages);
            Assert.Contains("正在解压安装包 2/2…", stages);
            Assert.Contains("需再次确认才会下载对应原文件", summary.Text, StringComparison.Ordinal);
            Assert.False(confirm.IsEffectivelyVisible);
            Assert.Empty(page.GameRootDir);
            Assert.False(Directory.Exists(target));
            var checks = handler.ZipChecks;
            await page.ConfirmInstallCommand.ExecuteAsync(null);
            Assert.Equal(checks, handler.ZipChecks);
            Assert.Equal(new[] { "0.krzip", "1.krzip" }, handler.Assets);

            Click(window, prepare);
            await page.PrepareInstallCommand.ExecutionTask!;
            Assert.Equal(2, picks);
            Assert.True(handler.ZipChecks > checks);
            Assert.True(confirm.IsEffectivelyVisible && confirm.IsEffectivelyEnabled, summary.Text);
            Assert.True(summary.IsEffectivelyVisible);
            Assert.Contains("共 2 个压缩包，待处理 0 个", summary.Text, StringComparison.Ordinal);
            Assert.Contains("待下载散文件 2 个，本次预计下载总量 8 B", summary.Text, StringComparison.Ordinal);
            Assert.Contains("1 个压缩包无法使用。再次确认后将改为下载对应原文件", summary.Text, StringComparison.Ordinal);
            Assert.Equal(new[] { "0.krzip", "1.krzip" }, handler.Assets);
            Assert.False(Directory.Exists(target));
            Click(window, confirm);
            await page.ConfirmInstallCommand.ExecutionTask!;
            Assert.Equal(new[] { "0.krzip", "1.krzip", "data.bin", "extra.bin" }, handler.Assets.Order(StringComparer.Ordinal));
            Assert.Equal(target, page.GameRootDir);
            Assert.Equal("abc", File.ReadAllText(Path.Combine(target, "PGR.exe")));
            Assert.Equal("xyz", File.ReadAllText(Path.Combine(target, "data.bin")));
            Assert.Equal("hello", File.ReadAllText(Path.Combine(target, "extra.bin")));
            Assert.Null(page.VersionCard);
            Assert.False(prepare.IsEffectivelyVisible || confirm.IsEffectivelyVisible);
        }
        finally
        {
            page.StopInstallCommand.Execute(null);
            if (page.ConfirmInstallCommand.ExecutionTask is { } install) await install;
            vm.SetPageActive(false);
            if (page.PrepareInstallCommand.ExecutionTask is { } prepare) await prepare;
            window.Close();
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PunishPreflight_LatePickerAfterLeavingCannotCreateAConfirmation()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-picker-late-");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        var handler = new FullInstallHandler();
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var installer = new PunishFullInstaller(probe, new DownloadEngine(http), new UpdateInstaller(), settings);
        var selection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = new PunishLauncherViewModel(settings, probe, installer) { PickInstallFolder = () => selection.Task };
        try
        {
            page.OnNavigatedTo();
            await WaitUntilAsync(() => page.CanCheck);
            var preparing = page.PrepareInstallCommand.ExecuteAsync(null);
            Assert.True(page.IsPreparing);
            page.SetPageActive(false);
            page.OnNavigatedTo();
            selection.SetResult(temp.FullName);
            await preparing;
            await page.ConfirmInstallCommand.ExecuteAsync(null);
            Assert.False(page.CanConfirm);
            Assert.Equal(0, handler.ManifestCount);
            Assert.Equal(0, handler.DownloadCount);
            Assert.Empty(temp.EnumerateFileSystemInfos());
        }
        finally
        {
            page.SetPageActive(false);
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PunishFullInstall_RequiresFreshConfirmation_StopsAndResumesOnlySelectedChannel()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-install-ui-");
        var parent = temp.CreateSubdirectory("empty");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        settings.Current.ForGame(KuroGame.Punish).GameRootDir = parent.FullName;
        var handler = new FullInstallHandler();
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var installer = new PunishFullInstaller(probe, new DownloadEngine(http), new UpdateInstaller(), settings);
        var page = new PunishLauncherViewModel(settings, probe, installer)
        {
            PickInstallFolder = () => throw new InvalidOperationException("应使用设置页选定的空目录"),
        };
        var updater = new FakeUpdater();
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true, page);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 820, Height = 860, Content = view };
        try
        {
            window.Show();
            var game = new GameSwitchProbe(vm);
            var prepare = view.FindControl<Button>("PunishPrepareButton")!;
            var confirm = view.FindControl<Button>("PunishConfirmButton")!;
            var stop = view.FindControl<Button>("PunishStopButton")!;
            game.SelectedIndex = 1;
            await WaitUntilAsync(() => page.CanCheck);
            Assert.True(page.ShowInstall);
            Assert.False(page.CanLaunchPunish);
            Assert.Equal(0, handler.ManifestCount);
            Assert.False(confirm.IsEffectivelyVisible);
            Click(window, prepare);
            await WaitUntilAsync(() => !page.IsPreparing);
            Assert.True(confirm.IsEffectivelyVisible, page.InstallSummary);
            var target = Path.Combine(parent.FullName, "PGR-10012");
            Assert.Contains(target, view.FindControl<TextBlock>("PunishPlan")!.Text, StringComparison.Ordinal);
            Assert.Contains("完整包 3 B，待补文件 3 B", view.FindControl<TextBlock>("PunishPlan")!.Text, StringComparison.Ordinal);
            Assert.Contains("库洛启动器", Assert.Single(LocateNotices(view)), StringComparison.Ordinal);
            Assert.Empty(parent.EnumerateFileSystemInfos());
            Assert.Equal(0, handler.DownloadCount);
            Assert.Null(view.FindControl<ComboBox>("PunishChannelPicker"));
            page.ChannelIndex = 1;
            page.ChannelIndex = 0;
            await WaitUntilAsync(() => page.CanCheck);
            await page.ConfirmInstallCommand.ExecuteAsync(null);
            Assert.False(confirm.IsEffectivelyVisible);
            Assert.Equal(0, handler.DownloadCount);
            Click(window, prepare);
            await WaitUntilAsync(() => page.CanConfirm && !page.IsPreparing);
            Click(window, confirm);
            await WaitUntilAsync(() => handler.DownloadCount == 1);
            Assert.False(game.IsEffectivelyEnabled);
            Assert.Null(view.FindControl<ComboBox>("PunishChannelPicker"));
            Assert.False(Directory.Exists(target));
            vm.ApplyStandaloneGameForTest(0);
            page.ChannelIndex = 1;
            Assert.Equal(1, vm.GameIndex);
            Assert.Equal(0, page.ChannelIndex);
            Click(window, stop);
            await WaitUntilAsync(() => !page.IsInstalling);
            Assert.Equal(parent.FullName, page.GameRootDir);
            Assert.False(Directory.Exists(target));
            Assert.Equal(LanguageService.Get("Launcher.Punish.Stopped"), page.InstallSummary);
            handler.AllowDownload.SetResult();
            Click(window, prepare);
            await WaitUntilAsync(() => page.CanConfirm && !page.IsPreparing);
            Click(window, confirm);
            await WaitUntilAsync(() => !page.IsInstalling);
            Assert.Equal(target, page.GameRootDir);
            Assert.Equal("abc", File.ReadAllText(Path.Combine(target, "PGR.exe")));
            Assert.Null(page.VersionCard);
            Assert.False(prepare.IsEffectivelyVisible);
            Assert.True(game.IsEffectivelyEnabled);
            settings.Reload();
            Assert.Equal(target, settings.Current.ForGame(KuroGame.Punish).GameRootDir);
            Assert.Empty(settings.Current.GameRootDir);
            Assert.Equal(0, updater.InstallCalls);
            await page.CheckCommand.ExecuteAsync(null);
            Assert.Equal("7.0.0", page.LocalVersion);
            Assert.Empty(LocateNotices(view));
            Assert.Null(page.VersionCard);
            page.ChannelIndex = 1;
            Assert.Empty(page.GameRootDir);
            Assert.Null(page.VersionCard);
            Assert.True(prepare.IsEffectivelyVisible);
        }
        finally
        {
            handler.AllowDownload.TrySetResult();
            if (page.ConfirmInstallCommand.ExecutionTask is { } task) await task;
            vm.SetPageActive(false);
            window.Close();
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WavesLauncher_LocatesOfficialInstallationAndRefreshesSettings(bool openHomeFirst)
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-waves-auto-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var settings = AppServices.Settings.Current;
        var original = (settings.OfficialLauncherDir, settings.GameRootDir, settings.ServerType, settings.SelectedGame, settings.WavesGameEnabled);
        using var http = new HttpClient(new Handler());
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var updater = new FakeUpdater();
        try
        {
            var container = temp.CreateSubdirectory("launcher");
            var version = container.CreateSubdirectory("3.2.0.2");
            File.WriteAllText(Path.Combine(container.FullName, "launcher.exe"), "fixture");
            File.WriteAllText(Path.Combine(version.FullName, "launcher_main.exe"), "fixture");
            File.WriteAllText(Path.Combine(version.CreateSubdirectory("Assets").FullName, "KRApp.conf"),
                OfficialLauncherSettingsViewTests.BuildConf());
            var root = container.CreateSubdirectory("Wuthering Waves Game").FullName;
            File.WriteAllText(Path.Combine(root, GamePathResolver.ExeRootName), "fixture");
            File.WriteAllText(Path.Combine(root, "launcherDownloadConfig.json"),
                """{"appId":"10003","state":"","bundles":{"HD":{"version":"4.0.0","state":""}}}""");
            settings.OfficialLauncherDir = container.FullName;
            settings.ServerType = GameServerType.Unknown;
            settings.GameRootDir = "";
            settings.WavesGameEnabled = true;
            settings.SelectedGame = 0;
            var page = new SettingsViewModel();
            var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true);
            Assert.False(vm.ShowLaunchButton);
            if (openHomeFirst && OperatingSystem.IsWindows())
            {
                var home = new HomeViewModel();
                home.SetPageActive(true);
                home.OnNavigatedTo();
                await WaitUntilAsync(() => home.IsInstalled);
                Assert.Equal(root, settings.GameRootDir);
                Assert.Equal(0, updater.CheckCalls);
                home.SetPageActive(false);
            }
            vm.OnNavigatedTo();
            await WaitUntilAsync(() => vm.ShowLaunchButton);
            Assert.Equal(root, settings.GameRootDir);
            Assert.Equal(1, updater.CheckCalls);
            vm.SetPageActive(false);
            page.OnNavigatedTo();
            Assert.Equal(root, page.GameRootDir);
            Assert.Equal(1, page.SelectedServerIndex);
            await WaitUntilAsync(() => !page.IsOfficialLauncherBusy);
            Assert.Contains(page.VisibleOfficialGames, item => item.Directory == root);
            Assert.Equal(0, updater.InstallCalls);
            Assert.Equal(0, updater.LaunchCalls);
        }
        finally
        {
            (settings.OfficialLauncherDir, settings.GameRootDir, settings.ServerType, settings.SelectedGame, settings.WavesGameEnabled) = original;
            AppServices.Settings.Save();
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PunishVersionArt_FollowsOfficialBackgroundAndHidesForCustomVideo()
    {
        var temp = Directory.CreateTempSubdirectory("mckuro-version-art-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = AppServices.Settings.Current;
        var original = (settings.SelectedGame, settings.BackgroundVideoMode, settings.BackgroundVideoEnabled, settings.CustomBackgroundVideoPath);
        using var http = new HttpClient(new Handler());
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var page = new PunishLauncherViewModel(new SettingsService(temp.FullName),
            new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http)));
        var slogan = Path.Combine(AppContext.BaseDirectory, "Assets", "pgr", "arenaIcon.png");
        var vm = new LauncherViewModel(new FakeUpdater(), new DownloadEngine(http), monitor, true, page,
            launcherBackgroundLoader: (game, server, _) => Task.FromResult<LauncherBackgroundData?>(new()
            {
                BackgroundFileType = 2, BackgroundFile = "fixture.mp4",
                Slogan = game == KuroGame.Punish && server == GameServerType.Official ? slogan : "",
            }));
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Content = view, Width = 824, Height = 471 };
        try
        {
            settings.SelectedGame = 1;
            settings.BackgroundVideoMode = 0;
            settings.BackgroundVideoEnabled = true;
            vm.SetPageActive(true);
            window.Show();
            vm.OnNavigatedTo();
            await vm.PunishBackgroundLoad;
            window.UpdateLayout();
            var art = view.FindControl<McKuro.Controls.AsyncImage>("VersionArt")!;
            Assert.True(vm.IsPunishSelected);
            Assert.Equal(slogan, vm.CurrentVersionLogoUrl);
            Assert.True(art.IsEffectivelyVisible);
            Assert.Equal(slogan, art.ImageUrl);
            await WaitUntilAsync(() => art.ImageLoaded);
            settings.BackgroundVideoMode = 1;
            settings.CustomBackgroundVideoPath = Path.Combine(temp.FullName, "custom.mp4");
            File.WriteAllBytes(settings.CustomBackgroundVideoPath, [1]);
            vm.OnNavigatedTo();
            Assert.False(art.IsEffectivelyVisible);
            settings.BackgroundVideoMode = 0;
            vm.OnNavigatedTo();
            Assert.Equal(slogan, art.ImageUrl);
            page.ChannelIndex = 3;
            await vm.PunishBackgroundLoad;
            Assert.False(art.IsEffectivelyVisible);
        }
        finally
        {
            vm.SetPageActive(false);
            window.Close();
            (settings.SelectedGame, settings.BackgroundVideoMode, settings.BackgroundVideoEnabled, settings.CustomBackgroundVideoPath) = original;
        }
    }

    [AvaloniaFact]
    public async Task GamePicker_IsolatesReadOnlyChannelsAndRejectsStaleWavesCommands()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-picker-");
        var logs = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
        AppServices.Initialize(temp.FullName, logs);
        LanguageService.Load("zh-Hans");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        var handler = new ChannelHandler();
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var page = new PunishLauncherViewModel(settings, probe);
        var updater = new FakeUpdater();
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var infoRequests = new List<KuroGame>();
        CancellationToken wavesMedia = default;
        CancellationToken punishMedia = default;
        Task<LauncherInfo?> LoadInfo(KuroGame game, GameServerType _, CancellationToken token)
        {
            if (game == KuroGame.Waves) wavesMedia = token;
            else punishMedia = token;
            infoRequests.Add(game);
            return Task.FromResult<LauncherInfo?>(new LauncherInfo
            {
                Slideshow = [new SlideshowItem { Url = $"https://cdn.test/{game}.jpg", CarouselNotes = game.ToString() }],
            });
        }
        AppServices.Settings.Current.SelectedGame = 0;
        AppServices.Settings.Save();
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true, page,
            launcherBackgroundLoader: async (_, _, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            launcherInfoLoader: LoadInfo);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 788, Height = 520, Content = view };
        try
        {
            window.Show();
            vm.SetPageActive(true);
            vm.OnNavigatedTo();
            await WaitUntilAsync(() => vm.Slideshows.Count == 1);
            Assert.Equal("Waves", vm.Slideshows[0].CarouselNotes);
            Assert.Empty(vm.PunishSlideshows);
            window.UpdateLayout();
            var banner = view.FindControl<Border>("LauncherBanner")!;
            var carousel = view.FindControl<Carousel>("SlideCarousel")!;
            Assert.Same(vm.Slideshows, carousel.ItemsSource);
            Assert.Equal(340, banner.Bounds.Width);
            var menuButton = view.FindControl<Button>("LauncherMenuButton")!;
            var menuPosition = menuButton.TranslatePoint(default, window);

            var game = new GameSwitchProbe(vm);
            var waves = view.FindControl<Grid>("WavesSurface")!;
            var punish = view.FindControl<ScrollViewer>("PunishSurface")!;
            var check = view.FindControl<Button>("PunishCheckButton")!;
            Assert.Equal(0, game.SelectedIndex);
            Assert.True(waves.IsEffectivelyVisible);
            Assert.False(punish.IsEffectivelyVisible);
            Assert.Empty(handler.Requests);
            vm.IsDownloading = true;
            Assert.False(game.IsEffectivelyEnabled);
            vm.ApplyStandaloneGameForTest(1);
            Assert.False(vm.IsPunishSelected);
            vm.IsDownloading = false;

            game.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(vm.IsPunishSelected);
            Assert.False(waves.IsEffectivelyVisible);
            Assert.True(punish.IsEffectivelyVisible);
            Assert.False(check.IsEffectivelyVisible);
            Assert.Equal(menuPosition, menuButton.TranslatePoint(default, window));
            Click(window, menuButton);
            window.UpdateLayout();
            Assert.True(check.IsEffectivelyVisible && check.Bounds.Width > 0);
            var actions = view.GetVisualDescendants().OfType<Button>()
                .Where(b => b.Classes.Contains("menuItem") && b.IsEffectivelyVisible).ToList();
            Assert.Collection(actions,
                b => Assert.Same(vm.CheckPunishFromMenuCommand, b.Command),
                b => Assert.Same(vm.SelectPunishVersionCommand, b.Command),
                b => Assert.Same(vm.RepairPunishFromMenuCommand, b.Command),
                b => Assert.Same(vm.OpenGameResourceCommand, b.Command),
                b => Assert.Same(vm.CreateDesktopShortcutCommand, b.Command),
                b => Assert.Same(vm.ForceExitGameCommand, b.Command));
            Assert.False(actions[1].IsEffectivelyEnabled);
            Assert.False(actions[2].IsEffectivelyEnabled);
            Assert.False(actions[5].IsEffectivelyEnabled);
            Assert.False(view.FindControl<Button>("LaunchGameButton")!.IsEffectivelyVisible);
            Assert.Null(view.FindControl<ComboBox>("PunishChannelPicker"));
            Assert.Equal(4, page.ChannelNames.Count);
            Assert.Equal("官服", page.ChannelNames[page.ChannelIndex]);
            Assert.False(check.IsEffectivelyEnabled);
            await vm.PunishLauncherInfoLoad;
            window.UpdateLayout();
            Assert.Same(vm.PunishSlideshows, carousel.ItemsSource);
            Assert.Equal(340, banner.Bounds.Width);
            Assert.Equal(new Size(260, 52), view.FindControl<Button>("PunishLaunchButton")!.Bounds.Size);
            Assert.Equal("Punish", Assert.Single(vm.PunishSlideshows).CarouselNotes);
            Assert.Equal("Waves", Assert.Single(vm.Slideshows).CarouselNotes);
            Assert.Equal(new[] { KuroGame.Waves, KuroGame.Punish }, infoRequests);
            Assert.True(wavesMedia.IsCancellationRequested);
            Assert.False(punishMedia.IsCancellationRequested);
            var oldChannelMedia = punishMedia;
            Assert.EndsWith("/G148/official/index.json", Assert.Single(handler.Requests), StringComparison.Ordinal);
            page.ChannelIndex = 3;
            await WaitUntilAsync(() => !page.IsChecking);
            Assert.True(handler.FirstToken.IsCancellationRequested);
            Assert.True(oldChannelMedia.IsCancellationRequested);
            Assert.Equal("台服", page.ChannelNames[page.ChannelIndex]);
            Assert.True(check.IsEffectivelyEnabled);
            handler.DelayedResponse.SetResult();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("7.2.0", page.ServerVersion);
            Assert.Null(vm.VersionCard);
            Assert.Equal(LanguageService.Get("Launcher.Punish.NoDirectory"), page.Status);

            // 通过旧命令引用调用也不得启动、检查或写入鸣潮。
            updater.Done.SetResult(); // 若保护失效，应以调用次数失败，不能卡在模拟下载上。
            await vm.CheckGameUpdateCommand.ExecuteAsync(null);
            await vm.InstallCommand.ExecuteAsync(null);
            await vm.PreDownloadCommand.ExecuteAsync(null);
            vm.LaunchCommand.Execute(null);
            Assert.Equal(0, updater.CheckCalls);
            Assert.Equal(0, updater.InstallCalls);
            Assert.Equal(0, updater.PreDownloadCalls);
            Assert.Equal(0, updater.LaunchCalls);

            var root = temp.CreateSubdirectory("pgr");
            File.WriteAllText(Path.Combine(root.FullName, "PGR.exe"), "fixture");
            page.SetDirectory(root.FullName);
            await WaitUntilAsync(() => !page.IsChecking);
            Assert.Equal(LanguageService.Get("Launcher.Punish.Unknown"), page.Status);
            page.ChannelIndex = 1;
            Assert.Empty(page.GameRootDir);
            page.ChannelIndex = 3;
            Assert.Equal(root.FullName, page.GameRootDir);
            await WaitUntilAsync(() => !page.IsChecking);
            if (!vm.IsGameMenuOpen) Click(window, menuButton);
            Assert.True(check.IsEffectivelyVisible && check.IsEffectivelyEnabled);
            Click(window, check);
            Assert.False(vm.IsGameMenuOpen);
            await WaitUntilAsync(() => !page.IsChecking);
            Assert.Equal(6, handler.Requests.Count);
            Assert.EndsWith("/G279/tw/index.json", handler.Requests[^1], StringComparison.Ordinal);
            Assert.Single(root.EnumerateFileSystemInfos());
            Assert.Empty(settings.Current.GameRootDir);
            page.ClearDirectoryCommand.Execute(null);
            await WaitUntilAsync(() => !page.IsChecking);
            Assert.Empty(page.GameRootDir);
            Assert.Equal("PGR.exe", Assert.Single(root.EnumerateFileSystemInfos()).Name);
            game.SelectedIndex = 0;
            Assert.True(waves.IsEffectivelyVisible);
            Assert.False(punish.IsEffectivelyVisible);
            Assert.False(vm.IsPunishSelected);
            Assert.NotEqual("7.2.0", vm.ServerVersionText);
            page.ChannelIndex = 1;
            Assert.Equal(GameServerType.Tw, settings.Current.ForGame(KuroGame.Punish).ServerType);
            Assert.Equal(7, handler.Requests.Count);
        }
        finally
        {
            handler.DelayedResponse.TrySetResult();
            vm.SetPageActive(false);
            window.Close();
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task GamePicker_RoundTripDiscardsPendingWavesConfirmation()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-pgr-return-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = new SettingsService(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance);
        var handler = new ChannelHandler();
        using var http = new HttpClient(handler);
        var page = new PunishLauncherViewModel(settings, new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http)));
        var updater = new FakeUpdater();
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true, page);
        try
        {
            await vm.CheckUpdateCommand.ExecuteAsync(null);
            var confirm = new TaskCompletionSource<PredownloadSpec?>(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.ConfirmPredownloadSpecAsync = _ => confirm.Task;
            var pending = vm.PreDownloadCommand.ExecuteAsync(null);
            Assert.False(pending.IsCompleted);
            vm.ApplyStandaloneGameForTest(1);
            Assert.True(page.IsChecking);
            vm.ApplyStandaloneGameForTest(0);
            Assert.True(handler.FirstToken.IsCancellationRequested);
            Assert.False(page.IsChecking);
            handler.DelayedResponse.SetResult();
            updater.Done.SetResult();
            confirm.SetResult(PredownloadSpec.Full);
            await pending;
            Assert.Equal(0, updater.PreDownloadCalls);
            Assert.Equal(1, updater.CheckCalls);
            Assert.Equal("3.8.0", vm.ServerVersionText);
        }
        finally
        {
            handler.DelayedResponse.TrySetResult();
            updater.Done.TrySetResult();
            vm.SetPageActive(false);
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task LauncherView_DetectOnlyShowsSingleEntry_ThenProgressCard_LaunchVisibleWhileDownloading_AutoPauseAndResume()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "McKuro-PDUI-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        AppServices.Initialize(tempDir, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        McKuro.Core.Services.CoreStrings.Resolver = key => LanguageService.Get(key);
        McKuro.Core.Services.CoreStrings.CurrentLanguage = LanguageService.Current;
        var oldRoot = AppServices.Settings.Current.GameRootDir;
        var fakeRoot = Path.Combine(tempDir, "game");
        Directory.CreateDirectory(fakeRoot);
        File.WriteAllBytes(Path.Combine(fakeRoot, GamePathResolver.ExeRootName), [1]);
        AppServices.Settings.Current.GameRootDir = fakeRoot;
        var engine = new DownloadEngine(new HttpClient(new Handler()));
        var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        var updater = new FakeUpdater();
        var vm = new LauncherViewModel(updater, engine, monitor, nativeGameManagementSupported: true);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 1000, Height = 640, Content = view };
        var entry = view.FindControl<Button>("PredownloadEntryButton")!;
        var completed = view.FindControl<Button>("PredownloadCompletedButton")!;
        var card = view.FindControl<Border>("DownloadProgressCard")!;
        var launch = view.FindControl<Button>("LaunchGameButton")!;
        try
        {
            window.Show();
            vm.CheckGameUpdateCommand.Execute(null);
            await Task.Delay(120);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(new Size(260, 52), launch.Bounds.Size);
            Assert.Equal(new CornerRadius(26), launch.CornerRadius);
            Assert.Contains(launch.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "v3.8.0");
            Assert.Equal("3.8.0", vm.VersionCard!.Target);
            Assert.True(entry.IsEffectivelyVisible, "检查到预载后应显示单个预下载按键");
            Assert.False(completed.IsEffectivelyVisible);
            Assert.Equal(LanguageService.Get("Launcher.Predownload"), entry.Content);
            Assert.False(card.IsEffectivelyVisible, "未确认下载前不得铺开进度卡");
            Assert.True(launch.IsEffectivelyVisible && launch.IsEnabled, "无更新时可启动游戏");

            // 通过真实按钮命令发起:确认窗(注入替身)已打开但用户尚未选择 -> 仍为单按键，任务未开始。
            var dialog = new TaskCompletionSource<PredownloadSpec?>(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.ConfirmPredownloadSpecAsync = _ => dialog.Task;
            entry.Command!.Execute(entry.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(entry.IsEffectivelyVisible, "选择窗打开、尚未确认时仍只显示预下载按键");
            Assert.False(card.IsEffectivelyVisible, "选择窗打开期间不得提前显示进度卡");
            Assert.Equal(0, updater.PreDownloadCalls);

            // 取消选择:不启动下载、仍为单按键。
            dialog.SetResult(null);
            await WaitUntilAsync(() => vm.ConfirmPredownloadSpecAsync is not null && !vm.IsDownloading && updater.PreDownloadCalls == 0);
            vm.ConfirmPredownloadSpecAsync = null;
            Dispatcher.UIThread.RunJobs();
            Assert.True(entry.IsEffectivelyVisible);
            Assert.False(card.IsEffectivelyVisible);

            // 再次点同一个按键并确认「精简」-> 才开始下载并切到完整进度控件。
            dialog = new TaskCompletionSource<PredownloadSpec?>(TaskCreationOptions.RunContinuationsAsynchronously);
            vm.ConfirmPredownloadSpecAsync = _ => dialog.Task;
            entry.Command!.Execute(entry.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(card.IsEffectivelyVisible);
            dialog.SetResult(PredownloadSpec.Minimal);
            await updater.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(150);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(PredownloadSpec.Minimal, updater.LastSpec);
            Assert.False(entry.IsEffectivelyVisible);
            Assert.False(completed.IsEffectivelyVisible);
            Assert.True(card.IsEffectivelyVisible && card.Bounds.Height > 0);
            Assert.True(launch.IsEffectivelyVisible && launch.IsEnabled, "预下载期间绿色启动键必须可见且可用");

            // 真正进入游戏会话:立即暂停并仍可继续阅读界面。
            var idleTextColor = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(launch.Foreground).Color;
            foreach (var (state, key) in new[]
            {
                (GameSessionState.Launching, "Launcher.StateLaunching"),
                (GameSessionState.InGame, "Launcher.StateInGame"),
                (GameSessionState.Restarting, "Launcher.StateRestarting"),
                (GameSessionState.InGame, "Launcher.StateInGame"),
            })
            {
                monitor.RaiseStateForTesting(state);
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(vm.StatusText);
                Assert.True(engine.IsPaused);
                Assert.True(card.IsEffectivelyVisible);
                Assert.Equal(LanguageService.Get("Launcher.Resume"), vm.PreDownloadButtonText);
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    window.RequestedThemeVariant = theme;
                    window.UpdateLayout();
                    Assert.False(launch.IsEffectivelyEnabled);
                    Assert.Equal(1, launch.Opacity);
                    var labels = launch.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
                    Assert.Contains(labels, t => t.Text == LanguageService.Get(key));
                    Assert.Contains(labels, t => t.Text == "v3.8.0");
                    Assert.All(labels, t => Assert.Equal(idleTextColor, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(t.Foreground).Color));
                }
            }

            // 退出游戏自动恢复，然后完成预下载:卡片收起、不自动安装。
            monitor.RaiseStateForTesting(GameSessionState.Idle);
            Dispatcher.UIThread.RunJobs();
            Assert.False(engine.IsPaused);
            Assert.True(launch.IsEffectivelyEnabled);
            Assert.Equal(LanguageService.Get("Launcher.Launch"), launch.Content);
            updater.Done.SetResult();
            await Task.Delay(200);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(card.IsEffectivelyVisible, "任务结束后完整进度卡应收起");
            Assert.False(entry.IsEffectivelyVisible);
            Assert.True(completed.IsEffectivelyVisible && completed.IsEnabled);
            Assert.Equal(52, completed.Bounds.Width);
            Click(window, completed);
            var info = Assert.Single(window.OwnedWindows.OfType<PredownloadCompletedWindow>());
            Assert.Equal("预下载已完成", info.Title);
            Assert.Equal("64.83 GB", info.FindControl<TextBlock>("InstalledSizeText")!.Text);
            Click(info, info.FindControl<Button>("ConfirmButton")!);
            Assert.False(info.IsVisible);
            Assert.True(completed.IsEffectivelyVisible);
            Assert.Equal(1, updater.PreDownloadCalls);
            Assert.Equal(0, updater.InstallCalls);
            Assert.True(launch.IsEffectivelyVisible && launch.IsEnabled);
        }
        finally
        {
            updater.Done.TrySetResult();
            monitor.Reset();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            AppServices.Settings.Current.GameRootDir = oldRoot;
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception) { }
        }
    }

    [AvaloniaFact]
    public async Task DetectedCompletionShowsReadOnlyDialogUntilRelease()
    {
        var temp = Directory.CreateTempSubdirectory("McKuro-done-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var updater = new FakeUpdater();
        var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        using var http = new HttpClient(new Handler());
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, nativeGameManagementSupported: true);
        var view = new LauncherView { DataContext = vm };
        var owner = new Window { Width = 800, Height = 540, Content = view };
        var completed = view.FindControl<Button>("PredownloadCompletedButton")!;
        try
        {
            owner.Show();
            foreach (long? bytes in new long?[] { 101740324275L, 8L << 30, null })
            {
                updater.Next = new UpdateCheckResult
                {
                    Success = true, PredownloadCompleted = true, PredownloadVersion = "4.0.0",
                    InstalledVersion = "3.8.0", ServerVersion = "3.8.0",
                    PredownloadInfo = new PredownloadInfo { InstalledSize = new(bytes, null), FullBytes = 3L << 30 },
                };
                await vm.CheckGameUpdateCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();
                owner.UpdateLayout();
                Assert.True(completed.IsEffectivelyVisible);
                Assert.False(view.FindControl<Button>("PredownloadEntryButton")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Border>("DownloadProgressCard")!.IsEffectivelyVisible);
                Click(owner, completed);
                var dialog = Assert.Single(owner.OwnedWindows.OfType<PredownloadCompletedWindow>());
                dialog.UpdateLayout();
                var text = dialog.FindControl<TextBlock>("MessageText")!;
                Assert.Contains("预下载文件暂存于本地磁盘", text.Text);
                var size = dialog.FindControl<TextBlock>("InstalledSizeText")!;
                Assert.Equal(bytes.HasValue, size.IsEffectivelyVisible);
                if (bytes.HasValue)
                {
                    Assert.Equal(bytes == 101740324275L ? "94.75 GB" : "8.00 GB", size.Text);
                }
                Assert.True(text.Bounds.Height > 0);
                dialog.Close();
                Assert.False(dialog.IsVisible);
            }
            updater.Next = new UpdateCheckResult { Success = true, HasUpdate = true, ServerVersion = "4.0.0" };
            await vm.CheckGameUpdateCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(completed.IsEffectivelyVisible);
            Assert.Equal(0, updater.PreDownloadCalls);
            Assert.Equal(0, updater.InstallCalls);
        }
        finally
        {
            owner.Close();
            monitor.Reset();
            try { temp.Delete(true); } catch (IOException) { }
        }
    }

    [AvaloniaFact]
    public void CompletionDialogFollowsProjectThemeAndClosesOnEscape()
    {
        LanguageService.Load("zh-Hans");
        var app = Assert.IsType<McKuro.App>(Application.Current);
        var original = app.RequestedThemeVariant;
        var dialog = new PredownloadCompletedWindow(101740324275L);
        try
        {
            dialog.Show();
            var panel = Assert.IsType<Border>(dialog.Content);
            var confirm = dialog.FindControl<Button>("ConfirmButton")!;
            var size = dialog.FindControl<TextBlock>("InstalledSizeText")!;
            Assert.Equal(WindowDecorations.Full, dialog.WindowDecorations);
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = theme;
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                Assert.Equal(theme, dialog.ActualThemeVariant);
                Assert.True(app.TryFindResource("McKuroDialogSurface", theme, out var surface));
                Assert.True(app.TryFindResource("McKuroSuccess", theme, out var success));
                Assert.Same(surface, panel.Background);
                Assert.Same(success, confirm.Foreground);
                Assert.True(size.IsEffectivelyVisible && size.Bounds.Width > 0);
                Assert.Equal("94.75 GB", size.Text);
            }
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(dialog.IsVisible);
        }
        finally
        {
            if (dialog.IsVisible) dialog.Close();
            app.RequestedThemeVariant = original;
        }
    }

    [AvaloniaFact]
    public async Task SpecDialogUpdatesInstalledSizeWithoutMixingDownloadOrDiskSpace()
    {
        LanguageService.Load("zh-Hans");
        var owner = new Window { Width = 850, Height = 650 };
        owner.Show();
        try
        {
            var info = new PredownloadInfo
            {
                InstalledSize = new(101740324275L, 69612444748L),
                FullBytes = 30L << 30, MinimalBytes = 20L << 30,
                FullDiskBytes = 34L << 30, MinimalDiskBytes = 24L << 30,
            };
            var result = PredownloadSpecWindow.ShowAsync(owner, info, 145L << 30);
            var dialog = Assert.Single(owner.OwnedWindows.OfType<PredownloadSpecWindow>());
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            var size = dialog.FindControl<TextBlock>("InstalledSizeText")!;
            Assert.True(size.IsEffectivelyVisible && size.Bounds.Width > 0);
            Assert.Equal("94.75 GB", size.Text);
            Assert.Equal("30 GB", dialog.FindControl<TextBlock>("DownloadSizeText")!.Text);
            Click(dialog, dialog.FindControl<Border>("MinimalCard")!);
            Assert.Equal("64.83 GB", size.Text);
            Assert.Equal("20 GB", dialog.FindControl<TextBlock>("DownloadSizeText")!.Text);
            Assert.Equal("24 GB", dialog.FindControl<TextBlock>("RequiredSpaceText")!.Text);
            Assert.Equal("145 GB", dialog.FindControl<TextBlock>("AvailableSpaceText")!.Text);
            Click(dialog, dialog.FindControl<Border>("FullCard")!);
            Assert.Equal("94.75 GB", size.Text);
            Click(dialog, dialog.FindControl<Button>("CancelButton")!);
            Assert.Null(await result.WaitAsync(TimeSpan.FromSeconds(2)));

            var unknown = PredownloadSpecWindow.ShowAsync(owner, new PredownloadInfo { FullBytes = 700, MinimalBytes = 700 }, null);
            var fallback = Assert.Single(owner.OwnedWindows.OfType<PredownloadSpecWindow>());
            Assert.False(fallback.FindControl<Border>("InstalledSizeRow")!.IsVisible);
            fallback.Close();
            await unknown;
        }
        finally
        {
            owner.Close();
        }
    }

    private static void Click(Window window, Control target)
    {
        window.UpdateLayout();
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            await Task.Delay(15);
        }
        Assert.Fail("条件在 10 秒内未满足");
    }

    private sealed class GameSwitchProbe(LauncherViewModel vm)
    {
        public int SelectedIndex { get => vm.GameIndex; set => vm.ApplyStandaloneGameForTest(value); }
        public bool IsEffectivelyEnabled => !vm.IsOperationRunning;
    }
}
