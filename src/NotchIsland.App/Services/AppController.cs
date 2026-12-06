using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using NotchIsland.Platform.Services;
using NotchIsland.Rendering.Renderers;

namespace NotchIsland.App.Services;

/// <summary>
/// Central application coordinator owning all platform services, Shelf items, Focus Timer,
/// Transient Notices, and cross-window state synchronization between IslandWindow & SettingsWindow.
/// </summary>
public sealed class AppController : IDisposable
{
    public SettingsStore Settings { get; }
    public MediaSessionService Media { get; }
    public LyricsService Lyrics { get; }
    public LyricsSynchronizationEngine LyricsSync { get; } = new();
    public AudioControlService Audio { get; }
    public SystemVolumeMonitor VolumeMonitor { get; }
    public BrightnessMonitor BrightnessMonitor { get; }
    public SystemHudController Hud { get; }
    public SystemControlService SystemControls { get; }
    public NotificationService Notifications { get; }
    public NotificationQueue NotificationQueue { get; } = new();
    public ClipboardHistoryService Clipboard { get; }
    public SystemMetricsService Metrics { get; }
    public WeatherService Weather { get; }
    public ScreenCaptureService Capture { get; }
    public WindowMonitorService WindowMonitor { get; }
    public GlobalHotkeyService Hotkeys { get; }
    public CameraPreviewService Camera { get; }
    public AiAgentMonitorService AiAgents { get; }
    public LanPhoneTransferService PhoneTransfer { get; }
    public FocusTimerEngine FocusTimer { get; }
    public PetSpriteState PetState { get; } = new();

    public ObservableCollection<ShelfFileItem> ShelfFiles { get; } = [];
    public TransientNotice? ActiveNotice { get; private set; }
    public AiAgentActivity? ActiveAiAgent { get; private set; }

    private readonly DispatcherTimer _secondTimer;
    private readonly DispatcherTimer _weatherTimer;
    private bool _lastRunAtStartup;
    private bool _lastAiEnabled;
    private int _lastAiPort;
    private string _lastShortcutsSig = string.Empty;
    private int _lastMetricsIntervalMs;
    private bool _disposed;

    public event Action? UiRefreshRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ToggleIslandRequested;
    public event Action? OpenIslandRequested;
    public event Action? CloseIslandRequested;
    public event Action? QuitAppRequested;
    public event Action? TriggerSnipRequested;

    public AppController()
    {
        Settings = new SettingsStore();
        Media = new MediaSessionService();
        Lyrics = new LyricsService { AutoFetchEnabled = Settings.Current.EnableAutomaticLyrics };
        Audio = new AudioControlService();
        VolumeMonitor = new SystemVolumeMonitor();
        BrightnessMonitor = new BrightnessMonitor();
        Hud = new SystemHudController(Settings);
        SystemControls = new SystemControlService(Audio);
        Notifications = new NotificationService();
        Clipboard = new ClipboardHistoryService { MaxItems = Settings.Current.MaxClipboardItems };
        Metrics = new SystemMetricsService();
        Weather = new WeatherService();
        Capture = new ScreenCaptureService();
        WindowMonitor = new WindowMonitorService();
        Hotkeys = new GlobalHotkeyService();
        Camera = new CameraPreviewService();
        AiAgents = new AiAgentMonitorService();
        FocusTimer = new FocusTimerEngine(Settings.Current.FocusWorkMinutes, Settings.Current.FocusBreakMinutes);

        PhoneTransfer = new LanPhoneTransferService(
            () => ShelfFiles.ToList(),
            OnFileReceivedFromPhone,
            OnTextReceivedFromPhone);

        _secondTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _secondTimer.Tick += OnOneSecondTick;

        _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(25) };
        _weatherTimer.Tick += (_, _) => _ = Weather.RefreshAsync(Settings.Current.WeatherCity);

