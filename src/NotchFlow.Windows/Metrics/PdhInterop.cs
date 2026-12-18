using System.Runtime.InteropServices;

namespace NotchFlow.Windows.Metrics;

[StructLayout(LayoutKind.Sequential)]
internal struct PDH_FMT_COUNTERVALUE
{
    public uint CStatus;
    public double DoubleValue; // union with long/large values; we always request PDH_FMT_DOUBLE
}

[StructLayout(LayoutKind.Sequential)]
internal struct PDH_FMT_COUNTERVALUE_ITEM
{
    public nint szName;
    public PDH_FMT_COUNTERVALUE FmtValue;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MEMORYSTATUSEX
{
    public uint dwLength;
    public uint dwMemoryLoad;
    public ulong ullTotalPhys;
    public ulong ullAvailPhys;
    public ulong ullTotalPageFile;
    public ulong ullAvailPageFile;
    public ulong ullTotalVirtual;
    public ulong ullAvailVirtual;
    public ulong ullAvailExtendedVirtual;
}

internal static partial class Pdh
{
    public const uint PDH_FMT_DOUBLE = 0x00000200;
    public const uint PDH_FMT_NOCAP100 = 0x00008000;
    public const uint PDH_MORE_DATA = 0x800007D2;
    public const uint PDH_CSTATUS_VALID_DATA = 0;
    public const uint PDH_CSTATUS_NEW_DATA = 1;

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PdhAddEnglishCounter(nint query, string fullCounterPath, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    public static partial uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint itemBuffer);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhCloseQuery(nint query);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}

/// <summary>A PDH query with named counters. Values that fail to read come back as null, never as zero.</summary>
internal sealed class PdhQuery : IDisposable
{
    private readonly nint _query;
    private readonly Dictionary<string, nint> _counters = [];

    public PdhQuery()
    {
        if (Pdh.PdhOpenQuery(null, 0, out _query) != 0)
        {
            _query = 0;
        }
    }

    public bool IsOpen => _query != 0;

    /// <summary>Adds a counter by its English path. Returns false if the counter does not exist on this machine.</summary>
    public bool Add(string key, string path)
    {
        if (_query == 0)
        {
            return false;
        }
        if (Pdh.PdhAddEnglishCounter(_query, path, 0, out var counter) != 0)
        {
            return false;
        }
        _counters[key] = counter;
        return true;
    }

    public bool Has(string key) => _counters.ContainsKey(key);

    public bool Collect() => _query != 0 && Pdh.PdhCollectQueryData(_query) == 0;

    public double? Value(string key)
    {
        if (!_counters.TryGetValue(key, out var c))
        {
            return null;
        }
        if (Pdh.PdhGetFormattedCounterValue(c, Pdh.PDH_FMT_DOUBLE | Pdh.PDH_FMT_NOCAP100, out _, out var v) != 0)
        {
            return null;
        }
        return v.CStatus is Pdh.PDH_CSTATUS_VALID_DATA or Pdh.PDH_CSTATUS_NEW_DATA && !double.IsNaN(v.DoubleValue) ? v.DoubleValue : null;
    }

    /// <summary>All instances of a wildcard counter, e.g. "\Processor Information(*)\% Processor Utility".</summary>
    public unsafe IReadOnlyList<(string Instance, double Value)> Values(string key)
    {
        if (!_counters.TryGetValue(key, out var c))
        {
            return [];
        }
        uint size = 0;
        var status = Pdh.PdhGetFormattedCounterArray(c, Pdh.PDH_FMT_DOUBLE | Pdh.PDH_FMT_NOCAP100, ref size, out var count, 0);
        if (status != Pdh.PDH_MORE_DATA || size == 0)
        {
            return [];
        }
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (Pdh.PdhGetFormattedCounterArray(c, Pdh.PDH_FMT_DOUBLE | Pdh.PDH_FMT_NOCAP100, ref size, out count, buffer) != 0)
            {
                return [];
            }
            var items = (PDH_FMT_COUNTERVALUE_ITEM*)buffer;
            var result = new List<(string, double)>((int)count);
            for (var i = 0; i < count; i++)
            {
                var item = items[i];
                if (item.FmtValue.CStatus is Pdh.PDH_CSTATUS_VALID_DATA or Pdh.PDH_CSTATUS_NEW_DATA)
                {
                    result.Add((Marshal.PtrToStringUni(item.szName) ?? "", item.FmtValue.DoubleValue));
                }
            }
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            _ = Pdh.PdhCloseQuery(_query);
        }
    }
}
