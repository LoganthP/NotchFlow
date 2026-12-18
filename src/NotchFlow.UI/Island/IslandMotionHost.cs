using System.Diagnostics;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Geometry;
using NotchFlow.Core.State;
using NotchFlow.Motion;

namespace NotchFlow.UI.Island;

/// <summary>
/// Drives the island's frame loop. Subscribes to <see cref="CompositionTarget.Rendering"/> only while something
/// is moving and unsubscribes when everything has settled, so a resting island costs no CPU.
/// Three coordinated spring systems run here:
/// <list type="bullet">
/// <item>the shape (size, radius, opacity, content) inside the fixed-size envelope window;</item>
/// <item>the envelope's screen position (anchor changes, cursor following, drag), in DIPs;</item>
/// <item>subtle tactile scale (hover/press response) for GPU-accelerated feedback.</item>
/// </list>
/// </summary>
internal sealed class IslandMotionHost
{
    private readonly Action<IslandFrame, PointD, double, double, bool> _apply;
    private readonly Stopwatch _clock = new();
    private readonly IslandShapeAnimator _shape;
    private MotionProfile _profile;
    private readonly SpringValue _windowX;
    private readonly SpringValue _windowY;
    private readonly SpringValue _scale;
    private readonly SpringValue _expandReveal;
    private bool _subscribed;
    private TimeSpan _last;
    private Action? _onContentHidden;

    /// <summary>Real measured rendering frame-time telemetry across animations.</summary>
    public static double LastFrameMs { get; private set; }
    public static double AverageFrameMs { get; private set; } = 16.6;
    public static double PeakFrameMs { get; private set; }
    public static long TotalFrames { get; private set; }

    /// <param name="apply">Receives the shape frame, envelope origin (DIPs), tactile scale, expanded reveal progress (0..1), and whether the envelope moved.</param>
    public IslandMotionHost(IslandFrame initial, PointD windowOrigin, MotionProfile profile, Action<IslandFrame, PointD, double, double, bool> apply)
    {
        _profile = profile;
        _apply = apply;
        _shape = new IslandShapeAnimator(initial, profile);
        _windowX = new SpringValue(windowOrigin.X, profile.Spring(TransitionKind.Grow)) { RestThreshold = 0.1 };
        _windowY = new SpringValue(windowOrigin.Y, profile.Spring(TransitionKind.Grow)) { RestThreshold = 0.1 };
        _scale = new SpringValue(1.0, profile.Spring(TransitionKind.Hover)) { RestThreshold = 0.0005, Min = 0.92, Max = 1.06 };
        _expandReveal = new SpringValue(0.0, profile.Spring(TransitionKind.Expand)) { RestThreshold = 0.003, Min = 0.0, Max = 1.04 };
    }

    public IslandFrame Current => _shape.Current;

    public PointD WindowOrigin => new(_windowX.Value, _windowY.Value);

    public double CurrentScale => _scale.Value;

    public bool IsAnimating => _subscribed;

    public void SetProfile(MotionProfile profile)
    {
        _profile = profile;
        _shape.SetProfile(profile);
        if (profile.IsReduced)
        {
            _scale.Snap(1.0);
        }
    }

    public void AnimateShape(IslandFrame target, TransitionKind kind, bool expanded = false)
    {
        _shape.AnimateTo(target, kind);
        if (_profile.IsReduced)
        {
            _expandReveal.Snap(expanded ? 1.0 : 0.0);
        }
        else
        {
            _expandReveal.SetTarget(expanded ? 1.0 : 0.0, _profile.Spring(expanded ? TransitionKind.Expand : TransitionKind.Collapse));
        }
        EnsureRunning();
    }

    public void AnimateScale(double targetScale)
    {
        if (!_profile.AllowsScale)
        {
            if (Math.Abs(_scale.Value - 1.0) > 0.001)
            {
                _scale.Snap(1.0);
                _apply(_shape.Current, WindowOrigin, 1.0, Math.Clamp(_expandReveal.Value, 0, 1), false);
            }
            return;
        }
        _scale.SetTarget(Math.Clamp(targetScale, 0.94, 1.05), _profile.Spring(TransitionKind.Hover));
        EnsureRunning();
    }

