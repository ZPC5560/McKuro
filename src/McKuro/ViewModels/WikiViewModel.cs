using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Game;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.Wiki;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Launcher;
using McKuro.Core.Services.Wiki;
using McKuro.Services;

namespace McKuro.ViewModels;

    /// <summary>封面主图条目(启动器轮播优先,wiki banner 兜底);视频在原轮播控件内播放(直接视频=mpv,B站视频=内嵌播放器)。</summary>
public sealed class WikiBannerItem
{
    public required string Url { get; init; }
    public string Title { get; init; } = "";
    public string JumpUrl { get; init; } = "";
    public bool HasJump => !string.IsNullOrWhiteSpace(JumpUrl);

    /// <summary>跳转链接为B站视频时解析出的 BV 号(非空 = 在原控件内嵌B站播放器自动播放)。</summary>
    public string? Bvid { get; init; }
    public bool IsBiliVideo => !string.IsNullOrEmpty(Bvid);

    /// <summary>B站多 P 视频要播放的分 P 页码(0=第 1P)。英文界面下官方 PV 为
    /// 【中】【日】【英】【韩】多语言分P,自动选【英】分P 播放。</summary>
    public int BvPage { get; init; }

    /// <summary>跳转链接为 YouTube 视频时提取的视频 ID(国际服英文轮播的预告片;非空 = 内嵌 YouTube 播放器)。</summary>
    public string? YoutubeId { get; init; }
    public bool IsYoutubeVideo => !string.IsNullOrEmpty(YoutubeId);

    /// <summary>从 youtu.be 短链 / youtube.com watch|shorts 链接提取视频 ID;非 YouTube 链接返回 null。</summary>
    public static string? TryExtractYoutubeId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }
        var u = url.Trim();
        // youtu.be/{id}
        var m = System.Text.RegularExpressions.Regex.Match(u, @"youtu\.be/([A-Za-z0-9_-]{11})");
        if (m.Success)
        {
            return m.Groups[1].Value;
        }
        // youtube.com/watch?v={id} / /shorts/{id} / /embed/{id}
        m = System.Text.RegularExpressions.Regex.Match(u, @"youtube\.com/(?:watch\?v=|shorts/|embed/)([A-Za-z0-9_-]{11})");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>链接本身是直接视频文件(按扩展名识别,mp4/webm/mov/m3u8 等)→ mpv 原地播放。</summary>
    public bool IsVideo => WikiBannerItem.IsVideoUrl(Url);

    /// <summary>按扩展名判断是否视频文件链接。</summary>
    public static bool IsVideoUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }
        var path = url.Contains('?') ? url[..url.IndexOf('?')] : url;
        return path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".mov", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".avi", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>启动器公告组件(活动/公告/新闻)的条目(封面 + 标题 + 日期),点击跳转网页。</summary>
public sealed class LauncherNoticeItem
{
    public required string Title { get; init; }
    public required string TimeText { get; init; }
    public required string Url { get; init; }

    /// <summary>封面主图(从公告富文本 content 中提取的首张图片;无图时为空,显示占位)。</summary>
    public string CoverUrl { get; init; } = "";
}

/// <summary>库街区官方资讯卡片(封面 + 标题 + 日期),点击跳转帖子详情页。</summary>
public sealed class OfficialEventCard
{
    public required string Title { get; init; }
    public required string CoverUrl { get; init; }
    public required string DateText { get; init; }
    public required string Url { get; init; }
}

/// <summary>图鉴网页快捷入口。</summary>
public sealed record WikiLinkItem(string Name, string Url, string Description);

