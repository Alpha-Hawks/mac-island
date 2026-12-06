using System.Globalization;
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
/// Tab 6: Widgets Dashboard (Screenshot 7) — 2x2 Bento Grid (Calendar, Focus Timer with ring,
/// Weather, System Monitor with live SkiaSharp sparklines) + floating center Bell badge.
/// </summary>
public sealed class WidgetsTabView : Grid
{
    private readonly AppController _app;

    // Focus timer elements
    private readonly SKElement _timerRingCanvas;
    private readonly TextBlock _timerSubtitle;
    private readonly Button _timerPlayBtn;

    // Weather elements
    private readonly TextBlock _weatherTemp;
    private readonly Border _weatherIconHost;
    private readonly TextBlock _weatherCond;
    private readonly TextBlock _weatherHiLo;

    // System monitor elements
    private readonly SKElement _cpuSpark;
    private readonly SKElement _gpuSpark;
    private readonly SKElement _ramSpark;
    private readonly TextBlock _cpuVal;
    private readonly TextBlock _gpuVal;
    private readonly TextBlock _ramVal;
    private readonly TextBlock _netText;

    private readonly Action _openNotificationsTab;
    private readonly ColumnDefinition _gapColDef;
    private readonly RowDefinition _gapRowDef;
    private readonly Border[] _cards;
    private readonly Button _centerBellBtn;
    private readonly Border _centerBellBg;

    public WidgetsTabView(AppController app, Action openNotificationsTab)
    {
        _app = app;
        _openNotificationsTab = openNotificationsTab;
        Margin = new Thickness(11, 2, 11, 8);

        var bento = new Grid();
        _gapColDef = new ColumnDefinition { Width = new GridLength(7) };
        _gapRowDef = new RowDefinition { Height = new GridLength(7) };
        bento.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bento.ColumnDefinitions.Add(_gapColDef);
        bento.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bento.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        bento.RowDefinitions.Add(_gapRowDef);
        bento.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 1. Top-Left: Calendar Widget
        var calCard = BuildCalendarCard();
        Grid.SetRow(calCard, 0);
        Grid.SetColumn(calCard, 0);
        bento.Children.Add(calCard);

        // 2. Top-Right: Focus Timer Widget
        (_timerRingCanvas, _timerSubtitle, _timerPlayBtn, var timerCard) = BuildFocusTimerCard();
        Grid.SetRow(timerCard, 0);
        Grid.SetColumn(timerCard, 2);
        bento.Children.Add(timerCard);

        // 3. Bottom-Left: Weather Widget
        (_weatherTemp, _weatherIconHost, _weatherCond, _weatherHiLo, var weatherCard) = BuildWeatherCard();
        Grid.SetRow(weatherCard, 2);
        Grid.SetColumn(weatherCard, 0);
        bento.Children.Add(weatherCard);

        // 4. Bottom-Right: System Monitor Widget
        (_cpuSpark, _gpuSpark, _ramSpark, _cpuVal, _gpuVal, _ramVal, _netText, var sysCard) = BuildSystemMonitorCard();
        Grid.SetRow(sysCard, 2);
        Grid.SetColumn(sysCard, 2);
        bento.Children.Add(sysCard);

        _cards = [calCard, timerCard, weatherCard, sysCard];
        Children.Add(bento);

        // Floating Center Circular Bell Badge
        _centerBellBg = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = new SolidColorBrush(Color.FromRgb(30, 30, 34)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = IconPaths.CreateStrokeIcon(IconPaths.Bell, 15, Brushes.White, 1.7)
        };
        _centerBellBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Width = 36,
            Height = 36,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Open Notifications / Reminders",
            Content = _centerBellBg
        };
        _centerBellBtn.Click += (_, _) => _openNotificationsTab();
        Children.Add(_centerBellBtn);

        _app.FocusTimer.StateChanged += () => Dispatcher.Invoke(RefreshTimer);
        _app.Weather.WeatherUpdated += _ => Dispatcher.Invoke(RefreshWeather);
        _app.Metrics.MetricsUpdated += _ => Dispatcher.Invoke(RefreshMetrics);

