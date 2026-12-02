using System.Globalization;

namespace McKuro.Core.Services.Notification;

/// <summary>
/// 活动临期提醒的判定口径与稳定 Key(纯函数,提醒调度器与活动页共用)。
/// <para>
/// Key 的拼法必须只有一处实现:此前调度器与活动页各写一份
/// <c>$"{标题}|{开始:yyyyMMddHHmm}|{结束:yyyyMMddHHmm}"</c>,
/// 任一处的格式漂移都会让"在活动页忽略了活动、重新打开软件照样弹《活动即将结束》"。
/// </para>
/// <para>
/// <b>Key 里带的是"已本地化的显示名"</b>(调用方负责把空标题替换成 fallback 文案),
/// 不是原始字段:历史忽略名单就是按这个格式落盘的,改成原始字段会让老用户的忽略记录
/// 全部失效、把早就忽略过的活动重新弹一遍。代价是切换界面语言后 Key 会变,这与
/// Key 引入时(1.3.x)的行为一致,本次不动。
/// </para>
/// <para>
/// 换取活动(卡池)不再参与临期提醒:卡池到期是玩家预期内的轮换,与版本活动结束的
/// "错过就没"性质不同,当年为它补的忽略链路(卡池卡片忽略按钮 / <c>pool:</c> 前缀 Key)
/// 已移除;老设置里残留的 <c>pool:</c> 记录由 <see cref="PruneExpired"/> 顺手清掉。
/// </para>
/// </summary>
public static class ActivityReminderPolicy
{
    /// <summary>临期阈值:距结束 ≤3 天(活动页标红、提醒调度器、深塔赛季临期三处同口径)。</summary>
    public static readonly TimeSpan ExpiringWindow = TimeSpan.FromDays(3);

    /// <summary>
    /// 已下线的卡池提醒 Key 前缀:<b>只用于清理</b>老设置里残留的记录,不再生成此类 Key。
    /// </summary>
    public const string LegacyPoolKeyPrefix = "pool:";

    /// <summary>
    /// 是否临期:尚未结束(end ≥ now)且剩余时长不超过 <paramref name="window"/>。
    /// <para>刚结束那一刻(end == now)仍算临期 —— 与调度器原判据 <c>end &lt; now → 跳过</c> 一致。</para>
    /// </summary>
    public static bool IsExpiring(DateTime end, DateTime now, TimeSpan? window = null)
        => end >= now && end - now <= (window ?? ExpiringWindow);

    /// <summary>版本活动 Key(标题 + 起止时间;活动页甘特条与提醒调度器必须一致)。</summary>
    public static string VersionKey(string? displayTitle, DateTime start, DateTime end)
        => Compose(displayTitle, start, end);

    /// <summary>该 Key 是否已在忽略名单内(<paramref name="ignored"/> 为 null 视为空名单)。</summary>
    public static bool IsIgnored(IEnumerable<string>? ignored, string key)
        => ignored is not null && ignored.Contains(key, StringComparer.Ordinal);

    /// <summary>
    /// 清掉「活动已经结束一段时间」的忽略记录,返回新列表(顺序保持,重复项去除)。
    /// <para>
    /// 判据只看 Key 里自带的结束时刻(<c>名称|开始|结束</c> 的末段),<b>不依赖当前页看到了什么</b> ——
    /// 旧实现按"当前页是否可见"裁剪,一旦接口某次少返回一条、或只加载到其中一类数据,
    /// 用户的忽略记录就被永久抹掉,下次又弹。这类失败对用户是无声的,所以宁可让记录多留几天。
    /// </para>
    /// <para>无法解析的 Key 一律保留:宁可留垃圾,也不要误删用户刚点下的忽略。</para>
    /// <para>唯一会无条件丢弃的是 <see cref="LegacyPoolKeyPrefix"/> 下线的卡池记录 ——
    /// 那条提醒链路已不存在,留着只是死数据(不解析、也不参与任何判定)。</para>
    /// </summary>
    public static List<string> PruneExpired(IEnumerable<string>? ignored, DateTime now, TimeSpan? retention = null)
    {
        var kept = new List<string>();
        if (ignored is null)
        {
            return kept;
        }
        var cutoff = now - (retention ?? DefaultIgnoreRetention);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in ignored)
        {
            if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
            {
                continue;
            }
            // 卡池提醒已下线:前缀记录直接清理(见 summary)
            if (key.StartsWith(LegacyPoolKeyPrefix, StringComparison.Ordinal))
            {
                continue;
            }
            // 解析不出结束时刻就保留(见 summary)
            if (TryReadEnd(key, out var end) && end < cutoff)
            {
                continue;
            }
            kept.Add(key);
        }
        return kept;
    }

    /// <summary>忽略记录在活动结束后继续保留的时长(活动结束后本就再无提醒,留几天只是容错)。</summary>
    public static readonly TimeSpan DefaultIgnoreRetention = TimeSpan.FromDays(7);

    /// <summary>从 Key 末段读取活动结束时刻(<c>名称|开始|结束</c>;名称本身可能含分隔符,故从尾部取)。</summary>
    private static bool TryReadEnd(string key, out DateTime end)
    {
        end = default;
        var lastSep = key.LastIndexOf('|');
        if (lastSep < 0 || lastSep + 1 >= key.Length)
        {
            return false;
        }
        return DateTime.TryParseExact(key[(lastSep + 1)..], "yyyyMMddHHmm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out end);
    }

    private static string Compose(string? displayName, DateTime start, DateTime end)
        => $"{displayName ?? ""}|{Stamp(start)}|{Stamp(end)}";

    private static string Stamp(DateTime time)
        => time.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
}