/// <summary>
/// 图鉴页(重新设计):
/// ① 封面主图轮播(官方启动器 slideshow 优先,wiki banner 兜底),点击跳转;
/// ② 库街区官方资讯卡片(资讯/公告/活动三页签,/forum/companyEvent/findEventList,免登录),
///    按游戏打开对应的库街区帖子;
/// ③ 启动器公告组件(活动/公告/新闻三页签,gamestarter information 接口,Haiyu 同源),点击跳转 jumpUrl。
/// </summary>
public sealed partial class WikiViewModel : ViewModelBase, IGamePage
{
    private KuroGame _selectedGame = KuroGame.Waves;
    private bool _pageActive;
    private int _gameContextGeneration;
    private readonly WikiClient _wiki;
    private readonly Func<KuroGame, GameServerType, Task<LauncherInfo?>> _launcherInfo;
    public bool IsPunishSelected => _selectedGame == KuroGame.Punish;

    /// <summary>主窗口游戏切换时刷新资讯页的数据上下文；具体请求在下次进入页面时执行。</summary>
    public void ApplyGlobalGame(KuroGame game)
    {
        if (_selectedGame == game) return;
        _selectedGame = game;
        ++_gameContextGeneration;
        _hasLoadedOnce = false;
        IsBusy = false;
        ClearContent();
        OnPropertyChanged(nameof(IsPunishSelected));
        OnPropertyChanged(nameof(WebLinks));
        if (_pageActive) _ = LoadInternalAsync();
    }

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _selectedKurobbsTab;

    [ObservableProperty]
    private int _selectedLauncherTab;

    /// <summary>封面主图轮播。</summary>
    public ObservableCollection<WikiBannerItem> Banners { get; } = [];

    /// <summary>当前轮播索引(视频覆盖层跟随当前项切换)。</summary>
    [ObservableProperty]
    private int _selectedBannerIndex;

    /// <summary>当前轮播项(无数据为 null)。</summary>
    public WikiBannerItem? CurrentBanner =>
        SelectedBannerIndex >= 0 && SelectedBannerIndex < Banners.Count ? Banners[SelectedBannerIndex] : null;

    /// <summary>当前项是直接视频文件(mp4 等)→ mpv 原地自动播放。</summary>
    public bool CurrentBannerIsDirectVideo => BannerVideoEnabled && CurrentBanner?.IsVideo == true;

    /// <summary>当前项是B站视频 → 原控件内嵌B站播放器自动播放。</summary>
    public bool CurrentBannerIsBili => BannerVideoEnabled && CurrentBanner?.IsBiliVideo == true;

    /// <summary>
    /// 当前项是网页内嵌视频(B站或 YouTube)→ WebView 播放器层显示。
    /// <para>
    /// 受 <see cref="BannerVideoEnabled"/> 控制:关闭后返回 false,轮播区只显示静态封面图,
    /// 既不创建 mpv 解码会话,也不创建 B站/YouTube 内嵌 WebView(那是一个独立的浏览器子进程,
    /// 单个播放器就常驻 150~400 MB)。
    /// </para>
    /// </summary>
    public bool CurrentBannerIsWebVideo =>
        BannerVideoEnabled && CurrentBanner is { IsBiliVideo: true } or { IsYoutubeVideo: true };

    /// <summary>
    /// 资讯页轮播视频总开关(设置项)。关闭后 <see cref="CurrentBannerIsDirectVideo"/> /
    /// <see cref="CurrentBannerIsBili"/> / <see cref="CurrentBannerIsWebVideo"/> 一律为 false,
    /// 两个播放器都不会被创建。
    /// </summary>
    [ObservableProperty]
    private bool _bannerVideoEnabled = true;

    partial void OnBannerVideoEnabledChanged(bool value) => RaiseCurrentBannerChanged();

    public string CurrentBannerTitle => CurrentBanner?.Title ?? "";
    public bool CurrentBannerHasTitle => CurrentBannerTitle.Length > 0;
    public string CurrentBannerJumpUrl => CurrentBanner?.JumpUrl ?? "";
    public bool CurrentBannerHasJump => CurrentBannerJumpUrl.Length > 0;

