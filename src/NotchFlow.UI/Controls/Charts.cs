using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Metrics;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace NotchFlow.UI.Controls;

/// <summary>
/// Lightweight time-series chart (sparkline or filled area). Draws only real samples, placed by timestamp over a
/// fixed window, so irregular sampling never stretches the graph. Missing samples break the line.
/// Percent charts always use 0–100; throughput uses a rounded maximum with a floor (see <see cref="ChartScale"/>).
/// Redraws only when <see cref="SetData"/> is called; nothing animates on its own.
/// </summary>
public sealed partial class TimeSeriesChart : Grid
{
    private readonly Path _area = new();
    private readonly Path _line = new() { StrokeLineJoin = PenLineJoin.Round };
    private readonly Path _grid = new() { StrokeThickness = 1, Opacity = 0.12 };
    private readonly Path _secondLine = new() { StrokeLineJoin = PenLineJoin.Round, StrokeDashArray = [2, 2] };
    private MetricPoint[] _points = [];
    private MetricPoint[]? _second;

    public TimeSeriesChart()
    {
        Children.Add(_grid);
        Children.Add(_area);
        Children.Add(_line);
        Children.Add(_secondLine);
        SizeChanged += (_, _) => Redraw();
        IsHitTestVisible = false;
    }

    public ScaleKind ValueScale { get; set; } = ScaleKind.Percent;
    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(120);
    public double Thickness { get; set; } = 1.5;
    public double FillOpacity { get; set; } = 0.18;
    public bool ShowGrid { get; set; }
    public bool Filled { get; set; } = true;
    /// <summary>When true, expands the X-axis across the real elapsed span (min 10s, max <see cref="Window"/>) so early samples fill the chart legibly.</summary>
    public bool FitAvailableSamples { get; set; }

    /// <summary>Largest value currently shown at full height, so labels can state the scale.</summary>
    public double CurrentMax { get; private set; } = 100;

    /// <summary>Actual seconds displayed across the chart width (never exaggerates collected data).</summary>
    public double DisplayedSeconds { get; private set; } = 120;

    public void SetColor(Brush brush, Brush? secondary = null)
    {
        _line.Stroke = brush;
        _area.Fill = brush;
        _grid.Stroke = brush;
        _secondLine.Stroke = secondary ?? brush;
    }

    public void SetData(MetricPoint[] points, MetricPoint[]? second = null)
    {
        _points = points;
        _second = second;
        Redraw();
    }

    private void Redraw()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 1 || h <= 1)
        {
            return;
        }

        _line.StrokeThickness = Thickness;
        _secondLine.StrokeThickness = Math.Max(1, Thickness - 0.5);
        _area.Opacity = Filled ? FillOpacity : 0;
        CurrentMax = ChartScale.MaxFor(ValueScale, _points.Select(p => p.Value).Concat(_second?.Select(p => p.Value) ?? []));

        var end = DateTimeOffset.UtcNow;
        if (_points.Length > 0 && _points[^1].Time > end)
        {
            end = _points[^1].Time;
        }
        var effectiveWindow = Window;
        if (FitAvailableSamples && _points.Length >= 2)
        {
            var elapsed = end - _points[0].Time;
            var clamped = Math.Clamp(elapsed.TotalSeconds, 10, Math.Max(10, Window.TotalSeconds));
            effectiveWindow = TimeSpan.FromSeconds(clamped);
        }
        DisplayedSeconds = effectiveWindow.TotalSeconds;
        var start = end - effectiveWindow;

        (_line.Data, _area.Data) = Build(_points, start, effectiveWindow.TotalSeconds, w, h, withArea: true);
        _secondLine.Data = _second is null ? null : Build(_second, start, effectiveWindow.TotalSeconds, w, h, withArea: false).Line;

        if (ShowGrid)
        {
            var g = new GeometryGroup();
            foreach (var f in new[] { 0.25, 0.5, 0.75 })
            {
                g.Children.Add(new LineGeometry { StartPoint = new Point(0, h * f), EndPoint = new Point(w, h * f) });
            }
            _grid.Data = g;
        }
        else
        {
            _grid.Data = null;
        }
    }

    private (Geometry Line, Geometry? Area) Build(MetricPoint[] points, DateTimeOffset start, double span, double w, double h, bool withArea)
    {
        var line = new PathGeometry();
        var area = new PathGeometry();
        PathFigure? lf = null, af = null;
        double lastX = 0;

        foreach (var p in points)
        {
            if (p.Time < start)
            {
                continue;
            }
            if (p.Value is not { } v)
            {
                CloseArea(af, lastX, h);
                lf = af = null; // gap: unavailable sample
                continue;
            }
            var x = (p.Time - start).TotalSeconds / span * w;
            var y = h - (ChartScale.Normalize(v, CurrentMax) * (h - Thickness)) - (Thickness / 2);
            var pt = new Point(x, y);
            if (lf is null)
            {
                lf = new PathFigure { StartPoint = pt, IsClosed = false };
                line.Figures.Add(lf);
                if (withArea)
                {
                    af = new PathFigure { StartPoint = new Point(x, h), IsClosed = true, IsFilled = true };
                    af.Segments.Add(new LineSegment { Point = pt });
                    area.Figures.Add(af);
                }
            }
            else
            {
                lf.Segments.Add(new LineSegment { Point = pt });
                af?.Segments.Add(new LineSegment { Point = pt });
            }
            lastX = x;
        }
        CloseArea(af, lastX, h);
        return (line, withArea ? area : null);
    }

    private static void CloseArea(PathFigure? af, double x, double h) => af?.Segments.Add(new LineSegment { Point = new Point(x, h) });
}

