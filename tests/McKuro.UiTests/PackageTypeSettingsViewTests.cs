using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Services.Game;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PackageTypeSettingsViewTests
{
    [AvaloniaFact]
    public async Task WavesLaunchSettings_OmitResourceControls_AndPreserveLauncherSelection()
    {
        var root = Directory.CreateTempSubdirectory("mckuro-p4-ui-");
        AppServices.Initialize(root.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var settings = AppServices.Settings.Current;
        var original = (settings.WavesGameEnabled, settings.SyncPackageTypeToGame, settings.PackageTypePreference, settings.ResourceLevel);
        LanguageService.Load("zh-Hans");
        var window = new Window { Width = 1000, Height = 760 };
        try
        {
            settings.WavesGameEnabled = true;
            settings.SyncPackageTypeToGame = true;
            settings.PackageTypePreference = "min";
            var vm = new SettingsViewModel();
            vm.ApplyGlobalGame(KuroGame.Waves);
            var launcher = new LauncherViewModel();
            await launcher.SelectResourceLevelCommand.ExecuteAsync(new ResourceLevelItem
            {
                Value = "uhd", BundleName = "UHD", DisplayName = "极致", SizeText = "80 GB", Installed = true,
            });
            Assert.Equal("uhd", settings.ResourceLevel);

            var view = new SettingsView { DataContext = vm };
            window.Content = view;
            window.Show();
            vm.SelectCategoryCommand.Execute(vm.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
            vm.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameLaunch);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var labels = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
            Assert.Contains("DX11 启动", labels);
            Assert.Contains("自定义参数", labels);
            Assert.DoesNotContain(labels, text => text is "资源等级" or "规格偏好" or "立即同步"
                || text?.Contains("PackageState.json") == true || text?.Contains("-krqlv") == true);
            Assert.Equal("uhd", settings.ResourceLevel);
            Assert.True(settings.SyncPackageTypeToGame);
            Assert.Equal("min", settings.PackageTypePreference);
        }
        finally
        {
            window.Close();
            (settings.WavesGameEnabled, settings.SyncPackageTypeToGame, settings.PackageTypePreference, settings.ResourceLevel) = original;
            AppServices.Settings.Save();
            // 若本测试首次初始化了容器，先 Shutdown 释放 SQLite 连接与后台句柄，避免 Windows 下删目录报 McKuro.db 占用。
            if (AppServices.AppDataDir == root.FullName)
            {
                AppServices.Shutdown();
            }
            try { if (Directory.Exists(root.FullName)) Directory.Delete(root.FullName, true); } catch (IOException) { }
        }
    }
}
