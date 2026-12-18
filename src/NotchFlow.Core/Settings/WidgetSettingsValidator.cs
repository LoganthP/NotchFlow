using System.Globalization;
using System.Text.RegularExpressions;
using NotchFlow.Core.Widgets;

namespace NotchFlow.Core.Settings;

/// <summary>
/// Validation for workspace profiles and widget options. Like the rest of the settings, imported values are
/// untrusted: unknown widget ids are dropped, numbers are clamped, and the layout can never become empty
/// or reference a profile that does not exist.
/// </summary>
public static partial class WidgetSettingsValidator
{
    public const int MaxProfiles = 24;
    public const int MaxDevServers = 16;
    public const int MaxRepositories = 8;

    public static WorkspaceSettings Validate(WorkspaceSettings? input, List<ValidationIssue> issues)
    {
        var w = input ?? new WorkspaceSettings();
        var profiles = new List<WorkspaceProfile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in (w.Profiles ?? []).Take(MaxProfiles))
        {
            if (p is null || string.IsNullOrWhiteSpace(p.Id) || !ProfileId().IsMatch(p.Id) || !seen.Add(p.Id))
            {
                issues.Add(new("Workspace.Profiles", "Invalid or duplicate profile id; profile dropped."));
                continue;
            }
            profiles.Add(ValidateProfile(p, issues));
        }

        // Built-in presets are always available, even if an imported file removed them.
        foreach (var preset in ProfilePresets.All().Where(b => !seen.Contains(b.Id)))
        {
            profiles.Add(preset);
        }

        var active = profiles.Any(p => p.Id == w.ActiveProfileId) ? w.ActiveProfileId : ProfilePresets.DefaultId;
        if (active != w.ActiveProfileId)
        {
            issues.Add(new("Workspace.ActiveProfileId", "Unknown profile; switched to the default."));
        }

        var rules = (w.SwitchRules ?? [])
            .Where(r => r is not null && profiles.Any(p => p.Id == r.ProfileId))
            .Select(r => r with { WhenAppRunning = Trim(r.WhenAppRunning, 64) })
            .Take(16)
            .ToList();

