using System.Globalization;
using System.Numerics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Productivity;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Visuals;
using Windows.Foundation;
using Windows.UI;

namespace NotchFlow.UI.Widgets;

/// <summary>Contract for genuinely distinct animated clock rendering components.</summary>
public interface IClockFace
{
    FrameworkElement Root { get; }
    void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather);
}

/// <summary>Factory for all 7 signature animated clock designs + classic compatible styles.</summary>
public static class ClockFaceFactory
{
    public static bool IsCustomDesign(ClockStyle style) => style is
        ClockStyle.Analog or ClockStyle.Orbital or ClockStyle.Flip or ClockStyle.Developer
        or ClockStyle.Gradient or ClockStyle.Celestial or ClockStyle.Weather;

    public static IClockFace Create(ClockOptions options, UiPalette palette, Brush accent, bool animate, bool compactCard) => options.Style switch
    {
        ClockStyle.Analog => new AnalogClockFace(options, palette, accent, animate, compactCard),
        ClockStyle.Orbital => new OrbitalClockFace(options, palette, accent, animate, compactCard),
        ClockStyle.Flip => new FlipClockFace(options, palette, accent, animate, compactCard),
        ClockStyle.Developer => new DeveloperClockFace(options, palette, accent, compactCard),
        ClockStyle.Gradient => new GradientClockFace(options, palette, accent, animate, compactCard),
        ClockStyle.Celestial => new CelestialClockFace(options, palette, accent, animate, compactCard),
        ClockStyle.Weather => new ClockWeatherFace(options, palette, accent, animate, compactCard),
        _ => new GradientClockFace(options, palette, accent, animate, compactCard),
    };

    internal static Color ColorOr(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { var t = ColorToken.FromHex(hex); return Color.FromArgb(t.A, t.R, t.G, t.B); }
        catch { return fallback; }
    }
}

