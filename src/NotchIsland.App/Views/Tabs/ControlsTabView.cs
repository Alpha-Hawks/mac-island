using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;
using Windows.Devices.Radios;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 7: Control Center (Screenshot 8) — Two tall vertical warm-white pill sliders
/// (Brightness & Volume), 3x2 quick toggle tiles (Wi-Fi, Bluetooth, Night light, Focus, Mute, Battery),
/// and bottom segmented Power Mode bar (Battery | Balanced | Performance).
/// </summary>
public sealed class ControlsTabView : Grid
{
    private readonly AppController _app;
    private readonly VerticalPillSlider _brightnessSlider;
    private readonly VerticalPillSlider _volumeSlider;

    private readonly QuickTile _wifiTile;
    private readonly QuickTile _btTile;
    private readonly QuickTile _nightTile;
    private readonly QuickTile _focusTile;
    private readonly QuickTile _muteTile;
    private readonly QuickTile _batteryTile;

    private readonly Dictionary<PowerPlanMode, Button> _powerButtons = new();

    public ControlsTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(12, 2, 12, 8);

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });

        var mainRow = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _brightnessSlider = new VerticalPillSlider(IconPaths.Sun, 100);
        _brightnessSlider.PercentChanged += pct => _app.SystemControls.SetBrightness(pct);
        Grid.SetColumn(_brightnessSlider, 0);
        mainRow.Children.Add(_brightnessSlider);

        _volumeSlider = new VerticalPillSlider(IconPaths.Volume, _app.Audio.GetMasterVolumePercent());
        _volumeSlider.PercentChanged += pct => _app.Audio.SetMasterVolumePercent(pct);
        Grid.SetColumn(_volumeSlider, 2);
        mainRow.Children.Add(_volumeSlider);

        // 3x2 Quick Toggle Tiles
        var tilesGrid = new UniformGrid { Columns = 3, Rows = 2 };
        _wifiTile = new QuickTile(IconPaths.Wifi, "Wi-Fi", "On", Color.FromRgb(10, 132, 255), Color.FromRgb(19, 38, 62));
        _wifiTile.Clicked += async () =>
        {
            await _app.SystemControls.ToggleRadioAsync(RadioKind.WiFi);
            await RefreshAsync();
        };

        _btTile = new QuickTile(IconPaths.Bluetooth, "Bluetooth", "On", Color.FromRgb(10, 132, 255), Color.FromRgb(19, 38, 62));
        _btTile.Clicked += async () =>
        {
            await _app.SystemControls.ToggleRadioAsync(RadioKind.Bluetooth);
            await RefreshAsync();
        };

        _nightTile = new QuickTile(IconPaths.Moon, "Night light", "Off", Color.FromRgb(245, 158, 11), Color.FromRgb(48, 36, 18));
        _nightTile.Clicked += () =>
        {
            bool on = _app.SystemControls.ToggleNightLight();
            _nightTile.UpdateState(on, "Night light", on ? "On" : "Off");
        };

        _focusTile = new QuickTile(IconPaths.BellOff, "Focus", "Off", Color.FromRgb(168, 85, 247), Color.FromRgb(40, 24, 58));
        _focusTile.Clicked += () =>
        {
            bool on = _app.SystemControls.ToggleFocusAssist();
            _focusTile.UpdateState(on, "Focus", on ? "On" : "Off");
        };

        _muteTile = new QuickTile(IconPaths.Volume, "Mute", "Sound on", Color.FromRgb(239, 68, 68), Color.FromRgb(56, 22, 24));
        _muteTile.Clicked += () =>
        {
            bool muted = _app.Audio.ToggleOutputMute();
            _muteTile.UpdateState(muted, "Mute", muted ? "Muted" : "Sound on");
        };

        _batteryTile = new QuickTile(IconPaths.BatteryCharge, "100%", "Plugged in", Color.FromRgb(34, 197, 94), Color.FromRgb(24, 24, 28), forceIconAccent: true);

        tilesGrid.Children.Add(_wifiTile);
        tilesGrid.Children.Add(_btTile);
        tilesGrid.Children.Add(_nightTile);
        tilesGrid.Children.Add(_focusTile);
        tilesGrid.Children.Add(_muteTile);
        tilesGrid.Children.Add(_batteryTile);

        Grid.SetColumn(tilesGrid, 4);
        mainRow.Children.Add(tilesGrid);
        Grid.SetRow(mainRow, 0);
        Children.Add(mainRow);

        // Bottom Power Mode Segmented Control: Battery | Balanced | Performance
        var powerBar = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(22, 22, 25)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(3)
        };
        var powerGrid = new UniformGrid { Columns = 3 };
        foreach (var mode in new[] { PowerPlanMode.Battery, PowerPlanMode.Balanced, PowerPlanMode.Performance })
        {
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource("IconButtonStyle"),
                Content = mode.ToString(),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Height = 30
            };
            btn.Click += (_, _) =>
            {
                _app.SystemControls.SetPowerMode(mode);
                UpdatePowerSelection(mode);
            };
            _powerButtons[mode] = btn;
            powerGrid.Children.Add(btn);
        }
        powerBar.Child = powerGrid;
        Grid.SetRow(powerBar, 1);
        Children.Add(powerBar);

        UpdatePowerSelection(PowerPlanMode.Balanced);
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        var st = await _app.SystemControls.ReadStateAsync();
        Dispatcher.Invoke(() =>
        {
            _brightnessSlider.SetPercentSilently(st.BrightnessPercent);
            _volumeSlider.SetPercentSilently(st.VolumePercent);
            _wifiTile.UpdateState(st.WifiEnabled, "Wi-Fi", st.WifiAvailable ? (st.WifiEnabled ? "On" : "Off") : "N/A");
            _btTile.UpdateState(st.BluetoothEnabled, "Bluetooth", st.BluetoothAvailable ? (st.BluetoothEnabled ? "On" : "Off") : "N/A");
            _nightTile.UpdateState(st.NightLightEnabled, "Night light", st.NightLightEnabled ? "On" : "Off");
            _focusTile.UpdateState(st.FocusAssistEnabled, "Focus", st.FocusAssistEnabled ? "On" : "Off");
            _muteTile.UpdateState(st.IsMuted, "Mute", st.IsMuted ? "Muted" : "Sound on");
            _batteryTile.UpdateState(false, st.HasBattery ? $"{st.BatteryPercent}%" : "AC Power", st.IsPluggedIn ? "Plugged in" : "On battery");
            UpdatePowerSelection(st.PowerMode);
        });
    }

    private void UpdatePowerSelection(PowerPlanMode selected)
    {
        foreach (var (mode, btn) in _powerButtons)
        {
            bool active = mode == selected;
            btn.Background = active ? new SolidColorBrush(Color.FromRgb(239, 236, 230)) : Brushes.Transparent;
            btn.Foreground = active ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(188, 188, 196));
        }
    }

    private sealed class VerticalPillSlider : Border
    {
        private readonly Border _fillRect;
        private readonly TextBlock _pctText;
        private readonly FrameworkElement _icon;
        private int _percent;
        private bool _dragging;

        public event Action<int>? PercentChanged;

        public VerticalPillSlider(string iconPath, int initialPercent)
        {
            _percent = Math.Clamp(initialPercent, 0, 100);
            CornerRadius = new CornerRadius(20);
            Background = new SolidColorBrush(Color.FromRgb(26, 26, 29));
            ClipToBounds = true;
            Cursor = Cursors.Hand;

            var grid = new Grid();
            _fillRect = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(239, 236, 230)),
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(0)
            };
            grid.Children.Add(_fillRect);

            _pctText = new TextBlock
            {
                Text = $"{_percent}%",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 10, 0, 0)
            };
            grid.Children.Add(_pctText);

            _icon = IconPaths.CreateStrokeIcon(iconPath, 18, new SolidColorBrush(Color.FromRgb(24, 24, 28)), 1.8);
            _icon.HorizontalAlignment = HorizontalAlignment.Center;
            _icon.VerticalAlignment = VerticalAlignment.Bottom;
            _icon.Margin = new Thickness(0, 0, 0, 12);
            grid.Children.Add(_icon);

            Child = grid;
            SizeChanged += (_, _) => UpdateVisual();
            MouseLeftButtonDown += OnDown;
            MouseMove += OnMove;
            MouseLeftButtonUp += OnUp;
            MouseWheel += (_, e) =>
            {
                SetPercentAndNotify(_percent + (e.Delta > 0 ? 5 : -5));
                e.Handled = true;
            };
            UpdateVisual();
        }

        public void SetPercentSilently(int pct)
        {
            _percent = Math.Clamp(pct, 0, 100);
            UpdateVisual();
        }

        private void SetPercentAndNotify(int pct)
        {
            pct = Math.Clamp(pct, 0, 100);
            if (pct == _percent) return;
            _percent = pct;
            UpdateVisual();
            PercentChanged?.Invoke(_percent);
        }

        private void UpdateVisual()
        {
            double h = ActualHeight > 0 ? ActualHeight : 146;
            _fillRect.Height = h * (_percent / 100.0);
            _pctText.Text = $"{_percent}%";
            _pctText.Foreground = _percent >= 82
                ? new SolidColorBrush(Color.FromRgb(22, 22, 26))
                : new SolidColorBrush(Color.FromRgb(235, 235, 240));
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            CaptureMouse();
            UpdateFromPointer(e);
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (_dragging) UpdateFromPointer(e);
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
        }

        private void UpdateFromPointer(MouseEventArgs e)
        {
            double h = Math.Max(1, ActualHeight);
            double y = Math.Clamp(e.GetPosition(this).Y, 0, h);
            int pct = (int)Math.Round((1.0 - y / h) * 100.0);
            SetPercentAndNotify(pct);
        }
    }

    private sealed class QuickTile : Border
    {
        private readonly Border _iconCircle;
        private readonly TextBlock _titleText;
        private readonly TextBlock _subText;
        private readonly Color _activeIconBg;
        private readonly Color _activeCardBg;
        private readonly bool _forceIconAccent;

        public event Action? Clicked;

        public QuickTile(string iconData, string title, string sub, Color activeIconBg, Color activeCardBg, bool forceIconAccent = false)
        {
            _activeIconBg = activeIconBg;
            _activeCardBg = activeCardBg;
            _forceIconAccent = forceIconAccent;

            Margin = new Thickness(4);
            Padding = new Thickness(10, 8, 10, 8);
            CornerRadius = new CornerRadius(16);
            Cursor = Cursors.Hand;

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _iconCircle = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6),
                Child = IconPaths.CreateStrokeIcon(iconData, 14, forceIconAccent ? new SolidColorBrush(activeIconBg) : Brushes.White, 1.8)
            };

            _titleText = new TextBlock
            {
                Text = title,
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _subText = new TextBlock
            {
                Text = sub,
                Foreground = new SolidColorBrush(Color.FromRgb(152, 152, 160)),
                FontSize = 11
            };

            stack.Children.Add(_iconCircle);
            stack.Children.Add(_titleText);
            stack.Children.Add(_subText);
            Child = stack;

            MouseLeftButtonUp += (_, _) => Clicked?.Invoke();
            UpdateState(false, title, sub);
        }

        public void UpdateState(bool isOn, string title, string sub)
        {
            _titleText.Text = title;
            _subText.Text = sub;
            Background = new SolidColorBrush(isOn ? _activeCardBg : Color.FromRgb(24, 24, 28));
            _iconCircle.Background = new SolidColorBrush(
                _forceIconAccent
                    ? Color.FromArgb(45, _activeIconBg.R, _activeIconBg.G, _activeIconBg.B)
                    : isOn ? _activeIconBg : Color.FromRgb(48, 48, 54));
        }
    }
}
