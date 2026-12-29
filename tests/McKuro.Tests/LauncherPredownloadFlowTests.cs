using System.Net;
using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services;
using McKuro.Core.Services.Game;
using McKuro.Services;
using McKuro.ViewModels;

namespace McKuro.Tests;

/// <summary>
/// 启动页预下载交互与后台下载协同的回归测试。
/// 直接驱动真实 <see cref="LauncherViewModel"/>、<see cref="DownloadEngine"/> 与 <see cref="FileDownloader"/>；
/// 只把更新清单服务、进程监控与 CDN 字节流替换为受控测试替身。
/// </summary>
[Collection(LauncherPredownloadCollection.Name)]
public sealed class LauncherPredownloadFlowTests : IDisposable
{
    private readonly LauncherTestHarness _harness;
    private readonly string _root;
    private readonly string _gameRoot;

    public LauncherPredownloadFlowTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "mckuro-pdflow-" + Guid.NewGuid().ToString("N"));
        _gameRoot = Path.Combine(_root, "game");
        _harness = new LauncherTestHarness(_root, _gameRoot);
    }

    public void Dispose() => _harness.Dispose();

    private static LauncherViewModel NewVm(FakeUpdater updater, DownloadEngine? engine = null, GameProcessMonitor? monitor = null)
        => new(updater, engine ?? new DownloadEngine(new HttpClient(new StubHandler())), monitor ?? NewMonitor(),
            nativeGameManagementSupported: true);

    private static GameProcessMonitor NewMonitor()
    {
        var monitor = new GameProcessMonitor(isAlive: _ => false, startTimer: false);
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        return monitor;
    }

    [Theory]
    [InlineData("zh-Hans", "重试")]
    [InlineData("en-US", "retries")]
    public async Task RetryExhausted_ShowsLocalizedFileAndRange(string language, string expected)
    {
        LanguageService.Load(language);
        CoreStrings.CurrentLanguage = language;
        using var http = new HttpClient(new StubHandler(HttpStatusCode.ServiceUnavailable));
        var entry = PayloadFile("retry.pak", 32, 'a');
        entry.ChunkInfos.Add(new GameChunkInfo { Start = 7, End = 23 });
        var result = await new FileDownloader(http, retryDelayScale: 0.001)
            .DownloadAsync(entry, "", Path.Combine(_gameRoot, entry.Path));

        Assert.False(result.Success);
        Assert.DoesNotContain("Core.Dl.RetryExhausted", result.Error);
        Assert.Contains(expected, result.Error);
        Assert.Contains($"{FileDownloader.MaxRetryCount}", result.Error);
        Assert.Contains(entry.Path, result.Error);
        Assert.Contains("7-23", result.Error);
    }

    [Fact]
    public async Task CachePermissionHintReplacesDownloadPromptUntilSuccessfulRecheck()
    {
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        var vm = NewVm(updater);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.ShowPredownloadEntry);
        const string hint = "官方缓存无写入权限，请以管理员身份运行 McKuro 再检查游戏更新。";
        updater.NextCheck = new UpdateCheckResult
        {
            Success = true, ServerVersion = "3.8.0", InstalledVersion = "3.8.0",
            PredownloadVersion = "4.0.0", PredownloadSyncError = hint,
        };
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.ShowStatusBar);
        Assert.Equal(hint, vm.StatusText);
        Assert.Equal(hint, vm.PredownloadStateText);
        Assert.False(vm.ShowPredownloadEntry);
        Assert.False(vm.PredownloadCompleted);
        Assert.True(vm.ShowLaunchButton);
        updater.NextCheck = new UpdateCheckResult
        {
            Success = true, ServerVersion = "3.8.0", InstalledVersion = "3.8.0",
            PredownloadVersion = "4.0.0", PredownloadCompleted = true,
        };
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        Assert.Equal(LanguageService.Get("Launcher.PredownloadDoneHint"), vm.StatusText);
        Assert.True(vm.PredownloadCompleted);
        Assert.False(vm.ShowPredownloadEntry);
        Assert.Equal(0, updater.PreDownloadCalls);
        Assert.Equal(0, updater.InstallCalls);
    }

    [Fact]
    public async Task DetectOnly_ShowsSinglePreDownloadButton_NoProgressCard_ProgressShowsAfterConfirm()
    {
        var confirm = new TaskCompletionSource<PredownloadSpec?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            started.TrySetResult();
            progress?.Report(new DownloadProgress
            {
                CurrentFile = "pak.bin", FileIndex = 1, FileTotal = 10,
                BytesDownloaded = 4096, BytesTotal = 40960, SpeedBps = 1024 * 1024, CanPause = true,
            });
            await finish.Task.WaitAsync(ct);
            return (true, "staging", null);
        };
        var vm = NewVm(updater);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);

        Assert.True(vm.HasPredownload);
        Assert.True(vm.ShowPredownloadEntry);
        Assert.False(vm.ShowDownloadCard);
        Assert.False(vm.ShowPreDownloadRing);
        Assert.False(vm.IsPreDownloadActive);
        Assert.Equal(LanguageService.Get("Launcher.Predownload"), vm.PreDownloadButtonText);
        Assert.True(vm.PreDownloadButtonEnabled);

        // 选择窗打开期间：用户还没选完，不得提前切到进度卡片/启动下载。
        vm.ConfirmPredownloadSpecAsync = async _ =>
        {
            entered.TrySetResult();
            return await confirm.Task;
        };
        var run = vm.PreDownloadCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsDownloading);
        Assert.False(vm.ShowDownloadCard);
        Assert.True(vm.ShowPredownloadEntry);
        Assert.Equal(0, updater.PreDownloadCalls);

        // 取消：仍只有单个按钮，不启动下载。
        confirm.SetResult(null);
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsDownloading);
        Assert.True(vm.ShowPredownloadEntry);
        Assert.False(vm.ShowDownloadCard);
        Assert.Equal(0, updater.PreDownloadCalls);

        // 重新点选「精简」并确认：完整控件随真实任务出现。
        confirm = new TaskCompletionSource<PredownloadSpec?>(TaskCreationOptions.RunContinuationsAsynchronously);
        run = vm.PreDownloadCommand.ExecuteAsync(null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        confirm.SetResult(PredownloadSpec.Minimal);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PredownloadSpec.Minimal, updater.LastSpec);
        Assert.True(vm.IsDownloading);
        Assert.True(vm.ShowDownloadCard);
        Assert.False(vm.ShowPredownloadEntry);
        Assert.True(vm.PreDownloadButtonVisible);

        finish.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsDownloading);
        Assert.False(vm.ShowDownloadCard);
        Assert.False(vm.ShowPredownloadEntry);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallCommandFollowsReleasedOptionsInsteadOfFuturePreloadBadge(bool needsChoice)
    {
        var updater = new FakeUpdater
        {
            NextCheck = new UpdateCheckResult
            {
                Success = true, HasUpdate = true, ServerVersion = "4.0.0", InstalledVersion = "3.8.0",
                PredownloadCompleted = true, PredownloadVersion = "4.1.0",
            },
            UpdateOptions = needsChoice ? new UpdatePatchPlan
            {
                TargetVersion = "4.0.0", SourceVersion = "3.8.0", Packs = [],
                FullBytes = 20, MinimalBytes = 10,
            } : null,
        };
        var vm = NewVm(updater);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.ShowInstallUpdate);
        var prompts = 0;
        vm.ConfirmPredownloadSpecAsync = info =>
        {
            Assert.Equal("4.0.0", info.TargetVersion);
            prompts++;
            return Task.FromResult<PredownloadSpec?>(PredownloadSpec.Minimal);
        };

        await vm.InstallCommand.ExecuteAsync(null);

        Assert.Equal(needsChoice ? 1 : 0, prompts);
        Assert.Equal(1, updater.InstallCalls);
        Assert.Equal(needsChoice ? PredownloadSpec.Minimal : PredownloadSpec.Full, updater.LastInstallSpec);
    }

    [Fact]
    public async Task TopUpButtonNeverCompetesWithPendingUpdateAndDiscardsStaleRefresh()
    {
        var updater = new FakeUpdater { NextCheck = LauncherTestHarness.Check(hasUpdate: false) };
        var vm = NewVm(updater);
        var old = new TaskCompletionSource<ResourceTopUpPlan?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var available = new ResourceTopUpPlan { Packs = [], FileCount = 1, DownloadBytes = 321 };
        updater.OnDetectTopUp = () => Task.FromResult<ResourceTopUpPlan?>(available);
        await vm.RefreshTopUpStateAsync();
        Assert.True(vm.ShowTopUpButton);

        updater.NextCheck = LauncherTestHarness.Check(hasUpdate: true);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        Assert.True(vm.ShowInstallUpdate);
        Assert.False(vm.ShowTopUpButton);
        await vm.TopUpResourcesCommand.ExecuteAsync(null);
        Assert.Equal(0, updater.TopUpCalls);

        updater.OnDetectTopUp = () => old.Task;
        var staleRefresh = vm.RefreshTopUpStateAsync();
        // 安装收尾的缺件检测已判定不再需要补全,此前在途的检测随后才返回。
        updater.NextCheck = LauncherTestHarness.Check(hasUpdate: false);
        updater.OnDetectTopUp = () => Task.FromResult<ResourceTopUpPlan?>(null);
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.False(vm.ShowInstallUpdate);
        old.SetResult(available);
        await staleRefresh.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.ShowTopUpButton);
        Assert.Empty(vm.TopUpSizeText);
    }

    [Fact]
    public async Task DownloadingAndPlayingGame_AutoPausesImmediately_ResumesOnExit_AndNeverAutoInstalls()
    {
        var handler = new ControlledFlowHandler();
        var engine = new DownloadEngine(new HttpClient(handler), maxConcurrency: 2);
        var monitor = NewMonitor();
        var updater = new FakeUpdater { NextCheck = LauncherTestHarness.Check(hasUpdate: false) };
        var staging = Path.Combine(_root, "staging");
        Directory.CreateDirectory(staging);
        var file0 = PayloadFile("chunk0.bin", 512 * 1024, 'a');
        var file1 = PayloadFile("chunk1.bin", 512 * 1024, 'b');
        var files = new[] { file0, file1 };
        var observed = new ObservedProgress(null);
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            observed.Forward = progress;
            var (_, failures) = await engine.DownloadManyAsync(files, "", staging, observed, ct);
            return (failures.Count == 0, staging, failures.Count == 0 ? null : failures[0]);
        };
        var vm = NewVm(updater, engine, monitor);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);

        Assert.True(vm.ShowPredownloadEntry);
        Assert.False(vm.ShowDownloadCard);
        vm.TogglePreDownloadCommand.Execute(null); var run = vm.PreDownloadCommand.ExecutionTask ?? Task.CompletedTask;
        await WaitUntilAsync(() => vm.CanPauseCurrentPhase && vm.IsDownloading);
        await handler.WaitForBytesAsync(256 * 1024);
        Assert.True(vm.IsDownloading);
        Assert.True(vm.ShowDownloadCard);
        Assert.False(vm.ShowPredownloadEntry);
        // 当前版本仍可启动：绿色启动键仍可用，不是「安装更新」大键。
        Assert.True(vm.ShowLaunchButton);
        Assert.True(vm.LaunchButtonEnabled);
        Assert.False(vm.ShowInstallUpdate);
        Assert.True(vm.PreDownloadButtonVisible);
        Assert.True(vm.PreDownloadButtonEnabled);
        Assert.Equal(LanguageService.Get("Launcher.Pause"), vm.PreDownloadButtonText);

        // 进入 Launching(进程刚起来、还没到 20 秒稳定窗口)：立即自动暂停。
        monitor.RaiseStateForTesting(GameSessionState.Launching);
        Assert.True(vm.IsPredownloadPausedByGame);
        Assert.True(engine.IsPaused);
        Assert.True(vm.ShowLaunchButton);
        Assert.False(vm.LaunchButtonEnabled); // 已启动中禁重复点击，而不是被预下载挡住
        Assert.Equal(LanguageService.Get("Launcher.Resume"), vm.PreDownloadButtonText);
        Assert.Contains(LanguageService.Get("Launcher.PredownloadPausedByGame"), vm.ProgressSubText);

        await Task.Delay(150);
        var atPause = observed.LastBytes;
        await Task.Delay(450);
        Assert.Equal(atPause, observed.LastBytes); // 暂停后不再写入新字节
        Assert.False(run.IsCompleted);
        Assert.False(File.Exists(Path.Combine(staging, file0.Path)));

        // 进入 InGame 与退出回 Idle：仅在恢复后继续，未再次被稳定窗口事件重新暂停。
        monitor.RaiseStateForTesting(GameSessionState.InGame);
        Assert.True(vm.IsPredownloadPausedByGame);
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        Assert.False(vm.IsPredownloadPausedByGame);
        Assert.False(engine.IsPaused);
        await run.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(512 * 1024 * 2, handler.BytesSent);
        Assert.Equal(Encoding.ASCII.GetBytes(new string('a', 512 * 1024)), await File.ReadAllBytesAsync(Path.Combine(staging, file0.Path)));
        Assert.Equal(Encoding.ASCII.GetBytes(new string('b', 512 * 1024)), await File.ReadAllBytesAsync(Path.Combine(staging, file1.Path)));
        Assert.True(vm.PredownloadCompleted);
        Assert.Equal(0, updater.InstallCalls); // 后台预下载不得自动触发安装改写当前版本
        Assert.False(vm.IsDownloading);
        Assert.False(vm.ShowDownloadCard);
        Assert.False(vm.ShowPredownloadEntry);
        Assert.Equal(LanguageService.Get("Launcher.PredownloadDone"), vm.PreDownloadButtonText);
        Assert.False(engine.IsPaused);
    }

    [Fact]
    public async Task EnteringGameDuringManifestPrep_PausesOnceReady_AndExitResumes()
    {
        var handler = new ControlledFlowHandler();
        var engine = new DownloadEngine(new HttpClient(handler));
        var monitor = NewMonitor();
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        var manifestGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var staging = Path.Combine(_root, "prep-staging");
        Directory.CreateDirectory(staging);
        var file = PayloadFile("only.bin", 512 * 1024, 'c');
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            await manifestGate.Task.WaitAsync(ct);
            var (_, failures) = await engine.DownloadManyAsync([file], "", staging, progress, ct);
            return (failures.Count == 0, staging, null);
        };
        var vm = NewVm(updater, engine, monitor);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        vm.TogglePreDownloadCommand.Execute(null); var run = vm.PreDownloadCommand.ExecutionTask ?? Task.CompletedTask;
        await WaitUntilAsync(() => vm.IsDownloading && vm.IsPreparing);
        Assert.True(vm.ShowDownloadCard);
        Assert.False(vm.PreDownloadButtonVisible); // 准备阶段不可暂停，不提供空按钮

        monitor.RaiseStateForTesting(GameSessionState.Launching);
        Assert.True(vm.IsPredownloadPausedByGame);
        Assert.True(engine.IsPaused);
        Assert.False(vm.PreDownloadButtonVisible);
        manifestGate.SetResult();
        await WaitUntilAsync(() => vm.PreDownloadButtonVisible);
        Assert.Equal(LanguageService.Get("Launcher.Resume"), vm.PreDownloadButtonText);
        Assert.Equal(0, handler.BytesSent);
        Assert.False(run.IsCompleted);
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(Expected(file), await File.ReadAllBytesAsync(Path.Combine(staging, file.Path)));
        Assert.Equal(0, updater.InstallCalls);
    }

    [Fact]
    public async Task ManualPause_IsNotResumedByGameExit()
    {
        var handler = new ControlledFlowHandler();
        var engine = new DownloadEngine(new HttpClient(handler));
        var monitor = NewMonitor();
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        var staging = Path.Combine(_root, "manual-staging");
        Directory.CreateDirectory(staging);
        var file = PayloadFile("manual.bin", 512 * 1024, 'm');
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            var observed = new ObservedProgress(progress);
            await engine.DownloadManyAsync([file], "", staging, observed, ct);
            return (true, staging, null);
        };
        var vm = NewVm(updater, engine, monitor);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        vm.TogglePreDownloadCommand.Execute(null); var run = vm.PreDownloadCommand.ExecutionTask ?? Task.CompletedTask;
        await WaitUntilAsync(() => vm.CanPauseCurrentPhase);
        // 用户手动暂停
        vm.TogglePreDownloadCommand.Execute(null);
        Assert.True(engine.IsPaused);
        Assert.False(vm.IsPredownloadPausedByGame);
        Assert.Equal(LanguageService.Get("Launcher.Resume"), vm.PreDownloadButtonText);
        monitor.RaiseStateForTesting(GameSessionState.Launching);
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        Assert.True(engine.IsPaused); // 退出游戏不得恢复用户手动暂停
        Assert.False(vm.IsPredownloadPausedByGame);
        vm.TogglePreDownloadCommand.Execute(null); // 按用户意愿恢复
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(vm.PredownloadCompleted);
    }

    [Fact]
    public async Task UserResumeDuringGame_IsNotPausedAgainByStableWindow()
    {
        var engine = new DownloadEngine(new HttpClient(new ControlledFlowHandler()));
        var monitor = NewMonitor();
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        var staging = Path.Combine(_root, "optout-staging");
        Directory.CreateDirectory(staging);
        var file = PayloadFile("opt.bin", 512 * 1024, 'o');
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            var observed = new ObservedProgress(progress);
            await engine.DownloadManyAsync([file], "", staging, observed, ct);
            return (true, staging, null);
        };
        var vm = NewVm(updater, engine, monitor);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        vm.TogglePreDownloadCommand.Execute(null); var run = vm.PreDownloadCommand.ExecutionTask ?? Task.CompletedTask;
        await WaitUntilAsync(() => vm.CanPauseCurrentPhase);
        monitor.RaiseStateForTesting(GameSessionState.Launching);
        Assert.True(engine.IsPaused);
        vm.TogglePreDownloadCommand.Execute(null); // 用户明确要求边玩边下
        Assert.False(engine.IsPaused);
        Assert.False(vm.IsPredownloadPausedByGame);
        monitor.RaiseStateForTesting(GameSessionState.InGame);
        Assert.False(engine.IsPaused); // 稳定窗口事件不能再自动停住
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(vm.PredownloadCompleted);
        Assert.Equal(0, updater.InstallCalls);
    }

    [Fact]
    public async Task PreDownloadAlreadyRunningGame_StartsPausedAndResumesOnExit()
    {
        var handler = new ControlledFlowHandler();
        var engine = new DownloadEngine(new HttpClient(handler));
        var monitor = NewMonitor();
        monitor.RaiseStateForTesting(GameSessionState.InGame);
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        var staging = Path.Combine(_root, "running-staging");
        Directory.CreateDirectory(staging);
        var file = PayloadFile("in-game.bin", 512 * 1024, 'g');
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            var observed = new ObservedProgress(progress);
            await engine.DownloadManyAsync([file], "", staging, observed, ct);
            return (true, staging, null);
        };
        var vm = NewVm(updater, engine, monitor);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        vm.TogglePreDownloadCommand.Execute(null); var run = vm.PreDownloadCommand.ExecutionTask ?? Task.CompletedTask;
        await WaitUntilAsync(() => vm.CanPauseCurrentPhase && vm.IsPredownloading);
        Assert.True(engine.IsPaused);
        Assert.True(vm.IsPredownloadPausedByGame);
        Assert.Equal(0, handler.BytesSent); // 游戏期间新任务不能从网络拉字节
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(Expected(file), await File.ReadAllBytesAsync(Path.Combine(staging, file.Path)));
    }

    [Fact]
    public async Task PauseDuringRateLimitedTransfer_StopsBytesAndResumesAfterExit()
    {
        // 前一批把限速窗口用满，再暂停：暂停后的限速等待也必须停住，不能在窗口滚动瞬间继续下载。
        var handler = new ControlledFlowHandler(1);
        var engine = new DownloadEngine(new HttpClient(handler));
        // 限速器按 1 秒窗口配额放行；单次 ReadAsync 最多给 128 KiB 缓冲，配额不能小于它，否则会等死。
        engine.SetSpeedLimit(128 * 1024);
        var monitor = NewMonitor();
        var updater = LauncherTestHarness.FakeUpdaterForDetect();
        var staging = Path.Combine(_root, "limited-staging");
        Directory.CreateDirectory(staging);
        var file = PayloadFile("limited.bin", 512 * 1024, 'l');
        var observed = new ObservedProgress(null);
        updater.OnPreDownload = async (progress, ct, spec) =>
        {
            observed.Forward = progress;
            await engine.DownloadManyAsync([file], "", staging, observed, ct);
            return (true, staging, null);
        };
        var vm = NewVm(updater, engine, monitor);
        await vm.CheckGameUpdateCommand.ExecuteAsync(null);
        vm.TogglePreDownloadCommand.Execute(null); var run = vm.PreDownloadCommand.ExecutionTask ?? Task.CompletedTask;
        await WaitUntilAsync(() => vm.IsDownloading);
        // 确认进入了真实字节传输，再从游戏状态事件触发暂停。
        await WaitUntilAsync(() => observed.LastBytes > 0);
        Assert.False(run.IsCompleted);
        Assert.False(engine.IsPaused);
        monitor.RaiseStateForTesting(GameSessionState.Launching);
        await WaitUntilAsync(() => vm.CanPauseCurrentPhase);
        Assert.True(vm.IsPredownloadPausedByGame);
        // 引擎与界面各自节流，且 UI 异步消费报告。分别观察两者，不要求恰好收到同一帧。
        await Task.Delay(600);
        var atPause = vm.ProgressPercent;
        var pausedProgress = observed.LastBytes;
        var part = Path.Combine(staging, file.Path + ".part");
        var bytesOnDisk = new FileInfo(part).Length;
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(200);
            Assert.Equal(atPause, vm.ProgressPercent);
            Assert.Equal(pausedProgress, observed.LastBytes);
            Assert.Equal(bytesOnDisk, new FileInfo(part).Length);
        }
        Assert.False(run.IsCompleted);
        monitor.RaiseStateForTesting(GameSessionState.Idle);
        await run.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(observed.LastBytes > pausedProgress, "退出游戏后应继续下载剩余字节");
        Assert.True(vm.PredownloadCompleted);
        Assert.Equal(Expected(file), await File.ReadAllBytesAsync(Path.Combine(staging, file.Path)));
    }

    private static byte[] Expected(GameFileEntry file) => Encoding.ASCII.GetBytes(new string(file.Path switch { var p when p.Contains("only") => 'c', var p when p.Contains("manual") => 'm', var p when p.Contains("opt") => 'o', var p when p.Contains("in-game") => 'g', var p when p.Contains("limited") => 'l', _ => 'a' }, 512 * 1024));

    private static GameFileEntry PayloadFile(string path, int size, char fill)
    {
        var bytes = Encoding.ASCII.GetBytes(new string(fill, size));
        return new GameFileEntry
        {
            Path = path, Size = size,
            Md5 = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(bytes)),
            Url = "https://cdn.test/" + path,
        };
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

    private sealed class StubHandler(HttpStatusCode status = HttpStatusCode.NotFound) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status));
    }
}

