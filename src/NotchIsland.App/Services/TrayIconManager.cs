using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using NotchIsland.App.Services;

namespace NotchIsland.App.Services;

/// <summary>
/// Native Windows System Tray icon with custom monochrome serif "N" badge and quick menu.
/// </summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _generatedIcon;
    private readonly ToolStripMenuItem _captureHideItem;
    private bool _disposed;

    public TrayIconManager(
        AppController app,
        Action onToggleIsland,
        Action onOpenSettings,
        Action onQuit)
    {
        _generatedIcon = CreateMonochromeNIcon();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Island", null, (_, _) => app.RequestOpenIsland());
        menu.Items.Add("Close Island", null, (_, _) => app.RequestCloseIsland());
        menu.Items.Add("Toggle Island", null, (_, _) => onToggleIsland());
        menu.Items.Add("Settings...", null, (_, _) => onOpenSettings());
        menu.Items.Add(new ToolStripSeparator());

        _captureHideItem = new ToolStripMenuItem("Hide from Screen Capture")
        {
            CheckOnClick = true,
            Checked = app.Settings.Current.HideFromScreenCapture
        };
        _captureHideItem.Click += (_, _) =>
            app.Settings.Update(s => s.HideFromScreenCapture = _captureHideItem.Checked);
        menu.Items.Add(_captureHideItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit Mac Island", null, (_, _) => onQuit());

        _notifyIcon = new NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "Mac Island — Dynamic Island for Windows",
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => onOpenSettings();

        app.Settings.SettingsChanged += s =>
        {
            try { _captureHideItem.Checked = s.HideFromScreenCapture; } catch { }
        };
    }

    private static Icon CreateMonochromeNIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(255, 18, 18, 22));
            using var pen = new Pen(Color.FromArgb(140, 255, 255, 255), 1.5f);
            g.FillRectangle(bg, 2, 2, 28, 28);
            g.DrawRectangle(pen, 2, 2, 27, 27);
            using var font = new Font("Georgia", 17, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("M", font, Brushes.White, new RectangleF(1, 2, 30, 29), sf);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _generatedIcon.Dispose();
    }
}
