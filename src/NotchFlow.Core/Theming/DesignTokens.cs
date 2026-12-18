using System.Globalization;
using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Theming;

/// <summary>Platform-neutral colour (sRGB, straight alpha).</summary>
public readonly record struct ColorToken(byte A, byte R, byte G, byte B)
{
    public static ColorToken FromHex(string hex)
    {
        var h = hex.TrimStart('#');
        return h.Length switch
        {
            6 => new ColorToken(255, P(h, 0), P(h, 2), P(h, 4)),
            8 => new ColorToken(P(h, 0), P(h, 2), P(h, 4), P(h, 6)),
            _ => throw new FormatException($"Invalid colour '{hex}'."),
        };

        static byte P(string s, int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    public ColorToken WithAlpha(double opacity) => this with { A = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255) };

    /// <summary>WCAG relative luminance.</summary>
    public double Luminance
    {
        get
        {
            static double Ch(byte c)
            {
                var s = c / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return (0.2126 * Ch(R)) + (0.7152 * Ch(G)) + (0.0722 * Ch(B));
        }
    }

    public static double ContrastRatio(ColorToken a, ColorToken b)
    {
        var (l1, l2) = (Math.Max(a.Luminance, b.Luminance), Math.Min(a.Luminance, b.Luminance));
        return (l1 + 0.05) / (l2 + 0.05);
    }

    public string ToHex() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

public enum SurfaceMaterial
{
    Solid,
    Acrylic,
    Mica,
}

/// <summary>Every visual constant the island and settings preview use. Components never hard-code colours.</summary>
public sealed record DesignTokens(
    string Name,
    ColorToken Surface,
    ColorToken SurfaceElevated,
    ColorToken Stroke,
    ColorToken TextPrimary,
    ColorToken TextSecondary,
    ColorToken Accent,
    SurfaceMaterial Material,
    double SurfaceOpacity,
    double BlurIntensity,
    double ShadowOpacity,
    double ShadowBlur,
    string FontFamily,
    double FontSize,
    double Spacing,
    bool DynamicAccent);

public static class ThemeCatalog
{
    public static DesignTokens Resolve(AppearanceSettings a, bool highContrast)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (highContrast)
        {
            // High contrast: solid black, white text, no translucency or shadows.
            return new DesignTokens("HighContrast", C("#000000"), C("#000000"), C("#FFFFFF"), C("#FFFFFF"), C("#FFFFFF"), C("#FFFF00"),
                SurfaceMaterial.Solid, 1, 0, 0, 0, a.FontFamily, a.FontSize, 8, DynamicAccent: false);
        }

        var t = a.Theme switch
        {
            ThemeKind.Frost => new DesignTokens("Frost", C("#1C1F26"), C("#2A2E38"), C("#33FFFFFF"), C("#F5F7FA"), C("#B3BAC5"), C("#8FD3FF"),
                SurfaceMaterial.Acrylic, 0.72, 0.8, 0.3, 24, a.FontFamily, a.FontSize, 8, DynamicAccent: false),
            ThemeKind.Aurora => new DesignTokens("Aurora Glass", C("#0E1626"), C("#17223A"), C("#2660A5FA"), C("#F1F6FF"), C("#A9B6CE"), C("#5EEAD4"),
                SurfaceMaterial.Acrylic, 0.82, 0.7, 0.4, 28, a.FontFamily, a.FontSize, 8, DynamicAccent: true),
            ThemeKind.Fluent => new DesignTokens("Fluent", C("#202020"), C("#2C2C2C"), C("#1FFFFFFF"), C("#FFFFFF"), C("#C5C5C5"), C("#60CDFF"),
                SurfaceMaterial.Mica, 0.9, 0.5, 0.28, 20, "Segoe UI Variable Text", a.FontSize, 8, DynamicAccent: false),
            ThemeKind.Midnight => new DesignTokens("Midnight", C("#0A1024"), C("#141C38"), C("#2A6C8CFF"), C("#E8EEFF"), C("#9AA6CC"), C("#7AA2FF"),
                SurfaceMaterial.Solid, 0.97, 0, 0.42, 26, a.FontFamily, a.FontSize, 8, DynamicAccent: false),
            ThemeKind.Custom => new DesignTokens("Custom", C(a.BackgroundHex), Lighten(C(a.BackgroundHex), 0.08), C("#22FFFFFF"),
                ReadableOn(C(a.BackgroundHex)), ReadableOn(C(a.BackgroundHex)).WithAlpha(0.7), C(a.AccentHex),
                a.BlurIntensity > 0 ? SurfaceMaterial.Acrylic : SurfaceMaterial.Solid, a.SurfaceOpacity, a.BlurIntensity, a.ShadowIntensity, 24,
                a.FontFamily, a.FontSize, 8, a.UseArtworkAccent),
            // Direction B: atmospheric translucent glass with teal/blue/violet light.
            ThemeKind.Arctic => new DesignTokens("Arctic", C("#F5F7FB"), C("#FFFFFF"), C("#1A0F172A"), C("#0F172A"), C("#475569"), C("#2563EB"),
                SurfaceMaterial.Solid, 0.98, 0, 0.22, 22, a.FontFamily, a.FontSize, 8, DynamicAccent: false),
            ThemeKind.Graphite => new DesignTokens("Graphite", C("#17181C"), C("#222329"), C("#1CFFFFFF"), C("#F2F2F4"), C("#A3A3AD"), C("#F59E0B"),
                SurfaceMaterial.Solid, 1, 0, 0.3, 22, a.FontFamily, a.FontSize, 8, DynamicAccent: false),
            ThemeKind.Cyber => new DesignTokens("Cyber", C("#05060A"), C("#0D1018"), C("#3322D3EE"), C("#E6FBFF"), C("#8BA3B5"), C("#22D3EE"),
                SurfaceMaterial.Solid, 1, 0, 0.45, 28, a.FontFamily, a.FontSize, 8, DynamicAccent: false),
            ThemeKind.Minimal => new DesignTokens("Minimal", C("#111111"), C("#1A1A1A"), C("#10FFFFFF"), C("#FAFAFA"), C("#A1A1AA"), C("#D4D4D8"),
                SurfaceMaterial.Solid, 1, 0, 0.18, 16, a.FontFamily, a.FontSize, 8, DynamicAccent: false),
            // Direction C: expressive, category-coloured accents.
            ThemeKind.Chromatic => new DesignTokens("Chromatic", C("#0F1117"), C("#1A1D27"), C("#1FFFFFFF"), C("#F4F5FA"), C("#A0A7B8"), C("#F472B6"),
                SurfaceMaterial.Solid, 1, 0, 0.35, 24, a.FontFamily, a.FontSize, 8, DynamicAccent: true),
            // Direction A (default): Obsidian Studio — near-black slate, violet accent, illuminated hairline edges.
            _ => new DesignTokens("Obsidian", C("#0B0D12"), C("#191D29"), C("#14FFFFFF"), C("#F4F5FA"), C("#A0A7B8"), C("#A78BFA"),
                SurfaceMaterial.Solid, 1, 0, 0.35, 24, a.FontFamily, a.FontSize, 8, DynamicAccent: true),
        };

        return a.Theme == ThemeKind.Custom ? t : t with { DynamicAccent = t.DynamicAccent && a.UseArtworkAccent };
    }

    /// <summary>Picks black or white text, whichever contrasts more with the background.</summary>
    /// <summary>Display names for the gallery, in gallery order.</summary>
    public static IReadOnlyList<(ThemeKind Kind, string Name, string Tagline)> Gallery { get; } =
    [
        (ThemeKind.Obsidian, "Obsidian Studio", "Near-black slate, violet light. The default."),
        (ThemeKind.Aurora, "Aurora Glass", "Translucent layers with teal and blue light."),
        (ThemeKind.Chromatic, "Chromatic Modular", "Expressive accents per widget category."),
        (ThemeKind.Midnight, "Midnight", "Deep blue, calm and cool."),
        (ThemeKind.Arctic, "Arctic", "Light surfaces for bright desktops."),
        (ThemeKind.Graphite, "Graphite", "Neutral grey with amber highlights."),
        (ThemeKind.Cyber, "Cyber", "High-contrast cyan on black."),
        (ThemeKind.Minimal, "Minimal", "Monochrome, no colour accents."),
        (ThemeKind.Frost, "Frost", "Frosted glass."),
        (ThemeKind.Fluent, "Fluent", "Windows-style surfaces."),
        (ThemeKind.Custom, "Custom", "Your own colours."),
    ];

    public static DesignTokens Preview(ThemeKind kind) => Resolve(new AppearanceSettings { Theme = kind }, highContrast: false);

    /// <summary>Default per-category accents used by Chromatic and by monitoring widgets.</summary>
    public static ColorToken CategoryAccent(string? metricHex, ColorToken fallback) =>
        metricHex is null ? fallback : ColorToken.FromHex(metricHex);

    public static ColorToken ReadableOn(ColorToken background) =>
        ColorToken.ContrastRatio(background, C("#FFFFFF")) >= ColorToken.ContrastRatio(background, C("#000000")) ? C("#FFFFFF") : C("#000000");

    /// <summary>
    /// Adjusts an artwork-derived accent so it stays legible on the surface (≥ 3:1, the WCAG non-text minimum).
    /// </summary>
    public static ColorToken LegibleAccent(ColorToken accent, ColorToken surface)
    {
        var c = accent with { A = 255 };
        for (var i = 0; i < 10 && ColorToken.ContrastRatio(c, surface) < 3; i++)
        {
            c = surface.Luminance < 0.5 ? Lighten(c, 0.12) : Lighten(c, -0.12);
        }
        return c;
    }

    private static ColorToken C(string hex) => ColorToken.FromHex(hex);

    private static ColorToken Lighten(ColorToken c, double amount)
    {
        byte L(byte v) => (byte)Math.Clamp(Math.Round(amount >= 0 ? v + ((255 - v) * amount) : v * (1 + amount)), 0, 255);
        return c with { R = L(c.R), G = L(c.G), B = L(c.B) };
    }
}