/// <summary>
/// A. Premium Analog Clock — luminous radial gradient squircle/circular dial, 60 minute + 12 hour markers,
/// smoothly animated tapered hands, optional glowing second hand, and optional diagonal glass reflection.
/// </summary>
public sealed class AnalogClockFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly Line _hourHand = new();
    private readonly Line _minuteHand = new();
    private readonly Line _secondHand = new();
    private readonly Line _secondTail = new();
    private readonly TextBlock _date;

    public AnalogClockFace(ClockOptions o, UiPalette p, Brush accent, bool animate, bool compactCard)
    {
        _o = o;
        var accentColor = (accent as SolidColorBrush)?.Color ?? Color.FromArgb(255, 0x7C, 0x5C, 0xFF);
        var dialPrimary = ClockFaceFactory.ColorOr(o.FaceColorHex, Color.FromArgb(255, 0x4F, 0x24, 0x9E));
        var dialSecondary = ClockFaceFactory.ColorOr(o.SecondaryAccentHex, Color.FromArgb(255, 0x16, 0x45, 0xB8));
        var bgOuter = ClockFaceFactory.ColorOr(o.BackgroundColorHex, Color.FromArgb(255, 0x0B, 0x0D, 0x17));
        var markerColor = ClockFaceFactory.ColorOr(o.MarkerColorHex, Color.FromArgb(230, 0xE8, 0xEE, 0xFF));
        var handColor = ClockFaceFactory.ColorOr(o.HandColorHex, Color.FromArgb(255, 0xF8, 0xFA, 0xFF));

        const double s = 136;
        const double cx = s / 2;
        const double cy = s / 2;

        var dialGrad = new LinearGradientBrush { StartPoint = new Point(0.15, 0.05), EndPoint = new Point(0.85, 0.95) };
        dialGrad.GradientStops.Add(new GradientStop { Offset = 0.0, Color = dialPrimary });
        dialGrad.GradientStops.Add(new GradientStop { Offset = 0.48, Color = Color.FromArgb(255, 0x11, 0x12, 0x26) });
        dialGrad.GradientStops.Add(new GradientStop { Offset = 1.0, Color = dialSecondary });

        var dialCanvas = new Canvas { Width = s, Height = s };

        // Circular luminous inner dial face
        var faceDisc = new Ellipse
        {
            Width = s - 12,
            Height = s - 12,
            Fill = dialGrad,
            Stroke = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
            StrokeThickness = 1.2,
        };
        Canvas.SetLeft(faceDisc, 6);
        Canvas.SetTop(faceDisc, 6);
        dialCanvas.Children.Add(faceDisc);

        // 60 minute ticks + 12 bold hour markers
        for (var i = 0; i < 60; i++)
        {
            var isHour = i % 5 == 0;
            var isCardinal = i % 15 == 0;
            var rad = i * 6.0 * Math.PI / 180.0;
            var outer = 57.0;
            var inner = isCardinal ? 46.5 : isHour ? 49.0 : 54.0;
            dialCanvas.Children.Add(new Line
            {
                X1 = cx + Math.Sin(rad) * inner,
                Y1 = cy - Math.Cos(rad) * inner,
                X2 = cx + Math.Sin(rad) * outer,
                Y2 = cy - Math.Cos(rad) * outer,
                Stroke = new SolidColorBrush(isHour ? markerColor : Color.FromArgb(90, markerColor.R, markerColor.G, markerColor.B)),
                StrokeThickness = isCardinal ? 2.4 : isHour ? 1.8 : 0.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
        }

        // Hour, minute, and optional second hands
        _hourHand.Stroke = new SolidColorBrush(handColor);
        _hourHand.StrokeThickness = 4.2;
        _hourHand.StrokeStartLineCap = _hourHand.StrokeEndLineCap = PenLineCap.Round;
        dialCanvas.Children.Add(_hourHand);

        _minuteHand.Stroke = new SolidColorBrush(handColor);
        _minuteHand.StrokeThickness = 2.8;
        _minuteHand.StrokeStartLineCap = _minuteHand.StrokeEndLineCap = PenLineCap.Round;
        dialCanvas.Children.Add(_minuteHand);

        _secondHand.Stroke = new SolidColorBrush(accentColor);
        _secondHand.StrokeThickness = 1.4;
        _secondHand.StrokeStartLineCap = _secondHand.StrokeEndLineCap = PenLineCap.Round;
        dialCanvas.Children.Add(_secondHand);

        _secondTail.Stroke = new SolidColorBrush(accentColor);
        _secondTail.StrokeThickness = 2.0;
        _secondTail.StrokeStartLineCap = _secondTail.StrokeEndLineCap = PenLineCap.Round;
        dialCanvas.Children.Add(_secondTail);

        // Luminous center jewel pin
        var pinOuter = new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(handColor) };
        Canvas.SetLeft(pinOuter, cx - 4.5);
        Canvas.SetTop(pinOuter, cy - 4.5);
        dialCanvas.Children.Add(pinOuter);
        var pinInner = new Ellipse { Width = 4.5, Height = 4.5, Fill = new SolidColorBrush(accentColor) };
        Canvas.SetLeft(pinInner, cx - 2.25);
        Canvas.SetTop(pinInner, cy - 2.25);
        dialCanvas.Children.Add(pinInner);

        // Optional subtle diagonal glass reflection sheen
        if (o.ShowGlassReflection)
        {
            var glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.65, 0.7) };
            glass.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(42, 255, 255, 255) });
            glass.GradientStops.Add(new GradientStop { Offset = 0.45, Color = Color.FromArgb(10, 255, 255, 255) });
            glass.GradientStops.Add(new GradientStop { Offset = 0.5, Color = Color.FromArgb(0, 255, 255, 255) });
            var sheen = new Ellipse { Width = s - 14, Height = s - 14, Fill = glass, IsHitTestVisible = false };
            Canvas.SetLeft(sheen, 7);
            Canvas.SetTop(sheen, 7);
            dialCanvas.Children.Add(sheen);
        }

        var bezelSize = compactCard ? 104.0 : 136.0;
        var bezel = new Border
        {
            Width = bezelSize,
            Height = bezelSize,
            CornerRadius = new CornerRadius(bezelSize * 0.27),
            Background = new SolidColorBrush(bgOuter),
            BorderBrush = new SolidColorBrush(Color.FromArgb(75, dialSecondary.R, dialSecondary.G, dialSecondary.B)),
            BorderThickness = new Thickness(1.5),
            Child = new Viewbox { Child = dialCanvas },
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        _date = Ui.Text("", compactCard ? 11 : 12, p.TextSecondary);
        _date.HorizontalAlignment = HorizontalAlignment.Center;
        _ = animate;

        Root = Ui.Column(6, bezel, _date);
        Root.HorizontalAlignment = HorizontalAlignment.Center;
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        var now = reading.Local;
        var sec = now.Second + (_o.ShowSmoothSeconds ? now.Millisecond / 1000.0 : 0.0);
        var minAngle = (now.Minute + (sec / 60.0)) * 6.0;
        var hourAngle = ((now.Hour % 12) + (now.Minute / 60.0) + (sec / 3600.0)) * 30.0;
        var secAngle = sec * 6.0;

        SetHand(_hourHand, hourAngle, 30);
        SetHand(_minuteHand, minAngle, 44);

        var showSec = _o.ShowSeconds || _o.ShowSmoothSeconds;
        _secondHand.Visibility = _secondTail.Visibility = showSec ? Visibility.Visible : Visibility.Collapsed;
        if (showSec)
        {
            SetHand(_secondHand, secAngle, 49);
            SetHand(_secondTail, secAngle + 180, 11);
        }

        _date.Text = reading.Date;
        _date.Visibility = _o.ShowDate && reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void SetHand(Line l, double degrees, double length)
    {
        var rad = degrees * Math.PI / 180.0;
        l.X1 = 68;
        l.Y1 = 68;
        l.X2 = 68 + Math.Sin(rad) * length;
        l.Y2 = 68 - Math.Cos(rad) * length;
    }
}

