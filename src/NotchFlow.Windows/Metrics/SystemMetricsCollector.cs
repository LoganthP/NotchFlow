using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using NotchFlow.Core.Metrics;

namespace NotchFlow.Windows.Metrics;

/// <summary>
/// Reads system performance from supported Windows sources:
/// <list type="bullet">
/// <item>CPU, disk and GPU: Performance Data Helper counters (the data behind Task Manager and perfmon).</item>
/// <item>Memory: <c>GlobalMemoryStatusEx</c> (physical, and commit charge = page-file total − available).</item>
/// <item>Network: interface byte counters; throughput = counter difference ÷ elapsed time.</item>
/// <item>Drives: <see cref="DriveInfo"/>. Processor name: registry. GPU name: WMI, read once.</item>
/// </list>
/// Not thread-safe: the polling source calls it from one fetch at a time.
/// </summary>
public sealed class SystemMetricsCollector : ISystemMetricsCollector, IDisposable
{
    private readonly PdhQuery _pdh = new();
    private readonly Func<string?> _preferredInterface;
    private readonly Func<IReadOnlyCollection<string>> _drives;
    private readonly string? _cpuModel;
    private readonly double? _cpuMhz;
    private readonly Lazy<string?> _gpuName = new(ReadGpuName);
    private readonly bool _hasGpuCounters;
    private readonly string _cpuKey;
    private (string Id, long Rx, long Tx, long Time)? _lastNet;
    private (string Id, long Rx, long Tx)? _netBaseline;
    private DateTime _drivesReadAt;
    private IReadOnlyList<DriveSnapshot> _drivesCache = [];

    public SystemMetricsCollector(Func<string?>? preferredInterface = null, Func<IReadOnlyCollection<string>>? drives = null)
    {
        _preferredInterface = preferredInterface ?? (() => null);
        _drives = drives ?? (() => []);

        // "% Processor Utility" matches Task Manager on Windows 10+; fall back to "% Processor Time" on older builds.
        _cpuKey = _pdh.Add("cpuTotal", @"\Processor Information(_Total)\% Processor Utility") ? "Utility" : "Time";
        if (_cpuKey == "Time")
        {
            _pdh.Add("cpuTotal", @"\Processor Information(_Total)\% Processor Time");
        }
        _pdh.Add("cpuCores", $@"\Processor Information(*)\% Processor {_cpuKey}");
        _pdh.Add("diskRead", @"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
        _pdh.Add("diskWrite", @"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        _pdh.Add("diskIdle", @"\PhysicalDisk(_Total)\% Idle Time");
        _pdh.Add("processes", @"\System\Processes");
        _hasGpuCounters = _pdh.Add("gpuEngine", @"\GPU Engine(*)\Utilization Percentage");
        _pdh.Add("gpuDedicated", @"\GPU Adapter Memory(*)\Dedicated Usage");
        _pdh.Add("gpuShared", @"\GPU Adapter Memory(*)\Shared Usage");
        _pdh.Collect(); // rate counters need a first sample

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            _cpuModel = (key?.GetValue("ProcessorNameString") as string)?.Trim();
            _cpuMhz = key?.GetValue("~MHz") is int mhz ? mhz : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }
    }

    public SystemSnapshot Sample()
    {
        var now = DateTimeOffset.UtcNow;
        _pdh.Collect();
        return new SystemSnapshot(now, ReadCpu(), ReadMemory(), ReadGpu(), ReadDisk(), ReadNetwork(),
            TimeSpan.FromMilliseconds(Environment.TickCount64), _pdh.Value("processes") is { } p ? (int)p : null);
    }

    public void Dispose() => _pdh.Dispose();

    private CpuSnapshot ReadCpu()
    {
        var total = _pdh.Value("cpuTotal");
        // Instances look like "0,3" (group,core); skip "_Total" and "0,_Total".
        var cores = _pdh.Values("cpuCores")
            .Where(v => !v.Instance.Contains("_Total", StringComparison.OrdinalIgnoreCase))
            .Select(v => (Key: CoreOrder(v.Instance), v.Value))
            .OrderBy(v => v.Key)
            .Select(v => Math.Clamp(v.Value, 0, 100))
            .ToList();
        return new CpuSnapshot(total is { } t ? Math.Clamp(t, 0, 100) : null, cores, _cpuModel, _cpuMhz, Environment.ProcessorCount);
    }

    private static (int, int) CoreOrder(string instance)
    {
        var parts = instance.Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) ? (g, c) : (int.MaxValue, 0);
    }

