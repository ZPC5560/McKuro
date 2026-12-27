using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using McKuro.Core.Services.Game;
using McKuro.ViewModels;

namespace McKuro.Services;

/// <summary>
/// 单实例进程守卫:首个实例持有命名 <see cref="Mutex"/> 直到进程退出;
/// 后续实例通过信号通知已有实例「唤起主窗口」(含隐藏到托盘的状态)后自行退出。
/// <para>
/// 信号实现按平台分派:
/// Windows 用命名 <see cref="EventWaitHandle"/>(内核对象,支持 Set/WaitOne);
/// macOS/Linux 命名 EventWaitHandle/Semaphore 不受 .NET 支持(仅命名 Mutex 可用),
/// 改用用户数据目录下的标记文件 + 轮询 —— 语义等价,跨进程可见。
/// (不放共享的 /tmp:其他用户先建同名文件后,本用户既删不掉也写不了,唤起功能就失效。)
/// </para>
/// <para>
/// NativeAOT 安全(纯 BCL 无反射)。Mutex/EventWaitHandle 均存根引用,防止 GC 终结器提前释放命名句柄。
/// </para>
/// </summary>
public static class SingleInstanceGuard
{
    private const string MutexName = "Local\\McKuro_SingleInstance";
    private const string ShowEventName = "Local\\McKuro_RequestShow";
    private const string ShowSignalFileName = "McKuro_RequestShow.signal";

    private static Mutex? _mutex;
    private static readonly KuroGame?[] ActivationTargets = [null, KuroGame.Waves, KuroGame.Punish];
    private static EventWaitHandle[]? _activationEvents;

    internal static KuroGame? ParseGame(string[]? args) => args switch
    {
        ["--game=waves"] => KuroGame.Waves,
        ["--game=punish"] => KuroGame.Punish,
        _ => null,
    };

    private static string EventName(KuroGame? game) => game is null ? ShowEventName : $"{ShowEventName}_{game}";

    /// <summary>本进程是否为主实例(成功 <see cref="TryAcquire"/> 后置真)。</summary>
    public static bool IsPrimary { get; private set; }

    /// <summary>尝试成为主实例。返回 false 表示已有实例在运行,调用方应 <see cref="SignalExistingInstance"/> 后退出。</summary>
    public static bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (createdNew)
        {
            if (OperatingSystem.IsWindows())
                _activationEvents = ActivationTargets.Select(game =>
                    new EventWaitHandle(false, EventResetMode.AutoReset, EventName(game))).ToArray();
            IsPrimary = true;
            return true;
        }
        _mutex.Dispose();
        _mutex = null;
        return false;
    }

    /// <summary>次实例:通知主实例唤起主窗口(尽力而为;主实例正在退出/未监听时静默)。</summary>
    public static void SignalExistingInstance(KuroGame? game = null)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                using var ev = new EventWaitHandle(false, EventResetMode.AutoReset, EventName(game));
                ev.Set();
            }
            else
            {
                // Unix:命名事件不可用,写标记文件由主实例轮询消费
                var path = GetSignalFilePath();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, game switch
                {
                    KuroGame.Waves => "--game=waves",
                    KuroGame.Punish => "--game=punish",
                    _ => DateTime.UtcNow.Ticks.ToString(),
                });
            }
        }
        catch (Exception)
        {
            // 主实例可能正在退出:静默即可,次实例照常结束
        }
    }

    /// <summary>
    /// 主实例启动唤起监听(后台线程,每次消费一个信号)。
    /// 非主实例(含冒烟模式跳过单实例的场景)为空操作,避免测试实例抢消费真实次实例的唤起信号。
    /// </summary>
    public static void StartActivationListener()
    {
        if (!IsPrimary)
        {
            return;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var events = _activationEvents!;
            var thread = new Thread(() =>
            {
                while (true)
                {
                    int index;
                    try
                    {
                        index = WaitHandle.WaitAny(events);
                    }
                    catch (Exception)
                    {
                        return; // 句柄失效等异常:结束监听,不影响主流程
                    }
                    Dispatcher.UIThread.Post(() => ActivateMainWindow(ActivationTargets[index]));
                }
            })
            {
                IsBackground = true,
                Name = "McKuro-ActivationListener",
            };
            thread.Start();
        }
        else
        {
            // Unix:轮询标记文件(500ms 粒度,唤起延迟可接受)
            var thread = new Thread(() =>
            {
                var signalPath = GetSignalFilePath();
                while (true)
                {
                    try
                    {
                        if (File.Exists(signalPath))
                        {
                            var game = ParseGame([File.ReadAllText(signalPath)]);
                            File.Delete(signalPath);
                            Dispatcher.UIThread.Post(() => ActivateMainWindow(game));
                        }
                    }
                    catch (Exception)
                    {
                        // 单次失败(文件正被次实例写入/瞬时权限问题)不能让监听永久退出:下一拍再试
                    }
                    Thread.Sleep(500);
                }
            })
            {
                IsBackground = true,
                Name = "McKuro-ActivationListener",
            };
            thread.Start();
        }
    }

    /// <summary>
    /// 唤起标记文件路径:当前用户的数据目录(macOS ~/Library/Application Support/McKuro,
    /// Linux ~/.config/McKuro)。此时 AppServices 尚未初始化,直接按默认数据目录规则取。
    /// </summary>
    private static string GetSignalFilePath()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "McKuro",
            ShowSignalFileName);

    private static void ActivateMainWindow(KuroGame? game)
    {
        // 启动极早期(主窗口尚未创建)收到的唤起信号:窗口随后本来就会显示,忽略即可。
        if (Application.Current?.ApplicationLifetime
            is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow win })
        {
            win.RestoreFromHidden();
            if (game is { } target && win.DataContext is MainWindowViewModel vm)
                vm.OpenGameLauncher(target);
        }
    }
}