internal sealed class ObservedProgress(IProgress<DownloadProgress>? forward) : IProgress<DownloadProgress>
{
    public IProgress<DownloadProgress>? Forward { get; set; } = forward;
    private long _lastBytes;
    public long LastBytes => Volatile.Read(ref _lastBytes);
    public void Report(DownloadProgress value)
    {
        Interlocked.Exchange(ref _lastBytes, value.BytesDownloaded);
        Forward?.Report(value);
    }
}

/// <summary>受控 CDN：分小批发送，可人为放慢/阻止后续字节，用来验证暂停/恢复边界。</summary>
internal sealed class ControlledFlowHandler : HttpMessageHandler
{
    private readonly int _intervalMs;
    private int _requests;
    private long _bytesSent;

    public ControlledFlowHandler(int intervalMs = 12) => _intervalMs = intervalMs;

    public long BytesSent => Volatile.Read(ref _bytesSent);
    public int Requests => Volatile.Read(ref _requests);

    public async Task WaitForBytesAsync(long atLeast)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (BytesSent < atLeast)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"只收到 {BytesSent} 字节(期望 >= {atLeast})");
            await Task.Delay(15);
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requests);
        var fill = request.RequestUri?.AbsolutePath.Contains("only") == true ? 'c'
            : request.RequestUri?.AbsolutePath.Contains("manual") == true ? 'm'
            : request.RequestUri?.AbsolutePath.Contains("opt") == true ? 'o'
            : request.RequestUri?.AbsolutePath.Contains("in-game") == true ? 'g'
            : request.RequestUri?.AbsolutePath.Contains("limited") == true ? 'l' : request.RequestUri?.AbsolutePath.Contains("chunk1") == true ? 'b' : 'a';
        var size = 512 * 1024;
        var content = new StreamedContent(size, fill, n => Interlocked.Add(ref _bytesSent, n), _intervalMs);
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        response.Content.Headers.ContentLength = size;
        return Task.FromResult(response);
    }
}

