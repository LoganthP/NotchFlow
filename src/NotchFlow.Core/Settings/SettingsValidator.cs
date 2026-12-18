using System.Globalization;
using System.Text.RegularExpressions;

namespace NotchFlow.Core.Settings;

public sealed record ValidationIssue(string Path, string Message);

public sealed record ValidationResult(NotchFlowSettings Sanitized, IReadOnlyList<ValidationIssue> Issues)
{
    public bool IsClean => Issues.Count == 0;
}

/// <summary>
/// Validates and repairs settings. Imported or hand-edited files are never trusted:
/// every numeric value is clamped to a safe range and every string is checked.
/// </summary>
public static partial class SettingsValidator
{
    public static ValidationResult Validate(NotchFlowSettings input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var issues = new List<ValidationIssue>();

        double C(string path, double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                issues.Add(new(path, "Not a number; reset to minimum."));
                return min;
            }
            if (value < min || value > max)
            {
                issues.Add(new(path, string.Create(CultureInfo.InvariantCulture, $"Out of range [{min}, {max}]; clamped.")));
                return Math.Clamp(value, min, max);
            }
            return value;
        }

        string Hex(string path, string? value, string fallback)
        {
            if (value is not null && HexColor().IsMatch(value))
            {
                return value;
            }
            issues.Add(new(path, "Invalid colour; expected #RRGGBB or #AARRGGBB."));
            return fallback;
        }

        string Hotkey(string path, string? value, string fallback)
        {
            if (value is not null && HotkeyGesture.TryParse(value, out _))
            {
                return value;
            }
            issues.Add(new(path, "Invalid hotkey; reset to default."));
            return fallback;
        }

        var d = NotchFlowSettings.Default;
        var a = input.Appearance ?? d.Appearance;
        var compactW = C("Appearance.CompactWidth", a.CompactWidth, 80, 400);
        var activeW = C("Appearance.ActiveWidth", a.ActiveWidth, compactW, 700);
        var appearance = a with
        {
            CompactWidth = compactW,
            CompactHeight = C("Appearance.CompactHeight", a.CompactHeight, 20, 80),
            ActiveWidth = activeW,
            ExpandedWidth = C("Appearance.ExpandedWidth", a.ExpandedWidth, activeW, 900),
            ExpandedHeight = C("Appearance.ExpandedHeight", a.ExpandedHeight, 60, 480),
            SliverHeight = C("Appearance.SliverHeight", a.SliverHeight, 2, 20),
            CornerRadius = C("Appearance.CornerRadius", a.CornerRadius, 0, 60),
            ExpandedCornerRadius = C("Appearance.ExpandedCornerRadius", a.ExpandedCornerRadius, 0, 80),
            SurfaceOpacity = C("Appearance.SurfaceOpacity", a.SurfaceOpacity, 0.3, 1),
            BlurIntensity = C("Appearance.BlurIntensity", a.BlurIntensity, 0, 1),
            ShadowIntensity = C("Appearance.ShadowIntensity", a.ShadowIntensity, 0, 1),
            FontSize = C("Appearance.FontSize", a.FontSize, 9, 24),
            BackgroundHex = Hex("Appearance.BackgroundHex", a.BackgroundHex, d.Appearance.BackgroundHex),
            AccentHex = Hex("Appearance.AccentHex", a.AccentHex, d.Appearance.AccentHex),
            FontFamily = string.IsNullOrWhiteSpace(a.FontFamily) || a.FontFamily.Length > 64 ? d.Appearance.FontFamily : a.FontFamily,
            Theme = Enum.IsDefined(a.Theme) ? a.Theme : d.Appearance.Theme,
        };

        var m = input.Motion ?? d.Motion;
        var motion = m with
        {
            Preset = Enum.IsDefined(m.Preset) ? m.Preset : d.Motion.Preset,
            SpeedMultiplier = C("Motion.SpeedMultiplier", m.SpeedMultiplier, 0.25, 3),
            Stiffness = m.Stiffness is { } s ? C("Motion.Stiffness", s, 20, 2000) : null,
            DampingRatio = m.DampingRatio is { } z ? C("Motion.DampingRatio", z, 0.2, 2) : null,
        };

