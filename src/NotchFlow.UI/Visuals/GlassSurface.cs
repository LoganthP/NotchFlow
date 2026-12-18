using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Theming;
using Windows.Foundation;
using Windows.UI;

namespace NotchFlow.UI.Visuals;

/// <summary>
/// Centralized native WinUI 3 liquid-glass material renderer.
/// Works reliably on WS_EX_NOACTIVATE transparent overlays (never dropping to an unfocused grey fallback),
/// shares identical optical layers between the live floating island, widget sub-surfaces, Material Gallery,
/// and interactive desktop preview, and degrades cleanly to a single opaque brush in Performance / Safe / High-Contrast modes.
/// </summary>
public static class GlassMaterialRenderer
{
    public static Color ToColor(ColorToken c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>Builds the primary translucent or opaque surface brush for the island container.</summary>
    public static Brush CreateSurfaceBrush(ResolvedMaterial mat, ColorToken? artworkAccent = null, bool useArtworkTint = false)
    {
        if (mat.IsOpaqueFallback)
        {
            return new SolidColorBrush(ToColor(mat.BaseTint.WithAlpha(mat.SurfaceAlpha)));
        }

        var topTint = mat.BaseTint;
        var bottomTint = mat.SecondaryTint;
        if (useArtworkTint && artworkAccent is { } art)
        {
            topTint = MaterialCatalog.Mix(topTint, art, 0.22);
            bottomTint = MaterialCatalog.Mix(bottomTint, art, 0.12);
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.12, 0.0),
            EndPoint = new Point(0.88, 1.0),
        };
        var topAlpha = Math.Clamp(mat.SurfaceAlpha * 0.94, 0.16, 1.0);
        var midAlpha = mat.SurfaceAlpha;
        var botAlpha = Math.Clamp(mat.SurfaceAlpha * 1.04, 0.20, 1.0);

        brush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = ToColor(topTint.WithAlpha(topAlpha)) });
        brush.GradientStops.Add(new GradientStop { Offset = 0.52, Color = ToColor(mat.BaseTint.WithAlpha(midAlpha)) });
        brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ToColor(bottomTint.WithAlpha(botAlpha)) });
        return brush;
    }

    /// <summary>Builds the outer perimeter stroke brush (specular top + prism edge catch-light).</summary>
    public static Brush CreatePerimeterStroke(ResolvedMaterial mat)
    {
        if (mat.IsOpaqueFallback)
        {
            var c = mat.IsLightSurface ? Color.FromArgb(48, 15, 23, 42) : Color.FromArgb((byte)Math.Round(mat.EdgeRimAlpha * 255), 255, 255, 255);
            return new SolidColorBrush(c);
        }

        var rim = new LinearGradientBrush { StartPoint = new Point(0.2, 0.0), EndPoint = new Point(0.8, 1.0) };
        var topA = (byte)Math.Clamp(Math.Round(mat.EdgeRimAlpha * 255), 16, 235);
        var midA = (byte)Math.Clamp(Math.Round(mat.EdgeRimAlpha * 95), 10, 120);
        var botA = (byte)Math.Clamp(Math.Round(mat.EdgeRimAlpha * 145), 12, 160);

        if (mat.PrismDispersionAlpha > 0.04)
        {
            var pA = Math.Max(midA, (byte)Math.Clamp(Math.Round(mat.PrismDispersionAlpha * 230), 20, 220));
            rim.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(topA, 255, 255, 255) });
            rim.GradientStops.Add(new GradientStop { Offset = 0.28, Color = ToColor(mat.SpectralA with { A = pA }) });
            rim.GradientStops.Add(new GradientStop { Offset = 0.64, Color = ToColor(mat.SpectralB with { A = midA }) });
            rim.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ToColor(mat.SpectralC with { A = botA }) });
        }
        else if (mat.IsLightSurface)
        {
            rim.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(topA, 255, 255, 255) });
            rim.GradientStops.Add(new GradientStop { Offset = 0.5, Color = Color.FromArgb(40, 15, 23, 42) });
            rim.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(64, 15, 23, 42) });
        }
        else
        {
            rim.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(topA, 255, 255, 255) });
            rim.GradientStops.Add(new GradientStop { Offset = 0.5, Color = Color.FromArgb(midA, 255, 255, 255) });
            rim.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(botA, 200, 220, 255) });
        }
        return rim;
    }

    /// <summary>Creates a subtle elevated translucent glass card fill for widgets inside the workspace or Studio.</summary>
    public static Brush CreateSubCardFill(ResolvedMaterial mat, string? customHex = null, double? opacityOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(customHex))
        {
            try
            {
                var c = ColorToken.FromHex(customHex);
                return new SolidColorBrush(ToColor(c.WithAlpha(opacityOverride ?? 0.88)));
            }
            catch (FormatException)
            {
            }
        }

        if (mat.IsLightSurface)
        {
            var a = (byte)Math.Round(Math.Clamp(opacityOverride ?? 0.72, 0.25, 1.0) * 255);
            return new SolidColorBrush(Color.FromArgb(a, 255, 255, 255));
        }

        if (mat.IsOpaqueFallback)
        {
            return new SolidColorBrush(ToColor(mat.SecondaryTint.WithAlpha(opacityOverride ?? 0.95)));
        }

        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (opacityOverride is { } customOp)
        {
            var aTop = (byte)Math.Round(Math.Clamp(customOp, 0.05, 0.96) * 255);
            var aBot = (byte)Math.Round(Math.Clamp(customOp * 0.85, 0.04, 0.94) * 255);
            brush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(aTop, 22, 27, 42) });
            brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(aBot, 14, 17, 28) });
            return brush;
        }
        // Rich dark-tinted glass well with subtle top sheen so white text maintains high contrast over any desktop window
        brush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(148, 24, 29, 45) });
        brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(168, 13, 16, 26) });
        return brush;
    }

    /// <summary>Creates a subtle top-lit hairline stroke for widget sub-cards.</summary>
    public static Brush CreateSubCardStroke(ResolvedMaterial mat)
    {
        if (mat.IsLightSurface)
        {
            return new SolidColorBrush(Color.FromArgb(32, 15, 23, 42));
        }
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(46, 255, 255, 255) });
        brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(16, 255, 255, 255) });
        return brush;
    }

    /// <summary>Computes asymmetric corner radius when top-edge attached notch geometry is selected.</summary>
    public static CornerRadius ResolveCornerRadius(NotchShape shape, double radius) =>
        shape == NotchShape.TopAttachedNotch
            ? new CornerRadius(0, 0, radius, radius)
            : new CornerRadius(radius);
}

