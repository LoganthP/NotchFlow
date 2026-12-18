namespace NotchFlow.Core.Metrics;

public enum ThresholdEvent
{
    None,
    Entered,
    Exited,
}

/// <summary>
/// Turns a noisy measurement into calm alerts:
/// <list type="bullet">
/// <item>enters only after the value stays at or above the threshold for <c>sustain</c>;</item>
/// <item>exits only when it falls below <c>threshold − hysteresis</c> (no flapping around the line);</item>
/// <item>after an alert, a new one is suppressed for <c>cooldown</c>.</item>
/// </list>
/// </summary>
public sealed class ThresholdTracker(double threshold, double hysteresis, TimeSpan sustain, TimeSpan cooldown)
{
    private DateTimeOffset? _aboveSince;
    private DateTimeOffset? _lastAlert;

    public double Threshold { get; set; } = threshold;
    public bool IsActive { get; private set; }

    public ThresholdEvent Update(double? value, DateTimeOffset now)
    {
        if (value is not { } v)
        {
            _aboveSince = null;
            return ThresholdEvent.None;
        }

        if (IsActive)
        {
            if (v < Threshold - hysteresis)
            {
                IsActive = false;
                _aboveSince = null;
                return ThresholdEvent.Exited;
            }
            return ThresholdEvent.None;
        }

        if (v >= Threshold)
        {
            _aboveSince ??= now;
            var cooled = _lastAlert is not { } last || now - last >= cooldown;
            if (now - _aboveSince.Value >= sustain && cooled)
            {
                IsActive = true;
                _lastAlert = now;
                return ThresholdEvent.Entered;
            }
        }
        else
        {
            _aboveSince = null;
        }
        return ThresholdEvent.None;
    }
}