    private void RaiseCurrentBannerChanged()
    {
        OnPropertyChanged(nameof(CurrentBanner));
        OnPropertyChanged(nameof(CurrentBannerIsDirectVideo));
        OnPropertyChanged(nameof(CurrentBannerIsBili));
        OnPropertyChanged(nameof(CurrentBannerIsWebVideo));
        OnPropertyChanged(nameof(CurrentBannerTitle));
        OnPropertyChanged(nameof(CurrentBannerHasTitle));
        OnPropertyChanged(nameof(CurrentBannerJumpUrl));
        OnPropertyChanged(nameof(CurrentBannerHasJump));
    }

    partial void OnSelectedBannerIndexChanged(int value) => RaiseCurrentBannerChanged();

    /// <summary>库街区·资讯(eventType=2)。</summary>
    public ObservableCollection<OfficialEventCard> KurobbsNews { get; } = [];

    /// <summary>库街区·公告(eventType=3)。</summary>
    public ObservableCollection<OfficialEventCard> KurobbsAnnouncements { get; } = [];

    /// <summary>库街区·活动(eventType=1)。</summary>
    public ObservableCollection<OfficialEventCard> KurobbsActivities { get; } = [];

    /// <summary>启动器公告·活动。</summary>
    public ObservableCollection<LauncherNoticeItem> LauncherActivities { get; } = [];

    /// <summary>启动器公告·公告。</summary>
    public ObservableCollection<LauncherNoticeItem> LauncherNotices { get; } = [];

    /// <summary>启动器公告·新闻。</summary>
    public ObservableCollection<LauncherNoticeItem> LauncherNews { get; } = [];

    /// <summary>封面反查表(postId → 封面):来自 findEventList 全量,供启动器公告组件匹配封面。</summary>
    private readonly Dictionary<string, string> _coverByPostId = new();

    /// <summary>封面反查表(标题 → 封面,精确匹配兜底)。</summary>
    private readonly Dictionary<string, string> _coverByTitle = new();

    /// <summary>按所选游戏显示已知的官网与社区快捷入口。</summary>
    public IReadOnlyList<WikiLinkItem> WebLinks => IsPunishSelected
        ?
        [
            new(LanguageService.Get("Wiki.PunishOfficialName"), "https://pns.kurogame.com/", LanguageService.Get("Wiki.PunishOfficialDesc")),
            new(LanguageService.Get("Wiki.PunishCommunityName"), "https://www.kurobbs.com/pns/official", LanguageService.Get("Wiki.PunishCommunityDesc")),
        ]
        : LanguageService.Current == "en-US"
            ?
            [
                new(LanguageService.Format("Wiki.LinkGlobalNewsName"), "https://wutheringwaves.kurogames.com/en/main/news", LanguageService.Format("Wiki.LinkGlobalNewsDesc")),
                new(LanguageService.Format("Wiki.LinkXName"), "https://x.com/Wuthering_Waves", LanguageService.Format("Wiki.LinkXDesc")),
                new(LanguageService.Format("Wiki.LinkYtName"), "https://www.youtube.com/@WutheringWaves", LanguageService.Format("Wiki.LinkYtDesc")),
                new(LanguageService.Format("Wiki.LinkGlobalSiteName"), "https://wutheringwaves.kurogames.com/en/main", LanguageService.Format("Wiki.LinkGlobalSiteDesc")),
            ]
            :
            [
                new(LanguageService.Format("Wiki.LinkOfficialName"), "https://www.kurobbs.com/mc/official", LanguageService.Format("Wiki.LinkOfficialDesc")),
                new(LanguageService.Format("Wiki.LinkWikiName"), "https://wiki.kurobbs.com/mc/home", LanguageService.Format("Wiki.LinkWikiDesc")),
                new(LanguageService.Format("Wiki.LinkMapName"), "https://www.kurobbs.com/mc/map/", LanguageService.Format("Wiki.LinkMapDesc")),
                new("Gamekee Wiki", "https://www.gamekee.com/mc/", LanguageService.Format("Wiki.LinkGamekeeDesc")),
            ];

