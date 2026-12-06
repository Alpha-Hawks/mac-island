using NotchIsland.Core.Graphics;
using NotchIsland.Core.Models;
using NotchIsland.Core.Physics;
using Xunit;

namespace NotchIsland.Tests;

public sealed class ColorExtractorTests
{
    private static byte[] MakeTwoToneArtwork(RgbColor mainColor, RgbColor accentColor, int width = 32, int height = 32)
    {
        int count = width * height;
        var buf = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            var c = (i % width) < (width * 3 / 4) ? mainColor : accentColor;
            buf[i * 4 + 0] = c.B;
            buf[i * 4 + 1] = c.G;
            buf[i * 4 + 2] = c.R;
            buf[i * 4 + 3] = 255;
        }
        return buf;
    }

    [Fact]
    public void ExtractFromBgra_CyanArtworkProducesVibrantCyanVisualizer()
    {
        int count = 16 * 16;
        var buf = MakeTwoToneArtwork(new RgbColor(34, 211, 238), new RgbColor(14, 116, 144), 16, 16);

        var palette = ColorExtractor.ExtractFromBgra(buf, count);

        Assert.True(palette.AccentVisualizer.B > palette.AccentVisualizer.R);
        Assert.True(palette.AccentVisualizer.G > palette.AccentVisualizer.R);
        Assert.True(palette.PrimaryGlow.B <= 170);
    }

    [Theory]
    [InlineData(168, 52, 235, 250, 320)] // Purple -> violet hue
    [InlineData(24, 132, 238, 185, 240)] // Blue -> blue/cyan hue
    [InlineData(225, 36, 56, 330, 25)]   // Red -> burgundy/red hue (wraps across 0/360)
    [InlineData(26, 198, 108, 115, 175)] // Green -> emerald hue
    [InlineData(245, 132, 28, 15, 50)]   // Orange -> warm amber hue
    public void ExtractFromBgra_KMeansPreservesAuthenticDominantArtworkHues(
        byte r, byte g, byte b, double minHue, double maxHue)
    {
        var buf = MakeTwoToneArtwork(new RgbColor(r, g, b), new RgbColor(24, 24, 28));
        var pal = ColorExtractor.ExtractFromBgra(buf, 32 * 32);

        ColorExtractor.RgbToHsv(pal.PrimaryGlow.R, pal.PrimaryGlow.G, pal.PrimaryGlow.B, out double h, out double s, out double v);
        bool inRange = minHue <= maxHue
            ? (h >= minHue && h <= maxHue)
            : (h >= minHue || h <= maxHue);
        Assert.True(inRange, $"Expected hue in [{minHue},{maxHue}] for RGB({r},{g},{b}), got hue={h:0.0}");
        Assert.InRange(s, 0.35, 0.88);
        Assert.InRange(v, 0.32, 0.68);
    }

    [Fact]
    public void ExtractFromBgra_PureBlackAndMuddyGreyFallBackToNeutralObsidian()
    {
        var black = new byte[64 * 4];
        for (int i = 0; i < 64; i++) black[i * 4 + 3] = 255;
        Assert.Equal(AlbumPalette.NeutralObsidian, ColorExtractor.ExtractFromBgra(black, 64));

        var muddyGrey = MakeTwoToneArtwork(new RgbColor(112, 114, 116), new RgbColor(84, 86, 88), 16, 16);
        Assert.Equal(AlbumPalette.NeutralObsidian, ColorExtractor.ExtractFromBgra(muddyGrey, 256));
    }

    [Fact]
    public void PaletteTransitionAnimator_SmoothlyInterpolatesAndSettlesToTarget()
    {
        var redPal = new AlbumPalette(new RgbColor(150, 26, 36), new RgbColor(100, 18, 28), new RgbColor(235, 68, 82), new RgbColor(238, 130, 140));
        var bluePal = new AlbumPalette(new RgbColor(20, 96, 158), new RgbColor(18, 60, 112), new RgbColor(56, 189, 248), new RgbColor(125, 211, 252));

        var anim = new PaletteTransitionAnimator(redPal);
        anim.SetTarget(bluePal);
        Assert.True(anim.IsAnimating);

        anim.Step(0.05, transitionDurationMs: 500, reduceMotion: false);
        // Mid-transition must lie strictly between red and blue!
        Assert.InRange(anim.Current.PrimaryGlow.R, 30, 145);
        Assert.InRange(anim.Current.PrimaryGlow.B, 42, 152);

        for (int i = 0; i < 60; i++)
            anim.Step(0.03, transitionDurationMs: 500, reduceMotion: false);

        Assert.False(anim.IsAnimating);
        Assert.Equal(bluePal, anim.Current);
    }
}
