using System.Text.Json;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    public string SettingsFilePath { get; }
    public AppSettings Current { get; private set; }

    public event Action<AppSettings>? SettingsChanged;

    public SettingsStore(string? customPath = null)
    {
        if (string.IsNullOrWhiteSpace(customPath))
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MacIsland");
            Directory.CreateDirectory(root);
            SettingsFilePath = Path.Combine(root, "settings.json");
        }
        else
        {
            var dir = Path.GetDirectoryName(customPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            SettingsFilePath = customPath;
        }

        Current = LoadOrDefault();
    }

    private AppSettings LoadOrDefault()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Normalize(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back safely to defaults on corrupted file
        }

        var defaults = new AppSettings();
        Normalize(defaults);
        return defaults;
    }

    public static void Normalize(AppSettings s)
    {
        s.DistanceFromTop = Math.Clamp(s.DistanceFromTop, 0, 32);
        s.SizePercent = Math.Clamp(s.SizePercent, 75, 150);
        s.OpenSizePercent = Math.Clamp(s.OpenSizePercent, 75, 150);
        s.CornersPercent = Math.Clamp(s.CornersPercent, 0, 100);
        s.HoverOpenDelayMs = Math.Clamp(s.HoverOpenDelayMs, 0, 1000);
        s.HoverCloseDelayMs = Math.Clamp(s.HoverCloseDelayMs, 50, 2000);
        s.AutoCloseDistancePx = Math.Clamp(s.AutoCloseDistancePx, 40, 300);
        IslandDimensionManager.Normalize(s);
        s.FocusWorkMinutes = Math.Clamp(s.FocusWorkMinutes, 5, 120);
        s.FocusBreakMinutes = Math.Clamp(s.FocusBreakMinutes, 1, 60);
        s.MetricsRefreshMs = Math.Clamp(s.MetricsRefreshMs, 500, 5000);
        s.MaxClipboardItems = Math.Clamp(s.MaxClipboardItems, 10, 250);
        s.RecordingFps = s.RecordingFps >= 45 ? 60 : 30;

        if (s.Tabs is null || s.Tabs.Count == 0)
            s.Tabs = AppSettings.DefaultTabs();
        else
        {
            foreach (var tab in Enum.GetValues<IslandTabId>())
            {
                if (s.Tabs.All(t => t.Id != tab))
                    s.Tabs.Add(new TabConfig { Id = tab, Enabled = true });
            }
        }

        if (s.WebSites is null || s.WebSites.Count == 0)
            s.WebSites = AppSettings.DefaultSites();

        if (s.QuickLaunchSlots is null || s.QuickLaunchSlots.Count < 6)
        {
            s.QuickLaunchSlots ??= [];
            while (s.QuickLaunchSlots.Count < 6)
                s.QuickLaunchSlots.Add(new QuickLaunchSlot { Index = s.QuickLaunchSlots.Count });
        }

        if (s.ActiveWidgets is null || s.ActiveWidgets.Count == 0)
        {
            s.ActiveWidgets = [WidgetKind.Calendar, WidgetKind.FocusTimer, WidgetKind.Weather, WidgetKind.SystemMonitor];
        }
        else if (s.ActiveWidgets.Count > 4)
        {
            s.ActiveWidgets = s.ActiveWidgets.Take(4).ToList();
        }

        if (s.Shortcuts is null || s.Shortcuts.Count == 0)
        {
            s.Shortcuts = AppSettings.DefaultShortcuts();
        }
        else
        {
            foreach (var def in AppSettings.DefaultShortcuts())
            {
                if (s.Shortcuts.All(k => k.ActionId != def.ActionId))
                    s.Shortcuts.Add(def);
            }
        }
    }

    public void Update(Action<AppSettings> mutate)
    {
        AppSettings snapshot;
        lock (_gate)
        {
            mutate(Current);
            Normalize(Current);
            SaveLocked();
            snapshot = Current;
        }
        SettingsChanged?.Invoke(snapshot);
    }

    public void ResetToDefaults()
    {
        AppSettings snapshot;
        lock (_gate)
        {
            Current = new AppSettings();
            Normalize(Current);
            SaveLocked();
            snapshot = Current;
        }
        SettingsChanged?.Invoke(snapshot);
    }

    public string ExportJson()
    {
        lock (_gate)
        {
            return JsonSerializer.Serialize(Current, JsonOptions);
        }
    }

    public bool TryImportJson(string json)
    {
        try
        {
            var imported = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (imported is null) return false;
            Normalize(imported);
            lock (_gate)
            {
                Current = imported;
                SaveLocked();
            }
            SettingsChanged?.Invoke(Current);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SaveLocked()
    {
        try
        {
            var tmp = SettingsFilePath + ".tmp";
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, SettingsFilePath, overwrite: true);
        }
        catch
        {
            // Ignore transient IO contention
        }
    }
}

public sealed record SettingSearchItem(string PageId, string PageTitle, string Label, string Description);

