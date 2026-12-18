using NotchFlow.Core.Settings;
using NotchFlow.Core.State;

namespace NotchFlow.Motion.Tests;

public class SpringTests
{
    private static double Simulate(SpringParameters p, double x0, double v0, double t, double dt = 1e-4)
    {
        // Reference: fine-grained semi-implicit Euler integration of m x'' = -k x - c x'.
        var c = 2 * p.DampingRatio * Math.Sqrt(p.Stiffness * p.Mass);
        double x = x0, v = v0;
        for (double s = 0; s < t; s += dt)
        {
            var a = ((-p.Stiffness * x) - (c * v)) / p.Mass;
            v += a * dt;
            x += v * dt;
        }
        return x;
    }

    [Theory]
    [InlineData(0.3, 0.5)]
    [InlineData(0.3, 1.0)]
    [InlineData(0.3, 1.6)]
    [InlineData(0.15, 0.8)]
    public void Closed_form_matches_numerical_integration(double response, double damping)
    {
        var p = SpringParameters.FromResponse(response, damping);
        foreach (var t in new[] { 0.016, 0.05, 0.1, 0.25 })
        {
            var (x, _) = SpringSolver.Step(p, 100, 250, t);
            Assert.Equal(Simulate(p, 100, 250, t), x, 0.5);
        }
    }

    [Fact]
    public void Stepping_in_many_small_frames_equals_one_big_step()
    {
        var p = SpringParameters.FromResponse(0.3, 0.7);
        var (bigX, bigV) = SpringSolver.Step(p, 50, -20, 0.2);
        double x = 50, v = -20;
        for (var i = 0; i < 20; i++)
        {
            (x, v) = SpringSolver.Step(p, x, v, 0.01);
        }
        Assert.Equal(bigX, x, 1e-9);
        Assert.Equal(bigV, v, 1e-9);
    }

    [Fact]
    public void Critically_damped_spring_never_overshoots()
    {
        var value = new SpringValue(0, SpringParameters.FromResponse(0.25, 1));
        value.SetTarget(100);
        var max = 0.0;
        while (value.Step(1 / 120.0))
        {
            max = Math.Max(max, value.Value);
        }
        Assert.True(max <= 100.0001, $"overshot to {max}");
        Assert.Equal(100, value.Value);
    }

    [Fact]
    public void Underdamped_spring_overshoots_then_settles()
    {
        var value = new SpringValue(0, SpringParameters.FromResponse(0.3, 0.5));
        value.SetTarget(100);
        var max = 0.0;
        var steps = 0;
        while (value.Step(1 / 60.0) && steps++ < 1000)
        {
            max = Math.Max(max, value.Value);
        }
        Assert.True(max > 100);
        Assert.True(value.IsSettled);
    }

    [Fact]
    public void Retargeting_mid_flight_preserves_velocity()
    {
        var value = new SpringValue(0, SpringParameters.FromResponse(0.3, 0.9));
        value.SetTarget(100);
        for (var i = 0; i < 6; i++)
        {
            value.Step(1 / 60.0);
        }
        var before = (value.Value, value.Velocity);
        value.SetTarget(-50); // interrupt
        Assert.Equal(before, (value.Value, value.Velocity));

        value.Step(1 / 60.0);
        Assert.True(value.Value > before.Value - 5, "no discontinuity on interruption");
    }

    [Fact]
    public void Huge_frame_gaps_stay_stable()
    {
        var value = new SpringValue(0, SpringParameters.FromResponse(0.2, 0.6));
        value.SetTarget(10);
        value.Step(10); // e.g. resume from sleep
        Assert.True(Math.Abs(value.Value - 10) < 0.1);
        Assert.False(double.IsNaN(value.Value));
    }

    [Fact]
    public void Settling_time_estimate_is_reasonable()
    {
        var p = SpringParameters.FromResponse(0.25, 1);
        var value = new SpringValue(0, p) { RestThreshold = 0.01 };
        value.SetTarget(1);
        var t = 0.0;
        while (value.Step(1 / 240.0))
        {
            t += 1 / 240.0;
        }
        var estimate = p.EstimatedSettlingTime(0.01);
        Assert.InRange(t, estimate * 0.5, estimate * 1.6);
    }

    [Fact]
    public void Speed_multiplier_shortens_settle_time()
    {
        var p = SpringParameters.FromResponse(0.3, 0.9);
        Assert.Equal(p.EstimatedSettlingTime() / 2, p.WithSpeed(2).EstimatedSettlingTime(), 1e-9);
    }

    [Theory]
    [InlineData(MotionPresetKind.Fluid, TransitionKind.Grow, 0.18, 0.28)]
    [InlineData(MotionPresetKind.Fluid, TransitionKind.Expand, 0.25, 0.40)]
    [InlineData(MotionPresetKind.Fluid, TransitionKind.Hover, 0.10, 0.16)]
    [InlineData(MotionPresetKind.Snappy, TransitionKind.Collapse, 0.20, 0.30)]
    [InlineData(MotionPresetKind.Silky, TransitionKind.Notify, 0.25, 0.40)]
    public void Preset_responses_sit_in_spec_ranges(MotionPresetKind preset, TransitionKind kind, double min, double max)
    {
        var profile = MotionProfile.Resolve(new MotionSettings { Preset = preset, ReducedMotion = ReducedMotionMode.Never }, false);
        var period = 2 * Math.PI / profile.Spring(kind).NaturalFrequency;
        Assert.InRange(period, min, max);
    }

    [Fact]
    public void Reduced_motion_follows_system_and_disables_overshoot()
    {
        var profile = MotionProfile.Resolve(new MotionSettings { Preset = MotionPresetKind.Elastic }, systemPrefersReducedMotion: true);
        Assert.True(profile.IsReduced);
        Assert.False(profile.AllowsOvershoot);
        Assert.False(profile.AllowsCursorFollowing);
        Assert.All(Enum.GetValues<TransitionKind>(), k => Assert.True(profile.Spring(k).DampingRatio >= 1));

        var forcedOff = MotionProfile.Resolve(new MotionSettings { Preset = MotionPresetKind.Elastic, ReducedMotion = ReducedMotionMode.Never }, true);
        Assert.False(forcedOff.IsReduced);
    }
}
