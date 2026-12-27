using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FluentIcons.Common;
using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>导航页条目。</summary>
public sealed class NavigationItem : ObservableObject
{
    private string _title = "";
    private string? _shortTitleOverride;

    public required string Title
    {
        get => _title;
        init => _title = value;
    }

    public string ShortTitle => _shortTitleOverride ?? Key switch
    {
        NavigationKeys.Launcher => LanguageService.Format("Nav.Launcher.Short"),
        NavigationKeys.Gacha => LanguageService.Format("Nav.Gacha.Short"),
        NavigationKeys.Roles => LanguageService.Format("Nav.Roles.Short"),
        NavigationKeys.Sign => LanguageService.Format("Nav.Sign.Short"),
        NavigationKeys.RedeemCodes => LanguageService.Format("Nav.RedeemCodes.Short"),
        NavigationKeys.Tower => LanguageService.Format("Nav.Tower.Short"),
        _ => Title,
    };

    public void SetGameTitle(string title, string shortTitle)
    {
        if (_title != title)
        {
            _title = title;
            OnPropertyChanged(nameof(Title));
        }
        if (_shortTitleOverride != shortTitle)
        {
            _shortTitleOverride = shortTitle;
            OnPropertyChanged(nameof(ShortTitle));
        }
    }
    public required Icon Icon { get; init; }
    public required string Key { get; init; }
    public required ViewModelBase ViewModel { get; init; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>主窗口(Haiyu Shell 风格):左侧 60px 图标导航 + 内容区。</summary>
/// <remarks>
/// 订阅 <see cref="NavigationRequestedMessage"/> 实现跨 ViewModel 导航,避免子页面持有主窗口引用。
/// </remarks>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private ViewModelBase? _currentPage;

    [ObservableProperty]
    private NavigationItem? _selectedNavigationItem;

    /// <summary>导航栏账号头像(本地磁盘缓存路径;空 = 无缓存,显示默认声痕翼图标)。</summary>
    [ObservableProperty]
    private string _navAvatarPath = "";

    /// <summary>导航栏是否已有真实账号头像可显示。</summary>
    public bool HasNavAvatar => !string.IsNullOrEmpty(NavAvatarPath);

    partial void OnNavAvatarPathChanged(string value) => OnPropertyChanged(nameof(HasNavAvatar));

    partial void OnToastTextChanged(string value) => OnPropertyChanged(nameof(ToastVisible));

    /// <summary>显示悬浮通知:立即展示,3 秒后自动关闭;连续触发时重置计时。</summary>
    public void ShowToast(string text)
    {
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _toastCts = new CancellationTokenSource();
        ToastText = text;

        var token = _toastCts.Token;
        _ = AutoHideToastAsync(token);
    }

    private async Task AutoHideToastAsync(CancellationToken token)
    {
        try
        {
            // 不能 ConfigureAwait(false):ToastText 是绑定属性,必须在 UI 线程清空
            await Task.Delay(TimeSpan.FromSeconds(3), token);
            // 延迟刚结束时新通知到达(已取消本计时):不清掉新 toast
            if (token.IsCancellationRequested)
            {
                return;
            }
            ToastText = "";
        }
        catch (OperationCanceledException)
        {
            // 新通知到来时取消旧计时,由新通知接管
        }
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; }
    private readonly (NavigationItem Item, int Index)[] _wavesOnlyPages;

    /// <summary>设置页实例(自更新状态与命令供主窗口更新弹窗绑定;子 VM 全部启动即建,天然单例)。</summary>
    public SettingsViewModel SettingsPage => _settings;

    // ---------- 悬浮提醒通知(除设置页外全局显示) ----------

    /// <summary>
    /// 按缓存键取已落盘的导航栏头像路径;键为空或无缓存返回 null。
    /// <para>
    /// 键的构造统一走 <see cref="IconDiskCacheService.AvatarCacheKey"/> —— 与写入侧
    /// (HomeViewModel.ResolveAvatarAsync)共用同一规则,避免读写键再次漂移导致永久命中不了。
    /// </para>
    /// </summary>
    private static string? CachedAvatarFor(string? key)
        => string.IsNullOrWhiteSpace(key)
            ? null
            : AppServices.IconCache.GetCachedIconPath("avatar", IconDiskCacheService.AvatarCacheKey(key, null));

    /// <summary>同时堆叠的提醒卡片上限(超出挤掉最旧的)。</summary>
    private const int MaxReminderCards = 3;

    /// <summary>提醒卡片自动消失时长。</summary>
    private static readonly TimeSpan ReminderCardLifetime = TimeSpan.FromSeconds(8);

    /// <summary>当前堆叠的提醒卡片(右上角,新的在下)。</summary>
    public System.Collections.ObjectModel.ObservableCollection<ReminderCardItem> ReminderCards { get; } = [];

    // ---------- 首页游戏卡片驱动全局切换 ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPunishGameSelected), nameof(IsWavesGameSelected), nameof(CurrentGameLabel))]
    private int _selectedGameIndex;

    public bool IsPunishGameSelected => SelectedGameIndex == 1;
    public bool IsWavesGameSelected => SelectedGameIndex == 0;
    public bool IsWavesGameEnabled => AppServices.Settings.Current.WavesGameEnabled;
    public bool IsPunishGameEnabled => AppServices.Settings.Current.PunishGameEnabled;
    public bool AreBothGamesEnabled => IsWavesGameEnabled && IsPunishGameEnabled;
    public string CurrentGameLabel => LanguageService.Get(IsPunishGameSelected ? "Launcher.Punish.Name" : "Launcher.Punish.WavesLabel");

    public IRelayCommand<string> SwitchGameCommand { get; private set; } = null!;
    public IRelayCommand SwitchGameToggleCommand { get; private set; } = null!;

    private readonly LauncherViewModel _launcher;

    private void InitializeGlobalGameSwitching()
    {
        var settings = AppServices.Settings.Current;
        var repairedAvailability = EnsureAtLeastOneGameEnabled();
        var initial = settings.SelectedGame == 1 ? KuroGame.Punish : KuroGame.Waves;
        if (!IsGameEnabled(initial))
            initial = IsGameEnabled(KuroGame.Waves) ? KuroGame.Waves : KuroGame.Punish;
        var repairedSelection = settings.SelectedGame != (int)initial;
        if (repairedSelection)
        {
            settings.SelectedGame = (int)initial;
        }
        if (repairedAvailability || repairedSelection) AppServices.Settings.Save();
        _initializingGame = true;
        try { SelectedGameIndex = (int)initial; }
        finally { _initializingGame = false; }
        _launcher.InitializeGlobalGame(false);
        ApplyGameToAllPages(initial, initialActiveOnly: true);

        SwitchGameCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(key =>
            SwitchGlobalGame(string.Equals(key, "Punish", StringComparison.OrdinalIgnoreCase) ? KuroGame.Punish : KuroGame.Waves));
        SwitchGameToggleCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
            SwitchGlobalGame(IsPunishGameSelected ? KuroGame.Waves : KuroGame.Punish));

        _messenger.Register<MainWindowViewModel, CurrentGameChangedMessage>(this, (r, m) =>
        {
            if (m.Value is KuroGame.Punish or KuroGame.Waves) r.SwitchGlobalGame(m.Value);
        });
        _messenger.Register<MainWindowViewModel, GameAvailabilityChangedMessage>(this,
            static (r, message) => r.OnGameAvailabilityChanged(message.Value));
    }

