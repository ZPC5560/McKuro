using System.Globalization;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.Wiki;
using McKuro.Core.Services.Gacha;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Notification;
using McKuro.Core.Services.Tower;
using McKuro.ViewModels;
using Microsoft.Extensions.Logging;

namespace McKuro.Services;

/// <summary>
/// 提醒调度器:后台周期检查各类提醒,经 <see cref="ReminderNotifier.Raise"/> 弹出悬浮通知
/// (除设置页外全局显示;同 Key 当日只弹一次,类别可在设置页关闭)——
/// <list type="bullet">
/// <item>活动临期:版本活动距结束 ≤3 天提醒,与活动页忽略名单互通(每 6 小时,按天去重)</item>
/// <item>登录状态:库街区/云鸣潮/攻略站会话校验,失效提醒「前往账号页」(每 2 小时,按天去重)</item>
/// <item>战歌同奏(周本):本周最后一天(周日/周一 4 点前)仍有剩余次数提醒(每小时,按周去重)</item>
/// <item>每日活跃度:19 点后仍为 0 提醒(每小时,按天去重)</item>
/// <item>赛季临期:逆境深塔 / 冥歌海墟 / 终焉矩阵剩余 ≤3 天且未满额完成时提醒(每 6 小时,按赛季去重)</item>
/// </list>
/// 检查失败静默(网络异常/风控不告警,避免误报);每日进度本地 SDK 数据优先,失败回退库街区接口。
/// </summary>
public sealed class ReminderScheduler : IDisposable
{
    private static readonly TimeSpan Cycle = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan LoginInterval = TimeSpan.FromHours(2);
    private static readonly TimeSpan ActivityInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// 赛季临期检查间隔。比活动临期(6 小时)保持同档:判据是"剩余毫秒",一天内跨过 3 天线的时刻
    /// 不固定,6 小时粒度最坏晚 6 小时提醒 —— 对还剩 3 天的窗口足够。
    /// </summary>
    private static readonly TimeSpan TowerInterval = TimeSpan.FromHours(6);

    /// <summary>活动临期阈值(与活动页共用 <see cref="ActivityReminderPolicy.ExpiringWindow"/>:距结束 ≤3 天)。</summary>
    private static TimeSpan ExpiringWindow => ActivityReminderPolicy.ExpiringWindow;

    /// <summary>等出口 IP 探测完成的上限:超时照常检查(单次失败静默,下一轮再试)。</summary>
    private static readonly TimeSpan NetworkInitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>首轮提醒在窗口打开后至少再等 2 秒:窗口 Opened 时首屏数据仍在加载,
    /// 立刻弹卡片会盖在还没初始化完的界面上。</summary>
    private static readonly TimeSpan FirstRoundDelay = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private DateTime _lastLogin;
    private DateTime _lastActivity;
    private DateTime _lastProgress;
    private DateTime _lastTower;

    /// <summary>
    /// 启动时的出口 IP 探测任务(可为 null = 不等)。库街区接口的 ip 头未就绪时可能触发风控,
    /// 首轮检查前最多等它 <see cref="NetworkInitTimeout"/>;探测失败/超时照常检查。
    /// </summary>
    private readonly Task? _networkInit;

