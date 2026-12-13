using McKuro.Core.Services.Game;
using McKuro.ViewModels;

namespace McKuro.Tests;

public sealed class PlayTimeViewModelTests
{
    private static PlayTimeAnalysis RecentWeek()
    {
        var week = new PlayTimeAnalysis
        {
            Last7DaysDates = ["2026-01-01", "2026-01-02", "2026-01-03", "2026-01-04", "2026-01-05", "2026-01-06", "2026-01-07"],
            Last7DaysSeconds = [0, 0, 0, 0, 0, 0, 1800],
        };
        week.Last7DaysHourlyMinutes[6, 20] = 30;
        return week;
    }

    [Fact]
    public void ApplyAnalysis_IdenticalWeekReusesChartsWhileUpdatingTotals()
    {
        var vm = new PlayTimeViewModel();
        vm.ApplyAnalysis(RecentWeek());
        var day = vm.Last7Days[6];
        var hour = vm.HourlyCells[164];
        var report = vm.WeeklyReport;
        var changes = 0;
        vm.Last7Days.CollectionChanged += (_, _) => changes++;
        vm.HourlyCells.CollectionChanged += (_, _) => changes++;

        var next = RecentWeek();
        next.TotalSeconds = 7200;
        vm.ApplyAnalysis(next);
        Assert.Equal("2h", vm.TotalHoursText);
        Assert.Equal(0, changes);
        Assert.Same(day, vm.Last7Days[6]);
        Assert.Same(hour, vm.HourlyCells[164]);
        Assert.Same(report, vm.WeeklyReport);
    }

    [Fact]
    public void ApplyAnalysis_OnlyHidesEmptyBarForToday()
    {
        var vm = new PlayTimeViewModel();
        var week = RecentWeek();
        var today = DateTime.Today;
        week.Last7DaysDates = Enumerable.Range(-6, 7).Select(i => today.AddDays(i).ToString("yyyy-MM-dd")).ToArray();
        week.Last7DaysSeconds = [1800, 0, 0, 0, 0, 0, 0];
        vm.ApplyAnalysis(week);
        Assert.True(vm.Last7Days[5].ShowBar);
        Assert.False(vm.Last7Days[6].ShowBar);
        week.Last7DaysSeconds[6] = 60;
        vm.ApplyAnalysis(week);
        Assert.True(vm.Last7Days[6].ShowBar);
    }

    [Fact]
    public void ApplyAnalysis_UpdatesSessionsAndRescalesOnlyAffectedChartItems()
    {
        var vm = new PlayTimeViewModel();
        var week = RecentWeek();
        vm.ApplyAnalysis(week);
        var firstDay = vm.Last7Days[0];
        var firstCell = vm.HourlyCells[0];
        var oldPeak = vm.HourlyCells[164];
        week.Last7DaysSessions[6] = [new PlayTimeSession { Start = "20:00", End = "20:30", Minutes = 30 }];
        vm.ApplyAnalysis(week);
        Assert.Equal("20:00-20:30", vm.Last7Days[6].SessionsText);
        Assert.Same(oldPeak, vm.HourlyCells[164]);

        week.Last7DaysSeconds[5] = 3600;
        week.Last7DaysHourlyMinutes[5, 10] = 60;
        vm.ApplyAnalysis(week);
        Assert.Equal(50, vm.Last7Days[6].BarHeight);
        Assert.Equal(0.5, vm.HourlyCells[164].Intensity);
        Assert.Equal(1, vm.HourlyCells[130].Intensity);
        Assert.Same(firstDay, vm.Last7Days[0]);
        Assert.Same(firstCell, vm.HourlyCells[0]);
    }

    [Fact]
    public void ApplyAnalysis_HistoricalPlayKeepsTotalsWithoutBuildingWeeklyCharts()
    {
        var vm = new PlayTimeViewModel();

        vm.ApplyAnalysis(new PlayTimeAnalysis { TotalSeconds = 7200, RecordDays = 1 });

        Assert.Equal("2h", vm.TotalHoursText);
        Assert.Equal("0h", vm.TodayHoursText);
        Assert.False(vm.WeeklyReport.HasData);
        Assert.Empty(vm.Last7Days);
        Assert.Empty(vm.HourlyCells);
    }

    [Fact]
    public void ApplyAnalysis_RecentPlayRestoresChartsAndLaterEmptyAnalysisClearsThem()
    {
        var vm = new PlayTimeViewModel();
        vm.ApplyAnalysis(new PlayTimeAnalysis());
        var analysis = RecentWeek();

        vm.ApplyAnalysis(analysis);

        Assert.True(vm.WeeklyReport.HasData);
        Assert.Equal(7, vm.Last7Days.Count);
        Assert.Equal("30min", vm.Last7Days[6].HoursText);
        Assert.Equal(168, vm.HourlyCells.Count);
        var cell = vm.HourlyCells[6 * 24 + 20];
        Assert.Equal(30, cell.Minutes);
        Assert.Equal(1.0, cell.Intensity);

        vm.ApplyAnalysis(new PlayTimeAnalysis());

        Assert.False(vm.WeeklyReport.HasData);
        Assert.Empty(vm.Last7Days);
        Assert.Empty(vm.HourlyCells);
    }
}
