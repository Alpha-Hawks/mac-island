using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using NotchIsland.Core.Models;
using NotchIsland.Core.Physics;
using NotchIsland.Platform.Interop;
using NotchIsland.Rendering.Renderers;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace NotchIsland.App.Views;

/// <summary>
/// Non-activating, click-through right-edge concave notch HUD window
/// (exact match to the user's vertical Volume/Brightness reference image).
/// Renders at 0 FPS when hidden/settled.
/// </summary>
public sealed class SideHudWindow : Window
{
    private readonly SKElement _canvas;
    private readonly SpringValue _slide = new(0, stiffness: 320, damping: 28, epsilon: 0.005);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private SystemHudRenderState? _hud;
    private double _lastSec;
    private bool _subscribed;
    private IntPtr _hwnd;
    private bool _reduceMotion;

    public SideHudWindow()
    {
        Title = "Mac Island HUD";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;
        Width = 78;
        Height = 250;

        _canvas = new SKElement();
        _canvas.PaintSurface += OnPaint;
        Content = _canvas;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        int ex = NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE);
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE, ex);
        PositionOnRightBezel();
    }

    public void ApplyCaptureExclusion(bool exclude)
    {
        if (_hwnd != IntPtr.Zero)
            NativeMethods.SetCaptureExclusion(_hwnd, exclude);
    }

    private void PositionOnRightBezel()
    {
        var screen = System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens[0];
        var dpi = VisualTreeHelper.GetDpi(this);
        double right = screen.Bounds.Right / dpi.DpiScaleX;
        double top = screen.Bounds.Top / dpi.DpiScaleY;
        double h = screen.Bounds.Height / dpi.DpiScaleY;

        Left = right - Width;
        Top = top + (h - Height) * 0.5;
    }

    public void ShowHud(SystemHudRenderState state, bool reduceMotion, bool smoothAnimation)
    {
        _hud = state;
        _reduceMotion = reduceMotion || smoothAnimation;
        PositionOnRightBezel();
        if (!IsVisible) Show();
        _slide.SetTarget(1.0);
        EnsureLoop();
    }

    public void HideHud(bool reduceMotion)
    {
        _reduceMotion = reduceMotion;
        _slide.SetTarget(0.0);
        EnsureLoop();
    }

    private void EnsureLoop()
    {
        if (!_subscribed)
        {
            _lastSec = _clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnTick;
            _subscribed = true;
        }
        _canvas.InvalidateVisual();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = now - _lastSec;
        if (dt < 1.0 / 120.0) return;
        _lastSec = now;

        bool active = _slide.Step(dt, _reduceMotion);
        _canvas.InvalidateVisual();

        if (!active && _slide.Target <= 0.001)
        {
            CompositionTarget.Rendering -= OnTick;
            _subscribed = false;
            _hud = null;
            Hide();
        }
        else if (!active)
        {
            CompositionTarget.Rendering -= OnTick;
            _subscribed = false;
        }
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        var dpi = VisualTreeHelper.GetDpi(this);
        c.Save();
        c.Scale((float)dpi.DpiScaleX, (float)dpi.DpiScaleY);
        if (_hud is not null)
        {
            SystemHudRenderer.RenderRightSideEdgeHud(c, (float)Width, (float)Height, (float)_slide.Value, _hud);
        }
        else
        {
            c.Clear(SkiaSharp.SKColors.Transparent);
        }
        c.Restore();
    }
}
