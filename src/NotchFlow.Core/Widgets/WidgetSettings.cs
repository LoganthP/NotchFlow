using NotchFlow.Core.Activities;

namespace NotchFlow.Core.Widgets;

public enum WidgetVisibilityRule
{
    /// <summary>Shown wherever it is placed.</summary>
    Always,
    /// <summary>Only while its module has a live activity (music playing, timer running).</summary>
    WhenActive,
    /// <summary>Only while its metric is above <see cref="WidgetConfig.Threshold"/>.</summary>
    AboveThreshold,
    /// <summary>Only while the app named in <see cref="WidgetConfig.AppName"/> is running.</summary>
    WhenAppRunning,
    /// <summary>Never shown (kept in the layout so it can be restored).</summary>
    Hidden,
}

public enum WidgetInteraction
{
    ExpandOnClick,
    OpenWorkspace,
    OpenApp,
    None,
}

public enum GraphStyle
{
    Default,
    Sparkline,
    Area,
    Ring,
    Bar,
    Number,
    Line,
    VerticalBars,
    Segmented,
    Detailed,
    SplitThroughput,
}

public enum FontWeightKind
{
    Default,
    Light,
    Regular,
    SemiBold,
    Bold,
}

/// <summary>Per-widget appearance overrides. Null means "use the theme".</summary>
public sealed record WidgetAppearance
{
    public string? AccentHex { get; init; }
    public string? BackgroundHex { get; init; }
    public double? SurfaceOpacity { get; init; }
    public double? CornerRadius { get; init; }
    public double? Padding { get; init; }
    public double? FontSize { get; init; }
    public FontWeightKind FontWeight { get; init; }
    public string? FontFamily { get; init; }
    public bool ShowLabel { get; init; } = true;
    public bool ShowIcon { get; init; } = true;
    public double? IconSize { get; init; }
    public GraphStyle Graph { get; init; }
    public double? LineThickness { get; init; }
    public double? FillOpacity { get; init; }
    public double? RefreshSeconds { get; init; }
    public string? WarningColor { get; init; }
    public string? CriticalColor { get; init; }
    public double? ChartHeight { get; init; }
    public double? HistorySeconds { get; init; }
    public int Precision { get; init; }
    public double? WarningPercent { get; init; }
    public double? CriticalPercent { get; init; }
    public bool ShowGrid { get; init; }
    public Theming.MaterialPresetKind? MaterialOverride { get; init; }
    public double? TransparencyOverride { get; init; }
}

public enum WorkspaceLayoutMode
{
    HorizontalRow,
    MultiRow,
    VerticalColumn,
    CompactGrid,
    Adaptive,
}

public enum WorkspaceOverflowMode
{
    Wrap,
    HorizontalScroll,
    ScaleDown,
    HideOptional,
    ExpandVertically,
}

public enum WorkspaceAlignment
{
    Left,
    Center,
    Right,
    Stretch,
}

public enum CompactClickBehavior
{
    ContextualDetail,
    UnifiedWorkspace,
}

public sealed record WorkspaceLayoutOptions
{
    public WorkspaceLayoutMode Mode { get; init; } = WorkspaceLayoutMode.HorizontalRow;
    public WorkspaceOverflowMode Overflow { get; init; } = WorkspaceOverflowMode.Wrap;
    public WorkspaceAlignment Alignment { get; init; } = WorkspaceAlignment.Center;
    public double WidgetSpacing { get; init; } = 10;
    public double OuterPadding { get; init; } = 12;
    public double InternalPadding { get; init; } = 12;
    public bool ShowSeparators { get; init; }
    public bool AutoResize { get; init; } = true;
}

