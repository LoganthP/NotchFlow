using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Theming;

/// <summary>Selectable glass and architectural surface materials for NotchFlow.</summary>
public enum MaterialPresetKind
{
    PrismGlass,
    Crystal,
    Frosted,
    Obsidian,
    SmokedGlass,
    Aurora,
    Ceramic,
    Chromatic,
    Custom,
}

/// <summary>Adaptive rendering quality level for continuous background efficiency.</summary>
public enum VisualQualityMode
{
    Performance,
    Balanced,
    HighQuality,
    Custom,
}

/// <summary>
/// Configurable optical and material properties shared across the floating island, expanded workspace,
/// widget sub-surfaces, and interactive Settings Studio preview.
/// </summary>
public sealed record MaterialSettings
{
    public MaterialPresetKind Preset { get; init; } = MaterialPresetKind.PrismGlass;
    public VisualQualityMode Quality { get; init; } = VisualQualityMode.HighQuality;

    /// <summary>0.0 = opaque surface, 0.78 = high-clarity glass.</summary>
    public double Transparency { get; init; } = 0.28;

    /// <summary>0.0..1.0: GPU acrylic/backdrop blur diffusion strength.</summary>
    public double BackgroundBlur { get; init; } = 0.78;

    /// <summary>Base surface tint colour (#RRGGBB).</summary>
    public string SurfaceTintHex { get; init; } = "#0D111C";

    /// <summary>0.0..1.0: diffused frost luminosity veil for legibility over bright wallpapers.</summary>
    public double FrostIntensity { get; init; } = 0.62;

    /// <summary>0.5..1.6: accent and atmospheric tint saturation multiplier.</summary>
    public double ColorSaturation { get; init; } = 1.15;

    /// <summary>0.0..1.0: top/perimeter specular rim brightness.</summary>
    public double EdgeIllumination { get; init; } = 0.72;

    /// <summary>0.0..1.0: soft inner fresnel glow depth.</summary>
    public double InnerHighlight { get; init; } = 0.48;

    /// <summary>0.0..1.0: ambient elevation shadow strength.</summary>
    public double OuterShadow { get; init; } = 0.45;

    /// <summary>0.0..1.0: diagonal optical glass sheen across the surface.</summary>
    public double ReflectionIntensity { get; init; } = 0.36;

    /// <summary>0.0..1.0: simulated optical edge lens refraction &amp; spectral prism dispersion.</summary>
    public double OpticalDistortion { get; init; } = 0.58;
}

/// <summary>User-saved custom glass material configuration.</summary>
public sealed record SavedMaterialPreset(
    string Id,
    string Name,
    MaterialSettings Material);

/// <summary>
/// Minimal Focus / Gaming presentation mode: unobtrusive single-line telemetry HUD with decorative
/// animations disabled. Never injects into processes or bypasses exclusive fullscreen.
/// </summary>
public sealed record FocusGamingSettings
{
    public bool Enabled { get; init; }
    public bool AllowOverBorderlessFullscreen { get; init; }
    public bool ShowCpu { get; init; } = true;
    public bool ShowGpu { get; init; } = true;
    public bool ShowMemory { get; init; } = true;
    public bool ShowNetwork { get; init; } = true;
    public bool ShowClock { get; init; } = true;
    public bool ShowImportantTimers { get; init; } = true;
}

/// <summary>Resolved, ready-to-paint optical layers computed from <see cref="MaterialSettings"/> and active theme/artwork.</summary>
public sealed record ResolvedMaterial(
    MaterialPresetKind Preset,
    VisualQualityMode EffectiveQuality,
    ColorToken BaseTint,
    ColorToken SecondaryTint,
    ColorToken SpectralA,
    ColorToken SpectralB,
    ColorToken SpectralC,
    double SurfaceAlpha,
    double AcrylicTintOpacity,
    double AcrylicLuminosityOpacity,
    double EdgeRimAlpha,
    double InnerFresnelAlpha,
    double ReflectionAlpha,
    double PrismDispersionAlpha,
    double ShadowOpacity,
    bool UseAcrylicFrost,
    bool IsLightSurface,
    bool IsOpaqueFallback);

