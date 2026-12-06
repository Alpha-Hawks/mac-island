using NotchIsland.Core.Models;
using NotchIsland.Rendering.Geometry;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

public sealed class IslandRenderFrame
{
    public float BodyWidth { get; init; } = 216f;
    public float BodyHeight { get; init; } = 36f;
    public float TopOffset { get; init; } = 0f;
    public IslandShape Shape { get; init; } = IslandShape.Notch;
    public float CornersPercent { get; init; } = 100f;
    public float? ExplicitCornerRadiusPx { get; init; }
    public float EdgeCurvature { get; init; } = 1.0f;
    public float HorizontalCurvature { get; init; } = 1.0f;
    public float VerticalCurvature { get; init; } = 1.0f;
    public float MorphProgress { get; init; }
    public SurfaceTheme Surface { get; init; } = SurfaceTheme.Glass;
    public RgbColor AccentColor { get; init; } = new(255, 255, 255);
    public bool IsExpanded { get; init; }
    public bool IsSlimStrip { get; init; }
    public IslandTabId ActiveTab { get; init; } = IslandTabId.Music;
    public MusicBackdropMode MusicBackdrop { get; init; } = MusicBackdropMode.DynamicGlow;
    public bool DynamicAlbumColors { get; init; } = true;
    public int AmbientGlowIntensity { get; init; } = 70;
    public int MusicBackgroundBlurPx { get; init; } = 18;
    public VisualizerStyle VisualizerStyle { get; init; } = VisualizerStyle.Pixels;
    public RestingContentMode RestingMode { get; init; } = RestingContentMode.Nothing;
    public PetKind PetKind { get; init; } = PetKind.Cat;
    public PetSpriteState? PetState { get; init; }

    public bool IsMediaActive { get; init; }
    public bool IsMediaPlaying { get; init; }
    public SKBitmap? AlbumArtBitmap { get; init; }
    public byte[]? AlbumArtBytes { get; init; }
    public AlbumPalette Palette { get; init; } = AlbumPalette.Default;
    public float[] VisualizerBands { get; init; } = [0.35f, 0.72f, 0.55f, 0.85f, 0.45f];
    public string? CurrentLyricText { get; init; }
    public double CurrentLyricProgress { get; init; }
    public SystemHudRenderState? ActiveTopHud { get; init; }
    public bool SuppressRestingContentForOverlay { get; init; }

    public bool IsRecording { get; init; }
    public string? RecordingElapsed { get; init; }
    public bool IsFocusTimerRunning { get; init; }
    public string? FocusTimerText { get; init; }
    public bool IsMicMutedInCall { get; init; }
    public bool IsCallActive { get; init; }
    public string? RestingClockText { get; init; }
    public string? RestingWeatherText { get; init; }
    public string? RestingStatsText { get; init; }
    public TransientNotice? ActiveNotice { get; init; }
    public AiAgentActivity? ActiveAiAgent { get; init; }
    public bool HighContrast { get; init; }

    // Live Inflated Desktop Backdrop for Signature Liquid Glass (zero pointer blur, zero side wall!)
    public SKBitmap? BackdropPixels { get; init; }
    public int BackdropPadLeft { get; init; }
    public int BackdropPadTop { get; init; }
    public int BackdropPadRight { get; init; }
    public int BackdropPadBottom { get; init; }
    public bool StaticFrostedGlassFallback { get; init; }
    public string? DebugLatencyLabel { get; init; }
}

/// <summary>
/// Unified SkiaSharp renderer for the live NotchPixel overlay AND the Settings Live Preview.
/// Draws the exact obsidian/dynamic-glow surface, hairline specular contour, resting album art,
/// Pixels/Bars audio visualizer, Pet sprite, Slim strip, and live resting activities.
/// </summary>
public static class IslandSurfaceRenderer
{
    public static bool IsLiquidGlassActive(IslandRenderFrame frame) =>
        frame.Surface is SurfaceTheme.Glass or SurfaceTheme.CandyGlass;

