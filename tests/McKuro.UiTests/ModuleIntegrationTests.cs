using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Infrastructure;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Examples;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.UiTests;

[CollectionDefinition(DisableParallelization = true)]
public sealed class IsolatedModuleContainer;

[Collection(typeof(IsolatedModuleContainer))]
public sealed class ModuleIntegrationTests
{
    private static async Task WithModuleAsync(Func<NextGameModule, Task> test, params IGameModule[] additional)
    {
        var dir = Directory.CreateTempSubdirectory("mckuro-shell-module-");
        var services = new ServiceCollection();
        var log = NullLoggerFactory.Instance;
        AppServices.RegisterCore(services, dir.FullName, log, dir.FullName);
        var module = new NextGameModule { LaunchAsyncHandler = _ => throw new InvalidOperationException("Unexpected launch") };
        services.AddSingleton<IGameModule>(module);
        foreach (var extra in additional) services.AddSingleton(extra);
        try
        {
            using var provider = services.BuildServiceProvider();
            LanguageService.Load("zh-Hans");
            var db = provider.GetRequiredService<AppDatabase>();
            try { await AppServices.RunHeadlessAsync(dir.FullName, provider, () => test(module)); }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearPool(db.Connection); }
        }
        finally { dir.Delete(recursive: true); }
    }

    private static MainWindow Show(MainWindowViewModel shell)
    {
        var window = new MainWindow { DataContext = shell, Width = 1060, Height = 654 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window;
    }

    private static T Find<T>(MainWindow window, string name) where T : Control
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return Assert.Single(window.GetVisualDescendants().OfType<T>(), c => c.Name == name);
    }

    private static void Click(MainWindow window, Control button)
    {
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public Task RegisteredModule_CardOpensOwnPagesAndLaunchesOnlyItsConfiguredClient() => WithModuleAsync(async module =>
    {
        var runtime = AppServices.Games.Get(NextGameModule.Id);
        var root = Directory.CreateDirectory(Path.Combine(AppServices.AppDataDir, "example")).FullName;
        var exe = Path.Combine(root, module.Profile.ExeName);
        File.WriteAllText(exe, "fixture");
        runtime.ProfileSettings.GameRootDir = root;
        runtime.ProfileSettings.StartGameArguments = "--example";
        runtime.Accounts.AddOrUpdate(new() { UserId = "321", Nickname = "Example-account", IsTokenLogin = true });
        GameLaunchRequest? launched = null;
        module.LaunchAsyncHandler = request => { launched = request; return Task.CompletedTask; };
        var shell = new MainWindowViewModel(new WeakReferenceMessenger());
        var window = Show(shell);
        try
        {
            var home = Assert.IsType<HomeViewModel>(shell.CurrentPage);
            var cards = Find<Grid>(window, "HomeGameCards");
            Assert.Equal(3, cards.Children.OfType<Button>().Count(c => c.IsVisible));
            var button = Find<Button>(window, "GameSwitchExampleButton");
            Click(window, button);
            Assert.Equal((int)NextGameModule.Id, shell.SelectedGameIndex);
            Assert.Equal((int)NextGameModule.Id, home.HomeGameIndex);
            Assert.Equal(module.Profile.DisplayName, home.GameName);
            Assert.True(home.IsInstalled);
            Assert.True(home.IsLoggedIn);
            Assert.False(Find<ScrollViewer>(window, "TodayScroll").IsEffectivelyVisible);
            Assert.Contains("active", button.Classes);
            Assert.Equal(new[] { "Home", "Launcher", "Account", "Settings" }, shell.NavigationItems.Select(n => n.Key));
            shell.NavigateToKey(NavigationKeys.Gacha);
            Assert.Same(home, shell.CurrentPage);

            Click(window, Find<Button>(window, "ModuleOpenLauncher"));
            var launcher = Assert.IsType<ModuleLauncherViewModel>(shell.CurrentPage);
            Click(window, Find<Button>(window, "ModuleLaunchButton"));
            await launcher.LaunchCommand.ExecutionTask!;
            Assert.Equal(new GameLaunchRequest(NextGameModule.Id, exe, root, GameServerType.Unknown, "--example"), launched);
            File.Delete(exe);
            launched = null;
            Click(window, Find<Button>(window, "ModuleLaunchButton"));
            await launcher.LaunchCommand.ExecutionTask!;
            Assert.Null(launched);
            Assert.Equal(LanguageService.Get("Launcher.NotInstalled"), launcher.Status);
            Assert.True(Find<Button>(window, "ModuleDirectoryButton").IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "ModuleLaunchButton").IsEffectivelyVisible);
            File.WriteAllText(exe, "fixture");
            shell.NavigateToKey(NavigationKeys.Account);
            Assert.Equal("Example-account", Find<TextBlock>(window, "ExampleAccount").Text);
            shell.SwitchGameToggleCommand.Execute(null);
            Assert.True(shell.IsWavesGameSelected);
            Assert.IsType<AccountViewModel>(shell.CurrentPage);
            shell.SwitchGlobalGame(KuroGame.Punish);
            Assert.True(Assert.IsType<AccountViewModel>(shell.CurrentPage).IsPunishAccountSelected);
            shell.OpenGameLauncher(NextGameModule.Id);
            Assert.Same(launcher, shell.CurrentPage);
            shell.SwitchGlobalGame(KuroGame.Waves);
            Assert.IsType<LauncherViewModel>(shell.CurrentPage);
            launched = null;
            await launcher.LaunchCommand.ExecuteAsync(null);
            Assert.Null(launched);
        }
        finally
        {
            shell.CurrentPage?.SetPageActive(false);
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    [AvaloniaTheory]
    [InlineData(KuroGame.Waves)]
    [InlineData(KuroGame.Punish)]
    public Task FirstBuiltInSwitch_UsesTargetAccountsFromConstruction(KuroGame target) => WithModuleAsync(_ =>
    {
        var runtime = AppServices.Games.Get(NextGameModule.Id);
        runtime.Accounts.AddOrUpdate(new() { UserId = "42", Mobile = "13800000042", Token = "fixture", IsTokenLogin = true });
        var shell = new MainWindowViewModel(new WeakReferenceMessenger(), NextGameModule.Id);
        shell.NavigateToKey(NavigationKeys.Account);
        shell.SwitchGlobalGame(target);
        Assert.Equal((int)target, shell.SelectedGameIndex);
        var account = Assert.IsType<AccountViewModel>(shell.CurrentPage);
        Assert.Equal(target == KuroGame.Punish, account.IsPunishAccountSelected);
        Assert.Empty(account.KuroAccountItems);
        Assert.Empty(account.MobileInput);
        Assert.Empty(account.CloudMobile);
        Assert.Empty(account.GuideMobile);
        Assert.False(shell.NavigationItems.Select(n => n.ViewModel).OfType<SignViewModel>().Single().IsLoggedIn);
        Assert.Equal(target, shell.NavigationItems.Select(n => n.ViewModel).OfType<LauncherViewModel>().Single().SelectedGlobalGame);
        Assert.Equal("42", runtime.Accounts.Current!.UserId);
        shell.CurrentPage?.SetPageActive(false);
        return Task.CompletedTask;
    });

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ModuleLauncher_ReenteringPageDiscardsLateFailure(bool changeDirectory) => WithModuleAsync(async module =>
    {
        var runtime = AppServices.Games.Get(NextGameModule.Id);
        var root = Directory.CreateDirectory(Path.Combine(AppServices.AppDataDir, "original")).FullName;
        File.WriteAllText(Path.Combine(root, module.Profile.ExeName), "fixture");
        runtime.ProfileSettings.GameRootDir = root;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        module.LaunchAsyncHandler = _ => gate.Task;
        var shell = new MainWindowViewModel(new WeakReferenceMessenger(), NextGameModule.Id);
        var launcher = Assert.IsType<ModuleLauncherViewModel>(shell.CurrentPage);
        var pending = launcher.LaunchCommand.ExecuteAsync(null);
        shell.NavigateToKey(NavigationKeys.Settings);
        if (changeDirectory)
        {
            var next = Directory.CreateDirectory(Path.Combine(AppServices.AppDataDir, "next")).FullName;
            File.WriteAllText(Path.Combine(next, module.Profile.ExeName), "fixture");
            shell.SettingsPage.GameRootDir = next;
        }
        shell.NavigateToKey(NavigationKeys.Launcher);
        Assert.Same(launcher, shell.CurrentPage);
        gate.SetException(new InvalidOperationException("old-target"));
        await pending;
        Assert.Equal(LanguageService.Get("Launcher.GameReady"), launcher.Status);
        launcher.SetPageActive(false);
    });

    [AvaloniaFact]
    public Task ModuleLauncher_OnlyLatestRequestForCurrentPathCanSetStatus() => WithModuleAsync(async module =>
    {
        var runtime = AppServices.Games.Get(NextGameModule.Id);
        runtime.Settings.Current.SelectedGame = (int)runtime.Game;
        runtime.ProfileSettings.GameRootDir = AppServices.AppDataDir;
        File.WriteAllText(Path.Combine(AppServices.AppDataDir, module.Profile.ExeName), "fixture");
        var shortcut = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var launcher = new ModuleLauncherViewModel(runtime, module) { CreateShortcut = _ => shortcut.Task };
        launcher.SetPageActive(true);
        launcher.OnNavigatedTo();
        var pending = launcher.CreateShortcutCommand.ExecuteAsync(null);
        module.LaunchAsyncHandler = _ => throw new InvalidOperationException("latest");
        await launcher.LaunchCommand.ExecuteAsync(null);
        shortcut.SetResult(true);
        await pending;
        Assert.Equal(LanguageService.Format("Launcher.LaunchFailed", "latest"), launcher.Status);

        launcher.OnNavigatedTo();
        shortcut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = launcher.CreateShortcutCommand.ExecuteAsync(null);
        var next = Directory.CreateDirectory(Path.Combine(AppServices.AppDataDir, "new")).FullName;
        File.WriteAllText(Path.Combine(next, module.Profile.ExeName), "fixture");
        runtime.ProfileSettings.GameRootDir = next;
        shortcut.SetResult(false);
        await pending;
        Assert.Equal(LanguageService.Get("Launcher.GameReady"), launcher.Status);
        await launcher.CreateShortcutCommand.ExecuteAsync(null);
        Assert.Equal(LanguageService.Get("Launcher.ShortcutFailed"), launcher.Status);
        launcher.SetPageActive(false);
    });

    [AvaloniaFact]
    public Task OnlyThirdGame_RestartShortcutSettingsAndDisablePreserveValidSelection() => WithModuleAsync(module =>
    {
        var settings = AppServices.Settings;
        settings.Current.WavesGameEnabled = settings.Current.PunishGameEnabled = false;
        settings.Current.SelectedGame = (int)NextGameModule.Id;
        settings.Save();
        settings.Reload();
        var registry = AppServices.Games.Registry;
        var target = registry.ParseGame([registry.Argument(NextGameModule.Id)]);
        var shell = new MainWindowViewModel(new WeakReferenceMessenger(), target);
        var window = Show(shell);
        try
        {
            Assert.IsType<ModuleLauncherViewModel>(shell.CurrentPage);
            Click(window, Find<Button>(window, "ModuleDirectoryButton"));
            Assert.Same(shell.SettingsPage, shell.CurrentPage);
            Assert.True(shell.SettingsPage.IsGameDirActive);
            Assert.Equal(NextGameModule.Id, shell.SettingsPage.EditingGame);
            shell.NavigateToKey(NavigationKeys.Home);
            Assert.False(Find<ScrollViewer>(window, "GameCardsScroll").IsEffectivelyVisible);
            shell.NavigateToKey(NavigationKeys.Settings);
            var editor = shell.SettingsPage;
            editor.SelectCategoryCommand.Execute(editor.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
            editor.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameDir);
            var toggle = Find<ToggleSwitch>(window, "ExampleGameEnabledSwitch");
            Assert.False(toggle.IsEffectivelyEnabled);
            Assert.Equal(NextGameModule.Id, editor.EditingGame);
            Assert.False(editor.HasServerChoices);
            Assert.DoesNotContain(editor.CurrentSubTabs, t => t.Key == SettingsCategoryKeys.GameRepair);
            editor.GameRootDir = "example-path";
            editor.StartGameArguments = "--other";
            editor.WavesGameEnabled = true;
            Assert.True(toggle.IsEffectivelyEnabled);
            editor.SelectSettingsGameCommand.Execute("Waves");
            Assert.Equal((int)NextGameModule.Id, shell.SelectedGameIndex);
            Assert.Equal("", editor.GameRootDir);
            Assert.Equal("", editor.StartGameArguments);
            editor.SelectSettingsGameCommand.Execute(module.Key);
            Assert.Equal("example-path", editor.GameRootDir);
            Assert.Equal("--other", editor.StartGameArguments);
            editor.GameOptions.Single(x => x.Game == NextGameModule.Id).Enabled = false;
            Assert.True(shell.IsWavesGameSelected);
            Assert.True(editor.IsWavesSelected);
            shell.SwitchGameCommand.Execute(module.Key);
            Assert.True(shell.IsWavesGameSelected);
            settings.Reload();
            Assert.Equal("example-path", settings.Current.ForGame(NextGameModule.Id).GameRootDir);
            Assert.False(settings.Current.IsGameEnabled(NextGameModule.Id));
        }
        finally
        {
            shell.CurrentPage?.SetPageActive(false);
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
        return Task.CompletedTask;
    });

    private sealed class SessionProbe : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage { Content = new StringContent("""{"code":0,"data":[]}""") };
        }
    }

    [AvaloniaFact]
    public Task StartupSession_UsesShortcutGameAndDropsRequestsIfSelectionChanges() => WithModuleAsync(async module =>
    {
        var games = AppServices.Games;
        var settings = AppServices.Settings.Current;
        games.Waves.Accounts.AddOrUpdate(new() { UserId = "123", Token = "waves", IsTokenLogin = true });
        games.Punish.Accounts.AddOrUpdate(new() { UserId = "456", Token = "punish", IsTokenLogin = true });
        games.Get(NextGameModule.Id).Accounts.AddOrUpdate(new() { UserId = "789", Token = "other", IsTokenLogin = true });
        var shell = new MainWindowViewModel(new WeakReferenceMessenger(), games.FindGame(module.Key));
        using var probe = new SessionProbe();
        using var http = new HttpClient(probe);
        var client = new KuroClient(http);
        await App.PrewarmWhenKuroSessionExpiredAsync(Task.CompletedTask, client);
        Assert.Empty(probe.Bodies);
        shell.CurrentPage?.SetPageActive(false);

        settings.SelectedGame = (int)KuroGame.Waves;
        var network = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = App.PrewarmWhenKuroSessionExpiredAsync(network.Task, client);
        settings.SelectedGame = (int)KuroGame.Punish;
        network.SetResult();
        await pending;
        Assert.Empty(probe.Bodies);
        await App.PrewarmWhenKuroSessionExpiredAsync(Task.CompletedTask, client);
        Assert.Equal($"gameId={games.Punish.Module.Profile.CommunityGameId}", Assert.Single(probe.Bodies));
    });

    private sealed class CustomLauncherModule : IGameModule
    {
        public const KuroGame Id = (KuroGame)74;
        public string Key => "CustomLauncher";
        public GameProfile Profile { get; } = new NextGameModule().Profile with
        {
            Game = Id, DisplayName = "自定义启动页", GameIdentity = "CustomLauncher", ExeName = "CustomLauncher.exe",
        };
        public IEnumerable<ModulePage> CreatePages(GameInstanceSet.Runtime runtime) => [new CustomLauncherPage()];
    }

    private sealed class CustomLauncherPage : ModulePage
    {
        public override string Key => NavigationKeys.Launcher;
        public override string Title => "自定义启动页";
        public override FluentIcons.Common.Icon Icon => FluentIcons.Common.Icon.Play;
        public override Control BuildView() => new TextBlock { Name = "CustomTitle", Text = Title };
        public bool WritingFiles { get; set; }
        public override bool CanChangeGame => !WritingFiles;
    }

    [AvaloniaFact]
    public Task CustomLauncher_HomeUsesRegisteredPageAndHonorsExclusiveFileOperations() => WithModuleAsync(_ =>
    {
        var shell = new MainWindowViewModel(new WeakReferenceMessenger());
        var window = Show(shell);
        try
        {
            shell.SwitchGlobalGame(CustomLauncherModule.Id);
            Click(window, Find<Button>(window, "ModuleOpenLauncher"));
            var page = Assert.IsType<CustomLauncherPage>(shell.CurrentPage);
            Assert.Equal(page.Title, Find<TextBlock>(window, "CustomTitle").Text);
            page.WritingFiles = true;
            shell.OpenGameLauncher(NextGameModule.Id);
            Assert.Same(page, shell.CurrentPage);
            shell.NavigateToKey(NavigationKeys.Settings);
            var option = shell.SettingsPage.GameOptions.Single(g => g.Game == CustomLauncherModule.Id);
            option.Enabled = false;
            Assert.True(option.Enabled);
            Assert.Equal((int)CustomLauncherModule.Id, shell.SelectedGameIndex);
            Assert.Equal(shell.SelectedGameIndex, AppServices.Settings.Current.SelectedGame);
            Assert.Equal(LanguageService.Get("Launcher.GameSwitch.Busy"), shell.SettingsPage.StatusText);
            page.WritingFiles = false;
            option.Enabled = false;
            Assert.False(option.Enabled);
            Assert.True(shell.IsWavesGameSelected);
        }
        finally
        {
            shell.CurrentPage?.SetPageActive(false);
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
        return Task.CompletedTask;
    }, new CustomLauncherModule());

    private sealed class CardModule(int id) : IGameModule
    {
        public string Key => $"Card{id}";
        public GameProfile Profile { get; } = new NextGameModule().Profile with
        {
            Game = (KuroGame)id, DisplayName = $"卡片{id}", GameIdentity = $"Card{id}", ExeName = $"Card{id}.exe",
        };
        public int ImageReads { get; private set; }
        public string? Artwork { get { ImageReads++; return null; } }
        public string? Wordmark { get { ImageReads++; return null; } }
    }

    [AvaloniaFact]
    public Task ManyCards_SkipDisabledAssetsAndKeepSelectedRowVisible()
    {
        var extra = Enumerable.Range(80, 5).Select(id => new CardModule(id)).ToArray();
        return WithModuleAsync(_ =>
        {
            var last = extra[^1];
            AppServices.Settings.Current.SetGameEnabled(last.Profile.Game, false);
            var shell = new MainWindowViewModel(new WeakReferenceMessenger());
            var window = Show(shell);
            try
            {
                Assert.Equal(0, last.ImageReads);
                var scroll = Find<ScrollViewer>(window, "GameCardsScroll");
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                shell.SettingsPage.GameOptions.Single(o => o.Game == last.Profile.Game).Enabled = true;
                var card = Find<Button>(window, "GameSwitchCard84Button");
                Assert.True(last.ImageReads > 0);
                Assert.Equal(2, Grid.GetRow(card));
                shell.SwitchGameCommand.Execute(last.Key);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Contains("active", card.Classes);
                Assert.True(scroll.Offset.Y > 0);
                var top = card.TranslatePoint(default, scroll)!.Value.Y;
                Assert.InRange(top, 0, scroll.Viewport.Height - card.Bounds.Height + 1);
                shell.SwitchGameToggleCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(shell.IsWavesGameSelected);
                Assert.Equal(0, scroll.Offset.Y);
            }
            finally
            {
                shell.CurrentPage?.SetPageActive(false);
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            return Task.CompletedTask;
        }, extra);
    }

    private sealed class LibraryOnlyModule : IGameModule
    {
        public const KuroGame Id = (KuroGame)73;
        public string Key => "LibraryOnly";
        public string Artwork => "avares://McKuro/Assets/tacet-light.png";
        public GameProfile Profile { get; } = new NextGameModule().Profile with
        {
            Game = Id, DisplayName = "资源示例", GameIdentity = "LibraryOnly", ExeName = "LibraryOnly.exe",
        };
    }

    [AvaloniaFact]
    public Task FourthModule_UsesItsOwnCoverAndNeverBorrowsAnotherLauncher() => WithModuleAsync(async _ =>
    {
        var shell = new MainWindowViewModel(new WeakReferenceMessenger());
        var window = Show(shell);
        try
        {
            window.Width = 900;
            window.Height = 509;
            var last = Find<Button>(window, "GameSwitchLibraryOnlyButton");
            Assert.Equal(1, Grid.GetRow(last));
            Assert.True(last.Bounds.Height >= 44);
            Click(window, last);
            Assert.Equal((int)LibraryOnlyModule.Id, shell.SelectedGameIndex);
            Assert.Equal(new[] { "Home", "Settings" }, shell.NavigationItems.Select(n => n.Key));
            Assert.False(Find<Button>(window, "ModuleOpenLauncher").IsEffectivelyVisible);
            var home = Assert.IsType<HomeViewModel>(shell.CurrentPage);
            Assert.False(home.HasModuleLauncher);
            var original = AppServices.Wallpaper.Image;
            Assert.NotNull(original);
            var frame = Find<Border>(window, "SelectionFrame");
            for (var tick = 0; tick < 40 && frame.TranslatePoint(default, window) != last.TranslatePoint(default, window); tick++)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                await Task.Delay(16);
            }
            var cardPosition = last.TranslatePoint(default, window)!.Value;
            var framePosition = frame.TranslatePoint(default, window)!.Value;
            Assert.Equal(cardPosition.X, framePosition.X, 1);
            Assert.Equal(cardPosition.Y, framePosition.Y, 1);
            using var wallpaper = Avalonia.Platform.AssetLoader.Open(new Uri("avares://McKuro/Assets/tacet-dark.png"));
            await AppServices.Wallpaper.LoadAsync(wallpaper, save: true);
            Assert.True(AppServices.Wallpaper.HasCustomImage);
            Assert.NotSame(original, AppServices.Wallpaper.Image);
            shell.SwitchGlobalGame(NextGameModule.Id);
            Assert.False(AppServices.Wallpaper.HasCustomImage);
            Assert.Null(AppServices.Wallpaper.Image);
            shell.SwitchGlobalGame(LibraryOnlyModule.Id);
            Assert.True(AppServices.Wallpaper.HasCustomImage);
            await AppServices.Wallpaper.ResetCommand.ExecuteAsync(null);
            Assert.Same(original, AppServices.Wallpaper.Image);
            shell.SwitchGameToggleCommand.Execute(null);
            Assert.True(shell.IsWavesGameSelected);
            shell.NavigateToKey(NavigationKeys.Gacha);
            shell.SwitchGlobalGame(LibraryOnlyModule.Id);
            Assert.Same(home, shell.CurrentPage);
        }
        finally
        {
            shell.CurrentPage?.SetPageActive(false);
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }, new LibraryOnlyModule());
}
