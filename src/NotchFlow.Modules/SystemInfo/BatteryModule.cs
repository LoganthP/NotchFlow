using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;

namespace NotchFlow.Modules.SystemInfo;

/// <summary>
/// Battery: a brief notice when charging starts/stops and a persistent warning below the low threshold.
/// Desktops without a battery publish nothing.
/// </summary>
public sealed class BatteryModule : ModuleBase
{
    public const string Id = "battery";
    public const string LowId = "battery:low";
    public const string ChangeId = "battery:change";

    private IPowerService? _power;
    private PowerState? _last;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Battery",
        "Charging changes and low-battery warnings.",
        ModuleCapability.Power, [ActivityCategory.Battery],
        [new SettingDescriptor("lowThreshold", "Low battery at (%)", SettingKind.Number, "20", Min: 5, Max: 50)]);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _power = Context.GetService<IPowerService>();
        if (_power is null)
        {
            throw new PlatformNotSupportedException("Power service is unavailable.");
        }
        _last = _power.State;
        if (!_last.HasBattery)
        {
            throw new PlatformNotSupportedException("No battery detected on this device.");
        }
        _power.Changed += OnChanged;
        Track(() => _power.Changed -= OnChanged);
        Evaluate(null, _power.State);
        return Task.CompletedTask;
    }

    /// <summary>Pure policy; returns activities to publish and ids to end.</summary>
    public static (IReadOnlyList<Activity> Publish, IReadOnlyList<string> End) Decide(PowerState? previous, PowerState current, int lowThreshold, DateTimeOffset now)
    {
        var publish = new List<Activity>();
        var end = new List<string>();
        if (!current.HasBattery || current.Percent is not { } pct)
        {
            return (publish, [LowId, ChangeId]);
        }

        var charging = current.Charge is BatteryChargeState.Charging or BatteryChargeState.Full;
        var wasCharging = previous?.Charge is BatteryChargeState.Charging or BatteryChargeState.Full;

        if (previous is not null && charging != wasCharging)
        {
            publish.Add(new Activity
            {
                Id = ChangeId,
                SourceModuleId = Id,
                Category = ActivityCategory.Battery,
                Priority = ActivityPriority.Normal,
                Title = charging ? "Charging" : "On battery",
                Subtitle = $"{pct}%",
                IconGlyph = charging ? Glyphs.BatteryCharging : Glyphs.Battery,
                Progress = pct / 100.0,
                Timestamp = now,
                ExpiresAt = now.AddSeconds(3),
                Persistence = PersistencePolicy.Temporary,
            });
        }

        if (!charging && pct <= lowThreshold)
        {
            var remaining = current.EstimatedRemaining is { } r ? $" · about {(int)r.TotalMinutes} min left" : string.Empty;
            publish.Add(new Activity
            {
                Id = LowId,
                SourceModuleId = Id,
                Category = ActivityCategory.Battery,
                Priority = pct <= Math.Max(5, lowThreshold / 2) ? ActivityPriority.High : ActivityPriority.Low,
                Title = "Low battery",
                Subtitle = $"{pct}%{remaining}",
                IconGlyph = Glyphs.Battery,
                Progress = pct / 100.0,
                Timestamp = now,
                Persistence = PersistencePolicy.Persistent,
                Modes = PresentationModes.Indicator | PresentationModes.Compact | PresentationModes.Active,
            });
        }
        else
        {
            end.Add(LowId);
        }
        return (publish, end);
    }

    private void OnChanged(object? sender, PowerState state)
    {
        Evaluate(_last, state);
        _last = state;
    }

    private void Evaluate(PowerState? previous, PowerState current)
    {
        var threshold = (int)Context.Settings.GetDouble("lowThreshold");
        var (publish, end) = Decide(previous, current, threshold > 0 ? threshold : 20, Context.Time.GetUtcNow());
        foreach (var id in end)
        {
            Context.Activities.End(id);
        }
        foreach (var a in publish)
        {
            Context.Activities.Publish(a);
        }
    }
}
