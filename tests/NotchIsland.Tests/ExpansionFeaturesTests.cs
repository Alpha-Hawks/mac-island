using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using Xunit;

namespace NotchIsland.Tests;

public sealed class ExpansionFeaturesTests
{
    [Fact]
    public void IslandDimensionManager_FourDimensionsAreStrictlyIndependent()
    {
        var s = new AppSettings();
        s.RestingWidthPx = 420;
        var (_, restH) = IslandDimensionManager.ComputeRestingSize(s, false, false, false, 1920);
        var (expW, expH) = IslandDimensionManager.ComputeExpandedSize(s, IslandTabId.Controls, false, false, 1920, 1080);

        Assert.Equal(IslandDimensionManager.DefaultRestingHeight, restH);
        Assert.Equal(IslandDimensionManager.DefaultExpandedWidth, expW);
        Assert.Equal(IslandDimensionManager.DefaultExpandedHeight, expH);

        s.ExpandedHeightPx = 480;
        var (restW2, restH2) = IslandDimensionManager.ComputeRestingSize(s, false, false, false, 1920);
        Assert.Equal(420, restW2);
        Assert.Equal(IslandDimensionManager.DefaultRestingHeight, restH2);
    }

    [Fact]
    public void IslandDimensionManager_NeverShrinksAlbumArtworkWhenExpandedHeightIsSmall()
    {
        var s = new AppSettings
        {
            ExpandedHeightPx = 150,
            AlbumArtworkSizePx = 130
        };
        var (_, musicH) = IslandDimensionManager.ComputeExpandedSize(s, IslandTabId.Music, false, false, 1920, 1080);
        Assert.True(musicH >= 130 + 88, $"Music card height ({musicH}) must accommodate full 130px artwork without shrinking.");
    }

    [Fact]
    public void OpenTabBehavior_AlwaysOpensToMusicWhenPlaying_AndKeepsLastTabWhenPaused()
    {
        var s = new AppSettings
        {
            WhenIslandOpens = OpenTabBehavior.LastTab,
            LastActiveTab = IslandTabId.Clipboard
        };

        Assert.Equal(IslandTabId.Music, s.ResolveOpenTab(isMediaPlaying: true));
        Assert.Equal(IslandTabId.Clipboard, s.ResolveOpenTab(isMediaPlaying: false));
    }

    [Fact]
    public void LyricsSynchronizationEngine_PendingSeekGuardPreventsSnapBack()
    {
        var sync = new LyricsSynchronizationEngine();
        var now = DateTimeOffset.UtcNow;
        sync.UpdatePlayback(new MediaPlaybackState
        {
            HasSession = true,
            IsPlaying = true,
            Title = "O Maramanishi",
            Artist = "S. P. Balasubrahmanyam",
            Position = TimeSpan.FromSeconds(22),
            Duration = TimeSpan.FromSeconds(300),
            LastUpdatedUtc = now
        });

        sync.ApplyManualSeek(TimeSpan.FromSeconds(140));
        // Stale GSMTC report still says 23s right after seek -> must NOT snap back!
        sync.UpdatePlayback(new MediaPlaybackState
        {
            HasSession = true,
            IsPlaying = true,
            Title = "O Maramanishi",
            Artist = "S. P. Balasubrahmanyam",
            Position = TimeSpan.FromSeconds(23),
            Duration = TimeSpan.FromSeconds(300),
            LastUpdatedUtc = DateTimeOffset.UtcNow
        });

        Assert.True(sync.CurrentPosition(DateTimeOffset.UtcNow).TotalSeconds >= 139.0);
    }

    [Fact]
    public void NotificationQueue_PreemptsForCallPriorityAndGroupsSameApp()
    {
        var q = new NotificationQueue();
        q.Enqueue(new NotificationEntry { AppKey = "mail", AppDisplayName = "Mail", Title = "Message 1" }, 4.0, groupSameApp: true);
        q.Enqueue(new NotificationEntry { AppKey = "mail", AppDisplayName = "Mail", Title = "Message 2" }, 4.0, groupSameApp: true);

        Assert.NotNull(q.Active);
        Assert.Equal(2, q.Active!.GroupedCount);

        // Incoming call has highest priority and must preempt normal mail toast
        q.Enqueue(new NotificationEntry { AppKey = "teams", AppDisplayName = "Teams", Title = "Incoming call from Alex" }, 4.0, groupSameApp: true);
        Assert.Equal("teams", q.Active.Entry.AppKey);
        Assert.Equal(NotificationPriority.Call, q.Active.Priority);

        // Dismissing call smoothly restores queued mail notification
        q.DismissActive(4.0);
        Assert.Equal("mail", q.Active!.Entry.AppKey);
    }