public static class MaterialCatalog
{
    public static IReadOnlyList<(MaterialPresetKind Kind, string Name, string Tagline)> Gallery { get; } =
    [
        (MaterialPresetKind.PrismGlass, "Prism Glass", "Liquid translucency with subtle spectral edge dispersion."),
        (MaterialPresetKind.Crystal, "Crystal", "Clearer optical glass with crisp fresnel reflections."),
        (MaterialPresetKind.Frosted, "Frosted", "Soft diffused translucency tuned for effortless readability."),
        (MaterialPresetKind.SmokedGlass, "Smoked Glass", "Dark architectural tinted glass with subdued depth."),
        (MaterialPresetKind.Obsidian, "Obsidian", "Deep opaque carbon slate with a razor-thin specular rim."),
        (MaterialPresetKind.Aurora, "Aurora", "Atmospheric blue, violet and teal luminous glass."),
        (MaterialPresetKind.Ceramic, "Ceramic", "Refined porcelain light surface for bright desktops."),
        (MaterialPresetKind.Chromatic, "Chromatic", "Infuses glass tint and edge light with your active accent."),
        (MaterialPresetKind.Custom, "Custom", "Full independent control over every optical property."),
    ];

    public static MaterialSettings Preset(MaterialPresetKind kind, string? accentHex = null) => kind switch
    {
        MaterialPresetKind.PrismGlass => new MaterialSettings
        {
            Preset = MaterialPresetKind.PrismGlass,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.16,
            BackgroundBlur = 0.82,
            SurfaceTintHex = "#0B0E18",
            FrostIntensity = 0.68,
            ColorSaturation = 1.18,
            EdgeIllumination = 0.78,
            InnerHighlight = 0.42,
            OuterShadow = 0.48,
            ReflectionIntensity = 0.30,
            OpticalDistortion = 0.68,
        },
        MaterialPresetKind.Crystal => new MaterialSettings
        {
            Preset = MaterialPresetKind.Crystal,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.38,
            BackgroundBlur = 0.55,
            SurfaceTintHex = "#0E1424",
            FrostIntensity = 0.34,
            ColorSaturation = 1.10,
            EdgeIllumination = 0.88,
            InnerHighlight = 0.52,
            OuterShadow = 0.38,
            ReflectionIntensity = 0.44,
            OpticalDistortion = 0.72,
        },
        MaterialPresetKind.Frosted => new MaterialSettings
        {
            Preset = MaterialPresetKind.Frosted,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.20,
            BackgroundBlur = 0.92,
            SurfaceTintHex = "#151924",
            FrostIntensity = 0.86,
            ColorSaturation = 1.0,
            EdgeIllumination = 0.58,
            InnerHighlight = 0.40,
            OuterShadow = 0.36,
            ReflectionIntensity = 0.24,
            OpticalDistortion = 0.22,
        },
        MaterialPresetKind.Obsidian => new MaterialSettings
        {
            Preset = MaterialPresetKind.Obsidian,
            Quality = VisualQualityMode.Balanced,
            Transparency = 0.03,
            BackgroundBlur = 0.0,
            SurfaceTintHex = "#08090E",
            FrostIntensity = 0.15,
            ColorSaturation = 1.0,
            EdgeIllumination = 0.48,
            InnerHighlight = 0.22,
            OuterShadow = 0.50,
            ReflectionIntensity = 0.14,
            OpticalDistortion = 0.0,
        },
        MaterialPresetKind.SmokedGlass => new MaterialSettings
        {
            Preset = MaterialPresetKind.SmokedGlass,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.24,
            BackgroundBlur = 0.72,
            SurfaceTintHex = "#0B0C10",
            FrostIntensity = 0.56,
            ColorSaturation = 0.95,
            EdgeIllumination = 0.54,
            InnerHighlight = 0.32,
            OuterShadow = 0.48,
            ReflectionIntensity = 0.26,
            OpticalDistortion = 0.28,
        },
        MaterialPresetKind.Aurora => new MaterialSettings
        {
            Preset = MaterialPresetKind.Aurora,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.26,
            BackgroundBlur = 0.84,
            SurfaceTintHex = "#0B1628",
            FrostIntensity = 0.64,
            ColorSaturation = 1.32,
            EdgeIllumination = 0.78,
            InnerHighlight = 0.56,
            OuterShadow = 0.46,
            ReflectionIntensity = 0.36,
            OpticalDistortion = 0.64,
        },
        MaterialPresetKind.Ceramic => new MaterialSettings
        {
            Preset = MaterialPresetKind.Ceramic,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.10,
            BackgroundBlur = 0.75,
            SurfaceTintHex = "#F3F6FC",
            FrostIntensity = 0.88,
            ColorSaturation = 1.0,
            EdgeIllumination = 0.70,
            InnerHighlight = 0.55,
            OuterShadow = 0.24,
            ReflectionIntensity = 0.30,
            OpticalDistortion = 0.16,
        },
        MaterialPresetKind.Chromatic => new MaterialSettings
        {
            Preset = MaterialPresetKind.Chromatic,
            Quality = VisualQualityMode.HighQuality,
            Transparency = 0.25,
            BackgroundBlur = 0.80,
            SurfaceTintHex = accentHex ?? "#1A1228",
            FrostIntensity = 0.64,
            ColorSaturation = 1.35,
            EdgeIllumination = 0.74,
            InnerHighlight = 0.52,
            OuterShadow = 0.44,
            ReflectionIntensity = 0.34,
            OpticalDistortion = 0.56,
        },
        _ => new MaterialSettings { Preset = MaterialPresetKind.Custom },
    };

