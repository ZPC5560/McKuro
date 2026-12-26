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
            return Task.FromResult(Next);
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
        private const string Full = $$"""
            {"resource":[{{Exe}},{"dest":"extra.bin","size":5,"md5":"5d41402abc4b2a76b9719d911017c592"}]}
            """;
        private const string GroupPatch = $$"""
            {"resource":[{"dest":"{{Package}}","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"}],
             "applyTypes":["group"],"deleteFiles":["retired.bin"],
             "groupInfos":[{"dest":"{{Package}}","srcFiles":[],"dstFiles":[{{Exe}}]}]}
            """;
        private const string ArchivePatch = $$"""
            {"resource":[{"dest":"0.krzip","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"}],
             "deleteFiles":[],"zipInfos":[{"dest":"0.krzip","entries":[{{Exe}}]}]}
            """;
        internal bool UseArchive { get; set; }
        private string Patch => UseArchive ? ArchivePatch : GroupPatch;

        internal int IndexCount;
        internal int ManifestCount;
        internal int AssetCount;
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
                return Ok($$$"""
                    {"cdnList":[{"url":"https://zspms-alicdn-gamestarter.kurogame.com/","P":1}],
                     "config":{"keyFileCheckList":["PGR.exe"]},"bundles":{"default":{"resourcePacks":["default"]}},
                     "resourcePacks":{"default":{"version":"7.0.0","size":8,"unCompressSize":8,
                       "indexFile":"{{{Prefix}}}indexFile.json","indexFileMd5":"{{{Hash(Full)}}}",
                       "baseUrl":"launcher/game/G148/10003/7.0.0/b/zip/","patchType":"patch",
                       "patchConfig":[{"version":"4.9.0","size":3,"unCompressSize":3,"indexFileMd5":"{{{Hash(Patch)}}}",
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
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }
    }

    private static string CreatePunishInstallation(DirectoryInfo temp, string version)
    {
        var root = temp.CreateSubdirectory(version).FullName;
        File.WriteAllText(Path.Combine(root, "PGR.exe"), "old");
        File.WriteAllText(Path.Combine(root, "retired.bin"), "keep");
        File.WriteAllText(Path.Combine(root, OfficialLauncherRecordService.InstalledConfigFileName), $$$"""
            {"appId":"10012","bundles":{"default":{"version":"{{{version}}}","resourcePacks":["default"]}}
            }
            """);
        return root;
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
            var game = view.FindControl<ComboBox>("LauncherGamePicker")!;
            var preview = view.FindControl<Button>("PunishPreviewButton")!;
            var cancel = view.FindControl<Button>("PunishCancelPreviewButton")!;
            var summary = view.FindControl<TextBlock>("PunishPreviewSummary")!;
            game.SelectedIndex = 1;
            await WaitUntilAsync(() => page.CanCheck && page.LocalVersion == "4.9.0");
            Assert.True(preview.IsEffectivelyVisible && preview.IsEffectivelyEnabled);
            Assert.Equal(1, handler.IndexCount);
            Assert.Equal(0, handler.ManifestCount);
            Assert.False(summary.IsEffectivelyVisible);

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
            Assert.Equal(LanguageService.Format("Launcher.NewVersion", "7.0.0"), page.Status);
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
        var handler = new FullInstallHandler();
        using var http = new HttpClient(handler);
        var probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(http));
        var installer = new PunishFullInstaller(probe, new DownloadEngine(http), new UpdateInstaller(), settings);
        var page = new PunishLauncherViewModel(settings, probe, installer)
        {
            PickInstallFolder = () => Task.FromResult<string?>(parent.FullName),
        };
        var updater = new FakeUpdater();
        using var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true, page);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 820, Height = 860, Content = view };
        try
        {
            window.Show();
            var game = view.FindControl<ComboBox>("LauncherGamePicker")!;
            var channel = view.FindControl<ComboBox>("PunishChannelPicker")!;
            var prepare = view.FindControl<Button>("PunishPrepareButton")!;
            var confirm = view.FindControl<Button>("PunishConfirmButton")!;
            var stop = view.FindControl<Button>("PunishStopButton")!;
            game.SelectedIndex = 1;
            await WaitUntilAsync(() => page.CanCheck);
            Assert.Equal(0, handler.ManifestCount);
            Assert.False(confirm.IsEffectivelyVisible);
            Click(window, prepare);
            await WaitUntilAsync(() => !page.IsPreparing);
            Assert.True(confirm.IsEffectivelyVisible, page.InstallSummary);
            var target = Path.Combine(parent.FullName, "PGR-10012");
            Assert.Contains(target, view.FindControl<TextBlock>("PunishPlan")!.Text, StringComparison.Ordinal);
            Assert.Empty(parent.EnumerateFileSystemInfos());
            Assert.Equal(0, handler.DownloadCount);
            channel.SelectedIndex = 1;
            channel.SelectedIndex = 0;
            await WaitUntilAsync(() => page.CanCheck);
            await page.ConfirmInstallCommand.ExecuteAsync(null);
            Assert.False(confirm.IsEffectivelyVisible);
            Assert.Equal(0, handler.DownloadCount);
            Click(window, prepare);
            await WaitUntilAsync(() => page.CanConfirm && !page.IsPreparing);
            Click(window, confirm);
            await WaitUntilAsync(() => handler.DownloadCount == 1);
            Assert.False(game.IsEffectivelyEnabled);
            Assert.False(channel.IsEffectivelyEnabled);
            Assert.False(Directory.Exists(target));
            vm.GameIndex = 0;
            page.ChannelIndex = 1;
            Assert.Equal(1, vm.GameIndex);
            Assert.Equal(0, page.ChannelIndex);
            Click(window, stop);
            await WaitUntilAsync(() => !page.IsInstalling);
            Assert.Empty(page.GameRootDir);
            Assert.False(Directory.Exists(target));
            Assert.Equal(LanguageService.Get("Launcher.Punish.Stopped"), page.InstallSummary);
            handler.AllowDownload.SetResult();
            Click(window, prepare);
            await WaitUntilAsync(() => page.CanConfirm && !page.IsPreparing);
            Click(window, confirm);
            await WaitUntilAsync(() => !page.IsInstalling);
            Assert.Equal(target, page.GameRootDir);
            Assert.Equal("abc", File.ReadAllText(Path.Combine(target, "PGR.exe")));
            Assert.False(prepare.IsEffectivelyVisible);
            Assert.True(game.IsEffectivelyEnabled);
            settings.Reload();
            Assert.Equal(target, settings.Current.ForGame(KuroGame.Punish).GameRootDir);
            Assert.Empty(settings.Current.GameRootDir);
            Assert.Equal(0, updater.InstallCalls);
            await page.CheckCommand.ExecuteAsync(null);
            Assert.Equal("7.0.0", page.LocalVersion);
            channel.SelectedIndex = 1;
            Assert.Empty(page.GameRootDir);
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
        var vm = new LauncherViewModel(updater, new DownloadEngine(http), monitor, true, page);
        var view = new LauncherView { DataContext = vm };
        var window = new Window { Width = 788, Height = 520, Content = view };
        try
        {
            window.Show();
            var game = view.FindControl<ComboBox>("LauncherGamePicker")!;
            var channel = view.FindControl<ComboBox>("PunishChannelPicker")!;
            var waves = view.FindControl<Grid>("WavesSurface")!;
            var punish = view.FindControl<ScrollViewer>("PunishSurface")!;
            var check = view.FindControl<Button>("PunishCheckButton")!;
            Assert.Equal(0, game.SelectedIndex);
            Assert.True(waves.IsEffectivelyVisible);
            Assert.False(punish.IsEffectivelyVisible);
            Assert.Empty(handler.Requests);
            vm.IsDownloading = true;
            Assert.False(game.IsEffectivelyEnabled);
            vm.GameIndex = 1;
            Assert.False(vm.IsPunishSelected);
            vm.IsDownloading = false;

            game.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(vm.IsPunishSelected);
            Assert.False(waves.IsEffectivelyVisible);
            Assert.True(punish.IsEffectivelyVisible);
            Assert.True(check.IsEffectivelyVisible && check.Bounds.Width > 0);
            Assert.False(view.FindControl<Button>("LaunchGameButton")!.IsEffectivelyVisible);
            Assert.Equal(4, channel.ItemCount);
            Assert.Equal("官服", channel.SelectedItem);
            Assert.False(check.IsEffectivelyEnabled);
            Assert.EndsWith("/G148/official/index.json", Assert.Single(handler.Requests), StringComparison.Ordinal);
            channel.SelectedIndex = 3;
            await WaitUntilAsync(() => !page.IsChecking);
            Assert.True(handler.FirstToken.IsCancellationRequested);
            Assert.Equal("台服", channel.SelectedItem);
            Assert.True(check.IsEffectivelyEnabled);
            handler.DelayedResponse.SetResult();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("7.2.0", view.FindControl<TextBlock>("PunishServerVersion")!.Text);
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
            channel.SelectedIndex = 1;
            Assert.Empty(page.GameRootDir);
            channel.SelectedIndex = 3;
            Assert.Equal(root.FullName, page.GameRootDir);
            await WaitUntilAsync(() => !page.IsChecking);
            Click(window, check);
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
            vm.GameIndex = 1;
            Assert.True(page.IsChecking);
            vm.GameIndex = 0;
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
            monitor.RaiseStateForTesting(GameSessionState.Launching);
            Dispatcher.UIThread.RunJobs();
            Assert.True(engine.IsPaused);
            Assert.True(card.IsEffectivelyVisible);
            Assert.Equal(LanguageService.Get("Launcher.Resume"), vm.PreDownloadButtonText);

            // 退出游戏自动恢复，然后完成预下载:卡片收起、不自动安装。
            monitor.RaiseStateForTesting(GameSessionState.Idle);
            Dispatcher.UIThread.RunJobs();
            Assert.False(engine.IsPaused);
            updater.Done.SetResult();
            await Task.Delay(200);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(card.IsEffectivelyVisible, "任务结束后完整进度卡应收起");
            Assert.False(entry.IsEffectivelyVisible);
            Assert.True(completed.IsEffectivelyVisible && completed.IsEnabled);
            Assert.Equal(56, completed.Bounds.Width);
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
}
