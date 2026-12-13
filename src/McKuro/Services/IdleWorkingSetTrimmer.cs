using System;
using Avalonia.Threading;

namespace McKuro.Services;

/// <summary>
/// 空闲工作集回收:窗口长时间失焦且无输入时,把可回收的驻留页还给系统。
/// <para>
/// <b>为什么需要它:</b>实测 McKuro 可见时专用工作集约 610 MB,最小化 15 秒后掉到 25 MB
/// —— 也就是说有 <b>380 MB 是可回收页</b>(Skia 字形/图层缓存、ANGLE 临时面、GC 已释放但未交回的堆页、
/// mpv 解码帧池),只是常规路径下没人去要。这些页对正确性无影响,但会一直计入任务管理器数字,
/// 也会在 16 GB 机器上与游戏本体争内存。
/// </para>
/// <para>
/// <b>为什么不是周期性调:</b>见 <see cref="WorkingSetTrimmer"/> 的说明 —— 频繁裁剪会造成反复换页
/// (裁掉的页下次访问要重新从页面文件读回)。这里刻意只在「窗口失焦 + 一段时间没有任何输入」
/// 时触发一次,并且触发后要等冷却期结束才可能再触发,最小间隔 5 分钟。
/// </para>
/// <para>
/// <b>为什么不裁有焦点时:</b>用户正在看页面时裁工作集,下一次滚动/切页会立刻把页读回来,
/// 表现为卡顿。只有「用户已经切到别的程序」这个时刻,裁掉的页才真的不会再被碰。
/// </para>
/// </summary>
public sealed class IdleWorkingSetTrimmer : IDisposable
{
    /// <summary>失焦后要空闲多久才裁一次。太短会在 Alt+Tab 来回时反复裁剪。</summary>
    public static readonly TimeSpan DefaultIdleDelay = TimeSpan.FromMinutes(3);

    /// <summary>两次裁剪之间的最小间隔(冷却期)。</summary>
    public static readonly TimeSpan DefaultCooldown = TimeSpan.FromMinutes(5);

    private readonly TimeSpan _idleDelay;
    private readonly TimeSpan _cooldown;
    private readonly Func<bool> _canTrim;
    private readonly Action? _trim;
    private CancellationTokenSource? _trimCancellation;
    private IDisposable? _mediaTimer;
    private bool _gameActive;
    private bool _gameTrimmed;

    internal Func<Action, TimeSpan, IDisposable> ScheduleOnce { get; init; } =
        static (action, delay) => DispatcherTimer.RunOnce(action, delay);
    internal Func<DateTime> UtcNow { get; init; } = static () => DateTime.UtcNow;
    private IDisposable? _timer;
    private DateTime _lastTrimUtc = DateTime.MinValue;
    private bool _idle;
    private bool _disposed;

    /// <summary>
    /// 创建回收器。
    /// </summary>
    /// <param name="idleDelay">失焦多久后触发;默认 <see cref="DefaultIdleDelay"/>。</param>
    /// <param name="cooldown">两次触发的最小间隔;默认 <see cref="DefaultCooldown"/>。</param>
    /// <param name="canTrim">在 UI 线程检查是否允许裁剪，例如窗口不在前台。</param>
    /// <param name="trim">可注入的裁剪动作；默认交给后台执行。</param>
    public IdleWorkingSetTrimmer(
        TimeSpan? idleDelay = null,
        TimeSpan? cooldown = null,
        Func<bool>? canTrim = null,
        Action? trim = null)
    {
        _idleDelay = idleDelay ?? ResolveIdleDelay();
        _cooldown = cooldown ?? DefaultCooldown;
        _canTrim = canTrim ?? (static () => true);
        _trim = trim;
    }

    /// <summary>环境变量:设成 1 时禁用空闲回收(用于对照实测与排查)。</summary>
    public const string DisableEnvVar = "McKuro_DISABLE_IDLE_TRIM";

    /// <summary>环境变量:覆盖失焦后的空闲时长(秒);用于实测与按需调节,非法值忽略。</summary>
    public const string IdleDelayEnvVar = "McKuro_IDLE_TRIM_SECONDS";

