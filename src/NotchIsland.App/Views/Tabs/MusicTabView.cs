using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Upgraded Music Tab supporting:
/// - Mode 1: Full-quality aspect-preserved Album Artwork (configurable AlbumArtworkSizePx, never shrunk!),
///   all 6 Progress Bar styles (Wave / Pixels / Comet / Song shape / Simple / Hearts), dynamic palette/accent.
/// - Mode 2: Dedicated Lyrics View & split drawer with verified synced karaoke sweep + depth blur,
///   readable static lyrics fallback, and clean "Lyrics unavailable for this track." state.
/// </summary>
public sealed class MusicTabView : Grid
{
    private readonly AppController _app;
    private readonly RowDefinition _playerTopRowDef;
    private readonly RowDefinition _scrubberRowDef;
    private readonly RowDefinition _bottomRowDef;
    private readonly ColumnDefinition _artColDef;
    private readonly Grid _artHost;
    private readonly SKElement _artCanvas;
    private readonly Border _sourceBadge;
    private readonly TextBlock _sourceBadgeText;
    private readonly TextBlock _titleText;
    private readonly TextBlock _artistText;
    private readonly Button _prevBtn;
    private readonly Button _playPauseBtn;
    private readonly Button _nextBtn;
    private readonly StackPanel _topRightTools;
    private readonly SKElement _scrubberCanvas;
    private readonly TextBlock _elapsedText;
    private readonly TextBlock _remainingText;
    private readonly Slider _volumeSlider;

    private readonly Border _lyricsBtnBg;
    private readonly Button _lyricsBtn;
    private readonly Border _paletteBtnBg;
    private readonly Button _paletteBtn;
    private readonly Grid _lyricsSection;
    private readonly SKElement _lyricsCanvas;
    private readonly TextBlock _lyricsEmptyStatus;
    private readonly LyricsRenderer _lyricsRenderer = new();

    private IslandResponsiveMetrics _metrics;
    private double _wavePhase;
    private double _lastTickDt = 1.0 / 60.0;
    private bool _isDraggingScrubber;
    private double _dragProgress;
    private bool _updatingVolume;
    private bool? _userLyricsOverride;

    public bool IsScrubbing => _isDraggingScrubber;
    public event Action<bool>? ScrubbingChanged;

    public bool IsLyricsExpanded
    {
        get
        {
            if (_userLyricsOverride.HasValue) return _userLyricsOverride.Value;
            bool hasLyrics = _app.Lyrics.CurrentLyrics is { HasLyrics: true };
            return hasLyrics && (_app.Settings.Current.ShowLyricsInMusicCard || _app.Settings.Current.AutoSwitchToLyricsView);
        }
    }

    public event Action<bool>? LyricsVisibilityChanged;

    public MusicTabView(AppController app)
    {
        _app = app;
        var initS = app.Settings.Current;
        _metrics = IslandResponsiveMetrics.Compute(initS.ExpandedWidthPx, initS.ExpandedHeightPx, initS.AlbumArtworkSizePx);
        Margin = new Thickness(_metrics.ContentMarginX, _metrics.ContentMarginTop, _metrics.ContentMarginX, _metrics.ContentMarginBottom);

        _playerTopRowDef = new RowDefinition { Height = new GridLength(Math.Max(70, _metrics.EffectiveArtworkSize + 8)) };
        _scrubberRowDef = new RowDefinition { Height = new GridLength(_metrics.ScrubberHeight) };
        _bottomRowDef = new RowDefinition { Height = new GridLength(_metrics.BottomRowHeight) };
        RowDefinitions.Add(_playerTopRowDef);
        RowDefinitions.Add(_scrubberRowDef);
        RowDefinitions.Add(_bottomRowDef);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Row 0: Full-quality Album Art + Track Info + Transport + Floating Lyrics/Palette buttons
        var topRow = new Grid();
        _artColDef = new ColumnDefinition { Width = new GridLength(_metrics.EffectiveArtworkSize + 10) };
        topRow.ColumnDefinitions.Add(_artColDef);
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        int artSz = _metrics.EffectiveArtworkSize;
        _artHost = new Grid { Width = artSz, Height = artSz, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        _artCanvas = new SKElement { Width = artSz, Height = artSz };
        _artCanvas.PaintSurface += OnPaintAlbumArt;
        _artHost.Children.Add(_artCanvas);

        _sourceBadgeText = new TextBlock
        {
            Text = "♪",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _sourceBadge = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromRgb(224, 36, 94)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(12, 12, 15)),
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -5, -4),
            Child = _sourceBadgeText
        };
        _artHost.Children.Add(_sourceBadge);
        Grid.SetColumn(_artHost, 0);
        topRow.Children.Add(_artHost);

