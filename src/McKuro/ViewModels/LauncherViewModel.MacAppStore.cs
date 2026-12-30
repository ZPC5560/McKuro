using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>
/// 启动页 macOS 原生版（Mac App Store WutheringWaves.app）支持：
/// 启动游戏、读取本地版本、查询 App Store 最新版本并拉起 App Store 更新。
/// <para>
/// 与 Windows PC 包完全隔离:不下载 Windows 差分清单、不改写 .pak,避免破坏 App Store 代码签名。
/// </para>
/// </summary>
public sealed partial class LauncherViewModel
{
    private readonly MacAppStoreGameManager _macApp = AppServices.MacApp;

    /// <summary>是否处于 macOS 鸣潮原生版模式（不作用于战双）。</summary>
    public bool IsMacAppMode => !IsPunishSelected
        && (ForceMacAppModeForTest ?? (OperatingSystem.IsMacOS() && _nativeGameManagementSupported is null));

    /// <summary>仅测试用:强制打开/关闭 mac 原生模式;null = 按操作系统。</summary>
    internal bool? ForceMacAppModeForTest { get; set; }

    private string? _macStoreVersion;
    private string? _macAppStoreUrl;
    private string _macLocalVersion = "-";
    private DateTime _macLastCheckUtc = DateTime.MinValue;
    private int _macCheckGeneration;

    /// <summary>App Store 是否发现比本地更新的版本（只读,由 Mac 检查流程更新）。</summary>
    public bool MacHasStoreUpdate { get; private set; }

    /// <summary>界面显示的本地版本（mac 模式下 WavesInstalledVersion 绑定用）。</summary>
    public string MacLocalVersionText
    {
        get => _macLocalVersion;
        private set
        {
            if (_macLocalVersion == value) return;
            _macLocalVersion = value;
            OnPropertyChanged(nameof(MacLocalVersionText));
        }
    }

    public string? MacStoreVersion => _macStoreVersion;

    /// <summary>mac 模式下启动器页常驻版本卡（本地版本 + App Store 最新版本 + 状态）；非 mac 模式为 null。</summary>
    public LauncherVersionCard? MacVersionCard => !IsMacAppMode ? null : new(
        LanguageService.Get("Launcher.Mac.CardTitle"),
        InstallStateText,
        _macStoreVersion ?? LanguageService.Get("Launcher.Mac.NotInstalled"),
        MacLocalVersionText == "-" ? null : MacLocalVersionText);

    /// <summary>主按钮下方/旁边的 App Store 更新入口可见性。</summary>
    public bool ShowMacAppStoreUpdateButton => IsMacAppMode && IsInstalled && MacHasStoreUpdate;

    /// <summary>未安装时的「前往 App Store 下载」按钮。</summary>
    public bool ShowMacOpenAppStoreButton => IsMacAppMode && !IsInstalled;

    /// <summary>mac 模式下启动按钮在无更新时显示;有更新时也保留启动（用户可先更新也可继续玩当前版）。</summary>
    public bool ShowMacLaunchButton => IsMacAppMode && IsInstalled && !IsPunishSelected;

    public bool ShowMacPlatformNotice => IsMacAppMode && !IsInstalled;

    private const string MacReleaseCacheFileName = "mac_app_store_release.json";

    public sealed record MacStoreCache(string Version, string? TrackViewUrl, string SavedAtUtc);

    private void LoadCachedMacRelease()
    {
        try
        {
            var path = Path.Combine(AppServices.AppDataDir, MacReleaseCacheFileName);
            if (!File.Exists(path)) return;
            var cache = JsonSerializer.Deserialize(File.ReadAllText(path), MacStoreCacheJsonContext.Default.MacStoreCache);
            if (cache is { Version.Length: > 0 })
            {
                _macStoreVersion = cache.Version;
                _macAppStoreUrl = cache.TrackViewUrl;
            }
        }
        catch (Exception)
        {
            // 缓存损坏忽略,重新查询即可
        }
    }

    private void SaveCachedMacRelease(MacStoreRelease release)
    {
        try
        {
            var path = Path.Combine(AppServices.AppDataDir, MacReleaseCacheFileName);
            var json = JsonSerializer.Serialize(new MacStoreCache(release.Version, release.TrackViewUrl, DateTime.UtcNow.ToString("O")),
                MacStoreCacheJsonContext.Default.MacStoreCache);
            McKuro.Core.Infrastructure.AtomicFile.WriteAllText(path, json);
        }
        catch (Exception)
        {
            // 缓存写失败不影响主流程
        }
    }

