using Avalonia;

namespace McKuro.Tests;

public sealed class WindowWorkAreaTests
{
    private const double AspectRatio = 2048.0 / 1216.0;
    private static readonly Size Minimum = new(900, 509);

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void ContentSize_FitsWorkAreaAndKeepsVideoRatio(double scale)
    {
        var available = new Size(1920 / scale - 16, 1200 / scale - 40);
        var size = MainWindow.FitContentSize(new Size(1180, 656), Minimum, available, AspectRatio);

        Assert.InRange(size.Width, Minimum.Width, available.Width);
        Assert.InRange(size.Height, Minimum.Height, available.Height);
        Assert.Equal(AspectRatio, (size.Width - 76) / size.Height, 8);
    }

    [Fact]
    public void ContentSize_ShortWorkAreaCapsHeightInsteadOfGrowingBeyondBottom()
    {
        var size = MainWindow.FitContentSize(new Size(1180, 656), Minimum, new Size(1200, 550), AspectRatio);

        Assert.Equal(550, size.Height, 8);
        Assert.Equal(550 * AspectRatio + 76, size.Width, 8);
    }

    [Fact]
    public void ContentSize_TooSmallWorkAreaPreservesMinimumLayout()
    {
        var size = MainWindow.FitContentSize(new Size(1180, 656), Minimum, new Size(840, 440), AspectRatio);

        Assert.Equal(Minimum.Height, size.Height, 8);
        Assert.True(size.Width >= Minimum.Width);
        Assert.Equal(AspectRatio, (size.Width - 76) / size.Height, 8);
    }

    [Theory]
    [InlineData(-2400, -300, -1920, -200)]
    [InlineData(-200, 700, -1000, 160)]
    [InlineData(-1500, 0, -1500, 0)]
    public void Position_ClampsToNegativeCoordinateMonitor(int x, int y, int expectedX, int expectedY)
    {
        var workArea = new PixelRect(-1920, -200, 1920, 960);
        var position = MainWindow.ClampWindowPosition(new PixelPoint(x, y), new PixelSize(1000, 600), workArea);

        Assert.Equal(new PixelPoint(expectedX, expectedY), position);
    }

    [Fact]
    public void Position_OversizedWindowKeepsTitleBarAtWorkAreaOrigin()
    {
        var position = MainWindow.ClampWindowPosition(new PixelPoint(500, 500), new PixelSize(1000, 600),
            new PixelRect(-900, 40, 900, 500));

        Assert.Equal(new PixelPoint(-900, 40), position);
    }
}