    public static void RenderSurface(SKCanvas canvas, float canvasWidth, float canvasHeight, IslandRenderFrame frame)
    {
        canvas.Clear(SKColors.Transparent);

        if (frame.IsSlimStrip)
        {
            RenderSlimStrip(canvas, canvasWidth, frame);
            return;
        }

        float morph = Math.Clamp(frame.MorphProgress > 0f || !frame.IsExpanded ? frame.MorphProgress : 1f, 0f, 1f);
        bool useLiquidGlass = IsLiquidGlassActive(frame);
        bool isCandyGlass = frame.Surface == SurfaceTheme.CandyGlass;
        bool isPureBlack = frame.Surface == SurfaceTheme.PureBlack;

        using var contour = IslandGeometry.BuildContour(
            canvasWidth,
            frame.BodyWidth,
            frame.BodyHeight,
            frame.TopOffset,
            frame.Shape,
            frame.CornersPercent,
            morph,
            frame.HorizontalCurvature,
            frame.VerticalCurvature,
            frame.ExplicitCornerRadiusPx,
            frame.EdgeCurvature);

        bool showMusicAmbient = frame.IsMediaActive
                                && frame.DynamicAlbumColors
                                && frame.ActiveTopHud is null
                                && frame.MusicBackdrop != MusicBackdropMode.MinimalObsidian
                                && !isPureBlack
                                && (!frame.IsExpanded || frame.ActiveTab == IslandTabId.Music);

        // 0. Exterior Shadow (PureBlack: NONE; Glass: ultra-soft ambient <=0.15 opacity, ZERO side wall!)
        if (useLiquidGlass)
        {
            LiquidGlassRenderer.RenderGlassAmbientShadow(canvas, contour, frame.Shape, canvasWidth, canvasHeight);
        }
        else if (!isPureBlack)
        {
            byte shadowAlpha = (byte)(68 + 46 * morph);
            float shadowBlur = 5.5f + 7.0f * morph;
            float shadowOffsetY = 1.6f + 3.2f * morph;
            using var shadowPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, shadowAlpha),
                IsAntialias = true,
                MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, shadowBlur)
            };
            canvas.Save();
            if (frame.Shape == IslandShape.Notch)
                canvas.ClipRect(new SKRect(0, 0, canvasWidth, canvasHeight));
            canvas.Translate(0, shadowOffsetY);
            canvas.DrawPath(contour.FillPath, shadowPaint);
            canvas.Restore();
        }

        // Everything inside the island silhouette is cleanly anti-aliased & clipped to the G2 contour
        canvas.Save();
        canvas.ClipPath(contour.FillPath, SKClipOperation.Intersect, antialias: true);

        var (baseFill, edgeTint, softOverlay) = ResolveSurfaceColors(frame.Surface);

        if (useLiquidGlass)
        {
            // 1A. Baked Signature Liquid Glass (thick liquid lens, C1 smooth bezel, zero RGB fringe, zero side wall!)
            LiquidGlassRenderer.RenderSignatureGlass(
                canvas,
                contour,
                frame.BackdropPixels,
                frame.BackdropPadLeft,
                frame.BackdropPadTop,
                frame.BackdropPadRight,
                frame.BackdropPadBottom,
                canvasWidth,
                canvasHeight,
                isCandyGlass,
                frame.StaticFrostedGlassFallback);
        }
        else
        {
            // 1B. Standard Surface Theme Fill (Black / PureBlack #000 / PureWhite / Graphite / Acrylic / Soft themes)
            using (var basePaint = new SKPaint { Color = baseFill, IsAntialias = true })
            {
                canvas.DrawRect(0, 0, canvasWidth, canvasHeight, basePaint);
            }

            if (softOverlay.Alpha > 0)
            {
                using var grad = SKShader.CreateLinearGradient(
                    new SKPoint(contour.ContentBounds.Left, contour.ContentBounds.Top),
                    new SKPoint(contour.ContentBounds.Right, contour.ContentBounds.Bottom),
                    [softOverlay, softOverlay.WithAlpha((byte)(softOverlay.Alpha / 3))],
                    SKShaderTileMode.Clamp);
                using var sp = new SKPaint { Shader = grad, IsAntialias = true };
                canvas.DrawRect(0, 0, canvasWidth, canvasHeight, sp);
            }

            if (frame.Surface is SurfaceTheme.Acrylic or SurfaceTheme.Black or SurfaceTheme.Graphite)
            {
                float sheenH = Math.Min(32f, contour.ContentBounds.Height * 0.38f);
                using var sheenGrad = SKShader.CreateLinearGradient(
                    new SKPoint(0, contour.ContentBounds.Top),
                    new SKPoint(0, contour.ContentBounds.Top + sheenH),
                    [new SKColor(255, 255, 255, 10), new SKColor(255, 255, 255, 0)],
                    SKShaderTileMode.Clamp);
                using var sheenPaint = new SKPaint { Shader = sheenGrad, IsAntialias = true };
                canvas.DrawRect(0, contour.ContentBounds.Top, canvasWidth, sheenH, sheenPaint);
            }
        }

        // 2. Subtle dynamic album-color illumination behind Music (kept delicate on Glass so lens refraction shines!)
        if (showMusicAmbient && frame.AmbientGlowIntensity > 0)
        {
            float intensity = (frame.AmbientGlowIntensity / 100f) * (useLiquidGlass ? 0.42f : 1.0f);
            DrawAmbientMediaBackdrop(canvas, contour.ContentBounds, frame, intensity);
        }

        // 3. Resting content (skipped when Expanded or when Smart Notification Banner WPF overlay is active)
        if (!frame.IsExpanded && !frame.SuppressRestingContentForOverlay)
        {
            RenderRestingContent(canvas, contour.ContentBounds, frame);
        }

        // 4. Optional Debug Latency Readout (when toggled via Ctrl+Alt+D)
        if (!string.IsNullOrWhiteSpace(frame.DebugLatencyLabel))
        {
            using var tf = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
            using var df = new SKFont(tf, 9.5f);
            using var dp = new SKPaint { Color = new SKColor(125, 211, 252, 220), IsAntialias = true };
            canvas.DrawText(frame.DebugLatencyLabel, contour.ContentBounds.Left + 10f, contour.ContentBounds.Bottom - 5f, SKTextAlign.Left, df, dp);
        }

        // 5. Contour border:
        // - PureBlack: NO stroke at all (true OLED #000)
        // - Glass / CandyGlass: ultra-subtle <= 0.5 DIP constant hairline at <= 10% white (NO colored/dark rim!)
        // - Other surfaces: crisp 1px inner-aligned translucent hairline
        if (useLiquidGlass)
        {
            LiquidGlassRenderer.RenderGlassSubtleHairline(canvas, contour, isCandyGlass);
        }
        else if (!isPureBlack)
        {
            byte borderAlpha = frame.HighContrast ? (byte)128 : edgeTint.Alpha;
            using var rimShader = SKShader.CreateLinearGradient(
                new SKPoint(contour.ContentBounds.Left, contour.ContentBounds.Top),
                new SKPoint(contour.ContentBounds.Left, contour.ContentBounds.Bottom),
                [
                    edgeTint.WithAlpha((byte)Math.Min(255, borderAlpha + 28)),
                    edgeTint.WithAlpha((byte)Math.Max(14, borderAlpha - 6)),
                    edgeTint.WithAlpha((byte)Math.Min(255, borderAlpha + 10))
                ],
                [0f, 0.55f, 1f],
                SKShaderTileMode.Clamp);

            using var borderPaint = new SKPaint
            {
                Shader = rimShader,
                StrokeWidth = 2.0f,
                StrokeJoin = SKStrokeJoin.Round,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };
            canvas.DrawPath(contour.BorderPath, borderPaint);
        }

        canvas.Restore();
    }

    public static (SKColor BaseFill, SKColor EdgeTint, SKColor SoftOverlay) ResolveSurfaceColors(SurfaceTheme theme) => theme switch
    {
        SurfaceTheme.PureBlack => (new SKColor(0, 0, 0, 255), SKColors.Transparent, SKColors.Transparent),
        SurfaceTheme.PureWhite => (new SKColor(246, 246, 249, 246), new SKColor(0, 0, 0, 45), new SKColor(255, 255, 255, 30)),
        SurfaceTheme.Graphite => (new SKColor(30, 30, 35, 248), new SKColor(255, 255, 255, 44), new SKColor(120, 125, 140, 20)),
        SurfaceTheme.Glass => (new SKColor(16, 18, 24, 180), new SKColor(255, 255, 255, 24), SKColors.Transparent),
        SurfaceTheme.Acrylic => (new SKColor(22, 22, 26, 212), new SKColor(255, 255, 255, 48), new SKColor(255, 255, 255, 16)),
        SurfaceTheme.Rose => (new SKColor(34, 18, 26, 244), new SKColor(244, 114, 182, 115), new SKColor(244, 114, 182, 58)),
        SurfaceTheme.Lavender => (new SKColor(24, 20, 38, 244), new SKColor(196, 181, 253, 115), new SKColor(167, 139, 250, 56)),
        SurfaceTheme.Peach => (new SKColor(36, 24, 18, 244), new SKColor(253, 186, 116, 115), new SKColor(251, 146, 60, 54)),
        SurfaceTheme.Sakura => (new SKColor(36, 22, 30, 242), new SKColor(251, 207, 232, 120), new SKColor(249, 168, 212, 62)),
        SurfaceTheme.CandyGlass => (new SKColor(24, 18, 34, 192), new SKColor(244, 168, 255, 46), new SKColor(232, 121, 249, 44)),
        // Soft near-black (distinct from true OLED #000 PureBlack!)
        _ => (new SKColor(15, 16, 20, 248), new SKColor(255, 255, 255, 36), SKColors.Transparent)
    };

    private static void RenderSlimStrip(SKCanvas canvas, float canvasWidth, IslandRenderFrame frame)
    {
        float stripW = Math.Clamp(frame.BodyWidth * 0.58f, 110f, 180f);
        float stripH = 4.5f;
        float left = (canvasWidth - stripW) * 0.5f;
        var rect = new SKRect(left, 0f, left + stripW, stripH);

        using var path = new SKPath();
        path.AddRoundRect(new SKRoundRect(rect, 3f));

        using var fill = new SKPaint
        {
            Color = frame.IsRecording
                ? new SKColor(239, 68, 68, 235)
                : frame.IsMediaPlaying
                    ? new SKColor(frame.Palette.AccentVisualizer.R, frame.Palette.AccentVisualizer.G, frame.Palette.AccentVisualizer.B, 185)
                    : new SKColor(220, 224, 230, 120),
            IsAntialias = true
        };
        canvas.DrawPath(path, fill);
    }

    private static void DrawAmbientMediaBackdrop(SKCanvas canvas, SKRect rect, IslandRenderFrame frame, float intensityScale = 1.0f)
    {
        float bgBlur = Math.Clamp(frame.MusicBackgroundBlurPx, 0, 36);
        var fullRect = new SKRect(rect.Left - 36f, rect.Top, rect.Right + 36f, rect.Bottom);

        if (frame.MusicBackdrop == MusicBackdropMode.FullBlurredArt && frame.AlbumArtBitmap is not null)
        {
            float blurSigma = Math.Max(10f, bgBlur);
            using var blurPaint = new SKPaint
            {
                IsAntialias = true,
                Color = new SKColor(255, 255, 255, (byte)Math.Clamp(230 * intensityScale, 60, 240)),
                ImageFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma, SKShaderTileMode.Clamp)
            };
            canvas.DrawBitmap(frame.AlbumArtBitmap, rect, blurPaint);

            using var scrim = new SKPaint { Color = new SKColor(8, 8, 12, (byte)Math.Clamp(156 - 20 * intensityScale, 110, 175)) };
            canvas.DrawRect(rect, scrim);
            return;
        }

        // Optional softly diffused blurred album-art color field illuminating the glass from behind
        if (frame.AlbumArtBitmap is not null && bgBlur > 0.5f && frame.IsExpanded)
        {
            using var diffusedPaint = new SKPaint
            {
                IsAntialias = true,
                Color = new SKColor(255, 255, 255, (byte)Math.Clamp(58 * intensityScale, 14, 72)),
                ImageFilter = SKImageFilter.CreateBlur(Math.Max(12f, bgBlur * 1.15f), Math.Max(12f, bgBlur * 1.15f), SKShaderTileMode.Clamp)
            };
            canvas.DrawBitmap(frame.AlbumArtBitmap, fullRect, diffusedPaint);
        }

        // Dynamic multi-field ambient illumination derived from K-Means extracted album colors
        var p = frame.Palette.PrimaryGlow;
        var s = frame.Palette.SecondaryGlow;
        var a = frame.Palette.AccentVisualizer;
        float m = Math.Clamp(frame.MorphProgress, 0f, 1f);

        // Soft diagonal base album-color wash
        using (var washShader = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top),
            new SKPoint(rect.Right, rect.Bottom),
            [
                new SKColor(p.R, p.G, p.B, (byte)Math.Clamp((76 + 34 * m) * intensityScale, 0, 155)),
                new SKColor(s.R, s.G, s.B, (byte)Math.Clamp((58 + 26 * m) * intensityScale, 0, 130))
            ],
            SKShaderTileMode.Clamp))
        using (var washPaint = new SKPaint { Shader = washShader, IsAntialias = true })
        {
            canvas.DrawRect(fullRect, washPaint);
        }

        // Left primary glow field (illuminates behind album artwork!)
        float r1 = Math.Max(rect.Width * 0.68f, 110f);
        byte a1 = (byte)Math.Clamp((126 + 44 * m) * intensityScale, 0, 195);
        using (var g1 = SKShader.CreateRadialGradient(
            new SKPoint(rect.Left + rect.Width * 0.24f, rect.Top + rect.Height * 0.42f),
            r1,
            [new SKColor(p.R, p.G, p.B, a1), new SKColor(p.R, p.G, p.B, (byte)(a1 / 3)), new SKColor(p.R, p.G, p.B, 0)],
            [0f, 0.56f, 1f],
            SKShaderTileMode.Clamp))
        using (var paint1 = new SKPaint { Shader = g1, IsAntialias = true })
        {
            canvas.DrawRect(fullRect, paint1);
        }

        // Right secondary complementary color field
        float r2 = Math.Max(rect.Width * 0.62f, 100f);
        byte a2 = (byte)Math.Clamp((108 + 38 * m) * intensityScale, 0, 175);
        using (var g2 = SKShader.CreateRadialGradient(
            new SKPoint(rect.Left + rect.Width * 0.72f, rect.Top + rect.Height * 0.28f),
            r2,
            [new SKColor(s.R, s.G, s.B, a2), new SKColor(s.R, s.G, s.B, (byte)(a2 / 3)), new SKColor(s.R, s.G, s.B, 0)],
            [0f, 0.56f, 1f],
            SKShaderTileMode.Clamp))
        using (var paint2 = new SKPaint { Shader = g2, IsAntialias = true })
        {
            canvas.DrawRect(fullRect, paint2);
        }

        // Subtle luminous accent bloom near top-center for glass depth
        float r3 = Math.Max(rect.Width * 0.40f, 72f);
        byte a3 = (byte)Math.Clamp(44 * intensityScale, 0, 68);
        using (var g3 = SKShader.CreateRadialGradient(
            new SKPoint(rect.MidX, rect.Top + rect.Height * 0.16f),
            r3,
            [new SKColor(a.R, a.G, a.B, a3), new SKColor(a.R, a.G, a.B, 0)],
            SKShaderTileMode.Clamp))
        using (var paint3 = new SKPaint { Shader = g3, IsAntialias = true })
        {
            canvas.DrawRect(fullRect, paint3);
        }

        // High-contrast bottom vignette guaranteeing crisp readability for white typography & controls
        using var bottomFade = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top + rect.Height * 0.35f),
            new SKPoint(rect.Left, rect.Bottom),
            [new SKColor(8, 8, 12, 18), new SKColor(8, 8, 12, (byte)Math.Clamp(128 * intensityScale + 24, 32, 152))],
            SKShaderTileMode.Clamp);
        using var fadePaint = new SKPaint { Shader = bottomFade };
        canvas.DrawRect(fullRect, fadePaint);
    }

    private static void RenderRestingContent(SKCanvas canvas, SKRect rect, IslandRenderFrame frame)
    {
        // Priority 0: Top Island System HUD (Volume / Brightness animation!)
        if (frame.ActiveTopHud is { Kind: not SystemHudKind.None } hud)
        {
            SystemHudRenderer.RenderTopIslandHud(canvas, rect, hud);
            return;
        }

        // Priority 1: Active transient notice toast
        if (frame.ActiveNotice is not null)
        {
            DrawRestingNotice(canvas, rect, frame.ActiveNotice);
            return;
        }

        // Priority 2: Active screen recording badge
        if (frame.IsRecording)
        {
            DrawRecordingBadge(canvas, rect, frame.RecordingElapsed ?? "00:00");
            return;
        }

            // Priority 3: Compact responsive Media pill (Full-quality aspect-preserved Album Art + Pixels/Bars visualizer)
            if (frame.IsMediaActive)
            {
                float padX = Math.Clamp(rect.Height * 0.24f, 8f, 14f);
                float artSize = Math.Clamp(rect.Height - 10f, 18f, 56f);
                float artY = rect.MidY - artSize * 0.5f;
                var artRect = new SKRect(rect.Left + padX, artY, rect.Left + padX + artSize, artY + artSize);

                if (frame.AlbumArtBytes is { Length: > 16 })
                    AlbumArtworkRenderer.DrawArtworkFromBytes(canvas, artRect, frame.AlbumArtBytes, frame.Palette, Math.Clamp(artSize * 0.24f, 5f, 10f));
                else
                    DrawRoundedArtwork(canvas, artRect, frame.AlbumArtBitmap, frame.Palette, Math.Clamp(artSize * 0.24f, 5f, 10f));

                // Right-side audio visualizer (uses custom accent swatch if non-white, else album art accent)
                float vizW = Math.Clamp(artSize * 0.96f, 18f, 30f);
                float vizH = Math.Clamp(artSize * 0.72f, 13f, 22f);
                var vizRect = new SKRect(
                    rect.Right - padX - vizW,
                    rect.MidY - vizH * 0.5f,
                    rect.Right - padX,
                    rect.MidY + vizH * 0.5f);

                bool hasCustomAccent = frame.AccentColor != new RgbColor(255, 255, 255);
                var vRgb = hasCustomAccent ? frame.AccentColor : frame.Palette.AccentVisualizer;
                var vizColor = new SKColor(vRgb.R, vRgb.G, vRgb.B, frame.IsMediaPlaying ? (byte)245 : (byte)130);

            if (frame.VisualizerStyle == VisualizerStyle.Pixels)
                DrawPixelsVisualizer(canvas, vizRect, frame.VisualizerBands, vizColor, frame.IsMediaPlaying);
            else
                DrawBarsVisualizer(canvas, vizRect, frame.VisualizerBands, vizColor, frame.IsMediaPlaying);

            // Live karaoke-swept lyric line centered between album art and visualizer when available!
            if (!string.IsNullOrWhiteSpace(frame.CurrentLyricText))
            {
                float lyricLeft = artRect.Right + 10f;
                float lyricRight = vizRect.Left - 10f;
                if (lyricRight - lyricLeft > 42f)
                {
                    var lyricSlot = new SKRect(lyricLeft, rect.Top + 4f, lyricRight, rect.Bottom - 4f);
                    LyricsRenderer.DrawRestingPillLyric(canvas, lyricSlot, frame.CurrentLyricText, frame.CurrentLyricProgress);
                }
            }

            return;
        }

        // Priority 4: Running focus timer
        if (frame.IsFocusTimerRunning && !string.IsNullOrEmpty(frame.FocusTimerText))
        {
            DrawCenteredPillStatus(canvas, rect, "●", frame.FocusTimerText, new SKColor(245, 158, 11));
            return;
        }

        // Priority 5: Active call mic status
        if (frame.IsCallActive)
        {
            DrawCenteredPillStatus(
                canvas,
                rect,
                "●",
                frame.IsMicMutedInCall ? "Mic muted" : "Call live",
                frame.IsMicMutedInCall ? new SKColor(239, 68, 68) : new SKColor(34, 197, 94));
            return;
        }

        // Priority 6: AI agent running badge
        if (frame.ActiveAiAgent is not null && frame.ActiveAiAgent.Status == "running")
        {
            DrawCenteredPillStatus(canvas, rect, ">_", frame.ActiveAiAgent.AgentName, new SKColor(76, 195, 224));
            return;
        }

        // Priority 7: Resting content mode
        switch (frame.RestingMode)
        {
            case RestingContentMode.Pet when frame.PetState is not null:
                frame.PetState.Render(canvas, rect, frame.PetKind);
                break;
            case RestingContentMode.Clock:
                DrawCenteredPillStatus(canvas, rect, null, frame.RestingClockText ?? DateTime.Now.ToString("HH:mm"), SKColors.White);
                break;
            case RestingContentMode.Weather:
                DrawCenteredPillStatus(canvas, rect, null, frame.RestingWeatherText ?? "22° Clear", SKColors.White);
                break;
            case RestingContentMode.SystemStats:
                DrawCenteredPillStatus(canvas, rect, null, frame.RestingStatsText ?? "CPU 12%  RAM 64%", new SKColor(210, 214, 222));
                break;
            case RestingContentMode.Nothing:
            default:
                // Pure sleek minimal black pill/notch
                break;
        }
    }

    public static void DrawRoundedArtwork(SKCanvas canvas, SKRect rect, SKBitmap? bitmap, AlbumPalette palette, float radius)
    {
        if (bitmap is not null)
        {
            using var img = SKImage.FromBitmap(bitmap);
            AlbumArtworkRenderer.DrawArtwork(canvas, rect, img, palette, radius);
        }
        else
        {
            AlbumArtworkRenderer.DrawArtwork(canvas, rect, null, palette, radius);
        }
    }

    public static void DrawSynthwaveSunsetArt(SKCanvas canvas, SKRect rect, AlbumPalette? palette = null)
    {
        using var sky = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top),
            new SKPoint(rect.Left, rect.Bottom),
            [new SKColor(232, 62, 108), new SKColor(244, 114, 72), new SKColor(96, 20, 96)],
            [0f, 0.56f, 1f],
            SKShaderTileMode.Clamp);
        using var skyPaint = new SKPaint { Shader = sky, IsAntialias = true };
        canvas.DrawRect(rect, skyPaint);

        // Glowing golden half-sun
        float sunR = rect.Width * 0.25f;
        float horizonY = rect.Top + rect.Height * 0.62f;
        using (var sunPaint = new SKPaint { Color = new SKColor(255, 224, 96), IsAntialias = true })
        {
            canvas.Save();
            canvas.ClipRect(new SKRect(rect.Left, rect.Top, rect.Right, horizonY));
            canvas.DrawCircle(rect.MidX, horizonY + sunR * 0.08f, sunR, sunPaint);
            canvas.Restore();
        }

        // Deep violet water + horizontal reflection stripes
        using var waterPaint = new SKPaint { Color = new SKColor(42, 12, 66, 215) };
        canvas.DrawRect(new SKRect(rect.Left, horizonY, rect.Right, rect.Bottom), waterPaint);

        using var stripePaint = new SKPaint { Color = new SKColor(230, 82, 146, 150) };
        for (int i = 1; i <= 3; i++)
        {
            float y = horizonY + i * (rect.Height * 0.09f);
            canvas.DrawRect(new SKRect(rect.Left, y, rect.Right, y + Math.Max(1.2f, rect.Height * 0.025f)), stripePaint);
        }
    }

    /// <summary>
    /// 4-column x 5-row retro LED square pixel matrix visualizer (matches Screenshot 1 & Video f_0048).
    /// </summary>
    public static void DrawPixelsVisualizer(SKCanvas canvas, SKRect rect, float[] bands, SKColor color, bool isPlaying)
    {
        const int cols = 4;
        const int rows = 5;
        float gap = Math.Max(1.6f, rect.Width * 0.08f);
        float cellW = (rect.Width - gap * (cols - 1)) / cols;
        float cellH = (rect.Height - gap * (rows - 1)) / rows;
        float size = Math.Min(cellW, cellH);

        float totalW = cols * size + (cols - 1) * gap;
        float totalH = rows * size + (rows - 1) * gap;
        float originX = rect.Right - totalW;
        float originY = rect.Bottom - totalH;

        using var activePaint = new SKPaint { Color = color, IsAntialias = false };
        using var dimPaint = new SKPaint { Color = color.WithAlpha(35), IsAntialias = false };

        for (int c = 0; c < cols; c++)
        {
            float level = bands.Length > c ? bands[c] : 0.35f;
            int litRows = isPlaying
                ? Math.Clamp((int)Math.Ceiling(level * rows), 1, rows)
                : 1;

            for (int r = 0; r < rows; r++)
            {
                int fromBottom = rows - 1 - r;
                float x = originX + c * (size + gap);
                float y = originY + r * (size + gap);
                bool lit = fromBottom < litRows;
                if (lit)
                {
                    canvas.DrawRoundRect(x, y, size, size, 0.8f, 0.8f, activePaint);
                }
                else if (fromBottom == litRows && isPlaying)
                {
                    canvas.DrawRoundRect(x, y, size, size, 0.8f, 0.8f, dimPaint);
                }
            }
        }
    }

    /// <summary>
    /// 5 smooth vertical pill equalizer bars (matches Video f_0044 when "Bars" is selected).
    /// </summary>
    public static void DrawBarsVisualizer(SKCanvas canvas, SKRect rect, float[] bands, SKColor color, bool isPlaying)
    {
        const int bars = 5;
        float gap = Math.Max(2.2f, rect.Width * 0.11f);
        float barW = Math.Clamp((rect.Width - gap * (bars - 1)) / bars, 2.2f, 4.2f);
        float totalW = bars * barW + (bars - 1) * gap;
        float startX = rect.Right - totalW;

        using var paint = new SKPaint { Color = color, IsAntialias = true };

        for (int i = 0; i < bars; i++)
        {
            float level = bands.Length > i ? bands[i] : 0.4f;
            float h = isPlaying
                ? Math.Clamp(rect.Height * (0.22f + 0.78f * level), barW, rect.Height)
                : Math.Max(barW, rect.Height * 0.24f);
            float x = startX + i * (barW + gap);
            float y = rect.MidY - h * 0.5f;
            canvas.DrawRoundRect(x, y, barW, h, barW * 0.5f, barW * 0.5f, paint);
        }
    }

    private static void DrawRecordingBadge(SKCanvas canvas, SKRect rect, string elapsed)
    {
        DrawCenteredPillStatus(canvas, rect, "●", $"REC  {elapsed}", new SKColor(239, 68, 68));
    }

    private static void DrawRestingNotice(SKCanvas canvas, SKRect rect, TransientNotice notice)
    {
        var accent = RgbColor.FromHex(notice.AccentHex, new RgbColor(245, 245, 245));
        DrawCenteredPillStatus(canvas, rect, "●", notice.Title, new SKColor(accent.R, accent.G, accent.B));
    }

    private static void DrawCenteredPillStatus(SKCanvas canvas, SKRect rect, string? badge, string text, SKColor badgeColor)
    {
        float textSize = Math.Clamp(rect.Height * 0.30f, 11f, 15f);
        using var typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
        using var font = new SKFont(typeface, textSize);
        using var fontPaint = new SKPaint
        {
            Color = new SKColor(244, 244, 246),
            IsAntialias = true
        };

        string display = text.Length > 26 ? text[..25] + "…" : text;
        float textW = font.MeasureText(display);
        float badgeW = string.IsNullOrEmpty(badge) ? 0f : 16f;
        float startX = rect.MidX - (textW + badgeW) * 0.5f;
        float baseline = rect.MidY + textSize * 0.36f;

        if (!string.IsNullOrEmpty(badge))
        {
            using var bPaint = new SKPaint
            {
                Color = badgeColor,
                IsAntialias = true
            };
            canvas.DrawText(badge, startX, baseline, SKTextAlign.Left, font, bPaint);
            startX += badgeW;
        }

        canvas.DrawText(display, startX, baseline, SKTextAlign.Left, font, fontPaint);
    }

    /// <summary>
    /// Renders the Settings window's blue-to-purple gradient Live Preview desktop backdrop
    /// with stylized desktop-icon placeholders, plus crisp optical calibration grid & chromatic accents
    /// when Liquid Glass is active so Snell refraction, chromatic dispersion, and blur are unmistakably visible.
    /// </summary>
    public static void RenderLivePreviewDesktopBackdrop(SKCanvas canvas, float width, float height, bool opticalGridMode = false)
    {
        using var grad = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(width, height * 0.85f),
            [new SKColor(44, 62, 140), new SKColor(72, 42, 138), new SKColor(122, 42, 140), new SKColor(68, 22, 98)],
            [0f, 0.38f, 0.78f, 1f],
            SKShaderTileMode.Clamp);

        using var bgPaint = new SKPaint { Shader = grad, IsAntialias = true };
        canvas.DrawRect(0, 0, width, height, bgPaint);

        if (opticalGridMode)
        {
            // Vibrant optical calibration strips & luminous orbs behind the island so refraction & RGB dispersion pop!
            using (var orb1 = SKShader.CreateRadialGradient(
                new SKPoint(width * 0.34f, height * 0.32f), 120f,
                [new SKColor(56, 189, 248, 165), new SKColor(56, 189, 248, 0)],
                SKShaderTileMode.Clamp))
            using (var p1 = new SKPaint { Shader = orb1, IsAntialias = true })
            {
                canvas.DrawCircle(width * 0.34f, height * 0.32f, 120f, p1);
            }

            using (var orb2 = SKShader.CreateRadialGradient(
                new SKPoint(width * 0.68f, height * 0.42f), 125f,
                [new SKColor(244, 114, 182, 155), new SKColor(245, 158, 11, 55), new SKColor(244, 114, 182, 0)],
                [0f, 0.48f, 1f],
                SKShaderTileMode.Clamp))
            using (var p2 = new SKPaint { Shader = orb2, IsAntialias = true })
            {
                canvas.DrawCircle(width * 0.68f, height * 0.42f, 125f, p2);
            }

            // Crisp architectural calibration lines behind the glass bezel
            using var gridPaint = new SKPaint { Color = new SKColor(255, 255, 255, 42), StrokeWidth = 1f, IsAntialias = true };
            for (float gx = 16f; gx < width; gx += 24f)
                canvas.DrawLine(gx, 0, gx, height, gridPaint);
            for (float gy = 14f; gy < height; gy += 24f)
                canvas.DrawLine(0, gy, width, gy, gridPaint);

            // High-contrast vertical optical bars along the center behind the island bezel
            SKColor[] stripes =
            [
                new SKColor(56, 189, 248, 145),
                new SKColor(255, 255, 255, 130),
                new SKColor(245, 158, 11, 145),
                new SKColor(168, 85, 247, 145),
                new SKColor(16, 185, 129, 145)
            ];
            float barW = 12f;
            float startX = width * 0.5f - (stripes.Length * 36f) * 0.5f;
            for (int i = 0; i < stripes.Length; i++)
            {
                using var barPaint = new SKPaint { Color = stripes[i], IsAntialias = true };
                canvas.DrawRoundRect(startX + i * 36f, 8f, barW, height - 44f, 6f, 6f, barPaint);
            }
        }

        // Stylized mini desktop icon placeholders at top-left
        DrawDesktopIconPlaceholder(canvas, 22f, 64f, new SKColor(112, 132, 174, 155));
        DrawDesktopIconPlaceholder(canvas, 96f, 64f, new SKColor(212, 176, 74, 215));
    }

    private static void DrawDesktopIconPlaceholder(SKCanvas canvas, float x, float y, SKColor fillColor)
    {
        using var iconPaint = new SKPaint { Color = fillColor, IsAntialias = true };
        canvas.DrawRoundRect(x, y, 44f, 44f, 10f, 10f, iconPaint);

        using var labelPaint = new SKPaint { Color = new SKColor(220, 226, 240, 125), IsAntialias = true };
        canvas.DrawRoundRect(x - 4f, y + 52f, 52f, 5f, 2.5f, 2.5f, labelPaint);
    }
}