        return w with
        {
            Profiles = profiles.Select(p => p.Hidden && p.Id == active ? p with { Hidden = false } : p).ToList(),
            DefaultProfileId = profiles.Any(p => !p.Hidden && p.Id == w.DefaultProfileId) ? w.DefaultProfileId : null,
            ActiveProfileId = active,
            SwitchRules = rules,
            CompactClick = Enum.IsDefined(w.CompactClick) ? w.CompactClick : CompactClickBehavior.ContextualDetail,
            MaxWidth = Clamp("Workspace.MaxWidth", w.MaxWidth, 360, 1800, issues),
            MaxHeight = Clamp("Workspace.MaxHeight", w.MaxHeight, 160, 1000, issues),
        };
    }

    public static WorkspaceProfile ValidateProfile(WorkspaceProfile p, List<ValidationIssue> issues)
    {
        List<string> Known(IEnumerable<string>? ids, string path)
        {
            var list = new List<string>();
            foreach (var id in ids ?? [])
            {
                if (WidgetCatalog.Find(id) is null)
                {
                    issues.Add(new(path, $"Unknown widget '{Trim(id, 32)}' removed."));
                }
                else if (!list.Contains(id))
                {
                    list.Add(id);
                }
            }
            return list;
        }

        var widgets = new Dictionary<string, WidgetConfig>(StringComparer.Ordinal);
        foreach (var (id, cfg) in p.Widgets ?? [])
        {
            if (WidgetCatalog.Find(id) is not { } descriptor)
            {
                issues.Add(new($"Profiles.{p.Id}.Widgets", $"Unknown widget '{Trim(id, 32)}' removed."));
                continue;
            }
            widgets[id] = ValidateWidget(descriptor, cfg ?? new WidgetConfig(), issues);
        }

        var compact = Known(p.CompactWidgets, $"Profiles.{p.Id}.CompactWidgets")
            .Where(id => WidgetCatalog.Find(id)!.Supports(WidgetPresentation.Compact)).Take(8).ToList();
        var workspace = Known(p.WorkspaceWidgets, $"Profiles.{p.Id}.WorkspaceWidgets");

        return p with
        {
            Theme = p.Theme is { } theme && Enum.IsDefined(theme) ? theme : null,
            Motion = p.Motion is { } motion && Enum.IsDefined(motion) ? motion : null,
            Monitor = p.Monitor is Settings.MonitorSelection.Primary or Settings.MonitorSelection.CursorActive ? p.Monitor : null,
            Accent = Color(p.Accent, "Workspace.Accent", issues),
            IdleWidget = p.IdleWidget is { } idle && WidgetCatalog.Find(idle)?.Supports(WidgetPresentation.Compact) == true ? idle : WidgetCatalog.Clock,
            Triggers = (p.Triggers ?? []).Where(r => r != null && !string.IsNullOrWhiteSpace(r.Id) && r.Id.Length <= 64
                && Enum.IsDefined(r.Event) && Enum.IsDefined(r.Action) && r.Widget != null && WidgetCatalog.Find(r.Widget) != null)
                .DistinctBy(r => r.Id).Take(32).Select(r => r with
                {
                    Threshold = Clamp("Trigger threshold", r.Threshold, 0, 100, issues),
                    Cooldown = Math.Clamp(r.Cooldown, 1, 86400),
                    Match = Trim(r.Match, 100) ?? "",
                    Theme = Enum.IsDefined(r.Theme) ? r.Theme : ThemeKind.Obsidian,
                }).ToList(),
            Description = Trim(p.Description, 160),
            Name = string.IsNullOrWhiteSpace(p.Name) ? "Profile" : Trim(p.Name, 40)!,
            Glyph = string.IsNullOrEmpty(p.Glyph) || p.Glyph.Length > 2 ? "\uE80F" : p.Glyph,
            CompactWidgets = compact,
            WorkspaceWidgets = workspace,
            MaxCompactIndicators = (int)Clamp($"Profiles.{p.Id}.MaxCompactIndicators", p.MaxCompactIndicators, 0, 6, issues),
            Layout = ValidateWorkspaceLayout(p.Layout, issues),
            Widgets = widgets,
        };
    }

    private static WorkspaceLayoutOptions ValidateWorkspaceLayout(WorkspaceLayoutOptions? input, List<ValidationIssue> issues)
    {
        var l = input ?? new WorkspaceLayoutOptions();
        return l with
        {
            Mode = Enum.IsDefined(l.Mode) ? l.Mode : WorkspaceLayoutMode.HorizontalRow,
            Overflow = Enum.IsDefined(l.Overflow) ? l.Overflow : WorkspaceOverflowMode.Wrap,
            Alignment = Enum.IsDefined(l.Alignment) ? l.Alignment : WorkspaceAlignment.Center,
            WidgetSpacing = Clamp("Workspace.Layout.WidgetSpacing", l.WidgetSpacing, 0, 32, issues),
            OuterPadding = Clamp("Workspace.Layout.OuterPadding", l.OuterPadding, 4, 32, issues),
            InternalPadding = Clamp("Workspace.Layout.InternalPadding", l.InternalPadding, 4, 28, issues),
        };
    }

    public static WidgetConfig ValidateWidget(WidgetDescriptor d, WidgetConfig c, List<ValidationIssue> issues)
    {
        var a = c.Appearance ?? new WidgetAppearance();
        var path = $"Widget.{d.Id}";
        var layout = c.Layout != WidgetLayoutStyle.None && !d.SupportsLayout(c.Layout) ? WidgetLayoutStyle.None : c.Layout;
        if (layout != c.Layout)
        {
            issues.Add(new($"{path}.Layout", "Layout not supported by this widget; reset to default."));
        }

        return c with
        {
            Layout = layout,
            Size = c.Size is { } s && Enum.IsDefined(s) ? s : null,
            CustomWidth = c.CustomWidth is { } cw ? Clamp($"{path}.CustomWidth", cw, 90, 720, issues) : null,
            CustomHeight = c.CustomHeight is { } ch ? Clamp($"{path}.CustomHeight", ch, 64, 480, issues) : null,
            Visibility = Enum.IsDefined(c.Visibility) ? c.Visibility : WidgetVisibilityRule.Always,
            Interaction = Enum.IsDefined(c.Interaction) ? c.Interaction : WidgetInteraction.ExpandOnClick,
            Threshold = c.Threshold is { } t ? Clamp($"{path}.Threshold", t, 0, 100, issues) : null,
            AppName = Trim(c.AppName, 64),
            Appearance = a with
            {
                AccentHex = Color(a.AccentHex, $"{path}.Accent", issues),
                BackgroundHex = Color(a.BackgroundHex, $"{path}.Background", issues),
                SurfaceOpacity = a.SurfaceOpacity is { } o ? Clamp($"{path}.SurfaceOpacity", o, 0.3, 1, issues) : null,
                CornerRadius = a.CornerRadius is { } r ? Clamp($"{path}.CornerRadius", r, 0, 40, issues) : null,
                Padding = a.Padding is { } pd ? Clamp($"{path}.Padding", pd, 4, 32, issues) : null,
                FontSize = a.FontSize is { } f ? Clamp($"{path}.FontSize", f, 9, 40, issues) : null,
                IconSize = a.IconSize is { } i ? Clamp($"{path}.IconSize", i, 10, 40, issues) : null,
                LineThickness = a.LineThickness is { } lt ? Clamp($"{path}.LineThickness", lt, 0.5, 4, issues) : null,
                FillOpacity = a.FillOpacity is { } fo ? Clamp($"{path}.FillOpacity", fo, 0, 0.6, issues) : null,
                FontFamily = Trim(a.FontFamily, 64),
                RefreshSeconds = a.RefreshSeconds is { } refresh ? Clamp("Refresh", refresh, 0.5, 60, issues) : null,
                MaterialOverride = a.MaterialOverride is { } mo && Enum.IsDefined(mo) ? mo : null,
                TransparencyOverride = a.TransparencyOverride is { } to ? Clamp($"{path}.TransparencyOverride", to, 0.0, 0.82, issues) : null,
                WarningColor = Color(a.WarningColor, "Warning", issues),
                CriticalColor = Color(a.CriticalColor, "Critical", issues),
                ChartHeight = a.ChartHeight is { } chartHeight ? Clamp("Height", chartHeight, 20, 240, issues) : null,
                HistorySeconds = a.HistorySeconds is { } history ? Clamp("History", history, 10, 600, issues) : null,
                Precision = Math.Clamp(a.Precision, 0, 2),
                WarningPercent = a.WarningPercent is { } warning ? Clamp("Warning", warning, 0, 100, issues) : null,
                CriticalPercent = a.CriticalPercent is { } critical ? Clamp("Critical", critical, 0, 100, issues) : null,
                Graph = Enum.IsDefined(a.Graph) ? a.Graph : GraphStyle.Default,
                FontWeight = Enum.IsDefined(a.FontWeight) ? a.FontWeight : FontWeightKind.Default,
            },
        };
    }

    public static WidgetOptions Validate(WidgetOptions? input, List<ValidationIssue> issues)
    {
        var o = input ?? new WidgetOptions();
        var clock = o.Clock ?? new ClockOptions();
        var media = o.Media ?? new MediaOptions();
        var mon = o.Monitoring ?? new MonitoringOptions();
        var docker = o.Docker ?? new DockerOptions();
        var dev = o.DevServers ?? new DevServerOptions();
        var git = o.Git ?? new GitOptions();
        var apps = o.Apps ?? new AppsOptions();

        var servers = new List<DevServer>();
        foreach (var s in (dev.Servers ?? []).Take(MaxDevServers))
        {
            if (s is null || string.IsNullOrWhiteSpace(s.Name) || s.Port is < 1 or > 65535 || !HostName().IsMatch(s.Host ?? ""))
            {
                issues.Add(new("Widgets.DevServers", "Invalid dev server entry dropped."));
                continue;
            }
            var path = s.HealthPath is { Length: > 0 } hp && hp.StartsWith('/') && hp.Length <= 200 && !hp.Contains("..", StringComparison.Ordinal) ? hp : null;
            servers.Add(s with { Name = Trim(s.Name, 40)!, HealthPath = path });
        }

        var weather = o.Weather ?? new WeatherOptions();
        var savedLocs = (weather.SavedLocations ?? [])
            .Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Name) && l.Latitude is >= -90 and <= 90 && l.Longitude is >= -180 and <= 180)
            .DistinctBy(l => l.Id)
            .Take(8)
            .Select(l => l with
            {
                Id = string.IsNullOrWhiteSpace(l.Id) ? Guid.NewGuid().ToString("N")[..8] : Trim(l.Id, 32)!,
                Name = Trim(l.Name, 64)!,
                Region = Trim(l.Region, 64),
                Country = Trim(l.Country, 64),
            })
            .ToList();
        var detected = weather.DetectedLocation is { Name.Length: > 0, Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 } dl
            ? dl with { Name = Trim(dl.Name, 64)!, Region = Trim(dl.Region, 64), Country = Trim(dl.Country, 64), IsAutomatic = true }
            : null;
        var primaryLocId = savedLocs.Any(l => l.Id == weather.PrimaryLocationId)
            ? weather.PrimaryLocationId
            : savedLocs.FirstOrDefault()?.Id;
        var presets = (o.CustomPresets ?? [])
            .Where(pr => pr is not null && !string.IsNullOrWhiteSpace(pr.Name) && pr.WidgetId is WidgetCatalog.Clock or WidgetCatalog.Weather)
            .DistinctBy(pr => pr.Id)
            .Take(24)
            .Select(pr => pr with { Id = string.IsNullOrWhiteSpace(pr.Id) ? Guid.NewGuid().ToString("N")[..8] : Trim(pr.Id, 32)!, Name = Trim(pr.Name, 40)! })
            .ToList();

        return o with
        {
            Weather = weather with
            {
                Minutes = Math.Clamp(weather.Minutes, 15, 180),
                Days = Math.Clamp(weather.Days, 1, 7),
                Locations = Trim(weather.Locations, 300) ?? "",
                SavedLocations = savedLocs,
                DetectedLocation = detected,
                PrimaryLocationId = primaryLocId,
                PermissionStatus = Enum.IsDefined(weather.PermissionStatus) ? weather.PermissionStatus : Platform.LocationPermissionState.Unknown,
                Style = Enum.IsDefined(weather.Style) ? weather.Style : WeatherIllustrationStyle.Soft3D,
                Placement = Enum.IsDefined(weather.Placement) ? weather.Placement : WeatherIllustrationPlacement.Left,
                AnimationIntensity = Clamp("Weather.AnimationIntensity", weather.AnimationIntensity, 0.2, 1.5, issues),
                AnimationSpeed = Clamp("Weather.AnimationSpeed", weather.AnimationSpeed, 0.3, 2.0, issues),
                IllustrationScale = Clamp("Weather.IllustrationScale", weather.IllustrationScale, 0.6, 1.5, issues),
            },
            Clock = clock with
            {
                Locale = Trim(clock.Locale, 64) ?? "",
                Zone = Trim(clock.Zone, 120) ?? "",
                CustomIcon = Trim(clock.CustomIcon, 4) ?? "★",
                CompactSize = Clamp("Clock.CompactSize", clock.CompactSize, 10, 24, issues),
                Gap = Clamp("Clock.Gap", clock.Gap, 0, 18, issues),
                Style = Enum.IsDefined(clock.Style) ? clock.Style : ClockStyle.WithDate,
                Separator = clock.Separator is ":" or "." or " " or "·" ? clock.Separator : ":",
                DateFormat = ValidDateFormat(clock.DateFormat) ? clock.DateFormat : "ddd d MMM",
                TimeSize = Clamp("Clock.TimeSize", clock.TimeSize, 12, 96, issues),
                SecondsSize = Clamp("Clock.SecondsSize", clock.SecondsSize, 8, 48, issues),
                LetterSpacing = Clamp("Clock.LetterSpacing", clock.LetterSpacing, -50, 300, issues),
                FontFamily = Trim(clock.FontFamily, 64),
                TimeZones = (clock.TimeZones ?? []).Where(z => !string.IsNullOrWhiteSpace(z) && z.Length <= 64).Distinct().Take(6).ToList(),
                FaceColorHex = Color(clock.FaceColorHex, "Clock.FaceColor", issues),
                HandColorHex = Color(clock.HandColorHex, "Clock.HandColor", issues),
                MarkerColorHex = Color(clock.MarkerColorHex, "Clock.MarkerColor", issues),
                BackgroundColorHex = Color(clock.BackgroundColorHex, "Clock.BackgroundColor", issues),
                SecondaryAccentHex = Color(clock.SecondaryAccentHex, "Clock.SecondaryAccent", issues),
                DeveloperVariant = Enum.IsDefined(clock.DeveloperVariant) ? clock.DeveloperVariant : DeveloperClockVariant.TerminalGreen,
                CombinedOrder = Enum.IsDefined(clock.CombinedOrder) ? clock.CombinedOrder : ClockWeatherOrder.ClockFirst,
            },
            CustomPresets = presets,
            Media = media with
            {
                Layout = Enum.IsDefined(media.Layout) ? media.Layout : MediaLayoutPreset.Detailed,
                Progress = Enum.IsDefined(media.Progress) ? media.Progress : ProgressStyle.Line,
                ArtworkShape = Enum.IsDefined(media.ArtworkShape) ? media.ArtworkShape : ArtworkShape.Rounded,
                PauseSeconds = Clamp("Pause timeout", media.PauseSeconds, 0, 120, issues),
                ArtworkOpacity = Clamp("Artwork opacity", media.ArtworkOpacity, 0, 1, issues),
                ArtworkSize = Clamp("Media.ArtworkSize", media.ArtworkSize, 40, 200, issues),
                ControlSize = Clamp("Media.ControlSize", media.ControlSize, 28, 64, issues),
                TitleSize = Clamp("Media.TitleSize", media.TitleSize, 11, 28, issues),
            },
            Monitoring = mon with
            {
                VisibleIntervalSeconds = Clamp("Monitoring.VisibleInterval", mon.VisibleIntervalSeconds, 0.5, 10, issues),
                BackgroundIntervalSeconds = mon.BackgroundIntervalSeconds == 0 ? 0 : Clamp("Monitoring.BackgroundInterval", mon.BackgroundIntervalSeconds, 2, 60, issues),
                ProcessIntervalSeconds = Clamp("Monitoring.ProcessInterval", mon.ProcessIntervalSeconds, 2, 30, issues),
                HistorySeconds = Clamp("Monitoring.HistorySeconds", mon.HistorySeconds, 30, 900, issues),
                CpuAlertPercent = Clamp("Monitoring.CpuAlert", mon.CpuAlertPercent, 20, 100, issues),
                MemoryAlertPercent = Clamp("Monitoring.MemoryAlert", mon.MemoryAlertPercent, 20, 100, issues),
                AlertSustainSeconds = Clamp("Monitoring.AlertSustain", mon.AlertSustainSeconds, 2, 300, issues),
                GraphLineThickness = Clamp("Monitoring.LineThickness", mon.GraphLineThickness, 0.5, 4, issues),
                GraphFillOpacity = Clamp("Monitoring.FillOpacity", mon.GraphFillOpacity, 0, 0.6, issues),
                WarningPercent = Clamp("Monitoring.Warning", mon.WarningPercent, 10, 99, issues),
                CriticalPercent = Clamp("Monitoring.Critical", mon.CriticalPercent, 10, 100, issues),
                Drives = (mon.Drives ?? []).Where(x => x is { Length: <= 4 }).Distinct().Take(16).ToList(),
                NetworkInterface = Trim(mon.NetworkInterface, 128),
            },
            Docker = docker with
            {
                Endpoint = DockerEndpoint().IsMatch(docker.Endpoint ?? "") ? docker.Endpoint! : new DockerOptions().Endpoint,
                IntervalSeconds = Clamp("Docker.Interval", docker.IntervalSeconds, 3, 120, issues),
            },
            DevServers = dev with
            {
                Servers = servers,
                IntervalSeconds = Clamp("DevServers.Interval", dev.IntervalSeconds, 3, 300, issues),
            },
            Git = git with
            {
                Repositories = (git.Repositories ?? []).Where(r => !string.IsNullOrWhiteSpace(r) && r.Length < 260).Distinct().Take(MaxRepositories).ToList(),
                IntervalSeconds = Clamp("Git.Interval", git.IntervalSeconds, 10, 600, issues),
            },
            Apps = apps with
            {
                Watched = (apps.Watched ?? []).Where(x => x is { Length: <= 40 }).Distinct().Take(40).ToList(),
                MaxGroups = (int)Clamp("Apps.MaxGroups", apps.MaxGroups, 3, 40, issues),
            },
        };
    }

    private static bool ValidDateFormat(string? f)
    {
        if (string.IsNullOrWhiteSpace(f) || f.Length > 32)
        {
            return false;
        }
        try
        {
            _ = DateTime.Now.ToString(f, CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static double Clamp(string path, double v, double min, double max, List<ValidationIssue> issues)
    {
        if (double.IsNaN(v) || double.IsInfinity(v))
        {
            issues.Add(new(path, "Not a number; reset to minimum."));
            return min;
        }
        if (v < min || v > max)
        {
            issues.Add(new(path, string.Create(CultureInfo.InvariantCulture, $"Out of range [{min}, {max}]; clamped.")));
            return Math.Clamp(v, min, max);
        }
        return v;
    }

    private static string? Color(string? hex, string path, List<ValidationIssue> issues)
    {
        if (hex is null)
        {
            return null;
        }
        if (HexColor().IsMatch(hex))
        {
            return hex;
        }
        issues.Add(new(path, "Invalid colour removed."));
        return null;
    }

    private static string? Trim(string? s, int max) => s is null ? null : (s.Length > max ? s[..max] : s).Trim();

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColor();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,47}$")]
    private static partial Regex ProfileId();

    [GeneratedRegex("^[A-Za-z0-9.-]{1,253}$")]
    private static partial Regex HostName();

    [GeneratedRegex(@"^(npipe://\./pipe/[A-Za-z0-9_.-]{1,64}|unix:///[A-Za-z0-9_./-]{1,200}|tcp://(localhost|127\.0\.0\.1):[0-9]{2,5})$")]
    private static partial Regex DockerEndpoint();
}
