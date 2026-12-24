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
        public PredownloadSpec? LastSpec { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<(bool Success, string? Message)> InstallAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default, PredownloadSpec spec = PredownloadSpec.Full)
        {
            InstallCalls++;
            await Task.Delay(200, ct);
            return (true, "done");
        }
        public Task<UpdateCheckResult> CheckUpdateAsync(LauncherRefresh refresh, CancellationToken ct = default) => Task.FromResult(Next);
        public Task<UpdateCheckResult> CheckUpdateAsync(GameServerType serverType, CancellationToken ct = default) => Task.FromResult(Next);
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
        public bool LaunchGame(out string? error) { error = null; return true; }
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
