using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Services;
using McKuro.ViewModels;

namespace McKuro.Views;

public partial class HomeView : UserControl
{
    private const double WaveAmplitude = 0.14;
    private const double WaveRoll = 0.18;
    private readonly TranslateTransform _selection = new();
    private readonly TranslateTransform _wave = new();
    private readonly TranslateTransform _counter = new();
    private readonly TranslateTransform _wavesTitle = new();
    private readonly TranslateTransform _punishTitle = new();
    private readonly TranslateTransform _status = new();
    private bool _holdStatus;

    public HomeView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => TodayScroll.Classes.Set("compact", e.NewSize.Height < 540);
        IdentityCard.SizeChanged += (_, e) => IdentityCard.Classes.Set("narrow", e.NewSize.Width < 490);
        SelectionFrame.RenderTransform = _selection;
        WaveLayer.RenderTransform = _wave;
        PunishBackdrop.RenderTransform = _counter;
        WavesTitle.RenderTransform = _wavesTitle;
        PunishTitle.RenderTransform = _punishTitle;
        GameStatus.RenderTransform = _status;
        InstallStatus.PropertyChanged += OnStatusChanged;
        ServerStatus.PropertyChanged += OnStatusChanged;
        _wave.Changed += (_, _) =>
        {
            _counter.X = -_wave.X;
            _counter.Y = -_wave.Y;
            UpdateGameText();
        };
        PunishBackdrop.SizeChanged += (_, e) => ResizeWave(e.NewSize);
        HomeGameCards.SizeChanged += (_, _) => MoveSelection(animate: false);
        PunishBackdrop.Classes.CollectionChanged += (_, _) =>
        {
            var animate = IsLoaded && TopLevel.GetTopLevel(this) is Window window && window.Classes.Contains("motion");
            MoveSelection(animate);
            MoveWave(animate);
        };
    }

    private void MoveSelection(bool animate)
    {
        var target = PunishBackdrop.Classes.Contains("active") ? HomeGameCards.Bounds.Width / 2 : 0;
        Slide(_selection, target, animate, 240);
    }

    private void ResizeWave(Size size)
    {
        // 只在尺寸改变时构造浪沿，切换期间只平移裁切图形和高光，壁纸本身不移动。
        var a = size.Width * WaveAmplitude;
        var h = size.Height;
        var overscan = h * WaveRoll + 4;
        var wave = new StreamGeometry();
        using (var path = wave.Open())
        {
            path.BeginFigure(new Point(-a * 0.55, -overscan), true);
            path.CubicBezierTo(new Point(a, h * 0.08), new Point(a, h * 0.19), new Point(0, h * 0.34));
            path.CubicBezierTo(new Point(-a, h * 0.49), new Point(-a, h * 0.6), new Point(0, h * 0.73));
            path.CubicBezierTo(new Point(a, h * 0.86), new Point(a, h), new Point(-a * 0.55, h + overscan));
            path.LineTo(new Point(size.Width + a + 4, h + overscan));
            path.LineTo(new Point(size.Width + a + 4, -overscan));
            path.EndFigure(true);
        }
        WaveCrest.Data = wave;
        WaveLayer.Clip = wave;
        MoveWave(animate: false);
    }

    private void MoveWave(bool animate)
    {
        var size = PunishBackdrop.Bounds.Size;
        var punish = PunishBackdrop.Classes.Contains("active");
        Slide(_wave, size.Width * (punish ? -WaveAmplitude : 1 + WaveAmplitude), animate, 360);
        _wave.Y = size.Height * (punish ? -WaveRoll : WaveRoll);
        UpdateGameText();
    }

    private void UpdateGameText()
    {
        // 共享浪沿进度；反向切换时从当前帧折返，不叠加独立的动画或延时回调。
        var width = PunishBackdrop.Bounds.Width;
        if (width <= 0) return;
        var start = width * (1 + WaveAmplitude);
        var progress = Math.Clamp((start - _wave.X) / (start + width * WaveAmplitude), 0, 1);
        var waves = Math.Clamp(1 - progress / 0.58, 0, 1);
        var punish = Math.Clamp(1 - (1 - progress) / 0.58, 0, 1);
        WavesTitle.IsVisible = waves > 0;
        PunishTitle.IsVisible = punish > 0;
        WavesTitle.Opacity = waves;
        PunishTitle.Opacity = punish;
        _wavesTitle.X = -24 * (1 - waves);
        _punishTitle.X = 24 * (1 - punish);

        var incoming = PunishBackdrop.Classes.Contains("active") ? progress : 1 - progress;
        GameStatus.Opacity = Math.Clamp((Math.Abs(incoming - 0.5) - 0.06) / 0.44, 0, 1);
        _status.Y = (1 - GameStatus.Opacity) * (incoming < 0.5 ? -6 : 6);
        if (_holdStatus && incoming >= 0.5)
        {
            InstallStatus.Text = InstallStatus.Tag as string;
            ServerStatus.Text = ServerStatus.Tag as string;
        }
        _holdStatus = incoming < 0.5;
    }

    // Tag 缓存最新绑定值，退场时保留原文；过半换字后仍响应异步安装检测。
    private void OnStatusChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_holdStatus && e.Property == TagProperty && sender is TextBlock text)
            text.Text = text.Tag as string;
    }

    private static void Slide(TranslateTransform transform, double target, bool animate, int duration)
    {
        if (!animate) transform.Transitions = null;
        else if (transform.Transitions is null)
        {
            DoubleTransition Axis(AvaloniaProperty property) => new()
            {
                Property = property,
                Duration = TimeSpan.FromMilliseconds(duration),
                Easing = new SineEaseInOut(),
            };
            transform.Transitions = [Axis(TranslateTransform.XProperty), Axis(TranslateTransform.YProperty)];
        }
        transform.X = target;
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
            var selected = await AccountSwitchWindow.ShowAsync(owner, vm);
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
                new ShowToastMessage(LanguageService.Format("Common.OperationFailedWith", ex.Message)));
        }
    }
}
