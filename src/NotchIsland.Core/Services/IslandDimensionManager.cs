using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

/// <summary>
/// Responsive layout metrics calculated per-component from the active expanded island dimensions.
/// Guarantees clean proportions, readable minimum typography, and zero clipping/overlap at compact sizes.
/// </summary>
public readonly record struct IslandResponsiveMetrics(
    double NavRowHeight,
    double NavIconSize,
    double NavButtonPadX,
    double ContentMarginX,
    double ContentMarginTop,
    double ContentMarginBottom,
    int EffectiveArtworkSize,
    double SourceBadgeSize,
    double TitleFontSize,
    double ArtistFontSize,
    double TransportIconSize,
    double PlayIconSize,
    double TransportPad,
    double ToolBadgeSize,
    double ScrubberHeight,
    double BottomRowHeight,
    double TimestampFontSize,
    double VolumeSliderWidth,
    double WidgetGap,
    double WidgetPadX,
    double WidgetPadY,
    double CenterBellSize)
{
    public static IslandResponsiveMetrics Compute(double width, double height, int requestedArtworkSize)
    {
        // Compactness factor: 0.0 at sleek compact size (360x160), 1.0 at roomy size (540x240)
        double wT = Math.Clamp((width - 360.0) / 180.0, 0.0, 1.0);
        double hT = Math.Clamp((height - 160.0) / 80.0, 0.0, 1.0);
        double t = Math.Min(wT, hT);

        static double L(double min, double max, double alpha) => min + (max - min) * alpha;

        double navH = Math.Round(L(29, 36, hT));
        double navIcon = L(13.5, 16.0, wT);
        double navPadX = L(4.2, 6.8, wT);

        double marginX = Math.Round(L(12, 18, wT));
        double marginTop = Math.Round(L(2, 6, hT));
        double marginBottom = Math.Round(L(7, 12, hT));

        double scrubberH = Math.Round(L(19, 25, hT));
        double bottomH = Math.Round(L(20, 25, hT));

        // Respect user's requested artwork size while guaranteeing scrubber + bottom row never clip!
        double maxArtByHeight = Math.Max(52, height - navH - scrubberH - bottomH - marginTop - marginBottom - 10);
        double maxArtByWidth = Math.Max(52, width * 0.25);
        int effArt = (int)Math.Clamp(requestedArtworkSize, 52, Math.Min(132, Math.Min(maxArtByHeight, maxArtByWidth)));

        double badgeSz = Math.Round(Math.Clamp(effArt * 0.30, 19, 25));
        double titleFont = L(14.5, 18.0, t);
        double artistFont = L(11.5, 13.5, t);
        double transIcon = L(15.0, 19.5, wT);
        double playIcon = L(20.0, 25.0, wT);
        double transPad = Math.Round(L(5, 8, wT));
        double toolBadge = Math.Round(L(24, 29, hT));
        double timeFont = L(10.8, 12.2, wT);
        double volWidth = Math.Round(L(72, 112, wT));

        double widgetGap = Math.Round(L(6, 10, t));
        double widgetPadX = Math.Round(L(8, 12, wT));
        double widgetPadY = Math.Round(L(6, 10, hT));
        double bellSz = Math.Round(L(32, 40, t));

        return new IslandResponsiveMetrics(
            navH, navIcon, navPadX,
            marginX, marginTop, marginBottom,
            effArt, badgeSz,
            titleFont, artistFont,
            transIcon, playIcon, transPad,
            toolBadge, scrubberH, bottomH, timeFont, volWidth,
            widgetGap, widgetPadX, widgetPadY, bellSz);
    }
}

/// <summary>
/// Manages the 4 completely independent island dimensions (Resting Width/Height, Expanded Width/Height)
/// plus Album Artwork size, with sleek compact defaults and safe responsive bounds.
/// </summary>
public static class IslandDimensionManager
{
    public const int DefaultRestingWidth = 196;
    public const int DefaultRestingHeight = 34;
    public const int DefaultExpandedWidth = 408;
    public const int DefaultExpandedHeight = 172;
    public const int DefaultAlbumArtworkSize = 64;

    public const int MinRestingWidth = 140, MaxRestingWidth = 560;
    public const int MinRestingHeight = 28, MaxRestingHeight = 96;
    public const int MinExpandedWidth = 360, MaxExpandedWidth = 900;
    public const int MinExpandedHeight = 150, MaxExpandedHeight = 460;
    public const int MinArtworkSize = 52, MaxArtworkSize = 132;

    public static void Normalize(AppSettings s)
    {
        // One-time sleek compact layout migration matching IMG-D left target proportions
        if (!s.SignatureCompactMigrated)
        {
            s.RestingWidthPx = DefaultRestingWidth;
            s.RestingHeightPx = DefaultRestingHeight;
            s.ExpandedWidthPx = DefaultExpandedWidth;
            s.ExpandedHeightPx = DefaultExpandedHeight;
            s.AlbumArtworkSizePx = DefaultAlbumArtworkSize;
            s.CompactLayoutMigrated = true;
            s.SignatureCompactMigrated = true;
        }

        s.RestingWidthPx = Math.Clamp(s.RestingWidthPx, MinRestingWidth, MaxRestingWidth);
        s.RestingHeightPx = Math.Clamp(s.RestingHeightPx, MinRestingHeight, MaxRestingHeight);
        s.ExpandedWidthPx = Math.Clamp(s.ExpandedWidthPx, MinExpandedWidth, MaxExpandedWidth);
        s.ExpandedHeightPx = Math.Clamp(s.ExpandedHeightPx, MinExpandedHeight, MaxExpandedHeight);
        s.AlbumArtworkSizePx = Math.Clamp(s.AlbumArtworkSizePx, MinArtworkSize, MaxArtworkSize);
        s.HorizontalCurvaturePercent = Math.Clamp(s.HorizontalCurvaturePercent, 50, 150);
        s.VerticalCurvaturePercent = Math.Clamp(s.VerticalCurvaturePercent, 50, 150);
        s.AmbientGlowIntensity = Math.Clamp(s.AmbientGlowIntensity, 0, 100);
        s.MusicBackgroundBlurPx = Math.Clamp(s.MusicBackgroundBlurPx, 0, 36);
        s.ColorTransitionSpeedMs = Math.Clamp(s.ColorTransitionSpeedMs, 150, 1500);
        s.LiquidGlass ??= new LiquidGlassSettings();
        s.LiquidGlass.Normalize();
        s.VolumeHudDurationMs = Math.Clamp(s.VolumeHudDurationMs, 600, 6000);
        s.BrightnessHudDurationMs = Math.Clamp(s.BrightnessHudDurationMs, 600, 6000);
        s.NotificationDisplayDurationMs = Math.Clamp(s.NotificationDisplayDurationMs, 1500, 15000);
        s.LyricsFontSizePx = Math.Clamp(s.LyricsFontSizePx, 14, 28);
    }