        RefreshAll();
    }

    public void ApplyResponsiveMetrics(IslandResponsiveMetrics m)
    {
        Margin = new Thickness(Math.Max(8, m.ContentMarginX - 2), 2, Math.Max(8, m.ContentMarginX - 2), Math.Max(6, m.ContentMarginBottom - 2));
        _gapColDef.Width = new GridLength(m.WidgetGap);
        _gapRowDef.Height = new GridLength(m.WidgetGap);
        foreach (var card in _cards)
        {
            card.Padding = new Thickness(m.WidgetPadX, m.WidgetPadY, m.WidgetPadX, m.WidgetPadY);
            card.CornerRadius = new CornerRadius(Math.Clamp(m.WidgetPadX + 4, 11, 16));
        }
        _centerBellBtn.Width = m.CenterBellSize + 2;
        _centerBellBtn.Height = m.CenterBellSize + 2;
        _centerBellBg.Width = m.CenterBellSize;
        _centerBellBg.Height = m.CenterBellSize;
        _centerBellBg.CornerRadius = new CornerRadius(m.CenterBellSize * 0.5);
    }

    private static Border WrapBentoCard(UIElement child) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(200, 22, 22, 26)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(13),
        Padding = new Thickness(9, 7, 9, 7),
        Child = child
    };

    private Border BuildCalendarCard()
    {
        var now = DateTime.Now;
        int weekNum = ISOWeek.GetWeekOfYear(now);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new DockPanel();
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock
        {
            Text = now.Day.ToString(),
            Foreground = Brushes.White,
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -4, 8, 0)
        });
        var dayMon = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        dayMon.Children.Add(new TextBlock
        {
            Text = now.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant(),
            Foreground = Brushes.White,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold
        });
        dayMon.Children.Add(new TextBlock
        {
            Text = now.ToString("MMM", CultureInfo.InvariantCulture).ToUpperInvariant(),
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
            FontSize = 11.5
        });
        left.Children.Add(dayMon);
        DockPanel.SetDock(left, Dock.Left);
        header.Children.Add(left);

        header.Children.Add(new TextBlock
        {
            Text = $"Week {weekNum}",
            Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 148)),
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // 7-day Sunday..Saturday week strip with today highlighted in a rounded vertical pill
        var weekGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(0, 6, 0, 0) };
        var startOfWeek = now.Date.AddDays(-(int)now.DayOfWeek);
        string[] dayLetters = ["S", "M", "T", "W", "T", "F", "S"];
        for (int i = 0; i < 7; i++)
        {
            var d = startOfWeek.AddDays(i);
            bool isToday = d.Date == now.Date;
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(new TextBlock
            {
                Text = dayLetters[i],
                Foreground = isToday ? Brushes.White : new SolidColorBrush(Color.FromRgb(136, 136, 144)),
                FontSize = 10.5,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            col.Children.Add(new TextBlock
            {
                Text = d.Day.ToString(),
                Foreground = isToday ? Brushes.White : new SolidColorBrush(Color.FromRgb(198, 198, 206)),
                FontSize = 11.5,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            });

            weekGrid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = isToday ? new SolidColorBrush(Color.FromRgb(106, 106, 114)) : Brushes.Transparent,
                Padding = new Thickness(3, 2, 3, 2),
                Child = col
            });
        }
        Grid.SetRow(weekGrid, 1);
        root.Children.Add(weekGrid);

        return WrapBentoCard(root);
    }

    private (SKElement Ring, TextBlock Sub, Button Play, Border Card) BuildFocusTimerCard()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var ring = new SKElement { Width = 60, Height = 60, VerticalAlignment = VerticalAlignment.Center };
        ring.PaintSurface += OnPaintTimerRing;
        Grid.SetColumn(ring, 0);
        row.Children.Add(ring);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        right.Children.Add(new TextBlock
        {
            Text = "Focus timer",
            Foreground = Brushes.White,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold
        });
        var sub = new TextBlock
        {
            Text = _app.FocusTimer.SubtitleLabel,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 148, 156)),
            FontSize = 11.5,
            Margin = new Thickness(0, 1, 0, 7)
        };
        right.Children.Add(sub);

        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        var playBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Width = 28,
            Height = 28,
            Content = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromRgb(242, 242, 242)),
                Child = IconPaths.CreateFillIcon(IconPaths.PlayFill, 12, new SolidColorBrush(Color.FromRgb(18, 18, 22)))
            }
        };
        playBtn.Click += (_, _) => _app.FocusTimer.ToggleRun();

        var minusBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "−",
            Width = 28,
            Height = 26,
            Padding = new Thickness(0),
            Margin = new Thickness(8, 0, 4, 0),
            FontSize = 14
        };
        minusBtn.Click += (_, _) => _app.FocusTimer.AdjustWorkMinutes(-5);

        var plusBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "+",
            Width = 28,
            Height = 26,
            Padding = new Thickness(0),
            FontSize = 14
        };
        plusBtn.Click += (_, _) => _app.FocusTimer.AdjustWorkMinutes(5);

        controls.Children.Add(playBtn);
        controls.Children.Add(minusBtn);
        controls.Children.Add(plusBtn);
        right.Children.Add(controls);

        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return (ring, sub, playBtn, WrapBentoCard(row));
    }

    private (TextBlock Temp, Border IconHost, TextBlock Cond, TextBlock HiLo, Border Card) BuildWeatherCard()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = new DockPanel();
        var temp = new TextBlock
        {
            Text = "22°",
            Foreground = Brushes.White,
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(temp, Dock.Left);
        top.Children.Add(temp);

        var iconHost = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = IconPaths.CreateStrokeIcon(IconPaths.Moon, 24, new SolidColorBrush(Color.FromRgb(220, 220, 228)))
        };
        top.Children.Add(iconHost);
        Grid.SetRow(top, 0);
        root.Children.Add(top);

        var sep = new Border { Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), Margin = new Thickness(0, 6, 0, 6) };
        Grid.SetRow(sep, 1);
        root.Children.Add(sep);

        var bottom = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
        var cond = new TextBlock
        {
            Text = "Clear",
            Foreground = new SolidColorBrush(Color.FromRgb(210, 210, 218)),
            FontSize = 12
        };
        DockPanel.SetDock(cond, Dock.Left);
        bottom.Children.Add(cond);

        var hiLo = new TextBlock
        {
            Text = "H 27°  L 17°",
            Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 162)),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        bottom.Children.Add(hiLo);
        Grid.SetRow(bottom, 2);
        root.Children.Add(bottom);

        var card = WrapBentoCard(root);
        card.Cursor = Cursors.Hand;
        card.ToolTip = "Click to refresh weather";
        card.MouseLeftButtonUp += (_, _) => _ = _app.Weather.RefreshAsync(_app.Settings.Current.WeatherCity);
        return (temp, iconHost, cond, hiLo, card);
    }

    private (SKElement CpuS, SKElement GpuS, SKElement RamS, TextBlock CpuV, TextBlock GpuV, TextBlock RamV, TextBlock Net, Border Card) BuildSystemMonitorCard()
    {
        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        (SKElement Spark, TextBlock Val) AddMetricRow(int r, string label, SKColor stroke, Func<IReadOnlyList<float>> histProvider)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(150, 150, 158)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });

            var sk = new SKElement { Height = 16, Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            sk.PaintSurface += (_, e) =>
            {
                e.Surface.Canvas.Clear(SKColors.Transparent);
                SparklineRenderer.Render(e.Surface.Canvas, new SKRect(0, 0, e.Info.Width, e.Info.Height), histProvider(), stroke);
            };
            Grid.SetColumn(sk, 1);
            g.Children.Add(sk);

            var val = new TextBlock
            {
                Text = "0%",
                FontFamily = mono,
                Foreground = Brushes.White,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 42,
                TextAlignment = TextAlignment.Right
            };
            Grid.SetColumn(val, 2);
            g.Children.Add(val);

            Grid.SetRow(g, r);
            root.Children.Add(g);
            return (sk, val);
        }

        var (cpuS, cpuV) = AddMetricRow(0, "CPU", SKColors.White, () => _app.Metrics.Latest.CpuHistory);
        var (gpuS, gpuV) = AddMetricRow(1, "GPU", new SKColor(192, 132, 252), () => _app.Metrics.Latest.GpuHistory);
        var (ramS, ramV) = AddMetricRow(2, "RAM", new SKColor(245, 158, 11), () => _app.Metrics.Latest.RamHistory);

        var net = new TextBlock
        {
            Text = "↓ 0 KB/s   ↑ 0 KB/s",
            FontFamily = mono,
            Foreground = new SolidColorBrush(Color.FromRgb(168, 168, 176)),
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 0)
        };
        Grid.SetRow(net, 3);
        root.Children.Add(net);

        return (cpuS, gpuS, ramS, cpuV, gpuV, ramV, net, WrapBentoCard(root));
    }

    private void OnPaintTimerRing(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        float w = e.Info.Width;
        float h = e.Info.Height;
        float r = Math.Min(w, h) * 0.44f;
        var oval = new SKRect(w * 0.5f - r, h * 0.5f - r, w * 0.5f + r, h * 0.5f + r);

        using var track = new SKPaint { Color = new SKColor(54, 54, 60), StrokeWidth = 4.2f, IsAntialias = true, Style = SKPaintStyle.Stroke };
        c.DrawOval(oval, track);

        float sweep = (float)(_app.FocusTimer.ProgressFraction * 360.0);
        if (sweep > 0.5f)
        {
            using var prog = new SKPaint
            {
                Color = _app.FocusTimer.IsBreakPhase ? new SKColor(52, 211, 153) : SKColors.White,
                StrokeWidth = 4.4f,
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };
            using var arc = new SKPath();
            arc.AddArc(oval, -90f, sweep);
            c.DrawPath(arc, prog);
        }

        using var tf = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
        using var font = new SKFont(tf, Math.Clamp(w * 0.21f, 11f, 14f));
        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        var txt = _app.FocusTimer.FormattedRemaining;
        c.DrawText(txt, w * 0.5f, h * 0.5f + font.Size * 0.35f, SKTextAlign.Center, font, textPaint);
    }

    public void RefreshAll()
    {
        RefreshTimer();
        RefreshWeather();
        RefreshMetrics();
    }

    private void RefreshTimer()
    {
        _timerSubtitle.Text = _app.FocusTimer.IsBreakPhase ? "Break active" : _app.FocusTimer.SubtitleLabel;
        if (_timerPlayBtn.Content is Border b)
        {
            b.Child = IconPaths.CreateFillIcon(
                _app.FocusTimer.IsRunning ? IconPaths.PauseFill : IconPaths.PlayFill,
                12,
                new SolidColorBrush(Color.FromRgb(18, 18, 22)));
        }
        _timerRingCanvas.InvalidateVisual();
    }

    private void RefreshWeather()
    {
        var w = _app.Weather.Latest;
        bool f = _app.Settings.Current.WeatherUseFahrenheit;
        _weatherTemp.Text = $"{w.DisplayTemp(f):0}°";
        _weatherCond.Text = w.Condition;
        _weatherHiLo.Text = $"H {w.DisplayHigh(f):0}°  L {w.DisplayLow(f):0}°";
        _weatherIconHost.Child = IconPaths.CreateStrokeIcon(
            w.IsNight ? IconPaths.Moon : IconPaths.Sun,
            24,
            new SolidColorBrush(Color.FromRgb(220, 220, 228)));
    }

    private void RefreshMetrics()
    {
        var m = _app.Metrics.Latest;
        _cpuVal.Text = $"{m.CpuPercent:0}%";
        _gpuVal.Text = (_app.Settings.Current.ShowGpuTemperature && m.GpuTempCelsius.HasValue)
            ? $"{m.GpuPercent:0}%  {m.GpuTempCelsius.Value:0}°"
            : $"{m.GpuPercent:0}%";
        _ramVal.Text = $"{m.RamPercent:0}%";
        _netText.Text = $"↓ {SystemMetricsSnapshot.FormatRate(m.DownloadKBps)}   ↑ {SystemMetricsSnapshot.FormatRate(m.UploadKBps)}";

        _cpuSpark.InvalidateVisual();
        _gpuSpark.InvalidateVisual();
        _ramSpark.InvalidateVisual();
    }
}
