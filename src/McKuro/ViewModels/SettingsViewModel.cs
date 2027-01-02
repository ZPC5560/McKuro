using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.Update;
using McKuro.Core.Services.Wallpaper;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>设置页。</summary>
public sealed partial class SettingsViewModel : ViewModelBase, IGamePage
{
    public HomeWallpaper Wallpaper => AppServices.Wallpaper;
    public CompanionController Companion => AppServices.Companion;

    private readonly IMessenger _messenger;
    private KuroGame _selectedGame = KuroGame.Waves;
    private bool _syncingGameSettings;
    private int _directoryRevision;
    private GameSettings CurrentGameSettings => AppServices.Games.Get(_selectedGame).Module.GetSettings(AppServices.Settings.Current);
    private GameServerType[] _selectedServerChannels = [];
    public IReadOnlyList<SettingsGameOption> GameOptions { get; }
    internal Func<bool>? CanLeaveModule { get; init; }
    public KuroGame EditingGame => _selectedGame;
    public bool HasMultipleGames => GameOptions.Count(item => item.Enabled) > 1;
    public bool HasServerChoices => ServerTypes.Count > 0;
    public bool IsBuiltInGame => AppServices.Games.Get(_selectedGame).Module is BuiltInGameModule;

    // 兼容原有设置绑定，所有入口都经过同一个启用检查。
    public bool WavesGameEnabled
    {
        get => AppServices.Settings.Current.WavesGameEnabled;
        set => SetGameEnabled(KuroGame.Waves, value);
    }
    public bool PunishGameEnabled
    {
        get => AppServices.Settings.Current.PunishGameEnabled;
        set => SetGameEnabled(KuroGame.Punish, value);
    }
    public bool BothGamesEnabled => WavesGameEnabled && PunishGameEnabled;
    public bool CanDisableWavesGame => !WavesGameEnabled || HasMultipleGames;
    public bool CanDisablePunishGame => !PunishGameEnabled || HasMultipleGames;

    internal void SetGameEnabled(KuroGame game, bool enabled)
    {
        var settings = AppServices.Settings.Current;
        if (settings.IsGameEnabled(game) == enabled) return;
        if (!enabled && !HasMultipleGames)
        {
            NotifyGameOptions();
            StatusText = LanguageService.Get("Settings.GameAvailability.KeepOneEnabled");
            return;
        }
        if (!enabled && (int)game == settings.SelectedGame && CanLeaveModule?.Invoke() == false)
        {
            NotifyGameOptions();
            StatusText = LanguageService.Get("Launcher.GameSwitch.Busy");
            return;
        }
        settings.SetGameEnabled(game, enabled);
        AppServices.Settings.Save();
        if (!enabled && game == _selectedGame)
            ApplyGlobalGame(AppServices.Games.Registry.Resolve((KuroGame)settings.SelectedGame, settings));
        else NotifyGameOptions();
        _messenger.Send(new GameAvailabilityChangedMessage(game, enabled));
    }

    private void NotifyGameOptions()
    {
        OnPropertyChanged(nameof(WavesGameEnabled));
        OnPropertyChanged(nameof(PunishGameEnabled));
        OnPropertyChanged(nameof(BothGamesEnabled));
        OnPropertyChanged(nameof(HasMultipleGames));
        OnPropertyChanged(nameof(CanDisableWavesGame));
        OnPropertyChanged(nameof(CanDisablePunishGame));
        foreach (var option in GameOptions) option.Refresh();
    }

    public string ArgsPlaceholder => LanguageService.Get(IsPunishSelected ? "Launch.PunishArgs" : "Launch.CustomArgs.Placeholder");
    public string LoginDescription => LanguageService.Get(IsPunishSelected ? "Notif.PunishLoginDesc" : "Notif.LoginToggleDesc");
    public IEnumerable<OfficialGameCardViewModel> VisibleOfficialGames => OfficialInstalledGames.Where(item => item.Game == _selectedGame);

    [RelayCommand]
    private void SelectSettingsGame(string key)
    {
        if (AppServices.Games.FindGame(key) is not { } game || !AppServices.Settings.Current.IsGameEnabled(game)) return;
        ApplyGlobalGame(game);
    }

    public bool IsPunishSelected => _selectedGame == KuroGame.Punish;
    public bool IsWavesSelected => _selectedGame == KuroGame.Waves;
    public string GameContextTitle => IsBuiltInGame
        ? LanguageService.Get(IsPunishSelected ? "Settings.PunishGameDir" : "Settings.GameDir")
        : $"{AppServices.Games.Get(_selectedGame).Module.DisplayName} · {LanguageService.Get("Section.GameDir")}";

    /// <summary>主窗口游戏切换时同步设置页的目录、渠道和启动参数上下文。</summary>
    public void ApplyGlobalGame(KuroGame game)
    {
        var appSettings = AppServices.Settings.Current;
        game = AppServices.Games.Registry.Resolve(game, appSettings);
        if (_selectedGame != game)
        {
            _directoryRevision++;
            StatusText = "";
            SkipVerifyInput = "";
        }
        _selectedGame = game;
        _syncingGameSettings = true;
        try
        {
            var settings = CurrentGameSettings;
            AutoSkipVerifyDelete = settings.AutoSkipVerifyDelete;
            SkipVerifyFiles.Clear();
            foreach (var path in settings.SkipVerifyFiles) SkipVerifyFiles.Add(path);
            NotifActivityEnabled = IsPunishSelected ? appSettings.PunishNotifActivityEnabled : IsWavesSelected && appSettings.NotifActivityEnabled;
            NotifLoginEnabled = IsPunishSelected ? appSettings.PunishNotifLoginEnabled : IsWavesSelected && appSettings.NotifLoginEnabled;
            NotifLivenessEnabled = IsPunishSelected ? appSettings.PunishNotifLivenessEnabled : IsWavesSelected && appSettings.NotifLivenessEnabled;
            GameRootDir = settings.GameRootDir;
            StartGameArguments = settings.StartGameArguments;
            StartGameExeName = settings.StartGameExeName;
            var punish = settings as PunishGameSettings;
            MinimizeOnLaunch = punish is null ? appSettings.MinimizeOnLaunch : punish.MinimizeOnLaunch;
            var location = punish is null ? appSettings.MinimizeLocationOnLaunch : punish.MinimizeLocationOnLaunch;
            MinimizeLocationIndex = location == "Tray" ? 1 : 0;
            AfterGameExitIndex = (punish is null ? appSettings.AfterGameExitAction : punish.AfterGameExitAction) switch
            {
                "ShowMainWindow" => 1,
                "ExitApp" => 2,
                _ => 0,
            };

            ServerTypes.Clear();
            if (game == KuroGame.Waves)
            {
                _selectedServerChannels =
                [
                    GameServerType.Unknown,
                    GameServerType.Official,
                    GameServerType.Bilibili,
                    GameServerType.WeGame,
                    GameServerType.Global,
                ];
                ServerTypes.Add(LanguageService.Format("Server.Auto"));
                ServerTypes.Add(LanguageService.Format("Server.Official"));
                ServerTypes.Add(LanguageService.Format("Server.Bilibili"));
                ServerTypes.Add("WeGame");
                ServerTypes.Add(LanguageService.Format("Server.Global"));
                SelectedServerIndex = settings.ServerType switch
                {
                    GameServerType.Official => 1,
                    GameServerType.Bilibili => 2,
                    GameServerType.WeGame => 3,
                    GameServerType.Global => 4,
                    _ => 0,
                };
            }
            else
            {
                _selectedServerChannels = AppServices.Games.Get(game).Module.Profile.Channels.Keys.Order().ToArray();
                foreach (var server in _selectedServerChannels) ServerTypes.Add(ServerLabel(server));
                SelectedServerIndex = Array.IndexOf(_selectedServerChannels, settings.ServerType);
            }
        }
        finally
        {
            _syncingGameSettings = false;
        }
        UpdateServerTypeText();
        NotifyGameOptions();
        OnPropertyChanged(nameof(EditingGame));
        OnPropertyChanged(nameof(IsBuiltInGame));
        OnPropertyChanged(nameof(HasServerChoices));
        OnPropertyChanged(nameof(IsPunishSelected));
        OnPropertyChanged(nameof(IsWavesSelected));
        OnPropertyChanged(nameof(GameContextTitle));
        OnPropertyChanged(nameof(ArgsPlaceholder));
        OnPropertyChanged(nameof(RepairPlaceholder));
        OnPropertyChanged(nameof(LoginDescription));
        OnPropertyChanged(nameof(VisibleOfficialGames));
        OnPropertyChanged(nameof(ShowMinimizeLocationSetting));
        if (SelectedCategory?.Key == SettingsCategoryKeys.Game) SyncSubTabs();
    }

    private static string ServerLabel(GameServerType server) => server switch
    {
        GameServerType.Official => LanguageService.Format("Server.Official"),
        GameServerType.Bilibili => LanguageService.Format("Server.Bilibili"),
        GameServerType.Global => LanguageService.Format("Server.Global"),
        GameServerType.Tw => LanguageService.Get("Server.Tw"),
        _ => server.ToString(),
    };

    [ObservableProperty]
    private string _gameRootDir;

    /// <summary>游戏目录即时保存(路径解析器通过 Func 自动读取最新值,无需重启)。</summary>
    partial void OnGameRootDirChanged(string value)
    {
        if (_syncingGameSettings) return;
        var profile = CurrentGameSettings;
        if (profile.GameRootDir == value) return;
        _directoryRevision++;
        profile.GameRootDir = value;
        AppServices.Settings.Save();
    }

    [ObservableProperty]
    private string _serverTypeText = "";

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private int _downloadConcurrency;

    /// <summary>并发下载数即时保存(改动即生效,无需点保存)。</summary>
    partial void OnDownloadConcurrencyChanged(int value)
    {
        var v = Math.Clamp(value, 1, 32);
        var s = AppServices.Settings.Current;
        s.DownloadConcurrency = v;
        AppServices.Settings.Save();
        foreach (var module in AppServices.Games.Registry.Modules)
            AppServices.Games.Get(module.Profile.Game).Downloader.SetConcurrency(v);
    }

    /// <summary>下载速度限制(MB/s,0 = 不限;对齐 Haiyu LimitSpeed)。</summary>
    [ObservableProperty]
    private int _limitSpeedMbps;

    /// <summary>下载限速即时保存(改动即生效,无需点保存)。</summary>
    partial void OnLimitSpeedMbpsChanged(int value)
    {
        var v = Math.Max(0, value);
        var s = AppServices.Settings.Current;
        s.LimitSpeedMbps = v;
        AppServices.Settings.Save();
        foreach (var module in AppServices.Games.Registry.Modules)
            AppServices.Games.Get(module.Profile.Game).Downloader.SetSpeedLimit((long)v * 1024 * 1024);
    }

    /// <summary>快速校验(对齐 Haiyu 1.4.3 FastVerify):分片文件只校验大小 + 若干采样分片(采样数按分片数放大,小文件全查)。</summary>
    [ObservableProperty]
    private bool _fastVerifyEnabled;

    [ObservableProperty]
    private bool _useManagedDiff;

    partial void OnUseManagedDiffChanged(bool value)
    {
        AppServices.Settings.Current.UseManagedDiff = value;
        AppServices.Settings.Save();
    }

    /// <summary>快速校验即时保存(改动即生效,无需点保存)。</summary>
    partial void OnFastVerifyEnabledChanged(bool value)
    {
        AppServices.Settings.Current.FastVerifyEnabled = value;
        AppServices.Settings.Save();
    }

    /// <summary>
    /// 安装/修复完成后的「重复文件自检」(默认开):比对目录占用与清单总量,
    /// 发现明显过大的残留时弹窗询问是否删除。
    /// </summary>
    [ObservableProperty]
    private bool _installResidueCheckEnabled = true;

    partial void OnInstallResidueCheckEnabledChanged(bool value)
    {
        AppServices.Settings.Current.InstallResidueCheckEnabled = value;
        AppServices.Settings.Save();
    }

    // 游戏启动参数(对齐 Haiyu StartGameOption)
    [ObservableProperty]
    private bool _useDx11;

    partial void OnUseDx11Changed(bool value)
    {
        AppServices.Settings.Current.UseDx11 = value;
        AppServices.Settings.Save();
    }

    [ObservableProperty]
    private bool _disableDlss;

    partial void OnDisableDlssChanged(bool value)
    {
        AppServices.Settings.Current.DisableDlss = value;
        AppServices.Settings.Save();
    }

    [ObservableProperty]
    private string _startGameArguments = "";

    partial void OnStartGameArgumentsChanged(string value)
    {
        if (_syncingGameSettings) return;
        CurrentGameSettings.StartGameArguments = value;
        // 文本框逐键触发:走合并写入,连续输入只落盘一次(M39)
        _ = AppServices.Settings.SaveAsync();
    }

    public override void OnNavigatedTo()
    {
        ApplyGlobalGame(_selectedGame);
        RefreshOfficialLauncherOnEntry();
        // 更新包占用按需重算:目录内容只在下载/安装/清理时变化,进页刷新一次即可,
        // 不必常驻轮询(单次枚举最多几百个文件 + 几次 syscall)。
        RefreshUpdateCacheInfo();
        RefreshLogInfo();
    }

    [ObservableProperty]
    private string _startGameExeName = "";

    partial void OnStartGameExeNameChanged(string value)
    {
        if (_syncingGameSettings) return;
        CurrentGameSettings.StartGameExeName = value;
        _ = AppServices.Settings.SaveAsync(); // 文本框逐键触发:合并写入
    }

    // ---------- 自定义启动程序(mod 加载器等外部程序) ----------

    /// <summary>启用自定义启动程序(关闭时保留已选路径,下次开启不用重选)。</summary>
    [ObservableProperty]
    private bool _customLauncherEnabled;

    partial void OnCustomLauncherEnabledChanged(bool value)
    {
        AppServices.Settings.Current.CustomLauncherEnabled = value;
        AppServices.Settings.Save();
    }

    /// <summary>自定义启动程序的绝对路径。</summary>
    [ObservableProperty]
    private string _customLauncherPath = "";

