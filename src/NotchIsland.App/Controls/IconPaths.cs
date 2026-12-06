using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Controls;

/// <summary>
/// Crisp 24x24 viewBox SVG path geometry library matching the exact line icons seen across
/// the NotchPixel expanded tab bar, settings sidebar, control center, media controls, and tools.
/// </summary>
public static class IconPaths
{
    // Island Top Nav & Sidebar Icons (24x24 viewBox)
    public const string Music = "M9 18V5l12-2v13 M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0z M21 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z";
    public const string Globe = "M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20z M2 12h20 M12 2a15.3 15.3 0 0 1 4 10 15.3 15.3 0 0 1-4 10 15.3 15.3 0 0 1-4-10 15.3 15.3 0 0 1 4-10z";
    public const string Bell = "M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9 M13.73 21a2 2 0 0 1-3.46 0";
    public const string BellOff = "M13.73 21a2 2 0 0 1-3.46 0 M18.63 13A17.89 17.89 0 0 1 18 8 M6.26 6.26A5.86 5.86 0 0 0 6 8c0 7-3 9-3 9h14 M18 8a6 6 0 0 0-9.33-5 M1 1l22 22";
    public const string Folder = "M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z";
    public const string Clipboard = "M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2 M9 2h6a1 1 0 0 1 1 1v2a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V3a1 1 0 0 1 1-1z";
    public const string Grid = "M3 3h7v7H3z M14 3h7v7h-7z M14 14h7v7h-7z M3 14h7v7H3z";
    public const string Sliders = "M4 6h16 M4 12h16 M4 18h16 M9 4v4 M15 10v4 M11 16v4";
    public const string DotGrid = "M5 5h2v2H5z M11 5h2v2h-2z M17 5h2v2h-2z M5 11h2v2H5z M11 11h2v2h-2z M17 11h2v2h-2z M5 17h2v2H5z M11 17h2v2h-2z M17 17h2v2h-2z";
    public const string Phone = "M7 2h10a2 2 0 0 1 2 2v16a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2z M12 18h.01";
    public const string Headphones = "M3 18v-6a9 9 0 0 1 18 0v6 M21 19a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3z M3 19a2 2 0 0 0 2 2h1a2 2 0 0 0 2-2v-3a2 2 0 0 0-2-2H3z";
    public const string Settings = "M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z";
    public const string Palette = "M12 2a10 10 0 0 0 0 20c1.66 0 2.5-1 2.5-2.2 0-.6-.2-1.1-.6-1.5-.4-.4-.6-.9-.6-1.5 0-1.1.9-2 2-2h2.3A4.4 4.4 0 0 0 22 10.4C22 5.7 17.5 2 12 2z M7.5 11.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z M11 8a1 1 0 1 0 0-2 1 1 0 0 0 0 2z M15.5 9.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2z";
    public const string LiquidGlass = "M12 2.6L18.2 10.8A7.2 7.2 0 1 1 5.8 10.8L12 2.6z M9.2 14.2A3.4 3.4 0 0 0 12.6 17.2";
    public const string Lyrics = "M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z M8 9h8 M8 13h5";

    // Sidebar Extra Icons
    public const string Eye = "M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z";
    public const string WindowIcon = "M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5z M3 9h18";
    public const string TaskbarIcon = "M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5z M3 16h18";
    public const string Gauge = "M12 14l4-4 M3.34 19a10 10 0 1 1 17.32 0";
    public const string Image = "M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z M8.5 10a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3z M21 15l-5-5L5 21";
    public const string Mic = "M12 1a3 3 0 0 0-3 3v8a3 3 0 0 0 6 0V4a3 3 0 0 0-3-3z M19 10v2a7 7 0 0 1-14 0v-2 M12 19v4 M8 23h8";
    public const string MicOff = "M1 1l22 22 M9 9v3a3 3 0 0 0 5.12 2.12 M15 9.34V4a3 3 0 0 0-5.94-.6 M17 16.95A7 7 0 0 1 5 12v-2 M19 10v2a7 7 0 0 1-.11 1.23 M12 19v4 M8 23h8";
    public const string Broadcast = "M4.9 19.1C1 15.2 1 8.8 4.9 4.9 M7.8 16.2c-2.3-2.3-2.3-6.1 0-8.5 M16.2 7.8c2.3 2.3 2.3 6.1 0 8.5 M19.1 4.9C23 8.8 23 15.1 19.1 19 M12 14a2 2 0 1 0 0-4 2 2 0 0 0 0 4z";
    public const string Gamepad = "M6 12h4 M8 10v4 M15 13h.01 M18 11h.01 M6 6h12a4 4 0 0 1 3.9 4.8l-1.1 5A3 3 0 0 1 17.9 18a3 3 0 0 1-2.5-1.4L14 14h-4l-1.4 2.6A3 3 0 0 1 6.1 18a3 3 0 0 1-2.9-2.2l-1.1-5A4 4 0 0 1 6 6z";
    public const string Terminal = "M4 17l6-6-6-6 M12 19h8";
    public const string Bolt = "M13 2L3 14h9l-1 8 10-12h-9l1-8z";
    public const string Keyboard = "M2 6a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6z M6 10h.01 M10 10h.01 M14 10h.01 M18 10h.01 M8 14h8";
    public const string Info = "M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20z M12 16v-4 M12 8h.01";
    public const string Search = "M11 19a8 8 0 1 0 0-16 8 8 0 0 0 0 16z M21 21l-4.35-4.35";

