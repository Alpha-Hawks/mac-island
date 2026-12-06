using System.Windows.Forms;
using System.Windows.Interop;
using NotchIsland.Core.Models;
using NotchIsland.Platform.Interop;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Manages global Windows hotkeys configured under Settings -> Keys.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private readonly Dictionary<int, string> _idToAction = new();
    private HwndSource? _source;
    private IntPtr _hwnd;
    private bool _disposed;

    public event Action<string>? HotkeyTriggered;

    public void Attach(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    public void ApplyBindings(IEnumerable<ShortcutBinding> bindings)
    {
        UnregisterAll();
        if (_hwnd == IntPtr.Zero) return;

        int id = 1000;
        foreach (var b in bindings)
        {
            if (string.IsNullOrWhiteSpace(b.Keys)) continue;
            if (TryParseKeySpec(b.Keys, out uint mods, out uint vk))
            {
                if (NativeMethods.RegisterHotKey(_hwnd, id, mods | NativeMethods.MOD_NOREPEAT, vk))
                {
                    _idToAction[id] = b.ActionId;
                    id++;
                }
            }
        }
    }

    private void UnregisterAll()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (var id in _idToAction.Keys)
                NativeMethods.UnregisterHotKey(_hwnd, id);
        }
        _idToAction.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_idToAction.TryGetValue(id, out var actionId))
            {
                HotkeyTriggered?.Invoke(actionId);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    public static bool TryParseKeySpec(string spec, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(spec)) return false;

        var parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var p in parts)
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= NativeMethods.MOD_CONTROL; break;
                case "alt": modifiers |= NativeMethods.MOD_ALT; break;
                case "shift": modifiers |= NativeMethods.MOD_SHIFT; break;
                case "win" or "windows": modifiers |= NativeMethods.MOD_WIN; break;
                case ",": vk = (uint)Keys.Oemcomma; break;
                case ".": vk = (uint)Keys.OemPeriod; break;
                case "space": vk = (uint)Keys.Space; break;
                default:
                    if (Enum.TryParse<Keys>(p, ignoreCase: true, out var k))
                        vk = (uint)k;
                    break;
            }
        }
        return vk != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        _source?.RemoveHook(WndProc);
    }
}