    partial void OnCustomLauncherPathChanged(string value)
    {
        AppServices.Settings.Current.CustomLauncherPath = value;
        AppServices.Settings.Save();
    }

    /// <summary>自定义启动器自己的附加参数(追加在游戏参数之后)。</summary>
    [ObservableProperty]
    private string _customLauncherArguments = "";

    partial void OnCustomLauncherArgumentsChanged(string value)
    {
        AppServices.Settings.Current.CustomLauncherArguments = value;
        _ = AppServices.Settings.SaveAsync(); // 文本框逐键触发:合并写入
    }

    /// <summary>选择自定义启动程序(文件选择器);选完即时保存。</summary>
    [RelayCommand]
    private async Task BrowseCustomLauncherAsync()
    {
        var lifetime = Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
        var topLevel = lifetime?.MainWindow;
        if (topLevel is null)
        {
            return;
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(
            new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = LanguageService.Format("Settings.PickCustomLauncherTitle"),
                AllowMultiple = false,
                // 只列可执行文件;Windows 上是 .exe,macOS/Linux 上筛可执行位由系统对话框处理,
                // 因此这里只在 Windows 加扩展名过滤(跨平台硬编码 .exe 会让人选不到)。
                FileTypeFilter = OperatingSystem.IsWindows()
                    ? [new Avalonia.Platform.Storage.FilePickerFileType("可执行文件")
                        {
                            Patterns = ["*.exe"],
                        }]
                    : null,
            });
        if (files.Count == 0)
        {
            return;
        }

        CustomLauncherPath = files[0].Path.LocalPath;
    }

    /// <summary>启动游戏后最小化主窗口。</summary>
    [ObservableProperty]
    private bool _minimizeOnLaunch;

    partial void OnMinimizeOnLaunchChanged(bool value)
    {
        if (_syncingGameSettings || !IsBuiltInGame) return;
        if (CurrentGameSettings is PunishGameSettings punish) punish.MinimizeOnLaunch = value;
        else AppServices.Settings.Current.MinimizeOnLaunch = value;
        AppServices.Settings.Save();
        OnPropertyChanged(nameof(ShowMinimizeLocationSetting));
    }

    // ---------- 启动后最小化位置 / 游戏结束后窗口状态 ----------

    /// <summary>启动后最小化位置选项(任务栏 / 系统托盘;macOS 对应 Dock / 菜单栏)。</summary>
    public ObservableCollection<string> MinimizeLocations { get; } =
        [LanguageService.Format("Minimize.Taskbar"), LanguageService.Format("Minimize.Tray")];

    /// <summary>游戏结束后软件窗口状态选项(保持原样 / 显示主窗口 / 自动退出软件)。</summary>
    public ObservableCollection<string> AfterGameExitActions { get; } =
        [LanguageService.Format("AfterExit.Keep"), LanguageService.Format("AfterExit.Show"), LanguageService.Format("AfterExit.Exit")];

    /// <summary>最小化位置行是否显示:仅启用「启动游戏后最小化主窗口」时显示。</summary>
    public bool ShowMinimizeLocationSetting => IsBuiltInGame && MinimizeOnLaunch;

    /// <summary>最小化位置:0=任务栏,1=系统托盘。</summary>
    [ObservableProperty]
    private int _minimizeLocationIndex;

    /// <summary>最小化位置即时保存(无需点保存)。</summary>
    partial void OnMinimizeLocationIndexChanged(int value)
    {
        if (_syncingGameSettings || !IsBuiltInGame || value is < 0 or > 1) return;
        var location = value == 1 ? "Tray" : "Taskbar";
        if (CurrentGameSettings is PunishGameSettings punish) punish.MinimizeLocationOnLaunch = location;
        else AppServices.Settings.Current.MinimizeLocationOnLaunch = location;
        AppServices.Settings.Save();
    }

    /// <summary>游戏结束后窗口状态:0=保持原样,1=显示主窗口,2=自动退出软件。</summary>
    [ObservableProperty]
    private int _afterGameExitIndex;

    /// <summary>游戏结束后窗口状态即时保存(无需点保存)。</summary>
    partial void OnAfterGameExitIndexChanged(int value)
    {
        if (_syncingGameSettings || !IsBuiltInGame || value is < 0 or > 2) return;
        var action = value switch
        {
            1 => "ShowMainWindow",
            2 => "ExitApp",
            _ => "KeepCurrent",
        };
        if (CurrentGameSettings is PunishGameSettings punish) punish.AfterGameExitAction = action;
        else AppServices.Settings.Current.AfterGameExitAction = action;
        AppServices.Settings.Save();
    }

    [ObservableProperty]
    private bool _backgroundVideoEnabled;

    /// <summary>背景视频开关即时保存(切换立即生效,无需点保存)。</summary>
    partial void OnBackgroundVideoEnabledChanged(bool value)
    {
        AppServices.Settings.Current.BackgroundVideoEnabled = value;
        AppServices.Settings.Save();
        OnPropertyChanged(nameof(IsCustomVideoPreviewActive));
    }

    // ---------- 背景视频清晰度(1080p / 4K) ----------

    /// <summary>解码清晰度档位(0=720p/1=1080p/2=4K/3=原生),即时保存并重建启动页播放会话。</summary>
    [ObservableProperty]
    private int _backgroundVideoQuality;

    partial void OnBackgroundVideoQualityChanged(int value)
    {
        AppServices.Settings.Current.BackgroundVideoQuality = Math.Clamp(value, 0, 3);
        AppServices.Settings.Save();
        // 启动页 VideoBackgroundControl 绑定同一设置项,档位变化会重建会话(见其 QualityProperty 处理器)
        WeakReferenceMessenger.Default.Send(new BackgroundVideoQualityChangedMessage(value));
    }

    /// <summary>清晰度下拉项(索引即 BackgroundVideoQuality)。</summary>
    public ObservableCollection<string> VideoQualities { get; } =
    [
        LanguageService.Format("VideoQuality.720p"),
        LanguageService.Format("VideoQuality.1080p"),
        LanguageService.Format("VideoQuality.2160p"),
        LanguageService.Format("VideoQuality.Native"),
    ];

    // ---------- 其它页面的视频开关(省解码器/浏览器子进程内存) ----------

    /// <summary>角色数据页技能演示视频(关闭后不创建 mpv 解码会话)。</summary>
    [ObservableProperty]
    private bool _roleSkillDemoEnabled;

    partial void OnRoleSkillDemoEnabledChanged(bool value)
    {
        AppServices.Settings.Current.RoleSkillDemoEnabled = value;
        AppServices.Settings.Save();
        WeakReferenceMessenger.Default.Send(new RoleSkillDemoSettingsChangedMessage(value));
    }

    /// <summary>资讯页轮播视频(关闭后不创建 mpv 解码器,也不创建 B站/YouTube 内嵌 WebView)。</summary>
    [ObservableProperty]
    private bool _wikiBannerVideoEnabled;

    partial void OnWikiBannerVideoEnabledChanged(bool value)
    {
        AppServices.Settings.Current.WikiBannerVideoEnabled = value;
        AppServices.Settings.Save();
        WeakReferenceMessenger.Default.Send(new WikiBannerVideoSettingsChangedMessage(value));
    }

    // ---------- 启动页视频自定义(本地视频 / Wallpaper Engine 动态壁纸) ----------

    /// <summary>视频来源:0=官方宣传视频,1=自定义动态壁纸(即时保存)。</summary>
    [ObservableProperty]
    private int _backgroundVideoMode;

    partial void OnBackgroundVideoModeChanged(int value)
    {
        AppServices.Settings.Current.BackgroundVideoMode = value;
        AppServices.Settings.Save();
        OnPropertyChanged(nameof(IsCustomVideoMode));
        OnPropertyChanged(nameof(IsCustomVideoPreviewActive));
    }

    /// <summary>是否自定义模式(控制自定义区块显隐)。</summary>
    public bool IsCustomVideoMode => BackgroundVideoMode == 1;

    /// <summary>视频来源下拉项(索引即 BackgroundVideoMode)。</summary>
    public ObservableCollection<string> VideoSources { get; } =
        [LanguageService.Format("VideoSource.Official"), LanguageService.Format("VideoSource.Custom")];

    /// <summary>当前自定义视频绝对路径(即时保存)。</summary>
    [ObservableProperty]
    private string _customBackgroundVideoPath = "";

    partial void OnCustomBackgroundVideoPathChanged(string value)
    {
        AppServices.Settings.Current.CustomBackgroundVideoPath = value;
        AppServices.Settings.Save();
        OnPropertyChanged(nameof(HasCustomVideoPath));
        OnPropertyChanged(nameof(IsCustomVideoPreviewActive));
    }

    /// <summary>已选择自定义视频(控制预览区块显隐)。</summary>
    public bool HasCustomVideoPath => !string.IsNullOrWhiteSpace(CustomBackgroundVideoPath);

    /// <summary>
    /// 自定义视频预览是否真正可见(预览控件的 IsVideoEnabled 绑定它)。
    /// <para>
    /// 预览外面套了四层 IsVisible(视频子页 → 背景视频开关 → 自定义模式 → 已选路径),
    /// 但 IsVisible=false 只隐藏、不卸载:控件仍挂在视觉树上,照样拉起 mpv 会话在后台解码。
    /// 选过一次自定义视频后,哪怕切回官方模式、或停在设置的其它分类,都会常驻一个
    /// 看不见的播放会话。这里把四个条件合成一个开关,不可见即不播放。
    /// </para>
    /// </summary>
    public bool IsCustomVideoPreviewActive =>
        IsAppearanceVideoActive && BackgroundVideoEnabled && IsCustomVideoMode && HasCustomVideoPath;

    /// <summary>自定义视频封面路径(WE 包的 preview.jpg;本地文件选择时为空,设置页直接实时预览)。</summary>
    [ObservableProperty]
    private string _customVideoCoverPath = "";

    /// <summary>扫描到的 Wallpaper Engine 视频壁纸条目(选择面板数据源)。</summary>
    public ObservableCollection<WallpaperVideoEntry> WallpaperEntries { get; } = [];

    [ObservableProperty]
    private bool _hasWallpaperEntries;

    /// <summary>扫描/选择状态提示。</summary>
    [ObservableProperty]
    private string _wallpaperScanStatus = "";

    /// <summary>上次扫描的 WE 内容目录(即时保存,记忆用)。</summary>
    [ObservableProperty]
    private string _wallpaperEngineDir = "";

    partial void OnWallpaperEngineDirChanged(string value)
    {
        AppServices.Settings.Current.WallpaperEngineDir = value;
        AppServices.Settings.Save();
    }

