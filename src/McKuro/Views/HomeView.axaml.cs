using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Services.Game;
using McKuro.Services;
using McKuro.ViewModels;

namespace McKuro.Views;

public partial class HomeView : UserControl
{
    private const double SceneDuration = 380;
    private static readonly StyledProperty<double> SceneProperty =
        AvaloniaProperty.Register<HomeView, double>("Scene");

    private readonly TranslateTransform _selection = new();
    private readonly MatrixTransform _waves = new();
    private readonly MatrixTransform _punish = new();
    private readonly TranslateTransform _wavesTitle = new();
    private readonly TranslateTransform _punishTitle = new();
    private readonly TranslateTransform _status = new();
    private readonly TranslateTransform _today = new();
    private readonly TranslateTransform _exit = new();
    private bool _holdStatus;
    private bool _towardsPunish;
    private double _start;
    private HomeViewModel? _home;
    private readonly Dictionary<KuroGame, Button> _cards = [];
    private readonly List<Bitmap> _moduleImages = [];

    private bool MotionEnabled => IsLoaded && TopLevel.GetTopLevel(this) is Window window
        && window.Classes.Contains("motion");

    public HomeView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => TodayScroll.Classes.Set("compact", e.NewSize.Height < 540);
        IdentityCard.SizeChanged += (_, e) => IdentityCard.Classes.Set("narrow", e.NewSize.Width < 490);
        SelectionFrame.RenderTransform = _selection;
        WavesBackdrop.RenderTransform = _waves;
        PunishBackdrop.RenderTransform = _punish;
        WavesTitle.RenderTransform = _wavesTitle;
        PunishTitle.RenderTransform = _punishTitle;
        GameStatus.RenderTransform = _status;
        DailyEmptyState.RenderTransform = DailyCards.RenderTransform = DailyHeading.RenderTransform = _today;
        IdentityCard.PropertyChanged += OnPanelVisible;
        DailyCards.PropertyChanged += OnPanelVisible;
        PreviousToday.RenderTransform = _exit;
        InstallStatus.PropertyChanged += OnStatusChanged;
        ServerStatus.PropertyChanged += OnStatusChanged;
        Loaded += (_, _) => ObserveHome(DataContext as HomeViewModel);
        DataContextChanged += (_, _) => ObserveHome(IsLoaded ? DataContext as HomeViewModel : null);
        Unloaded += (_, _) => ObserveHome(null);
        ScenePanel.SizeChanged += (_, _) => SwitchScene(false);
        PunishBackdrop.Classes.CollectionChanged += (_, _) => SwitchScene(MotionEnabled);
    }

    private void ObserveHome(HomeViewModel? home)
    {
        if (_home is not null)
        {
            _home.PropertyChanging -= OnGameChanging;
            _home.PropertyChanged -= OnGameChanged;
            _home.Wallpaper.ImageChanged -= OnWallpaperChanged;
        }
        _home = home;
        if (_home is not null)
        {
            _home.PropertyChanging += OnGameChanging;
            _home.PropertyChanged += OnGameChanged;
            _home.Wallpaper.ImageChanged += OnWallpaperChanged;
            BuildGameCards();
        }
        else
        {
            foreach (var button in _cards.Values) HomeGameCards.Children.Remove(button);
            _cards.Clear();
            foreach (var image in _moduleImages) image.Dispose();
            _moduleImages.Clear();
        }
        ClearPrevious();
    }

    private void OnOpenModuleLauncher(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.DataContext is MainWindowViewModel shell)
            shell.NavigateToKey(NavigationKeys.Launcher);
    }

    private void OnGameChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.EnabledGames)) BuildGameCards();
        if (e.PropertyName != nameof(HomeViewModel.HomeGameIndex)) return;
        if (_home is { IsBuiltInGame: false }) ClearPrevious();
        MoveSelection(MotionEnabled);
    }

    private void OnWallpaperChanged(KuroGame game)
    {
        if (_cards.TryGetValue(game, out var button) && button.IsVisible) button.Tag = _home!.Wallpaper.ForGame(game);
    }

    private IBrush? CardImage(string key, string? uri, Stretch stretch)
    {
        if (Resources.TryGetValue(key, out var existing)) return (IBrush)existing!;
        if (uri is null) return null;
        using var file = AssetLoader.Open(new Uri(uri));
        var bitmap = new Bitmap(file);
        _moduleImages.Add(bitmap);
        return new ImageBrush(bitmap) { Stretch = stretch };
    }

    private void BuildGameCards()
    {
        if (_home is null) return;
        var shell = TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;
        var enabled = _home.EnabledGames.Select(module => module.Profile.Game).ToHashSet();
        var rows = (enabled.Count + 2) / 3;
        var columns = (enabled.Count + rows - 1) / rows;
        HomeGameCards.ColumnDefinitions = new ColumnDefinitions(string.Join(',', Enumerable.Repeat("*", columns)));
        HomeGameCards.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("100", rows)));
        var index = 0;
        foreach (var module in AppServices.Games.Registry.Modules)
        {
            var game = module.Profile.Game;
            if (!_cards.TryGetValue(game, out var card))
            {
                card = new Button
                {
                    Name = $"GameSwitch{module.Key}Button",
                    CommandParameter = module.Key,
                    Background = CardImage(module.Key + "Art", null, Stretch.UniformToFill)
                        ?? new SolidColorBrush(Color.Parse("#245895")),
                };
                card.Classes.Add("gameCard");
                AutomationProperties.SetName(card, module.DisplayName);
                card.PropertyChanged += OnCardLayoutChanged;
                _cards.Add(game, card);
                HomeGameCards.Children.Add(card);
            }
            card.Command = shell?.SwitchGameCommand;
            card.IsVisible = enabled.Contains(game);
            if (!card.IsVisible) continue;
            if (card.Content is null)
            {
                var mark = CardImage(module.Key + "Wordmark", module.Wordmark, Stretch.Uniform);
                card.Content = mark is null
                    ? new TextBlock { Text = module.ShortName, Foreground = Brushes.White, FontWeight = FontWeight.Bold, FontSize = 20 }
                    : new Border { Width = 108, Height = 32, Background = Brushes.White, OpacityMask = mark };
            }
            card.Tag = _home.Wallpaper.ForGame(game);
            Grid.SetColumn(card, index % columns);
            Grid.SetRow(card, index / columns);
            index++;
        }
        GameCardsScroll.IsVisible = enabled.Count > 1;
        MoveSelection(false);
    }

    private void OnGameChanging(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
    {
        if (e.PropertyName != nameof(HomeViewModel.HomeGameIndex) || !MotionEnabled || !IsEffectivelyVisible) return;
        var size = TodayScroll.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        // 仅在清空旧数据前留一帧，切换结束即释放，不延迟实际的账号和数据切换。
        var scale = TopLevel.GetTopLevel(this)!.RenderScaling;
        var bitmap = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
        bitmap.Render(TodayScroll);
        ClearPrevious();
        PreviousToday.Source = bitmap;
    }

    private void OnCardLayoutChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty && sender is Button button && button.Classes.Contains("active"))
            MoveSelection(false);
    }

    private void ClearPrevious()
    {
        if (PreviousToday.Source is not RenderTargetBitmap old) return;
        PreviousToday.Source = null;
        old.Dispose();
    }

    // 账号或日常数据晚于转场到达时，从当前布局淡入，不重新播放背景。
    private void OnPanelVisible(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || sender is not Control { IsVisible: true, Opacity: 1 } panel
            || !MotionEnabled || GetValue(SceneProperty) is not (0 or 1)) return;
        void Fade(Control control)
        {
            control.Transitions = null;
            control.Opacity = 0;
            control.Transitions = [new DoubleTransition
            {
                Property = OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(165),
                Easing = new CubicEaseOut(),
            }];
            control.Opacity = 1;
        }
        Fade(panel);
        if (panel == DailyCards) Fade(DailyHeading);
    }

    private void MoveSelection(bool animate)
    {
        if (_home is null || !_cards.TryGetValue(_home.Runtime.Game, out var selected)) return;
        foreach (var card in _cards.Values) card.Classes.Set("active", card == selected);
        if (!animate) _selection.Transitions = null;
        else _selection.Transitions ??= [new DoubleTransition
        {
            Property = TranslateTransform.XProperty,
            Duration = TimeSpan.FromMilliseconds(180),
            Easing = new CubicEaseOut(),
        }, new DoubleTransition
        {
            Property = TranslateTransform.YProperty,
            Duration = TimeSpan.FromMilliseconds(180),
            Easing = new CubicEaseOut(),
        }];
        // 用布局实际落点，避免非整数缩放下按列宽反推坐标产生半个像素误差。
        _selection.X = selected.Bounds.X;
        _selection.Y = selected.Bounds.Y;
        if (GameCardsScroll.IsVisible && HomeGameCards.RowDefinitions.Count > 2) selected.BringIntoView();
    }

    private void SwitchScene(bool animate)
    {
        IdentityCard.Transitions = DailyCards.Transitions = DailyHeading.Transitions = null;
        MoveSelection(animate);
        var punish = PunishBackdrop.Classes.Contains("active");
        _start = GetValue(SceneProperty);
        if (_start is 0 or 1) _towardsPunish = punish;
        if (!animate) Transitions = null;
        else Transitions ??= [new DoubleTransition
        {
            Property = SceneProperty,
            Duration = TimeSpan.FromMilliseconds(SceneDuration),
        }];
        SetValue(SceneProperty, punish ? 1d : 0d);
        RenderScene(GetValue(SceneProperty));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SceneProperty) RenderScene(change.GetNewValue<double>());
    }

    private void RenderScene(double progress)
    {
        var width = ScenePanel.Bounds.Width;
        var height = ScenePanel.Bounds.Height;
        if (width <= 0 || height <= 0) return;
        static Matrix Scale(double factor) => Matrix.CreateScale(factor, factor);
        var smooth = (1 - Math.Cos(progress * Math.PI)) / 2;
        var t = _towardsPunish ? smooth : 1 - smooth;
        var target = _towardsPunish ? PunishBackdrop : WavesBackdrop;
        var previous = _towardsPunish ? WavesBackdrop : PunishBackdrop;
        var targetTransform = _towardsPunish ? _punish : _waves;
        var oldTransform = _towardsPunish ? _waves : _punish;
        target.ZIndex = 1;
        previous.ZIndex = 0;
        previous.Opacity = t == 1 ? 0 : 1;
        target.Opacity = t * t * (3 - 2 * t);
        var direction = _towardsPunish ? 1 : -1;
        oldTransform.Matrix = Scale(1 + 0.028 * t) * Matrix.CreateTranslation(-direction * width * 0.012 * t, 0);
        targetTransform.Matrix = Scale(1 + 0.045 * (1 - t)) * Matrix.CreateTranslation(direction * width * 0.019 * (1 - t), 0);
        // 壁纸沿当前进度折返，已换绑的前景从本次点击重新计时。
        var toPunish = PunishBackdrop.Classes.Contains("active");
        var distance = toPunish ? 1 - _start : _start;
        var elapsed = distance > 0 ? Math.Clamp(Math.Abs(progress - _start) / distance, 0, 1) * SceneDuration : SceneDuration;
        double Ease(double start, double duration)
        {
            var x = Math.Clamp((elapsed - start) / duration, 0, 1);
            return x * x * (3 - 2 * x);
        }

        PreviousToday.Opacity = 1 - Ease(0, 145);
        _exit.Y = -5 * (1 - PreviousToday.Opacity);
        if (PreviousToday.Opacity == 0) ClearPrevious();
        IdentityCard.Opacity = Ease(55, 165);
        DailyHeading.Opacity = DailyEmptyState.Opacity = DailyCards.Opacity = Ease(85, 195);
        _today.Y = 10 * (1 - DailyCards.Opacity);

        // 字标和状态沿背景的原始时间线折返，避免切回时闪出未入场的字标。
        elapsed = (_towardsPunish ? progress : 1 - progress) * SceneDuration;
        var outgoing = 1 - Ease(0, 115);
        var incoming = Ease(115, 145);
        var waves = _towardsPunish ? outgoing : incoming;
        var punish = _towardsPunish ? incoming : outgoing;
        WavesTitle.IsVisible = waves > 0;
        PunishTitle.IsVisible = punish > 0;
        WavesTitle.Opacity = waves;
        PunishTitle.Opacity = punish;
        _wavesTitle.Y = (_towardsPunish ? -12 : 12) * (1 - waves);
        _punishTitle.Y = (_towardsPunish ? 12 : -12) * (1 - punish);

        GameStatus.Opacity = outgoing + Ease(135, 140);
        _status.Y = (1 - GameStatus.Opacity) * (elapsed < 115 ? -6 : 6);
        var hold = (elapsed < 115) == (toPunish == _towardsPunish);
        if (_holdStatus && !hold)
        {
            InstallStatus.Text = InstallStatus.Tag as string;
            ServerStatus.Text = ServerStatus.Tag as string;
        }
        _holdStatus = hold;
    }

    // Tag 缓存最新绑定值，退场时保留原文；淡出后换字后仍响应异步安装检测。
    private void OnStatusChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_holdStatus && e.Property == TagProperty && sender is TextBlock text)
            text.Text = text.Tag as string;
    }

    private void OnDailyGridSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Avalonia.Controls.Primitives.UniformGrid grid)
            grid.Columns = e.NewSize.Width < 390 ? 2 : 3;
    }

    /// <summary>
    /// 打开账号切换弹窗(昵称旁的小切换钮):选择今日数据显示哪个本地登录的库街区账号。
    /// 确定后由 VM 持久化绑定并重新拉取数据。
    /// <para>
    /// <b>必须整体 try/catch</b>:<c>async void</c> 的异常无法被调用方捕获(按钮点击没有等待者),
    /// 会直接抛到 UI 线程;全局处理器(<see cref="GlobalExceptionLogger"/>)只记日志、不吞异常,
    /// 逃逸仍会终止进程 —— 对一颗昵称旁的按钮来说代价过大。弹窗显示失败(owner 不可见等)与构造失败都会走到这里。
    /// </para>
    /// </summary>
    private async void OnSwitchAccountClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not HomeViewModel vm)
        {
            return;
        }
        try
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            var revision = vm.GameRevision;
            var selected = await AccountSwitchWindow.ShowAsync(owner, vm);
            if (revision != vm.GameRevision || !ReferenceEquals(vm, DataContext)) return;
            if (selected is not null)
            {
                vm.ApplyAccountSelection(selected);
            }
            else
            {
                // 取消:把卡片上的临时选中态还原成持久化的绑定值
                vm.SyncAccountSelection();
            }
        }
        catch (Exception ex)
        {
            // 如实告知而不是静默:否则用户点了没反应会以为按钮坏了
            WeakReferenceMessenger.Default.Send(
                new ShowToastMessage(LanguageService.Format("Common.OperationFailedWith", ex.Message), isError: true));
        }
    }
}
