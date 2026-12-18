using NotchFlow.Core.Activities;

namespace NotchFlow.Core.Widgets;

/// <summary>Where a widget can be shown.</summary>
[Flags]
public enum WidgetPresentation
{
    None = 0,
    /// <summary>A small indicator in the compact island strip.</summary>
    Compact = 1,
    /// <summary>The contextual detail view the island expands into when the widget's activity is clicked.</summary>
    Expanded = 2,
    /// <summary>A card in the workspace (control centre).</summary>
    Workspace = 4,
    All = Compact | Expanded | Workspace,
}

public enum WidgetCategory
{
    Essentials,
    Media,
    System,
    Developer,
    Productivity,
}

/// <summary>How a widget card is laid out. Each widget declares which ones it supports.</summary>
[Flags]
public enum WidgetLayoutStyle
{
    None = 0,
    IconAndText = 1,
    TextOnly = 2,
    IconOnly = 4,
    Metric = 8,
    Graph = 16,
    Progress = 32,
    Detailed = 64,
}

/// <summary>Card size in the workspace grid (columns × rows of the base cell).</summary>
public enum WidgetSize
{
    Small,
    Medium,
    Wide,
    Large,
}

/// <summary>Static description of a widget: what it is, where it can appear, what it supports.</summary>
public sealed record WidgetDescriptor(
    string Id,
    string ModuleId,
    string Name,
    string Description,
    WidgetCategory Category,
    string Glyph,
    WidgetPresentation Presentations,
    WidgetLayoutStyle Layouts,
    WidgetLayoutStyle DefaultLayout,
    WidgetSize DefaultSize,
    ActivityCategory? ActivityCategory,
    string? MetricColorHex = null)
{
    public bool Supports(WidgetPresentation p) => (Presentations & p) == p;

    public bool SupportsLayout(WidgetLayoutStyle l) => (Layouts & l) == l;
}

/// <summary>
/// Every built-in widget. Modules run independently; widgets are how users see them.
/// Separating the two is what lets an enabled module be discoverable even with no live activity.
/// </summary>
public static class WidgetCatalog
{
    public const string Weather = "weather";
    public const string Clock = "clock";
    public const string Media = "media";
    public const string Volume = "volume";
    public const string Battery = "battery";
    public const string Brightness = "brightness";
    public const string Timer = "timer";
    public const string Cpu = "cpu";
    public const string Memory = "memory";
    public const string Gpu = "gpu";
    public const string Storage = "storage";
    public const string Network = "network";
    public const string Apps = "apps";
    public const string Docker = "docker";
    public const string DevServers = "devservers";
    public const string Git = "git";

    private const WidgetLayoutStyle MetricLayouts = WidgetLayoutStyle.Metric | WidgetLayoutStyle.Graph | WidgetLayoutStyle.Progress
        | WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Detailed;