/// <summary>
/// B. Orbital Clock — futuristic cosmic panel with central glowing digital time, concentric animated orbital rings,
/// orbiting celestial satellite node, twinkling stars, and date pill.
/// </summary>
public sealed class OrbitalClockFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly TextBlock _time;
    private readonly TextBlock _sec;
    private readonly TextBlock _date;
    private readonly RotateTransform _secOrbit = new() { CenterX = 110, CenterY = 58 };

    public OrbitalClockFace(ClockOptions o, UiPalette p, Brush accent, bool animate, bool compactCard)
    {
        _o = o;
        var accentColor = (accent as SolidColorBrush)?.Color ?? Color.FromArgb(255, 0xA7, 0x8B, 0xFA);
        var bgTop = ClockFaceFactory.ColorOr(o.BackgroundColorHex, Color.FromArgb(255, 0x19, 0x10, 0x3A));
        var bgBot = Color.FromArgb(255, 0x0C, 0x08, 0x20);

        var cosmos = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        cosmos.GradientStops.Add(new GradientStop { Offset = 0, Color = bgTop });
        cosmos.GradientStops.Add(new GradientStop { Offset = 1, Color = bgBot });

        var canvas = new Canvas { Width = 220, Height = 116 };
        var story = new Storyboard();

        // Optional ambient glow
        if (o.ShowOrbitalGlow)
        {
            var glow = new Ellipse
            {
                Width = 170,
                Height = 96,
                Fill = WeatherVisuals.Radial($"#4A{accentColor.R:X2}{accentColor.G:X2}{accentColor.B:X2}", "#00000000"),
            };
            Canvas.SetLeft(glow, 25);
            Canvas.SetTop(glow, 10);
            canvas.Children.Add(glow);
        }

        // Optional twinkling star particles
        if (o.ShowParticles)
        {
            (double X, double Y, double S, double D)[] stars =
            [
                (18, 16, 3.2, 0.0), (196, 22, 3.6, 0.6), (34, 96, 2.8, 1.2),
                (184, 92, 3.4, 0.4), (108, 10, 4.2, 0.9), (154, 14, 2.5, 1.5),
            ];
            foreach (var (sx, sy, ss, d) in stars)
            {
                var st = WeatherVisuals.CreateStar(ss, "#E2D9FF");
                Canvas.SetLeft(st, sx);
                Canvas.SetTop(st, sy);
                canvas.Children.Add(st);
                if (animate)
                {
                    var pulse = new DoubleAnimation
                    {
                        From = 0.25, To = 1.0, Duration = new Duration(TimeSpan.FromSeconds(1.9)),
                        AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(d),
                        EnableDependentAnimation = true,
                    };
                    Storyboard.SetTarget(pulse, st);
                    Storyboard.SetTargetProperty(pulse, "Opacity");
                    story.Children.Add(pulse);
                }
            }
        }

        // Outer ambient orbital ring with orbiting golden sun dot
        var outerRing = new Ellipse
        {
            Width = 192,
            Height = 98,
            Stroke = new SolidColorBrush(Color.FromArgb(65, accentColor.R, accentColor.G, accentColor.B)),
            StrokeThickness = 1.2,
        };
        Canvas.SetLeft(outerRing, 14);
        Canvas.SetTop(outerRing, 9);
        canvas.Children.Add(outerRing);

        // Orbiting celestial marker tied to elapsed seconds (or ambient rotation)
        var orbitGroup = new Canvas { Width = 220, Height = 116, RenderTransform = _secOrbit };
        var sat = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(Color.FromArgb(255, 0xFF, 0xD1, 0x5C)),
        };
        Canvas.SetLeft(sat, 106);
        Canvas.SetTop(sat, 5);
        orbitGroup.Children.Add(sat);
        canvas.Children.Add(orbitGroup);

        // Inner frosted glowing clock capsule
        _time = Ui.Text("", compactCard ? 26 : 30, new SolidColorBrush(Color.FromArgb(255, 0xF5, 0xF3, 0xFF)), FontWeights.Bold, tabular: true);
        _sec = Ui.Text("", 12, new SolidColorBrush(Color.FromArgb(200, accentColor.R, accentColor.G, accentColor.B)), FontWeights.SemiBold, tabular: true);
        _sec.VerticalAlignment = VerticalAlignment.Bottom;
        _sec.Margin = new Thickness(2, 0, 0, 4);
        _date = Ui.Text("", 10.5, new SolidColorBrush(Color.FromArgb(190, 0xD8, 0xCC, 0xFF)));
        _date.HorizontalAlignment = HorizontalAlignment.Center;

        var innerCard = new Border
        {
            Width = 152,
            Height = 68,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(155, 0x16, 0x0F, 0x32)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, accentColor.R, accentColor.G, accentColor.B)),
            BorderThickness = new Thickness(1),
            Child = Ui.Column(2,
                Center(Ui.Row(2, _time, _sec)),
                _date),
        };
        ((StackPanel)innerCard.Child).VerticalAlignment = VerticalAlignment.Center;
        Canvas.SetLeft(innerCard, 34);
        Canvas.SetTop(innerCard, 24);
        canvas.Children.Add(innerCard);

        if (animate && story.Children.Count > 0)
        {
            canvas.Loaded += (_, _) => { try { story.Begin(); } catch { } };
            canvas.Unloaded += (_, _) => { try { story.Stop(); } catch { } };
        }

        var container = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = cosmos,
            BorderBrush = new SolidColorBrush(Color.FromArgb(65, accentColor.R, accentColor.G, accentColor.B)),
            BorderThickness = new Thickness(1),
            Child = new Viewbox { MaxHeight = compactCard ? 104 : 132, Child = canvas },
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        Root = container;
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        _time.Text = reading.Main;
        _sec.Text = (reading.Seconds + reading.Period).Trim();
        _sec.Visibility = _sec.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _date.Text = reading.Date;
        _date.Visibility = _o.ShowDate && reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Reflect real elapsed seconds on the orbital ring
        _secOrbit.Angle = (reading.Local.Second + (reading.Local.Millisecond / 1000.0)) * 6.0;
    }

    private static FrameworkElement Center(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }
}

