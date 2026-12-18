using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Productivity;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Clock supporting 7 signature animated designs (Analog, Orbital, Flip, Developer, Gradient, Celestial, Clock + Weather)
/// plus classic compatible styles. Ticks at 1s (or 250ms for smooth analog seconds) only while loaded and required.
/// </summary>
public sealed partial class ClockWidget : WidgetView
{
    private readonly ClockOptions _o;
    private readonly IClockFace? _customFace;
    private readonly TextBlock _time;
    private readonly TextBlock _seconds;
    private readonly TextBlock _date;
    private readonly StackPanel _zones = new() { Spacing = 4 };
    private readonly Canvas _analog = new();
    private readonly Line _hour = new(), _minute = new(), _second = new();
    private readonly RingGauge _ring = new() { Thickness = 4 };
    private readonly TextBlock _metrics;
    private Forecast? _weather;
    private bool _weatherRequested;

    public ClockWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode, ClockOptions? optionsOverride = null, Forecast? weatherOverride = null) : base(ctx, d, mode)
    {
        _o = optionsOverride ?? ctx.Settings.Widgets.Clock;
        _weather = weatherOverride ?? (ctx.Simulated
            ? SampleWeather(ctx.Settings.Widgets.Weather.Fahrenheit)
            : WeatherModule.LatestPrimary);

        var family = new FontFamily(_o.FontFamily ?? (_o.Style == ClockStyle.Monospaced ? Ui.MonoFont : ctx.Palette.Tokens.FontFamily));
        var timeSize = IsCompact ? Fs(_o.CompactSize) : Fs(_o.Style == ClockStyle.Large ? _o.TimeSize * 1.5 : _o.TimeSize) * (IsLargeCard ? 1 : 0.8);
        _time = Ui.Text("", timeSize, P.Text, Ui.Weight(_o.Weight, FontWeights.SemiBold), tabular: true);
        _time.FontFamily = family;
        _time.CharacterSpacing = (int)_o.LetterSpacing;
        _seconds = Ui.Text("", IsCompact ? Fs(10) : Fs(_o.SecondsSize), P.TextSecondary, FontWeights.Normal, tabular: true);
        _seconds.FontFamily = family;
        _seconds.VerticalAlignment = VerticalAlignment.Bottom;
        _date = Ui.Text("", Fs(13), P.TextSecondary);
        _metrics = Ui.Text("", Fs(12), P.TextSecondary, tabular: true);
        _ring.SetColor(AccentBrush);

        if (IsCompact)
        {
            var line = new StackPanel
            {
                Orientation = _o.IconPosition is ClockIconPosition.Above or ClockIconPosition.Below ? Orientation.Vertical : Orientation.Horizontal,
                Spacing = _o.Gap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            };
            line.Children.Add(_time);
            if (_o.ShowIcon)
            {
                FrameworkElement icon = _o.Icon switch
                {
                    ClockIcon.Analog or ClockIcon.Animated => new Viewbox { Width = 17, Height = 17, Child = BuildAnalog() },
                    ClockIcon.Custom => Ui.Text(_o.CustomIcon, Fs(13), AccentBrush),
                    _ => Ui.Icon("\uE823", Fs(13), AccentBrush),
                };
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                icon.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Insert(_o.IconPosition is ClockIconPosition.Right or ClockIconPosition.Below ? 1 : 0, icon);
            }
            Content = line;
            return;
        }

        // Genuine custom animated clock components for the 7 signature designs
        if (ClockFaceFactory.IsCustomDesign(_o.Style))
        {
            var animate = !Ctx.ReducedMotion && !ctx.Settings.Appearance.DisableAdvancedEffects;
            var compactCard = Mode == WidgetPresentation.Workspace && CardSize is WidgetSize.Small or WidgetSize.Medium;
            _customFace = ClockFaceFactory.Create(_o, P, AccentBrush, animate, compactCard);
            var hAlign = _o.Alignment switch
            {
                ClockAlignment.Left => HorizontalAlignment.Left,
                ClockAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center,
            };
            _customFace.Root.HorizontalAlignment = hAlign;
            UIElement faceElement = Mode == WidgetPresentation.Workspace
                ? new Viewbox
                {
                    Child = _customFace.Root,
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = hAlign,
                }
                : _customFace.Root;
            var body = Ui.Column(Ui.S2, faceElement);
            if (IsLargeCard && _o.TimeZones.Count > 0 && _o.Style != ClockStyle.Developer)
            {
                body.Children.Add(_zones);
            }
            Content = Mode == WidgetPresentation.Workspace && Config.Appearance.ShowLabel
                ? Ui.Column(Ui.S2, Header(), body)
                : body;
            return;
        }

        var h = _o.Alignment switch
        {
            ClockAlignment.Left => HorizontalAlignment.Left,
            ClockAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        var digital = Ui.Row(4, _time, _seconds);
        digital.HorizontalAlignment = h;
        _date.HorizontalAlignment = h;

        UIElement face = _o.Style switch
        {
            ClockStyle.Ring => new Grid { Width = 120, Height = 120, HorizontalAlignment = h, Children = { _ring, new Viewbox { Margin = new Thickness(10), Child = digital } } },
            _ => digital,
        };
        if (_o.Style == ClockStyle.Retro)
        {
            _time.FontFamily = new FontFamily(Ui.MonoFont);
            _time.Foreground = UiPalette.Hex("#30D597");
            _time.CharacterSpacing = 80;
        }
        if (_o.Style == ClockStyle.Glass)
        {
            face = new Border
            {
                Child = face,
                CornerRadius = new CornerRadius(24),
                BorderBrush = P.Stroke,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6),
                Background = P.Interactive,
            };
        }
        var classicBody = Ui.Column(Ui.S2, face);
        if (_o.Style == ClockStyle.Calendar)
        {
            _date.FontSize = Fs(19);
            _date.Foreground = AccentBrush;
        }
        if (_o.Style is not (ClockStyle.Minimal or ClockStyle.Large or ClockStyle.Monospaced) || IsLargeCard)
        {
            classicBody.Children.Add(_date);
        }
        if (_o.Style is ClockStyle.DualTimeZone or ClockStyle.World || (IsLargeCard && _o.TimeZones.Count > 0))
        {
            classicBody.Children.Add(_zones);
        }
        if (_o.Style == ClockStyle.WithMetrics)
        {
            _metrics.HorizontalAlignment = h;
            classicBody.Children.Add(_metrics);
        }
        Content = Mode == WidgetPresentation.Workspace ? Ui.Column(Ui.S2, Header(), classicBody) : classicBody;
    }

    private bool SmoothAnalog => !IsCompact && _o.Style == ClockStyle.Analog && _o.ShowSmoothSeconds
        && !Ctx.ReducedMotion && !Ctx.Settings.Appearance.DisableAdvancedEffects;

    private bool NeedsSeconds =>
        (IsCompact && _o.ShowIcon && _o.Icon == ClockIcon.Animated && !Ctx.ReducedMotion)
        || _o.ShowSeconds
        || (!IsCompact && _o.Style is ClockStyle.WithSeconds or ClockStyle.Analog or ClockStyle.Ring
            or ClockStyle.Orbital or ClockStyle.Flip or ClockStyle.Developer);

    protected override IEnumerable<IDisposable> Subscribe()
    {
        var interval = SmoothAnalog
            ? TimeSpan.FromMilliseconds(250)
            : TimeSpan.FromSeconds(NeedsSeconds ? 1 : 15);
        yield return Every(interval, Refresh);

        if (_o.Style is ClockStyle.Celestial or ClockStyle.Weather && !IsCompact && !Ctx.Simulated)
        {
            yield return Ctx.S.Events.Subscribe<WeatherUpdated>(u => OnUi(() =>
            {
                _weather = u.Primary;
                Refresh();
            }));
            if (_weather is null && !_weatherRequested
                && Ctx.S.Modules.States.Any(x => x.Manifest.Id == "weather" && x.Status == Core.Modules.ModuleStatus.Running))
            {
                _weatherRequested = true;
                var tcs = new TaskCompletionSource<IReadOnlyList<Forecast>>(TaskCreationOptions.RunContinuationsAsynchronously);
                Ctx.S.Events.Publish(new WeatherRequest(tcs));
                _ = tcs.Task.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result.Count > 0)
                    {
                        OnUi(() => { _weather = t.Result[0]; Refresh(); });
                    }
                }, TaskScheduler.Default);
            }
        }

        if (_o.Style == ClockStyle.WithMetrics && !IsCompact)
        {
            foreach (var s in Watch(Ctx.S.Live.System))
            {
                yield return s;
            }
        }
    }

    public override void Refresh()
    {
        var utc = DateTimeOffset.UtcNow;
        var reading = ClockFormatter.Read(utc, _o);
        var now = reading.Local;

        if (_customFace is not null)
        {
            _customFace.Update(reading, utc, _weather);
            UpdateTimeZones(utc);
            return;
        }

        _time.Text = IsCompact ? reading.Time : reading.Main;
        _seconds.Text = reading.Seconds + reading.Period;
        _date.Text = reading.Date;
        _date.Visibility = reading.Date.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _ring.SetValue(now.Second / 60.0 * 100);

        if (IsCompact && _o.Icon is ClockIcon.Analog or ClockIcon.Animated)
        {
            SetHand(_hour, ((now.Hour % 12) + (now.Minute / 60.0)) * 30, 0.5);
            SetHand(_minute, (now.Minute + (now.Second / 60.0)) * 6, 0.75);
            _second.Visibility = _o.Icon == ClockIcon.Analog || Ctx.ReducedMotion ? Visibility.Collapsed : Visibility.Visible;
            SetHand(_second, now.Second * 6, 0.85);
        }

        UpdateTimeZones(utc);

        if (_o.Style == ClockStyle.WithMetrics && Ctx.S.Live.System.Latest is { } m)
        {
            _metrics.Text = $"CPU {MetricFormat.Percent(m.Cpu.TotalPercent)} · RAM {MetricFormat.Percent(m.Memory.Percent)}";
        }
    }

    private void UpdateTimeZones(DateTimeOffset utc)
    {
        if (_zones.Parent is null) return;
        _zones.Children.Clear();
        foreach (var id in _o.TimeZones.Take(_o.Style == ClockStyle.DualTimeZone ? 1 : 6))
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz))
            {
                continue;
            }
            var name = id.Contains('/', StringComparison.Ordinal) ? id[(id.LastIndexOf('/') + 1)..].Replace('_', ' ') : tz.StandardName;
            _zones.Children.Add(Ui.Grid2(Ui.Text(name, Fs(12), P.TextSecondary),
                Ui.Text(ClockFormatter.Read(utc, _o with { Zone = id }).Time, Fs(12), P.Text, tabular: true)));
        }
        if (_zones.Children.Count == 0 && _o.Style is ClockStyle.DualTimeZone or ClockStyle.World)
        {
            _zones.Children.Add(Ui.Caption("Add time zones in Widget Studio › Clock.", P));
        }
    }

    private static Forecast SampleWeather(bool fahrenheit) => new(
        "Mysuru",
        "Sample",
        DateTimeOffset.UtcNow,
        fahrenheit ? "75°F" : "24°C",
        "Partly cloudy",
        fahrenheit ? "↑ 82°  ↓ 66°" : "↑ 28°  ↓ 19°",
        "Feels 25° · Humidity 58% · Wind 9 km/h",
        Code: 2,
        Night: false,
        High: fahrenheit ? "82°" : "28°",
        Low: fahrenheit ? "66°" : "19°");

    private Grid BuildAnalog()
    {
        const double size = 120;
        _analog.Width = _analog.Height = size;
        _analog.Children.Add(new Ellipse { Width = size, Height = size, Stroke = P.StrokeStrong, StrokeThickness = 1.5, Fill = P.Interactive });
        for (var i = 0; i < 12; i++)
        {
            var a = i * 30 * Math.PI / 180;
            _analog.Children.Add(new Line
            {
                X1 = 60 + (Math.Sin(a) * 52), Y1 = 60 - (Math.Cos(a) * 52),
                X2 = 60 + (Math.Sin(a) * 47), Y2 = 60 - (Math.Cos(a) * 47),
                Stroke = P.TextSecondary, StrokeThickness = i % 3 == 0 ? 2 : 1,
            });
        }
        foreach (var (hand, brush, thick) in new[] { (_hour, (Brush)P.Text, 3.5), (_minute, P.Text, 2.5), (_second, AccentBrush, 1.2) })
        {
            hand.Stroke = brush;
            hand.StrokeThickness = thick;
            hand.StrokeStartLineCap = hand.StrokeEndLineCap = PenLineCap.Round;
            _analog.Children.Add(hand);
        }
        var g = new Grid { Children = { _analog } };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(g, "Analog clock");
        return g;
    }

    private static void SetHand(Line l, double degrees, double length)
    {
        var a = degrees * Math.PI / 180;
        l.X1 = 60;
        l.Y1 = 60;
        l.X2 = 60 + (Math.Sin(a) * 60 * length);
        l.Y2 = 60 - (Math.Cos(a) * 60 * length);
    }

    private static FrameworkElement Center(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }
}