    public ReminderScheduler(Task? networkInit = null)
        => _networkInit = networkInit;

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            // 首轮由 App 在主窗口 Opened 之后再 Start。窗口 Opened 只是窗口可渲染,
            // 首屏数据(主页/启动页)仍在加载 —— 立刻弹卡片会盖在没初始化完的界面上,
            // 所以先等固定 2 秒让界面稳定;同时等出口 IP 探测(库街区接口的 ip 头)完成,
            // 带超时兜底。签到提醒已取消,原先「等自动签到结束」的依赖一并移除。
            var settle = Task.Delay(FirstRoundDelay, ct);
            if (_networkInit is not null)
            {
                await Task.WhenAny(_networkInit, Task.Delay(NetworkInitTimeout, ct)).ConfigureAwait(false);
            }
            await settle.ConfigureAwait(false);
            using var timer = new PeriodicTimer(Cycle);
            while (true)
            {
                await RunDueChecksAsync(ct).ConfigureAwait(false);
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 正常退出(只认本调度器自己的取消;HttpClient 超时等其他取消已在 SafeAsync 内吞掉)
        }
        catch (Exception ex)
        {
            // 调度循环异常静默:提醒属辅助功能,不因轮询失败影响主程序
            Log()?.LogWarning(ex, "提醒调度循环异常退出");
        }
    }

    /// <summary>日志(容器未初始化时为 null,例如单测)。</summary>
    private static ILogger? Log()
        => AppServices.LoggerFactory?.CreateLogger<ReminderScheduler>();

    private async Task RunDueChecksAsync(CancellationToken ct)
    {
        var now = DateTime.Now;
        // 总开关关闭:连轮询都不做(省掉这条链路的网络请求与读数盘开销)。
        // 类别开关仍照旧参与判定:总开关重新打开后各类别按自身状态原样恢复。
        if (!AppServices.Settings.Current.NotifEnabled)
        {
            return;
        }
        var settings = AppServices.Settings.Current;
        // 各项检查彼此独立:并发执行,避免某一项的网络耗时拖慢其它提醒
        var due = new List<Task>(4);
        // 各项检查独立吞异常:单项失败(网络抖动)不影响其他提醒
        if (now - _lastLogin >= LoginInterval)
        {
            _lastLogin = now;
            foreach (var game in new[] { KuroGame.Waves, KuroGame.Punish })
                if (NotificationPreferences.IsEnabled(settings, NotificationKind.AccountSession, game))
                    due.Add(SafeAsync(() => CheckLoginAsync(game, ct), nameof(CheckLoginAsync), ct));
        }
        if (now - _lastActivity >= ActivityInterval)
        {
            _lastActivity = now;
            if (settings.WavesGameEnabled && settings.NotifActivityEnabled)
                due.Add(SafeAsync(() => CheckActivityAsync(ct), nameof(CheckActivityAsync), ct));
            if (settings.PunishGameEnabled && settings.PunishNotifActivityEnabled)
                due.Add(SafeAsync(() => CheckPunishActivityAsync(ct), nameof(CheckPunishActivityAsync), ct));
        }
        if (now - _lastProgress >= ProgressInterval
            && (ReminderWindows.IsDailyProgressDue(now) || settings.PunishGameEnabled && settings.PunishNotifSerumEnabled))
        {
            _lastProgress = now;
            if (settings.WavesGameEnabled)
                due.Add(SafeAsync(() => CheckDailyProgressAsync(ct), nameof(CheckDailyProgressAsync), ct));
            if (settings.PunishGameEnabled)
                due.Add(SafeAsync(() => CheckPunishDailyProgressAsync(ct), nameof(CheckPunishDailyProgressAsync), ct));
        }
        // 赛季临期(深塔/海墟/矩阵):不受时间窗限制,任何时刻剩余 ≤3 天都算(与活动临期同口径)
        if (settings.WavesGameEnabled && settings.NotifTowerEnabled && now - _lastTower >= TowerInterval)
        {
            _lastTower = now;
            due.Add(SafeAsync(() => CheckTowerSeasonAsync(ct), nameof(CheckTowerSeasonAsync), ct));
        }
        if (due.Count > 0)
        {
            await Task.WhenAll(due).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 单项检查失败静默(记日志)。只有调度器自身取消才向上抛:
    /// HttpClient.Timeout 触发的 <see cref="TaskCanceledException"/> 也是 <see cref="OperationCanceledException"/>,
    /// 若一律重抛,一次网络超时就会让整个提醒循环在本次会话内永久停止。
    /// </summary>
    private static async Task SafeAsync(Func<Task> check, string name, CancellationToken ct)
    {
        try
        {
            await check().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 单项检查失败静默(网络抖动/超时),下一轮再试
            Log()?.LogInformation("提醒检查 {Check} 失败: {Error}", name, ex.Message);
        }
    }

    /// <summary>登录状态:三个接口会话校验,失效各提醒一条(Key 含日期,当天只弹一次);
    /// 网络失败(返回 null/抛异常)不告警。</summary>
    private static async Task CheckLoginAsync(KuroGame game, CancellationToken ct)
    {
        var today = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        // 库街区:当前账号拉角色列表判定(与账号页同一非破坏性检查)
        var kuro = AppServices.KuroAccounts.ForGame(game);
        if (kuro is not null)
        {
            var gameId = game == KuroGame.Punish ? KuroGameType.Punish : KuroGameType.Waves;
            var gamer = await AppServices.Kuro.GetGamerAsync(kuro, (int)gameId, ct).ConfigureAwait(false);
            if (AppServices.KuroAccounts.ForGame(game) != kuro) return;
            // 服务端明确拒绝(非 null 但非 200)→ 会话失效;网络异常(含抛错/null)不告警
            if (gamer is not null && gamer is not { Code: 200, Data: not null })
            {
                AppServices.Reminders.Raise(
                    $"login:kuro:{game}:{kuro.UserId}:{today}",
                    NotificationKind.AccountSession,
                    LanguageService.Format(game == KuroGame.Punish ? "Notif.PunishLoginTitle" : "Notif.LoginKuroTitle"),
                    LanguageService.Format("Notif.LoginSessionExpired", gamer.Msg ?? $"code={gamer.Code}"),
                    NavigationKeys.Account, game);
            }
        }

        if (game == KuroGame.Punish) return;

        // 云鸣潮:静默校验(服务内部会续期轮换令牌并回存)
        if (AppServices.CloudGacha.HasSavedLogin)
        {
            var (status, msg) = await AppServices.CloudGacha.ValidateSessionAsync(ct).ConfigureAwait(false);
            if (status == CloudGachaStatus.LoginFailed)
            {
                AppServices.Reminders.Raise(
                    $"login:cloud:{today}",
                    NotificationKind.AccountSession,
                    LanguageService.Format("Notif.LoginCloudTitle"),
                    LanguageService.Format("Notif.LoginSessionExpired", msg ?? ""),
                    NavigationKeys.Account);
            }
        }

        // mcguide:轻量鉴权请求判定 x-token
        if (AppServices.Guide.HasToken)
        {
            var (valid, msg) = await AppServices.Guide.ValidateSessionAsync(ct).ConfigureAwait(false);
            if (valid == false)
            {
                AppServices.Reminders.Raise(
                    $"login:guide:{today}",
                    NotificationKind.AccountSession,
                    LanguageService.Format("Notif.LoginGuideTitle"),
                    LanguageService.Format("Notif.LoginSessionExpired", msg ?? ""),
                    NavigationKeys.Account);
            }
        }
    }

    /// <summary>
    /// 活动临期:<b>仅版本活动</b>距结束 ≤3 天提醒(按天去重)。
    /// <para>
    /// 换取活动(卡池)不再提醒:卡池到期是玩家预期内的轮换,不像版本活动结束会带走
    /// 限时内容;当年卡池那条分支反而是"忽略了活动、重开软件照样弹《活动即将结束》"的
    /// 来源(它一度没接忽略名单),索性整条下线,活动页卡池卡片上的忽略按钮与
    /// <c>pool:</c> Key 一并移除。
    /// </para>
    /// <para>
    /// 忽略名单键由 <see cref="ActivityReminderPolicy"/> 统一生成;每次检查都重新读设置,
    /// 用户本次运行期间刚点下的「忽略」才会立即生效。
    /// </para>
    /// </summary>
    private static async Task CheckActivityAsync(CancellationToken ct)
    {
        var now = DateTime.Now;
        // 忽略名单每次检查都重新读:用户可能在本次运行期间刚点过「忽略」,读启动时的快照会晚 6 小时才生效
        var ignored = AppServices.Settings.Current.IgnoredEndingActivityIds ?? [];

        // 版本活动(hot-content-side;Key 与活动页甘特条一致:标题|开始|结束)
        var hots = await AppServices.Wiki.GetEventDataAsync(WikiType.Waves, ct).ConfigureAwait(false);
        if (hots is not null)
        {
            foreach (var hot in hots.Where(h => h.CountDown?.DateRange is { Count: 2 }))
            {
                if (!TryParseRange(hot.CountDown!.DateRange!, out var start, out var end)
                    || !ActivityReminderPolicy.IsExpiring(end, now, ExpiringWindow))
                {
                    continue;
                }
                // 空标题的回退文案必须与活动页一致,否则按标题拼出来的 Key 对不上、忽略名单失效
                var displayTitle = hot.Title ?? LanguageService.Format("Activity.FallbackTitle");
                var key = ActivityReminderPolicy.VersionKey(displayTitle, start, end);
                if (ActivityReminderPolicy.IsIgnored(ignored, key))
                {
                    continue;
                }
                AppServices.Reminders.Raise(
                    $"act:{key}",
                    NotificationKind.ActivityEnding,
                    LanguageService.Format("Notif.ActivityTitle"),
                    LanguageService.Format("Notif.ActivityMessage",
                        displayTitle, ActivityViewModel.FormatRemaining(end - now), end.ToString("MM-dd")),
                    NavigationKeys.Activity);
            }
        }
    }

    private static async Task CheckPunishActivityAsync(CancellationToken ct)
    {
        var now = DateTime.Now;
        var serverNow = ReminderWindows.ToServerTime(now);
        var page = await AppServices.Wiki.GetPunishActivityPageAsync(now, ct).ConfigureAwait(false);
        if (page is null) return;
        foreach (var item in page.VersionActivities)
        {
            if (item.Start > serverNow || !ActivityReminderPolicy.IsExpiring(item.End, serverNow, ExpiringWindow)) continue;
            var key = "punish:" + ActivityReminderPolicy.VersionKey(item.Title, item.Start, item.End);
            if (ActivityReminderPolicy.IsIgnored(AppServices.Settings.Current.IgnoredEndingActivityIds, key)) continue;
            AppServices.Reminders.Raise(
                $"act:{key}",
                NotificationKind.ActivityEnding,
                LanguageService.Format("Notif.PunishActivityTitle"),
                LanguageService.Format("Notif.ActivityMessage",
                    item.Title, ActivityViewModel.FormatRemaining(item.End - serverNow), item.End.ToString("MM-dd")),
                NavigationKeys.Activity, KuroGame.Punish);
        }
    }

    /// <summary>每日进度:活跃度 19 点后为 0 / 战歌同奏(周本)最后一天仍有剩余(本地 SDK 数据优先,省接口)。</summary>
    private static async Task CheckDailyProgressAsync(CancellationToken ct)
    {
        var requestedAt = DateTime.Now;
        var settings = AppServices.Settings.Current;
        var boundKey = settings.HomeBoundAccountId;
        var accountId = settings.CurrentKuroUserId;
        if (!(settings.NotifLivenessEnabled && ReminderWindows.IsLivenessReminderTime(requestedAt))
            && !(settings.NotifWeeklyEnabled && ReminderWindows.IsWeeklyLastDay(requestedAt)))
        {
            return;
        }

        // 与首页一致:绑定时只查该角色,不能在查询失败时拿其他角色的未完成数据发提醒。
        var data = string.IsNullOrEmpty(boundKey)
            ? await AppServices.LocalDaily.GetDailyDataAsync(ct).ConfigureAwait(false)
              ?? await AppServices.DailyData.GetDailyDataAsync(ct).ConfigureAwait(false)
            : await AppServices.LocalDaily.GetDailyDataForAsync(boundKey, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var current = AppServices.Settings.Current;
        if (data is null || current.HomeBoundAccountId != boundKey || current.CurrentKuroUserId != accountId)
        {
            return;
        }
        var now = DateTime.Now;

        // 每日活跃度:19 点后仍为 0 提醒(按天去重)
        var liveness = data.LivenessData;
        if (liveness is not null
            && current.NotifLivenessEnabled
            && ReminderWindows.IsLivenessReminderTime(now)
            && ReminderWindows.DayKey(requestedAt) == ReminderWindows.DayKey(now)
            && liveness.Cur <= 0)
        {
            var limit = data.LivenessLimit > 0 ? data.LivenessLimit : 100;
            AppServices.Reminders.Raise(
                // 按游戏日(服务器 UTC+8、4 点重置)去重,与本机时区无关
                $"progress:liveness:{ReminderWindows.DayKey(now)}",
                NotificationKind.DailyLiveness,
                LanguageService.Format("Notif.LivenessTitle"),
                LanguageService.Format("Notif.LivenessMessage", limit),
                NavigationKeys.Home);
        }

        // 战歌同奏(周本):仅确认该角色本周还有剩余次数时提醒。
        if (current.NotifWeeklyEnabled
            && WeeklyReminderPolicy.RemainingToRemind(data, requestedAt, now) is { } remaining)
        {
            AppServices.Reminders.Raise(
                $"progress:weekly:{ReminderWindows.WeekKey(now)}:{data.RoleId}",
                NotificationKind.WeeklyBoss,
                LanguageService.Format("Notif.WeeklyTitle"),
                LanguageService.Format("Notif.WeeklyMessage", remaining),
                NavigationKeys.Home);
        }
    }

    private static async Task CheckPunishDailyProgressAsync(CancellationToken ct)
    {
        var requestedAt = DateTime.Now;
        var settings = AppServices.Settings.Current;
        if (!settings.PunishNotifSerumEnabled
            && !(settings.PunishNotifLivenessEnabled && ReminderWindows.IsLivenessReminderTime(requestedAt))) return;
        var bound = settings.PunishHomeBoundCommanderId;
        var commander = settings.PunishSelectedCommanderId;
        var account = AppServices.KuroAccounts.ForGame(KuroGame.Punish);
        PunishProgress? activity;
        PunishProgress? serum;
        string owner;
        if (bound.StartsWith("loc:", StringComparison.Ordinal))
        {
            var local = await AppServices.LocalPunishDaily.GetDailyDataForAsync(bound[4..], ct).ConfigureAwait(false);
            if (local is null) return;
            owner = bound;
            activity = local.ActivenessUnlocked
                ? new PunishProgress { Current = local.Activeness, Total = local.ActivenessTotal } : null;
            serum = new PunishProgress { Current = local.ActionPoint, Total = local.ActionPointTotal };
        }
        else
        {
            if (account is null) return;
            var commanders = await AppServices.PunishCommanders.GetCommandersAsync(account, false, ct).ConfigureAwait(false);
            var selected = bound.StartsWith("cmd:", StringComparison.Ordinal)
                ? commanders?.FirstOrDefault(role => PunishCommanderService.KeyOf(role) == bound[4..])
                : AppServices.PunishCommanders.SelectedFrom(commanders);
            if (selected is null) return;
            var daily = await AppServices.Kuro.GetPunishDailyAsync(account, selected, ct).ConfigureAwait(false);
            if (daily is null) return;
            owner = PunishCommanderService.KeyOf(selected);
            activity = daily.Activity;
            serum = daily.Serum;
        }
        var now = DateTime.Now;
        var current = AppServices.Settings.Current;
        if (AppServices.KuroAccounts.ForGame(KuroGame.Punish) != account
            || current.PunishHomeBoundCommanderId != bound || current.PunishSelectedCommanderId != commander
            || ReminderWindows.DayKey(requestedAt) != ReminderWindows.DayKey(now)) return;
        var key = $"{owner}:{ReminderWindows.DayKey(now)}";
        if (ReminderWindows.IsLivenessReminderTime(now) && activity is { Current: 0, Total: > 0 })
        {
            AppServices.Reminders.Raise(
                $"progress:pgr-liveness:{key}",
                NotificationKind.DailyLiveness,
                LanguageService.Format("Notif.PunishLivenessTitle"),
                LanguageService.Format("Notif.LivenessMessage", activity.Total),
                NavigationKeys.Home, KuroGame.Punish);
        }
        if (serum is { Total: > 0 } && serum.Current >= serum.Total)
        {
            AppServices.Reminders.Raise(
                $"progress:pgr-serum:{key}",
                NotificationKind.SerumFull,
                LanguageService.Format("Notif.SerumTitle"),
                LanguageService.Format("Notif.SerumMessage", serum.Current, serum.Total),
                NavigationKeys.Home, KuroGame.Punish);
        }
    }

    /// <summary>
    /// 赛季临期:逆境深塔 / 冥歌海墟 / 终焉矩阵剩余 ≤3 天且未满额完成时各提醒一条。
    /// <para>
    /// 三类共用一次快照刷新和拉取(<see cref="TowerService.GetSeasonSnapshotAsync"/>),
    /// 各自独立判定与去重 —— 一项失败只少那一项的提醒,不会连坐。
    /// </para>
    /// <para>
    /// 去重 Key 用「玩法 + 赛季结束日期 + 角色」:<b>按天去重本身由台账负责</b>
    /// (判据含当天日期),所以最后 3 天里每天各提醒一次(与活动临期同节奏);
    /// 而赛季一旦翻新,结束日期变了 Key 也就变了,不会被上一期的旧记录吞掉新一期。
    /// </para>
    /// <para>
    /// 曾经把「结束时刻精确到小时」也拼进 Key —— 那是错的:剩余毫秒在两次检查之间会漂移,
    /// 落在整点边界附近时归整结果会翻到下一个小时,同一天内凭空换出第二个 Key、弹第二遍。
    /// </para>
    /// </summary>
    private static async Task CheckTowerSeasonAsync(CancellationToken ct)
    {
        var settings = AppServices.Settings.Current;
        var accountId = settings.CurrentKuroUserId;
        var roleId = settings.RoleId;
        var snapshot = await AppServices.Tower.GetSeasonSnapshotAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var current = AppServices.Settings.Current;
        if (!string.IsNullOrEmpty(snapshot.Error) || current.CurrentKuroUserId != accountId || current.RoleId != roleId)
        {
            // 未取得新快照或请求期间切换了账号/角色,都不提醒。
            return;
        }
        var now = DateTime.Now;

        // 逆境深塔用当期深境区成绩确认是否需要提醒;海墟和矩阵沿用各自的进度规则。
        RaiseIfExpiring(
            TowerReminderPolicy.EvaluateDeepTower(now, snapshot.Tower),
            LanguageService.Format("Notif.TowerDeepTitle"), snapshot.RoleId);
        RaiseIfExpiring(
            TowerReminderPolicy.Evaluate(
                TowerKind.Slash, now, snapshot.Slash?.SeasonEndTime,
                TowerReminderPolicy.SlashScore(snapshot.Slash)),
            LanguageService.Format("Notif.TowerSlashTitle"), snapshot.RoleId);
        RaiseIfExpiring(
            TowerReminderPolicy.Evaluate(
                TowerKind.Matrix, now, snapshot.Matrix?.EndTime,
                TowerReminderPolicy.MatrixModes(snapshot.Matrix)),
            LanguageService.Format("Notif.TowerMatrixTitle"), snapshot.RoleId);
    }

    /// <summary>把一条临期判定落成悬浮提醒(判定为 null 时什么都不做)。</summary>
    private static void RaiseIfExpiring(TowerSeasonExpiry? expiry, string title, string roleId)
    {
        if (expiry is null)
        {
            return;
        }
        // 进度文案:有可判定的完成度才带上"已完成 X/Y",否则只说还剩多久
        var message = expiry.Progress is { } p
            ? LanguageService.Format("Notif.TowerMessageWithProgress",
                FormatTowerRemaining(expiry.Remaining), p.Done, p.Total, TowerProgressUnitSuffix(p.Unit))
            : LanguageService.Format("Notif.TowerMessage", FormatTowerRemaining(expiry.Remaining));
        AppServices.Reminders.Raise(
            TowerReminderPolicy.ReminderKey(expiry, roleId),
            NotificationKind.TowerEnding,
            title,
            message,
            // 带上页签序号:三类玩法共用「塔」页,只给 Tower 会一律停在深塔页签
            TowerReminderPolicy.TowerNavKey(expiry.Kind));
    }

    /// <summary>
    /// 剩余时长短语(自带前后空格与"后",直接嵌进 <c>Notif.TowerMessage*</c> 的 {0})。
    /// <para>
    /// 文案整体由语言包拼装,所以这里只产出「 3 天 2 小时后」「 5 小时后」「不到 1 小时」这样的片段:
    /// 中文模板写成「本期还剩{0}结束」,前导空格由本方法提供 —— 否则会出现"还剩不到 1 小时"
    /// 与"还剩 3 小时后"两处空格数量不一致。
    /// </para>
    /// <para>整点天数不给"0 小时"(「3 天 0 小时后」读起来像 bug),改用 <c>Notif.TowerRemainDaysExact</c>。</para>
    /// </summary>
    internal static string FormatTowerRemaining(TimeSpan remaining)
    {
        if (remaining.TotalDays >= 1)
        {
            var days = (int)remaining.TotalDays;
            return remaining.Hours == 0
                ? LanguageService.Format("Notif.TowerRemainDaysExact", days)
                : LanguageService.Format("Notif.TowerRemainDays", days, remaining.Hours);
        }
        if (remaining.TotalHours >= 1)
        {
            return LanguageService.Format("Notif.TowerRemainHours", (int)remaining.TotalHours);
        }
        return LanguageService.Format("Notif.TowerRemainSoon");
    }

    /// <summary>进度单位文案(星/分/模式)。</summary>
    private static string TowerProgressUnitSuffix(TowerProgressUnit unit)
        => LanguageService.Format(unit switch
        {
            TowerProgressUnit.Stars => "Notif.TowerUnitStars",
            TowerProgressUnit.Score => "Notif.TowerUnitScore",
            _ => "Notif.TowerUnitModes",
        });

    private static bool TryParseRange(IReadOnlyList<string> range, out DateTime start, out DateTime end)
    {
        start = default;
        end = default;
        if (DateTime.TryParse(range[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var s)
            && DateTime.TryParse(range[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var e))
        {
            start = s;
            end = e;
            return true;
        }
        return false;
    }

    public void Dispose()
    {
        // 只取消,不立即 Dispose:后台循环此刻可能仍在 WaitForNextTickAsync / 网络请求里
        // 使用这个 token,释放 CTS 后再触到 token 会抛 ObjectDisposedException(竞态窗口内偶发),
        // 虽然循环里吞掉了异常,但那类异常会掩盖真实的关闭问题。
        // 进程退出时 CTS 由 GC 回收;等到循环真正结束再释放没有收益,故这里不做 Dispose。
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 重复 Dispose:忽略
        }
    }
}
