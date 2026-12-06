using System.Text.Json.Serialization;

namespace NotchIsland.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IslandShape
{
    Island,
    Notch
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OpenTabBehavior
{
    LastTab,
    Music
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TriStateSystemMode
{
    SameAsWindows,
    On,
    Off
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RestingContentMode
{
    Nothing,
    Pet,
    Clock,
    Weather,
    SystemStats
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PetKind
{
    Cat,
    Dog,
    Bunny
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MotionMode
{
    Fluid,
    Balanced,
    BatterySaver
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VisualizerStyle
{
    Pixels,
    Bars
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IslandFontFamily
{
    Geist,
    Inter,
    Roboto,
    NotoSans,
    Manrope,
    Nunito
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IslandEdge
{
    TopCenter,
    TopLeft,
    TopRight,
    Left,
    Right
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OpenTriggerMode
{
    Hover,
    Click
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PillScrollGesture
{
    Volume,
    Brightness,
    TrackSkip,
    None
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MusicBackdropMode
{
    DynamicGlow,
    FullBlurredArt,
    MinimalObsidian
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SurfaceTheme
{
    Black,
    PureBlack,
    PureWhite,
    Graphite,
    Glass,
    Acrylic,
    Rose,
    Lavender,
    Peach,
    Sakura,
    CandyGlass
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProgressBarStyle
{
    Wave,
    Pixels,
    Comet,
    SongShape,
    Simple,
    Hearts
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HudPositionMode
{
    TopIsland,
    RightSideEdge
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HudAnimationStyle
{
    Spring,
    Smooth
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NotificationPriority
{
    Normal = 1,
    Critical = 2,
    Call = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IslandTabId
{
    Music,
    Web,
    Notifications,
    Shelf,
    Clipboard,
    Widgets,
    Controls,
    Tools,
    Phone,
    Calls
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WidgetKind
{
    Calendar,
    FocusTimer,
    Weather,
    SystemMonitor,
    WorldClock,
    QuickNotes
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PowerPlanMode
{
    Battery,
    Balanced,
    Performance
}

public sealed class SiteBookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string BrandHex { get; set; } = "#2A2A2E";
    public string GlyphText { get; set; } = "W";
}

public sealed class QuickLaunchSlot
{
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
}

public sealed class ShortcutBinding
{
    public string ActionId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Keys { get; set; } = string.Empty;
}

public sealed class TabConfig
{
    public IslandTabId Id { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class AppSettings
{
    // 1. General
    public string Language { get; set; } = "Same as Windows";
    public bool RunAtStartup { get; set; } = true;
    public bool SlimStripUnderMaximized { get; set; } = true;
    public OpenTabBehavior WhenIslandOpens { get; set; } = OpenTabBehavior.LastTab;
    public IslandTabId LastActiveTab { get; set; } = IslandTabId.Music;
    public bool DrawWithProcessor { get; set; } = false;

    // 2. Accessibility
    public string TextSize { get; set; } = "Same as Windows";
    public TriStateSystemMode HigherContrastText { get; set; } = TriStateSystemMode.SameAsWindows;
    public TriStateSystemMode ReduceMotion { get; set; } = TriStateSystemMode.SameAsWindows;
    public bool KeepNoticesLonger { get; set; } = false;

    // 3. Appearance
    public IslandShape Shape { get; set; } = IslandShape.Notch;
    public int DistanceFromTop { get; set; } = 6;
    public RestingContentMode WhenRestingShow { get; set; } = RestingContentMode.Nothing;
    public PetKind Pet { get; set; } = PetKind.Cat;
    public int SizePercent { get; set; } = 100;
    public int OpenSizePercent { get; set; } = 100;
    public MotionMode Motion { get; set; } = MotionMode.Fluid;
    public VisualizerStyle Visualizer { get; set; } = VisualizerStyle.Pixels;
    public IslandFontFamily Font { get; set; } = IslandFontFamily.Geist;
    public int CornersPercent { get; set; } = 100;
    public int HorizontalCurvaturePercent { get; set; } = 100;
    public int VerticalCurvaturePercent { get; set; } = 100;
    public SurfaceTheme Surface { get; set; } = SurfaceTheme.Glass;
    public LiquidGlassSettings LiquidGlass { get; set; } = new();
    public string AccentHex { get; set; } = "#FFFFFF";
    public MusicBackdropMode MusicBackdrop { get; set; } = MusicBackdropMode.DynamicGlow;
    public ProgressBarStyle ProgressBarStyle { get; set; } = ProgressBarStyle.Wave;

    // 3A. Music Background (Appearance -> Music Background)
    public bool DynamicAlbumColors { get; set; } = true;
    public int AmbientGlowIntensity { get; set; } = 70;     // 0..100 %
    public int MusicBackgroundBlurPx { get; set; } = 18;    // 0..36 px
    public int ColorTransitionSpeedMs { get; set; } = 520;  // 150..1500 ms

    // 3B. Independent Compact Island Dimensions (matching IMG-D left compact proportions)
    public bool CompactLayoutMigrated { get; set; } = false;
    public bool SignatureCompactMigrated { get; set; } = false;
    public int RestingWidthPx { get; set; } = 196;
    public int RestingHeightPx { get; set; } = 34;
    public int ExpandedWidthPx { get; set; } = 408;
    public int ExpandedHeightPx { get; set; } = 172;
    public int AlbumArtworkSizePx { get; set; } = 64;

    // 3C. Music -> Lyrics Settings
    public bool EnableAutomaticLyrics { get; set; } = true;
    public bool ShowLyricsInMusicCard { get; set; } = true;
    public bool ShowLyricsInRestingPill { get; set; } = true;
    public bool EnableLyricsSync { get; set; } = true;
    public bool ShowUpcomingLyrics { get; set; } = true;
    public bool AutoSwitchToLyricsView { get; set; } = false;
    public string PreferredLyricsProvider { get; set; } = "LRCLIB";
    public int LyricsFontSizePx { get; set; } = 19;

    // 4. Island & System HUD
    public bool IslandVisible { get; set; } = true;
    public string MonitorMode { get; set; } = "Primary";
    public IslandEdge ScreenEdge { get; set; } = IslandEdge.TopCenter;
    public OpenTriggerMode OpenTrigger { get; set; } = OpenTriggerMode.Hover;
    public bool AutoCloseOnCursorLeave { get; set; } = true;
    public int AutoCloseDistancePx { get; set; } = 120;
    public int HoverOpenDelayMs { get; set; } = 180;
    public int HoverCloseDelayMs { get; set; } = 320;
    public bool HideInFullscreen { get; set; } = true;
    public PillScrollGesture ScrollGesture { get; set; } = PillScrollGesture.Volume;

    public bool EnableVolumeHud { get; set; } = true;
    public bool EnableBrightnessHud { get; set; } = true;
    public int VolumeHudDurationMs { get; set; } = 1800;
    public int BrightnessHudDurationMs { get; set; } = 1800;
    public HudPositionMode HudPosition { get; set; } = HudPositionMode.TopIsland;
    public HudAnimationStyle HudAnimation { get; set; } = HudAnimationStyle.Spring;

    // 5. Taskbar
    public bool TaskbarCompanionEnabled { get; set; } = false;
    public bool SyncTaskbarFont { get; set; } = true;
    public bool AutoHideSystemTaskbar { get; set; } = false;

    // 6. Panels & Smart Notifications
    public List<TabConfig> Tabs { get; set; } = DefaultTabs();
    public int MaxClipboardItems { get; set; } = 60;
    public int ShelfAutoClearMinutes { get; set; } = 0; // 0 = keep until cleared
    public bool EnableNotificationIntegration { get; set; } = true;
    public int NotificationDisplayDurationMs { get; set; } = 4200;
    public bool GroupNotifications { get; set; } = true;
    public bool ShowNotificationAppIcon { get; set; } = true;
    public bool ShowNotificationHistory { get; set; } = true;
    public bool EnableNotificationSounds { get; set; } = false;
    public bool HideSensitiveNotificationContent { get; set; } = false;

    // 7. Widgets (max 4 active slots -> "Remove one to add another")
    public List<WidgetKind> ActiveWidgets { get; set; } =
    [
        WidgetKind.Calendar,
        WidgetKind.FocusTimer,
        WidgetKind.Weather,
        WidgetKind.SystemMonitor
    ];
    public string WeatherCity { get; set; } = "Auto";
    public bool WeatherUseFahrenheit { get; set; } = false;
    public int FocusWorkMinutes { get; set; } = 25;
    public int FocusBreakMinutes { get; set; } = 5;
    public bool FocusPlayChime { get; set; } = true;
    public int MetricsRefreshMs { get; set; } = 1500;
    public bool ShowGpuTemperature { get; set; } = true;

    // 8. Wallpaper
    public bool SyncIdleTintWithWallpaper { get; set; } = true;
    public string CustomAccentHex { get; set; } = "#FFFFFF";

    // 9. Calls
    public bool AutoShowOnActiveCall { get; set; } = true;
    public bool MirrorCameraPreview { get; set; } = true;
    public string PreferredOutputDeviceId { get; set; } = string.Empty;
    public string PreferredInputDeviceId { get; set; } = string.Empty;

    // 10. Streaming
    public bool HideFromScreenCapture { get; set; } = false;
    public bool BlurPrivateContentWhenSharing { get; set; } = true;

    // 11. Gaming
    public bool HideInFullscreenGames { get; set; } = true;
    public bool ShowMinimalFpsInGames { get; set; } = false;
    public bool SilenceNoticesDuringGaming { get; set; } = true;

    // 12. AI Agents
    public bool EnableAiAgentMonitor { get; set; } = true;
    public int AiAgentWebhookPort { get; set; } = 48721;
    public bool NotifyOnAgentCompletion { get; set; } = true;

    // 13. Tools
    public string CaptureSaveFolder { get; set; } = string.Empty; // default Pictures\Screenshots
    public bool AutoCopyScreenshots { get; set; } = true;
    public int RecordingFps { get; set; } = 30;
    public bool RecordSystemAudio { get; set; } = true;
    public List<QuickLaunchSlot> QuickLaunchSlots { get; set; } = DefaultQuickLaunchSlots();

    // Web Sites
    public List<SiteBookmark> WebSites { get; set; } = DefaultSites();

    // 14. Keys
    public List<ShortcutBinding> Shortcuts { get; set; } = DefaultShortcuts();

    public static List<TabConfig> DefaultTabs() =>
    [
        new() { Id = IslandTabId.Music, Enabled = true },
        new() { Id = IslandTabId.Web, Enabled = true },
        new() { Id = IslandTabId.Notifications, Enabled = true },
        new() { Id = IslandTabId.Shelf, Enabled = true },
        new() { Id = IslandTabId.Clipboard, Enabled = true },
        new() { Id = IslandTabId.Widgets, Enabled = true },
        new() { Id = IslandTabId.Controls, Enabled = true },
        new() { Id = IslandTabId.Tools, Enabled = true },
        new() { Id = IslandTabId.Phone, Enabled = true },
        new() { Id = IslandTabId.Calls, Enabled = true }
    ];

    public static List<SiteBookmark> DefaultSites() =>
    [
        new() { Id = "ytmusic", Name = "YT Music", Url = "https://music.youtube.com", BrandHex = "#E11D48", GlyphText = "YT" },
        new() { Id = "youtube", Name = "YouTube", Url = "https://www.youtube.com", BrandHex = "#DC2626", GlyphText = "▶" },
        new() { Id = "spotify", Name = "Spotify", Url = "https://open.spotify.com", BrandHex = "#1DB954", GlyphText = "S" }
    ];

    public static List<QuickLaunchSlot> DefaultQuickLaunchSlots() =>
        Enumerable.Range(0, 6).Select(i => new QuickLaunchSlot { Index = i }).ToList();

    public static List<ShortcutBinding> DefaultShortcuts() =>
    [
        new() { ActionId = "toggle_island", Label = "Toggle island open/closed", Keys = "Ctrl+Alt+Space" },
        new() { ActionId = "open_island", Label = "Open island", Keys = "Ctrl+Alt+Up" },
        new() { ActionId = "close_island", Label = "Close island", Keys = "Ctrl+Alt+Down" },
        new() { ActionId = "toggle_visibility", Label = "Hide / Show island", Keys = "Ctrl+Alt+X" },
        new() { ActionId = "play_pause", Label = "Play / Pause media", Keys = "Ctrl+Alt+P" },
        new() { ActionId = "next_track", Label = "Next track", Keys = "Ctrl+Alt+Right" },
        new() { ActionId = "prev_track", Label = "Previous track", Keys = "Ctrl+Alt+Left" },
        new() { ActionId = "mute_mic", Label = "Toggle microphone mute", Keys = "Ctrl+Alt+M" },
        new() { ActionId = "screenshot", Label = "Take full screenshot", Keys = "Ctrl+Alt+S" },
        new() { ActionId = "snip", Label = "Snip screen region", Keys = "Ctrl+Shift+Alt+S" },
        new() { ActionId = "record", Label = "Start / Stop screen recording", Keys = "Ctrl+Alt+R" },
        new() { ActionId = "toggle_capture_hide", Label = "Toggle hide from screen capture", Keys = "Ctrl+Alt+H" },
        new() { ActionId = "open_settings", Label = "Open Mac Island Settings", Keys = "Ctrl+Alt+," }
    ];

    public string ResolveFontFamilyName() => Font switch
    {
        IslandFontFamily.Geist => "Geist, Segoe UI Variable Display, Segoe UI",
        IslandFontFamily.Inter => "Inter, Segoe UI Variable Display, Segoe UI",
        IslandFontFamily.Roboto => "Roboto, Segoe UI",
        IslandFontFamily.NotoSans => "Noto Sans, Segoe UI",
        IslandFontFamily.Manrope => "Manrope, Segoe UI Variable Display, Segoe UI",
        IslandFontFamily.Nunito => "Nunito, Segoe UI",
        _ => "Segoe UI Variable Display, Segoe UI"
    };

    public double ResolveTextScale(double systemTextScale = 1.0) => TextSize switch
    {
        "90%" => 0.90,
        "100%" => 1.00,
        "110%" => 1.10,
        "125%" => 1.25,
        "140%" => 1.40,
        "150%" => 1.50,
        _ => Math.Clamp(systemTextScale, 0.85, 1.75)
    };

    public IslandTabId ResolveOpenTab(bool isMediaPlaying)
    {
        var enabled = Tabs.Where(t => t.Enabled).Select(t => t.Id).ToList();
        if (enabled.Count == 0) return IslandTabId.Music;

        // Every open while music is playing goes straight to Music (unless caller forced a higher-priority tab)
        if (isMediaPlaying && enabled.Contains(IslandTabId.Music))
            return IslandTabId.Music;

        if (WhenIslandOpens == OpenTabBehavior.Music && enabled.Contains(IslandTabId.Widgets))
            return IslandTabId.Widgets;

        return enabled.Contains(LastActiveTab) ? LastActiveTab : enabled[0];
    }
}