        var p = input.Position ?? d.Position;
        var position = p with
        {
            TopMargin = C("Position.TopMargin", p.TopMargin, 0, 200),
            HorizontalOffset = C("Position.HorizontalOffset", p.HorizontalOffset, -4000, 4000),
            SavedHorizontalOffsets = p.SavedHorizontalOffsets ?? [],
        };

        var c = input.Cursor ?? d.Cursor;
        var cursor = c with
        {
            IdleMode = Enum.IsDefined(c.IdleMode) ? c.IdleMode : d.Cursor.IdleMode,
            OffsetX = C("Cursor.OffsetX", c.OffsetX, -200, 200),
            OffsetY = C("Cursor.OffsetY", c.OffsetY, -200, 200),
            AttractionStrength = C("Cursor.AttractionStrength", c.AttractionStrength, 0, 1),
            TrackingSpeed = C("Cursor.TrackingSpeed", c.TrackingSpeed, 0.05, 1),
            IdleTimeoutSeconds = C("Cursor.IdleTimeoutSeconds", c.IdleTimeoutSeconds, 1, 600),
            ActivationDistance = C("Cursor.ActivationDistance", c.ActivationDistance, 10, 1000),
        };

        var act = input.Activities ?? d.Activities;
        var activities = act with
        {
            TemporaryDurationSeconds = C("Activities.TemporaryDurationSeconds", act.TemporaryDurationSeconds, 0.5, 30),
            ActiveAutoCollapseSeconds = C("Activities.ActiveAutoCollapseSeconds", act.ActiveAutoCollapseSeconds, 1, 120),
            MaxSecondaryIndicators = (int)C("Activities.MaxSecondaryIndicators", act.MaxSecondaryIndicators, 0, 4),
        };

        var g = input.General ?? d.General;
        var general = g with
        {
            SettingsHotkey = Hotkey("General.SettingsHotkey", g.SettingsHotkey, d.General.SettingsHotkey),
            ToggleHotkey = Hotkey("General.ToggleHotkey", g.ToggleHotkey, d.General.ToggleHotkey),
            WorkspaceHotkey = Hotkey("General.WorkspaceHotkey", g.WorkspaceHotkey, d.General.WorkspaceHotkey),
            AppTheme = Enum.IsDefined(g.AppTheme) ? g.AppTheme : d.General.AppTheme,
        };

        var acc = input.Accessibility ?? d.Accessibility;
        var accessibility = acc with { TextScale = C("Accessibility.TextScale", acc.TextScale, 0.75, 2) };

        var modules = new Dictionary<string, ModuleSettings>(StringComparer.Ordinal);
        foreach (var (id, ms) in input.Modules ?? [])
        {
            if (!ModuleId().IsMatch(id))
            {
                issues.Add(new($"Modules.{id}", "Invalid module id; entry dropped."));
                continue;
            }
            modules[id] = ms ?? new ModuleSettings();
        }

        var clock = input.Clock ?? d.Clock;
        var zones = (clock.AdditionalTimeZones ?? []).Where(z => !string.IsNullOrWhiteSpace(z) && z.Length <= 64).Take(4).ToList();

