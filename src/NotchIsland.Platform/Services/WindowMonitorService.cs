using System.Text;
using NotchIsland.Platform.Interop;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Watches active foreground windows via SetWinEventHook to power:
/// - "Slim strip under maximized windows" (never covering browser tabs!)
/// - Fullscreen game/video detection ("Hide in fullscreen" & Gaming mode)
/// </summary>
public sealed class WindowMonitorService : IDisposable
{
    private IntPtr _hookFg;
    private IntPtr _hookLoc;
    private NativeMethods.WinEventDelegate? _callback;
    private readonly HashSet<IntPtr> _ownWindows = [];
    private bool _disposed;

    public bool IsForegroundMaximized { get; private set; }
    public bool IsForegroundFullscreen { get; private set; }

    public event Action<bool, bool>? ForegroundStateChanged;

    public void RegisterOwnWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) _ownWindows.Add(hwnd);
    }

    public void Start()
    {
        _callback = OnWinEvent;
        _hookFg = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);

        _hookLoc = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _callback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);

        EvaluateForegroundWindow();
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (idObject != 0) return;
        EvaluateForegroundWindow();
    }

    public void EvaluateForegroundWindow()
    {
        try
        {
            var fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;

            // When Mac Island or Mac Island Settings is focused, keep the live island visible & normal
            // so the user can watch every setting change live without the island hiding!
            if (_ownWindows.Contains(fg))
            {
                UpdateState(maximized: false, fullscreen: false);
                return;
            }

            var sb = new StringBuilder(128);
            NativeMethods.GetClassName(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                UpdateState(false, false);
                return;
            }

            var placement = new NativeMethods.WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
            bool maximized = NativeMethods.GetWindowPlacement(fg, ref placement) &&
                             placement.showCmd == NativeMethods.SW_SHOWMAXIMIZED;

            int style = NativeMethods.GetWindowLong(fg, NativeMethods.GWL_STYLE);
            bool hasCaptionOrFrame = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION
                                     || (style & NativeMethods.WS_THICKFRAME) != 0;

            bool fullscreen = false;
            // A normal maximized window with WS_CAPTION/WS_THICKFRAME has an invisible 8px resize border
            // and is NOT a true fullscreen game/video!
            if (!maximized && !hasCaptionOrFrame && NativeMethods.GetWindowRect(fg, out var rect))
            {
                var hMon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
                var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(hMon, ref mi))
                {
                    fullscreen =
                        rect.Left <= mi.rcMonitor.Left + 2 &&
                        rect.Top <= mi.rcMonitor.Top + 2 &&
                        rect.Right >= mi.rcMonitor.Right - 2 &&
                        rect.Bottom >= mi.rcMonitor.Bottom - 2;
                }
            }

            UpdateState(maximized, fullscreen);
        }
        catch { }
    }

    private void UpdateState(bool maximized, bool fullscreen)
    {
        if (maximized == IsForegroundMaximized && fullscreen == IsForegroundFullscreen)
            return;

        IsForegroundMaximized = maximized;
        IsForegroundFullscreen = fullscreen;
        ForegroundStateChanged?.Invoke(maximized, fullscreen);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookFg != IntPtr.Zero) NativeMethods.UnhookWinEvent(_hookFg);
        if (_hookLoc != IntPtr.Zero) NativeMethods.UnhookWinEvent(_hookLoc);
        _hookFg = IntPtr.Zero;
        _hookLoc = IntPtr.Zero;
    }
}