    /// <summary>环境变量:覆盖高水位阈值(兆字节);设 0 关闭高水位回收。</summary>
    public const string WatermarkEnvVar = "McKuro_TRIM_WATERMARK_MB";

    /// <summary>
    /// 默认高水位:450 MB。低于它什么都不做 —— 应用自身底噪(无视频无 Live2D)约 310 MB,
    /// 加上图片缓存预算 64 MB 后 450 MB 是「确实偏高」的起点;
    /// 高于它意味着视频会话/大图解码已经把可回收页堆起来了。
    /// </summary>
    public const long DefaultHighWatermarkBytes = 450L * 1024 * 1024;

    /// <summary>从环境变量解析高水位(MB);未设置用默认值,显式 0 表示关闭。</summary>
    public static long ResolveHighWatermark()
    {
        var raw = Environment.GetEnvironmentVariable(WatermarkEnvVar);
        if (long.TryParse(raw, out var mb))
        {
            return mb <= 0 ? 0 : Math.Clamp(mb, 100, 8192) * 1024 * 1024;
        }
        return DefaultHighWatermarkBytes;
    }

    /// <summary>
    /// 从环境变量解析失焦后空闲时长:未设置/非法时用 <see cref="DefaultIdleDelay"/>。
    /// 下限 30 秒(更短会在 Alt+Tab 来回时反复裁剪),上限 1 小时。
    /// </summary>
    public static TimeSpan ResolveIdleDelay()
    {
        if (double.TryParse(Environment.GetEnvironmentVariable(IdleDelayEnvVar), out var seconds)
            && seconds > 0)
        {
            return TimeSpan.FromSeconds(Math.Clamp(seconds, 30, 3600));
        }
        return DefaultIdleDelay;
    }

    /// <summary>是否可用(非禁用状态且未释放)。</summary>
    public bool IsEnabled => !_disposed;

    /// <summary>窗口获得焦点:取消待触发的裁剪,恢复常规行为。</summary>
    public void OnActivated()
    {
        if (_disposed)
        {
            return;
        }
        _idle = false;
        CancelIdleTrim();
        _overWatermarkSinceUtc = DateTime.MinValue;
        CancelMediaTrim();
        CancelQueuedTrim();
    }

    /// <summary>
    /// 窗口失去焦点:起一个一次性计时,到点若仍在失焦状态则裁剪一次。
    /// </summary>
    public void OnDeactivated()
    {
        if (_disposed)
        {
            return;
        }
        if (_gameActive)
        {
            OnMediaReleased();
        }
        if (Environment.GetEnvironmentVariable(DisableEnvVar) == "1")
        {
            return;
        }

        _idle = true;
        CancelIdleTrim();
        _timer = ScheduleOnce(() =>
        {
            _timer = null;
            TryTrim(UtcNow(), media: false);
        }, _idleDelay);
    }

    private void CancelIdleTrim()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>用户有任何输入(移入窗口/按键):视为已回来,不再裁剪。</summary>
    public void OnUserInput()
    {
        if (_idle || _mediaTimer is not null || _trimCancellation is not null)
        {
            OnActivated();
        }
    }

    // 游戏启动和转入游戏中是同一次会话。没有视频时也要给 Live2D/内嵌播放器让位。
    internal void SetGameActive(bool active)
    {
        if (_disposed || _gameActive == active)
        {
            return;
        }
        _gameActive = active;
        _gameTrimmed = false;
        _overWatermarkSinceUtc = DateTime.MinValue;
        CancelMediaTrim();
        CancelQueuedTrim();
        if (active)
        {
            OnMediaReleased();
        }
    }

    internal void OnMediaReleased()
    {
        if (_disposed || _gameTrimmed || _mediaTimer is not null)
        {
            return;
        }
        // 视频在 100ms 后释放，稍后合并同一窗口的多个请求；执行前再检查窗口状态。
        _mediaTimer = ScheduleOnce(() =>
        {
            _mediaTimer = null;
            TryTrim(UtcNow(), media: true);
        }, TimeSpan.FromMilliseconds(350));
    }

    private void CancelMediaTrim()
    {
        _mediaTimer?.Dispose();
        _mediaTimer = null;
    }