    /// <summary>Fades the content out, runs <paramref name="swap"/> when it is invisible, then fades it back in.</summary>
    public void CrossfadeContent(Action swap)
    {
        if (_profile.IsReduced || _shape.Current.ContentOpacity < 0.05)
        {
            swap();
            _shape.SetContentVisible(true);
            EnsureRunning();
            return;
        }
        _onContentHidden = swap;
        _shape.SetContentVisible(false);
        EnsureRunning();
    }

    public void MoveWindow(PointD origin, SpringParameters? spring = null)
    {
        var p = spring ?? _profile.Spring(TransitionKind.Grow);
        if (_profile.IsReduced)
        {
            _windowX.Snap(origin.X);
            _windowY.Snap(origin.Y);
            _apply(_shape.Current, WindowOrigin, _scale.Value, Math.Clamp(_expandReveal.Value, 0, 1), true);
            return;
        }
        _windowX.SetTarget(origin.X, p);
        _windowY.SetTarget(origin.Y, p);
        EnsureRunning();
    }

    /// <summary>Immediate placement: first show, monitor changes, resume from sleep.</summary>
    public void Snap(IslandFrame frame, PointD origin, bool expanded = false)
    {
        _shape.Snap(frame);
        _windowX.Snap(origin.X);
        _windowY.Snap(origin.Y);
        _scale.Snap(1.0);
        _expandReveal.Snap(expanded ? 1.0 : 0.0);
        _apply(frame, origin, 1.0, expanded ? 1.0 : 0.0, true);
    }

    public void Fling(double vx, double vy)
    {
        if (_profile.IsReduced)
        {
            return;
        }
        _windowX.Impulse(vx);
        _windowY.Impulse(vy);
        EnsureRunning();
    }

    public void Stop()
    {
        if (_subscribed)
        {
            CompositionTarget.Rendering -= OnRendering;
            _subscribed = false;
            _clock.Stop();
        }
    }

    private void EnsureRunning()
    {
        if (_subscribed)
        {
            return;
        }
        _subscribed = true;
        _clock.Restart();
        _last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        try
        {
            var now = _clock.Elapsed;
            var dt = (now - _last).TotalSeconds;
            _last = now;
            if (dt <= 0)
            {
                dt = 1 / 60.0;
            }
            else if (dt < 0.1)
            {
                var ms = dt * 1000.0;
                LastFrameMs = ms;
                TotalFrames++;
                AverageFrameMs = (AverageFrameMs * 0.92) + (ms * 0.08);
                if (ms > PeakFrameMs) PeakFrameMs = ms;
            }
            var clampedDt = Math.Min(dt, 0.064);

            var shapeMoving = _shape.Tick(dt);
            var wx = _windowX.Step(clampedDt);
            var wy = _windowY.Step(clampedDt);
            var scaleMoving = _scale.Step(clampedDt);
            var revealMoving = _expandReveal.Step(clampedDt);
            var windowMoving = wx || wy;

            if (_onContentHidden is not null && _shape.Current.ContentOpacity < 0.05)
            {
                var swap = _onContentHidden;
                _onContentHidden = null;
                swap();
                _shape.SetContentVisible(true);
                shapeMoving = true;
            }

            var reveal = Math.Clamp(_expandReveal.Value, 0.0, 1.0);
            _apply(_shape.Current, WindowOrigin, _scale.Value, reveal, windowMoving);

            if (!shapeMoving && !windowMoving && !scaleMoving && !revealMoving && _onContentHidden is null)
            {
                _apply(_shape.Current, WindowOrigin, _scale.Value, reveal, true); // final exact placement
                Stop();
            }
        }
        catch
        {
            Stop();
        }
    }
}
