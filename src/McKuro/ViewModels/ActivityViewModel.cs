using System.Collections.ObjectModel;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.Wiki;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Notification;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.Wiki;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>甘特图活动条目(当前版本活动,过期已剔除)。</summary>
public sealed partial class ActivityGanttItem : ObservableObject
{
    // 只去掉开头的版本标签，保留活动名里的括号和没有副标题的名称。
    internal static string DisplayTitle(string title)
    {
        var text = title.AsSpan().TrimStart();
        if (text.IsEmpty || text[0] is not ('【' or '[')) return title;
        var end = text.IndexOf(text[0] == '【' ? '】' : ']');
        if (end < 2) return title;
        var name = text[(end + 1)..].Trim();
        return name.IsEmpty ? title : name.ToString();
    }

    public required string Title { get; init; }
    /// <summary>活动唯一 Key(标题+起止时间,临期忽略提醒的持久化标识)。</summary>
    public required string Key { get; init; }
    public required string TimeRangeText { get; init; }  // MM-dd ~ MM-dd
    public required DateTime Start { get; init; }
    public required DateTime End { get; init; }
    /// <summary>甘特条左缘(px,相对时间轴左端)。</summary>
    public required double BarLeftPx { get; init; }
    /// <summary>甘特条宽(px)。</summary>
    public required double BarWidthPx { get; init; }
    /// <summary>已完成段宽(px,实色部分,右缘=今日线;0 = 尚未开始)。</summary>
    public required double DoneWidthPx { get; init; }
    /// <summary>未进行段左缘(px,= 今日线位置)。</summary>
    public required double RemainLeftPx { get; init; }
    /// <summary>未进行段宽(px)。</summary>
    public required double RemainWidthPx { get; init; }
    /// <summary>行背景轨宽(px = 时间轴宽)。</summary>
    public required double RowWidthPx { get; init; }
    /// <summary>进度文本左缘(px,条右端内侧)。</summary>
    public required double LabelLeftPx { get; init; }
    /// <summary>是否渲染已完成段(now 尚未越过开始时刻的活动无此段)。</summary>
    public required bool HasDone { get; init; }
    /// <summary>是否渲染未进行段(now 未越过结束时刻的活动无此段)。</summary>
    public required bool HasRemain { get; init; }
    /// <summary>是否正在进行(未结束)。</summary>
    public required bool IsOngoing { get; init; }
    /// <summary>活动主色(从活动图取色;失败回退主题色)。</summary>
    public required Avalonia.Media.IBrush BarBrush { get; init; }
    /// <summary>当前进度(0-100):now 在 [Start,End] 区间的位置;未开始=0,已结束=100。</summary>
    public required double ProgressPercent { get; init; }
    /// <summary>活动图 URL(甘特图左列 logo)。</summary>
    public string? ImageUrl { get; init; }
    /// <summary>是否临期(距结束 ≤3 天,进行中);临期且未忽略时标题标红提醒。</summary>
    public required bool IsExpiringSoon { get; init; }
    /// <summary>只有鸣潮活动接入了后台提醒和忽略名单。</summary>
    public bool CanIgnore { get; init; }
    /// <summary>临期标题文本(标题 + 剩余时间,标红显示;非临期与 Title 相同)。</summary>
    public required string AlertTitle { get; init; }

    /// <summary>用户是否已忽略该活动的临期提醒(点击忽略/取消忽略切换,持久化到设置)。</summary>
    [ObservableProperty]
    private bool _isIgnored;

    /// <summary>标题是否标红(临期且未忽略)。</summary>
    public bool IsAlertVisible => IsExpiringSoon && !IsIgnored;

    /// <summary>忽略按钮文本(忽略 ↔ 取消忽略)。</summary>
    public string IgnoreButtonText => LanguageService.Format(IsIgnored ? "Activity.Unignore" : "Activity.Ignore");

    partial void OnIsIgnoredChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAlertVisible));
        OnPropertyChanged(nameof(IgnoreButtonText));
    }
}

/// <summary>甘特图时间轴日期刻度(均匀分布,保证任意滚动位置都有日期参照)。</summary>
public sealed class GanttTick
{
    /// <summary>刻度左缘(px,相对时间轴左端)。</summary>
    public required double LeftPx { get; init; }

    /// <summary>刻度文本(MM-dd)。</summary>
    public required string Text { get; init; }
}