    partial void OnSelectedGameIndexChanged(int value)
    {
        if (!_initializingGame && !_applyingGlobalGameSwitch && value is 0 or 1)
            SwitchGlobalGame(value == 1 ? KuroGame.Punish : KuroGame.Waves);
    }

    private bool _initializingGame;
    private bool _applyingGlobalGameSwitch;

    public void SwitchGlobalGame(KuroGame game)
        => SwitchGlobalGameCore(game, allowDuringOperation: false);

    internal void OpenGameLauncher(KuroGame game)
    {
        if (!IsGameEnabled(game)) return;
        SwitchGlobalGame(game);
        if (_launcher.SelectedGlobalGame == game && CurrentPage != _launcher)
            NavigateToKey(NavigationKeys.Launcher);
    }

    private void SwitchGlobalGameCore(KuroGame game, bool allowDuringOperation)
    {
        if (EnsureAtLeastOneGameEnabled()) NotifyGameAvailabilityBindings();
        if (!IsGameEnabled(game))
        {
            // A stale command/message cannot select a disabled game. If the selected context
            // has already become unavailable, the availability handler will force the fallback.
            var current = _launcher.SelectedGlobalGame;
            if (IsGameEnabled(current))
                SelectedGameIndex = (int)current;
            else
                SwitchGlobalGameCore(IsGameEnabled(KuroGame.Waves) ? KuroGame.Waves : KuroGame.Punish,
                    allowDuringOperation: true);
            return;
        }
        var targetIndex = game == KuroGame.Punish ? 1 : 0;
        if (targetIndex == SelectedGameIndex && _launcher.SelectedGlobalGame == game) return;
        if (!allowDuringOperation && !_launcher.CanChangeGameNow)
        {
            SelectedGameIndex = _launcher.GameIndex;
            ShowToast(LanguageService.Get("Launcher.GameSwitch.Busy"));
            return;
        }
        var changed = SelectedGameIndex != targetIndex || _launcher.SelectedGlobalGame != game;
        _applyingGlobalGameSwitch = true;
        try { SelectedGameIndex = targetIndex; }
        finally { _applyingGlobalGameSwitch = false; }
        AppServices.Settings.Current.SelectedGame = targetIndex;
        AppServices.Settings.Save();
        if (changed) NavAvatarPath = "";
        ApplyGameToAllPages(game, initialActiveOnly: false);
        if (changed)
            System.Console.Error.WriteLine($"MCKURO-GAME switched -> {(game == KuroGame.Punish ? "Punish" : "Waves")}");
    }

