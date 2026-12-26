using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Services.Game;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

/// <summary>
/// 统一游戏切换入口回归：左侧导航栏顶部双图标（官方启动器式）一键切换全局游戏，
/// 各数据页不再暴露独立游戏下拉框，所有已适配页同步跟随且持久化，下载/安装途中禁止切换。
/// </summary>
public sealed class UnifiedGameSwitcherTests
{
    private static readonly object Gate = new();
    private static bool _initialized;

    private static void EnsureInit()
    {
        lock (Gate)
        {
            if (_initialized) return;
            var dir = Directory.CreateTempSubdirectory("mckuro-unified-switch-");
            AppServices.Initialize(dir.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            LanguageService.Load("zh-Hans");
            _initialized = true;
        }
    }

    [AvaloniaFact]
    public void RailIcons_AreTheOnlyGameSwitchers_AndSwitchAllAdaptedPagesTogether()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        settings.SelectedGame = 0;
        AppServices.Settings.Save();

        var vm = new MainWindowViewModel(new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger());
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var wavesBtn = window.FindControl<Button>("GameSwitchWavesButton")!;
            var punishBtn = window.FindControl<Button>("GameSwitchPunishButton")!;
            Assert.NotNull(wavesBtn);
            Assert.NotNull(punishBtn);
            Assert.True(wavesBtn.IsEffectivelyVisible);
            Assert.True(punishBtn.IsEffectivelyVisible);
            Assert.True(vm.IsWavesGameSelected);

            // 其余页面不得再出现页内游戏切换下拉框。
            foreach (var name in new[] { "LauncherGamePicker", "HomeGamePicker", "ActivityGamePicker", "RolesGamePicker", "PlayTimeGamePicker", "AccountGamePicker" })
                Assert.Null(FindInCurrentVisualTree(window, name));
            Assert.Null(window.FindControl<ComboBox>("LauncherGamePicker"));

            // 导航到角色页再点战双图标：当前角色页、主页、活动、时长、账号与启动页全部同步到战双。
            var rolesNav = vm.NavigationItems.First(n => n.Key == NavigationKeys.Roles);
            vm.NavigateTo(rolesNav);
            Dispatcher.UIThread.RunJobs();
            vm.SwitchGameCommand.Execute("Punish");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(KuroGame.Punish.ToString() == "Punish" ? 1 : 0, settings.SelectedGame);
            Assert.True(vm.IsPunishGameSelected);
            Assert.Contains("active", punishBtn.Classes);
            Assert.DoesNotContain("active", wavesBtn.Classes);

            var roles = Assert.IsType<RolesViewModel>(rolesNav.ViewModel);
            Assert.True(roles.IsPunishSelected);
            Assert.True(roles.Punish.Catalogue is not null);
            var rolesTexts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
            Assert.Contains("未登录库街区", rolesTexts);
            Assert.Contains("我的指挥官", rolesTexts);

            // 逐个导航检查同步状态（切换游戏一次后切页无需任何二次切换操作）。
            foreach (var item in vm.NavigationItems)
            {
                vm.NavigateTo(item);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, settings.SelectedGame);
                switch (item.ViewModel)
                {
                    case HomeViewModel home: Assert.True(home.IsPunishHomeSelected); break;
                    case LauncherViewModel launcherItem: Assert.True(launcherItem.IsPunishSelected); break;
                    case RolesViewModel rolesItem: Assert.True(rolesItem.IsPunishSelected); break;
                    case ActivityViewModel activity: Assert.True(activity.IsPunishSelected); break;
                    case PlayTimeViewModel playTime: Assert.True(playTime.IsPunishSelected); break;
                    case AccountViewModel account: Assert.True(account.IsPunishAccountSelected); break;
                }
            }

            // 切回鸣潮：同样所有已适配页同步恢复。
            vm.SwitchGameCommand.Execute("Waves");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameSelected);
            Assert.False(roles.IsPunishSelected);

            // 下载/安装忙门：拒绝切换且保持设置与界面一致。
            var launcher = Assert.IsType<LauncherViewModel>(vm.NavigationItems.First(n => n.Key == NavigationKeys.Launcher).ViewModel);
            launcher.IsDownloading = true;
            vm.SwitchGameCommand.Execute("Punish");
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameSelected);
            launcher.IsDownloading = false;
        }
        finally
        {
            settings.SelectedGame = 0;
            AppServices.Settings.Save();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static Control? FindInCurrentVisualTree(Control root, string name)
        => root.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
}
