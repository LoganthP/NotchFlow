using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NotchFlow.Core.Activities;

/// <summary>What the island should show right now.</summary>
public sealed record ActivitySnapshot(Activity? Primary, IReadOnlyList<Activity> Secondary, IReadOnlyList<Activity> All)
{
    public static ActivitySnapshot Empty { get; } = new(null, [], []);
}

public sealed record ModulePreference(bool Enabled = true, ActivityPriority? PriorityOverride = null);

public interface IActivityPublisher
{
    /// <summary>Adds or updates an activity. Returns false if it was ignored (disabled module, dismissed, duplicate).</summary>
    bool Publish(Activity activity);

    /// <summary>Ends an activity. Also clears a user dismissal for that id so the next publication shows again.</summary>
    void End(string activityId);
}

public interface IActivityScheduler : IActivityPublisher, IDisposable
{
    ActivitySnapshot Current { get; }
    event EventHandler<ActivitySnapshot>? Changed;

    bool IsPinned(string activityId);
    void Pin(string activityId);
    void Unpin(string activityId);
    void Dismiss(string activityId);
    void SelectPrimary(string? activityId);
    void SetModulePreference(string moduleId, ModulePreference preference);

    /// <summary>How many secondary indicators the snapshot carries (0..4).</summary>
    void SetMaxSecondary(int count);

    /// <summary>Removes expired activities. Called by the internal timer; public for hosts and tests.</summary>
    void ExpireNow();
}

/// <summary>
/// Central, thread-safe activity store and primary-selection policy.
/// <para>Selection rules, in order:</para>
/// <list type="number">
/// <item>A live temporary activity overrides when its priority is at least that of the best persistent activity
/// (e.g. the volume HUD temporarily replaces music, then music returns when it expires).</item>
/// <item>Otherwise the user-selected primary, if still live.</item>
/// <item>Otherwise pinned activities, then highest priority, then most recent.</item>
/// </list>
/// Expiry is timer-driven (no polling): one timer is armed for the earliest expiry.
/// </summary>
public sealed class ActivityScheduler : IActivityScheduler
{
    public const int DefaultCapacity = 64;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Activity> _live = [];
    private readonly HashSet<string> _pinned = [];
    private readonly HashSet<string> _dismissed = [];
    private readonly Dictionary<string, ModulePreference> _modulePrefs = [];
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly int _capacity;
    private int _maxSecondary;
    private readonly ITimer _expiryTimer;
    private string? _selectedPrimary;
    private ActivitySnapshot _current = ActivitySnapshot.Empty;
    private bool _disposed;

    public ActivityScheduler(TimeProvider? time = null, ILogger<ActivityScheduler>? logger = null, int capacity = DefaultCapacity, int maxSecondary = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSecondary);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ActivityScheduler>.Instance;
        _capacity = capacity;
        _maxSecondary = maxSecondary;
        _expiryTimer = _time.CreateTimer(_ => ExpireNow(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public ActivitySnapshot Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<ActivitySnapshot>? Changed;

    public bool Publish(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ActivitySnapshot? changed;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var now = _time.GetUtcNow();
            if (activity.IsExpired(now) && !(activity.Category == ActivityCategory.Media && _live.ContainsKey(activity.Id)))
            {
                return false;
            }

            var pref = PreferenceFor(activity.SourceModuleId);
            if (!pref.Enabled || _dismissed.Contains(activity.Id))
            {
                return false;
            }

            if (pref.PriorityOverride is { } overridePriority)
            {
                activity = activity with { Priority = overridePriority };
            }
            if (activity.Timestamp == default)
            {
                activity = activity with { Timestamp = now };
            }

            // Replacement: same module + same replacement key supersedes an older id.
            if (activity.ReplacementKey is { } rk)
            {
                var replaced = _live.Values.FirstOrDefault(a =>
                    a.Id != activity.Id && a.SourceModuleId == activity.SourceModuleId && a.ReplacementKey == rk);
                if (replaced is not null)
                {
                    RemoveInternal(replaced.Id);
                }
            }

            // Grouping: collapse into the existing group entry and keep a count.
            if (activity.GroupKey is { } gk)
            {
                var group = _live.Values.FirstOrDefault(a =>
                    a.Id != activity.Id && a.SourceModuleId == activity.SourceModuleId && a.GroupKey == gk);
                if (group is not null)
                {
                    RemoveInternal(group.Id);
                    activity = activity with { GroupCount = group.GroupCount + activity.GroupCount };
                }
            }

            if (_live.TryGetValue(activity.Id, out var existing) && existing.HasSameContentAs(activity)
                && existing.ExpiresAt == activity.ExpiresAt)
            {
                return false; // duplicate: nothing visible changes
            }

            if (activity.Category == ActivityCategory.Media && activity.Priority >= ActivityPriority.Normal &&
                _selectedPrimary != null && _live.GetValueOrDefault(_selectedPrimary)?.Category == ActivityCategory.Clock &&
                (existing == null || existing.Priority == ActivityPriority.Low))
                _selectedPrimary = null;
            _live[activity.Id] = activity;
            EnforceCapacity();
            changed = RecomputeLocked();
        }
        Raise(changed);
        return true;
    }

    public void End(string activityId)
    {
        ActivitySnapshot? changed;
        lock (_gate)
        {
            _dismissed.Remove(activityId);
            if (!RemoveInternal(activityId))
            {
                return;
            }
            changed = RecomputeLocked();
        }
        Raise(changed);
    }

    public void Dismiss(string activityId)
    {
        ActivitySnapshot? changed;
        lock (_gate)
        {
            if (!_live.ContainsKey(activityId))
            {
                return;
            }
            _dismissed.Add(activityId);
            RemoveInternal(activityId);
            changed = RecomputeLocked();
        }
        Raise(changed);
    }

    public bool IsPinned(string activityId) { lock (_gate) return _pinned.Contains(activityId); }

    public void Pin(string activityId) => Mutate(() => _live.ContainsKey(activityId) && _pinned.Add(activityId));

    public void Unpin(string activityId) => Mutate(() => _pinned.Remove(activityId));

    public void SelectPrimary(string? activityId) => Mutate(() =>
    {
        if (activityId is not null && !_live.ContainsKey(activityId))
        {
            return false;
        }
        var differs = _selectedPrimary != activityId;
        _selectedPrimary = activityId;
        return differs;
    });

    public void SetModulePreference(string moduleId, ModulePreference preference) => Mutate(() =>
    {
        _modulePrefs[moduleId] = preference;
        if (!preference.Enabled)
        {
            foreach (var id in _live.Values.Where(a => a.SourceModuleId == moduleId).Select(a => a.Id).ToList())
            {
                RemoveInternal(id);
            }
        }
        return true;
    });

    public void SetMaxSecondary(int count) => Mutate(() =>
    {
        var next = Math.Clamp(count, 0, 4);
        var differs = next != _maxSecondary;
        _maxSecondary = next;
        return differs;
    });

    private bool Held(Activity a) => a.Category == ActivityCategory.Media && _pinned.Contains(a.Id);

    public void ExpireNow() => Mutate(() =>
    {
        var now = _time.GetUtcNow();
        var expired = _live.Values.Where(a => a.IsExpired(now) && !Held(a)).Select(a => a.Id).ToList();
        foreach (var id in expired)
        {
            RemoveInternal(id);
        }
        return expired.Count > 0;
    });

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        _expiryTimer.Dispose();
        Changed = null;
    }

