using NotchFlow.Core.Settings;
using NotchFlow.Core.State;

namespace NotchFlow.Motion.Tests;

public class IslandShapeAnimatorTests
{
    private static readonly IslandFrame Compact = new(880, 10, 160, 38, 19, 1, 1);
    private static readonly IslandFrame Expanded = new(760, 10, 400, 160, 28, 1, 1);

    private static MotionProfile Profile(bool reduced = false) =>
        MotionProfile.Resolve(new MotionSettings { ReducedMotion = reduced ? ReducedMotionMode.AlwaysReduce : ReducedMotionMode.Never }, false);

    private static int RunToRest(IslandShapeAnimator a, double fps = 60, int cap = 2000)
    {
        var frames = 0;
        while (a.Tick(1 / fps) && frames < cap)
        {
            frames++;
        }
        return frames;
    }

    [Fact]
    public void Expands_and_settles_exactly_on_target()
    {
        var a = new IslandShapeAnimator(Compact, Profile());
        a.AnimateTo(Expanded, TransitionKind.Expand);
        var frames = RunToRest(a);
        Assert.Equal(Expanded, a.Current);
        Assert.False(a.IsAnimating);
        Assert.InRange(frames, 10, 120); // settles within ~2 s at 60 fps
    }

    [Fact]
    public void Rapid_interruptions_never_produce_invalid_geometry()
    {
        var a = new IslandShapeAnimator(Compact, Profile());
        var rng = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            a.AnimateTo(rng.Next(2) == 0 ? Compact : Expanded, (TransitionKind)rng.Next(1, 8));
            a.Tick(1 / 144.0);
            var f = a.Current;
            Assert.True(f.Width >= 0 && f.Height >= 0 && f.CornerRadius >= 0);
            Assert.InRange(f.Opacity, 0, 1);
            Assert.False(double.IsNaN(f.X + f.Y + f.Width + f.Height));
        }
    }

    [Fact]
    public void Reduced_motion_jumps_geometry_and_fades_opacity()
    {
        var a = new IslandShapeAnimator(Compact, Profile(reduced: true));
        a.AnimateTo(Expanded with { Opacity = 0 }, TransitionKind.Expand);
        Assert.Equal(Expanded.Width, a.Current.Width);
        Assert.Equal(1, a.Current.Opacity);
        RunToRest(a);
        Assert.Equal(0, a.Current.Opacity);
    }

    [Fact]
    public void Settled_animator_reports_idle_so_host_can_stop_frame_callbacks()
    {
        var a = new IslandShapeAnimator(Compact, Profile());
        Assert.False(a.Tick(1 / 60.0));
        Assert.False(a.IsAnimating);
    }

    [Fact]
    public void Fling_moves_in_release_direction_then_returns()
    {
        var a = new IslandShapeAnimator(Compact, Profile());
        a.MoveTo(new(Compact.X, Compact.Y), Profile().Follow(0.5));
        a.Fling(2000, 0);
        a.Tick(1 / 60.0);
        Assert.True(a.Current.X > Compact.X);
        RunToRest(a);
        Assert.Equal(Compact.X, a.Current.X, 0.1);
    }
}
