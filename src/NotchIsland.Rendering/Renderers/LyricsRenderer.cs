using NotchIsland.Core.Models;
using NotchIsland.Core.Physics;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

/// <summary>
/// Apple Music–style synchronized lyrics renderer matching the user's screen recording:
/// - Top-anchored active lyric with smooth left-to-right bright white karaoke fill sweep (feathered edge)
/// - Spring-physics smooth upward glide when advancing to the next line
/// - Progressive Gaussian depth blur + progressive opacity fade on upcoming lines below
/// - Click-to-seek hit-test rects for every rendered line
/// </summary>
public sealed class LyricsRenderer
{
    public readonly record struct LineHitRegion(int LineIndex, TimeSpan Timestamp, SKRect Bounds);

    private readonly SpringValue _scrollOffsetY = new(0, stiffness: 170, damping: 24, epsilon: 0.25);
    private readonly List<LineHitRegion> _lastHitRegions = [];
    private string _lastTrackKey = string.Empty;
    private float _manualWheelOffset;
    private DateTime _lastWheelInteractionUtc = DateTime.MinValue;

    public IReadOnlyList<LineHitRegion> HitRegions => _lastHitRegions;

    public void AddWheelScroll(float deltaPx)
    {
        _manualWheelOffset = Math.Clamp(_manualWheelOffset - deltaPx, -120f, 360f);
        _lastWheelInteractionUtc = DateTime.UtcNow;
    }

    public TimeSpan? HitTestSeekTimestamp(float x, float y)
    {
        foreach (var hr in _lastHitRegions)
        {
            if (hr.Bounds.Contains(x, y))
                return hr.Timestamp;
        }
        return null;
    }

    public void Render(
        SKCanvas canvas,
        SKRect viewport,
        LyricsTrack track,
        TimeSpan playbackPosition,
        double dtSeconds,
        string fontFamilyName,
        bool reduceMotion,
        bool highContrast,
        int preferredFontSizePx = 19,
        bool syncEnabled = true,
        bool showUpcomingLyrics = true)
    {
        _lastHitRegions.Clear();
        if (!track.HasLyrics || viewport.Width < 40 || viewport.Height < 24) return;

        bool trackChanged = !string.Equals(_lastTrackKey, track.TrackKey, StringComparison.Ordinal);
        if (trackChanged)
        {
            _lastTrackKey = track.TrackKey;
            _manualWheelOffset = 0;
        }

        // Static / unsynchronized lyrics mode: render cleanly as readable static lyrics (never pretend to be time-synced!)
        if (!track.IsSynced || !syncEnabled)
        {
            RenderStaticLyrics(canvas, viewport, track, fontFamilyName, preferredFontSizePx, highContrast);
            return;
        }

        // Gently return manual scroll back to auto-follow after 4 seconds
        if (Math.Abs(_manualWheelOffset) > 0.5f && (DateTime.UtcNow - _lastWheelInteractionUtc).TotalSeconds > 4.0)
        {
            _manualWheelOffset *= (float)Math.Exp(-6.0 * Math.Clamp(dtSeconds, 0.001, 0.05));
            if (Math.Abs(_manualWheelOffset) < 0.5f) _manualWheelOffset = 0;
        }

        var (activeIdx, lineProgress) = track.EvaluateAt(playbackPosition);
        if (activeIdx < 0) activeIdx = 0;

        float fontSize = Math.Clamp(preferredFontSizePx, 14f, 28f);
        float lineHeight = fontSize * 1.18f;
        float stanzaGap = fontSize * 0.68f;
        float maxTextWidth = Math.Max(60f, viewport.Width - 16f);

        using var typeface = ResolveBoldTypeface(fontFamilyName);
        using var font = new SKFont(typeface, fontSize) { Subpixel = true };

        // Pre-wrap and lay out lines around the active index so scroll target Y is exact
        var layouts = new List<(int Index, List<string> SubLines, float TopY, float Height)>(track.Lines.Count);
        float cursorY = 0f;
        float activeTopY = 0f;

        for (int i = 0; i < track.Lines.Count; i++)
        {
            var wrapped = WrapText(track.Lines[i].Text, font, maxTextWidth);
            float h = wrapped.Count * lineHeight;
            if (i == activeIdx) activeTopY = cursorY;
            layouts.Add((i, wrapped, cursorY, h));
            cursorY += h + stanzaGap;
        }

        _scrollOffsetY.SetTarget(activeTopY, snapImmediately: trackChanged);
        _scrollOffsetY.Step(dtSeconds, reduceMotion);

        float scrollY = (float)_scrollOffsetY.Value + _manualWheelOffset;
        float originX = viewport.Left + 4f;
        float topAnchorY = viewport.Top + 6f;

        canvas.Save();
        canvas.ClipRect(viewport);

        foreach (var (idx, subLines, rawTopY, blockH) in layouts)
        {
            float drawTopY = topAnchorY + rawTopY - scrollY;
            float drawBottomY = drawTopY + blockH;

            // Cull off-viewport blocks
            if (drawBottomY < viewport.Top - 24f || drawTopY > viewport.Bottom + 24f)
                continue;

            int distance = idx - activeIdx;
            var hitRect = new SKRect(originX - 4f, drawTopY - 2f, viewport.Right, drawBottomY + 4f);
            _lastHitRegions.Add(new LineHitRegion(idx, track.Lines[idx].Timestamp, hitRect));

            if (distance == 0)
            {
                // ACTIVE LINE: Razor-sharp (0 blur), smooth left-to-right bright white karaoke fill sweep!
                DrawKaraokeSweptBlock(canvas, font, subLines, originX, drawTopY, lineHeight, lineProgress, highContrast);
            }
            else if (showUpcomingLyrics || distance < 0)
            {
                // UPCOMING / PAST LINES: Progressive Gaussian depth blur + progressive opacity fade!
                int absDist = Math.Abs(distance);
                float blurSigma = reduceMotion
                    ? Math.Min(1.2f, absDist * 0.4f)
                    : Math.Clamp(0.75f + (absDist - 1) * 0.72f, 0.75f, 3.6f);

                byte alpha = absDist switch
                {
                    1 => highContrast ? (byte)155 : (byte)118,
                    2 => highContrast ? (byte)122 : (byte)88,
                    3 => highContrast ? (byte)96 : (byte)66,
                    4 => highContrast ? (byte)74 : (byte)48,
                    _ => highContrast ? (byte)56 : (byte)36
                };

                // Past lines above top edge fade faster as they scroll out
                if (distance < 0) alpha = (byte)(alpha * 0.45f);

                using var paint = new SKPaint
                {
                    Color = new SKColor(235, 238, 244, alpha),
                    IsAntialias = true,
                    MaskFilter = blurSigma > 0.1f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blurSigma) : null
                };

                float y = drawTopY + fontSize * 0.88f;
                foreach (var sub in subLines)
                {
                    canvas.DrawText(sub, originX, y, SKTextAlign.Left, font, paint);
                    y += lineHeight;
                }
            }
        }