/// <summary>
/// Hit-test-invisible multi-layer optical overlay placed inside the floating island and interactive preview:
/// renders frost luminosity veil, diagonal glass reflection sheen, inner fresnel highlight, prism dispersion edge,
/// and sculpted concave top-bezel ears when <see cref="NotchShape.TopAttachedNotch"/> is active.
/// </summary>
public sealed partial class GlassOpticalLayer : Grid
{
    private readonly Border _frostVeil = new() { IsHitTestVisible = false };
    private readonly Border _reflectionSheen = new() { IsHitTestVisible = false };
    private readonly Border _innerFresnel = new() { IsHitTestVisible = false, Margin = new Thickness(1), BorderThickness = new Thickness(1) };
    private readonly Border _prismEdge = new() { IsHitTestVisible = false, BorderThickness = new Thickness(1.2) };
    private readonly Microsoft.UI.Xaml.Shapes.Path _leftEar;
    private readonly Microsoft.UI.Xaml.Shapes.Path _rightEar;

    public GlassOpticalLayer()
    {
        IsHitTestVisible = false;
        _leftEar = CreateEar(left: true);
        _rightEar = CreateEar(left: false);
        Children.Add(_frostVeil);
        Children.Add(_reflectionSheen);
        Children.Add(_innerFresnel);
        Children.Add(_prismEdge);
        Children.Add(_leftEar);
        Children.Add(_rightEar);
    }

    public void UpdateCornerRadius(CornerRadius radius, bool topAttached)
    {
        _frostVeil.CornerRadius = radius;
        _reflectionSheen.CornerRadius = radius;
        _prismEdge.CornerRadius = radius;
        _innerFresnel.CornerRadius = new CornerRadius(
            Math.Max(0, radius.TopLeft - 1),
            Math.Max(0, radius.TopRight - 1),
            Math.Max(0, radius.BottomRight - 1),
            Math.Max(0, radius.BottomLeft - 1));

        var earVis = topAttached ? Visibility.Visible : Visibility.Collapsed;
        _leftEar.Visibility = earVis;
        _rightEar.Visibility = earVis;
    }

