using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed record LauncherVersionCard(string Title, string State, string Target, string? Local);

public sealed partial class LauncherViewModel
{
    // 当前游戏由首页游戏卡片统一切换。
    private int _selectionGeneration;
    private bool _suspended;
    private bool _wavesNavigationDeferred;
    private KuroGame _selectedGame;
    private bool _pageVisible;
    private CancellationTokenSource? _punishMedia;

    private void CancelLauncherMedia()
    {
        if (_wavesMediaRequest is not null)
        {
            _needsReload = true;
            _wavesMediaRequest.Cancel();
        }
        _punishMedia?.Cancel();
        _punishMedia?.Dispose();
        _punishMedia = null;
        PunishBackgroundLoad = Task.CompletedTask;
        PunishLauncherInfoLoad = Task.CompletedTask;
    }

    public PunishLauncherViewModel Punish { get; }
    public bool IsPunishSelected => _selectedGame == KuroGame.Punish;
    public LauncherVersionCard? VersionCard => IsMacAppMode ? null : IsPunishSelected ? Punish.VersionCard
        : HasUpdate ? new(LanguageService.Get("Launcher.Title"), InstallStateText, ServerVersionText, WavesInstalledVersion)
        : HasPredownload && !PredownloadCompleted && _predownloadVersion is { Length: > 0 } next
            ? new(LanguageService.Get("Launcher.Title"), PredownloadStateText, next, WavesInstalledVersion) : null;

    public string? CurrentVersionLogoUrl => IsPunishSelected
        ? PunishVersionLogoUrl : IsCustomVideoActive ? null : VersionLogoUrl;

    public bool PlayWavesVideo => !IsPunishSelected && VideoEnabled;

