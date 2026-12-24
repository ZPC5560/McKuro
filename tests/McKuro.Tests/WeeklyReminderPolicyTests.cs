using McKuro.Core.Models.User;
using McKuro.Core.Services.Notification;

namespace McKuro.Tests;

public class WeeklyReminderPolicyTests
{
    // Unspecified = 国服挂钟。12 月 20 日是周日。
    private static readonly DateTime Sunday = new(2026, 12, 20, 19, 0, 0);

    [Theory]
    [InlineData(3, 3, null)]
    [InlineData(2, 2, null)]
    [InlineData(2, 3, 1)]
    [InlineData(0, 3, 3)]
    [InlineData(-1, 3, null)]
    public void RemainingToRemind_Only_Reminds_For_Confirmed_Unused_Runs(int done, int total, int? expected)
    {
        var data = new RoleDailyData { WeeklyData = new() { Cur = done, Total = total } };

        Assert.Equal(expected, WeeklyReminderPolicy.RemainingToRemind(data, Sunday, Sunday));
    }

    [Fact]
    public void RemainingToRemind_Missing_Weekly_Data_Does_Not_Remind()
    {
        var data = new RoleDailyData { LivenessData = new() { Cur = 100 } };

        Assert.Null(WeeklyReminderPolicy.RemainingToRemind(data, Sunday, Sunday));
    }

    [Fact]
    public void RemainingToRemind_Does_Not_Apply_Week_Old_Data_To_Next_Week()
    {
        var nextSunday = Sunday.AddDays(7);
        var data = new RoleDailyData { WeeklyData = new() { Cur = 1, Total = 2 } };

        Assert.Null(WeeklyReminderPolicy.RemainingToRemind(data, Sunday, nextSunday));
        Assert.Equal(1, WeeklyReminderPolicy.RemainingToRemind(data, nextSunday, nextSunday));
    }
}
