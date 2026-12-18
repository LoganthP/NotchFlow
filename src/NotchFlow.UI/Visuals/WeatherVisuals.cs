using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using Windows.Foundation;
using Windows.UI;

namespace NotchFlow.UI.Visuals;

public enum WeatherConditionKind
{
    Sunny,
    ClearNight,
    PartlyCloudy,
    Cloudy,
    Rain,
    Thunderstorm,
    Snow,
    Fog,
}

/// <summary>
/// Original bundled vector + soft-3D visual asset library for NotchFlow weather and celestial scenes.
/// 100% local, resolution-independent at every DPI, GPU-animated via Storyboard/RenderTransform,
/// automatically paused when unloaded, and cleanly static when reduced motion is active.
/// </summary>
public static class WeatherVisuals
{
    public static WeatherConditionKind Classify(int wmoCode, bool night) => wmoCode switch
    {
        0 => night ? WeatherConditionKind.ClearNight : WeatherConditionKind.Sunny,
        1 or 2 => WeatherConditionKind.PartlyCloudy,
        3 => WeatherConditionKind.Cloudy,
        45 or 48 => WeatherConditionKind.Fog,
        >= 95 => WeatherConditionKind.Thunderstorm,
        >= 71 and <= 77 or 85 or 86 => WeatherConditionKind.Snow,
        >= 51 and <= 67 or >= 80 and <= 82 => WeatherConditionKind.Rain,
        _ => night ? WeatherConditionKind.ClearNight : WeatherConditionKind.PartlyCloudy,
    };

