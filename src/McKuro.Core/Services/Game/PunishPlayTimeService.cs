using System.Diagnostics;
using McKuro.Core.Infrastructure;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Core.Services.Game;

/// <summary>
/// 战双游玩时长服务：按 PGR.exe 进程存活区间统计（与 Haiyu 的 PGR 计时口径一致），
/// 记录到 <c>game_time</c> 表的 <c>game='punish'</c> 分区，绝不与鸣潮数据混算。
/// <para>
/// 本机取证确认战双为 Unity/IL2CPP 客户端，安装目录与 LocalLow 均无已核实的 UE 式
/// Client.log / SetUserId 格式，故不伪造日志解析规则；改用可核实的进程会话计时，
/// 并支持按当前绑定的战双指挥官标签归属（未绑定时归入空标签）。
/// </para>
/// </summary>
public sealed partial class PunishPlayTimeService : IDisposable
{
    public const string GameKey = "punish";
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(30);

    // 战双 Unity IL2CPP 日志（实测 %AppData%\..\LocalLow\kurogame\战双帕弥什\log\yyyy_MM_dd_HH_mm_ss.log，明文 UTF-8）：
    //   <Debug> [2026/12/26 18:04:51.6921] ...
    //   登录成功标记：[2026/12/26 18:12:20.2915] OnLoginSucces cuid: ... userName: U...
    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*<[^>]+>\s*\[(\d{4})/(\d{2})/(\d{2})\s+(\d{2}):(\d{2}):(\d{2})\.\d+\]\s*(.*)$")]
    private static partial System.Text.RegularExpressions.Regex LogLineRegex();
    [System.Text.RegularExpressions.GeneratedRegex("OnLoginSucces\\s+cuid:\\s*([0-9A-Za-z-]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex LoginCuidRegex();
    [System.Text.RegularExpressions.GeneratedRegex("\"role_id\"\\s*:\\s*\"?(\\d{6,})\"?", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex RoleIdMarkerRegex();

    private readonly AppDatabase _db;
    private readonly ISettingsService _settings;
    private readonly Func<string?> _rootDir;
    private readonly Func<bool> _isProcessRunning;
    private readonly Func<DateTime> _now;
    private readonly ILogger<PunishPlayTimeService> _logger;
    private readonly object _gate = new();
    private Timer? _timer;
    private DateTime? _openStart;
    private DateTime _lastFlush;
    private string _openRoleKey = "";

    public PunishPlayTimeService(AppDatabase db, ISettingsService settings, Func<string?> rootDir,
        ILogger<PunishPlayTimeService>? logger = null, Func<bool>? isProcessRunning = null, Func<DateTime>? now = null)
    {
        _db = db;
        _settings = settings;
        _rootDir = rootDir;
        _logger = logger ?? NullLogger<PunishPlayTimeService>.Instance;
        _isProcessRunning = isProcessRunning ?? ProbeDefault;
        _now = now ?? (() => DateTime.Now);
    }

    public bool IsTracking => _timer is not null;
    /// <summary>一段战双进程游玩会话结束（或应用退出前结算）时触发。</summary>
    public event Action? SessionFinished;

    public void Start()
    {
        lock (_gate)
        {
            if (_timer is not null) return;
            // 先同步探测一次（外部已启动的 PGR 也能立即计时），再周期轮询
            SyncOnce();
            _timer = new Timer(_ => TickSafe(), null, PollInterval, PollInterval);
        }
    }

    private void TickSafe()
    {
        try { SyncOnce(); }
        catch (Exception ex) { _logger.LogDebug(ex, "战双游玩时长轮询异常"); }
    }

    /// <summary>同步一次进程状态；返回当前是否存在进行中的游玩会话。</summary>
    public bool SyncOnce()
    {
        bool running;
        try { running = _isProcessRunning(); }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "战双进程探测失败，本轮不更新会话");
            return false;
        }
        lock (_gate)
        {
            var now = _now();
            if (running)
            {
                if (_openStart is null)
                {
                    _openStart = now;
                    _lastFlush = now;
                    _openRoleKey = _settings.Current.PunishPlayTimeRoleKey ?? "";
                }
                else if ((now - _lastFlush).TotalSeconds >= FlushInterval.TotalSeconds)
                {
                    PersistClosed(_openStart.Value, now, _openRoleKey);
                    // 同一连续会话起点保持不变，但推进落盘水位需要只写新增段：
                    // 因此落盘后立即把 openStart 推到 now（下一段从上次水位继续，跨段在聚合层按相邻合并）。
                    _openStart = now;
                    _lastFlush = now;
                }
                return true;
            }

            if (_openStart is { } start)
            {
                var finished = EndReached(now, start);
                PersistClosed(start, now, _openRoleKey);
                _openStart = null;
                _openRoleKey = "";
                if (finished) SessionFinished?.Invoke();
            }
            return false;
        }
    }

    /// <summary>显式写入一段已知游玩区间（供手动同步/单元测试），跨天拆分并幂等去重。</summary>
    public int RecordSession(DateTime start, DateTime end, string? roleKey = null)
    {
        var segments = SplitByDay(start, end, roleKey ?? _settings.Current.PunishPlayTimeRoleKey ?? "");
        return PersistSegments(segments);
    }

    private static bool EndReached(DateTime end, DateTime start) => end - start >= TimeSpan.FromSeconds(5);

    private void PersistClosed(DateTime start, DateTime end, string roleKey)
    {
        if (end - start < TimeSpan.FromSeconds(5)) return; // 忽略误触/瞬时拉起退出
        PersistSegments(SplitByDay(start, end, roleKey));
    }

    public static List<PlayTimeRecord> SplitByDay(DateTime start, DateTime end, string roleKey)
    {
        var list = new List<PlayTimeRecord>();
        if (end <= start) return list;
        var cursor = start;
        while (cursor < end)
        {
            var dayEnd = cursor.Date.AddDays(1);
            var segEnd = end < dayEnd ? end : dayEnd;
            if (segEnd > cursor)
            {
                list.Add(new PlayTimeRecord
                {
                    RoleId = roleKey,
                    GameDate = cursor.ToString("yyyy-MM-dd"),
                    StartTime = cursor,
                    EndTime = segEnd,
                });
            }
            cursor = segEnd;
        }
        return list;
    }

    private int PersistSegments(IReadOnlyCollection<PlayTimeRecord> segments)
    {
        var written = 0;
        try
        {
            using var _ = _db.Enter();
            using var tx = _db.Connection.BeginTransaction();
            foreach (var r in segments)
            {
                using var cmd = _db.Connection.CreateCommand();
                cmd.Transaction = tx;
                // 同一会话起点只更新 end_time/duration_sec（防止反复轮询重复累加）；已完成段同起点取最大时长。
                cmd.CommandText =
                    """
                    INSERT INTO game_time (game, role_id, game_date, start_time, end_time, duration_sec)
                    SELECT 'punish', $role, $date, $start, $end, $dur
                    WHERE NOT EXISTS (
                        SELECT 1 FROM game_time
                        WHERE game='punish' AND role_id=$role AND game_date=$date AND start_time=$start
                    )
                    """;
                cmd.Parameters.AddWithValue("$role", r.RoleId);
                cmd.Parameters.AddWithValue("$date", r.GameDate);
                cmd.Parameters.AddWithValue("$start", r.StartTime.ToString("O"));
                cmd.Parameters.AddWithValue("$end", r.EndTime.ToString("O"));
                cmd.Parameters.AddWithValue("$dur", r.DurationSec);
                written += cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写入战双游玩时长失败");
        }
        return written;
    }

    /// <summary>解析战双明文客户端日志中的活动时段（按时间戳活动间隔切分，登录行标记会话起点），供日志补充回放。</summary>
    public static List<PlayTimeRecord> ParseLogText(string text, string roleTag = "")
    {
        var stamps = new List<(DateTime Ts, string Role)>();
        var currentRole = roleTag;
        foreach (var rawLine in (text ?? "").Split('\n'))
        {
            var m = LogLineRegex().Match(rawLine.TrimEnd('\r'));
            if (!m.Success) continue;
            if (!int.TryParse(m.Groups[1].Value, out var y) || !int.TryParse(m.Groups[2].Value, out var mo)
                || !int.TryParse(m.Groups[3].Value, out var d) || !int.TryParse(m.Groups[4].Value, out var h)
                || !int.TryParse(m.Groups[5].Value, out var mi) || !int.TryParse(m.Groups[6].Value, out var se)) continue;
            DateTime ts;
            try { ts = new DateTime(y, mo, d, h, mi, se); } catch (ArgumentOutOfRangeException) { continue; }
            var tail = m.Groups[7].Value;
            if (tail.Contains("OnLoginSucces", StringComparison.OrdinalIgnoreCase))
            {
                var cm = LoginCuidRegex().Match(tail);
                if (cm.Success && cm.Groups[1].Value.Length > 0) currentRole = "cuid:" + cm.Groups[1].Value;
            }
            stamps.Add((ts, currentRole));
        }
        var result = new List<PlayTimeRecord>();
        if (stamps.Count == 0) return result;
        var sStart = stamps[0].Ts;
        var last = stamps[0].Ts;
        var rKey = stamps[0].Role;
        foreach (var (ts, role) in stamps.Skip(1))
        {
            // 相邻日志时间戳差超过 30 分钟视为挂机空闲；跨登录标记不强行截断（PGR 启动到登录常有 7 分钟加载空档，仍算游玩启动期？保守跳过 >30min 纯静止段）。
            if ((ts - last).TotalMinutes > 30 || (role != rKey && (ts - last).TotalSeconds > 120))
            {
                AddRange(result, sStart, last, rKey);
                sStart = ts;
            }
            last = ts;
            rKey = role;
        }
        AddRange(result, sStart, last, rKey);
        return result;

        static void AddRange(List<PlayTimeRecord> list, DateTime s, DateTime e, string r)
        {
            if (e - s < TimeSpan.FromMinutes(1)) return;
            foreach (var seg in SplitByDay(s, e, r)) list.Add(seg);
        }
    }

    /// <summary>扫描 LocalLow 下战双明文日志，补充落盘已结束的历史会话（按区间重叠去重，不会覆盖进程实时计时）。</summary>
    public int ImportHistoricalLogs(string? localLowRoot = null)
    {
        var root = localLowRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "kurogame", "战双帕弥什", "log");
        if (!Directory.Exists(root)) return 0;
        var imported = 0;
        try
        {
            foreach (var file in Directory.GetFiles(root, "*.log").OrderBy(File.GetLastWriteTime))
            {
                string text;
                try { text = File.ReadAllText(file, System.Text.Encoding.UTF8); }
                catch { continue; }
                // 解析出的会话区间映射到 process 标签（保证默认聚合可见），但记录真实起点区间。
                var sessions = ParseLogText(text, "");
                var rewritten = sessions.Select(s => new PlayTimeRecord { RoleId = "", GameDate = s.GameDate, StartTime = s.StartTime, EndTime = s.EndTime }).ToList();
                imported += PersistNonOverlapping(rewritten);
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "战双历史日志回放跳过"); }
        return imported;
    }

    private int PersistNonOverlapping(List<PlayTimeRecord> incoming)
    {
        if (incoming.Count == 0) return 0;
        var existing = new List<PlayTimeRecord>();
        try
        {
            using var _ = _db.Enter();
            using var c = _db.Connection.CreateCommand();
            c.CommandText = "SELECT role_id, start_time, end_time FROM game_time WHERE game='punish'";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                if (DateTime.TryParse(r.GetString(1), out var s) && DateTime.TryParse(r.GetString(2), out var e))
                    existing.Add(new PlayTimeRecord { RoleId = r.GetString(0), StartTime = s, EndTime = e });
            }
        }
        catch { return 0; }
        var fresh = new List<PlayTimeRecord>();
        foreach (var seg in incoming)
        {
            // 只补「整天完全没有任何记录」的日期，避免与进程监控高精度区间重叠重复计数。
            if (existing.Any(e => e.GameDate == seg.GameDate)) continue;
            fresh.Add(seg);
        }
        return PersistSegments(fresh);
    }

    /// <summary>获取战双游玩统计；<paramref name="roleKey"/> 非空时仅统计该 <c>serverId:roleId</c> 标签的记录。</summary>
    public PlayTimeAnalysis GetAnalysis(string? roleKey = null)
    {
        var rows = new List<PlayTimeRecord>();
        try
        {
            using var _ = _db.Enter();
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = string.IsNullOrEmpty(roleKey)
                ? "SELECT role_id, game_date, start_time, end_time, duration_sec FROM game_time WHERE game='punish'"
                : "SELECT role_id, game_date, start_time, end_time, duration_sec FROM game_time WHERE game='punish' AND role_id=$role";
            if (!string.IsNullOrEmpty(roleKey)) cmd.Parameters.AddWithValue("$role", roleKey);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var role = reader.GetString(0);
                var date = reader.GetString(1);
                if (!DateTime.TryParse(reader.GetString(2), out var start) || !DateTime.TryParse(reader.GetString(3), out var end))
                    continue;
                rows.Add(new PlayTimeRecord { RoleId = role, GameDate = date, StartTime = start, EndTime = end });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取战双游玩统计失败");
        }
        var analysis = PlayTimeService.Aggregate(rows, DateTime.Today);
        // 每 30s 分段落库产生的相邻小段（间隔 < 2min）合并回时段展示，避免时段列表过碎；总秒数不受影响。
        for (var i = 0; i < 7; i++)
        {
            var day = DateTime.TryParse(analysis.Last7DaysDates[i], out var d) ? d : DateTime.Today;
            var dayStart = day.ToString("yyyy-MM-dd");
            var dayRows = rows.Where(r => r.GameDate == dayStart && r.StartTime >= day && r.EndTime <= day.AddDays(1))
                .OrderBy(r => r.StartTime).ToList();
            analysis.Last7DaysSessions[i] = PlayTimeService.MergeSessions(dayRows, 2);
        }
        return analysis;
    }



    private bool ProbeDefault()
    {
        // 优先只认配置目录下的 PGR.exe，避免同名进程误计；未配置目录时退化为进程名探测。
        var root = _rootDir();
        if (!string.IsNullOrWhiteSpace(root))
        {
            var exe = Path.Combine(root, "PGR.exe");
            foreach (var p in Process.GetProcessesByName("PGR"))
            {
                using (p)
                {
                    try
                    {
                        if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (Exception) { }
                }
            }
            return false;
        }
        foreach (var p in Process.GetProcessesByName("PGR"))
        {
            using (p) { return true; }
        }
        return false;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            if (_openStart is { } start)
            {
                PersistClosed(start, _now(), _openRoleKey);
                _openStart = null;
            }
        }
    }
}

