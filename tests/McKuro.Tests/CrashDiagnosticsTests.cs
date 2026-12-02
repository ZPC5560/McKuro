using McKuro.Services;

namespace McKuro.Tests;

public sealed class CrashDiagnosticsTests
{
    [Fact]
    public void CrashBreadcrumbs_RingBufferOverflow()
    {
        CrashBreadcrumbs.Clear();
        for (int i = 0; i < 100; i++)
        {
            CrashBreadcrumbs.Record("Test", $"Message {i}");
        }

        var output = CrashBreadcrumbs.FormatRecent(100);
        var lines = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(64, lines.Length);
        Assert.Contains("Message 99", lines[0]);
        Assert.Contains("Message 36", lines[63]);
    }

    [Fact]
    public void CrashBreadcrumbs_Truncation()
    {
        CrashBreadcrumbs.Clear();
        var longMessage = new string('A', 300);
        CrashBreadcrumbs.Record("Test", longMessage);

        var output = CrashBreadcrumbs.FormatRecent();
        Assert.Contains(new string('A', 256), output);
        Assert.DoesNotContain(new string('A', 257), output);
    }

    [Fact]
    public void GlobalExceptionLogger_DeduplicationAndReportFields()
    {
        GlobalExceptionLogger.ResetForTests();
        CrashBreadcrumbs.Clear();
        CrashBreadcrumbs.Record("nav", "entered Gacha");

        var ex = new InvalidOperationException("Fatal");
        var dir = Path.Combine(Path.GetTempPath(), "McKuroCrashTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = GlobalExceptionLogger.WriteCrash("Source", ex, true, dir);
            var second = GlobalExceptionLogger.WriteCrash("Source", ex, true, dir);

            Assert.NotNull(first);
            Assert.Null(second);

            var files = Directory.GetFiles(dir, "crash-*.log");
            Assert.Single(files);

            var content = File.ReadAllText(files[0]);
            Assert.Contains("McKuro Crash Report", content);
            Assert.Contains("InvalidOperationException", content);
            Assert.Contains("entered Gacha", content);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void GlobalExceptionLogger_PrunesBeyondTwentyFiles()
    {
        GlobalExceptionLogger.ResetForTests();
        var dir = Path.Combine(Path.GetTempPath(), "McKuroCrashPrune-" + Guid.NewGuid().ToString("N"));
        try
        {
            var baseTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
            for (int i = 0; i < 25; i++)
            {
                GlobalExceptionLogger.WriteCrash("Source", new Exception($"Crash {i}"), true, dir, baseTime.AddSeconds(i));
            }

            var files = Directory.GetFiles(dir, "crash-*.log");
            Assert.Equal(20, files.Length);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void GlobalExceptionLogger_WriteUnobservedRotatesAt2MB()
    {
        var dir = Path.Combine(Path.GetTempPath(), "McKuroUnobserved-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "unobserved.log");
            File.WriteAllBytes(logPath, new byte[2 * 1024 * 1024 + 16]);

            GlobalExceptionLogger.WriteUnobserved(new InvalidOperationException("bg error"), dir);

            Assert.True(File.Exists(Path.Combine(dir, "unobserved.prev.log")));
            var currentText = File.ReadAllText(logPath);
            Assert.Contains("bg error", currentText);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void ShouldRecover_BurstLimitAndWindowReset()
    {
        GlobalExceptionLogger.ResetForTests();
        var ex = new InvalidOperationException("Recoverable");

        for (int i = 0; i < 20; i++)
        {
            Assert.True(GlobalExceptionLogger.ShouldRecover(ex, 1000 + i));
        }

        // 第 21 次仍在 10 秒窗口内：熔断拒绝恢复
        Assert.False(GlobalExceptionLogger.ShouldRecover(ex, 2000));

        // 超过 10 秒窗口后恢复允许
        Assert.True(GlobalExceptionLogger.ShouldRecover(ex, 12_000));
    }

    [Fact]
    public void ShouldRecover_FatalExceptionsAlwaysRejected()
    {
        GlobalExceptionLogger.ResetForTests();
        Assert.False(GlobalExceptionLogger.ShouldRecover(new OutOfMemoryException(), 1000));
        Assert.False(GlobalExceptionLogger.ShouldRecover(new AccessViolationException(), 1000));
        Assert.False(GlobalExceptionLogger.ShouldRecover(new InvalidProgramException(), 1000));
        Assert.False(GlobalExceptionLogger.ShouldRecover(new BadImageFormatException(), 1000));
        Assert.False(GlobalExceptionLogger.ShouldRecover(new StackOverflowException(), 1000));
    }

    [Fact]
    public void WindowsNativeCrashLog_MapsKnownNtStatusCodes()
    {
        Assert.Equal("EXCEPTION_ACCESS_VIOLATION", WindowsNativeCrashLog.DescribeExceptionCode(0xC0000005));
        Assert.Equal("EXCEPTION_STACK_OVERFLOW", WindowsNativeCrashLog.DescribeExceptionCode(0xC00000FD));
        Assert.Equal("STATUS_HEAP_CORRUPTION", WindowsNativeCrashLog.DescribeExceptionCode(0xC0000374));
        Assert.Equal("UNKNOWN_NATIVE_EXCEPTION", WindowsNativeCrashLog.DescribeExceptionCode(0x12345678));
    }
}