internal sealed class StreamedContent(int size, char fill, Action<int> onWritten, int intervalMs) : HttpContent
{
    private readonly byte[] _chunk = Enumerable.Repeat((byte)fill, 8192).ToArray();

    protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
    {
        var remaining = size;
        while (remaining > 0)
        {
            var n = Math.Min(remaining, _chunk.Length);
            await stream.WriteAsync(_chunk.AsMemory(0, n));
            await stream.FlushAsync();
            onWritten(n);
            remaining -= n;
            if (intervalMs > 0)
            {
                await Task.Delay(intervalMs);
            }
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = size;
        return true;
    }
}

[CollectionDefinition(LauncherPredownloadCollection.Name, DisableParallelization = true)]
public sealed class LauncherPredownloadCollection
{
    public const string Name = "LauncherPredownloadGlobalState";
}

/// <summary>测试用隔离夹具：独立临时数据目录与 AppServices 容器(不共享外部目录/真实 AppData)。</summary>
internal sealed class LauncherTestHarness : IDisposable
{
    private readonly string _root;
    private readonly string _originalLanguage = LanguageService.Current;
    private readonly string _originalCoreLanguage = CoreStrings.CurrentLanguage;
    private readonly Func<string, string> _originalResolver = CoreStrings.Resolver;
    private readonly string? _originalSmoke = Environment.GetEnvironmentVariable("McKuro_SMOKE");

