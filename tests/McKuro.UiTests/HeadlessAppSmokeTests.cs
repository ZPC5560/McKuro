using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Avalonia.Threading;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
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
    public void Live2D_OnlyRestoresAfterBothGameSessionsEnd()
    {
        EnsureServicesInitialized();
        if (!Live2DLocator.IsSupported || !Live2DLocator.IsCoreAvailable) return;
        var window = new Window { Width = 320, Height = 480 };
        try
        {
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Launching);
            var host = new McKuro.Controls.Live2DModelHost
            {
                ModelDirectory = AppContext.BaseDirectory,
                ModelName = "HeadlessProbe",
                Show = true,
            };
            Assert.Empty(host.Children);
            window.Content = host;
            window.Show();
            Assert.Empty(host.Children);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Launching);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.Empty(host.Children);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.Single(host.Children);

            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.InGame);
            Assert.Empty(host.Children);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Launching);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.Empty(host.Children);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.Single(host.Children);
            Assert.True(host.Show);
        }
        finally
        {
            window.Close();
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
        }
    }

    [AvaloniaFact]
    public void VideoAndWiki_SuspendForEitherGameAndUnsubscribeOnDetach()
    {
        EnsureServicesInitialized();
        // 保持视频开关关闭，验证实际挂起状态而不启动 mpv 或 WebView。
        var video = new McKuro.Controls.VideoBackgroundControl { VideoUrl = "probe.mp4" };
        var wiki = new WikiView();
        var window = new Window { Content = new Grid { Children = { video, wiki } } };
        void AssertSuspended(bool expected)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Assert.Equal(expected, video.GetType().GetField("_suspended", flags)!.GetValue(video));
            Assert.Equal(expected, wiki.GetType().GetField("_embedSuspended", flags)!.GetValue(wiki));
        }
        try
        {
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Launching);
            window.Show();
            AssertSuspended(true);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.InGame);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
            AssertSuspended(true);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            AssertSuspended(false);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.InGame);
            AssertSuspended(true);
            window.Content = null;
            Dispatcher.UIThread.RunJobs();
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
            AssertSuspended(true);
        }
        finally
        {
            window.Close();
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
        }
    }

    [AvaloniaFact]
    public void MainWindow_CloseBeforeQueuedLayout_DoesNotTouchDisposedScreen()
    {
        EnsureServicesInitialized();
        var shell = new MainWindow();
        try { shell.Show(); }
        finally { shell.Close(); }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void HiddenWindow_ReleasesContentUntilBothGameSessionsEnd()
    {
        EnsureServicesInitialized();
        var shell = new MainWindow();
        try
        {
            var content = Assert.IsType<Border>(shell.FindControl<Border>("ContentHost"));
            shell.Show();
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Launching);
            Assert.True(content.IsVisible);
            shell.Hide();
            Assert.False(content.IsVisible);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.InGame);
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.False(content.IsVisible);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.True(content.IsVisible);
        }
        finally
        {
            shell.Close();
            AppServices.GameMonitor.RaiseStateForTesting(GameSessionState.Idle);
            AppServices.PunishMonitor.RaiseStateForTesting(GameSessionState.Idle);
        }
    }

    [AvaloniaFact]
    public void Live2D_ReducedMotionPausesWithoutRemovingThePreview()
    {
        EnsureServicesInitialized();
        if (!Live2DLocator.IsSupported || !Live2DLocator.IsCoreAvailable) return;
        var host = new McKuro.Controls.Live2DModelHost
        {
            ModelDirectory = AppContext.BaseDirectory,
            ModelName = "HeadlessProbe",
            Show = true,
        };
        var window = new Window { Width = 320, Height = 480, Content = host };
        try
        {
            window.Show();
            var surface = host.GetVisualDescendants().OfType<Sparkle.Live2DView.Live2DSurface>().Single();
            Assert.Equal(!OperatingSystem.IsLinux(), surface.IsRenderingPaused);
            window.Classes.Add("motion");
            Assert.False(surface.IsRenderingPaused);
            window.Classes.Remove("motion");
            Assert.Equal(!OperatingSystem.IsLinux(), surface.IsRenderingPaused);
            host.PositionX = 0.25f;
            host.Zoom = 1.5f;
            var view = Assert.IsType<Sparkle.Live2DView.Live2DView>(Assert.Single(host.Children));
            Assert.Equal(0.25f, view.PositionX);
            Assert.Equal(1.5f, view.Zoom);
            window.Classes.Add("motion");
            Assert.False(surface.IsRenderingPaused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task HomeWallpaper_LoadsOfficialStillsPerGame_WithoutOverwritingCustomOrDownloadingVideo()
    {
        EnsureServicesInitialized();
        var dir = Directory.CreateTempSubdirectory("mckuro-static-art-");
        using var wallpaper = new HomeWallpaper(dir.FullName);
        var downloads = new List<string>();
        var cache = new IconDiskCacheService(Path.Combine(dir.FullName, "cache"), async (url, ct) =>
        {
            downloads.Add(url);
            await using var asset = Avalonia.Platform.AssetLoader.Open(new Uri("avares://McKuro/Assets/pgr_icon.png"));
            using var copy = new MemoryStream();
            await asset.CopyToAsync(copy, ct);
            return copy.ToArray();
        });
        var delayed = new TaskCompletionSource<LauncherBackgroundData?>();
        Task<LauncherBackgroundData?> Fetch(KuroGame game, GameServerType server, CancellationToken ct)
            => game == KuroGame.Waves ? delayed.Task : Task.FromResult<LauncherBackgroundData?>(new()
            {
                BackgroundFileType = 1, BackgroundFile = "https://cdn.test/pgr.png",
            });

        await wallpaper.SelectGameAsync(KuroGame.Waves);
        await wallpaper.RefreshOfficialAsync(KuroGame.Waves, GameServerType.Global,
            (_, _, _) => Task.FromResult<LauncherBackgroundData?>(null), cache);
        Assert.Null(wallpaper.Image);
        var pending = wallpaper.RefreshOfficialAsync(KuroGame.Waves, GameServerType.Official, Fetch, cache);
        await wallpaper.SelectGameAsync(KuroGame.Punish);
        await wallpaper.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Official, Fetch, cache);
        var active = wallpaper.Image;
        Assert.NotNull(active);
        Assert.False(wallpaper.HasCustomImage);
        delayed.SetResult(new LauncherBackgroundData
        {
            BackgroundFileType = 2, BackgroundFile = "https://cdn.test/waves.mp4", FirstFrameImage = "https://cdn.test/waves.png",
        });
        await pending;
        Assert.NotNull(wallpaper.WavesImage);
        Assert.Same(active, wallpaper.Image);
        Assert.Equal(new[] { "https://cdn.test/pgr.png", "https://cdn.test/waves.png" }, downloads);
        await using var local = Avalonia.Platform.AssetLoader.Open(new Uri("avares://McKuro/Assets/waves_game_icon.png"));
        await wallpaper.LoadAsync(local, save: true);
        var custom = wallpaper.Image;
        await wallpaper.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Official, Fetch, cache);
        Assert.True(wallpaper.HasCustomImage);
        Assert.Same(custom, wallpaper.Image);
        Assert.NotSame(active, custom);
        await wallpaper.ResetCommand.ExecuteAsync(null);
        Assert.NotNull(wallpaper.Image);
        Assert.False(wallpaper.HasCustomImage);

        using (var offline = new HomeWallpaper(dir.FullName))
        {
            await offline.SelectGameAsync(KuroGame.Punish);
            var disk = new IconDiskCacheService(Path.Combine(dir.FullName, "cache"));
            await offline.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Official,
                (_, _, _) => throw new HttpRequestException("offline"), disk);
            Assert.NotNull(offline.Image);
            Assert.False(offline.HasCustomImage);
            await offline.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Bilibili,
                (_, _, _) => Task.FromResult<LauncherBackgroundData?>(null), disk);
            Assert.Null(offline.Image);
        }

        var stale = new TaskCompletionSource<LauncherBackgroundData?>();
        var previous = wallpaper.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Bilibili, (_, _, _) => stale.Task, cache);
        await Task.Yield();
        Assert.Null(wallpaper.Image);
        await wallpaper.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Official, Fetch, cache);
        await wallpaper.RefreshOfficialAsync(KuroGame.Punish, GameServerType.Bilibili, Fetch, cache);
        var latest = wallpaper.Image;
        Assert.NotNull(latest);
        stale.SetResult(new LauncherBackgroundData { BackgroundFileType = 1, BackgroundFile = "https://cdn.test/stale.png" });
        await previous;
        Assert.Same(latest, wallpaper.Image);
        Assert.Equal(2, downloads.Count);
        dir.Delete(recursive: true);
    }

    [AvaloniaFact]
    public async Task HomeWallpaper_InvalidImageKeepsCurrentAndResetClearsOnlyTheCopy()
    {
        EnsureServicesInitialized();
        var dir = Directory.CreateTempSubdirectory("mckuro-wallpaper-");
        using var wallpaper = new HomeWallpaper(dir.FullName);
        await using var source = Avalonia.Platform.AssetLoader.Open(new Uri("avares://McKuro/Assets/pgr_icon.png"));
        await wallpaper.LoadAsync(source, save: true);
        Assert.True(wallpaper.HasImage);
        var previous = wallpaper.Image;
        using var invalid = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<InvalidDataException>(() => wallpaper.LoadAsync(invalid, save: true));
        Assert.Same(previous, wallpaper.Image);
        await wallpaper.RestoreAsync();
        Assert.NotSame(previous, wallpaper.Image);
        Assert.True(wallpaper.HasImage);
        var waves = wallpaper.Image;
        await wallpaper.SelectGameAsync(McKuro.Core.Services.Game.KuroGame.Punish);
        Assert.False(wallpaper.HasImage);
        Assert.Same(waves, wallpaper.WavesImage);
        await using var other = Avalonia.Platform.AssetLoader.Open(new Uri("avares://McKuro/Assets/waves_game_icon.png"));
        await wallpaper.LoadAsync(other, save: true);
        Assert.Equal(2, dir.GetFiles().Length);
        Assert.NotNull(wallpaper.PunishImage);
        Assert.Same(wallpaper.PunishImage, wallpaper.Image);
        Assert.NotSame(wallpaper.WavesImage, wallpaper.PunishImage);
        await wallpaper.ResetCommand.ExecuteAsync(null);
        Assert.Null(wallpaper.PunishImage);
        Assert.Single(dir.GetFiles());
        await wallpaper.SelectGameAsync(McKuro.Core.Services.Game.KuroGame.Waves);
        Assert.Same(waves, wallpaper.Image);
        await wallpaper.ResetCommand.ExecuteAsync(null);
        Assert.False(wallpaper.HasImage);
        Assert.Empty(dir.GetFiles());
        Assert.True(source.CanRead);
        dir.Delete();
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
            "McKuroLogo",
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
            var mark = Assert.IsType<Border>(window.FindControl<Button>("TitleBarLogoButton")!.Content);
            var light = Assert.IsType<Avalonia.Media.ImageBrush>(mark.Background);
            Assert.NotNull(light.Source);
            app.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
            var dark = Assert.IsType<Avalonia.Media.ImageBrush>(mark.Background);
            Assert.NotNull(dark.Source);
            Assert.NotSame(light.Source, dark.Source);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// 更新说明渲染控件:条目必须真的变成 TextBlock 的行内文本(而不是 Markdown 原文)。
    /// <para>
    /// 纯逻辑单测只能验证 Core 解析结果,拦不住「控件没把片段摆进 Inlines」这类问题 ——
    /// 那会表现为界面上只剩分组标题、条目一个字都看不到。这里在真实的 Avalonia 可视树里
    /// 布局一次,读出所有 TextBlock 的拼接文本做断言。
    /// </para>
    /// </summary>
    [AvaloniaFact]
    public void 更新说明控件_把条目渲染成可读文本并支持语言切换()
    {
        EnsureServicesInitialized();

        const string body = """
            ### Added

            - **中文条目**：含 `AtomicFile` 说明

            ---

            ## English

            ### Added

            - **English item**: with `AtomicFile` detail
            """;

        var notes = McKuro.Core.Services.Update.ReleaseNotesParser.Parse(body, "zh-Hans");
        var view = new Controls.ReleaseNotesView { Notes = notes };

        var host = new Window { Width = 460, Height = 420, Content = view };
        try
        {
            host.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(view.IsVisible);
            Assert.True(view.Bounds.Height > 0, "更新说明控件应占据实际高度");

            var text = CollectText(view);
            Assert.Contains("新增", text, StringComparison.Ordinal);
            Assert.Contains("中文条目", text, StringComparison.Ordinal);
            Assert.Contains("AtomicFile", text, StringComparison.Ordinal);
            // Markdown 标记与另一种语言都不得漏到界面上
            Assert.DoesNotContain("**", text, StringComparison.Ordinal);
            Assert.DoesNotContain("`", text, StringComparison.Ordinal);
            Assert.DoesNotContain("###", text, StringComparison.Ordinal);
            Assert.DoesNotContain("English item", text, StringComparison.Ordinal);

            // 切到另一份正文后重新布局:英文条目出现,中文条目消失
            view.Notes = notes.WithPrimaryLanguage(McKuro.Core.Services.Update.ReleaseNotesLanguage.Secondary);
            Dispatcher.UIThread.RunJobs();

            var switched = CollectText(view);
            Assert.Contains("English item", switched, StringComparison.Ordinal);
            Assert.DoesNotContain("中文条目", switched, StringComparison.Ordinal);

            // 空发布说明:整块隐藏,不留空白占位
            view.Notes = McKuro.Core.Services.Update.ReleaseNotes.Empty;
            Dispatcher.UIThread.RunJobs();
            Assert.False(view.IsVisible);
            Assert.Null(view.Content);
        }
        finally
        {
            host.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task Live2D_SameFileNamesKeepPreviewAndHomeOnSelectedFolder()
    {
        EnsureServicesInitialized();
        var s = AppServices.Settings.Current;
        var original = (s.Live2DEnabled, s.Live2DModelDir, s.Live2DModelName);
        var root = Directory.CreateTempSubdirectory("McKuro-Models-");
        try
        {
            var first = root.CreateSubdirectory("安娜").FullName;
            var second = root.CreateSubdirectory("露西尔").FullName;
            foreach (var folder in new[] { first, second })
            {
                File.WriteAllText(Path.Combine(folder, "model.model3.json"), "{}");
            }
            (s.Live2DEnabled, s.Live2DModelDir, s.Live2DModelName) = (true, root.FullName, "model.model3");
            var home = new HomeViewModel();
            var settings = new SettingsViewModel();
            await settings.ScanLive2DModelsAsync();
            Assert.Equal(["安娜/model", "露西尔/model"], settings.Live2DModelOptions);
            settings.SelectedLive2DModelIndex = 1;
            Assert.Equal("露西尔/model", s.Live2DModelName);
            AssertSelection(second);

            settings = new SettingsViewModel();
            await settings.ScanLive2DModelsAsync();
            Assert.Equal(1, settings.SelectedLive2DModelIndex);
            AssertSelection(second);

            // 两次分别导入只有一个模型的目录，索引都为 0，首页也必须切换。
            foreach (var folder in new[] { first, second })
            {
                settings.Live2DModelDir = s.Live2DModelDir = folder;
                await settings.ScanLive2DModelsAsync();
                Assert.Equal(["model"], settings.Live2DModelOptions);
                Assert.Equal("model", s.Live2DModelName);
                AssertSelection(folder);
            }

            settings.Live2DModelDir = s.Live2DModelDir = root.CreateSubdirectory("empty").FullName;
            await settings.ScanLive2DModelsAsync();
            Assert.Empty(settings.Live2DModelOptions);
            Assert.Empty(settings.SelectedLive2DModelName);
            Assert.Empty(home.Live2DModelName);
            Assert.Empty(home.Live2DModelDir);

            void AssertSelection(string folder)
            {
                Assert.Equal("model", settings.SelectedLive2DModelName);
                Assert.Equal(folder, settings.EffectiveLive2DModelDir);
                if (home.IsLive2DSupported)
                {
                    Assert.Equal("model", home.Live2DModelName);
                    Assert.Equal(folder, home.Live2DModelDir);
                }
            }
        }
        finally
        {
            (s.Live2DEnabled, s.Live2DModelDir, s.Live2DModelName) = original;
            AppServices.Settings.Save();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Home_DisabledLive2DSkipsNestedModelUntilEnabled()
    {
        EnsureServicesInitialized();
        var s = AppServices.Settings.Current;
        var original = (s.Live2DEnabled, s.Live2DModelDir, s.Live2DModelName);
        var root = Path.Combine(Path.GetTempPath(), "McKuro-Model-" + Guid.NewGuid().ToString("N"));
        var nested = Directory.CreateDirectory(Path.Combine(root, "nested")).FullName;
        try
        {
            File.WriteAllText(Path.Combine(nested, "OnlyProbe.model3.json"), "{}");
            (s.Live2DEnabled, s.Live2DModelDir, s.Live2DModelName) = (false, root, "");
            var home = new HomeViewModel();
            Assert.False(home.Live2DShow);
            Assert.Empty(home.Live2DModelName);
            Assert.Empty(home.Live2DModelDir);
            if (home.IsLive2DSupported)
            {
                s.Live2DEnabled = true;
                home.RefreshLive2D();
                Assert.Equal("OnlyProbe", home.Live2DModelName);
                Assert.Equal(nested, home.Live2DModelDir);
                s.Live2DModelName = "OnlyProbe";
                s.Live2DEnabled = false;
                home.RefreshLive2D();
                Assert.False(home.Live2DShow);
                Assert.Empty(home.Live2DModelName);
                Assert.Equal("OnlyProbe", s.Live2DModelName);
            }
        }
        finally
        {
            (s.Live2DEnabled, s.Live2DModelDir, s.Live2DModelName) = original;
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PatchRestart_OnlyShowsOneDesktopNotice_AndDismissesWhenGameReturns()
    {
        EnsureServicesInitialized();
        var notices = new List<GameRestartWindow>();
        using var opened = Window.WindowOpenedEvent.AddClassHandler<GameRestartWindow>((notice, _) => notices.Add(notice));
        var shell = new MainWindow();
        var monitor = AppServices.GameMonitor;
        try
        {
            shell.Show();
            shell.Hide();
            monitor.RaiseStateForTesting(GameSessionState.InGame);
            monitor.RaiseStateForTesting(GameSessionState.Idle);
            Assert.Empty(notices);
            monitor.RaiseStateForTesting(GameSessionState.Restarting);
            monitor.RaiseStateForTesting(GameSessionState.Restarting);
            Dispatcher.UIThread.RunJobs();
            var notice = Assert.Single(notices);
            Assert.True(notice.IsVisible);
            Assert.False(shell.IsVisible);
            Assert.False(notice.ShowActivated);
            Assert.False(notice.ShowInTaskbar);
            Assert.True(notice.Topmost);
            Assert.Contains(notice.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == LanguageService.Get("Launcher.PatchRestarting"));
            monitor.RaiseStateForTesting(GameSessionState.InGame);
            for (var i = 0; i < 30 && notice.IsVisible; i++) await Task.Delay(20);
            Assert.False(notice.IsVisible);
            Assert.False(shell.IsVisible);
        }
        finally
        {
            monitor.RaiseStateForTesting(GameSessionState.Idle);
            shell.Close();
        }
    }

    [AvaloniaFact]
    public void Settings_RestoresScrollPerTabAcrossNavigationAndRemount()
    {
        EnsureServicesInitialized();
        var vm = new SettingsViewModel();
        var window = new Window { Width = 824, Height = 509, Content = new SettingsView { DataContext = vm } };
        ScrollViewer Panel()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            return window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Content is ContentControl c && c.Content == vm);
        }
        void Select(string category) => vm.SelectCategoryCommand.Execute(vm.Categories.Single(c => c.Key == category));
        try
        {
            window.Show();
            Select("notifications");
            Panel().Offset = new Vector(0, 130);
            Assert.Equal(130, Panel().Offset.Y);
            Select("download");
            Assert.Equal(0, Panel().Offset.Y);
            Select("notifications");
            Assert.Equal(130, Panel().Offset.Y);
            Select("download");
            Select("notifications");
            Assert.Equal(130, Panel().Offset.Y);
            window.Content = new SettingsView { DataContext = vm };
            Assert.Equal(130, Panel().Offset.Y);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Settings_LoadsOnlyTheSelectedPanelAcrossAllTabs()
    {
        EnsureServicesInitialized();
        var vm = new SettingsViewModel();
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Width = 824, Height = 509, Content = view };
        var headings = new Dictionary<(string, string), string>
        {
            [("appearance", "interface")] = "Settings.Theme",
            [("appearance", "video")] = "Settings.BackgroundVideo",
            [("live2d", "main")] = "Live2D.CoreRowTitle",
            [("game", "dir")] = "Settings.GameDir",
            [("game", "launch")] = "Settings.LaunchArgs",
            [("game", "repair")] = "Repair.Title",
            [("notifications", "main")] = "Notif.Enable",
            [("download", "main")] = "Settings.Concurrency",
            [("companion", "main")] = "Section.Companion",
            [("about", "platform")] = "Settings.CurrentPlatform",
            [("about", "update")] = "Settings.SelfUpdate",
        };
        var labels = headings.Values.Select(LanguageService.Get).ToHashSet(StringComparer.Ordinal);
        try
        {
            window.Show();
            var visited = 0;
            foreach (var category in vm.Categories)
            {
                vm.SelectCategoryCommand.Execute(category);
                foreach (var tab in category.SubTabs)
                {
                    vm.SelectSubTabCommand.Execute(tab.Key);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var actual = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Classes.Contains("rowTitle") && labels.Contains(text.Text ?? ""));
                    Assert.Equal(LanguageService.Get(headings[(category.Key, tab.Key)]), actual.Text);
                    Assert.True(actual.IsEffectivelyVisible && actual.Bounds.Width > 0);
                    visited++;
                }
            }
            Assert.Equal(headings.Count, visited);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>递归收集可视树里所有 TextBlock 的文本(含 Inlines 拼接后的结果)。</summary>
    private static string CollectText(Visual root)
    {
        var builder = new System.Text.StringBuilder();
        // 控件树只有几层:直接遍历全部可视后代,不自己写递归(Visual.VisualChildren 是 internal)
        foreach (var visual in root.GetVisualDescendants())
        {
            if (visual is not TextBlock block)
            {
                continue;
            }
            builder.Append(block.Text ?? "");
            foreach (var inline in block.Inlines ?? [])
            {
                if (inline is Avalonia.Controls.Documents.Run run)
                {
                    builder.Append(run.Text);
                }
                else if (inline is Avalonia.Controls.Documents.Span span)
                {
                    foreach (var child in span.Inlines ?? [])
                    {
                        if (child is Avalonia.Controls.Documents.Run inner)
                        {
                            builder.Append(inner.Text);
                        }
                    }
                }
            }
            builder.Append('\n');
        }
        return builder.ToString();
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
