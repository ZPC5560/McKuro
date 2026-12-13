using McKuro.Services;

namespace McKuro.Tests;

public sealed class IdleWorkingSetTrimmerTests
{
    private sealed class Scheduled(Action callback) : IDisposable
    {
        public bool Pending { get; private set; } = true;
        public void Dispose() => Pending = false;
        public void Fire()
        {
            if (!Pending) return;
            Pending = false;
            callback();
        }
    }

    private readonly List<Scheduled> _scheduled = [];
    private DateTime _now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private bool _background = true;
    private int _trims;

    private IdleWorkingSetTrimmer Create() => new(canTrim: () => _background, trim: () => _trims++)
    {
        HighWatermarkBytes = 100,
        HighWatermarkSustain = TimeSpan.FromMinutes(1),
        UtcNow = () => _now,
        ScheduleOnce = (action, _) =>
        {
            var scheduled = new Scheduled(action);
            _scheduled.Add(scheduled);
            return scheduled;
        },
    };

    [Fact]
    public void GameTransitionsAndMultipleVideoReleasesTrimOnlyOncePerSession()
    {
        using var trimmer = Create();
        trimmer.SetGameActive(true);
        trimmer.OnMediaReleased();
        trimmer.OnMediaReleased();
        Assert.Equal(0, _trims);
        Assert.Single(_scheduled).Fire();
        Assert.Equal(1, _trims);

        _now += IdleWorkingSetTrimmer.DefaultCooldown;
        trimmer.SetGameActive(true);
        trimmer.OnMediaReleased();
        Assert.Single(_scheduled);
        trimmer.SetGameActive(false);
        trimmer.SetGameActive(true);
        _scheduled[^1].Fire();
        Assert.Equal(2, _trims);
    }

    [Fact]
    public void GameEndAndDisposeCancelPendingRelease()
    {
        using var trimmer = Create();
        trimmer.SetGameActive(true);
        trimmer.SetGameActive(false);
        Assert.False(Assert.Single(_scheduled).Pending);
        trimmer.OnMediaReleased();
        Assert.True(_scheduled[^1].Pending);
        trimmer.Dispose();
        Assert.False(_scheduled[^1].Pending);
        trimmer.OnMediaReleased();
        Assert.Equal(2, _scheduled.Count);
        Assert.Equal(0, _trims);
    }

    [Fact]
    public void ForegroundAtDispatchDefersGameTrimUntilDeactivation()
    {
        using var trimmer = Create();
        trimmer.SetGameActive(true);
        _background = false;
        Assert.Single(_scheduled).Fire();
        Assert.Equal(0, _trims);
        _background = true;
        trimmer.OnDeactivated();
        foreach (var scheduled in _scheduled) scheduled.Fire();
        Assert.Equal(1, _trims);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActivationOrInputRestartsHighWatermarkSustain(bool activate)
    {
        using var trimmer = Create();
        trimmer.OnDeactivated();
        trimmer.ObserveWatermark(100, _now);
        if (activate) trimmer.OnActivated();
        else trimmer.OnUserInput();
        _now += TimeSpan.FromMinutes(1);
        trimmer.ObserveWatermark(101, _now);
        Assert.Equal(0, _trims);
        trimmer.OnDeactivated();
        trimmer.ObserveWatermark(100, _now);
        Assert.Equal(0, _trims);
        trimmer.ObserveWatermark(100, _now + TimeSpan.FromMinutes(1));
        Assert.Equal(1, _trims);
        Assert.All(_scheduled, timer => Assert.False(timer.Pending));
    }

    [Fact]
    public void MediaAndIdleShareCooldownIncludingExactBoundary()
    {
        using var trimmer = Create();
        trimmer.OnMediaReleased();
        Assert.Single(_scheduled).Fire();
        _now += IdleWorkingSetTrimmer.DefaultCooldown - TimeSpan.FromTicks(1);
        trimmer.OnDeactivated();
        _scheduled[^1].Fire();
        Assert.Equal(1, _trims);
        _now += TimeSpan.FromTicks(1);
        trimmer.OnDeactivated();
        _scheduled[^1].Fire();
        Assert.Equal(2, _trims);
    }
}