    private void CancelQueuedTrim()
    {
        _trimCancellation?.Cancel();
        _trimCancellation?.Dispose();
        _trimCancellation = null;
    }

    // 高水位仅缩短失焦后的等待时间；不在用户操作或游戏期间周期性裁剪。

    /// <summary>触发高水位回收的水位(字节);<c>0</c> 表示关闭这一路。</summary>
    public long HighWatermarkBytes { get; set; }

    /// <summary>高水位探测间隔(默认 30 秒,足够便宜:一次 WorkingSet64 读)。</summary>
    public TimeSpan HighWatermarkInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 高水位超过后要连续保持多久才裁(默认 2 个探测周期 = 1 分钟)。
    /// 避免一次性峰值(刚切到启动页、视频刚建好会话)被立刻裁掉又被读回来。
    /// </summary>
    public TimeSpan HighWatermarkSustain { get; set; } = TimeSpan.FromMinutes(1);

    private DispatcherTimer? _watermarkTimer;
    private DateTime _overWatermarkSinceUtc = DateTime.MinValue;

    /// <summary>开始监测高水位(<see cref="HighWatermarkBytes"/> 为 0 时不做任何事)。</summary>
    public void StartHighWatermarkWatch()
    {
        if (_disposed || HighWatermarkBytes <= 0 || HighWatermarkInterval <= TimeSpan.Zero)
        {
            return;
        }
        if (Environment.GetEnvironmentVariable(DisableEnvVar) == "1")
        {
            return;
        }
        if (_watermarkTimer is null)
        {
            _watermarkTimer = new DispatcherTimer { Interval = HighWatermarkInterval };
            _watermarkTimer.Tick += OnWatermarkTick;
        }
        if (!_watermarkTimer.IsEnabled)
        {
            _watermarkTimer.Start();
        }
    }

    private void OnWatermarkTick(object? sender, EventArgs e)
    {
        if (_disposed || !_idle || _gameActive || HighWatermarkBytes <= 0)
        {
            return;
        }

        long current;
        try
        {
            current = Environment.WorkingSet;
        }
        catch (Exception)
        {
            return;
        }

        ObserveWatermark(current, UtcNow());
    }

    internal void ObserveWatermark(long current, DateTime now)
    {
        if (_disposed || !_idle || _gameActive || HighWatermarkBytes <= 0 || current < HighWatermarkBytes || !SafeCanTrim())
        {
            _overWatermarkSinceUtc = DateTime.MinValue;
            return;
        }

        if (_overWatermarkSinceUtc == DateTime.MinValue)
        {
            _overWatermarkSinceUtc = now;
        }
        if (now - _overWatermarkSinceUtc < HighWatermarkSustain)
        {
            return;
        }
        TryTrim(now, media: false);
    }

    private void TryTrim(DateTime now, bool media)
    {
        if (_disposed || _gameTrimmed || (!media && (!_idle || _gameActive))
            || now - _lastTrimUtc < _cooldown || !SafeCanTrim())
        {
            return;
        }

        _lastTrimUtc = now;
        _gameTrimmed = _gameActive;
        _overWatermarkSinceUtc = DateTime.MinValue;
        _idle = false;
        CancelIdleTrim();
        CancelMediaTrim();
        try
        {
            if (_trim is not null)
            {
                _trim();
                return;
            }
            CancelQueuedTrim();
            _trimCancellation = new CancellationTokenSource();
            WorkingSetTrimmer.QueueTrim(_trimCancellation.Token);
        }
        catch (Exception ex)
        {
            // 裁剪失败不影响任何功能,只留一条诊断
            System.Console.Error.WriteLine($"MCKURO-TRIM idle-trim failed: {ex.Message}");
        }
    }

    private bool SafeCanTrim()
    {
        try
        {
            return _canTrim();
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        CancelMediaTrim();
        CancelQueuedTrim();
        if (_watermarkTimer is not null)
        {
            _watermarkTimer.Tick -= OnWatermarkTick;
            _watermarkTimer.Stop();
            _watermarkTimer = null;
        }
        CancelIdleTrim();
    }
}