/// <summary>
/// 换取活动(卡池)条目,带倒计时。
/// <para>
/// 卡池<b>不参与</b>临期提醒,所以这里没有"临期/已忽略/忽略按钮"之类状态:
/// 卡池到期只是例行轮换,提醒它对用户是噪音(历史上它还制造过"忽略了活动照样弹"的 bug)。
/// </para>
/// </summary>
public sealed class ActivityPoolItem
{
    public required string Name { get; init; }
    public required string Category { get; init; }
    public required string CountdownText { get; init; } // 剩余时间
    public required string TimeRangeText { get; init; }
    public required DateTime End { get; init; }
    public string? ImageUrl { get; init; }
    public string Description { get; init; } = "";
    /// <summary>个人周期挑战完成度文本（如 450 / 600），非空时在卡片显著位置展示。</summary>
    public string ProgressText { get; init; } = "";
    public bool HasProgress => ProgressText.Length > 0;
    public bool IsPunish { get; init; }
    /// <summary>所有内容图；只有鸣潮的首图、后续图分别代表 5★、4★。</summary>
    public List<string> Images { get; init; } = [];
    public IEnumerable<string> ExtraImages => Images.Skip(1);
    public bool HasExtraImages => Images.Count > 1;
    public bool HasFourStar => !IsPunish && HasExtraImages;
    public List<string> FourStarImages => HasFourStar ? ExtraImages.ToList() : [];
}

/// <summary>
/// 活动页:库街区版本活动甘特图、鸣潮换取活动或战双研发池与周期挑战。
/// </summary>
public sealed partial class ActivityViewModel : ViewModelBase, IGamePage
{
    void IGamePage.ApplyGlobalGame(KuroGame game) => ApplyGlobalGame(game.IsPunish());

    private bool _pageActive;
    private CancellationTokenSource? _pending;

    public bool IsPunishSelected { get; private set; }
    public string PoolTitle => LanguageService.Get(IsPunishSelected ? "Activity.Punish.PoolTitle" : "Activity.PoolTitle");
    public string PoolDescription => LanguageService.Get(IsPunishSelected ? "Activity.Punish.ServerTime" : "Activity.PoolDesc");

    public override void SetPageActive(bool active)
    {
        _pageActive = active;
        if (!active)
        {
            // 离开页面取消在途请求，防止迟到的响应在后台覆盖数据。
            var p = _pending;
            _pending = null;
            if (p is not null || IsPunishSelected) _hasLoadedOnce = false;
            p?.Cancel();
            IsBusy = false;
            return;
        }
        ApplyGlobalGame(GlobalGameIndex == 1);
        if (_pending is null && IsBusy) IsBusy = false;
    }

    internal void ApplyGlobalGame(bool punish)
    {
        if (IsPunishSelected == punish) return;
        IsPunishSelected = punish;
        _hasLoadedOnce = false;
        var previous = _pending;
        _pending = null;
        previous?.Cancel();
        IsBusy = false;
        StatusText = "";
        HasData = false;
        VersionActivities.Clear();
        PoolActivities.Clear();
        WeeklyActivities.Clear();
        PunishProgressItems.Clear();
        OnPropertyChanged(nameof(HasPunishProgress));
        PunishProgressHint = "";
        GanttTicks.Clear();
        GanttLoadedOnDate = null;
        GanttDataReady = false;
        OnPropertyChanged(nameof(GanttDataReady));
        OnPropertyChanged(nameof(IsPunishSelected));
        OnPropertyChanged(nameof(PoolTitle));
        OnPropertyChanged(nameof(PoolDescription));
        // 仅在活动页当前可见时立即拉数据；隐藏页切页时再拉，避免后台做无意义网络请求。
        if (_pageActive) _ = RefreshCommand.ExecuteAsync(null);
    }

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasData;

    /// <summary>版本活动(甘特图,过期剔除)。</summary>
    public ObservableCollection<ActivityGanttItem> VersionActivities { get; } = [];

    /// <summary>换取活动(卡池,带倒计时)。</summary>
    public ObservableCollection<ActivityPoolItem> PoolActivities { get; } = [];

    /// <summary>战双周期挑战和当期纷争战区（Wiki 档期）。</summary>
    public ObservableCollection<ActivityPoolItem> WeeklyActivities { get; } = [];

    /// <summary>战双已登录指挥官的个人周期挑战进度（来自小组件 bossData）。</summary>
    public ObservableCollection<ActivityPoolItem> PunishProgressItems { get; } = [];
    public bool HasPunishProgress => PunishProgressItems.Count > 0;

    [ObservableProperty]
    private string _punishProgressHint = "";

    /// <summary>甘特图时间轴窗口(活动范围 + 固定右侧前瞻;视口初始滚动到"今天"居中)。</summary>
    public DateTime GanttStart { get; private set; }
    public DateTime GanttEnd { get; private set; }
    /// <summary>今天日期标签(如 今天 08-16)。</summary>
    public string GanttTodayLabel { get; private set; } = "";

