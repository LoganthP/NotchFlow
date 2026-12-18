using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Shared shape for metric widgets: a headline number, a chart in the chosen style, and detail rows.
/// When the sampler has not produced data for a while, the widget says it is stale instead of freezing a number.
/// </summary>
public abstract partial class MetricWidget : WidgetView
{
    protected TextBlock Value { get; }
    protected TextBlock Sub { get; }
    protected TimeSeriesChart Chart { get; } = new();
    protected RingGauge Ring { get; } = new() { Width = 56, Height = 56, Thickness = 5 };
    protected MeterBar Meter { get; } = new();
    protected StackPanel Details { get; } = new() { Spacing = 4 };
    protected TextBlock Stale { get; }
    protected GraphStyle StyleChoice { get; }
    private readonly MiniHistogram _bars = new();
    private readonly StackPanel _segments = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly TimeSeriesChart _split = new() { ValueScale = ScaleKind.Throughput };
    private DateTimeOffset? _lastRefresh;

    protected MetricWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        var o = Opt;
        StyleChoice = Config.Appearance.Graph == GraphStyle.Default ? Config.Layout switch
        {
            WidgetLayoutStyle.Metric or WidgetLayoutStyle.IconAndText => GraphStyle.Number,
            WidgetLayoutStyle.Progress => GraphStyle.Bar,
            WidgetLayoutStyle.Detailed => GraphStyle.Detailed,
            WidgetLayoutStyle.Graph => GraphStyle.Line,
            _ => DefaultGraph,
        } : Config.Appearance.Graph;
        Value = Ui.Text("—", IsCompact ? Fs(11) : Fs(IsLargeCard ? 30 : 22), P.Text, FontWeights.SemiBold, tabular: true);
        Sub = Ui.Text("", Fs(12), P.TextSecondary, tabular: true);
        Stale = Ui.Text("", Fs(11), P.Warning);
        Chart.Height = Config.Appearance.ChartHeight ?? (IsLargeCard ? 96 : 34);
        if (d.Id == WidgetCatalog.Network && StyleChoice is GraphStyle.Ring or GraphStyle.Bar or GraphStyle.Segmented)
            StyleChoice = GraphStyle.Sparkline;
        Chart.Thickness = Config.Appearance.LineThickness ?? o.GraphLineThickness;
        if (Config.Appearance.FontFamily is { Length: > 0 } font) Value.FontFamily = new FontFamily(font);
        Value.FontWeight = Weight(FontWeights.SemiBold);
        Chart.FillOpacity = Config.Appearance.FillOpacity ?? o.GraphFillOpacity;
        Chart.ShowGrid = Config.Appearance.ShowGrid || (o.GraphGrid && IsLargeCard);
        Chart.Filled = StyleChoice is not (GraphStyle.Sparkline or GraphStyle.Line);
        Chart.Window = TimeSpan.FromSeconds(Config.Appearance.HistorySeconds ?? (IsLargeCard ? o.HistorySeconds : Math.Min(60, o.HistorySeconds)));
        Chart.SetColor(AccentBrush, SecondaryBrush);
        Ring.SetColor(AccentBrush);
        Meter.SetColor(AccentBrush);

        if (IsCompact)
        {
            var spark = new TimeSeriesChart { Width = 34, Height = 14, Filled = false, Thickness = 1.2, Window = TimeSpan.FromSeconds(30) };
            spark.SetColor(AccentBrush, SecondaryBrush);
            CompactSpark = spark;
            Content = Ui.Row(4, Ui.Icon(d.Glyph, 11, AccentBrush), Value, spark);
            return;
        }