    public static ResolvedMaterial Resolve(
        AppearanceSettings appearance,
        DesignTokens tokens,
        ColorToken? artworkAccent,
        bool highContrast,
        bool safeMode)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        ArgumentNullException.ThrowIfNull(tokens);

        var m = appearance.Material ?? Preset(MaterialPresetKind.PrismGlass);
        if (m.Preset != MaterialPresetKind.Custom)
        {
            // Keep preset defaults synchronized while still respecting the user's chosen Quality mode.
            var template = Preset(m.Preset, appearance.AccentHex);
            m = template with { Quality = m.Quality };
        }

        var opaqueFallback = highContrast || safeMode || appearance.DisableAdvancedEffects
            || m.Quality == VisualQualityMode.Performance;

        if (highContrast)
        {
            var black = ColorToken.FromHex("#000000");
            var white = ColorToken.FromHex("#FFFFFF");
            return new ResolvedMaterial(
                m.Preset, VisualQualityMode.Performance,
                black, black, white, white, white,
                SurfaceAlpha: 1.0, AcrylicTintOpacity: 1.0, AcrylicLuminosityOpacity: 1.0,
                EdgeRimAlpha: 1.0, InnerFresnelAlpha: 0, ReflectionAlpha: 0, PrismDispersionAlpha: 0,
                ShadowOpacity: 0, UseAcrylicFrost: false, IsLightSurface: false, IsOpaqueFallback: true);
        }

        ColorToken baseTint;
        try { baseTint = ColorToken.FromHex(m.SurfaceTintHex); }
        catch (FormatException) { baseTint = tokens.Surface; }

        var activeAccent = (appearance.UseArtworkAccent && artworkAccent is { } art)
            ? art
            : tokens.Accent;
        activeAccent = Saturate(activeAccent, m.ColorSaturation);

        if (m.Preset == MaterialPresetKind.Chromatic)
        {
            baseTint = Mix(ColorToken.FromHex("#0D101A"), activeAccent, 0.24);
        }
        else if (appearance.Theme == ThemeKind.Arctic && m.Preset != MaterialPresetKind.Obsidian && m.Preset != MaterialPresetKind.SmokedGlass)
        {
            // Respect light theme selection gracefully
            baseTint = tokens.Surface;
        }

        var isLight = baseTint.Luminance > 0.45;
        var secondaryTint = m.Preset switch
        {
            MaterialPresetKind.Aurora => Mix(baseTint, ColorToken.FromHex("#183B56"), 0.48),
            MaterialPresetKind.PrismGlass => Mix(baseTint, activeAccent, 0.14),
            MaterialPresetKind.Chromatic => Mix(baseTint, activeAccent, 0.34),
            MaterialPresetKind.Ceramic => ColorToken.FromHex("#FFFFFF"),
            _ => Mix(baseTint, tokens.SurfaceElevated, 0.35),
        };

        // Spectral edge dispersion stops (subtle cyan -> violet -> warm rose/amber for Prism/Crystal, teal/violet for Aurora)
        var (specA, specB, specC) = m.Preset switch
        {
            MaterialPresetKind.Aurora => (ColorToken.FromHex("#5EEAD4"), ColorToken.FromHex("#818CF8"), ColorToken.FromHex("#38BDF8")),
            MaterialPresetKind.Chromatic => (activeAccent, Mix(activeAccent, ColorToken.FromHex("#FFFFFF"), 0.35), Mix(activeAccent, ColorToken.FromHex("#38BDF8"), 0.35)),
            MaterialPresetKind.Ceramic => (ColorToken.FromHex("#FFFFFF"), ColorToken.FromHex("#DBEAFE"), ColorToken.FromHex("#F3E8FF")),
            _ => (ColorToken.FromHex("#7DD3FC"), ColorToken.FromHex("#C4B5FD"), ColorToken.FromHex("#FDA4AF")),
        };