    /// <summary>时间轴区域宽度(px;40px/天,最低 720 —— 内容宽于视口才能横向滚动回看历史)。</summary>
    public double GanttTimelineWidth { get; private set; }

    /// <summary>今日线在时间轴内的横向偏移(px;视图用于初始滚动居中)。</summary>
    public double GanttTodayOffsetPx { get; private set; }

    /// <summary>今日线 X 坐标(px;线宽 2,故减 1 居中于分界)。</summary>
    public double TodayLineX { get; private set; }

    /// <summary>甘特条区总高(px;行数×48−8,供今日线贯穿全部行)。</summary>
    public double RowsHeightPx { get; private set; }

    /// <summary>时间轴日期刻度(约 8 个均匀分布)。</summary>
    public ObservableCollection<GanttTick> GanttTicks { get; } = [];

    /// <summary>甘特数据就绪(视图创建晚于数据加载时可立即居中)。</summary>
    public bool GanttDataReady { get; private set; }

    /// <summary>甘特数据加载日期(视图挂载时跨天则自动刷新,避免"今天"位置过期)。</summary>
    public DateTime? GanttLoadedOnDate { get; private set; }

    /// <summary>甘特数据就绪(视图订阅后把视口滚动到今天居中)。</summary>
    public event Action? GanttLoaded;

    /// <summary>时间轴横向比例(px/天;28px/天时默认视口约 ±14 天)。
    /// 与最小时间轴宽 720 配合:活动范围很短时按 720/天数 反推放大。</summary>
    public const double PxPerDay = 28;

    /// <summary>时间轴最小宽度(px;窄于视口时无法拖动回看历史)。</summary>
    private const double MinTimelineWidth = 720;

    /// <summary>
    /// 时间轴右侧固定前瞻(天):只留这么多"未来",不镜像整段历史。
    /// 镜像补白会把时间轴拉长约一倍(全是空白未来),这是"甘特图太长"的根因;
    /// 前瞻 × PxPerDay = 392px ≈ 常规视口半宽,"今天"正好还能居中(更宽的窗口会被钳到最右,今日线略偏右)。
    /// </summary>
    public const int LookaheadDays = 14;

    /// <summary>
    /// 时间轴窗口(纯函数,供单测):起点 = 最早活动开始日;终点 = max(最晚活动结束日 + 1 天, 今天 + 前瞻天数)。
    /// 关键:不镜像历史。镜像补白会把大片空白未来画进时间轴(活动 09-30 结束却画到 11-03),
    /// 使拖动条长度近乎翻倍 —— 这是"甘特图太长"的根因;固定前瞻既能保证"今天"可居中,又不虚增长度。
    /// </summary>
    public static (DateTime Start, DateTime End) ComputeWindow(
        DateTime earliestStart, DateTime latestEnd, DateTime now, int lookaheadDays = LookaheadDays)
    {
        var start = earliestStart.Date;
        var end = latestEnd.Date.AddDays(1);
        var lookaheadEnd = now.Date.AddDays(Math.Max(0, lookaheadDays));
        if (lookaheadEnd > end)
        {
            end = lookaheadEnd;
        }
        if (end <= start)
        {
            end = start.AddDays(1);
        }
        return (start, end);
    }

    /// <summary>
    /// 甘特条像素布局(纯函数,供单测):全部以"时间轴左端为原点、pxPerDay 折算"成像素。
    /// 返回:条左、已完成段宽(实色,右缘=今日线)、未进行段左、未进行段宽、今日线X。
    /// 分界一致性:DoneLeft + DoneWidth == TodayX —— 与条内两段式渲染共用,保证今日线与分界对齐。
    /// </summary>
    public static (double BarLeft, double DoneWidth, double RemainLeft, double RemainWidth, double TodayX) ComputeBarPixels(
        DateTime start, DateTime end, DateTime now, DateTime ganttStart, double pxPerDay)
    {
        var leftDays = Math.Max(0, (start - ganttStart).TotalDays);
        var lenDays = Math.Max(0.02, (end - start).TotalDays);
        var barLeft = leftDays * pxPerDay;
        var barWidth = lenDays * pxPerDay;
        var nowDays = Math.Max(0, (now - ganttStart).TotalDays);
        var todayX = nowDays * pxPerDay;
        var doneW = Math.Max(0, Math.Min(todayX - barLeft, barWidth));
        var remainLeft = barLeft + doneW;
        var remainW = Math.Max(0, barWidth - doneW);
        return (barLeft, doneW, remainLeft, remainW, todayX);
    }

    /// <summary>今日线在时间轴上的百分比(与 <see cref="ComputeBarLayout"/> 同一窗口/同一 now,分母一致保证对齐)。</summary>
    public static double TodayPercentOfWindow(DateTime now, DateTime ganttStart, double windowSpanSeconds)
        => Math.Clamp((now - ganttStart).TotalSeconds / windowSpanSeconds * 100, 0, 100);