/// <summary>
/// C. Retro Flip Clock — genuine split-card mechanical flip clock with separate digit panels,
/// center hinge crease & split shadow, optional AM/PM corner badge, optional seconds panel,
/// and GPU Composition flip animation whenever a panel's digits change.
/// </summary>
public sealed class FlipClockFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly bool _animate;
    private readonly FlipPanel _hours;
    private readonly FlipPanel _minutes;
    private readonly FlipPanel? _seconds;
    private readonly TextBlock _date;

    public FlipClockFace(ClockOptions o, UiPalette p, Brush accent, bool animate, bool compactCard)
    {
        _o = o;
        _animate = animate;
        var cardBg = ClockFaceFactory.ColorOr(o.BackgroundColorHex, Color.FromArgb(255, 0x15, 0x16, 0x1A));
        var digitColor = ClockFaceFactory.ColorOr(o.HandColorHex, Color.FromArgb(255, 0xE2, 0xE4, 0xEA));
        var font = new FontFamily(o.FontFamily ?? "Segoe UI Variable Display");
        var tileW = compactCard ? 62.0 : 80.0;
        var tileH = compactCard ? 66.0 : 84.0;
        var fontSize = compactCard ? 36.0 : 48.0;

        _hours = new FlipPanel(tileW, tileH, fontSize, cardBg, digitColor, font, showCornerPeriod: !o.Use24Hour && o.ShowPeriod);
        _minutes = new FlipPanel(tileW, tileH, fontSize, cardBg, digitColor, font, showCornerPeriod: false);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = compactCard ? 6 : 10, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_hours.Root);
        row.Children.Add(_minutes.Root);

        if (o.ShowSeconds)
        {
            _seconds = new FlipPanel(tileW * 0.72, tileH * 0.72, fontSize * 0.66, cardBg, digitColor, font, showCornerPeriod: false);
            _seconds.Root.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(_seconds.Root);
        }

        _date = Ui.Text("", compactCard ? 11 : 12, p.TextSecondary);
        _date.HorizontalAlignment = HorizontalAlignment.Center;
        _ = accent;

        Root = Ui.Column(6, row, _date);
        Root.HorizontalAlignment = HorizontalAlignment.Center;
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        var hText = _o.Use24Hour
            ? reading.Local.ToString(_o.LeadingZero ? "HH" : "%H", CultureInfo.InvariantCulture)
            : reading.Local.ToString(_o.LeadingZero ? "hh" : "%h", CultureInfo.InvariantCulture);
        var mText = reading.Local.ToString("mm", CultureInfo.InvariantCulture);
        var sText = reading.Local.ToString("ss", CultureInfo.InvariantCulture);
        var period = _o.Use24Hour || !_o.ShowPeriod ? "" : reading.Local.ToString("tt", CultureInfo.InvariantCulture);

        _hours.SetValue(hText, period, _animate);
        _minutes.SetValue(mText, "", _animate);
        _seconds?.SetValue(sText, "", _animate);

        _date.Text = reading.Date;
        _date.Visibility = _o.ShowDate && reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private sealed class FlipPanel
    {
        private readonly TextBlock _text;
        private readonly TextBlock _period;
        private readonly Border _topFlap;
        private readonly Border _bottomFlap;
        private string _current = "";

        public FlipPanel(double width, double height, double fontSize, Color bg, Color fg, FontFamily font, bool showCornerPeriod)
        {
            var topBg = Color.FromArgb(255, (byte)Math.Min(255, bg.R + 10), (byte)Math.Min(255, bg.G + 10), (byte)Math.Min(255, bg.B + 12));
            var botBg = bg;

            var grid = new Grid { Width = width, Height = height };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _topFlap = new Border
            {
                Background = new SolidColorBrush(topBg),
                CornerRadius = new CornerRadius(11, 11, 2, 2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1, 1, 1, 0),
            };
            _bottomFlap = new Border
            {
                Background = new SolidColorBrush(botBg),
                CornerRadius = new CornerRadius(2, 2, 11, 11),
                BorderBrush = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(1, 0, 1, 1),
            };
            Grid.SetRow(_topFlap, 0);
            Grid.SetRow(_bottomFlap, 1);
            grid.Children.Add(_topFlap);
            grid.Children.Add(_bottomFlap);

            _text = new TextBlock
            {
                Text = "00",
                FontFamily = font,
                FontSize = fontSize,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(fg),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
            Grid.SetRowSpan(_text, 2);
            grid.Children.Add(_text);

            // Mechanical center hinge split line + subtle hinge shadow
            var crease = new Border
            {
                Height = 2.2,
                Background = new SolidColorBrush(Color.FromArgb(235, 0, 0, 0)),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            Grid.SetRowSpan(crease, 2);
            grid.Children.Add(crease);

            _period = new TextBlock
            {
                FontSize = Math.Max(9, fontSize * 0.22),
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(190, fg.R, fg.G, fg.B)),
                Margin = new Thickness(7, 5, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = showCornerPeriod ? Visibility.Visible : Visibility.Collapsed,
            };
            Grid.SetRowSpan(_period, 2);
            grid.Children.Add(_period);

            Root = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(255, 6, 6, 8)),
                Child = grid,
            };
        }

        public Border Root { get; }

        public void SetValue(string text, string period, bool animate)
        {
            _period.Text = period;
            if (_current == text)
            {
                return;
            }
            var changed = _current.Length > 0;
            _current = text;
            _text.Text = text;

            if (changed && animate && Root.IsLoaded)
            {
                try
                {
                    var visual = ElementCompositionPreview.GetElementVisual(_bottomFlap);
                    var comp = visual.Compositor;
                    var anim = comp.CreateScalarKeyFrameAnimation();
                    anim.InsertKeyFrame(0f, 0.08f);
                    anim.InsertKeyFrame(0.65f, 1.03f);
                    anim.InsertKeyFrame(1f, 1.0f);
                    anim.Duration = TimeSpan.FromMilliseconds(240);
                    visual.CenterPoint = new Vector3((float)(_bottomFlap.ActualWidth / 2), 0f, 0f);
                    visual.StartAnimation("Scale.Y", anim);

                    var textVis = ElementCompositionPreview.GetElementVisual(_text);
                    var tAnim = comp.CreateScalarKeyFrameAnimation();
                    tAnim.InsertKeyFrame(0f, 0.2f);
                    tAnim.InsertKeyFrame(1f, 1.0f);
                    tAnim.Duration = TimeSpan.FromMilliseconds(220);
                    textVis.CenterPoint = new Vector3((float)(_text.ActualWidth / 2), (float)(_text.ActualHeight / 2), 0f);
                    textVis.StartAnimation("Scale.Y", tAnim);
                }
                catch
                {
                }
            }
        }
    }
}