        if (opaqueFallback)
        {
            return new ResolvedMaterial(
                m.Preset, VisualQualityMode.Performance,
                baseTint, secondaryTint, specA, specB, specC,
                SurfaceAlpha: 0.98,
                AcrylicTintOpacity: 0.98,
                AcrylicLuminosityOpacity: 0.98,
                EdgeRimAlpha: Math.Clamp(m.EdgeIllumination * 0.35, 0.08, 0.40),
                InnerFresnelAlpha: 0,
                ReflectionAlpha: 0,
                PrismDispersionAlpha: 0,
                ShadowOpacity: Math.Clamp(m.OuterShadow * 0.5, 0, 0.35),
                UseAcrylicFrost: false,
                IsLightSurface: isLight,
                IsOpaqueFallback: true);
        }

        var balanced = m.Quality == VisualQualityMode.Balanced;
        var alpha = Math.Clamp(1.0 - m.Transparency, 0.22, 1.0);
        var frost = Math.Clamp(m.FrostIntensity, 0.0, 1.0);
        var blur = Math.Clamp(m.BackgroundBlur, 0.0, 1.0);

        return new ResolvedMaterial(
            m.Preset,
            m.Quality,
            baseTint,
            secondaryTint,
            specA,
            specB,
            specC,
            SurfaceAlpha: alpha,
            AcrylicTintOpacity: Math.Clamp(alpha * (0.55 + (0.40 * frost)), 0.18, 0.96),
            AcrylicLuminosityOpacity: Math.Clamp(0.60 + (0.35 * frost), 0.35, 0.96),
            EdgeRimAlpha: Math.Clamp(m.EdgeIllumination * 0.62, 0.05, 0.72),
            InnerFresnelAlpha: balanced ? m.InnerHighlight * 0.16 : Math.Clamp(m.InnerHighlight * 0.32, 0, 0.42),
            ReflectionAlpha: balanced ? m.ReflectionIntensity * 0.12 : Math.Clamp(m.ReflectionIntensity * 0.26, 0, 0.38),
            PrismDispersionAlpha: balanced ? 0 : Math.Clamp(m.OpticalDistortion * 0.48, 0, 0.52),
            ShadowOpacity: Math.Clamp(m.OuterShadow, 0, 0.75),
            UseAcrylicFrost: blur > 0.08 && m.Transparency > 0.05,
            IsLightSurface: isLight,
            IsOpaqueFallback: false);
    }

    /// <summary>Adapts text &amp; surface tokens when a light material (e.g. Ceramic) or tinted material is active.</summary>
    public static DesignTokens AdaptTokens(DesignTokens tokens, ResolvedMaterial mat)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(mat);
        if (mat.IsLightSurface && tokens.Surface.Luminance <= 0.45)
        {
            var accent = ThemeCatalog.LegibleAccent(tokens.Accent, mat.BaseTint);
            return tokens with
            {
                Surface = mat.BaseTint,
                SurfaceElevated = ColorToken.FromHex("#FFFFFF"),
                Stroke = ColorToken.FromHex("#220F172A"),
                TextPrimary = ColorToken.FromHex("#0F172A"),
                TextSecondary = ColorToken.FromHex("#475569"),
                Accent = accent,
                SurfaceOpacity = mat.SurfaceAlpha,
            };
        }
        if (!mat.IsLightSurface && tokens.Surface.Luminance > 0.45 && mat.Preset is MaterialPresetKind.Obsidian or MaterialPresetKind.SmokedGlass)
        {
            var accent = ThemeCatalog.LegibleAccent(tokens.Accent, mat.BaseTint);
            return tokens with
            {
                Surface = mat.BaseTint,
                SurfaceElevated = mat.SecondaryTint,
                Stroke = ColorToken.FromHex("#22FFFFFF"),
                TextPrimary = ColorToken.FromHex("#F4F6FB"),
                TextSecondary = ColorToken.FromHex("#A3ADC2"),
                Accent = accent,
                SurfaceOpacity = mat.SurfaceAlpha,
            };
        }
        return tokens with
        {
            Surface = mat.BaseTint,
            SurfaceElevated = mat.SecondaryTint,
            SurfaceOpacity = mat.SurfaceAlpha,
        };
    }

    public static ColorToken Mix(ColorToken a, ColorToken b, double t)
    {
        var k = Math.Clamp(t, 0, 1);
        byte Lerp(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + ((y - x) * k)), 0, 255);
        return new ColorToken(Lerp(a.A, b.A), Lerp(a.R, b.R), Lerp(a.G, b.G), Lerp(a.B, b.B));
    }

    private static ColorToken Saturate(ColorToken c, double factor)
    {
        if (Math.Abs(factor - 1.0) < 0.02) return c;
        var avg = (0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B);
        byte Adj(byte ch) => (byte)Math.Clamp(Math.Round(avg + ((ch - avg) * factor)), 0, 255);
        return c with { R = Adj(c.R), G = Adj(c.G), B = Adj(c.B) };
    }
}