/// <summary>How one widget behaves and looks inside a workspace profile.</summary>
public sealed record WidgetConfig
{
    public bool Pinned { get; init; }
    public WidgetSize? Size { get; init; }
    public double? CustomWidth { get; init; }
    public double? CustomHeight { get; init; }
    public WidgetLayoutStyle Layout { get; init; }
    public WidgetVisibilityRule Visibility { get; init; }
    public double? Threshold { get; init; }
    public string? AppName { get; init; }
    public bool HideInFullscreen { get; init; }
    public WidgetInteraction Interaction { get; init; }
    public ActivityPriority? Priority { get; init; }
    public bool Notifications { get; init; } = true;
    public WidgetAppearance Appearance { get; init; } = new();
}

/// <summary>A named arrangement of widgets: which appear in the compact strip and the workspace, in what order.</summary>
public sealed record WorkspaceProfile
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Glyph { get; init; } = "\uE80F";
    public List<TriggerRule> Triggers { get; init; } = [];
    public Settings.ThemeKind? Theme { get; init; }
    public Settings.MotionPresetKind? Motion { get; init; }
    public Settings.MonitorSelection? Monitor { get; init; }
    public string? Accent { get; init; }
    public string IdleWidget { get; init; } = WidgetCatalog.Clock;
    public string? Description { get; init; }
    public bool Favorite { get; init; }
    public bool Hidden { get; init; }
    public bool BuiltIn { get; init; }
    public List<string> CompactWidgets { get; init; } = [];
    public List<string> WorkspaceWidgets { get; init; } = [];
    public int MaxCompactIndicators { get; init; } = 3;
    public WorkspaceLayoutOptions Layout { get; init; } = new();
    public Dictionary<string, WidgetConfig> Widgets { get; init; } = [];

    public WidgetConfig ConfigFor(string widgetId) => Widgets.GetValueOrDefault(widgetId) ?? new WidgetConfig();
}

/// <summary>Switches profile automatically when an app is in the foreground or at a time of day.</summary>
public sealed record ProfileSwitchRule
{
    public required string ProfileId { get; init; }
    public string? WhenAppRunning { get; init; }
    public TimeOnly? From { get; init; }
    public TimeOnly? To { get; init; }
}

public sealed record WorkspaceSettings
{
    public string? DefaultProfileId { get; init; }
    public string ActiveProfileId { get; init; } = ProfilePresets.DefaultId;
    public List<WorkspaceProfile> Profiles { get; init; } = ProfilePresets.All();
    public bool AutoSwitch { get; init; }
    public List<ProfileSwitchRule> SwitchRules { get; init; } = [];

    /// <summary>Only Critical activities may expand the island while on.</summary>
    public bool DoNotDisturb { get; init; }

    /// <summary>Default behavior when clicking the compact island: open focused widget detail or unified workspace.</summary>
    public CompactClickBehavior CompactClick { get; init; } = CompactClickBehavior.ContextualDetail;

    /// <summary>Workspace panel size limits (DIPs).</summary>
    public double MaxWidth { get; init; } = 960;
    public double MaxHeight { get; init; } = 520;

    public WorkspaceProfile Active => Profiles.FirstOrDefault(p => p.Id == ActiveProfileId) ?? Profiles[0];
}

/// <summary>Built-in profiles. Users can duplicate and edit them; edits are saved as their own copy.</summary>
public static class ProfilePresets
{
    public const string DefaultId = "everyday";