    // Controls & Tools Icons
    public const string Wifi = "M5 12.55a11 11 0 0 1 14.08 0 M1.42 9a16 16 0 0 1 21.16 0 M8.53 16.11a6 6 0 0 1 6.95 0 M12 20h.01";
    public const string Bluetooth = "M6.5 6.5l11 11L12 23V1l5.5 5.5-11 11";
    public const string Moon = "M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z";
    public const string Sun = "M12 17a5 5 0 1 0 0-10 5 5 0 0 0 0 10z M12 1v2 M12 21v2 M4.22 4.22l1.42 1.42 M18.36 18.36l1.42 1.42 M1 12h2 M21 12h2 M4.22 19.78l1.42-1.42 M18.36 5.64l1.42-1.42";
    public const string Volume = "M11 5L6 9H2v6h4l5 4V5z M15.54 8.46a5 5 0 0 1 0 7.07 M19.07 4.93a10 10 0 0 1 0 14.14";
    public const string VolumeMute = "M11 5L6 9H2v6h4l5 4V5z M23 9l-6 6 M17 9l6 6";
    public const string BatteryCharge = "M15 7h2a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2h-2 M6 7H4a2 2 0 0 0-2 2v6a2 2 0 0 0 2 2h2 M22 11v2 M11 7l-3 5h4l-3 5";
    public const string Camera = "M23 19a2 2 0 0 1-2 2H3a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h4l2-3h6l2 3h4a2 2 0 0 1 2 2z M12 17a4 4 0 1 0 0-8 4 4 0 0 0 0 8z";
    public const string Scissors = "M6 9a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M6 21a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M20 4L8.12 15.88 M14.47 14.48L20 20 M8.12 8.12L12 12";
    public const string Download = "M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4 M7 10l5 5 5-5 M12 15V3";

    // Filled Media Transport Shapes (24x24 viewBox)
    public const string RewindFill = "M11 19V5l-9 7 9 7zm11 0V5l-9 7 9 7z";
    public const string ForwardFill = "M13 5v14l9-7-9-7zM2 5v14l9-7-9-7z";
    public const string PlayFill = "M7 5v14l12-7z";
    public const string PauseFill = "M6 5h4.5v14H6z M13.5 5H18v14h-4.5z";

    public static string ForTab(IslandTabId tab) => tab switch
    {
        IslandTabId.Music => Music,
        IslandTabId.Web => Globe,
        IslandTabId.Notifications => Bell,
        IslandTabId.Shelf => Folder,
        IslandTabId.Clipboard => Clipboard,
        IslandTabId.Widgets => Grid,
        IslandTabId.Controls => Sliders,
        IslandTabId.Tools => DotGrid,
        IslandTabId.Phone => Phone,
        IslandTabId.Calls => Headphones,
        _ => Music
    };

    public static FrameworkElement CreateStrokeIcon(string data, double size, Brush stroke, double thickness = 1.65)
    {
        return new System.Windows.Controls.Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = new Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 24,
                Height = 24
            }
        };
    }

    public static FrameworkElement CreateFillIcon(string data, double size, Brush fill)
    {
        return new System.Windows.Controls.Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = new Path
            {
                Data = Geometry.Parse(data),
                Fill = fill,
                Width = 24,
                Height = 24
            }
        };
    }
}