    /// <summary>时间轴末尾刻度的右缘预留(px,约一个 MM-dd 文本宽,避免末刻度被视口右缘裁掉)。</summary>
    private const double TickEndReservePx = 30;

    /// <summary>
    /// 时间轴日期刻度(纯函数,供单测):从时间轴起点起按整天均匀取样约 <paramref name="targetCount"/> 个。
    /// 居中视图下起止日期标签必然落在视口外(时间轴宽可达视口数倍),均匀刻度保证任意滚动位置
    /// 都能读到日期;末个刻度右缘预留 <see cref="TickEndReservePx"/> 以免文本被裁。
    /// </summary>
    public static List<GanttTick> ComputeTicks(DateTime ganttStart, double spanDays, double pxPerDay,
        double timelineWidth, int targetCount = 8)
    {
        var ticks = new List<GanttTick>();
        if (spanDays <= 0 || pxPerDay <= 0)
        {
            return ticks;
        }
        // 整天步长(≥1 天;约 targetCount 个刻度)
        var step = Math.Max(1, (int)Math.Ceiling(spanDays / Math.Max(1, targetCount)));
        // 末刻度左缘上限:文本落在时间轴内
        var maxLeft = Math.Max(0, timelineWidth - TickEndReservePx);
        for (var d = 0; d <= spanDays; d += step)
        {
            ticks.Add(new GanttTick
            {
                LeftPx = Math.Min(d * pxPerDay, maxLeft),
                Text = ganttStart.AddDays(d).ToString("MM-dd"),
            });
        }
        return ticks;
    }

    private bool _hasLoadedOnce;
    private readonly WikiClient? _wiki;
    private readonly HttpClient? _imageClient;
    private readonly ISettingsService? _settings;
    private readonly Func<CancellationToken, Task<PunishDailyData?>>? _punishProgressLoader;
    private ISettingsService Settings => _settings ?? AppServices.Settings;
    private int GlobalGameIndex => _settings?.Current.SelectedGame ?? (IsServicesReady() ? AppServices.Settings.Current.SelectedGame : 0);
    private static bool IsServicesReady() { try { return AppServices.Services is not null; } catch { return false; } }
    private readonly Func<DateTime> _now = static () => DateTime.Now;
    internal DateTime CalendarNow => IsPunishSelected ? ReminderWindows.ToServerTime(_now()) : _now();

    public ActivityViewModel()
        : this(null, null, null, DefaultPunishProgressLoaderAsync)
    {
    }

    internal ActivityViewModel(WikiClient? wiki, ISettingsService? settings, Func<DateTime>? now = null,
        Func<CancellationToken, Task<PunishDailyData?>>? punishProgressLoader = null, HttpClient? imageClient = null)
    {
        _wiki = wiki;
        _imageClient = imageClient;
        _settings = settings;
        _punishProgressLoader = punishProgressLoader;
        if (now is not null) _now = now;
        // 构造时对齐当前游戏（不触发请求；未初始化 DI 的纯单测上下文回落 0=鸣潮）。
        IsPunishSelected = settings is not null ? settings.Current.SelectedGame == 1
            : (IsServicesReady() && AppServices.Settings.Current.SelectedGame == 1);
    }

    /// <summary>生产路径个人周期进度：当前库街区账号的共享选中指挥官（或默认指挥官）。</summary>
    private static async Task<PunishDailyData?> DefaultPunishProgressLoaderAsync(CancellationToken ct)
    {
        var account = AppServices.KuroAccounts.ForGame(KuroGame.Punish);
        if (account is null) return null;
        var commanders = await AppServices.PunishCommanders.GetCommandersAsync(account, false, ct).ConfigureAwait(false);
        var selected = AppServices.PunishCommanders.SelectedFrom(commanders);
        if (selected is null) return null;
        return await AppServices.Kuro.GetPunishDailyAsync(account, selected, ct).ConfigureAwait(false);
    }

