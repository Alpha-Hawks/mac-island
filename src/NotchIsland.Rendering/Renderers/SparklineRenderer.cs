using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

/// <summary>
/// Renders ultra-clean real-time sparklines with glowing live tip dot for CPU, GPU, and RAM widgets.
/// </summary>
public static class SparklineRenderer
{
    public static void Render(
        SKCanvas canvas,
        SKRect bounds,
        IReadOnlyList<float> samples,
        SKColor strokeColor)
    {
        if (bounds.Width <= 4 || bounds.Height <= 4) return;

        float padY = 3.5f;
        float baselineY = bounds.Bottom - padY;
        float usableH = Math.Max(2f, bounds.Height - padY * 2f);

        if (samples.Count < 2)
        {
            using var flatPaint = new SKPaint
            {
                Color = strokeColor,
                StrokeWidth = 1.6f,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };
            canvas.DrawLine(bounds.Left, baselineY, bounds.Right - 3f, baselineY, flatPaint);
            using var dot = new SKPaint { Color = strokeColor, IsAntialias = true };
            canvas.DrawCircle(bounds.Right - 3f, baselineY, 2.6f, dot);
            return;
        }

        using var path = new SKPath();
        float rightX = bounds.Right - 3.5f;
        float spanW = Math.Max(1f, rightX - bounds.Left);
        float lastX = rightX;
        float lastY = baselineY;

        for (int i = 0; i < samples.Count; i++)
        {
            float t = i / (float)(samples.Count - 1);
            float v = Math.Clamp(samples[i] / 100f, 0f, 1f);
            float x = bounds.Left + spanW * t;
            float y = baselineY - usableH * v;
            if (i == 0) path.MoveTo(x, y);
            else path.LineTo(x, y);
            lastX = x;
            lastY = y;
        }

        using var linePaint = new SKPaint
        {
            Color = strokeColor,
            StrokeWidth = 1.8f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke
        };
        canvas.DrawPath(path, linePaint);

        using var glowPaint = new SKPaint
        {
            Color = strokeColor.WithAlpha(90),
            IsAntialias = true,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.5f)
        };
        canvas.DrawCircle(lastX, lastY, 3.6f, glowPaint);

        using var dotPaint = new SKPaint
        {
            Color = strokeColor,
            IsAntialias = true
        };
        canvas.DrawCircle(lastX, lastY, 2.4f, dotPaint);
    }
}
