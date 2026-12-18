using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Productivity;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Widgets;

namespace NotchFlow.UI.Settings;

/// <summary>
/// Full-featured Visual Design Gallery for NotchFlow.
/// Supports creating new custom clock &amp; weather designs, editing existing designs and custom presets
/// with an inline live-preview editor, duplicating any design, and deleting/hiding designs from the gallery.
/// Every preview card renders a genuine production <see cref="ClockWidget"/> or <see cref="WeatherWidget"/>.
/// </summary>
public sealed partial class DesignGallery : UserControl
{
    private readonly AppServices _s;
    private readonly UiPalette _p;
    private readonly Action<Func<WidgetOptions, WidgetOptions>> _editOptions;
    private readonly Action<string> _selectWidget;
    private readonly StackPanel _root = new() { Spacing = Ui.S4 };
    private int _previewConditionCode = 2;
    private bool _previewNight;

    // Inline Create / Edit drawer state
    private bool _editorOpen;
    private string _editorWidgetId = WidgetCatalog.Clock;
    private string? _editingPresetId; // null = creating a new custom design (or editing live active design)
    private string _editorName = "";
    private ClockOptions _draftClock = new();
    private WeatherOptions _draftWeather = new();

    private static readonly (string Label, int Code, bool Night)[] WeatherConditions =
    [
        ("Sunny", 0, false),
        ("Partly cloudy", 2, false),
        ("Cloudy", 3, false),
        ("Rain", 63, false),
        ("Thunderstorm", 95, false),
        ("Snow", 73, false),
        ("Fog", 45, false),
        ("Clear night", 0, true),
    ];

    private static readonly (ClockStyle Style, string Name, string Caption)[] ClockGalleryItems =
    [
        (ClockStyle.Analog, "Analog", "Luminous radial dial, 60 ticks, smooth hands & glass sheen"),
        (ClockStyle.Orbital, "Orbital", "Cosmic rings, rotating accent planets & central time"),
        (ClockStyle.Flip, "Retro Flip", "Mechanical split-card panels that flip on every digit change"),
        (ClockStyle.Developer, "Developer", "Terminal chrome, segmented display, uptime & world zones"),
        (ClockStyle.Gradient, "Gradient", "Sculptural animated gradient typography"),
        (ClockStyle.Celestial, "Celestial", "Daylight & night-sky sun/moon scene with twinkling stars"),
        (ClockStyle.Weather, "Clock & Weather", "Combined live clock and animated weather illustration"),
        (ClockStyle.Ring, "Ring", "Circular second-progress ring around digital time"),
        (ClockStyle.Glass, "Glass", "Frosted pill frame with clean typography"),
        (ClockStyle.Minimal, "Minimal", "Pure tabular time with zero distractions"),
    ];

    private static readonly (WeatherIllustrationStyle Style, string Name, string Caption)[] WeatherGalleryItems =
    [
        (WeatherIllustrationStyle.Soft3D, "Soft 3D", "Layered sculptural sun, moon, clouds & animated particles"),
        (WeatherIllustrationStyle.Atmospheric, "Atmospheric", "Full sky-matched gradient backdrop with luminous halo"),
        (WeatherIllustrationStyle.Illustrated, "Illustrated", "Crisp vector weather scene with fluid motion"),
        (WeatherIllustrationStyle.Detailed, "Detailed", "Expanded forecast with hourly strip & multi-day outlook"),
        (WeatherIllustrationStyle.Compact, "Compact", "Tight high-density readout for small cards"),
        (WeatherIllustrationStyle.Minimal, "Minimal", "Refined thin-stroke animated weather glyphs"),
    ];

    public DesignGallery(
        AppServices s,
        UiPalette p,
        Action<Func<WidgetOptions, WidgetOptions>> editOptions,
        Action<string> selectWidget)
    {
        _s = s;
        _p = p;
        _editOptions = editOptions;
        _selectWidget = selectWidget;
        Content = _root;
        Build();
    }

