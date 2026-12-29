using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using McKuro.Controls;
using McKuro.Services;
using McKuro.ViewModels;

namespace McKuro.Views;

/// <summary>
/// 资讯页:B站视频的内嵌播放器实例由本代码后置按平台注入(WkWebView/WebView2),
/// 仅当前轮播项为B站视频时创建;直接视频文件由 XAML 中的 VideoBackgroundControl 播放。
/// 轮播区高度不按视频比例走,而是反向跟随左侧游戏公告卡的自然高度(左右对齐,
/// 下方内容随公告卡高度自动上移/下移)。
/// </summary>
public partial class WikiView : UserControl
{
    /// <summary>当前已注入的B站内嵌播放器对应的 BV 号(切换视频项时重建 WebView)。</summary>
    private string? _embedSessionKey;

    /// <summary>当前注入的 WebView2 实例(换视频项/离开时需 CloseWebView 回收)。</summary>
    private WebView2Control? _biliWebView2;

    /// <summary>B站播放器静音注入定时器(页面加载有先后,分多次注入)。</summary>
    private DispatcherTimer? _biliMuteTimer;

    /// <summary>当前直接视频的显示比例(w/h,分辨率解析后记录)。</summary>
    private double? _videoAspect;

    /// <summary>挂起监听的宿主窗口(最小化/隐藏到托盘时回收内嵌播放器)。</summary>
    private Window? _watchedWindow;

    /// <summary>
    /// 本 View 当前是否挂在视觉树上。
    /// <para>
    /// 用于阻止「未挂载时注入内嵌播放器」:ViewModel 是单例,切走页面后它仍会抛
    /// <c>PropertyChanged</c>,若不加这道闸,会在一个已离开视觉树的 View 里新建
    /// WebView2 —— 那次的 <c>CloseWebView</c> 已经错过,等于又漏一个被 GCHandle 钉住的实例。
    /// </para>
    /// </summary>
    private bool _isAttachedToVisualTree;

    /// <summary>
    /// 内嵌播放器是否处于挂起:窗口最小化/隐藏或游戏会话进行中(与 VideoBackgroundControl 同一挂起规则)。
    /// 挂起时直接回收 WebView(B站/YouTube 页面在 iframe 里,无法可靠地从外部暂停),恢复时重建。
    /// </summary>
    private bool _embedSuspended;

    /// <summary>静音脚本:把当前页面内 video/audio 静音(幂等,单次执行,不持续干预);
    /// 由注入定时器分多次调用以覆盖播放器延迟创建 video 元素的时序,
    /// 注入结束后用户可通过播放器音量控制手动恢复声音。</summary>
    private const string BiliMuteScript =
        "(function(){var els=document.querySelectorAll('video,audio');" +
        "for(var i=0;i<els.length;i++){try{els[i].muted=true;els[i].volume=0;}catch(e){}}})()";

    public WikiView()
    {
        InitializeComponent();

        // 视频区按比例自适应:分辨率解析后高度 = 宽度/显示比例(剩余空间由官方资讯区填满)
        BannerVideo.VideoAspectRatioResolved += OnVideoAspectRatioResolved;
        BannerHost.SizeChanged += OnBannerHostSizeChanged;

        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += (_, _) =>
        {
            _isAttachedToVisualTree = false;
            UnhookViewModel();
            UnhookSuspendSources();
            // 必须回收内嵌播放器:WebView2Control 用 GCHandle.Alloc(this) 强引用保活自身
            // (原生 WndProc/回调链路要引用控件),只有 CloseWebView→Teardown 才释放那个句柄。
            // 不关的话,每次进资讯页新建的 WebView2 都被 GCHandle 钉住,原生窗口与浏览器
            // 进程资源一起泄漏(切页内存持续涨的第二个来源)。
            ReleaseEmbedPlayer(resetSession: true);
        };
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _isAttachedToVisualTree = true;
        UnhookSuspendSources();
        // 挂起源①:宿主窗口最小化/隐藏(托盘);挂起源②:游戏会话进行中
        _watchedWindow = TopLevel.GetTopLevel(this) as Window;
        if (_watchedWindow is not null)
        {
            _watchedWindow.PropertyChanged += OnWatchedWindowPropertyChanged;
        }
        AppServices.GameMonitor.StateChanged += OnGameStateChanged;
        AppServices.PunishMonitor.StateChanged += OnGameStateChanged;
        UpdateEmbedSuspendState();
        // 挂载后补一次覆盖层维护:DataContext 通常在 attach 之前就已设置,而那时
        // UpdateVideoOverlay 因「未挂载不注入」的闸门直接返回了 —— 不补这一句,
        // 首次进入资讯页就不会有内嵌播放器。
        UpdateVideoOverlay();
    }

