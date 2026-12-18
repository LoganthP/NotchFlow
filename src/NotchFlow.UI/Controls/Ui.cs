using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using Windows.UI.Text;

namespace NotchFlow.UI.Controls;

/// <summary>
/// Brushes for one theme. The island, widgets and the Studio all draw from the same palette, so a theme change
/// propagates to every surface. Semantic colours follow the design system (success, warning, error).
/// </summary>
public sealed class UiPalette
{
    public UiPalette(DesignTokens t)
    {
        Tokens = t;
        IsLight = t.Surface.Luminance > 0.5;
        Background = B(t.Surface);
        Surface = B(Mix(t.Surface, IsLight ? ColorToken.FromHex("#000000") : ColorToken.FromHex("#FFFFFF"), IsLight ? 0.03 : 0.035));
        Elevated = B(t.SurfaceElevated);
        Interactive = B(Mix(t.SurfaceElevated, IsLight ? ColorToken.FromHex("#000000") : ColorToken.FromHex("#FFFFFF"), 0.07));
        Stroke = B(t.Stroke);
        StrokeStrong = B(t.Stroke.WithAlpha(Math.Min(1, (t.Stroke.A / 255.0) * 2.2)));
        Text = B(t.TextPrimary);
        TextSecondary = B(t.TextSecondary);
        Accent = B(t.Accent);
        AccentSoft = B(t.Accent.WithAlpha(0.16));
        OnAccent = B(ThemeCatalog.ReadableOn(t.Accent));
        Success = B(ColorToken.FromHex(IsLight ? "#059669" : "#34D399"));
        Warning = B(ColorToken.FromHex(IsLight ? "#B45309" : "#FBBF24"));
        Error = B(ColorToken.FromHex(IsLight ? "#E11D48" : "#FB7185"));
        Secondary = B(ColorToken.FromHex(IsLight ? "#2563EB" : "#60A5FA"));
    }

    public DesignTokens Tokens { get; }
    public bool IsLight { get; }
    public SolidColorBrush Background { get; }
    public SolidColorBrush Surface { get; }
    public SolidColorBrush Elevated { get; }
    public SolidColorBrush Interactive { get; }
    public SolidColorBrush Stroke { get; }
    public SolidColorBrush StrokeStrong { get; }
    public SolidColorBrush Text { get; }
    public SolidColorBrush TextSecondary { get; }
    public SolidColorBrush Accent { get; }
    public SolidColorBrush AccentSoft { get; }
    public SolidColorBrush OnAccent { get; }
    public SolidColorBrush Success { get; }
    public SolidColorBrush Warning { get; }
    public SolidColorBrush Error { get; }
    public SolidColorBrush Secondary { get; }

    /// <summary>Widget accent: user override, else the widget's category colour, else the theme accent.</summary>
    public SolidColorBrush AccentFor(WidgetDescriptor d, WidgetConfig? c)
    {
        if (c?.Appearance.AccentHex is { } hex)
        {
            return B(ColorToken.FromHex(hex));
        }
        if (d.MetricColorHex is { } m)
        {
            var color = ColorToken.FromHex(m);
            return B(IsLight ? ThemeCatalog.LegibleAccent(color, Tokens.Surface) : color);
        }
        return Accent;
    }

    public SolidColorBrush LevelBrush(MetricLevel level, SolidColorBrush normal) => level switch
    {
        MetricLevel.Critical => Error,
        MetricLevel.Warning => Warning,
        _ => normal,
    };

    public static SolidColorBrush B(ColorToken c) => new(global::Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B));

    public static SolidColorBrush Hex(string hex) => B(ColorToken.FromHex(hex));

    private static ColorToken Mix(ColorToken a, ColorToken b, double t) => new(255,
        (byte)(a.R + ((b.R - a.R) * t)), (byte)(a.G + ((b.G - a.G) * t)), (byte)(a.B + ((b.B - a.B) * t)));
}

