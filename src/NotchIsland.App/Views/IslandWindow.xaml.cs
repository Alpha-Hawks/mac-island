using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.App.Views.Tabs;
using NotchIsland.Core.Models;
using NotchIsland.Core.Physics;
using NotchIsland.Core.Services;
using NotchIsland.Platform.Interop;
using NotchIsland.Platform.Services;
using NotchIsland.Rendering.Geometry;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace NotchIsland.App.Views;

public partial class IslandWindow : Window
{
    private readonly AppController _app;
    private readonly IslandMorphAnimator _morph;
    private readonly PaletteTransitionAnimator _paletteTransition = new(AlbumPalette.NeutralObsidian);

    // All 10 Expanded Tab Views
    private readonly MusicTabView _musicTab;
    private readonly WebTabView _webTab;
    private readonly NotificationsTabView _notificationsTab;
    private readonly ShelfTabView _shelfTab;
    private readonly ClipboardTabView _clipboardTab;
    private readonly WidgetsTabView _widgetsTab;
    private readonly ControlsTabView _controlsTab;
    private readonly ToolsTabView _toolsTab;
    private readonly PhoneTabView _phoneTab;
    private readonly CallsTabView _callsTab;

    private readonly DispatcherTimer _hoverOpenTimer;
    private readonly DispatcherTimer _hoverCloseTimer;
    private readonly DispatcherTimer _cursorWatchdog;
    private readonly DispatcherTimer _obsCheckTimer;
    private readonly DxgiBackdropDuplicator _dxgiDuplicator = new();
    private readonly Stopwatch _frameClock = Stopwatch.StartNew();

    private IslandTabId _activeTab = IslandTabId.Music;
    private bool _isExpanded;
    private volatile bool _isRenderLoopSubscribed;
    private bool _allowActivationForInput;
    private bool _obsRecordingActive;
    private bool _showDebugLatency = Environment.GetEnvironmentVariable("MACISLAND_DEBUG_LATENCY") == "1";
    private DateTime? _cursorLeftAtUtc;
    private DateTime _expandedAtUtc;
    private bool _cursorSeenInsideSinceExpand;
    private double _lastRenderTimestampSec;
    private float[] _currentVizBands = [0.2f, 0.3f, 0.25f, 0.35f, 0.2f];
    private SKBitmap? _restingArtBitmap;
    private byte[]? _lastRestingArtBytes;
    private SKBitmap? _backdropBitmap;
    private int _backdropPadL, _backdropPadT, _backdropPadR, _backdropPadB;
    private double _lastGlassLatencyMs;
    private double _lastGlassCopyMs;
    private bool _lastBackdropFromDxgi;
    private int _pendingBackdropDispatch;
    private IslandResponsiveMetrics _currentMetrics;
    private IntPtr _hwnd;

    public IslandWindow(AppController app)
    {
        InitializeComponent();
        _app = app;
        _activeTab = app.Settings.Current.LastActiveTab;

        var initS = app.Settings.Current;
        _morph = new IslandMorphAnimator(
            initS.RestingWidthPx,
            initS.RestingHeightPx,
            initS.Shape == IslandShape.Notch ? 0 : initS.DistanceFromTop,
            initS.LiquidGlass.CornerRadiusPx);
        _currentMetrics = IslandResponsiveMetrics.Compute(initS.ExpandedWidthPx, initS.ExpandedHeightPx, initS.AlbumArtworkSizePx);

        // Instantiate all 10 tabs
        _musicTab = new MusicTabView(app);
        _webTab = new WebTabView(app);
        _notificationsTab = new NotificationsTabView(app);
        _shelfTab = new ShelfTabView(app, () => SelectTab(IslandTabId.Phone, true));
        _clipboardTab = new ClipboardTabView(app);
        _widgetsTab = new WidgetsTabView(app, () => SelectTab(IslandTabId.Notifications, true));
        _controlsTab = new ControlsTabView(app);
        _toolsTab = new ToolsTabView(app);
        _phoneTab = new PhoneTabView(app);
        _callsTab = new CallsTabView(app);

        _musicTab.LyricsVisibilityChanged += _ =>
        {
            UpdateMorphTargets();
            EnsureRenderLoopRunning();
        };

        _webTab.BrowserModeChanged += open =>
        {
            _allowActivationForInput = open;
            UpdateMorphTargets();
            EnsureRenderLoopRunning();
        };

        _hoverOpenTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _hoverOpenTimer.Tick += (_, _) =>
        {
            _hoverOpenTimer.Stop();
            ExpandIsland();
        };

        _hoverCloseTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _hoverCloseTimer.Tick += (_, _) =>
        {
            _hoverCloseTimer.Stop();
            if ((DateTime.UtcNow - _expandedAtUtc).TotalMilliseconds < 350) return;
            if (!IsCursorNearExpandedShell() && !ShouldHoldExpandedOpen())
                CollapseIsland();
        };

        // OS-level physical cursor watchdog (runs ONLY while expanded; 0% overhead when resting/idle).
        // Guarantees reliable auto-close even when WPF drops MouseLeave on WS_EX_NOACTIVATE layered windows.
        _cursorWatchdog = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(55) };
        _cursorWatchdog.Tick += OnCursorWatchdogTick;

        // Event-driven DXGI Desktop Duplication backdrop capture (zero polling, <=1 frame latency, ~0% static CPU!)
        _dxgiDuplicator.FrameReady += OnDxgiFrameReady;

        // Lightweight OBS recording detector (switches Glass to capture-visible frosted glass only while OBS records/streams)
        _obsCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _obsCheckTimer.Tick += (_, _) => CheckObsRecordingState();

