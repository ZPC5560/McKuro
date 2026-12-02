using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Threading;
using McKuro.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace McKuro.Services;

/// <summary>
/// 全局未处理异常记录:AppDomain / TaskScheduler / Avalonia UI 线程三个托管出口，
/// 以及 Windows 原生未处理异常过滤器（捕获 libmpv / Live2D / WebView2 等原生库崩溃）。
/// </summary>
public static class GlobalExceptionLogger
{
    private const string Category = "McKuro.Unhandled";
    private const int MaxCrashFiles = 20;
    private const long MaxUnobservedLogBytes = 2 * 1024 * 1024;
    private const int RecoverBurstLimit = 20;
    private const long RecoverBurstWindowMs = 10_000;

    private static readonly object Gate = new();
    private static int _processHandlersRegistered;
    private static int _dispatcherHandlerRegistered;
    private static Exception? _lastCrashException;
    private static readonly Queue<long> RecoverHistory = new();

    private static string AppVersion { get; } =
        typeof(GlobalExceptionLogger).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(GlobalExceptionLogger).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    /// <summary>进程级处理器(AppDomain + TaskScheduler + Windows 原生崩溃捕获):Program.Main 第一行调用,不依赖 Avalonia。</summary>
    public static void RegisterProcessHandlers()
    {
        if (Interlocked.Exchange(ref _processHandlersRegistered, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        if (OperatingSystem.IsWindows())
        {
            _ = WindowsNativeCrashLog.Install(FallbackLogDir(), AppVersion);
        }
    }

    /// <summary>Avalonia UI 线程处理器:框架初始化后(App.OnFrameworkInitializationCompleted)调用。</summary>
    public static void RegisterDispatcherHandler()
    {
        if (Interlocked.Exchange(ref _dispatcherHandlerRegistered, 1) == 1)
        {
            return;
        }

        Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
    }

    /// <summary>
    /// 写入独立崩溃报告文件，按异常实例引用去重并自动清理超过 20 份的历史崩溃日志。
    /// 返回写入路径（重复或失败返回 null），绝不抛异常。
    /// </summary>
    public static string? WriteCrash(
        string source,
        object? exceptionObject,
        bool isTerminating,
        string? directory = null,
        DateTimeOffset? now = null)
    {
        var ex = exceptionObject as Exception;
        var timestamp = now ?? DateTimeOffset.Now;
        var dir = directory ?? FallbackLogDir();

        string report;
        string path;
        lock (Gate)
        {
            if (ex is not null && ReferenceEquals(ex, _lastCrashException))
            {
                return null;
            }
            if (ex is not null)
            {
                _lastCrashException = ex;
            }

            report = FormatReport(source, exceptionObject, isTerminating, timestamp);
            path = AllocateCrashPath(dir, timestamp);
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(path, report, Encoding.UTF8);
                PruneOldCrashFiles(dir);
            }
            catch
            {
                path = "";
            }
        }

        // 同步向主日志输出摘要（仅在未指定独立测试目录时），兼容既有日志排查习惯
        if (directory is null)
        {
            TryWriteToAppLogger(LogLevel.Critical, source, ex, ex is null ? exceptionObject?.ToString() : null);
        }

        try
        {
            Console.Error.WriteLine($"MCKURO-UNHANDLED {source}: {ex?.GetType().Name}: {ex?.Message ?? exceptionObject?.ToString()}");
        }
        catch
        {
            // 无控制台
        }

        return string.IsNullOrEmpty(path) ? null : path;
    }

    /// <summary>追加记录 TaskScheduler.UnobservedTaskException，超 2 MB 自动轮转为 unobserved.prev.log。</summary>
    public static string? WriteUnobserved(
        Exception exception,
        string? directory = null,
        DateTimeOffset? now = null)
    {
        var dir = directory ?? FallbackLogDir();
        var timestamp = now ?? DateTimeOffset.Now;
        var filePath = Path.Combine(dir, "unobserved.log");
        var prevPath = Path.Combine(dir, "unobserved.prev.log");

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(dir);
                var info = new FileInfo(filePath);
                if (info.Exists && info.Length >= MaxUnobservedLogBytes)
                {
                    File.Move(filePath, prevPath, overwrite: true);
                }

                var entry = FormatReport("TaskScheduler.UnobservedTaskException", exception, isTerminating: false, timestamp)
                    + Environment.NewLine + new string('-', 72) + Environment.NewLine;
                File.AppendAllText(filePath, entry, Encoding.UTF8);
            }

            if (directory is null)
            {
                TryWriteToAppLogger(LogLevel.Error, "TaskScheduler.UnobservedTaskException", exception, null);
            }

            return filePath;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 判断 UI 线程未处理异常是否允许就地恢复（标记 Handled）：
    /// 致命内存/损坏异常永不恢复；10 秒内超过 20 次熔断放行崩溃，避免每帧抛错导致界面假死。
    /// </summary>
    internal static bool ShouldRecover(Exception exception, long nowMs)
    {
        if (exception is OutOfMemoryException
            or AccessViolationException
            or InvalidProgramException
            or BadImageFormatException
            or StackOverflowException)
        {
            return false;
        }

        lock (Gate)
        {
            while (RecoverHistory.Count > 0 && nowMs - RecoverHistory.Peek() > RecoverBurstWindowMs)
            {
                RecoverHistory.Dequeue();
            }

            if (RecoverHistory.Count >= RecoverBurstLimit)
            {
                return false;
            }

            RecoverHistory.Enqueue(nowMs);
            return true;
        }
    }

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            _lastCrashException = null;
            RecoverHistory.Clear();
        }
    }

    private static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        => WriteCrash("AppDomain.UnhandledException", e.ExceptionObject, e.IsTerminating);

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteUnobserved(e.Exception);
        e.SetObserved();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var recover = !e.Handled && ShouldRecover(e.Exception, Environment.TickCount64);
        WriteCrash(
            recover ? "Dispatcher.UIThread (recovered)" : "Dispatcher.UIThread",
            e.Exception,
            isTerminating: !e.Handled && !recover);

        if (recover)
        {
            e.Handled = true;
            CrashBreadcrumbs.Record(Category, $"UI exception recovered: {e.Exception.GetType().Name}");
        }
    }

    private static string AllocateCrashPath(string directory, DateTimeOffset timestamp)
    {
        var stamp = timestamp.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var baseName = $"crash-{stamp}-{Environment.ProcessId}";
        var candidate = Path.Combine(directory, baseName + ".log");
        for (var i = 1; File.Exists(candidate); i++)
        {
            candidate = Path.Combine(directory, $"{baseName}-{i}.log");
        }
        return candidate;
    }

    private static void PruneOldCrashFiles(string directory)
    {
        try
        {
            var files = Directory.GetFiles(directory, "crash-*.log");
            if (files.Length <= MaxCrashFiles)
            {
                return;
            }
            Array.Sort(files, StringComparer.Ordinal);
            var excess = files.Length - MaxCrashFiles;
            for (var i = 0; i < excess; i++)
            {
                try
                {
                    File.Delete(files[i]);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static string FormatReport(string source, object? exceptionObject, bool isTerminating, DateTimeOffset timestamp)
    {
        var thread = Thread.CurrentThread;
        var sb = new StringBuilder(1024);
        sb.AppendLine("McKuro Crash Report");
        sb.AppendLine($"Timestamp (Local): {timestamp.ToString("O", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Timestamp (UTC): {timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Source: {source}");
        sb.AppendLine($"IsTerminating: {(isTerminating ? "True" : "False")}");
        sb.AppendLine($"Version: {AppVersion}");
        sb.AppendLine($"PID: {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}");
        sb.Append($"Thread: #{thread.ManagedThreadId.ToString(CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrEmpty(thread.Name))
        {
            sb.Append($" ({thread.Name})");
        }
        sb.AppendLine($" [ThreadPool={(thread.IsThreadPoolThread ? "True" : "False")}]");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}");

        if (exceptionObject is Exception ex)
        {
            sb.AppendLine($"ExceptionType: {ex.GetType().FullName ?? ex.GetType().Name}");
            sb.AppendLine($"HResult: 0x{ex.HResult.ToString("X8", CultureInfo.InvariantCulture)}");
            sb.AppendLine($"Message: {ex.Message}");
            sb.AppendLine();
            sb.AppendLine("StackTrace / Details:");
            sb.AppendLine(ex.ToString());
        }
        else
        {
            sb.AppendLine($"ExceptionObject: {exceptionObject?.ToString() ?? "<null>"}");
        }

        sb.AppendLine();
        sb.AppendLine("Recent Breadcrumbs:");
        sb.AppendLine(CrashBreadcrumbs.FormatRecent());
        return sb.ToString();
    }

    private static void TryWriteToAppLogger(LogLevel level, string source, Exception? exception, string? detail)
    {
        try
        {
            var factory = AppServices.LoggerFactory;
            if (factory is not null)
            {
                factory.CreateLogger(Category).Log(level, exception, "未处理异常 ({Source}) {Detail}", source, detail ?? "");
                return;
            }
            using var provider = new FileLoggerProvider(FallbackLogDir());
            provider.CreateLogger(Category).Log(level, exception, "未处理异常 ({Source}) {Detail}", source, detail ?? "");
        }
        catch
        {
            // 日志失败不得二次抛错
        }
    }

    private static string FallbackLogDir()
        => !string.IsNullOrEmpty(AppServices.LogDir)
            ? AppServices.LogDir
            : OperatingSystem.IsWindows()
                ? Path.Combine(AppContext.BaseDirectory, "logs")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "McKuro", "logs");
}
