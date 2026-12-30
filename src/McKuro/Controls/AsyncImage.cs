using System.IO;
using System.Net.Http;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;

namespace McKuro.Controls;

/// <summary>
/// 异步加载网络图片的 <see cref="Avalonia.Controls.Image"/>(AOT 安全,带进程内 LRU 字节上限缓存)。
/// 设置 <see cref="ImageUrl"/> 后自动下载并在解码完成后显示;失败或空 URL 时保持空白。
/// <para>
/// 缓存上限 <b>128 张图 / 64 MB</b>(可在启动期通过 <see cref="ConfigureCache"/> 调整),
/// 超出时按 LRU 淘汰。
/// </para>
/// <para>
/// <b>为什么是 64 MB 而不是 128 MB</b>:这份缓存的每一项都是<b>解码后的 BGRA 位图</b>,
/// 常驻进程私有内存,不会因为切页而回落 —— 实测它是「专用工作集」里除了视频之外最大的一块。
/// 12 个页面 VM 全常驻,用户来回切几轮就能把 128 MB 填满;而真正省下的重解码成本很小
/// (图片走磁盘/HTTP 缓存,重解码一张 1080p 立绘约 10~20 ms,且本就发生在后台线程)。
/// 用一半预算换一半常驻内存是明确划算的。
/// </para>
/// </summary>
public sealed class AsyncImage : Avalonia.Controls.Image
{
    /// <summary>默认缓存条数上限。</summary>
    public const int DefaultMaxEntries = 128;

    /// <summary>默认缓存字节上限(64 MB,按 BGRA8888 像素估算)。</summary>
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    /// <summary>
    /// 惰性创建:首次下载图片时才探测系统代理(避免静态初始化早于 App 启动、也不在类型加载时跑 scutil)。
    /// </summary>
    private static readonly Lazy<HttpClient> LazyHttp = new(CreateClient);

    private static HttpClient Http => LazyHttp.Value;

    /// <summary>单张图片下载上限(防异常/恶意响应撑爆内存;角色立绘/横幅远小于此)。</summary>
    internal const long MaxImageBytes = 20L * 1024 * 1024;

    /// <summary>并发下载上限,防止角色列表/详情大量图片同时下载造成卡顿(WutheringWavesTool 用本地缓冲 + 虚拟化)。</summary>
    private static readonly SemaphoreSlim DownloadGate = new(initialCount: 6, maxCount: 6);

    /// <summary>
    /// 全局 LRU 缓存(默认 128 项 / 64 MB)。可通过 <see cref="ConfigureCache"/> 替换上限。
    /// 内部使用 <see cref="ImageBitmapLruCache"/>,线程安全。
    /// </summary>
    public static ImageBitmapLruCache Cache { get; private set; } = new(DefaultMaxEntries, DefaultMaxBytes);