    private void Mutate(Func<bool> change)
    {
        ActivitySnapshot? changed = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            if (change())
            {
                changed = RecomputeLocked();
            }
        }
        Raise(changed);
    }

    private ModulePreference PreferenceFor(string moduleId) =>
        _modulePrefs.TryGetValue(moduleId, out var p) ? p : new ModulePreference();

    private bool RemoveInternal(string id)
    {
        _pinned.Remove(id);
        if (_selectedPrimary == id)
        {
            _selectedPrimary = null;
        }
        return _live.Remove(id);
    }

    private void EnforceCapacity()
    {
        while (_live.Count > _capacity)
        {
            // Evict the least important, oldest, unpinned activity; temporary ones go first.
            var victim = _live.Values
                .Where(a => !_pinned.Contains(a.Id))
                .OrderBy(a => a.IsTemporary ? 0 : 1)
                .ThenBy(a => a.Priority)
                .ThenBy(a => a.Timestamp)
                .FirstOrDefault() ?? _live.Values.OrderBy(a => a.Timestamp).First();
            _logger.LogDebug("Activity capacity reached; evicting {ActivityId}", victim.Id);
            RemoveInternal(victim.Id);
        }
    }

    private ActivitySnapshot? RecomputeLocked()
    {
        var now = _time.GetUtcNow();
        var live = _live.Values.Where(a => !a.IsExpired(now) || Held(a)).ToList();

        var persistent = live.Where(a => !a.IsTemporary)
            .OrderByDescending(a => _pinned.Contains(a.Id))
            .ThenByDescending(a => a.Priority)
            .ThenByDescending(a => a.Timestamp)
            .ToList();
        var temporary = live.Where(a => a.IsTemporary)
            .OrderByDescending(a => a.Priority)
            .ThenByDescending(a => a.Timestamp)
            .ToList();

        var selected = _selectedPrimary is { } sid ? persistent.FirstOrDefault(a => a.Id == sid) : null;
        var bestPersistent = selected ?? persistent.FirstOrDefault();

        Activity? primary;
        if (temporary.Count > 0 && (bestPersistent is null || temporary[0].Priority >= bestPersistent.Priority))
        {
            primary = temporary[0];
        }
        else
        {
            primary = bestPersistent ?? temporary.FirstOrDefault();
        }

        var ordered = (primary is null ? Enumerable.Empty<Activity>() : [primary])
            .Concat(persistent.Where(a => a != primary))
            .Concat(temporary.Where(a => a != primary))
            .ToList();

        var secondary = ordered.Skip(1)
            .Where(a => a.Modes.HasFlag(PresentationModes.Indicator))
            .Take(_maxSecondary)
            .ToList();

        ArmExpiryTimerLocked(now);

        var next = new ActivitySnapshot(primary, secondary, ordered);
        if (SnapshotEquals(_current, next))
        {
            return null;
        }
        _current = next;
        return next;
    }

    private void ArmExpiryTimerLocked(DateTimeOffset now)
    {
        var nextExpiry = _live.Values.Where(a => a.ExpiresAt is not null && !Held(a)).Select(a => a.ExpiresAt!.Value).DefaultIfEmpty().Min();
        if (nextExpiry == default)
        {
            _expiryTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        var due = nextExpiry - now;
        _expiryTimer.Change(due < TimeSpan.Zero ? TimeSpan.Zero : due, Timeout.InfiniteTimeSpan);
    }

    private static bool SnapshotEquals(ActivitySnapshot a, ActivitySnapshot b) =>
        ReferenceEquals(a.Primary, b.Primary)
        && a.Secondary.SequenceEqual(b.Secondary, ReferenceEqualityComparer.Instance)
        && a.All.SequenceEqual(b.All, ReferenceEqualityComparer.Instance);

    private void Raise(ActivitySnapshot? snapshot)
    {
        if (snapshot is not null)
        {
            Changed?.Invoke(this, snapshot);
        }
    }
}