public static class SettingsSearchCatalog
{
    public static readonly IReadOnlyList<SettingSearchItem> All =
    [
        new("General", "General", "Language", "The island, its notices and this window. Changes apply straight away."),
        new("General", "General", "Run at startup", "Start Mac Island when you sign in to Windows."),
        new("General", "General", "Slim strip under maximized windows", "Collapse to a thin line so the island never covers browser tabs. Rest the cursor on it to open."),
        new("General", "General", "When the island opens", "Last tab opens the card on the tab you were on when it closed, even after a restart. Music always opens on the music card."),
        new("General", "General", "Draw with the processor", "If a black box shows around the island, or it flickers, your graphics card's driver is the likely cause."),

        new("Accessibility", "Accessibility", "Text size", "Text in Settings and Mac Island's other windows."),
        new("Accessibility", "Accessibility", "Higher contrast text", "Descriptions and other secondary text are drawn brighter."),
        new("Accessibility", "Accessibility", "Reduce motion", "The island opens and closes without bouncing, and does not pulse when something changes."),
        new("Accessibility", "Accessibility", "Keep notices longer", "Notices, reminders and other messages stay on the island twice as long."),

        new("Appearance", "Appearance", "Shape", "Island floats just below the top edge, round all over. Notch hangs from the edge and curves into it, like a MacBook's."),
        new("Appearance", "Appearance", "Distance from top", "Space between the top of the screen and the island, or the side of the screen when it sits on a side."),
        new("Appearance", "Appearance", "When resting, show", "What the island shows while nothing plays and nothing is going on."),
        new("Appearance", "Appearance", "Pet", "Who lives on the resting island. Cat, Dog, or Bunny walks about, sits, blinks and naps."),
        new("Appearance", "Appearance", "Size", "The pill, the card and its text scale together."),
        new("Appearance", "Appearance", "Open size", "How big the island grows when it opens."),
        new("Appearance", "Appearance", "Motion", "Fluid moves at your screen's full refresh rate. Battery saver keeps it under 60 frames a second."),
        new("Appearance", "Appearance", "Visualizer", "What plays beside the artwork on the pill while music plays: bars of square pixels, or smooth rounded bars."),
        new("Appearance", "Appearance", "Synced lyrics", "Show Apple Music-style karaoke sweep lyrics with depth blur in the Music card and resting pill."),
        new("Appearance", "Appearance", "Font", "Geist, Inter, Roboto, Noto Sans, Manrope, Nunito."),
        new("Appearance", "Appearance", "Surface", "11 surface chips: Black, Pure black (OLED), Pure white, Graphite, Glass, Acrylic, Rosé, Lavender, Peach, Sakura, Candy glass."),
        new("Appearance", "Appearance", "Accent", "12 accent swatches for visualizer, progress and level bars."),
        new("Island", "Island", "Open island length & height", "Compact open island width (360–900 DIP), height (150–460 DIP), and Reset to compact."),
        new("Appearance", "Appearance", "Music Background & Dynamic Album Colors", "K-Means Dynamic Album Colors, Ambient Glow Intensity, Background Blur, and Color Transition Speed."),
        new("General", "General", "Open / Close / Quit island", "Open, collapse, hide, or quit Mac Island directly from Settings."),
        new("Music", "Music", "Music Card & Progress Bar", "Background (Album colours / Plain) and 6 progress bar styles: Wave, Pixels, Comet, Song shape, Simple, Hearts."),
        new("Music", "Music", "Lyrics & Synchronization", "Automatic lyrics detection, sync, upcoming lyrics, auto-switch to Lyrics View, provider, and font size."),
        new("Island", "Island", "System HUD (Volume & Brightness)", "Animated Volume & Brightness HUD on top island or right side edge, durations, and animation style."),
        new("Panels", "Panels", "Smart Notifications", "Windows notification banners inside the island, grouping, app icon, sound, and hide sensitive content."),
        new("Island", "Island", "Close island & Visibility", "Show/hide the island, toggle auto-close when cursor leaves, and configure close distance."),
        new("Island", "Island", "Monitor & Screen edge", "Choose which display and edge the island sits on."),
        new("Island", "Island", "Open trigger & Hover delay", "Hover or Click to expand, plus open and close delay timing."),
        new("Island", "Island", "Scroll gesture", "Scroll on the resting pill to adjust volume, brightness, or skip tracks."),

        new("Taskbar", "Taskbar", "Taskbar companion & Font sync", "Coordinate typography and visibility with the Windows taskbar."),
        new("Panels", "Panels", "Visible island tabs", "Enable, disable, or reorder the 10 tabs in the expanded card."),
        new("Widgets", "Widgets", "Active widgets (max 4)", "Calendar, Focus timer, Weather, System monitor. Remove one to add another."),
        new("Wallpaper", "Wallpaper", "Wallpaper accent sync", "Tint the idle island subtly using your desktop wallpaper colors."),
        new("Calls", "Calls", "Auto-show on active call", "Surface mic mute and device controls automatically during calls."),
        new("Streaming", "Streaming", "Hide from screen capture", "Exclude Mac Island windows from OBS, Discord, Teams, and screen recorders (WDA_EXCLUDEFROMCAPTURE)."),
        new("Gaming", "Gaming", "Fullscreen game behavior", "Hide or minimize the island automatically while playing fullscreen games."),
        new("AiAgents", "AI agents", "AI agent monitor", "Show live progress and completion notices for coding agents on the island."),
        new("Tools", "Tools", "Screenshot, Snip, Record & Quick launch", "Configure capture save folder, FPS, and the 6 quick-launch slots."),
        new("Keys", "Keys", "Keyboard shortcuts", "Customize global hotkeys for every island action."),
        new("About", "About", "Version, Export & Reset", "View renderer status, export or import settings, or reset everything.")
    ];

    public static IReadOnlyList<SettingSearchItem> Search(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var q = query.Trim();
        return All.Where(item =>
            item.PageTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            item.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            item.Description.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
