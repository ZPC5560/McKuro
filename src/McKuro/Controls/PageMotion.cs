using Avalonia;
using Avalonia.Animation;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;

namespace McKuro.Controls;

// 只移动承载页面的呈现器，保留页面自己的裁剪、滚动位置和控件变换。
public sealed class PageMotion : IPageTransition
{
    public bool Compact { get; init; }

    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || from == to) return;
        var duration = TimeSpan.FromMilliseconds(Compact ? 180 : 260);
        var rise = Compact ? 5d : 10d;
        // 退场内容仍在可视树上，临时关闭命中；快速换页取消时也要恢复原值。
        using var ignoreClicks = (from as InputElement)?.SetValue(InputElement.IsHitTestVisibleProperty, false, BindingPriority.Animation);
        if (to is not null) to.IsVisible = true;

        Task Animate(Visual? page, params KeyFrame[] frames)
        {
            if (page is null) return Task.CompletedTask;
            var animation = new Animation { Duration = duration };
            foreach (var frame in frames) animation.Children.Add(frame);
            return animation.RunAsync(page, cancellationToken);
        }

        await Task.WhenAll(
            Animate(from, Frame(0, 1, 0), Frame(0.48, 0, -rise * 0.4), Frame(1, 0, -rise * 0.4)),
            Animate(to, Frame(0, 0, rise), Frame(0.2, 0.18, rise * 0.8),
                Frame(0.62, 0.88, rise * 0.12), Frame(1, 1, 0)));
        if (!cancellationToken.IsCancellationRequested && from is not null) from.IsVisible = false;
    }

    private static KeyFrame Frame(double cue, double opacity, double offset) => new()
    {
        Cue = new Cue(cue),
        Setters = { new Setter(Visual.OpacityProperty, opacity), new Setter(TranslateTransform.YProperty, offset) },
    };
}
