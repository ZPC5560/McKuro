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
/// macOS 原生版（Mac App Store WutheringWaves.app）启动页接入的界面回归：
/// 已安装 → 显示「启动游戏」+ 常驻版本卡，不显示 Windows 的下载安装/修复/画质入口；
/// 检测到 App Store 新版 → 额外显示「App Store 更新」按钮，同时保留启动按钮。
/// </summary>
public sealed class MacAppStoreUiTests
{
    private static string CreateFakeBundle(string root, string version)
    {
        var app = Path.Combine(root, "WutheringWaves.app");
        var contents = Path.Combine(app, "Contents");
        Directory.CreateDirectory(Path.Combine(contents, "MacOS"));
        Directory.CreateDirectory(Path.Combine(contents, "_MASReceipt"));
        File.WriteAllText(Path.Combine(contents, "MacOS", "Client-Mac-Shipping"), "fixture");
        File.WriteAllText(Path.Combine(contents, "Info.plist"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict>"
            + "<key>CFBundleIdentifier</key><string>" + MacAppStoreGameManager.WavesBundleIdentifier + "</string>"
            + "<key>CFBundleShortVersionString</key><string>" + version + "</string>"
            + "<key>CFBundleVersion</key><string>1</string>"
            + "<key>CFBundleExecutable</key><string>Client-Mac-Shipping</string>"
            + "</dict></plist>");
        return app;
    }

    [AvaloniaFact]
    public void MacLauncher_DetectsInstalledBundle_AndShowsMacEntriesInsteadOfPcInstall()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var temp = Directory.CreateTempSubdirectory("mckuro-mac-ui-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = AppServices.Settings.Current;
        var original = (settings.GameRootDir, settings.SelectedGame, settings.WavesGameEnabled);
        try
        {
            var app = CreateFakeBundle(temp.FullName, "4.0.0");
            settings.GameRootDir = app;
            settings.SelectedGame = 0;
            settings.WavesGameEnabled = true;

            var vm = new LauncherViewModel();
            Assert.True(vm.IsMacAppMode);
            Assert.True(vm.IsInstalled);
            Assert.Equal("4.0.0", vm.MacLocalVersionText);
            Assert.True(vm.ShowMacLaunchButton);
            Assert.False(vm.ShowLaunchButton);
            Assert.False(vm.ShowInstallButton);
            Assert.False(vm.ShowRepairButton);
            Assert.False(vm.ShowMacAppStoreUpdateButton);
            Assert.False(vm.ShowMacPlatformNotice);
            Assert.True(vm.ShowLauncherMenuButton);
            Assert.False(vm.HasNativePcPackageManagement);
            Assert.NotNull(vm.MacVersionCard);
            Assert.Equal(LanguageService.Get("Launcher.Mac.CardTitle"), vm.MacVersionCard!.Title);
            Assert.Contains("4.0.0", vm.MacVersionCard.State);

            var view = new LauncherView { DataContext = vm };
            var window = new Window { Width = 1180, Height = 656, Content = view };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(view.FindControl<Button>("MacLaunchGameButton")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Button>("LaunchGameButton")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Button>("MacAppStoreUpdateButton")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Button>("WavesInstallButton")!.IsEffectivelyVisible);
                Assert.True(view.FindControl<Border>("MacVersionCard")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Border>("LauncherVersionCard")!.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            settings.GameRootDir = original.GameRootDir;
            settings.SelectedGame = original.SelectedGame;
            settings.WavesGameEnabled = original.WavesGameEnabled;
            try { temp.Delete(recursive: true); } catch { /* ignore */ }
        }
    }

    [AvaloniaFact]
    public void MacLauncher_NewerStoreVersion_ShowsAppStoreUpdate_AndKeepsLaunchButton()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var temp = Directory.CreateTempSubdirectory("mckuro-mac-ui2-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = AppServices.Settings.Current;
        var original = (settings.GameRootDir, settings.SelectedGame, settings.WavesGameEnabled);
        try
        {
            var app = CreateFakeBundle(temp.FullName, "4.0.0");
            settings.GameRootDir = app;
            settings.SelectedGame = 0;
            settings.WavesGameEnabled = true;

            var vm = new LauncherViewModel();
            vm.SetMacStoreReleaseForTest("4.0.1", hasUpdate: true);
            Assert.True(vm.MacHasStoreUpdate);
            Assert.True(vm.HasUpdate);
            Assert.True(vm.ShowMacAppStoreUpdateButton);
            Assert.True(vm.ShowMacLaunchButton);
            Assert.False(vm.ShowInstallUpdate);
            Assert.Equal("4.0.1", vm.MacStoreVersion);
            Assert.Contains("4.0.1", vm.MacVersionCard!.State);
            Assert.Equal("4.0.1", vm.MacVersionCard.Target);
            Assert.Equal("4.0.0", vm.MacVersionCard.Local);

            var view = new LauncherView { DataContext = vm };
            var window = new Window { Width = 1180, Height = 656, Content = view };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(view.FindControl<Button>("MacAppStoreUpdateButton")!.IsEffectivelyVisible);
                Assert.True(view.FindControl<Button>("MacLaunchGameButton")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Button>("LaunchGameButton")!.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            settings.GameRootDir = original.GameRootDir;
            settings.SelectedGame = original.SelectedGame;
            settings.WavesGameEnabled = original.WavesGameEnabled;
            try { temp.Delete(recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void GameDirValidator_OnMacOS_AcceptsWavesAppBundle()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var temp = Directory.CreateTempSubdirectory("mckuro-mac-gdv-");
        try
        {
            var app = CreateFakeBundle(temp.FullName, "4.0.0");
            Assert.Equal(GameDirVerdict.ExistingInstall, GameDirValidator.Validate(app));
            Assert.Equal(GameDirVerdict.ExistingInstall, GameDirValidator.Validate(temp.FullName));
        }
        finally
        {
            try { temp.Delete(recursive: true); } catch { /* ignore */ }
        }
    }
}