    private bool IsGameEnabled(KuroGame game) => game switch
    {
        KuroGame.Waves => AppServices.Settings.Current.WavesGameEnabled,
        KuroGame.Punish => AppServices.Settings.Current.PunishGameEnabled,
        _ => false,
    };

    private void OnGameAvailabilityChanged(GameAvailabilitySnapshot availability)
    {
        var settings = AppServices.Settings.Current;
        // The settings page saves before sending. Do not apply a stale notification from a view
        // that no longer owns the current settings state.
        if (availability.WavesGameEnabled != settings.WavesGameEnabled
            || availability.PunishGameEnabled != settings.PunishGameEnabled)
            return;
        // Defensive runtime repair; the settings view model also refuses the last disable.
        EnsureAtLeastOneGameEnabled();
        NotifyGameAvailabilityBindings();

        var selected = _launcher.SelectedGlobalGame;
        if (IsGameEnabled(selected)) return;
        var next = IsGameEnabled(KuroGame.Waves) ? KuroGame.Waves : KuroGame.Punish;
        // Disabling the currently selected game is an explicit user action. It must leave
        // the disabled context even while that game's operation continues in its own runner.
        SwitchGlobalGameCore(next, allowDuringOperation: true);
    }

    private static bool EnsureAtLeastOneGameEnabled()
    {
        var settings = AppServices.Settings.Current;
        if (settings.WavesGameEnabled || settings.PunishGameEnabled) return false;
        settings.WavesGameEnabled = true;
        AppServices.Settings.Save();
        return true;
    }

    private void NotifyGameAvailabilityBindings()
    {
        OnPropertyChanged(nameof(IsWavesGameEnabled));
        OnPropertyChanged(nameof(IsPunishGameEnabled));
        OnPropertyChanged(nameof(AreBothGamesEnabled));
    }

    private void ApplyGameToAllPages(KuroGame game, bool initialActiveOnly)
    {
        _ = AppServices.Wallpaper.SelectGameAsync(game);
        AppServices.Wallpaper.RefreshEnabledGames();
        // 启动首次初始化：_launcher.InitializeGlobalGame 已静默同步标志，各页仅更新显示状态，
        // 后续 NavigateTo → OnNavigatedTo 再触发当前页加载；运行期切换则走 ApplyGlobalGame。
        if (initialActiveOnly) { ApplyGameToPagesOnly(game); return; }
        _launcher.ApplyGlobalGame(game);
        ApplyGameToPagesOnly(game);
    }