    public LauncherTestHarness(string root, string gameRoot)
    {
        _root = root;
        Directory.CreateDirectory(gameRoot);
        Directory.CreateDirectory(Path.Combine(gameRoot, "Client", "Binaries", "Win64"));
        File.WriteAllBytes(Path.Combine(gameRoot, GamePathResolver.ExeRootName), [1]);
        File.WriteAllBytes(Path.Combine(gameRoot, GamePathResolver.ExeClientRelative), [1]);
        var dataDir = Path.Combine(root, "appdata");
        Directory.CreateDirectory(dataDir);
        Environment.SetEnvironmentVariable("McKuro_SMOKE", "1");
        AppServices.Initialize(dataDir, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        if (LanguageService.Get("Launcher.Predownload") == "Launcher.Predownload")
        {
            LanguageService.Load("zh-Hans");
        }
        CoreStrings.Resolver = LanguageService.Get;
        CoreStrings.CurrentLanguage = LanguageService.Current;
        AppServices.Settings.Current.GameRootDir = gameRoot;
        AppServices.Settings.Current.InstallResidueCheckEnabled = false;
        AppServices.Downloader.Resume();
        AppServices.GameMonitor.Reset();
    }

    public void Dispose()
    {
        try
        {
            AppServices.Settings.Current.GameRootDir = "";
            AppServices.Downloader.Resume();
            AppServices.GameMonitor.Reset();
        }
        catch (Exception) { }
        if (LanguageService.Current != _originalLanguage) LanguageService.Load(_originalLanguage);
        CoreStrings.Resolver = _originalResolver;
        CoreStrings.CurrentLanguage = _originalCoreLanguage;
        Environment.SetEnvironmentVariable("McKuro_SMOKE", _originalSmoke);
        try { Directory.Delete(_root, recursive: true); } catch (Exception) { }
    }

    internal static FakeUpdater FakeUpdaterForDetect() => new()
    {
        NextCheck = Check(hasUpdate: false),
        OnPreDownload = (_, _, _) => Task.FromResult((true, (string?)Path.Combine(Path.GetTempPath(), "staging"), (string?)null)),
    };

    internal static UpdateCheckResult Check(bool hasUpdate) => new()
    {
        Success = true, HasPredownload = true, PredownloadVersion = "3.8.0",
        InstalledVersion = hasUpdate ? "3.7.0" : "3.8.0", ServerVersion = "3.8.0", HasUpdate = hasUpdate,
        FilesToDownload = [],
        PredownloadInfo = new PredownloadInfo
        {
            TargetVersion = "3.8.0", BundleName = "HD",
            FullBytes = 12_080_000_000, MinimalBytes = 7_300_000_000,
            FullDiskBytes = 13_480_000_000, MinimalDiskBytes = 8_000_000_000,
        },
    };
}

internal sealed class FakeUpdater : IGameUpdater
{
    public UpdateCheckResult NextCheck { get; set; } = LauncherTestHarness.Check(hasUpdate: false);
    public int PreDownloadCalls { get; private set; }
    public PredownloadSpec? LastSpec { get; private set; }
    public int InstallCalls { get; private set; }
    public PredownloadSpec? LastInstallSpec { get; private set; }
    public int TopUpCalls { get; private set; }
    public UpdatePatchPlan? UpdateOptions { get; set; }
    public Func<Task<ResourceTopUpPlan?>> OnDetectTopUp { get; set; } = () => Task.FromResult<ResourceTopUpPlan?>(null);
    public Func<IProgress<DownloadProgress>?, CancellationToken, PredownloadSpec, Task<(bool, string?, string?)>> OnPreDownload { get; set; }
        = (_, _, _) => Task.FromResult((true, (string?)"staging", (string?)null));