    private static MemorySnapshot ReadMemory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!Pdh.GlobalMemoryStatusEx(ref m))
        {
            return new MemorySnapshot(0, 0, null, null);
        }
        // ullTotalPageFile is the commit limit; committed = limit − available commit.
        var committed = m.ullTotalPageFile >= m.ullAvailPageFile ? m.ullTotalPageFile - m.ullAvailPageFile : (ulong?)null;
        return new MemorySnapshot(m.ullTotalPhys, m.ullAvailPhys, committed, m.ullTotalPageFile);
    }

    private GpuSnapshot ReadGpu()
    {
        if (!_hasGpuCounters)
        {
            return GpuSnapshot.Unavailable;
        }
        // Instances: "pid_1234_luid_0x..._phys_0_eng_3_engtype_3D". Like Task Manager: sum per engine type, report the busiest.
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (instance, value) in _pdh.Values("gpuEngine"))
        {
            var idx = instance.LastIndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
            var type = idx >= 0 ? instance[(idx + 8)..] : "Other";
            engines[type] = engines.GetValueOrDefault(type) + value;
        }
        foreach (var k in engines.Keys.ToList())
        {
            engines[k] = Math.Clamp(engines[k], 0, 100);
        }
        double? util = engines.Count > 0 ? engines.Values.Max() : null;
        ulong? Sum(string key)
        {
            var values = _pdh.Values(key);
            return values.Count == 0 ? null : (ulong)values.Sum(v => Math.Max(0, v.Value));
        }
        return new GpuSnapshot(util is not null, _gpuName.Value, util, engines, Sum("gpuDedicated"), Sum("gpuShared"));
    }

    private DiskSnapshot ReadDisk()
    {
        var idle = _pdh.Value("diskIdle");
        if (DateTime.UtcNow - _drivesReadAt > TimeSpan.FromSeconds(15))
        {
            _drivesReadAt = DateTime.UtcNow; // capacity changes slowly; avoid touching drives every second
            var selected = _drives();
            var list = new List<DriveSnapshot>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable))
                    {
                        continue;
                    }
                    var letter = d.Name.TrimEnd('\\');
                    if (selected.Count > 0 && !selected.Contains(letter, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    list.Add(new DriveSnapshot(letter, string.IsNullOrEmpty(d.VolumeLabel) ? null : d.VolumeLabel, d.DriveFormat,
                        (ulong)d.TotalSize, (ulong)d.TotalFreeSpace));
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            _drivesCache = list;
        }
        return new DiskSnapshot(_drivesCache, _pdh.Value("diskRead"), _pdh.Value("diskWrite"), idle is { } i ? Math.Clamp(100 - i, 0, 100) : null);
    }

    private NetworkSnapshot ReadNetwork()
    {
        NetworkInterface? nic;
        try
        {
            var preferred = _preferredInterface();
            var candidates = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    && !n.Description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                    && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                .ToList();
            nic = candidates.FirstOrDefault(n => preferred is not null && (n.Name == preferred || n.Id == preferred))
                ?? candidates.Where(n => n.GetIPProperties().GatewayAddresses.Count > 0).OrderByDescending(SafeBytes).FirstOrDefault()
                ?? candidates.FirstOrDefault();
        }
        catch (NetworkInformationException)
        {
            nic = null;
        }

        if (nic is null)
        {
            _lastNet = null;
            return new NetworkSnapshot(null, null, false, 0, 0, 0, 0);
        }

        var stats = nic.GetIPStatistics();
        long rx = stats.BytesReceived, tx = stats.BytesSent, t = Stopwatch.GetTimestamp();
        double down = 0, up = 0;
        if (_lastNet is { } last && last.Id == nic.Id)
        {
            var seconds = Stopwatch.GetElapsedTime(last.Time, t).TotalSeconds;
            if (seconds > 0 && rx >= last.Rx && tx >= last.Tx)
            {
                down = (rx - last.Rx) / seconds;
                up = (tx - last.Tx) / seconds;
            }
        }
        _lastNet = (nic.Id, rx, tx, t);
        if (_netBaseline is not { } b || b.Id != nic.Id)
        {
            _netBaseline = (nic.Id, rx, tx);
            b = _netBaseline.Value;
        }
        return new NetworkSnapshot(nic.Name, nic.NetworkInterfaceType.ToString(), true, down, up,
            (ulong)Math.Max(0, rx - b.Rx), (ulong)Math.Max(0, tx - b.Tx));
    }

    private static long SafeBytes(NetworkInterface n)
    {
        try
        {
            return n.GetIPStatistics().BytesReceived;
        }
        catch (NetworkInformationException)
        {
            return 0;
        }
    }

    private static string? ReadGpuName()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
            using var results = searcher.Get();
            string? best = null;
            ulong bestRam = 0;
            foreach (ManagementObject mo in results)
            {
                using (mo)
                {
                    var name = mo["Name"] as string;
                    var ram = mo["AdapterRAM"] is uint r ? r : 0u;
                    if (name is null || name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (best is null || ram > bestRam)
                    {
                        best = name;
                        bestRam = ram;
                    }
                }
            }
            return best;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
