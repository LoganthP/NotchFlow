using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Widgets;

public enum TriggerEvent
{
    MusicStarts, MusicPauses, MusicStops, ApplicationOpens, ApplicationCloses, CpuHigh, MemoryHigh, GpuHigh,
    ContainerStarts, ContainerStops, ContainerUnhealthy, BatteryLow, TimerCompletes, EnterFullscreen, ExitFullscreen,
    CursorApproaches, Schedule, Manual,
}

public enum TriggerAction
{
    ShowWidget, HideWidget, Expand, Collapse, ChangeWorkspace, ChangeTheme, Notify, PromoteForTenSeconds, RestoreClock,
}

public sealed record TriggerRule
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public TriggerEvent Event { get; init; }
    public TriggerAction Action { get; init; }
    public string Widget { get; init; } = WidgetCatalog.Clock;
    public string? Profile { get; init; }
    public ThemeKind Theme { get; init; }
    public string Match { get; init; } = "";
    public double Threshold { get; init; } = 85;
    public int Cooldown { get; init; } = 30;
    public TimeOnly At { get; init; }
}

public sealed record RunManualRule(string Id);

/// <summary>UI-thread edge detection with hysteresis, cooldowns, recursion guard, and bounded event history.</summary>
public sealed class TriggerEngine
{
    private const int MaxHistoryEntries = 40;
    private readonly Dictionary<string, (bool Active, DateTimeOffset? Last)> _history = [];
    private readonly Queue<string> _recentLog = new();
    private DateTimeOffset _suppressUntil = DateTimeOffset.MinValue;

    public IReadOnlyList<string> RecentLog => [.. _recentLog];

    public void Record(DateTimeOffset now, string message)
    {
        if (_recentLog.Count >= MaxHistoryEntries)
        {
            _recentLog.Dequeue();
        }
        _recentLog.Enqueue($"{now:HH:mm:ss} · {message}");
    }

    public void SuppressBriefly(DateTimeOffset now, TimeSpan duration) => _suppressUntil = now + duration;

    public TriggerRule? Evaluate(IReadOnlyList<TriggerRule> rules, DateTimeOffset now, Func<TriggerRule, double?> sample)
    {
        foreach (var id in _history.Keys.Where(k => rules.All(r => r.Id != k)).ToArray()) _history.Remove(id);
        if (now < _suppressUntil)
        {
            return null; // recursion / cascade guard after a workspace switch or state-changing trigger
        }
        TriggerRule? winner = null;
        foreach (var r in rules)
        {
            if (sample(r) is not { } value || !double.IsFinite(value)) continue;
            var seen = _history.TryGetValue(r.Id, out var state);
            var active = r.Event switch
            {
                TriggerEvent.CpuHigh or TriggerEvent.MemoryHigh or TriggerEvent.GpuHigh =>
                    state.Active ? value > Math.Max(0, r.Threshold - 5) : value >= r.Threshold,
                TriggerEvent.BatteryLow => state.Active ? value < Math.Min(100, r.Threshold + 5) : value <= r.Threshold,
                _ => value > 0,
            };
            var edge = r.Event switch
            {
                TriggerEvent.ApplicationCloses or TriggerEvent.ContainerStops or TriggerEvent.ExitFullscreen => seen && state.Active && !active,
                TriggerEvent.Manual => active,
                TriggerEvent.Schedule => active && !state.Active,
                _ => seen && active && !state.Active,
            };
            if (edge)
            {
                var cooledDown = state.Last is null || now - state.Last.Value >= TimeSpan.FromSeconds(Math.Max(1, r.Cooldown));
                if (!cooledDown)
                {
                    Record(now, $"Skipped {r.Event} → {r.Action} (cooldown active)");
                }
                else if (winner is null)
                {
                    winner = r;
                    state.Last = now;
                    Record(now, $"Fired {r.Event} → {r.Action} ({r.Widget})");
                }
                else
                {
                    Record(now, $"Deferred {r.Event} → {r.Action} (lower order than {winner.Event})");
                }
            }
            _history[r.Id] = (active, state.Last);
        }
        return winner;
    }
}
