using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Settings;
using McKuro.Examples;
using McKuro.Services;
using McKuro.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.UiTests;

[Collection(typeof(IsolatedModuleContainer))]
public sealed class GameIsolationTests
{
    private static MainWindowViewModel CreateShell()
    {
        AppServices.Initialize(Directory.CreateTempSubdirectory("mckuro-isolation-").FullName,
            NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        return new MainWindowViewModel(new WeakReferenceMessenger());
    }

    [AvaloniaFact]
    public void UnknownSelection_CannotRedirectAnyPageOrPersistAnInvalidGame()
    {
        var shell = CreateShell();
        var settings = AppServices.Settings.Current;
        var original = settings.SelectedGame;
        try
        {
            shell.SwitchGlobalGame(KuroGame.Punish);
            shell.SwitchGameCommand.Execute("NotInstalled");
            Assert.True(shell.IsPunishGameSelected);
            shell.SelectedGameIndex = 97;
            Assert.Equal((int)KuroGame.Punish, shell.SelectedGameIndex);
            shell.SettingsPage.SelectSettingsGameCommand.Execute("NotInstalled");
            Assert.True(shell.SettingsPage.IsPunishSelected);
            Assert.Equal((int)KuroGame.Punish, settings.SelectedGame);
            Assert.DoesNotContain(shell.NavigationItems, item => item.Key == NavigationKeys.Gacha);
        }
        finally
        {
            shell.SwitchGlobalGame((KuroGame)original);
            shell.CurrentPage?.SetPageActive(false);
        }
    }

    [AvaloniaFact]
    public void SwitchingGames_DropsPreviousAvatarEvenWithoutANewProfile()
    {
        var shell = CreateShell();
        var original = AppServices.Settings.Current.SelectedGame;
        try
        {
            shell.SwitchGlobalGame(KuroGame.Waves);
            shell.NavAvatarPath = "waves-avatar.png";
            shell.SwitchGlobalGame(KuroGame.Punish);
            Assert.Empty(shell.NavAvatarPath);
            WeakReferenceMessenger.Default.Send(new AvatarResolvedMessage(KuroGame.Waves, "late-waves.png"));
            Assert.Empty(shell.NavAvatarPath);
            WeakReferenceMessenger.Default.Send(new AvatarResolvedMessage(KuroGame.Punish, "punish-avatar.png"));
            Assert.Equal("punish-avatar.png", shell.NavAvatarPath);
            shell.SwitchGlobalGame(KuroGame.Waves);
            WeakReferenceMessenger.Default.Send(new AvatarResolvedMessage(KuroGame.Punish, "late-punish.png"));
            Assert.Empty(shell.NavAvatarPath);
        }
        finally
        {
            shell.SwitchGlobalGame((KuroGame)original);
            shell.CurrentPage?.SetPageActive(false);
        }
    }

    [AvaloniaFact]
    public async Task DirectoryPicker_RejectsOtherGamesWithoutSavingOrNotifying()
    {
        var dir = Directory.CreateTempSubdirectory("mckuro-directory-");
        var services = new ServiceCollection();
        AppServices.RegisterCore(services, dir.FullName, NullLoggerFactory.Instance, dir.FullName);
        services.AddSingleton<IGameModule>(new NextGameModule());
        var messages = new List<GameDirectoryLinkedMessage>();
        WeakReferenceMessenger.Default.Register<GameDirectoryLinkedMessage>(messages, (_, message) => messages.Add(message));
        try
        {
            using var provider = services.BuildServiceProvider();
            LanguageService.Load("zh-Hans");
            await AppServices.RunHeadlessAsync(dir.FullName, provider, async () =>
            {
                var editor = new SettingsViewModel();
                var waves = dir.CreateSubdirectory("waves").FullName;
                File.WriteAllText(Path.Combine(waves, GamePathResolver.ExeRootName), "fixture");
                foreach (var game in new[] { KuroGame.Punish, NextGameModule.Id })
                {
                    var runtime = AppServices.Games.Get(game);
                    var original = dir.CreateSubdirectory(runtime.Module.Key);
                    if (game == KuroGame.Punish) original.CreateSubdirectory(".McKuro-PGR");
                    else File.WriteAllText(Path.Combine(original.FullName, runtime.Paths.GameExeName), "fixture");
                    editor.ApplyGlobalGame(game);
                    await editor.SelectGameDirectoryAsync(() => Task.FromResult<string?>(original.FullName));
                    Assert.Equal(game, Assert.Single(messages).Game);
                    messages.Clear();

                    await editor.SelectGameDirectoryAsync(() => Task.FromResult<string?>(waves));
                    Assert.Equal(original.FullName, editor.GameRootDir);
                    Assert.Equal(original.FullName, runtime.ProfileSettings.GameRootDir);
                    Assert.Equal(LanguageService.Format("Status.DirNotEmptyNotGame", runtime.Paths.GameExeName), editor.StatusText);
                    Assert.Empty(messages);
                }
            });
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(messages);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PendingFolderPicker_AndQueuedDirectoryNotification_CannotOverwriteANewerChoice()
    {
        var shell = CreateShell();
        var editor = shell.SettingsPage;
        var settings = AppServices.Settings.Current;
        var waves = settings.ForGame(KuroGame.Waves);
        var punish = settings.ForGame(KuroGame.Punish);
        var original = (waves.GameRootDir, punish.ServerType, punish.GameRootDir);
        try
        {
            editor.SelectSettingsGameCommand.Execute("Waves");
            var pick = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = editor.SelectGameDirectoryAsync(() => pick.Task);
            editor.SelectSettingsGameCommand.Execute("Punish");
            pick.SetResult("old-waves-selection");
            await pending;
            Assert.Equal(original.Item1, waves.GameRootDir);
            Assert.Equal(original.Item3, punish.GameRootDir);

            var delayed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = editor.SelectGameDirectoryAsync(() => delayed.Task);
            var channelIndex = editor.SelectedServerIndex;
            editor.SelectedServerIndex = (channelIndex + 1) % editor.ServerTypes.Count;
            var newer = new GameDirectoryLinkedMessage(KuroGame.Punish, punish.ServerType, punish.GameRootDir);
            editor.SelectedServerIndex = channelIndex;
            delayed.SetResult("late-channel-selection");
            await pending;
            WeakReferenceMessenger.Default.Send(newer);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original.ServerType, punish.ServerType);
            Assert.Equal(original.Item3, punish.GameRootDir);
            Assert.Equal(original.Item1, waves.GameRootDir);
        }
        finally
        {
            (waves.GameRootDir, punish.ServerType, punish.GameRootDir) = original;
            AppServices.Settings.Save();
            shell.CurrentPage?.SetPageActive(false);
        }
    }

    [AvaloniaFact]
    public void RapidSwitching_NeverLeavesOldBindingsOrHiddenNavigationTargets()
    {
        var shell = CreateShell();
        var settings = AppServices.Settings.Current;
        var original = (settings.HomeBoundAccountId, settings.PunishHomeBoundCommanderId, settings.SelectedGame);
        try
        {
            settings.HomeBoundAccountId = "100|321";
            settings.PunishHomeBoundCommanderId = "cmd:200|1000|321";
            shell.SwitchGlobalGame(KuroGame.Waves);
            var pages = shell.NavigationItems.ToArray();
            var home = Assert.IsType<HomeViewModel>(pages.Single(n => n.Key == NavigationKeys.Home).ViewModel);
            var launcher = Assert.IsType<LauncherViewModel>(pages.Single(n => n.Key == NavigationKeys.Launcher).ViewModel);
            for (var i = 0; i < 24; ++i)
            {
                shell.SwitchGlobalGame(KuroGame.Punish);
                home.ApplyAccountSelection("100|321");
                Assert.Equal("cmd:200|1000|321", home.HomeBoundAccountId);
                Assert.True(launcher.IsPunishSelected);
                Assert.DoesNotContain(shell.NavigationItems, nav => nav.Key is NavigationKeys.Gacha or NavigationKeys.RedeemCodes);
                shell.SwitchGlobalGame(KuroGame.Waves);
                home.ApplyAccountSelection("cmd:200|1000|321");
                Assert.Equal("100|321", home.HomeBoundAccountId);
                Assert.False(launcher.IsPunishSelected);
                Assert.Equal(pages, shell.NavigationItems);
            }
        }
        finally
        {
            settings.HomeBoundAccountId = original.HomeBoundAccountId;
            settings.PunishHomeBoundCommanderId = original.PunishHomeBoundCommanderId;
            shell.SwitchGlobalGame((KuroGame)original.SelectedGame);
            AppServices.Settings.Save();
            shell.CurrentPage?.SetPageActive(false);
        }
    }

    [AvaloniaFact]
    public void ForegroundGame_OwnsWindowExitAndAccountRefresh()
    {
        var shell = CreateShell();
        var settings = AppServices.Settings.Current;
        var original = settings.SelectedGame;
        var launcher = Assert.IsType<LauncherViewModel>(shell.NavigationItems.Single(item => item.Key == NavigationKeys.Launcher).ViewModel);
        var sign = Assert.IsType<SignViewModel>(shell.NavigationItems.Single(item => item.Key == NavigationKeys.Sign).ViewModel);
        try
        {
            shell.SwitchGlobalGame(KuroGame.Waves);
            Assert.True(launcher.CanApplyWavesExitAction);
            launcher.Punish.IsPunishLaunching = true;
            Assert.False(launcher.CanApplyWavesExitAction);
            launcher.Punish.IsPunishLaunching = false;
            launcher.IsPredownloading = launcher.IsDownloading = true;
            shell.SwitchGameCommand.Execute("Punish");
            Assert.True(shell.IsPunishGameSelected);
            Assert.True(launcher.IsDownloading);
            Assert.False(launcher.CanApplyWavesExitAction);
            Assert.False(launcher.IsOperationRunning);

            sign.StatusText = "PGR";
            WeakReferenceMessenger.Default.Send(new RolesRefreshRequestedMessage(KuroGame.Waves, "123"));
            Assert.Equal("PGR", sign.StatusText);
            WeakReferenceMessenger.Default.Send(new RolesRefreshRequestedMessage(KuroGame.Punish, "123"));
            Assert.Empty(sign.StatusText);
            shell.SwitchGameToggleCommand.Execute(null);
            Assert.True(launcher.IsOperationRunning);
            Assert.False(launcher.CanStartOperation);
        }
        finally
        {
            launcher.IsPredownloading = launcher.IsDownloading = launcher.Punish.IsPunishLaunching = false;
            shell.SwitchGlobalGame((KuroGame)original);
            shell.CurrentPage?.SetPageActive(false);
        }
    }

    [AvaloniaFact]
    public async Task PlayTime_LateFailureCannotClearAnotherGamesBusyFlagOrStatus()
    {
        var waves = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var punish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var page = new PlayTimeViewModel(game => game == KuroGame.Waves ? waves.Task : punish.Task);
        var first = page.AnalyzeCommand.ExecuteAsync(null);
        page.ApplyGlobalGame(true);
        Assert.False(page.IsBusy);
        var second = page.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(page.IsBusy);
        page.StatusText = "PGR";
        waves.SetException(new IOException("late Waves"));
        await first;
        Assert.True(page.IsBusy);
        Assert.Equal("PGR", page.StatusText);
        page.ApplyGlobalGame(false);
        page.StatusText = "Waves";
        punish.SetException(new IOException("late PGR"));
        await second;
        Assert.False(page.IsBusy);
        Assert.Equal("Waves", page.StatusText);
    }

    [AvaloniaFact]
    public async Task PlayTime_ReturningBeforeImportCompletes_ReusesOnlyTheOriginalGamesWork()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var page = new PlayTimeViewModel(_ =>
        {
            ++calls;
            return pending.Task;
        });
        var first = page.AnalyzeCommand.ExecuteAsync(null);
        page.ApplyGlobalGame(true);
        page.ApplyGlobalGame(false);
        var second = page.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(page.IsBusy);
        Assert.Equal(1, calls);
        page.ApplyGlobalGame(true);
        pending.SetResult();
        await Task.WhenAll(first, second);
        Assert.False(page.IsBusy);
        Assert.Empty(page.StatusText);
    }

    [AvaloniaFact]
    public async Task Sign_SwitchAwayAndBack_DiscardsLateErrorAndKeepsNewRequestBusy()
    {
        var shell = CreateShell();
        var root = Directory.CreateTempSubdirectory("mckuro-sign-isolation-");
        try
        {
            var settings = new SettingsService(root.FullName, NullLogger<SettingsService>.Instance);
            var accounts = new KuroAccountService(settings).ForManagement(KuroGame.Punish);
            accounts.AddOrUpdate(new KuroAccount { UserId = "321", Token = "fixture", Nickname = "PGR" });
            using var handler = new DeferredRoles();
            using var http = new HttpClient(handler);
            var sign = new SignViewModel(accounts, new KuroClient(http));
            var first = sign.RefreshRolesCommand.ExecuteAsync(null);
            sign.ApplyGlobalGame(false);
            Assert.False(sign.IsBusy);
            Assert.False(sign.IsLoggedIn);
            sign.ApplyGlobalGame(true);
            Assert.True(sign.IsLoggedIn);
            var second = sign.RefreshRolesCommand.ExecuteAsync(null);
            Assert.Equal(2, handler.Requests.Count);
            handler.Requests[0].SetException(new HttpRequestException("late"));
            await first;
            Assert.True(sign.IsBusy);
            Assert.Empty(sign.StatusText);
            handler.Requests[1].SetResult(new HttpResponseMessage
            {
                Content = new StringContent("""{"code":200,"data":[]}"""),
            });
            await second;
            Assert.False(sign.IsBusy);
            Assert.Empty(sign.Roles);
            Assert.All(handler.Bodies, body => Assert.Equal("gameId=2", body));
        }
        finally
        {
            shell.CurrentPage?.SetPageActive(false);
            root.Delete(recursive: true);
        }
    }

    private sealed class DeferredRoles : HttpMessageHandler
    {
        public List<TaskCompletionSource<HttpResponseMessage>> Requests { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add(response);
            return await response.Task;
        }
    }
}
