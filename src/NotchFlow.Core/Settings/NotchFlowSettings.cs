using NotchFlow.Core.Activities;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;

namespace NotchFlow.Core.Settings;

/// <summary>
/// Root of the user's configuration. Persisted as JSON. Bump <see cref="CurrentSchemaVersion"/> and add a
/// migration step in the infrastructure layer whenever a breaking change is made.
/// </summary>
public sealed record NotchFlowSettings
{
    public const int CurrentSchemaVersion = 5;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public GeneralSettings General { get; init; } = new();
    public AppearanceSettings Appearance { get; init; } = new();
    public MotionSettings Motion { get; init; } = new();
    public PositionSettings Position { get; init; } = new();
    public CursorSettings Cursor { get; init; } = new();
    public ActivitySettings Activities { get; init; } = new();
    public Dictionary<string, ModuleSettings> Modules { get; init; } = [];
    public PrivacySettings Privacy { get; init; } = new();
    public AccessibilitySettings Accessibility { get; init; } = new();
    public ClockSettings Clock { get; init; } = new();

    /// <summary>Workspace profiles: which widgets show where. Added in schema 2.</summary>
    public WorkspaceSettings Workspace { get; init; } = new();

    /// <summary>Widget-specific options (clock style, media player, monitoring, integrations). Added in schema 2.</summary>
    public WidgetOptions Widgets { get; init; } = new();

    /// <summary>False until the first-run setup is finished or skipped. Migrated to true for existing users.</summary>
    public bool OnboardingCompleted { get; init; }

    /// <summary>Apply explicit profile overrides to a render snapshot without overwriting global choices.</summary>
    public NotchFlowSettings ForDisplay()
    {
        var profile = Workspace.Active;
        return this with
        {
            Appearance = Appearance with { Theme = profile.Theme ?? Appearance.Theme },
            Motion = Motion with { Preset = profile.Motion ?? Motion.Preset },
            Position = Position with { Monitor = profile.Monitor ?? Position.Monitor },
        };
    }

    public static NotchFlowSettings Default { get; } = new();
}

public enum AppThemeMode
{
    System,
    Dark,
    Light,
}

public sealed record GeneralSettings
{
    public bool LaunchAtSignIn { get; init; }
    public bool ShowTrayIcon { get; init; }

    /// <summary>Hotkey that opens settings. Format: "Ctrl+Alt+N". Works even with the tray icon disabled.</summary>
    public string SettingsHotkey { get; init; } = "Ctrl+Alt+N";

    /// <summary>Hotkey that toggles the island's visibility.</summary>
    public string ToggleHotkey { get; init; } = "Ctrl+Alt+H";

    /// <summary>Hotkey that opens or closes the workspace (all widgets).</summary>
    public string WorkspaceHotkey { get; init; } = "Ctrl+Alt+W";
    public bool SuppressInFullscreen { get; init; } = true;
    public AppThemeMode AppTheme { get; init; } = AppThemeMode.System;
}

public enum ThemeKind
{
    Obsidian,
    Frost,
    Aurora,
    Fluent,
    Midnight,
    Custom,
    Arctic,
    Graphite,
    Cyber,
    Minimal,
    Chromatic,
}

/// <summary>Silhouette of the island, chosen separately for compact and expanded states.</summary>
public enum NotchShape
{
    Capsule,
    FloatingGlass,
    TopAttachedNotch,
    GlassStrip,
    MinimalRectangle,
    SoftPanel,
    SegmentedCluster,
    DeveloperStrip,
    /// <summary>Uses the corner radius sliders in Appearance.</summary>
    Custom,
}

/// <summary>Corner geometry for each notch style, shared by the island and the settings preview.</summary>
public static class NotchGeometry
{
    public static double Radius(NotchShape shape, double height, double custom) => shape switch
    {
        NotchShape.Capsule or NotchShape.SegmentedCluster or NotchShape.FloatingGlass or NotchShape.GlassStrip => height / 2,
        NotchShape.TopAttachedNotch => Math.Min(16, height / 2),
        NotchShape.MinimalRectangle => Math.Min(6, height / 2),
        NotchShape.SoftPanel => Math.Min(18, height / 2),
        NotchShape.DeveloperStrip => Math.Min(4, height / 2),
        _ => Math.Min(custom, height / 2),
    };

    /// <summary>Expanded panels never become circles: cap at a panel-like radius.</summary>
    public static double ExpandedRadius(NotchShape shape, double height, double custom) => shape switch
    {
        NotchShape.Capsule => Math.Min(32, height / 2),
        NotchShape.FloatingGlass => 26,
        NotchShape.TopAttachedNotch => 24,
        NotchShape.GlassStrip => 20,
        NotchShape.MinimalRectangle => 8,
        NotchShape.SoftPanel => 22,
        NotchShape.SegmentedCluster => 18,
        NotchShape.DeveloperStrip => 6,
        _ => Math.Min(custom, height / 2),
    };

    public static bool IsTopAttached(NotchShape shape) => shape == NotchShape.TopAttachedNotch;
}

