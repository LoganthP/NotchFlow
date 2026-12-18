namespace NotchFlow.Core.Metrics;

// Snapshots of real operating-system measurements. Anything a collector could not read is null,
// so the UI can show "unavailable" instead of a made-up number.

public sealed record CpuSnapshot(
    double? TotalPercent,
    IReadOnlyList<double> PerCorePercent,
    string? Model,
    double? BaseMhz,
    int LogicalProcessors);

public sealed record MemorySnapshot(
    ulong TotalBytes,
    ulong AvailableBytes,
    ulong? CommittedBytes,
    ulong? CommitLimitBytes)
{
    public ulong UsedBytes => TotalBytes > AvailableBytes ? TotalBytes - AvailableBytes : 0;
    public double Percent => TotalBytes == 0 ? 0 : UsedBytes * 100.0 / TotalBytes;
}

public sealed record GpuSnapshot(
    bool Available,
    string? Name,
    double? UtilizationPercent,
    IReadOnlyDictionary<string, double> EnginePercent,
    ulong? DedicatedUsedBytes,
    ulong? SharedUsedBytes)
{
    public static GpuSnapshot Unavailable { get; } = new(false, null, null, new Dictionary<string, double>(), null, null);
}

public sealed record DriveSnapshot(string Name, string? Label, string? Format, ulong TotalBytes, ulong FreeBytes)
{
    public ulong UsedBytes => TotalBytes > FreeBytes ? TotalBytes - FreeBytes : 0;
    public double Percent => TotalBytes == 0 ? 0 : UsedBytes * 100.0 / TotalBytes;
}

public sealed record DiskSnapshot(
    IReadOnlyList<DriveSnapshot> Drives,
    double? ReadBytesPerSecond,
    double? WriteBytesPerSecond,
    double? ActivePercent);

public sealed record NetworkSnapshot(
    string? InterfaceName,
    string? InterfaceKind,
    bool Connected,
    double DownBytesPerSecond,
    double UpBytesPerSecond,
    ulong SessionDownBytes,
    ulong SessionUpBytes);

public sealed record PowerSnapshot(int? BatteryPercent, bool? Charging, string? PowerMode);

public sealed record SystemSnapshot(
    DateTimeOffset Timestamp,
    CpuSnapshot Cpu,
    MemorySnapshot Memory,
    GpuSnapshot Gpu,
    DiskSnapshot Disk,
    NetworkSnapshot Network,
    TimeSpan Uptime,
    int? ProcessCount)
{
    /// <summary>Temperatures and fan speeds need vendor drivers; Windows exposes no general, supported API.</summary>
    public const string SensorsUnavailableReason = "Windows does not expose CPU/GPU temperatures or fan speeds through a supported API without vendor drivers.";
}

/// <summary>One process as read from the OS. CPU time is cumulative; usage is derived from differences.</summary>
public sealed record ProcessSample(
    int Pid,
    string Name,
    string? ExecutablePath,
    TimeSpan? CpuTime,
    long PrivateBytes,
    long WorkingSetBytes,
    DateTime? StartTime,
    bool HasMainWindow);

public interface ISystemMetricsCollector
{
    /// <summary>Reads current values. Called on a background thread at the coordinator's interval.</summary>
    SystemSnapshot Sample();
}

public interface IProcessSampler
{
    IReadOnlyList<ProcessSample> Sample();
}
