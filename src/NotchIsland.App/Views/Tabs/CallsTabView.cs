using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 10: Calls / Pre-Call Readiness (Screenshot 10) — Left: big circular Mic mute toggle
/// ("Mic on / Click to mute"); Right: "Ready for calls", Output dropdown + live cyan meter + Test,
/// Input dropdown + live level meter + Test, and "Check camera" live webcam preview!
/// </summary>
public sealed class CallsTabView : Grid
{
    private readonly AppController _app;
    private readonly Border _micCircle;
    private readonly TextBlock _micStatusTitle;
    private readonly TextBlock _micStatusHint;

    private readonly ComboBox _speakerCombo;
    private readonly Border _speakerMeterBar;
    private readonly Border _speakerMeterAccent;

    private readonly ComboBox _micCombo;
    private readonly Border _micMeterBar;
    private readonly Border _micMeterAccent;

    private readonly Button _camBtn;
    private readonly Border _cameraOverlay;
    private readonly Image _cameraImage;
    private readonly TextBlock _cameraStatus;

    private List<AudioEndpointInfo> _outputs = [];
    private List<AudioEndpointInfo> _inputs = [];

    public CallsTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(12, 3, 12, 8);

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(114) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left Column: Big Circular Mic Toggle
        var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _micCircle = new Border
        {
            Width = 68,
            Height = 68,
            CornerRadius = new CornerRadius(34),
            Background = new SolidColorBrush(Color.FromRgb(36, 36, 40)),
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = IconPaths.CreateStrokeIcon(IconPaths.Mic, 25, Brushes.White, 1.8)
        };
        _micCircle.MouseLeftButtonUp += (_, _) =>
        {
            _app.Audio.ToggleMicrophoneMute();
            RefreshMicVisual();
        };

