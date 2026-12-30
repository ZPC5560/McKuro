using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.ViewModels;
using SkiaSharp;

namespace McKuro.Services;

public sealed partial class HomeWallpaper(string dataDir) : ObservableObject, IDisposable
{
    private readonly GameRegistry _registry = GameRegistry.Default;
    private readonly Dictionary<KuroGame, Bitmap> _covers = [];
    internal HomeWallpaper(string dataDir, GameRegistry registry) : this(dataDir) => _registry = registry;

    // 鸣潮沿用原路径，保留升级前设置的壁纸。
    private string _path = Path.Combine(dataDir, "home-wallpaper.img");
    private int _selection;
    private readonly Dictionary<SolidColorBrush, Color> _original = [];

    // 卷动换景时两张图同时可见。每个游戏只保留当前一张，切回时无需再次解码。
    private KuroGame _game;
    private readonly Dictionary<KuroGame, (Bitmap? Image, Color? Accent, bool Custom)> _wallpapers = [];
    private readonly Dictionary<KuroGame, (GameServerType Server, DateTime Next, Task Request)> _requests = [];
    private readonly Dictionary<KuroGame, Func<Task>> _reload = [];
    private bool _disposed;
    public Bitmap? WavesImage => _wallpapers.GetValueOrDefault(KuroGame.Waves).Image;
    public Bitmap? PunishImage => _wallpapers.GetValueOrDefault(KuroGame.Punish).Image;
    public Bitmap? Image => ForGame(_game);
    internal Bitmap? ForGame(KuroGame game)
    {
        if (_disposed) return null;
        if (_wallpapers.GetValueOrDefault(game).Image is { } image) return image;
        if (_covers.TryGetValue(game, out var cover)) return cover;
        var module = _registry.Get(game);
        if (module is BuiltInGameModule || module.Artwork is not { } uri) return null;
        using var stream = AssetLoader.Open(new Uri(uri));
        return _covers[game] = new Bitmap(stream);
    }
    internal event Action<KuroGame>? ImageChanged;

    [ObservableProperty]
    private bool _busy;

    public bool HasImage => Image is not null;
    public bool HasCustomImage => _wallpapers.GetValueOrDefault(_game).Custom;

    internal Task SelectGameAsync(KuroGame game)
    {
        var path = WallpaperPath(game);
        if (_selection > 0 && _path == path) return Task.CompletedTask;
        _selection++;
        _game = game;
        _path = path;
        Busy = false;
        var cached = _wallpapers.TryGetValue(game, out var entry);
        ApplySelection(entry.Accent);
        return cached ? Task.CompletedTask : RestoreAsync();
    }

    private string WallpaperPath(KuroGame game) => Path.Combine(dataDir, game switch
        {
            KuroGame.Waves => "home-wallpaper.img",
            KuroGame.Punish => "home-wallpaper-punish.img",
            _ => $"home-wallpaper-{(int)game}.img",
        });

    internal void RefreshEnabledGames()
    {
        // 无头测试通过 RefreshOfficialAsync 注入响应，不在切换时启动真实的 CDN 下载。
        if (App.HeadlessTestMode) return;
        var settings = AppServices.Settings.Current;
        foreach (var module in _registry.Enabled(settings))
        {
            if (module is not BuiltInGameModule) continue;
            var game = module.Profile.Game;
            var server = game == KuroGame.Waves ? GameServerResolver.Resolve(AppServices.Settings, AppServices.Paths)
                : module.GetSettings(settings).ServerType;
            _ = RefreshOfficialAsync(game, server, AppServices.LauncherInfo.GetLauncherBackgroundAsync, AppServices.IconCache);
        }
    }

