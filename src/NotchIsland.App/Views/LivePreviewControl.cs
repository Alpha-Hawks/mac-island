using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;
using NotchIsland.Core.Physics;
using NotchIsland.Core.Services;
using NotchIsland.Rendering.Geometry;
using NotchIsland.Rendering.Renderers;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace NotchIsland.App.Views;

/// <summary>
/// Interactive Live Preview card pinned at the top of Settings (Appearance, Liquid Glass,
/// Accessibility, Music, Island). Renders real Snell-refracted Liquid Glass over a calibration
/// mini-desktop backdrop, compact responsive layout, and smooth K-Means album-color transitions
/// when skipping between preview tracks — with zero unwanted cursor white blur.
/// </summary>
public sealed class LivePreviewControl : Border
{
    private readonly AppController _app;
    private readonly SKElement _canvas;
    private readonly Grid _openOverlay;
    private readonly Grid _artBox;
    private readonly SKElement _artElement;
    private readonly SKElement _scrubberElement;
    private readonly TextBlock _trackTitle;
    private readonly TextBlock _trackArtist;
    private readonly TextBlock _elapsedText;
    private readonly TextBlock _remainingText;
    private readonly Button _playBtn;
    private readonly Button _restingToggleBtn;
    private readonly Button _openToggleBtn;

    private readonly IslandMorphAnimator _morph = new(420, 182, 0, 22);
    private readonly PaletteTransitionAnimator _paletteAnim;
    private readonly PetSpriteState _previewPet = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private readonly (string Title, string Artist, int DurationSec, AlbumPalette Palette)[] _tracks =
    [
        ("Neon Harbor", "Kavi Rao", 213, new AlbumPalette(
            new RgbColor(196, 36, 98), new RgbColor(124, 58, 178), new RgbColor(244, 114, 182), new RgbColor(244, 148, 192))),
        ("Midnight Arcade", "Sora & Vex", 198, new AlbumPalette(
            new RgbColor(18, 112, 198), new RgbColor(14, 148, 168), new RgbColor(56, 189, 248), new RgbColor(125, 211, 252))),
        ("Velvet Forest", "Noor Alim", 244, new AlbumPalette(
            new RgbColor(16, 138, 86), new RgbColor(180, 108, 28), new RgbColor(52, 211, 153), new RgbColor(110, 231, 183)))
    ];

    private int _trackIndex;
    private bool _isOpen = true;
    private bool _isPlaying = true;
    private double _elapsedSec = 67.0;
    private double _lastSec;
    private double _wavePhase;
    private float[] _bands = [0.4f, 0.78f, 0.56f, 0.88f, 0.5f];

