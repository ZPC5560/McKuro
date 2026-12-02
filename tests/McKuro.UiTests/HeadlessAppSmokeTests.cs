using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

/// <summary>
/// Avalonia Headless UI 冒烟回归套件:
/// 覆盖纯逻辑单测永远拦不住的运行时 XAML 解析、StaticResource/DynamicResource 顺序、
/// 亮暗主题实时切换以及主窗口/关键视图在可视树中的挂载与布局。
/// </summary>
public sealed class HeadlessAppSmokeTests
{
    private static readonly object InitGate = new();
    private static bool _servicesInitialized;

    private static void EnsureServicesInitialized()
    {
        if (_servicesInitialized)
        {
            return;
        }
        lock (InitGate)
        {
            if (_servicesInitialized)
            {
                return;
            }
            var tempDir = Path.Combine(Path.GetTempPath(), "McKuro-UiTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            AppServices.Initialize(tempDir);
            LanguageService.Load("zh-Hans");
            McKuro.Core.Services.CoreStrings.Resolver = key => LanguageService.Get(key);
            McKuro.Core.Services.CoreStrings.CurrentLanguage = LanguageService.Current;
            _servicesInitialized = true;
        }
    }

    [AvaloniaFact]
    public void AppAxaml_加载全部语义色与动效令牌且亮暗主题切换无异常()
    {
        var app = Assert.IsType<McKuro.App>(Application.Current);

        string[] requiredTokens =
        [
            "McKuroAccent",
            "McKuroGlassFill",
            "McKuroCardFill",
            "McKuroDialogSurface",
            "McKuroSpeedValue",
            "McKuroRingOfficial",
            "McKuroTextOnVideo",
            "McKuroMotionPressDuration",
            "McKuroMotionHoverDuration",
            "McKuroEaseEnter",
        ];

        foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light, ThemeVariant.Default })
        {
            app.RequestedThemeVariant = variant;
            Dispatcher.UIThread.RunJobs();

            var resolvedVariant = app.ActualThemeVariant;
            foreach (var key in requiredTokens)
            {
                Assert.True(app.TryFindResource(key, resolvedVariant, out var value) && value is not null,
                    $"主题 {variant}(实际 {resolvedVariant}) 下缺失关键资源令牌: {key}");
            }
        }
    }

    [AvaloniaFact]
    public void MainWindow_挂载并依次切换全部导航页不抛出异常()
    {
        EnsureServicesInitialized();

        var vm = new MainWindowViewModel();
        var window = new MainWindow
        {
            DataContext = vm,
            Width = 1180,
            Height = 650,
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.NotEmpty(vm.NavigationItems);

            // 依次导航全部页面，验证每个页面的 View / DataTemplate / CompiledBinding 均能在可视树中完成布局
            foreach (var item in vm.NavigationItems)
            {
                vm.NavigateTo(item);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(item.Key, vm.SelectedNavigationItem?.Key);
            }

            // 在挂载状态下切换亮/暗主题，拦住 DynamicResource/ActualThemeVariantChanged 导致的 NRE
            var app = Application.Current!;
            app.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
            app.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void 核心弹窗与子视图_在无头可视树中可正常实例化并布局()
    {
        EnsureServicesInitialized();

        var views = new Func<Control>[]
        {
            () => new HomeView { DataContext = new HomeViewModel() },
            () => new SettingsView { DataContext = new SettingsViewModel() },
            () => new GachaView { DataContext = new GachaViewModel() },
            () => new RolesView { DataContext = new RolesViewModel() },
            () => new TowerView { DataContext = new TowerViewModel() },
            () => new ActivityView { DataContext = new ActivityViewModel() },
            () => new SignView { DataContext = new SignViewModel() },
            () => new PlayTimeView { DataContext = new PlayTimeViewModel() },
            () => new RedemptionCodeView { DataContext = new RedemptionCodeViewModel() },
            () => new WikiView { DataContext = new WikiViewModel() },
            () => new AccountView { DataContext = new AccountViewModel() },
        };

        foreach (var factory in views)
        {
            var host = new Window
            {
                Width = 1000,
                Height = 620,
                Content = factory(),
            };
            try
            {
                host.Show();
                Dispatcher.UIThread.RunJobs();
            }
            finally
            {
                host.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
    }
}
