using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Event-driven Windows Core Audio volume monitor using IAudioEndpointVolume.OnVolumeNotification
/// and IMMNotificationClient (automatically re-attaches when switching speakers/headphones).
/// Zero polling overhead.
/// </summary>
public sealed class SystemVolumeMonitor : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _activeDevice;
    private readonly object _gate = new();
    private int _lastPercent = -1;
    private bool _lastMuted;
    private bool _initialized;
    private bool _disposed;

    public event Action<int, bool, int>? VolumeChanged; // (percent, isMuted, delta)

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed) return;
            try
            {
                _enumerator.RegisterEndpointNotificationCallback(this);
            }
            catch { }
            AttachDefaultRenderDeviceLocked();
            _initialized = true;
        }
    }

    private void AttachDefaultRenderDeviceLocked()
    {
        DetachDeviceLocked();
        try
        {
            _activeDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _lastPercent = (int)Math.Round(_activeDevice.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
            _lastMuted = _activeDevice.AudioEndpointVolume.Mute;
            _activeDevice.AudioEndpointVolume.OnVolumeNotification += OnCoreAudioVolumeNotification;
        }
        catch
        {
            _activeDevice = null;
        }
    }

    private void DetachDeviceLocked()
    {
        if (_activeDevice is null) return;
        try
        {
            _activeDevice.AudioEndpointVolume.OnVolumeNotification -= OnCoreAudioVolumeNotification;
            _activeDevice.Dispose();
        }
        catch { }
        _activeDevice = null;
    }

    private void OnCoreAudioVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_disposed || !_initialized) return;

        int percent = Math.Clamp((int)Math.Round(data.MasterVolume * 100f), 0, 100);
        bool muted = data.Muted;
        int delta;

        lock (_gate)
        {
            if (percent == _lastPercent && muted == _lastMuted) return;
            delta = _lastPercent >= 0 ? percent - _lastPercent : 0;
            _lastPercent = percent;
            _lastMuted = muted;
        }

        VolumeChanged?.Invoke(percent, muted, delta);
    }

    // IMMNotificationClient: automatically re-hook whenever user switches headphones / speakers
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (_disposed || flow != DataFlow.Render || role != Role.Multimedia) return;
        lock (_gate)
        {
            AttachDefaultRenderDeviceLocked();
        }
    }

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            DetachDeviceLocked();
            try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            try { _enumerator.Dispose(); } catch { }
        }
    }
}