        _bars.Height = Chart.Height;
        _bars.SetColor(AccentBrush);
        if (StyleChoice == GraphStyle.Segmented)
        {
            for (var i = 0; i < 20; i++)
                _segments.Children.Add(new Border { Width = 9, Height = 14, CornerRadius = new CornerRadius(2) });
        }
        _split.Height = Chart.Height;
        _split.Window = Chart.Window;
        _split.SetColor(P.Secondary);
        _split.Thickness = Chart.Thickness;
        _split.FillOpacity = Chart.FillOpacity;
        _split.ShowGrid = Chart.ShowGrid;
        UIElement graph = StyleChoice switch
        {
            GraphStyle.Ring => Ring,
            GraphStyle.Bar => Meter,
            GraphStyle.Segmented => new Viewbox { Child = _segments, MaxHeight = 24 },
            GraphStyle.VerticalBars => _bars,
            GraphStyle.SplitThroughput => Ui.Column(4, Ui.Caption(d.Id == WidgetCatalog.Network ? "Download" : "Read", P), Chart,
                Ui.Caption(d.Id == WidgetCatalog.Network ? "Upload" : "Write", P), _split),
            GraphStyle.Number => new Border(),
            _ => Chart,
        };
        var headline = StyleChoice == GraphStyle.Ring
            ? (UIElement)Ui.Row(Ui.S4, Ring, Ui.Column(2, Value, Sub))
            : Ui.Column(2, Value, Sub);
        var body = Ui.Column(Ui.S2, IsExpanded && Ctx.Preview ? Stale : Header(Stale), headline);
        if (StyleChoice is not (GraphStyle.Ring or GraphStyle.Number))
        {
            body.Children.Add(graph);
        }
        if (IsLargeCard || Mode == WidgetPresentation.Expanded || StyleChoice == GraphStyle.Detailed)
        {
            body.Children.Add(Details);
        }
        Content = body;
    }

    protected TimeSeriesChart? CompactSpark { get; }
    protected MonitoringOptions Opt => Ctx.Settings.Widgets.Monitoring;
    protected virtual GraphStyle DefaultGraph => GraphStyle.Area;
    protected virtual Brush? SecondaryBrush => null;
    protected SystemSnapshot? Snap => Ctx.S.Live.System.Latest;

    protected override IEnumerable<IDisposable> Subscribe() => Ctx.Simulated ? [] : Watch(Ctx.S.Live.System);

    private static SystemSnapshot Sample()
    {
        const ulong gb = 1024UL * 1024 * 1024;
        return new(DateTimeOffset.UtcNow, new(92, [89, 95, 87, 97], "Sample processor", 3200, 4),
            new(16 * gb, 6 * gb, 12 * gb, 24 * gb), new(true, "Sample graphics", 42, new Dictionary<string, double> { ["3D"] = 42 }, 3 * gb, gb),
            new([new("C:", "Sample", "NTFS", 512 * gb, 186 * gb)], 3200000, 840000, 28),
            new("Sample connection", "Wi-Fi", true, 2300000, 650000, gb, gb / 4), TimeSpan.FromHours(2), 120);
    }

    private MetricSeries SampleSeries(bool second)
    {
        var data = new MetricSeries(60);
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 60; i++)
        {
            var value = 46 + 20 * Math.Sin(i / 3.1) + 14 * Math.Sin(i * 1.4) + (i > 52 ? 17 : 0);
            var unit = Descriptor.Id is WidgetCatalog.Network or WidgetCatalog.Storage ? 42000 : 1;
            data.Add(now - Chart.Window * ((59 - i) / 60d), unit * (second ? 9 + Math.Abs(Math.Cos(i / 2.4)) * 22 : value));
        }
        return data;
    }

    public sealed override void Refresh()
    {
        if (Ctx.Simulated)
        {
            Update(Sample());
            return;
        }
        var src = Ctx.S.Live.System;
        var stale = src.Health == Core.Metrics.SourceHealth.Unavailable || src.IsStale(TimeSpan.FromSeconds(Math.Max(5, Opt.BackgroundIntervalSeconds * 3)));
        Stale.Text = src.Latest is null ? string.Empty : stale ? "Stale" : string.Empty;
        Value.Opacity = stale ? 0.55 : 1;
        if (src.Latest is null)
        {
            Value.Text = "—";
            Sub.Text = src.Health == Core.Metrics.SourceHealth.Unavailable ? "Monitoring unavailable: " + src.LastError : "Collecting…";
            return;
        }
        if (_lastRefresh is { } last && Config.Appearance.RefreshSeconds is { } interval &&
            src.Latest.Timestamp >= last && (src.Latest.Timestamp - last).TotalSeconds + 0.05 < interval) return;
        _lastRefresh = src.Latest.Timestamp;
        Update(src.Latest);
    }

    protected abstract void Update(SystemSnapshot s);

    protected void SetSeries(MetricSeries series, MetricSeries? second = null)
    {
        if (Ctx.Simulated)
        {
            series = SampleSeries(false);
            if (second != null) second = SampleSeries(true);
        }
        if (IsCompact)
        {
            CompactSpark?.SetData(series.Snapshot(), second?.Snapshot());
            return;
        }
        if (StyleChoice is GraphStyle.Number or GraphStyle.Segmented or GraphStyle.Bar or GraphStyle.Ring) return;
        if (StyleChoice == GraphStyle.VerticalBars)
        {
            var values = series.Snapshot().Where(x => x.Time >= DateTimeOffset.UtcNow - Chart.Window && x.Value.HasValue)
                .TakeLast(28).Select(x => x.Value!.Value).ToArray();
            var max = second == null ? 100 : Math.Max(1, values.DefaultIfEmpty().Max());
            _bars.SetValues(values.Select(v => v * 100 / max).ToArray());
            return;
        }
        if (StyleChoice == GraphStyle.SplitThroughput && second != null)
        {
            _split.SetData(second.Snapshot());
            second = null;
        }
        Chart.ValueScale = second is null && Descriptor.Id is WidgetCatalog.Cpu or WidgetCatalog.Memory or WidgetCatalog.Gpu ? ScaleKind.Percent : ScaleKind.Throughput;
        Chart.SetData(series.Snapshot(), second?.Snapshot());
    }

    protected string Percentage(double? value) => value is { } n
        ? n.ToString("F" + Config.Appearance.Precision, CultureInfo.CurrentCulture) + "%" : "—";

    protected void SetLevel(double? percent)
    {
        var level = MetricFormat.Level(percent, Config.Appearance.WarningPercent ?? Opt.WarningPercent, Config.Appearance.CriticalPercent ?? Opt.CriticalPercent);
        var brush = level switch
        {
            MetricLevel.Warning when Config.Appearance.WarningColor is { } warning => UiPalette.Hex(warning),
            MetricLevel.Critical when Config.Appearance.CriticalColor is { } critical => UiPalette.Hex(critical),
            _ => P.LevelBrush(level, AccentBrush),
        };
        Value.Foreground = level == MetricLevel.Normal ? P.Text : brush;
        Chart.SetColor(brush, SecondaryBrush);
        _bars.SetColor(brush);
        for (var i = 0; i < _segments.Children.Count; i++)
            ((Border)_segments.Children[i]).Background = percent > i * 5 ? brush : P.Interactive;
        Ring.SetColor(brush);
        Meter.SetColor(brush);
        Ring.SetValue(percent);
        Meter.SetValue(percent);
        // Never colour-only: the level is also stated in words when it is not normal.
        if (level != MetricLevel.Normal && !IsCompact)
        {
            Sub.Text = (level == MetricLevel.Critical ? "Critical · " : "High · ") + Sub.Text;
        }
    }

    protected void Row(string label, string value)
    {
        Details.Children.Add(Ui.Grid2(Ui.Text(label, Fs(12), P.TextSecondary), Ui.Text(value, Fs(12), P.Text, tabular: true)));
    }
}

