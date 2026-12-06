using System.Windows;
using System.Windows.Threading;
using NotchIsland.App.Views;
using NotchIsland.Core.Models;
using NotchIsland.Core.Physics;
using NotchIsland.Core.Services;
using NotchIsland.Rendering.Renderers;

namespace NotchIsland.App.Services;

/// <summary>
/// Coordinates smooth real-time Volume & Brightness HUD animations across BOTH
/// Top Island Horizontal Pill mode and Right Side-Edge Concave Notch mode.
/// </summary>
public sealed class SystemHudController : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly SpringValue _fillSpring = new(0.5, stiffness: 320, damping: 28, epsilon: 0.002);
    private readonly DispatcherTimer _hideTimer;
    private SideHudWindow? _sideWindow;

    private SystemHudKind _kind = SystemHudKind.None;
    private int _targetPercent;
    private bool _isMuted;
    private double _sunAngle;
    private bool _disposed;

    public SystemHudRenderState? CurrentTopIslandHud =>
        (_kind != SystemHudKind.None && _settings.Current.HudPosition == HudPositionMode.TopIsland)
            ? BuildRenderState()
            : null;

    public bool IsTopHudActive => CurrentTopIslandHud is not null;
    public bool IsAnimating => !_fillSpring.IsSettled;

    public event Action? HudChanged;

    public SystemHudController(SettingsStore settings)
    {
        _settings = settings;
        _hideTimer = new DispatcherTimer();
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            ClearHud();
        };
    }

    public void OnVolumeChanged(int percent, bool isMuted, int delta, bool reduceMotion)
    {
        if (!_settings.Current.EnableVolumeHud) return;
        TriggerHud(SystemHudKind.Volume, percent, isMuted, delta, _settings.Current.VolumeHudDurationMs, reduceMotion);
    }

    public void OnBrightnessChanged(int percent, int delta, bool reduceMotion)
    {
        if (!_settings.Current.EnableBrightnessHud) return;
        TriggerHud(SystemHudKind.Brightness, percent, false, delta, _settings.Current.BrightnessHudDurationMs, reduceMotion);
    }

    public void ApplyCaptureExclusion(bool exclude) => _sideWindow?.ApplyCaptureExclusion(exclude);

    public bool StepAnimation(double dtSeconds, bool reduceMotion)
    {
        bool smooth = reduceMotion || _settings.Current.HudAnimation == HudAnimationStyle.Smooth;
        bool active = _fillSpring.Step(dtSeconds, smooth);
        if (active && _kind != SystemHudKind.None && _settings.Current.HudPosition == HudPositionMode.RightSideEdge)
        {
            _sideWindow?.ShowHud(BuildRenderState(), reduceMotion, smooth);
        }
        return active;
    }

    private void TriggerHud(SystemHudKind kind, int percent, bool isMuted, int delta, int durationMs, bool reduceMotion)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;

            bool switchedKind = _kind != kind;
            _kind = kind;
            _targetPercent = Math.Clamp(percent, 0, 100);
            _isMuted = isMuted;

            if (kind == SystemHudKind.Brightness)
                _sunAngle += (delta >= 0 ? 1 : -1) * 0.24;

            double targetFill = isMuted ? 0.0 : _targetPercent / 100.0;
            _fillSpring.SetTarget(targetFill, snapImmediately: switchedKind);

            _hideTimer.Stop();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(durationMs, 600, 6000));
            _hideTimer.Start();

            if (_settings.Current.HudPosition == HudPositionMode.RightSideEdge)
            {
                _sideWindow ??= new SideHudWindow();
                _sideWindow.ApplyCaptureExclusion(_settings.Current.HideFromScreenCapture);
                bool smooth = reduceMotion || _settings.Current.HudAnimation == HudAnimationStyle.Smooth;
                _sideWindow.ShowHud(BuildRenderState(), reduceMotion, smooth);
            }
            else
            {
                _sideWindow?.HideHud(reduceMotion);
            }

            HudChanged?.Invoke();
        });
    }

    private void ClearHud()
    {
        _kind = SystemHudKind.None;
        _sideWindow?.HideHud(false);
        HudChanged?.Invoke();
    }

    private SystemHudRenderState BuildRenderState()
    {
        var accent = RgbColor.FromHex(_settings.Current.AccentHex, new RgbColor(255, 255, 255));
        return new SystemHudRenderState(_kind, _targetPercent, _fillSpring.Value, _isMuted, _sunAngle, accent);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hideTimer.Stop();
        try { _sideWindow?.Close(); } catch { }
    }
}
