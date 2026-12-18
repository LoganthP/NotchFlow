namespace NotchFlow.Core.Geometry;

/// <summary>A point in device-independent pixels (DIPs) unless stated otherwise.</summary>
public readonly record struct PointD(double X, double Y)
{
    public static PointD operator +(PointD a, PointD b) => new(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new(a.X - b.X, a.Y - b.Y);
    public double DistanceTo(PointD other) => Math.Sqrt(((X - other.X) * (X - other.X)) + ((Y - other.Y) * (Y - other.Y)));
}

public readonly record struct SizeD(double Width, double Height)
{
    public static SizeD Empty => new(0, 0);
}

/// <summary>Axis-aligned rectangle. <see cref="Right"/> and <see cref="Bottom"/> are exclusive edges.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD Center => new(X + (Width / 2), Y + (Height / 2));
    public SizeD Size => new(Width, Height);

    public static RectD FromCenter(PointD center, SizeD size) =>
        new(center.X - (size.Width / 2), center.Y - (size.Height / 2), size.Width, size.Height);

    public bool Contains(PointD p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;

    public bool IntersectsWith(RectD other) =>
        other.Left < Right && other.Right > Left && other.Top < Bottom && other.Bottom > Top;

    public RectD Inflate(double dx, double dy) => new(X - dx, Y - dy, Width + (2 * dx), Height + (2 * dy));

    public RectD Offset(double dx, double dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>
    /// Moves (never resizes beyond the container) this rectangle so it lies fully inside <paramref name="container"/>.
    /// If it is larger than the container it is shrunk to fit.
    /// </summary>
    public RectD ClampInside(RectD container)
    {
        var w = Math.Min(Width, container.Width);
        var h = Math.Min(Height, container.Height);
        var x = Math.Clamp(X, container.Left, container.Right - w);
        var y = Math.Clamp(Y, container.Top, container.Bottom - h);
        return new RectD(x, y, w, h);
    }
}

/// <summary>A monitor described in DIPs, with the per-monitor scale needed to convert to physical pixels.</summary>
public sealed record MonitorInfo(string DeviceId, RectD Bounds, RectD WorkArea, double Scale, bool IsPrimary)
{
    public double ToPhysical(double dip) => dip * Scale;
    public double ToLogical(double physical) => physical / Scale;
}