        var matIn = a.Material ?? Theming.MaterialCatalog.Preset(Theming.MaterialPresetKind.PrismGlass);
        var material = matIn with
        {
            Preset = Enum.IsDefined(matIn.Preset) ? matIn.Preset : Theming.MaterialPresetKind.PrismGlass,
            Quality = Enum.IsDefined(matIn.Quality) ? matIn.Quality : Theming.VisualQualityMode.HighQuality,
            Transparency = C("Appearance.Material.Transparency", matIn.Transparency, 0.0, 0.82),
            BackgroundBlur = C("Appearance.Material.BackgroundBlur", matIn.BackgroundBlur, 0.0, 1.0),
            SurfaceTintHex = Hex("Appearance.Material.SurfaceTintHex", matIn.SurfaceTintHex, "#0C101C"),
            FrostIntensity = C("Appearance.Material.FrostIntensity", matIn.FrostIntensity, 0.0, 1.0),
            ColorSaturation = C("Appearance.Material.ColorSaturation", matIn.ColorSaturation, 0.5, 1.6),
            EdgeIllumination = C("Appearance.Material.EdgeIllumination", matIn.EdgeIllumination, 0.0, 1.0),
            InnerHighlight = C("Appearance.Material.InnerHighlight", matIn.InnerHighlight, 0.0, 1.0),
            OuterShadow = C("Appearance.Material.OuterShadow", matIn.OuterShadow, 0.0, 1.0),
            ReflectionIntensity = C("Appearance.Material.ReflectionIntensity", matIn.ReflectionIntensity, 0.0, 1.0),
            OpticalDistortion = C("Appearance.Material.OpticalDistortion", matIn.OpticalDistortion, 0.0, 1.0),
        };
        var savedMaterials = (a.SavedMaterials ?? [])
            .Where(sm => sm is not null && !string.IsNullOrWhiteSpace(sm.Id) && !string.IsNullOrWhiteSpace(sm.Name))
            .DistinctBy(sm => sm.Id)
            .Take(24)
            .Select(sm =>
            {
                var smMat = sm.Material ?? Theming.MaterialCatalog.Preset(Theming.MaterialPresetKind.Custom);
                return sm with
                {
                    Name = sm.Name.Trim().Length > 48 ? sm.Name.Trim()[..48] : sm.Name.Trim(),
                    Material = smMat with
                    {
                        Preset = Enum.IsDefined(smMat.Preset) ? smMat.Preset : Theming.MaterialPresetKind.Custom,
                        Quality = Enum.IsDefined(smMat.Quality) ? smMat.Quality : Theming.VisualQualityMode.HighQuality,
                        Transparency = Math.Clamp(smMat.Transparency, 0.0, 0.82),
                        BackgroundBlur = Math.Clamp(smMat.BackgroundBlur, 0.0, 1.0),
                        SurfaceTintHex = HexColor().IsMatch(smMat.SurfaceTintHex ?? "") ? smMat.SurfaceTintHex! : "#0C101C",
                        FrostIntensity = Math.Clamp(smMat.FrostIntensity, 0.0, 1.0),
                        ColorSaturation = Math.Clamp(smMat.ColorSaturation, 0.5, 1.6),
                        EdgeIllumination = Math.Clamp(smMat.EdgeIllumination, 0.0, 1.0),
                        InnerHighlight = Math.Clamp(smMat.InnerHighlight, 0.0, 1.0),
                        OuterShadow = Math.Clamp(smMat.OuterShadow, 0.0, 1.0),
                        ReflectionIntensity = Math.Clamp(smMat.ReflectionIntensity, 0.0, 1.0),
                        OpticalDistortion = Math.Clamp(smMat.OpticalDistortion, 0.0, 1.0),
                    },
                };
            })
            .ToList();

        var sanitized = input with
        {
            SchemaVersion = NotchFlowSettings.CurrentSchemaVersion,
            General = general,
            Motion = motion,
            Position = position,
            Cursor = cursor,
            Activities = activities,
            Modules = modules,
            Privacy = input.Privacy ?? d.Privacy,
            Accessibility = accessibility,
            Clock = clock with { AdditionalTimeZones = zones },
            Workspace = WidgetSettingsValidator.Validate(input.Workspace, issues),
            Widgets = WidgetSettingsValidator.Validate(input.Widgets, issues),
            Appearance = appearance with
            {
                CompactShape = Enum.IsDefined(appearance.CompactShape) ? appearance.CompactShape : NotchShape.FloatingGlass,
                ExpandedShape = Enum.IsDefined(appearance.ExpandedShape) ? appearance.ExpandedShape : NotchShape.FloatingGlass,
                Material = material,
                SavedMaterials = savedMaterials,
                FocusGaming = appearance.FocusGaming ?? new Theming.FocusGamingSettings(),
            },
        };
        return new ValidationResult(sanitized, issues);
    }

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColor();

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$")]
    private static partial Regex ModuleId();
}
