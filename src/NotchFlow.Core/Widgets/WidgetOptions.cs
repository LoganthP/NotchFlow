namespace NotchFlow.Core.Widgets;

public enum ClockStyle
{
    Minimal,
    Large,
    Monospaced,
    Analog,
    Ring,
    WithDate,
    WithSeconds,
    DualTimeZone,
    World,
    WithMetrics,
    Flip,
    Orbital,
    Retro,
    Gradient,
    Developer,
    Calendar,
    Weather,
    Glass,
    Celestial,
    Custom,
}

public enum DeveloperClockVariant
{
    TerminalGreen,
    NeonCyan,
    Monochrome,
    Amber,
    Custom,
}

public enum ClockWeatherOrder
{
    ClockFirst,
    WeatherFirst,
    Stacked,
}

public enum ClockAlignment
{
    Left,
    Center,
    Right,
}

public enum ClockIconPosition { Left, Right, Above, Below }
public enum ClockIcon { Minimal, Analog, Animated, Custom }

public sealed record ClockOptions
{
    public ClockStyle Style { get; init; } = ClockStyle.WithDate;
    public string Zone { get; init; } = "";
    public string Locale { get; init; } = "";
    public bool ShowPeriod { get; init; } = true;
    public bool ShowDate { get; init; } = true;
    public bool ShowWeekday { get; init; } = true;
    public bool ShowIcon { get; init; } = true;
    public ClockIcon Icon { get; init; }
    public ClockIconPosition IconPosition { get; init; }
    public string CustomIcon { get; init; } = "★";
    public double CompactSize { get; init; } = 13;
    public double Gap { get; init; } = 8;
    public bool AutoWidth { get; init; } = true;
    public bool Use24Hour { get; init; }
    public bool ShowSeconds { get; init; }
    public bool LeadingZero { get; init; }
    public string Separator { get; init; } = ":";
    public string DateFormat { get; init; } = "ddd d MMM";
    public double TimeSize { get; init; } = 34;
    public double SecondsSize { get; init; } = 16;
    public FontWeightKind Weight { get; init; } = FontWeightKind.SemiBold;
    public double LetterSpacing { get; init; }
    public ClockAlignment Alignment { get; init; } = ClockAlignment.Center;
    public string? FontFamily { get; init; }
    public List<string> TimeZones { get; init; } = [];

    // Design-specific customization (analog dial, orbital glow, flip cards, developer terminal, gradient, celestial, combined)
    public string? FaceColorHex { get; init; }
    public string? HandColorHex { get; init; }
    public string? MarkerColorHex { get; init; }
    public string? BackgroundColorHex { get; init; }
    public string? SecondaryAccentHex { get; init; }
    public bool ShowGlassReflection { get; init; } = true;
    public bool ShowOrbitalGlow { get; init; } = true;
    public bool ShowParticles { get; init; } = true;
    public bool DaylightAware { get; init; } = true;
    public bool SegmentedDigits { get; init; }
    public bool ShowSystemUptime { get; init; } = true;
    public DeveloperClockVariant DeveloperVariant { get; init; } = DeveloperClockVariant.TerminalGreen;
    public bool AnimateGradient { get; init; } = true;
    public bool ShowSmoothSeconds { get; init; } = true;
    public ClockWeatherOrder CombinedOrder { get; init; } = ClockWeatherOrder.ClockFirst;
    public bool CombinedShowClock { get; init; } = true;
    public bool CombinedShowWeather { get; init; } = true;
    public bool CombinedShowHighLow { get; init; } = true;
}

public enum MediaLayoutPreset
{
    MinimalHorizontal,
    ArtworkFocused,
    Compact,
    Detailed,
    WideBanner,
    Glass,
    Monochrome,
}

public enum ArtworkShape
{
    Rounded,
    Square,
    Circle,
}

public enum ProgressStyle
{
    Wave,
    Line,
    Thick,
    Dots,
    Hidden,
}

public sealed record MediaOptions
{
    public MediaLayoutPreset Layout { get; init; } = MediaLayoutPreset.Detailed;
    public double PauseSeconds { get; init; } = 5;
    public bool KeepPaused { get; init; }
    public double ArtworkOpacity { get; init; } = 1;
    public bool ArtworkRight { get; init; }
    public bool ShowAlbum { get; init; } = true;
    public bool ShowArtwork { get; init; } = true;
    public double ArtworkSize { get; init; } = 96;
    public ArtworkShape ArtworkShape { get; init; } = ArtworkShape.Rounded;
    public bool ArtworkBackground { get; init; } = true;
    public bool ShowSourceIcon { get; init; } = true;
    public bool ShowWaveform { get; init; } = true;
    public bool CompactProgress { get; init; } = true;
    public ProgressStyle Progress { get; init; } = ProgressStyle.Wave;
    public double ControlSize { get; init; } = 40;
    public double TitleSize { get; init; } = 16;
    public FontWeightKind TitleWeight { get; init; } = FontWeightKind.SemiBold;
    public bool Marquee { get; init; }
}

public enum ThroughputUnit
{
    BytesPerSecond,
    BitsPerSecond,
}

public sealed record MonitoringOptions
{
    /// <summary>Sampling interval while a metric widget is visible.</summary>
    public double VisibleIntervalSeconds { get; init; } = 1;