/// <summary>
/// Timers. Always usable: with nothing running it offers quick starts; while running it shows controls.
/// State comes from the timer module's live activity.
/// </summary>
public sealed partial class TimerWidget : WidgetView
{
    private readonly TextBlock _time = new();
    private readonly TextBlock _label = new();
    private readonly RingGauge _ring = new() { Width = 64, Height = 64, Thickness = 5 };
    private readonly StackPanel _running;
    private readonly StackPanel _idle;
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly NumberBox _minutes = new() { Value = 10, Minimum = 1, Maximum = 600, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 110 };

    public TimerWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _time.FontSize = IsCompact ? Fs(12) : Fs(28);
        _time.FontWeight = FontWeights.SemiBold;
        _time.Foreground = P.Text;
        Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        _label.FontSize = Fs(12);
        _label.Foreground = P.TextSecondary;
        _ring.SetColor(AccentBrush);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_minutes, "Timer minutes");

        if (IsCompact)
        {
            _running = Ui.Row(4, Ui.Icon("\uE916", 11, AccentBrush), _time);
            _idle = Ui.Row(4, Ui.Icon("\uE916", 11, P.TextSecondary));
            Content = new Grid { Children = { _running, _idle } };
            return;
        }

        var face = new Grid { ColumnSpacing = Ui.S4 };
        face.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        face.ColumnDefinitions.Add(new ColumnDefinition());
        var text = Ui.Column(2, _time, _label);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        face.Children.Add(_ring);
        face.Children.Add(text);
        _running = Ui.Column(Ui.S3, face, _actions);

        var quick = new WrapGrid();
        _idle = Ui.Column(Ui.S2,
            IsExpanded ? Ui.Caption("No timer running", P) : new Border(),
            Ui.Row(Ui.S2, Ui.Pill("5 min", P, () => Start(TimerKind.Countdown, 5)), Ui.Pill("15 min", P, () => Start(TimerKind.Countdown, 15)),
                Ui.Pill("Focus 25", P, () => Start(TimerKind.Pomodoro, 25), primary: true)),
            Ui.Row(Ui.S2, _minutes, Ui.Pill("Start", P, () => Start(TimerKind.Countdown, _minutes.Value)), Ui.Pill("Stopwatch", P, () => Start(TimerKind.Stopwatch, 0), glyph: "\uE916")));
        var body = new Grid { Children = { _running, _idle } };
        Content = Mode == WidgetPresentation.Workspace ? Ui.Column(Ui.S3, Header(), body) : body;
        _ = quick;
    }

    protected override IEnumerable<IDisposable> Subscribe()
    {
        void OnChanged(object? s, ActivitySnapshot e) => OnUi(Refresh);
        Ctx.S.Scheduler.Changed += OnChanged;
        yield return new ActionDisposable(() => Ctx.S.Scheduler.Changed -= OnChanged);
    }

    public override void Refresh()
    {
        var a = Ctx.S.Scheduler.Current.All.FirstOrDefault(x => x.Id == TimerModule.ActivityId);
        _running.Visibility = a is null ? Visibility.Collapsed : Visibility.Visible;
        _idle.Visibility = a is null ? Visibility.Visible : Visibility.Collapsed;
        if (a is null)
        {
            return;
        }
        _time.Text = a.Title;
        _label.Text = a.Subtitle ?? string.Empty;
        _ring.SetValue(a.Progress is { } p ? p * 100 : null);
        if (IsCompact)
        {
            return;
        }
        _actions.Children.Clear();
        foreach (var action in a.Actions)
        {
            var id = action.Id;
            _actions.Children.Add(Ui.Pill(action.Label, P, () => _ = Ctx.S.Modules.ExecuteActionAsync(TimerModule.Id, a.Id, id, CancellationToken.None), glyph: action.IconGlyph));
        }
    }

    private void Start(TimerKind kind, double minutes)
    {
        if (double.IsNaN(minutes) || minutes <= 0)
        {
            minutes = 10;
        }
        Ctx.S.Events.Publish(new StartTimerRequest(kind, TimeSpan.FromMinutes(minutes)));
    }
}