        // Subtle bottom vignette mask so distant blurred lines melt smoothly into the dark card edge
        float fadeH = Math.Min(34f, viewport.Height * 0.22f);
        using var fadeShader = SKShader.CreateLinearGradient(
            new SKPoint(viewport.Left, viewport.Bottom - fadeH),
            new SKPoint(viewport.Left, viewport.Bottom),
            [new SKColor(10, 10, 14, 0), new SKColor(10, 10, 14, 155)],
            SKShaderTileMode.Clamp);
        using var fadePaint = new SKPaint { Shader = fadeShader };
        canvas.DrawRect(new SKRect(viewport.Left, viewport.Bottom - fadeH, viewport.Right, viewport.Bottom), fadePaint);

        canvas.Restore();
    }

    private void RenderStaticLyrics(
        SKCanvas canvas, SKRect viewport, LyricsTrack track, string fontFamilyName, int preferredFontSizePx, bool highContrast)
    {
        float fontSize = Math.Clamp(preferredFontSizePx - 2f, 13f, 24f);
        float lineHeight = fontSize * 1.32f;
        float maxW = Math.Max(60f, viewport.Width - 16f);
        using var typeface = ResolveBoldTypeface(fontFamilyName);
        using var font = new SKFont(typeface, fontSize) { Subpixel = true };
        using var badgeFont = new SKFont(SKTypeface.FromFamilyName("Consolas", SKFontStyle.Normal), 10.5f);

        canvas.Save();
        canvas.ClipRect(viewport);

        using (var badgePaint = new SKPaint { Color = new SKColor(186, 186, 198, 170), IsAntialias = true })
        {
            canvas.DrawText("STATIC LYRICS · SCROLL TO READ", viewport.Left + 4f, viewport.Top + 12f, SKTextAlign.Left, badgeFont, badgePaint);
        }

        using var textPaint = new SKPaint
        {
            Color = new SKColor(238, 240, 246, highContrast ? (byte)245 : (byte)215),
            IsAntialias = true
        };

        float y = viewport.Top + 32f - Math.Max(0f, _manualWheelOffset);
        foreach (var line in track.Lines)
        {
            var wrapped = WrapText(line.Text, font, maxW);
            foreach (var sub in wrapped)
            {
                if (y >= viewport.Top + 14f && y <= viewport.Bottom + 10f)
                    canvas.DrawText(sub, viewport.Left + 4f, y, SKTextAlign.Left, font, textPaint);
                y += lineHeight;
            }
            y += 6f;
        }
        canvas.Restore();
    }

    /// <summary>
    /// Draws a single active lyric block where a bright crisp white gradient sweeps continuously
    /// left-to-right across each wrapped sub-line (exact Apple Music word/syllable karaoke look).
    /// </summary>
    public static void DrawKaraokeSweptBlock(
        SKCanvas canvas,
        SKFont font,
        IReadOnlyList<string> subLines,
        float originX,
        float drawTopY,
        float lineHeight,
        double progress,
        bool highContrast)
    {
        progress = Math.Clamp(progress, 0.0, 1.0);
        var widths = new float[subLines.Count];
        float totalWidth = 0f;
        for (int i = 0; i < subLines.Count; i++)
        {
            widths[i] = Math.Max(1f, font.MeasureText(subLines[i]));
            totalWidth += widths[i];
        }

        float sweptTotalPx = (float)(totalWidth * progress);
        float consumedPx = 0f;
        float baselineY = drawTopY + font.Size * 0.88f;
        byte unplayedAlpha = highContrast ? (byte)150 : (byte)118;
        var litColor = SKColors.White;
        var dimColor = new SKColor(235, 238, 244, unplayedAlpha);

        for (int i = 0; i < subLines.Count; i++)
        {
            float w = widths[i];
            float localFill = sweptTotalPx - consumedPx;
            consumedPx += w;

            if (localFill <= -12f)
            {
                using var dimPaint = new SKPaint { Color = dimColor, IsAntialias = true };
                canvas.DrawText(subLines[i], originX, baselineY, SKTextAlign.Left, font, dimPaint);
            }
            else if (localFill >= w + 12f)
            {
                // Soft crisp white glow on active lit text
                using var glowPaint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, 42),
                    IsAntialias = true,
                    MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3.2f)
                };
                canvas.DrawText(subLines[i], originX, baselineY, SKTextAlign.Left, font, glowPaint);

                using var litPaint = new SKPaint { Color = litColor, IsAntialias = true };
                canvas.DrawText(subLines[i], originX, baselineY, SKTextAlign.Left, font, litPaint);
            }
            else
            {
                // Smooth feathered left-to-right karaoke gradient wipe right on the active syllable!
                const float feather = 18f;
                float x0 = originX + localFill - feather * 0.5f;
                float x1 = originX + localFill + feather * 0.5f;

                using var grad = SKShader.CreateLinearGradient(
                    new SKPoint(x0, baselineY),
                    new SKPoint(x1, baselineY),
                    [litColor, dimColor],
                    SKShaderTileMode.Clamp);

                using var sweepPaint = new SKPaint { Shader = grad, IsAntialias = true };
                canvas.DrawText(subLines[i], originX, baselineY, SKTextAlign.Left, font, sweepPaint);
            }

            baselineY += lineHeight;
        }
    }

    /// <summary>
    /// Compact single-line karaoke-swept lyric inside the resting Notch/Island pill
    /// between the album art thumbnail and the audio visualizer.
    /// </summary>
    public static void DrawRestingPillLyric(
        SKCanvas canvas,
        SKRect slotRect,
        string lyricText,
        double progress)
    {
        if (slotRect.Width < 36 || string.IsNullOrWhiteSpace(lyricText)) return;

        float fontSize = Math.Clamp(slotRect.Height * 0.44f, 11.5f, 14f);
        using var typeface = ResolveBoldTypeface("Segoe UI");
        using var font = new SKFont(typeface, fontSize) { Subpixel = true };

        string display = lyricText.Trim();
        float textW = font.MeasureText(display);

        // If longer than the resting slot, smoothly pan the text so the currently swept point stays visible!
        float scrollOffset = 0f;
        if (textW > slotRect.Width)
        {
            float maxShift = textW - slotRect.Width;
            scrollOffset = (float)(maxShift * Math.Clamp((progress - 0.15) / 0.70, 0.0, 1.0));
        }

        float drawX = textW <= slotRect.Width
            ? slotRect.MidX - textW * 0.5f
            : slotRect.Left - scrollOffset;
        float baselineY = slotRect.MidY + fontSize * 0.35f;

        canvas.Save();
        canvas.ClipRect(slotRect);

        float fillX = drawX + (float)(textW * Math.Clamp(progress, 0.0, 1.0));
        const float feather = 16f;
        using var grad = SKShader.CreateLinearGradient(
            new SKPoint(fillX - feather * 0.5f, baselineY),
            new SKPoint(fillX + feather * 0.5f, baselineY),
            [SKColors.White, new SKColor(225, 228, 236, 110)],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = grad, IsAntialias = true };
        canvas.DrawText(display, drawX, baselineY, SKTextAlign.Left, font, paint);

        canvas.Restore();
    }

    public static List<string> WrapText(string text, SKFont font, float maxWidth)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            result.Add(string.Empty);
            return result;
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string current = string.Empty;

        foreach (var word in words)
        {
            string candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
            if (font.MeasureText(candidate) <= maxWidth || string.IsNullOrEmpty(current))
            {
                current = candidate;
            }
            else
            {
                result.Add(current);
                current = word;
            }
        }

        if (!string.IsNullOrEmpty(current))
            result.Add(current);

        return result;
    }

    private static SKTypeface ResolveBoldTypeface(string familyHint)
    {
        var primary = familyHint.Split(',')[0].Trim();
        var tf = SKTypeface.FromFamilyName(primary, SKFontStyle.Bold);
        return tf ?? SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
    }
}
