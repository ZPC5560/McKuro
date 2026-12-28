using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Threading;

namespace McKuro.Views;

public partial class GameRestartWindow : Window
{
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(140);

    public GameRestartWindow() => InitializeComponent();

    public void ShowNotification(bool motion)
    {
        if (Screens.Primary is { } screen)
        {
            var area = screen.WorkingArea;
            Position = new PixelPoint(area.Right - (int)Math.Round((Width + 24) * screen.Scaling),
                area.Bottom - (int)Math.Round((Height + 24) * screen.Scaling));
        }
        if (motion)
        {
            Card.Opacity = 0;
            Card.Transitions = [new DoubleTransition
            {
                Property = OpacityProperty, Duration = FadeDuration, Easing = new CubicEaseOut(),
            }];
        }
        Show();
        Card.Opacity = 1;
    }

    public void Dismiss()
    {
        if (Card.Transitions is not { Count: > 0 })
        {
            Close();
            return;
        }
        Card.Opacity = 0;
        DispatcherTimer.RunOnce(Close, FadeDuration);
    }
}