/// <summary>Circular progress indicator for a 0–100 value.</summary>
public sealed partial class RingGauge : Grid
{
    private readonly Ellipse _track = new() { Opacity = 0.16 };
    private readonly Path _arc = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private double _value;

    public RingGauge()
    {
        Children.Add(_track);
        Children.Add(_arc);
        SizeChanged += (_, _) => Redraw();
        IsHitTestVisible = false;
    }

    public double Thickness { get; set; } = 6;

    public void SetColor(Brush brush)
    {
        _arc.Stroke = brush;
        _track.Stroke = brush;
    }

    public void SetValue(double? percent)
    {
        _value = percent is { } p ? Math.Clamp(p, 0, 100) : 0;
        _arc.Opacity = percent is null ? 0 : 1;
        Redraw();
    }

    private void Redraw()
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2)
        {
            return;
        }
        _track.StrokeThickness = Thickness;
        _arc.StrokeThickness = Thickness;
        _track.Width = _track.Height = size;
        var r = (size - Thickness) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var angle = Math.Min(_value, 99.99) / 100 * 360;
        var rad = (angle - 90) * Math.PI / 180;
        var startPt = new Point(c.X, c.Y - r);
        var endPt = new Point(c.X + (r * Math.Cos(rad)), c.Y + (r * Math.Sin(rad)));
        var fig = new PathFigure { StartPoint = startPt, IsClosed = false };
        fig.Segments.Add(new ArcSegment { Point = endPt, Size = new Size(r, r), IsLargeArc = angle > 180, SweepDirection = SweepDirection.Clockwise });
        var g = new PathGeometry();
        g.Figures.Add(fig);
        _arc.Data = _value <= 0 ? null : g;
    }
}

/// <summary>Horizontal bar with a rounded fill. Optional segment count draws a segmented meter.</summary>
public sealed partial class MeterBar : Grid
{
    private readonly Border _track = new() { CornerRadius = new CornerRadius(3), Opacity = 0.16 };
    private readonly Border _fill = new() { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
    private double _value;

    public MeterBar()
    {
        Height = 6;
        Children.Add(_track);
        Children.Add(_fill);
        SizeChanged += (_, _) => Apply();
        IsHitTestVisible = false;
    }

    public void SetColor(Brush brush)
    {
        _fill.Background = brush;
        _track.Background = brush;
    }

    public void SetValue(double? percent)
    {
        _value = percent is { } p ? Math.Clamp(p, 0, 100) : 0;
        _fill.Opacity = percent is null ? 0 : 1;
        Apply();
    }

    private void Apply() => _fill.Width = Math.Max(0, ActualWidth * _value / 100);
}

/// <summary>Miniature histogram, e.g. per-core CPU load.</summary>
public sealed partial class MiniHistogram : Grid
{
    private readonly StackPanel _bars = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Bottom };
    private Brush? _brush;

    public MiniHistogram()
    {
        Children.Add(_bars);
        IsHitTestVisible = false;
    }

    public void SetColor(Brush brush) => _brush = brush;

    public void SetValues(IReadOnlyList<double> percents)
    {
        var h = double.IsNaN(Height) || Height <= 0 ? 28 : Height;
        var count = Math.Max(1, percents.Count);
        var width = Math.Max(2, Math.Min(8, ((ActualWidth > 0 ? ActualWidth : 160) - (2 * (count - 1))) / count));
        while (_bars.Children.Count < percents.Count)
        {
            _bars.Children.Add(new Border { CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom });
        }
        while (_bars.Children.Count > percents.Count)
        {
            _bars.Children.RemoveAt(_bars.Children.Count - 1);
        }
        for (var i = 0; i < percents.Count; i++)
        {
            var b = (Border)_bars.Children[i];
            b.Width = width;
            b.Height = Math.Max(1.5, h * Math.Clamp(percents[i], 0, 100) / 100);
            b.Background = _brush;
            b.Opacity = 0.35 + (0.65 * Math.Clamp(percents[i], 0, 100) / 100);
        }
    }
}

/// <summary>Decorative playback bars, animated only while playing, visible and motion is allowed.</summary>
public sealed partial class PlaybackBars : StackPanel
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;
    private readonly Random _random = new(7);
    private bool _playing;
    private bool _allowed = true;

    public PlaybackBars()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 2;
        VerticalAlignment = VerticalAlignment.Center;
        for (var i = 0; i < 4; i++)
        {
            Children.Add(new Border { Width = 3, Height = 4, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Center });
        }
        _timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(160);
        _timer.Tick += (_, _) => Step();
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => _timer.Stop();
        AutomationProperties_Hide();
    }

    public void SetColor(Brush brush)
    {
        foreach (var b in Children.OfType<Border>())
        {
            b.Background = brush;
        }
    }

    public void SetState(bool playing, bool motionAllowed)
    {
        _playing = playing;
        _allowed = motionAllowed;
        Update();
    }

    private void AutomationProperties_Hide() =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);

    private void Update()
    {
        if (_playing && _allowed && IsLoaded)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            foreach (var b in Children.OfType<Border>())
            {
                b.Height = _playing ? 8 : 4;
            }
        }
    }

    private void Step()
    {
        foreach (var b in Children.OfType<Border>())
        {
            b.Height = 4 + (_random.NextDouble() * 10);
        }
    }
}