public sealed partial class CpuWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : MetricWidget(ctx, d, mode)
{
    private readonly MiniHistogram _cores = new() { Height = 36 };
    private bool _coresAdded;

    protected override void Update(SystemSnapshot s)
    {
        var c = s.Cpu;
        Value.Text = Percentage(c.TotalPercent);
        Sub.Text = $"{c.LogicalProcessors} logical processors";
        SetLevel(c.TotalPercent);
        SetSeries(Ctx.S.Live.Cpu);
        if (IsCompact)
        {
            return;
        }
        Details.Children.Clear();
        if (!_coresAdded && (IsLargeCard || IsExpanded))
        {
            _cores.SetColor(AccentBrush);
            _coresAdded = true;
        }
        if (IsLargeCard || IsExpanded)
        {
            Details.Children.Add(Ui.Caption("Per core", P));
            _cores.SetValues(c.PerCorePercent);
            Details.Children.Add(_cores);
        }
        Row("Processor", c.Model ?? "Unknown");
        if (c.BaseMhz is { } mhz)
        {
            Row("Base speed", (mhz / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " GHz");
        }
        if (s.ProcessCount is { } pc)
        {
            Row("Processes", pc.ToString(CultureInfo.CurrentCulture));
        }
        Row("Uptime", MetricFormat.Duration(s.Uptime));
        if (!Ctx.Simulated && Ctx.S.Live.Processes.Latest is { } p)
        {
            Details.Children.Add(Ui.Caption("Top apps by CPU", P));
            foreach (var g in p.Groups.OrderByDescending(x => x.CpuPercent).Take(3))
            {
                Row(g.Name, g.CpuPercent.ToString("0.0", CultureInfo.CurrentCulture) + "%");
            }
        }
        Details.Children.Add(Ui.Text("Temperature: " + SystemSnapshot.SensorsUnavailableReason, Fs(11), P.TextSecondary, wrap: true, maxLines: 3));
    }

    protected override IEnumerable<IDisposable> Subscribe()
    {
        foreach (var s in base.Subscribe())
        {
            yield return s;
        }
        if (!Ctx.Simulated && (IsLargeCard || IsExpanded))
        {
            yield return Ctx.S.Live.Processes.Request(Core.Metrics.SamplingDemand.Visible);
        }
    }
}

public sealed partial class MemoryWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : MetricWidget(ctx, d, mode)
{
    protected override void Update(SystemSnapshot s)
    {
        var m = s.Memory;
        Value.Text = Percentage(m.Percent);
        Sub.Text = $"{MetricFormat.Bytes(m.UsedBytes)} of {MetricFormat.Bytes(m.TotalBytes)}";
        SetLevel(m.Percent);
        SetSeries(Ctx.S.Live.Memory);
        if (IsCompact)
        {
            return;
        }
        Details.Children.Clear();
        Row("Available", MetricFormat.Bytes(m.AvailableBytes));
        if (m.CommittedBytes is { } c && m.CommitLimitBytes is { } l)
        {
            Row("Committed", $"{MetricFormat.Bytes(c)} / {MetricFormat.Bytes(l)}");
        }
        if (!Ctx.Simulated && Ctx.S.Live.Processes.Latest is { } p)
        {
            Details.Children.Add(Ui.Caption("Top apps by memory", P));
            foreach (var g in p.Groups.OrderByDescending(x => x.PrivateBytes).Take(3))
            {
                Row(g.Name, MetricFormat.Bytes(g.PrivateBytes));
            }
        }
    }

