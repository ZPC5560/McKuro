using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>最近 7 天中的某天游玩数据项。</summary>
public sealed class PlayDayItem
{
    public required string Date { get; init; }
    public required string Label { get; init; }       // 周一 / 周二…
    public required string HoursText { get; init; }   // 2.5h
    public required double Minutes { get; init; }     // 用于柱状高度
    public required double BarHeight { get; init; }   // 0-100 相对高度
    public string SessionsText { get; init; } = "";   // 当天每次独立时段(20:00-21:30、22:00-23:00)
    // 会话属性只读。保留数组快照，以便下一轮按值比较，避免依赖分析对象的引用。
    internal PlayTimeSession[] Sessions { get; init; } = [];
    /// <summary>是否显示柱状轨道:今天且尚无游玩数据时隐藏空轨道(已过的天始终显示,0 也算记录)。</summary>
    public bool ShowBar { get; init; } = true;
}

/// <summary>7×24 时段热力格。</summary>
public sealed class PlayHourCell
{
    public required int DayIndex { get; init; }
    public required int Hour { get; init; }
    public required long Minutes { get; init; }
    /// <summary>强度 0-1(用于背景色深浅)。</summary>
    public required double Intensity { get; init; }
    public string Tip => LanguageService.Format("PT.MinutesTip", Minutes);
}

/// <summary>
/// 游玩统计页:只统计游玩时长与时间区间(不统计操作数量)。
/// 解析游戏日志 → 本地库 → 展示总/今日时长、最近 7 天每日时长与 7×24 时段分布。
/// </summary>
public sealed partial class PlayTimeViewModel : ViewModelBase, IGamePage
{
    void IGamePage.ApplyGlobalGame(KuroGame game) => ApplyGlobalGame(game.IsPunish());

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _totalHoursText = "--";

    [ObservableProperty]
    private string _todayHoursText = "--";

    [ObservableProperty]
    private string _recordDaysText = "--";

    /// <summary>最近 7 天游玩时间范围报告的总览(如"共 6 天有游玩")。</summary>
    [ObservableProperty]
    private string _reportSummaryText = "";

    /// <summary>最近 7 天游玩分析报告(关键指标 + 行为洞察 + 自动总结)。</summary>
    [ObservableProperty]
    private PlayTimeWeeklyReport _weeklyReport = PlayTimeWeeklyReport.Empty;

    public ObservableCollection<PlayDayItem> Last7Days { get; } = [];

    public ObservableCollection<PlayHourCell> HourlyCells { get; } = [];

    private bool _hasLoadedOnce;
    private bool _needsReload;
    private bool _pageActive;
    private int _generation;
    private readonly Func<KuroGame, Task> _analyze = AnalyzeGameAsync;
    private readonly Dictionary<KuroGame, Task> _pending = [];
    private KuroGame Game => IsPunishSelected ? KuroGame.Punish : KuroGame.Waves;
    public bool IsPunishSelected { get; private set; }

    public override void SetPageActive(bool active)
    {
        if (active) ApplyGlobalGame(GlobalGameIndex == 1);
        _pageActive = active;
    }

    private static int GlobalGameIndex => AppServices.Services is null ? 0 : AppServices.Settings.Current.SelectedGame;

    internal void ApplyGlobalGame(bool punish)
    {
        if (IsPunishSelected == punish) return;
        _generation++;
        IsBusy = false;
        StatusText = "";
        IsPunishSelected = punish;
        OnPropertyChanged(nameof(IsPunishSelected));
        OnPropertyChanged(nameof(SourceNoteText));
        _needsReload = true;
        if (_pageActive) ReloadForGame();
        else if (_hasLoadedOnce) ApplyAnalysis(new PlayTimeAnalysis());
    }

    public string SourceNoteText => LanguageService.Get(IsPunishSelected ? "PT.Punish.SourceNote" : "PT.Waves.SourceNote");

    internal PlayTimeViewModel(Func<KuroGame, Task> analyze) : this() => _analyze = analyze;

