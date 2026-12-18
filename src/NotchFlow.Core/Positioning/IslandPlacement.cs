using NotchFlow.Core.Geometry;
using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Positioning;

/// <summary>Pure placement maths. All values in DIPs of the target monitor.</summary>
public static class IslandPlacement
{
    /// <summary>Minimum part of the island that must remain on-screen so the user can always reach it.</summary>
    public const double MinimumVisible = 24;

    /// <summary>Chooses the monitor according to settings, falling back to the primary (then the first) monitor.</summary>
    public static MonitorInfo SelectMonitor(IReadOnlyList<MonitorInfo> monitors, PositionSettings settings, PointD? cursor)
    {
        if (monitors.Count == 0)
        {
            throw new ArgumentException("At least one monitor is required.", nameof(monitors));
        }

        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return settings.Monitor switch
        {
            MonitorSelection.Specific => monitors.FirstOrDefault(m => m.DeviceId == settings.MonitorDeviceId) ?? primary,
            MonitorSelection.CursorActive when cursor is { } c => monitors.FirstOrDefault(m => m.Bounds.Contains(c)) ?? primary,
            _ => primary,
        };
    }

    /// <summary>The island's resting rectangle: top-centre of the work area plus the user's offsets, clamped on-screen.</summary>
    public static RectD Anchor(MonitorInfo monitor, SizeD size, PositionSettings settings)
    {
        var work = monitor.WorkArea;
        var offset = settings.SavedHorizontalOffsets.TryGetValue(monitor.DeviceId, out var saved) ? saved : settings.HorizontalOffset;
        var x = work.Left + ((work.Width - size.Width) / 2) + offset;
        var y = work.Top + settings.TopMargin;
        return new RectD(x, y, size.Width, size.Height).ClampInside(work);
    }

    /// <summary>
    /// Ensures a rectangle that may have been dragged or restored from settings is reachable:
    /// at least <see cref="MinimumVisible"/> DIPs of it overlap some monitor's work area.
    /// </summary>
    public static RectD EnsureReachable(RectD rect, IReadOnlyList<MonitorInfo> monitors)
    {
        foreach (var m in monitors)
        {
            var w = m.WorkArea;
            var overlapW = Math.Min(rect.Right, w.Right) - Math.Max(rect.Left, w.Left);
            var overlapH = Math.Min(rect.Bottom, w.Bottom) - Math.Max(rect.Top, w.Top);
            if (overlapW >= Math.Min(MinimumVisible, rect.Width) && overlapH >= Math.Min(MinimumVisible, rect.Height))
            {
                return rect;
            }
        }

        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return rect.ClampInside(primary.WorkArea);
    }

    /// <summary>Converts the horizontal centre of a dragged rectangle into an offset to persist for that monitor.</summary>
    public static double OffsetFromDrag(MonitorInfo monitor, RectD dropped)
    {
        var work = monitor.WorkArea;
        return dropped.Center.X - (work.Left + (work.Width / 2));
    }
}