/// <summary>
/// D. Developer Clock — terminal-chrome card with monospaced/segmented digital display,
/// 5 variants (Terminal Green, Neon Cyan, Monochrome, Amber, Custom), extra time zones, and live system uptime.
/// </summary>
public sealed class DeveloperClockFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly TextBlock _digits;
    private readonly TextBlock _date;
    private readonly TextBlock _meta;
    private readonly StackPanel _zones = new() { Spacing = 2 };

    public DeveloperClockFace(ClockOptions o, UiPalette p, Brush accent, bool compactCard)
    {
        _o = o;
        var accentColor = (accent as SolidColorBrush)?.Color ?? Color.FromArgb(255, 0x2B, 0xD9, 0x7C);
        var fg = o.DeveloperVariant switch
        {
            DeveloperClockVariant.NeonCyan => Color.FromArgb(255, 0x22, 0xD3, 0xEE),
            DeveloperClockVariant.Monochrome => Color.FromArgb(255, 0xE5, 0xE7, 0xEB),
            DeveloperClockVariant.Amber => Color.FromArgb(255, 0xFB, 0xBF, 0x24),
            DeveloperClockVariant.Custom => ClockFaceFactory.ColorOr(o.HandColorHex, accentColor),
            _ => Color.FromArgb(255, 0x2B, 0xD9, 0x7C), // TerminalGreen
        };
        var bg = ClockFaceFactory.ColorOr(o.BackgroundColorHex, Color.FromArgb(255, 0x16, 0x18, 0x1D));
        var fgBrush = new SolidColorBrush(fg);
        var dimBrush = new SolidColorBrush(Color.FromArgb(170, fg.R, fg.G, fg.B));

        // Terminal chrome bar
        var dots = Ui.Row(5,
            new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromArgb(190, 0xFF, 0x5F, 0x56)) },
            new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromArgb(190, 0xFF, 0xBD, 0x2E)) },
            new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromArgb(190, 0x27, 0xC9, 0x3F)) });
        var barTitle = Ui.Text("terminal — clock", 10, p.TextSecondary);
        barTitle.FontFamily = new FontFamily(Ui.MonoFont);
        var headerBar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 0x20, 0x23, 0x2B)),
            Padding = new Thickness(10, 5, 10, 5),
            CornerRadius = new CornerRadius(10, 10, 0, 0),
            Child = Ui.Grid2(dots, barTitle),
        };

        _digits = new TextBlock
        {
            FontFamily = new FontFamily(Ui.MonoFont),
            FontSize = compactCard ? 24 : 32,
            FontWeight = o.SegmentedDigits ? FontWeights.ExtraBold : FontWeights.Bold,
            Foreground = fgBrush,
            CharacterSpacing = o.SegmentedDigits ? 130 : 70,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_digits, FontNumeralAlignment.Tabular);

        _date = new TextBlock
        {
            FontFamily = new FontFamily(Ui.MonoFont),
            FontSize = 11,
            Foreground = dimBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        _meta = new TextBlock
        {
            FontFamily = new FontFamily(Ui.MonoFont),
            FontSize = 10,
            Foreground = p.TextSecondary,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var body = Ui.Column(4, _digits, _date, _meta, _zones);
        body.Padding = new Thickness(12, 10, 12, 10);

        Root = new Border
        {
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(Color.FromArgb(75, fg.R, fg.G, fg.B)),
            BorderThickness = new Thickness(1),
            Child = Ui.Column(0, headerBar, body),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        var showSec = _o.ShowSeconds || _o.Style == ClockStyle.Developer;
        var timeStr = showSec
            ? reading.Main + _o.Separator + reading.Local.ToString("ss", CultureInfo.InvariantCulture) + reading.Period
            : reading.Main + reading.Period;
        _digits.Text = timeStr;

        _date.Text = _o.ShowDate ? reading.Local.ToString("yyyy-MM-dd · ddd", CultureInfo.InvariantCulture) : "";
        _date.Visibility = _date.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_o.ShowSystemUptime)
        {
            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            _meta.Text = up.Days > 0 ? $"up {up.Days}d {up.Hours}h {up.Minutes}m" : $"up {up.Hours}h {up.Minutes}m";
            _meta.Visibility = Visibility.Visible;
        }
        else
        {
            _meta.Visibility = Visibility.Collapsed;
        }

        _zones.Children.Clear();
        if (_o.TimeZones.Count > 0)
        {
            foreach (var id in _o.TimeZones.Take(2))
            {
                if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) continue;
                var shortName = id.Contains('/', StringComparison.Ordinal) ? id[(id.LastIndexOf('/') + 1)..].Replace('_', ' ') : tz.StandardName;
                var t = Ui.Text($"{shortName}: {ClockFormatter.Read(utc, _o with { Zone = id, ShowSeconds = false }).Time}", 10, _date.Foreground);
                t.FontFamily = new FontFamily(Ui.MonoFont);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                _zones.Children.Add(t);
            }
        }
    }
}

