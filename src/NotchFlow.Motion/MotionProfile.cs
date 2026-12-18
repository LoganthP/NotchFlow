using NotchFlow.Core.Settings;
using NotchFlow.Core.State;

namespace NotchFlow.Motion;

/// <summary>
/// Resolved motion behaviour for the current preset and accessibility state. Immutable; rebuilt when settings change.
/// Response times follow the spec's starting points (hover 100–160 ms, grow 180–280 ms, expand 250–400 ms,
/// collapse 200–300 ms, notify 250–350 ms) and are expected to be tuned through interaction testing.
/// </summary>
public sealed class MotionProfile
{
    private readonly Dictionary<TransitionKind, SpringParameters> _springs;

    private MotionProfile(MotionPresetKind preset, bool reduced, Dictionary<TransitionKind, SpringParameters> springs)
    {
        Preset = preset;
        IsReduced = reduced;
        _springs = springs;
    }

    public MotionPresetKind Preset { get; }
    public bool IsReduced { get; }

    /// <summary>Scale "pop" on hover/press; disabled under reduced motion.</summary>
    public bool AllowsScale => !IsReduced;
    public bool AllowsCursorFollowing => !IsReduced;
    public bool AllowsOvershoot => !IsReduced && Preset is not MotionPresetKind.Minimal;

    /// <summary>Content (text/artwork) fade spring. Always critically damped.</summary>
    public SpringParameters ContentReveal => Spring(TransitionKind.Reveal) with { DampingRatio = 1 };

    /// <summary>Opacity must never overshoot.</summary>
    public SpringParameters Opacity => SpringParameters.FromResponse(IsReduced ? 0.12 : 0.18, 1);

    /// <summary>Cursor-following spring scaled by the user's tracking speed (0..1).</summary>
    public SpringParameters Follow(double trackingSpeed) =>
        SpringParameters.FromResponse(0.9 - (Math.Clamp(trackingSpeed, 0, 1) * 0.7), IsReduced ? 1 : 0.85);

    public SpringParameters Spring(TransitionKind kind) =>
        _springs.TryGetValue(kind, out var p) ? p : _springs[TransitionKind.Grow];

    public static MotionProfile Resolve(MotionSettings settings, bool systemPrefersReducedMotion)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var reduced = settings.Preset == MotionPresetKind.Reduced
            || settings.ReducedMotion == ReducedMotionMode.AlwaysReduce
            || (settings.ReducedMotion == ReducedMotionMode.FollowSystem && systemPrefersReducedMotion);

        var preset = reduced ? MotionPresetKind.Reduced : settings.Preset;

        // (response seconds, damping ratio) per transition.
        (double R, double Z) hover, grow, expand, collapse, notify, reveal;
        switch (preset)
        {
            case MotionPresetKind.Snappy:
                hover = (0.12, 0.95); grow = (0.20, 0.92); expand = (0.26, 0.90); collapse = (0.20, 1.0); notify = (0.26, 0.88); reveal = (0.14, 1.0);
                break;
            case MotionPresetKind.Silky:
                hover = (0.16, 1.0); grow = (0.30, 0.95); expand = (0.42, 0.92); collapse = (0.32, 1.0); notify = (0.36, 0.9); reveal = (0.24, 1.0);
                break;
            case MotionPresetKind.Elastic:
                hover = (0.14, 0.7); grow = (0.26, 0.62); expand = (0.36, 0.6); collapse = (0.28, 0.8); notify = (0.32, 0.58); reveal = (0.2, 1.0);
                break;
            case MotionPresetKind.Minimal:
                hover = (0.12, 1.0); grow = (0.2, 1.0); expand = (0.26, 1.0); collapse = (0.2, 1.0); notify = (0.26, 1.0); reveal = (0.14, 1.0);
                break;
            case MotionPresetKind.Reduced:
                hover = (0.1, 1.0); grow = (0.14, 1.0); expand = (0.16, 1.0); collapse = (0.14, 1.0); notify = (0.16, 1.0); reveal = (0.1, 1.0);
                break;
            default: // Fluid
                hover = (0.13, 0.88); grow = (0.24, 0.82); expand = (0.32, 0.80); collapse = (0.22, 0.94); notify = (0.28, 0.78); reveal = (0.15, 1.0);
                break;
        }

        var speed = reduced ? 1 : settings.SpeedMultiplier;
        SpringParameters Make((double R, double Z) t)
        {
            var p = SpringParameters.FromResponse(t.R, t.Z);
            if (!reduced && settings.DampingRatio is { } zOverride)
            {
                p = p with { DampingRatio = zOverride };
            }
            if (!reduced && settings.Stiffness is { } kOverride)
            {
                p = p with { Stiffness = kOverride };
            }
            return p.WithSpeed(speed);
        }

        var springs = new Dictionary<TransitionKind, SpringParameters>
        {
            [TransitionKind.None] = Make(collapse),
            [TransitionKind.Hover] = Make(hover),
            [TransitionKind.Grow] = Make(grow),
            [TransitionKind.Expand] = Make(expand),
            [TransitionKind.Collapse] = Make(collapse),
            [TransitionKind.Notify] = Make(notify),
            [TransitionKind.Reveal] = Make(reveal),
            [TransitionKind.Conceal] = Make(collapse),
        };
        return new MotionProfile(preset, reduced, springs);
    }
}