    public override void OnNavigatedTo()
    {
        ApplyGlobalGame(GlobalGameIndex == 1);
        if (!_hasLoadedOnce)
        {
            _ = RefreshCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        if (_pending is not null)
        {
            return;
        }
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _pending = request;
        var punish = IsPunishSelected;
        _hasLoadedOnce = true;
        IsBusy = true;
        StatusText = LanguageService.Get("Activity.Loading");
        System.Console.Error.WriteLine("MCKURO-GANTT load begin");
        try
        {
            var wiki = _wiki ?? AppServices.Wiki;
            var now = CalendarNow;
            var candidates = new List<(string Title, DateTime Start, DateTime End, string? ImageUrl)>();
            List<EventContentSide> eventsList = [];
            PunishActivityPage? punishPage = null;
            PunishDailyData? punishProgress = null;
            if (punish)
            {
                Task<PunishDailyData?>? progressTask = _punishProgressLoader is null
                    ? null : _punishProgressLoader(request.Token);
                punishPage = await wiki.GetPunishActivityPageAsync(now, request.Token);
                if (_pending != request) return;
                if (punishPage is null)
                {
                    StatusText = LanguageService.Get("Activity.LoadFailed");
                    return;
                }
                foreach (var item in punishPage.VersionActivities)
                    candidates.Add((item.Title, item.Start, item.End, item.Images.Count > 0 ? item.Images[0] : null));
                if (progressTask is not null)
                {
                    try { punishProgress = await progressTask; }
                    catch (OperationCanceledException) when (request.IsCancellationRequested) { throw; }
                    catch { punishProgress = null; }
                    if (_pending != request) return;
                }
            }
            else
            {
                var page = await wiki.GetActivityPageAsync(WikiType.Waves, request.Token);
                if (_pending != request) return;
                if (page is not { } activityPage)
                {
                    StatusText = LanguageService.Get("Activity.LoadFailed");
                    return;
                }
                now = CalendarNow;
                eventsList = activityPage.Pools;
                foreach (var hot in activityPage.VersionActivities.Where(h => h.CountDown?.DateRange is { Count: 2 }))
                {
                    if (!TryParseRange(hot.CountDown!.DateRange!, out var start, out var end) || end < now) continue;
                    candidates.Add((hot.Title ?? LanguageService.Format("Activity.FallbackTitle"), start, end, hot.ContentUrl));
                }
            }

            var colors = await Task.WhenAll(candidates.Select(c => LoadActivityColorAsync(c.ImageUrl, request.Token)));
            if (_pending != request) return; // 切换回来也不复用上一轮请求。
            VersionActivities.Clear();
            PoolActivities.Clear();
            WeeklyActivities.Clear();
            PunishProgressItems.Clear();

            // 甘特图时间轴:活动范围 + 固定右侧前瞻(不镜像历史,见 ComputeWindow/LookaheadDays)
            if (candidates.Count > 0)
            {
                (GanttStart, GanttEnd) = ComputeWindow(
                    candidates.Min(a => a.Start), candidates.Max(a => a.End), now);
            }
            else
            {
                // 无活动数据:回退 7 天 ~ 8 天后
                GanttStart = now.Date.AddDays(-7);
                GanttEnd = now.Date.AddDays(8);
            }
            var windowSpan = Math.Max(1, (GanttEnd - GanttStart).TotalSeconds);
            var spanDays = Math.Max(1, (GanttEnd - GanttStart).TotalDays);
            // 时间轴宽度:40px/天(默认视口约 ±10 天,完成段自然被视口藏住一部分),不低于 720px
            var pxPerDay = Math.Max(PxPerDay, MinTimelineWidth / spanDays);
            GanttTimelineWidth = spanDays * pxPerDay;
            OnPropertyChanged(nameof(GanttTimelineWidth));
            // 今日线精确位置(与条内已完成/未进行分界同一公式,保证线与进度分界对齐)
            var todayPct = TodayPercentOfWindow(now, GanttStart, windowSpan);
            GanttTodayOffsetPx = todayPct / 100 * GanttTimelineWidth;
            OnPropertyChanged(nameof(GanttTodayOffsetPx));
            TodayLineX = GanttTodayOffsetPx - 1;
            OnPropertyChanged(nameof(TodayLineX));
            GanttTodayLabel = LanguageService.Format("Activity.Today", now.ToString("MM-dd"));
            OnPropertyChanged(nameof(GanttTodayLabel));

            for (var i = 0; i < candidates.Count; i++)
            {
                var item = candidates[i];
                var title = ActivityGanttItem.DisplayTitle(item.Title);
                var isOngoing = (!punish || item.Start <= now) && item.End >= now;
                double progress = now <= item.Start ? 0 : now >= item.End ? 100
                    : (now - item.Start).TotalSeconds / (item.End - item.Start).TotalSeconds * 100;
                // 甘特条像素定位:全部按 pxPerDay 折算(pxPerDay 已含最低宽度补偿)
                var (barLeft, doneW, remainLeft, remainW, todayX) = ComputeBarPixels(
                    item.Start, item.End, now, GanttStart, pxPerDay);
                var expiringSoon = isOngoing && ActivityReminderPolicy.IsExpiring(item.End, now, ActivityReminderPolicy.ExpiringWindow);
                System.Console.Error.WriteLine(
                    $"MCKURO-GANTT item {item.Title}: barLeft={barLeft:F0} barW={remainLeft + remainW - barLeft:F0} " +
                    $"doneW={doneW:F0} todayX={todayX:F0}");
                VersionActivities.Add(new ActivityGanttItem
                {
                    Title = title,
                    Key = (punish ? "punish:" : "") + ActivityReminderPolicy.VersionKey(item.Title, item.Start, item.End),
                    TimeRangeText = $"{item.Start:MM-dd} ~ {item.End:MM-dd}",
                    Start = item.Start,
                    End = item.End,
                    BarLeftPx = barLeft,
                    BarWidthPx = remainLeft + remainW - barLeft,
                    DoneWidthPx = doneW,
                    RemainLeftPx = remainLeft,
                    RemainWidthPx = remainW,
                    RowWidthPx = GanttTimelineWidth,
                    // 百分比文本画在条右端内侧
                    LabelLeftPx = Math.Max(barLeft + 2, remainLeft + remainW - 34),
                    HasDone = doneW > 0.5,
                    HasRemain = remainW > 0.5,
                    IsOngoing = isOngoing,
                    BarBrush = new Avalonia.Media.SolidColorBrush(colors[i]),
                    ProgressPercent = progress,
                    ImageUrl = item.ImageUrl,
                    IsExpiringSoon = expiringSoon,
                    CanIgnore = !punish && expiringSoon,
                    AlertTitle = expiringSoon ? LanguageService.Format("Activity.AlertRemaining", title, FormatRemaining(item.End - now)) : title,
                });
            }
            GanttDataReady = true;
            GanttLoadedOnDate = now.Date;
            RowsHeightPx = Math.Max(0, VersionActivities.Count * 48 - 8);
            OnPropertyChanged(nameof(RowsHeightPx));

            // 时间轴日期刻度:约 8 个均匀分布的 MM-dd 标签(居中视图下起止日期标签都在视口外,
            // 均匀刻度保证任何滚动位置都有日期参照)
            GanttTicks.Clear();
            foreach (var tick in ComputeTicks(GanttStart, spanDays, pxPerDay, GanttTimelineWidth))
            {
                GanttTicks.Add(tick);
            }
            OnPropertyChanged(nameof(GanttTicks));
            OnPropertyChanged(nameof(GanttDataReady));
            System.Console.Error.WriteLine(
                $"MCKURO-GANTT axis: start={GanttStart:yyyy-MM-dd} end={GanttEnd:yyyy-MM-dd} " +
                $"spanDays={spanDays:F1} pxPerDay={pxPerDay:F1} width={GanttTimelineWidth:F0} " +
                $"ticks={string.Join(' ', GanttTicks.Select(t => $"{t.Text}@{t.LeftPx:F0}"))}");
            if (punishPage is not null)
            {
                foreach (var pool in punishPage.Pools) PoolActivities.Add(PunishCard(pool, now, isPool: true));
                foreach (var challenge in punishPage.Weeklies) WeeklyActivities.Add(PunishCard(challenge, now, isPool: false));
                PopulatePunishPersonalProgress(punishProgress, now);
            }
            else
            {
                // 仅鸣潮读取或清理提醒设置。接口可能临时缺项，不按本次可见条目裁剪忽略记录。
                var ignoredIds = Settings.Current.IgnoredEndingActivityIds ?? [];
                foreach (var gantt in VersionActivities)
                    gantt.IsIgnored = ActivityReminderPolicy.IsIgnored(ignoredIds, gantt.Key);
                AddWavesPools(eventsList, now);
                PruneExpiredIgnoreList(now);
            }

            HasData = VersionActivities.Count > 0 || PoolActivities.Count > 0 || WeeklyActivities.Count > 0 || HasPunishProgress;
            StatusText = HasData ? "" : LanguageService.Get("Activity.Empty");
            GanttLoaded?.Invoke();
        }
        catch (Exception ex)
        {
            if (_pending != request) return;
            StatusText = LanguageService.Get("Activity.LoadFailed");
            System.Console.Error.WriteLine($"MCKURO-GANTT load failed: {ex.Message}");
        }
        finally
        {
            if (_pending == request)
            {
                _pending = null;
                IsBusy = false;
            }
        }
    }

    private void PopulatePunishPersonalProgress(PunishDailyData? daily, DateTime now)
    {
        if (_punishProgressLoader is not null && daily is null && IsPunishSelected)
        {
            PunishProgressHint = LanguageService.Get(AppServicesHasLogin() ? "Punish.ProgressSyncFailed" : "Punish.ProgressLoginHint");
        }
        else if (daily is null)
        {
            PunishProgressHint = "";
        }
        else
        {
            var name = string.IsNullOrWhiteSpace(daily.RoleName) ? daily.RoleId : daily.RoleName;
            PunishProgressHint = string.IsNullOrWhiteSpace(name) ? "" : LanguageService.Format("Punish.ProgressOwner", name);
        }
        foreach (var item in daily?.Challenges ?? [])
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Name)) continue;
            // 挑战刷新时刻和活动日历统一用服务器时间，避免设备时区影响倒计时。
            var refresh = item.RefreshTimeStamp is > 0
                ? ReminderWindows.ToServerTime(DateTimeOffset.FromUnixTimeSeconds(item.RefreshTimeStamp.Value).UtcDateTime)
                : (DateTime?)null;
            var remainText = refresh is { } end ? CountdownFromNow(end, now) : "";
            var card = new ActivityPoolItem
            {
                IsPunish = true,
                Name = item.Name!,
                Category = item.Unit ?? "",
                ProgressText = item.Display ?? item.Value ?? "",
                Description = item.Status == 2 ? LanguageService.Get("Punish.StatusUnselected") : "",
                CountdownText = string.IsNullOrEmpty(remainText) ? LanguageService.Get("Punish.CycleOngoing") : remainText,
                TimeRangeText = "",
                End = refresh ?? now,
                ImageUrl = item.ImageUrl is { Length: > 0 } u && Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? u : null,
            };
            PunishProgressItems.Add(card);
        }
        OnPropertyChanged(nameof(HasPunishProgress));
    }

    private static bool AppServicesHasLogin()
    {
        try { return McKuro.Services.AppServices.KuroAccounts.ForGame(KuroGame.Punish) is not null; }
        catch { return false; }
    }

    private static string CountdownFromNow(DateTime endLocal, DateTime nowLocal)
    {
        var remain = endLocal - nowLocal;
        if (remain <= TimeSpan.Zero) return LanguageService.Get("Punish.CycleOngoing");
        return LanguageService.Format("Punish.ResetIn", FormatRemaining(remain));
    }

    private static ActivityPoolItem PunishCard(PunishActivity item, DateTime now, bool isPool) => new()
    {
        IsPunish = true,
        Name = item.Title,
        Category = isPool && item.Group.Length == 0 ? LanguageService.Get("Activity.Punish.PoolTitle") : item.Group,
        Description = item.Description,
        CountdownText = item.Start > now ? LanguageService.Format("Activity.Punish.StartsIn", FormatRemaining(item.Start - now))
            : FormatCountdown(item.End - now),
        TimeRangeText = $"{item.Start:MM-dd HH:mm} ~ {item.End:MM-dd HH:mm}",
        End = item.End,
        ImageUrl = item.Images.Count > 0 ? item.Images[0] : null,
        Images = [.. item.Images],
    };

    private void AddWavesPools(List<EventContentSide> eventsList, DateTime now)
    {
        for (var poolIdx = 0; poolIdx < eventsList.Count; poolIdx++)
        {
            var category = poolIdx == 0 ? LanguageService.Format("Activity.CatRole") : poolIdx == 1 ? LanguageService.Format("Activity.CatWeapon") : LanguageService.Format("Activity.CatPool", poolIdx + 1);
            if (eventsList[poolIdx]?.Tabs is not { } tabs) continue;
            foreach (var tab in tabs)
            {
                if (tab.CountDown?.DateRange is not { Count: 2 } range
                    || !TryParseRange(range, out var start, out var end) || end < now) continue;
                PoolActivities.Add(new ActivityPoolItem
                {
                    Name = tab.Name ?? LanguageService.Format("Activity.PoolFallback"),
                    Category = category,
                    CountdownText = FormatCountdown(end - now),
                    TimeRangeText = $"{start:MM-dd} {start:HH:mm} ~ {end:MM-dd} {end:HH:mm}",
                    End = end,
                    ImageUrl = tab.Images?.FirstOrDefault()?.Image,
                    Images = tab.Images?.Select(i => i.Image).Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!).ToList() ?? [],
                });
            }
        }
    }

    /// <summary>单张活动图下载 + 取色的超时(超时用回退色,不拖住整页加载)。</summary>
    private static readonly TimeSpan ActivityColorTimeout = TimeSpan.FromSeconds(8);

    /// <summary>取色解码宽度(px):ColorThief 本身只用 ~64px 的降采样,无需解码全尺寸大图。</summary>
    private const int ActivityColorDecodeWidth = 64;

    /// <summary>下载活动图并提取主色(甘特条颜色);失败/超时回退主题强调色(#f8f05c)。
    /// 取出现次数前 5 候选色中「最鲜明」的颜色(高饱和主题色优先,避免大面积暗灰背景色)。
    /// 只返回 <see cref="Avalonia.Media.Color"/>(值类型,线程无关);Brush 由调用方在 UI 线程创建。
    /// 解码与取色在线程池执行:按 64px 宽解码(不解码全尺寸)且用完立即释放原生位图。</summary>
    private async Task<Avalonia.Media.Color> LoadActivityColorAsync(string? url, CancellationToken ct)
    {
        var fallbackColor = Avalonia.Media.Color.Parse("#f8f05c");
        if (string.IsNullOrWhiteSpace(url))
        {
            return fallbackColor;
        }
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ActivityColorTimeout);
            using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
            using var resp = await (_imageClient ?? AppServices.Http).SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return fallbackColor;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return fallbackColor;
            }
            var vivid = await Task.Run(() =>
            {
                using var ms = new System.IO.MemoryStream(bytes, writable: false);
                using var bmp = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(ms, ActivityColorDecodeWidth);
                return McKuro.Services.ColorThiefHelper.GetVividDominantColor(bmp);
            }, cts.Token).ConfigureAwait(false);
            return vivid ?? fallbackColor;
        }
        catch (Exception)
        {
            // 下载/解码失败或超时:用回退色
            return fallbackColor;
        }
    }

    private static bool TryParseRange(IReadOnlyList<string> range, out DateTime start, out DateTime end)
    {
        start = default;
        end = default;
        if (DateTime.TryParse(range[0], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var s)
            && DateTime.TryParse(range[1], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var e))
        {
            start = s;
            end = e;
            return true;
        }
        return false;
    }

    /// <summary>临期剩余时间短文本(如 "3天" / "14小时");通知调度器复用同一文案。</summary>
    internal static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining.TotalDays >= 1)
        {
            return LanguageService.Format("Activity.DaysShort", remaining.Days);
        }
        if (remaining.TotalHours >= 1)
        {
            return LanguageService.Format("Activity.HoursShort", (int)remaining.TotalHours);
        }
        return LanguageService.Format("Activity.MinutesShort", Math.Max(1, (int)remaining.TotalMinutes));
    }

    /// <summary>
    /// 切换版本活动的临期提醒忽略状态(忽略 ↔ 取消忽略,持久化到设置)。
    /// </summary>
    [RelayCommand]
    private void ToggleActivityIgnore(ActivityGanttItem? item)
    {
        if (IsPunishSelected || item is null || !VersionActivities.Contains(item))
        {
            return;
        }
        item.IsIgnored = !item.IsIgnored;
        PersistIgnoredKeys();
    }

    /// <summary>
    /// 把当前页版本活动的忽略状态写回设置。
    /// <para>
    /// 写入时<b>顺带清掉老设置里残留的 <c>pool:</c> 记录</b>:卡池提醒已下线,
    /// 这些记录不会再被任何代码读到,留着只是死数据。
    /// </para>
    /// </summary>
    private void PersistIgnoredKeys()
    {
        var settingsService = Settings;
        var settings = settingsService.Current;
        var existing = settings.IgnoredEndingActivityIds ?? [];
        var kept = existing.Where(static key => !IsLegacyPoolKey(key)).ToList();
        kept.AddRange(VersionActivities.Where(static a => a.IsIgnored).Select(static a => a.Key));
        settings.IgnoredEndingActivityIds = kept.Distinct(StringComparer.Ordinal).ToList();
        settingsService.Save();
    }

    /// <summary>是否为已下线的卡池提醒 Key(带 <c>pool:</c> 前缀)。</summary>
    private static bool IsLegacyPoolKey(string key)
        => key.StartsWith(ActivityReminderPolicy.LegacyPoolKeyPrefix, StringComparison.Ordinal);

    /// <summary>
    /// 顺手清掉早已结束的活动留下的忽略记录(判据是 Key 里自带的结束时刻,与当前页看到什么无关)。
    /// 只在内容真的变化时才落盘(去重也算变化)。
    /// </summary>
    private void PruneExpiredIgnoreList(DateTime now)
    {
        var settingsService = Settings;
        var settings = settingsService.Current;
        var existing = settings.IgnoredEndingActivityIds ?? [];
        var pruned = ActivityReminderPolicy.PruneExpired(existing, now);
        if (!pruned.SequenceEqual(existing, StringComparer.Ordinal))
        {
            settings.IgnoredEndingActivityIds = pruned;
            settingsService.Save();
        }
    }

    private static string FormatCountdown(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return LanguageService.Format("Activity.Ended");
        }
        if (remaining.TotalDays >= 1)
        {
            return LanguageService.Format("Activity.RemainDH", remaining.Days, remaining.Hours);
        }
        if (remaining.TotalHours >= 1)
        {
            return LanguageService.Format("Activity.RemainHM", remaining.Hours, remaining.Minutes);
        }
        return LanguageService.Format("Activity.RemainM", remaining.Minutes);
    }
}