/// <summary>
/// E. Gradient Clock — sculptural typography-focused digital time with rich customizable multi-stop gradient,
/// optional subtle animated glow transition, and minimal date display.
/// </summary>
public sealed class GradientClockFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly TextBlock _time;
    private readonly TextBlock _sec;
    private readonly TextBlock _date;

    public GradientClockFace(ClockOptions o, UiPalette p, Brush accent, bool animate, bool compactCard)
    {
        _o = o;
        var c1 = (accent as SolidColorBrush)?.Color ?? Color.FromArgb(255, 0xA7, 0x8B, 0xFA);
        var c2 = ClockFaceFactory.ColorOr(o.SecondaryAccentHex, Color.FromArgb(255, 0x38, 0xBD, 0xF8));
        var ink = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.9) };
        ink.GradientStops.Add(new GradientStop { Offset = 0.0, Color = c1 });
        ink.GradientStops.Add(new GradientStop { Offset = 0.55, Color = Color.FromArgb(255, 0xF4, 0xF5, 0xFF) });
        ink.GradientStops.Add(new GradientStop { Offset = 1.0, Color = c2 });

        var family = new FontFamily(o.FontFamily ?? "Segoe UI Variable Display");
        _time = new TextBlock
        {
            FontFamily = family,
            FontSize = compactCard ? 32 : Math.Clamp(o.TimeSize * 1.25, 34, 58),
            FontWeight = Ui.Weight(o.Weight, FontWeights.Bold),
            Foreground = ink,
            CharacterSpacing = (int)o.LetterSpacing,
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);

        _sec = new TextBlock
        {
            FontFamily = family,
            FontSize = compactCard ? 13 : 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(190, c2.R, c2.G, c2.B)),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(3, 0, 0, 7),
        };
        _date = Ui.Text("", compactCard ? 11 : 12.5, p.TextSecondary);
        _date.HorizontalAlignment = HorizontalAlignment.Center;

        var timeRow = Ui.Row(2, _time, _sec);
        timeRow.HorizontalAlignment = HorizontalAlignment.Center;

        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        bg.GradientStops.Add(new GradientStop { Offset = 0, Color = Color.FromArgb(32, c1.R, c1.G, c1.B) });
        bg.GradientStops.Add(new GradientStop { Offset = 1, Color = Color.FromArgb(26, c2.R, c2.G, c2.B) });

        var card = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16, 10, 16, 10),
            Background = bg,
            BorderBrush = new SolidColorBrush(Color.FromArgb(42, c1.R, c1.G, c1.B)),
            BorderThickness = new Thickness(1),
            Child = Ui.Column(2, timeRow, _date),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        if (animate && o.AnimateGradient)
        {
            var sb = new Storyboard();
            var pulse = new DoubleAnimation
            {
                From = 0.86, To = 1.0, Duration = new Duration(TimeSpan.FromSeconds(2.6)),
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EnableDependentAnimation = true,
            };
            Storyboard.SetTarget(pulse, _time);
            Storyboard.SetTargetProperty(pulse, "Opacity");
            sb.Children.Add(pulse);
            card.Loaded += (_, _) => { try { sb.Begin(); } catch { } };
            card.Unloaded += (_, _) => { try { sb.Stop(); } catch { } };
        }

        Root = card;
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        _time.Text = reading.Main;
        _sec.Text = (reading.Seconds + reading.Period).Trim();
        _sec.Visibility = _sec.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _date.Text = reading.Date;
        _date.Visibility = _o.ShowDate && reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>
