using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using McKuro.Controls;
using SkiaSharp;

namespace McKuro.UiTests;

public sealed class AsyncImageTests
{
    [AvaloniaTheory]
    [InlineData(400, 800, 100, 100, 50, 100)]
    [InlineData(800, 400, 100, 100, 100, 50)]
    [InlineData(400, 400, 100, 100, 100, 100)]
    [InlineData(400, 800, 100, 150, 75, 150)]
    [InlineData(800, 400, 150, 100, 150, 75)]
    [InlineData(400, 800, 100, 0, 100, 200)]
    [InlineData(800, 400, 0, 100, 200, 100)]
    [InlineData(40, 80, 100, 100, 40, 80)]
    [InlineData(40, 80, 100, 0, 40, 80)]
    [InlineData(80, 40, 0, 100, 80, 40)]
    [InlineData(40, 80, 0, 0, 40, 80)]
    public async Task Decode_RespectsBothBoundsWithoutEnlarging(
        int width, int height, int maxWidth, int maxHeight, int expectedWidth, int expectedHeight)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mckuro-image-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, CreatePng(width, height));
        var image = new AsyncImage { DecodeWidth = maxWidth, DecodeHeight = maxHeight, ImageUrl = path };
        var window = new Window { Content = image };
        try
        {
            window.Show();
            await WaitUntilAsync(() => image.ImageLoaded);
            Assert.Equal(new PixelSize(expectedWidth, expectedHeight), Assert.IsType<Bitmap>(image.Source).PixelSize);
        }
        finally
        {
            window.Close();
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task ReplacingUrl_CancelsOldResponseAndShowsReplacement()
    {
        await using var server = new PausedImageServer(CreatePng(80, 40));
        var image = new AsyncImage { ImageUrl = server.Url };
        var window = new Window { Content = image };
        try
        {
            window.Show();
            await server.Started.WaitAsync(TimeSpan.FromSeconds(5));
            image.ImageUrl = server.Url + "?replacement";
            await server.Disconnected.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => image.ImageLoaded);
            Assert.Equal(new PixelSize(80, 40), Assert.IsType<Bitmap>(image.Source).PixelSize);
            Assert.False(AsyncImage.Cache.TryGet(server.Url, out _));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ReplacingDecodeBounds_CancelsOldResponseAndUsesNewSize()
    {
        await using var server = new PausedImageServer(CreatePng(80, 40));
        var image = new AsyncImage { ImageUrl = server.Url };
        var window = new Window { Content = image };
        try
        {
            window.Show();
            await server.Started.WaitAsync(TimeSpan.FromSeconds(5));
            image.SetDecodeBounds(20, 20);
            await server.Disconnected.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => image.ImageLoaded);
            Assert.Equal(new PixelSize(20, 10), Assert.IsType<Bitmap>(image.Source).PixelSize);
            Assert.False(AsyncImage.Cache.TryGet(server.Url, out _));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Detach_CancelsPendingResponseAndReattachResumes()
    {
        await using var server = new PausedImageServer(CreatePng(80, 40));
        var image = new AsyncImage { ImageUrl = server.Url };
        var window = new Window { Content = image };
        try
        {
            window.Show();
            await server.Started.WaitAsync(TimeSpan.FromSeconds(5));
            window.Content = null;
            await server.Disconnected.WaitAsync(TimeSpan.FromSeconds(5));
            image.SetDecodeBounds(20, 20);
            Assert.False(image.ImageLoaded);
            Assert.Equal(1, server.RequestCount);

            window.Content = image;
            await WaitUntilAsync(() => image.ImageLoaded);
            var loaded = Assert.IsType<Bitmap>(image.Source);
            Assert.Equal(new PixelSize(20, 10), loaded.PixelSize);
            Assert.Equal(2, server.RequestCount);

            window.Content = null;
            window.Content = image;
            Assert.Same(loaded, image.Source);
            Assert.Equal(new PixelSize(20, 10), loaded.PixelSize);
            Assert.Equal(2, server.RequestCount);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OffTreeLoader_StillLoadsForTintedImageConsumers()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mckuro-image-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, CreatePng(32, 16));
        try
        {
            var image = new AsyncImage { ImageUrl = path };
            await WaitUntilAsync(() => image.ImageLoaded);
            Assert.Equal(new PixelSize(32, 16), Assert.IsType<Bitmap>(image.Source).PixelSize);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] CreatePng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class PausedImageServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly byte[] _png;
        private readonly Task _accept;
        private readonly List<Task> _requests = [];
        private int _requestCount;

        public PausedImageServer(byte[] png)
        {
            _png = png;
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/{Guid.NewGuid():N}.png";
            _accept = AcceptAsync();
        }

        public string Url { get; }
        public Task Started => _started.Task;
        public Task Disconnected => _disconnected.Task;
        public int RequestCount => Volatile.Read(ref _requestCount);

        private async Task AcceptAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    _requests.Add(ReplyAsync(client));
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        }

        private async Task ReplyAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                try
                {
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 }) { }
                    var paused = Interlocked.Increment(ref _requestCount) == 1;
                    var length = paused ? 5_000_000 : _png.Length;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n"), _stop.Token);
                    if (!paused)
                    {
                        await stream.WriteAsync(_png, _stop.Token);
                        return;
                    }
                    _started.SetResult();
                    var read = await stream.ReadAsync(new byte[1], _stop.Token);
                    if (read == 0) _disconnected.TrySetResult();
                }
                catch (IOException) { _disconnected.TrySetResult(); }
                catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _accept;
            _listener.Stop();
            await Task.WhenAll(_requests);
            _stop.Dispose();
        }
    }
}
