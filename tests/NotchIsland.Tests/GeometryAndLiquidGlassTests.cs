using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using NotchIsland.Rendering.Geometry;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using Xunit;

namespace NotchIsland.Tests;

public class GeometryAndLiquidGlassTests
{
    [Theory]
    [InlineData(IslandShape.Notch, 140f, 28f, 0f)]
    [InlineData(IslandShape.Notch, 196f, 34f, 0f)]
    [InlineData(IslandShape.Notch, 408f, 172f, 1f)]
    [InlineData(IslandShape.Notch, 860f, 460f, 1f)]
    [InlineData(IslandShape.Island, 140f, 28f, 0f)]
    [InlineData(IslandShape.Island, 196f, 34f, 0f)]
    [InlineData(IslandShape.Island, 408f, 172f, 1f)]
    [InlineData(IslandShape.Island, 860f, 460f, 1f)]
    public void Contour_IsHorizontallySymmetric_AndFinite_AcrossCompactAndLargeSizes(
        IslandShape shape, float bodyW, float bodyH, float morph)
    {
        float canvasW = bodyW + 100f;
        float topOffset = shape == IslandShape.Island ? 10f : 0f;

        using var contour = IslandGeometry.BuildContour(
            canvasW, bodyW, bodyH, topOffset, shape, 100f, morph, 1.0f, 1.0f);

        Assert.False(float.IsNaN(contour.EffectiveCornerRadiusX));
        Assert.False(float.IsNaN(contour.EffectiveCornerRadiusY));
        Assert.False(float.IsInfinity(contour.EffectiveCornerRadiusX));
        Assert.False(float.IsInfinity(contour.EffectiveCornerRadiusY));

        var bounds = contour.FillPath.Bounds;
        float centerX = canvasW * 0.5f;
        float leftDist = centerX - bounds.Left;
        float rightDist = bounds.Right - centerX;
        Assert.InRange(MathF.Abs(leftDist - rightDist), 0f, 0.25f);

        // 1. Exact mathematical point-in-path mirror symmetry around centerX
        int exactContainMismatches = 0;
        for (float y = 0.25f; y < bodyH + topOffset + 4f; y += 2.0f)
        {
            for (float dx = 1.5f; dx < canvasW * 0.48f; dx += 2.5f)
            {
                bool inLeft = contour.FillPath.Contains(centerX - dx, y);
                bool inRight = contour.FillPath.Contains(centerX + dx, y);
                if (inLeft != inRight) exactContainMismatches++;
            }
        }
        Assert.Equal(0, exactContainMismatches);

        // 2. Rasterized anti-aliased symmetry check
        int imgW = (int)MathF.Ceiling(canvasW);
        int imgH = (int)MathF.Ceiling(bodyH + topOffset + 24f);
        using var bmp = new SKBitmap(imgW, imgH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            using var p = new SKPaint { Color = SKColors.White, IsAntialias = true };
            c.DrawPath(contour.FillPath, p);
        }

        int mismatches = 0;
        string? firstDiff = null;
        for (int y = 0; y < imgH; y += 2)
        {
            int tol = y == 0 ? 52 : 36;
            for (int x = 0; x < imgW / 2; x += 2)
            {
                int mx = imgW - 1 - x;
                byte aL = bmp.GetPixel(x, y).Alpha;
                byte aR = bmp.GetPixel(mx, y).Alpha;
                if (Math.Abs(aL - aR) > tol)
                {
                    mismatches++;
                    firstDiff ??= $"first diff at x={x}, mx={mx}, y={y}, aL={aL}, aR={aR}, bounds=({bounds.Left:0.##},{bounds.Right:0.##}), imgW={imgW}";
                }
            }
        }
        Assert.True(mismatches == 0, $"mismatches={mismatches}; {firstDiff}");
    }

