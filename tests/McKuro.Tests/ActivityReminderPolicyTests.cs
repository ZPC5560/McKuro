using McKuro.Core.Services.Notification;

namespace McKuro.Tests;

/// <summary>
/// 活动临期提醒的判定与 Key 测试。
/// <para>
/// 回归背景:活动页的「忽略」按钮与提醒调度器的忽略名单判定曾是两套代码,Key 各写一份,
/// 任一处的格式漂移都会让用户"忽略了活动、重开软件照样弹《活动即将结束》"。
/// 本测试把 Key 拼法、临期口径、以及"卡池不再提醒"这件事钉住。
/// </para>
/// </summary>
public class ActivityReminderPolicyTests
{
    private static readonly DateTime Now = new(2026, 11, 9, 20, 0, 0, DateTimeKind.Unspecified);

    [Fact]
    public void VersionKey_Matches_Legacy_Pipe_Format()
    {
        // 历史忽略名单就是按这个格式落盘的:改格式会让老用户的忽略记录全部失效
        var key = ActivityReminderPolicy.VersionKey("朝月赠礼",
            new DateTime(2026, 9, 30, 11, 0, 0), new DateTime(2026, 11, 11, 3, 59, 0));
        Assert.Equal("朝月赠礼|202609301100|202611110359", key);
    }

    /// <summary>
    /// 换取活动(卡池)的临期提醒已下线(见 <see cref="ActivityReminderPolicy"/> 说明):
    /// 不得再声明生成卡池 Key 的公开入口,只保留清理用的前缀常量。
    /// </summary>
    [Fact]
    public void Pool_Reminder_Key_Factory_Was_Removed()
    {
        var poolKeyFactory = typeof(ActivityReminderPolicy)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .FirstOrDefault(m => m.Name is "PoolKey" or "PoolReminderKey");

        Assert.Null(poolKeyFactory);
        // 前缀常量必须还在:老设置里的 pool: 残留靠它识别并清理
        Assert.Equal("pool:", ActivityReminderPolicy.LegacyPoolKeyPrefix);
    }

    [Fact]
    public void VersionKey_Fallback_Title_Still_Produces_Stable_Key()
    {
        // 空标题的回退文案由调用方传入(活动页与调度器必须给同一份文案)
        var start = new DateTime(2026, 11, 1, 4, 0, 0);
        var end = new DateTime(2026, 11, 10, 3, 59, 0);
        Assert.Equal("活动|202611010400|202611100359",
            ActivityReminderPolicy.VersionKey("活动", start, end));
        Assert.Equal("|202611010400|202611100359",
            ActivityReminderPolicy.VersionKey(null, start, end));
    }

    [Theory]
    [InlineData(0, true)]      // 恰好结束这一刻仍算临期(与调度器 end < now 才跳过一致)
    [InlineData(1, true)]      // 1 小时
    [InlineData(72, true)]     // 恰好 3 天
    [InlineData(73, false)]    // 超出 3 天
    public void IsExpiring_Uses_Three_Day_Window_And_Includes_End_Instant(int hoursFromNow, bool expected)
    {
        Assert.Equal(expected, ActivityReminderPolicy.IsExpiring(Now.AddHours(hoursFromNow), Now));
    }

    [Fact]
    public void IsExpiring_Rejects_Already_Ended()
    {
        Assert.False(ActivityReminderPolicy.IsExpiring(Now.AddHours(-1), Now));
    }

    [Fact]
    public void IsIgnored_Handles_Null_List_And_Exact_Match()
    {
        var key = ActivityReminderPolicy.VersionKey("存帧",
            new DateTime(2026, 10, 22, 10, 0, 0), new DateTime(2026, 11, 11, 11, 59, 0));

        Assert.False(ActivityReminderPolicy.IsIgnored(null, key));
        Assert.False(ActivityReminderPolicy.IsIgnored([], key));
        Assert.True(ActivityReminderPolicy.IsIgnored([key], key));

        // 只是"同名不同期"也不能互相命中(活动换期后旧忽略记录不该压住新一期)
        var nextSeason = ActivityReminderPolicy.VersionKey("存帧",
            new DateTime(2026, 11, 20, 10, 0, 0), new DateTime(2026, 12, 10, 11, 59, 0));
        Assert.False(ActivityReminderPolicy.IsIgnored([nextSeason], key));
    }

    [Fact]
    public void PruneExpired_Keeps_Active_And_Recently_Ended_Records()
    {
        var stillRunning = ActivityReminderPolicy.VersionKey("进行中",
            Now.AddDays(-5), Now.AddDays(2));
        var justEnded = ActivityReminderPolicy.VersionKey("刚结束",
            Now.AddDays(-10), Now.AddDays(-1));   // 结束 1 天,仍在保留期内
        var longEnded = ActivityReminderPolicy.VersionKey("早就结束",
            Now.AddDays(-30), Now.AddDays(-10));  // 结束 10 天,超出 7 天保留期

        var kept = ActivityReminderPolicy.PruneExpired([stillRunning, justEnded, longEnded], Now);

        Assert.Equal([stillRunning, justEnded], kept);
    }

    /// <summary>
    /// 老设置里残留的卡池记录(<c>pool:</c> 前缀)即使还在保留期内也必须清掉:
    /// 那条提醒链路已经不存在,留着是永远不再生效的死数据。
    /// </summary>
    [Fact]
    public void PruneExpired_Drops_Legacy_Pool_Records_Even_Within_Retention()
    {
        var version = ActivityReminderPolicy.VersionKey("进行中", Now.AddDays(-5), Now.AddDays(2));
        // 结束时刻还在未来,若按结束时刻判断必然被保留 —— 只有前缀能把它挑出来
        var legacyPool = ActivityReminderPolicy.LegacyPoolKeyPrefix + version;

        var kept = ActivityReminderPolicy.PruneExpired([version, legacyPool], Now);

        Assert.Equal([version], kept);
    }

    [Fact]
    public void PruneExpired_Keeps_Unparsable_Keys()
    {
        // 判不准就保留:误删用户的忽略记录会直接变成"又弹一次",比留垃圾严重得多
        var kept = ActivityReminderPolicy.PruneExpired(["这不是合法 Key", ""], Now);
        Assert.Equal(["这不是合法 Key"], kept);
    }

    [Fact]
    public void PruneExpired_Removes_Duplicates_And_Handles_Null()
    {
        var key = ActivityReminderPolicy.VersionKey("活动", Now.AddDays(-1), Now.AddDays(1));
        Assert.Equal([key], ActivityReminderPolicy.PruneExpired([key, key], Now));
        Assert.Empty(ActivityReminderPolicy.PruneExpired(null, Now));
    }

    [Fact]
    public void PruneExpired_Reads_End_From_Tail_When_Name_Contains_Separator()
    {
        // 活动名里本身可能带 "|":结束时刻必须从末段读,不能按第一个分隔符切
        var key = ActivityReminderPolicy.VersionKey("A|B", Now.AddDays(-1), Now.AddDays(1));
        Assert.Single(ActivityReminderPolicy.PruneExpired([key], Now));
    }
}
