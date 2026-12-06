using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NotchIsland.App.Views;

/// <summary>
/// Full-screen dim crosshair overlay for Tools -> "Snip".
/// Drag to select a screen rectangle, Escape to cancel.
/// </summary>
public sealed class SnipOverlayWindow : Window
{
    private readonly Canvas _canvas;
    private readonly Rectangle _selectionRect;
    private Point _start;
    private bool _dragging;

    public System.Drawing.Rectangle? SelectedPhysicalRegion { get; private set; }

    public SnipOverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Topmost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _canvas = new Canvas();
        _selectionRect = new Rectangle
        {
            Stroke = Brushes.White,
            StrokeThickness = 1.6,
            Fill = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            Visibility = Visibility.Collapsed
        };
        _canvas.Children.Add(_selectionRect);

        var hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(220, 18, 18, 22)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 7, 14, 7),
            Child = new TextBlock
            {
                Text = "Drag to snip region  ·  Esc to cancel",
                Foreground = Brushes.White,
                FontSize = 13
            }
        };
        Canvas.SetLeft(hint, (Width - 260) * 0.5);
        Canvas.SetTop(hint, 28);
        _canvas.Children.Add(hint);

        Content = _canvas;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                SelectedPhysicalRegion = null;
                DialogResult = false;
                Close();
            }
        };
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(_canvas);
        _dragging = true;
        _selectionRect.Visibility = Visibility.Visible;
        CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var cur = e.GetPosition(_canvas);
        double x = Math.Min(_start.X, cur.X);
        double y = Math.Min(_start.Y, cur.Y);
        double w = Math.Abs(cur.X - _start.X);
        double h = Math.Abs(cur.Y - _start.Y);
        Canvas.SetLeft(_selectionRect, x);
        Canvas.SetTop(_selectionRect, y);
        _selectionRect.Width = w;
        _selectionRect.Height = h;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();

        var cur = e.GetPosition(_canvas);
        double x = Math.Min(_start.X, cur.X);
        double y = Math.Min(_start.Y, cur.Y);
        double w = Math.Abs(cur.X - _start.X);
        double h = Math.Abs(cur.Y - _start.Y);

        if (w >= 8 && h >= 8)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            SelectedPhysicalRegion = new System.Drawing.Rectangle(
                (int)Math.Round((Left + x) * dpi.DpiScaleX),
                (int)Math.Round((Top + y) * dpi.DpiScaleY),
                (int)Math.Round(w * dpi.DpiScaleX),
                (int)Math.Round(h * dpi.DpiScaleY));
            DialogResult = true;
        }
        else
        {
            DialogResult = false;
        }
        Close();
    }
}