    public PlayTimeViewModel()
    {
        // 构造期不触碰 AppServices（非首页 VM 必须在 DI 未初始化时可无网络/无容器构造，见 NavigationActivationTests）；
        // 当前游戏在进页 SetPageActive / OnNavigatedTo 时由全局游戏栏统一注入。
        IsPunishSelected = false;
        // 游戏进程正常退出后重新统计(游玩期间产生的新时段要计入今日时长)
        WeakReferenceMessenger.Default.Register<PlayTimeViewModel, GameSessionEndedMessage>(this,
            static (recipient, message) =>
            {
                if (message.Value == GameSessionEndReason.Finished && message.Game == recipient.Game)
                {
                    if (recipient._pageActive && recipient._hasLoadedOnce)
                    {
                        _ = recipient.AnalyzeAsync();
                    }
                    else
                    {
                        recipient._needsReload = true;
                    }
                }
            });
    }

    public override void OnNavigatedTo()
    {
        ApplyGlobalGame(GlobalGameIndex == 1);
        if (!_hasLoadedOnce || _needsReload) ReloadForGame();
        else RefreshFromDb();
    }

    private void ReloadForGame()
    {
        _needsReload = false;
        RefreshFromDb();
        _ = AnalyzeAsync();
    }

    private static Task AnalyzeGameAsync(KuroGame game)
    {
        if (game == KuroGame.Waves) return AppServices.PlayTime.AnalyzeLogAsync();
        AppServices.PunishPlayTime.Start();
        return Task.Run(() => AppServices.PunishPlayTime.ImportHistoricalLogs());
    }

    /// <summary>重新解析游戏日志并刷新统计。</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AnalyzeAsync()
    {
        if (IsBusy)
        {
            return;
        }
        _hasLoadedOnce = true;
        var game = Game;
        var generation = _generation;
        StatusText = "";
        IsBusy = true;
        _pending.TryGetValue(game, out var task);
        try
        {
            // 快速折返可复用同一游戏尚未结束的导入，但只有当前这一轮能更新页面。
            if (task is null)
            {
                task = _analyze(game);
                _pending.Add(game, task);
            }
            await task;
            if (generation == _generation) RefreshFromDb();
        }
        catch (Exception ex)
        {
            if (generation == _generation)
                StatusText = LanguageService.Format("Status.ParseFailedWith", ex.Message);
        }
        finally
        {
            if (task is not null && _pending.GetValueOrDefault(game) == task) _pending.Remove(game);
            if (generation == _generation) IsBusy = false;
        }
    }

    private void RefreshFromDb() => ApplyAnalysis(IsPunishSelected
        ? AppServices.PunishPlayTime.GetAnalysis()
        : AppServices.PlayTime.GetAnalysis());

    internal void ApplyAnalysis(PlayTimeAnalysis a)
    {
        TotalHoursText = FormatHours(a.TotalSeconds);
        TodayHoursText = FormatHours(a.TodaySeconds);
        RecordDaysText = LanguageService.Format("PT.StreakDays", a.RecordDays);

        var playedDays = a.Last7DaysSeconds.Count(secs => secs > 0);
        ReportSummaryText = playedDays > 0
            ? LanguageService.Format("PT.DaysPlayed", playedDays)
            : LanguageService.Format("PT.NoRecords7");
        if (playedDays == 0)
        {
            WeeklyReport = PlayTimeWeeklyReport.Empty;
            if (Last7Days.Count > 0)
            {
                Last7Days.Clear();
            }
            if (HourlyCells.Count > 0)
            {
                HourlyCells.Clear();
            }
            return;
        }

        // 首次读库和日志分析可能返回相同的一周。只替换变化的条目，峰值变化也会影响相对高度。
        var changed = false;
        long maxDay = Math.Max(1, a.Last7DaysSeconds.Max());
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        for (int i = 0; i < 7; i++)
        {
            long secs = a.Last7DaysSeconds[i];
            var sessions = a.Last7DaysSessions[i];
            var date = a.Last7DaysDates[i];
            var height = secs * 100.0 / maxDay;
            var showBar = date != today || secs != 0;
            if (i < Last7Days.Count && Last7Days[i] is { } previous
                && previous.Date == date && previous.Minutes == secs / 60.0
                && previous.BarHeight == height && previous.ShowBar == showBar
                && SameSessions(previous.Sessions, sessions))
            {
                continue;
            }
            changed = true;
            var day = new PlayDayItem
            {
                Date = date,
                Label = FormatDayLabel(date),
                HoursText = FormatHours(secs),
                Minutes = secs / 60.0,
                BarHeight = height,
                Sessions = sessions?.ToArray() ?? [],
                SessionsText = sessions is null ? "" : string.Join("、", sessions.Select(s => s.Display)),
                // 今天且还没有游玩记录:隐藏空柱状轨道(当天还没结束,0 不代表"没玩")
                ShowBar = showBar,
            };
            if (i == Last7Days.Count) Last7Days.Add(day);
            else Last7Days[i] = day;
        }

        // 7×24 时段热力
        long maxCell = 1;
        for (int d = 0; d < 7; d++)
        {
            for (int h = 0; h < 24; h++)
            {
                maxCell = Math.Max(maxCell, a.Last7DaysHourlyMinutes[d, h]);
            }
        }
        for (int d = 0; d < 7; d++)
        {
            for (int h = 0; h < 24; h++)
            {
                long minutes = a.Last7DaysHourlyMinutes[d, h];
                var index = d * 24 + h;
                var intensity = (double)minutes / maxCell;
                if (index < HourlyCells.Count && HourlyCells[index].Minutes == minutes
                    && HourlyCells[index].Intensity == intensity)
                {
                    continue;
                }
                changed = true;
                var cell = new PlayHourCell
                {
                    DayIndex = d,
                    Hour = h,
                    Minutes = minutes,
                    Intensity = intensity,
                };
                if (index == HourlyCells.Count) HourlyCells.Add(cell);
                else HourlyCells[index] = cell;
            }
        }
        if (changed)
        {
            WeeklyReport = PlayTimeService.BuildWeeklyReport(a);
        }
    }