    protected override IEnumerable<IDisposable> Subscribe()
    {
        foreach (var s in base.Subscribe())
        {
            yield return s;
        }
        if (!Ctx.Simulated && (IsLargeCard || IsExpanded))
        {
            yield return Ctx.S.Live.Processes.Request(Core.Metrics.SamplingDemand.Visible);
        }
    }
}

public sealed partial class GpuWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : MetricWidget(ctx, d, mode)
{
    protected override void Update(SystemSnapshot s)
    {
        var g = s.Gpu;
        if (!g.Available)
        {
            Value.Text = "—";
            Sub.Text = "GPU counters are not available on this system";
            return;
        }
        Value.Text = Percentage(g.UtilizationPercent);
        Sub.Text = g.Name ?? "GPU";
        SetLevel(g.UtilizationPercent);
        SetSeries(Ctx.S.Live.Gpu);
        if (IsCompact)
        {
            return;
        }
        Details.Children.Clear();
        if (g.DedicatedUsedBytes is { } ded)
        {
            Row("Dedicated memory used", MetricFormat.Bytes(ded));
        }
        if (g.SharedUsedBytes is { } sh)
        {
            Row("Shared memory used", MetricFormat.Bytes(sh));
        }
        foreach (var (engine, pct) in g.EnginePercent.OrderByDescending(x => x.Value).Take(IsLargeCard ? 5 : 3))
        {
            Row(engine, pct.ToString("0", CultureInfo.CurrentCulture) + "%");
        }
        Details.Children.Add(Ui.Text("Temperature: not available without vendor drivers.", Fs(11), P.TextSecondary, wrap: true));
    }
}

public sealed partial class StorageWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : MetricWidget(ctx, d, mode)
{
    protected override GraphStyle DefaultGraph => GraphStyle.Sparkline;
    protected override Brush? SecondaryBrush => P.Secondary;

