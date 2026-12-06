using NotchIsland.Core.Models;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using Xunit;

namespace NotchIsland.Tests;

public sealed class LyricsTests
{
    [Fact]
    public void LrcParser_ParsesSyncedLrcAndEvaluatesKaraokeProgress()
    {
        const string lrc = """
            [00:10.00]Naal Ranjhe te jogi de, tainu jogan hona pai jaauga
            [00:15.00]Main ishq de alliyan zakhma de, khud hass-hass ke moonh si laangi
            [00:21.00]Dhurandhar, dhurandhar
            """;

        var track = LrcParser.ParseSyncedLrc("test|key", lrc, TimeSpan.FromSeconds(180));

        Assert.True(track.HasLyrics);
        Assert.True(track.IsSynced);
        Assert.Equal(3, track.Lines.Count);

        var (idx, prog) = track.EvaluateAt(TimeSpan.FromSeconds(12.5));
        Assert.Equal(0, idx);
        Assert.InRange(prog, 0.45, 0.55);

        var (idx2, prog2) = track.EvaluateAt(TimeSpan.FromSeconds(18.0));
        Assert.Equal(1, idx2);
        Assert.InRange(prog2, 0.45, 0.55);
    }

    [Fact]
    public void LrcParser_ParsesEnhancedWordSyncedLrc()
    {
        const string lrc = "[00:05.00]<00:05.00>Dhurandhar, <00:06.50>dhurandhar";
        var track = LrcParser.ParseSyncedLrc("enh", lrc, TimeSpan.FromSeconds(60));

        Assert.Single(track.Lines);
        Assert.NotNull(track.Lines[0].Words);
        Assert.Equal(2, track.Lines[0].Words!.Count);

        var (idx, prog) = track.EvaluateAt(TimeSpan.FromSeconds(6.5));
        Assert.Equal(0, idx);
        Assert.True(prog > 0.4 && prog < 0.7);
    }

    [Fact]
    public void TrackTitleCleaner_StripsYouTubeNoiseAndLabelChannels()
    {
        var (title, artist) = TrackTitleCleaner.Clean(
            "Dhurandhar (Full Video Song) [4K] | Aditya Music",
            "Aditya Music");

        Assert.Equal("Dhurandhar", title);
        Assert.Equal(string.Empty, artist);
    }

    [Fact]
    public void LyricsRenderer_RastersKaraokeAndBlurredUpcomingLinesOffscreen()
    {
        const string lrc = """
            [00:00.00]Naal Ranjhe te jogi de, tainu jogan hona pai jaauga
            [00:04.00]Main ishq de alliyan zakhma de, khud hass-hass ke moonh si laangi
            [00:08.00]Je yaar mera mainu zahar, zahar, zahar, zahar
            [00:12.00]Dhurandhar, dhurandhar
            """;
        var track = LrcParser.ParseSyncedLrc("render", lrc, TimeSpan.FromSeconds(40));
        var renderer = new LyricsRenderer();

        using var surface = SKSurface.Create(new SKImageInfo(500, 240, SKColorType.Bgra8888, SKAlphaType.Premul));
        renderer.Render(
            surface.Canvas,
            new SKRect(0, 0, 500, 240),
            track,
            TimeSpan.FromSeconds(1.8),
            1.0 / 60.0,
            "Segoe UI",
            reduceMotion: false,
            highContrast: false);

        Assert.True(renderer.HitRegions.Count >= 3);
        using var snap = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(snap);
        bool hasVisibleWhitePixels = false;
        for (int y = 0; y < 80 && !hasVisibleWhitePixels; y += 2)
        {
            for (int x = 0; x < 300; x += 2)
            {
                if (bmp.GetPixel(x, y).Alpha > 200)
                {
                    hasVisibleWhitePixels = true;
                    break;
                }
            }
        }
        Assert.True(hasVisibleWhitePixels);
    }
}
