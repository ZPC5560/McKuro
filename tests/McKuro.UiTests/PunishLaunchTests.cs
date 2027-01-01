using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PunishLaunchTests
{
    [AvaloniaFact]
    public Task PatchDenied_DoesNotStartOrMinimize_AndSuccessfulLaunchKeepsPathAndArguments() =>
        WithProfile(async profile =>
        {
            var monitor = AppServices.PunishMonitor;
            profile.StartGameArguments = "  -screen-width 1920 -sample \"two words\"  ";
            File.WriteAllText(Path.Combine(profile.GameRootDir, "PGR.exe"), "fixture");
            var assets = Directory.CreateDirectory(Path.Combine(profile.GameRootDir, "PGR_Data", "StreamingAssets"));
            var document = assets.CreateSubdirectory("document");
            var download = assets.CreateSubdirectory("download");
            var index = Path.Combine(document.FullName, "client2cdn.download");
            File.WriteAllText(index, "preserve");
            var denied = true;
            var running = false;
            ProcessStartInfo? started = null;
            var page = new PunishLauncherViewModel(AppServices.Settings, AppServices.PunishVersions, AppServices.PunishInstaller)
            {
                GameRunning = () => running,
                CheckPatchAccess = path =>
                {
                    if (denied) throw new UnauthorizedAccessException("client2cdn.download");
                    PunishPatchAccess.EnsureWritable(path);
                },
                StartProcess = info =>
                {
                    started = info;
                    return Process.GetCurrentProcess();
                },
            };
            await page.LaunchPunishCommand.ExecuteAsync(null);
            Assert.Equal(LanguageService.Get("Launcher.Punish.PatchDenied"), page.Status);
            Assert.Null(started);
            Assert.Equal(GameSessionState.Idle, monitor.State);
            denied = false;
            running = true;
            await page.LaunchPunishCommand.ExecuteAsync(null);
            Assert.Equal(LanguageService.Get("Launcher.Punish.AlreadyRunning"), page.Status);
            Assert.Null(started);
            running = false;
            await page.LaunchPunishCommand.ExecuteAsync(null);
            Assert.NotNull(started);
            Assert.Equal(Path.Combine(profile.GameRootDir, "PGR.exe"), started.FileName);
            Assert.Equal(profile.GameRootDir, started.WorkingDirectory);
            Assert.Equal(profile.StartGameArguments.Trim(), started.Arguments);
            Assert.True(started.UseShellExecute);
            Assert.Empty(started.Verb);
            Assert.Equal(GameSessionState.Launching, monitor.State);
            Assert.Equal(index, Assert.Single(document.GetFiles()).FullName);
            Assert.Equal("preserve", File.ReadAllText(index));
            Assert.Empty(download.GetFiles());
            monitor.Reset();
            monitor.SimulateSessionEndedForSmoke(GameSessionEndReason.Failed);
            Assert.Equal(LanguageService.Get("Launcher.LaunchProcessDied"), page.Status);
        });

    [AvaloniaFact]
    public Task PunishWindowSettings_AppearInGameLaunchTabAndDoNotChangeWaves() =>
        WithProfile(profile =>
        {
            var settings = AppServices.Settings.Current;
            var vm = new SettingsViewModel();
            vm.ApplyGlobalGame(KuroGame.Punish);
            var view = new SettingsView { DataContext = vm };
            var window = new Window { Width = 920, Height = 620, Content = view };
            try
            {
                window.Show();
                vm.SelectCategoryCommand.Execute(vm.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
                vm.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameLaunch);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var labels = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
                    .Select(t => t.Text).ToArray();
                Assert.Contains(LanguageService.Get("Settings.MinimizeOnLaunch"), labels);
                Assert.Contains(LanguageService.Get("Settings.MinimizeLocation"), labels);
                Assert.Contains(LanguageService.Get("Settings.AfterExit"), labels);
                Assert.True(vm.MinimizeOnLaunch);
                vm.MinimizeLocationIndex = 1;
                vm.AfterGameExitIndex = 0;
                vm.MinimizeOnLaunch = false;
                Assert.False(vm.ShowMinimizeLocationSetting);
                Assert.Equal("Tray", profile.MinimizeLocationOnLaunch);
                Assert.Equal("KeepCurrent", profile.AfterGameExitAction);
                vm.ApplyGlobalGame(KuroGame.Waves);
                Assert.False(vm.MinimizeOnLaunch);
                Assert.Equal(0, vm.MinimizeLocationIndex);
                Assert.Equal("Taskbar", settings.MinimizeLocationOnLaunch);
                vm.MinimizeOnLaunch = true;
                vm.ApplyGlobalGame(KuroGame.Punish);
                Assert.False(vm.MinimizeOnLaunch);
                Assert.True(settings.MinimizeOnLaunch);
                Assert.Equal(1, vm.MinimizeLocationIndex);
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });

    [AvaloniaFact]
    public Task PunishTrayAndExit_RespectOtherActiveGamesAndDownloads() =>
        WithProfile(profile =>
        {
            var launcher = new LauncherViewModel();
            launcher.ApplyGlobalGame(KuroGame.Punish);
            var shell = new MainWindow();
            try
            {
                shell.Show();
                Assert.True(launcher.CanApplyPunishExitAction);
                AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.InGame);
                Assert.False(launcher.CanApplyPunishExitAction);
                AppServices.GameMonitor.Reset();
                launcher.IsDownloading = true;
                Assert.False(launcher.CanApplyPunishExitAction);
                launcher.IsDownloading = false;
                AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Launching);
                shell.WindowState = WindowState.Minimized;
                Assert.True(shell.IsVisible);
                shell.RestoreFromHidden();
                profile.MinimizeLocationOnLaunch = "Tray";
                shell.WindowState = WindowState.Minimized;
                Assert.False(shell.IsVisible);
                shell.RestoreFromHidden();
                Assert.True(shell.IsVisible);
                Assert.Equal(WindowState.Normal, shell.WindowState);
                AppServices.Settings.Current.SelectedGame = (int)KuroGame.Waves;
                Assert.False(launcher.CanApplyPunishExitAction);
            }
            finally { shell.Close(); }
            return Task.CompletedTask;
        });

    private static async Task WithProfile(Func<PunishGameSettings, Task> action)
    {
        var root = Directory.CreateTempSubdirectory("mckuro-pgr-launch-");
        var services = AppServices.BuildForTesting(root.FullName);
        var previous = LanguageService.Current;
        LanguageService.Load("zh-Hans");
        try
        {
            await AppServices.RunHeadlessAsync(root.FullName, services, async () =>
            {
                var settings = AppServices.Settings.Current;
                settings.WavesGameEnabled = settings.PunishGameEnabled = true;
                settings.SelectedGame = (int)KuroGame.Punish;
                var profile = Assert.IsType<PunishGameSettings>(settings.ForGame(KuroGame.Punish));
                profile.GameRootDir = root.CreateSubdirectory("Game Dir").FullName;
                try { await action(profile); }
                finally
                {
                    AppServices.GameMonitor.Reset();
                    AppServices.PunishMonitor.Reset();
                    Dispatcher.UIThread.RunJobs();
                }
            });
        }
        finally
        {
            (services as IDisposable)?.Dispose();
            LanguageService.Load(previous);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            root.Delete(true);
        }
    }
}
