using NotchIsland.Core.Models;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

/// <summary>
/// Renders all 6 customizable Music Card progress bar styles (matching Image 2):
/// Wave | Pixels | Comet | Song shape | Simple | Hearts
/// </summary>
public static class WavyScrubberRenderer
{
    public static void Render(
        SKCanvas canvas,
        SKRect bounds,
        double progress,
        bool isPlaying,
        double phaseRadians,
        RgbColor accentColor,
        bool reduceMotion = false,
        ProgressBarStyle style = ProgressBarStyle.Wave)
    {
        if (bounds.Width <= 4 || bounds.Height <= 4) return;
        progress = Math.Clamp(progress, 0.0, 1.0);

        switch (style)
        {
            case ProgressBarStyle.Pixels:
                RenderPixelsStyle(canvas, bounds, progress, isPlaying, phaseRadians, accentColor, reduceMotion);
                break;
            case ProgressBarStyle.Comet:
                RenderCometStyle(canvas, bounds, progress, isPlaying, phaseRadians, accentColor, reduceMotion);
                break;
            case ProgressBarStyle.SongShape:
                RenderSongShapeStyle(canvas, bounds, progress, accentColor);
                break;
            case ProgressBarStyle.Simple:
                RenderSimpleStyle(canvas, bounds, progress, accentColor);
                break;
            case ProgressBarStyle.Hearts:
                RenderHeartsStyle(canvas, bounds, progress, accentColor);
                break;
            case ProgressBarStyle.Wave:
            default:
                RenderWaveStyle(canvas, bounds, progress, isPlaying, phaseRadians, accentColor, reduceMotion);
                break;
        }
    }