    [Theory]
    [InlineData(IslandShape.Notch)]
    [InlineData(IslandShape.Island)]
    public void MorphProgress_InterpolatesContinuously_WithoutRadiusJumps(IslandShape shape)
    {
        float[] steps = [0f, 0.25f, 0.5f, 0.75f, 1f];
        float prevRx = -1f;
        float prevRy = -1f;

        foreach (float m in steps)
        {
            float w = 196f + (408f - 196f) * m;
            float h = 34f + (172f - 34f) * m;
            using var contour = IslandGeometry.BuildContour(540f, w, h, shape == IslandShape.Island ? 10f : 0f, shape, 100f, m, 1f, 1f);

            if (prevRx >= 0f)
            {
                Assert.True(MathF.Abs(contour.EffectiveCornerRadiusX - prevRx) < 10f);
                Assert.True(MathF.Abs(contour.EffectiveCornerRadiusY - prevRy) < 10f);
            }
            prevRx = contour.EffectiveCornerRadiusX;
            prevRy = contour.EffectiveCornerRadiusY;
        }
    }

    [Fact]
    public void CompactIslandResponsiveMetrics_MaintainsReadableMinimumsAndScalesComponents()
    {
        var compact = IslandResponsiveMetrics.Compute(360, 160, 64);
        var roomy = IslandResponsiveMetrics.Compute(540, 240, 96);

        Assert.True(compact.TitleFontSize >= 13.5);
        Assert.True(compact.ArtistFontSize >= 11.0);
        Assert.True(compact.EffectiveArtworkSize >= 52);
        Assert.True(compact.EffectiveArtworkSize < roomy.EffectiveArtworkSize);
        Assert.True(compact.NavIconSize < roomy.NavIconSize);
        Assert.True(compact.VolumeSliderWidth < roomy.VolumeSliderWidth);
    }

    [Fact]
    public void SignatureLiquidGlass_ScalesBezelByShortSide_HasZeroRgbFringing_AndRefractsInflatedRimPixels()
    {
        // Scale rule: bezel ~= 17% of min(w, h), guarded by minHalf * 0.88
        float pillBezel = LiquidGlassRenderer.ComputeScaledBezelPx(196f, 34f);
        float openBezel = LiquidGlassRenderer.ComputeScaledBezelPx(408f, 172f);
        Assert.InRange(pillBezel, 34f * 0.16f, 34f * 0.5f * 0.88f);
        Assert.InRange(openBezel, 172f * 0.16f, 172f * 0.18f);

        // Create inflated backdrop (200x100 core + 24px margin on all sides = 248x148)
        // Put a pure white bar strictly OUTSIDE the left core boundary (x in [8..22], while core starts at x=24)
        // and pure black inside the core!
        const int pad = 24;
        using var inflatedSrc = new SKBitmap(200 + pad * 2, 100 + pad * 2, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var sc = new SKCanvas(inflatedSrc))
        {
            sc.Clear(SKColors.Black);
            using var whiteBar = new SKPaint { Color = SKColors.White };
            sc.DrawRect(8, 0, 14, inflatedSrc.Height, whiteBar);
        }

        // Run twice to exercise both cold field build and cached LUT gather
        using var warped1 = LiquidGlassRenderer.BuildSnellRefractedBitmap(inflatedSrc, 20f, 200f, 100f, pad, pad, pad, pad);
        using var warped2 = LiquidGlassRenderer.BuildSnellRefractedBitmap(inflatedSrc, 20f, 200f, 100f, pad, pad, pad, pad);
        Assert.Equal(200, warped2.Width);
        Assert.Equal(100, warped2.Height);

        int refractedFromOutside = 0;
        int rgbFringeMismatches = 0;
        for (int y = 20; y < 80; y++)
        {
            for (int x = 0; x < 30; x++)
            {
                var px = warped2.GetPixel(x, y);
                if (px.Red > 16) refractedFromOutside++;
                // Zero RGB chromatic dispersion on grayscale input!
                if (px.Red != px.Green || px.Green != px.Blue) rgbFringeMismatches++;
            }
        }

        Assert.True(refractedFromOutside > 40, $"Expected inflated exterior bar to refract into rim, got {refractedFromOutside} pixels.");
        Assert.Equal(0, rgbFringeMismatches);
    }