    private void ApplyGameToPagesOnly(KuroGame game)
    {
        var punish = game == KuroGame.Punish;
        foreach (var nav in NavigationItems)
        {
            if (nav.Key == NavigationKeys.Tower)
            {
                nav.SetGameTitle(
                    LanguageService.Format(punish ? "Nav.ChallengeExplore" : "Nav.Tower"),
                    LanguageService.Format(punish ? "Nav.ChallengeExplore.Short" : "Nav.Tower.Short"));
            }
            switch (nav.ViewModel)
            {
                case HomeViewModel home: home.ApplyGlobalGame((int)game); break;
                case SignViewModel sign: sign.ApplyGlobalGame(punish); break;
                case AccountViewModel account: account.ApplyGlobalGame(punish); break;
                case ActivityViewModel activity: activity.ApplyGlobalGame(punish); break;
                case PlayTimeViewModel playTime: playTime.ApplyGlobalGame(punish); break;
                case RolesViewModel roles: roles.ApplyGlobalGame(punish); break;
                case SettingsViewModel settings: settings.ApplyGlobalGame(game); break;
                case WikiViewModel wiki: wiki.ApplyGlobalGame(game); break;
                case TowerViewModel tower: tower.ApplyGlobalGame(punish); break;
            }
        }

        foreach (var (item, index) in _wavesOnlyPages)
        {
            if (punish)
            {
                if (SelectedNavigationItem == item) NavigateTo(_navByKey[NavigationKeys.Home]);
                NavigationItems.Remove(item);
            }
            else if (!NavigationItems.Contains(item))
                NavigationItems.Insert(index, item);
        }
    }

    /// <summary>悬浮提醒是否可见:有卡片且当前页不是设置页(设置页承载提醒开关配置,不叠加遮挡)。</summary>
    public bool IsReminderOverlayVisible => ReminderCards.Count > 0 && CurrentPage is not SettingsViewModel;

    /// <summary>每张悬浮提醒卡片对应的自动消失计时器(手动关闭或被挤掉时须立即 Stop 并移除)。</summary>
    private readonly Dictionary<ReminderCardItem, Avalonia.Threading.DispatcherTimer> _reminderTimers = [];

    /// <summary>订阅提醒通知器:弹出卡片并启动自动消失计时。</summary>
    private void HookReminders()
    {
        AppServices.Reminders.Raised += reminder => ShowReminderCard(new ReminderCardItem
        {
            Game = reminder.Game,
            Kind = reminder.Kind,
            Title = reminder.Title,
            Message = reminder.Message,
            NavKey = reminder.NavKey,
        });
    }