        var textStack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 12, 0)
        };
        _titleText = new TextBlock
        {
            Text = "Nothing playing",
            Foreground = Brushes.White,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _artistText = new TextBlock
        {
            Text = "Play music in Spotify, YouTube Music, Chrome, or Edge",
            Foreground = new SolidColorBrush(Color.FromArgb(200, 245, 245, 248)),
            FontSize = 13.5,
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        textStack.Children.Add(_titleText);
        textStack.Children.Add(_artistText);
        Grid.SetColumn(textStack, 1);
        topRow.Children.Add(textStack);

        var transport = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0)
        };
        _prevBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(_metrics.TransportPad),
            Content = IconPaths.CreateFillIcon(IconPaths.RewindFill, _metrics.TransportIconSize, Brushes.White)
        };
        _prevBtn.Click += (_, _) => _ = _app.Media.PreviousTrackAsync();

        _playPauseBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(_metrics.TransportPad + 1),
            Margin = new Thickness(2, 0, 2, 0),
            Content = IconPaths.CreateFillIcon(IconPaths.PlayFill, _metrics.PlayIconSize, Brushes.White)
        };
        _playPauseBtn.Click += (_, _) => _ = _app.Media.TogglePlayPauseAsync();

        _nextBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(_metrics.TransportPad),
            Content = IconPaths.CreateFillIcon(IconPaths.ForwardFill, _metrics.TransportIconSize, Brushes.White)
        };
        _nextBtn.Click += (_, _) => _ = _app.Media.NextTrackAsync();

        transport.Children.Add(_prevBtn);
        transport.Children.Add(_playPauseBtn);
        transport.Children.Add(_nextBtn);
        Grid.SetColumn(transport, 2);
        topRow.Children.Add(transport);

        // Top-right compact Lyrics toggle (only shown when synced/static lyrics are available; Palette lives on toolbar!)
        _topRightTools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -(_metrics.NavRowHeight - 1), 28, 0)
        };

        _lyricsBtnBg = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
            Child = IconPaths.CreateStrokeIcon(IconPaths.Lyrics, 12.5, Brushes.White, 1.65)
        };
        _lyricsBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Width = 24,
            Height = 24,
            ToolTip = "Toggle Lyrics View",
            Content = _lyricsBtnBg
        };
        _lyricsBtn.Click += (_, _) =>
        {
            _userLyricsOverride = !IsLyricsExpanded;
            UpdateLyricsSectionVisibility();
        };

        _paletteBtnBg = new Border { Visibility = Visibility.Collapsed };
        _paletteBtn = new Button { Visibility = Visibility.Collapsed };

        _topRightTools.Children.Add(_lyricsBtn);
        Grid.SetColumnSpan(_topRightTools, 3);
        topRow.Children.Add(_topRightTools);

        Grid.SetRow(topRow, 0);
        Children.Add(topRow);

        // Row 1: Full-width Progress Bar Scrubber (drag, click, scroll wheel ±5s, ←/→ ±5s, read-only if unsupported)
        _scrubberCanvas = new SKElement
        {
            Height = 20,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        _scrubberCanvas.PaintSurface += OnPaintScrubber;
        _scrubberCanvas.MouseLeftButtonDown += OnScrubberDown;
        _scrubberCanvas.MouseMove += OnScrubberMove;
        _scrubberCanvas.MouseLeftButtonUp += OnScrubberUp;
        _scrubberCanvas.LostMouseCapture += (_, _) => FinishScrubbing(commit: false);
        _scrubberCanvas.MouseWheel += OnScrubberWheel;
        Grid.SetRow(_scrubberCanvas, 1);
        Children.Add(_scrubberCanvas);

        // Row 2: Elapsed | Volume | Remaining
        var bottomRow = new Grid();
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        _elapsedText = new TextBlock
        {
            Text = "0:00",
            FontFamily = mono,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(186, 186, 194)),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_elapsedText, 0);
        bottomRow.Children.Add(_elapsedText);

        var volRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var muteBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 6, 0),
            Content = IconPaths.CreateStrokeIcon(IconPaths.Volume, 15, new SolidColorBrush(Color.FromRgb(210, 210, 218)))
        };
        muteBtn.Click += (_, _) => _app.Audio.ToggleOutputMute();

        _volumeSlider = new Slider
        {
            Style = (Style)Application.Current.FindResource("MonochromeSliderStyle"),
            Width = 112,
            Minimum = 0,
            Maximum = 100,
            Value = _app.Audio.GetMasterVolumePercent(),
            VerticalAlignment = VerticalAlignment.Center
        };
        _volumeSlider.ValueChanged += (_, e) =>
        {
            if (_updatingVolume) return;
            _app.Audio.SetMasterVolumePercent((int)Math.Round(e.NewValue));
        };
        volRow.Children.Add(muteBtn);
        volRow.Children.Add(_volumeSlider);
        Grid.SetColumn(volRow, 1);
        bottomRow.Children.Add(volRow);

        _remainingText = new TextBlock
        {
            Text = "-0:00",
            FontFamily = mono,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(186, 186, 194)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_remainingText, 2);
        bottomRow.Children.Add(_remainingText);

        Grid.SetRow(bottomRow, 2);
        Children.Add(bottomRow);

        // Row 3: Mode 2 — Synchronized Karaoke / Static Lyrics View
        _lyricsSection = new Grid
        {
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 8, 0, 0)
        };
        _lyricsSection.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
        _lyricsSection.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var lyricDivider = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            Margin = new Thickness(0, 0, 0, 6)
        };
        Grid.SetRow(lyricDivider, 0);
        _lyricsSection.Children.Add(lyricDivider);

        var lyricsHost = new Grid();
        _lyricsCanvas = new SKElement { Cursor = Cursors.Hand, Margin = new Thickness(0, 4, 0, 0) };
        _lyricsCanvas.PaintSurface += OnPaintLyrics;
        _lyricsCanvas.MouseWheel += (_, e) =>
        {
            _lyricsRenderer.AddWheelScroll(e.Delta * 0.45f);
            _lyricsCanvas.InvalidateVisual();
            e.Handled = true;
        };
        _lyricsCanvas.MouseLeftButtonUp += (_, e) =>
        {
            var pt = e.GetPosition(_lyricsCanvas);
            var ts = _lyricsRenderer.HitTestSeekTimestamp((float)pt.X, (float)pt.Y);
            var dur = _app.Media.CurrentState.Duration;
            if (ts.HasValue && dur > TimeSpan.Zero)
            {
                _app.LyricsSync.ApplyManualSeek(ts.Value);
                _ = _app.Media.SeekAsync(ts.Value.TotalSeconds / dur.TotalSeconds);
            }
        };
        lyricsHost.Children.Add(_lyricsCanvas);

        _lyricsEmptyStatus = new TextBlock
        {
            Text = "Lyrics unavailable for this track.",
            Foreground = new SolidColorBrush(Color.FromRgb(166, 166, 178)),
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        lyricsHost.Children.Add(_lyricsEmptyStatus);

        Grid.SetRow(lyricsHost, 1);
        _lyricsSection.Children.Add(lyricsHost);
        Grid.SetRow(_lyricsSection, 3);
        Children.Add(_lyricsSection);

        _app.Lyrics.LyricsChanged += _ => Dispatcher.Invoke(() =>
        {
            _userLyricsOverride = null;
            UpdateLyricsSectionVisibility();
        });
        _app.Settings.SettingsChanged += _ => Dispatcher.BeginInvoke(ApplyLayoutSettings);

        Refresh();
    }

    public void ApplyResponsiveMetrics(IslandResponsiveMetrics m)
    {
        _metrics = m;
        Margin = new Thickness(m.ContentMarginX, m.ContentMarginTop, m.ContentMarginX, m.ContentMarginBottom);

        int artSz = m.EffectiveArtworkSize;
        _artHost.Width = artSz;
        _artHost.Height = artSz;
        _artCanvas.Width = artSz;
        _artCanvas.Height = artSz;
        _artColDef.Width = new GridLength(artSz + 10);
        _playerTopRowDef.Height = new GridLength(Math.Max(66, artSz + 8));

        _sourceBadge.Width = m.SourceBadgeSize;
        _sourceBadge.Height = m.SourceBadgeSize;
        _sourceBadge.CornerRadius = new CornerRadius(Math.Max(6, m.SourceBadgeSize * 0.32));
        _sourceBadgeText.FontSize = Math.Max(10, m.SourceBadgeSize * 0.48);

        _titleText.FontSize = m.TitleFontSize;
        _artistText.FontSize = m.ArtistFontSize;

        _prevBtn.Padding = new Thickness(m.TransportPad);
        _prevBtn.Content = IconPaths.CreateFillIcon(IconPaths.RewindFill, m.TransportIconSize, Brushes.White);
        _nextBtn.Padding = new Thickness(m.TransportPad);
        _nextBtn.Content = IconPaths.CreateFillIcon(IconPaths.ForwardFill, m.TransportIconSize, Brushes.White);
        _playPauseBtn.Padding = new Thickness(m.TransportPad + 1);
        _playPauseBtn.Content = IconPaths.CreateFillIcon(
            _app.Media.CurrentState.IsPlaying ? IconPaths.PauseFill : IconPaths.PlayFill,
            m.PlayIconSize,
            Brushes.White);

        _topRightTools.Margin = new Thickness(0, -(m.NavRowHeight - 1), 28, 0);

        _scrubberRowDef.Height = new GridLength(m.ScrubberHeight);
        _scrubberCanvas.Height = Math.Max(16, m.ScrubberHeight - 2);
        _bottomRowDef.Height = new GridLength(m.BottomRowHeight);
        _elapsedText.FontSize = m.TimestampFontSize;
        _remainingText.FontSize = m.TimestampFontSize;
        _volumeSlider.Width = m.VolumeSliderWidth;

        _artCanvas.InvalidateVisual();
        _scrubberCanvas.InvalidateVisual();
        UpdateLyricsSectionVisibility();
    }

    public void ApplyLayoutSettings()
    {
        var s = _app.Settings.Current;
        var m = IslandResponsiveMetrics.Compute(s.ExpandedWidthPx, s.ExpandedHeightPx, s.AlbumArtworkSizePx);
        ApplyResponsiveMetrics(m);
    }

    public void UpdateLyricsSectionVisibility()
    {
        bool hasLyrics = _app.Lyrics.CurrentLyrics is { HasLyrics: true };
        bool expanded = IsLyricsExpanded;

        // Show subtle Lyrics toggle only when lyrics are available for the active song (keeps toolbar sleek like IMG-D!)
        _lyricsBtn.Visibility = (_app.Media.CurrentState.HasSession && hasLyrics) ? Visibility.Visible : Visibility.Collapsed;
        _lyricsBtnBg.Background = expanded
            ? new SolidColorBrush(Color.FromArgb(235, 245, 245, 247))
            : new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
        _lyricsBtnBg.Child = IconPaths.CreateStrokeIcon(
            IconPaths.Lyrics,
            15,
            expanded ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : Brushes.White,
            1.8);

        var targetVis = expanded ? Visibility.Visible : Visibility.Collapsed;
        bool changed = _lyricsSection.Visibility != targetVis;
        _lyricsSection.Visibility = targetVis;

        _lyricsEmptyStatus.Visibility = (expanded && !hasLyrics) ? Visibility.Visible : Visibility.Collapsed;
        _lyricsEmptyStatus.Text = _app.Lyrics.StatusMessage;
        _lyricsCanvas.Visibility = (expanded && hasLyrics) ? Visibility.Visible : Visibility.Collapsed;

        if (expanded && hasLyrics) _lyricsCanvas.InvalidateVisual();
        if (changed) LyricsVisibilityChanged?.Invoke(expanded);
    }

    public void TickAnimation(double dtSeconds)
    {
        _lastTickDt = dtSeconds;
        var st = _app.Media.CurrentState;
        if (st.IsPlaying)
            _wavePhase += dtSeconds * 4.2;

        UpdateTimestamps(st);
        _scrubberCanvas.InvalidateVisual();
        if (IsLyricsExpanded && _app.Lyrics.CurrentLyrics is { HasLyrics: true })
            _lyricsCanvas.InvalidateVisual();
    }

    public void Refresh()
    {
        ApplyLayoutSettings();
        var st = _app.Media.CurrentState;
        if (st.HasSession)
        {
            _titleText.Text = string.IsNullOrWhiteSpace(st.Title) ? "Unknown track" : st.Title;
            _artistText.Text = string.IsNullOrWhiteSpace(st.Artist) ? st.SourceAppName : st.Artist;
        }
        else
        {
            _titleText.Text = "Nothing playing";
            _artistText.Text = "Play music in Spotify, YouTube Music, Chrome, or Edge";
        }

        _playPauseBtn.Content = IconPaths.CreateFillIcon(
            st.IsPlaying ? IconPaths.PauseFill : IconPaths.PlayFill,
            _metrics.PlayIconSize > 0 ? _metrics.PlayIconSize : 22,
            Brushes.White);

        (_sourceBadge.Background, _sourceBadgeText.Text) = st.SourceAppName switch
        {
            "Spotify" => (new SolidColorBrush(Color.FromRgb(29, 185, 84)), "S"),
            "Chrome" => (new SolidColorBrush(Color.FromRgb(36, 98, 210)), "C"),
            "Edge" => (new SolidColorBrush(Color.FromRgb(14, 145, 210)), "E"),
            "Firefox" => (new SolidColorBrush(Color.FromRgb(234, 88, 12)), "F"),
            "VLC" => (new SolidColorBrush(Color.FromRgb(249, 115, 22)), "V"),
            _ => (new SolidColorBrush(Color.FromRgb(224, 36, 94)), "♪")
        };

        _artCanvas.InvalidateVisual();

        _updatingVolume = true;
        _volumeSlider.Value = _app.Audio.GetMasterVolumePercent();
        _updatingVolume = false;

        // Reflect GSMTC CanSeek support cleanly (read-only tooltip when seeking is unsupported)
        bool canSeek = st.HasSession && st.Duration > TimeSpan.Zero && st.CanSeek;
        _scrubberCanvas.Cursor = canSeek ? Cursors.Hand : Cursors.Arrow;
        _scrubberCanvas.Opacity = (!st.HasSession || canSeek) ? 1.0 : 0.62;
        _scrubberCanvas.ToolTip = !st.HasSession
            ? null
            : (canSeek
                ? "Click, drag, scroll, or press ← / → to seek"
                : "This app does not allow seeking.");

        UpdateTimestamps(st);
        _scrubberCanvas.InvalidateVisual();
        UpdateLyricsSectionVisibility();
    }

    private void UpdateTimestamps(MediaPlaybackState st)
    {
        if (!st.HasSession || st.Duration <= TimeSpan.Zero)
        {
            _elapsedText.Text = "0:00";
            _remainingText.Text = "-0:00";
            return;
        }

        var pos = _isDraggingScrubber
            ? TimeSpan.FromSeconds(st.Duration.TotalSeconds * _dragProgress)
            : _app.LyricsSync.CurrentPosition(DateTimeOffset.UtcNow);
        var rem = st.Duration - pos;
        if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;

        _elapsedText.Text = FormatClock(pos);
        _remainingText.Text = "-" + FormatClock(rem);
    }

    private static string FormatClock(TimeSpan ts) =>
        ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";

    private void OnPaintAlbumArt(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        // Full native physical resolution rendering (100%/125%/150%/200% DPI crisp!) with aspect-fill center crop!
        var rect = new SKRect(0, 0, e.Info.Width, e.Info.Height);
        float radius = e.Info.Width * 0.165f;
        var st = _app.Media.CurrentState;
        AlbumArtworkRenderer.DrawArtworkFromBytes(c, rect, st.ArtworkBytes, st.Palette, radius);
    }

    private void OnPaintScrubber(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        var st = _app.Media.CurrentState;
        var s = _app.Settings.Current;
        double progress = _isDraggingScrubber
            ? _dragProgress
            : (st.Duration > TimeSpan.Zero
                ? Math.Clamp(_app.LyricsSync.CurrentPosition(DateTimeOffset.UtcNow).TotalSeconds / st.Duration.TotalSeconds, 0, 1)
                : 0);

        var accent = RgbColor.FromHex(s.AccentHex, new RgbColor(255, 255, 255));
        bool customAccent = accent != new RgbColor(255, 255, 255);
        var barColor = customAccent ? accent : st.Palette.ScrubberTint;

        var rect = new SKRect(0, 0, e.Info.Width, e.Info.Height);
        WavyScrubberRenderer.Render(c, rect, progress, st.IsPlaying, _wavePhase, barColor, _app.EffectiveReduceMotion, s.ProgressBarStyle);
    }

    private void OnPaintLyrics(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var lyrics = _app.Lyrics.CurrentLyrics;
        if (lyrics is null || !lyrics.HasLyrics) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var pos = _app.LyricsSync.CurrentPosition(DateTimeOffset.UtcNow);
        var s = _app.Settings.Current;

        canvas.Save();
        canvas.Scale((float)dpi.DpiScaleX, (float)dpi.DpiScaleY);
        var dipRect = new SKRect(0, 0, (float)(e.Info.Width / dpi.DpiScaleX), (float)(e.Info.Height / dpi.DpiScaleY));
        _lyricsRenderer.Render(
            canvas,
            dipRect,
            lyrics,
            pos,
            _lastTickDt,
            s.ResolveFontFamilyName(),
            _app.EffectiveReduceMotion,
            _app.EffectiveHighContrast,
            s.LyricsFontSizePx,
            s.EnableLyricsSync,
            s.ShowUpcomingLyrics);
        canvas.Restore();
    }

    public void SeekByDeltaSeconds(double deltaSeconds)
    {
        var st = _app.Media.CurrentState;
        if (!st.HasSession || st.Duration <= TimeSpan.Zero || !st.CanSeek) return;

        var cur = _app.LyricsSync.CurrentPosition(DateTimeOffset.UtcNow);
        var target = cur + TimeSpan.FromSeconds(deltaSeconds);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        if (target > st.Duration) target = st.Duration;

        _app.LyricsSync.ApplyManualSeek(target);
        _dragProgress = target.TotalSeconds / st.Duration.TotalSeconds;
        UpdateTimestamps(st);
        _scrubberCanvas.InvalidateVisual();
        _ = _app.Media.SeekToPositionAsync(target);
    }

    private void OnScrubberWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_app.Media.CurrentState.CanSeek) return;
        SeekByDeltaSeconds(e.Delta > 0 ? 5.0 : -5.0);
        e.Handled = true;
    }

    private void OnScrubberDown(object sender, MouseButtonEventArgs e)
    {
        var st = _app.Media.CurrentState;
        if (!st.HasSession || st.Duration <= TimeSpan.Zero || !st.CanSeek) return;

        _isDraggingScrubber = true;
        ScrubbingChanged?.Invoke(true);
        _scrubberCanvas.CaptureMouse();
        UpdateDragFromMouse(e);
        e.Handled = true;
    }

    private void OnScrubberMove(object sender, MouseEventArgs e)
    {
        if (_isDraggingScrubber) UpdateDragFromMouse(e);
    }

    private void OnScrubberUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingScrubber) return;
        UpdateDragFromMouse(e);
        FinishScrubbing(commit: true);
        e.Handled = true;
    }

    private void FinishScrubbing(bool commit)
    {
        if (!_isDraggingScrubber) return;
        _isDraggingScrubber = false;
        if (_scrubberCanvas.IsMouseCaptured)
            _scrubberCanvas.ReleaseMouseCapture();
        ScrubbingChanged?.Invoke(false);

        if (commit && _app.Media.CurrentState.Duration > TimeSpan.Zero && _app.Media.CurrentState.CanSeek)
        {
            var targetPos = TimeSpan.FromSeconds(_app.Media.CurrentState.Duration.TotalSeconds * _dragProgress);
            _app.LyricsSync.ApplyManualSeek(targetPos);
            _ = _app.Media.SeekToPositionAsync(targetPos);
        }
    }

    private void UpdateDragFromMouse(MouseEventArgs e)
    {
        var pos = e.GetPosition(_scrubberCanvas);
        double w = Math.Max(1, _scrubberCanvas.ActualWidth);
        _dragProgress = Math.Clamp(pos.X / w, 0, 1);
        UpdateTimestamps(_app.Media.CurrentState);
        _scrubberCanvas.InvalidateVisual();
    }
}
