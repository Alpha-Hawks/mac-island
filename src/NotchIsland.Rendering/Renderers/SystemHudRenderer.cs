using NotchIsland.Core.Models;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

public enum SystemHudKind
{
    None,
    Volume,
    Brightness
}

public sealed record SystemHudRenderState(
    SystemHudKind Kind,
    int TargetPercent,
    double AnimatedFill, // 0..1 spring-smoothed
    bool IsMuted,
    double SunAngleRadians,
    RgbColor AccentColor);

/// <summary>
/// Renders both:
/// 1) Right Side-Edge Concave Notch HUD (exact match to the user's vertical reference image)
/// 2) Top Island Horizontal Pill HUD (embedded smoothly inside the resting Mac Island)
/// </summary>
public static class SystemHudRenderer
{
    /// <summary>
    /// Draws the sleek vertical side-edge concave notch HUD attached flush to the right screen bezel.
    /// </summary>
    public static void RenderRightSideEdgeHud(
        SKCanvas canvas,
        float canvasWidth,
        float canvasHeight,
        float slideProgress, // 0 = hidden off right edge, 1 = fully visible
        SystemHudRenderState hud)
    {
        canvas.Clear(SKColors.Transparent);
        if (hud.Kind == SystemHudKind.None || slideProgress <= 0.01f) return;

        float pillW = 54f;
        float earY = 18f;
        float earX = 16f;
        float bodyH = Math.Min(196f, canvasHeight - earY * 2f - 8f);
        float topY = (canvasHeight - bodyH) * 0.5f;
        float botY = topY + bodyH;
        float rightEdge = canvasWidth;
        float offsetX = (1f - Math.Clamp(slideProgress, 0f, 1.05f)) * (pillW + 10f);
        float leftX = rightEdge - pillW + offsetX;
        float r = 18f;
        float ext = 1.32f;
        float span = r * ext;

        // Symmetric G2-continuous concave top & bottom Bezier ears + G2 squircle left corners
        using var borderPath = new SKPath();
        borderPath.MoveTo(rightEdge, topY - earY);

        // Top concave ear: vertical bezel -> diagonal midpoint -> horizontal top wall
        borderPath.CubicTo(
            rightEdge, topY - 0.62f * earY,
            rightEdge, topY - 0.28f * earY,
            rightEdge - 0.14f * earX, topY - 0.14f * earY);
        borderPath.CubicTo(
            rightEdge - 0.28f * earX, topY,
            rightEdge - 0.62f * earX, topY,
            rightEdge - earX, topY);

        borderPath.LineTo(leftX + span, topY);
        Geometry.IslandGeometry.AppendG2Corner(borderPath, leftX, topY, 1f, 0f, 0f, 1f, r, r, ext, ext);
        borderPath.LineTo(leftX, botY - span);
        Geometry.IslandGeometry.AppendG2Corner(borderPath, leftX, botY, 0f, -1f, 1f, 0f, r, r, ext, ext);
        borderPath.LineTo(rightEdge - earX, botY);

        // Bottom concave ear: exact vertical mirror of top concave ear
        borderPath.CubicTo(
            rightEdge - 0.62f * earX, botY,
            rightEdge - 0.28f * earX, botY,
            rightEdge - 0.14f * earX, botY + 0.14f * earY);
        borderPath.CubicTo(
            rightEdge, botY + 0.28f * earY,
            rightEdge, botY + 0.62f * earY,
            rightEdge, botY + earY);

        using var fillPath = new SKPath(borderPath);
        fillPath.LineTo(rightEdge + 4f, botY + earY);
        fillPath.LineTo(rightEdge + 4f, topY - earY);
        fillPath.Close();

        // Soft ambient shadow (clipped inside right screen edge)
        using (var shadow = new SKPaint
        {
            Color = new SKColor(0, 0, 0, 110),
            IsAntialias = true,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8f)
        })
        {
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, rightEdge, canvasHeight));
            canvas.DrawPath(fillPath, shadow);
            canvas.Restore();
        }

        // Clipped obsidian surface + exact 1px inner specular rim (zero outer dark fringing)
        canvas.Save();
        canvas.ClipPath(fillPath, SKClipOperation.Intersect, antialias: true);
        using (var bg = new SKPaint { Color = new SKColor(14, 14, 17, 248), IsAntialias = true })
        {
            canvas.DrawRect(0, 0, canvasWidth, canvasHeight, bg);
        }
        using (var rim = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 52),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        })
        {
            canvas.DrawPath(borderPath, rim);
        }
        canvas.Restore();

        float cx = leftX + pillW * 0.5f;

        // Top Icon (Dynamic Speaker or Rotating Sun)
        var iconCenter = new SKPoint(cx, topY + 26f);
        if (hud.Kind == SystemHudKind.Volume)
            DrawSpeakerIcon(canvas, iconCenter, 19f, hud.TargetPercent, hud.IsMuted);
        else
            DrawSunIcon(canvas, iconCenter, 19f, hud.SunAngleRadians);

        // Vertical Rounded Capsule Progress Bar (matching Image 3!)
        float barW = 7f;
        float barTop = topY + 48f;
        float barBottom = botY - 30f;
        float barH = Math.Max(20f, barBottom - barTop);
        var trackRect = new SKRect(cx - barW * 0.5f, barTop, cx + barW * 0.5f, barBottom);

        using (var trackPaint = new SKPaint { Color = new SKColor(72, 72, 78, 220), IsAntialias = true })
        {
            canvas.DrawRoundRect(trackRect, barW * 0.5f, barW * 0.5f, trackPaint);
        }

        float fillFrac = hud.IsMuted ? 0f : Math.Clamp((float)hud.AnimatedFill, 0f, 1f);
        if (fillFrac > 0.005f)
        {
            float fillH = Math.Max(barW, barH * fillFrac);
            var fillRect = new SKRect(cx - barW * 0.5f, barBottom - fillH, cx + barW * 0.5f, barBottom);
            using var fillPaint = new SKPaint
            {
                Color = new SKColor(hud.AccentColor.R, hud.AccentColor.G, hud.AccentColor.B, 255),
                IsAntialias = true
            };
            canvas.DrawRoundRect(fillRect, barW * 0.5f, barW * 0.5f, fillPaint);
        }

        // Crisp subtle percentage at bottom
        using var tf = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
        using var font = new SKFont(tf, 10.5f);
        using var txtPaint = new SKPaint { Color = new SKColor(198, 198, 206), IsAntialias = true };
        string pctLabel = hud.IsMuted ? "MUTE" : $"{hud.TargetPercent}%";
        canvas.DrawText(pctLabel, cx, botY - 12f, SKTextAlign.Center, font, txtPaint);
    }

    /// <summary>
    /// Draws the horizontal Top Island Pill HUD directly inside the morphed resting notch/island.
    /// </summary>
    public static void RenderTopIslandHud(SKCanvas canvas, SKRect rect, SystemHudRenderState hud)
    {
        float padX = 16f;
        var iconCenter = new SKPoint(rect.Left + padX + 10f, rect.MidY);
        if (hud.Kind == SystemHudKind.Volume)
            DrawSpeakerIcon(canvas, iconCenter, 17f, hud.TargetPercent, hud.IsMuted);
        else
            DrawSunIcon(canvas, iconCenter, 17f, hud.SunAngleRadians);

        // Right-aligned tabular percentage
        using var tf = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
        using var font = new SKFont(tf, 12.5f);
        string pctText = hud.IsMuted ? "Mute" : $"{hud.TargetPercent}%";
        float pctW = Math.Max(34f, font.MeasureText(pctText));
        using var txtPaint = new SKPaint
        {
            Color = hud.IsMuted ? new SKColor(248, 113, 113) : new SKColor(238, 238, 244),
            IsAntialias = true
        };
        canvas.DrawText(pctText, rect.Right - padX, rect.MidY + font.Size * 0.35f, SKTextAlign.Right, font, txtPaint);

        // Animated horizontal capsule progress bar in center
        float barLeft = iconCenter.X + 20f;
        float barRight = rect.Right - padX - pctW - 12f;
        if (barRight - barLeft < 24f) return;

        float barH = 6.5f;
        var trackRect = new SKRect(barLeft, rect.MidY - barH * 0.5f, barRight, rect.MidY + barH * 0.5f);
        using (var trackPaint = new SKPaint { Color = new SKColor(72, 72, 78, 210), IsAntialias = true })
        {
            canvas.DrawRoundRect(trackRect, barH * 0.5f, barH * 0.5f, trackPaint);
        }

        float fillFrac = hud.IsMuted ? 0f : Math.Clamp((float)hud.AnimatedFill, 0f, 1f);
        if (fillFrac > 0.005f)
        {
            float fillW = Math.Max(barH, (barRight - barLeft) * fillFrac);
            var fillRect = new SKRect(barLeft, rect.MidY - barH * 0.5f, barLeft + fillW, rect.MidY + barH * 0.5f);
            using var fillPaint = new SKPaint
            {
                Color = new SKColor(hud.AccentColor.R, hud.AccentColor.G, hud.AccentColor.B, 255),
                IsAntialias = true
            };
            canvas.DrawRoundRect(fillRect, barH * 0.5f, barH * 0.5f, fillPaint);
        }
    }

    public static void DrawSpeakerIcon(SKCanvas canvas, SKPoint center, float size, int percent, bool isMuted)
    {
        float s = size / 24f;
        canvas.Save();
        canvas.Translate(center.X - size * 0.5f, center.Y - size * 0.5f);
        canvas.Scale(s, s);

        using var stroke = new SKPaint
        {
            Color = (isMuted || percent <= 0) ? new SKColor(248, 113, 113) : SKColors.White,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.0f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        // Speaker cone
        using var cone = new SKPath();
        cone.MoveTo(11, 5);
        cone.LineTo(6, 9);
        cone.LineTo(2, 9);
        cone.LineTo(2, 15);
        cone.LineTo(6, 15);
        cone.LineTo(11, 19);
        cone.Close();
        canvas.DrawPath(cone, stroke);

        if (isMuted || percent <= 0)
        {
            canvas.DrawLine(16, 9, 22, 15, stroke);
            canvas.DrawLine(22, 9, 16, 15, stroke);
        }
        else
        {
            if (percent >= 1)
            {
                using var arc1 = new SKPath();
                arc1.AddArc(new SKRect(11, 8, 17, 16), -45, 90);
                canvas.DrawPath(arc1, stroke);
            }
            if (percent >= 55)
            {
                using var arc2 = new SKPath();
                arc2.AddArc(new SKRect(11, 4.5f, 21, 19.5f), -45, 90);
                canvas.DrawPath(arc2, stroke);
            }
        }

        canvas.Restore();
    }

    public static void DrawSunIcon(SKCanvas canvas, SKPoint center, float size, double angleRadians)
    {
        float r = size * 0.21f;
        float innerRay = size * 0.34f;
        float outerRay = size * 0.48f;

        using var stroke = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.7f,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };

        canvas.DrawCircle(center, r, stroke);
        for (int i = 0; i < 8; i++)
        {
            double a = angleRadians + i * (Math.PI / 4.0);
            float cos = (float)Math.Cos(a);
            float sin = (float)Math.Sin(a);
            canvas.DrawLine(
                center.X + cos * innerRay,
                center.Y + sin * innerRay,
                center.X + cos * outerRay,
                center.Y + sin * outerRay,
                stroke);
        }
    }
}