/// <summary>Master volume of the default output device.</summary>
public sealed partial class VolumeWidget : WidgetView
{
    private readonly Slider _slider = new() { Minimum = 0, Maximum = 100, StepFrequency = 1 };
    private readonly TextBlock _value = new();
    private readonly TextBlock _device = new();
    private readonly Button _mute;
    private bool _dragging;
    private VolumeState _sample = new(0.45, false, new AudioEndpointInfo("sim", "Sample speakers", true));

    public VolumeWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _value.FontSize = IsCompact ? Fs(11) : Fs(13);
        _value.Foreground = P.Text;
        Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
        _device.FontSize = Fs(12);
        _device.Foreground = P.TextSecondary;
        _device.TextTrimming = TextTrimming.CharacterEllipsis;
        _slider.Foreground = AccentBrush;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_slider, "Volume");
        _mute = Ui.IconButton("\uE767", "Mute", P, () =>
        {
            if (Ctx.Simulated) { _sample = _sample with { IsMuted = !_sample.IsMuted }; Refresh(); }
            else if (!Ctx.Preview) Ctx.S.Audio?.SetMuted(!(Ctx.S.Audio?.State.IsMuted ?? false));
        }, 32, 13);
        _slider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { _dragging = true; Ctx.Interacting?.Invoke(true); }), true);
        _slider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => { _dragging = false; Ctx.Interacting?.Invoke(false); }), true);
        _slider.ValueChanged += (_, e) =>
        {
            if (_dragging || _slider.FocusState == FocusState.Keyboard)
            {
                if (Ctx.Simulated)
                {
                    _sample = _sample with { Level = e.NewValue / 100 };
                    _value.Text = $"{e.NewValue:0}%";
                }
                else if (!Ctx.Preview) Ctx.S.Audio?.SetLevel(e.NewValue / 100);
            }
        };

        Content = IsCompact
            ? Ui.Row(4, Ui.Icon("\uE767", 11, AccentBrush), _value)
            : Ui.Column(Ui.S2, Mode == WidgetPresentation.Workspace ? Header(_value) : Ui.Grid2(_device, _value),
                Ui.Grid2(_slider, _mute), Mode == WidgetPresentation.Workspace ? _device : new Border());
    }

    protected override IEnumerable<IDisposable> Subscribe()
    {
        if (!Ctx.Simulated && Ctx.S.Audio is { } a)
        {
            void OnChanged(object? s, (VolumeState, bool) e) => OnUi(Refresh);
            a.Changed += OnChanged;
            yield return new ActionDisposable(() => a.Changed -= OnChanged);
        }
    }

    public override void Refresh()
    {
        if (!Ctx.Simulated && Ctx.S.Audio is not { IsSupported: true })
        {
            Content = Unavailable("No audio output device was found.");
            return;
        }
        var s = Ctx.Simulated ? _sample : Ctx.S.Audio!.State;
        _value.Text = s.IsMuted ? "Muted" : $"{Math.Round(s.Level * 100)}%";
        _device.Text = s.Device?.Name ?? string.Empty;
        if (!_dragging)
        {
            _slider.Value = Math.Round(s.Level * 100);
        }
        ((FontIcon)_mute.Content).Glyph = s.IsMuted ? "\uE74F" : "\uE767";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_mute, s.IsMuted ? "Unmute" : "Mute");
    }
}

