using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Game;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Wiki;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

/// <summary>
/// 统一游戏切换入口回归：首页双卡片切换全局游戏，单游戏隐藏整组卡片，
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
    public async Task Wiki_SwitchWhileLoading_DiscardsLateSlidesAndUsesPunishPostsAndFallback()
    {
        EnsureInit();
        var delayed = new TaskCompletionSource<LauncherInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new NewsHandler();
        using var http = new HttpClient(requests);
        var vm = new WikiViewModel(new WikiClient(http), (game, _) =>
            game == KuroGame.Waves ? delayed.Task : Task.FromResult<LauncherInfo?>(null));
        vm.ApplyGlobalGame(KuroGame.Waves);
        var first = vm.LoadCommand.ExecuteAsync(null);
        vm.ApplyGlobalGame(KuroGame.Punish);
        await vm.LoadCommand.ExecuteAsync(null);
        delayed.SetResult(new LauncherInfo { Slideshow = [new() { Url = "waves.jpg" }] });
        await first;

        Assert.False(vm.IsBusy);
        Assert.Equal("2", requests.WikiType);
        Assert.Equal("pgr.jpg", Assert.Single(vm.Banners).Url);
        Assert.Equal("https://www.kurobbs.com/pns/post/123", Assert.Single(vm.KurobbsNews).Url);
        Assert.Single(vm.KurobbsAnnouncements);
        Assert.Single(vm.KurobbsActivities);
        Assert.Equal(3, requests.Forms.Count);
        Assert.All(requests.Forms, body => Assert.Contains("gameId=2", body));
        vm.ApplyGlobalGame(KuroGame.Waves);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal("waves.jpg", Assert.Single(vm.Banners).Url);
        Assert.Equal("https://www.kurobbs.com/mc/post/123", Assert.Single(vm.KurobbsNews).Url);
        Assert.All(requests.Forms.Skip(3), body => Assert.Contains("gameId=3", body));
    }

    [AvaloniaFact]
    public async Task Wiki_PunishUsesOfficialPinnedVideoOnlyWhenSlidesHaveNoVideo()
    {
        EnsureInit();
        var profile = AppServices.Settings.Current.ForGame(KuroGame.Punish);
        var original = profile.ServerType;
        var requests = new NewsHandler
        {
            PinnedVideo = """{"code":0,"data":{"owner":{"mid":382651856},"bvid":"BV1wg1CzsEAV","title":"版本PV","pic":"http://i1.hdslb.com/bfs/archive/test.jpg"}}""",
        };
        using var http = new HttpClient(requests);
        try
        {
            profile.ServerType = GameServerType.Official;
            var info = new LauncherInfo { Slideshow = [new() { Url = "pgr.jpg", JumpUrl = "https://www.kurobbs.com/pns/post/123" }] };
            var vm = new WikiViewModel(new WikiClient(http), (_, _) => Task.FromResult<LauncherInfo?>(info)) { BannerVideoEnabled = true };
            vm.ApplyGlobalGame(KuroGame.Punish);
            await vm.LoadCommand.ExecuteAsync(null);
            Assert.True(vm.CurrentBannerIsBili);
            Assert.Equal("BV1wg1CzsEAV", vm.CurrentBanner!.Bvid);
            Assert.Equal("https://i1.hdslb.com/bfs/archive/test.jpg", vm.CurrentBanner.Url);
            Assert.Equal("pgr.jpg", vm.Banners[1].Url);
            vm.BannerVideoEnabled = false;
            Assert.False(vm.CurrentBannerIsWebVideo);

            vm.BannerVideoEnabled = true;
            info.Slideshow = [new() { Url = "still.jpg" }, new() { Url = "video.mp4" }];
            await vm.LoadCommand.ExecuteAsync(null);
            Assert.True(vm.CurrentBannerIsDirectVideo);
            Assert.Equal(1, requests.VideoCalls);

            requests.PinnedVideo = requests.PinnedVideo.Replace("382651856", "123");
            info.Slideshow = [new() { Url = "still.jpg" }];
            await vm.LoadCommand.ExecuteAsync(null);
            Assert.Equal("still.jpg", Assert.Single(vm.Banners).Url);
            Assert.False(vm.CurrentBannerIsWebVideo);
            Assert.Equal(2, requests.VideoCalls);
        }
        finally { profile.ServerType = original; }
    }

    private sealed class NewsHandler : HttpMessageHandler
    {
        public string PinnedVideo { get; set; } = """{"code":0,"data":null}""";
        public int VideoCalls { get; private set; }
        public string? WikiType { get; private set; }
        public List<string> Forms { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "api.bilibili.com")
            {
                Assert.Equal("/x/space/top/arc?vmid=382651856", request.RequestUri.PathAndQuery);
                VideoCalls++;
                return new HttpResponseMessage { Content = new StringContent(PinnedVideo) };
            }
            if (request.Headers.TryGetValues("wiki_type", out var values))
            {
                WikiType = values.Single();
                return new HttpResponseMessage
                {
                    Content = new StringContent("""{"code":200,"data":{"contentJson":{"banner":[{"url":"pgr.jpg"}]}}}"""),
                };
            }
            Forms.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage
            {
                Content = new StringContent("""{"code":200,"data":{"list":[{"postId":"123","postTitle":"news"}]}}"""),
            };
        }
    }

    [AvaloniaFact]
    public async Task HomeScene_AnimatesInBothDirections_AndRespectsReducedMotion()
    {
        EnsureInit();
        var vm = new HomeViewModel();
        vm.ApplyGlobalGame(0);
        var view = new HomeView { DataContext = vm };
        var window = new Window { Width = 900, Height = 509, Content = view };
        try
        {
            window.Classes.Add("motion");
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var waves = view.FindControl<Border>("WavesBackdrop")!;
            var punish = view.FindControl<Border>("PunishBackdrop")!;
            var title = view.FindControl<Border>("PunishTitle")!;
            var status = view.FindControl<StackPanel>("GameStatus")!;
            var server = view.FindControl<TextBlock>("ServerStatus")!;
            var previous = view.FindControl<Image>("PreviousToday")!;
            var badge = view.FindControl<Border>("IdentityCard")!;
            var cards = view.FindControl<ItemsControl>("DailyCards")!;
            var originalServer = vm.ServerTypeText;
            Assert.Equal(1, waves.Opacity);
            Assert.Equal(0, punish.Opacity);

            async Task AdvanceUntil(Func<bool> condition)
            {
                for (var i = 0; i < 60 && !condition(); i++)
                {
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                    await Task.Delay(16);
                }
                Assert.True(condition());
            }
            void CheckIncoming(Border image)
            {
                var matrix = image.RenderTransform!.Value;
                Assert.True(matrix.M11 > 1);
                Assert.Equal(matrix.M11, matrix.M22, 4);
                Assert.NotEqual(0, matrix.M31);
            }

            vm.ApplyGlobalGame(1);
            Assert.NotNull(previous.Source);
            Assert.Equal(0, badge.Opacity);
            Assert.Equal(0, cards.Opacity);
            vm.ServerTypeText = "PGR";
            Assert.Equal(originalServer, server.Text);
            await AdvanceUntil(() => punish.Opacity > 0.08);
            CheckIncoming(punish);
            var titleOpacity = title.Opacity;
            vm.ApplyGlobalGame(0);
            Assert.Equal(titleOpacity, title.Opacity, 3);
            vm.ApplyGlobalGame(1);
            await AdvanceUntil(() => waves.Opacity == 0);
            Assert.Null(previous.Source);
            Assert.Equal(1, badge.Opacity);
            Assert.Equal(1, cards.Opacity);
            Assert.Equal(0, cards.RenderTransform!.Value.M32);
            Assert.Equal(Avalonia.Matrix.Identity, punish.RenderTransform!.Value);
            Assert.Equal(1, title.Opacity);
            Assert.Equal(1, status.Opacity);
            Assert.Equal(vm.ServerTypeText, server.Text);
            vm.InstallStateText = "Ready";
            Assert.Equal(vm.InstallStateText, view.FindControl<TextBlock>("InstallStatus")!.Text);

            vm.HasProfile = true;
            vm.DailyItems.Add(new DailyItem { Name = "血清", Icon = default, Cur = 1, Total = 2, ValueText = "1/2" });
            Assert.True(cards.Opacity < 1);
            Assert.True(badge.Opacity < 1);
            await AdvanceUntil(() => cards.Opacity == 1 && badge.Opacity == 1);
            Assert.Equal(Avalonia.Matrix.Identity, punish.RenderTransform.Value);
            vm.ApplyGlobalGame(0);
            await AdvanceUntil(() => waves.Opacity > 0.08);
            CheckIncoming(waves);
            window.Classes.Remove("motion");
            vm.ApplyGlobalGame(1);
            Assert.Equal(1, punish.Opacity);
            Assert.Equal(0, waves.Opacity);
            vm.ApplyGlobalGame(0);
            Assert.Null(view.Transitions);
            Assert.Null(previous.Source);
            Assert.False(title.IsVisible);
            Assert.Equal(1, waves.Opacity);
            window.Width = 1180;
            window.UpdateLayout();
            Assert.Equal(Avalonia.Matrix.Identity, waves.RenderTransform!.Value);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void HomeCards_AreTheOnlyGameSwitchers_AndSwitchAllAdaptedPagesTogether()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var wavesProfile = settings.ForGame(KuroGame.Waves);
        var punishProfile = settings.ForGame(KuroGame.Punish);
        var originalWavesDirectory = wavesProfile.GameRootDir;
        var originalWavesArguments = wavesProfile.StartGameArguments;
        var originalWavesExe = wavesProfile.StartGameExeName;
        var originalWavesServer = wavesProfile.ServerType;
        var originalPunishDirectory = punishProfile.GameRootDir;
        var originalPunishArguments = punishProfile.StartGameArguments;
        var originalPunishExe = punishProfile.StartGameExeName;
        var originalPunishServer = punishProfile.ServerType;

        wavesProfile.GameRootDir = @"C:\test-waves-root";
        wavesProfile.StartGameArguments = "--waves-test-args";
        wavesProfile.StartGameExeName = "WavesTest.exe";
        wavesProfile.ServerType = GameServerType.Official;
        punishProfile.StartGameArguments = "--punish-test-args";
        punishProfile.StartGameExeName = "PunishTest.exe";
        punishProfile.ServerType = GameServerType.Tw;
        punishProfile.GameRootDir = @"C:\test-punish-root";
        settings.SelectedGame = 0;
        AppServices.Settings.Save();

        var vm = new MainWindowViewModel(new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger());
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Null(window.FindControl<Button>("GameSwitchWavesButton"));
            Assert.Null(window.FindControl<Button>("GameSwitchPunishButton"));
            var view = Assert.Single(window.GetVisualDescendants().OfType<HomeView>());
            var homePage = Assert.IsType<HomeViewModel>(view.DataContext);
            var wavesBtn = Assert.IsType<Button>(FindInCurrentVisualTree(view, "GameSwitchWavesButton"));
            var punishBtn = Assert.IsType<Button>(FindInCurrentVisualTree(view, "GameSwitchPunishButton"));
            Assert.NotNull(wavesBtn);
            Assert.NotNull(punishBtn);
            Assert.True(wavesBtn.IsEffectivelyVisible);
            Assert.True(punishBtn.IsEffectivelyVisible);
            Assert.True(vm.IsWavesGameSelected);

            // 其余页面不得再出现页内游戏切换下拉框。
            foreach (var name in new[] { "LauncherGamePicker", "HomeGamePicker", "ActivityGamePicker", "RolesGamePicker", "PlayTimeGamePicker", "AccountGamePicker" })
                Assert.Null(FindInCurrentVisualTree(window, name));
            Assert.Null(window.FindControl<ComboBox>("LauncherGamePicker"));

            homePage.DailyItems.Add(new DailyItem { Name = "鸣潮体力", Icon = default, Cur = 1, Total = 2, ValueText = "1/2" });
            window.UpdateLayout();
            Assert.Equal(wavesBtn.Bounds.Width, punishBtn.Bounds.Width, 1);
            Assert.True(wavesBtn.Bounds.Width > wavesBtn.Bounds.Height);
            Assert.True(view.FindControl<Border>("WavesTitle")!.IsEffectivelyVisible);
            Assert.False(view.FindControl<Border>("PunishTitle")!.IsEffectivelyVisible);
            var point = punishBtn.TranslatePoint(new Point(punishBtn.Bounds.Width / 2, punishBtn.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1, settings.SelectedGame);
            Assert.Contains("active", view.FindControl<Border>("PunishBackdrop")!.Classes);
            Assert.DoesNotContain(homePage.DailyItems, item => item.Name == "鸣潮体力");
            Assert.True(vm.IsPunishGameSelected);
            Assert.Contains("active", punishBtn.Classes);
            Assert.DoesNotContain("active", wavesBtn.Classes);
            var rolesNav = vm.NavigationItems.First(n => n.Key == NavigationKeys.Roles);
            vm.NavigateTo(rolesNav);
            Dispatcher.UIThread.RunJobs();

            var towerNav = vm.NavigationItems.Single(n => n.Key == NavigationKeys.Tower);
            var tower = Assert.IsType<TowerViewModel>(towerNav.ViewModel);
            Assert.True(tower.IsPunishSelected);
            Assert.Equal(LanguageService.Get("Tower.Punish.Title"), tower.PageTitle);
            Assert.Equal(LanguageService.Get("Tower.Punish.ExploreUnavailable"), tower.PunishExploreStatus);
            Assert.Empty(tower.RecordRows);
            Assert.Equal(LanguageService.Format("Nav.ChallengeExplore"), towerNav.Title);

            var roles = Assert.IsType<RolesViewModel>(rolesNav.ViewModel);
            Assert.True(roles.IsPunishSelected);
            var rolesTexts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
            Assert.Contains("我的指挥官", rolesTexts);
            Assert.DoesNotContain("公开角色图鉴", rolesTexts);

            vm.NavigateToKey(NavigationKeys.Tower);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, settings.SelectedGame);
            Assert.Same(tower, vm.CurrentPage);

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
                    case SettingsViewModel settingsItem:
                        Assert.True(settingsItem.IsPunishSelected);
                        Assert.Equal(LanguageService.Get("Settings.PunishGameDir"), settingsItem.GameContextTitle);
                        Assert.Equal(@"C:\test-punish-root", settingsItem.GameRootDir);
                        Assert.Equal("--punish-test-args", settingsItem.StartGameArguments);
                        Assert.Equal("PunishTest.exe", settingsItem.StartGameExeName);
                        Assert.Equal(LanguageService.Format("Server.Tw"), settingsItem.ServerTypeText);
                        Assert.Equal(4, settingsItem.ServerTypes.Count);
                        Assert.DoesNotContain("WeGame", settingsItem.ServerTypes);
                        Assert.False(settingsItem.IsWavesSelected);
                        var expectedPunishChannels = new[]
                        {
                            GameServerType.Official,
                            GameServerType.Bilibili,
                            GameServerType.Global,
                            GameServerType.Tw,
                        };
                        for (var channelIndex = 0; channelIndex < expectedPunishChannels.Length; channelIndex++)
                        {
                            settingsItem.SelectedServerIndex = channelIndex;
                            Assert.Equal(expectedPunishChannels[channelIndex], punishProfile.ServerType);
                            Assert.Equal(
                                expectedPunishChannels[channelIndex] == GameServerType.Tw ? @"C:\test-punish-root" : "",
                                settingsItem.GameRootDir);
                        }
                        break;
                    case TowerViewModel towerItem:
                        Assert.True(towerItem.IsPunishSelected);
                        Assert.Equal(LanguageService.Get("Tower.Punish.Title"), towerItem.PageTitle);
                        break;
                }
            }

            // 切回鸣潮：同样所有已适配页同步恢复。
            vm.SwitchGameCommand.Execute("Waves");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameSelected);
            Assert.False(roles.IsPunishSelected);
            Assert.False(tower.IsPunishSelected);
            Assert.Equal(LanguageService.Get("Tower.Title"), tower.PageTitle);
            Assert.Empty(tower.PunishExploreStatus);
            Assert.Equal(LanguageService.Format("Nav.Tower"), towerNav.Title);
            var settingsVm = Assert.IsType<SettingsViewModel>(vm.NavigationItems.Single(n => n.Key == NavigationKeys.Settings).ViewModel);
            Assert.False(settingsVm.IsPunishSelected);
            Assert.True(settingsVm.IsWavesSelected);
            Assert.Equal(LanguageService.Get("Settings.GameDir"), settingsVm.GameContextTitle);
            Assert.Equal(@"C:\test-waves-root", settingsVm.GameRootDir);
            Assert.Equal("--waves-test-args", settingsVm.StartGameArguments);
            Assert.Equal("WavesTest.exe", settingsVm.StartGameExeName);
            Assert.Equal(LanguageService.Format("Server.Official"), settingsVm.ServerTypeText);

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
            wavesProfile.GameRootDir = originalWavesDirectory;
            wavesProfile.StartGameArguments = originalWavesArguments;
            wavesProfile.StartGameExeName = originalWavesExe;
            wavesProfile.ServerType = originalWavesServer;
            punishProfile.GameRootDir = originalPunishDirectory;
            punishProfile.StartGameArguments = originalPunishArguments;
            punishProfile.StartGameExeName = originalPunishExe;
            punishProfile.ServerType = originalPunishServer;
            AppServices.Settings.Save();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void NavigationGlass_BendsOnlyTheEdgeOfTheBackdrop()
    {
        // x=13 本来是黑色，只有左缘折射到 x>=16 的白色区域时才会变亮。
        var panel = new Panel { Background = Avalonia.Media.Brushes.Black };
        panel.Children.Add(new Border { Margin = new Thickness(16, 0, 0, 0), Background = Avalonia.Media.Brushes.White });
        panel.Children.Add(new McKuro.Controls.NavGlassLens { Margin = new Thickness(12), CornerRadius = new CornerRadius(8) });
        var window = new Window { Width = 88, Height = 72, Content = panel };
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            using var pixels = frame.Lock();
            int Sample(int x) => System.Runtime.InteropServices.Marshal.ReadByte(pixels.Address, 36 * pixels.RowBytes + x * 4);
            Assert.Equal(0, Sample(10));
            Assert.True(Sample(13) > 200, $"Edge: {Sample(13)}");
            Assert.Equal(255, Sample(44));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task NavigationGlass_EnclosesIconAndLabelAcrossWindowSizes()
    {
        EnsureInit();
        var vm = new MainWindowViewModel(new WeakReferenceMessenger());
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            var list = window.FindControl<ListBox>("NavList")!;
            var glass = window.FindControl<Border>("NavPill")!;
            foreach (var (width, height, key) in new[]
            {
                (1180, 656, NavigationKeys.Account),
                (1104, 618, NavigationKeys.PlayTime),
                (900, 509, NavigationKeys.Settings),
            })
            {
                window.Width = width;
                window.Height = height;
                window.RequestedThemeVariant = height == 618 ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
                vm.NavigateToKey(key);
                // 无头窗口异步应用尺寸，动画关闭时胶囊可能在旧布局里就已对齐。
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Background);
                for (var i = 0; i < 60 && Math.Abs(window.ClientSize.Height - height) > 10; i++)
                    await Task.Delay(16);
                window.UpdateLayout();
                Assert.InRange(Math.Abs(window.ClientSize.Height - height), 0, 10);
                var item = (ListBoxItem)list.ContainerFromIndex(list.SelectedIndex)!;
                for (var i = 0; i < 60 && item.TranslatePoint(default, glass) != default(Point); i++)
                    await Task.Delay(16);
                window.UpdateLayout();
                var content = item.GetVisualDescendants().OfType<StackPanel>().Single();
                var point = content.TranslatePoint(default, glass)!.Value;
                Assert.True(glass.IsEffectivelyVisible);
                Assert.Equal(item.Bounds.Size, glass.Bounds.Size);
                Assert.Equal(height != 509, content.Children.OfType<Viewbox>().Single().IsEffectivelyVisible);
                Assert.True(point.X >= 4 && point.Y >= 2);
                Assert.InRange(Math.Abs(glass.Bounds.Width - content.Bounds.Width - 2 * point.X), 0, 1);
                Assert.InRange(Math.Abs(glass.Bounds.Height - content.Bounds.Height - 2 * point.Y), 0, 1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void WavesOnlyPages_HideAndRestoreInOrder_AndRejectStaleNavigation()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var previous = (settings.SelectedGame, settings.WavesGameEnabled, settings.PunishGameEnabled);
        settings.SelectedGame = 0;
        settings.WavesGameEnabled = settings.PunishGameEnabled = true;
        var messenger = new WeakReferenceMessenger();
        var shell = new MainWindowViewModel(messenger);
        var window = new MainWindow { DataContext = shell, Width = 900, Height = 640 };
        try
        {
            window.Show();
            var original = shell.NavigationItems.ToArray();
            var codes = original.Single(n => n.Key == NavigationKeys.RedeemCodes);
            var gacha = original.Single(n => n.Key == NavigationKeys.Gacha);
            shell.NavigateTo(gacha);
            shell.SwitchGlobalGame(KuroGame.Punish);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(codes, shell.NavigationItems);
            Assert.DoesNotContain(gacha, shell.NavigationItems);
            Assert.IsType<HomeViewModel>(shell.CurrentPage);
            Assert.Equal(NavigationKeys.Home, shell.SelectedNavigationItem!.Key);
            shell.NavigateToKey(NavigationKeys.Settings);
            shell.NavigateToKey(NavigationKeys.RedeemCodes);
            messenger.Send(new NavigationRequestedMessage(NavigationKeys.RedeemCodes));
            shell.NavigateTo(gacha);
            messenger.Send(new NavigationRequestedMessage(NavigationKeys.Gacha));
            Assert.IsType<SettingsViewModel>(shell.CurrentPage);
            var startup = new MainWindowViewModel(new WeakReferenceMessenger());
            Assert.DoesNotContain(startup.NavigationItems, n => n.Key == NavigationKeys.RedeemCodes);
            Assert.DoesNotContain(startup.NavigationItems, n => n.Key == NavigationKeys.Gacha);
            shell.SwitchGlobalGame(KuroGame.Waves);
            Assert.Equal(original, shell.NavigationItems.ToArray());
            Assert.IsType<SettingsViewModel>(shell.CurrentPage);
            shell.NavigateToKey(NavigationKeys.RedeemCodes);
            Assert.IsType<RedemptionCodeViewModel>(shell.CurrentPage);
            shell.SwitchGlobalGame(KuroGame.Punish);
            Assert.IsType<HomeViewModel>(shell.CurrentPage);
        }
        finally
        {
            window.Close();
            (settings.SelectedGame, settings.WavesGameEnabled, settings.PunishGameEnabled) = previous;
            AppServices.Settings.Save();
        }
    }

    [AvaloniaFact]
    public void GameShortcut_OpensRequestedLauncher_WithoutBypassingBusyOrDisabledGames()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var original = (settings.SelectedGame, settings.WavesGameEnabled, settings.PunishGameEnabled);
        try
        {
            settings.SelectedGame = 0;
            settings.WavesGameEnabled = settings.PunishGameEnabled = true;
            Assert.Null(SingleInstanceGuard.ParseGame(["--game=unknown"]));
            Assert.Null(SingleInstanceGuard.ParseGame(["--game=waves", "--game=punish"]));
            var shell = new MainWindowViewModel(new WeakReferenceMessenger(),
                SingleInstanceGuard.ParseGame(["--game=punish"]));
            var launcher = Assert.IsType<LauncherViewModel>(shell.CurrentPage);
            Assert.True(launcher.IsPunishSelected);
            shell.NavigateToKey(NavigationKeys.Settings);
            settings.WavesGameEnabled = false;
            shell.OpenGameLauncher(KuroGame.Waves);
            Assert.IsType<SettingsViewModel>(shell.CurrentPage);
            settings.WavesGameEnabled = true;
            launcher.IsDownloading = true;
            shell.OpenGameLauncher(KuroGame.Waves);
            Assert.IsType<SettingsViewModel>(shell.CurrentPage);
            Assert.True(shell.IsPunishGameSelected);
            launcher.IsDownloading = false;
            shell.OpenGameLauncher(SingleInstanceGuard.ParseGame(["--game=waves"])!.Value);
            Assert.Same(launcher, shell.CurrentPage);
            Assert.False(launcher.IsPunishSelected);
            launcher.SetPageActive(false);
        }
        finally
        {
            (settings.SelectedGame, settings.WavesGameEnabled, settings.PunishGameEnabled) = original;
            AppServices.Settings.Save();
        }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public void TokenLogin_ExistingAccountCanOpenAddAndSelectToken(int game)
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var previous = settings.SelectedGame;
        settings.SelectedGame = game;
        var accounts = AppServices.KuroAccounts;
        var current = accounts.Current;
        var saved = new KuroAccount { UserId = "710", Token = "fixture", Nickname = "已有账号" };
        accounts.AddOrUpdate(saved);
        var page = new AccountViewModel();
        var view = new AccountView { DataContext = page };
        var window = new Window { Content = view, Width = 900, Height = 509 };
        try
        {
            window.Show();
            Assert.False(page.IsKuroLoginOpen);
            var add = view.GetVisualDescendants().OfType<Button>().Single(b => b.Command == page.ToggleKuroLoginCommand);
            Click(add);
            var tabs = view.FindControl<TabControl>("KuroLoginTabs")!;
            Assert.True(tabs.IsEffectivelyVisible);
            var tokenTab = Assert.IsType<TabItem>(tabs.Items[1]);
            Assert.Equal(LanguageService.Get("Account.TokenLogin"), tokenTab.Header);
            Click(tokenTab);
            Assert.True(view.FindControl<TextBox>("TokenBox")!.IsEffectivelyVisible);
            var guide = view.FindControl<Button>("CustomTokenGuide")!;
            Click(guide);
            Assert.True(guide.Flyout!.IsOpen);
            guide.Flyout.Hide();
            var submit = view.GetVisualDescendants().OfType<Button>().Single(b => b.Command == page.LoginWithTokenCommand);
            submit.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var bottom = submit.TranslatePoint(new Point(0, submit.Bounds.Height), window)!.Value.Y;
            Assert.InRange(bottom, submit.Bounds.Height, window.ClientSize.Height);
            if (Environment.GetEnvironmentVariable("MCKURO_TOKEN_UI_CAPTURE") is { Length: > 0 } path)
            {
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(path, $"token-{game}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            page.TokenInput = "test-token";
            page.TokenDeviceId = "test-did";
            var phoneTab = Assert.IsType<TabItem>(tabs.Items[2]);
            Click(phoneTab);
            Assert.Equal(2, page.KuroLoginMethod);
            Assert.Null(page.TokenInput);
            Assert.Null(page.TokenDeviceId);
            Assert.Null(page.PhoneLoginQr);
            Assert.False(page.WaitForPhoneLoginCommand.IsRunning);
            Assert.Same(saved, accounts.Current);
        }
        finally
        {
            window.Close();
            accounts.Remove(saved.UserId);
            accounts.Current = current;
            settings.SelectedGame = previous;
        }

        void Click(Control target)
        {
            var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaFact]
    public async Task TokenLogin_MasksAndClearsSecretsWhenChangingMethodGameOrPage()
    {
        EnsureInit();
        var page = new AccountViewModel { IsKuroLoginOpen = true };
        var view = new AccountView { DataContext = page };
        var window = new Window { Content = view, Width = 920, Height = 610 };
        window.Show();
        try
        {
            var tabs = view.FindControl<TabControl>("KuroLoginTabs")!;
            Assert.Equal(0, tabs.SelectedIndex);
            tabs.SelectedIndex = 1;
            window.UpdateLayout();
            var token = view.FindControl<TextBox>("TokenBox")!;
            Assert.True(token.IsEffectivelyVisible);
            Assert.False(token.IsUndoEnabled);
            Assert.NotEqual('\0', token.PasswordChar);
            Assert.NotEqual('\0', view.FindControl<TextBox>("TokenDeviceBox")!.PasswordChar);
            page.TokenUserId = "42";
            page.TokenDeviceId = "test-device";
            page.TokenInput = "invalid\nheader";
            await page.LoginWithTokenCommand.ExecuteAsync(null);
            Assert.Equal(LanguageService.Get("Account.TokenInvalid"), page.TokenStatus);
            tabs.SelectedIndex = 0;
            Assert.Null(page.TokenInput);
            Assert.Null(page.TokenDeviceId);
            tabs.SelectedIndex = 1;
            page.TokenInput = "test-token";
            page.ApplyGlobalGame(!page.IsPunishAccountSelected);
            Assert.Null(page.TokenInput);
            Assert.Equal(0, tabs.SelectedIndex);
            page.TokenInput = "test-token";
            page.SetPageActive(false);
            Assert.Null(page.TokenInput);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Settings_RepairRulesFollowTheSelectedGame()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var pgr = settings.ForGame(KuroGame.Punish);
        var original = (pgr.SkipVerifyFiles, pgr.AutoSkipVerifyDelete, settings.SkipVerifyFiles, settings.AutoSkipVerifyDelete);
        try
        {
            settings.SkipVerifyFiles = ["Client/waves.bin"];
            settings.AutoSkipVerifyDelete = true;
            pgr.SkipVerifyFiles = [];
            pgr.AutoSkipVerifyDelete = false;
            var page = new SettingsViewModel(new WeakReferenceMessenger());
            page.SelectCategoryCommand.Execute(page.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
            page.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameRepair);
            page.SkipVerifyInput = "draft";
            page.SelectSettingsGameCommand.Execute("Punish");
            Assert.Empty(page.SkipVerifyInput);
            Assert.Empty(page.SkipVerifyFiles);
            Assert.False(page.AutoSkipVerifyDelete);
            foreach (var path in new[] { "../outside", "PGR.exe", "D:/other", ".McKuro-PGR-cache/custom" })
            {
                page.SkipVerifyInput = path;
                page.AddSkipVerifyFileCommand.Execute(null);
                Assert.Empty(pgr.SkipVerifyFiles);
            }
            page.SkipVerifyInput = @"PGR_Data\skip.bin";
            page.AddSkipVerifyFileCommand.Execute(null);
            Assert.Equal("PGR_Data/skip.bin", Assert.Single(pgr.SkipVerifyFiles));
            page.SelectSettingsGameCommand.Execute("Waves");
            Assert.True(page.AutoSkipVerifyDelete);
            Assert.Equal("Client/waves.bin", Assert.Single(page.SkipVerifyFiles));
            Assert.False(pgr.AutoSkipVerifyDelete);
        }
        finally
        {
            (pgr.SkipVerifyFiles, pgr.AutoSkipVerifyDelete, settings.SkipVerifyFiles, settings.AutoSkipVerifyDelete) = original;
            AppServices.Settings.Save();
        }
    }

    [AvaloniaFact]
    public void AccountSwitch_ClearsSmsAndShowsOnlyTheSelectedGamesLogins()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var accounts = AppServices.KuroAccounts;
        accounts.AddOrUpdate(new KuroAccount { UserId = "1", Token = "waves", Mobile = "111" });
        var page = new AccountViewModel { VerifyCodeInput = "123456" };
        Assert.Equal("111", page.MobileInput);
        settings.SelectedGame = 1;
        page.ApplyGlobalGame(true);
        Assert.Empty(page.KuroAccountItems);
        Assert.Empty(page.MobileInput);
        Assert.Empty(page.VerifyCodeInput);
        Assert.True(page.CanShareAccount);
        settings.WavesGameEnabled = false;
        page.ApplyGlobalGame(true);
        Assert.False(page.CanShareAccount);
        settings.WavesGameEnabled = true;
        accounts.AddOrUpdate(new KuroAccount { UserId = "2", Token = "pgr", Mobile = "222" });
        settings.SelectedGame = 0;
        page.ApplyGlobalGame(false);
        Assert.Single(page.KuroAccountItems);
        Assert.Equal("111", page.MobileInput);
        Assert.False(page.IsSharedAccount);
        Assert.False(page.CanShareAccount);
        accounts.Remove("1");
        settings.SelectedGame = 1;
        page.ApplyGlobalGame(true);
        Assert.Equal("222", page.MobileInput);
        accounts.Remove("2");
        settings.SelectedGame = 0;
    }

    [AvaloniaFact]
    public void PunishReminder_HonorsSwitchesAndNavigatesToItsOwnGame()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var previous = settings.PunishNotifSerumEnabled;
        settings.PunishNotifSerumEnabled = false;
        var shell = new MainWindowViewModel(new WeakReferenceMessenger());
        void Raise() => AppServices.Reminders.Raise("pgr-test", NotificationKind.SerumFull, "serum", "full",
            NavigationKeys.Home, KuroGame.Punish);
        Raise();
        Assert.Empty(shell.ReminderCards);
        settings.PunishNotifSerumEnabled = true;
        Raise();
        Raise();
        var card = Assert.Single(shell.ReminderCards);
        Assert.Equal(KuroGame.Punish, card.Game);
        card.GoCommand.Execute(null);
        Assert.True(shell.IsPunishGameSelected);
        Assert.Equal(NavigationKeys.Home, shell.SelectedNavigationItem!.Key);
        Assert.Empty(shell.ReminderCards);
        shell.SwitchGlobalGame(KuroGame.Waves);
        settings.PunishNotifSerumEnabled = previous;
    }

    [AvaloniaFact]
    public void Settings_EditGamesIndependently_WithoutSwitchingHome()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var original = (settings.StartGameArguments, settings.ForGame(KuroGame.Punish).StartGameArguments,
            settings.NotifActivityEnabled, settings.PunishNotifActivityEnabled, settings.NotifLoginEnabled,
            settings.PunishNotifLoginEnabled, settings.PunishNotifSerumEnabled);
        settings.NotifActivityEnabled = settings.PunishNotifActivityEnabled = true;
        settings.NotifLoginEnabled = settings.PunishNotifLoginEnabled = true;
        var page = new SettingsViewModel(new WeakReferenceMessenger());
        page.SelectCategoryCommand.Execute(page.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
        page.StartGameArguments = "waves";
        page.NotifActivityEnabled = false;
        page.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameRepair);
        Assert.True(page.IsGameRepairActive);
        page.SelectSettingsGameCommand.Execute("Punish");
        Assert.True(page.IsGameRepairActive);
        Assert.Contains(page.CurrentSubTabs, tab => tab.Key == SettingsCategoryKeys.GameRepair);
        Assert.True(page.NotifActivityEnabled);
        page.StartGameArguments = "pgr";
        page.NotifLoginEnabled = false;
        page.PunishNotifSerumEnabled = true;
        Assert.Equal(0, settings.SelectedGame);
        Assert.Equal("waves", settings.StartGameArguments);
        Assert.Equal("pgr", settings.ForGame(KuroGame.Punish).StartGameArguments);
        Assert.True(settings.NotifLoginEnabled);
        Assert.False(settings.PunishNotifLoginEnabled);
        page.PunishGameEnabled = false;
        Assert.False(page.BothGamesEnabled);
        Assert.True(page.IsWavesSelected);
        Assert.False(page.NotifActivityEnabled);
        Assert.True(page.NotifLoginEnabled);
        page.SelectSettingsGameCommand.Execute("Punish");
        Assert.True(page.IsWavesSelected);
        page.PunishGameEnabled = true;
        page.WavesGameEnabled = false;
        Assert.True(page.IsPunishSelected);
        Assert.Contains(page.CurrentSubTabs, tab => tab.Key == SettingsCategoryKeys.GameRepair);
        Assert.Equal("pgr", page.StartGameArguments);
        Assert.True(page.PunishNotifSerumEnabled);
        page.WavesGameEnabled = true;
        (settings.StartGameArguments, settings.ForGame(KuroGame.Punish).StartGameArguments,
            settings.NotifActivityEnabled, settings.PunishNotifActivityEnabled, settings.NotifLoginEnabled,
            settings.PunishNotifLoginEnabled, settings.PunishNotifSerumEnabled) = original;
        AppServices.Settings.Save();
    }

    [AvaloniaFact]
    public void AvailabilityToggles_KeepAtLeastOneGameEnabled_AndPersistChanges()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var wavesProfile = settings.ForGame(KuroGame.Waves);
        var punishProfile = settings.ForGame(KuroGame.Punish);
        var originalWavesEnabled = settings.WavesGameEnabled;
        var originalPunishEnabled = settings.PunishGameEnabled;
        var originalSelectedGame = settings.SelectedGame;
        var originalWavesDirectory = wavesProfile.GameRootDir;
        var originalPunishDirectory = punishProfile.GameRootDir;

        settings.WavesGameEnabled = true;
        settings.PunishGameEnabled = true;
        wavesProfile.GameRootDir = @"C:\availability-waves";
        punishProfile.GameRootDir = @"C:\availability-punish";
        settings.SelectedGame = 0;
        AppServices.Settings.Save();

        CommunityToolkit.Mvvm.Messaging.IMessenger messenger = new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger();
        var vm = new MainWindowViewModel(messenger);
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 700 };
        try
        {
            // 直接检查导航完成后的页面，避免把交叉淡出中的前一页当成当前页。
            window.FindControl<TransitioningContentControl>("Pages")!.PageTransition = null;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            void AssertCards(bool visible)
            {
                vm.NavigateToKey(NavigationKeys.Home);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var home = Assert.Single(window.GetVisualDescendants().OfType<HomeView>());
                Assert.Equal(visible, Assert.IsType<Button>(FindInCurrentVisualTree(home, "GameSwitchWavesButton")).IsEffectivelyVisible);
                Assert.Equal(visible, Assert.IsType<Button>(FindInCurrentVisualTree(home, "GameSwitchPunishButton")).IsEffectivelyVisible);
            }
            AssertCards(true);

            var settingsPage = vm.SettingsPage;
            vm.NavigateTo(vm.NavigationItems.Single(n => n.Key == NavigationKeys.Settings));
            settingsPage.SelectCategoryCommand.Execute(settingsPage.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
            settingsPage.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameDir);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var wavesToggle = Assert.IsType<ToggleSwitch>(FindInCurrentVisualTree(window, "WavesGameEnabledSwitch"));
            var punishToggle = Assert.IsType<ToggleSwitch>(FindInCurrentVisualTree(window, "PunishGameEnabledSwitch"));
            Assert.True(wavesToggle.IsEffectivelyEnabled);
            Assert.True(punishToggle.IsEffectivelyEnabled);
            Assert.Null(FindInCurrentVisualTree(window, "HomeGameCards"));

            // Disabling the inactive game hides only its switcher; its saved directory remains intact.
            settingsPage.PunishGameEnabled = false;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(settings.PunishGameEnabled);
            Assert.Equal(0, settings.SelectedGame);
            Assert.False(vm.AreBothGamesEnabled);
            Assert.False(wavesToggle.IsEffectivelyEnabled); // The last enabled game cannot be disabled.
            Assert.True(punishToggle.IsEffectivelyEnabled); // The disabled game can always be re-enabled.
            Assert.Equal(@"C:\availability-punish", punishProfile.GameRootDir);
            settingsPage.WavesGameEnabled = false; // Defensive VM guard also rejects programmatic last-disable attempts.
            Assert.True(settings.WavesGameEnabled);
            Assert.True(settingsPage.WavesGameEnabled);

            // Commands cannot select an unavailable game even if the hidden button is invoked by code.
            vm.SwitchGameCommand.Execute("Punish");
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameSelected);
            vm.SelectedGameIndex = 1;
            Assert.Equal(0, vm.SelectedGameIndex);
            messenger.Send(new CurrentGameChangedMessage(KuroGame.Punish));
            vm.SwitchGameToggleCommand.Execute(null);
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameSelected);

            settingsPage.PunishGameEnabled = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(vm.AreBothGamesEnabled);
            Assert.True(wavesToggle.IsEffectivelyEnabled);
            Assert.True(punishToggle.IsEffectivelyEnabled);

            // Disabling the active game leaves its operation running but moves every page to the other game.
            var launcher = Assert.IsType<LauncherViewModel>(vm.NavigationItems.Single(n => n.Key == NavigationKeys.Launcher).ViewModel);
            launcher.IsDownloading = true;
            vm.SelectedGameIndex = 1;
            Assert.Equal(0, vm.SelectedGameIndex);
            messenger.Send(new CurrentGameChangedMessage(KuroGame.Punish));
            vm.SwitchGameToggleCommand.Execute(null);
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameSelected);
            settingsPage.WavesGameEnabled = false;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(launcher.IsDownloading);
            Assert.False(settings.WavesGameEnabled);
            Assert.True(settings.PunishGameEnabled);
            Assert.Equal(1, settings.SelectedGame);
            Assert.True(vm.IsPunishGameSelected);
            Assert.True(settingsPage.IsPunishSelected);
            Assert.Equal(@"C:\availability-punish", settingsPage.GameRootDir);
            Assert.True(Assert.IsType<RolesViewModel>(vm.NavigationItems.Single(n => n.Key == NavigationKeys.Roles).ViewModel).IsPunishSelected);
            AssertCards(false);
            Assert.Equal(@"C:\availability-waves", wavesProfile.GameRootDir);
            Assert.Equal(@"C:\availability-punish", punishProfile.GameRootDir);
            launcher.IsDownloading = false;

            // Reject the last disable and keep the current PGR context.
            settingsPage.PunishGameEnabled = false;
            Dispatcher.UIThread.RunJobs();
            Assert.True(settings.PunishGameEnabled);
            Assert.False(settings.WavesGameEnabled);
            Assert.Equal(1, settings.SelectedGame);
            Assert.Contains(LanguageService.Get("Settings.GameAvailability.KeepOneEnabled"), settingsPage.StatusText);

            settingsPage.WavesGameEnabled = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AssertCards(true);
            Assert.Equal(1, settings.SelectedGame); // Enabling an inactive game does not switch context.

            settingsPage.PunishGameEnabled = false;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AssertCards(false);
            Assert.Equal(0, settings.SelectedGame); // Disabling the selected game automatically falls back.
            Assert.True(vm.IsWavesGameSelected);
            Assert.True(settingsPage.IsWavesSelected);
            Assert.Equal(@"C:\availability-waves", settingsPage.GameRootDir);
            Assert.False(settings.PunishGameEnabled);
            AppServices.Settings.Reload();
            settings = AppServices.Settings.Current;
            wavesProfile = settings.ForGame(KuroGame.Waves);
            punishProfile = settings.ForGame(KuroGame.Punish);
            Assert.True(settings.WavesGameEnabled);
            Assert.False(settings.PunishGameEnabled);
            Assert.Equal(0, settings.SelectedGame);
            Assert.Equal(@"C:\availability-waves", wavesProfile.GameRootDir);
            Assert.Equal(@"C:\availability-punish", punishProfile.GameRootDir);
        }
        finally
        {
            settings.WavesGameEnabled = originalWavesEnabled;
            settings.PunishGameEnabled = originalPunishEnabled;
            settings.SelectedGame = originalSelectedGame;
            wavesProfile.GameRootDir = originalWavesDirectory;
            punishProfile.GameRootDir = originalPunishDirectory;
            AppServices.Settings.Save();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Startup_FallsBackToEnabledGame_WhenStoredAvailabilityIsInvalid()
    {
        EnsureInit();
        var settings = AppServices.Settings.Current;
        var originalWavesEnabled = settings.WavesGameEnabled;
        var originalPunishEnabled = settings.PunishGameEnabled;
        var originalSelectedGame = settings.SelectedGame;
        try
        {
            settings.WavesGameEnabled = false;
            settings.PunishGameEnabled = false;
            settings.SelectedGame = 1;
            AppServices.Settings.Save();

            var vm = new MainWindowViewModel(new WeakReferenceMessenger());

            Assert.True(settings.WavesGameEnabled);
            Assert.False(settings.PunishGameEnabled);
            Assert.Equal(0, settings.SelectedGame);
            Assert.True(vm.IsWavesGameEnabled);
            Assert.False(vm.IsPunishGameEnabled);
            Assert.True(vm.IsWavesGameSelected);
            Assert.True(vm.SettingsPage.WavesGameEnabled);
            Assert.False(vm.SettingsPage.PunishGameEnabled);
            Assert.False(vm.SettingsPage.CanDisableWavesGame);
            Assert.True(vm.SettingsPage.CanDisablePunishGame);
            vm.SwitchGlobalGame(KuroGame.Punish);
            Assert.Equal(0, settings.SelectedGame);
        }
        finally
        {
            settings.WavesGameEnabled = originalWavesEnabled;
            settings.PunishGameEnabled = originalPunishEnabled;
            settings.SelectedGame = originalSelectedGame;
            AppServices.Settings.Save();
        }
    }

    private static Control? FindInCurrentVisualTree(Control root, string name)
        => root.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
}