/// F. Celestial Clock — night-sky / daylight-aware atmospheric card with soft-3D moon or sun illustration,
/// twinkling stars, current time, and date. Adapts automatically to the selected weather location's day/night state.
/// </summary>
public sealed class CelestialClockFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly bool _animate;
    private readonly bool _compactCard;
    private readonly Border _card;
    private readonly Border _artHost = new();
    private readonly TextBlock _time;
    private readonly TextBlock _date;
    private readonly TextBlock _skyLabel;
    private bool? _lastNight;

    public CelestialClockFace(ClockOptions o, UiPalette p, Brush accent, bool animate, bool compactCard)
    {
        _o = o;
        _animate = animate;
        _compactCard = compactCard;
        _ = accent;

        _time = Ui.Text("", compactCard ? 24 : 30, new SolidColorBrush(Color.FromArgb(255, 0xF8, 0xFA, 0xFF)), FontWeights.Bold, tabular: true);
        _date = Ui.Text("", compactCard ? 11 : 12, new SolidColorBrush(Color.FromArgb(200, 0xD8, 0xE2, 0xFF)));
        _skyLabel = Ui.Text("", 10.5, new SolidColorBrush(Color.FromArgb(170, 0xB6, 0xC6, 0xF0)));

        var textCol = Ui.Column(2, _time, _date, _skyLabel);
        textCol.VerticalAlignment = VerticalAlignment.Center;

        _artHost.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Row(compactCard ? 10 : 14, _artHost, textCol);
        row.HorizontalAlignment = HorizontalAlignment.Center;

        _card = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 10, 14, 10),
            BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Root = _card;
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        var isNight = _o.DaylightAware && weather is { Code: >= 0 }
            ? weather.Night
            : reading.Local.Hour is < 6 or >= 19;

        if (_lastNight != isNight)
        {
            _lastNight = isNight;
            _card.Background = WeatherVisuals.AtmosphericBackdrop(isNight ? 0 : 1, isNight);
            _artHost.Child = WeatherVisuals.DrawCondition(
                isNight ? 0 : 0, isNight,
                _compactCard ? 46 : 62,
                WeatherIllustrationStyle.Soft3D,
                _animate);
        }

        _time.Text = reading.Time;
        _date.Text = reading.Date;
        _date.Visibility = _o.ShowDate && reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _skyLabel.Text = weather is { Place.Length: > 0 }
            ? $"{(isNight ? "Night sky" : "Daylight")} · {weather.Place}"
            : (isNight ? "Night sky" : "Daylight");
    }
}

