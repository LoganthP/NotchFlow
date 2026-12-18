using NotchFlow.Core.Geometry;
using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Positioning;

/// <summary>
/// Turns raw cursor samples into a target rectangle for the island in idle modes.
/// Holds only the last sample in memory: cursor positions are never stored or sent anywhere.
/// The returned target is fed to a spring, never assigned directly.
/// Includes approach/catch detection in FollowCursor mode so moving toward the island pauses
/// following and lets the user easily hover and click it instead of chasing it away.
/// </summary>
public sealed class CursorTracker
{
    /// <summary>Clearance kept between the cursor hotspot and the island so it never covers the click target.</summary>
    public const double HotspotClearance = 14;
    private const double StationaryEpsilon = 0.5;
    private const double CatchRadius = 110;
    private const double EscapeRadius = 170;

    private PointD? _lastCursor;
    private bool _caught;

    /// <summary>True when following is temporarily paused because the user is reaching for the island.</summary>
    public bool IsPausedForCatch => _caught;

    /// <summary>
    /// Returns the new target, or null when nothing should change (cursor stationary, hovered, caught, or mode does not track).
    /// </summary>
    public RectD? Update(PointD cursor, RectD anchor, MonitorInfo monitor, CursorSettings settings, bool isPointerOverIsland, RectD? currentIsland = null)
    {
        if (_lastCursor is { } last && last.DistanceTo(cursor) < StationaryEpsilon)
        {
            return null; // avoid work and wake-ups when the pointer is still
        }
        var previous = _lastCursor;
        _lastCursor = cursor;

        if (isPointerOverIsland)
        {
            _caught = true;
            return null; // following is suspended while hovering the island
        }

        if (settings.IdleMode == IdleMode.FollowCursor && currentIsland is { } island && previous is { } prev)
        {
            var distToRect = DistanceToRect(cursor, island);
            var prevDistToCenter = prev.DistanceTo(island.Center);
            var currDistToCenter = cursor.DistanceTo(island.Center);
            var movingToward = currDistToCenter < prevDistToCenter - 0.5;

            if (_caught)
            {
                // Stay paused while the user is within the escape halo or moving toward the island.
                if (distToRect <= EscapeRadius || movingToward)
                {
                    return null;
                }
                _caught = false;
            }
            else if (distToRect <= CatchRadius && movingToward)
            {
                // User is deliberately moving toward the moving island to interact with it: hold steady!
                _caught = true;
                return null;
            }
        }
        else if (settings.IdleMode != IdleMode.FollowCursor)
        {
            _caught = false;
        }

        return settings.IdleMode switch
        {
            IdleMode.FollowCursor => FollowTarget(cursor, anchor.Size, monitor, settings),
            IdleMode.Magnetic => MagneticTarget(cursor, anchor, monitor, settings),
            _ => null,
        };
    }

    public void Reset()
    {
        _lastCursor = null;
        _caught = false;
    }

    /// <summary>True when the cursor is close enough to the anchor to reveal or activate the island.</summary>
    public static bool IsWithinActivationDistance(PointD cursor, RectD anchor, double distance) =>
        DistanceToRect(cursor, anchor) <= distance;

    /// <summary>0..1 proximity factor for subtle magnetic visual feedback (0 = far, 1 = touching).</summary>
    public static double MagneticProximity(PointD cursor, RectD anchor, double activationDistance)
    {
        if (activationDistance <= 0)
        {
            return 0;
        }
        var dist = DistanceToRect(cursor, anchor);
        if (dist >= activationDistance)
        {
            return 0;
        }
        return 1.0 - (dist / activationDistance);
    }

    public static RectD FollowTarget(PointD cursor, SizeD size, MonitorInfo monitor, CursorSettings settings)
    {
        var bounds = monitor.WorkArea;
        var x = cursor.X + settings.OffsetX;
        var y = cursor.Y + settings.OffsetY;
        var rect = new RectD(x, y, size.Width, size.Height).ClampInside(bounds);

        if (!CoversHotspot(rect, cursor))
        {
            return rect;
        }

        // Clamping pushed the island over the cursor (near an edge): flip to the other side.
        var flipped = new RectD(cursor.X - settings.OffsetX - size.Width, cursor.Y - settings.OffsetY - size.Height, size.Width, size.Height)
            .ClampInside(bounds);
        if (!CoversHotspot(flipped, cursor))
        {
            return flipped;
        }

        // Last resort: place it vertically away from the cursor, whichever side has room.
        var above = cursor.Y - HotspotClearance - size.Height >= bounds.Top;
        var vy = above ? cursor.Y - HotspotClearance - size.Height : cursor.Y + HotspotClearance;
        return (rect with { Y = vy }).ClampInside(bounds);
    }

    public static RectD MagneticTarget(PointD cursor, RectD anchor, MonitorInfo monitor, CursorSettings settings)
    {
        if (!IsWithinActivationDistance(cursor, anchor, settings.ActivationDistance))
        {
            return anchor;
        }
        var pull = Math.Clamp(settings.AttractionStrength, 0, 1);
        var proximity = MagneticProximity(cursor, anchor, settings.ActivationDistance);
        // Smooth ease-out curve so magnetic pull feels soft and restrained, never jumpy.
        var eased = pull * (0.35 + (0.65 * proximity));
        var dx = Math.Clamp((cursor.X - anchor.Center.X) * eased, -48, 48);
        var dy = Math.Clamp(Math.Max(0, cursor.Y - anchor.Center.Y) * eased * 0.45, 0, 22);
        var moved = anchor.Offset(dx, dy).ClampInside(monitor.WorkArea);
        return CoversHotspot(moved, cursor) ? anchor : moved;
    }

    private static double DistanceToRect(PointD cursor, RectD rect)
    {
        var dx = Math.Max(Math.Max(rect.Left - cursor.X, 0), cursor.X - rect.Right);
        var dy = Math.Max(Math.Max(rect.Top - cursor.Y, 0), cursor.Y - rect.Bottom);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static bool CoversHotspot(RectD rect, PointD cursor) => rect.Inflate(HotspotClearance, HotspotClearance).Contains(cursor);
}