    private static void RenderWaveStyle(
        SKCanvas canvas, SKRect bounds, double progress, bool isPlaying, double phaseRadians, RgbColor waveColor, bool reduceMotion)
    {
        float centerY = bounds.MidY;
        float padX = 4f;
        float startX = bounds.Left + padX;
        float endX = bounds.Right - padX;
        float trackLen = Math.Max(1f, endX - startX);
        float headX = startX + (float)(trackLen * progress);

        if (headX + 4f < endX)
        {
            using var unplayedPaint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, 58),
                StrokeWidth = 2.6f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };
            canvas.DrawLine(headX + 5f, centerY, endX, centerY, unplayedPaint);
        }

        float playedLen = Math.Max(0f, headX - startX - 4f);
        if (playedLen > 1f)
        {
            // Wave ripples while playing and lies flat when paused!
            float amplitude = (isPlaying && !reduceMotion) ? Math.Min(3.4f, bounds.Height * 0.24f) : 0.0f;
            float wavelength = 22f;
            float phase = reduceMotion ? 0f : (float)phaseRadians;

            using var path = new SKPath();
            int steps = Math.Max(8, (int)(playedLen / 2.0f));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float x = startX + playedLen * t;
                float taper = Math.Clamp((playedLen - playedLen * t) / 10f, 0f, 1f);
                float y = centerY + MathF.Sin((x - startX) * (MathF.Tau / wavelength) - phase) * amplitude * taper;
                if (i == 0) path.MoveTo(x, y);
                else path.LineTo(x, y);
            }

            using var wavePaint = new SKPaint
            {
                Color = new SKColor(waveColor.R, waveColor.G, waveColor.B, 245),
                StrokeWidth = 2.8f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };
            canvas.DrawPath(path, wavePaint);
        }

        DrawVerticalPillHead(canvas, headX, centerY, bounds.Height);
    }

    private static void RenderPixelsStyle(
        SKCanvas canvas, SKRect bounds, double progress, bool isPlaying, double phaseRadians, RgbColor accent, bool reduceMotion)
    {
        float padX = 4f;
        float startX = bounds.Left + padX;
        float endX = bounds.Right - padX;
        float headX = startX + (float)((endX - startX) * progress);
        float px = 3.6f;
        float step = 6.2f;

        for (float x = startX; x <= endX - px; x += step)
        {
            bool played = x <= headX;
            float shimmer = (played && isPlaying && !reduceMotion)
                ? 0.55f + 0.45f * MathF.Sin((float)(phaseRadians * 1.4 - x * 0.14f))
                : 1.0f;
            byte alpha = played ? (byte)(245 * shimmer) : (byte)52;
            using var p = new SKPaint { Color = played ? new SKColor(accent.R, accent.G, accent.B, alpha) : new SKColor(255, 255, 255, alpha) };
            canvas.DrawRoundRect(x, bounds.MidY - px * 0.5f, px, px, 0.9f, 0.9f, p);
        }

        // Glowing head pixel
        using (var glow = new SKPaint { Color = new SKColor(accent.R, accent.G, accent.B, 140), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4f) })
            canvas.DrawCircle(headX, bounds.MidY, 5.5f, glow);
        using (var head = new SKPaint { Color = SKColors.White, IsAntialias = true })
            canvas.DrawRoundRect(headX - 3f, bounds.MidY - 5f, 6f, 10f, 2f, 2f, head);
    }

    private static void RenderCometStyle(
        SKCanvas canvas, SKRect bounds, double progress, bool isPlaying, double phaseRadians, RgbColor accent, bool reduceMotion)
    {
        float padX = 5f;
        float startX = bounds.Left + padX;
        float endX = bounds.Right - padX;
        float cy = bounds.MidY;
        float headX = startX + (float)((endX - startX) * progress);

        using (var bg = new SKPaint { Color = new SKColor(255, 255, 255, 52), StrokeWidth = 2.6f, StrokeCap = SKStrokeCap.Round, IsAntialias = true })
            canvas.DrawLine(startX, cy, endX, cy, bg);

        if (headX > startX + 2f)
        {
            using var tailGrad = SKShader.CreateLinearGradient(
                new SKPoint(startX, cy),
                new SKPoint(headX, cy),
                [new SKColor(accent.R, accent.G, accent.B, 90), new SKColor(accent.R, accent.G, accent.B, 255), SKColors.White],
                [0f, 0.82f, 1f],
                SKShaderTileMode.Clamp);
            using var tail = new SKPaint { Shader = tailGrad, StrokeWidth = 3.4f, StrokeCap = SKStrokeCap.Round, IsAntialias = true };
            canvas.DrawLine(startX, cy, headX, cy, tail);

            // Shed sparks behind comet head when playing
            if (isPlaying && !reduceMotion)
            {
                for (int i = 1; i <= 5; i++)
                {
                    float t = (float)((phaseRadians * 0.45 + i * 0.21) % 1.0);
                    float sx = headX - t * 34f;
                    if (sx < startX) continue;
                    float sy = cy + MathF.Sin(i * 2.3f + (float)phaseRadians) * (4.5f * t);
                    using var sp = new SKPaint { Color = new SKColor(accent.R, accent.G, accent.B, (byte)(220 * (1f - t))), IsAntialias = true };
                    canvas.DrawCircle(sx, sy, 1.8f * (1f - t * 0.5f), sp);
                }
            }
        }

        float pulse = (isPlaying && !reduceMotion) ? 1f + 0.18f * MathF.Sin((float)phaseRadians * 2f) : 1f;
        using (var halo = new SKPaint { Color = new SKColor(accent.R, accent.G, accent.B, 140), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4.5f) })
            canvas.DrawCircle(headX, cy, 5.5f * pulse, halo);
        using (var core = new SKPaint { Color = SKColors.White, IsAntialias = true })
            canvas.DrawCircle(headX, cy, 3.6f * pulse, core);
    }

    private static void RenderSongShapeStyle(SKCanvas canvas, SKRect bounds, double progress, RgbColor accent)
    {
        float padX = 4f;
        float startX = bounds.Left + padX;
        float endX = bounds.Right - padX;
        float span = Math.Max(1f, endX - startX);
        float headX = startX + (float)(span * progress);

        int barCount = Math.Clamp((int)(span / 6.5f), 20, 72);
        float step = span / barCount;
        float barW = Math.Clamp(step * 0.54f, 2.2f, 3.8f);
        float maxH = Math.Min(16f, bounds.Height * 0.78f);

        for (int i = 0; i < barCount; i++)
        {
            float x = startX + i * step;
            // Deterministic musical waveform envelope
            float norm = 0.25f + 0.75f * MathF.Abs(MathF.Sin(i * 0.52f) * MathF.Cos(i * 0.23f + 0.7f));
            float h = Math.Max(3f, maxH * norm);
            bool played = x <= headX;
            using var p = new SKPaint
            {
                Color = played ? new SKColor(accent.R, accent.G, accent.B, 245) : new SKColor(255, 255, 255, 62),
                IsAntialias = true
            };
            canvas.DrawRoundRect(x, bounds.MidY - h * 0.5f, barW, h, barW * 0.5f, barW * 0.5f, p);
        }
    }

    private static void RenderSimpleStyle(SKCanvas canvas, SKRect bounds, double progress, RgbColor accent)
    {
        float padX = 4f;
        float startX = bounds.Left + padX;
        float endX = bounds.Right - padX;
        float cy = bounds.MidY;
        float headX = startX + (float)((endX - startX) * progress);

        using (var bg = new SKPaint { Color = new SKColor(255, 255, 255, 58), StrokeWidth = 3.0f, StrokeCap = SKStrokeCap.Round, IsAntialias = true })
            canvas.DrawLine(startX, cy, endX, cy, bg);

        if (headX > startX)
        {
            using var fg = new SKPaint { Color = new SKColor(accent.R, accent.G, accent.B, 250), StrokeWidth = 3.2f, StrokeCap = SKStrokeCap.Round, IsAntialias = true };
            canvas.DrawLine(startX, cy, headX, cy, fg);
        }

        using var knob = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawCircle(headX, cy, 4.5f, knob);
    }

    private static void RenderHeartsStyle(SKCanvas canvas, SKRect bounds, double progress, RgbColor accent)
    {
        float padX = 8f;
        float startX = bounds.Left + padX;
        float endX = bounds.Right - padX;
        int count = Math.Clamp((int)((endX - startX) / 22f), 8, 18);
        float step = (endX - startX) / Math.Max(1, count - 1);
        double litExact = progress * count;

        for (int i = 0; i < count; i++)
        {
            float cx = startX + i * step;
            float cy = bounds.MidY;
            float fillAmount = (float)Math.Clamp(litExact - i, 0.0, 1.0);
            DrawHeart(canvas, cx, cy, 5.8f, accent, fillAmount);
        }
    }

    private static void DrawHeart(SKCanvas canvas, float cx, float cy, float size, RgbColor accent, float fillAmount)
    {
        using var path = new SKPath();
        path.MoveTo(cx, cy + size * 0.75f);
        path.CubicTo(cx - size * 1.15f, cy + size * 0.05f, cx - size * 1.05f, cy - size * 0.95f, cx, cy - size * 0.32f);
        path.CubicTo(cx + size * 1.05f, cy - size * 0.95f, cx + size * 1.15f, cy + size * 0.05f, cx, cy + size * 0.75f);
        path.Close();

        using var empty = new SKPaint { Color = new SKColor(255, 255, 255, 58), IsAntialias = true };
        canvas.DrawPath(path, empty);

        if (fillAmount > 0.01f)
        {
            canvas.Save();
            canvas.ClipRect(new SKRect(cx - size * 1.3f, cy - size * 1.2f, cx - size * 1.3f + size * 2.6f * fillAmount, cy + size * 1.2f));
            using var filled = new SKPaint { Color = new SKColor(accent.R, accent.G, accent.B, 250), IsAntialias = true };
            canvas.DrawPath(path, filled);
            canvas.Restore();
        }
    }

    private static void DrawVerticalPillHead(SKCanvas canvas, float headX, float centerY, float boundsHeight)
    {
        float thumbW = 3.8f;
        float thumbH = Math.Min(15f, boundsHeight * 0.80f);
        var thumbRect = new SKRect(headX - thumbW * 0.5f, centerY - thumbH * 0.5f, headX + thumbW * 0.5f, centerY + thumbH * 0.5f);
        using var thumbPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawRoundRect(thumbRect, thumbW * 0.5f, thumbW * 0.5f, thumbPaint);
    }

    public static double HitTestProgress(SKRect bounds, float pointerX)
    {
        float padX = 4f;
        float startX = bounds.Left + padX;
        float trackLen = Math.Max(1f, bounds.Width - padX * 2f);
        return Math.Clamp((pointerX - startX) / trackLen, 0.0, 1.0);
    }
}