    protected override void Update(SystemSnapshot s)
    {
        var disk = s.Disk;
        var unit = ThroughputUnit.BytesPerSecond;
        Value.Text = disk.ActivePercent is { } a ? Percentage(a) : "—";
        Sub.Text = $"Read {Rate(disk.ReadBytesPerSecond, unit)} · Write {Rate(disk.WriteBytesPerSecond, unit)}";
        SetLevel(disk.ActivePercent);
        SetSeries(Ctx.S.Live.DiskRead, Ctx.S.Live.DiskWrite);
        if (IsCompact)
        {
            return;
        }
        Details.Children.Clear();
        var filter = Opt.Drives;
        foreach (var drive in disk.Drives.Where(x => filter.Count == 0 || filter.Contains(x.Name, StringComparer.OrdinalIgnoreCase)))
        {
            var meter = new MeterBar();
            var level = MetricFormat.Level(drive.Percent, 85, 95);
            meter.SetColor(P.LevelBrush(level, AccentBrush));
            meter.SetValue(drive.Percent);
            var label = drive.Label is { Length: > 0 } l ? $"{drive.Name} ({l})" : drive.Name;
            Details.Children.Add(Ui.Column(2,
                Ui.Grid2(Ui.Text(label, Fs(12), P.Text), Ui.Text($"{MetricFormat.Bytes(drive.FreeBytes)} free of {MetricFormat.Bytes(drive.TotalBytes)}", Fs(12), P.TextSecondary, tabular: true)),
                meter));
        }
        if (StyleChoice is GraphStyle.Sparkline or GraphStyle.Line or GraphStyle.Area or GraphStyle.Detailed) Details.Children.Add(Ui.Caption("Solid line: read · dashed: write", P));
    }

    private static string Rate(double? v, ThroughputUnit unit) => v is { } x ? MetricFormat.Rate(x, unit) : "—";
}

public sealed partial class NetworkWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : MetricWidget(ctx, d, mode)
{
    protected override GraphStyle DefaultGraph => GraphStyle.Sparkline;
    protected override Brush? SecondaryBrush => P.Secondary;

    protected override void Update(SystemSnapshot s)
    {
        var n = s.Network;
        var unit = Opt.NetworkUnit;
        if (!n.Connected)
        {
            Value.Text = "Offline";
            Sub.Text = n.InterfaceName ?? "No active network interface";
            return;
        }
        Value.Text = "↓ " + MetricFormat.Rate(n.DownBytesPerSecond, unit);
        Sub.Text = "↑ " + MetricFormat.Rate(n.UpBytesPerSecond, unit);
        if (IsCompact)
        {
            Value.Text = MetricFormat.Rate(n.DownBytesPerSecond, unit);
        }
        SetSeries(Ctx.S.Live.NetDown, Ctx.S.Live.NetUp);
        if (IsCompact)
        {
            return;
        }
        Details.Children.Clear();
        Row("Interface", n.InterfaceName ?? "Unknown");
        if (n.InterfaceKind is { } k)
        {
            Row("Type", k);
        }
        Row("Downloaded this session", MetricFormat.Bytes(n.SessionDownBytes));
        Row("Uploaded this session", MetricFormat.Bytes(n.SessionUpBytes));
        if (StyleChoice is GraphStyle.Sparkline or GraphStyle.Line or GraphStyle.Area or GraphStyle.Detailed) Details.Children.Add(Ui.Caption("Solid line: download · dashed: upload", P));
    }
}
