using NotchFlow.Core.Geometry;
using NotchFlow.Core.State;

namespace NotchFlow.Motion;

/// <summary>A frame of the island's animated geometry, in DIPs.</summary>
public readonly record struct IslandFrame(double X, double Y, double Width, double Height, double CornerRadius, double Opacity, double ContentOpacity)
{
    public RectD Bounds => new(X, Y, Width, Height);
}

/// <summary>
/// Animates the island silhouette. Position, size and radius share one transition spring so the shape
/// morphs coherently; opacity and content use non-overshooting springs.
/// The host calls <see cref="Tick"/> from the frame callback only while <see cref="IsAnimating"/> is true,
/// so a settled island costs no CPU.
/// </summary>
public sealed class IslandShapeAnimator
{
    private readonly SpringValue _x;
    private readonly SpringValue _y;
    private readonly SpringValue _w;
    private readonly SpringValue _h;
    private readonly SpringValue _r;
    private readonly SpringValue _opacity;
    private readonly SpringValue _content;
    private MotionProfile _profile;

    public IslandShapeAnimator(IslandFrame initial, MotionProfile profile)
    {
        _profile = profile;
        var p = profile.Spring(TransitionKind.Grow);
        _x = new(initial.X, p) { RestThreshold = 0.05 };
        _y = new(initial.Y, p) { RestThreshold = 0.05 };
        _w = new(initial.Width, p) { RestThreshold = 0.05, Min = 0 };
        _h = new(initial.Height, p) { RestThreshold = 0.05, Min = 0 };
        _r = new(initial.CornerRadius, p) { RestThreshold = 0.05, Min = 0 };
        _opacity = new(initial.Opacity, profile.Opacity) { RestThreshold = 0.002, Min = 0, Max = 1 };
        _content = new(initial.ContentOpacity, profile.ContentReveal) { RestThreshold = 0.002, Min = 0, Max = 1 };
    }

    public bool IsAnimating { get; private set; }

    public IslandFrame Current => new(_x.Value, _y.Value, _w.Value, _h.Value, _r.Value, _opacity.Value, _content.Value);

    public IslandFrame Target => new(_x.Target, _y.Target, _w.Target, _h.Target, _r.Target, _opacity.Target, _content.Target);

    public void SetProfile(MotionProfile profile) => _profile = profile;

    /// <summary>Retargets every channel. Safe to call mid-animation: velocity is preserved.</summary>
    public void AnimateTo(IslandFrame target, TransitionKind kind)
    {
        var shape = _profile.Spring(kind);
        if (_profile.IsReduced)
        {
            // Reduced motion: geometry jumps, only opacity cross-fades.
            _x.Snap(target.X);
            _y.Snap(target.Y);
            _w.Snap(target.Width);
            _h.Snap(target.Height);
            _r.Snap(target.CornerRadius);
        }
        else
        {
            _x.SetTarget(target.X, shape);
            _y.SetTarget(target.Y, shape);
            _w.SetTarget(target.Width, shape);
            _h.SetTarget(target.Height, shape);
            _r.SetTarget(target.CornerRadius, shape with { DampingRatio = Math.Max(shape.DampingRatio, 0.9) });
        }
        _opacity.SetTarget(target.Opacity, _profile.Opacity);

        // Content fades out while the shape is resizing and back in as it lands (handled by the host
        // calling SetContentVisible); here we only follow the requested target.
        _content.SetTarget(target.ContentOpacity, _profile.ContentReveal);
        IsAnimating = true;
    }

    /// <summary>Moves only the position (cursor following, drag) with its own spring.</summary>
    public void MoveTo(PointD topLeft, SpringParameters spring)
    {
        if (_profile.IsReduced)
        {
            _x.Snap(topLeft.X);
            _y.Snap(topLeft.Y);
        }
        else
        {
            _x.SetTarget(topLeft.X, spring);
            _y.SetTarget(topLeft.Y, spring);
        }
        IsAnimating = true;
    }

    /// <summary>Applies release velocity after a drag so the island glides into place.</summary>
    public void Fling(double vx, double vy)
    {
        if (_profile.IsReduced)
        {
            return;
        }
        _x.Impulse(vx);
        _y.Impulse(vy);
        IsAnimating = true;
    }

    public void SetContentVisible(bool visible)
    {
        _content.SetTarget(visible ? 1 : 0, _profile.ContentReveal);
        IsAnimating = true;
    }

    public void Snap(IslandFrame frame)
    {
        _x.Snap(frame.X);
        _y.Snap(frame.Y);
        _w.Snap(frame.Width);
        _h.Snap(frame.Height);
        _r.Snap(frame.CornerRadius);
        _opacity.Snap(frame.Opacity);
        _content.Snap(frame.ContentOpacity);
        IsAnimating = false;
    }

    /// <summary>Advances all channels. Large gaps (window hidden, debugger) are capped to avoid visual skips.</summary>
    /// <returns>True while anything is still moving.</returns>
    public bool Tick(double dtSeconds)
    {
        var dt = Math.Clamp(dtSeconds, 0, 0.064);
        var moving = false;
        moving |= _x.Step(dt);
        moving |= _y.Step(dt);
        moving |= _w.Step(dt);
        moving |= _h.Step(dt);
        moving |= _r.Step(dt);
        moving |= _opacity.Step(dt);
        moving |= _content.Step(dt);
        IsAnimating = moving;
        return moving;
    }
}