    internal Task RefreshOfficialAsync(KuroGame game, GameServerType server,
        Func<KuroGame, GameServerType, CancellationToken, Task<LauncherBackgroundData?>> getBackground,
        IconDiskCacheService cache)
    {
        if (_disposed) return Task.CompletedTask;
        _reload[game] = () => RefreshOfficialAsync(game, server, getBackground, cache);
        if (_wallpapers.GetValueOrDefault(game).Custom) return Task.CompletedTask;
        if (_requests.TryGetValue(game, out var old))
        {
            if (old.Server == server && DateTime.UtcNow < old.Next) return old.Request;
            if (old.Server != server && _wallpapers.ContainsKey(game)) SetImage(game, null, null, custom: false);
        }
        Task? task = null;
        task = LoadOfficialAsync();
        _requests[game] = (server, DateTime.UtcNow.AddMinutes(1), task);
        return task;

        async Task LoadOfficialAsync()
        {
            await Task.Yield();
            if (!IsCurrentRequest()) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try
            {
                var customPath = WallpaperPath(game);
                if (File.Exists(customPath))
                {
                    if (game == _game) return; // 当前游戏由 RestoreAsync 恢复。
                    await using var file = File.OpenRead(customPath);
                    var (custom, color) = await DecodeAsync(file, null);
                    if (IsCurrentRequest() && _game != game && File.Exists(customPath)) SetImage(game, custom, color, custom: true);
                    else custom.Dispose();
                    return;
                }
                // 只记录已成功解码的缓存键，图片仍由共用磁盘缓存管理。
                var lastPath = Path.Combine(dataDir, $"home-{game}-{server}.key");
                string? restored = null;
                if (_wallpapers.GetValueOrDefault(game).Image is null && File.Exists(lastPath))
                {
                    try
                    {
                        var last = await File.ReadAllTextAsync(lastPath, timeout.Token);
                        if (StillCurrent() && await ApplyCachedAsync(last)) restored = last;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        System.Diagnostics.Debug.WriteLine(ex.Message);
                    }
                }
                if (!StillCurrent()) return;
                var data = await getBackground(game, server, timeout.Token);
                if (data is null || !StillCurrent()) return;
                var url = data.BackgroundFileType == 1 ? data.BackgroundFile : data.FirstFrameImage;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;

                var key = $"{game}-{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))}";
                if (key != restored)
                {
                    await cache.CacheUrlAsync("home", key, url, timeout.Token);
                    if (!StillCurrent() || !await ApplyCachedAsync(key) || !StillCurrent()) return;
                    await AtomicFile.WriteAllTextAsync(lastPath, key, timeout.Token);
                }
                if (!StillCurrent()) return;
                _requests[game] = (server, DateTime.UtcNow.AddHours(1), Task.CompletedTask);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or OperationCanceledException or HttpRequestException)
            {
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
        }

        async Task<bool> ApplyCachedAsync(string key)
        {
            if (!key.StartsWith($"{game}-", StringComparison.Ordinal)
                || cache.GetCachedIconPath("home", key) is not { } path) return false;
            await using var stream = File.OpenRead(path);
            var (image, accent) = await DecodeAsync(stream, null);
            if (!StillCurrent()) { image.Dispose(); return false; }
            SetImage(game, image, accent, custom: false);
            return true;
        }

        bool IsCurrentRequest() => !_disposed && _requests.TryGetValue(game, out var current) && current.Request == task;
        bool StillCurrent() => IsCurrentRequest() && !_wallpapers.GetValueOrDefault(game).Custom && !File.Exists(WallpaperPath(game));
    }

    public Task RestoreAsync() => File.Exists(_path)
        ? UpdateAsync(async () =>
        {
            await using var stream = File.OpenRead(_path);
            await LoadAsync(stream, save: false);
        })
        : Task.CompletedTask;

    [RelayCommand]
    private Task ChooseAsync() => UpdateAsync(async () =>
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime
            { MainWindow: { } window }) return;

        var selection = _selection;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = LanguageService.Get("Settings.Wallpaper.Choose"),
            FileTypeFilter = [FilePickerFileTypes.ImagePng, FilePickerFileTypes.ImageJpg, FilePickerFileTypes.ImageWebp],
        });
        if (files.Count == 0) return;

        using var file = files[0];
        await using var stream = await file.OpenReadAsync();
        if (_selection == selection) await LoadAsync(stream, save: true);
    });

    [RelayCommand]
    private Task ResetAsync() => UpdateAsync(() =>
    {
        File.Delete(_path);
        _requests.Remove(_game);
        SetImage(_game, null, null, custom: false);
        return _reload.TryGetValue(_game, out var refresh) ? refresh() : Task.CompletedTask;
    });

    private async Task UpdateAsync(Func<Task> update)
    {
        if (Busy) return;
        var selection = _selection;
        Busy = true;
        try { await update(); }
        catch (Exception ex)
        {
            if (_selection == selection)
                WeakReferenceMessenger.Default.Send(new ShowToastMessage(ex.Message, isError: true));
        }
        finally { if (_selection == selection) Busy = false; }
    }

    internal async Task LoadAsync(Stream stream, bool save)
    {
        var selection = _selection;
        var game = _game;
        var (bitmap, accent) = await DecodeAsync(stream, save ? _path : null);
        if (!_disposed && (save || _selection == selection)) SetImage(game, bitmap, accent, custom: true);
        else bitmap.Dispose();
    }

    private static Task<(Bitmap, Color?)> DecodeAsync(Stream stream, string? path) =>
        Task.Run(() =>
        {
            var invalid = LanguageService.Get("Settings.Wallpaper.Invalid");
            if (stream.Length is <= 0 or > 32 * 1024 * 1024) throw new InvalidDataException(invalid);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var input = new MemoryStream(bytes);
            using var codec = SKCodec.Create(input);
            if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)
                || (long)codec.Info.Width * codec.Info.Height > 36_000_000)
                throw new InvalidDataException(invalid);

            using var source = new MemoryStream(bytes);
            var (width, height) = (codec.Info.Width, codec.Info.Height);
            var image = Math.Max(width, height) <= 2560 ? new Bitmap(source)
                : width > height ? Bitmap.DecodeToWidth(source, 2560) : Bitmap.DecodeToHeight(source, 2560);
            try
            {
                var color = ColorThiefHelper.GetVividDominantColor(image);
                if (path is not null) AtomicFile.WriteAllBytes(path, bytes, privateMode: true);
                return (image, color);
            }
            catch
            {
                image.Dispose();
                throw;
            }
        });

    private void SetImage(KuroGame game, Bitmap? bitmap, Color? accent, bool custom)
    {
        var previous = _wallpapers.GetValueOrDefault(game).Image;
        _wallpapers[game] = (bitmap, accent, custom);
        if (game == KuroGame.Punish) OnPropertyChanged(nameof(PunishImage));
        if (game == KuroGame.Waves) OnPropertyChanged(nameof(WavesImage));
        ImageChanged?.Invoke(game);
        if (_game == game) ApplySelection(accent);
        previous?.Dispose();
    }

    private void ApplySelection(Color? accent)
    {
        // 保留原画刷实例，使已打开的页面与之后加载的页面使用相同配色。
        foreach (var (brush, color) in _original) brush.Color = color;
        if (accent is { } seed)
        {
            ApplyPalette(ThemeVariant.Light, seed);
            ApplyPalette(ThemeVariant.Dark, seed);
        }
        OnPropertyChanged(nameof(Image));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(HasCustomImage));
    }

    private void ApplyPalette(ThemeVariant theme, Color seed)
    {
        var resources = (Avalonia.Controls.ResourceDictionary)Application.Current!.Resources.ThemeDictionaries[theme];
        var dark = theme == ThemeVariant.Dark;
        var hsl = seed.ToHsl();
        Color Shade(double lightness) => new HslColor(1, hsl.H, Math.Clamp(hsl.S, 0.38, 0.8), lightness).ToRgb();
        void Set(string key, Color color)
        {
            var brush = (SolidColorBrush)resources[key]!;
            _original.TryAdd(brush, brush.Color);
            brush.Color = color;
        }

        var accent = Shade(dark ? 0.72 : 0.36);
        var hover = Shade(dark ? 0.8 : 0.3);
        Set("McKuroAccent", accent);
        Set("SemiColorPrimary", accent);
        Set("McKuroAccentHover", hover);
        Set("SemiColorPrimaryHover", hover);
        Set("McKuroMetricText", Shade(dark ? 0.8 : 0.28));
        Set("McKuroBadgeFill", Shade(0.3));
        Set("McKuroSwitchChipSelectedFill", Color.FromArgb(dark ? (byte)55 : (byte)28, accent.R, accent.G, accent.B));
    }

    public void Dispose()
    {
        _disposed = true;
        _reload.Clear();
        foreach (var cover in _covers.Values) cover.Dispose();
        _covers.Clear();
        _selection++;
        foreach (var entry in _wallpapers.Values) entry.Image?.Dispose();
        _wallpapers.Clear();
        ApplySelection(null);
    }
}