    /// <summary>在启动期调整全局缓存上限;运行时改不影响已加载的位图。</summary>
    public static void ConfigureCache(int maxEntries, long maxBytes)
        => Cache = new ImageBitmapLruCache(maxEntries, maxBytes);

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        // 系统代理:macOS 上 HttpClient.DefaultProxy 不读系统代理,与 AppServices 的共享客户端一样显式注入
        if (McKuro.Core.Services.Infrastructure.SystemProxyDetector.Detect() is { } proxy)
        {
            handler.Proxy = proxy;
        }
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("McKuro-launcher/1.0");
        return client;
    }

    public static readonly StyledProperty<string> ImageUrlProperty =
        AvaloniaProperty.Register<AsyncImage, string>(nameof(ImageUrl));

    /// <summary>要异步加载的图片 URL。</summary>
    public string ImageUrl
    {
        get => GetValue(ImageUrlProperty);
        set => SetValue(ImageUrlProperty, value);
    }

    /// <summary>
    /// 解码宽度上限(像素;0 = 按原始尺寸解码)。大幅图只作小图显示时应设置它:
    /// 原尺寸解码的位图同时占用进程内存与 GPU 纹理,一张 4K RGBA 约 31.6 MB,
    /// 还会挤占 64 MB LRU 预算(见 <see cref="Cache"/>)。取色/分享等需要全像素的场景保持 0。
    /// </summary>
    public static readonly StyledProperty<int> DecodeWidthProperty =
        AvaloniaProperty.Register<AsyncImage, int>(nameof(DecodeWidth));

    /// <summary>解码高度上限(像素;0 = 按原始尺寸解码)。与 <see cref="DecodeWidth"/> 同时为正时按更严格的缩放。</summary>
    public static readonly StyledProperty<int> DecodeHeightProperty =
        AvaloniaProperty.Register<AsyncImage, int>(nameof(DecodeHeight));

    /// <summary>解码宽度上限(0 = 原尺寸)。</summary>
    public int DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    /// <summary>解码高度上限(0 = 原尺寸)。</summary>
    public int DecodeHeight
    {
        get => GetValue(DecodeHeightProperty);
        set => SetValue(DecodeHeightProperty, value);
    }

    /// <summary>图片是否已成功解码显示(加载中/失败/空 URL 均为 false,供占位层绑定)。
    /// 命名为 ImageLoaded 以避免与基类 Control.IsLoaded(可视树加载状态)隐藏冲突。</summary>
    public static readonly StyledProperty<bool> ImageLoadedProperty =
        AvaloniaProperty.Register<AsyncImage, bool>(nameof(ImageLoaded));

    /// <summary>图片是否已成功解码显示。</summary>
    public bool ImageLoaded
    {
        get => GetValue(ImageLoadedProperty);
        set => SetValue(ImageLoadedProperty, value);
    }

    static AsyncImage()
    {
        ImageUrlProperty.Changed.AddClassHandler<AsyncImage>((image, e) => image.OnUrlChanged((string)e.NewValue!));
        // 解码尺寸变化需要重载:缓存键带尺寸,同 URL 的不同尺寸版本可共存
        DecodeWidthProperty.Changed.AddClassHandler<AsyncImage>((image, _) => image.OnDecodeSizeChanged());
        DecodeHeightProperty.Changed.AddClassHandler<AsyncImage>((image, _) => image.OnDecodeSizeChanged());
        SourceProperty.Changed.AddClassHandler<AsyncImage>((image, _) =>
        {
            // 任意路径(含外部直设 Source)都同步加载状态,占位层据此显隐
            image.ImageLoaded = image.Source is not null;
        });
    }

    /// <summary><see cref="SetDecodeBounds"/> 批量改宽高期间为 true:中途不重载,结束后统一重载一次。</summary>
    private bool _decodeBatch;

    // 在 UI 线程递增和校验。相同 URL 的不同解码尺寸也属于不同请求。
    private long _requestId;
    private CancellationTokenSource? _loadCancellation;
    // TintedAsyncImage 的离屏加载器不挂树；仅实际卸载后暂停，保持该用法。
    private bool _detached;

    /// <summary>
    /// 同时设置解码宽高上限,只触发一次重载。
    /// <para>
    /// 分开赋值 DecodeWidth、DecodeHeight 会各触发一次加载:中间那次按「新宽 + 旧高」解码,
    /// 白白多解一次大图,还在 LRU 里留下一份没人用的缓存项。
    /// </para>
    /// </summary>
    public void SetDecodeBounds(int width, int height)
    {
        if (width == DecodeWidth && height == DecodeHeight)
        {
            return;
        }
        _decodeBatch = true;
        try
        {
            DecodeWidth = width;
            DecodeHeight = height;
        }
        finally
        {
            _decodeBatch = false;
        }
        OnUrlChanged(ImageUrl);
    }

    private void OnDecodeSizeChanged()
    {
        if (!_decodeBatch)
        {
            OnUrlChanged(ImageUrl);
        }
    }

    private void OnUrlChanged(string url)
    {
        var requestId = ++_requestId; // 清空或同步命中缓存也要作废上一次在途请求
        CancelLoad();
        if (string.IsNullOrWhiteSpace(url))
        {
            ImageLoaded = false;
            Source = null;
            return;
        }

        // 解码尺寸必须在 UI 线程一次性快照并向下传递:后台线程读 StyledProperty 不安全
        // (见 SetSourceOnUiIfCurrent 的说明),曾经因此在 LoadAsync 内直接读 DecodeWidth
        // 导致全部图片空白 —— 属性读取抛异常被兜底 catch 吞掉,Source 永远是 null。
        var (decodeW, decodeH) = (DecodeWidth, DecodeHeight);
        var key = CacheKey(url, decodeW, decodeH);

        if (Cache.TryGet(key, out var cached) && cached is not null)
        {
            Source = cached;
            return;
        }

        ImageLoaded = false;
        Source = null;
        if (_detached) return;
        _loadCancellation = new CancellationTokenSource();
        _ = LoadAsync(url, decodeW, decodeH, requestId, _loadCancellation.Token);
    }

    private void CancelLoad()
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = null;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _detached = true;
        ++_requestId;
        CancelLoad();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        var resume = _detached;
        _detached = false;
        if (resume && Source is null) OnUrlChanged(ImageUrl);
    }

    /// <summary>缓存键:URL + 解码尺寸。同 URL 按不同尺寸解码的版本(大图显示 vs 全尺寸取色)互不污染。</summary>
    private static string CacheKey(string url, int decodeWidth, int decodeHeight)
        => decodeWidth > 0 || decodeHeight > 0 ? $"{url}|decode={decodeWidth}x{decodeHeight}" : url;

    /// <summary>按解码尺寸上限解码位图;均为 0 时按原始尺寸。纯函数式入参,不读任何控件属性。</summary>
    private static Bitmap DecodeBitmap(byte[] bytes, int maxWidth, int maxHeight)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        if (maxWidth <= 0 && maxHeight <= 0) return new Bitmap(ms);

        // 只读取编码头中的尺寸，避免为了探测边界先完整解码一份大图。
        using var header = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(header)
            ?? throw new InvalidDataException("Unsupported image format.");
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width <= 0 || height <= 0) throw new InvalidDataException("Invalid image dimensions.");
        if (maxWidth > 0 && width > maxWidth
            && (maxHeight <= 0 || (long)maxWidth * height <= (long)maxHeight * width))
        {
            return Bitmap.DecodeToWidth(ms, maxWidth);
        }
        if (maxHeight > 0 && height > maxHeight)
        {
            return Bitmap.DecodeToHeight(ms, maxHeight);
        }
        return new Bitmap(ms);
    }

    private async Task LoadAsync(string url, int decodeWidth, int decodeHeight, long requestId, CancellationToken ct)
    {
        try
        {
            // 本地文件路径(如 Assets/attr/*.png)直接读,不走网络并发闸门
            var isHttp = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                         || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            byte[] bytes;
            if (isHttp)
            {
                await DownloadGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    // 闸门内再检一次缓存(避免重复下载)
                    if (Cache.TryGet(CacheKey(url, decodeWidth, decodeHeight), out var gateCached) && gateCached is not null)
                    {
                        await SetSourceOnUiIfCurrent(requestId, gateCached);
                        return;
                    }
                    bytes = await DownloadCappedAsync(url, ct).ConfigureAwait(false);
                }
                finally
                {
                    DownloadGate.Release();
                }
            }
            else
            {
                bytes = await File.ReadAllBytesAsync(url, ct).ConfigureAwait(false);
            }

            if (bytes.Length == 0)
            {
                return;
            }

            var bitmap = await Task.Run(() => DecodeBitmap(bytes, decodeWidth, decodeHeight), ct).ConfigureAwait(false);
            await SetSourceOnUiIfCurrent(requestId, bitmap, CacheKey(url, decodeWidth, decodeHeight));
        }
        catch (Exception)
        {
            // 网络/文件失败:保持空白,不抛到 UI
        }
    }

    /// <summary>下载图片字节,超过 <see cref="MaxImageBytes"/> 时放弃(返回空数组 = 保持空白)。</summary>
    private static async Task<byte[]> DownloadCappedAsync(string url, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength is long declared && declared > MaxImageBytes)
        {
            return [];
        }
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > MaxImageBytes)
            {
                return [];
            }
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>必须在 UI 回调执行时校验，排队期间仍可能换图或切换清晰度。</summary>
    private async Task SetSourceOnUiIfCurrent(long requestId, Bitmap bitmap, string? cacheKey = null)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (requestId == _requestId)
            {
                if (cacheKey is not null) Cache.Set(cacheKey, bitmap);
                Source = bitmap;
            }
            else if (cacheKey is not null)
            {
                // 新解码的过期结果没有共享引用；缓存命中的位图仍可能由其他控件显示。
                bitmap.Dispose();
            }
        });
    }
}