        WireEvents();
    }

    private void WireEvents()
    {
        _lastRunAtStartup = Settings.Current.RunAtStartup;
        _lastAiEnabled = Settings.Current.EnableAiAgentMonitor;
        _lastAiPort = Settings.Current.AiAgentWebhookPort;
        _lastMetricsIntervalMs = Settings.Current.MetricsRefreshMs;
        _lastShortcutsSig = BuildShortcutsSignature(Settings.Current.Shortcuts);

        Settings.SettingsChanged += s =>
        {
            Clipboard.MaxItems = s.MaxClipboardItems;
            if (s.MetricsRefreshMs != _lastMetricsIntervalMs)
            {
                _lastMetricsIntervalMs = s.MetricsRefreshMs;
                Metrics.UpdateInterval(s.MetricsRefreshMs);
            }
            FocusTimer.Configure(s.FocusWorkMinutes, s.FocusBreakMinutes);
            if (s.RunAtStartup != _lastRunAtStartup)
            {
                _lastRunAtStartup = s.RunAtStartup;
                SystemControls.SetRunAtStartup(s.RunAtStartup);
            }
            var sig = BuildShortcutsSignature(s.Shortcuts);
            if (sig != _lastShortcutsSig)
            {
                _lastShortcutsSig = sig;
                Hotkeys.ApplyBindings(s.Shortcuts);
            }
            Lyrics.AutoFetchEnabled = s.EnableAutomaticLyrics;
            Hud.ApplyCaptureExclusion(s.HideFromScreenCapture);
            if (s.EnableAiAgentMonitor != _lastAiEnabled || s.AiAgentWebhookPort != _lastAiPort)
            {
                _lastAiEnabled = s.EnableAiAgentMonitor;
                _lastAiPort = s.AiAgentWebhookPort;
                if (s.EnableAiAgentMonitor) AiAgents.Start(s.AiAgentWebhookPort);
                else AiAgents.Stop();
            }
            UiRefreshRequested?.Invoke();
        };

        VolumeMonitor.VolumeChanged += (pct, muted, delta) =>
            Hud.OnVolumeChanged(pct, muted, delta, EffectiveReduceMotion);

        BrightnessMonitor.BrightnessChanged += (pct, delta) =>
            Hud.OnBrightnessChanged(pct, delta, EffectiveReduceMotion);

        SystemControls.BrightnessSetManually += pct =>
            BrightnessMonitor.NotifyExternalBrightnessChange(pct);

        Hud.HudChanged += () => UiRefreshRequested?.Invoke();

        NotificationQueue.ActiveBannerChanged += _ => UiRefreshRequested?.Invoke();

        FocusTimer.PhaseCompleted += finishedWork =>
        {
            if (Settings.Current.FocusPlayChime)
                Audio.PlaySpeakerTestChime();
            var title = finishedWork ? "Focus session complete" : "Break finished";
            var body = finishedWork ? "Time for a quick recharge." : "Ready for the next focus block.";
            Notifications.PushInternalNotice("Focus Timer", title, body, "#F59E0B");
            ShowTransientNotice(title, body, "#F59E0B");
        };

        Notifications.NewNotificationArrived += entry =>
        {
            if (!Settings.Current.EnableNotificationIntegration)
                return;
            if (Settings.Current.SilenceNoticesDuringGaming && WindowMonitor.IsForegroundFullscreen)
                return;

            double secs = (Settings.Current.NotificationDisplayDurationMs / 1000.0)
                          * (Settings.Current.KeepNoticesLonger ? 2.0 : 1.0);
            NotificationQueue.Enqueue(entry, secs, Settings.Current.GroupNotifications);

            if (Settings.Current.EnableNotificationSounds)
                Audio.PlaySpeakerTestChime();
        };

        AiAgents.ActivityUpdated += act =>
        {
            ActiveAiAgent = act;
            if (act.Status == "finished" && Settings.Current.NotifyOnAgentCompletion)
            {
                Notifications.PushInternalNotice(act.AgentName, $"{act.AgentName} — Finished", act.Message, "#38BDF8");
            }
            UiRefreshRequested?.Invoke();
        };

        Hotkeys.HotkeyTriggered += HandleGlobalHotkey;
        Media.StateChanged += st =>
        {
            LyricsSync.UpdatePlayback(st);
            Lyrics.OnMediaStateChanged(st);
        };
        Lyrics.LyricsChanged += _ => UiRefreshRequested?.Invoke();
    }

    public async Task InitializeAsync(IntPtr islandHwnd)
    {
        WindowMonitor.RegisterOwnWindow(islandHwnd);
        WindowMonitor.Start();
        Clipboard.AttachToWindow(islandHwnd);
        Hotkeys.Attach(islandHwnd);
        Hotkeys.ApplyBindings(Settings.Current.Shortcuts);

        Metrics.Start(Settings.Current.MetricsRefreshMs);
        VolumeMonitor.Start();
        var (initBright, _) = SystemControls.GetBrightness();
        BrightnessMonitor.Start(initBright);
        if (Settings.Current.EnableAiAgentMonitor)
            AiAgents.Start(Settings.Current.AiAgentWebhookPort);

        _secondTimer.Start();
        _weatherTimer.Start();

        await Media.InitializeAsync();
        await Notifications.InitializeAsync();
        _ = Weather.RefreshAsync(Settings.Current.WeatherCity);
    }

    private void OnOneSecondTick(object? sender, EventArgs e)
    {
        FocusTimer.TickOneSecond();
        double bannerSecs = (Settings.Current.NotificationDisplayDurationMs / 1000.0)
                            * (Settings.Current.KeepNoticesLonger ? 2.0 : 1.0);
        NotificationQueue.Tick(DateTimeOffset.UtcNow, bannerSecs);
        if (ActiveNotice is not null && DateTimeOffset.UtcNow >= ActiveNotice.ExpiresAtUtc)
        {
            ActiveNotice = null;
            UiRefreshRequested?.Invoke();
        }
    }

    public void ShowTransientNotice(string title, string subtitle, string accentHex = "#FFFFFF")
    {
        double seconds = Settings.Current.KeepNoticesLonger ? 7.0 : 3.5;
        ActiveNotice = new TransientNotice
        {
            Title = title,
            Subtitle = subtitle,
            AccentHex = accentHex,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(seconds)
        };
        UiRefreshRequested?.Invoke();
    }

    public void AddFilesToShelf(IEnumerable<string> paths)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            foreach (var p in paths)
            {
                if (!File.Exists(p) && !Directory.Exists(p)) continue;
                if (ShelfFiles.Any(f => f.FullPath.Equals(p, StringComparison.OrdinalIgnoreCase))) continue;
                long size = File.Exists(p) ? new FileInfo(p).Length : 0;
                ShelfFiles.Add(new ShelfFileItem { FullPath = p, SizeBytes = size });
            }
            UiRefreshRequested?.Invoke();
        });
    }

    public void RemoveShelfFile(string id)
    {
        var item = ShelfFiles.FirstOrDefault(f => f.Id == id);
        if (item is not null) ShelfFiles.Remove(item);
        UiRefreshRequested?.Invoke();
    }

    public void ExportAllShelfFilesToDownloads()
    {
        if (ShelfFiles.Count == 0) return;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "MacIsland_Shelf");
        Directory.CreateDirectory(dir);
        int copied = 0;
        foreach (var item in ShelfFiles)
        {
            try
            {
                if (File.Exists(item.FullPath))
                {
                    File.Copy(item.FullPath, Path.Combine(dir, item.FileName), overwrite: true);
                    copied++;
                }
            }
            catch { }
        }
        ShowTransientNotice($"Exported {copied} file(s)", dir, "#34D399");
    }

    public void TakeFullScreenshot()
    {
        var file = Capture.CaptureFullScreen(Settings.Current.CaptureSaveFolder, Settings.Current.AutoCopyScreenshots);
        Notifications.PushInternalNotice("Snipping", "Screenshot copied to clipboard", "Automatically saved to screenshots folder.", "#34D399");
        ShowTransientNotice("Screenshot saved", Path.GetFileName(file), "#34D399");
    }

    public void ToggleRecording()
    {
        Capture.ToggleRecording(Settings.Current.CaptureSaveFolder, Settings.Current.RecordingFps);
        if (Capture.IsRecording)
            ShowTransientNotice("Recording started", "Click Record again to stop", "#EF4444");
        else
            Notifications.PushInternalNotice("Recorder", "Screen recording saved", "Saved to your captures folder.", "#EF4444");
        UiRefreshRequested?.Invoke();
    }

    public void RequestOpenSettings() => OpenSettingsRequested?.Invoke();
    public void RequestOpenIsland() => OpenIslandRequested?.Invoke();
    public void RequestCloseIsland() => CloseIslandRequested?.Invoke();
    public void RequestToggleIsland() => ToggleIslandRequested?.Invoke();
    public void RequestQuitApp() => QuitAppRequested?.Invoke();
    public void RequestSnip() => TriggerSnipRequested?.Invoke();

    private void OnFileReceivedFromPhone(string path)
    {
        AddFilesToShelf([path]);
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            Notifications.PushInternalNotice("Phone", "File received from phone", Path.GetFileName(path), "#38BDF8");
        });
    }

    private void OnTextReceivedFromPhone(string text)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            try { System.Windows.Clipboard.SetText(text); } catch { }
            Notifications.PushInternalNotice("Phone", "Snippet received from phone", text, "#38BDF8");
        });
    }

    private void HandleGlobalHotkey(string actionId)
    {
        switch (actionId)
        {
            case "toggle_island": ToggleIslandRequested?.Invoke(); break;
            case "open_island": OpenIslandRequested?.Invoke(); break;
            case "close_island": CloseIslandRequested?.Invoke(); break;
            case "toggle_visibility":
                Settings.Update(s => s.IslandVisible = !s.IslandVisible);
                break;
            case "play_pause": _ = Media.TogglePlayPauseAsync(); break;
            case "next_track": _ = Media.NextTrackAsync(); break;
            case "prev_track": _ = Media.PreviousTrackAsync(); break;
            case "mute_mic":
                bool muted = Audio.ToggleMicrophoneMute();
                ShowTransientNotice(muted ? "Mic muted" : "Mic on", "Global shortcut", muted ? "#EF4444" : "#22C55E");
                break;
            case "screenshot": TakeFullScreenshot(); break;
            case "snip": TriggerSnipRequested?.Invoke(); break;
            case "record": ToggleRecording(); break;
            case "toggle_capture_hide":
                Settings.Update(s => s.HideFromScreenCapture = !s.HideFromScreenCapture);
                ShowTransientNotice(Settings.Current.HideFromScreenCapture ? "Hidden from capture" : "Visible to capture", "Streaming mode", "#A855F7");
                break;
            case "open_settings": OpenSettingsRequested?.Invoke(); break;
        }
    }

    public bool EffectiveReduceMotion => Settings.Current.ReduceMotion switch
    {
        TriStateSystemMode.On => true,
        TriStateSystemMode.Off => false,
        _ => SystemControlService.SystemPrefersReduceMotion()
    };

    public bool EffectiveHighContrast => Settings.Current.HigherContrastText switch
    {
        TriStateSystemMode.On => true,
        TriStateSystemMode.Off => false,
        _ => SystemControlService.SystemUsesHighContrast()
    };

    private static string BuildShortcutsSignature(IEnumerable<ShortcutBinding> bindings) =>
        string.Join("|", bindings.Select(b => $"{b.ActionId}={b.Keys}"));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _secondTimer.Stop();
        _weatherTimer.Stop();
        Media.Dispose();
        Lyrics.Dispose();
        VolumeMonitor.Dispose();
        BrightnessMonitor.Dispose();
        Hud.Dispose();
        Audio.Dispose();
        Notifications.Dispose();
        Clipboard.Dispose();
        Metrics.Dispose();
        Weather.Dispose();
        Capture.Dispose();
        WindowMonitor.Dispose();
        Hotkeys.Dispose();
        Camera.Dispose();
        AiAgents.Dispose();
        PhoneTransfer.Dispose();
    }
}