    public void Build()
    {
        _root.Children.Clear();
        var options = _s.Settings.Current.Widgets;
        var hidden = options.HiddenGalleryDesigns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ctx = new WidgetContext(_s, DispatcherQueue, _p, StudioMotion.Reduced) { Preview = true, Simulated = true };
        var clockDesc = WidgetCatalog.Find(WidgetCatalog.Clock)!;
        var weatherDesc = WidgetCatalog.Find(WidgetCatalog.Weather)!;
        var sampleForecast = WeatherWidget.SampleForecast(options.Weather.Fahrenheit, _previewConditionCode, _previewNight);

        // ---- Top Action Bar: Create / Restore --------------------------------------------------------------
        var topActions = Ui.Row(Ui.S2,
            Ui.Pill("Create clock design", _p, () => OpenNewClockEditor(options.Clock), primary: true, glyph: "\uE710"),
            Ui.Pill("Create weather design", _p, () => OpenNewWeatherEditor(options.Weather), glyph: "\uE710"));
        if (hidden.Count > 0)
        {
            topActions.Children.Add(Ui.Pill($"Restore hidden ({hidden.Count})", _p, () =>
            {
                _editOptions(o => o with { HiddenGalleryDesigns = [] });
                Build();
            }, glyph: "\uE72C"));
        }
        _root.Children.Add(new ScrollViewer
        {
            Content = topActions,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled,
        });

        // ---- Inline Create / Edit Design Editor ------------------------------------------------------------
        if (_editorOpen)
        {
            _root.Children.Add(BuildInlineEditor(ctx, clockDesc, weatherDesc, sampleForecast));
        }

        // ---- My Custom Designs (Create / Edit / Duplicate / Delete) ----------------------------------------
        if (options.CustomPresets.Count > 0)
        {
            _root.Children.Add(BuildCustomDesignsSection(options, ctx, clockDesc, weatherDesc, sampleForecast));
        }

        // ---- Built-in Clock Designs ------------------------------------------------------------------------
        var clockCards = new List<(UIElement, int)>();
        foreach (var (style, name, caption) in ClockGalleryItems)
        {
            var key = "clock:" + style;
            if (hidden.Contains(key)) continue;

            var previewOptions = options.Clock with { Style = style };
            var liveClock = new ClockWidget(ctx, clockDesc, WidgetPresentation.Expanded, previewOptions, sampleForecast);
            liveClock.IsHitTestVisible = false;
            liveClock.Refresh();

            var selected = options.Clock.Style == style;
            var pickedStyle = style;
            var card = BuildGalleryCard(
                liveClock,
                name,
                caption,
                selected,
                onApply: () =>
                {
                    _editOptions(o => o with { Clock = o.Clock with { Style = pickedStyle } });
                    _selectWidget(WidgetCatalog.Clock);
                    Build();
                },
                onEdit: () =>
                {
                    var baseOpts = options.Clock with { Style = pickedStyle };
                    _editOptions(o => o with { Clock = baseOpts });
                    OpenClockEditor(null, name + " custom", baseOpts);
                },
                onDuplicate: () => DuplicateClock(name, previewOptions),
                onDelete: () => HideBuiltIn(key),
                deleteTooltip: "Remove from gallery (can be restored)");
            clockCards.Add((card, 1));
        }

        _root.Children.Add(Ui.Column(Ui.S2,
            Ui.Grid2(
                Ui.Column(1,
                    Ui.Text("Clock designs", 16, _p.Text, FontWeights.SemiBold),
                    Ui.Caption("Click any design to apply it, click Edit to customize colours & animations, or Duplicate/Remove cards.", _p)),
                Ui.Pill("Customize active clock", _p, () => OpenClockEditor(null, $"{options.Clock.Style} custom", options.Clock), glyph: "\uE70F")),
            clockCards.Count > 0
                ? Studio.Bento(220, [.. clockCards])
                : Ui.Caption("All built-in clock designs are hidden. Click Restore hidden above to bring them back.", _p)));

        // ---- Built-in Weather Designs ----------------------------------------------------------------------
        var conditionStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (label, code, night) in WeatherConditions)
        {
            var active = _previewConditionCode == code && _previewNight == night;
            var cCode = code;
            var cNight = night;
            conditionStrip.Children.Add(Ui.Pill(label, _p, () =>
            {
                _previewConditionCode = cCode;
                _previewNight = cNight;
                Build();
            }, primary: active));
        }

