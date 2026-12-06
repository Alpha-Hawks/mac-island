using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using NotchIsland.Core.Models;
using NotchIsland.Platform.Interop;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Samples live CPU, GPU, GPU Temp, RAM, and Network throughput (KB/s) on a background timer
/// and maintains rolling 30-point sparkline buffers for the Widgets dashboard.
/// </summary>
public sealed class SystemMetricsService : IDisposable
{
    private const int HistoryCapacity = 30;
    private readonly Queue<float> _cpuHist = new();
    private readonly Queue<float> _gpuHist = new();
    private readonly Queue<float> _ramHist = new();

    private ulong _prevIdle, _prevKernel, _prevUser;
    private long _prevRxBytes, _prevTxBytes;
    private DateTime _prevSampleUtc = DateTime.UtcNow;
    private List<PerformanceCounter> _gpuCounters = [];
    private System.Threading.Timer? _timer;
    private bool _disposed;

    public SystemMetricsSnapshot Latest { get; private set; } = new();
    public event Action<SystemMetricsSnapshot>? MetricsUpdated;

    public void Start(int intervalMs = 1500)
    {
        NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user);
        _prevIdle = idle.ToUInt64();
        _prevKernel = kernel.ToUInt64();
        _prevUser = user.ToUInt64();
        (_prevRxBytes, _prevTxBytes) = ReadTotalNetworkBytes();
        _prevSampleUtc = DateTime.UtcNow;

        Task.Run(InitGpuCounters);

        _timer?.Dispose();
        _timer = new System.Threading.Timer(_ => Sample(), null, 400, Math.Clamp(intervalMs, 500, 5000));
    }

    public void UpdateInterval(int intervalMs)
    {
        _timer?.Change(200, Math.Clamp(intervalMs, 500, 5000));
    }

    private void InitGpuCounters()
    {
        try
        {
            if (!PerformanceCounterCategory.Exists("GPU Engine")) return;
            var cat = new PerformanceCounterCategory("GPU Engine");
            var names = cat.GetInstanceNames()
                .Where(n => n.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase))
                .Take(16)
                .ToList();

            var list = new List<PerformanceCounter>();
            foreach (var name in names)
            {
                try
                {
                    var pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, readOnly: true);
                    _ = pc.NextValue();
                    list.Add(pc);
                }
                catch { }
            }
            _gpuCounters = list;
        }
        catch { }
    }

    private void Sample()
    {
        if (_disposed) return;
        try
        {
            double cpu = ReadCpuPercent();
            double ram = ReadRamPercent();
            double gpu = ReadGpuPercent();
            double? gpuTemp = ReadThermalZoneCelsius();

            var now = DateTime.UtcNow;
            double dt = Math.Max(0.25, (now - _prevSampleUtc).TotalSeconds);
            var (rx, tx) = ReadTotalNetworkBytes();
            double downKBps = Math.Max(0, (rx - _prevRxBytes) / 1024.0 / dt);
            double upKBps = Math.Max(0, (tx - _prevTxBytes) / 1024.0 / dt);
            _prevRxBytes = rx;
            _prevTxBytes = tx;
            _prevSampleUtc = now;

            PushHistory(_cpuHist, (float)cpu);
            PushHistory(_gpuHist, (float)gpu);
            PushHistory(_ramHist, (float)ram);

            Latest = new SystemMetricsSnapshot
            {
                CpuPercent = Math.Round(cpu),
                GpuPercent = Math.Round(gpu),
                GpuTempCelsius = gpuTemp,
                RamPercent = Math.Round(ram),
                DownloadKBps = downKBps,
                UploadKBps = upKBps,
                CpuHistory = _cpuHist.ToArray(),
                GpuHistory = _gpuHist.ToArray(),
                RamHistory = _ramHist.ToArray()
            };

            MetricsUpdated?.Invoke(Latest);
        }
        catch { }
    }

    private double ReadCpuPercent()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        ulong curIdle = idle.ToUInt64();
        ulong curKernel = kernel.ToUInt64();
        ulong curUser = user.ToUInt64();

        ulong dIdle = curIdle - _prevIdle;
        ulong dKernel = curKernel - _prevKernel;
        ulong dUser = curUser - _prevUser;

        _prevIdle = curIdle;
        _prevKernel = curKernel;
        _prevUser = curUser;

        ulong total = dKernel + dUser;
        if (total == 0) return 0;
        return Math.Clamp((1.0 - (double)dIdle / total) * 100.0, 0, 100);
    }

    private static double ReadRamPercent()
    {
        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (NativeMethods.GlobalMemoryStatusEx(ref mem))
            return Math.Clamp(mem.dwMemoryLoad, 0, 100);
        return 0;
    }

    private double ReadGpuPercent()
    {
        if (_gpuCounters.Count == 0) return 0;
        double sum = 0;
        foreach (var pc in _gpuCounters)
        {
            try { sum += pc.NextValue(); } catch { }
        }
        return Math.Clamp(sum, 0, 100);
    }

    private static double? ReadThermalZoneCelsius()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                {
                    double tenthsKelvin = Convert.ToDouble(obj["CurrentTemperature"]);
                    double c = (tenthsKelvin / 10.0) - 273.15;
                    if (c is > 15 and < 115) return Math.Round(c);
                }
            }
        }
        catch { }
        return null;
    }

    private static (long Rx, long Tx) ReadTotalNetworkBytes()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
        }
        catch { }
        return (rx, tx);
    }

    private static void PushHistory(Queue<float> q, float value)
    {
        q.Enqueue(value);
        while (q.Count > HistoryCapacity) q.Dequeue();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        foreach (var pc in _gpuCounters)
        {
            try { pc.Dispose(); } catch { }
        }
        _gpuCounters.Clear();
    }
}
