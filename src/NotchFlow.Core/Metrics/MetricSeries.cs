using System.Globalization;

namespace NotchFlow.Core.Metrics;

/// <summary>Fixed-capacity ring buffer. Oldest values are overwritten; memory never grows.</summary>
public sealed class RingBuffer<T>
{
    private readonly T[] _items;
    private int _start;

    public RingBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _items = new T[capacity];
    }

    public int Capacity => _items.Length;
    public int Count { get; private set; }

    public void Add(T item)
    {
        if (Count < _items.Length)
        {
            _items[(_start + Count) % _items.Length] = item;
            Count++;
        }
        else
        {
            _items[_start] = item;
            _start = (_start + 1) % _items.Length;
        }
    }

    public T this[int index] => index < 0 || index >= Count
        ? throw new ArgumentOutOfRangeException(nameof(index))
        : _items[(_start + index) % _items.Length];

    public void Clear()
    {
        _start = 0;
        Count = 0;
        Array.Clear(_items);
    }

    /// <summary>Oldest first.</summary>
    public T[] ToArray()
    {
        var result = new T[Count];
        for (var i = 0; i < Count; i++)
        {
            result[i] = this[i];
        }
        return result;
    }
}

public readonly record struct MetricPoint(DateTimeOffset Time, double? Value);

/// <summary>History of one metric. Null values mark samples where the reading was unavailable (drawn as gaps).</summary>
public sealed class MetricSeries(int capacity)
{
    private readonly RingBuffer<MetricPoint> _points = new(capacity);
    private readonly Lock _gate = new();

    public int Capacity => _points.Capacity;

    public void Add(DateTimeOffset time, double? value)
    {
        lock (_gate)
        {
            _points.Add(new MetricPoint(time, value is { } v && (double.IsNaN(v) || double.IsInfinity(v)) ? null : value));
        }
    }

    public MetricPoint[] Snapshot()
    {
        lock (_gate)
        {
            return _points.ToArray();
        }
    }

    public double? Latest
    {
        get
        {
            lock (_gate)
            {
                return _points.Count == 0 ? null : _points[_points.Count - 1].Value;
            }
        }
    }
}

public enum ScaleKind
{
    /// <summary>Always 0–100: a 3% blip stays a 3% blip.</summary>
    Percent,
    /// <summary>0 to a rounded maximum of the visible data, never below a floor, so idle noise isn't blown up to full height.</summary>
    Throughput,
}

public static class ChartScale
{
    /// <summary>Smallest full-scale value for throughput charts (64 KB/s).</summary>
    public const double ThroughputFloor = 64 * 1024;

    public static double MaxFor(ScaleKind kind, IEnumerable<double?> values)
    {
        if (kind == ScaleKind.Percent)
        {
            return 100;
        }
        var max = values.Where(v => v is not null).Select(v => v!.Value).DefaultIfEmpty(0).Max();
        return NiceCeiling(Math.Max(max, ThroughputFloor));
    }

    /// <summary>Rounds up to 1, 2 or 5 × 10ⁿ.</summary>
    public static double NiceCeiling(double value)
    {
        if (value <= 0)
        {
            return 1;
        }
        var exponent = Math.Floor(Math.Log10(value));
        var magnitude = Math.Pow(10, exponent);
        var fraction = value / magnitude;
        var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
        return nice * magnitude;
    }

    /// <summary>Maps a value to 0..1 for drawing, clamped.</summary>
    public static double Normalize(double value, double max) => max <= 0 ? 0 : Math.Clamp(value / max, 0, 1);
}

public enum MetricLevel
{
    Normal,
    Warning,
    Critical,
}

public static class MetricFormat
{
    private static readonly string[] ByteUnits = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(double bytes, int decimals = 1)
    {
        var i = 0;
        while (bytes >= 1024 && i < ByteUnits.Length - 1)
        {
            bytes /= 1024;
            i++;
        }
        return (i == 0 ? bytes.ToString("0", CultureInfo.CurrentCulture) : bytes.ToString("F" + decimals, CultureInfo.CurrentCulture)) + " " + ByteUnits[i];
    }

    public static string Rate(double bytesPerSecond, Widgets.ThroughputUnit unit)
    {
        if (unit == Widgets.ThroughputUnit.BitsPerSecond)
        {
            var bits = bytesPerSecond * 8;
            return bits >= 1_000_000_000 ? $"{(bits / 1e9).ToString("F1", CultureInfo.CurrentCulture)} Gbps"
                : bits >= 1_000_000 ? $"{(bits / 1e6).ToString("F1", CultureInfo.CurrentCulture)} Mbps"
                : $"{(bits / 1e3).ToString("F0", CultureInfo.CurrentCulture)} Kbps";
        }
        return Bytes(bytesPerSecond) + "/s";
    }

    public static string Percent(double? value) => value is { } v ? v.ToString("0", CultureInfo.CurrentCulture) + "%" : "—";

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m {t.Seconds}s";

    public static MetricLevel Level(double? percent, double warning, double critical) =>
        percent is not { } p ? MetricLevel.Normal : p >= critical ? MetricLevel.Critical : p >= warning ? MetricLevel.Warning : MetricLevel.Normal;
}