    private static bool SameSessions(PlayTimeSession[] previous, List<PlayTimeSession>? current)
    {
        if (current is null) return previous.Length == 0;
        if (previous.Length != current.Count) return false;
        for (int i = 0; i < previous.Length; i++)
        {
            if (previous[i].Start != current[i].Start || previous[i].End != current[i].End
                || previous[i].Minutes != current[i].Minutes) return false;
        }
        return true;
    }

    private static string FormatDayLabel(string date)
    {
        return DateTime.TryParse(date, out var day)
            ? day.ToString("MM/dd")
            : date;
    }

    private static string FormatHours(long totalSeconds)
    {
        if (totalSeconds <= 0)
        {
            return "0h";
        }
        double hours = totalSeconds / 3600.0;
        return hours >= 1 ? $"{hours:0.#}h" : $"{totalSeconds / 60}min";
    }
}

/// <summary>热力强度(0-1) → 背景色(GitHub 活跃热力图绿色分层,从浅绿到深绿)。</summary>
public sealed class IntensityBrushConverter : Avalonia.Data.Converters.IValueConverter
{
    public static readonly IntensityBrushConverter Instance = new();

    // GitHub contribution graph 4 级绿色(由浅到深)
    private static readonly string[] GreenLevels = ["#9be9a8", "#40c463", "#30a14e", "#216e39"];

    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        double intensity = value is double d ? Math.Clamp(d, 0, 1) : 0;
        if (intensity <= 0)
        {
            // 无活动:近透明灰(浅色主题可见)
            return new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(32, 0, 0, 0));
        }
        // 按强度分 4 级(0.25 一档),对齐 GitHub:低 1/4 → 最浅绿,高 → 最深绿
        int level = Math.Min(3, (int)(intensity * 4));
        return new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(GreenLevels[level]));
    }
    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>int → Grid.Row。</summary>
public sealed class IntToGridRowConverter : Avalonia.Data.Converters.IValueConverter
{
    public static readonly IntToGridRowConverter Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is int i ? i : 0;
    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>int → Grid.Column。</summary>
public sealed class IntToGridColConverter : Avalonia.Data.Converters.IValueConverter
{
    public static readonly IntToGridColConverter Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is int i ? i : 0;
    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>百分比(0-100) → 高度像素(容器高 120)。</summary>
public sealed class PercentToHeightConverter : Avalonia.Data.Converters.IValueConverter
{
    public static readonly PercentToHeightConverter Instance = new();
    private const double MaxHeight = 120;
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        double pct = value is double d ? Math.Clamp(d, 0, 100) : 0;
        return pct * MaxHeight / 100.0;
    }
    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
