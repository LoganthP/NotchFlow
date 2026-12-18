namespace NotchFlow.Core.Activities;

public enum ActivityCategory
{
    Media,
    Volume,
    Brightness,
    Battery,
    Timer,
    Clock,
    Notification,
    Progress,
    System,
    Custom,
}

/// <summary>Base priority. Gaps leave room for later fine-grained levels without renumbering.</summary>
public enum ActivityPriority
{
    Ambient = 0,
    Low = 10,
    Normal = 20,
    High = 30,
    Urgent = 40,
    Critical = 50,
}

/// <summary>Temporary activities end on their own (volume HUD); persistent ones live until the module ends them.</summary>
public enum PersistencePolicy
{
    Temporary,
    Persistent,
}

[Flags]
public enum PresentationModes
{
    None = 0,
    Indicator = 1,
    Compact = 2,
    Active = 4,
    Expanded = 8,
    All = Indicator | Compact | Active | Expanded,
}

/// <summary>A user-invokable action. Modules execute it; the UI only renders it.</summary>
public sealed record ActivityAction(string Id, string Label, string? IconGlyph = null, bool IsEnabled = true);

/// <summary>
/// One unit of live information shown by the island. Immutable: modules publish a new instance to update it.
/// </summary>
public sealed record Activity
{
    public required string Id { get; init; }
    public required string SourceModuleId { get; init; }
    public required ActivityCategory Category { get; init; }
    public ActivityPriority Priority { get; init; } = ActivityPriority.Normal;
    public required string Title { get; init; }
    public string? Subtitle { get; init; }

    /// <summary>Key into the artwork cache (never raw image bytes, so records stay cheap to compare).</summary>
    public string? ArtworkKey { get; init; }
    public string? IconGlyph { get; init; }

    /// <summary>0..1, or null when progress is unknown.</summary>
    public double? Progress { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public IReadOnlyList<ActivityAction> Actions { get; init; } = [];
    public PersistencePolicy Persistence { get; init; } = PersistencePolicy.Persistent;
    public PresentationModes Modes { get; init; } = PresentationModes.All;

    /// <summary>Activities from the same module with the same key replace each other.</summary>
    public string? ReplacementKey { get; init; }

    /// <summary>Activities with the same group key are collapsed into one entry with a count.</summary>
    public string? GroupKey { get; init; }
    public int GroupCount { get; init; } = 1;

    /// <summary>Accent colour hint as #RRGGBB, e.g. derived from album art.</summary>
    public string? AccentHex { get; init; }

    public bool IsTemporary => Persistence == PersistencePolicy.Temporary;

    public bool IsExpired(DateTimeOffset now) => ExpiresAt is { } e && now >= e;

    /// <summary>True when the visible content is the same, ignoring timestamps. Used for duplicate suppression.</summary>
    public bool HasSameContentAs(Activity other) =>
        Id == other.Id
        && SourceModuleId == other.SourceModuleId
        && Category == other.Category
        && Priority == other.Priority
        && Title == other.Title
        && Subtitle == other.Subtitle
        && ArtworkKey == other.ArtworkKey
        && IconGlyph == other.IconGlyph
        && Nullable.Equals(Progress, other.Progress)
        && Persistence == other.Persistence
        && Modes == other.Modes
        && GroupCount == other.GroupCount
        && AccentHex == other.AccentHex
        && Actions.SequenceEqual(other.Actions);
}