/// <summary>
/// G. Combined Clock &amp; Weather — rich unified widget pairing real-time clock with live current temperature,
/// animated Soft-3D weather illustration, condition label, optional location, and daily high/low.
/// Elements can be rearranged (ClockFirst / WeatherFirst / Stacked) or independently hidden.
/// </summary>
public sealed class ClockWeatherFace : IClockFace
{
    private readonly ClockOptions _o;
    private readonly bool _animate;
    private readonly bool _compactCard;
    private readonly TextBlock _time;
    private readonly TextBlock _date;
    private readonly TextBlock _temp;
    private readonly TextBlock _cond;
    private readonly TextBlock _range;
    private readonly Border _artHost = new();
    private readonly Border _card;
    private int _lastCode = int.MinValue;
    private bool _lastNight;

    public ClockWeatherFace(ClockOptions o, UiPalette p, Brush accent, bool animate, bool compactCard)
    {
        _o = o;
        _animate = animate;
        _compactCard = compactCard;
        _ = accent;

        _time = Ui.Text("", compactCard ? 24 : 30, p.Text, FontWeights.Bold, tabular: true);
        _date = Ui.Text("", 11, p.TextSecondary);
        _temp = Ui.Text("—", compactCard ? 20 : 24, p.Text, FontWeights.SemiBold, tabular: true);
        _cond = Ui.Text("Set weather location", 11, p.TextSecondary);
        _range = Ui.Text("", 10.5, p.TextSecondary);

        var clockBlock = Ui.Column(2, _time, _date);
        clockBlock.VerticalAlignment = VerticalAlignment.Center;
        clockBlock.Visibility = o.CombinedShowClock ? Visibility.Visible : Visibility.Collapsed;

        var weatherBlock = Ui.Row(8, _artHost, Ui.Column(1, _temp, _cond, _range));
        weatherBlock.VerticalAlignment = VerticalAlignment.Center;
        weatherBlock.Visibility = o.CombinedShowWeather ? Visibility.Visible : Visibility.Collapsed;

        var sep = new Border
        {
            Width = o.CombinedOrder == ClockWeatherOrder.Stacked ? double.NaN : 1,
            Height = o.CombinedOrder == ClockWeatherOrder.Stacked ? 1 : 44,
            Background = p.Stroke,
            Opacity = 0.55,
            Visibility = o.CombinedShowClock && o.CombinedShowWeather ? Visibility.Visible : Visibility.Collapsed,
        };

        StackPanel body = o.CombinedOrder switch
        {
            ClockWeatherOrder.WeatherFirst => Ui.Row(14, weatherBlock, sep, clockBlock),
            ClockWeatherOrder.Stacked => Ui.Column(8, clockBlock, sep, weatherBlock),
            _ => Ui.Row(14, clockBlock, sep, weatherBlock),
        };
        body.HorizontalAlignment = HorizontalAlignment.Center;

        _card = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 10, 14, 10),
            Background = WeatherVisuals.AtmosphericBackdrop(1, DateTime.Now.Hour is < 6 or >= 19),
            BorderBrush = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = body,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Root = _card;
    }

    public FrameworkElement Root { get; }

    public void Update(ClockReading reading, DateTimeOffset utc, Forecast? weather)
    {
        _time.Text = reading.Time;
        _date.Text = reading.Date;
        _date.Visibility = _o.ShowDate && reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (weather is { Code: >= 0 })
        {
            _temp.Text = weather.Temperature;
            _cond.Text = string.IsNullOrWhiteSpace(weather.Place) ? weather.Condition : $"{weather.Place} · {weather.Condition}";
            _range.Text = _o.CombinedShowHighLow ? weather.Range : "";
            _range.Visibility = _range.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_lastCode != weather.Code || _lastNight != weather.Night)
            {
                _lastCode = weather.Code;
                _lastNight = weather.Night;
                _card.Background = WeatherVisuals.AtmosphericBackdrop(weather.Code, weather.Night);
                _artHost.Child = WeatherVisuals.DrawCondition(weather.Code, weather.Night, _compactCard ? 40 : 50, WeatherIllustrationStyle.Soft3D, _animate);
            }
        }
        else
        {
            _temp.Text = "—";
            _cond.Text = "Weather unavailable";
            _range.Visibility = Visibility.Collapsed;
            if (_lastCode != -1)
            {
                _lastCode = -1;
                var night = reading.Local.Hour is < 6 or >= 19;
                _artHost.Child = WeatherVisuals.DrawCondition(1, night, _compactCard ? 40 : 50, WeatherIllustrationStyle.Soft3D, _animate);
            }
        }
    }
}