/// <summary>Battery charge and power state. Desktops without a battery show an explanatory state.</summary>
public sealed partial class BatteryWidget : WidgetView
{
    private readonly TextBlock _value = new();
    private readonly TextBlock _detail = new();
    private readonly MeterBar _bar = new();

    public BatteryWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _value.FontSize = IsCompact ? Fs(11) : Fs(24);
        _value.FontWeight = FontWeights.SemiBold;
        _value.Foreground = P.Text;
        Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
        _detail.FontSize = Fs(12);
        _detail.Foreground = P.TextSecondary;
        _detail.TextWrapping = TextWrapping.WrapWholeWords;
        Content = IsCompact ? Ui.Row(4, Ui.Icon("\uE83F", 11, AccentBrush), _value)
            : Ui.Column(Ui.S2, Mode == WidgetPresentation.Workspace ? Header() : new Border(), _value, _bar, _detail);
    }

    protected override IEnumerable<IDisposable> Subscribe()
    {
        void OnChanged(object? s, PowerState e) => OnUi(Refresh);
        Ctx.S.Power.Changed += OnChanged;
        yield return new ActionDisposable(() => Ctx.S.Power.Changed -= OnChanged);
    }

    public override void Refresh()
    {
        var s = Ctx.S.Power.State;
        if (!s.HasBattery || s.Percent is not { } pct)
        {
            if (!IsCompact)
            {
                Content = Ui.Column(Ui.S2, Mode == WidgetPresentation.Workspace ? Header() : new Border(),
                    Unavailable("This PC has no battery. Power mode: " + (s.EnergySaverOn ? "Energy saver on" : "plugged in")));
            }
            return;
        }
        var charging = s.Charge is BatteryChargeState.Charging or BatteryChargeState.Full;
        _value.Text = $"{pct}%";
        var level = pct <= 15 && !charging ? MetricLevel.Critical : pct <= 30 && !charging ? MetricLevel.Warning : MetricLevel.Normal;
        _bar.SetColor(P.LevelBrush(level, charging ? P.Success : AccentBrush));
        _bar.SetValue(pct);
        var parts = new List<string> { s.Charge switch { BatteryChargeState.Charging => "Charging", BatteryChargeState.Full => "Fully charged", _ => "On battery" } };
        if (s.EstimatedRemaining is { } r)
        {
            parts.Add($"about {MetricFormat.Duration(r)} left");
        }
        if (s.EnergySaverOn)
        {
            parts.Add("Energy saver on");
        }
        _detail.Text = string.Join(" · ", parts);
    }
}