/// <summary>Builder helpers for code-built views. Keeps typography and spacing on the design-system scale.</summary>
public static class Ui
{
    public const string IconFont = "Segoe Fluent Icons,Segoe MDL2 Assets";
    public const string MonoFont = "Cascadia Mono,Consolas";

    // Spacing scale: 4, 8, 12, 16, 20, 24, 32, 48.
    public const double S1 = 4, S2 = 8, S3 = 12, S4 = 16, S5 = 20, S6 = 24, S7 = 32, S8 = 48;

    public static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null, bool tabular = false, bool wrap = false, int maxLines = 1)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = brush,
            FontWeight = weight ?? FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = wrap ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap,
            MaxLines = maxLines,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (tabular)
        {
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        }
        return t;
    }

    public static TextBlock Caption(string text, UiPalette p) => Text(text, 12, p.TextSecondary, wrap: true, maxLines: 4);

    public static TextBlock Label(string text, UiPalette p) => Text(text, 13, p.Text);

    public static TextBlock Heading(string text, UiPalette p, double size = 15) => Text(text, size, p.Text, FontWeights.SemiBold);

    public static TextBlock Metric(string text, UiPalette p, double size = 26) => Text(text, size, p.Text, FontWeights.SemiBold, tabular: true);

    public static FontIcon Icon(string glyph, double size, Brush brush) => new()
    {
        Glyph = glyph,
        FontSize = size,
        Foreground = brush,
        FontFamily = new FontFamily(IconFont),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static FontWeight Weight(FontWeightKind k, FontWeight fallback) => k switch
    {
        FontWeightKind.Light => FontWeights.Light,
        FontWeightKind.Regular => FontWeights.Normal,
        FontWeightKind.SemiBold => FontWeights.SemiBold,
        FontWeightKind.Bold => FontWeights.Bold,
        _ => fallback,
    };

    public static StackPanel Row(double spacing, params UIElement[] children)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children)
        {
            s.Children.Add(c);
        }
        return s;
    }

    public static StackPanel Column(double spacing, params UIElement[] children)
    {
        var s = new StackPanel { Spacing = spacing };
        foreach (var c in children)
        {
            s.Children.Add(c);
        }
        return s;
    }

    public static Border Card(UIElement child, UiPalette p, double padding = 16, double radius = 16, Brush? background = null) => new()
    {
        Child = child,
        Padding = new Thickness(padding),
        CornerRadius = new CornerRadius(radius),
        Background = background ?? p.Surface,
        BorderBrush = p.Stroke,
        BorderThickness = new Thickness(1),
    };

    /// <summary>Round icon button with an accessible name and tooltip.</summary>
    public static Button IconButton(string glyph, string name, UiPalette p, Action onClick, double size = 32, double iconSize = 14, Brush? background = null)
    {
        var b = new Button
        {
            Content = Icon(glyph, iconSize, p.Text),
            Width = size,
            Height = size,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(size / 2),
            Background = background ?? p.Interactive,
            BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(b, name);
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button Pill(string text, UiPalette p, Action onClick, bool primary = false, string? glyph = null)
    {
        var content = glyph is null
            ? (UIElement)Text(text, 13, primary ? p.OnAccent : p.Text, FontWeights.SemiBold)
            : Row(6, Icon(glyph, 12, primary ? p.OnAccent : p.Text), Text(text, 13, primary ? p.OnAccent : p.Text, FontWeights.SemiBold));
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(14, 7, 14, 7),
            CornerRadius = new CornerRadius(16),
            Background = primary ? p.Accent : p.Interactive,
            BorderBrush = p.Stroke,
            BorderThickness = new Thickness(primary ? 0 : 1),
        };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Status shown as a coloured dot plus words, never by colour alone.</summary>
    public static StackPanel Status(string text, Brush dot, UiPalette p) =>
        Row(6, new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = dot, VerticalAlignment = VerticalAlignment.Center },
            Text(text, 12, p.TextSecondary));

    public static Grid Grid2(UIElement left, UIElement right, GridLength? leftWidth = null)
    {
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = leftWidth ?? new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn((FrameworkElement)right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    public static T Named<T>(this T element, string name) where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }
}