    public LivePreviewControl(AppController app)
    {
        _app = app;
        _paletteAnim = new PaletteTransitionAnimator(_tracks[0].Palette);

        Height = 244;
        CornerRadius = new CornerRadius(12);
        ClipToBounds = true;
        Margin = new Thickness(0, 0, 0, 14);
        BorderBrush = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255));
        BorderThickness = new Thickness(1);

        var root = new Grid();

        _canvas = new SKElement();
        _canvas.PaintSurface += OnPaintBackdropAndIsland;
        root.Children.Add(_canvas);

        // Interactive Compact Open Music Card Overlay
        _openOverlay = new Grid
        {
            Width = 412,
            Height = 176,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };
        _openOverlay.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        _openOverlay.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _openOverlay.RowDefinitions.Add(new RowDefinition { Height = new GridLength(21) });
        _openOverlay.RowDefinitions.Add(new RowDefinition { Height = new GridLength(21) });

        // Top mini tab strip inside preview
        var strip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var tab in Enum.GetValues<IslandTabId>())
        {
            bool sel = tab == IslandTabId.Music;
            strip.Children.Add(new Border
            {
                Margin = new Thickness(4, 0, 4, 0),
                Child = IconPaths.CreateStrokeIcon(
                    IconPaths.ForTab(tab),
                    12.5,
                    sel ? Brushes.White : new SolidColorBrush(Color.FromArgb(145, 255, 255, 255)),
                    1.55)
            });
        }
        Grid.SetRow(strip, 0);
        _openOverlay.Children.Add(strip);

        // Top-right palette badge
        var pal = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 12, 0),
            Child = IconPaths.CreateStrokeIcon(IconPaths.Palette, 12.5, Brushes.White)
        };
        Grid.SetRow(pal, 0);
        _openOverlay.Children.Add(pal);

        // Middle Row: Compact Album Art + Track + Transport
        var mid = new Grid { Margin = new Thickness(14, 0, 14, 0) };
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _artBox = new Grid { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        _artElement = new SKElement { Width = 64, Height = 64 };
        _artElement.PaintSurface += (_, e) =>
        {
            e.Surface.Canvas.Clear(SKColors.Transparent);
            DrawPreviewTrackArtwork(e.Surface.Canvas, new SKRect(0, 0, e.Info.Width, e.Info.Height), _tracks[_trackIndex].Palette);
        };
        _artBox.Children.Add(_artElement);
        _artBox.Children.Add(new Border
        {
            Width = 19,
            Height = 19,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromRgb(224, 36, 94)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(16, 16, 20)),
            BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -3, -3),
            Child = new TextBlock { Text = "♪", Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        Grid.SetColumn(_artBox, 0);
        mid.Children.Add(_artBox);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
        _trackTitle = new TextBlock { Text = "Neon Harbor", Foreground = Brushes.White, FontSize = 15.5, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        _trackArtist = new TextBlock { Text = "Kavi Rao", Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)), FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        titles.Children.Add(_trackTitle);
        titles.Children.Add(_trackArtist);
        Grid.SetColumn(titles, 1);
        mid.Children.Add(titles);

        var trans = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var prev = new Button { Style = (Style)Application.Current.FindResource("IconButtonStyle"), Padding = new Thickness(5), Content = IconPaths.CreateFillIcon(IconPaths.RewindFill, 15, Brushes.White) };
        prev.Click += (_, _) => SkipTrack(-1);
        _playBtn = new Button { Style = (Style)Application.Current.FindResource("IconButtonStyle"), Padding = new Thickness(6), Margin = new Thickness(2, 0, 2, 0), Content = IconPaths.CreateFillIcon(IconPaths.PauseFill, 19, Brushes.White) };
        _playBtn.Click += (_, _) => TogglePlay();
        var next = new Button { Style = (Style)Application.Current.FindResource("IconButtonStyle"), Padding = new Thickness(5), Content = IconPaths.CreateFillIcon(IconPaths.ForwardFill, 15, Brushes.White) };
        next.Click += (_, _) => SkipTrack(1);
        trans.Children.Add(prev);
        trans.Children.Add(_playBtn);
        trans.Children.Add(next);
        Grid.SetColumn(trans, 2);
        mid.Children.Add(trans);

        Grid.SetRow(mid, 1);
        _openOverlay.Children.Add(mid);

        // Wavy Scrubber
        _scrubberElement = new SKElement { Margin = new Thickness(14, 0, 14, 0), Cursor = Cursors.Hand };
        _scrubberElement.PaintSurface += (_, e) =>
        {
            e.Surface.Canvas.Clear(SKColors.Transparent);
            double frac = _elapsedSec / _tracks[_trackIndex].DurationSec;
            var s = _app.Settings.Current;
            var accent = RgbColor.FromHex(s.AccentHex, new RgbColor(255, 255, 255));
            var tint = accent != new RgbColor(255, 255, 255) ? accent : _paletteAnim.Current.ScrubberTint;
            WavyScrubberRenderer.Render(e.Surface.Canvas, new SKRect(0, 0, e.Info.Width, e.Info.Height), frac, _isPlaying, _wavePhase, tint, _app.EffectiveReduceMotion, s.ProgressBarStyle);
        };
        _scrubberElement.MouseLeftButtonDown += (_, e) =>
        {
            double frac = Math.Clamp(e.GetPosition(_scrubberElement).X / Math.Max(1, _scrubberElement.ActualWidth), 0, 1);
            _elapsedSec = frac * _tracks[_trackIndex].DurationSec;
            UpdateTrackLabels();
            _scrubberElement.InvalidateVisual();
        };
        Grid.SetRow(_scrubberElement, 2);
        _openOverlay.Children.Add(_scrubberElement);

        // Bottom time & volume row
        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        var timeRow = new Grid { Margin = new Thickness(14, 0, 14, 3) };
        _elapsedText = new TextBlock { Text = "1:07", FontFamily = mono, Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 228)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        _remainingText = new TextBlock { Text = "-2:26", FontFamily = mono, Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 228)), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var volBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        volBar.Children.Add(IconPaths.CreateStrokeIcon(IconPaths.Volume, 12, new SolidColorBrush(Color.FromRgb(215, 215, 224))));
        volBar.Children.Add(new Border { Width = 68, Height = 3, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)), Margin = new Thickness(5, 0, 0, 0), Child = new Border { Width = 44, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1.5), Background = Brushes.White } });
        timeRow.Children.Add(_elapsedText);
        timeRow.Children.Add(volBar);
        timeRow.Children.Add(_remainingText);
        Grid.SetRow(timeRow, 3);
        _openOverlay.Children.Add(timeRow);

        root.Children.Add(_openOverlay);

        // Bottom Bar: Caption + Resting | Open segmented pill
        var footerBar = new DockPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(14, 0, 14, 10)
        };
        var caption = new TextBlock
        {
            Text = "Live preview. Skip tracks to preview dynamic album-color glass transitions.",
            Foreground = new SolidColorBrush(Color.FromArgb(210, 232, 232, 240)),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(caption, Dock.Left);
        footerBar.Children.Add(caption);

        var pillWrap = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(165, 16, 16, 22)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        _restingToggleBtn = new Button { Style = (Style)Application.Current.FindResource("IconButtonStyle"), Content = "Resting", FontSize = 12, FontWeight = FontWeights.SemiBold, Padding = new Thickness(12, 4, 12, 4) };
        _openToggleBtn = new Button { Style = (Style)Application.Current.FindResource("IconButtonStyle"), Content = "Open", FontSize = 12, FontWeight = FontWeights.SemiBold, Padding = new Thickness(12, 4, 12, 4) };
        _restingToggleBtn.Click += (_, _) => SetPreviewOpen(false);
        _openToggleBtn.Click += (_, _) => SetPreviewOpen(true);
        seg.Children.Add(_restingToggleBtn);
        seg.Children.Add(_openToggleBtn);
        pillWrap.Child = seg;
        DockPanel.SetDock(pillWrap, Dock.Right);
        footerBar.Children.Add(pillWrap);
        root.Children.Add(footerBar);

        Child = root;

        Loaded += (_, _) =>
        {
            _lastSec = _clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnTick;
            SetPreviewOpen(_isOpen);
        };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnTick;
    }

    public void SetPreviewOpen(bool open)
    {
        _isOpen = open;
        _restingToggleBtn.Background = !open ? new SolidColorBrush(Color.FromRgb(245, 245, 245)) : Brushes.Transparent;
        _restingToggleBtn.Foreground = !open ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(210, 210, 218));
        _openToggleBtn.Background = open ? new SolidColorBrush(Color.FromRgb(245, 245, 245)) : Brushes.Transparent;
        _openToggleBtn.Foreground = open ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(210, 210, 218));
        UpdateTargets();
    }

    public void NotifySettingsChanged()
    {
        UpdateTargets();
        _canvas.InvalidateVisual();
    }

    private void UpdateTargets()
    {
        var s = _app.Settings.Current;
        double top = s.Shape == IslandShape.Notch ? 0 : Math.Min(16, s.DistanceFromTop);
        double curX = s.HorizontalCurvaturePercent / 100.0;
        double curY = s.VerticalCurvaturePercent / 100.0;
        double edgeCurve = s.LiquidGlass.EdgeCurvaturePercent / 100.0;
        bool useGlass = s.LiquidGlass.Enabled || s.Surface is SurfaceTheme.Glass or SurfaceTheme.CandyGlass;

        if (_isOpen)
        {
            double previewW = Math.Clamp(s.ExpandedWidthPx * 0.94, 300, 560);
            double previewH = Math.Clamp(s.ExpandedHeightPx * 0.94, 144, 198);
            var metrics = IslandResponsiveMetrics.Compute(previewW, previewH, s.AlbumArtworkSizePx);
            _openOverlay.Width = previewW - 8;
            _openOverlay.Height = previewH - 4;
            int artSz = Math.Clamp(metrics.EffectiveArtworkSize - 4, 48, 80);
            _artBox.Width = artSz;
            _artBox.Height = artSz;
            _artElement.Width = artSz;
            _artElement.Height = artSz;
            _trackTitle.FontSize = Math.Clamp(metrics.TitleFontSize, 13.5, 17);
            _trackArtist.FontSize = Math.Clamp(metrics.ArtistFontSize, 11, 13);

            double cornerR = useGlass ? s.LiquidGlass.CornerRadiusPx : 22 * (s.CornersPercent / 100.0);
            _morph.SetTargets(previewW, previewH, top, cornerR, 1.0, false, s.CornersPercent, curX, curY, edgeCurve);
        }
        else
        {
            double previewW = Math.Clamp(s.RestingWidthPx, 140, 520);
            double previewH = Math.Clamp(s.RestingHeightPx, 28, 92);
            double cornerR = useGlass ? s.LiquidGlass.CornerRadiusPx : 14 * (s.CornersPercent / 100.0);
            _morph.SetTargets(previewW, previewH, top, cornerR, 0.0, false, s.CornersPercent, curX, curY, edgeCurve);
        }
    }

    private void TogglePlay()
    {
        _isPlaying = !_isPlaying;
        _playBtn.Content = IconPaths.CreateFillIcon(_isPlaying ? IconPaths.PauseFill : IconPaths.PlayFill, 19, Brushes.White);
    }

    private void SkipTrack(int delta)
    {
        _trackIndex = (_trackIndex + delta + _tracks.Length) % _tracks.Length;
        _elapsedSec = 18;
        _paletteAnim.SetTarget(_tracks[_trackIndex].Palette, _app.EffectiveReduceMotion);
        UpdateTrackLabels();
        _artElement.InvalidateVisual();
    }

    private void UpdateTrackLabels()
    {
        var t = _tracks[_trackIndex];
        _trackTitle.Text = t.Title;
        _trackArtist.Text = t.Artist;
        int el = (int)_elapsedSec;
        int rem = Math.Max(0, t.DurationSec - el);
        _elapsedText.Text = $"{el / 60}:{el % 60:00}";
        _remainingText.Text = $"-{rem / 60}:{rem % 60:00}";
    }

    private static void DrawPreviewTrackArtwork(SKCanvas canvas, SKRect rect, AlbumPalette pal)
    {
        using var clip = new SKPath();
        clip.AddRoundRect(rect, 11f, 11f);
        canvas.Save();
        canvas.ClipPath(clip, antialias: true);

        using var bg = SKShader.CreateLinearGradient(
            new SKPoint(rect.Left, rect.Top),
            new SKPoint(rect.Right, rect.Bottom),
            [
                new SKColor(pal.AccentVisualizer.R, pal.AccentVisualizer.G, pal.AccentVisualizer.B),
                new SKColor(pal.PrimaryGlow.R, pal.PrimaryGlow.G, pal.PrimaryGlow.B),
                new SKColor(pal.SecondaryGlow.R, pal.SecondaryGlow.G, pal.SecondaryGlow.B)
            ],
            [0f, 0.55f, 1f],
            SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = bg, IsAntialias = true };
        canvas.DrawRect(rect, p);

        using var orb = new SKPaint { Color = new SKColor(255, 255, 255, 195), IsAntialias = true };
        canvas.DrawCircle(rect.MidX, rect.Top + rect.Height * 0.44f, rect.Width * 0.22f, orb);

        using var horizon = new SKPaint { Color = new SKColor(12, 12, 22, 165), IsAntialias = true };
        canvas.DrawRect(new SKRect(rect.Left, rect.Top + rect.Height * 0.58f, rect.Right, rect.Bottom), horizon);

        canvas.Restore();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = now - _lastSec;
        if (dt < 1.0 / 60.0) return;
        _lastSec = now;

        _morph.Step(dt, _app.EffectiveReduceMotion);
        _paletteAnim.Step(dt, _app.Settings.Current.ColorTransitionSpeedMs, _app.EffectiveReduceMotion);
        _previewPet.Step(dt);

        if (_isPlaying)
        {
            _wavePhase += dt * 4.2;
            _elapsedSec += dt;
            if (_elapsedSec >= _tracks[_trackIndex].DurationSec) _elapsedSec = 0;
            for (int i = 0; i < 5; i++)
                _bands[i] = 0.25f + 0.65f * MathF.Abs(MathF.Sin((float)(now * 5.2 + i * 1.1)));
            UpdateTrackLabels();
        }

        _openOverlay.Opacity = Math.Clamp(_morph.ContentOpacity.Value, 0, 1);
        _openOverlay.Visibility = _openOverlay.Opacity > 0.06 ? Visibility.Visible : Visibility.Collapsed;
        _openOverlay.Margin = new Thickness(0, _morph.TopOffset.Value + 2, 0, 0);

        _canvas.InvalidateVisual();
        if (_isOpen) _scrubberElement.InvalidateVisual();
    }

    private void OnPaintBackdropAndIsland(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var dpi = VisualTreeHelper.GetDpi(this);
        float scaleX = (float)dpi.DpiScaleX;
        float scaleY = (float)dpi.DpiScaleY;
        float w = e.Info.Width / scaleX;
        float h = e.Info.Height / scaleY;

        var s = _app.Settings.Current;
        bool showPetInResting = !_isOpen && s.WhenRestingShow == RestingContentMode.Pet;
        bool isLiquidGlass = s.Surface is SurfaceTheme.Glass or SurfaceTheme.CandyGlass;

        // Render mini-desktop backdrop into an offscreen bitmap so Signature Liquid Glass refracts it with inflated rim padding
        using var backdropBitmap = new SKBitmap(e.Info.Width, e.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var bc = new SKCanvas(backdropBitmap))
        {
            bc.Scale(scaleX, scaleY);
            IslandSurfaceRenderer.RenderLivePreviewDesktopBackdrop(bc, w, h, opticalGridMode: isLiquidGlass);
        }

        canvas.DrawBitmap(backdropBitmap, 0, 0);

        float bodyW = (float)_morph.Width.Value;
        float bodyH = (float)_morph.Height.Value;
        float topOff = (float)_morph.TopOffset.Value;
        float cornersPct = (float)_morph.CornersPercent.Value;
        float curX = (float)_morph.CurvatureX.Value;
        float curY = (float)_morph.CurvatureY.Value;
        float morphProg = (float)Math.Clamp(_morph.ContentOpacity.Value, 0, 1);

        SKBitmap? croppedBackdrop = null;
        int padL = 0, padT = 0, padR = 0, padB = 0;
        try
        {
            if (isLiquidGlass)
            {
                using var contour = IslandGeometry.BuildContour(w, bodyW, bodyH, topOff, s.Shape, cornersPct, morphProg, curX, curY);
                var vb = contour.FillPath.Bounds;
                if (vb.Width < 4 || vb.Height < 4) vb = contour.ContentBounds;

                int coreL = Math.Clamp((int)Math.Floor(vb.Left * scaleX), 0, Math.Max(0, e.Info.Width - 4));
                int coreT = Math.Clamp((int)Math.Floor(vb.Top * scaleY), 0, Math.Max(0, e.Info.Height - 4));
                int coreR = Math.Clamp((int)Math.Ceiling(vb.Right * scaleX), coreL + 4, e.Info.Width);
                int coreB = Math.Clamp((int)Math.Ceiling(vb.Bottom * scaleY), coreT + 4, e.Info.Height);

                int margin = LiquidGlassRenderer.ComputeRequiredCaptureMarginPx(coreR - coreL, coreB - coreT, scaleX);
                int infL = Math.Max(0, coreL - margin);
                int infT = Math.Max(0, coreT - margin);
                int infR = Math.Min(e.Info.Width, coreR + margin);
                int infB = Math.Min(e.Info.Height, coreB + margin);
                padL = coreL - infL;
                padT = coreT - infT;
                padR = infR - coreR;
                padB = infB - coreB;

                int cw = Math.Max(4, infR - infL);
                int ch = Math.Max(4, infB - infT);

                croppedBackdrop = new SKBitmap(cw, ch, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var cc = new SKCanvas(croppedBackdrop);
                cc.DrawBitmap(backdropBitmap, new SKRect(infL, infT, infR, infB), new SKRect(0, 0, cw, ch));
            }

            var frame = new IslandRenderFrame
            {
                BodyWidth = bodyW,
                BodyHeight = bodyH,
                TopOffset = topOff,
                Shape = s.Shape,
                CornersPercent = cornersPct,
                HorizontalCurvature = curX,
                VerticalCurvature = curY,
                MorphProgress = morphProg,
                Surface = s.Surface,
                AccentColor = RgbColor.FromHex(s.AccentHex, new RgbColor(255, 255, 255)),
                IsExpanded = _isOpen || _morph.ContentOpacity.Value > 0.25,
                ActiveTab = IslandTabId.Music,
                MusicBackdrop = s.MusicBackdrop,
                DynamicAlbumColors = s.DynamicAlbumColors,
                AmbientGlowIntensity = s.AmbientGlowIntensity,
                MusicBackgroundBlurPx = s.MusicBackgroundBlurPx,
                VisualizerStyle = s.Visualizer,
                RestingMode = s.WhenRestingShow,
                PetKind = s.Pet,
                PetState = _previewPet,
                IsMediaActive = !showPetInResting,
                IsMediaPlaying = _isPlaying,
                Palette = _paletteAnim.Current,
                VisualizerBands = _bands,
                HighContrast = _app.EffectiveHighContrast,
                BackdropPixels = croppedBackdrop,
                BackdropPadLeft = padL,
                BackdropPadTop = padT,
                BackdropPadRight = padR,
                BackdropPadBottom = padB
            };

            using var overlayBitmap = new SKBitmap(e.Info.Width, e.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var oc = new SKCanvas(overlayBitmap))
            {
                oc.Scale(scaleX, scaleY);
                IslandSurfaceRenderer.RenderSurface(oc, w, h, frame);
            }
            canvas.DrawBitmap(overlayBitmap, 0, 0);
        }
        finally
        {
            croppedBackdrop?.Dispose();
        }
    }
}
