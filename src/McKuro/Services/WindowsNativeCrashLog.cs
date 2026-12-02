using System.Runtime.InteropServices;
using System.Text;

namespace McKuro.Services;

/// <summary>
/// Windows 原生异常捕获（如 libmpv / Live2DCubismCore / WebView2 触发的 Access Violation 等）。
/// 纯 P/Invoke + Marshal 字段读取，零反射且不依赖 AllowUnsafeBlocks，完全兼容 NativeAOT。
/// </summary>
public static class WindowsNativeCrashLog
{
    private delegate int UnhandledExceptionFilter(IntPtr exceptionPointers);

    // 静态根引用，防止 GC 回收传给 kernel32 的回调委托
    private static UnhandledExceptionFilter? _filterDelegate;
    private static string? _logDir;
    private static string? _appVersion;

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetUnhandledExceptionFilter(UnhandledExceptionFilter lpTopLevelExceptionFilter);

    public static bool Install(string logDir, string appVersion)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        _logDir = logDir;
        _appVersion = appVersion;
        _filterDelegate = HandleNativeException;
        _ = SetUnhandledExceptionFilter(_filterDelegate);
        return true;
    }

    internal static string DescribeExceptionCode(uint code) => code switch
    {
        0xC0000005 => "EXCEPTION_ACCESS_VIOLATION",
        0xC000001D => "EXCEPTION_ILLEGAL_INSTRUCTION",
        0xC000008C => "EXCEPTION_ARRAY_BOUNDS_EXCEEDED",
        0xC000008D => "EXCEPTION_FLT_DENORMAL_OPERAND",
        0xC000008E => "EXCEPTION_FLT_DIVIDE_BY_ZERO",
        0xC0000094 => "EXCEPTION_INT_DIVIDE_BY_ZERO",
        0xC0000096 => "EXCEPTION_PRIV_INSTRUCTION",
        0xC00000FD => "EXCEPTION_STACK_OVERFLOW",
        0xC0000374 => "STATUS_HEAP_CORRUPTION",
        0xC0000409 => "STATUS_STACK_BUFFER_OVERRUN",
        _ => "UNKNOWN_NATIVE_EXCEPTION",
    };

    private static int HandleNativeException(IntPtr exceptionPointers)
    {
        try
        {
            if (exceptionPointers == IntPtr.Zero || string.IsNullOrEmpty(_logDir))
            {
                return 0;
            }

            // EXCEPTION_POINTERS { PEXCEPTION_RECORD ExceptionRecord; PCONTEXT ContextRecord; }
            var recordPtr = Marshal.ReadIntPtr(exceptionPointers, 0);
            uint code = 0;
            uint flags = 0;
            IntPtr address = IntPtr.Zero;
            if (recordPtr != IntPtr.Zero)
            {
                // EXCEPTION_RECORD:
                //   offset 0: DWORD ExceptionCode (4)
                //   offset 4: DWORD ExceptionFlags (4)
                //   offset 8: PEXCEPTION_RECORD ExceptionRecord (IntPtr.Size)
                //   offset 8 + IntPtr.Size: PVOID ExceptionAddress (IntPtr.Size)
                code = unchecked((uint)Marshal.ReadInt32(recordPtr, 0));
                flags = unchecked((uint)Marshal.ReadInt32(recordPtr, 4));
                address = Marshal.ReadIntPtr(recordPtr, 8 + IntPtr.Size);
            }

            var now = DateTimeOffset.Now;
            var fileName = Path.Combine(_logDir, $"native-crash-{now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.log");

            var sb = new StringBuilder(512);
            sb.AppendLine("McKuro Windows Native Crash Report");
            sb.AppendLine($"Timestamp (Local): {now:O}");
            sb.AppendLine($"Timestamp (UTC): {now.ToUniversalTime():O}");
            sb.AppendLine($"App Version: {_appVersion ?? "unknown"}");
            sb.AppendLine($"PID: {Environment.ProcessId}");
            sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})");
            sb.AppendLine($"Exception Code: 0x{code:X8} ({DescribeExceptionCode(code)})");
            sb.AppendLine($"Exception Flags: 0x{flags:X8}");
            sb.AppendLine($"Exception Address: 0x{address.ToInt64():X}");
            sb.AppendLine();
            sb.AppendLine("Recent Breadcrumbs:");
            sb.AppendLine(CrashBreadcrumbs.FormatRecent());

            Directory.CreateDirectory(_logDir);
            File.WriteAllText(fileName, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
            // 异常回调内绝不抛托管异常
        }

        return 0; // EXCEPTION_CONTINUE_SEARCH
    }
}
