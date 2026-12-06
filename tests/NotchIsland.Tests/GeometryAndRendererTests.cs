using NotchIsland.Core.Models;
using NotchIsland.Rendering.Geometry;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using Xunit;

namespace NotchIsland.Tests;

public sealed class GeometryAndRendererTests
{
    [Fact]
    public void NotchContour_StartsFlushAtTopWithConcaveOutwardEars()
    {
        using var contour = IslandGeometry.BuildContour(
            canvasWidth: 600,
            bodyWidth: 266,
            bodyHeight: 44,
            topOffset: 10, // ignored for Notch!
            shape: IslandShape.Notch,
            cornersPercent: 100,
            isExpanded: false);

        Assert.Equal(0f, contour.ContentBounds.Top);
        Assert.Equal(44f, contour.ContentBounds.Bottom);
        Assert.True(contour.FillPath.Bounds.Width > 266f, "Notch concave ears should extend wider than bodyWidth");
    }

    [Fact]
    public void IslandContour_HonorsTopOffsetAndExactDimensions()
    {
        using var contour = IslandGeometry.BuildContour(
            canvasWidth: 600,
            bodyWidth: 520,
            bodyHeight: 212,
            topOffset: 6,
            shape: IslandShape.Island,
            cornersPercent: 100,
            isExpanded: true);

        Assert.Equal(6f, contour.ContentBounds.Top);
        Assert.Equal(218f, contour.ContentBounds.Bottom);
        Assert.Equal(520f, contour.ContentBounds.Width);
    }

    [Theory]
    [InlineData(IslandShape.Notch, VisualizerStyle.Pixels, false, false)]
    [InlineData(IslandShape.Notch, VisualizerStyle.Bars, false, false)]
    [InlineData(IslandShape.Island, VisualizerStyle.Pixels, true, false)]
    [InlineData(IslandShape.Notch, VisualizerStyle.Pixels, false, true)]
    public void IslandSurfaceRenderer_RastersOffscreenWithoutError(
        IslandShape shape, VisualizerStyle viz, bool expanded, bool slim)
    {
        using var surface = SKSurface.Create(new SKImageInfo(640, 320, SKColorType.Bgra8888, SKAlphaType.Premul));
        var frame = new IslandRenderFrame
        {
            BodyWidth = expanded ? 520 : 266,
            BodyHeight = expanded ? 212 : 44,
            TopOffset = shape == IslandShape.Island ? 6 : 0,
            Shape = shape,
            CornersPercent = 100,
            IsExpanded = expanded,
            IsSlimStrip = slim,
            VisualizerStyle = viz,
            IsMediaActive = true,
            IsMediaPlaying = true,
            Palette = AlbumPalette.PreviewNeonHarbor
        };

        IslandSurfaceRenderer.RenderSurface(surface.Canvas, 640, 320, frame);
        using var img = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(img);
        // Center near top must contain opaque rendered pixels
        var centerPixel = bmp.GetPixel(320, slim ? 2 : 20);
        Assert.True(centerPixel.Alpha > 0);
    }

    [Fact]
    public void WavyScrubber_HitTestMapsEdgesCleanly()
    {
        var rect = new SKRect(0, 0, 408, 24);
        Assert.Equal(0.0, WavyScrubberRenderer.HitTestProgress(rect, 0f), precision: 3);
        Assert.Equal(0.5, WavyScrubberRenderer.HitTestProgress(rect, 204f), precision: 2);
        Assert.Equal(1.0, WavyScrubberRenderer.HitTestProgress(rect, 408f), precision: 3);
    }
}
