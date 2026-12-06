using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using Xunit;

namespace NotchIsland.Tests;

public sealed class SettingsAndFocusTimerTests
{
    [Fact]
    public void SettingsStore_PersistsAndNormalizesValues()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"macisland_test_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tempFile);
            store.Update(s =>
            {
                s.Shape = IslandShape.Island;
                s.DistanceFromTop = 999; // should clamp to 32
                s.Visualizer = VisualizerStyle.Bars;
                s.Font = IslandFontFamily.Inter;
                s.ActiveWidgets = Enum.GetValues<WidgetKind>().ToList(); // should clamp to 4
            });

            var reloaded = new SettingsStore(tempFile);
            Assert.Equal(IslandShape.Island, reloaded.Current.Shape);
            Assert.Equal(32, reloaded.Current.DistanceFromTop);
            Assert.Equal(VisualizerStyle.Bars, reloaded.Current.Visualizer);
            Assert.Equal(IslandFontFamily.Inter, reloaded.Current.Font);
            Assert.Equal(4, reloaded.Current.ActiveWidgets.Count);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void ResolveOpenTab_SkipsDisabledTabAndFallsBackToWidgetsWhenIdle()
    {
        var s = new AppSettings
        {
            WhenIslandOpens = OpenTabBehavior.Music
        };
        Assert.Equal(IslandTabId.Music, s.ResolveOpenTab(isMediaPlaying: true));
        Assert.Equal(IslandTabId.Widgets, s.ResolveOpenTab(isMediaPlaying: false));

        s.WhenIslandOpens = OpenTabBehavior.LastTab;
        s.LastActiveTab = IslandTabId.Shelf;
        s.Tabs.First(t => t.Id == IslandTabId.Shelf).Enabled = false;
        Assert.NotEqual(IslandTabId.Shelf, s.ResolveOpenTab(isMediaPlaying: false));
    }

    [Fact]
    public void SettingsSearchCatalog_FindsExpectedSettings()
    {
        var hits = SettingsSearchCatalog.Search("processor");
        Assert.Contains(hits, h => h.PageId == "General" && h.Label == "Draw with the processor");

        var streamHits = SettingsSearchCatalog.Search("capture");
        Assert.Contains(streamHits, h => h.PageId == "Streaming");
    }

    [Fact]
    public void FocusTimerEngine_CountsDownAndSwitchesToBreakPhase()
    {
        var timer = new FocusTimerEngine(workMinutes: 5, breakMinutes: 2);
        bool? completedWork = null;
        timer.PhaseCompleted += w => completedWork = w;

        timer.ToggleRun();
        for (int i = 0; i < 5 * 60; i++)
            timer.TickOneSecond();

        Assert.True(completedWork);
        Assert.True(timer.IsBreakPhase);
        Assert.Equal("02:00", timer.FormattedRemaining);
    }
}