    public void Apply(ResolvedMaterial mat, Color fillForEars)
    {
        _leftEar.Fill = new SolidColorBrush(fillForEars);
        _rightEar.Fill = new SolidColorBrush(fillForEars);

        if (mat.IsOpaqueFallback)
        {
            _frostVeil.Visibility = Visibility.Collapsed;
            _reflectionSheen.Visibility = Visibility.Collapsed;
            _innerFresnel.Visibility = Visibility.Collapsed;
            _prismEdge.Visibility = Visibility.Collapsed;
            return;
        }

        // 1. Soft frost diffusion veil
        _frostVeil.Visibility = Visibility.Visible;
        var frostBrush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.0),
            GradientOrigin = new Point(0.5, 0.0),
            RadiusX = 0.85,
            RadiusY = 0.95,
        };
        var veilAlpha = (byte)Math.Clamp(Math.Round(mat.InnerFresnelAlpha * 72), 0, 42);
        var lightColor = mat.IsLightSurface ? Color.FromArgb(veilAlpha, 255, 255, 255) : Color.FromArgb(veilAlpha, 220, 232, 255);
        frostBrush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = lightColor });
        frostBrush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(0, lightColor.R, lightColor.G, lightColor.B) });
        _frostVeil.Background = frostBrush;

        // 2. Diagonal glass reflection sheen
        if (mat.ReflectionAlpha > 0.01)
        {
            _reflectionSheen.Visibility = Visibility.Visible;
            var sheen = new LinearGradientBrush { StartPoint = new Point(0.05, 0.0), EndPoint = new Point(0.72, 1.0) };
            var peak = (byte)Math.Clamp(Math.Round(mat.ReflectionAlpha * 255), 4, 96);
            var mid = (byte)(peak / 3);
            sheen.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(peak, 255, 255, 255) });
            sheen.GradientStops.Add(new GradientStop { Offset = 0.34, Color = Color.FromArgb(mid, 255, 255, 255) });
            sheen.GradientStops.Add(new GradientStop { Offset = 0.58, Color = Color.FromArgb(0, 255, 255, 255) });
            _reflectionSheen.Background = sheen;
        }
        else
        {
            _reflectionSheen.Visibility = Visibility.Collapsed;
        }

        // 3. Inner fresnel lens ring
        if (mat.InnerFresnelAlpha > 0.01)
        {
            _innerFresnel.Visibility = Visibility.Visible;
            var fresnel = new LinearGradientBrush { StartPoint = new Point(0.5, 0.0), EndPoint = new Point(0.5, 1.0) };
            var topF = (byte)Math.Clamp(Math.Round(mat.InnerFresnelAlpha * 220), 6, 110);
            var botF = (byte)Math.Clamp(Math.Round(mat.InnerFresnelAlpha * 85), 2, 50);
            fresnel.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(topF, 255, 255, 255) });
            fresnel.GradientStops.Add(new GradientStop { Offset = 0.45, Color = Color.FromArgb(0, 255, 255, 255) });
            fresnel.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(botF, 190, 215, 255) });
            _innerFresnel.BorderBrush = fresnel;
        }
        else
        {
            _innerFresnel.Visibility = Visibility.Collapsed;
        }

        // 4. Simulated optical edge refraction / spectral prism dispersion
        if (mat.PrismDispersionAlpha > 0.03)
        {
            _prismEdge.Visibility = Visibility.Visible;
            var prism = new LinearGradientBrush { StartPoint = new Point(0.0, 0.15), EndPoint = new Point(1.0, 0.85) };
            var pA = (byte)Math.Clamp(Math.Round(mat.PrismDispersionAlpha * 210), 12, 160);
            prism.GradientStops.Add(new GradientStop { Offset = 0.0, Color = GlassMaterialRenderer.ToColor(mat.SpectralA with { A = pA }) });
            prism.GradientStops.Add(new GradientStop { Offset = 0.5, Color = Color.FromArgb(0, 255, 255, 255) });
            prism.GradientStops.Add(new GradientStop { Offset = 1.0, Color = GlassMaterialRenderer.ToColor(mat.SpectralC with { A = pA }) });
            _prismEdge.BorderBrush = prism;
        }
        else
        {
            _prismEdge.Visibility = Visibility.Collapsed;
        }
    }

    private static Microsoft.UI.Xaml.Shapes.Path CreateEar(bool left)
    {
        const double s = 11;
        var fig = new PathFigure { StartPoint = left ? new Point(s, 0) : new Point(0, 0), IsClosed = true, IsFilled = true };
        if (left)
        {
            fig.Segments.Add(new LineSegment { Point = new Point(0, 0) });
            fig.Segments.Add(new BezierSegment
            {
                Point1 = new Point(s * 0.62, 0),
                Point2 = new Point(s, s * 0.38),
                Point3 = new Point(s, s),
            });
        }
        else
        {
            fig.Segments.Add(new LineSegment { Point = new Point(s, 0) });
            fig.Segments.Add(new BezierSegment
            {
                Point1 = new Point(s * 0.38, 0),
                Point2 = new Point(0, s * 0.38),
                Point3 = new Point(0, s),
            });
        }
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        return new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geo,
            Width = s,
            Height = s,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Margin = left ? new Thickness(-s + 0.5, 0, 0, 0) : new Thickness(0, 0, -s + 0.5, 0),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
    }
}