        QuickPaletteBtn.Content = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(44, 255, 255, 255)),
            Child = IconPaths.CreateStrokeIcon(IconPaths.Palette, 13.5, Brushes.White, 1.7)
        };
        QuickPaletteBtn.Click += (_, _) => ToggleQuickPaletteOverlay();

        _musicTab.ScrubbingChanged += scrubbing =>
        {
            if (scrubbing)
            {
                _hoverCloseTimer.Stop();
                _cursorLeftAtUtc = null;
            }
        };

        SurfaceCanvas.PaintSurface += OnPaintSurface;
        Loaded += OnLoaded;
        Closing += (_, _) =>
        {
            _cursorWatchdog.Stop();
            _obsCheckTimer.Stop();
            _dxgiDuplicator.Dispose();
            StopRenderLoop();
            _backdropBitmap?.Dispose();
            _backdropBitmap = null;
            _restingArtBitmap?.Dispose();
            _restingArtBitmap = null;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _isExpanded)
            {
                if (QuickPaletteOverlay.Visibility == Visibility.Visible)
                    QuickPaletteOverlay.Visibility = Visibility.Collapsed;
                else
                    CollapseIsland();
                e.Handled = true;
            }
            else if (e.Key == Key.D && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == (ModifierKeys.Control | ModifierKeys.Alt))
            {
                _showDebugLatency = !_showDebugLatency;
                SurfaceCanvas.InvalidateVisual();
                e.Handled = true;
            }
            else if (_isExpanded && _activeTab == IslandTabId.Music && (e.Key == Key.Left || e.Key == Key.Right))
            {
                _musicTab.SeekByDeltaSeconds(e.Key == Key.Right ? 5.0 : -5.0);
                e.Handled = true;
            }
        };

        InteractiveShell.MouseEnter += OnShellMouseEnter;
        InteractiveShell.MouseMove += OnShellMouseMove;
        InteractiveShell.MouseLeave += OnShellMouseLeave;
        RestingHitArea.MouseLeftButtonDown += OnRestingClicked;
        RestingHitArea.MouseLeftButtonUp += OnRestingClicked;
        RestingHitArea.MouseWheel += OnRestingWheel;
        NotificationBannerOverlay.MouseLeftButtonUp += (_, _) =>
        {
            _app.NotificationQueue.DismissActive(_app.Settings.Current.NotificationDisplayDurationMs / 1000.0);
            ExpandIsland(IslandTabId.Notifications);
        };
        BannerDismissBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _app.NotificationQueue.DismissActive(_app.Settings.Current.NotificationDisplayDurationMs / 1000.0);
        };
        PreviewDragEnter += OnIslandDragEnter;
        PreviewDrop += OnIslandDrop;

        _app.Settings.SettingsChanged += _ => Dispatcher.BeginInvoke(ApplySettingsLive);
        _app.Media.StateChanged += _ => Dispatcher.BeginInvoke(OnMediaUpdated);
        _app.WindowMonitor.ForegroundStateChanged += (_, _) => Dispatcher.BeginInvoke(OnForegroundWindowChanged);
        _app.UiRefreshRequested += () => Dispatcher.BeginInvoke(OnExternalRefresh);
        _app.ToggleIslandRequested += () => Dispatcher.BeginInvoke(ToggleOpenClose);
        _app.OpenIslandRequested += () => Dispatcher.BeginInvoke(() => ExpandIsland());
        _app.CloseIslandRequested += () => Dispatcher.BeginInvoke(CollapseIsland);

        RebuildTopNavStrip();
        SelectTab(_activeTab, persist: false);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyNonActivatingTopmostStyles(_hwnd);
        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        PositionWindowOnTargetMonitor();
        ApplySettingsLive();

        await _app.InitializeAsync(_hwnd);
        OnMediaUpdated();
        EnsureRenderLoopRunning();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE && !_allowActivationForInput)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    private void PositionWindowOnTargetMonitor()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var target = System.Windows.Forms.Screen.PrimaryScreen ?? screens[0];

        if (_app.Settings.Current.MonitorMode.Equals("Follow cursor", StringComparison.OrdinalIgnoreCase)
            && NativeMethods.GetCursorPos(out var pt))
        {
            target = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
        }

        // Convert physical screen pixels to WPF DIPs
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = target.Bounds.Left / dpi.DpiScaleX;
        double sy = target.Bounds.Top / dpi.DpiScaleY;
        double sw = target.Bounds.Width / dpi.DpiScaleX;
        double sh = target.Bounds.Height / dpi.DpiScaleY;

        var s = _app.Settings.Current;
        double neededW = Math.Max(s.ExpandedWidthPx + 80, Math.Max(s.RestingWidthPx + 80, 560));
        double neededH = Math.Max(s.ExpandedHeightPx + 220, 480);

        Width = Math.Clamp(neededW, 520, Math.Max(520, sw - 16));
        Height = Math.Clamp(neededH, 420, Math.Max(420, sh - 40));

        Left = s.ScreenEdge switch
        {
            IslandEdge.TopLeft => sx + 24,
            IslandEdge.TopRight => sx + sw - Width - 24,
            _ => sx + (sw - Width) * 0.5
        };
        Top = sy;
    }

    private string _lastTabsSig = string.Empty;

    private bool IsLiquidGlassEnabledForWindow() =>
        _app.Settings.Current.Surface is SurfaceTheme.Glass or SurfaceTheme.CandyGlass;

    private bool IsLiveBackdropRefractionActive() =>
        IsLiquidGlassEnabledForWindow() && !_obsRecordingActive;

    private void CheckObsRecordingState()
    {
        if (!IsLiquidGlassEnabledForWindow())
        {
            _obsRecordingActive = false;
            return;
        }
        try
        {
            bool recording = false;
            foreach (var proc in Process.GetProcessesByName("obs64"))
            {
                try
                {
                    var title = proc.MainWindowTitle;
                    if (!string.IsNullOrEmpty(title) &&
                        (title.Contains("Recording", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("Streaming", StringComparison.OrdinalIgnoreCase)))
                    {
                        recording = true;
                        break;
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }

            if (recording != _obsRecordingActive)
            {
                _obsRecordingActive = recording;
                UpdateBackdropSamplingState();
                SurfaceCanvas.InvalidateVisual();
            }
        }
        catch { }
    }

    private void UpdateBackdropSamplingState()
    {
        bool glassSurface = IsLiquidGlassEnabledForWindow();
        if (glassSurface && !_obsCheckTimer.IsEnabled) _obsCheckTimer.Start();
        else if (!glassSurface && _obsCheckTimer.IsEnabled) { _obsCheckTimer.Stop(); _obsRecordingActive = false; }

        bool liveRefract = IsLiveBackdropRefractionActive() && Visibility == Visibility.Visible;
        if (_hwnd != IntPtr.Zero)
            NativeMethods.SetCaptureExclusion(_hwnd, _app.Settings.Current.HideFromScreenCapture || liveRefract);

        if (liveRefract)
        {
            PushCurrentInflatedRegionToDuplicator();
            _dxgiDuplicator.SetActive(true);
            _dxgiDuplicator.RequestImmediateRefresh();
        }
        else
        {
            _dxgiDuplicator.SetActive(false);
            _backdropBitmap?.Dispose();
            _backdropBitmap = null;
        }
    }

    private void PushCurrentInflatedRegionToDuplicator()
    {
        if (!IsLiveBackdropRefractionActive() || Visibility != Visibility.Visible || ActualWidth < 20 || ActualHeight < 20)
            return;

        try
        {
            var s = _app.Settings.Current;
            float morph = (float)Math.Clamp(_morph.ContentOpacity.Value, 0, 1);
            using var contour = IslandGeometry.BuildContour(
                (float)ActualWidth,
                (float)_morph.Width.Value,
                (float)_morph.Height.Value,
                (float)_morph.TopOffset.Value,
                s.Shape,
                (float)_morph.CornersPercent.Value,
                morph,
                (float)_morph.CurvatureX.Value,
                (float)_morph.CurvatureY.Value);

            var visualBounds = contour.FillPath.Bounds;
            if (visualBounds.Width < 4 || visualBounds.Height < 4)
                visualBounds = contour.ContentBounds;

            var topLeftPx = SurfaceCanvas.PointToScreen(new Point(visualBounds.Left, visualBounds.Top));
            var botRightPx = SurfaceCanvas.PointToScreen(new Point(visualBounds.Right, visualBounds.Bottom));

            var dpi = VisualTreeHelper.GetDpi(this);
            int leftPx = (int)Math.Floor(topLeftPx.X);
            int topPx = (int)Math.Floor(topLeftPx.Y);
            int rightPx = (int)Math.Ceiling(botRightPx.X);
            int bottomPx = (int)Math.Ceiling(botRightPx.Y);

            int marginPx = LiquidGlassRenderer.ComputeRequiredCaptureMarginPx(
                Math.Max(4, rightPx - leftPx),
                Math.Max(4, bottomPx - topPx),
                (float)dpi.DpiScaleX);

            IntPtr hMon = _hwnd != IntPtr.Zero
                ? NativeMethods.MonitorFromWindow(_hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST)
                : IntPtr.Zero;

            _dxgiDuplicator.UpdateTargetRegion(leftPx, topPx, rightPx, bottomPx, marginPx, hMon);
        }
        catch { }
    }

    private void OnDxgiFrameReady()
    {
        // When the VSync render loop is already active, OnRenderFrame latches the latest patch directly
        // with zero extra dispatcher pressure. When idle, dispatch strictly at Background priority so
        // WPF Input (mouse hover/click), hotkeys, IPC, and timers can NEVER be starved!
        if (_isRenderLoopSubscribed)
            return;
        if (Interlocked.Exchange(ref _pendingBackdropDispatch, 1) != 0)
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, ConsumeLatestBackdropPatch);
    }

    private void ConsumeLatestBackdropPatch()
    {
        Interlocked.Exchange(ref _pendingBackdropDispatch, 0);
        TryLatchLatestBackdropPatch(invalidateCanvas: true);
    }

    private void TryLatchLatestBackdropPatch(bool invalidateCanvas)
    {
        var patch = _dxgiDuplicator.TakeLatestPatch();
        if (patch is null) return;

        var nextSk = new SKBitmap(patch.Width, patch.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        Marshal.Copy(patch.BgraPixels, 0, nextSk.GetPixels(), patch.BgraPixels.Length);

        var old = _backdropBitmap;
        _backdropBitmap = nextSk;
        old?.Dispose();

        _backdropPadL = patch.PadLeft;
        _backdropPadT = patch.PadTop;
        _backdropPadR = patch.PadRight;
        _backdropPadB = patch.PadBottom;
        _lastBackdropFromDxgi = patch.FromDxgi;
        _lastGlassCopyMs = patch.CaptureCopyMs;
        _lastGlassLatencyMs = (Stopwatch.GetTimestamp() - patch.CaptureTimestampTicks) * 1000.0 / Stopwatch.Frequency;

        if (invalidateCanvas)
            SurfaceCanvas.InvalidateVisual();
    }

    private void ToggleQuickPaletteOverlay()
    {
        if (QuickPaletteOverlay.Visibility == Visibility.Visible)
        {
            QuickPaletteOverlay.Visibility = Visibility.Collapsed;
            return;
        }
        RebuildQuickPaletteOverlay();
        QuickPaletteOverlay.Visibility = Visibility.Visible;
    }

    private void RebuildQuickPaletteOverlay()
    {
        QuickPaletteContent.Children.Clear();
        var s = _app.Settings.Current;

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var title = new TextBlock
        {
            Text = "Surface",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var modeBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = s.MusicBackdrop == MusicBackdropMode.MinimalObsidian ? "Music: Plain" : "Music: Album colours",
            FontSize = 10.5,
            Padding = new Thickness(8, 2, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        modeBtn.Click += (_, _) =>
        {
            _app.Settings.Update(x => x.MusicBackdrop = x.MusicBackdrop == MusicBackdropMode.MinimalObsidian
                ? MusicBackdropMode.DynamicGlow
                : MusicBackdropMode.MinimalObsidian);
            RebuildQuickPaletteOverlay();
        };
        DockPanel.SetDock(modeBtn, Dock.Right);
        header.Children.Add(modeBtn);
        header.Children.Add(title);
        QuickPaletteContent.Children.Add(header);

        // Exact same 11 surfaces as Settings -> Appearance -> Surface
        (SurfaceTheme Theme, string Label)[] surfaces =
        [
            (SurfaceTheme.Black, "Black"),
            (SurfaceTheme.PureBlack, "Pure black"),
            (SurfaceTheme.PureWhite, "Pure white"),
            (SurfaceTheme.Graphite, "Graphite"),
            (SurfaceTheme.Glass, "Glass"),
            (SurfaceTheme.Acrylic, "Acrylic"),
            (SurfaceTheme.Rose, "Rosé"),
            (SurfaceTheme.Lavender, "Lavender"),
            (SurfaceTheme.Peach, "Peach"),
            (SurfaceTheme.Sakura, "Sakura"),
            (SurfaceTheme.CandyGlass, "Candy glass")
        ];

        var wrap = new WrapPanel();
        foreach (var (theme, label) in surfaces)
        {
            bool active = s.Surface == theme;
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource(active ? "WhitePillButtonStyle" : "IconButtonStyle"),
                Content = label,
                Foreground = active ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(215, 215, 224)),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(1.5),
                FontSize = 11
            };
            var captured = theme;
            btn.Click += (_, _) =>
            {
                _app.Settings.Update(x =>
                {
                    x.Surface = captured;
                    x.LiquidGlass.Enabled = captured is SurfaceTheme.Glass or SurfaceTheme.CandyGlass;
                });
                RebuildQuickPaletteOverlay();
            };
            wrap.Children.Add(btn);
        }
        QuickPaletteContent.Children.Add(wrap);
    }

    public void ApplySettingsLive()
    {
        var s = _app.Settings.Current;
        FontFamily = new FontFamily(s.ResolveFontFamilyName());

        _hoverOpenTimer.Interval = TimeSpan.FromMilliseconds(s.HoverOpenDelayMs);
        _hoverCloseTimer.Interval = TimeSpan.FromMilliseconds(s.HoverCloseDelayMs);

        UpdateWindowVisibility();
        PositionWindowOnTargetMonitor();
        UpdateBackdropSamplingState();
        ApplyResponsiveLayoutForSettings();
        UpdatePaletteTarget();
        var tabsSig = string.Join(",", s.Tabs.Where(t => t.Enabled).Select(t => t.Id)) + $"|{_currentMetrics.NavIconSize:0.0}|{_currentMetrics.NavButtonPadX:0.0}";
        if (tabsSig != _lastTabsSig)
        {
            _lastTabsSig = tabsSig;
            RebuildTopNavStrip();
        }
        UpdateMorphTargets();
        SurfaceCanvas.InvalidateVisual();
        EnsureRenderLoopRunning();
    }

    private void ApplyResponsiveLayoutForSettings()
    {
        var s = _app.Settings.Current;
        var (openW, openH) = IslandDimensionManager.ComputeExpandedSize(
            s, _activeTab, _webTab.IsBrowserOpen, _musicTab.IsLyricsExpanded,
            ActualWidth > 100 ? ActualWidth : Width,
            ActualHeight > 100 ? ActualHeight : Height);
        _currentMetrics = IslandResponsiveMetrics.Compute(openW, openH, s.AlbumArtworkSizePx);
        TopNavRowDef.Height = new GridLength(_currentMetrics.NavRowHeight);
        _musicTab.ApplyResponsiveMetrics(_currentMetrics);
        _widgetsTab.ApplyResponsiveMetrics(_currentMetrics);
    }

    private void UpdatePaletteTarget()
    {
        var s = _app.Settings.Current;
        var st = _app.Media.CurrentState;
        // Preserve current album colors while paused (HasSession == true); revert to neutral obsidian when stopped or no art
        var target = (st.HasSession && s.DynamicAlbumColors)
            ? st.Palette
            : AlbumPalette.NeutralObsidian;
        _paletteTransition.SetTarget(target, _app.EffectiveReduceMotion);
    }

    private void UpdateWindowVisibility()
    {
        var s = _app.Settings.Current;
        if (!s.IslandVisible)
        {
            CollapseIsland();
            Visibility = Visibility.Hidden;
            return;
        }

        bool hideFullscreen = (s.HideInFullscreen || s.HideInFullscreenGames)
                              && _app.WindowMonitor.IsForegroundFullscreen
                              && !_isExpanded;
        Visibility = hideFullscreen ? Visibility.Hidden : Visibility.Visible;
        if (Visibility != Visibility.Visible)
        {
            _dxgiDuplicator.SetActive(false);
        }
        else if (IsLiveBackdropRefractionActive())
        {
            PushCurrentInflatedRegionToDuplicator();
            _dxgiDuplicator.SetActive(true);
        }
    }

    private void OnMediaUpdated()
    {
        var st = _app.Media.CurrentState;
        if (!ReferenceEquals(_lastRestingArtBytes, st.ArtworkBytes))
        {
            _lastRestingArtBytes = st.ArtworkBytes;
            _restingArtBitmap?.Dispose();
            _restingArtBitmap = null;
            if (st.ArtworkBytes is { Length: > 16 })
            {
                try { _restingArtBitmap = SKBitmap.Decode(st.ArtworkBytes); } catch { }
            }
        }
        _musicTab.Refresh();
        UpdatePaletteTarget();
        UpdateMorphTargets();
        SurfaceCanvas.InvalidateVisual();
        EnsureRenderLoopRunning();
    }

    private void OnForegroundWindowChanged()
    {
        UpdateWindowVisibility();
        UpdateMorphTargets();
        EnsureRenderLoopRunning();
    }

    private void OnExternalRefresh()
    {
        _toolsTab.RefreshRecordButton();
        _phoneTab.Refresh();
        UpdateNotificationBannerVisual();
        UpdateMorphTargets();
        SurfaceCanvas.InvalidateVisual();
        EnsureRenderLoopRunning();
    }

    private void UpdateNotificationBannerVisual()
    {
        var banner = _app.NotificationQueue.Active;
        bool show = !_isExpanded && banner is not null && !_app.Hud.IsTopHudActive;
        NotificationBannerOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || banner is null) return;

        var s = _app.Settings.Current;
        var entry = banner.Entry;
        var accent = RgbColor.FromHex(entry.AccentHex, new RgbColor(10, 132, 255));
        BannerIconBadge.Visibility = s.ShowNotificationAppIcon ? Visibility.Visible : Visibility.Collapsed;
        BannerIconBadge.Background = new SolidColorBrush(Color.FromRgb(accent.R, accent.G, accent.B));
        BannerIconText.Text = string.IsNullOrEmpty(entry.AppDisplayName) ? "M" : entry.AppDisplayName[..1].ToUpperInvariant();
        BannerAppName.Text = entry.AppDisplayName;
        BannerTime.Text = NotificationGroup.FormatRelativeTime(entry.Timestamp, DateTimeOffset.Now);
        BannerGroupPill.Visibility = banner.GroupedCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        BannerGroupText.Text = $"+{banner.GroupedCount - 1}";
        BannerTitle.Text = entry.Title;
        BannerBody.Text = s.HideSensitiveNotificationContent ? "Notification content hidden" : entry.Body;
    }

    public void ToggleOpenClose()
    {
        if (_isExpanded) CollapseIsland();
        else ExpandIsland();
    }

    public void ExpandIsland(IslandTabId? forceTab = null)
    {
        if (!_app.Settings.Current.IslandVisible)
            _app.Settings.Update(s => s.IslandVisible = true);
        if (Visibility != Visibility.Visible)
            Visibility = Visibility.Visible;
        if (_hwnd != IntPtr.Zero)
            NativeMethods.BringToTopmostNoActivate(_hwnd);

        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _cursorLeftAtUtc = null;
        if (!_isExpanded)
        {
            _isExpanded = true;
            _expandedAtUtc = DateTime.UtcNow;
            _cursorSeenInsideSinceExpand = IsCursorNearExpandedShell(44);
            var tab = forceTab ?? _app.Settings.Current.ResolveOpenTab(_app.Media.CurrentState.IsPlaying);
            SelectTab(tab, persist: false);
            ExpandedContainer.Visibility = Visibility.Visible;
            RestingHitArea.Visibility = Visibility.Collapsed;
            _cursorWatchdog.Start();
        }
        else if (forceTab.HasValue)
        {
            SelectTab(forceTab.Value, persist: true);
        }

        RefreshActiveTabData();
        UpdateMorphTargets();
        EnsureRenderLoopRunning();
    }

    public void CollapseIsland()
    {
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _cursorWatchdog.Stop();
        _cursorLeftAtUtc = null;
        QuickPaletteOverlay.Visibility = Visibility.Collapsed;
        if (!_isExpanded) return;
        _isExpanded = false;
        _allowActivationForInput = false;
        if (_webTab.IsBrowserOpen) _webTab.CloseBrowser();
        if (_app.Camera.IsRunning) _ = _callsTab.CloseCameraAsync();

        UpdateMorphTargets();
        EnsureRenderLoopRunning();
    }

    private bool ShouldHoldExpandedOpen()
    {
        if (_musicTab.IsScrubbing) return true;
        if (Mouse.Captured is not null) return true;
        if (QuickPaletteOverlay.Visibility == Visibility.Visible) return true;
        if (_webTab.IsBrowserOpen || _app.Camera.IsRunning) return true;
        // Keep open while a ComboBox dropdown or ContextMenu inside the island is open
        if (HasOpenPopupInside(ExpandedContainer)) return true;
        return false;
    }

    private static bool HasOpenPopupInside(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ComboBox cb && cb.IsDropDownOpen) return true;
            if (child is System.Windows.Controls.Primitives.Popup pop && pop.IsOpen) return true;
            if (HasOpenPopupInside(child)) return true;
        }
        return false;
    }

    private double DistanceCursorToShellPx()
    {
        if (!NativeMethods.GetCursorPos(out var pt)) return 0;
        if (InteractiveShell.ActualWidth <= 1 || InteractiveShell.ActualHeight <= 1) return 0;

        try
        {
            var topLeft = InteractiveShell.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(this);
            return IslandDimensionManager.ComputeCursorDistanceToShellPx(
                pt.X,
                pt.Y,
                topLeft.X,
                topLeft.Y,
                Top * dpi.DpiScaleY,
                InteractiveShell.ActualWidth,
                InteractiveShell.ActualHeight,
                _morph.Width.Target,
                _morph.Height.Target,
                dpi.DpiScaleX,
                dpi.DpiScaleY,
                _isExpanded);
        }
        catch
        {
            return 0;
        }
    }

    private bool IsCursorNearExpandedShell(double gracePx = 14) =>
        InteractiveShell.ActualWidth > 1 && InteractiveShell.ActualHeight > 1 && DistanceCursorToShellPx() <= gracePx;

    private void OnCursorWatchdogTick(object? sender, EventArgs e)
    {
        if (!_isExpanded)
        {
            _cursorWatchdog.Stop();
            return;
        }

        if (InteractiveShell.ActualWidth <= 1 || InteractiveShell.ActualHeight <= 1)
            return;

        if (ShouldHoldExpandedOpen() || !_app.Settings.Current.AutoCloseOnCursorLeave)
        {
            _cursorLeftAtUtc = null;
            return;
        }

        var now = DateTime.UtcNow;
        // Brief opening grace period so a freshly-triggered expansion never snaps shut mid-morph
        if ((now - _expandedAtUtc).TotalMilliseconds < 350)
        {
            _cursorLeftAtUtc = null;
            return;
        }

        double dist = DistanceCursorToShellPx();
        if (dist <= 16)
        {
            _cursorSeenInsideSinceExpand = true;
            _cursorLeftAtUtc = null;
            return;
        }

        // If opened via global hotkey/CLI/tray while cursor was away, give a generous 5s grace window
        if (!_cursorSeenInsideSinceExpand && (now - _expandedAtUtc).TotalMilliseconds < 5000)
        {
            return;
        }

        _cursorLeftAtUtc ??= now;

        // If cursor moved beyond AutoCloseDistancePx from card edge, close swiftly (~110ms); otherwise honor HoverCloseDelayMs
        double delayMs = dist > _app.Settings.Current.AutoCloseDistancePx
            ? Math.Min(110, _app.Settings.Current.HoverCloseDelayMs)
            : _app.Settings.Current.HoverCloseDelayMs;

        if ((now - _cursorLeftAtUtc.Value).TotalMilliseconds >= delayMs)
        {
            CollapseIsland();
        }
    }

    private void OnShellMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverCloseTimer.Stop();
        _cursorLeftAtUtc = null;
        if (_isExpanded) return;

        if (_app.Settings.Current.OpenTrigger == OpenTriggerMode.Hover)
        {
            _hoverOpenTimer.Interval = TimeSpan.FromMilliseconds(_app.Settings.Current.HoverOpenDelayMs);
            _hoverOpenTimer.Start();
        }
    }

    private void OnShellMouseMove(object sender, MouseEventArgs e)
    {
        if (_isExpanded) return;
        // Fallback when Windows drops MouseEnter on WS_EX_NOACTIVATE layered windows at y=0
        if (_app.Settings.Current.OpenTrigger == OpenTriggerMode.Hover && !_hoverOpenTimer.IsEnabled)
        {
            _hoverOpenTimer.Interval = TimeSpan.FromMilliseconds(_app.Settings.Current.HoverOpenDelayMs);
            _hoverOpenTimer.Start();
        }
    }

    private void OnShellMouseLeave(object sender, MouseEventArgs e)
    {
        _hoverOpenTimer.Stop();
        if (!_isExpanded || ShouldHoldExpandedOpen() || !_app.Settings.Current.AutoCloseOnCursorLeave) return;
        if ((DateTime.UtcNow - _expandedAtUtc).TotalMilliseconds < 350) return;

        _hoverCloseTimer.Interval = TimeSpan.FromMilliseconds(_app.Settings.Current.HoverCloseDelayMs);
        _hoverCloseTimer.Start();
    }

    private void OnRestingClicked(object sender, MouseButtonEventArgs e)
    {
        if (_isExpanded) return;
        if (_app.Settings.Current.WhenRestingShow == RestingContentMode.Pet && !_app.Media.CurrentState.HasSession)
        {
            _app.PetState.Poke();
        }
        e.Handled = true;
        ExpandIsland();
    }

    private void OnRestingWheel(object sender, MouseWheelEventArgs e)
    {
        var g = _app.Settings.Current.ScrollGesture;
        if (g == PillScrollGesture.Volume)
        {
            int cur = _app.Audio.GetMasterVolumePercent();
            _app.Audio.SetMasterVolumePercent(cur + (e.Delta > 0 ? 4 : -4));
            _app.ShowTransientNotice($"Volume {_app.Audio.GetMasterVolumePercent()}%", "", "#FFFFFF");
        }
        else if (g == PillScrollGesture.Brightness)
        {
            var (cur, _) = _app.SystemControls.GetBrightness();
            _app.SystemControls.SetBrightness(cur + (e.Delta > 0 ? 5 : -5));
            _app.ShowTransientNotice($"Brightness {Math.Clamp(cur + (e.Delta > 0 ? 5 : -5), 0, 100)}%", "", "#FFFFFF");
        }
        else if (g == PillScrollGesture.TrackSkip)
        {
            if (e.Delta > 0) _ = _app.Media.NextTrackAsync();
            else _ = _app.Media.PreviousTrackAsync();
        }
    }

    private void OnIslandDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            ExpandIsland(IslandTabId.Shelf);
            e.Effects = DragDropEffects.Copy;
        }
    }

    private void OnIslandDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _app.AddFilesToShelf(files);
            ExpandIsland(IslandTabId.Shelf);
        }
    }

    private bool IsSlimStripActive =>
        !_isExpanded
        && _app.Settings.Current.SlimStripUnderMaximized
        && _app.WindowMonitor.IsForegroundMaximized
        && _app.ActiveNotice is null
        && !_app.Hud.IsTopHudActive
        && _app.NotificationQueue.Active is null;

    private void UpdateMorphTargets()
    {
        var s = _app.Settings.Current;
        double targetTop = s.Shape == IslandShape.Notch ? 0.0 : s.DistanceFromTop;

        double curX = s.HorizontalCurvaturePercent / 100.0;
        double curY = s.VerticalCurvaturePercent / 100.0;

        if (IsSlimStripActive)
        {
            _morph.SetTargets(Math.Clamp(s.RestingWidthPx * 0.65, 118, 186), 7, 0, 4, 0, instant: false, s.CornersPercent, curX, curY, 1.0);
            return;
        }

        if (!_isExpanded)
        {
            bool hasRestingLyric = s.ShowLyricsInRestingPill
                                   && _app.Media.CurrentState.IsPlaying
                                   && _app.Lyrics.CurrentLyrics is { HasLyrics: true };
            bool hasBanner = _app.NotificationQueue.Active is not null && !_app.Hud.IsTopHudActive;
            var (restW, restH) = IslandDimensionManager.ComputeRestingSize(
                s,
                _app.Hud.IsTopHudActive,
                hasBanner,
                hasRestingLyric,
                ActualWidth > 100 ? ActualWidth : Width);

            double restCorner = 14 * (s.CornersPercent / 100.0);
            _morph.SetTargets(restW, restH, targetTop, restCorner, 0, instant: false, s.CornersPercent, curX, curY, 1.0);
            return;
        }

        var (openW, openH) = IslandDimensionManager.ComputeExpandedSize(
            s,
            _activeTab,
            _webTab.IsBrowserOpen,
            _musicTab.IsLyricsExpanded,
            ActualWidth > 100 ? ActualWidth : Width,
            ActualHeight > 100 ? ActualHeight : Height);

        double openCorner = 24 * (s.CornersPercent / 100.0);
        _morph.SetTargets(openW, openH, targetTop, openCorner, 1.0, instant: false, s.CornersPercent, curX, curY, 1.0);
    }

    private void RebuildTopNavStrip()
    {
        TopTabStrip.Children.Clear();
        var enabledTabs = _app.Settings.Current.Tabs.Where(t => t.Enabled).Select(t => t.Id).ToList();
        double icoSz = Math.Clamp(_currentMetrics.NavIconSize > 0 ? _currentMetrics.NavIconSize : 14.0, 13.0, 15.0);
        double padX = Math.Clamp(_currentMetrics.NavButtonPadX > 0 ? _currentMetrics.NavButtonPadX - 0.8 : 3.8, 3.0, 5.5);

        foreach (var tab in enabledTabs)
        {
            bool active = tab == _activeTab;
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(IconPaths.CreateStrokeIcon(
                IconPaths.ForTab(tab),
                icoSz,
                active ? Brushes.White : new SolidColorBrush(Color.FromRgb(126, 126, 136)),
                active ? 1.8 : 1.5));

            // Tiny crisp 3x3 white square dot under active tab icon
            stack.Children.Add(new Border
            {
                Width = 3,
                Height = 3,
                Margin = new Thickness(0, 2, 0, 0),
                Background = active ? Brushes.White : Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource("IconButtonStyle"),
                Padding = new Thickness(padX, 2.5, padX, 1),
                Margin = new Thickness(0.5, 0, 0.5, 0),
                ToolTip = tab.ToString(),
                Content = stack
            };
            var captured = tab;
            btn.Click += (_, _) => SelectTab(captured, persist: true);
            TopTabStrip.Children.Add(btn);
        }

        // Subtle vertical divider before Settings gear
        TopTabStrip.Children.Add(new Border
        {
            Width = 1,
            Height = 12,
            Margin = new Thickness(4, -2, 4, 0),
            Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255))
        });

        var settingsBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(Math.Max(3, padX - 0.5), 2.5, Math.Max(3, padX - 0.5), 3.5),
            ToolTip = "Settings",
            Content = IconPaths.CreateStrokeIcon(IconPaths.Settings, Math.Max(12.5, icoSz - 0.5), new SolidColorBrush(Color.FromRgb(142, 142, 152)), 1.5)
        };
        settingsBtn.Click += (_, _) => _app.RequestOpenSettings();
        TopTabStrip.Children.Add(settingsBtn);

        var collapseBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(Math.Max(3, padX - 0.5), 1, Math.Max(3, padX - 0.5), 3.5),
            Margin = new Thickness(1, 0, 0, 0),
            ToolTip = "Close island (Esc)",
            Content = new TextBlock
            {
                Text = "✕",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 152)),
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        collapseBtn.Click += (_, _) => CollapseIsland();
        TopTabStrip.Children.Add(collapseBtn);
    }

    public void SelectTab(IslandTabId tab, bool persist)
    {
        _activeTab = tab;
        _allowActivationForInput = tab == IslandTabId.Web;

        if (persist)
            _app.Settings.Update(s => s.LastActiveTab = tab);

        TabContentHost.Content = tab switch
        {
            IslandTabId.Music => _musicTab,
            IslandTabId.Web => _webTab,
            IslandTabId.Notifications => _notificationsTab,
            IslandTabId.Shelf => _shelfTab,
            IslandTabId.Clipboard => _clipboardTab,
            IslandTabId.Widgets => _widgetsTab,
            IslandTabId.Controls => _controlsTab,
            IslandTabId.Tools => _toolsTab,
            IslandTabId.Phone => _phoneTab,
            IslandTabId.Calls => _callsTab,
            _ => _musicTab
        };

        RebuildTopNavStrip();
        RefreshActiveTabData();
        UpdateMorphTargets();
        SurfaceCanvas.InvalidateVisual();
        EnsureRenderLoopRunning();
    }

    private void RefreshActiveTabData()
    {
        switch (_activeTab)
        {
            case IslandTabId.Music: _musicTab.Refresh(); break;
            case IslandTabId.Web: _webTab.RebuildCards(); break;
            case IslandTabId.Notifications: _notificationsTab.Refresh(); break;
            case IslandTabId.Shelf: _shelfTab.Refresh(); break;
            case IslandTabId.Clipboard: _clipboardTab.Refresh(); break;
            case IslandTabId.Widgets: _widgetsTab.RefreshAll(); break;
            case IslandTabId.Controls: _ = _controlsTab.RefreshAsync(); break;
            case IslandTabId.Tools: _toolsTab.RefreshRecordButton(); _toolsTab.RebuildSlots(); break;
            case IslandTabId.Phone: _phoneTab.EnsureStarted(); break;
            case IslandTabId.Calls: _callsTab.RefreshDevices(); _callsTab.RefreshMicVisual(); break;
        }
    }

    private bool NeedsContinuousTicks()
    {
        if (_morph.IsAnimating) return true;
        if (_paletteTransition.IsAnimating) return true;
        if (_app.Hud.IsAnimating) return true;
        if (_app.Media.CurrentState.IsPlaying) return true;
        if (_app.Capture.IsRecording) return true;
        if (!_isExpanded && _app.Settings.Current.WhenRestingShow == RestingContentMode.Pet && !_app.Media.CurrentState.HasSession) return true;
        if (_isExpanded && _activeTab == IslandTabId.Calls) return true;
        return false;
    }

    private void EnsureRenderLoopRunning()
    {
        if (_morph.IsAnimating && IsLiveBackdropRefractionActive())
        {
            PushCurrentInflatedRegionToDuplicator();
        }

        ApplyCurrentShellLayout();
        SurfaceCanvas.InvalidateVisual();

        if (!_isRenderLoopSubscribed && NeedsContinuousTicks())
        {
            _lastRenderTimestampSec = _frameClock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnRenderFrame;
            _isRenderLoopSubscribed = true;
        }
    }

    private void StopRenderLoop()
    {
        if (_isRenderLoopSubscribed)
        {
            CompositionTarget.Rendering -= OnRenderFrame;
            _isRenderLoopSubscribed = false;
            if (IsLiveBackdropRefractionActive())
                TryLatchLatestBackdropPatch(invalidateCanvas: true);
        }
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        double now = _frameClock.Elapsed.TotalSeconds;
        double dt = now - _lastRenderTimestampSec;

        // Honor Motion FPS policy (Fluid = full display refresh, Balanced = <60 FPS on battery, Battery saver = <60 FPS always)
        var motion = _app.Settings.Current.Motion;
        bool capFps = motion == MotionMode.BatterySaver ||
                      (motion == MotionMode.Balanced && _app.SystemControls.IsOnBatteryPower());
        double minInterval = capFps ? (1.0 / 48.0) : (1.0 / 240.0);
        if (dt < minInterval) return;

        _lastRenderTimestampSec = now;

        _morph.Step(dt, _app.EffectiveReduceMotion);
        _paletteTransition.Step(dt, _app.Settings.Current.ColorTransitionSpeedMs, _app.EffectiveReduceMotion);
        _app.Hud.StepAnimation(dt, _app.EffectiveReduceMotion);

        if (_app.Media.CurrentState.IsPlaying)
        {
            _currentVizBands = _app.Media.SampleVisualizerBands(dt);
            if (_isExpanded && _activeTab == IslandTabId.Music)
                _musicTab.TickAnimation(dt);
        }

        if (!_isExpanded && _app.Settings.Current.WhenRestingShow == RestingContentMode.Pet && !_app.Media.CurrentState.HasSession)
        {
            _app.PetState.Step(dt);
        }

        if (_isExpanded && _activeTab == IslandTabId.Calls)
        {
            _callsTab.TickMeters();
        }

        if (_app.Capture.IsRecording && _isExpanded && _activeTab == IslandTabId.Tools)
        {
            _toolsTab.RefreshRecordButton();
        }

        if (_morph.IsAnimating && IsLiveBackdropRefractionActive())
        {
            PushCurrentInflatedRegionToDuplicator();
        }

        if (IsLiveBackdropRefractionActive())
        {
            TryLatchLatestBackdropPatch(invalidateCanvas: false);
        }

        ApplyCurrentShellLayout();
        SurfaceCanvas.InvalidateVisual();

        // Zero-idle invariant: automatically detach from VSync when everything is completely still!
        if (!NeedsContinuousTicks())
        {
            StopRenderLoop();
        }
    }

    private void ApplyCurrentShellLayout()
    {
        double w = Math.Max(110, _morph.Width.Value);
        double minHitH = IsSlimStripActive ? 14.0 : 10.0;
        double h = Math.Max(minHitH, _morph.Height.Value);
        double top = Math.Max(0, _morph.TopOffset.Value);

        InteractiveShell.Width = w;
        InteractiveShell.Height = h;
        InteractiveShell.Margin = new Thickness(0, top, 0, 0);

        double clipR = Math.Clamp(_morph.CornerRadius.Value, 0, Math.Min(w, h) * 0.45);
        InteractiveShell.CornerRadius = _app.Settings.Current.Shape == IslandShape.Notch
            ? new CornerRadius(0, 0, clipR, clipR)
            : new CornerRadius(clipR);

        double op = Math.Clamp(_morph.ContentOpacity.Value, 0, 1);
        ExpandedContainer.Opacity = op;
        if (!_isExpanded && op < 0.05)
        {
            ExpandedContainer.Visibility = Visibility.Collapsed;
            RestingHitArea.Visibility = Visibility.Visible;
        }
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var dpi = VisualTreeHelper.GetDpi(this);
        float scaleX = (float)dpi.DpiScaleX;
        float scaleY = (float)dpi.DpiScaleY;

        canvas.Save();
        canvas.Scale(scaleX, scaleY);

        var s = _app.Settings.Current;
        var media = _app.Media.CurrentState;
        var w = _app.Weather.Latest;
        var m = _app.Metrics.Latest;

        string? restingLyricText = null;
        double restingLyricProg = 0;
        if (!_isExpanded && s.ShowLyricsInRestingPill && media.IsPlaying && _app.Lyrics.CurrentLyrics is { HasLyrics: true } lyr)
        {
            var (idx, prog) = lyr.EvaluateAt(media.InterpolatedPosition(DateTimeOffset.UtcNow));
            if (idx >= 0 && idx < lyr.Lines.Count)
            {
                restingLyricText = lyr.Lines[idx].Text;
                restingLyricProg = prog;
            }
        }

        var accentRgb = RgbColor.FromHex(s.AccentHex, new RgbColor(255, 255, 255));
        bool bannerVisible = !_isExpanded && _app.NotificationQueue.Active is not null && !_app.Hud.IsTopHudActive;

        var frame = new IslandRenderFrame
        {
            BodyWidth = (float)_morph.Width.Value,
            BodyHeight = (float)_morph.Height.Value,
            TopOffset = (float)_morph.TopOffset.Value,
            Shape = s.Shape,
            CornersPercent = (float)_morph.CornersPercent.Value,
            HorizontalCurvature = (float)_morph.CurvatureX.Value,
            VerticalCurvature = (float)_morph.CurvatureY.Value,
            MorphProgress = (float)Math.Clamp(_morph.ContentOpacity.Value, 0, 1),
            Surface = s.Surface,
            AccentColor = accentRgb,
            IsExpanded = _isExpanded || _morph.ContentOpacity.Value > 0.25,
            IsSlimStrip = IsSlimStripActive && !_morph.IsAnimating,
            ActiveTab = _activeTab,
            MusicBackdrop = s.MusicBackdrop,
            DynamicAlbumColors = s.DynamicAlbumColors,
            AmbientGlowIntensity = s.AmbientGlowIntensity,
            MusicBackgroundBlurPx = s.MusicBackgroundBlurPx,
            VisualizerStyle = s.Visualizer,
            RestingMode = s.WhenRestingShow,
            PetKind = s.Pet,
            PetState = _app.PetState,
            IsMediaActive = media.HasSession,
            IsMediaPlaying = media.IsPlaying,
            AlbumArtBitmap = _restingArtBitmap,
            AlbumArtBytes = media.ArtworkBytes,
            Palette = _paletteTransition.Current,
            VisualizerBands = _currentVizBands,
            CurrentLyricText = restingLyricText,
            CurrentLyricProgress = restingLyricProg,
            ActiveTopHud = !_isExpanded ? _app.Hud.CurrentTopIslandHud : null,
            SuppressRestingContentForOverlay = bannerVisible,
            IsRecording = _app.Capture.IsRecording,
            RecordingElapsed = _app.Capture.ElapsedText,
            IsFocusTimerRunning = _app.FocusTimer.IsRunning,
            FocusTimerText = _app.FocusTimer.FormattedRemaining,
            IsCallActive = _app.Audio.IsAnyAppUsingMicrophone(),
            IsMicMutedInCall = _app.Audio.IsMicrophoneMuted(),
            RestingClockText = DateTime.Now.ToString("HH:mm"),
            RestingWeatherText = $"{w.DisplayTemp(s.WeatherUseFahrenheit):0}° {w.Condition}",
            RestingStatsText = $"CPU {m.CpuPercent:0}%  RAM {m.RamPercent:0}%",
            ActiveNotice = _app.ActiveNotice,
            ActiveAiAgent = _app.ActiveAiAgent,
            HighContrast = _app.EffectiveHighContrast,
            BackdropPixels = IsLiveBackdropRefractionActive() ? _backdropBitmap : null,
            BackdropPadLeft = _backdropPadL,
            BackdropPadTop = _backdropPadT,
            BackdropPadRight = _backdropPadR,
            BackdropPadBottom = _backdropPadB,
            StaticFrostedGlassFallback = _obsRecordingActive,
            DebugLatencyLabel = _showDebugLatency && IsLiquidGlassEnabledForWindow()
                ? $"{(_lastBackdropFromDxgi ? "DXGI" : "GDI")} {_lastGlassLatencyMs:0.0}ms (copy {_lastGlassCopyMs:0.0}ms) · frames:{_dxgiDuplicator.TotalFramesCaptured}"
                : null
        };

        IslandSurfaceRenderer.RenderSurface(canvas, (float)ActualWidth, (float)ActualHeight, frame);
        canvas.Restore();
    }
}