    public WikiViewModel() : this(AppServices.Wiki,
        (game, server) => AppServices.LauncherInfo.GetLauncherInfoAsync(game, server)) { }

    internal WikiViewModel(WikiClient wiki, Func<KuroGame, GameServerType, Task<LauncherInfo?>> launcherInfo)
    {
        _wiki = wiki;
        _launcherInfo = launcherInfo;
        _selectedGame = AppServices.Settings.Current.SelectedGame == 1 ? KuroGame.Punish : KuroGame.Waves;
        BannerVideoEnabled = AppServices.Settings.Current.WikiBannerVideoEnabled;
        // 设置页改开关后即时生效:关闭时两个播放器层立即隐藏,WebView 由视图随后回收
        WeakReferenceMessenger.Default.Register<WikiViewModel, WikiBannerVideoSettingsChangedMessage>(this,
            static (recipient, message) => recipient.BannerVideoEnabled = message.Value);
    }

    /// <summary>在默认浏览器中打开网页。</summary>
    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }
        // 横幅/公告链接来自远程数据:只放行 http/https,不把 file:、UNC、ms-msdt: 之类交给 shell
        if (!SafeUrl.TryOpen(url))
        {
            StatusText = LanguageService.Format("Status.OpenWebFailed");
        }
    }

    [RelayCommand]
    private Task LoadAsync() => LoadInternalAsync();

    private bool _hasLoadedOnce;

    /// <summary>
    /// 导航到资讯页时调用:渠道变了就重载。
    /// <para>
    /// 资讯/公告/轮播全部按渠道取内容,而本 VM 只在启动时构造一次。设置页换了区服后
    /// 若不重载,用户看到的是旧渠道的内容 —— 表现为"切了区服没反应"。
    /// </para>
    /// </summary>
    public override void OnNavigatedTo()
    {
        _pageActive = true;
        if (_hasLoadedOnce && ServerType == _lastLoadedServer && _selectedGame == _lastLoadedGame)
        {
            return;
        }
        _hasLoadedOnce = true;
        // 渠道变更必须重拉。_lastLoadedServer 由 LoadInternalAsync 在真正开始加载时记录:
        // 此前在这里提前记下,而加载中 LoadInternalAsync 直接 return,换区服会被误记为"已加载";
        // 加载中调用时由 LoadInternalAsync 结束后按最新渠道补跑一轮。
        _ = LoadInternalAsync();
    }

    public override void SetPageActive(bool active)
    {
        _pageActive = active;
    }

    /// <summary>上一次加载资讯内容时使用的渠道(用于导航时判断是否需要重载;构造时的首次加载同样记录)。</summary>
    private GameServerType _lastLoadedServer = GameServerType.Unknown;
    private KuroGame _lastLoadedGame = KuroGame.Waves;

    /// <summary>服务器渠道:与启动器页一致(设置优先,自动检测兜底)。判定收敛在 <see cref="GameServerResolver"/>。</summary>
    private GameServerType ServerType => IsPunishSelected
        ? AppServices.Settings.Current.ForGame(KuroGame.Punish).ServerType
        : GameServerResolver.Resolve(AppServices.Settings, AppServices.Paths);

    /// <summary>
    /// 清空上一款游戏的内容，包括选中索引仍为 0 时正在播放的视频。
    /// </summary>
    private void ClearContent()
    {
        StatusText = "";
        Banners.Clear();
        RaiseCurrentBannerChanged();
        KurobbsNews.Clear();
        KurobbsAnnouncements.Clear();
        KurobbsActivities.Clear();
        LauncherActivities.Clear();
        LauncherNotices.Clear();
        LauncherNews.Clear();
        _coverByPostId.Clear();
        _coverByTitle.Clear();
        SelectedBannerIndex = 0;
        SelectedKurobbsTab = 0;
        SelectedLauncherTab = 0;
    }

    private async Task LoadInternalAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        _hasLoadedOnce = true;
        var game = _lastLoadedGame = _selectedGame;
        var server = _lastLoadedServer = ServerType;
        var generation = _gameContextGeneration;
        ClearContent();
        try
        {
            var info = await _launcherInfo(game, server);
            if (generation != _gameContextGeneration) return;
            await LoadKurobbsEventsAsync(game, generation);
            if (generation != _gameContextGeneration) return;
            FillLauncherGuidance(info?.Guidance);
            await LoadBannersAsync(info, game, generation);
            if (generation != _gameContextGeneration) return;
            SelectedBannerIndex = 0;
            RaiseCurrentBannerChanged();
        }
        catch (Exception ex)
        {
            if (generation == _gameContextGeneration)
                StatusText = LanguageService.Format("Status.LoadFailedWith", ex.Message);
        }
        finally
        {
            if (generation == _gameContextGeneration)
            {
                IsBusy = false;
                if (_pageActive && ServerType != server) _ = LoadInternalAsync();
            }
        }
    }

    private async Task LoadBannersAsync(LauncherInfo? info, KuroGame game, int generation)
    {
        var slides = new List<SlideshowItem>();
        if (info?.Slideshow is { } items)
            slides.AddRange(items.Where(s => !string.IsNullOrWhiteSpace(s.Url)));
        if (slides.Count == 0)
        {
            var home = await _wiki.GetHomePageAsync(game == KuroGame.Punish ? WikiType.Punish : WikiType.Waves);
            if (generation != _gameContextGeneration) return;
            foreach (var banner in home?.Data?.ContentJson?.Banner ?? [])
            {
                if (!string.IsNullOrWhiteSpace(banner.Url))
                    slides.Add(new() { Url = banner.Url, CarouselNotes = banner.Title ?? "", JumpUrl = banner.LinkConfig?.LinkUrl ?? "" });
            }
        }
        if (game == KuroGame.Punish && ServerType is GameServerType.Official or GameServerType.Bilibili)
        {
            var video = slides.FindIndex(s => WikiBannerItem.IsVideoUrl(s.Url) || BiliVideoHelper.IsBiliVideoUrl(s.JumpUrl)
                || WikiBannerItem.TryExtractYoutubeId(s.JumpUrl) is not null);
            if (video < 0)
            {
                var pinned = await _wiki.GetPunishPinnedVideoAsync();
                if (generation != _gameContextGeneration) return;
                if (pinned is not null) slides.Insert(0, pinned);
            }
            else if (video > 0)
            {
                var first = slides[video];
                slides.RemoveAt(video);
                slides.Insert(0, first);
            }
        }

        if (slides.Count > 0)
        {
            // 并行解析B站视频链接(含 b23.tv 短链重定向)→ BV 号;YouTube 链接(国际服英文轮播)直接提取 ID,无需网络解析
            var bvids = new string?[slides.Count];
            await Task.WhenAll(slides.Select(async (slide, i) =>
            {
                if (WikiBannerItem.TryExtractYoutubeId(slide.JumpUrl) is not null
                    || !BiliVideoHelper.IsBiliVideoUrl(slide.JumpUrl))
                {
                    return;
                }
                try
                {
                    bvids[i] = await BiliVideoHelper.ResolveBvIdAsync(slide.JumpUrl, AppServices.Http);
                }
                catch (Exception)
                {
                    // 解析失败:该轮播项按普通图片展示
                }
            }));
            // 英文界面:官方 PV 是【中】【日】【英】【韩】多语言分P,查询分P列表取【英】所在页码
            var bvPages = new int[slides.Count];
            if (LanguageService.Current == "en-US")
            {
                await Task.WhenAll(slides.Select(async (slide, i) =>
                {
                    var bv = bvids[i];
                    if (!string.IsNullOrEmpty(bv))
                    {
                        bvPages[i] = await FindEnglishPageAsync(bv);
                    }
                }));
            }
            if (generation != _gameContextGeneration) return;
            for (var i = 0; i < slides.Count; i++)
            {
                Banners.Add(new WikiBannerItem
                {
                    Url = slides[i].Url,
                    Title = slides[i].CarouselNotes ?? "",
                    JumpUrl = slides[i].JumpUrl ?? "",
                    Bvid = bvids[i],
                    BvPage = bvPages[i],
                    YoutubeId = WikiBannerItem.TryExtractYoutubeId(slides[i].JumpUrl),
                });
            }
        }
    }

    /// <summary>
    /// 查询 B站分P列表,返回标题含【英】/English 的分P页码(官方多语言 PV 的英文版所在 P);
    /// 无多语言分P或查询失败返回 0(播放第 1P)。
    /// </summary>
    private static async Task<int> FindEnglishPageAsync(string bvid)
    {
        try
        {
            var url = "https://api.bilibili.com/x/player/pagelist?bvid=" + Uri.EscapeDataString(bvid);
            var resp = await AppServices.Http.GetStringAsync(url).ConfigureAwait(false);
            using var doc = System.Text.Json.JsonDocument.Parse(resp);
            if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    var title = el.TryGetProperty("part", out var pt) ? pt.GetString() ?? "" : "";
                    var page = el.TryGetProperty("page", out var pg) && pg.TryGetInt32(out var n) ? n : 0;
                    if (page > 0 && (title.Contains("【英】", StringComparison.Ordinal)
                                     || title.Contains("English", StringComparison.OrdinalIgnoreCase)))
                    {
                        return page;
                    }
                }
            }
        }
        catch (Exception)
        {
            // 查询失败:回退第 1P
        }
        return 0;
    }

    private async Task LoadKurobbsEventsAsync(KuroGame game, int generation)
    {
        var gameId = (int)(game == KuroGame.Punish ? KuroGameType.Punish : KuroGameType.Waves);
        var community = game == KuroGame.Punish ? "pns" : "mc";
        var newsTask = _wiki.GetOfficialEventsAsync(eventType: 2, gameId, pageSize: 50);
        var annTask = _wiki.GetOfficialEventsAsync(eventType: 3, gameId, pageSize: 50);
        var actTask = _wiki.GetOfficialEventsAsync(eventType: 1, gameId, pageSize: 50);
        // 不能 ConfigureAwait(false):之后要在 UI 线程填充绑定的 ObservableCollection。
        // (对已完成任务的 await xTask.ConfigureAwait(true) 会同步继续,切不回 UI 线程。)
        await Task.WhenAll(newsTask, annTask, actTask);
        if (generation != _gameContextGeneration) return;

        void Fill(ObservableCollection<OfficialEventCard> target, List<OfficialEventItem>? items)
        {
            foreach (var item in (items ?? []).Take(12))
            {
                if (string.IsNullOrWhiteSpace(item.PostTitle) || string.IsNullOrWhiteSpace(item.PostId))
                {
                    continue;
                }
                target.Add(new OfficialEventCard
                {
                    Title = item.PostTitle!.Trim(),
                    CoverUrl = item.CoverUrl ?? "",
                    DateText = FormatDate(item.ShelveTime),
                    Url = $"https://www.kurobbs.com/{community}/post/{item.PostId}",
                });
            }
        }

        void IndexCover(List<OfficialEventItem>? items)
        {
            foreach (var item in items ?? [])
            {
                if (string.IsNullOrWhiteSpace(item.CoverUrl))
                {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(item.PostTitle))
                {
                    _coverByTitle[item.PostTitle.Trim()] = item.CoverUrl!;
                }
                if (!string.IsNullOrWhiteSpace(item.PostId))
                {
                    _coverByPostId[item.PostId] = item.CoverUrl!;
                }
            }
        }

        // 任务均已完成,这里只是取结果(仍在 UI 线程上,随后填充 ObservableCollection)
        var news = await newsTask;
        var anns = await annTask;
        var acts = await actTask;
        IndexCover(news);
        IndexCover(anns);
        IndexCover(acts);
        Fill(KurobbsNews, news);
        Fill(KurobbsAnnouncements, anns);
        Fill(KurobbsActivities, acts);
        SelectedKurobbsTab = KurobbsNews.Count > 0 ? 0 : KurobbsAnnouncements.Count > 0 ? 1 : 2;
        if (news is null || anns is null || acts is null)
            StatusText = LanguageService.Get("Wiki.PartialLoadFailed");
    }

    private void FillLauncherGuidance(Guidance? guidance)
    {
        if (guidance is null) return;

        void Fill(ObservableCollection<LauncherNoticeItem> target, AnnouncementGroup? group)
        {
            foreach (var item in group?.Contents ?? [])
            {
                var title = StripHtml(item.Content);
                if (string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }
                // 封面:优先按 jumpUrl 的 postId 反查库街区官方资讯,其次按标题精确匹配,最后回退 content 首图
                var postId = ExtractPostId(item.JumpUrl);
                var cover = postId.Length > 0 && _coverByPostId.TryGetValue(postId, out var c1)
                    ? c1
                    : _coverByTitle.TryGetValue(title, out var c2)
                        ? c2
                        : ExtractFirstImage(item.Content);
                target.Add(new LauncherNoticeItem
                {
                    Title = title,
                    TimeText = item.Time ?? "",
                    Url = item.JumpUrl ?? "",
                    CoverUrl = cover,
                });
            }
        }

        Fill(LauncherActivities, guidance.Activity);
        Fill(LauncherNotices, guidance.Notice);
        Fill(LauncherNews, guidance.News);
        // 默认选中第一个非空标签:英文源(国际服)活动分组可能为空(functionSwitch=0),
        // 停在空标签上左侧信息栏看起来像"没加载出来"
        SelectedLauncherTab =
            LauncherActivities.Count > 0 ? 0
            : LauncherNotices.Count > 0 ? 1
            : LauncherNews.Count > 0 ? 2
            : 0;
    }

    /// <summary>Unix 毫秒 → "yyyy-MM-dd"。</summary>
    private static string FormatDate(long shelveTimeMs)
    {
        if (shelveTimeMs <= 0)
        {
            return "";
        }
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(shelveTimeMs).LocalDateTime.ToString("yyyy-MM-dd");
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>提取帖子 URL 中的 postId(https://www.kurobbs.com/mc/post/{id})。</summary>
    private static string ExtractPostId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return "";
        }
        var m = PostIdRegex().Match(url);
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>提取公告富文本 content 中的首张图片(http 绝对地址才采用,否则回退占位图)。</summary>
    private static string ExtractFirstImage(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }
        var m = FirstImgSrcRegex().Match(html);
        var url = m.Success ? m.Groups[1].Value.Trim() : "";
        return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? url
            : "";
    }

    /// <summary>剥离 HTML 标签、解码实体并压缩空白,超长截断(公告 content 可能是富文本)。</summary>
    private static string StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }
        if (html.Contains('<'))
        {
            html = HtmlTagRegex().Replace(html, " ");
        }
        var text = WebUtility.HtmlDecode(html);
        text = WhitespaceRegex().Replace(text, " ").Trim();
        return text.Length > 60 ? text[..60] + "…" : text;
    }

    // 字面量正则统一源生成:AOT 下真预编译,免运行时缓存字典查找(公告列表每次加载逐条求值)。
    [System.Text.RegularExpressions.GeneratedRegex(@"mc/post/(\d+)")]
    private static partial System.Text.RegularExpressions.Regex PostIdRegex();

    [System.Text.RegularExpressions.GeneratedRegex("<img[^>]+?src=[\"']([^\"']+)[\"']", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex FirstImgSrcRegex();

    [System.Text.RegularExpressions.GeneratedRegex("<[^>]+>")]
    private static partial System.Text.RegularExpressions.Regex HtmlTagRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+")]
    private static partial System.Text.RegularExpressions.Regex WhitespaceRegex();
}