    public Task<UpdateCheckResult> CheckUpdateAsync(GameServerType serverType, CancellationToken ct = default)
        => CheckUpdateAsync(new LauncherRefresh(serverType), ct);
    public Task<UpdateCheckResult> CheckUpdateAsync(LauncherRefresh refresh, CancellationToken ct = default)
        => Task.FromResult(NextCheck);
    public async Task<(bool Success, string? StagingDir, string? Message)> PreDownloadAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default, PredownloadSpec spec = PredownloadSpec.Full)
    {
        PreDownloadCalls++;
        LastSpec = spec;
        return await OnPreDownload(progress, ct, spec);
    }
    public Task<(bool Success, string? Message)> InstallAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default, PredownloadSpec spec = PredownloadSpec.Full)
    {
        InstallCalls++;
        LastInstallSpec = spec;
        return Task.FromResult((true, (string?)"installed"));
    }
    public Task<(bool Success, string? Message)> RepairGameAsync(GameServerType serverType, IReadOnlySet<string>? skipPaths = null, bool deleteSkipped = false, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
        => Task.FromResult((false, (string?)null));
    public Task<UpdatePatchPlan?> GetUpdateSpecOptionsAsync(GameServerType serverType, CancellationToken ct = default)
        => Task.FromResult(UpdateOptions);
    public Task<ResourceTopUpPlan?> DetectOptionalResourcesMissingAsync(GameServerType serverType, CancellationToken ct = default)
        => OnDetectTopUp();
    public Task<ResourceTopUpPlan?> DetectOptionalResourcesMissingAsync(LauncherRefresh refresh, CancellationToken ct = default)
        => OnDetectTopUp();
    public Task<(bool Success, string? Message)> TopUpOptionalResourcesAsync(GameServerType serverType, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        TopUpCalls++;
        return Task.FromResult((true, (string?)null));
    }
    public Task<(long DownloadBytes, long DiskBytes)> GetPredownloadEstimateAsync(GameServerType serverType, CancellationToken ct = default)
        => Task.FromResult((0L, 0L));
    public Task<PredownloadInfo?> GetPredownloadInfoAsync(GameServerType serverType, CancellationToken ct = default)
        => Task.FromResult<PredownloadInfo?>(NextCheck.PredownloadInfo);
    public bool LaunchGame(out string? error) { error = null; return true; }
    public string? ResolveLaunchExePath() => Path.Combine(AppServices.Settings.Current.GameRootDir ?? "", GamePathResolver.ExeRootName);
    public IReadOnlyList<LocalFileVersion> GetLocalGraphicsComponentVersions() => [];
    public Task<IReadOnlyList<LocalFileVersion>> GetLocalGraphicsComponentVersionsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<LocalFileVersion>>([]);
    public string? GetInstalledVersion() => NextCheck.InstalledVersion;
    public bool HasIncompleteInstall() => false;
    public bool TrySetInstalledVersion(string version) => true;
    public Task<IReadOnlyList<string>> GetKnownVersionsAsync(GameServerType serverType, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>(["3.8.0"]);
    public Task<ResidueScanResult> ScanResidueAsync(CancellationToken ct = default, IProgress<ResidueScanProgress>? progress = null)
        => throw new NotSupportedException();
    public Task<ResidueScanResult> ScanResidueForCleanupAsync(CancellationToken ct = default, IProgress<ResidueScanProgress>? progress = null)
        => throw new NotSupportedException();
    public (long FreedBytes, int Failures) DeleteResidue(ResidueScanResult result) => (0, 0);
}