/// <summary>Built-in display brightness via WMI. External monitors (DDC/CI) are not supported yet.</summary>
public sealed partial class BrightnessWidget : WidgetView
{
    private readonly Slider _slider = new() { Minimum = 0, Maximum = 100, StepFrequency = 5 };
    private readonly TextBlock _value = new();
    private bool _dragging;

    public BrightnessWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _value.FontSize = Fs(13);
        _value.Foreground = P.Text;
        Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
        _slider.Foreground = AccentBrush;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_slider, "Brightness");
        _slider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { _dragging = true; Ctx.Interacting?.Invoke(true); }), true);
        _slider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) =>
        {
            _dragging = false;
            Ctx.Interacting?.Invoke(false);
            var target = (int)_slider.Value;
            _ = Task.Run(() => Ctx.S.Brightness?.TrySet(target)); // WMI call off the UI thread
        }), true);
        Content = Ui.Column(Ui.S2, Header(_value), _slider);
    }

    public override void Refresh()
    {
        if (Ctx.S.Brightness is not { } b)
        {
            Content = Ui.Column(Ui.S2, Header(), Unavailable("Brightness control is not available."));
            return;
        }
        _ = Task.Run(b.Get).ContinueWith(t => OnUi(() =>
        {
            var state = t.Result;
            if (!state.IsSupported)
            {
                Content = Ui.Column(Ui.S2, Header(), Unavailable("This display does not expose brightness to Windows (external monitors need DDC/CI, planned)."));
                return;
            }
            _value.Text = $"{state.Percent}%";
            if (!_dragging)
            {
                _slider.Value = state.Percent;
            }
        }), TaskScheduler.Default);
    }
}