    [ObservableProperty] private string _punishBackgroundImageUrl = "";
    [ObservableProperty] private string _punishBackgroundVideoUrl = "";
    [ObservableProperty] private bool _punishBackgroundVideoEnabled;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CurrentVersionLogoUrl))]
    private string? _punishVersionLogoUrl;
    private string? _officialPunishSlogan;
    private string _officialPunishBackgroundVideoUrl = "";
    private string _officialPunishBackgroundImageUrl = "";
    private bool _officialPunishBackgroundHasVideo;
    private bool _officialPunishBackgroundKnown;
    private GameServerType _loadedPunishBackgroundServer = GameServerType.Unknown;
    private int _punishBackgroundRequestId;
    internal Task PunishBackgroundLoad { get; private set; } = Task.CompletedTask;
    private GameServerType _loadedPunishInfoServer = GameServerType.Unknown;
    private int _punishInfoRequestId;
    internal Task PunishLauncherInfoLoad { get; private set; } = Task.CompletedTask;

    public int GameIndex => (int)_selectedGame;

    // 检查版本和预下载由各自的游戏持有。正式安装、修复、清理以及切换画质期间保留写盘保护。
    internal bool CanChangeGameNow => (!IsBusy || _checkingWavesVersion) && !IsModifyingGameFiles
        && !IsSwitchingResourceLevel && !Punish.IsWritingGameFiles;
    internal KuroGame SelectedGlobalGame => _selectedGame;

    /// <summary>独立宿主（未挂载 MainWindowViewModel 的测试/预览）切页入口：走同一 ApplyGlobalGame 门控。</summary>
    internal void ApplyStandaloneGameForTest(int value)
    {
        if (value is 0 or 1 && value != GameIndex && CanChangeGameNow)
        {
            _pageVisible = true;
            ApplyGlobalGame(value == 1 ? KuroGame.Punish : KuroGame.Waves);
        }
    }

    // 离开内置页面时作废未确认的请求，已启动的下载仍由各自的运行实例持有。
    internal void LeaveBuiltInGame()
    {
        if (_suspended) return;
        _suspended = true;
        ++_selectionGeneration;
        NotifyOperationStateChanged();
    }

    /// <summary>由主窗口游戏协调器应用已裁决的全局游戏切换（协调器已完成门控与设置持久化）。</summary>
    internal void ApplyGlobalGame(KuroGame game)
    {
        if (_suspended)
        {
            _suspended = false;
            NotifyOperationStateChanged();
        }
        if (_selectedGame == game) return;
        var wasPunish = IsPunishSelected;
        CancelLauncherMedia();
        ++_selectionGeneration;
        _selectedGame = game;
        CloseGameMenu();
        OnPropertyChanged(nameof(CanForceExitGame));
        IsResourceLevelPickerOpen = false;
        IsPackManagerOpen = false;
        OnPropertyChanged();
        OnPropertyChanged(nameof(IsPunishSelected));
        NotifyMacAppProperties();
        OnPropertyChanged(nameof(VersionCard));
        OnPropertyChanged(nameof(PlayWavesVideo));
        OnPropertyChanged(nameof(CurrentVersionLogoUrl));
        OnPropertyChanged(nameof(GameIndex));
        OnPropertyChanged(nameof(CurrentSlideshows));
        NotifyOperationStateChanged();

        if (IsPunishSelected)
        {
            Punish.SetPageActive(_pageVisible);
            if (_pageVisible)
            {
                Punish.OnNavigatedTo();
                RefreshPunishBackgroundForNavigation();
            }
            return;
        }

        Punish.SetPageActive(false);
        if (!_pageVisible || !wasPunish) return;
        if (_wavesNavigationDeferred || _needsReload)
        {
            _wavesNavigationDeferred = false;
            if (_needsReload) RefreshState();
        }
        OnNavigatedToWavesContent();
    }

    public override void SetPageActive(bool active)
    {
        if (!active)
        {
            CloseGameMenu();
            CancelLauncherMedia();
        }
        _pageVisible = active;
        Punish.SetPageActive(active && IsPunishSelected);
    }

    internal void InitializeGlobalGame(KuroGame game, bool active)
    {
        _selectedGame = game;
        _pageVisible = active;
        Punish.SetPageActive(active && IsPunishSelected);
        OnPropertyChanged(nameof(IsPunishSelected));
        NotifyMacAppProperties();
        OnPropertyChanged(nameof(VersionCard));
        OnPropertyChanged(nameof(CurrentSlideshows));
        OnPropertyChanged(nameof(PlayWavesVideo));
        OnPropertyChanged(nameof(CurrentVersionLogoUrl));
        OnPropertyChanged(nameof(GameIndex));
        if (active && IsPunishSelected) RefreshPunishBackgroundForNavigation();
    }

    private void RefreshPunishBackgroundForNavigation()
    {
        var quality = QualityFromSettings();
        if (VideoQuality != quality) VideoQuality = quality;

        // 背景视频设置与鸣潮共用:关视频时显示官方首帧/静态图;自定义模式用本地或 Wallpaper Engine 视频。
        ApplyPunishBackgroundOverride();
        var server = Punish.CurrentServerType;
        if ((!_officialPunishBackgroundKnown || _loadedPunishBackgroundServer != server)
            && PunishBackgroundLoad.IsCompleted)
            _ = LoadPunishBackgroundAsync(force: true);
        if (PunishLauncherInfoLoad.IsCompleted) _ = LoadPunishLauncherInfoAsync();
    }

    private Task LoadPunishLauncherInfoAsync(bool force = false)
    {
        var server = Punish.CurrentServerType;
        if (_launcherInfoLoader is null)
        {
            PunishSlideshows.Clear();
            _loadedPunishInfoServer = server;
            return Task.CompletedTask;
        }
        if (!force && _loadedPunishInfoServer == server && PunishSlideshows.Count > 0)
            return Task.CompletedTask;

        var requestId = ++_punishInfoRequestId;
        PunishSlideshows.Clear();
        PunishLauncherInfoLoad = LoadPunishLauncherInfoCoreAsync(server, requestId);
        return PunishLauncherInfoLoad;
    }

    private async Task LoadPunishLauncherInfoCoreAsync(GameServerType server, int requestId)
    {
        try
        {
            var token = (_punishMedia ??= new CancellationTokenSource()).Token;
            var info = await _launcherInfoLoader!(KuroGame.Punish, server, token);
            if (token.IsCancellationRequested || requestId != _punishInfoRequestId || !IsPunishSelected || server != Punish.CurrentServerType)
                return;
            PunishSlideshows.Clear();
            foreach (var slide in info?.Slideshow ?? [])
            {
                if (!string.IsNullOrWhiteSpace(slide.Url)) PunishSlideshows.Add(slide);
            }
            _loadedPunishInfoServer = server;
        }
        catch (Exception)
        {
            // 官方轮播是辅助资讯；接口失败不影响版本检查与启动。
        }
    }

    private Task LoadPunishBackgroundAsync(bool force = false)
    {
        if (_launcherBackgroundLoader is null) return Task.CompletedTask;
        var server = Punish.CurrentServerType;
        if (!force && _officialPunishBackgroundKnown && _loadedPunishBackgroundServer == server)
            return Task.CompletedTask;

        if (server != _loadedPunishBackgroundServer)
        {
            _officialPunishBackgroundKnown = false;
            _officialPunishSlogan = null;
            _officialPunishBackgroundHasVideo = false;
            _officialPunishBackgroundVideoUrl = "";
            _officialPunishBackgroundImageUrl = "";
            PunishBackgroundVideoUrl = "";
            PunishBackgroundImageUrl = "";
            ApplyPunishBackgroundOverride();
        }

        var requestId = ++_punishBackgroundRequestId;
        PunishBackgroundLoad = LoadPunishBackgroundCoreAsync(server, requestId);
        return PunishBackgroundLoad;
    }

    private async Task LoadPunishBackgroundCoreAsync(GameServerType server, int requestId)
    {
        try
        {
            var token = (_punishMedia ??= new CancellationTokenSource()).Token;
            var background = await _launcherBackgroundLoader!(KuroGame.Punish, server, token);
            if (token.IsCancellationRequested || requestId != _punishBackgroundRequestId || server != Punish.CurrentServerType || background is null)
                return;

            _officialPunishBackgroundVideoUrl = background.BackgroundFileType == 2
                ? background.BackgroundFile ?? ""
                : "";
            _officialPunishBackgroundImageUrl = !string.IsNullOrWhiteSpace(background.FirstFrameImage)
                ? background.FirstFrameImage
                : background.BackgroundFileType == 1 ? background.BackgroundFile ?? "" : "";
            _officialPunishBackgroundHasVideo = background.BackgroundFileType == 2
                && !string.IsNullOrWhiteSpace(_officialPunishBackgroundVideoUrl);
            _officialPunishSlogan = background.Slogan;
            _officialPunishBackgroundKnown = true;
            _loadedPunishBackgroundServer = server;
            ApplyPunishBackgroundOverride();
        }
        catch (Exception)
        {
            // 背景素材是装饰性内容;接口失败时保留当前图/自定义视频,不影响启动页操作。
        }
    }

    private void ApplyPunishBackgroundOverride()
    {
        var settings = AppServices.Settings.Current;
        var state = ResolveBackgroundState(
            settings,
            customFileExists: !string.IsNullOrWhiteSpace(settings.CustomBackgroundVideoPath)
                              && File.Exists(settings.CustomBackgroundVideoPath),
            officialKnown: _officialPunishBackgroundKnown,
            officialVideoUrl: _officialPunishBackgroundVideoUrl,
            officialImageUrl: _officialPunishBackgroundImageUrl,
            officialHasVideo: _officialPunishBackgroundHasVideo);

        if (state.VideoUrl is { } videoUrl) PunishBackgroundVideoUrl = videoUrl;
        if (state.ImageUrl is { } imageUrl) PunishBackgroundImageUrl = imageUrl;
        PunishBackgroundVideoEnabled = state.VideoEnabled;
        PunishVersionLogoUrl = state.VideoEnabled && !state.IsCustomActive ? _officialPunishSlogan : null;
    }

    private void OnNavigatedToWavesContent()
    {
        // 复用 OnNavigatedTo 的鸣潮分支（OnNavigatedTo 顶部会按全局 SelectedGame 对齐，此时已对齐为 Waves）。
        OnNavigatedTo();
    }
}
