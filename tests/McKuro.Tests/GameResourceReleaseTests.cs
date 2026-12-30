using McKuro.Controls;
using McKuro.Services;

namespace McKuro.Tests;

/// <summary>
/// 游戏会话资源释放的结构性回归守卫。
/// 真正的 GL/mpv 生命周期由 scripts/smoke-game-release.ps1 做带内存采样的实机验证；
/// 这里把已经踩过的四个断点固定在源码契约上，防止后续重构绕开它们。
/// </summary>
public sealed class GameResourceReleaseTests
{
    private static string RepositoryRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "src", "McKuro")))
            {
                return dir;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new DirectoryNotFoundException("未能定位仓库根(src/McKuro 所在目录)");
    }

    private static string Source(string relative)
        => File.ReadAllText(Path.Combine(RepositoryRoot(), relative.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void 游戏资源窗口只保留一个应用内关闭入口()
    {
        var source = Source("src/McKuro/Views/GameResourceWindow.axaml");
        Assert.DoesNotContain("AutomationProperties.Name=\"{loc:Localize Key=Win.Close}\"", source);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(source, "Click=\"OnCloseClick\""));
        Assert.Contains("Content=\"{loc:Localize Key=Win.Close}\"", source);
    }

    [Fact]
    public void 媒体挂起与后台转码都应检查两款游戏()
    {
        var services = Source("src/McKuro/Services/AppServices.cs");
        Assert.Contains("GameMonitor.State != GameSessionState.Idle || PunishMonitor.State != GameSessionState.Idle", services);
        var video = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var wiki = Source("src/McKuro/Views/WikiView.axaml.cs");
        var live = Source("src/McKuro/Controls/Live2DModelHost.cs");
        foreach (var source in new[] { video, wiki, live })
        {
            foreach (var monitor in new[] { "GameMonitor", "PunishMonitor" })
            {
                Assert.Contains($"AppServices.{monitor}.StateChanged += OnGameStateChanged;", source);
                Assert.Contains($"AppServices.{monitor}.StateChanged -= OnGameStateChanged;", source);
            }
        }
        Assert.Contains("AppServices.IsGameSessionActive", MethodBody(video, "private void UpdateSuspendState()"));
        Assert.Contains("AppServices.IsGameSessionActive", MethodBody(wiki, "private void UpdateEmbedSuspendState()"));
        var enqueue = MethodBody(Source("src/McKuro/Controls/VideoTranscoder.cs"), "public static void Enqueue(");
        var guard = enqueue.IndexOf("if (AppServices.IsGameSessionActive", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < enqueue.IndexOf("await TranscodeAsync(", StringComparison.Ordinal));
    }

    [Fact]
    public void 游戏启动必须缩短既有最小化释放计时器()
    {
        var source = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var updateBody = MethodBody(source, "private void UpdateSuspendState()");
        var scheduleBody = MethodBody(source, "private void ScheduleSuspendRelease(TimeSpan delay, bool forGame = false)");

        Assert.Contains("ScheduleSuspendRelease(gameActive ? SuspendReleaseDelayGame : SuspendReleaseDelay, gameActive)", updateBody);
        Assert.Contains("forGame && !_suspendReleaseForGame", scheduleBody);
        Assert.Contains("CancelSuspendRelease();", scheduleBody);
    }

    [Fact]
    public void 游戏期间手动暂停的视频也必须释放()
    {
        var source = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var body = MethodBody(source, "private void ScheduleSuspendRelease(TimeSpan delay, bool forGame = false)");

        Assert.Contains("if (!forGame && (_userPaused || _reachedEnd))", body);
        Assert.Contains("DisposePlayer();", body);
    }

    [Fact]
    public void GL入树前登记且迟到初始化不得跨会话重建()
    {
        var source = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var body = MethodBody(source, "private async Task TryGlOrFallbackAsync(long gen, CancellationToken token)");
        var initBody = MethodBody(source, "protected override void OnOpenGlInit(GlInterface gl)");

        Assert.Contains("new VideoGlRenderer(this, glReadyTcs, gen)", body);
        var register = body.IndexOf("_glRenderer = gl;", StringComparison.Ordinal);
        var attach = body.IndexOf("Children.Add(gl);", StringComparison.Ordinal);
        Assert.True(register >= 0 && attach > register, "GL 必须先登记所有权再入树，初始化中的游戏释放才不会漏拆。");
        Assert.Contains("_shuttingDown || _owner.Stale(_generation)", initBody);
        Assert.Contains("!ReferenceEquals(_owner._glRenderer, this)", initBody);
    }

    [Fact]
    public void Live2D跟随游戏状态卸载并恢复且保留用户设置()
    {
        var source = Source("src/McKuro/Controls/Live2DModelHost.cs");
        var handler = MethodBody(source, "private void OnGameStateChanged(GameSessionState state)");
        var update = MethodBody(source, "private void Update()");
        var detach = MethodBody(source, "protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)");

        Assert.Contains("AppServices.IsGameSessionActive", handler);
        Assert.Contains("Update();", handler);
        Assert.Contains("&& !_gameActive", update);
        Assert.Contains("Teardown();", update);
        Assert.Contains("AppServices.GameMonitor.StateChanged -= OnGameStateChanged;", detach);
        Assert.Contains("AppServices.PunishMonitor.StateChanged -= OnGameStateChanged;", detach);
        Assert.DoesNotContain("Show =", handler);
    }

    [Fact]
    public void 游戏进行中不得新建播放会话()
    {
        var source = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var body = MethodBody(source, "private void TryStartVideo()");

        // 释放后仍有多条路径回到 TryStartVideo（首帧重试/属性变化/重新挂载）。
        // 不封住这里，内存会「先降后涨回原样」—— 实测基线在游戏运行中又弹回 1.5 GB。
        var guard = body.IndexOf("if (AppServices.IsGameSessionActive)", StringComparison.Ordinal);
        var createMpv = body.IndexOf("new LoopingMpvContext()", StringComparison.Ordinal);
        Assert.True(guard >= 0, "TryStartVideo 必须在游戏会话期间短路，否则释放后会被重新拉起。");
        Assert.True(createMpv < 0 || guard < createMpv, "游戏会话守卫必须早于 mpv 上下文创建。");
        Assert.Contains("_fallback!.ImageUrl = FallbackImageUrl;", body);
    }

    [Fact]
    public void 游戏期间始终释放且退出后可恢复()
    {
        var source = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var body = MethodBody(source, "private void UpdateSuspendState()");

        // 用户选择“游戏运行期间始终释放”:还原窗口也不能重建视频。
        var guard = body.IndexOf("if (gameActive)", StringComparison.Ordinal);
        var rebuild = body.IndexOf("TryStartVideo();", StringComparison.Ordinal);
        Assert.True(guard >= 0 && rebuild > guard,
            "UpdateSuspendState 在游戏进行中必须先返回，避免还原窗口时重建播放会话。");
        // 但游戏结束后仍必须能恢复(guard 之后仍保留重建路径)
        Assert.Contains("ScheduleStartRetry();", body);
    }

    [Fact]
    public void 游戏期间首次挂载也必须记录待恢复视频()
    {
        var source = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var body = MethodBody(source, "private void TryStartVideo()");
        var suspended = MethodBody(body, "if (AppServices.IsGameSessionActive)");
        Assert.Contains("_releasedForSuspend = CanResumeAfterSuspend;", suspended);
        Assert.Contains("_attached && IsVideoEnabled && !string.IsNullOrWhiteSpace(VideoUrl)", source);
        Assert.Contains("&& !_userPaused && !_reachedEnd", source);
        Assert.Contains("if (_releasedForSuspend && CanResumeAfterSuspend)", MethodBody(source, "private void UpdateSuspendState()"));
    }

    [Fact]
    public void 封面切换尺寸和同步缓存命中也应作废旧请求()
    {
        var source = Source("src/McKuro/Controls/AsyncImage.cs");
        var change = MethodBody(source, "private void OnUrlChanged(string url)");
        var increment = change.IndexOf("++_requestId", StringComparison.Ordinal);
        Assert.True(increment >= 0 && increment < change.IndexOf("return;", StringComparison.Ordinal));
        Assert.Contains("SetSourceOnUiIfCurrent(requestId, gateCached)", source);
        Assert.Contains("SetSourceOnUiIfCurrent(requestId, bitmap, CacheKey(url, decodeWidth, decodeHeight))", source);
        var apply = MethodBody(source, "private async Task SetSourceOnUiIfCurrent(long requestId, Bitmap bitmap, string? cacheKey = null)");
        var dispatch = apply.IndexOf("Dispatcher.UIThread.InvokeAsync", StringComparison.Ordinal);
        var guard = apply.IndexOf("if (requestId == _requestId)", StringComparison.Ordinal);
        Assert.True(dispatch >= 0 && guard > dispatch && guard < apply.IndexOf("Source = bitmap;", StringComparison.Ordinal));
    }

    [Fact]
    public void 透明模型停止循环并请求最后一帧()
    {
        var source = Source("src/ThirdParty/Sparkle.Live2DView/Live2DSurface.cs");
        var opacity = MethodBody(source, "public void SetOpacity(float opacity)");
        Assert.Contains("UpdateRenderLoopState();", opacity);
        Assert.Contains("RequestNextFrameRendering();", opacity);
        var state = MethodBody(source, "private void UpdateRenderLoopState()");
        Assert.Contains("_manuallyPaused || _modelOpacity == 0 || (_autoPauseWhenHidden && !_hostVisible)", state);
        Assert.Contains("_renderLoop?.SetPaused(shouldPause)", state);
    }

    [Fact]
    public void 释放后必须交还工作集()
    {
        var video = Source("src/McKuro/Controls/VideoBackgroundControl.cs");
        var schedule = MethodBody(video, "private void ScheduleSuspendRelease(TimeSpan delay, bool forGame = false)");

        // 播放器拆完才通知主窗口，禁止每个播放器各自强制 GC。
        var release = schedule.IndexOf("DisposePlayer();", StringComparison.Ordinal);
        var notify = schedule.IndexOf("OnVideoSessionReleased();", StringComparison.Ordinal);
        Assert.True(release >= 0 && notify > release);
        Assert.DoesNotContain("WorkingSetTrimmer.Trim(", video);

        var window = Source("src/McKuro/MainWindow.axaml.cs");
        var hook = MethodBody(window, "private void OnGameSessionStateChangedForMemory(GameSessionState state)");
        Assert.Contains("UpdateContentVisibilityForGameSession();", hook);
        Assert.Contains("_idleTrimmer?.SetGameActive(AppServices.IsGameSessionActive)", hook);
        Assert.Contains("_idleTrimmer.SetGameActive(AppServices.IsGameSessionActive)", window);
        Assert.Contains("_idleTrimmer?.OnMediaReleased();", window);
        Assert.Contains("WorkingSetTrimmer.QueueTrim(", Source("src/McKuro/Services/IdleWorkingSetTrimmer.cs"));
        var subscriptions = MethodBody(window, "private void HookGameSessionMemoryRelease()");
        foreach (var monitor in new[] { "GameMonitor", "PunishMonitor" })
        {
            Assert.Contains($"AppServices.{monitor}.StateChanged += OnGameSessionStateChangedForMemory;", subscriptions);
            Assert.Contains($"AppServices.{monitor}.StateChanged -= OnGameSessionStateChangedForMemory;", subscriptions);
        }
        Assert.Contains("PropertyChanged -= OnWindowStateChangedForMemory", window);
    }

    [Fact]
    public void 窗口可见时游戏会话不整块隐藏内容区()
    {
        var window = Source("src/McKuro/MainWindow.axaml.cs");
        var update = MethodBody(window, "private void UpdateContentVisibilityForGameSession()");

        // 未设置「启动后最小化」时窗口保持可见:内容区不能整块隐藏(否则用户看到一片空白窗口,
        // 视频/Live2D 的正确让位方式是各自降级到静态内容)。只有「游戏会话 + 窗口实际
        // 最小化/隐藏(托盘)」同时成立才整块隐藏内容区。
        Assert.Contains("windowHidden", update);
        var hide = update.IndexOf("active && windowHidden", StringComparison.Ordinal);
        Assert.True(hide >= 0, "内容区隐藏必须同时要求游戏会话进行中且窗口不可见。");
        Assert.Contains("WindowState == WindowState.Minimized", update);
        Assert.Contains("!IsVisible", update);
        // 用户在游戏运行中手动最小化/还原窗口时也要重算可见性
        var prop = MethodBody(window, "private void OnWindowStateChangedForMemory(object? sender, AvaloniaPropertyChangedEventArgs e)");
        Assert.Contains("WindowStateProperty", prop);
        Assert.Contains("IsVisibleProperty", prop);
        Assert.Contains("UpdateContentVisibilityForGameSession();", prop);
    }

    [Fact]
    public void 交还工作集只做一次压缩GC且失败不影响功能()
    {
        var source = Source("src/McKuro/Services/WorkingSetTrimmer.cs");

        Assert.Contains("EmptyWorkingSet", source);
        Assert.Contains("LargeObjectHeapCompactionMode", source);
        Assert.Equal(1, source.Split("GC.Collect(", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("GC.WaitForPendingFinalizers(", source);
        Assert.Contains("Interlocked.Exchange(ref s_queued, 1)", source);
        // 必须有兜底：平台不支持/调用失败时不能抛出去影响游戏启动
        Assert.Contains("catch (Exception)", source);
        // 不能周期性调用（会造成反复换页），只允许显式时机触发
        Assert.DoesNotContain("DispatcherTimer", source);
        Assert.DoesNotContain("new Thread", source);
    }

    /// <summary>按大括号配平截取方法体，避免注释或其他方法中的同名调用造成假阳性。</summary>
    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"找不到方法: {signature}");
        var open = source.IndexOf('{', start + signature.Length);
        Assert.True(open >= 0, $"方法没有方法体: {signature}");
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return source[open..(i + 1)];
        }
        throw new InvalidDataException($"方法大括号未闭合: {signature}");
    }
}