        var weatherCards = new List<(UIElement, int)>();
        foreach (var (style, name, caption) in WeatherGalleryItems)
        {
            var key = "weather:" + style;
            if (hidden.Contains(key)) continue;

            var previewOptions = options.Weather with { Style = style };
            var liveWeather = new WeatherWidget(ctx, weatherDesc, WidgetPresentation.Expanded, previewOptions, sampleForecast);
            liveWeather.IsHitTestVisible = false;
            liveWeather.Refresh();

            var selected = options.Weather.Style == style;
            var pickedStyle = style;
            var card = BuildGalleryCard(
                liveWeather,
                name,
                caption,
                selected,
                onApply: () =>
                {
                    _editOptions(o => o with { Weather = o.Weather with { Style = pickedStyle } });
                    _selectWidget(WidgetCatalog.Weather);
                    Build();
                },
                onEdit: () =>
                {
                    var baseOpts = options.Weather with { Style = pickedStyle };
                    _editOptions(o => o with { Weather = baseOpts });
                    OpenWeatherEditor(null, name + " weather", baseOpts);
                },
                onDuplicate: () => DuplicateWeather(name, previewOptions),
                onDelete: () => HideBuiltIn(key),
                deleteTooltip: "Remove from gallery (can be restored)");
            weatherCards.Add((card, 1));
        }