    private void NotifyMacAppProperties()
    {
        OnPropertyChanged(nameof(IsMacAppMode));
        OnPropertyChanged(nameof(MacVersionCard));
        OnPropertyChanged(nameof(ShowMacAppStoreUpdateButton));
        OnPropertyChanged(nameof(ShowMacOpenAppStoreButton));
        OnPropertyChanged(nameof(ShowMacLaunchButton));
        OnPropertyChanged(nameof(ShowMacPlatformNotice));
        OnPropertyChanged(nameof(VersionCard));
        OnPropertyChanged(nameof(ShowInstallUpdate));
        OnPropertyChanged(nameof(ShowInstallButton));
        OnPropertyChanged(nameof(ShowLaunchButton));
        OnPropertyChanged(nameof(ShowRepairButton));
        OnPropertyChanged(nameof(ShowTopUpButton));
        OnPropertyChanged(nameof(ShowResourceLevelPill));
        OnPropertyChanged(nameof(ShowPredownloadEntry));
        OnPropertyChanged(nameof(ShowPredownloadCompleted));
        OnPropertyChanged(nameof(ShowDownloadCard));
        OnPropertyChanged(nameof(ShowMacOptionsCard));
        OnPropertyChanged(nameof(HasNativePcPackageManagement));
        OnPropertyChanged(nameof(ShowLauncherMenuButton));
        OnPropertyChanged(nameof(ShowForceExitMenuItem));
        OnPropertyChanged(nameof(NativeGameManagementSupported));
        UpdateLaunchButtonEnabled();
    }

    /// <summary>Windows 式 PC 差分安装/修复/画质管理是否可用（macOS 原生 App 不支持）。</summary>
    public bool HasNativePcPackageManagement => NativeGameManagementSupported && !IsMacAppMode;

    /// <summary>左上角功能菜单按钮是否可见:PC 管理可用、战双、或 macOS 原生版(检查更新/在 Finder 中显示/强制退出)。</summary>
    public bool ShowLauncherMenuButton => IsPunishSelected || IsMacAppMode || NativeGameManagementSupported;

    /// <summary>mac 模式下启动器页右上信息提示（已安装时不显示冗余提示，未安装时说明 App Store 渠道）。</summary>
    public string MacPlatformNoticeText => LanguageService.Get("Launcher.Mac.PlatformNotInstalledNotice");

    /// <summary>是否显示 mac 安装说明卡。</summary>
    public bool ShowMacOptionsCard => IsMacAppMode && IsInstalled;

    public string MacAppLocationText => MacAppStoreGameManager.ResolveAppBundlePath(AppServices.Paths.GameRootDir)
        ?? _macApp.ResolveInstallation()?.AppBundlePath ?? "";

    private bool RefreshMacState()
    {
        NotifyMacAppProperties();
        if (!IsMacAppMode) return false;

        if (_macStoreVersion is null) LoadCachedMacRelease();
        var installation = _macApp.ResolveInstallation();
        IsInstalled = installation is not null;
        HasPredownload = false;
        PredownloadCompleted = false;
        PredownloadStateText = "";
        UpdateBytes = 0;
        CanTopUpResources = false;

        // 如果外部进程已经在运行（非本会话拉起），把按钮状态对齐
        if (_macApp.IsRunning() && GameMonitor.State == GameSessionState.Idle)
        {
            GameMonitor.BeginLaunch(MacAppStoreGameManager.ProcessNames, null);
        }

        if (installation is not null)
        {
            MacLocalVersionText = installation.ShortVersion;
            WavesInstalledVersion = installation.ShortVersion;
            HasUpdate = MacHasStoreUpdate;
            ServerVersionText = _macStoreVersion ?? "-";
            InstallStateText = MacHasStoreUpdate && _macStoreVersion is { Length: > 0 }
                ? LanguageService.Format("Launcher.Mac.NewVersionFormat", _macStoreVersion, installation.ShortVersion)
                : LanguageService.Format("Launcher.Mac.NoticeReadyFormat", installation.ShortVersion);
        }
        else
        {
            MacLocalVersionText = "-";
            WavesInstalledVersion = null;
            HasUpdate = false;
            MacHasStoreUpdate = false;
            ServerVersionText = "-";
            InstallStateText = LanguageService.Get("Launcher.Mac.NotInstalled");
        }

        NotifyMacAppProperties();
        return true;
    }