public sealed record AppearanceSettings
{
    public ThemeKind Theme { get; init; } = ThemeKind.Obsidian;
    public double CompactWidth { get; init; } = 160;
    public double CompactHeight { get; init; } = 38;
    public double ActiveWidth { get; init; } = 300;
    public double ExpandedWidth { get; init; } = 400;
    public double ExpandedHeight { get; init; } = 160;
    public double SliverHeight { get; init; } = 6;
    public double CornerRadius { get; init; } = 19;
    public double ExpandedCornerRadius { get; init; } = 28;

    /// <summary>Only used by <see cref="ThemeKind.Custom"/>; other themes supply their own tokens.</summary>
    public string BackgroundHex { get; init; } = "#000000";
    public string AccentHex { get; init; } = "#7C5CFF";
    public double SurfaceOpacity { get; init; } = 1.0;
    public double BlurIntensity { get; init; }
    public double ShadowIntensity { get; init; } = 0.35;
    public string FontFamily { get; init; } = "Segoe UI Variable Text";
    public double FontSize { get; init; } = 13;
    public bool UseArtworkAccent { get; init; } = true;
    public bool DisableAdvancedEffects { get; init; }
    public NotchShape CompactShape { get; init; } = NotchShape.FloatingGlass;
    public NotchShape ExpandedShape { get; init; } = NotchShape.FloatingGlass;
    public MaterialSettings Material { get; init; } = MaterialCatalog.Preset(MaterialPresetKind.PrismGlass);
    public List<SavedMaterialPreset> SavedMaterials { get; init; } = [];
    public FocusGamingSettings FocusGaming { get; init; } = new();
}

public enum MotionPresetKind
{
    Fluid,
    Snappy,
    Silky,
    Elastic,
    Minimal,
    Reduced,
}

public enum ReducedMotionMode
{
    FollowSystem,
    AlwaysReduce,
    Never,
}

public sealed record MotionSettings
{
    public MotionPresetKind Preset { get; init; } = MotionPresetKind.Fluid;

    /// <summary>Multiplies animation speed. 1 = preset speed; 2 = twice as fast.</summary>
    public double SpeedMultiplier { get; init; } = 1.0;

    /// <summary>Optional overrides of the preset's spring.</summary>
    public double? Stiffness { get; init; }
    public double? DampingRatio { get; init; }
    public ReducedMotionMode ReducedMotion { get; init; } = ReducedMotionMode.FollowSystem;
}

public enum MonitorSelection
{
    Primary,
    CursorActive,
    Specific,
}

public sealed record PositionSettings
{
    public MonitorSelection Monitor { get; init; } = MonitorSelection.Primary;

    /// <summary>Device id used when <see cref="Monitor"/> is <see cref="MonitorSelection.Specific"/>.</summary>
    public string? MonitorDeviceId { get; init; }
    public double TopMargin { get; init; } = 10;

    /// <summary>Horizontal offset from the top-centre anchor, in DIPs.</summary>
    public double HorizontalOffset { get; init; }

    /// <summary>Per-monitor anchors saved after the user drags the island. Key = monitor device id.</summary>
    public Dictionary<string, double> SavedHorizontalOffsets { get; init; } = [];

    /// <summary>When true, dragging the island is disabled to prevent accidental moves.</summary>
    public bool IsLocked { get; init; }
}

public enum IdleMode
{
    FixedNotch,
    TopEdgeReveal,
    Magnetic,
    FollowCursor,
    ProximityActivation,
    FloatingAmbient,
    Hidden,
}

public sealed record CursorSettings
{
    public IdleMode IdleMode { get; init; } = IdleMode.FixedNotch;
    public double OffsetX { get; init; } = 24;
    public double OffsetY { get; init; } = 28;

    /// <summary>0..1: how far the magnetic mode pulls toward the cursor.</summary>
    public double AttractionStrength { get; init; } = 0.25;

    /// <summary>0..1: spring stiffness scale for following.</summary>
    public double TrackingSpeed { get; init; } = 0.5;
    public double IdleTimeoutSeconds { get; init; } = 8;
    public double ActivationDistance { get; init; } = 120;
    public bool ReturnToAnchorWhenStill { get; init; } = true;
}

public sealed record ActivitySettings
{
    public double TemporaryDurationSeconds { get; init; } = 2.2;
    public double ActiveAutoCollapseSeconds { get; init; } = 4;
    public int MaxSecondaryIndicators { get; init; } = 2;
}

public sealed record ModuleSettings
{
    public bool Enabled { get; init; } = true;
    public ActivityPriority? Priority { get; init; }
    public Dictionary<string, string> Values { get; init; } = [];
}

public sealed record PrivacySettings
{
    /// <summary>Opt-in release checks. Weather and other integrations have separate controls.</summary>
    public bool CheckForUpdates { get; init; }
    public bool IncludePrereleases { get; init; }
}

public sealed record AccessibilitySettings
{
    public bool FollowHighContrast { get; init; } = true;
    public bool AnnounceActivities { get; init; } = true;
    public double TextScale { get; init; } = 1.0;
}

public sealed record ClockSettings
{
    public bool Use24Hour { get; init; }
    public bool ShowSeconds { get; init; }
    public List<string> AdditionalTimeZones { get; init; } = [];
}
