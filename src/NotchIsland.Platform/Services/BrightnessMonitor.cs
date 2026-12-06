using System.Management;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Event-driven display brightness monitor using WMI WmiMonitorBrightnessEvent (zero polling!)
/// with graceful fallback on desktop monitors without internal backlight WMI support.
/// </summary>
public sealed class BrightnessMonitor : IDisposable
{
    private ManagementEventWatcher? _watcher;
    private int _lastPercent = -1;
    private bool _disposed;

    public bool HardwareEventSupported { get; private set; }
    public event Action<int, int>? BrightnessChanged; // (percent, delta)

    public void Start(int initialPercent)
    {
        _lastPercent = Math.Clamp(initialPercent, 0, 100);
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();
            var query = new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent");
            _watcher = new ManagementEventWatcher(scope, query);
            _watcher.EventArrived += OnBrightnessEventArrived;
            _watcher.Start();
            HardwareEventSupported = true;
        }
        catch
        {
            // Desktop PCs / external monitors without WMI backlight events degrade gracefully
            HardwareEventSupported = false;
            _watcher = null;
        }
    }

    private void OnBrightnessEventArrived(object sender, EventArrivedEventArgs e)
    {
        if (_disposed) return;
        try
        {
            if (e.NewEvent?.Properties["Brightness"]?.Value is { } raw)
            {
                int pct = Math.Clamp(Convert.ToInt32(raw), 0, 100);
                EmitIfChanged(pct);
            }
        }
        catch { }
    }

    /// <summary>
    /// Called when brightness is adjusted via Mac Island sliders/wheel (including external DDC/CI displays).
    /// </summary>
    public void NotifyExternalBrightnessChange(int percent)
    {
        EmitIfChanged(Math.Clamp(percent, 0, 100));
    }

    private void EmitIfChanged(int percent)
    {
        int delta = _lastPercent >= 0 ? percent - _lastPercent : 0;
        if (percent == _lastPercent) return;
        _lastPercent = percent;
        BrightnessChanged?.Invoke(percent, delta);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_watcher is not null)
        {
            try
            {
                _watcher.EventArrived -= OnBrightnessEventArrived;
                _watcher.Stop();
                _watcher.Dispose();
            }
            catch { }
            _watcher = null;
        }
    }
}
