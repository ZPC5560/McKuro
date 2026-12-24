using McKuro.Core.Models.User;

namespace McKuro.Core.Services.Notification;

/// <summary>战歌同奏只在本周收尾且已确认还有剩余次数时提醒。</summary>
public static class WeeklyReminderPolicy
{
    public static int? RemainingToRemind(RoleDailyData? data, DateTime requestedAt, DateTime now)
    {
        // 请求跨过周一 04:00 时无法确定数据归属,不要拿它给另一周期发送提醒。
        if (data?.WeeklyData is not { Cur: >= 0 } weekly
            || !ReminderWindows.IsWeeklyLastDay(now)
            || ReminderWindows.WeekKey(requestedAt) != ReminderWindows.WeekKey(now))
        {
            return null;
        }

        var total = weekly.Total > 0 ? weekly.Total
            : data.WeeklyLimit > 0 ? data.WeeklyLimit : UserProfile.WeeklyFallbackLimit;
        return weekly.Cur < total ? total - weekly.Cur : null;
    }
}
