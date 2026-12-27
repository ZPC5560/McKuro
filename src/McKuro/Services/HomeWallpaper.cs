using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Infrastructure;
using McKuro.Core.Services.Game;
using McKuro.ViewModels;
using SkiaSharp;

namespace McKuro.Services;

public sealed partial class HomeWallpaper(string dataDir) : ObservableObject, IDisposable
{
    // 鸣潮沿用原路径，保留升级前设置的壁纸。
    private string _path = Path.Combine(dataDir, "home-wallpaper.img");
    private int _selection;
    private readonly Dictionary<SolidColorBrush, Color> _original = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    private Bitmap? _image;

    [ObservableProperty]
    private bool _busy;

    public bool HasImage => Image is not null;

    internal Task SelectGameAsync(KuroGame game)
    {
        var path = Path.Combine(dataDir, game switch
        {
            KuroGame.Waves => "home-wallpaper.img",
            KuroGame.Punish => "home-wallpaper-punish.img",
            _ => throw new ArgumentOutOfRangeException(nameof(game)),
        });
        if (_selection > 0 && _path == path) return Task.CompletedTask;
        _selection++;
        _path = path;
        Busy = false;
        SetImage(null, null);
        return RestoreAsync();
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
        SetImage(null, null);
        return Task.CompletedTask;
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
                WeakReferenceMessenger.Default.Send(new ShowToastMessage(ex.Message));
        }
        finally { if (_selection == selection) Busy = false; }
    }

    internal async Task LoadAsync(Stream stream, bool save)
    {
        var selection = _selection;
        var path = _path;
        var (bitmap, accent) = await Task.Run(() =>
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
                if (save) AtomicFile.WriteAllBytes(path, bytes, privateMode: true);
                return (image, color);
            }
            catch
            {
                image.Dispose();
                throw;
            }
        });
        if (_selection == selection) SetImage(bitmap, accent);
        else bitmap.Dispose();
    }

    private void SetImage(Bitmap? bitmap, Color? accent)
    {
        // 保留原画刷实例，使已打开的页面与之后加载的页面使用相同配色。
        foreach (var (brush, color) in _original) brush.Color = color;
        if (accent is { } seed)
        {
            ApplyPalette(ThemeVariant.Light, seed);
            ApplyPalette(ThemeVariant.Dark, seed);
        }
        var previous = Image;
        Image = bitmap;
        previous?.Dispose();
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
        _selection++;
        SetImage(null, null);
    }
}
