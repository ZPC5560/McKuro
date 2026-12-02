using System.Text;

namespace McKuro.Services;

/// <summary>
/// 线程安全的定长面包屑缓冲，用于崩溃现场还原。
/// </summary>
public static class CrashBreadcrumbs
{
    private static readonly object _gate = new();
    private const int MaxEntries = 64;
    private const int MaxMessageLength = 256;
    private static readonly (DateTime Timestamp, int ThreadId, string Category, string Message)[] _buffer = new (DateTime, int, string, string)[MaxEntries];
    private static int _index;
    private static int _count;

    public static void Record(string category, string message)
    {
        var timestamp = DateTime.UtcNow;
        var threadId = Environment.CurrentManagedThreadId;
        var truncatedMessage = message.Length > MaxMessageLength ? message.Substring(0, MaxMessageLength) : message;

        lock (_gate)
        {
            _buffer[_index] = (timestamp, threadId, category, truncatedMessage);
            _index = (_index + 1) % MaxEntries;
            if (_count < MaxEntries)
            {
                _count++;
            }
        }
    }

    public static string FormatRecent(int maxEntries = 32)
    {
        lock (_gate)
        {
            if (_count == 0) return "(none)";

            var sb = new StringBuilder();
            var take = Math.Min(maxEntries, _count);
            for (int i = 0; i < take; i++)
            {
                // 计算从最新的记录开始往前取
                var idx = (_index - 1 - i + MaxEntries) % MaxEntries;
                var entry = _buffer[idx];
                sb.AppendLine($"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [TID:{entry.ThreadId}] {entry.Category}: {entry.Message}");
            }
            return sb.ToString();
        }
    }

    internal static void Clear()
    {
        lock (_gate)
        {
            _index = 0;
            _count = 0;
        }
    }
}