    [Fact]
    public void LyricsMatchingService_RejectsWrongSongAndSelectsExactVerifiedMatch()
    {
        var candidates = new[]
        {
            new LyricsCandidate("Neon Lights", "Random Artist", "", 210, "[00:01.00]Wrong song", null, "{}"),
            new LyricsCandidate("Neon Harbor", "Kavi Rao", "Harbor EP", 213, "[00:01.00]Right song synced", null, "{}"),
            new LyricsCandidate("Neon Harbor", "Kavi Rao", "Harbor EP", 213, null, "Right song plain", "{}")
        };

        var match = LyricsMatchingService.SelectVerifiedMatch("Neon Harbor", "Kavi Rao", "Harbor EP", TimeSpan.FromSeconds(213), candidates);
        Assert.NotNull(match);
        Assert.Equal("Kavi Rao", match!.ArtistName);
        Assert.Contains("Right song synced", match.SyncedLyrics);

        // Completely wrong track should return null ("Lyrics unavailable for this track.")
        var mismatch = LyricsMatchingService.SelectVerifiedMatch("Bohemian Rhapsody", "Queen", "", TimeSpan.FromSeconds(355), candidates);
        Assert.Null(mismatch);
    }

    [Fact]
    public void LyricsSynchronizationEngine_FreezesWhenPausedAndSnapsOnSeek()
    {
        var sync = new LyricsSynchronizationEngine();
        var now = DateTimeOffset.UtcNow;
        sync.UpdatePlayback(new MediaPlaybackState
        {
            HasSession = true,
            IsPlaying = false,
            Title = "Song",
            Artist = "Artist",
            Position = TimeSpan.FromSeconds(42),
            Duration = TimeSpan.FromSeconds(200),
            LastUpdatedUtc = now.AddSeconds(-10)
        });

        Assert.Equal(TimeSpan.FromSeconds(42), sync.CurrentPosition(now));
        sync.ApplyManualSeek(TimeSpan.FromSeconds(115));
        Assert.Equal(TimeSpan.FromSeconds(115), sync.CurrentPosition(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void AlbumArtworkRenderer_CenterCropsWide16x9WithoutDistortion()
    {
        var src = AlbumArtworkRenderer.ComputeAspectFillSourceRect(1280, 720, 96, 96);
        Assert.Equal(720f, src.Width, precision: 2);
        Assert.Equal(720f, src.Height, precision: 2);
        Assert.Equal(280f, src.Left, precision: 2);
        Assert.Equal(0f, src.Top, precision: 2);
    }

    [Theory]
    [InlineData(ProgressBarStyle.Wave)]
    [InlineData(ProgressBarStyle.Pixels)]
    [InlineData(ProgressBarStyle.Comet)]
    [InlineData(ProgressBarStyle.SongShape)]
    [InlineData(ProgressBarStyle.Simple)]
    [InlineData(ProgressBarStyle.Hearts)]
    public void ProgressBarStyles_AllSixRenderCleanlyOffscreen(ProgressBarStyle style)
    {
        using var surface = SKSurface.Create(new SKImageInfo(420, 28, SKColorType.Bgra8888, SKAlphaType.Premul));
        WavyScrubberRenderer.Render(
            surface.Canvas,
            new SKRect(0, 0, 420, 28),
            progress: 0.62,
            isPlaying: true,
            phaseRadians: 1.5,
            accentColor: new RgbColor(56, 189, 248),
            reduceMotion: false,
            style: style);

        using var snap = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(snap);
        bool anyLit = false;
        for (int x = 10; x < 400 && !anyLit; x += 6)
            for (int y = 4; y < 24; y += 2)
                if (bmp.GetPixel(x, y).Alpha > 150) { anyLit = true; break; }
        Assert.True(anyLit);
    }

    [Fact]
    public void SystemHudRenderer_BothTopAndRightSideEdgeRenderCleanly()
    {
        var hud = new SystemHudRenderState(SystemHudKind.Volume, 64, 0.64, false, 0, new RgbColor(255, 255, 255));

        using var sideSurf = SKSurface.Create(new SKImageInfo(78, 250, SKColorType.Bgra8888, SKAlphaType.Premul));
        SystemHudRenderer.RenderRightSideEdgeHud(sideSurf.Canvas, 78, 250, 1.0f, hud);
        using var sideBmp = SKBitmap.FromImage(sideSurf.Snapshot());
        Assert.True(sideBmp.GetPixel(54, 125).Alpha > 200);

        using var topSurf = SKSurface.Create(new SKImageInfo(420, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        IslandSurfaceRenderer.RenderSurface(topSurf.Canvas, 420, 64, new IslandRenderFrame
        {
            BodyWidth = 316,
            BodyHeight = 46,
            Shape = IslandShape.Notch,
            ActiveTopHud = hud
        });
        using var topBmp = SKBitmap.FromImage(topSurf.Snapshot());
        Assert.True(topBmp.GetPixel(210, 23).Alpha > 200);
    }
}
