using System.Diagnostics;
using System.Management;
using Microsoft.Win32;
using NotchIsland.Core.Models;
using NotchIsland.Platform.Interop;
using Windows.Devices.Radios;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Controls native Windows 11 hardware & shell settings:
/// Brightness (WMI laptop + DDC/CI external monitor), Wi-Fi/Bluetooth Radios, Night Light,
/// Focus Assist, Battery status, Power Mode, and Startup registry entry.
/// </summary>
public sealed class SystemControlService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "MacIsland";

    private static readonly Guid PowerSaverGuid = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly Guid BalancedGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid HighPerformanceGuid = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    private readonly AudioControlService _audio;
    private bool _nightLightState;
    private bool _focusAssistState;
    private PowerPlanMode _cachedPowerMode = PowerPlanMode.Balanced;

    public event Action<int>? BrightnessSetManually;

    public SystemControlService(AudioControlService audio)
    {
        _audio = audio;
        _nightLightState = ReadNightLightRegistryState();
        _focusAssistState = ReadFocusAssistRegistryState();
    }

    public async Task<SystemControlState> ReadStateAsync()
    {
        var (bright, brightOk) = GetBrightness();
        bool wifiOn = false, wifiAvail = false, btOn = false, btAvail = false;

        try
        {
            var radios = await Radio.GetRadiosAsync();
            foreach (var r in radios)
            {
                if (r.Kind == RadioKind.WiFi)
                {
                    wifiAvail = true;
                    wifiOn = r.State == RadioState.On;
                }
                else if (r.Kind == RadioKind.Bluetooth)
                {
                    btAvail = true;
                    btOn = r.State == RadioState.On;
                }
            }
        }
        catch { }

        NativeMethods.GetSystemPowerStatus(out var pwr);
        bool hasBattery = (pwr.BatteryFlag & 128) == 0 && pwr.BatteryLifePercent <= 100;
        int batteryPct = hasBattery ? pwr.BatteryLifePercent : 100;
        bool pluggedIn = pwr.ACLineStatus == 1;

        return new SystemControlState
        {
            BrightnessPercent = bright,
            BrightnessSupported = brightOk,
            VolumePercent = _audio.GetMasterVolumePercent(),
            IsMuted = _audio.IsOutputMuted(),
            WifiEnabled = wifiOn,
            WifiAvailable = wifiAvail,
            BluetoothEnabled = btOn,
            BluetoothAvailable = btAvail,
            NightLightEnabled = _nightLightState,
            FocusAssistEnabled = _focusAssistState,
            BatteryPercent = batteryPct,
            IsPluggedIn = pluggedIn,
            HasBattery = hasBattery,
            PowerMode = _cachedPowerMode
        };
    }

    public bool IsOnBatteryPower()
    {
        if (!NativeMethods.GetSystemPowerStatus(out var pwr)) return false;
        return pwr.ACLineStatus == 0 && (pwr.BatteryFlag & 128) == 0;
    }

    public (int Percent, bool Supported) GetBrightness()
    {
        // 1. Try laptop WMI internal panel brightness first
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                {
                    return (Convert.ToInt32(obj["CurrentBrightness"]), true);
                }
            }
        }
        catch { }

        // 2. Fallback to DDC/CI for external desktop monitors
        try
        {
            var hMon = NativeMethods.MonitorFromWindow(NativeMethods.GetForegroundWindow(), NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
            {
                var arr = new NativeMethods.PHYSICAL_MONITOR[count];
                if (NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMon, count, arr))
                {
                    try
                    {
                        if (NativeMethods.GetMonitorBrightness(arr[0].hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
                        {
                            int pct = (int)Math.Round((cur - min) * 100.0 / (max - min));
                            return (Math.Clamp(pct, 0, 100), true);
                        }
                    }
                    finally
                    {
                        NativeMethods.DestroyPhysicalMonitors(count, arr);
                    }
                }
            }
        }
        catch { }

        return (100, false);
    }

    public void SetBrightness(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);

        // 1. Laptop WMI brightness
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                {
                    obj.InvokeMethod("WmiSetBrightness", [1u, (byte)percent]);
                    BrightnessSetManually?.Invoke(percent);
                    return;
                }
            }
        }
        catch { }

        // 2. DDC/CI external monitor fallback
        try
        {
            var hMon = NativeMethods.MonitorFromWindow(NativeMethods.GetForegroundWindow(), NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
            {
                var arr = new NativeMethods.PHYSICAL_MONITOR[count];
                if (NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMon, count, arr))
                {
                    try
                    {
                        if (NativeMethods.GetMonitorBrightness(arr[0].hPhysicalMonitor, out uint min, out _, out uint max) && max > min)
                        {
                            uint target = min + (uint)Math.Round((max - min) * (percent / 100.0));
                            NativeMethods.SetMonitorBrightness(arr[0].hPhysicalMonitor, target);
                            BrightnessSetManually?.Invoke(percent);
                        }
                    }
                    finally
                    {
                        NativeMethods.DestroyPhysicalMonitors(count, arr);
                    }
                }
            }
        }
        catch { }
    }

    public async Task<bool> ToggleRadioAsync(RadioKind kind)
    {
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed) return false;

            var radios = await Radio.GetRadiosAsync();
            var target = radios.FirstOrDefault(r => r.Kind == kind);
            if (target is null) return false;

            var next = target.State == RadioState.On ? RadioState.Off : RadioState.On;
            await target.SetStateAsync(next);
            return next == RadioState.On;
        }
        catch
        {
            return false;
        }
    }

    public bool ToggleNightLight()
    {
        _nightLightState = !_nightLightState;
        try
        {
            const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            if (key?.GetValue("Data") is byte[] data && data.Length > 24)
            {
                // Standard Windows 10/11 Night Light CloudStore state toggle byte pattern
                var updated = ToggleCloudStoreNightLightBlob(data, _nightLightState);
                key.SetValue("Data", updated, RegistryValueKind.Binary);
            }
        }
        catch { }
        return _nightLightState;
    }

    public bool ToggleFocusAssist()
    {
        _focusAssistState = !_focusAssistState;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
            key.SetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED", _focusAssistState ? 0 : 1, RegistryValueKind.DWord);
        }
        catch { }
        return _focusAssistState;
    }

    public void SetPowerMode(PowerPlanMode mode)
    {
        _cachedPowerMode = mode;
        var guid = mode switch
        {
            PowerPlanMode.Battery => PowerSaverGuid,
            PowerPlanMode.Performance => HighPerformanceGuid,
            _ => BalancedGuid
        };

        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "powercfg.exe",
                Arguments = $"/setactive {guid}",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            p?.WaitForExit(1000);
        }
        catch { }
    }

    public void SetRunAtStartup(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            if (enable)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    key.SetValue(AppRunName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(AppRunName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    public static bool SystemPrefersReduceMotion()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics");
            if (key?.GetValue("MinAnimate") is string s && s == "0") return true;
        }
        catch { }
        return false;
    }

    public static bool SystemUsesHighContrast()
    {
        try
        {
            return System.Windows.SystemParameters.HighContrast;
        }
        catch { return false; }
    }

    public static double SystemTextScaleFactor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
            if (key?.GetValue("TextScaleFactor") is int pct && pct >= 100 && pct <= 225)
                return pct / 100.0;
        }
        catch { }
        return 1.0;
    }

    private static bool ReadNightLightRegistryState()
    {
        try
        {
            const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            if (key?.GetValue("Data") is byte[] data && data.Length > 18)
                return data[18] == 0x15;
        }
        catch { }
        return false;
    }

    private static bool ReadFocusAssistRegistryState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
            if (key?.GetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED") is int v)
                return v == 0;
        }
        catch { }
        return false;
    }

    private static byte[] ToggleCloudStoreNightLightBlob(byte[] current, bool enable)
    {
        // Safely update timestamp byte and state marker without corrupting registry blob
        var list = current.ToList();
        if (list.Count > 11) list[10] = (byte)(list[10] + 1);
        if (enable && list.Count > 18 && list[18] == 0x13)
        {
            list[18] = 0x15;
            if (list.Count > 23) list.InsertRange(23, [0x10, 0x00]);
        }
        else if (!enable && list.Count > 25 && list[18] == 0x15)
        {
            list[18] = 0x13;
            list.RemoveRange(23, 2);
        }
        return [.. list];
    }
}
