using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchIsland.App.Services;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 9: Phone Transfer Hub — Zero-cloud LAN Wi-Fi QR pairing for two-way PC ↔ Phone
/// file & clipboard transfer directly linked with the Shelf tab.
/// </summary>
public sealed class PhoneTabView : Grid
{
    private readonly AppController _app;
    private readonly Image _qrImage;
    private readonly TextBlock _urlText;
    private readonly TextBlock _statusText;
    private readonly Button _toggleBtn;

    public PhoneTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(18, 6, 18, 12);

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(142) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var qrBorder = new Border
        {
            Width = 132,
            Height = 132,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 24)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            VerticalAlignment = VerticalAlignment.Center
        };
        _qrImage = new Image { Stretch = Stretch.Uniform };
        qrBorder.Child = _qrImage;
        Grid.SetColumn(qrBorder, 0);
        Children.Add(qrBorder);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        right.Children.Add(new TextBlock
        {
            Text = "Phone transfer",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        });
        right.Children.Add(new TextBlock
        {
            Text = "Scan with your phone on the same Wi-Fi to download Shelf files or send files and text straight to your PC.",
            Foreground = new SolidColorBrush(Color.FromRgb(162, 162, 170)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8)
        });

        _urlText = new TextBlock
        {
            FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
            Foreground = new SolidColorBrush(Color.FromRgb(92, 225, 230)),
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        right.Children.Add(_urlText);

        _statusText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
            FontSize = 11.5,
            Margin = new Thickness(0, 2, 0, 10)
        };
        right.Children.Add(_statusText);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
        _toggleBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"),
            Content = "Start Wi-Fi transfer",
            Padding = new Thickness(14, 5, 14, 5),
            FontSize = 12.5
        };
        _toggleBtn.Click += (_, _) =>
        {
            if (_app.PhoneTransfer.IsRunning) _app.PhoneTransfer.Stop();
            else _app.PhoneTransfer.Start();
            Refresh();
        };

        var copyUrlBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "Copy link",
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(12, 5, 12, 5),
            FontSize = 12
        };
        copyUrlBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_app.PhoneTransfer.ActiveUrl))
            {
                try { Clipboard.SetText(_app.PhoneTransfer.ActiveUrl); } catch { }
                _app.ShowTransientNotice("Transfer link copied", _app.PhoneTransfer.ActiveUrl, "#38BDF8");
            }
        };

        btnRow.Children.Add(_toggleBtn);
        btnRow.Children.Add(copyUrlBtn);
        right.Children.Add(btnRow);

        Grid.SetColumn(right, 1);
        Children.Add(right);

        _app.PhoneTransfer.StateChanged += () => Dispatcher.Invoke(Refresh);
        Refresh();
    }

    public void EnsureStarted()
    {
        if (!_app.PhoneTransfer.IsRunning)
            _app.PhoneTransfer.Start();
        Refresh();
    }

    public void Refresh()
    {
        bool running = _app.PhoneTransfer.IsRunning;
        _toggleBtn.Content = running ? "Stop server" : "Start Wi-Fi transfer";
        _urlText.Text = running ? (_app.PhoneTransfer.ActiveUrl ?? "") : "Server inactive";
        _statusText.Text = $"{_app.ShelfFiles.Count} file(s) staged on Shelf · {_app.PhoneTransfer.StatusText}";

        if (running && _app.PhoneTransfer.QrPngBytes is { Length: > 0 } png)
        {
            using var ms = new MemoryStream(png);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            _qrImage.Source = bmp;
        }
        else
        {
            _qrImage.Source = null;
        }
    }
}
