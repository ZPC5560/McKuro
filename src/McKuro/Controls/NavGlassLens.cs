using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace McKuro.Controls;

/// <summary>只采样选中框下方的导航底色。前景图标、文字和外圈高光在镜片后绘制。</summary>
public sealed class NavGlassLens : TemplatedControl
{
    public override void Render(DrawingContext context)
        => context.Custom(new Lens(new Rect(Bounds.Size), (float)CornerRadius.TopLeft));

    private sealed class Lens(Rect bounds, float radius) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;

        // 圆角矩形的有符号距离与法线，仅最外侧 5 DIP 弯折采样，中心保持平整。
        private static readonly SKRuntimeEffect Effect = SKRuntimeEffect.CreateShader("""
            uniform shader backdrop;
            uniform float2 size;
            uniform float radius;
            uniform float2 scale;
            uniform float2 origin;
            half4 main(float2 p) {
                float2 pos = p - size * 0.5;
                float2 q = abs(pos) - size * 0.5 + radius;
                float2 corner = max(q, 0.0);
                float d = radius - length(corner) - min(max(q.x, q.y), 0.0);
                float2 n = sign(pos) * corner / max(length(corner), 0.001);
                float edge = 1.0 - smoothstep(0.0, 5.0, d);
                half4 sampleColor = backdrop.eval(origin + (p - n * edge * 7.0) * scale);
                float light = dot(n, float2(-0.6, -0.8));
                float shine = pow(abs(light), 4.0) * edge;
                // 浅色底在亮边内侧压出一道窄暗带，深色底则以高光为主。
                float rim = edge * (1.0 - edge);
                sampleColor.rgb *= 1.0 - half3(0.54, 0.36, 0.16) * rim;
                return mix(sampleColor, half4(1.0), shine * 0.64);
            }
            """, out var error) ?? throw new InvalidOperationException(error);

        public void Render(ImmediateDrawingContext context)
        {
            using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
            if (lease?.SkSurface is not { } surface) return;

            var canvas = lease.SkCanvas;
            var transform = canvas.TotalMatrix;
            var rect = SKRect.Create((float)bounds.Width, (float)bounds.Height);
            var region = SKRectI.Round(transform.MapRect(rect));
            // 导航收起或越界回弹时，采样原点需与可见画布对齐。
            region.Left = Math.Max(0, region.Left);
            region.Top = Math.Max(0, region.Top);
            if (region.IsEmpty) return;
            using var image = surface.Snapshot(region);
            if (image is null) return;

            using var backdrop = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
            using var inputs = new SKRuntimeEffectChildren(Effect) { ["backdrop"] = backdrop };
            using var uniforms = new SKRuntimeEffectUniforms(Effect)
            {
                ["size"] = new[] { rect.Width, rect.Height },
                ["radius"] = radius,
                ["scale"] = new[] { transform.ScaleX, transform.ScaleY },
                ["origin"] = new[] { transform.TransX - region.Left, transform.TransY - region.Top },
            };
            using var shader = Effect.ToShader(uniforms, inputs);
            using var paint = new SKPaint { Shader = shader, IsAntialias = true };
            canvas.DrawRoundRect(rect, radius, radius, paint);
        }
    }
}