    [Fact]
    public void PureBlackSurface_DrawsTrueOledBlack_WithZeroStrokeAndZeroShadow()
    {
        var frame = new IslandRenderFrame
        {
            BodyWidth = 300f,
            BodyHeight = 120f,
            TopOffset = 12f,
            Shape = IslandShape.Island,
            CornersPercent = 100f,
            MorphProgress = 1f,
            Surface = SurfaceTheme.PureBlack,
            IsExpanded = true,
            IsMediaActive = true,
            DynamicAlbumColors = true,
            Palette = AlbumPalette.PreviewNeonHarbor
        };

        using var bmp = new SKBitmap(400, 180, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(bmp))
        {
            IslandSurfaceRenderer.RenderSurface(c, 400f, 180f, frame);
        }

        // Exterior shadow area below PureBlack must remain completely transparent (alpha == 0)
        Assert.Equal(0, bmp.GetPixel(200, 145).Alpha);
        // Interior pixel must be true OLED #000000
        var center = bmp.GetPixel(200, 72);
        Assert.Equal(0, center.Red);
        Assert.Equal(0, center.Green);
        Assert.Equal(0, center.Blue);
        Assert.Equal(255, center.Alpha);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(1.75f)]
    public void RenderSurface_SignatureGlass_ProducesCleanPixels_AcrossDpiScales(float dpiScale)
    {
        float dipW = 520f;
        float dipH = 240f;
        int pxW = (int)MathF.Ceiling(dipW * dpiScale);
        int pxH = (int)MathF.Ceiling(dipH * dpiScale);

        using var backdrop = new SKBitmap(460, 220, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var bc = new SKCanvas(backdrop))
        {
            IslandSurfaceRenderer.RenderLivePreviewDesktopBackdrop(bc, 460, 220, opticalGridMode: true);
        }

        var frame = new IslandRenderFrame
        {
            BodyWidth = 408f,
            BodyHeight = 172f,
            TopOffset = 10f,
            Shape = IslandShape.Island,
            CornersPercent = 100f,
            MorphProgress = 1f,
            Surface = SurfaceTheme.Glass,
            IsExpanded = true,
            BackdropPixels = backdrop,
            BackdropPadLeft = 20,
            BackdropPadTop = 20,
            BackdropPadRight = 20,
            BackdropPadBottom = 20
        };

        using var bmp = new SKBitmap(pxW, pxH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Scale(dpiScale, dpiScale);
            IslandSurfaceRenderer.RenderSurface(canvas, dipW, dipH, frame);
        }

        // Exterior corner must stay transparent (no dark wall / black box artifact)
        Assert.Equal(0, bmp.GetPixel(1, 1).Alpha);
        // Interior of the glass slab must be cleanly rendered
        Assert.True(bmp.GetPixel(pxW / 2, (int)(92 * dpiScale)).Alpha > 140);
    }

    [Fact]
    public void CursorDistanceToShell_WhileExpandingFromSlimStrip_TreatsTargetRectAsInside()
    {
        // Slim strip starts at 128x14 DIP while target expanded card is 408x172 DIP at 125% DPI
        double distInsideTarget = IslandDimensionManager.ComputeCursorDistanceToShellPx(
            cursorX: 960,
            cursorY: 140,
            shellLeftPx: 880,
            shellTopPx: 0,
            windowTopPx: 0,
            currentWidthDip: 128,
            currentHeightDip: 14,
            targetWidthDip: 408,
            targetHeightDip: 172,
            dpiScaleX: 1.25,
            dpiScaleY: 1.25,
            isExpanded: true);

        Assert.Equal(0.0, distInsideTarget);

        // Moving 100px below the target expanded bottom (172 * 1.25 = 215px) measures exact exit distance
        double distOutside = IslandDimensionManager.ComputeCursorDistanceToShellPx(
            cursorX: 960,
            cursorY: 315,
            shellLeftPx: 880,
            shellTopPx: 0,
            windowTopPx: 0,
            currentWidthDip: 128,
            currentHeightDip: 14,
            targetWidthDip: 408,
            targetHeightDip: 172,
            dpiScaleX: 1.25,
            dpiScaleY: 1.25,
            isExpanded: true);

        Assert.Equal(100.0, distOutside, precision: 2);
    }
}
