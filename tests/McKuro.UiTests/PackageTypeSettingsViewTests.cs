using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PackageTypeSettingsViewTests
{
    [AvaloniaFact]
    public async Task PackageTypeSync_DefaultOff_NeverTouchesDisk_ExplicitEnableWritesOnlyLanded()
    {
        var root = Directory.CreateTempSubdirectory("mckuro-p4-ui-");
        AppServices.Initialize(root.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var gameRoot = Path.Combine(root.FullName, "game");
        Directory.CreateDirectory(gameRoot);
        File.WriteAllText(Path.Combine(gameRoot, GamePathResolver.ExeRootName), "MZ");
        var statePath = Path.Combine(gameRoot, "Client", "Saved", "LauncherBridge", "PackageState.json");

        var oldSync = AppServices.Settings.Current.SyncPackageTypeToGame;
        AppServices.Settings.Current.SyncPackageTypeToGame = false;
        LanguageService.Load("zh-Hans");
        var vm = new SettingsViewModel();
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Width = 1000, Height = 760, Content = view };
        try
        {
            window.Show();
            vm.SelectCategoryCommand.Execute(vm.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
            vm.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameLaunch);
            Assert.False(vm.SyncPackageTypeToGame);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "立即同步") && b.IsEffectivelyVisible);

            // 打开灰度开关但没有安装落地 -> 明确提示未落地且不写 PackageState.json
            vm.SyncPackageTypeToGame = true;
            await vm.ApplyPackageTypeSelectionCommand.ExecuteAsync(null);
            Assert.Contains("尚未按该规格", vm.PackageTypeStatusText, StringComparison.Ordinal);
            Assert.False(File.Exists(statePath));

            vm.SyncPackageTypeToGame = false;
            Assert.DoesNotContain(vm.PackageTypeStatusText, "");
        }
        finally
        {
            window.Close();
            AppServices.Settings.Current.SyncPackageTypeToGame = oldSync;
            AppServices.Settings.Save();
            // 若本测试首次初始化了容器，先 Shutdown 释放 SQLite 连接与后台句柄，避免 Windows 下删目录报 McKuro.db 占用。
            if (AppServices.AppDataDir == root.FullName)
            {
                AppServices.Shutdown();
            }
            try { if (Directory.Exists(root.FullName)) Directory.Delete(root.FullName, true); } catch (IOException) { }
        }
        await Task.CompletedTask;
    }
}