    private void ShowReminderCard(ReminderCardItem card)
    {
        while (ReminderCards.Count >= MaxReminderCards)
        {
            RemoveReminderCard(ReminderCards[0]);
        }
        card.DismissRequested += () => RemoveReminderCard(card);
        card.GoRequested += navKey =>
        {
            // 「前往」= 按卡片携带的页面 key 切页,再移除卡片。
            // 此前写成 `_ => RemoveReminderCard(card)`,navKey 被丢掉、页面不动,点了没有任何效果。
            RemoveReminderCard(card);
            if (!string.IsNullOrWhiteSpace(navKey))
            {
                if (!IsGameEnabled(card.Game)) return;
                if (SelectedGameIndex != (int)card.Game) SwitchGlobalGame(card.Game);
                if (SelectedGameIndex == (int)card.Game) NavigateToKey(navKey);
            }
        };
        ReminderCards.Add(card);
        OnPropertyChanged(nameof(IsReminderOverlayVisible));

        // 诊断:卡片入列(数据层可见)→ 实际渲染完成。用 DispatcherPriority.Render + 再等一帧
        // (Background 回调),区分"只是排进了渲染队列"与"这一帧真的画完了"。
        if (McKuro.Services.UiHeartbeat.Enabled)
        {
            var addedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            System.Console.Error.WriteLine($"MCKURO-NOTIF card_added kind={card.Kind} t={DateTime.Now:HH:mm:ss.fff}");
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var renderMs = System.Diagnostics.Stopwatch.GetElapsedTime(addedAt).TotalMilliseconds;
                System.Console.Error.WriteLine(
                    $"MCKURO-NOTIF card_render_queued kind={card.Kind} afterAdd={renderMs:F0}ms t={DateTime.Now:HH:mm:ss.fff}");
                // 渲染优先级回调之后的第一帧(Background 低于 Render,必然晚于本次渲染提交)
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    var paintMs = System.Diagnostics.Stopwatch.GetElapsedTime(addedAt).TotalMilliseconds;
                    System.Console.Error.WriteLine(
                        $"MCKURO-NOTIF card_painted kind={card.Kind} afterAdd={paintMs:F0}ms t={DateTime.Now:HH:mm:ss.fff}");
                }, Avalonia.Threading.DispatcherPriority.Background);
            }, Avalonia.Threading.DispatcherPriority.Render);
        }

        // 自动消失:每张卡片独立计时(UI 线程 DispatcherTimer;先到先移除)
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = ReminderCardLifetime };
        timer.Tick += (_, _) =>
        {
            RemoveReminderCard(card);
        };
        if (_reminderTimers.Remove(card, out var existing))
        {
            existing.Stop();
        }
        _reminderTimers[card] = timer;
        timer.Start();
    }

    private void RemoveReminderCard(ReminderCardItem card)
    {
        if (_reminderTimers.Remove(card, out var timer))
        {
            timer.Stop();
        }
        if (ReminderCards.Remove(card))
        {
            OnPropertyChanged(nameof(IsReminderOverlayVisible));
        }
    }

    /// <summary>发现新版本的询问弹窗(自动检查触发;AutoInstall 开启时不弹,直接升级)。</summary>
    [ObservableProperty]
    private bool _appUpdatePromptVisible;

    /// <summary>悬浮通知(Toast)当前文案;空 = 不显示。</summary>
    [ObservableProperty]
    private string _toastText = "";

    /// <summary>悬浮通知是否可见(有文案且未到 3 秒自动关闭)。</summary>
    public bool ToastVisible => !string.IsNullOrEmpty(ToastText);

    private CancellationTokenSource? _toastCts;

    private readonly SettingsViewModel _settings;
    private readonly Dictionary<string, NavigationItem> _navByKey;
    private readonly IMessenger _messenger;

    /// <summary>深塔/海墟页实例:页面可见性(自动刷新开关)与窗口激活刷新都要按它分发。</summary>
    private readonly TowerViewModel _tower;

    public MainWindowViewModel() : this(WeakReferenceMessenger.Default)
    {
    }

    public MainWindowViewModel(IMessenger messenger, KuroGame? startupGame = null)
    {
        _messenger = messenger;
        if (startupGame is { } game && IsGameEnabled(game))
        {
            AppServices.Settings.Current.SelectedGame = (int)game;
            AppServices.Settings.Save();
        }
        else startupGame = null;

        // 启动即用磁盘缓存头像占位。主页把头像落盘到 icon_cache/avatar,键 = <b>游戏角色 UID</b>
        // (头像属于角色:一个库街区账号可有多个角色,按账号缓存会在切角色时串头像 —— 见 HomeViewModel.ResolveAvatarAsync)。
        // 这里必须用同一个键,否则启动占位永远命中不了、离线时导航栏只能停在默认头像。
        // 旧版本曾按库街区 userId 落盘,故失败时再兜一次旧键,让升级用户的既有缓存仍可用。
        var navAvatar = AppServices.Settings.Current.SelectedGame == 1 ? null
            : CachedAvatarFor(AppServices.Settings.Current.RoleId) ?? CachedAvatarFor(AppServices.KuroAccounts.Current?.UserId);
        if (navAvatar is not null)
        {
            NavAvatarPath = navAvatar;
        }

        // 主页解析出新头像(下载落盘)后即时切换
        WeakReferenceMessenger.Default.Register<MainWindowViewModel, AvatarResolvedMessage>(this,
            static (recipient, message) => recipient.NavAvatarPath = message.Value);

        // 悬浮通知(兑换码复制成功等):主窗口统一展示,3 秒自动关闭
        WeakReferenceMessenger.Default.Register<MainWindowViewModel, ShowToastMessage>(this,
            static (recipient, message) => recipient.ShowToast(message.Value));

        // 悬浮提醒(签到/活动/登录/战歌同奏(周本)/活跃度):提醒通知器触发 → 右上角卡片(设置页外显示)
        HookReminders();

        // 诊断冒烟(McKuro_SMOKE_NOTIF=1):预置三类示例提醒供悬浮通知 UI 验证;不触碰网络
        if (Environment.GetEnvironmentVariable("McKuro_SMOKE_NOTIF") == "1")
        {
            SeedSmokeReminders();
        }

        var home = new HomeViewModel();
        var launcher = _launcher = new LauncherViewModel();
        var gacha = new GachaViewModel();
        var roles = new RolesViewModel(_messenger);
        var sign = new SignViewModel();
        var activity = new ActivityViewModel();
        var wiki = new WikiViewModel();
        var redeem = new RedemptionCodeViewModel();
        var playTime = new PlayTimeViewModel();
        var tower = new TowerViewModel();
        _tower = tower;
        var account = new AccountViewModel();
        var settings = _settings = new SettingsViewModel(_messenger);

        // 导航标题走 LanguageService(App 启动时已按设置加载语言;重启后切换生效)
        NavigationItems =
        [
            new NavigationItem { Title = LanguageService.Format("Nav.Home"),        Icon = Icon.Home,               Key = NavigationKeys.Home,      ViewModel = home },
            new NavigationItem { Title = LanguageService.Format("Nav.GameLauncher"), Icon = Icon.Play,               Key = NavigationKeys.Launcher, ViewModel = launcher },
            new NavigationItem { Title = LanguageService.Format("Nav.Gacha"),       Icon = Icon.Gauge,              Key = NavigationKeys.Gacha,    ViewModel = gacha },
            new NavigationItem { Title = LanguageService.Format("Nav.Roles"),       Icon = Icon.Person,             Key = NavigationKeys.Roles,    ViewModel = roles },
            new NavigationItem { Title = LanguageService.Format("Nav.Sign"),        Icon = Icon.CalendarCheckmark,  Key = NavigationKeys.Sign,     ViewModel = sign },
            new NavigationItem { Title = LanguageService.Format("Nav.Activity"),    Icon = Icon.CalendarStar,       Key = NavigationKeys.Activity, ViewModel = activity },
            new NavigationItem { Title = LanguageService.Format("Nav.Wiki"),        Icon = Icon.BookOpen,           Key = NavigationKeys.Wiki,     ViewModel = wiki },
            new NavigationItem { Title = LanguageService.Format("Nav.RedeemCodes"), Icon = Icon.TicketDiagonal,     Key = NavigationKeys.RedeemCodes, ViewModel = redeem },
            new NavigationItem { Title = LanguageService.Format("Nav.PlayTime"),    Icon = Icon.Timer,              Key = NavigationKeys.PlayTime,  ViewModel = playTime },
            new NavigationItem { Title = LanguageService.Format("Nav.Tower"),       Icon = Icon.BuildingSkyscraper, Key = NavigationKeys.Tower,     ViewModel = tower },
            new NavigationItem { Title = LanguageService.Format("Nav.Account"),     Icon = Icon.PersonCircle,       Key = NavigationKeys.Account,   ViewModel = account },
            new NavigationItem { Title = LanguageService.Format("Nav.Settings"),    Icon = Icon.Settings,           Key = NavigationKeys.Settings, ViewModel = settings },
        ];

        _navByKey = NavigationItems.ToDictionary(n => n.Key, StringComparer.Ordinal);
        _wavesOnlyPages = NavigationItems.Select((item, index) => (item, index))
            .Where(page => page.item.Key is NavigationKeys.Gacha or NavigationKeys.RedeemCodes).ToArray();

        // 初始页按设置选择:Home(主页,默认)/ Launcher(鸣潮启动页)
        var startKey = startupGame is not null || string.Equals(AppServices.Settings.Current.StartupPage, "Launcher", StringComparison.OrdinalIgnoreCase)
            ? NavigationKeys.Launcher
            : NavigationKeys.Home;
        _selectedNavigationItem = _navByKey.GetValueOrDefault(startKey) ?? NavigationItems[0];
        InitializeGlobalGameSwitching();
        NavigateTo(_selectedNavigationItem);

        _messenger.Register<MainWindowViewModel, NavigationRequestedMessage>(this, (recipient, message) =>
        {
            if (recipient._navByKey.TryGetValue(message.Value, out var nav))
            {
                recipient.NavigateTo(nav);
            }
        });

        // 启动自动检查应用更新(冒烟模式跳过,保持冒烟无网络副作用)
        if (AppServices.Settings.Current.AppUpdateAutoCheck
            && Environment.GetEnvironmentVariable("McKuro_SMOKE") != "1")
        {
            _ = AutoCheckAppUpdateAsync();
        }
    }

    /// <summary>启动延迟自动检查:发现新版按 AutoInstall 直接静默升级,或弹窗询问。</summary>
    private async Task AutoCheckAppUpdateAsync()
    {
        try
        {
            // 延迟让启动页视频/账号头像等先走,不抢带宽与 UI
            await Task.Delay(5000);
            // 走缓存通道:用户若在 5 分钟内手动点过检查,启动检查复用结果,不重复占用匿名 API 配额
            await _settings.CheckAppUpdateCachedAsync();
            Console.Error.WriteLine($"MCKURO-UPDATE auto: available={_settings.AppUpdateAvailable} autoInstall={AppServices.Settings.Current.AppUpdateAutoInstall} status={_settings.AppUpdateStatusText}");
            if (!_settings.AppUpdateAvailable)
            {
                return;
            }
            // 静默自动安装只在新版带 SHA-256 摘要时进行:无摘要的包无法校验(启用加速镜像时还来自第三方),
            // 此时退回"发现新版本,请确认"的弹窗,由用户决定是否安装。
            if (AppServices.Settings.Current.AppUpdateAutoInstall && _settings.PendingUpdateHasChecksum)
            {
                await _settings.AutoInstallAppUpdateAsync();
            }
            else
            {
                AppUpdatePromptVisible = true;
            }
        }
        catch (Exception)
        {
            // 自动检查失败静默(离线/限流等):设置页手动检查仍可用
        }
    }

    /// <summary>弹窗「立即更新」:隐藏弹窗并走完整自动链(下载→替换→重启)。</summary>
    [RelayCommand]
    private async Task UpdateNowAsync()
    {
        AppUpdatePromptVisible = false;
        await _settings.DownloadAppUpdateAsync();
    }

    /// <summary>弹窗「稍后再说」:本次启动不再提示(下次启动会再问)。</summary>
    [RelayCommand]
    private void UpdateLater() => AppUpdatePromptVisible = false;

    /// <summary>弹窗「跳过此版本」:持久跳过(该版本不再提示)。</summary>
    [RelayCommand]
    private void UpdateSkip()
    {
        _settings.SkipAppUpdateCommand.Execute(null);
        AppUpdatePromptVisible = false;
    }

    /// <summary>冒烟模式(McKuro_SMOKE_NOTIF=1)示例提醒:覆盖各类别不同图标配色的提醒供 UI 验证。</summary>
    private void SeedSmokeReminders()
    {
        var r = AppServices.Reminders;
        r.Raise("smoke:activity", NotificationKind.ActivityEnding,
            LanguageService.Format("Notif.ActivityTitle"),
            LanguageService.Format("Notif.ActivityMessage", "溯洄·角色唤取", "14小时", "09-26"), NavigationKeys.Activity);
        r.Raise("smoke:login", NotificationKind.AccountSession,
            LanguageService.Format("Notif.LoginKuroTitle"),
            LanguageService.Format("Notif.LoginSessionExpired", "登录已过期"), NavigationKeys.Account);
        r.Raise("smoke:liveness", NotificationKind.DailyLiveness,
            LanguageService.Format("Notif.LivenessTitle"),
            LanguageService.Format("Notif.LivenessMessage", 100), NavigationKeys.Home);
        // 深塔赛季临期(新增类别:图标/配色/进度文案一起看;页签定位也用冒烟一起验)
        r.Raise("smoke:tower", NotificationKind.TowerEnding,
            LanguageService.Format("Notif.TowerSlashTitle"),
            LanguageService.Format("Notif.TowerMessageWithProgress", "2 天 2 小时", 9000, 12000,
                LanguageService.Format("Notif.TowerUnitScore")),
            McKuro.Core.Services.Notification.TowerReminderPolicy.TowerNavKey(
                McKuro.Core.Services.Notification.TowerKind.Slash));
    }

    partial void OnSelectedNavigationItemChanged(NavigationItem? value)
    {
        // NavigateTo 自己会写 SelectedNavigationItem:那次变更不能再进 NavigateTo,
        // 否则代码触发的导航让每个页面的 OnNavigatedTo 执行两次(账号页会起两个重叠的会话校验)
        if (value is not null && !_navigating)
        {
            NavigateTo(value);
        }
    }

    /// <summary>NavigateTo 执行期间置位(防止经 SelectedNavigationItem 变更回调重入)。</summary>
    private bool _navigating;

    /// <summary>主窗口当前是否可见(最小化/托盘隐藏为 false,恢复为 true)。</summary>
    private bool _shellVisible = true;

    /// <summary>页面切换后重估悬浮提醒可见性(设置页不显示提醒卡片)。</summary>
    partial void OnCurrentPageChanged(ViewModelBase? value)
    {
        OnPropertyChanged(nameof(IsReminderOverlayVisible));
    }

    /// <summary>
    /// 主窗口重新激活(含从最小化/托盘恢复)时调用。
    /// <para>
    /// 用户打完一局切回 McKuro 是最典型的"数据该更新了"时刻;而游戏会话监控只认从本程序启动的游戏
    /// (见 <c>GameProcessMonitor.BeginLaunch</c>),从 Steam / 官方启动器开游戏时不会触发,
    /// 所以这条按窗口激活触发的刷新是必要的补充。
    /// </para>
    /// </summary>
    public void OnShellActivated()
    {
        if (!_shellVisible)
        {
            OnShellVisibilityChanged(true);
        }
        _tower?.OnShellActivated();
    }

    /// <summary>主窗口最小化/托盘隐藏或恢复(见 MainWindow 的 WindowState/IsVisible 变化)。</summary>
    public void OnShellVisibilityChanged(bool visible)
    {
        if (_shellVisible == visible)
        {
            return;
        }
        _shellVisible = visible;
        foreach (var nav in NavigationItems)
        {
            nav.ViewModel.SetShellVisible(visible);
        }
    }

    public void NavigateTo(NavigationItem item)
    {
        if (!NavigationItems.Contains(item))
        {
            if (SelectedNavigationItem != item) return;
            item = _navByKey[NavigationKeys.Home];
        }
        // 先同步各页当前全局游戏（不触发网络请求，页面随后 OnNavigatedTo 再按新游戏加载）。
        SyncPageGamesBeforeNavigation(item);
        CurrentPage?.SetPageActive(false);
        foreach (var nav in NavigationItems)
        {
            nav.IsSelected = ReferenceEquals(nav, item);
        }
        CurrentPage = item.ViewModel;
        _navigating = true;
        try
        {
            SelectedNavigationItem = item;
        }
        finally
        {
            _navigating = false;
        }
        CurrentPage?.SetShellVisible(_shellVisible);
        CurrentPage?.SetPageActive(true);
        // 页面切换留痕(诊断"某页数据不刷新/没触发重载"这类问题;stderr 非用户可见通道)
        System.Console.Error.WriteLine($"MCKURO-NAV -> {item.Key}");
        // 统一派发进页钩子(各页按需执行首次懒加载/状态同步/重拉)
        CurrentPage?.OnNavigatedTo();
    }

    private void SyncPageGamesBeforeNavigation(NavigationItem target)
    {
        var punish = AppServices.Settings.Current.SelectedGame == 1;
        if (ReferenceEquals(CurrentPage, target.ViewModel)) return;
        // 对离开页把游戏对齐到它即将展示的模式；活动/角色等在 SetPageActive(true) 或 OnNavigatedTo 内已有对齐逻辑，
        // 这里不重复触发加载，只确保非可见页不会残留另一游戏的内容。
        switch (target.ViewModel)
        {
            case HomeViewModel home: home.ApplyGlobalGame(punish ? 1 : 0); break;
            case AccountViewModel account: account.ApplyGlobalGame(punish); break;
            case PlayTimeViewModel pt: pt.ApplyGlobalGame(punish); break;
            case RolesViewModel roles: roles.ApplyGlobalGame(punish); break;
        }
    }

    /// <summary>
    /// 通过字符串 key 导航(供提醒卡片「前往」等消息接收)。
    /// <para>
    /// key 可带页内定位后缀(<c>Tower#1</c> = 塔页的终焉矩阵页签),后缀解析见
    /// <see cref="NavigationKeys.ParseTowerTab"/>:先按页面 key 切页,再让目标页定位到指定页签。
    /// </para>
    /// </summary>
    public void NavigateToKey(string key)
    {
        var (pageKey, tabIndex) = NavigationKeys.ParseTowerTab(key);
        if (!_navByKey.TryGetValue(pageKey, out var nav))
        {
            return;
        }
        NavigateTo(nav);
        // 切页后由页面自身应用页内定位(塔页:选中对应玩法页签)。
        // 必须放在 NavigateTo 之后:切页会触发 OnNavigatedTo 重载数据,先设页签会被随后的状态重置覆盖。
        if (tabIndex is { } tab && nav.ViewModel is TowerViewModel tower)
        {
            tower.ApplyTabIndex(tab);
        }
    }
}
