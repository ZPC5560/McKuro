using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using McKuro.Controls;

namespace McKuro.UiTests;

public sealed class RingProgressTests
{
    private static bool IsAnimating(RingProgress ring)
        => typeof(RingProgress).GetField("_spinnerTimer", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(ring) is DispatcherTimer { IsEnabled: true };

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
    }

    [AvaloniaFact]
    public void Indeterminate_StopsForHiddenAncestor_AndResumes()
    {
        var ring = new RingProgress { Width = 48, Height = 48, IsIndeterminate = true };
        var parent = new Border { Child = ring };
        var window = new Window { Width = 240, Height = 180, Content = parent };
        window.Classes.Add("motion");
        try
        {
            window.Show();
            Render(window);
            Assert.True(IsAnimating(ring));

            parent.IsVisible = false;
            Assert.False(IsAnimating(ring));
            parent.IsVisible = true;
            Render(window);
            Assert.True(IsAnimating(ring));

            parent.Child = null;
            Assert.False(IsAnimating(ring));
            parent.Child = ring;
            Render(window);
            Assert.True(IsAnimating(ring));
        }
        finally { window.Close(); }
        Assert.False(IsAnimating(ring));
    }

    [AvaloniaFact]
    public void Indeterminate_StopsForHiddenOrMinimizedWindow_AndResumes()
    {
        var ring = new RingProgress { Width = 48, Height = 48, IsIndeterminate = true };
        var window = new Window { Width = 240, Height = 180, Content = ring };
        window.Classes.Add("motion");
        try
        {
            window.Show();
            Render(window);
            Assert.True(IsAnimating(ring));

            window.WindowState = WindowState.Minimized;
            Assert.False(IsAnimating(ring));
            window.WindowState = WindowState.Normal;
            Render(window);
            Assert.True(IsAnimating(ring));

            window.Hide();
            Assert.False(IsAnimating(ring));
            window.Show();
            Render(window);
            Assert.True(IsAnimating(ring));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Indeterminate_RespectsMotionPreference_AndStopsWhenDeterminate()
    {
        var ring = new RingProgress { Width = 48, Height = 48, IsIndeterminate = true };
        var window = new Window { Width = 240, Height = 180, Content = ring };
        try
        {
            window.Show();
            Render(window);
            Assert.False(IsAnimating(ring));

            window.Classes.Add("motion");
            Render(window);
            Assert.True(IsAnimating(ring));
            window.Classes.Remove("motion");
            Assert.False(IsAnimating(ring));

            window.Classes.Add("motion");
            Render(window);
            Assert.True(IsAnimating(ring));
            ring.IsIndeterminate = false;
            Assert.False(IsAnimating(ring));
        }
        finally { window.Close(); }
    }
}
