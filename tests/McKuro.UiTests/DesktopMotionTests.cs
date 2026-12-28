using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Controls;

namespace McKuro.UiTests;

public sealed class DesktopMotionTests
{
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 60 && !done(); i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            await Task.Delay(16);
        }
        Assert.True(done());
    }

    [AvaloniaFact]
    public async Task Button_HoverPressKeyboardAndReducedMotion()
    {
        var button = new Button { Width = 140, Height = 44, Content = "确定" };
        var window = new Window { Width = 400, Height = 230, Content = button };
        window.Classes.Add("motion");
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var point = button.TranslatePoint(new Point(70, 22), window)!.Value;
            window.MouseMove(point);
            await Until(() => button.RenderTransform!.Value.M11 > 1.01);
            window.MouseDown(point, MouseButton.Left);
            await Until(() => button.RenderTransform!.Value.M11 < 0.99);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(1, clicks);
            window.MouseMove(new Point(2, 2));
            await Until(() => button.RenderTransform!.Value.IsIdentity);
            button.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Assert.Equal(2, clicks);
            window.Classes.Remove("motion");
            window.MouseMove(point);
            Assert.True(button.RenderTransform is null || button.RenderTransform.Value.IsIdentity);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Choice_HoverKeepsHitAreaAndSelection()
    {
        var list = new ListBox { ItemsSource = new[] { "角色", "武器" } };
        list.Classes.Add("motionChoice");
        var window = new Window { Width = 380, Height = 200, Content = list };
        window.Classes.Add("motion");
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var item = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(1));
            var content = item.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>()
                .First(c => c.Name == "PART_ContentPresenter");
            var point = item.TranslatePoint(new Point(30, item.Bounds.Height / 2), window)!.Value;
            var bounds = item.Bounds;
            window.MouseMove(point);
            await Until(() => content.RenderTransform?.Value.M11 > 1);
            window.MouseDown(point, MouseButton.Left);
            await Until(() => content.RenderTransform?.Value.M11 < 1);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(1, list.SelectedIndex);
            Assert.Equal(bounds, item.Bounds);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PageTransition_InterruptAndReverse_LeavesOnlyLastPage()
    {
        var first = new Button { Content = "first" };
        var second = new Button { Content = "second" };
        var third = new Button { Content = "third" };
        var pages = new TransitioningContentControl { Content = first, PageTransition = new PageMotion() };
        var tabs = new TabControl { Items = { new TabItem { Header = "1" }, new TabItem { Header = "2" } } };
        var window = new Window { Width = 450, Height = 320, Content = new StackPanel { Children = { tabs, pages } } };
        window.Classes.Add("motion");
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(Assert.IsType<PageMotion>(tabs.PageTransition).Compact);
            pages.Content = second;
            window.UpdateLayout();
            Assert.False(first.IsEffectivelyVisible);
            Assert.True(second.IsEffectivelyVisible);
            await Until(() => second.GetVisualParent() is { Opacity: > 0 and < 1 });
            Assert.False(first.IsEffectivelyVisible);
            Assert.True(second.GetVisualParent()!.Opacity >= 0.95);
            Assert.True(second.GetVisualParent()!.RenderTransform!.Value.M32 is > 0 and <= 4);
            Assert.False(Assert.IsAssignableFrom<InputElement>(first.GetVisualParent()).IsHitTestVisible);
            pages.Content = first;
            window.UpdateLayout();
            Assert.False(second.IsEffectivelyVisible);
            Assert.True(first.IsEffectivelyVisible);
            pages.Content = third;
            window.UpdateLayout();
            Assert.False(first.IsEffectivelyVisible);
            Assert.True(third.IsEffectivelyVisible);
            await Until(() => third.IsEffectivelyVisible && third.GetVisualParent() is { Opacity: 1 }
                && !second.IsAttachedToVisualTree() && !first.IsAttachedToVisualTree());
            Assert.True(third.GetVisualParent()!.RenderTransform?.Value.IsIdentity != false);
            Assert.True(Assert.IsAssignableFrom<InputElement>(third.GetVisualParent()).IsHitTestVisible);
            window.Classes.Remove("motion");
            Assert.Null(tabs.PageTransition);
        }
        finally { window.Close(); }
    }
}
