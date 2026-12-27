using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Infrastructure;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>
/// 启动器页左侧「菜单」按钮展开的功能项(对齐官方启动器的左上角菜单):
/// 游戏设置 / 检查更新 / 修复游戏 / 创建快捷方式 / 强制退出游戏 / 查看截图。
/// </summary>
public sealed partial class LauncherViewModel
{
    /// <summary>菜单是否展开。</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isGameMenuOpen;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isPunishVersionOpen;

    partial void OnIsGameMenuOpenChanged(bool value)
    {
        if (!value) IsPunishVersionOpen = false;
    }

    [RelayCommand]
    private void TogglePunishVersion()
    {
        if (IsGameMenuOpen && IsPunishSelected) IsPunishVersionOpen = !IsPunishVersionOpen;
    }

    [RelayCommand]
    private async Task CheckPunishFromMenuAsync()
    {
        if (!IsPunishSelected || !Punish.CanCheck) return;
        CloseGameMenu();
        await Punish.CheckCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task BrowsePunishFromMenuAsync()
    {
        if (!IsPunishSelected || !Punish.CanCheck) return;
        CloseGameMenu();
        await Punish.BrowseCommand.ExecuteAsync(null);
    }

    private void SetMenuStatus(string text)
    {
        if (IsPunishSelected) Punish.Status = text;
        else StatusText = text;
    }

    /// <summary>切换左侧功能菜单。</summary>
    [RelayCommand]
    private void ToggleGameMenu() => IsGameMenuOpen = !IsGameMenuOpen;

    /// <summary>关闭左侧功能菜单(选中任一项后调用)。</summary>
    private void CloseGameMenu() => IsGameMenuOpen = false;

    /// <summary>检查游戏更新。</summary>
    [RelayCommand]
    private async Task CheckGameUpdateAsync()
    {
        CloseGameMenu();
        await CheckUpdateAsync();
    }

    /// <summary>修复游戏(复用既有修复流程)。</summary>
    [RelayCommand]
    private async Task RepairGameFromMenuAsync()
    {
        CloseGameMenu();
        await RepairGameAsync();
    }

    /// <summary>
    /// 检查重复文件(手动体积自检)。
    /// <para>
    /// 与其它菜单项不同:这里<b>先不关菜单</b>,等扫描真正开始(状态栏已出现"正在检查…")再关。
    /// 原先所有菜单项都"点了立刻关面板",而检查重复文件需要枚举整个游戏目录(数万文件,数秒到数十秒),
    /// 面板一关、状态栏又没绑定,用户看到的就是"点了一下什么都没发生"(2026-10 反馈)。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task CheckResidueFromMenuAsync()
    {
        var task = CheckResidueCoreAsync(promptAlways: true, skipBusyGuard: false);
        // 给状态栏一帧时间把"正在检查…"画出来,再收起菜单
        await Task.Yield();
        CloseGameMenu();
        await task;
    }

    /// <summary>
    /// 打开「游戏资源」弹窗:分类体积(同心圆)+ 设备信息。
    /// <para>
    /// 与「检查重复文件」同一类"看一眼就走"的诊断面板,所以放在功能菜单里而不是设置页 ——
    /// 用户是从启动页发现"体积不对劲"才点进来的,让他再走「设置 → 游戏 → ⋯」会绕远。
    /// </para>
    /// <para>
    /// <b>不设 IsBusy</b>:弹窗自己承担扫描的进度反馈,占住启动页的忙碌位会让整页按钮变灰,
    /// 而弹窗是模态的、用户本来也点不到启动页 —— 那只是白白把状态栏拖成"正在做事"。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task OpenGameResourceAsync()
    {
        CloseGameMenu();
        if (!IsPunishSelected && !NativeGameManagementSupported)
        {
            StatusText = PlatformGameNotice;
            return;
        }

        var owner = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        await McKuro.Views.GameResourceWindow.ShowAsync(owner, IsPunishSelected ? Punish.GameRootDir : AppServices.Paths.GameRootDir);
    }

    /// <summary>创建桌面快捷方式(指向启动器自身)。</summary>
    [RelayCommand]
    private async Task CreateDesktopShortcutAsync()
    {
        CloseGameMenu();
        if (!DesktopShortcutService.IsSupported)
        {
            SetMenuStatus(LanguageService.Format("Launcher.ShortcutUnsupported"));
            return;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            SetMenuStatus(LanguageService.Format("Launcher.ShortcutFailed"));
            return;
        }

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(desktop))
        {
            SetMenuStatus(LanguageService.Format("Launcher.ShortcutFailed"));
            return;
        }

        var name = LanguageService.Format(IsPunishSelected ? "Launcher.Punish.ShortcutName" : "Launcher.ShortcutName");
        var path = Path.Combine(desktop, name + ".lnk");
        var game = _selectedGame;
        var created = await Task.Run(() => DesktopShortcutService.CreateShortcut(
            path,
            exe,
            workingDir: Path.GetDirectoryName(exe),
            arguments: game == KuroGame.Punish ? "--game=punish" : "--game=waves",
            description: name));
        if (game != _selectedGame) return;

        // 成功 = 一次性结论(用户已经拿到快捷方式,不需要再做什么)→ 自动消失;
        // 失败要常驻,让用户看见"为什么没建成"。
        if (created is not null)
        {
            var message = LanguageService.Get("Launcher.ShortcutCreated");
            if (IsPunishSelected) Punish.Status = message;
            else SetTransientStatus(message);
        }
        else
        {
            SetMenuStatus(LanguageService.Format("Launcher.ShortcutFailed"));
        }
    }