    private void UnhookSuspendSources()
    {
        if (_watchedWindow is not null)
        {
            _watchedWindow.PropertyChanged -= OnWatchedWindowPropertyChanged;
            _watchedWindow = null;
        }
        AppServices.GameMonitor.StateChanged -= OnGameStateChanged;
        AppServices.PunishMonitor.StateChanged -= OnGameStateChanged;
    }

    private void OnWatchedWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == IsVisibleProperty)
        {
            UpdateEmbedSuspendState();
        }
    }

    private void OnGameStateChanged(GameSessionState state) => UpdateEmbedSuspendState();

    /// <summary>挂起状态变化时刷新覆盖层:挂起 → 回收内嵌播放器;恢复 → 按当前轮播项重建。</summary>
    private void UpdateEmbedSuspendState()
    {
        var suspended = _watchedWindow?.WindowState == WindowState.Minimized
            || _watchedWindow is { IsVisible: false }
            || AppServices.IsGameSessionActive;
        if (suspended == _embedSuspended)
        {
            return;
        }
        _embedSuspended = suspended;
        UpdateVideoOverlay();
    }

    /// <summary>当前已挂钩的 WikiViewModel(用于成对解绑,避免匿名 lambda 无法 -=)。</summary>
    private WikiViewModel? _hookedVm;

    /// <summary>
    /// DataContext 换了就重挂:先解旧的再挂新的。
    /// <para>
    /// <b>为什么要这么写:</b>WikiViewModel 是长生命周期单例,而 WikiView 会随导航反复重建。
    /// 原来用匿名 lambda 订阅 <c>vm.PropertyChanged</c>,既无法解绑、又会随每次进入页面
    /// 多挂一份,视图被 ViewModel 的委托链一直钉着(与 Haiyu 1.4.6 修的 WebView2 匿名事件泄漏同类)。
    /// 改成具名方法 + 字段持有后,可以精确地 -= 掉。
    /// </para>
    /// </summary>
    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        UnhookViewModel();
        if (DataContext is WikiViewModel vm)
        {
            _hookedVm = vm;
            vm.PropertyChanged += OnWikiVmPropertyChanged;
        }
        UpdateVideoOverlay();
    }

    private void OnWikiVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WikiViewModel.CurrentBannerIsDirectVideo)
            or nameof(WikiViewModel.CurrentBannerIsBili)
            or nameof(WikiViewModel.CurrentBannerIsWebVideo)
            or nameof(WikiViewModel.CurrentBanner))
        {
            UpdateVideoOverlay();
            UpdateBannerHeight();
        }
    }

    private void UnhookViewModel()
    {
        if (_hookedVm is not null)
        {
            _hookedVm.PropertyChanged -= OnWikiVmPropertyChanged;
            _hookedVm = null;
        }
    }

    private void OnVideoAspectRatioResolved(double width, double height)
    {
        _videoAspect = height > 0 ? width / height : null;
        UpdateBannerHeight();
    }

    private void OnBannerHostSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateBannerHeight();

    /// <summary>视频区高度:直接视频按显示比例、B站/YouTube 网页嵌入按 16:9、图片保持默认 220;
    /// 右列总高跟随左列(整体高度绑定),官方资讯区填满视频以下剩余空间。</summary>
    private void UpdateBannerHeight()
    {
        var vm = DataContext as WikiViewModel;
        double? aspect = vm?.CurrentBannerIsDirectVideo == true ? _videoAspect
            : vm?.CurrentBannerIsWebVideo == true ? 16.0 / 9.0
            : null;
        if (aspect is null or <= 0 || BannerHost.Bounds.Width <= 0)
        {
            return;
        }
        BannerHost.Height = Math.Clamp(BannerHost.Bounds.Width / aspect.Value, 160, 640);
    }

    /// <summary>
    /// 回收当前内嵌播放器:停静音注入、关掉 WebView2、清空宿主内容。
    /// <para>
    /// <b>为什么必须显式关 WebView2</b>:<see cref="WebView2Control"/> 用
    /// <c>GCHandle.Alloc(this)</c> 强引用保活自身(原生 WndProc 与回调链路要引用控件),
    /// 那个句柄只在 <c>Teardown()</c> 里释放。若不在离开页面时 <c>CloseWebView()</c>,
    /// 每进一次资讯页新建的 WebView2 都被 GCHandle 钉住 —— 原生子窗口与浏览器进程资源
    /// 一起泄漏(切页内存持续上涨的第二个来源)。
    /// <para/>
    /// <c>WkWebViewControl</c>(macOS)不需要显式处理:Avalonia 会在控件离开视觉树时
    /// 自动调用 <c>DestroyNativeControlCore</c> 释放原生对象。
    /// </para>
    /// </summary>
    /// <param name="resetSession">
    /// 是否同时清掉会话键。
    /// <para>
    /// <c>true</c>(离开页面):要清 —— 否则重新挂载时「会话键没变」会跳过重建,
    /// 而播放器已被回收,页面就没有内嵌播放器了。
    /// <para/>
    /// <c>false</c>(切换轮播项):不清 —— 会话键变化本身就会触发重建;
    /// 这里若置空,「会话键变化才重建」的判断会恒成立,导致每次刷新都拆了重建
    /// (反复创建原生窗口,反而更耗资源)。
    /// </para>
    /// </param>
    private void ReleaseEmbedPlayer(bool resetSession = false)
    {
        _biliMuteTimer?.Stop();
        _biliMuteTimer = null;

        var webView = BiliEmbedHost.Content as WebView2Control ?? _biliWebView2;
        webView?.CloseWebView();

        BiliEmbedHost.Content = null;
        _biliWebView2 = null;

        if (resetSession)
        {
            _embedSessionKey = null;
        }
    }

    /// <summary>按当前轮播项维护视频覆盖层:直接视频交给 XAML 控件;B站/YouTube 视频注入平台 WebView。
    /// B站为中文轮播预告;YouTube 为国际服英文轮播预告(界面语言 en-US 的数据源)。</summary>
    private void UpdateVideoOverlay()
    {
        // 未挂载时不得注入播放器:WikiViewModel 是单例,用户切走后它仍会抛 PropertyChanged
        // → 这里会在一个已经离开视觉树的 View 里新建 WebView2,而那次的 CloseWebView
        // 已经错过(detach 时已回收过一次)→ 又是一个没人关的 WebView2,被 GCHandle 钉住。
        if (!_isAttachedToVisualTree)
        {
            return;
        }

        var vm = DataContext as WikiViewModel;
        // 挂起期间(最小化/托盘/游戏中)不保留内嵌播放器,避免后台继续解码
        var banner = !_embedSuspended && vm?.CurrentBannerIsWebVideo == true ? vm.CurrentBanner : null;
        // 会话键:B站用 BV 号,YouTube 用视频 ID(前缀区分来源)
        string? sessionKey = banner switch
        {
            { IsYoutubeVideo: true } => "yt:" + banner.YoutubeId,
            { IsBiliVideo: true } => "bili:" + banner.Bvid,
            _ => null,
        };

        // 离开网页视频项(或会话键变化):回收旧 WebView,停止静音注入
        if (sessionKey is null || sessionKey != _embedSessionKey)
        {
            // 会话键为 null(当前不是网页视频)时一并清掉会话键:否则 _embedSessionKey 仍留着
            // 旧视频的键,下次切回该视频时会因「键没变」跳过重建,播放器却是空的。
            // 会话键非 null 的变化则不用清 —— 紧接着下面的分支就会按新键重建。
            ReleaseEmbedPlayer(resetSession: sessionKey is null);
        }
        if (sessionKey is not null && sessionKey != _embedSessionKey)
        {
            var isYoutube = sessionKey.StartsWith("yt:", StringComparison.Ordinal);
            // B站多语言 PV(【中】【日】【英】【韩】分P):英文界面带 p= 参数播英文分P
            var pageParam = banner is { BvPage: > 0 } ? $"&p={banner.BvPage}" : "";
            var playerUrl = isYoutube
                ? $"https://www.youtube-nocookie.com/embed/{Uri.EscapeDataString(sessionKey[3..])}?autoplay=1&mute=1&loop=1&playlist={Uri.EscapeDataString(sessionKey[3..])}&rel=0"
                : $"https://player.bilibili.com/player.html?bvid={Uri.EscapeDataString(sessionKey[5..])}&autoplay=1&danmaku=0&mute=1{pageParam}";
            if (WkWebViewControl.IsSupported)
            {
                if (isYoutube)
                {
                    // YouTube embed 页被 WKWebView 顶层直接加载会报"配置错误 153"(缺来源上下文),
                    // 包一层 iframe 且 baseURL 指向 https 来源即可正常播放
                    BiliEmbedHost.Content = new WkWebViewControl
                    {
                        Html = BuildYoutubeIframeHtml(playerUrl),
                        HtmlBaseUrl = "https://example.com",
                    };
                }
                else
                {
                    BiliEmbedHost.Content = new WkWebViewControl { Url = playerUrl };
                }
            }
            else if (WebView2Control.IsSupported)
            {
                _biliWebView2 = new WebView2Control { Url = playerUrl };
                BiliEmbedHost.Content = _biliWebView2;
            }
            // YouTube 播放器原生支持 mute=1 URL 参数,无需 JS 注入;
            // B站播放器不支持可靠的 URL 静音参数:页面加载后分多次注入 JS 静音
            // (脚本自身 MutationObserver + 定时器持续保持静音,一次成功注入即长期有效)
            if (banner?.IsBiliVideo == true)
            {
                StartBiliMuteInjection();
            }
        }
        _embedSessionKey = sessionKey;
    }

    /// <summary>YouTube embed 的 iframe 包装页(满铺、无边距;autoplay+mute 参数由 embed URL 携带)。</summary>
    private static string BuildYoutubeIframeHtml(string embedUrl)
        => $$"""<!DOCTYPE html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>html,body{margin:0;padding:0;height:100%;background:#000;overflow:hidden}iframe{position:absolute;inset:0;width:100%;height:100%;border:0}</style></head><body><iframe src="{{embedUrl}}" allow="autoplay; encrypted-media; picture-in-picture" allowfullscreen></iframe></body></html>""";

    /// <summary>启动B站播放器静音注入:2/4/6/8/10 秒各一次,覆盖页面加载与播放器延迟创建 video 元素的时序;
    /// 注入窗口结束后不再干预 —— 用户可通过播放器自带音量控制手动恢复声音。</summary>
    private void StartBiliMuteInjection()
    {
        _biliMuteTimer?.Stop();
        var attempts = 0;
        _biliMuteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _biliMuteTimer.Tick += (_, _) =>
        {
            attempts++;
            if (attempts >= 5)
            {
                _biliMuteTimer?.Stop();
            }
            switch (BiliEmbedHost.Content)
            {
                case WkWebViewControl wk:
                    wk.EvaluateJavaScript(BiliMuteScript);
                    break;
                case WebView2Control wv2:
                    wv2.EvaluateJavaScript(BiliMuteScript);
                    break;
            }
        };
        _biliMuteTimer.Start();
    }
}
