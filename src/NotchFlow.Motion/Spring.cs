namespace NotchFlow.Motion;

/// <summary>
/// Damped harmonic oscillator parameters. Designers think in <c>response</c> (seconds per oscillation period)
/// and <c>dampingRatio</c> (1 = no overshoot, &lt;1 = bouncy); <see cref="FromResponse"/> converts.
/// </summary>
public readonly record struct SpringParameters(double Stiffness, double DampingRatio, double Mass = 1)
{
    public static SpringParameters FromResponse(double responseSeconds, double dampingRatio, double mass = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(responseSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dampingRatio);
        var omega = 2 * Math.PI / responseSeconds;
        return new SpringParameters(omega * omega * mass, dampingRatio, mass);
    }

    /// <summary>Undamped angular frequency ω₀ = √(k/m).</summary>
    public double NaturalFrequency => Math.Sqrt(Stiffness / Mass);

    public SpringParameters WithSpeed(double multiplier) =>
        this with { Stiffness = Stiffness * multiplier * multiplier };

    /// <summary>Approximate time for displacement to fall below <paramref name="tolerance"/> of the initial distance.</summary>
    public double EstimatedSettlingTime(double tolerance = 0.01)
    {
        var w = NaturalFrequency;
        var z = DampingRatio;
        if (Math.Abs(z - 1) < 1e-6)
        {
            // Critically damped from rest: x(t)/x0 = (1 + wt) e^{-wt}. Solve for u = wt with Newton's method.
            var u = -Math.Log(tolerance) + 1;
            for (var i = 0; i < 20; i++)
            {
                var f = Math.Log(1 + u) - u - Math.Log(tolerance);
                var df = (1 / (1 + u)) - 1;
                u -= f / df;
            }
            return u / w;
        }

        var decay = z < 1 ? z * w : w * (z - Math.Sqrt((z * z) - 1)); // slowest decaying mode
        return -Math.Log(tolerance) / Math.Max(decay, 1e-6);
    }
}

/// <summary>
/// Closed-form spring solver. Because it evaluates the exact solution, a step of any size is stable,
/// so dropped frames never make the animation explode or drift.
/// </summary>
public static class SpringSolver
{
    /// <summary>Advances displacement <paramref name="x"/> (current − target) and velocity by <paramref name="dt"/> seconds.</summary>
    public static (double X, double V) Step(SpringParameters p, double x, double v, double dt)
    {
        if (dt <= 0)
        {
            return (x, v);
        }

        var w0 = p.NaturalFrequency;
        var z = p.DampingRatio;

        if (Math.Abs(z - 1) < 1e-9)
        {
            // Critically damped: x(t) = (c1 + c2 t) e^{-w0 t}
            var c1 = x;
            var c2 = v + (w0 * x);
            var e = Math.Exp(-w0 * dt);
            var nx = (c1 + (c2 * dt)) * e;
            var nv = ((c2 - (w0 * (c1 + (c2 * dt)))) * e);
            return (nx, nv);
        }

        if (z < 1)
        {
            // Under-damped.
            var wd = w0 * Math.Sqrt(1 - (z * z));
            var a = z * w0;
            var c1 = x;
            var c2 = (v + (a * x)) / wd;
            var e = Math.Exp(-a * dt);
            var cos = Math.Cos(wd * dt);
            var sin = Math.Sin(wd * dt);
            var nx = e * ((c1 * cos) + (c2 * sin));
            var nv = e * (((-a * c1) + (c2 * wd)) * cos + ((-a * c2) - (c1 * wd)) * sin);
            return (nx, nv);
        }
        else
        {
            // Over-damped: x(t) = c1 e^{r1 t} + c2 e^{r2 t}
            var s = w0 * Math.Sqrt((z * z) - 1);
            var r1 = (-z * w0) + s;
            var r2 = (-z * w0) - s;
            var c2 = ((r1 * x) - v) / (r1 - r2);
            var c1 = x - c2;
            var e1 = Math.Exp(r1 * dt);
            var e2 = Math.Exp(r2 * dt);
            return ((c1 * e1) + (c2 * e2), (c1 * r1 * e1) + (c2 * r2 * e2));
        }
    }
}

/// <summary>
/// One animated scalar. Retargeting keeps the current value and velocity, so interrupted motion
/// continues smoothly instead of jumping.
/// </summary>
public sealed class SpringValue
{
    private SpringParameters _parameters;

    public SpringValue(double initial, SpringParameters parameters)
    {
        Value = initial;
        Target = initial;
        _parameters = parameters;
    }

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; private set; }

    /// <summary>Distance and speed below which the value snaps to its target and stops.</summary>
    public double RestThreshold { get; set; } = 0.01;

    public double? Min { get; set; }
    public double? Max { get; set; }

    public bool IsSettled => Value == Target && Velocity == 0;

    public SpringParameters Parameters => _parameters;

    public void SetTarget(double target, SpringParameters? parameters = null)
    {
        Target = target;
        if (parameters is { } p)
        {
            _parameters = p;
        }
    }

    /// <summary>Jump without animation (reduced motion, first layout, monitor change).</summary>
    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }

    /// <summary>Adds momentum, e.g. from a drag release.</summary>
    public void Impulse(double velocity) => Velocity += velocity;

    /// <returns>True while still moving.</returns>
    public bool Step(double dt)
    {
        if (IsSettled)
        {
            return false;
        }

        var (x, v) = SpringSolver.Step(_parameters, Value - Target, Velocity, dt);
        Value = Target + x;
        Velocity = v;

        if (Min is { } min && Value < min)
        {
            Value = min;
            Velocity = Math.Max(0, Velocity);
        }
        if (Max is { } max && Value > max)
        {
            Value = max;
            Velocity = Math.Min(0, Velocity);
        }

        if (Math.Abs(Value - Target) < RestThreshold && Math.Abs(Velocity) < RestThreshold * 10)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }
        return true;
    }
}
