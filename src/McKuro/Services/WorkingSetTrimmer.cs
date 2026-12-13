using System.Runtime;
using System.Runtime.InteropServices;

namespace McKuro.Services;

/// <summary>
/// 把工作集还给操作系统。
/// <para>
/// <b>为什么需要它:</b>托管堆通常只有几十 MB,而游戏启动时进程的工作集里还压着
/// 大量「已不再使用、但页仍驻留」的原生内存:mpv 解码帧池、ANGLE/GL 的临时面、
/// Skia 字形与图层缓存、以及已经 Free 过的堆页。GC 只回收托管对象、不会把页还给系统,
/// 于是 16 GB 机器上「游戏本体 + 启动器常驻 800 MB」就容易撞到内存不足。
/// </para>
/// <para>
/// <see cref="EmptyWorkingSet"/> 会把可回收的驻留页裁掉(下次访问由页错误换回,不影响正确性),
/// 配合一次压缩型 GC 才能同时收掉「托管已释放但页还留着」的部分。
/// 只在明确的让位时机调用(游戏会话开始/最小化),不能周期性调用 —— 会造成反复换页。
/// </para>
/// </summary>
public static class WorkingSetTrimmer
{
    private static int s_queued;

    /// <summary>调用方在 UI 线程判断窗口状态；后台只读取消标志，不访问控件。</summary>
    internal static void QueueTrim(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref s_queued, 1) != 0)
        {
            return;
        }
        // 仅在 Trim 内响应取消：若取消了任务调度，finally 无法清除 s_queued。
        _ = Task.Run(() =>
        {
            try
            {
                Trim(cancellationToken);
            }
            finally
            {
                Volatile.Write(ref s_queued, 0);
            }
        }, CancellationToken.None);
    }

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    /// <summary>
    /// 依次执行一次压缩型 GC(含 LOH)、交还工作集；不等待终结器。
    /// </summary>
    /// <returns>是否成功交还工作集(false = 平台不支持或调用失败,可忽略)。</returns>
    public static bool Trim() => Trim(CancellationToken.None);

    private static bool Trim(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        try
        {
            // 先收托管:LOH 压缩能真正归还大对象页(图片缓冲/大数组常落在 LOH)
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
        catch (Exception)
        {
            // GC 失败不影响后续交还工作集
        }

        if (!cancellationToken.IsCancellationRequested && OperatingSystem.IsWindows())
        {
            try
            {
                return EmptyWorkingSet(GetCurrentProcess());
            }
            catch (Exception)
            {
                return false;
            }
        }

        // macOS/Linux:无对应 API,压缩 GC 已足够;不引入平台特定的 madvise 调用。
        return false;
    }
}