        _root.Children.Add(Ui.Column(Ui.S2,
            Ui.Grid2(
                Ui.Column(1,
                    Ui.Text("Weather designs", 16, _p.Text, FontWeights.SemiBold),
                    Ui.Caption("Switch conditions below to preview every animated weather illustration live.", _p)),
                Ui.Pill("Weather location & options", _p, () => _selectWidget(WidgetCatalog.Weather), glyph: "\uE81D")),
            new ScrollViewer { Content = conditionStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled },
            weatherCards.Count > 0
                ? Studio.Bento(220, [.. weatherCards])
                : Ui.Caption("All built-in weather designs are hidden. Click Restore hidden above to bring them back.", _p)));
    }

    private StackPanel BuildCustomDesignsSection(
        WidgetOptions options,
        WidgetContext ctx,
        WidgetDescriptor clockDesc,
        WidgetDescriptor weatherDesc,
        Forecast sampleForecast)
    {
        var cards = new List<(UIElement, int)>();
        foreach (var preset in options.CustomPresets)
        {
            var pItem = preset;
            WidgetView previewWidget;
            string caption;
            if (pItem.WidgetId == WidgetCatalog.Clock)
            {
                var co = pItem.Clock ?? options.Clock;
                previewWidget = new ClockWidget(ctx, clockDesc, WidgetPresentation.Expanded, co, sampleForecast);
                caption = $"Custom {co.Style} clock";
            }
            else
            {
                var wo = pItem.Weather ?? options.Weather;
                previewWidget = new WeatherWidget(ctx, weatherDesc, WidgetPresentation.Expanded, wo, sampleForecast);
                caption = $"Custom {wo.Style} weather";
            }
            previewWidget.IsHitTestVisible = false;
            previewWidget.Refresh();

            var card = BuildGalleryCard(
                previewWidget,
                pItem.Name,
                caption,
                selected: _editingPresetId == pItem.Id,
                onApply: () =>
                {
                    _editOptions(o => o with
                    {
                        Clock = pItem.Clock ?? o.Clock,
                        Weather = pItem.Weather ?? o.Weather,
                    });
                    _selectWidget(pItem.WidgetId);
                    Build();
                },
                onEdit: () =>
                {
                    if (pItem.WidgetId == WidgetCatalog.Clock)
                    {
                        OpenClockEditor(pItem.Id, pItem.Name, pItem.Clock ?? options.Clock);
                    }
                    else
                    {
                        OpenWeatherEditor(pItem.Id, pItem.Name, pItem.Weather ?? options.Weather);
                    }
                },
                onDuplicate: () =>
                {
                    var copy = pItem with { Id = "preset-" + Guid.NewGuid().ToString("N")[..8], Name = pItem.Name + " copy" };
                    _editOptions(o => o with { CustomPresets = [.. o.CustomPresets, copy] });
                    Build();
                },
                onDelete: () =>
                {
                    if (_editingPresetId == pItem.Id) _editorOpen = false;
                    _editOptions(o => o with { CustomPresets = [.. o.CustomPresets.Where(x => x.Id != pItem.Id)] });
                    Build();
                },
                deleteTooltip: "Delete custom design");
            cards.Add((card, 1));
        }

        return Ui.Column(Ui.S2,
            Ui.Text("My custom designs", 16, _p.Text, FontWeights.SemiBold),
            Ui.Caption("Your saved clock and weather designs. Apply, edit, duplicate, or delete them anytime.", _p),
            Studio.Bento(220, [.. cards]));
    }

    private Border BuildGalleryCard(
        UIElement livePreview,
        string title,
        string caption,
        bool selected,
        Action onApply,
        Action onEdit,
        Action onDuplicate,
        Action onDelete,
        string deleteTooltip)
    {
        var stage = new Border
        {
            Height = 142,
            CornerRadius = new CornerRadius(12),
            Background = UiPalette.Hex("#090B14"),
            BorderBrush = _p.Stroke,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Child = new Viewbox
            {
                Child = livePreview,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        stage.Tapped += (_, _) => onApply();

        var actions = Ui.Grid2(
            Ui.Pill(selected ? "Active" : "Apply", _p, onApply, primary: selected),
            Ui.Row(2,
                Ui.IconButton("\uE70F", $"Edit {title}", _p, onEdit, 28, 12),
                Ui.IconButton("\uE8C8", $"Duplicate {title}", _p, onDuplicate, 28, 12),
                Ui.IconButton("\uE74D", deleteTooltip, _p, onDelete, 28, 12)));

        var col = Ui.Column(Ui.S2,
            stage,
            Ui.Column(2,
                Ui.Text(title, 13.5, _p.Text, FontWeights.SemiBold),
                Ui.Text(caption, 11, _p.TextSecondary, wrap: true, maxLines: 2)),
            actions);

        var card = new Border
        {
            Child = col,
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(14),
            Background = _p.Surface,
            BorderBrush = selected ? _p.Accent : _p.Stroke,
            BorderThickness = new Thickness(selected ? 2 : 1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Studio.Hover(card, _p);
        return card;
    }

    private Border BuildInlineEditor(
        WidgetContext ctx,
        WidgetDescriptor clockDesc,
        WidgetDescriptor weatherDesc,
        Forecast sampleForecast)
    {
        var isClock = _editorWidgetId == WidgetCatalog.Clock;
        var heading = _editingPresetId is null
            ? (isClock ? "Create & customize clock design" : "Create & customize weather design")
            : $"Edit \"{_editorName}\"";

        var nameBox = new TextBox { Text = _editorName, PlaceholderText = "Design name (e.g. Midnight Neon)", Width = 240 };
        AutomationProperties.SetName(nameBox, "Design name");
        nameBox.TextChanged += (_, _) => _editorName = nameBox.Text;

        WidgetView preview = isClock
            ? new ClockWidget(ctx, clockDesc, WidgetPresentation.Expanded, _draftClock, sampleForecast)
            : new WeatherWidget(ctx, weatherDesc, WidgetPresentation.Expanded, _draftWeather, sampleForecast);
        preview.IsHitTestVisible = false;
        preview.Refresh();

        var previewStage = new Border
        {
            Height = 180,
            CornerRadius = new CornerRadius(14),
            Background = UiPalette.Hex("#090B14"),
            BorderBrush = _p.StrokeStrong,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14),
            Child = new Viewbox
            {
                Child = preview,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var controls = isClock ? BuildClockEditorControls() : BuildWeatherEditorControls();

        var saveBtn = Ui.Pill(_editingPresetId is null ? "Save new design" : "Save changes", _p, SaveEditor, primary: true, glyph: "\uE74E");
        var applyOnlyBtn = Ui.Pill("Apply now", _p, ApplyDraftLive, glyph: "\uE73E");
        var cancelBtn = Ui.Pill("Close editor", _p, () => { _editorOpen = false; _editingPresetId = null; Build(); });

        var footer = Ui.Row(Ui.S2, saveBtn, applyOnlyBtn, cancelBtn);
        if (_editingPresetId is { } editId)
        {
            footer.Children.Add(Ui.Pill("Delete", _p, () =>
            {
                _editorOpen = false;
                _editingPresetId = null;
                _editOptions(o => o with { CustomPresets = [.. o.CustomPresets.Where(x => x.Id != editId)] });
                Build();
            }, glyph: "\uE74D"));
        }

        var body = Ui.Column(Ui.S3,
            Studio.Setting(_p, "Design name", null, nameBox),
            previewStage,
            controls,
            footer);

        return Studio.Card(_p, heading, body, "\uE70F");
    }

    private StackPanel BuildClockEditorControls()
    {
        void Set(Func<ClockOptions, ClockOptions> f)
        {
            _draftClock = f(_draftClock);
            _editOptions(o => o with { Clock = _draftClock });
            Build();
        }

        var col = Ui.Column(Ui.S2,
            Studio.Setting(_p, "Base clock style", null, Studio.Choice(Studio.EnumOptions<ClockStyle>(), _draftClock.Style, v => Set(x => x with { Style = v }), 180)),
            Studio.Setting(_p, "24-hour time", null, Studio.Toggle(_draftClock.Use24Hour, v => Set(x => x with { Use24Hour = v }))),
            Studio.Setting(_p, "Show seconds", null, Studio.Toggle(_draftClock.ShowSeconds, v => Set(x => x with { ShowSeconds = v }))),
            Studio.Setting(_p, "Show date", null, Studio.Toggle(_draftClock.ShowDate, v => Set(x => x with { ShowDate = v }))),
            Studio.Setting(_p, "AM / PM", null, Studio.Toggle(_draftClock.ShowPeriod, v => Set(x => x with { ShowPeriod = v }))));

        if (_draftClock.Style == ClockStyle.Analog)
        {
            col.Children.Add(Studio.Setting(_p, "Smooth second hand", null, Studio.Toggle(_draftClock.ShowSmoothSeconds, v => Set(x => x with { ShowSmoothSeconds = v }))));
            col.Children.Add(Studio.Setting(_p, "Glass reflection", null, Studio.Toggle(_draftClock.ShowGlassReflection, v => Set(x => x with { ShowGlassReflection = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Dial colour", _p), Studio.Swatches(_p, _draftClock.FaceColorHex, ["#4F249E", "#1D4ED8", "#0F766E", "#9F1239", "#18181B"], v => Set(x => x with { FaceColorHex = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Hands colour", _p), Studio.Swatches(_p, _draftClock.HandColorHex, ["#F8FAFF", "#FDE047", "#38BDF8", "#F472B6", "#34D399"], v => Set(x => x with { HandColorHex = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Markers colour", _p), Studio.Swatches(_p, _draftClock.MarkerColorHex, ["#E8EEFF", "#94A3B8", "#C4B5FD", "#67E8F9", "#FCD34D"], v => Set(x => x with { MarkerColorHex = v }))));
        }
        else if (_draftClock.Style == ClockStyle.Orbital)
        {
            col.Children.Add(Studio.Setting(_p, "Atmospheric glow", null, Studio.Toggle(_draftClock.ShowOrbitalGlow, v => Set(x => x with { ShowOrbitalGlow = v }))));
            col.Children.Add(Studio.Setting(_p, "Stars & particles", null, Studio.Toggle(_draftClock.ShowParticles, v => Set(x => x with { ShowParticles = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Orbital accent", _p), Studio.Swatches(_p, _draftClock.SecondaryAccentHex, Studio.AccentSwatches, v => Set(x => x with { SecondaryAccentHex = v }))));
        }
        else if (_draftClock.Style == ClockStyle.Flip)
        {
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Card background", _p), Studio.Swatches(_p, _draftClock.BackgroundColorHex, ["#14151C", "#1F2430", "#1E1B4B", "#18181B", "#0F172A"], v => Set(x => x with { BackgroundColorHex = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Digit colour", _p), Studio.Swatches(_p, _draftClock.HandColorHex, ["#E6E8F0", "#FFFFFF", "#FCD34D", "#67E8F9", "#F472B6"], v => Set(x => x with { HandColorHex = v }))));
        }
        else if (_draftClock.Style == ClockStyle.Developer)
        {
            col.Children.Add(Studio.Setting(_p, "Terminal palette", null, Studio.Choice(Studio.EnumOptions<DeveloperClockVariant>(), _draftClock.DeveloperVariant, v => Set(x => x with { DeveloperVariant = v }), 170)));
            col.Children.Add(Studio.Setting(_p, "Segmented display", null, Studio.Toggle(_draftClock.SegmentedDigits, v => Set(x => x with { SegmentedDigits = v }))));
            col.Children.Add(Studio.Setting(_p, "System uptime", null, Studio.Toggle(_draftClock.ShowSystemUptime, v => Set(x => x with { ShowSystemUptime = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Terminal background", _p), Studio.Swatches(_p, _draftClock.BackgroundColorHex, ["#111315", "#0A0E14", "#0C1410", "#16120B", "#000000"], v => Set(x => x with { BackgroundColorHex = v }))));
        }
        else if (_draftClock.Style == ClockStyle.Gradient)
        {
            col.Children.Add(Studio.Setting(_p, "Animate gradient", null, Studio.Toggle(_draftClock.AnimateGradient, v => Set(x => x with { AnimateGradient = v }))));
            col.Children.Add(Ui.Column(Ui.S1, Ui.Label("Secondary colour", _p), Studio.Swatches(_p, _draftClock.SecondaryAccentHex, Studio.AccentSwatches, v => Set(x => x with { SecondaryAccentHex = v }))));
        }
        else if (_draftClock.Style == ClockStyle.Celestial)
        {
            col.Children.Add(Studio.Setting(_p, "Daylight-aware sky", null, Studio.Toggle(_draftClock.DaylightAware, v => Set(x => x with { DaylightAware = v }))));
        }
        else if (_draftClock.Style == ClockStyle.Weather)
        {
            col.Children.Add(Studio.Setting(_p, "Arrangement", null, Studio.Choice(Studio.EnumOptions<ClockWeatherOrder>(), _draftClock.CombinedOrder, v => Set(x => x with { CombinedOrder = v }), 160)));
            col.Children.Add(Studio.Setting(_p, "Show clock", null, Studio.Toggle(_draftClock.CombinedShowClock, v => Set(x => x with { CombinedShowClock = v }))));
            col.Children.Add(Studio.Setting(_p, "Show weather", null, Studio.Toggle(_draftClock.CombinedShowWeather, v => Set(x => x with { CombinedShowWeather = v }))));
            col.Children.Add(Studio.Setting(_p, "Show high / low", null, Studio.Toggle(_draftClock.CombinedShowHighLow, v => Set(x => x with { CombinedShowHighLow = v }))));
        }
        return col;
    }

    private StackPanel BuildWeatherEditorControls()
    {
        void Set(Func<WeatherOptions, WeatherOptions> f)
        {
            _draftWeather = f(_draftWeather);
            _editOptions(o => o with { Weather = _draftWeather });
            Build();
        }

        return Ui.Column(Ui.S2,
            Studio.Setting(_p, "Illustration style", null, Studio.Choice(Studio.EnumOptions<WeatherIllustrationStyle>(), _draftWeather.Style, v => Set(x => x with { Style = v }), 170)),
            Studio.Setting(_p, "Illustration placement", null, Studio.Choice(Studio.EnumOptions<WeatherIllustrationPlacement>(), _draftWeather.Placement, v => Set(x => x with { Placement = v }), 170)),
            Studio.Setting(_p, "Illustration scale", null, Studio.Range(0.6, 1.5, _draftWeather.IllustrationScale, 0.05, v => Set(x => x with { IllustrationScale = v }), 150)),
            Studio.Setting(_p, "Animate illustrations", null, Studio.Toggle(_draftWeather.Animated, v => Set(x => x with { Animated = v }))),
            Studio.Setting(_p, "Animation speed", null, Studio.Range(0.3, 2.0, _draftWeather.AnimationSpeed, 0.1, v => Set(x => x with { AnimationSpeed = v }), 150)),
            Studio.Setting(_p, "Atmospheric background", null, Studio.Toggle(_draftWeather.ShowBackground, v => Set(x => x with { ShowBackground = v }))),
            Studio.Setting(_p, "Show city", null, Studio.Toggle(_draftWeather.ShowLocation, v => Set(x => x with { ShowLocation = v }))),
            Studio.Setting(_p, "Show condition", null, Studio.Toggle(_draftWeather.ShowCondition, v => Set(x => x with { ShowCondition = v }))),
            Studio.Setting(_p, "Show high / low", null, Studio.Toggle(_draftWeather.ShowHighLow, v => Set(x => x with { ShowHighLow = v }))),
            Studio.Setting(_p, "Detailed metrics", null, Studio.Toggle(_draftWeather.ShowDetails, v => Set(x => x with { ShowDetails = v }))),
            Studio.Setting(_p, "Fahrenheit", null, Studio.Toggle(_draftWeather.Fahrenheit, v => Set(x => x with { Fahrenheit = v }))));
    }

    private void OpenNewClockEditor(ClockOptions current) =>
        OpenClockEditor(null, $"My {current.Style} clock", current);

    private void OpenNewWeatherEditor(WeatherOptions current) =>
        OpenWeatherEditor(null, $"My {current.Style} weather", current);

    private void OpenClockEditor(string? presetId, string name, ClockOptions seed)
    {
        _editorOpen = true;
        _editorWidgetId = WidgetCatalog.Clock;
        _editingPresetId = presetId;
        _editorName = name;
        _draftClock = seed;
        _selectWidget(WidgetCatalog.Clock);
        Build();
    }

    private void OpenWeatherEditor(string? presetId, string name, WeatherOptions seed)
    {
        _editorOpen = true;
        _editorWidgetId = WidgetCatalog.Weather;
        _editingPresetId = presetId;
        _editorName = name;
        _draftWeather = seed;
        _selectWidget(WidgetCatalog.Weather);
        Build();
    }

    private void ApplyDraftLive()
    {
        if (_editorWidgetId == WidgetCatalog.Clock)
        {
            _editOptions(o => o with { Clock = _draftClock });
        }
        else
        {
            _editOptions(o => o with { Weather = _draftWeather });
        }
    }

    private void SaveEditor()
    {
        var isClock = _editorWidgetId == WidgetCatalog.Clock;
        var name = string.IsNullOrWhiteSpace(_editorName)
            ? (isClock ? $"My {_draftClock.Style} clock" : $"My {_draftWeather.Style} weather")
            : _editorName.Trim();

        var id = _editingPresetId ?? ("preset-" + Guid.NewGuid().ToString("N")[..8]);
        var updated = new DesignPreset(id, name, _editorWidgetId, isClock ? _draftClock : null, isClock ? null : _draftWeather);

        _editOptions(o =>
        {
            var list = o.CustomPresets.ToList();
            var idx = list.FindIndex(x => x.Id == id);
            if (idx >= 0) list[idx] = updated;
            else list.Insert(0, updated);
            return o with
            {
                Clock = isClock ? _draftClock : o.Clock,
                Weather = isClock ? o.Weather : _draftWeather,
                CustomPresets = list,
            };
        });

        _editorOpen = false;
        _editingPresetId = null;
        Build();
    }

    private void DuplicateClock(string name, ClockOptions seed)
    {
        var copy = new DesignPreset("preset-" + Guid.NewGuid().ToString("N")[..8], name + " copy", WidgetCatalog.Clock, Clock: seed);
        _editOptions(o => o with { CustomPresets = [copy, .. o.CustomPresets] });
        Build();
    }

    private void DuplicateWeather(string name, WeatherOptions seed)
    {
        var copy = new DesignPreset("preset-" + Guid.NewGuid().ToString("N")[..8], name + " copy", WidgetCatalog.Weather, Weather: seed);
        _editOptions(o => o with { CustomPresets = [copy, .. o.CustomPresets] });
        Build();
    }

    private void HideBuiltIn(string key)
    {
        _editOptions(o => o with
        {
            HiddenGalleryDesigns = [.. o.HiddenGalleryDesigns.Append(key).Distinct(StringComparer.OrdinalIgnoreCase)],
        });
        Build();
    }
}