        _micStatusTitle = new TextBlock
        {
            Text = "Mic on",
            Foreground = Brushes.White,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0)
        };
        _micStatusHint = new TextBlock
        {
            Text = "Click to mute",
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        };

        leftStack.Children.Add(_micCircle);
        leftStack.Children.Add(_micStatusTitle);
        leftStack.Children.Add(_micStatusHint);
        Grid.SetColumn(leftStack, 0);
        Children.Add(leftStack);

        // Right Column: Ready for calls + Device pickers + Meters + Check camera
        var rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        rightStack.Children.Add(new TextBlock
        {
            Text = "Ready for calls",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        });
        rightStack.Children.Add(new TextBlock
        {
            Text = "Test your mic and speaker before you join.",
            Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 162)),
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 10)
        });

        (_speakerCombo, _speakerMeterBar, _speakerMeterAccent, var spkRow) = BuildDeviceMeterRow(
            IconPaths.Headphones,
            Color.FromRgb(76, 195, 224),
            () => _app.Audio.PlaySpeakerTestChime());
        rightStack.Children.Add(spkRow);

        (_micCombo, _micMeterBar, _micMeterAccent, var micRow) = BuildDeviceMeterRow(
            IconPaths.Mic,
            Color.FromRgb(52, 211, 153),
            () => _ = _app.Audio.RunMicTestAsync());
        micRow.Margin = new Thickness(0, 7, 0, 8);
        rightStack.Children.Add(micRow);

        var camBtnRow = new StackPanel { Orientation = Orientation.Horizontal };
        camBtnRow.Children.Add(IconPaths.CreateStrokeIcon(IconPaths.Camera, 15, Brushes.White));
        camBtnRow.Children.Add(new TextBlock
        {
            Text = "Check camera",
            Foreground = Brushes.White,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 0, 0, 0)
        });
        _camBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 6, 16, 6),
            Content = camBtnRow
        };
        _camBtn.Click += async (_, _) => await ToggleCameraPreviewAsync();
        rightStack.Children.Add(_camBtn);

        Grid.SetColumn(rightStack, 1);
        Children.Add(rightStack);

        // Live Camera Overlay (when "Check camera" is toggled)
        var camGrid = new Grid();
        _cameraImage = new Image
        {
            Stretch = Stretch.UniformToFill,
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        camGrid.Children.Add(_cameraImage);

        _cameraStatus = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        camGrid.Children.Add(_cameraStatus);

        var closeCam = new Button
        {
            Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"),
            Content = "Close camera",
            FontSize = 11.5,
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10)
        };
        closeCam.Click += async (_, _) => await CloseCameraAsync();
        camGrid.Children.Add(closeCam);

        _cameraOverlay = new Border
        {
            Visibility = Visibility.Collapsed,
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(16, 16, 20)),
            Child = camGrid
        };
        Grid.SetColumnSpan(_cameraOverlay, 2);
        Children.Add(_cameraOverlay);

        _app.Camera.FrameAvailable += bmp => Dispatcher.BeginInvoke(() =>
        {
            _cameraImage.Source = bmp;
            _cameraStatus.Text = "";
        });

        RefreshDevices();
        RefreshMicVisual();
    }

    private static (ComboBox Combo, Border MeterBg, Border MeterBottom, Border RowCard) BuildDeviceMeterRow(
        string iconData, Color meterColor, Action onTest)
    {
        var card = new Border
        {
            Height = 36,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 28)),
            ClipToBounds = true
        };

        var root = new Grid();

        // Live meter background fill (exact cyan fill seen behind Headphones JBL VIBE in Screenshot 10!)
        var meterBg = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0,
            Background = new SolidColorBrush(Color.FromArgb(72, meterColor.R, meterColor.G, meterColor.B))
        };
        var meterBottom = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Height = 2.5,
            Width = 0,
            Background = new SolidColorBrush(meterColor)
        };
        root.Children.Add(meterBg);
        root.Children.Add(meterBottom);

        var content = new Grid { Margin = new Thickness(10, 0, 6, 0) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ico = IconPaths.CreateStrokeIcon(iconData, 15, new SolidColorBrush(Color.FromRgb(210, 210, 218)));
        ico.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(ico, 0);
        content.Children.Add(ico);

        var combo = new ComboBox
        {
            Style = (Style)Application.Current.FindResource("DarkComboBoxStyle"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Height = 30,
            Margin = new Thickness(2, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(combo, 1);
        content.Children.Add(combo);

        var testBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "Test",
            Padding = new Thickness(12, 3, 12, 3),
            FontSize = 12,
            Height = 26,
            VerticalAlignment = VerticalAlignment.Center
        };
        testBtn.Click += (_, _) => onTest();
        Grid.SetColumn(testBtn, 2);
        content.Children.Add(testBtn);

        root.Children.Add(content);
        card.Child = root;
        return (combo, meterBg, meterBottom, card);
    }

    public void RefreshDevices()
    {
        _outputs = _app.Audio.GetOutputDevices();
        _speakerCombo.ItemsSource = _outputs.Select(d => d.FriendlyName).ToList();
        int outIdx = _outputs.FindIndex(d => d.IsDefault);
        if (outIdx >= 0) _speakerCombo.SelectedIndex = outIdx;

        _inputs = _app.Audio.GetInputDevices();
        _micCombo.ItemsSource = _inputs.Select(d => d.FriendlyName).ToList();
        int inIdx = _inputs.FindIndex(d => d.IsDefault);
        if (inIdx >= 0) _micCombo.SelectedIndex = inIdx;
    }

    public void RefreshMicVisual()
    {
        bool muted = _app.Audio.IsMicrophoneMuted();
        _micCircle.Background = new SolidColorBrush(muted ? Color.FromRgb(210, 38, 46) : Color.FromRgb(38, 38, 42));
        _micCircle.Child = IconPaths.CreateStrokeIcon(muted ? IconPaths.MicOff : IconPaths.Mic, 30, Brushes.White, 1.8);
        _micStatusTitle.Text = muted ? "Mic muted" : "Mic on";
        _micStatusHint.Text = muted ? "Click to unmute" : "Click to mute";
    }

    public void TickMeters()
    {
        double maxW = Math.Max(140, ActualWidth - 190);
        string? outId = (_speakerCombo.SelectedIndex >= 0 && _speakerCombo.SelectedIndex < _outputs.Count) ? _outputs[_speakerCombo.SelectedIndex].Id : null;
        string? inId = (_micCombo.SelectedIndex >= 0 && _micCombo.SelectedIndex < _inputs.Count) ? _inputs[_micCombo.SelectedIndex].Id : null;

        float outPeak = _app.Audio.GetCurrentOutputPeak(outId);
        float inPeak = _app.Audio.GetCurrentInputPeak(inId);

        double outW = maxW * Math.Clamp(outPeak * 1.4, 0, 1);
        double inW = maxW * Math.Clamp(inPeak * 1.6, 0, 1);

        _speakerMeterBar.Width = outW;
        _speakerMeterAccent.Width = outW;
        _micMeterBar.Width = inW;
        _micMeterAccent.Width = inW;
    }

    private async Task ToggleCameraPreviewAsync()
    {
        if (_app.Camera.IsRunning)
        {
            await CloseCameraAsync();
            return;
        }

        _cameraOverlay.Visibility = Visibility.Visible;
        _cameraStatus.Text = "Starting camera preview...";
        _cameraImage.RenderTransform = _app.Settings.Current.MirrorCameraPreview
            ? new ScaleTransform(-1, 1)
            : Transform.Identity;

        bool ok = await _app.Camera.StartAsync();
        if (!ok)
        {
            _cameraStatus.Text = _app.Camera.LastError ?? "Camera unavailable.";
        }
    }

    public async Task CloseCameraAsync()
    {
        await _app.Camera.StopAsync();
        _cameraOverlay.Visibility = Visibility.Collapsed;
        _cameraImage.Source = null;
    }
}