    public static IReadOnlyList<WidgetDescriptor> All { get; } =
    [
        new(Clock, "clock", "Clock", "Time, date and world clocks.", WidgetCategory.Essentials, "\uE823",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.TextOnly | WidgetLayoutStyle.Detailed,
            WidgetLayoutStyle.TextOnly, WidgetSize.Medium, ActivityCategory.Clock),
        new(Weather, Weather, "Weather", "Current conditions and forecasts from Open-Meteo.", WidgetCategory.Essentials, "\uE706",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Detailed, WidgetLayoutStyle.Detailed, WidgetSize.Large, null),
        new(Media, "media", "Now playing", "Music and video from apps that publish to Windows media controls.", WidgetCategory.Media, "\uE8D6",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Detailed | WidgetLayoutStyle.Progress,
            WidgetLayoutStyle.Detailed, WidgetSize.Wide, ActivityCategory.Media),
        new(Volume, "volume", "Volume", "Master volume and mute.", WidgetCategory.Essentials, "\uE767",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Progress, WidgetLayoutStyle.Progress, WidgetSize.Small, ActivityCategory.Volume),
        new(Battery, "battery", "Battery", "Charge, charging state and power mode.", WidgetCategory.Essentials, "\uE83F",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Metric | WidgetLayoutStyle.Progress,
            WidgetLayoutStyle.Metric, WidgetSize.Small, ActivityCategory.Battery),
        new(Brightness, "brightness", "Brightness", "Built-in display brightness where Windows allows it.", WidgetCategory.Essentials, "\uE706",
            WidgetPresentation.Expanded | WidgetPresentation.Workspace, WidgetLayoutStyle.Progress, WidgetLayoutStyle.Progress, WidgetSize.Small, ActivityCategory.Brightness),
        new(Timer, "timer", "Timers", "Countdown, stopwatch and Pomodoro focus sessions.", WidgetCategory.Productivity, "\uE916",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Progress | WidgetLayoutStyle.Detailed,
            WidgetLayoutStyle.Detailed, WidgetSize.Medium, ActivityCategory.Timer),
        new(Cpu, "system", "CPU", "Processor utilisation, per-core load and top processes.", WidgetCategory.System, "\uE950",
            WidgetPresentation.All, MetricLayouts, WidgetLayoutStyle.Graph, WidgetSize.Medium, null, "#A78BFA"),
        new(Memory, "system", "Memory", "Physical, committed and per-app memory.", WidgetCategory.System, "\uE964",
            WidgetPresentation.All, MetricLayouts, WidgetLayoutStyle.Progress, WidgetSize.Medium, null, "#34D399"),
        new(Gpu, "system", "GPU", "GPU engine load and video memory where Windows reports it.", WidgetCategory.System, "\uE7F4",
            WidgetPresentation.All, MetricLayouts, WidgetLayoutStyle.Graph, WidgetSize.Medium, null, "#F472B6"),
        new(Storage, "system", "Storage", "Drive capacity and disk throughput.", WidgetCategory.System, "\uEDA2",
            WidgetPresentation.All, MetricLayouts, WidgetLayoutStyle.Detailed, WidgetSize.Medium, null, "#FBBF24"),
        new(Network, "system", "Network", "Download and upload throughput.", WidgetCategory.System, "\uE968",
            WidgetPresentation.All, MetricLayouts, WidgetLayoutStyle.Graph, WidgetSize.Medium, null, "#60A5FA"),
        new(Apps, "apps", "Applications", "Running apps grouped with their processes and resource use.", WidgetCategory.Developer, "\uE71D",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Detailed, WidgetLayoutStyle.Detailed, WidgetSize.Large, null),
        new(Docker, "docker", "Docker", "Containers, health and resource use from Docker Engine.", WidgetCategory.Developer, "\uE7B8",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Metric | WidgetLayoutStyle.Detailed,
            WidgetLayoutStyle.Detailed, WidgetSize.Large, null, "#60A5FA"),
        new(DevServers, "devservers", "Dev servers", "Status of local services you configure.", WidgetCategory.Developer, "\uE774",
            WidgetPresentation.All, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Detailed, WidgetLayoutStyle.Detailed, WidgetSize.Medium, null),
        new(Git, "git", "Git", "Branch and uncommitted changes for repositories you choose.", WidgetCategory.Developer, "\uE8AD",
            WidgetPresentation.Compact | WidgetPresentation.Workspace, WidgetLayoutStyle.IconAndText | WidgetLayoutStyle.Detailed,
            WidgetLayoutStyle.Detailed, WidgetSize.Medium, null),
    ];

    private static readonly Dictionary<string, WidgetDescriptor> ById = All.ToDictionary(w => w.Id, StringComparer.Ordinal);

    public static WidgetDescriptor? Find(string id) => ById.GetValueOrDefault(id);

    /// <summary>The widget that a clicked activity expands into.</summary>
    public static WidgetDescriptor? ForActivity(Activity activity) => activity.Category switch
    {
        Activities.ActivityCategory.Notification or Activities.ActivityCategory.Custom or Activities.ActivityCategory.System or Activities.ActivityCategory.Progress
            => All.FirstOrDefault(w => w.ModuleId == activity.SourceModuleId),
        _ => All.FirstOrDefault(w => w.ActivityCategory == activity.Category)
             ?? All.FirstOrDefault(w => w.ModuleId == activity.SourceModuleId),
    };
}