    /// <summary>游戏是否正在运行(决定「强制退出游戏」是否可用)。</summary>
    public bool CanForceExitGame => IsPunishSelected ? Punish.IsPunishLaunching : GameMonitor.State != GameSessionState.Idle;

    /// <summary>强制退出游戏(结束游戏进程)。</summary>
    [RelayCommand]
    private void ForceExitGame()
    {
        CloseGameMenu();
        if (IsPunishSelected)
        {
            Punish.ForceExit();
            return;
        }
        if (!CanForceExitGame)
        {
            StatusText = LanguageService.Format("Launcher.NoGameRunning");
            return;
        }

        var killed = KillGameProcesses();
        GameMonitor.Reset();
        StatusText = killed > 0
            ? LanguageService.Format("Launcher.GameForceExited")
            : LanguageService.Format("Launcher.GameForceExitFailed");
    }

    /// <summary>
    /// 强制退出允许匹配的进程名:只认游戏自己的 exe(根 exe + 客户端 exe,外加用户在设置里
    /// 指定的、位于游戏目录内的启动 exe)。
    /// <para>
    /// <b>不复用 <see cref="BuildGameProcessNames"/>(L27)</b>:进程监控为了识别「游戏中」会把自定义启动程序
    /// 也加进名单,而它可能是 python / powershell / cmd 这类通用宿主 —— 按名字 Kill 整棵进程树会误杀
    /// 系统里所有同名的无关进程。Core 的 LaunchGame 目前不回传 PID,没法只杀"本次启动的那棵树",
    /// 所以退而求其次:只按已知的游戏 exe 名匹配。
    /// </para>
    /// </summary>
    private IReadOnlyList<string> BuildKillableProcessNames()
    {
        var names = new List<string>
        {
            Path.GetFileNameWithoutExtension(GamePathResolver.ExeRootName),
            Path.GetFileNameWithoutExtension(GamePathResolver.ExeClientRelative),
        };

        // 自定义启动程序不在此列;普通启动的 exe 只有位于游戏目录内才视为游戏进程
        if (!AppServices.Settings.Current.CustomLauncherEnabled
            && _gameUpdater.ResolveLaunchExePath() is { Length: > 0 } launched
            && AppServices.Paths.GameRootDir is { Length: > 0 } root
            && IsPathUnderRoot(root, launched))
        {
            var name = Path.GetFileNameWithoutExtension(launched);
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(name);
            }
        }
        return names;
    }

    /// <summary>路径是否位于 root 之内(路径格式非法时按"不在"处理,不抛异常)。</summary>
    private static bool IsPathUnderRoot(string root, string path)
    {
        try
        {
            return McKuro.Core.Infrastructure.ArchivePathGuard.IsUnderRoot(
                Path.GetFullPath(root), Path.GetFullPath(path));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>结束命中的游戏进程(只按游戏自身 exe 名匹配,见 <see cref="BuildKillableProcessNames"/>)。</summary>
    private int KillGameProcesses()
    {
        int killed = 0;
        foreach (var name in BuildKillableProcessNames())
        {
            Process[] procs;
            try
            {
                procs = Process.GetProcessesByName(name);
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var p in procs)
            {
                try
                {
                    p.Kill(entireProcessTree: true);
                    killed++;
                }
                catch (Exception)
                {
                    // 单个进程结束失败(已退出/权限不足)不阻断其余
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        return killed;
    }
}
