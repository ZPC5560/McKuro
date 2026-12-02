using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Threading;
using McKuro.Core.Models.Gacha;

namespace McKuro.Controls;

/// <summary>
/// 每日抽数平滑面积图(参考调用趋势图):Catmull-Rom 平滑曲线 + 渐变填充,
/// 左侧整数单位刻度(0/3/6/9…自适应),横向网格线,底部稀疏日期标签。
/// 鼠标悬停显示日期/卡池/抽数悬浮卡。自绘实现(AOT 安全,不依赖图表库)。
/// </summary>
public sealed class TimeLineChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<int>?> ValuesProperty =
        AvaloniaProperty.Register<TimeLineChart, IReadOnlyList<int>?>(nameof(Values));

    public static readonly StyledProperty<IReadOnlyList<string>?> LabelsProperty =
        AvaloniaProperty.Register<TimeLineChart, IReadOnlyList<string>?>(nameof(Labels));

    /// <summary>悬浮提示文案(每点一个,多行用 '\n' 分隔;为空时按日期+抽数兜底)。</summary>
    public static readonly StyledProperty<IReadOnlyList<string>?> TipsProperty =
        AvaloniaProperty.Register<TimeLineChart, IReadOnlyList<string>?>(nameof(Tips));

    /// <summary>每日抽数(旧→新)。</summary>
    public IReadOnlyList<int>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>日期标签(如 "05-29",与 Values 一一对应;为空时不画日期)。</summary>
    public IReadOnlyList<string>? Labels
    {
        get => GetValue(LabelsProperty);
        set => SetValue(LabelsProperty, value);
    }

    /// <summary>悬浮提示文案(与 Values 一一对应,多行用 '\n' 分隔)。</summary>
    public IReadOnlyList<string>? Tips
    {
        get => GetValue(TipsProperty);
        set => SetValue(TipsProperty, value);
    }

    /// <summary>把某日抽数格式化为悬浮文案:第一行日期,之后每行一个卡池,多卡池时末尾汇总。</summary>
    public static string BuildTip(DailyPull day)
    {
        var sb = new StringBuilder();
        sb.Append(day.Date.ToString("yyyy-MM-dd"));
        if (day.Pools.Count == 0)
        {
            sb.Append('\n').Append(McKuro.Services.LanguageService.Format("Gacha.DayTotal", day.Count));
        }
        else
        {
            foreach (var p in day.Pools)
            {
                sb.Append('\n').Append(p.PoolName).Append(" ×").Append(p.Count);
            }
            if (day.Pools.Count > 1)
            {
                sb.Append('\n').Append(McKuro.Services.LanguageService.Format("Gacha.DayTotal", day.Count));
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// 主题配色快照(浅色/深色各预缓存一份静态实例,渲染期按 <see cref="StyledElement.ActualThemeVariant"/>
    /// 直接复用,避免每帧新建画刷与画笔)。
    /// <para>
    /// 成员一律用 <b>immutable</b> 变体(<see cref="Immutable.ImmutableSolidColorBrush"/> /
    /// <see cref="Immutable.ImmutableLinearGradientBrush"/> / <see cref="Immutable.ImmutablePen"/>):
    /// 可变画刷是 <see cref="AvaloniaObject"/>,读取 <c>Color</c> 等属性要过 Dispatcher 线程校验,
    /// 而这两份 palette 是 <b>静态</b>实例 —— 谁先碰到就绑定谁的线程,之后别的线程再读就抛
    /// "The calling thread cannot access this object"。immutable 变体不带 affine/线程状态,
    /// 任何线程读都安全(渲染期本来也只读不写,行为完全等价)。
    /// </para>
    /// </summary>
    public sealed class ChartPalette
    {
        public required IBrush CurveBrush { get; init; }
        public required IBrush GridBrush { get; init; }
        public required IBrush AxisTextBrush { get; init; }
        public required IBrush AxisDateBrush { get; init; }
        public required IBrush EmptyBrush { get; init; }
        public required IBrush FillBrush { get; init; }
        public required IBrush HoverDotFillBrush { get; init; }
        public required IBrush TipBgBrush { get; init; }
        public required IPen GridPen { get; init; }
        public required IPen AxisPen { get; init; }
        public required IPen CurvePen { get; init; }
        public required IPen HoverDotPen { get; init; }

        // 纯值快照:单测在并行线程里断言配色时只能读这些,不能读 IBrush/IPen 的属性
        // (可变画刷是 AvaloniaObject,跨线程读 Color/GradientStops 会抛线程亲和性异常)。
        public required Color CurveColor { get; init; }
        public required Color GridColor { get; init; }
        public required Color AxisTextColor { get; init; }
        public required Color AxisDateColor { get; init; }
        public required Color EmptyColor { get; init; }

        public required IReadOnlyList<Color> FillStopColors { get; init; }
        public required IBrush GridPenBrush { get; init; }
        public required IBrush AxisPenBrush { get; init; }
        public required IBrush CurvePenBrush { get; init; }
        public required IBrush HoverDotPenBrush { get; init; }
    }

    // ---- 配色:浅色保持既有精确色值(零视觉回归),深色对齐 App.axaml 语义色板 ----
    private static readonly ChartPalette LightPalette = CreateLightPalette();
    private static readonly ChartPalette DarkPalette = CreateDarkPalette();

    private static ChartPalette CreateLightPalette()
    {
        var curveColor = Color.Parse("#1677FF");
        var gridColor = Color.Parse("#E5E6EB");
        var axisTextColor = Color.Parse("#86909C");
        var axisDateColor = Color.Parse("#C9CDD4");
        var emptyColor = Color.Parse("#C9CDD4");

        var curve = new ImmutableSolidColorBrush(curveColor);
        var grid = new ImmutableSolidColorBrush(gridColor);
        var axisText = new ImmutableSolidColorBrush(axisTextColor);
        var axisDate = new ImmutableSolidColorBrush(axisDateColor);
        var empty = new ImmutableSolidColorBrush(emptyColor);
        var fill = Gradient(
            Color.Parse("#661677FF"), Color.Parse("#051677FF"));
        var tipBg = new ImmutableSolidColorBrush(Color.FromArgb(235, 24, 30, 42));
        return new ChartPalette
        {
            CurveBrush = curve,
            GridBrush = grid,
            AxisTextBrush = axisText,
            AxisDateBrush = axisDate,
            EmptyBrush = empty,
            FillBrush = fill,
            // 悬停点填充必须是纯白(浅色主题),深色主题用近黑底以免糊在图线上
            HoverDotFillBrush = new ImmutableSolidColorBrush(Colors.White),
            TipBgBrush = tipBg,
            GridPen = new ImmutablePen(grid, 1),
            AxisPen = new ImmutablePen(axisText, 1),
            CurvePen = new ImmutablePen(curve, 2),
            HoverDotPen = new ImmutablePen(curve, 2),
            CurveColor = curveColor,
            GridColor = gridColor,
            AxisTextColor = axisTextColor,
            AxisDateColor = axisDateColor,
            EmptyColor = emptyColor,
            FillStopColors = [Color.Parse("#661677FF"), Color.Parse("#051677FF")],
            GridPenBrush = grid,
            AxisPenBrush = axisText,
            CurvePenBrush = curve,
            HoverDotPenBrush = curve,
        };
    }

    private static ChartPalette CreateDarkPalette()
    {
        // 对齐 App.axaml Dark 语义色板:
        // McKuroAccent/SemiColorPrimary=#5A8DEE, McKuroNavDivider=#26FFFFFF,
        // McKuroInputStroke=#4DFFFFFF, SemiColorText2=#99FFFFFF, SemiColorBg2=#94141D32
        var curveColor = Color.Parse("#5A8DEE");
        var gridColor = Color.Parse("#26FFFFFF");
        var axisLineColor = Color.Parse("#4DFFFFFF");
        var axisTextColor = Color.Parse("#99FFFFFF");
        var axisDateColor = Color.Parse("#80FFFFFF");
        var emptyColor = Color.Parse("#73FFFFFF");

        var curve = new ImmutableSolidColorBrush(curveColor);
        var grid = new ImmutableSolidColorBrush(gridColor);
        var axisLine = new ImmutableSolidColorBrush(axisLineColor);
        var axisText = new ImmutableSolidColorBrush(axisTextColor);
        var axisDate = new ImmutableSolidColorBrush(axisDateColor);
        var empty = new ImmutableSolidColorBrush(emptyColor);
        var fill = Gradient(
            Color.Parse("#665A8DEE"), Color.Parse("#055A8DEE"));
        var hoverDotFill = new ImmutableSolidColorBrush(Color.Parse("#FF141D32"));
        var tipBg = new ImmutableSolidColorBrush(Color.FromArgb(242, 35, 48, 74));
        return new ChartPalette
        {
            CurveBrush = curve,
            GridBrush = grid,
            AxisTextBrush = axisText,
            AxisDateBrush = axisDate,
            EmptyBrush = empty,
            FillBrush = fill,
            HoverDotFillBrush = hoverDotFill,
            TipBgBrush = tipBg,
            GridPen = new ImmutablePen(grid, 1),
            AxisPen = new ImmutablePen(axisLine, 1),
            CurvePen = new ImmutablePen(curve, 2),
            HoverDotPen = new ImmutablePen(curve, 2),
            CurveColor = curveColor,
            GridColor = gridColor,
            AxisTextColor = axisTextColor,
            AxisDateColor = axisDateColor,
            EmptyColor = emptyColor,
            FillStopColors = [Color.Parse("#665A8DEE"), Color.Parse("#055A8DEE")], // Dark
            GridPenBrush = grid,
            AxisPenBrush = axisText,
            CurvePenBrush = curve,
            HoverDotPenBrush = curve,
        };
    }

    /// <summary>上→下的两段渐变填充(与先前 <see cref="LinearGradientBrush"/> 的相对坐标一致)。</summary>
    private static ImmutableLinearGradientBrush Gradient(Color top, Color bottom)
        => new(
            [new ImmutableGradientStop(0, top), new ImmutableGradientStop(1, bottom)],
            startPoint: new RelativePoint(0, 0, RelativeUnit.Relative),
            endPoint: new RelativePoint(0, 1, RelativeUnit.Relative));

    /// <summary>按主题变体返回静态预缓存配色(Dark 返回深色系,其余回退浅色系)。</summary>
    public static ChartPalette ResolvePalette(ThemeVariant? variant)
        => variant == ThemeVariant.Dark ? DarkPalette : LightPalette;

    private static readonly int[] NiceSteps =
        [1, 2, 3, 5, 6, 8, 10, 15, 20, 25, 30, 40, 50, 60, 80, 100, 125, 150, 200, 250, 300, 400, 500, 600, 800, 1000];

    /// <summary>
    /// 生成纵轴整数刻度(0 起步,上限 ≥ max,间隔取"整"数):如 13 → 0/3/6/9/12/15。
    /// 最多 6 个刻度;max ≤ 0 时返回 0/1/2/3(空数据也保持刻度可见)。
    /// </summary>
    public static IReadOnlyList<int> NiceTicks(int max)
    {
        if (max <= 0)
        {
            return [0, 1, 2, 3];
        }
        var rough = Math.Max(1, (int)Math.Ceiling(max / 5.0));
        var scale = 1;
        while (rough > 1000)
        {
            rough = (int)Math.Ceiling(rough / 10.0);
            scale *= 10;
        }
        var step = NiceSteps[0];
        foreach (var s in NiceSteps)
        {
            if (s >= rough)
            {
                step = s;
                break;
            }
        }
        step *= scale;
        var top = (int)Math.Ceiling(max / (double)step) * step;
        var ticks = new List<int>();
        for (var v = 0; v <= top; v += step)
        {
            ticks.Add(v);
        }
        return ticks;
    }

    static TimeLineChart()
    {
        AffectsRender<TimeLineChart>(ValuesProperty, LabelsProperty, TipsProperty);
        ClipToBoundsProperty.OverrideDefaultValue<TimeLineChart>(true);
        ValuesProperty.Changed.AddClassHandler<TimeLineChart>((o, _) => o.OnDataChanged());
        LabelsProperty.Changed.AddClassHandler<TimeLineChart>((o, _) => o.OnDataChanged());
        TipsProperty.Changed.AddClassHandler<TimeLineChart>((o, _) => o.OnDataChanged());
    }

    public TimeLineChart()
    {
        // 自身事件订阅(不挂到外部对象,无泄漏):切主题时立刻作废旧色值的 FormattedText 缓存并重绘。
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
    }

    // 当前订阅的三个集合(同 SpeedTrendChart:具名处理器 + 换集合时退订)。
    // 集合属于常驻的 GachaViewModel,每次进入抽卡页都会新建视图和图表:
    // 旧写法每次设置数据源都追加匿名处理器且从不移除,旧图表全部被集合钉住无法回收。
    private INotifyCollectionChanged? _observedValues;
    private INotifyCollectionChanged? _observedLabels;
    private INotifyCollectionChanged? _observedTips;
    private bool _attached;

    private void OnDataChanged()
    {
        if (_attached)
        {
            ResubscribeAll();
        }
        _hoverIndex = -1;
        Dispatcher.UIThread.Post(InvalidateVisual);
    }

    /// <summary>按当前属性值重订阅(实例未变则不动,避免叠加处理器)。</summary>
    private void ResubscribeAll()
    {
        Resubscribe(ref _observedValues, Values);
        Resubscribe(ref _observedLabels, Labels);
        Resubscribe(ref _observedTips, Tips);
    }

    private void UnsubscribeAll()
    {
        Resubscribe(ref _observedValues, null);
        Resubscribe(ref _observedLabels, null);
        Resubscribe(ref _observedTips, null);
    }

    private void Resubscribe(ref INotifyCollectionChanged? observed, IEnumerable? collection)
    {
        var next = collection as INotifyCollectionChanged;
        if (ReferenceEquals(observed, next))
        {
            return;
        }
        if (observed is not null)
        {
            observed.CollectionChanged -= OnCollectionChanged;
        }
        observed = next;
        if (observed is not null)
        {
            observed.CollectionChanged += OnCollectionChanged;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => Dispatcher.UIThread.Post(InvalidateVisual);

    /// <summary>挂上视觉树才订阅:视图被丢弃(离开抽卡页)时退订,常驻 ViewModel 的集合不再引用本控件。</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        ResubscribeAll();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        UnsubscribeAll();
    }

    private static readonly Typeface LabelTypeface = new(FontFamily.Default);

    // SemiBold(600) 在 Inter/系统 CJK 字体面无对应字面,会走合成字形路径——
    // 正是 NativeAOT 启动崩溃(use-after-free)的同款诱因,axaml 侧已全量改 Bold,
    // 代码侧 Typeface 同样必须用 Bold(700 直接匹配无合成)。
    private static readonly Typeface BoldTypeface = new(
        FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    // 文本形状化(FormattedText)缓存:悬浮重绘只随 _hoverIndex 变化,
    // 刻度/日期标签文本不变,复用可免每帧 ~10 次文本 shaping。
    // 主题切换时必须清空(FormattedText 烘焙了画刷引用),避免深浅主题混用旧色字。
    private readonly Dictionary<int, FormattedText> _tickTexts = new();
    private readonly Dictionary<string, FormattedText> _dateTexts = new(StringComparer.Ordinal);
    private FormattedText? _emptyText;
    private bool? _cachedThemeIsDark;
    private readonly List<Point> _points = new();

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ClearTextCaches();
        InvalidateVisual();
    }

    private void ClearTextCaches()
    {
        _tickTexts.Clear();
        _dateTexts.Clear();
        _emptyText = null;
        _cachedThemeIsDark = null;
    }

    /// <summary>
    /// 安全夹取:<paramref name="max"/> 小于 <paramref name="min"/> 时退化为 <paramref name="min"/>。
    /// </summary>
    /// <remarks>
    /// <see cref="Math.Clamp(double,double,double)"/> 在 max &lt; min 时抛 <see cref="ArgumentException"/>,
    /// 而自绘控件的 Render 抛异常 = 进程直接终止(Avalonia 不兜底)。
    /// 本控件在布局瞬态里会拿到极小高度(实测 9px:被压扁的那一帧
    /// height - label.Height - 1 = -6.3),此时"把标签夹进可视区"这件事本身没有意义,
    /// 退化到上边界即可,绝不能让它抛出去。
    /// </remarks>
    public static double SafeClamp(double value, double min, double max)
        => Math.Clamp(value, min, Math.Max(min, max));

    private static FormattedText Text(string text, double fontSize, IBrush brush, bool bold = false)
    {
        return new FormattedText(
            text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            bold ? BoldTypeface : LabelTypeface, fontSize, brush);
    }

    // ---- 悬浮提示状态 ----
    private static readonly IBrush TipTextBrush = Brushes.White;
    private int _hoverIndex = -1;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var idx = IndexAt(e.GetPosition(this).X);
        if (idx != _hoverIndex)
        {
            _hoverIndex = idx;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            InvalidateVisual();
        }
    }

    /// <summary>按 X 坐标找最近的数据点索引(不在绘图区内返回 -1)。</summary>
    private int IndexAt(double px)
    {
        var values = Values;
        if (values is null || values.Count == 0 || px < 30 || px > Bounds.Width - 4)
        {
            return -1;
        }
        var n = values.Count;
        if (n == 1)
        {
            return 0;
        }
        var plotWidth = Math.Max(1, Bounds.Width - 36 - 8);
        var idx = (int)Math.Round((px - 36) / (plotWidth / (n - 1)));
        return idx >= 0 && idx < n ? idx : -1;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 2 || height <= 2)
        {
            return;
        }

        // 主题配色与文本缓存同步:切主题后若尚未经由事件清过缓存,这里兜底失效,避免混用旧色字
        var variant = ActualThemeVariant;
        var isDark = variant == ThemeVariant.Dark;
        if (_cachedThemeIsDark != isDark)
        {
            ClearTextCaches();
            _cachedThemeIsDark = isDark;
        }
        var palette = ResolvePalette(variant);

        // 布局:左侧单位刻度栏 + 绘图区,底部日期带
        const double axisLeft = 36;
        const double plotTop = 12;
        const double dateBand = 30;
        var plotBottom = Math.Max(plotTop + 10, height - dateBand);
        var plotWidth = Math.Max(1, width - axisLeft - 8);
        var plotHeight = plotBottom - plotTop;

        var values = Values;
        if (values is null || values.Count == 0)
        {
            var empty = _emptyText ??= Text(McKuro.Services.LanguageService.Format("Gacha.ChartEmpty"), 12, palette.EmptyBrush);
            context.DrawText(empty, new Point((width - empty.Width) / 2, (height - empty.Height) / 2));
            return;
        }

        // 纵轴刻度(整数值)
        var max = 0;
        foreach (var v in values)
        {
            if (v > max)
            {
                max = v;
            }
        }
        var ticks = NiceTicks(max);
        var ceil = ticks[^1];

        double YFor(int v) => plotBottom - v / (double)ceil * plotHeight;

        // 网格线 + 左侧单位刻度
        foreach (var tick in ticks)
        {
            var y = YFor(tick);
            context.DrawLine(palette.GridPen, new Point(axisLeft, y), new Point(width - 8, y));
            if (!_tickTexts.TryGetValue(tick, out var label))
            {
                label = Text(tick.ToString(CultureInfo.InvariantCulture), 10, palette.AxisTextBrush);
                _tickTexts[tick] = label;
            }
            var ly = SafeClamp(y - label.Height / 2, 1, height - label.Height - 1);
            context.DrawText(label, new Point(axisLeft - 6 - label.Width, ly));
        }
        // 底部轴线稍深
        context.DrawLine(palette.AxisPen, new Point(axisLeft, plotBottom), new Point(width - 8, plotBottom));

        // 数据点(像素坐标,复用列表避免每帧分配)
        var n = values.Count;
        var points = _points;
        points.Clear();
        points.EnsureCapacity(n);
        for (var i = 0; i < n; i++)
        {
            var x = n == 1 ? axisLeft + plotWidth / 2 : axisLeft + i * (plotWidth / (n - 1));
            var y = YFor(Math.Clamp(values[i], 0, ceil));
            points.Add(new Point(x, y));
        }

        if (n == 1)
        {
            context.DrawEllipse(palette.CurveBrush, null, points[0], 3, 3);
            return;
        }

        // 平滑曲线(Catmull-Rom → 三次贝塞尔;控制点 Y 限幅防止过冲出界)
        void SmoothFigure(StreamGeometryContext ctx, bool closeToBottom)
        {
            ctx.BeginFigure(points[0], closeToBottom);
            for (var i = 0; i < n - 1; i++)
            {
                var p0 = points[Math.Max(i - 1, 0)];
                var p1 = points[i];
                var p2 = points[i + 1];
                var p3 = points[Math.Min(i + 2, n - 1)];
                var c1x = p1.X + (p2.X - p0.X) / 6;
                var c2x = p2.X - (p3.X - p1.X) / 6;
                var c1y = Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6, plotTop, plotBottom);
                var c2y = Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6, plotTop, plotBottom);
                ctx.CubicBezierTo(new Point(c1x, c1y), new Point(c2x, c2y), p2);
            }
            if (closeToBottom)
            {
                ctx.LineTo(new Point(points[^1].X, plotBottom));
                ctx.LineTo(new Point(points[0].X, plotBottom));
                ctx.EndFigure(true);
            }
            else
            {
                ctx.EndFigure(false);
            }
        }

        var fill = new StreamGeometry();
        using (var g = fill.Open())
        {
            SmoothFigure(g, true);
        }
        context.DrawGeometry(palette.FillBrush, null, fill);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            SmoothFigure(g, false);
        }
        context.DrawGeometry(null, palette.CurvePen, line);

        // 底部稀疏日期(最多 6 个,避免拥挤重叠)
        if (Labels is not null && Labels.Count > 0)
        {
            var step = Math.Max(1, (int)Math.Ceiling(n / 6.0));
            for (var i = 0; i < n; i += step)
            {
                var key = Labels[Math.Min(i, Labels.Count - 1)] ?? "";
                if (!_dateTexts.TryGetValue(key, out var label))
                {
                    label = Text(key, 10, palette.AxisDateBrush);
                    _dateTexts[key] = label;
                }
                var x = SafeClamp(points[i].X - label.Width / 2, 0, width - label.Width);
                context.DrawText(label, new Point(x, plotBottom + 8));
            }
        }

        // 悬浮提示:标记点 + 日期/卡池/抽数卡片
        if (_hoverIndex >= 0 && _hoverIndex < n)
        {
            var pt = points[_hoverIndex];
            context.DrawEllipse(palette.HoverDotFillBrush, palette.HoverDotPen, pt, 4.5, 4.5);

            var tip = Tips is not null && _hoverIndex < Tips.Count
                ? Tips[_hoverIndex]
                : (Labels is not null && _hoverIndex < Labels.Count
                    ? Labels[_hoverIndex] + "\n" + McKuro.Services.LanguageService.Format("Gacha.PityCount", values[_hoverIndex])
                    : null);
            if (tip is not null)
            {
                var parts = tip.Split('\n');
                var texts = new List<FormattedText>(parts.Length);
                double maxW = 0, totalH = 0;
                for (var li = 0; li < parts.Length; li++)
                {
                    var t = Text(parts[li], 11, TipTextBrush, bold: li == 0);
                    texts.Add(t);
                    maxW = Math.Max(maxW, t.Width);
                    totalH += t.Height + 3;
                }
                totalH -= 3;
                var boxW = maxW + 24;
                var boxH = totalH + 14;
                var bx = SafeClamp(pt.X - boxW / 2, 6, width - boxW - 6);
                var by = pt.Y - boxH - 12;
                if (by < 6)
                {
                    by = pt.Y + 12;
                    if (by > height - boxH - 6)
                    {
                        by = Math.Max(6, height - boxH - 6);
                    }
                }
                context.FillRectangle(palette.TipBgBrush, new Rect(bx, by, boxW, boxH), 6f);
                var ty = by + 7;
                foreach (var t in texts)
                {
                    context.DrawText(t, new Point(bx + 12, ty));
                    ty += t.Height + 3;
                }
            }
        }
    }
}
