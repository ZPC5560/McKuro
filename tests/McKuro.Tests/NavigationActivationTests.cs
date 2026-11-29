using System.Reflection;
using System.Text.RegularExpressions;
using McKuro.Services;
using McKuro.ViewModels;
using Xunit;

namespace McKuro.Tests;

public class MockViewModel : ViewModelBase
{
    public bool? LastActive { get; private set; }
    public int SetActiveCount { get; private set; }
    public bool? LastShellVisible { get; private set; }
    public int SetShellVisibleCount { get; private set; }
    public int NavigatedToCount { get; private set; }

    public override void SetPageActive(bool active)
    {
        LastActive = active;
        SetActiveCount++;
    }

    public override void SetShellVisible(bool visible)
    {
        LastShellVisible = visible;
        SetShellVisibleCount++;
    }

    public override void OnNavigatedTo()
    {
        NavigatedToCount++;
    }
}

public class BaseViewModelImpl : ViewModelBase
{
    // Uses default implementation
}

public class NavigationActivationTests
{
    private static string RepositoryRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && dir is not null; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "src", "McKuro", "ViewModels"))
                && Directory.Exists(Path.Combine(dir, "src", "McKuro", "Views")))
            {
                return dir;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new DirectoryNotFoundException($"未能定位仓库根。起点: {AppContext.BaseDirectory}");
    }

    private static string ReadSource(string relativePath)
        => File.ReadAllText(Path.Combine(RepositoryRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripLineComments(string source)
        => Regex.Replace(source, @"//[^\r\n]*", "");

    /// <summary>按大括号配平截取指定构造函数的完整方法体(用于检验构造期不急于发起重任务)。</summary>
    private static string ExtractMethodBody(string source, string signaturePattern)
    {
        var match = Regex.Match(source, signaturePattern);
        Assert.True(match.Success, $"未找到匹配的方法签名: {signaturePattern}");
        var open = source.IndexOf('{', match.Index);
        Assert.True(open >= 0, $"方法缺少左大括号: {signaturePattern}");
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[open..(i + 1)];
                }
            }
        }
        throw new InvalidOperationException($"方法大括号未闭合: {signaturePattern}");
    }

    [Fact]
    public void ViewModelBase_DefaultImplementation_DoesNotThrow()
    {
        var vm = new BaseViewModelImpl();
        // Should not throw
        vm.SetPageActive(true);
        vm.SetPageActive(false);
        vm.SetShellVisible(false);
        vm.SetShellVisible(true);
        vm.OnNavigatedTo();
    }

    [Fact]
    public void MockViewModel_TracksActivationState()
    {
        var vm = new MockViewModel();
        
        vm.SetPageActive(false);
        Assert.Equal(false, vm.LastActive);
        Assert.Equal(1, vm.SetActiveCount);

        vm.SetPageActive(true);
        Assert.Equal(true, vm.LastActive);
        Assert.Equal(2, vm.SetActiveCount);
    }

    [Fact]
    public void NavigationContract_Emulation()
    {
        var oldVm = new MockViewModel();
        var newVm = new MockViewModel();

        // Emulate MainWindowViewModel's NavigateTo call sequence
        oldVm.SetPageActive(false); // Leaving old
        newVm.SetPageActive(true);  // Entering new

        Assert.Equal(false, oldVm.LastActive);
        Assert.Equal(1, oldVm.SetActiveCount);
        Assert.Equal(true, newVm.LastActive);
        Assert.Equal(1, newVm.SetActiveCount);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void HomeViewModel_Countdown_OnlyRunsWhenPageActiveAndShellVisible(
        bool isPageActive, bool shellVisible, bool expectedRunning)
    {
        // 主页倒计时只在「当前页为主页 且 主窗口可见」时运行:最小化/托盘隐藏时必须停表,恢复时重启
        Assert.Equal(expectedRunning, HomeViewModel.ShouldRunCountdown(isPageActive, shellVisible));
    }

    [Fact]
    public void HomeAndTower_Override_SetShellVisible_And_MainWindowPropagatesShellVisibility()
    {
        var baseSetShell = typeof(ViewModelBase).GetMethod(nameof(ViewModelBase.SetShellVisible));
        Assert.NotNull(baseSetShell);
        Assert.True(baseSetShell!.IsVirtual);

        Assert.Equal(typeof(HomeViewModel),
            typeof(HomeViewModel).GetMethod(nameof(ViewModelBase.SetShellVisible))?.DeclaringType);
        Assert.Equal(typeof(TowerViewModel),
            typeof(TowerViewModel).GetMethod(nameof(ViewModelBase.SetShellVisible))?.DeclaringType);

        var homeCode = StripLineComments(ReadSource("src/McKuro/ViewModels/HomeViewModel.cs"));
        Assert.Contains("ShouldRunCountdown(_isPageActive, _shellVisible)", homeCode);
        Assert.Contains("_countdownTimer.Start();", homeCode);
        Assert.Contains("_countdownTimer.Stop();", homeCode);

        var mainCode = StripLineComments(ReadSource("src/McKuro/ViewModels/MainWindowViewModel.cs"));
        Assert.Contains("private bool _shellVisible = true;", mainCode);
        Assert.Contains("nav.ViewModel.SetShellVisible(visible);", mainCode);
        // NavigateTo 在窗口隐藏态切页时必须先同步 _shellVisible,防止切到主页误启定时器
        var navBody = ExtractMethodBody(mainCode, @"public void NavigateTo\(NavigationItem item\)");
        var setShellIdx = navBody.IndexOf("CurrentPage?.SetShellVisible(_shellVisible);", StringComparison.Ordinal);
        var setActiveIdx = navBody.IndexOf("CurrentPage?.SetPageActive(true);", StringComparison.Ordinal);
        Assert.True(setShellIdx >= 0, "NavigateTo 必须把 _shellVisible 同步给新页面");
        Assert.True(setActiveIdx > setShellIdx, "NavigateTo 必须先同步 SetShellVisible 再调用 SetPageActive(true)");
    }

    [Fact]
    public void MainWindowViewModel_NavigateTo_Dispatches_OnNavigatedTo_Uniformly()
    {
        var baseMethod = typeof(ViewModelBase).GetMethod(nameof(ViewModelBase.OnNavigatedTo));
        Assert.NotNull(baseMethod);
        Assert.True(baseMethod!.IsVirtual);

        Type[] pageViewModels =
        [
            typeof(HomeViewModel),
            typeof(LauncherViewModel),
            typeof(GachaViewModel),
            typeof(RolesViewModel),
            typeof(SignViewModel),
            typeof(ActivityViewModel),
            typeof(WikiViewModel),
            typeof(RedemptionCodeViewModel),
            typeof(PlayTimeViewModel),
            typeof(TowerViewModel),
            typeof(AccountViewModel),
            typeof(SettingsViewModel),
        ];
        foreach (var vmType in pageViewModels)
        {
            var m = vmType.GetMethod(nameof(ViewModelBase.OnNavigatedTo), BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(m);
            Assert.Equal(vmType, m!.DeclaringType);
            // 确认是真正覆写 ViewModelBase.OnNavigatedTo,而非隐藏基类方法
            Assert.Equal(typeof(ViewModelBase), m.GetBaseDefinition().DeclaringType);
        }

        var mainCode = StripLineComments(ReadSource("src/McKuro/ViewModels/MainWindowViewModel.cs"));
        var navBody = ExtractMethodBody(mainCode, @"public void NavigateTo\(NavigationItem item\)");
        Assert.Contains("CurrentPage?.OnNavigatedTo();", navBody);
        Assert.DoesNotContain("is LauncherViewModel", navBody);
        Assert.DoesNotContain("is AccountViewModel", navBody);
        Assert.DoesNotContain("is TowerViewModel", navBody);
        Assert.DoesNotContain("is RolesViewModel", navBody);
        Assert.DoesNotContain("is WikiViewModel", navBody);
        Assert.DoesNotContain("is SettingsViewModel", navBody);
    }

    [Fact]
    public void ReminderCard_Timers_Are_Tracked_And_Stopped_On_Remove_And_Eviction()
    {
        var mainCode = StripLineComments(ReadSource("src/McKuro/ViewModels/MainWindowViewModel.cs"));
        Assert.Contains("Dictionary<ReminderCardItem, Avalonia.Threading.DispatcherTimer> _reminderTimers", mainCode);

        var showBody = ExtractMethodBody(mainCode, @"private void ShowReminderCard\(ReminderCardItem card\)");
        // 超出上限挤掉旧卡片必须走 RemoveReminderCard(停掉并移除对应定时器),不能直接 ReminderCards.RemoveAt(0)
        Assert.Contains("RemoveReminderCard(ReminderCards[0]);", showBody);
        Assert.DoesNotContain("ReminderCards.RemoveAt(0)", showBody);
        Assert.Contains("_reminderTimers[card] = timer;", showBody);

        var removeBody = ExtractMethodBody(mainCode, @"private void RemoveReminderCard\(ReminderCardItem card\)");
        Assert.Contains("_reminderTimers.Remove(card, out var timer)", removeBody);
        Assert.Contains("timer.Stop();", removeBody);
    }

    [Fact]
    public void NonInitialPageViewModels_Construct_Without_Eager_Loading()
    {
        // 这些非首屏页面构造期不依赖 AppServices 且不发起联网/磁盘重任务
        var tower = new TowerViewModel();
        Assert.False(tower.IsBusy);
        Assert.False(tower.HasData);

        var activity = new ActivityViewModel();
        Assert.False(activity.IsBusy);
        Assert.False(activity.HasData);
        Assert.False(activity.GanttDataReady);

        var redeem = new RedemptionCodeViewModel();
        Assert.False(redeem.IsLoading);
        Assert.False(redeem.HasData);

        var playTime = new PlayTimeViewModel();
        Assert.False(playTime.IsBusy);
        Assert.Empty(playTime.Last7Days);

        var gacha = new GachaViewModel();
        Assert.False(gacha.IsBusy);
        Assert.Empty(gacha.Pools);
        Assert.Equal(0, gacha.TotalPulls);
    }

    [Theory]
    [InlineData("HomeViewModel.cs", @"public HomeViewModel\(\)", "RefreshDailyAsync")]
    [InlineData("LauncherViewModel.cs", @"public LauncherViewModel\(\)", "LoadLauncherInfoAsync")]
    [InlineData("LauncherViewModel.cs", @"public LauncherViewModel\(\)", "CheckUpdateSilentlyAsync")]
    [InlineData("TowerViewModel.cs", @"public TowerViewModel\(\)", "LoadAsync")]
    [InlineData("SignViewModel.cs", @"public SignViewModel\(\)", "RefreshAllAccountsAsync")]
    [InlineData("ActivityViewModel.cs", @"public ActivityViewModel\(\)", "LoadAsync")]
    [InlineData("WikiViewModel.cs", @"public WikiViewModel\(\)", "LoadAsync")]
    [InlineData("RedemptionCodeViewModel.cs", @"public RedemptionCodeViewModel\(\)", "LoadAsync")]
    [InlineData("PlayTimeViewModel.cs", @"public PlayTimeViewModel\(\)", "RefreshFromDb")]
    [InlineData("PlayTimeViewModel.cs", @"public PlayTimeViewModel\(\)", "AnalyzeAsync")]
    [InlineData("GachaViewModel.cs", @"public GachaViewModel\(\)", "LoadExisting")]
    [InlineData("GachaViewModel.cs", @"public GachaViewModel\(\)", "PreloadUpIdsAsync")]
    [InlineData("GachaViewModel.cs", @"public GachaViewModel\(\)", "PreloadIconCatalogAsync")]
    [InlineData("AccountViewModel.cs", @"public AccountViewModel\(\)", "RefreshGameRoleLabelsAsync")]
    [InlineData("RolesViewModel.cs", @"public RolesViewModel\(", "LoadFromLocal")]
    public void PageViewModel_Constructors_Defer_HeavyLoad_To_OnNavigatedTo(
        string fileName, string ctorPattern, string forbiddenEagerCall)
    {
        var code = StripLineComments(ReadSource($"src/McKuro/ViewModels/{fileName}"));
        var ctorBody = ExtractMethodBody(code, ctorPattern);
        // 消息回调里的 recipient.<Method>() 属于事件触发(且受 _hasLoadedOnce 守卫),这里只禁止构造期直接急切调用
        Assert.DoesNotMatch($@"(?<!recipient\.)\b{Regex.Escape(forbiddenEagerCall)}\s*\(", ctorBody);
        Assert.Contains("public override void OnNavigatedTo()", code);
    }

    [Theory]
    [InlineData("HomeViewModel.cs")]
    [InlineData("TowerViewModel.cs")]
    [InlineData("SignViewModel.cs")]
    [InlineData("PlayTimeViewModel.cs")]
    [InlineData("RolesViewModel.cs")]
    [InlineData("LauncherViewModel.cs")]
    public void LazyLoadedViewModels_Guard_BackgroundMessages_With_HasLoadedOnce(string fileName)
    {
        // 尚未首次进页时收到后台消息(游戏结束/切号/换目录)不得偷偷触发全套网络请求
        var code = StripLineComments(ReadSource($"src/McKuro/ViewModels/{fileName}"));
        Assert.Contains("_hasLoadedOnce", code);
    }

    [Fact]
    public void GracefulShutdown_Disposes_Schedulers_And_AppServices_On_DesktopExit()
    {
        var shutdownMethod = typeof(AppServices).GetMethod(
            nameof(AppServices.Shutdown),
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            types: Type.EmptyTypes,
            modifiers: null);
        Assert.NotNull(shutdownMethod);
        Assert.Equal(typeof(void), shutdownMethod!.ReturnType);

        var servicesCode = StripLineComments(ReadSource("src/McKuro/Services/AppServices.cs"));
        var shutdownBody = ExtractMethodBody(servicesCode, @"public static void Shutdown\(\)");
        Assert.Contains("as IDisposable)?.Dispose()", shutdownBody);
        Assert.Contains("loggerFactory?.Dispose()", shutdownBody);

        var appCode = StripLineComments(ReadSource("src/McKuro/App.axaml.cs"));
        Assert.Contains("desktop.Exit +=", appCode);
        var schedulerIdx = appCode.IndexOf("_scheduler?.Dispose();", StringComparison.Ordinal);
        var reminderIdx = appCode.IndexOf("_reminderScheduler?.Dispose();", StringComparison.Ordinal);
        var shutdownIdx = appCode.IndexOf("AppServices.Shutdown();", StringComparison.Ordinal);
        Assert.True(schedulerIdx >= 0, "desktop.Exit 必须释放 _scheduler");
        Assert.True(reminderIdx > schedulerIdx, "desktop.Exit 必须释放 _reminderScheduler");
        Assert.True(shutdownIdx > reminderIdx, "AppServices.Shutdown 必须在调度器释放后执行");
    }
}