    public static LinearGradientBrush AtmosphericBackdrop(int wmoCode, bool night)
    {
        var kind = Classify(wmoCode, night);
        var (top, mid, bot) = kind switch
        {
            WeatherConditionKind.Sunny => ("#2E2216", "#3D2B18", "#181520"),
            WeatherConditionKind.ClearNight => ("#0E1538", "#1B1E4B", "#0B0D1D"),
            WeatherConditionKind.PartlyCloudy when night => ("#121A3E", "#1F2654", "#0E1226"),
            WeatherConditionKind.PartlyCloudy => ("#1B2A4A", "#243B64", "#12192C"),
            WeatherConditionKind.Cloudy => ("#1E2534", "#283145", "#141824"),
            WeatherConditionKind.Rain => ("#132238", "#19304E", "#0E1624"),
            WeatherConditionKind.Thunderstorm => ("#1C1733", "#2A1F47", "#110E1E"),
            WeatherConditionKind.Snow => ("#172940", "#223A58", "#121D2E"),
            WeatherConditionKind.Fog => ("#222833", "#2D3544", "#171C24"),
            _ => ("#161D33", "#1F2845", "#0E1220"),
        };
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop { Offset = 0.0, Color = ParseColor(top) });
        brush.GradientStops.Add(new GradientStop { Offset = 0.55, Color = ParseColor(mid) });
        brush.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ParseColor(bot) });
        return brush;
    }

    /// <summary>Draws an original animated (or static) weather condition illustration at the requested DIP size.</summary>
    public static Viewbox DrawCondition(
        int wmoCode,
        bool night,
        double size,
        WeatherIllustrationStyle style,
        bool animate,
        double intensity = 1.0,
        double speed = 1.0)
    {
        var kind = Classify(wmoCode, night);
        var scene = new Canvas { Width = 96, Height = 96 };
        var story = new Storyboard();
        var sp = Math.Clamp(speed, 0.3, 2.0);
        var amp = Math.Clamp(intensity, 0.2, 1.5);

        if (style == WeatherIllustrationStyle.Minimal)
        {
            DrawMinimal(scene, kind, night, animate ? story : null, sp, amp);
        }
        else
        {
            if (style == WeatherIllustrationStyle.Atmospheric)
            {
                var halo = new Ellipse
                {
                    Width = 84,
                    Height = 84,
                    Fill = Radial(kind == WeatherConditionKind.Sunny ? "#44FFB84D" : night ? "#446366F1" : "#3860A5FA", "#00000000"),
                };
                Canvas.SetLeft(halo, 6);
                Canvas.SetTop(halo, 6);
                scene.Children.Add(halo);
            }

            var soft3d = style is WeatherIllustrationStyle.Soft3D or WeatherIllustrationStyle.Atmospheric or WeatherIllustrationStyle.Detailed or WeatherIllustrationStyle.Compact;
            switch (kind)
            {
                case WeatherConditionKind.Sunny:
                    DrawSunScene(scene, 48, 46, 22, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.ClearNight:
                    DrawClearNightScene(scene, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.PartlyCloudy:
                    DrawPartlyCloudyScene(scene, night, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.Cloudy:
                    DrawCloudyScene(scene, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.Rain:
                    DrawRainScene(scene, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.Thunderstorm:
                    DrawThunderstormScene(scene, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.Snow:
                    DrawSnowScene(scene, soft3d, animate ? story : null, sp, amp);
                    break;
                case WeatherConditionKind.Fog:
                    DrawFogScene(scene, animate ? story : null, sp, amp);
                    break;
            }
        }

        if (animate && story.Children.Count > 0)
        {
            scene.Loaded += (_, _) => { try { story.Begin(); } catch { } };
            scene.Unloaded += (_, _) => { try { story.Stop(); } catch { } };
        }

        return new Viewbox { Width = size, Height = size, Child = scene };
    }

    private static void DrawSunScene(Canvas scene, double cx, double cy, double r, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        // Soft ambient warm aura
        var aura = new Ellipse { Width = r * 3.4, Height = r * 3.4, Fill = Radial("#55FFBE3B", "#00FFBE3B") };
        Canvas.SetLeft(aura, cx - r * 1.7);
        Canvas.SetTop(aura, cy - r * 1.7);
        scene.Children.Add(aura);

        // Rotating sculpted sun rays
        var rays = new Canvas { Width = 96, Height = 96 };
        var rot = new RotateTransform { CenterX = cx, CenterY = cy };
        rays.RenderTransform = rot;
        for (var i = 0; i < 12; i++)
        {
            var angle = i * 30 * Math.PI / 180.0;
            var inner = r + 5;
            var outer = r + (i % 2 == 0 ? 14 : 10);
            var ray = new Line
            {
                X1 = cx + Math.Sin(angle) * inner,
                Y1 = cy - Math.Cos(angle) * inner,
                X2 = cx + Math.Sin(angle) * outer,
                Y2 = cy - Math.Cos(angle) * outer,
                Stroke = new SolidColorBrush(ParseColor(i % 2 == 0 ? "#FFD75E" : "#FFA93A")),
                StrokeThickness = i % 2 == 0 ? 3.8 : 2.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            };
            rays.Children.Add(ray);
        }
        scene.Children.Add(rays);

        // Soft-3D sun sphere
        var orb = CreateSoft3DSphere(r * 2, soft3d ? "#FFF7C2" : "#FFE270", "#FFBC36", "#E87A14", soft3d);
        Canvas.SetLeft(orb, cx - r);
        Canvas.SetTop(orb, cy - r);
        scene.Children.Add(orb);

        // Soft ground shadow
        if (soft3d) AddGroundShadow(scene, cx, 84, 34);

        if (sb is not null)
        {
            AddAnim(sb, rot, "Angle", 0, 360, TimeSpan.FromSeconds(22 / sp), autoReverse: false);
            var scale = new ScaleTransform { CenterX = cx, CenterY = cy };
            aura.RenderTransform = scale;
            AddAnim(sb, scale, "ScaleX", 0.94, 1.0 + (0.09 * amp), TimeSpan.FromSeconds(2.4 / sp), autoReverse: true);
            AddAnim(sb, scale, "ScaleY", 0.94, 1.0 + (0.09 * amp), TimeSpan.FromSeconds(2.4 / sp), autoReverse: true);
        }
    }

    private static void DrawClearNightScene(Canvas scene, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        var halo = new Ellipse { Width = 72, Height = 72, Fill = Radial("#4A7C8CFF", "#007C8CFF") };
        Canvas.SetLeft(halo, 10);
        Canvas.SetTop(halo, 10);
        scene.Children.Add(halo);

        var moonLayer = new Canvas { Width = 96, Height = 96 };
        var moon = new Microsoft.UI.Xaml.Shapes.Path
        {
            Fill = Linear("#F3F6FF", "#A7B8FF", "#6C7EEB"),
            Data = CreateCrescentGeometry(46, 44, 24),
        };
        moonLayer.Children.Add(moon);

        if (soft3d)
        {
            var sheen = new Ellipse { Width = 14, Height = 10, Fill = new SolidColorBrush(ParseColor("#66FFFFFF")) };
            Canvas.SetLeft(sheen, 31);
            Canvas.SetTop(sheen, 28);
            moonLayer.Children.Add(sheen);
        }
        scene.Children.Add(moonLayer);

        // Twinkling stars
        (double X, double Y, double S, double Delay)[] stars =
        [
            (70, 22, 6.5, 0.0),
            (78, 42, 4.5, 0.6),
            (22, 22, 4.0, 1.1),
            (68, 62, 5.0, 1.5),
            (24, 66, 3.5, 0.3),
        ];
        foreach (var (sx, sy, ss, delay) in stars)
        {
            var star = CreateStar(ss, "#E6F0FF");
            Canvas.SetLeft(star, sx);
            Canvas.SetTop(star, sy);
            scene.Children.Add(star);
            if (sb is not null)
            {
                AddAnim(sb, star, "Opacity", 0.28, 1.0, TimeSpan.FromSeconds(1.5 / sp), autoReverse: true, begin: TimeSpan.FromSeconds(delay / sp));
            }
        }

        if (sb is not null)
        {
            var floatT = new TranslateTransform();
            moonLayer.RenderTransform = floatT;
            AddAnim(sb, floatT, "Y", -1.5 * amp, 2.5 * amp, TimeSpan.FromSeconds(2.8 / sp), autoReverse: true);
        }
    }

    private static void DrawPartlyCloudyScene(Canvas scene, bool night, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        // Back celestial body (sun or crescent moon)
        if (night)
        {
            var moon = new Microsoft.UI.Xaml.Shapes.Path { Fill = Linear("#E8EEFF", "#8BA4FF", "#5B6EE1"), Data = CreateCrescentGeometry(58, 30, 18) };
            scene.Children.Add(moon);
            var st = CreateStar(4.5, "#DCEBFF");
            Canvas.SetLeft(st, 74);
            Canvas.SetTop(st, 16);
            scene.Children.Add(st);
            if (sb is not null)
            {
                AddAnim(sb, st, "Opacity", 0.3, 1.0, TimeSpan.FromSeconds(1.4 / sp), autoReverse: true);
            }
        }
        else
        {
            var sunRays = new Canvas { Width = 96, Height = 96 };
            var rot = new RotateTransform { CenterX = 36, CenterY = 34 };
            sunRays.RenderTransform = rot;
            for (var i = 0; i < 8; i++)
            {
                var a = i * 45 * Math.PI / 180.0;
                sunRays.Children.Add(new Line
                {
                    X1 = 36 + Math.Sin(a) * 19, Y1 = 34 - Math.Cos(a) * 19,
                    X2 = 36 + Math.Sin(a) * 25, Y2 = 34 - Math.Cos(a) * 25,
                    Stroke = new SolidColorBrush(ParseColor("#FFD25A")),
                    StrokeThickness = 3.2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                });
            }
            scene.Children.Add(sunRays);
            var sun = CreateSoft3DSphere(32, "#FFF6BD", "#FFBA34", "#E57A12", soft3d);
            Canvas.SetLeft(sun, 20);
            Canvas.SetTop(sun, 18);
            scene.Children.Add(sun);
            if (sb is not null)
            {
                AddAnim(sb, rot, "Angle", 0, 360, TimeSpan.FromSeconds(26 / sp), autoReverse: false);
            }
        }

        // Foreground soft-3D cloud
        var cloud = CreateSoft3DCloud(soft3d, tintTop: "#F8FBFF", tintMid: "#D4E8FA", tintBottom: "#8FBCE8");
        Canvas.SetLeft(cloud, 14);
        Canvas.SetTop(cloud, 30);
        scene.Children.Add(cloud);

        if (soft3d) AddGroundShadow(scene, 48, 84, 44);

        if (sb is not null)
        {
            var drift = new TranslateTransform();
            cloud.RenderTransform = drift;
            AddAnim(sb, drift, "X", -3.0 * amp, 3.5 * amp, TimeSpan.FromSeconds(2.8 / sp), autoReverse: true);
        }
    }

    private static void DrawCloudyScene(Canvas scene, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        var back = CreateSoft3DCloud(soft3d, tintTop: "#C7D8EE", tintMid: "#94B0D4", tintBottom: "#637FA8");
        back.RenderTransform = new ScaleTransform { ScaleX = 0.78, ScaleY = 0.78 };
        Canvas.SetLeft(back, 28);
        Canvas.SetTop(back, 16);
        scene.Children.Add(back);

        var front = CreateSoft3DCloud(soft3d, tintTop: "#F5F9FF", tintMid: "#CCE0F5", tintBottom: "#89B0D9");
        Canvas.SetLeft(front, 10);
        Canvas.SetTop(front, 32);
        scene.Children.Add(front);

        if (soft3d) AddGroundShadow(scene, 48, 84, 48);

        if (sb is not null)
        {
            var tFront = new TranslateTransform();
            front.RenderTransform = tFront;
            AddAnim(sb, tFront, "X", -3.0 * amp, 3.0 * amp, TimeSpan.FromSeconds(3.2 / sp), autoReverse: true);

            var backGroup = new TransformGroup();
            backGroup.Children.Add(new ScaleTransform { ScaleX = 0.78, ScaleY = 0.78 });
            var tBack = new TranslateTransform();
            backGroup.Children.Add(tBack);
            back.RenderTransform = backGroup;
            AddAnim(sb, tBack, "X", 2.5 * amp, -2.5 * amp, TimeSpan.FromSeconds(3.8 / sp), autoReverse: true);
        }
    }

    private static void DrawRainScene(Canvas scene, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        var cloud = CreateSoft3DCloud(soft3d, tintTop: "#DDE8F6", tintMid: "#9EB7D8", tintBottom: "#6482AD");
        Canvas.SetLeft(cloud, 12);
        Canvas.SetTop(cloud, 14);
        scene.Children.Add(cloud);

        double[] xs = [24, 38, 52, 66, 31, 59];
        for (var i = 0; i < xs.Length; i++)
        {
            var drop = new Rectangle
            {
                Width = 4.2,
                Height = 12,
                RadiusX = 2.1,
                RadiusY = 2.1,
                Fill = Linear("#9EE2FF", "#47B5FF", "#2563EB"),
                RenderTransform = new CompositeTransform { Rotation = 14 },
            };
            Canvas.SetLeft(drop, xs[i]);
            Canvas.SetTop(drop, 56 + (i % 2) * 5);
            scene.Children.Add(drop);

            if (sb is not null)
            {
                var ct = (CompositeTransform)drop.RenderTransform;
                var delay = TimeSpan.FromSeconds((i * 0.22) / sp);
                var dur = TimeSpan.FromSeconds(0.95 / sp);
                AddAnim(sb, ct, "TranslateY", -4, 22 * amp, dur, autoReverse: false, begin: delay);
                AddAnim(sb, drop, "Opacity", 0.95, 0.05, dur, autoReverse: false, begin: delay);
            }
        }
    }

    private static void DrawThunderstormScene(Canvas scene, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        var cloud = CreateSoft3DCloud(soft3d, tintTop: "#B7C4DB", tintMid: "#71809E", tintBottom: "#434E6B");
        Canvas.SetLeft(cloud, 12);
        Canvas.SetTop(cloud, 12);
        scene.Children.Add(cloud);

        // Restrained glowing lightning bolt
        var bolt = new Polygon
        {
            Fill = Linear("#FFF59D", "#FFCA28", "#F59E0B"),
            Points = [new(48, 48), new(58, 48), new(49, 63), new(58, 63), new(39, 86), new(45, 68), new(37, 68)],
        };
        scene.Children.Add(bolt);

        // Subtle rain drops flanking the bolt
        foreach (var (rx, delay) in new[] { (24.0, 0.1), (68.0, 0.55) })
        {
            var drop = new Rectangle { Width = 3.8, Height = 11, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(ParseColor("#60B8FF")), RenderTransform = new TranslateTransform() };
            Canvas.SetLeft(drop, rx);
            Canvas.SetTop(drop, 58);
            scene.Children.Add(drop);
            if (sb is not null)
            {
                AddAnim(sb, drop.RenderTransform, "Y", -2, 20 * amp, TimeSpan.FromSeconds(0.9 / sp), autoReverse: false, begin: TimeSpan.FromSeconds(delay / sp));
                AddAnim(sb, drop, "Opacity", 0.9, 0.05, TimeSpan.FromSeconds(0.9 / sp), autoReverse: false, begin: TimeSpan.FromSeconds(delay / sp));
            }
        }

        if (sb is not null)
        {
            // Restrained periodic pulse (not harsh strobing)
            var flash = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            var cycle = 2.8 / sp;
            flash.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(0), Value = 0.45 });
            flash.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(cycle * 0.68), Value = 0.50 });
            flash.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(cycle * 0.75), Value = 1.0 });
            flash.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(cycle * 0.85), Value = 0.62 });
            flash.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(cycle * 0.92), Value = 0.95 });
            flash.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(cycle), Value = 0.45 });
            Storyboard.SetTarget(flash, bolt);
            Storyboard.SetTargetProperty(flash, "Opacity");
            sb.Children.Add(flash);
        }
    }

    private static void DrawSnowScene(Canvas scene, bool soft3d, Storyboard? sb, double sp, double amp)
    {
        var cloud = CreateSoft3DCloud(soft3d, tintTop: "#F2F8FF", tintMid: "#C8E1FA", tintBottom: "#8CB4DC");
        Canvas.SetLeft(cloud, 12);
        Canvas.SetTop(cloud, 14);
        scene.Children.Add(cloud);

        (double X, double Y, double D, double Delay)[] flakes =
        [
            (23, 56, 6.5, 0.0), (38, 60, 5.5, 0.45), (53, 55, 6.5, 0.9),
            (67, 61, 5.0, 0.25), (31, 68, 4.8, 1.2), (60, 66, 5.2, 0.7),
        ];
        foreach (var (fx, fy, fd, delay) in flakes)
        {
            var flake = new Ellipse
            {
                Width = fd,
                Height = fd,
                Fill = Radial("#FFFFFF", "#B8E3FF"),
                RenderTransform = new TranslateTransform(),
            };
            Canvas.SetLeft(flake, fx);
            Canvas.SetTop(flake, fy);
            scene.Children.Add(flake);
            if (sb is not null)
            {
                var dur = TimeSpan.FromSeconds(2.1 / sp);
                var b = TimeSpan.FromSeconds(delay / sp);
                AddAnim(sb, flake.RenderTransform, "Y", -4, 22 * amp, dur, autoReverse: false, begin: b);
                AddAnim(sb, flake.RenderTransform, "X", -3 * amp, 3 * amp, TimeSpan.FromSeconds(1.2 / sp), autoReverse: true, begin: b);
                AddAnim(sb, flake, "Opacity", 0.95, 0.1, dur, autoReverse: false, begin: b);
            }
        }
    }

    private static void DrawFogScene(Canvas scene, Storyboard? sb, double sp, double amp)
    {
        var cloud = CreateSoft3DCloud(true, tintTop: "#DFE6F0", tintMid: "#B6C2D4", tintBottom: "#8593AA");
        Canvas.SetLeft(cloud, 14);
        Canvas.SetTop(cloud, 12);
        scene.Children.Add(cloud);

        (double X, double Y, double W, double Dir)[] bands =
        [
            (12, 56, 62, 1),
            (22, 66, 58, -1),
            (16, 76, 52, 1),
        ];
        foreach (var (x, y, w, dir) in bands)
        {
            var band = new Rectangle
            {
                Width = w,
                Height = 6,
                RadiusX = 3,
                RadiusY = 3,
                Fill = Linear("#44CBD5E1", "#B8E2E8F0", "#33CBD5E1"),
                RenderTransform = new TranslateTransform(),
            };
            Canvas.SetLeft(band, x);
            Canvas.SetTop(band, y);
            scene.Children.Add(band);
            if (sb is not null)
            {
                AddAnim(sb, band.RenderTransform, "X", -4 * dir * amp, 4 * dir * amp, TimeSpan.FromSeconds(3.0 / sp), autoReverse: true);
            }
        }
    }

    private static void DrawMinimal(Canvas scene, WeatherConditionKind kind, bool night, Storyboard? sb, double sp, double amp)
    {
        var glyph = kind switch
        {
            WeatherConditionKind.Sunny => "\uE706",
            WeatherConditionKind.ClearNight => "\uE708",
            WeatherConditionKind.PartlyCloudy => night ? "\uE708" : "\uE753",
            WeatherConditionKind.Cloudy => "\uE753",
            WeatherConditionKind.Rain => "\uE9C0",
            WeatherConditionKind.Thunderstorm => "\uE945",
            WeatherConditionKind.Snow => "\uE9C4",
            WeatherConditionKind.Fog => "\uE753",
            _ => "\uE706",
        };
        var color = kind switch
        {
            WeatherConditionKind.Sunny => "#FBBF24",
            WeatherConditionKind.ClearNight => "#A5B4FC",
            WeatherConditionKind.Thunderstorm => "#F59E0B",
            WeatherConditionKind.Rain => "#60A5FA",
            WeatherConditionKind.Snow => "#BAE6FD",
            _ => "#CBD5E1",
        };
        var ring = new Ellipse
        {
            Width = 68,
            Height = 68,
            Stroke = new SolidColorBrush(ParseColor(color)) { Opacity = 0.35 },
            StrokeThickness = 2,
            Fill = new SolidColorBrush(ParseColor(color)) { Opacity = 0.12 },
        };
        Canvas.SetLeft(ring, 14);
        Canvas.SetTop(ring, 14);
        scene.Children.Add(ring);

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
            FontSize = 34,
            Foreground = new SolidColorBrush(ParseColor(color)),
            Width = 96,
            Height = 96,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = new TranslateTransform(),
        };
        scene.Children.Add(icon);
        if (sb is not null)
        {
            AddAnim(sb, icon.RenderTransform, "Y", -1.5 * amp, 1.5 * amp, TimeSpan.FromSeconds(2.4 / sp), autoReverse: true);
        }
    }

    private static Canvas CreateSoft3DSphere(double diameter, string highlight, string mid, string shadow, bool soft3d)
    {
        var c = new Canvas { Width = diameter, Height = diameter };
        var grad = new LinearGradientBrush { StartPoint = new Point(0.15, 0.1), EndPoint = new Point(0.85, 0.92) };
        grad.GradientStops.Add(new GradientStop { Offset = 0.0, Color = ParseColor(highlight) });
        grad.GradientStops.Add(new GradientStop { Offset = 0.5, Color = ParseColor(mid) });
        grad.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ParseColor(shadow) });
        c.Children.Add(new Ellipse { Width = diameter, Height = diameter, Fill = grad });

        if (soft3d)
        {
            var spec = new Ellipse
            {
                Width = diameter * 0.42,
                Height = diameter * 0.26,
                Fill = new SolidColorBrush(ParseColor("#77FFFFFF")),
                RenderTransform = new RotateTransform { Angle = -24 },
            };
            Canvas.SetLeft(spec, diameter * 0.18);
            Canvas.SetTop(spec, diameter * 0.16);
            c.Children.Add(spec);
        }
        return c;
    }

    private static Canvas CreateSoft3DCloud(bool soft3d, string tintTop, string tintMid, string tintBottom)
    {
        var c = new Canvas { Width = 72, Height = 44 };
        var bodyGrad = Linear(tintTop, tintMid, tintBottom);
        var puffLeft = new Ellipse { Width = 28, Height = 28, Fill = bodyGrad };
        Canvas.SetLeft(puffLeft, 2);
        Canvas.SetTop(puffLeft, 15);
        c.Children.Add(puffLeft);

        var puffMain = new Ellipse { Width = 38, Height = 38, Fill = bodyGrad };
        Canvas.SetLeft(puffMain, 17);
        Canvas.SetTop(puffMain, 4);
        c.Children.Add(puffMain);

        var puffRight = new Ellipse { Width = 26, Height = 26, Fill = bodyGrad };
        Canvas.SetLeft(puffRight, 43);
        Canvas.SetTop(puffRight, 17);
        c.Children.Add(puffRight);

        var baseRect = new Rectangle { Width = 46, Height = 20, RadiusX = 10, RadiusY = 10, Fill = bodyGrad };
        Canvas.SetLeft(baseRect, 13);
        Canvas.SetTop(baseRect, 23);
        c.Children.Add(baseRect);

        if (soft3d)
        {
            // Upper puff specular glow for soft-3D pillow volume
            var sheen = new Ellipse { Width = 18, Height = 11, Fill = new SolidColorBrush(ParseColor("#66FFFFFF")) };
            Canvas.SetLeft(sheen, 24);
            Canvas.SetTop(sheen, 8);
            c.Children.Add(sheen);
        }
        return c;
    }

    private static void AddGroundShadow(Canvas scene, double cx, double y, double width)
    {
        var shadow = new Ellipse
        {
            Width = width,
            Height = 6,
            Fill = new SolidColorBrush(ParseColor("#38000000")),
        };
        Canvas.SetLeft(shadow, cx - width / 2);
        Canvas.SetTop(shadow, y);
        scene.Children.Add(shadow);
    }

    public static Polygon CreateStar(double size, string hex)
    {
        var r = size / 2;
        var inner = r * 0.32;
        var pts = new PointCollection();
        for (var i = 0; i < 8; i++)
        {
            var rad = i % 2 == 0 ? r : inner;
            var a = i * Math.PI / 4.0;
            pts.Add(new Point(r + Math.Sin(a) * rad, r - Math.Cos(a) * rad));
        }
        return new Polygon { Points = pts, Fill = new SolidColorBrush(ParseColor(hex)) };
    }

    private static PathGeometry CreateCrescentGeometry(double cx, double cy, double r)
    {
        // Sculpted crescent path using two arcs
        var top = new Point(cx + r * 0.25, cy - r * 0.92);
        var bot = new Point(cx + r * 0.72, cy + r * 0.66);
        var fig = new PathFigure { StartPoint = top, IsClosed = true, IsFilled = true };
        fig.Segments.Add(new ArcSegment
        {
            Point = bot,
            Size = new Size(r, r),
            IsLargeArc = true,
            SweepDirection = SweepDirection.Counterclockwise,
        });
        fig.Segments.Add(new ArcSegment
        {
            Point = top,
            Size = new Size(r * 0.78, r * 0.78),
            IsLargeArc = false,
            SweepDirection = SweepDirection.Clockwise,
        });
        var g = new PathGeometry();
        g.Figures.Add(fig);
        return g;
    }

    private static void AddAnim(Storyboard sb, DependencyObject target, string prop, double from, double to, TimeSpan dur, bool autoReverse, TimeSpan? begin = null)
    {
        var a = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(dur),
            AutoReverse = autoReverse,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = begin ?? TimeSpan.Zero,
            EnableDependentAnimation = prop == "Opacity",
        };
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, prop);
        sb.Children.Add(a);
    }

    public static LinearGradientBrush Linear(string c0, string c1, string c2)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0.2, 0), EndPoint = new Point(0.8, 1) };
        b.GradientStops.Add(new GradientStop { Offset = 0, Color = ParseColor(c0) });
        b.GradientStops.Add(new GradientStop { Offset = 0.55, Color = ParseColor(c1) });
        b.GradientStops.Add(new GradientStop { Offset = 1, Color = ParseColor(c2) });
        return b;
    }

    public static RadialGradientBrush Radial(string inner, string outer)
    {
        var b = new RadialGradientBrush { Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5 };
        b.GradientStops.Add(new GradientStop { Offset = 0, Color = ParseColor(inner) });
        b.GradientStops.Add(new GradientStop { Offset = 1, Color = ParseColor(outer) });
        return b;
    }

    public static Color ParseColor(string hex)
    {
        var t = ColorToken.FromHex(hex);
        return Color.FromArgb(t.A, t.R, t.G, t.B);
    }
}