    private async Task CheckMacAppUpdateCoreAsync(bool interactive)
    {
        if (!IsMacAppMode || IsBusy || IsOperationRunning) return;
        var generation = ++_macCheckGeneration;
        var localRoot = AppServices.Paths.GameRootDir;
        IsBusy = true;
        try
        {
            if (interactive) StatusText = LanguageService.Get("Launcher.Mac.CheckingStore");
            var result = await _macApp.CheckForUpdateAsync();
            if (generation != _macCheckGeneration || localRoot != AppServices.Paths.GameRootDir || IsPunishSelected) return;

            if (!result.Succeeded)
            {
                if (interactive)
                {
                    var local = result.Installation?.ShortVersion ?? MacLocalVersionText;
                    StatusText = LanguageService.Format("Launcher.Mac.StoreCheckFailed", local);
                }
                RefreshMacState();
                return;
            }

            _macStoreVersion = result.StoreRelease!.Version;
            _macAppStoreUrl = result.StoreRelease.TrackViewUrl;
            MacHasStoreUpdate = result.HasUpdate;
            _macLastCheckUtc = DateTime.UtcNow;
            SaveCachedMacRelease(result.StoreRelease);
            RefreshMacState();
            if (interactive)
            {
                StatusText = result.HasUpdate
                    ? LanguageService.Format("Launcher.Mac.NewVersionFormat", _macStoreVersion, result.Installation?.ShortVersion)
                    : LanguageService.Format("Launcher.Mac.LatestFormat", result.Installation?.ShortVersion);
            }
        }
        catch (Exception ex)
        {
            if (interactive) StatusText = LanguageService.Format("Launcher.CheckFailedWith", ex.Message);
        }
        finally
        {
            if (generation == _macCheckGeneration)
            {
                IsBusy = false;
            }
        }
    }

    /// <summary>仅测试用:直接注入一次 App Store 查询结果并刷新界面状态(不发起网络请求)。</summary>
    internal void SetMacStoreReleaseForTest(string storeVersion, bool hasUpdate)
    {
        _macStoreVersion = storeVersion;
        _macAppStoreUrl = null;
        MacHasStoreUpdate = hasUpdate;
        RefreshMacState();
    }

    /// <summary>macOS 检查更新菜单入口（复用「检查游戏更新」命令）。</summary>
    public Task CheckMacAppUpdateAsync(bool interactive = true) => CheckMacAppUpdateCoreAsync(interactive);

    /// <summary>「App Store 更新」按钮：先刷新一次商店版本（2 分钟内不重复请求），若有新版则直接拉起 App Store 更新页。</summary>
    [RelayCommand]
    private async Task UpdateViaAppStoreAsync()
    {
        if (!IsMacAppMode || IsBusy) return;
        StatusText = LanguageService.Get("Launcher.Mac.UpdateInProgress");
        if ((DateTime.UtcNow - _macLastCheckUtc).TotalMinutes >= 2 || _macStoreVersion is null)
        {
            await CheckMacAppUpdateCoreAsync(interactive: false);
        }
        // 不论是否检测到新版都允许打开 App Store 页面（用户可在 App Store 自行拉取刷新）,但先给用户明确反馈
        if (MacAppStoreGameManager.OpenAppStoreUpdatePage(_macAppStoreUrl, out var error))
        {
            SetTransientStatus(LanguageService.Get("Launcher.Mac.UpdateOpened"));
        }
        else
        {
            StatusText = LanguageService.Format("Launcher.Mac.UpdateFailed", error);
        }
    }

    /// <summary>未安装时的「前往 App Store 下载」按钮。</summary>
    [RelayCommand]
    private void OpenMacAppStoreDownload()
    {
        if (MacAppStoreGameManager.OpenAppStorePage(out var error))
            StatusText = LanguageService.Get("Launcher.Mac.UpdateOpened");
        else
            StatusText = LanguageService.Format("Launcher.Mac.AppStoreOpenFailed", error);
    }

    /// <summary>在 Finder 中定位已安装的 .app（mac 平台菜单项）。</summary>
    [RelayCommand]
    private void RevealMacAppInFinder()
    {
        var app = _macApp.ResolveInstallation()?.AppBundlePath;
        if (app is null)
        {
            StatusText = LanguageService.Get("Launcher.Mac.NotInstalled");
            return;
        }
        if (!AppServices.OpenInFileManager(app))
            StatusText = LanguageService.Get("Launcher.Mac.NotInstalled");
    }

    private bool LaunchMacApp()
    {
        // 启动前先刷新一次安装信息(外部刚更新完版本号也会跟着更新)
        RefreshMacState();
        var s = AppServices.Settings.Current;
        var args = MacAppStoreGameManager.SplitArguments(s.StartGameArguments);
        var result = _macApp.Launch(args);
        if (result.Outcome != MacGameLaunchOutcome.Launched)
        {
            StatusText = LanguageService.Format("Launcher.LaunchFailed", result.Message);
            return false;
        }

        // Mac App Store 版无 PC 重启锁文件路径:传 null 关闭重启标记检测
        GameMonitor.BeginLaunch(MacAppStoreGameManager.ProcessNames, null);
        if (s.MinimizeOnLaunch && Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow w })
        {
            if (s.MinimizeLocationOnLaunch == "Tray") w.HideToTray();
            else if (w.WindowState != Avalonia.Controls.WindowState.Minimized) w.WindowState = Avalonia.Controls.WindowState.Minimized;
        }
        return true;
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(LauncherViewModel.MacStoreCache))]
internal sealed partial class MacStoreCacheJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