    /// <summary>直接选择本地视频文件作为动态壁纸。</summary>
    [RelayCommand]
    private async Task BrowseCustomVideoAsync()
    {
        var topLevel = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (topLevel is null)
        {
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = LanguageService.Format("Settings.PickVideoTitle"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new Avalonia.Platform.Storage.FilePickerFileType(LanguageService.Format("Settings.VideoFiles"))
                {
                    Patterns = ["*.mp4", "*.webm", "*.mkv", "*.avi", "*.mov", "*.wmv"],
                },
            ],
        });
        if (files.Count == 0)
        {
            return;
        }
        CustomVideoCoverPath = ""; // 本地文件无封面,设置页用实时预览
        CustomBackgroundVideoPath = files[0].Path.LocalPath;
        BackgroundVideoMode = 1;
        WallpaperScanStatus = LanguageService.Format("Settings.PickedLocalVideo");
    }

    /// <summary>选择 Wallpaper Engine 内容目录并扫描视频壁纸(工坊 431960 目录或单个壁纸包目录)。</summary>
    [RelayCommand]
    private async Task BrowseWallpaperEngineAsync()
    {
        var topLevel = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (topLevel is null)
        {
            return;
        }
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
        {
            Title = LanguageService.Format("Settings.PickWeDirTitle"),
            AllowMultiple = false,
        });
        if (folders.Count == 0)
        {
            return;
        }
        var dir = folders[0].Path.LocalPath;
        WallpaperEngineDir = dir;
        WallpaperScanStatus = LanguageService.Format("Settings.Scanning");
        // 大目录(几十个包 + IO)不卡 UI 线程
        var entries = await Task.Run(() => WallpaperEngineScanner.Scan(dir));
        WallpaperEntries.Clear();
        foreach (var e in entries)
        {
            WallpaperEntries.Add(e);
        }
        HasWallpaperEntries = WallpaperEntries.Count > 0;
        WallpaperScanStatus = entries.Count > 0
            ? LanguageService.Format("Settings.ScanFound", entries.Count)
            : LanguageService.Format("Settings.ScanNone");
    }

    /// <summary>点选扫描结果条目 → 设为自定义壁纸(带封面)。</summary>
    [RelayCommand]
    private void SelectWallpaper(WallpaperVideoEntry? entry)
    {
        if (entry is null)
        {
            return;
        }
        CustomVideoCoverPath = entry.CoverPath ?? "";
        CustomBackgroundVideoPath = entry.VideoPath;
        BackgroundVideoMode = 1;
        WallpaperScanStatus = LanguageService.Format("Settings.PickedWallpaper", entry.Title);
    }

    // ---------- 首页 Live2D 模型(仅 Windows x64;Sparkle.Live2DView 渲染) ----------

    /// <summary>平台是否支持 Live2D 渲染(当前仅 Windows x64;不支持时整块只读展示指引)。</summary>
    public bool IsLive2DSupported => Live2DLocator.IsSupported;

    /// <summary>Cubism Core 是否已就绪(用户放置 Live2DCubismCore.dll 后即时反映)。</summary>
    [ObservableProperty]
    private bool _isLive2DCoreAvailable;

    [ObservableProperty]
    private bool _live2DEnabled;

    /// <summary>模型视线跟随鼠标(首页模型区域收到指针移动时视线/朝向跟随)。</summary>
    [ObservableProperty]
    private bool _live2DPointerFollow = true;

    /// <summary>导入的模型文件夹绝对路径。</summary>
    [ObservableProperty]
    private string _live2DModelDir = "";

    /// <summary>模型下拉选项。同名入口保留相对目录以区分角色。</summary>
    public ObservableCollection<string> Live2DModelOptions { get; } = [];

    [ObservableProperty]
    private int _selectedLive2DModelIndex = -1;

    [ObservableProperty]
    private float _live2DZoom = 1f;

    [ObservableProperty]
    private float _live2DPositionX;

    [ObservableProperty]
    private float _live2DPositionY;

    [ObservableProperty]
    private float _live2DOpacity = 1f;

    /// <summary>扫描/导入状态提示。</summary>
    [ObservableProperty]
    private string _live2DScanStatus = "";

    /// <summary>
    /// 生效的模型目录:已导入用导入目录;未导入时在首选 live2d 目录树中按选中模型名
    /// 定位实际所在子目录(模型可放在任意层级,加载不递归),与首页默认发现一致。
    /// 已导入目录同样要按名字解析 —— 导入的是根目录而模型在子目录时,直接返回根目录会
    /// 让预览按「根目录/模型名.model3.json」找文件而加载失败。
    /// </summary>
    public string EffectiveLive2DModelDir
    {
        get
        {
            var name = SelectedLive2DModelKey;
            if (string.IsNullOrWhiteSpace(Live2DModelDir))
            {
                // 未导入:在全部发现根里找(随包模型在程序目录,装到 Program Files 时那里不可写)
                return string.IsNullOrWhiteSpace(name)
                    ? Live2DLocator.EnsurePreferredDir()
                    : Live2DLocator.ResolveModelDirAnywhere(name) ?? Live2DLocator.EnsurePreferredDir();
            }
            var root = Live2DModelDir;
            return string.IsNullOrWhiteSpace(name)
                ? root
                : Live2DLocator.ResolveModelDir(root, name) ?? root;
        }
    }

    /// <summary>设置页实时预览是否显示(当前处于 Live2D 分类 + 平台支持 + 已启用 + Core 就绪 + 已选模型;目录走生效目录)。</summary>
    public bool IsLive2DPreviewVisible =>
        IsLive2DActive && IsLive2DSupported && Live2DEnabled && IsLive2DCoreAvailable
        && SelectedLive2DModelIndex >= 0;

    /// <summary>是否有可选模型(供下拉框 IsEnabled 绑定;int→bool 无隐式转换)。</summary>
    public bool HasLive2DModels => Live2DModelOptions.Count > 0;

    /// <summary>已导入模型目录(供 IsVisible 绑定)。</summary>
    public bool HasLive2DModelDir => Live2DModelDir.Length > 0;

    private string SelectedLive2DModelKey =>
        SelectedLive2DModelIndex >= 0 && SelectedLive2DModelIndex < Live2DModelOptions.Count
            ? Live2DModelOptions[SelectedLive2DModelIndex]
            : "";

    /// <summary>播放器只接收不含目录和扩展名的模型名。</summary>
    public string SelectedLive2DModelName => Path.GetFileName(SelectedLive2DModelKey);

    partial void OnLive2DModelDirChanged(string value)
    {
        // 不同文件夹可能有完全相同的选项和索引。重新选中后也要通知首页。
        SelectedLive2DModelIndex = -1;
        OnPropertyChanged(nameof(HasLive2DModelDir));
        OnPropertyChanged(nameof(EffectiveLive2DModelDir));
        OnPropertyChanged(nameof(IsLive2DPreviewVisible));
    }

    partial void OnLive2DPointerFollowChanged(bool value)
    {
        AppServices.Settings.Current.Live2DPointerFollow = value;
        AppServices.Settings.Save();
        WeakReferenceMessenger.Default.Send(new Live2DSettingsChangedMessage(value));
    }

    partial void OnLive2DEnabledChanged(bool value)
    {
        AppServices.Settings.Current.Live2DEnabled = value;
        AppServices.Settings.Save();
        OnPropertyChanged(nameof(IsLive2DPreviewVisible));
        WeakReferenceMessenger.Default.Send(new Live2DSettingsChangedMessage(value));
    }

    partial void OnSelectedLive2DModelIndexChanged(int value)
    {
        if (value < 0 || value >= Live2DModelOptions.Count)
        {
            return;
        }
        AppServices.Settings.Current.Live2DModelName = Live2DModelOptions[value];
        AppServices.Settings.Save();
        NotifyLive2DModelChanged();
    }

    private void NotifyLive2DModelChanged()
    {
        OnPropertyChanged(nameof(SelectedLive2DModelName));
        OnPropertyChanged(nameof(EffectiveLive2DModelDir));
        OnPropertyChanged(nameof(IsLive2DPreviewVisible));
        WeakReferenceMessenger.Default.Send(new Live2DSettingsChangedMessage(Live2DEnabled));
    }

    partial void OnLive2DZoomChanged(float value)
        => SaveLive2DFloat(v => AppServices.Settings.Current.Live2DZoom = Math.Clamp(v, 0.5f, 3f), Math.Clamp(value, 0.5f, 3f));

    partial void OnLive2DPositionXChanged(float value)
        => SaveLive2DFloat(v => AppServices.Settings.Current.Live2DPositionX = Math.Clamp(v, -2f, 2f), Math.Clamp(value, -2f, 2f));

    partial void OnLive2DPositionYChanged(float value)
        => SaveLive2DFloat(v => AppServices.Settings.Current.Live2DPositionY = Math.Clamp(v, -2f, 2f), Math.Clamp(value, -2f, 2f));

    partial void OnLive2DOpacityChanged(float value)
        => SaveLive2DFloat(v => AppServices.Settings.Current.Live2DOpacity = Math.Clamp(v, 0f, 1f), Math.Clamp(value, 0f, 1f));

    /// <summary>Live2D 滑块落盘/通知的防抖间隔:拖动停下这么久之后才写盘并通知首页。</summary>
    private static readonly TimeSpan Live2DSaveDebounce = TimeSpan.FromMilliseconds(300);

    /// <summary>Live2D 滑块防抖计时器(首次拖动时创建;每次值变化重新计时)。</summary>
    private Avalonia.Threading.DispatcherTimer? _live2DSaveTimer;

    /// <summary>
    /// 滑块值变化:立即写入内存配置(设置页预览读的是绑定值,本身就是实时的),
    /// 落盘与 <see cref="Live2DSettingsChangedMessage"/> 防抖 300 ms 再做。
    /// <para>
    /// 旧实现每个值变化都同步 Save() 并发消息,HomeViewModel.RefreshLive2D() 随之重新检查模型目录,
    /// 拖动时每秒几十次写盘(M39)。没有只含变换参数的轻量消息,沿用现有消息,只是降频。
    /// </para>
    /// </summary>
    private void SaveLive2DFloat(Action<float> apply, float clamped)
    {
        apply(clamped);
        OnPropertyChanged(nameof(IsLive2DPreviewVisible));

        if (_live2DSaveTimer is null)
        {
            _live2DSaveTimer = new Avalonia.Threading.DispatcherTimer { Interval = Live2DSaveDebounce };
            _live2DSaveTimer.Tick += (_, _) =>
            {
                _live2DSaveTimer?.Stop();
                _ = AppServices.Settings.SaveAsync();
                WeakReferenceMessenger.Default.Send(new Live2DSettingsChangedMessage(Live2DEnabled));
            };
        }
        // 重新计时:拖动期间不断推迟,停手 300 ms 后只落盘/通知一次
        _live2DSaveTimer.Stop();
        _live2DSaveTimer.Start();
    }

    /// <summary>打开(必要时创建)首选 Live2D 目录(程序目录下 live2d\,无写权限回退用户数据目录),
    /// 引导放置 Cubism Core 与模型;刷新 Core 检测。</summary>
    [RelayCommand]
    private void OpenLive2DDir()
    {
        var dir = Live2DLocator.EnsurePreferredDir();
        AppServices.OpenInFileManager(dir);
        RefreshLive2DStatus();
    }

    /// <summary>
    /// 打开 Live2D 官方 SDK 下载页 —— 供用户获取更新版本的 Cubism Core。
    /// (Core 已随包内置且允许再分发,见 Assets/live2d/NOTICE.txt;此入口用于手动替换/升级。)
    /// </summary>
    [RelayCommand]
    private void OpenCoreDownload()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.live2d.com/sdk/download/native/",
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
        }
    }

    /// <summary>导入模型文件夹:扫描 *.model3.json(递归),填入模型下拉并选中已保存/第一个。</summary>
    [RelayCommand]
    private async Task ImportLive2DModelAsync()
    {
        var topLevel = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (topLevel is null)
        {
            return;
        }
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
        {
            Title = LanguageService.Format("Live2D.PickModelTitle"),
            AllowMultiple = false,
        });
        if (folders.Count == 0)
        {
            return;
        }
        var dir = folders[0].Path.LocalPath;
        Live2DModelDir = dir;
        AppServices.Settings.Current.Live2DModelDir = dir;
        AppServices.Settings.Save();
        await ScanLive2DModelsAsync();
    }

    private int _live2DScanGeneration;

    /// <summary>进入 Live2D 设置后在后台枚举模型，在界面线程应用最新结果。</summary>
    internal async Task ScanLive2DModelsAsync()
    {
        var generation = ++_live2DScanGeneration;
        var importedRoot = string.IsNullOrWhiteSpace(Live2DModelDir) ? null : Live2DModelDir;
        var findDefault = string.IsNullOrWhiteSpace(AppServices.Settings.Current.Live2DModelName);
        var (models, defaultName) = await Task.Run(() =>
        {
            // 未指定目录时同时查随包模型及用户目录，程序根只查顶层。
            try
            {
                var searches = importedRoot is null
                    ? Live2DLocator.DiscoveryRoots()
                        .Select(r => (Root: r, Option: SearchOption.AllDirectories))
                        .Append((Root: Live2DLocator.FlatRoot, Option: SearchOption.TopDirectoryOnly))
                    : [(Root: importedRoot, Option: SearchOption.AllDirectories)];
                var names = searches
                .Where(s => Directory.Exists(s.Root))
                .SelectMany(s => Directory.EnumerateFiles(s.Root, "*.model3.json", s.Option)
                    .Select(f => Live2DLocator.NormalizeModelName(Path.GetRelativePath(s.Root, f)).Replace(Path.DirectorySeparatorChar, '/')))
                .Where(n => !string.IsNullOrEmpty(Path.GetFileName(n)))
                .Distinct(StringComparer.Ordinal)
                .GroupBy(n => Path.GetFileName(n), StringComparer.Ordinal)
                .SelectMany(group => group.Select(key => group.Count() == 1 ? group.Key : key))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
                var preferred = !findDefault ? null : importedRoot is null
                    ? Live2DLocator.FindDefaultModelAnywhere()?.Name
                    : Live2DLocator.FindDefaultModel(importedRoot)?.Name;
                return (names, preferred);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return (Array.Empty<string>(), null);
            }
        });
        if (generation != _live2DScanGeneration)
        {
            return;
        }
        var selectedName = AppServices.Settings.Current.Live2DModelName;
        if (!Live2DModelOptions.SequenceEqual(models, StringComparer.Ordinal))
        {
            SelectedLive2DModelIndex = -1;
            Live2DModelOptions.Clear();
            foreach (var model in models)
            {
                Live2DModelOptions.Add(model);
            }
        }
        var saved = Live2DLocator.NormalizeModelName(string.IsNullOrWhiteSpace(selectedName) ? defaultName : selectedName);
        var idx = Live2DModelOptions.IndexOf(saved);
        if (idx < 0 && saved.Length > 0)
        {
            // 旧设置只有裸名，或增删模型后当前入口不再重名。
            idx = Array.FindIndex(models, key => Path.GetFileName(key) == Path.GetFileName(saved));
        }
        SelectedLive2DModelIndex = idx >= 0 ? idx : (Live2DModelOptions.Count > 0 ? 0 : -1);
        if (models.Length == 0)
        {
            // 没有有效索引触发选中事件，仍需卸载上一目录的模型。
            NotifyLive2DModelChanged();
        }
        Live2DScanStatus = Live2DModelOptions.Count > 0
            ? LanguageService.Format("Live2D.Imported", Live2DModelOptions.Count)
            : LanguageService.Format("Live2D.ImportNone");
        OnPropertyChanged(nameof(HasLive2DModels));
        OnPropertyChanged(nameof(IsLive2DPreviewVisible));
    }

    /// <summary>刷新 Core 探测状态(打开目录/页面导航后调用)。</summary>
    public void RefreshLive2DStatus()
    {
        IsLive2DCoreAvailable = Live2DLocator.IsCoreAvailable;
        OnPropertyChanged(nameof(IsLive2DPreviewVisible));
    }

    /// <summary>为已保存的自定义视频找回 WE 封面(视频同目录 preview.*;本地任意文件则无)。</summary>
    private static string FindCoverForVideo(string videoPath)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return "";
        }
        try
        {
            var dir = Path.GetDirectoryName(videoPath);
            return string.IsNullOrEmpty(dir) ? "" : WallpaperEngineScanner.FindCoverIn(dir) ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 游戏修复:跳过校验文件(对齐 Haiyu SkipVerifyFiles)
    [ObservableProperty]
    private string _skipVerifyInput = "";

    public string RepairPlaceholder => LanguageService.Get(IsPunishSelected ? "Repair.PunishPlaceholder" : "Repair.Placeholder");

    [ObservableProperty]
    private bool _autoSkipVerifyDelete = true;

    /// <summary>修复游戏时是否删除被跳过文件,即时保存(无需点保存)。</summary>
    partial void OnAutoSkipVerifyDeleteChanged(bool value)
    {
        if (_syncingGameSettings) return;
        CurrentGameSettings.AutoSkipVerifyDelete = value;
        AppServices.Settings.Save();
    }

    public ObservableCollection<string> SkipVerifyFiles { get; } = [];

    // 界面语言
    [ObservableProperty]
    private int _languageIndex;

    /// <summary>界面语言即时保存(切换后写回配置;界面文案重启后完整应用)。</summary>
    partial void OnLanguageIndexChanged(int value)
    {
        AppServices.Settings.Current.Language = value == 1 ? "en-US" : "zh-Hans";
        AppServices.Settings.Save();
        // 更新说明是唯一一处「不重启也能跟着语言走」的正文(它本来就带两种语言):
        // 重新按当前设置挑一份,免得用户在这里把语言切成英文、更新日志却还是中文。
        ApplyUpdateNotesLanguage();
    }

    // 启动时打开的页面(主页 / 鸣潮启动页)
    /// <summary>启动页选项:0=主页,1=启动页(鸣潮)。</summary>
    public ObservableCollection<string> StartupPages { get; } =
        [LanguageService.Format("StartupPage.Home"), LanguageService.Format("StartupPage.Launcher")];

    [ObservableProperty]
    private int _startupPageIndex;

    /// <summary>启动页选择即时保存(下次启动生效)。</summary>
    partial void OnStartupPageIndexChanged(int value)
    {
        AppServices.Settings.Current.StartupPage = value == 1 ? "Launcher" : "Home";
        AppServices.Settings.Save();
    }

    // ---- 窗口外观:沉浸 / 自动隐藏(即时生效,主窗口就地切换 chrome) ----

    /// <summary>导航栏自动隐藏(鼠标贴窗口左边缘滑出)。</summary>
    [ObservableProperty]
    private bool _autoHideNavRail;

    /// <summary>导航栏自动隐藏即时保存并通知主窗口。</summary>
    partial void OnAutoHideNavRailChanged(bool value)
    {
        AppServices.Settings.Current.AutoHideNavRail = value;
        AppServices.Settings.Save();
        UiSettingsNotifier.NotifyChanged();
    }

    /// <summary>窗口操作栏自动隐藏(开启即进入无边框沉浸:自绘操作栏 + 系统 chrome 移除)。</summary>
    [ObservableProperty]
    private bool _autoHideTitleBar;

    /// <summary>窗口操作栏自动隐藏即时保存并通知主窗口切换窗口边框。</summary>
    partial void OnAutoHideTitleBarChanged(bool value)
    {
        AppServices.Settings.Current.AutoHideTitleBar = value;
        AppServices.Settings.Save();
        UiSettingsNotifier.NotifyChanged();
    }

    // ---- 消息通知(悬浮提醒类别开关;触发时除设置页外全局弹出) ----

    /// <summary>通知总开关(二级菜单的父开关:关闭后不弹任何提醒,下面四类开关状态原样保留)。</summary>
    [ObservableProperty]
    private bool _notifEnabled = true;

    partial void OnNotifEnabledChanged(bool value)
    {
        AppServices.Settings.Current.NotifEnabled = value;
        AppServices.Settings.Save();
    }

    [ObservableProperty]
    private bool _notifActivityEnabled;

    [ObservableProperty]
    private bool _notifLoginEnabled;

    [ObservableProperty]
    private bool _notifWeeklyEnabled;

    [ObservableProperty]
    private bool _notifLivenessEnabled;

    /// <summary>深塔/海墟/矩阵赛季临期提醒(三类共用一个开关)。</summary>
    [ObservableProperty]
    private bool _notifTowerEnabled;

    /// <summary>启动时重置当天提醒台账(默认关;开启后每次启动会重弹当天已提醒过的内容)。</summary>
    [ObservableProperty]
    private bool _notifResetOnLaunch;

    partial void OnNotifActivityEnabledChanged(bool value)
    {
        if (_syncingGameSettings || !IsBuiltInGame) return;
        if (IsPunishSelected) AppServices.Settings.Current.PunishNotifActivityEnabled = value;
        else AppServices.Settings.Current.NotifActivityEnabled = value;
        AppServices.Settings.Save();
    }

    partial void OnNotifLoginEnabledChanged(bool value)
    {
        if (_syncingGameSettings || !IsBuiltInGame) return;
        if (IsPunishSelected) AppServices.Settings.Current.PunishNotifLoginEnabled = value;
        else AppServices.Settings.Current.NotifLoginEnabled = value;
        AppServices.Settings.Save();
    }

    partial void OnNotifWeeklyEnabledChanged(bool value)
    {
        AppServices.Settings.Current.NotifWeeklyEnabled = value;
        AppServices.Settings.Save();
    }

    partial void OnNotifLivenessEnabledChanged(bool value)
    {
        if (_syncingGameSettings || !IsBuiltInGame) return;
        if (IsPunishSelected) AppServices.Settings.Current.PunishNotifLivenessEnabled = value;
        else AppServices.Settings.Current.NotifLivenessEnabled = value;
        AppServices.Settings.Save();
    }

    [ObservableProperty] private bool _punishNotifSerumEnabled;

    partial void OnPunishNotifSerumEnabledChanged(bool value)
    {
        AppServices.Settings.Current.PunishNotifSerumEnabled = value;
        AppServices.Settings.Save();
    }

    partial void OnNotifTowerEnabledChanged(bool value)
    {
        AppServices.Settings.Current.NotifTowerEnabled = value;
        AppServices.Settings.Save();
    }

    /// <summary>
    /// 即时保存。<b>不在这里清台账</b>:开关的语义是"下次启动时重置",
    /// 打开开关立刻把当天的提醒再弹一遍属于用户没预期的副作用。
    /// </summary>
    partial void OnNotifResetOnLaunchChanged(bool value)
    {
        AppServices.Settings.Current.NotifResetOnLaunch = value;
        AppServices.Settings.Save();
    }

    // 签到设置(AutoSignEnabled)已迁移至「签到」页管理,
    // 此处不再持有副本:避免保存其他设置时用启动时的旧值回滚签到页的新值
    [ObservableProperty]
    private string _appUpdateStatusText = "";

    [ObservableProperty]
    private string _appUpdateVersionText = "";

    [ObservableProperty]
    private bool _appUpdateAvailable;

    [ObservableProperty]
    private bool _appUpdateChecking;

    [ObservableProperty]
    private bool _appUpdateDownloading;

    /// <summary>解压安装进行中(下载完成后的替换阶段)。</summary>
    [ObservableProperty]
    private bool _appUpdateInstalling;

    /// <summary>更新全流程进行中(下载或安装)→ 控制进度条可见性。</summary>
    public bool AppUpdateBusy => AppUpdateDownloading || AppUpdateInstalling;

    partial void OnAppUpdateDownloadingChanged(bool value) => OnPropertyChanged(nameof(AppUpdateBusy));

    partial void OnAppUpdateInstallingChanged(bool value) => OnPropertyChanged(nameof(AppUpdateBusy));

    [ObservableProperty]
    private double _appUpdateProgress;

    /// <summary>完整性校验结果文案(下载/安装后显示;无摘要时不显示)。</summary>
    [ObservableProperty]
    private string _appUpdateIntegrityText = "";

    /// <summary>是否显示完整性校验结果行。</summary>
    [ObservableProperty]
    private bool _appUpdateIntegrityVisible;

    private AppUpdateInfo? _pendingUpdate;

    /// <summary>
    /// 待装更新是否带 SHA-256 摘要。无摘要的包无法校验(开启加速镜像时包还来自第三方),
    /// <b>自动安装路径必须先判它</b>,为 false 时不得零点击安装(M8)。
    /// </summary>
    public bool PendingUpdateHasChecksum => _pendingUpdate?.HasChecksum == true;

    // ---------- 更新说明(新版本自带的更新日志,按界面语言自动切换) ----------

    /// <summary>
    /// 待装版本的发布说明原样(中英两份都在里面,<b>Primary</b> 是界面语言那一份)。
    /// 检查到新版后由 <see cref="CheckAppUpdateCoreAsync"/> 填入,更新弹窗与设置页共用。
    /// </summary>
    private ReleaseNotes? _notesAll;

    /// <summary>
    /// 界面当前显示的发布说明。选中状态读取同一份正文的实际语言。
    /// </summary>
    public ReleaseNotes? AppUpdateNotes { get; private set; }
    private string? _updateNotesLanguageOverride;
    private string? _updateNotesLanguagePreference;

    /// <summary>应用一次检查的结果:正文与版本号一起换,并复位语言选择。</summary>
    /// <param name="notes">发布说明(空实例表示发布方没写正文)。</param>
    /// <param name="version">版本号(用于标题)。</param>
    public void ApplyReleaseNotes(ReleaseNotes? notes, string version)
    {
        _notesAll = notes is { IsEmpty: false } ? notes : null;
        _updateNotesLanguageOverride = null;
        AppUpdateNotes = _updateNotesLanguagePreference is { } preference
            ? _notesAll?.ForLanguage(preference)
            : _notesAll;
        // 没有正文时连标题也不留 —— 否则界面上会出现一条空的「更新说明 · vX」(区块本身已隐藏,
        // 但弹窗里以标题为可见性判据的布局仍会露出半行)
        AppUpdateNotesTitle = _notesAll is null || string.IsNullOrEmpty(version)
            ? ""
            : LanguageService.Format("Update.Notes.Title", version);
        NotifyNotesChanged();
    }

    /// <summary>清空更新说明(检查开始 / 跳过版本时调用)。</summary>
    private void ClearReleaseNotes()
    {
        _notesAll = null;
        _updateNotesLanguageOverride = null;
        AppUpdateNotes = null;
        AppUpdateNotesTitle = "";
        NotifyNotesChanged();
    }

    /// <summary>广播所有由正文派生的只读属性(可见性/语言切换/回退提示/渲染内容)。</summary>
    private void NotifyNotesChanged()
    {
        OnPropertyChanged(nameof(AppUpdateNotes));
        OnPropertyChanged(nameof(AppUpdateNotesVisible));
        OnPropertyChanged(nameof(AppUpdateNotesCanSwitchLanguage));
        OnPropertyChanged(nameof(AppUpdateNotesFallbackVisible));
        OnPropertyChanged(nameof(AppUpdateNotesFallbackText));
        OnPropertyChanged(nameof(AppUpdateNotesChineseSelected));
        OnPropertyChanged(nameof(AppUpdateNotesEnglishSelected));
    }

    /// <summary>「更新说明」区块是否可见:有发布说明且确有可用更新。</summary>
    public bool AppUpdateNotesVisible => AppUpdateAvailable && AppUpdateNotes is { IsEmpty: false };

    /// <summary>更新说明标题(带版本号):「更新说明 · v1.3.8.9」。</summary>
    [ObservableProperty]
    private string _appUpdateNotesTitle = "";

    /// <summary>是否有中英两份正文(没有时隐藏语言切换按钮)。</summary>
    public bool AppUpdateNotesCanSwitchLanguage => AppUpdateNotes?.HasBothLanguages == true;

    /// <summary>中文切换按钮的选中态。</summary>
    public bool AppUpdateNotesChineseSelected => AppUpdateNotes?.Primary?.Language == "zh";

    /// <summary>English 切换按钮的选中态。</summary>
    public bool AppUpdateNotesEnglishSelected => ReleaseNotesParser.IsEnglish(AppUpdateNotes?.Primary?.Language);

    // 两个位置固定为中文、English，正文可能以任意一种语言为主。
    public string UpdateNotesPrimaryLabel => LanguageService.Format("Update.Notes.LangZh");
    public string UpdateNotesSecondaryLabel => LanguageService.Format("Update.Notes.LangEn");

    /// <summary>
    /// 当前语言没有该版正文时显示一行说明(不假装翻译过)。
    /// </summary>
    public string AppUpdateNotesFallbackText =>
        AppUpdateNotesFallbackVisible
            ? LanguageService.Format("Update.Notes.Fallback", InterfaceLanguageTag)
            : "";

    public bool AppUpdateNotesFallbackVisible =>
        AppUpdateNotes is { IsFallbackToPrimary: true, IsEmpty: false };

    /// <summary>「查看发布页」按钮的文案(点开 GitHub Release 走浏览器)。</summary>
    public string UpdateNotesOpenPageText => LanguageService.Format("Update.Notes.OpenPage");

    /// <summary>是否有可打开的发布页(HTML 回退通道同样会给出 Release 页地址)。</summary>
    public bool AppUpdateNotesHasReleaseUrl =>
        _pendingUpdate is { ReleaseUrl.Length: > 0 } && AppUpdateAvailable;

    partial void OnAppUpdateAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(AppUpdateNotesVisible));
        OnPropertyChanged(nameof(AppUpdateNotesHasReleaseUrl));
    }

    /// <summary>
    /// 更新说明的语言切换(手动)。只影响显示,不影响检查/下载链路。
    /// <para>
    /// 做成两个无参命令而不是一个带枚举参数的命令:XAML 的 <c>CommandParameter</c> 传的是字符串,
    /// 而 MVVM Toolkit 的 <c>RelayCommand&lt;T&gt;</c> 会校验参数类型 —— 传 "Primary" 给
    /// <c>RelayCommand&lt;ReleaseNotesLanguage?&gt;</c> 会在控件挂进可视树时直接抛
    /// <see cref="ArgumentException"/>(整页构造失败)。无参命令没有这层类型契约,也就没有这个坑。
    /// </para>
    /// </summary>
    [RelayCommand]
    private void ShowUpdateNotesInFirstLanguage() => SwitchUpdateNotesLanguage("zh");

    /// <inheritdoc cref="ShowUpdateNotesInFirstLanguage"/>
    [RelayCommand]
    private void ShowUpdateNotesInSecondLanguage() => SwitchUpdateNotesLanguage("en");

    /// <summary>切换到指定的那份正文;只有一份正文时是空操作(不能切出一个空区块)。</summary>
    private void SwitchUpdateNotesLanguage(string language)
    {
        if (_notesAll is not { HasBothLanguages: true } notes)
        {
            return;
        }
        _updateNotesLanguageOverride = language;
        AppUpdateNotes = AppUpdateNotes?.Primary?.Language == language ? AppUpdateNotes : notes.ForLanguage(language);
        NotifyNotesChanged();
    }

    /// <summary>软件语言设置变更时，从已取得的正文重新选择语言。</summary>
    public void ApplyUpdateNotesLanguage()
    {
        _updateNotesLanguagePreference = LanguageIndex == 1 ? "en" : "zh";
        AppUpdateNotes = _notesAll?.ForLanguage(_updateNotesLanguageOverride ?? _updateNotesLanguagePreference);
        NotifyNotesChanged();
    }

    /// <summary>当前界面语言的中文名标签(回退提示用):中文 / English。</summary>
    private string InterfaceLanguageTag =>
        ReleaseNotesParser.IsEnglish(_updateNotesLanguagePreference ?? LanguageService.Current) ? "English" : "中文";

    /// <summary>「打开网页版更新说明」:Release 页地址交给系统浏览器(协议已过滤)。</summary>
    [RelayCommand]
    private void OpenUpdateReleasePage()
    {
        var url = _pendingUpdate?.ReleaseUrl;
        if (!SafeUrl.TryOpen(url))
        {
            AppUpdateStatusText = LanguageService.Format("Update.Notes.OpenFailed");
        }
    }

    /// <summary>
    /// 设置页「下载更新」遇到无摘要的包时,第一次点击只提示风险并置位,第二次点击才真正下载。
    /// 每次检查到新结果/跳过版本时复位。
    /// </summary>
    private bool _noChecksumConfirmed;

    /// <summary>当前应用版本(读程序集版本;四段版本号完整显示,见 AppUpdateService.FormatVersion)。</summary>
    public string CurrentAppVersionText =>
        $"v{AppUpdateService.FormatVersion(Assembly.GetExecutingAssembly().GetName().Version)}";

    /// <summary>日志目录(为空表示文件日志不可用)。</summary>
    public string LogDirText => AppServices.LogDir;

    /// <summary>软件安装目录(exe 所在目录;供「软件目录」按钮的悬停提示)。</summary>
    public string AppDirText => Path.GetDirectoryName(Environment.ProcessPath) ?? "";

    public string PlatformNameText => AppServices.Capabilities.PlatformName;

    /// <summary>平台徽标:是否为 Windows(四格窗格 Logo)。</summary>
    public bool IsPlatformWindows => AppServices.Capabilities.IsWindows;

    /// <summary>平台徽标:是否为 macOS(⌘ 命令符)。</summary>
    public bool IsPlatformMacOS => AppServices.Capabilities.IsMacOS;

    /// <summary>平台徽标:Linux 或其他平台(回退终端图标)。</summary>
    public bool IsPlatformLinux => AppServices.Capabilities.IsLinux;

    /// <summary>平台支持状态徽标文本。</summary>
    public string PlatformSupportBadgeText => AppServices.Capabilities.IsWindows
        ? LanguageService.Format("Badge.NativeSupport")
        : AppServices.Capabilities.IsMacOS
            ? LanguageService.GetPlatform("Badge.NativeSupport.MacOS")
            : LanguageService.Format("Badge.PartialSupport");

    [RelayCommand]
    private void OpenLogDir()
    {
        var dir = AppServices.LogDir;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            AppUpdateStatusText = LanguageService.Format("Status.LogDirUnavailable");
            return;
        }
        try
        {
            if (!AppServices.OpenInFileManager(dir))
            {
                AppUpdateStatusText = LanguageService.Format("Status.OpenLogFailed");
            }
        }
        catch (Exception ex)
        {
            AppUpdateStatusText = LanguageService.Format("Status.OpenLogFailedWith", ex.Message);
        }
    }

    // 主题(Default 跟随系统 / Light / Dark)
    [ObservableProperty]
    private int _themeIndex;

    public ObservableCollection<string> Languages { get; } = ["简体中文 (zh-Hans)", "English (en-US)"];

    public ObservableCollection<string> Themes { get; } =
        [LanguageService.Format("Theme.System"), LanguageService.Format("Theme.Light"), LanguageService.Format("Theme.Dark")];

    /// <summary>主题选择即时生效(对齐 Haiyu OnSelectThemeChanged):切换即应用并持久化,无需点保存。</summary>
    partial void OnThemeIndexChanged(int value)
    {
        var theme = ThemeIndex switch
        {
            1 => "Light",
            2 => "Dark",
            _ => "Default",
        };
        var s = AppServices.Settings.Current;
        s.Theme = theme;
        AppServices.Settings.Save();
        ApplyThemeVariant(theme);
    }

    /// <summary>把主题字符串应用到全局 RequestedThemeVariant(Semi 动态资源随之刷新:浅色/深色/跟随系统)。</summary>
    private static void ApplyThemeVariant(string theme)
    {
        if (Avalonia.Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                "Light" => Avalonia.Styling.ThemeVariant.Light,
                "Dark" => Avalonia.Styling.ThemeVariant.Dark,
                _ => Avalonia.Styling.ThemeVariant.Default,
            };
        }
    }

    public ObservableCollection<string> ServerTypes { get; } =
    [
        LanguageService.Format("Server.Auto"), LanguageService.Format("Server.Official"),
        LanguageService.Format("Server.Bilibili"), "WeGame", LanguageService.Format("Server.Global"),
    ];

    [ObservableProperty]
    private int _selectedServerIndex;

    // ---------- 设置页导航(顶部横向一级分类 + 左侧竖排二级子标签) ----------

    /// <summary>顶部横向一级分类菜单。</summary>
    public ObservableCollection<SettingsCategoryItem> Categories { get; } = [];

    [ObservableProperty]
    private SettingsCategoryItem? _selectedCategory;

    /// <summary>当前分类的二级子标签(同步给左侧竖排子导航)。</summary>
    public ObservableCollection<SettingsSubTabItem> CurrentSubTabs { get; } = [];

    /// <summary>当前二级子标签(单子标签容器时即该容器本身)。</summary>
    public SettingsSubTabItem? SelectedSubTab => SelectedCategory?.SelectedSubTab;

    /// <summary>是否显示左侧二级子导航:当前分类确有多于一个子标签时才占一列。</summary>
    public bool ShowSubNav => SelectedCategory?.HasSubNav == true;

    /// <summary>一级分类切换(顶部横向菜单;命令参数为分类对象,便于按钮直接回传自身)。</summary>
    [RelayCommand]
    private void SelectCategory(SettingsCategoryItem? category)
    {
        if (category is null)
        {
            return;
        }
        SelectedCategory = category;
    }

    /// <summary>一级分类切换(顶部横向菜单):把该分类的子标签同步到左列。</summary>
    partial void OnSelectedCategoryChanged(SettingsCategoryItem? value)
    {
        foreach (var c in Categories)
        {
            c.IsSelected = ReferenceEquals(c, value);
        }
        SyncSubTabs();
    }

    /// <summary>
    /// 二级子标签切换(左侧竖排子导航;命令参数为子标签 Key)。
    /// 用命令而非 SelectedItem 双向绑定:分类切换会整体替换子标签集合,
    /// 绑定会在重绑定瞬间把 null 回写,导致左列丢失高亮(与主导航 NavigationItem 同款做法)。
    /// </summary>
    [RelayCommand]
    private void SelectSubTab(string? key)
    {
        if (SelectedCategory is not { } category || string.IsNullOrEmpty(key))
        {
            return;
        }
        var tab = CurrentSubTabs.FirstOrDefault(t => t.Key == key);
        if (tab is null)
        {
            return;
        }
        category.SelectedSubTab = tab;
        foreach (var t in category.SubTabs)
        {
            t.IsSelected = ReferenceEquals(t, tab);
        }
        NotifyPanelChanged();
    }

    /// <summary>
    /// 内容面板可见性判定(一级 Key + 可选二级 Key)。UI 与测试共用这一套规则,
    /// 避免面板 Key 改动后 XAML 里的旧字面量导致内容永久空白。
    /// </summary>
    public bool IsCategoryPanelActive(string categoryKey, string? subKey = null)
    {
        if (SelectedCategory?.Key != categoryKey)
        {
            return false;
        }
        return subKey is null || SelectedCategory.ActivePanelKey == subKey;
    }

    // ---- 各内容面板可见性(全部派生自 IsCategoryPanelActive,单一判定来源) ----

    public bool IsAppearanceInterfaceActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Appearance, SettingsCategoryKeys.AppearanceInterface);

    public bool IsAppearanceVideoActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Appearance, SettingsCategoryKeys.AppearanceVideo);

    public bool IsLive2DActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Live2D, SettingsCategoryKeys.Single);

    public bool IsGameDirActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Game, SettingsCategoryKeys.GameDir);

    public bool IsGameLaunchActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Game, SettingsCategoryKeys.GameLaunch);

    public bool IsGameRepairActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Game, SettingsCategoryKeys.GameRepair);

    public bool IsNotificationsActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Notifications, SettingsCategoryKeys.Single);

    public bool IsDownloadActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Download, SettingsCategoryKeys.Single);

    public bool IsCompanionActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.Companion, SettingsCategoryKeys.Single);

    public bool IsAboutPlatformActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.About, SettingsCategoryKeys.AboutPlatform);

    public bool IsAboutUpdateActive =>
        IsCategoryPanelActive(SettingsCategoryKeys.About, SettingsCategoryKeys.AboutUpdate);

    /// <summary>导航变化时需要重新求值的面板属性(与上面的派生属性一一对应)。</summary>
    private static readonly string[] PanelPropertyNames =
    [
        nameof(IsAppearanceInterfaceActive),
        nameof(IsAppearanceVideoActive),
        nameof(IsLive2DActive),
        nameof(IsGameDirActive),
        nameof(IsGameLaunchActive),
        nameof(IsGameRepairActive),
        nameof(IsNotificationsActive),
        nameof(IsDownloadActive),
        nameof(IsCompanionActive),
        nameof(IsAboutPlatformActive),
        nameof(IsAboutUpdateActive),
        // 派生自 IsAppearanceVideoActive:离开视频子页即停掉自定义视频预览
        nameof(IsCustomVideoPreviewActive),
        // 派生自 IsLive2DActive:切出 Live2D 分类即卸载设置页预览实例
        nameof(IsLive2DPreviewVisible),
    ];

    /// <summary>把当前分类的子标签同步到左列,并保证有选中项(切回时保留上次的子标签)。</summary>
    private void SyncSubTabs()
    {
        CurrentSubTabs.Clear();
        if (SelectedCategory is { } category)
        {
            foreach (var tab in category.SubTabs)
            {
                if (!IsBuiltInGame && tab.Key == SettingsCategoryKeys.GameRepair) continue;
                CurrentSubTabs.Add(tab);
            }
            if (category.SelectedSubTab is null || !CurrentSubTabs.Contains(category.SelectedSubTab))
                category.SelectedSubTab = CurrentSubTabs.FirstOrDefault();
            foreach (var t in category.SubTabs)
            {
                t.IsSelected = ReferenceEquals(t, category.SelectedSubTab);
            }
        }
        NotifyPanelChanged();
    }

    /// <summary>导航状态变化后统一刷新 UI 依赖的只读属性(子标签/子导航/十个内容面板)。</summary>
    private void NotifyPanelChanged()
    {
        OnPropertyChanged(nameof(SelectedSubTab));
        OnPropertyChanged(nameof(ShowSubNav));
        foreach (var name in PanelPropertyNames)
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>
    /// 构建顶部横向分类与其二级子标签。文案走 LanguageService(语言切换需重启,与全站一致)。
    /// 「通知」刻意没有子标签:它的二级以「总开关打开后就地展开提醒类别」的形式呈现。
    /// </summary>
    private void BuildCategories()
    {
        SettingsCategoryItem Category(string key, string titleKey, FluentIcons.Common.Icon icon)
            => new() { Key = key, Title = LanguageService.Format(titleKey), Icon = icon };

        var appearance = Category(SettingsCategoryKeys.Appearance, "Section.Appearance", FluentIcons.Common.Icon.PaintBrush);
        appearance.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.AppearanceInterface, Title = LanguageService.Format("Settings.SubTab.Interface") });
        appearance.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.AppearanceVideo, Title = LanguageService.Format("Settings.SubTab.BackgroundVideo") });

        var live2D = Category(SettingsCategoryKeys.Live2D, "Section.Live2D", FluentIcons.Common.Icon.Person);
        live2D.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.Single, Title = LanguageService.Format("Section.Live2D") });

        var game = Category(SettingsCategoryKeys.Game, "Section.Game", FluentIcons.Common.Icon.Folder);
        game.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.GameDir, Title = LanguageService.Format("Section.GameDir") });
        game.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.GameLaunch, Title = LanguageService.Format("Section.Launch") });
        game.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.GameRepair, Title = LanguageService.Format("Section.Repair") });

        var notifications = Category(SettingsCategoryKeys.Notifications, "Section.Notifications", FluentIcons.Common.Icon.Alert);
        notifications.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.Single, Title = LanguageService.Format("Section.Notifications") });

        var download = Category(SettingsCategoryKeys.Download, "Section.Download", FluentIcons.Common.Icon.ArrowDownload);
        download.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.Single, Title = LanguageService.Format("Section.Download") });

        var about = Category(SettingsCategoryKeys.About, "Section.About", FluentIcons.Common.Icon.Info);
        var companion = Category(SettingsCategoryKeys.Companion, "Section.Companion", FluentIcons.Common.Icon.Phone);
        companion.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.Single, Title = LanguageService.Format("Section.Companion") });
        about.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.AboutPlatform, Title = LanguageService.Format("Settings.SubTab.Platform") });
        about.SubTabs.Add(new SettingsSubTabItem { Key = SettingsCategoryKeys.AboutUpdate, Title = LanguageService.Format("Settings.SubTab.Update") });

        Categories.Add(appearance);
        Categories.Add(live2D);
        Categories.Add(game);
        Categories.Add(notifications);
        Categories.Add(download);
        Categories.Add(companion);
        Categories.Add(about);
        SelectedCategory = Categories[0];
    }

    public SettingsViewModel(IMessenger? messenger = null)
    {
        _messenger = messenger ?? WeakReferenceMessenger.Default;
        var s = AppServices.Settings.Current;
        GameOptions = AppServices.Games.Registry.Modules.Select(m => new SettingsGameOption(this, m)).ToArray();
        _selectedGame = (KuroGame)s.SelectedGame;
        _gameRootDir = s.GameRootDir;
        _downloadConcurrency = s.DownloadConcurrency;
        _limitSpeedMbps = s.LimitSpeedMbps;
        _fastVerifyEnabled = s.FastVerifyEnabled;
        _useManagedDiff = s.UseManagedDiff;
        _installResidueCheckEnabled = s.InstallResidueCheckEnabled;
        _useDx11 = s.UseDx11;
        _disableDlss = s.DisableDlss;
        _startGameArguments = s.StartGameArguments;
        _startGameExeName = s.StartGameExeName;
        _customLauncherEnabled = s.CustomLauncherEnabled;
        _customLauncherPath = s.CustomLauncherPath;
        _customLauncherArguments = s.CustomLauncherArguments;
        _backgroundVideoEnabled = s.BackgroundVideoEnabled;
        _backgroundVideoMode = s.BackgroundVideoMode;
        _customBackgroundVideoPath = s.CustomBackgroundVideoPath;
        _customVideoCoverPath = FindCoverForVideo(s.CustomBackgroundVideoPath);
        _wallpaperEngineDir = s.WallpaperEngineDir;
        _live2DEnabled = s.Live2DEnabled;
        _live2DPointerFollow = s.Live2DPointerFollow;
        _live2DModelDir = s.Live2DModelDir;
        _live2DZoom = Math.Clamp(s.Live2DZoom, 0.5f, 3f);
        _live2DPositionX = Math.Clamp(s.Live2DPositionX, -2f, 2f);
        _live2DPositionY = Math.Clamp(s.Live2DPositionY, -2f, 2f);
        _live2DOpacity = Math.Clamp(s.Live2DOpacity, 0f, 1f);
        _punishNotifSerumEnabled = s.PunishNotifSerumEnabled;
        _notifEnabled = s.NotifEnabled;
        _notifActivityEnabled = s.NotifActivityEnabled;
        _notifLoginEnabled = s.NotifLoginEnabled;
        _notifWeeklyEnabled = s.NotifWeeklyEnabled;
        _notifLivenessEnabled = s.NotifLivenessEnabled;
        _notifTowerEnabled = s.NotifTowerEnabled;
        _notifResetOnLaunch = s.NotifResetOnLaunch;
        _languageIndex = Math.Max(0, Languages.IndexOf(LanguageLabel(s.Language)));
        _startupPageIndex = s.StartupPage == "Launcher" ? 1 : 0;
        _autoHideNavRail = s.AutoHideNavRail;
        _autoHideTitleBar = s.AutoHideTitleBar;
        // 视频清晰度与各页面视频开关(直接写字段:构造期不触发 Changed,避免无谓的 Save/消息)
        _backgroundVideoQuality = Math.Clamp(s.BackgroundVideoQuality, 0, 3);
        _roleSkillDemoEnabled = s.RoleSkillDemoEnabled;
        _wikiBannerVideoEnabled = s.WikiBannerVideoEnabled;
        _appUpdateAutoCheck = s.AppUpdateAutoCheck;
        _appUpdateAutoInstall = s.AppUpdateAutoInstall;
        _appUpdateIpFronting = s.AppUpdateIpFronting;
        _appUpdateAccelerator = s.AppUpdateAccelerator;
        // 域前置是进程级开关,设置加载后立即同步(下载用 handler 每次读取)
        McKuro.Core.Services.Update.GitHubIpFronting.Enabled = s.AppUpdateIpFronting;
        _themeIndex = s.Theme switch
        {
            "Light" => 1,
            "Dark" => 2,
            _ => 0,
        };
        _selectedServerIndex = s.ServerType switch
        {
            GameServerType.Official => 1,
            GameServerType.Bilibili => 2,
            GameServerType.WeGame => 3,
            GameServerType.Global => 4,
            _ => 0,
        };
        UpdateServerTypeText();
        BuildCategories();
        OfficialInstalledGames.CollectionChanged += (_, _) => OnPropertyChanged(nameof(VisibleOfficialGames));
        InitializeOfficialLauncherState();
        ApplyGlobalGame(_selectedGame);
    }

    private static string LanguageLabel(string code) => code == "en-US" ? "English (en-US)" : "简体中文 (zh-Hans)";

    /// <summary>服务器渠道选择即时保存(无需点保存)。</summary>
    partial void OnSelectedServerIndexChanged(int value)
    {
        if (_syncingGameSettings || value < 0 || value >= _selectedServerChannels.Length) return;
        UpdateServerTypeText();
        var server = _selectedServerChannels[value];
        var profile = CurrentGameSettings;
        _directoryRevision++;
        profile.ServerType = server;
        if (_selectedGame == KuroGame.Punish)
        {
            _syncingGameSettings = true;
            try { GameRootDir = profile.GameRootDir; }
            finally { _syncingGameSettings = false; }
        }
        AppServices.Settings.Save();
        if (_selectedGame == KuroGame.Punish)
            WeakReferenceMessenger.Default.Send(new GameDirectoryLinkedMessage(
                KuroGame.Punish, server, profile.GameRootDir));
    }

    private void UpdateServerTypeText()
    {
        ServerTypeText = SelectedServerIndex >= 0 && SelectedServerIndex < ServerTypes.Count
            ? ServerTypes[SelectedServerIndex] : LanguageService.Get("Server.Auto");
    }

    [RelayCommand]
    private async Task BrowseGameDirAsync()
    {
        var lifetime = Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
        var topLevel = lifetime?.MainWindow;
        if (topLevel is null)
        {
            return;
        }

        await SelectGameDirectoryAsync(async () =>
        {
            if (IsWavesSelected && OperatingSystem.IsMacOS())
            {
                // macOS:鸣潮是 .app 应用包;先按应用包选择,取消后再退回目录选择(选 /Applications 也可)
                var files = await topLevel.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = LanguageService.GetPlatform("Settings.PickAppBundleTitle.MacOS"),
                    AllowMultiple = false,
                    FileTypeFilter =
                    [
                        new Avalonia.Platform.Storage.FilePickerFileType("macOS 应用（.app）")
                        {
                            Patterns = ["*.app"],
                        },
                    ],
                });
                if (files.Count > 0)
                {
                    return files[0].Path.LocalPath;
                }
            }
            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                Title = IsWavesSelected ? LanguageService.Format("Settings.PickGameDirTitle") : GameContextTitle,
                AllowMultiple = false,
            });
            return folders.Count == 0 ? null : folders[0].Path.LocalPath;
        });
    }

    internal async Task SelectGameDirectoryAsync(Func<Task<string?>> pick)
    {
        var revision = _directoryRevision;
        var profile = CurrentGameSettings;
        var original = (profile.ServerType, profile.GameRootDir);
        var dir = await pick();
        if (dir is null || revision != _directoryRevision || !ReferenceEquals(profile, CurrentGameSettings)
            || original != (profile.ServerType, profile.GameRootDir)) return;

        // 战双可预选安装父目录（含续装断点），只有鸣潮要求已有主程序或空目录。
        var game = AppServices.Games.Get(_selectedGame).Module.Profile;
        GameDirVerdict? verdict = IsWavesSelected ? GameDirValidator.Validate(dir) : null;
        if (!AppServices.Games.CanUseRoot(game, dir) || verdict == GameDirVerdict.NotGameDirectory)
        {
            StatusText = LanguageService.Format("Status.DirNotEmptyNotGame", game.ExeName);
            return;
        }

        if (IsWavesSelected)
        {
            profile.ServerType = GameServerType.Unknown; // 交给自动检测
            SelectedServerIndex = 0; // 触发 OnSelectedServerIndexChanged 写回并保存
        }
        GameRootDir = dir; // 触发 OnGameRootDirChanged 写回并保存(含上面的 ServerType 变更)
        // 空目录/新目录 = 准备全新安装,给一句明确反馈(否则用户看到"目录已设置"却仍显示未安装会困惑)
        var macBundle = IsWavesSelected && OperatingSystem.IsMacOS()
            ? MacAppStoreGameManager.ResolveAppBundlePath(dir) : null;
        StatusText = macBundle is not null
            ? LanguageService.Format("Status.DirSetAppBundle", macBundle)
            : verdict == GameDirVerdict.NewInstallTarget
                ? LanguageService.Format("Status.DirSetForNewInstall")
                : LanguageService.Format("Status.DirSet");
        WeakReferenceMessenger.Default.Send(new GameDirectoryLinkedMessage(_selectedGame, profile.ServerType, dir));
    }

    [RelayCommand]
    private void ClearGameDir()
    {
        GameRootDir = "";
        StatusText = LanguageService.Format("Status.DirSet");
        WeakReferenceMessenger.Default.Send(new GameDirectoryLinkedMessage(_selectedGame, CurrentGameSettings.ServerType, GameRootDir));
    }

    // ---------- 官方启动器安装记录(写回 launcherDownloadConfig.json 等) ----------

    /// <summary>
    /// 把当前游戏目录登记成官方启动器认得的「已安装」。
    /// <para>
    /// 为什么值得单独做一个按钮:McKuro 只写各分包标记(launcherDownloadConfig/{pack}.json),
    /// 而官方启动器判"已安装"读的是**顶层** launcherDownloadConfig.json。缺这份记录时,
    /// 用户改用官方启动器「定位游戏目录」会被判未安装,从头重下 80+GB —— 文件其实全在。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task WriteOfficialRecordAsync()
    {
        if (!IsWavesSelected) return;
        var revision = _directoryRevision;
        var service = AppServices.OfficialRecords;

        var locate = service.LocateGameFolder();
        var problem = locate.State switch
        {
            OfficialRecordLocateState.GameFolderMissing => LanguageService.Format("Status.OfficialRecordNeedGameDir"),
            OfficialRecordLocateState.GameFolderEmpty => LanguageService.Format("Status.OfficialRecordFolderEmpty"),
            OfficialRecordLocateState.GameExeMissing =>
                LanguageService.Format("Status.OfficialRecordNoExe", GamePathResolver.ExeRootName),
            _ => null,
        };
        if (problem is not null)
        {
            StatusText = problem;
            return;
        }

        var folder = locate.GameFolder!;
        var serverType = GameServerResolver.Resolve(AppServices.Settings, AppServices.Paths);
        var record = await service.BuildInstallRecordAsync(serverType);
        if (revision != _directoryRevision || folder != AppServices.Paths.GameRootDir) return;
        if (record is null)
        {
            StatusText = ResourceLevelService.SupportsResourceLevels(serverType)
                ? LanguageService.Format("Status.OfficialRecordNoPack")
                : LanguageService.Format("Status.OfficialRecordUnsupportedChannel");
            return;
        }

        var install = await service.WriteInstallRecordAsync(folder, record);
        if (revision != _directoryRevision) return;
        if (install.HasFailed)
        {
            StatusText = LanguageService.Format("Status.OfficialRecordWriteFailed", install.FailedFiles.Count);
            return;
        }

        // 资源清单是 best-effort:失败只提示,不推翻已成功的安装记录
        var index = await service.WriteResourceIndexAsync(folder, record);
        if (revision != _directoryRevision) return;
        StatusText = index.HasFailed
            ? LanguageService.Format("Status.OfficialRecordIndexFailed")
            : LanguageService.Format("Status.OfficialRecordWritten", install.WrittenCount + index.WrittenCount);
    }

    /// <summary>移除本工具写入的官方安装记录(分包目录只删 .json,不整目录删)。</summary>
    [RelayCommand]
    private void RemoveOfficialRecord()
    {
        if (!IsWavesSelected) return;
        var service = AppServices.OfficialRecords;
        var folder = AppServices.Paths.GameRootDir;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            StatusText = LanguageService.Format("Status.OfficialRecordNeedGameDir");
            return;
        }

        if (!service.HasAnyRecord(folder))
        {
            StatusText = LanguageService.Format("Status.OfficialRecordNone");
            return;
        }

        var result = service.RemoveRecords(folder);
        StatusText = result.HasFailed
            ? LanguageService.Format("Status.OfficialRecordRemoveFailed", result.FailedFiles.Count)
            : LanguageService.Format("Status.OfficialRecordRemoved", result.RemovedCount);
    }

    [RelayCommand]
    private void AddSkipVerifyFile()
    {
        var path = SkipVerifyInput.Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(path))
        {
            StatusText = LanguageService.Format("Status.SkipInputRequired");
            return;
        }
        if (IsPunishSelected && !PunishGameSettings.CanSkipRepairFile(path))
        {
            StatusText = LanguageService.Get("Repair.PunishInvalid");
            return;
        }
        if (SkipVerifyFiles.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = LanguageService.Format("Status.SkipExists");
            return;
        }
        SkipVerifyFiles.Add(path);
        SkipVerifyInput = "";
        SaveSkipVerifyFiles(); // 即时写回配置
    }

    [RelayCommand]
    private void RemoveSkipVerifyFile(string path)
    {
        SkipVerifyFiles.Remove(path);
        SaveSkipVerifyFiles();
    }

    /// <summary>
    /// 只写回跳过校验列表并保存。
    /// <para>
    /// 旧实现调用全量 Save(),把本 VM 构造时的整份快照写回配置,
    /// 撤销启动器页之后选择的画质,下次以错误的 -krqlv 启动(M37)。
    /// 其它设置项改动时都已即时保存,这里不需要也不应该再写别的字段。
    /// </para>
    /// </summary>
    private void SaveSkipVerifyFiles()
    {
        CurrentGameSettings.SkipVerifyFiles = [.. SkipVerifyFiles];
        AppServices.Settings.Save();
    }

    // ---------- 应用自更新(对齐 Haiyu UpdateAppViewModel) ----------

    /// <summary>启动后自动检查应用更新(主窗口启动延迟触发,见 MainWindowViewModel)。</summary>
    [ObservableProperty]
    private bool _appUpdateAutoCheck;

    partial void OnAppUpdateAutoCheckChanged(bool value)
    {
        AppServices.Settings.Current.AppUpdateAutoCheck = value;
        AppServices.Settings.Save();
    }

    /// <summary>自动下载并安装更新(零点击升级;关闭则发现新版时弹窗询问)。</summary>
    [ObservableProperty]
    private bool _appUpdateAutoInstall;

    partial void OnAppUpdateAutoInstallChanged(bool value)
    {
        AppServices.Settings.Current.AppUpdateAutoInstall = value;
        AppServices.Settings.Save();
    }

    /// <summary>GitHub IP 域前置:绕过 DNS 直连内置 IP 表,应对解析污染导致的检查超时(默认关闭)。</summary>
    [ObservableProperty]
    private bool _appUpdateIpFronting;

    partial void OnAppUpdateIpFrontingChanged(bool value)
    {
        AppServices.Settings.Current.AppUpdateIpFronting = value;
        // 进程级开关:下载链路每次新建 handler 时读取,无需重启即可生效
        McKuro.Core.Services.Update.GitHubIpFronting.Enabled = value;
        AppServices.Settings.Save();
    }

    /// <summary>下载加速模板(含 {downloadUrl} 占位符;默认 gh-proxy,清空 = 不加速直连)。</summary>
    [ObservableProperty]
    private string _appUpdateAccelerator = "";

    partial void OnAppUpdateAcceleratorChanged(string value)
    {
        AppServices.Settings.Current.AppUpdateAccelerator = value ?? "";
        _ = AppServices.Settings.SaveAsync(); // 文本框逐键触发:合并写入
    }


    /// <summary>检查应用更新(GitHub Releases latest;跳过已跳过的版本)。public:供主窗口启动自动检查调用。
    /// 通道优先级:GitHub API → GitHub HTML 回退;加速模板只影响下载地址。
    /// 结果缓存 5 分钟,自动检查走缓存;用户手动点击或已发现新版时强制刷新。</summary>
    [RelayCommand]
    public async Task CheckAppUpdateAsync()
    {
        await CheckAppUpdateCoreAsync(forceRefresh: true);
    }

    /// <summary>启动自动检查入口:允许走 5 分钟缓存,避免与用户手动检查重复打满 API 配额。</summary>
    public Task CheckAppUpdateCachedAsync() => CheckAppUpdateCoreAsync(forceRefresh: false);

    private async Task CheckAppUpdateCoreAsync(bool forceRefresh)
    {
        // 仓库由配置提供(默认 ZPC5560/McKuro),设置页不再提供输入框
        var settings = AppServices.Settings.Current;
        var repo = settings.AppUpdateRepo.Trim();
        if (string.IsNullOrWhiteSpace(repo))
        {
            AppUpdateStatusText = LanguageService.Format("Update.NoRepo");
            return;
        }
        if (AppUpdateChecking || AppUpdateDownloading)
        {
            return;
        }

        AppUpdateChecking = true;
        AppUpdateStatusText = LanguageService.Format("Update.Checking");
        AppUpdateAvailable = false;
        _pendingUpdate = null;
        _noChecksumConfirmed = false;
        // 上一版的更新说明不能留在界面上:检查开始时先清空,拿到新结果再填
        ClearReleaseNotes();
        OnPropertyChanged(nameof(PendingUpdateHasChecksum));
        try
        {
            var info = await AppServices.AppUpdate.CheckAsync(
                repo,
                forceRefresh: forceRefresh,
                accelerator: settings.AppUpdateAccelerator);
            if (info is null)
            {
                AppUpdateStatusText = LanguageService.Format("Update.CheckFailed");
                return;
            }

            // 必须用完整版本段比较:截断成 3 段会让四段版本(1.3.3.1)永远"有新版本"
            var current = AppUpdateService.FormatVersion(Assembly.GetExecutingAssembly().GetName().Version);
            var isNewer = AppUpdateService.IsNewer(current, info.Version);
            if (!isNewer)
            {
                AppUpdateStatusText = LanguageService.Format("Update.Latest", info.Version);
                return;
            }
            if (string.Equals(info.Version, AppServices.Settings.Current.SkipAppVersion, StringComparison.OrdinalIgnoreCase))
            {
                AppUpdateStatusText = LanguageService.Format("Update.Skipped", info.Version);
                return;
            }

            _pendingUpdate = info;
            OnPropertyChanged(nameof(PendingUpdateHasChecksum));
            AppUpdateAvailable = true;
            AppUpdateVersionText = LanguageService.Format("Update.NewVersionWith", info.Version);
            // HTML 回退通道拿不到文件大小(AssetSize=0),省略大小段
            AppUpdateStatusText = info.AssetSize > 0
                ? LanguageService.Format("Update.Size", FormatAppUpdateSize(info.AssetSize), info.AssetName)
                : info.AssetName;
            // 下载前如实告知是否带完整性校验(HTML 回退通道/镜像源通常无摘要)
            AppUpdateIntegrityText = string.IsNullOrWhiteSpace(info.Sha256)
                ? LanguageService.Format("Update.NoChecksum")
                : LanguageService.Format("Update.ChecksumOk");
            AppUpdateIntegrityVisible = true;
            // 新版本自带的更新日志:按界面语言取对应语言的那份(见 ReleaseNotesParser)
            ApplyReleaseNotes(info.Notes, info.Version);
            OnPropertyChanged(nameof(AppUpdateNotesHasReleaseUrl));
        }
        catch (Exception ex)
        {
            AppUpdateStatusText = LanguageService.Format("Update.CheckFailedWith", ex.Message);
        }
        finally
        {
            AppUpdateChecking = false;
        }
    }

    /// <summary>
    /// 下载并安装应用更新(zip 绿色包解压替换;exe 安装包静默安装)。
    /// <para>
    /// <b>仅用于用户已明确确认的路径</b>(主窗口更新弹窗「立即更新」等):无摘要的包也会下载安装。
    /// 零点击的自动安装请用 <see cref="AutoInstallAppUpdateAsync"/>;设置页按钮走
    /// <see cref="ConfirmDownloadAppUpdateAsync"/>(无摘要时先二次确认)。
    /// </para>
    /// </summary>
    [RelayCommand]
    public Task DownloadAppUpdateAsync() => DownloadAppUpdateCoreAsync(requireChecksum: false);

    /// <summary>
    /// 自动安装入口(零点击升级,M8):要求更新包带 SHA-256 摘要,没有就拒绝下载安装并在状态行说明。
    /// 调用方(主窗口 AppUpdateAutoInstall 分支)应先判 <see cref="PendingUpdateHasChecksum"/>,
    /// 为 false 时改为弹窗询问;这里的 requireChecksum 是兜底。
    /// </summary>
    public Task AutoInstallAppUpdateAsync() => DownloadAppUpdateCoreAsync(requireChecksum: true);

    /// <summary>
    /// 设置页「下载安装」按钮:更新包没有摘要时,第一次点击只提示风险,再点一次才下载(M8)。
    /// 有摘要时与 <see cref="DownloadAppUpdateAsync"/> 相同。
    /// </summary>
    [RelayCommand]
    private Task ConfirmDownloadAppUpdateAsync()
    {
        if (_pendingUpdate is null || AppUpdateDownloading)
        {
            return Task.CompletedTask;
        }
        if (!PendingUpdateHasChecksum && !_noChecksumConfirmed)
        {
            _noChecksumConfirmed = true;
            AppUpdateStatusText = LanguageService.Format("Update.NoChecksumConfirm");
            return Task.CompletedTask;
        }
        return DownloadAppUpdateCoreAsync(requireChecksum: false);
    }

    private async Task DownloadAppUpdateCoreAsync(bool requireChecksum)
    {
        if (_pendingUpdate is null || AppUpdateDownloading)
        {
            return;
        }
        if (requireChecksum && !PendingUpdateHasChecksum)
        {
            // 无摘要的包不做零点击安装(加速镜像可以为任何无摘要版本提供任意包)
            AppUpdateStatusText = LanguageService.Format("Update.AutoInstallNoChecksum");
            return;
        }

        AppUpdateDownloading = true;
        AppUpdateStatusText = LanguageService.Format("Update.Downloading");
        try
        {
            var progress = new Progress<double>(p => AppUpdateProgress = p * 100);
            var destDir = Path.Combine(AppServices.AppDataDir, "updates");
            var localPath = await AppServices.AppUpdate.DownloadAsync(
                _pendingUpdate.DownloadUrl, destDir, progress,
                expectedSha256: _pendingUpdate.Sha256,
                requireChecksum: requireChecksum,
                fallbackUrl: _pendingUpdate.DirectUrl);
            if (localPath is null)
            {
                AppUpdateStatusText = LanguageService.Format("Update.DownloadFailed");
                return;
            }

            var fileName = Path.GetFileName(localPath);
            if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                // zip 绿色包:解压(带进度)到 updates\<版本>\ 后延迟替换当前安装目录并重启(本进程退出后再执行)
                AppUpdateStatusText = LanguageService.Format("Update.Extracting");
                AppUpdateInstalling = true;
                AppUpdateProgress = 0;
                var installProgress = new Progress<double>(p =>
                {
                    AppUpdateProgress = p * 100;
                    AppUpdateStatusText = LanguageService.Format("Update.ExtractingPct", p * 100);
                });
                if (!await TryApplyZipUpdateAsync(localPath, destDir, installProgress))
                {
                    AppUpdateStatusText = LanguageService.Format("Update.ReplaceFailed");
                }
                return;
            }

            if (fileName.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
            {
                // macOS 安装盘:应用未签名也未公证,挂载后无法可靠地自我替换
                // (/Applications 里那层还要用户拖拽确认),所以这里只负责挂载并交回用户,
                // 不做零点击安装 —— 含糊地"假装在装"比明确告知更糟。
                AppUpdateStatusText = LanguageService.Format("Update.DmgOpened");
                if (!AppServices.OpenInFileManager(localPath))
                {
                    AppUpdateStatusText = LanguageService.Format("Update.DmgOpenFailed", localPath);
                }
                return;
            }

            AppUpdateStatusText = LanguageService.Format("Update.SilentInstalling");
            AppUpdateInstalling = true;
            // /DIR 显式锁定当前安装目录:自更新链路零选择、零歧义(zip 便携版无卸载注册表项,
            // 不能依赖 Inno 的 UsePreviousAppDir;手动双击 setup.exe 才走注册表自动定位)。
            var appDir = Path.GetDirectoryName(Environment.ProcessPath);
            var silentArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            if (!string.IsNullOrEmpty(appDir))
            {
                silentArgs += $" /DIR=\"{appDir}\"";
            }
            // 提权启发:安装目录可写(zip 便携版/自定义目录)→ 用户态静默更新,连 UAC 都不弹;
            // Program Files 等不可写 → runas 提权(安装器仍需管理员)。
            var writable = false;
            try
            {
                if (!string.IsNullOrEmpty(appDir))
                {
                    var probe = Path.Combine(appDir, $".writetest-{Environment.ProcessId}.tmp");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    writable = true;
                }
            }
            catch (Exception)
            {
                // 探测失败按不可写处理,走提权路径
            }
            var installer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = localPath,
                Arguments = writable ? silentArgs + " /CURRENTUSER" : silentArgs,
                UseShellExecute = true,
                Verb = writable ? string.Empty : "runas",
            });
            if (installer is null)
            {
                AppUpdateStatusText = LanguageService.Format("Update.InstallerStartFailed");
                return;
            }

            // 重启兜底:Inno 的 RestartApplications 只重启"优雅退出"的应用,被 Restart Manager
            // 强杀的(本应用有关闭隐藏到托盘逻辑)不会拉起。用监视脚本等安装器进程退出后启动新版,
            // 本进程随即主动退出(安装器无文件锁,替换干净)。
            // 脚本同时负责删掉下载的 setup.exe —— 它同样是每升级一次就在 updates\ 里加 130 MB 的源头。
            if (!string.IsNullOrEmpty(appDir))
            {
                var watcher = Path.Combine(destDir, "relaunch.cmd");
                File.WriteAllText(
                    watcher,
                    McKuro.Core.Services.Update.UpdateLaunchScripts.BuildWindowsRelaunchScript(
                        installer.Id, appDir, localPath),
                    System.Text.Encoding.UTF8);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"\"{watcher}\"\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
            }
            if (Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        }
        catch (Exception ex)
        {
            AppUpdateStatusText = LanguageService.Format("Update.DownloadFailedWith", ex.Message);
        }
        finally
        {
            AppUpdateDownloading = false;
            AppUpdateInstalling = false;
        }
    }

    /// <summary>解压 zip 绿色包并生成延迟替换脚本(等待本进程退出后 xcopy 替换安装目录并重启)。</summary>
    private async Task<bool> TryApplyZipUpdateAsync(string zipPath, string destDir, IProgress<double>? progress)
    {
        try
        {
            var version = string.IsNullOrWhiteSpace(_pendingUpdate?.Version) ? "new" : _pendingUpdate.Version;
            var extractDir = Path.Combine(destDir, version);
            if (Directory.Exists(extractDir))
            {
                Directory.Delete(extractDir, true);
            }
            Directory.CreateDirectory(extractDir);
            await ExtractZipWithProgressAsync(zipPath, extractDir, progress);

            // 解压结果必须至少有一个文件才允许替换 —— 这是 xcopy 守卫漏洞的前置补丁:
            // xcopy 源目录「不存在」时返回 4,脚本的 `if errorlevel 1 goto keepall` 能保住包;
            // 但源目录「存在且为空」时它只打印 "0 File(s) copied" 却返回 0,守卫不会触发,
            // 脚本会照常 rd 掉解压目录、del 掉安装包 —— 用户既没升级成功、也没了重试原料。
            // 在 cmd 里靠解析 xcopy 输出文本判定太脆(受代码页与本地化影响),所以在调用方拦截。
            if (!Directory.EnumerateFiles(extractDir, "*", SearchOption.AllDirectories).Any())
            {
                AppUpdateStatusText = LanguageService.Format("Update.ReplaceFailed");
                // 空包同样没用,别留下占位置
                TryDeleteUpdateArtifacts(extractDir, zipPath);
                return false;
            }

            var appDir = Path.GetDirectoryName(Environment.ProcessPath) ?? ".";
            if (OperatingSystem.IsWindows())
            {
                var script = Path.Combine(destDir, "update.cmd");
                // 脚本正文统一由 UpdateLaunchScripts 生成:替换成功后删除解压目录与安装包、
                // 失败时走 keepall 分支保留重试原料、最后自删。原先内联在这里的版本没有任何
                // 清理动作,于是每升级一次就在 updates\ 里多留一份解压目录 + zip(用户 C 盘一直累加)。
                File.WriteAllText(
                    script,
                    McKuro.Core.Services.Update.UpdateLaunchScripts.BuildWindowsReplaceScript(extractDir, appDir, zipPath),
                    System.Text.Encoding.UTF8);

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = script,
                    UseShellExecute = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                });
            }
            else
            {
                // macOS/Linux:cmd/xcopy/taskkill 均为 Windows 专用,走等价 shell 流程
                var processPath = Environment.ProcessPath ?? "";
                if (processPath.EndsWith("/dotnet", StringComparison.OrdinalIgnoreCase))
                {
                    // dotnet 宿主运行(开发模式):进程是 dotnet 本身,"替换安装目录"语义不成立
                    AppUpdateStatusText = LanguageService.Format("Update.DevMode");
                    return false;
                }
                var exeName = Path.GetFileName(processPath);
                var script = Path.Combine(destDir, "update.sh");
                var log = Path.Combine(destDir, "update.log");
                // 脚本里的 bash 语法约束(必须是 bash 3.2 可解析的 POSIX 写法)由 Core 侧的
                // UpdateLaunchScripts 统一守住,并有单测钉住,这里不再重复内联。
                File.WriteAllText(script, McKuro.Core.Services.Update.UpdateLaunchScripts.BuildPosixReplaceScript(
                    extractDir, appDir, exeName, zipPath, log, Environment.ProcessId));

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "/bin/bash",
                    Arguments = $"\"{script}\"",
                    UseShellExecute = false,
                });
            }
            // 主程序退出,等待脚本完成替换后重新打开
            if (Avalonia.Application.Current?.ApplicationLifetime
                is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
            return true;
        }
        catch (Exception ex)
        {
            AppUpdateStatusText = LanguageService.Format("Update.ReplaceFailedWith", ex.Message);
            return false;
        }
    }

    /// <summary>尽力删除本次升级用掉的解压目录与安装包(失败静默:下次启动的按龄清理会兜底)。</summary>
    private static void TryDeleteUpdateArtifacts(string extractDir, string? packagePath)
    {
        try
        {
            if (Directory.Exists(extractDir))
            {
                Directory.Delete(extractDir, true);
            }
        }
        catch (Exception)
        {
            // 被占用/无权限:留给启动时的按龄清理
        }
        try
        {
            if (!string.IsNullOrWhiteSpace(packagePath) && File.Exists(packagePath))
            {
                File.Delete(packagePath);
            }
        }
        catch (Exception)
        {
            // 同上
        }
    }

    /// <summary>逐条目解压更新包并上报进度(后台线程;Progress&lt;T&gt; 自动编排回 UI 线程)。
    /// 含 zip-slip 防护:目标路径必须位于解压目录内。</summary>
    private static async Task ExtractZipWithProgressAsync(string zipPath, string destDir, IProgress<double>? progress)
    {
        await Task.Run(() =>
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entries = archive.Entries.Where(static e => !string.IsNullOrEmpty(e.Name)).ToList();
            var total = Math.Max(1, entries.Count);
            var done = 0;
            var fullDest = Path.GetFullPath(destDir);
            Directory.CreateDirectory(fullDest);
            foreach (var entry in entries)
            {
                var target = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
                // 越界判定统一走 ArchivePathGuard:必须带末尾分隔符再比前缀,
                // 否则兄弟目录("../app2/x.dll" → "<父>/app2/x.dll")也会通过(评审发现);
                // 大小写敏感性也按平台走。该判定有单测锁定。
                if (!McKuro.Core.Infrastructure.ArchivePathGuard.IsUnderRoot(fullDest, target))
                {
                    continue; // zip-slip:跳过越界条目
                }
                var targetDir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }
                entry.ExtractToFile(target, overwrite: true);
                done++;
                // 报告 0~1 比例:处理器(installProgress)会再 ×100 换算成百分比。
                // 旧实现这里已乘 100,界面显示「正在安装 10000%」且进度条顶满(L23)
                progress?.Report(done / (double)total);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>跳过当前版本(对齐 Haiyu SkipAppUpdate)。</summary>
    [RelayCommand]
    private void SkipAppUpdate()
    {
        if (_pendingUpdate is null)
        {
            return;
        }
        AppServices.Settings.Current.SkipAppVersion = _pendingUpdate.Version;
        AppServices.Settings.Save();
        _noChecksumConfirmed = false;
        AppUpdateAvailable = false;
        AppUpdateVersionText = "";
        // 跳过这版后,它的更新说明也就不该再留在界面上
        ClearReleaseNotes();
        AppUpdateStatusText = LanguageService.Format("Update.SkippedNow", _pendingUpdate.Version);
    }

    // ---------- 更新包缓存(用户反馈 2026-11:每升级一次,update 目录累加约 600 MB) ----------

    /// <summary>
    /// 更新包缓存目录(<c>%AppData%\McKuro\updates</c>):下载的 zip 与解压出的整份新版都落在这里。
    /// </summary>
    public static string UpdateCacheDir => UpdateCacheMaintenance.DefaultDirectory(AppServices.AppDataDir);

    private string _updateCacheUsageText = "";

    /// <summary>「当前占用 2.6 GB(37 个文件)」这类占用说明。</summary>
    public string UpdateCacheUsageText
    {
        get => _updateCacheUsageText;
        private set => SetProperty(ref _updateCacheUsageText, value);
    }

    [ObservableProperty]
    private string _updateCacheStatusText = "";

    [ObservableProperty]
    private bool _updateCacheStatusVisible;

    /// <summary>缓存是否非空(为空时「打开目录」无意义,连目录都不存在)。</summary>
    [ObservableProperty]
    private bool _updateCacheHasContent;

    /// <summary>
    /// 重新统计缓存占用。目录枚举在后台线程做:可能含上万个文件(解压出的整份新版),
    /// 同步跑会把进设置页卡住一拍。
    /// </summary>
    public void RefreshUpdateCacheInfo()
    {
        var dir = UpdateCacheDir;
        _ = Task.Run(() =>
        {
            var usage = UpdateCacheMaintenance.Measure(dir);
            var text = usage.IsEmpty
                ? LanguageService.Format("Update.Cache.Empty")
                : LanguageService.Format(
                    "Update.Cache.Usage",
                    UpdateCacheMaintenance.FormatSize(usage.TotalBytes),
                    usage.FileCount);
            // 结果回 UI 线程:属性变更通知必须发生在绑定线程
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                UpdateCacheUsageText = text;
                UpdateCacheHasContent = !usage.IsEmpty;
            });
        });
    }

    /// <summary>
    /// 手动清理更新包缓存:删掉所有<b>已完成</b>的更新包与解压目录,以及超过 1 天的 <c>.part</c>。
    /// <para>
    /// 进行中的下载/安装一律不动(那时按钮也已被 <see cref="AppUpdateBusy"/> 禁用),
    /// 因为删掉正在写的文件会让当前这次升级失败。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task CleanUpdateCacheAsync()
    {
        if (AppUpdateDownloading || AppUpdateInstalling)
        {
            return;
        }
        try
        {
            var dir = UpdateCacheDir;
            // 手动清理用「现在就过期」的口径:用户点了清理,就是要把手上这些残留全清掉
            var result = await Task.Run(() =>
                UpdateCacheMaintenance.Clean(dir, DateTime.UtcNow, maxAge: TimeSpan.Zero)).ConfigureAwait(true);
            UpdateCacheStatusVisible = true;
            UpdateCacheStatusText = result.RemovedAnything
                ? LanguageService.Format("Update.Cache.Cleaned", UpdateCacheMaintenance.FormatSize(result.BytesFreed))
                : LanguageService.Format("Update.Cache.CleanNothing");
            RefreshUpdateCacheInfo();
        }
        catch (Exception ex)
        {
            UpdateCacheStatusVisible = true;
            UpdateCacheStatusText = LanguageService.Format("Update.Cache.CleanFailed", ex.Message);
        }
    }

    /// <summary>在文件管理器里打开更新包缓存目录(不存在时先建,避免按钮点了没反应)。</summary>
    [RelayCommand]
    private void OpenUpdateCacheDir()
    {
        try
        {
            var dir = UpdateCacheDir;
            Directory.CreateDirectory(dir);
            if (!AppServices.OpenInFileManager(dir))
            {
                UpdateCacheStatusVisible = true;
                UpdateCacheStatusText = LanguageService.Format("Update.Cache.OpenFailed");
            }
        }
        catch (Exception ex)
        {
            UpdateCacheStatusVisible = true;
            UpdateCacheStatusText = LanguageService.Format("Update.Cache.CleanFailed", ex.Message);
        }
    }

    // ---------- 软件日志清理(用户需求 2026-11) ----------

    private string _logUsageText = "";

    /// <summary>「当前占用 12.4 MB(38 个文件,其中历史 31 个)」这类占用说明。</summary>
    public string LogUsageText
    {
        get => _logUsageText;
        private set => SetProperty(ref _logUsageText, value);
    }

    [ObservableProperty]
    private string _logCleanStatusText = "";

    [ObservableProperty]
    private bool _logCleanStatusVisible;

    /// <summary>最近一次统计结果。清理弹窗要用它显示"能清多少、保留多少"。</summary>
    private McKuro.Core.Services.LogFootprint _logFootprint;

    /// <summary>
    /// 重新统计日志占用。日志目录可能含上百个按天文件,枚举放后台线程,结果回 UI 线程。
    /// </summary>
    public void RefreshLogInfo()
    {
        var dir = AppServices.LogDir;
        _ = Task.Run(() =>
        {
            var footprint = string.IsNullOrEmpty(dir)
                ? default
                : McKuro.Core.Services.LogMaintenance.Measure(dir, DateTime.Now);
            var text = footprint.IsEmpty
                ? LanguageService.Format("Log.Clean.Empty")
                : LanguageService.Format(
                    "Log.Clean.Usage",
                    McKuro.Core.Infrastructure.StorageFootprint.FormatSize(footprint.TotalBytes),
                    footprint.FileCount,
                    footprint.OldFileCount);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _logFootprint = footprint;
                LogUsageText = text;
            });
        });
    }

    /// <summary>
    /// 「清理日志」:先弹窗让用户选范围(只清历史 / 清空全部),再执行。
    /// <para>
    /// 原先页面上直接摆「清理历史日志」「清空全部日志」两个按钮,连目录按钮一共四个,
    /// 把关于页挤满了。范围选择不是常驻信息,而是点下去之后才要做的决策 —— 收进弹窗后
    /// 页面上只剩「打开软件目录 / 打开日志目录 / 清理日志」三个按钮。
    /// </para>
    /// <para>
    /// 弹窗里的默认按钮是「只清历史」:今天的日志正被常驻句柄追加,是用户排查现场,
    /// 不该被一次随手点击带走。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task CleanLogsAsync()
    {
        var dir = AppServices.LogDir;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            LogCleanStatusVisible = true;
            LogCleanStatusText = LanguageService.Format("Log.Clean.Empty");
            return;
        }

        // 弹窗前刷新一次:用户可能刚在别处删过文件,过期的统计会让弹窗报错数字
        var footprint = await Task.Run(() =>
            McKuro.Core.Services.LogMaintenance.Measure(dir, DateTime.Now)).ConfigureAwait(true);
        _logFootprint = footprint;

        var owner = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;

        // ShowDialog 必须留在 UI 线程(ConfigureAwait(true) 已回到 UI 上下文)
        var scope = await McKuro.Views.LogCleanupWindow.ShowAsync(owner, footprint).ConfigureAwait(true);
        if (scope is null)
        {
            return; // 用户取消
        }
        await CleanLogsCoreAsync(scope.Value);
    }

    private async Task CleanLogsCoreAsync(McKuro.Core.Services.LogCleanScope scope)
    {
        var dir = AppServices.LogDir;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            LogCleanStatusVisible = true;
            LogCleanStatusText = LanguageService.Format("Log.Clean.Empty");
            return;
        }
        try
        {
            var result = await Task.Run(() =>
                McKuro.Core.Services.LogMaintenance.Clean(dir, DateTime.Now, scope)).ConfigureAwait(true);
            LogCleanStatusVisible = true;
            if (!result.RemovedAnything)
            {
                LogCleanStatusText = scope == McKuro.Core.Services.LogCleanScope.OldOnly
                    ? LanguageService.Format("Log.Clean.NothingToDo")
                    : LanguageService.Format("Log.Clean.Empty");
            }
            else
            {
                var size = McKuro.Core.Infrastructure.StorageFootprint.FormatSize(result.BytesFreed);
                LogCleanStatusText = scope == McKuro.Core.Services.LogCleanScope.OldOnly
                    ? LanguageService.Format("Log.Clean.OldDone", size, result.FilesRemoved)
                    : LanguageService.Format("Log.Clean.AllDone", size, result.FilesRemoved);
            }
            RefreshLogInfo();
        }
        catch (Exception ex)
        {
            LogCleanStatusVisible = true;
            LogCleanStatusText = LanguageService.Format("Log.Clean.Failed", ex.Message);
        }
    }

    /// <summary>在文件管理器里打开软件所在的安装目录(关于页「打开软件目录」)。</summary>
    [RelayCommand]
    private void OpenAppDir()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            LogCleanStatusVisible = true;
            LogCleanStatusText = LanguageService.Format("Log.Clean.OpenAppDirFailed");
            return;
        }
        try
        {
            if (!AppServices.OpenInFileManager(dir))
            {
                LogCleanStatusVisible = true;
                LogCleanStatusText = LanguageService.Format("Log.Clean.OpenAppDirFailed");
            }
        }
        catch (Exception ex)
        {
            LogCleanStatusVisible = true;
            LogCleanStatusText = LanguageService.Format("Log.Clean.Failed", ex.Message);
        }
    }

    private static string FormatAppUpdateSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / 1024.0 / 1024.0:0.0} MB"
            : $"{bytes / 1024.0:0.0} KB";
}