    /// <summary>Sampling interval while only background alerts need data (0 = stop when hidden).</summary>
    public double BackgroundIntervalSeconds { get; init; } = 5;
    public double ProcessIntervalSeconds { get; init; } = 3;
    public double HistorySeconds { get; init; } = 120;
    public ThroughputUnit NetworkUnit { get; init; } = ThroughputUnit.BytesPerSecond;
    public bool NormalizeProcessCpuToAllCores { get; init; } = true;
    public List<string> Drives { get; init; } = [];
    public string? NetworkInterface { get; init; }

    public double CpuAlertPercent { get; init; } = 90;
    public double MemoryAlertPercent { get; init; } = 90;
    public double AlertSustainSeconds { get; init; } = 10;
    public bool CpuAlerts { get; init; }
    public bool MemoryAlerts { get; init; }

    public double GraphLineThickness { get; init; } = 1.5;
    public double GraphFillOpacity { get; init; } = 0.18;
    public bool GraphGrid { get; init; }
    public double WarningPercent { get; init; } = 75;
    public double CriticalPercent { get; init; } = 90;
}

public sealed record DockerOptions
{
    public bool Enabled { get; init; } = true;

    /// <summary>Docker Engine endpoint. Default is Docker Desktop's named pipe.</summary>
    public string Endpoint { get; init; } = "npipe://./pipe/docker_engine";
    public double IntervalSeconds { get; init; } = 5;
    public bool StatsWhenVisible { get; init; } = true;
    public bool NotifyUnhealthy { get; init; } = true;
    public bool AllowContainerActions { get; init; } = true;
}

public sealed record DevServer
{
    public required string Name { get; init; }
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; }
    public string? HealthPath { get; init; }
    public bool UseHttps { get; init; }
}

public sealed record DevServerOptions
{
    public List<DevServer> Servers { get; init; } = [];
    public double IntervalSeconds { get; init; } = 10;
    public bool NotifyDown { get; init; } = true;
}

public sealed record GitOptions
{
    public List<string> Repositories { get; init; } = [];
    public double IntervalSeconds { get; init; } = 30;
}

public sealed record AppsOptions
{
    /// <summary>App definition ids to watch. Empty = all known developer and AI apps.</summary>
    public List<string> Watched { get; init; } = [];
    public bool ShowOtherApps { get; init; } = true;
    public int MaxGroups { get; init; } = 12;
}

public enum WeatherIllustrationStyle
{
    Minimal,
    Illustrated,
    Soft3D,
    Atmospheric,
    Compact,
    Detailed,
}

public enum WeatherIllustrationPlacement
{
    Left,
    Right,
    Above,
    Background,
}

public sealed record WeatherLocation(
    string Id,
    string Name,
    string? Region,
    string? Country,
    double Latitude,
    double Longitude,
    bool IsAutomatic = false)
{
    public string DisplayName => string.Join(", ", new[] { Name, Region, Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public sealed record WeatherOptions
{
    /// <summary>Legacy "Name | lat | lon" field retained only for migration and optional advanced coordinate entry.</summary>
    public string Locations { get; init; } = "";
    public bool UseAutomaticLocation { get; init; } = true;
    public bool AutoLocationDecided { get; init; }
    public Platform.LocationPermissionState PermissionStatus { get; init; } = Platform.LocationPermissionState.Unknown;
    public WeatherLocation? DetectedLocation { get; init; }
    public DateTimeOffset? DetectedLocationUpdatedAt { get; init; }
    public List<WeatherLocation> SavedLocations { get; init; } = [];
    public string? PrimaryLocationId { get; init; }
    public bool Fahrenheit { get; init; }
    public bool Animated { get; init; } = true;
    public WeatherIllustrationStyle Style { get; init; } = WeatherIllustrationStyle.Soft3D;
    public WeatherIllustrationPlacement Placement { get; init; } = WeatherIllustrationPlacement.Left;
    public double AnimationIntensity { get; init; } = 1.0;
    public double AnimationSpeed { get; init; } = 1.0;
    public double IllustrationScale { get; init; } = 1.0;
    public bool ShowBackground { get; init; } = true;
    public bool ShowLocation { get; init; } = true;
    public bool ShowCondition { get; init; } = true;
    public bool ShowHighLow { get; init; } = true;
    public bool ShowDetails { get; init; } = true;
    public int Minutes { get; init; } = 30;
    public int Days { get; init; } = 5;
}

/// <summary>User-saved personal preset for a clock or weather design.</summary>
public sealed record DesignPreset(
    string Id,
    string Name,
    string WidgetId,
    ClockOptions? Clock = null,
    WeatherOptions? Weather = null);

public sealed record WidgetOptions
{
    public WeatherOptions Weather { get; init; } = new();
    public ClockOptions Clock { get; init; } = new();
    public MediaOptions Media { get; init; } = new();
    public MonitoringOptions Monitoring { get; init; } = new();
    public DockerOptions Docker { get; init; } = new();
    public DevServerOptions DevServers { get; init; } = new();
    public GitOptions Git { get; init; } = new();
    public AppsOptions Apps { get; init; } = new();
    public List<DesignPreset> CustomPresets { get; init; } = [];
    public List<string> HiddenGalleryDesigns { get; init; } = [];
}