    public static List<WorkspaceProfile> All() =>
    [
        Make(DefaultId, "Everyday", "\uE80F", [WidgetCatalog.Clock, WidgetCatalog.Media, WidgetCatalog.Battery],
            [WidgetCatalog.Media, WidgetCatalog.Clock, WidgetCatalog.Timer, WidgetCatalog.Volume, WidgetCatalog.Battery,
             WidgetCatalog.Cpu, WidgetCatalog.Memory, WidgetCatalog.Network, WidgetCatalog.Brightness, WidgetCatalog.Apps]),
        Make("minimal", "Minimal", "\uE73F", [WidgetCatalog.Clock, WidgetCatalog.Battery],
            [WidgetCatalog.Clock, WidgetCatalog.Battery, WidgetCatalog.Volume]),
        Make("music", "Music", "\uE8D6", [WidgetCatalog.Media],
            [WidgetCatalog.Media, WidgetCatalog.Volume, WidgetCatalog.Clock]),
        Make("developer", "Developer", "\uE943", [WidgetCatalog.Cpu, WidgetCatalog.Memory, WidgetCatalog.Docker],
            [WidgetCatalog.Cpu, WidgetCatalog.Memory, WidgetCatalog.Network, WidgetCatalog.Apps, WidgetCatalog.Git,
             WidgetCatalog.DevServers, WidgetCatalog.Docker, WidgetCatalog.Media], maxCompact: 4),
        Make("devops", "DevOps", "\uE968", [WidgetCatalog.Docker, WidgetCatalog.Cpu, WidgetCatalog.Network],
            [WidgetCatalog.Docker, WidgetCatalog.Cpu, WidgetCatalog.Memory, WidgetCatalog.Network, WidgetCatalog.Storage,
             WidgetCatalog.DevServers], maxCompact: 4),
        Make("productivity", "Productivity", "\uE916", [WidgetCatalog.Clock, WidgetCatalog.Timer],
            [WidgetCatalog.Clock, WidgetCatalog.Timer, WidgetCatalog.Media, WidgetCatalog.Apps]),
        Make("performance", "System performance", "\uE9D9", [WidgetCatalog.Cpu, WidgetCatalog.Memory, WidgetCatalog.Gpu],
            [WidgetCatalog.Cpu, WidgetCatalog.Gpu, WidgetCatalog.Memory, WidgetCatalog.Storage, WidgetCatalog.Network, WidgetCatalog.Apps],
            maxCompact: 4),
    ];

    private static WorkspaceProfile Make(string id, string name, string glyph, List<string> compact, List<string> workspace, int maxCompact = 3) =>
        new() { Id = id, Name = name, Glyph = glyph, BuiltIn = true, CompactWidgets = compact, WorkspaceWidgets = workspace, MaxCompactIndicators = maxCompact };

    /// <summary>Copies a profile under a new id so a built-in can be customised without losing the original.</summary>
    public static WorkspaceProfile Duplicate(WorkspaceProfile source, string newName)
    {
        var id = "custom-" + Guid.NewGuid().ToString("N")[..8];
        return source with
        {
            Id = id,
            Name = newName,
            BuiltIn = false,
            Hidden = false,
            Favorite = false,
            Triggers = [.. source.Triggers.Select(rule => rule with { Id = Guid.NewGuid().ToString("N") })],
            CompactWidgets = [.. source.CompactWidgets],
            WorkspaceWidgets = [.. source.WorkspaceWidgets],
            Widgets = new Dictionary<string, WidgetConfig>(source.Widgets),
        };
    }
}

/// <summary>
/// Optional automatic profile switching. Rules are checked in order; the first whose conditions hold wins.
/// Returns null when no rule matches, so a manual choice is never overridden by "nothing applies".
/// </summary>
public static class ProfileSwitcher
{
    public static ProfileSwitchRule? Match(WorkspaceSettings w, ISet<string> runningApps, TimeOnly now)
    {
        if (!w.AutoSwitch)
        {
            return null;
        }
        foreach (var r in w.SwitchRules)
        {
            if (w.Profiles.All(p => p.Id != r.ProfileId))
            {
                continue;
            }
            if (r.WhenAppRunning is null && r.From is null && r.To is null)
            {
                continue; // a rule with no condition would pin the profile forever
            }
            var appOk = r.WhenAppRunning is not { Length: > 0 } app || runningApps.Contains(app);
            var timeOk = r.From is not { } from || r.To is not { } to || (from <= to ? now >= from && now < to : now >= from || now < to);
            if (appOk && timeOk)
            {
                return r;
            }
        }
        return null;
    }
}