    public static void ResetResting(AppSettings s)
    {
        s.RestingWidthPx = DefaultRestingWidth;
        s.RestingHeightPx = DefaultRestingHeight;
    }

    public static void ResetExpanded(AppSettings s)
    {
        s.ExpandedWidthPx = DefaultExpandedWidth;
        s.ExpandedHeightPx = DefaultExpandedHeight;
    }

    public static void ResetCorners(AppSettings s)
    {
        s.CornersPercent = 100;
        s.HorizontalCurvaturePercent = 100;
        s.VerticalCurvaturePercent = 100;
        s.LiquidGlass.ResetEdgeCurves();
    }

    public static void ResetAll(AppSettings s)
    {
        ResetResting(s);
        ResetExpanded(s);
        s.AlbumArtworkSizePx = DefaultAlbumArtworkSize;
    }

    public static (double Width, double Height) ComputeRestingSize(
        AppSettings s,
        bool hasActiveHud,
        bool hasNotificationBanner,
        bool hasRestingLyric,
        double monitorMaxWidth)
    {
        double w = s.RestingWidthPx;
        double h = s.RestingHeightPx;

        if (hasNotificationBanner)
        {
            w = Math.Max(w, 344);
            h = Math.Max(h, 62);
        }
        else if (hasActiveHud && s.HudPosition == HudPositionMode.TopIsland)
        {
            w = Math.Max(w, 272);
            h = Math.Max(h, 40);
        }
        else if (hasRestingLyric)
        {
            w = Math.Max(w, 336);
        }

        double maxW = Math.Max(MinRestingWidth, monitorMaxWidth - 32);
        return (Math.Clamp(w, MinRestingWidth, maxW), Math.Clamp(h, MinRestingHeight, 112));
    }

    /// <summary>
    /// Computes expanded dimensions independently from resting dimensions while preserving compact proportions.
    /// </summary>
    public static (double Width, double Height) ComputeExpandedSize(
        AppSettings s,
        IslandTabId tab,
        bool isWebBrowserOpen,
        bool isMusicLyricsMode,
        double monitorMaxWidth,
        double monitorMaxHeight)
    {
        double w = s.ExpandedWidthPx;
        double h = s.ExpandedHeightPx;

        if (tab == IslandTabId.Music)
        {
            double minForArt = s.AlbumArtworkSizePx + 88;
            h = Math.Max(h, minForArt);
            if (isMusicLyricsMode)
            {
                h = Math.Max(h, Math.Min(440, s.ExpandedHeightPx + 165));
            }
            w = Math.Max(w, s.AlbumArtworkSizePx + 240);
        }
        else if (tab == IslandTabId.Web && isWebBrowserOpen)
        {
            w = Math.Max(w, 520);
            h = Math.Max(h, 340);
        }

        double maxW = Math.Max(MinExpandedWidth, monitorMaxWidth - 32);
        double maxH = Math.Max(MinExpandedHeight, monitorMaxHeight - 60);
        return (Math.Clamp(w, MinExpandedWidth, maxW), Math.Clamp(h, MinExpandedHeight, maxH));
    }

    /// <summary>
    /// Computes physical pixel distance from the OS cursor to the island shell, using the larger of
    /// current animated bounds and target expanded bounds while expanded so moving the cursor down
    /// into an opening card mid-morph never triggers premature auto-close.
    /// </summary>
    public static double ComputeCursorDistanceToShellPx(
        double cursorX,
        double cursorY,
        double shellLeftPx,
        double shellTopPx,
        double windowTopPx,
        double currentWidthDip,
        double currentHeightDip,
        double targetWidthDip,
        double targetHeightDip,
        double dpiScaleX,
        double dpiScaleY,
        bool isExpanded)
    {
        double effW = isExpanded ? Math.Max(currentWidthDip, targetWidthDip) : currentWidthDip;
        double effH = isExpanded ? Math.Max(currentHeightDip, targetHeightDip) : currentHeightDip;

        double centerX = shellLeftPx + currentWidthDip * 0.5 * dpiScaleX;
        double left = centerX - effW * 0.5 * dpiScaleX;
        double right = centerX + effW * 0.5 * dpiScaleX;
        double top = Math.Min(shellTopPx, windowTopPx);
        double bottom = shellTopPx + effH * dpiScaleY;

        double dx = cursorX < left ? left - cursorX : (cursorX > right ? cursorX - right : 0);
        double dy = cursorY < top ? top - cursorY : (cursorY > bottom ? cursorY - bottom : 0);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
