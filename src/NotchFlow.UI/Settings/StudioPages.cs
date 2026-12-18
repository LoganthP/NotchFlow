using TriggerAction = NotchFlow.Core.Widgets.TriggerAction;
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Widgets;

namespace NotchFlow.UI.Settings;

/// <summary>Code-built Studio pages. Every value shown comes from live services or the saved settings.</summary>
public sealed class StudioPages(AppServices s, Func<UiPalette> palette, DispatcherQueue dispatcher, Action<string> navigate, SettingsViewModel vm, Action rebuild)
{
    private UiPalette P => palette();

    private NotchFlowSettings S => s.Settings.Current;

    private void Update(Func<NotchFlowSettings, NotchFlowSettings> f) => s.Settings.Update(f);

    // ---- Overview ----------------------------------------------------------------------------------------------

    /// <summary>Overview dashboard. Returns the page and a disposable that stops its live sampling.</summary>
    public (UIElement Page, IDisposable Live) Overview()
    {
        var p = P;
        var cpu = Ui.Metric("—", p, 30);
        var mem = Ui.Metric("—", p, 30);
        var net = Ui.Text("—", 13, p.TextSecondary, tabular: true);
        var memSub = Ui.Text("", 12, p.TextSecondary, tabular: true);
        var cpuChart = new TimeSeriesChart { Height = 76, Thickness = 2.0, FillOpacity = 0.24, ShowGrid = true, Filled = true, FitAvailableSamples = true, ValueScale = ScaleKind.Percent, Window = TimeSpan.FromSeconds(60) };
        cpuChart.SetColor(UiPalette.Hex("#A78BFA"), null);
        var memChart = new TimeSeriesChart { Height = 76, Thickness = 2.0, FillOpacity = 0.24, ShowGrid = true, Filled = true, FitAvailableSamples = true, ValueScale = ScaleKind.Percent, Window = TimeSpan.FromSeconds(60) };
        memChart.SetColor(UiPalette.Hex("#34D399"), null);
        var chartWindow = Ui.Caption("Collecting samples…", p);
        var systemCard = Studio.Card(p, "System right now", Ui.Column(Ui.S3,
            Halves(Ui.Column(4, Ui.Caption("CPU", p), cpu, cpuChart), Ui.Column(4, Ui.Caption("Memory", p), mem, memChart)),
            Ui.Grid2(memSub, chartWindow), net), "\uE950", Ui.Pill("Monitoring", p, () => navigate("Monitoring")));

        var media = Ui.Column(Ui.S1);
        var mediaCard = Studio.Card(p, "Now playing", media, "\uE8D6");

        var island = Ui.Column(Ui.S2);
        var islandCard = Studio.Card(p, "Island", island, "\uE7F4");

        var modules = Ui.Column(Ui.S2);
        var modulesCard = Studio.Card(p, "Modules and integrations", modules, "\uE71D", Ui.Pill("Manage", p, () => navigate("Integrations")));

        var activities = Ui.Column(Ui.S2);
        var activitiesCard = Studio.Card(p, "Current activities", activities, "\uE7C3");

        var quick = Ui.Column(Ui.S3,
            Studio.Wrap(8, 8,
                Ui.Pill("Widget Studio", p, () => navigate("WidgetStudio"), primary: true, glyph: "\uE70F"),
                Ui.Pill("Design Gallery", p, () => navigate("DesignGallery"), glyph: "\uE790"),
                Ui.Pill("Glass Materials", p, () => navigate("Appearance"), glyph: "\uE771"),
                Ui.Pill("Open workspace on island", p, () => s.Coordinator.OpenWorkspace(), glyph: "\uF0E2"),
                Ui.Pill(S.Appearance.FocusGaming.Enabled ? "Focus HUD: On" : "Focus / Gaming HUD", p,
                    () => Update(x => x with { Appearance = x.Appearance with { FocusGaming = x.Appearance.FocusGaming with { Enabled = !x.Appearance.FocusGaming.Enabled } } }),
                    primary: S.Appearance.FocusGaming.Enabled, glyph: "\uE7FC")),
            Ui.Caption("Theme", p),
            Studio.Wrap(8, 8, [.. ThemeCatalog.Gallery.Take(5).Select(t => (UIElement)ThemeDot(t.Kind, t.Name))]));
        var quickCard = Studio.Card(p, "Quick customize", quick, "\uE771");

        void Refresh()
        {
            var sys = s.Live.System.Latest;
            if (sys is not null)
            {
                cpu.Text = MetricFormat.Percent(sys.Cpu.TotalPercent);
                mem.Text = MetricFormat.Percent(sys.Memory.Percent);
                memSub.Text = $"{MetricFormat.Bytes(sys.Memory.UsedBytes)} of {MetricFormat.Bytes(sys.Memory.TotalBytes)} in use · {sys.ProcessCount?.ToString(CultureInfo.CurrentCulture) ?? "—"} processes";
                net.Text = sys.Network.Connected
                    ? $"Network {sys.Network.InterfaceName}: ↓ {MetricFormat.Rate(sys.Network.DownBytesPerSecond, S.Widgets.Monitoring.NetworkUnit)}  ↑ {MetricFormat.Rate(sys.Network.UpBytesPerSecond, S.Widgets.Monitoring.NetworkUnit)}"
                    : "Network: offline";
                cpuChart.SetData(s.Live.Cpu.Snapshot(), null);
                memChart.SetData(s.Live.Memory.Snapshot(), null);
                chartWindow.Text = $"Last {Math.Round(cpuChart.DisplayedSeconds):0} s";
            }
            else
            {
                cpu.Text = mem.Text = "—";
                chartWindow.Text = "Collecting samples…";
                memSub.Text = s.Live.System.Health == SourceHealth.Unavailable ? "Monitoring unavailable: " + s.Live.System.LastError : "Collecting…";
            }

            media.Children.Clear();
            if (s.Media?.CurrentSession is { Title.Length: > 0 } m)
            {
                media.Children.Add(Ui.Text(m.Title, 15.5, p.Text, FontWeights.SemiBold, wrap: true, maxLines: 2));
                if (m.Artist is { } artist) media.Children.Add(Ui.Text(artist, 13, p.Text, wrap: true, maxLines: 1));
                if (m.Album is { } album) media.Children.Add(Ui.Text(album, 11.5, p.TextSecondary, wrap: true, maxLines: 1));
                media.Children.Add(Ui.Caption($"{m.SourceAppName} · {Studio.Humanize(m.Status.ToString())}", p));
            }
            else
            {
                media.Children.Add(Ui.Caption(s.Media is null ? "Windows media controls are unavailable." : "Nothing is playing.", p));
            }

            if (!island.Children.OfType<ComboBox>().Any(box => box.IsDropDownOpen))
            {
            island.Children.Clear();
            var layout = s.Coordinator.Layout;
            island.Children.Add(Ui.Status(s.Commands.IsIslandHidden ? "Hidden" : s.Commands.IsPaused ? "Paused" : "Visible · " + Studio.Humanize(layout.State.ToString()),
                s.Commands.IsIslandHidden || s.Commands.IsPaused ? p.Warning : p.Success, p));
            island.Children.Add(Ui.Caption("Workspace profile", p));
            island.Children.Add(Studio.Choice([.. S.Workspace.Profiles.Where(x => !x.Hidden).OrderByDescending(x => x.Favorite).Select(x => (x.Id, x.Name))], S.Workspace.ActiveProfileId,
                id => Update(x => x with { Workspace = x.Workspace with { ActiveProfileId = id } }), 200));
            var compact = string.Join(", ", S.Workspace.Active.CompactWidgets.Select(id => WidgetCatalog.Find(id)?.Name).OfType<string>().Take(S.Workspace.Active.MaxCompactIndicators));
            island.Children.Add(Ui.Text("Compact indicators: " + (compact.Length == 0 ? "none" : compact), 12, p.TextSecondary, wrap: true, maxLines: 2));
            island.Children.Add(Ui.Row(Ui.S2, Ui.Pill(s.Commands.IsIslandHidden ? "Show island" : "Hide island", p, s.Commands.ToggleIsland),
                Ui.Pill(s.Commands.IsPaused ? "Resume" : "Pause", p, s.Commands.TogglePause)));

            }

            modules.Children.Clear();
            var modItems = new List<UIElement>();
            foreach (var st in s.Modules.States)
            {
                var (word, brush) = st.Status switch
                {
                    ModuleStatus.Running => ("Running", p.Success),
                    ModuleStatus.Starting => ("Starting", p.Warning),
                    ModuleStatus.Stopped => ("Off", p.TextSecondary),
                    ModuleStatus.Faulted => ("Error", p.Error),
                    _ => ("Unavailable", p.Warning),
                };
                modItems.Add(Ui.Grid2(Ui.Text(st.Manifest.Name, 13, p.Text), Ui.Status(word, brush, p)));
            }
            var docker = s.Live.Docker.Latest;
            if (docker is not null)
            {
                modItems.Add(Ui.Grid2(Ui.Text("Docker Engine", 13, p.Text),
                    docker.EngineAvailable ? Ui.Status($"{docker.Running} running", p.Success, p) : Ui.Status("Not reachable", p.Warning, p)));
            }
            modules.Children.Add(Studio.BalancedGrid(190, [3, 2, 1], spanLastWhenOrphan: false, [.. modItems]));

            activities.Children.Clear();
            var all = s.Scheduler.Current.All;
            foreach (var a in all.Take(6))
            {
                activities.Children.Add(Ui.Grid2(Ui.Row(Ui.S2, Ui.Icon(a.IconGlyph ?? "\uE7C3", 13, p.Accent), Ui.Text(a.Title, 13, p.Text)),
                    Ui.Text(Studio.Humanize(a.Priority.ToString()), 11, p.TextSecondary)));
            }
            if (all.Count == 0)
            {
                activities.Children.Add(Ui.Caption("No live activities. The island shows the clock.", p));
            }
        }

        var timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1.5);
        timer.Tick += (_, _) => UiGuard.Run(Refresh, "overview");
        timer.Start();
        var demand = s.Live.System.Request(SamplingDemand.Visible);
        var dockerDemand = s.Live.Docker.Request(SamplingDemand.Background);
        Refresh();

        // Balanced dashboard composition: keep Island + Quick customize on row 0, System right now + Now playing visible above the fold.
        var page = Ui.Column(Ui.S3,
            Studio.PageHeader("Overview", "Your island, workspace and system at a glance. Everything here is live.", p),
            Studio.BalancedGrid(260, [2, 1], spanLastWhenOrphan: false, islandCard, quickCard),
            Studio.BalancedGrid(260, [2, 1], spanLastWhenOrphan: false, systemCard, mediaCard),
            Studio.BalancedGrid(260, [2, 1], spanLastWhenOrphan: false, modulesCard, activitiesCard));
        return (page, new Disposer(() => { timer.Stop(); demand.Dispose(); dockerDemand.Dispose(); }));
    }

    /// <summary>Two equal columns (unlike Grid2, whose second column sizes to content).</summary>
    private static Grid Halves(FrameworkElement left, FrameworkElement right)
    {
        var g = new Grid { ColumnSpacing = Ui.S5 };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    private Button ThemeDot(ThemeKind kind, string name)
    {
        var t = ThemeCatalog.Preview(kind);
        var b = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Background = UiPalette.B(t.Surface),
            BorderBrush = S.Appearance.Theme == kind ? P.Text : UiPalette.B(t.Accent),
            BorderThickness = new Thickness(S.Appearance.Theme == kind ? 3 : 2),
            Content = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = UiPalette.B(t.Accent) },
        };
        AutomationProperties.SetName(b, "Apply theme " + name);
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => Update(x => x with { Appearance = x.Appearance with { Theme = kind } });
        return b;
    }

    // ---- Appearance --------------------------------------------------------------------------------------------

    public UIElement Appearance(Func<string, Task<string?>> pickSave, Func<Task<string?>> pickOpen)
    {
        var p = P;
        var a = S.Appearance;
        var cards = ThemeCatalog.Gallery.Select(t => (UIElement)Studio.PresetCard(p, ThemeSwatch(t.Kind), t.Name, t.Tagline, a.Theme == t.Kind,
            () => Update(x => x with { Appearance = x.Appearance with { Theme = t.Kind } }), 196));
        var gallery = Studio.Flow(208, 196, cards);

        var actions = Ui.Row(Ui.S2,
            Ui.Pill("Duplicate as custom", p, DuplicateTheme, glyph: "\uE8C8"),
            Ui.Pill("Export theme", p, async () => { if (await pickSave("notchflow-theme") is { } path) await vm.ExportThemeAsync(path); }, glyph: "\uEDE1"),
            Ui.Pill("Import theme", p, async () => { if (await pickOpen() is { } path) await vm.ImportThemeAsync(path); }, glyph: "\uE8B5"));

        var custom = a.Theme == ThemeKind.Custom
            ? Studio.Card(p, "Custom theme", Ui.Column(Ui.S3,
                Ui.Column(Ui.S1, Ui.Label("Island background", p), Studio.Swatches(p, a.BackgroundHex, ["#000000", "#0B0D12", "#11141C", "#191D29", "#1E293B", "#F4F5FA"], v => Update(x => x with { Appearance = x.Appearance with { BackgroundHex = v ?? "#000000" } }), allowDefault: false)),
                Ui.Column(Ui.S1, Ui.Label("Accent", p), Studio.Swatches(p, a.AccentHex, Studio.AccentSwatches, v => Update(x => x with { Appearance = x.Appearance with { AccentHex = v ?? "#A78BFA" } }), allowDefault: false)),
                Studio.Setting(p, "Surface opacity", null, Studio.Range(0.4, 1, a.SurfaceOpacity, 0.05, v => Update(x => x with { Appearance = x.Appearance with { SurfaceOpacity = v } }))),
                Ui.Caption("Text colour is chosen automatically for contrast.", p)), "\uE790")
            : (UIElement)new Border();

        var shapes = Enum.GetValues<NotchShape>();
        var compactShapes = Studio.Flow(136, 114, shapes.Select(sh => (UIElement)Studio.PresetCard(p, ShapeSwatch(sh, compact: true), Studio.Humanize(sh.ToString()), null,
            a.CompactShape == sh, () => Update(x => x with { Appearance = x.Appearance with { CompactShape = sh } }), 126)));
        var expandedShapes = Studio.Flow(136, 114, shapes.Select(sh => (UIElement)Studio.PresetCard(p, ShapeSwatch(sh, compact: false), Studio.Humanize(sh.ToString()), null,
            a.ExpandedShape == sh, () => Update(x => x with { Appearance = x.Appearance with { ExpandedShape = sh } }), 126)));

        var themeExpander = new Expander
        {
            Header = Ui.Text($"Colour accent themes ({ThemeCatalog.Resolve(a, false).Name})", 14, p.Text, FontWeights.SemiBold),
            Content = Ui.Column(Ui.S3, gallery, custom),
            IsExpanded = a.Theme == ThemeKind.Custom,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };

        return Ui.Column(Ui.S4,
            Studio.PageHeader("Materials & Appearance", "Configure the liquid-glass material surface, notch silhouette, Focus / Gaming HUD, and colour theme.", p, actions),
            new MaterialGallery(s, p),
            Studio.Card(p, "Notch silhouette", Ui.Column(Ui.S3,
                Ui.Caption("Compact & active surface", p), compactShapes,
                Ui.Caption("Expanded & unified workspace surface", p), expandedShapes,
                Ui.Caption("Top attached notch sits flush against the top display edge with sculpted concave bezel flares.", p)), "\uE7F4"),
            Studio.Card(p, null, themeExpander),
            Studio.Card(p, "Album artwork colour", Studio.Setting(p, "Tint glass & accents from album artwork", "Blends a contrast-checked hue from the playing cover into the glass surface and timeline.",
                Studio.Toggle(a.UseArtworkAccent, v => Update(x => x with { Appearance = x.Appearance with { UseArtworkAccent = v } }))), "\uE8D6"));
    }

    private void DuplicateTheme()
    {
        var t = ThemeCatalog.Resolve(S.Appearance, false);
        Update(x => x with
        {
            Appearance = x.Appearance with { Theme = ThemeKind.Custom, BackgroundHex = Hex(t.Surface), AccentHex = Hex(t.Accent), SurfaceOpacity = t.SurfaceOpacity },
        });
        static string Hex(ColorToken c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    /// <summary>A genuine mini rendering of a theme: desktop, notch with text, a metric card and the accent palette.</summary>
    private static Grid ThemeSwatch(ThemeKind kind)
    {
        var t = ThemeCatalog.Preview(kind);
        var tp = new UiPalette(t);
        var g = new Grid { Height = 112, CornerRadius = new CornerRadius(10), Background = tp.IsLight ? UiPalette.Hex("#DDE6F5") : UiPalette.Hex("#141826") };
        var notch = new Border
        {
            Width = 120,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = UiPalette.B(t.Surface),
            BorderBrush = UiPalette.B(t.Stroke),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 0, 0),
            Child = Ui.Row(5, Ui.Icon("\uE768", 10, tp.Accent), Ui.Text("Now playing", 10, tp.Text, FontWeights.SemiBold)),
        };
        ((StackPanel)notch.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((StackPanel)notch.Child).VerticalAlignment = VerticalAlignment.Center;
        var card = new Border
        {
            Width = 82,
            Height = 46,
            CornerRadius = new CornerRadius(8),
            Background = UiPalette.B(t.Surface),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10),
            Padding = new Thickness(7),
            Child = Ui.Column(1, Ui.Text("CPU", 9, tp.TextSecondary), Ui.Text("32%", 15, tp.Text, FontWeights.SemiBold, tabular: true)),
        };
        var dots = Ui.Row(3,
            new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = tp.Accent },
            new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = tp.Secondary },
            new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = tp.Success });
        dots.HorizontalAlignment = HorizontalAlignment.Right;
        dots.VerticalAlignment = VerticalAlignment.Bottom;
        dots.Margin = new Thickness(10);
        g.Children.Add(notch);
        g.Children.Add(card);
        g.Children.Add(dots);
        return g;
    }

    private Grid ShapeSwatch(NotchShape shape, bool compact)
    {
        var p = P;
        var h = compact ? 22.0 : 48.0;
        var radius = compact ? NotchGeometry.Radius(shape, h, S.Appearance.CornerRadius) : NotchGeometry.ExpandedRadius(shape, h, S.Appearance.ExpandedCornerRadius * 0.5);
        var cr = Visuals.GlassMaterialRenderer.ResolveCornerRadius(shape, radius);
        var isGlass = shape is NotchShape.FloatingGlass or NotchShape.GlassStrip or NotchShape.TopAttachedNotch;
        var b = new Border
        {
            Width = compact ? 88 : 94,
            Height = h,
            CornerRadius = cr,
            Background = isGlass ? new SolidColorBrush(global::Windows.UI.Color.FromArgb(148, 36, 44, 68)) : p.Background,
            BorderBrush = p.StrokeStrong,
            BorderThickness = new Thickness(1),
            VerticalAlignment = shape == NotchShape.TopAttachedNotch ? VerticalAlignment.Top : VerticalAlignment.Center,
        };
        if (shape == NotchShape.SegmentedCluster && compact)
        {
            b.Child = Ui.Row(4, new Border { Width = 26, Height = 12, CornerRadius = new CornerRadius(6), Background = p.Interactive }, new Border { Width = 18, Height = 12, CornerRadius = new CornerRadius(6), Background = p.Interactive });
            ((StackPanel)b.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((StackPanel)b.Child).VerticalAlignment = VerticalAlignment.Center;
        }
        else if (shape == NotchShape.DeveloperStrip)
        {
            var t = Ui.Text("$ main ✓", 9, p.Text);
            t.FontFamily = new FontFamily(Ui.MonoFont);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
        }
        return new Grid { Height = 56, Children = { b } };
    }

    // ---- Motion ------------------------------------------------------------------------------------------------

    public UIElement Motion()
    {
        var p = P;
        var current = S.Motion.Preset;
        (MotionPresetKind Kind, string Caption)[] presets =
        [
            (MotionPresetKind.Fluid, "Balanced springs. The default."),
            (MotionPresetKind.Snappy, "Quick and precise."),
            (MotionPresetKind.Silky, "Slower, softer settling."),
            (MotionPresetKind.Elastic, "A little more bounce."),
            (MotionPresetKind.Minimal, "Short fades, little movement."),
            (MotionPresetKind.Reduced, "No movement; instant changes."),
        ];
        var cards = presets.Select(x =>
        {
            var card = Studio.PresetCard(p, MotionGlyph(x.Kind), Studio.Humanize(x.Kind.ToString()), x.Caption, current == x.Kind,
                () => Update(s2 => s2 with { Motion = s2.Motion with { Preset = x.Kind } }), double.NaN);
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            return (UIElement)card;
        }).ToArray();
        return Ui.Column(Ui.S4,
            Studio.PageHeader("Motion", "How the island moves. Try a preset, then watch the simulated island on the right. Windows' reduce-motion setting is respected.", p),
            Studio.BalancedGrid(155, [6, 3, 2, 1], spanLastWhenOrphan: false, cards));
    }

    private Grid MotionGlyph(MotionPresetKind k)
    {
        var p = P;
        var line = new Microsoft.UI.Xaml.Shapes.Polyline { Stroke = p.Accent, StrokeThickness = 2, Width = 140, Height = 48 };
        for (var i = 0; i <= 40; i++)
        {
            var t = i / 40.0;
            var y = k switch
            {
                MotionPresetKind.Elastic => 1 - (Math.Exp(-5 * t) * Math.Cos(12 * t)),
                MotionPresetKind.Snappy => 1 - Math.Exp(-9 * t),
                MotionPresetKind.Silky => 1 - Math.Exp(-3 * t),
                MotionPresetKind.Minimal => Math.Min(1, t * 2.5),
                MotionPresetKind.Reduced => t > 0.02 ? 1 : 0,
                _ => 1 - (Math.Exp(-6 * t) * Math.Cos(4 * t)),
            };
            line.Points.Add(new global::Windows.Foundation.Point(t * 140, 44 - (Math.Clamp(y, -0.2, 1.3) * 34)));
        }
        return new Grid { Height = 56, Children = { line } };
    }

    // ---- Workspaces --------------------------------------------------------------------------------------------

    public UIElement Workspaces(XamlRoot? root)
    {
        var p = P;
        var w = S.Workspace;
        void Modify(string id, Func<WorkspaceProfile, WorkspaceProfile> change) =>
            Update(x => x with { Workspace = x.Workspace with { Profiles = [.. x.Workspace.Profiles.Select(q => q.Id == id ? change(q) : q)] } });
        void Move(string id, int delta) => Update(x =>
        {
            var list = x.Workspace.Profiles.ToList();
            var index = list.FindIndex(q => q.Id == id);
            if (index < 0 || index + delta < 0 || index + delta >= list.Count) return x;
            (list[index], list[index + delta]) = (list[index + delta], list[index]);
            return x with { Workspace = x.Workspace with { Profiles = list } };
        });
        var cards = w.Profiles.Where(q => !q.Hidden).Select(pr =>
        {
            var active = pr.Id == w.ActiveProfileId;
            var widgets = string.Join(", ", pr.WorkspaceWidgets.Select(id => WidgetCatalog.Find(id)?.Name).OfType<string>().Take(6));
            var name = new TextBox { Text = pr.Name, IsEnabled = !pr.BuiltIn, FontSize = 13, MaxLength = 40 };
            AutomationProperties.SetName(name, "Profile name");
            Studio.OnCommit(name, t => Rename(pr.Id, t));
            var buttons = Ui.Row(Ui.S2,
                active ? Ui.Status("Active", p.Success, p) : Ui.Pill("Activate", p, () => Update(x => x with { Workspace = x.Workspace with { ActiveProfileId = pr.Id } }), primary: true),
                Ui.Pill("Duplicate", p, () => _ = CreateAsync(root, pr), glyph: "\uE8C8"));
            var tools = Ui.Row(4,
                Ui.IconButton(pr.Favorite ? "\uE735" : "\uE734", pr.Favorite ? "Remove favorite" : "Favorite", p,
                    () => Modify(pr.Id, q => q with { Favorite = !q.Favorite }), 28, 13),
                Ui.IconButton("\uE74A", "Move earlier", p, () => Move(pr.Id, -1), 28, 12),
                Ui.IconButton("\uE74B", "Move later", p, () => Move(pr.Id, 1), 28, 12),
                Ui.IconButton("\uE70F", "Edit in Widget Studio", p, () =>
                {
                    Update(x => x with { Workspace = x.Workspace with { ActiveProfileId = pr.Id } });
                    navigate("WidgetStudio");
                }, 28, 12),
                Ui.IconButton("\uE80F", w.DefaultProfileId == pr.Id ? "Resume last workspace on startup" : "Set as startup default", p,
                    () => Update(x => x with { Workspace = x.Workspace with { DefaultProfileId = w.DefaultProfileId == pr.Id ? null : pr.Id } }), 28, 12));
            if (pr.BuiltIn && !active)
                tools.Children.Add(Ui.IconButton("\uED1A", "Hide preset", p, () => Modify(pr.Id, q => q with { Hidden = true }), 28, 12));
            if (!pr.BuiltIn)
            {
                tools.Children.Add(Ui.IconButton("\uE74D", "Delete profile " + pr.Name, p, () => _ = DeleteAsync(pr, root), 30, 12));
            }
            var body = Ui.Column(Ui.S2,
                Ui.Row(8, Ui.Icon(pr.Glyph, 15, p.Accent), pr.BuiltIn ? Ui.Text(pr.Name, 15, p.Text, FontWeights.SemiBold) : name),
                Ui.Text((pr.BuiltIn ? "Preset" : "Custom") + (pr.Favorite ? " · Favorite" : "") + (pr.Id == w.DefaultProfileId ? " · Startup default" : ""), 11, p.TextSecondary),
                pr.BuiltIn ? new Border() : Description(pr, t => Modify(pr.Id, q => q with { Description = t })),
                Ui.Text(widgets.Length == 0 ? "No widgets yet" : widgets, 12, p.TextSecondary, wrap: true, maxLines: 2),
                buttons, tools);
            var card = Studio.Card(p, null, body);
            if (active)
            {
                card.BorderBrush = p.Accent;
                card.BorderThickness = new Thickness(2);
            }
            return ((UIElement)card, 1);
        }).ToArray();

        var current = w.Active;
        var overrides = new Expander { Header = $"Customize {current.Name}", HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var icons = new List<(string, string)> { ("\uE80F", "Home"), ("\uE8D6", "Music"), ("\uE943", "Code"), ("\uE823", "Clock"), ("\uE735", "Star") };
        overrides.Content = Ui.Column(Ui.S3,
            Studio.Setting(p, "Idle widget", "Falls back to the clock if unavailable.", Studio.Choice(WidgetCatalog.All
                .Where(d => d.Supports(WidgetPresentation.Compact) && d.Id != WidgetCatalog.Media).Select(d => (d.Id, d.Name)).ToList(), current.IdleWidget,
                v => Modify(current.Id, q => q with { IdleWidget = v }))),
            Studio.Setting(p, "Icon", null, Studio.Choice(icons, current.Glyph, v => Modify(current.Id, q => q with { Glyph = v }))),
            Studio.Setting(p, "Theme", null, Studio.Choice([((ThemeKind?)null, "Global"), .. Enum.GetValues<ThemeKind>().Select(t => ((ThemeKind?)t, t.ToString()))],
                current.Theme, v => Modify(current.Id, q => q with { Theme = v }))),
            Studio.Setting(p, "Motion", null, Studio.Choice([((MotionPresetKind?)null, "Global"), .. Enum.GetValues<MotionPresetKind>().Select(t => ((MotionPresetKind?)t, t.ToString()))],
                current.Motion, v => Modify(current.Id, q => q with { Motion = v }))),
            Studio.Setting(p, "Display", null, Studio.Choice([((MonitorSelection?)null, "Global"), (MonitorSelection.Primary, "Primary"), (MonitorSelection.CursorActive, "Under cursor")],
                current.Monitor, v => Modify(current.Id, q => q with { Monitor = v }))),
            Ui.Caption("Island accent", p),
            Studio.Swatches(p, current.Accent, Studio.AccentSwatches, v => Modify(current.Id, q => q with { Accent = v })));
        var rules = Ui.Column(Ui.S2);
        foreach (var (rule, i) in w.SwitchRules.Select((r, i) => (r, i)))
        {
            var label = $"{w.Profiles.FirstOrDefault(x => x.Id == rule.ProfileId)?.Name ?? rule.ProfileId} when "
                + string.Join(" and ", new[] { rule.WhenAppRunning is { } app ? $"{app} is open" : null, rule.From is { } f && rule.To is { } t ? $"between {f:HH\\:mm} and {t:HH\\:mm}" : null }.OfType<string>());
            var idx = i;
            rules.Children.Add(Ui.Grid2(Ui.Text(label, 13, p.Text), Ui.IconButton("\uE711", "Remove rule", p, () => Update(x => x with { Workspace = x.Workspace with { SwitchRules = [.. x.Workspace.SwitchRules.Where((_, j) => j != idx)] } }), 28, 11)));
        }
        var ruleProfile = Studio.Choice([.. w.Profiles.Select(x => (x.Id, x.Name))], w.Profiles[0].Id, _ => { }, 170);
        var ruleApp = new TextBox { PlaceholderText = "App name, e.g. Visual Studio Code", Width = 220 };
        var ruleFrom = new TimePicker { ClockIdentifier = "24HourClock", SelectedTime = null };
        var ruleTo = new TimePicker { ClockIdentifier = "24HourClock", SelectedTime = null };
        var add = Ui.Pill("Add rule", p, () =>
        {
            if (ruleProfile.SelectedItem is not ComboBoxItem { Tag: string pid })
            {
                return;
            }
            var app = string.IsNullOrWhiteSpace(ruleApp.Text) ? null : ruleApp.Text.Trim();
            TimeOnly? from = ruleFrom.SelectedTime is { } a ? TimeOnly.FromTimeSpan(a) : null;
            TimeOnly? to = ruleTo.SelectedTime is { } b ? TimeOnly.FromTimeSpan(b) : null;
            if (app is null && (from is null || to is null))
            {
                return; // a rule needs an app or a complete time window
            }
            Update(x => x with { Workspace = x.Workspace with { SwitchRules = [.. x.Workspace.SwitchRules, new ProfileSwitchRule { ProfileId = pid, WhenAppRunning = app, From = from, To = to }] } });
        }, glyph: "\uE710");

        var auto = Studio.Card(p, "Automatic switching", Ui.Column(Ui.S3,
            Studio.Setting(p, "Switch profiles automatically", "Off by default. Checked every few seconds, locally. A manual choice stays until a different rule starts to apply.",
                Studio.Toggle(w.AutoSwitch, v => Update(x => x with { Workspace = x.Workspace with { AutoSwitch = v } }))),
            rules.Children.Count == 0 ? Ui.Caption("No rules yet.", p) : rules,
            Ui.Caption("New rule: profile, and an app and/or a time window", p),
            Studio.Bento(235, (ruleProfile, 1), (ruleApp, 1)),
            Studio.Setting(p, "From", null, ruleFrom), Studio.Setting(p, "To", null, ruleTo), add), "\uE895");

        var limits = Studio.Card(p, "Workspace size and focus", Ui.Column(Ui.S3,
            Studio.Setting(p, "Maximum width", "The workspace sizes to its content up to this limit, and always stays on screen.", Studio.Stepper(420, 1400, w.MaxWidth, 20, v => Update(x => x with { Workspace = x.Workspace with { MaxWidth = v } }))),
            Studio.Setting(p, "Maximum height", null, Studio.Stepper(240, 1000, w.MaxHeight, 20, v => Update(x => x with { Workspace = x.Workspace with { MaxHeight = v } }))),
            Studio.Setting(p, "Do not disturb", "Only critical activities may expand the island.", Studio.Toggle(w.DoNotDisturb, v => Update(x => x with { Workspace = x.Workspace with { DoNotDisturb = v } })))), "\uE740");

        return Ui.Column(Ui.S4,
            Studio.PageHeader("Workspaces", "Choose a profile, then use Widget Studio to arrange, import or export its layout.", p),
            Ui.Pill("Create Workspace", p, () => _ = CreateAsync(root, null), primary: true, glyph: "\uE710"),
            w.Profiles.Any(q => q.Hidden) ? Ui.Pill("Restore hidden presets", p, () =>
                Update(x => x with { Workspace = x.Workspace with { Profiles = [.. x.Workspace.Profiles.Select(q => q with { Hidden = false })] } })) : new Border(),
            overrides,
            Studio.Bento(260, cards),
            Studio.Bento(380, ((UIElement)auto, 1), ((UIElement)limits, 1)));
    }

    private static TextBox Description(WorkspaceProfile profile, Action<string> commit)
    {
        var box = new TextBox { Text = profile.Description ?? "", PlaceholderText = "Optional description", MaxLength = 160 };
        Studio.OnCommit(box, commit);
        return box;
    }

    private async Task CreateAsync(XamlRoot? root, WorkspaceProfile? source)
    {
        if (root is null) return;
        var name = new TextBox { Header = "Name", MaxLength = 40, Text = source is null ? "New workspace" : source.Name + " copy" };
        var options = new List<(string, string)> { ("", "Empty") };
        options.AddRange(S.Workspace.Profiles.Where(q => !q.Hidden).Select(q => (q.Id, q.Name)));
        var check = WidgetCatalog.All.ToDictionary(d => d.Id, d => new CheckBox { Content = d.Name });
        var template = source;
        void Fill()
        {
            foreach (var (id, box) in check) box.IsChecked = template?.WorkspaceWidgets.Contains(id) == true;
        }
        Fill();
        var picker = Studio.Choice(options, source?.Id ?? "", id =>
        {
            template = S.Workspace.Profiles.FirstOrDefault(q => q.Id == id);
            Fill();
        }, 220);
        var full = S.Workspace.Profiles.Count >= WidgetSettingsValidator.MaxProfiles;
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "Create Workspace", PrimaryButtonText = "Create and activate", CloseButtonText = "Cancel",
            IsPrimaryButtonEnabled = !full,
            Content = full ? Ui.Caption("Remove a custom profile before adding another.", P) :
                new ScrollViewer { MaxHeight = 410, Content = Ui.Column(Ui.S2, name, Ui.Caption("Start from", P), picker,
                    Ui.Caption("Workspace widgets", P), Ui.Column(0, check.Values.Cast<UIElement>().ToArray())) },
        };
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !full && !string.IsNullOrWhiteSpace(name.Text);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var selected = check.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToList();
        var copy = ProfilePresets.Duplicate(template ?? new WorkspaceProfile { Id = "new", Name = "New" }, name.Text.Trim()) with
        {
            WorkspaceWidgets = [.. (template?.WorkspaceWidgets ?? []).Where(selected.Contains).Union(selected)],
        };
        Update(x => x with { Workspace = x.Workspace with { Profiles = [.. x.Workspace.Profiles, copy], ActiveProfileId = copy.Id } });
    }

    private void Rename(string id, string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            return;
        }
        Update(x => x with { Workspace = x.Workspace with { Profiles = [.. x.Workspace.Profiles.Select(pr => pr.Id == id ? pr with { Name = name } : pr)] } });
    }

    private async Task DeleteAsync(WorkspaceProfile pr, XamlRoot? root)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = $"Delete \"{pr.Name}\"?",
            Content = "This removes the profile and its widget layout. Built-in profiles are not affected.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }
        Update(x =>
        {
            var profiles = x.Workspace.Profiles.Where(q => q.Id != pr.Id).ToList();
            var active = x.Workspace.ActiveProfileId == pr.Id ? profiles.FirstOrDefault(q => !q.Hidden)?.Id ?? ProfilePresets.DefaultId : x.Workspace.ActiveProfileId;
            return x with { Workspace = x.Workspace with { Profiles = profiles, ActiveProfileId = active, SwitchRules = [.. x.Workspace.SwitchRules.Where(r => r.ProfileId != pr.Id)] } };
        });
    }

    public UIElement Triggers()
    {
        var p = P;
        var profile = S.Workspace.Active;
        var rules = Ui.Column(Ui.S3);
        var draft = new TriggerRule { Profile = profile.Id };
        var result = Ui.Caption("", p);
        var fields = Ui.Column(Ui.S3);
        void Save(List<TriggerRule> items)
        {
            Update(x => x with { Workspace = WorkspacePanel.ProfileEdit(x.Workspace, profile.Id, q => q with { Triggers = items }) });
            rebuild();
        }
        void Render()
        {
            fields.Children.Clear();
            void Add(string title, UIElement control) => fields.Children.Add(Studio.Setting(p, title, null, control));
            Add("When", Studio.Choice(Studio.EnumOptions<TriggerEvent>(), draft.Event, v => { draft = draft with { Event = v }; Render(); }, 230));
            if (draft.Event is TriggerEvent.ApplicationOpens or TriggerEvent.ApplicationCloses or TriggerEvent.ContainerStarts or TriggerEvent.ContainerStops or TriggerEvent.ContainerUnhealthy)
            {
                var match = new TextBox { Width = 200, Text = draft.Match, MaxLength = 100, PlaceholderText = "Exact name" };
                match.TextChanged += (_, _) => draft = draft with { Match = match.Text.Trim() };
                Add("Application or container", match);
            }
            if (draft.Event is TriggerEvent.CpuHigh or TriggerEvent.MemoryHigh or TriggerEvent.GpuHigh or TriggerEvent.BatteryLow)
                Add("Threshold (%)", Studio.Stepper(0, 100, draft.Threshold, 1, v => draft = draft with { Threshold = v }));
            if (draft.Event == TriggerEvent.Schedule)
            {
                var at = new TimePicker { Time = draft.At.ToTimeSpan() };
                at.TimeChanged += (_, e) => draft = draft with { At = TimeOnly.FromTimeSpan(e.NewTime) };
                Add("Daily at", at);
            }
            Add("Then", Studio.Choice(Studio.EnumOptions<TriggerAction>(), draft.Action, v => { draft = draft with { Action = v }; Render(); }, 240));
            if (draft.Action is TriggerAction.ShowWidget or TriggerAction.HideWidget or TriggerAction.Expand or TriggerAction.PromoteForTenSeconds)
            {
                var widgets = WidgetCatalog.All.Where(d => draft.Action != TriggerAction.ShowWidget || d.Supports(WidgetPresentation.Compact))
                    .Where(d => draft.Action != TriggerAction.PromoteForTenSeconds || d.ActivityCategory != null).ToList();
                if (widgets.All(d => d.Id != draft.Widget)) draft = draft with { Widget = widgets[0].Id };
                Add("Widget (enable in Integrations)", Studio.Choice(widgets.Select(d => (d.Id, d.Name)).ToList(), draft.Widget, v => draft = draft with { Widget = v }));
            }
            if (draft.Action == TriggerAction.ChangeWorkspace)
            {
                var visibleProfiles = S.Workspace.Profiles.Where(q => !q.Hidden).Select(q => (q.Id, q.Name)).ToList();
                var selectedId = visibleProfiles.Any(x => x.Id == draft.Profile) ? draft.Profile! : visibleProfiles.FirstOrDefault().Id ?? S.Workspace.ActiveProfileId;
                draft = draft with { Profile = selectedId };
                Add("Workspace", Studio.Choice(visibleProfiles, selectedId, v => draft = draft with { Profile = v }));
            }
            if (draft.Action == TriggerAction.ChangeTheme)
                Add("Theme", Studio.Choice(Studio.EnumOptions<ThemeKind>(), draft.Theme, v => draft = draft with { Theme = v }));
            Add("Cooldown (seconds)", Studio.Stepper(1, 86400, draft.Cooldown, 5, v => draft = draft with { Cooldown = (int)v }));
        }
        Render();
        foreach (var rule in profile.Triggers)
        {
            var actions = Ui.Row(6);
            if (rule.Event == TriggerEvent.Manual)
                actions.Children.Add(Ui.Pill("Run", p, () => s.Events.Publish(new RunManualRule(rule.Id))));
            actions.Children.Add(Ui.Pill("Edit", p, () => { draft = rule; Render(); result.Text = "Editing existing rule"; }));
            actions.Children.Add(Ui.IconButton("\uE74D", "Remove rule", p, () => Save([.. profile.Triggers.Where(q => q.Id != rule.Id)]), 30, 12));
            rules.Children.Add(Ui.Grid2(Ui.Caption($"{Studio.Humanize(rule.Event.ToString())}  →  {Studio.Humanize(rule.Action.ToString())}   ·   {rule.Cooldown}s", p), actions));
        }
        var save = Ui.Pill("Save rule", p, () =>
        {
            if (draft.Event is TriggerEvent.ApplicationOpens or TriggerEvent.ApplicationCloses && draft.Match.Length == 0)
            {
                result.Text = "Enter an application name.";
                return;
            }
            var list = profile.Triggers.ToList();
            var index = list.FindIndex(q => q.Id == draft.Id);
            if (index >= 0) list[index] = draft;
            else if (list.Count < 32) list.Add(draft);
            else { result.Text = "Remove a rule before adding another."; return; }
            Save(list);
        }, primary: true);
        var test = Ui.Pill("Test Trigger", p, () =>
        {
            var engine = new TriggerEngine();
            var now = DateTimeOffset.Now;
            bool falling = draft.Event is TriggerEvent.ApplicationCloses or TriggerEvent.ContainerStops or TriggerEvent.ExitFullscreen or TriggerEvent.BatteryLow;
            engine.Evaluate([draft], now, _ => falling ? 100 : 0);
            var fired = engine.Evaluate([draft], now.AddMinutes(1), _ => falling ? 0 : 100);
            result.Text = fired == null ? "No edge detected. Check the threshold." : $"Simulation only · {Studio.Humanize(draft.Action.ToString())}";
        });
        return Ui.Column(Ui.S4, Studio.PageHeader("Triggers", $"Rules for {profile.Name}. The first matching change wins. Metric rules rearm after a five-point recovery.", p),
            Studio.Card(p, "Rule editor", Ui.Column(Ui.S2, fields, Ui.Row(Ui.S2, save, test), result)),
            Studio.Card(p, "Saved rules", rules.Children.Count == 0 ? Ui.Caption("No rules in this workspace yet.", p) : rules));
    }

    // ---- System monitoring -------------------------------------------------------------------------------------

    public UIElement Monitoring()
    {
        var p = P;
        var m = S.Widgets.Monitoring;
        void M(Func<MonitoringOptions, MonitoringOptions> f) => Update(x => x with { Widgets = x.Widgets with { Monitoring = f(x.Widgets.Monitoring) } });

        var sampling = Studio.Card(p, "Sampling", Ui.Column(Ui.S3,
            Studio.Setting(p, "While a widget is visible", "Seconds between samples (0.5 to 10).", Studio.Stepper(0.5, 10, m.VisibleIntervalSeconds, 0.5, v => M(x => x with { VisibleIntervalSeconds = v }))),
            Studio.Setting(p, "In the background", "Only used when alerts are on. Nothing is sampled otherwise.", Studio.Stepper(2, 60, m.BackgroundIntervalSeconds, 1, v => M(x => x with { BackgroundIntervalSeconds = v }))),
            Studio.Setting(p, "Running apps", null, Studio.Stepper(2, 30, m.ProcessIntervalSeconds, 1, v => M(x => x with { ProcessIntervalSeconds = v }))),
            Studio.Setting(p, "History kept", "Seconds of history in memory. Never written to disk.", Studio.Stepper(30, 900, m.HistorySeconds, 30, v => M(x => x with { HistorySeconds = v })))), "\uE916");

        var graphs = Studio.Card(p, "Graphs and colours", Ui.Column(Ui.S3,
            Studio.Setting(p, "Line thickness", null, Studio.Range(1, 4, m.GraphLineThickness, 0.5, v => M(x => x with { GraphLineThickness = v }), 150)),
            Studio.Setting(p, "Fill opacity", null, Studio.Range(0, 0.6, m.GraphFillOpacity, 0.02, v => M(x => x with { GraphFillOpacity = v }), 150)),
            Studio.Setting(p, "Grid lines", null, Studio.Toggle(m.GraphGrid, v => M(x => x with { GraphGrid = v }))),
            Studio.Setting(p, "Warning colour from", "Percent. Values are also labelled High/Critical in words.", Studio.Stepper(10, 99, m.WarningPercent, 5, v => M(x => x with { WarningPercent = v }))),
            Studio.Setting(p, "Critical colour from", null, Studio.Stepper(10, 100, m.CriticalPercent, 5, v => M(x => x with { CriticalPercent = v }))),
            Studio.Setting(p, "Network units", null, Studio.Choice(Studio.EnumOptions<ThroughputUnit>(), m.NetworkUnit, v => M(x => x with { NetworkUnit = v }), 160)),
            Ui.Caption("Percent graphs always use a fixed 0–100 scale. Throughput graphs scale to rounded steps and show their scale.", p)), "\uE9D2");

        var alerts = Studio.Card(p, "Alerts", Ui.Column(Ui.S3,
            Studio.Setting(p, "High CPU alert", null, Studio.Toggle(m.CpuAlerts, v => M(x => x with { CpuAlerts = v }))),
            Studio.Setting(p, "CPU threshold %", null, Studio.Stepper(50, 100, m.CpuAlertPercent, 5, v => M(x => x with { CpuAlertPercent = v }))),
            Studio.Setting(p, "High memory alert", null, Studio.Toggle(m.MemoryAlerts, v => M(x => x with { MemoryAlerts = v }))),
            Studio.Setting(p, "Memory threshold %", null, Studio.Stepper(50, 100, m.MemoryAlertPercent, 5, v => M(x => x with { MemoryAlertPercent = v }))),
            Studio.Setting(p, "Must last (seconds)", "Short spikes never alert; alerts also wait a cooldown before repeating.", Studio.Stepper(3, 120, m.AlertSustainSeconds, 1, v => M(x => x with { AlertSustainSeconds = v })))), "\uE7BA");

        var drives = Ui.Column(Ui.S2);
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
        {
            var name = d.Name.TrimEnd('\\');
            var on = m.Drives.Count == 0 || m.Drives.Contains(name, StringComparer.OrdinalIgnoreCase);
            var check = new CheckBox { Content = $"{name} {d.VolumeLabel}", IsChecked = on };
            check.Click += (_, _) => M(x =>
            {
                var all = DriveInfo.GetDrives().Where(q => q.IsReady && q.DriveType is DriveType.Fixed or DriveType.Removable).Select(q => q.Name.TrimEnd('\\')).ToList();
                var set = x.Drives.Count == 0 ? all : [.. x.Drives];
                if (check.IsChecked == true) { if (!set.Contains(name, StringComparer.OrdinalIgnoreCase)) set.Add(name); }
                else { set.RemoveAll(q => string.Equals(q, name, StringComparison.OrdinalIgnoreCase)); }
                return x with { Drives = set.Count == all.Count ? [] : set };
            });
            drives.Children.Add(check);
        }
        var storage = Studio.Card(p, "Drives shown", drives, "\uEDA2");

        var sensors = Studio.Card(p, "Sensors", Ui.Text(SystemSnapshot.SensorsUnavailableReason + " NotchFlow shows only readings Windows provides; it never estimates temperatures or fan speeds.", 12, p.TextSecondary, wrap: true, maxLines: 5), "\uE9CA");

        return Ui.Column(Ui.S4,
            Studio.PageHeader("System monitoring", "Real measurements from Windows performance counters. Sampling runs only while a monitoring widget is on screen, or for alerts you turn on. All data stays on this PC.", p),
            Studio.Masonry(320, sampling, graphs, alerts, storage, sensors));
    }

    // ---- Integrations ------------------------------------------------------------------------------------------

    public UIElement Integrations(Func<Task<string?>> pickFolder)
    {
        var p = P;
        var w = S.Widgets;

        // Docker
        var d = w.Docker;
        void D(Func<DockerOptions, DockerOptions> f) => Update(x => x with { Widgets = x.Widgets with { Docker = f(x.Widgets.Docker) } });
        var endpoint = new TextBox { Text = d.Endpoint, Width = 240, FontFamily = new FontFamily(Ui.MonoFont), FontSize = 12 };
        Studio.OnCommit(endpoint, t => D(x => x with { Endpoint = t.Trim() }));
        var engine = s.Live.Docker.Latest;
        var docker = Studio.Card(p, "Docker", Ui.Column(Ui.S3,
            engine is null ? Ui.Caption("Engine status appears once the Docker widget or module has checked.", p)
                : engine.EngineAvailable ? Ui.Status($"Engine {engine.ServerVersion} · {engine.Running} running, {engine.Stopped} stopped", p.Success, p)
                : Ui.Status("Engine not reachable: " + (engine.Error ?? "Docker Desktop may be closed"), p.Warning, p),
            Studio.Setting(p, "Engine endpoint", "Local only: npipe, unix or tcp to localhost. Changes are validated.", endpoint),
            Studio.Setting(p, "Refresh every (seconds)", null, Studio.Stepper(3, 60, d.IntervalSeconds, 1, v => D(x => x with { IntervalSeconds = v }))),
            Studio.Setting(p, "Container CPU and memory while visible", null, Studio.Toggle(d.StatsWhenVisible, v => D(x => x with { StatsWhenVisible = v }))),
            Studio.Setting(p, "Notify when a container turns unhealthy", null, Studio.Toggle(d.NotifyUnhealthy, v => D(x => x with { NotifyUnhealthy = v }))),
            Studio.Setting(p, "Allow start, stop and restart", "Each action asks for confirmation. NotchFlow never deletes containers or images.", Studio.Toggle(d.AllowContainerActions, v => D(x => x with { AllowContainerActions = v })))), "\uE7B8", accent: UiPalette.Hex("#60A5FA"));

        // Dev servers
        var servers = Ui.Column(Ui.S2);
        foreach (var srv in w.DevServers.Servers)
        {
            var name = srv.Name;
            servers.Children.Add(Ui.Grid2(Ui.Column(0, Ui.Text(srv.Name, 13, p.Text, FontWeights.SemiBold),
                    Ui.Text($"{(srv.UseHttps ? "https" : "http")}://{srv.Host}:{srv.Port}{srv.HealthPath}", 11, p.TextSecondary)),
                Ui.IconButton("\uE711", "Remove " + srv.Name, p, () => Update(x => x with { Widgets = x.Widgets with { DevServers = x.Widgets.DevServers with { Servers = [.. x.Widgets.DevServers.Servers.Where(q => q.Name != name)] } } }), 28, 11)));
            ((Grid)servers.Children[^1]).Children.OfType<Button>().First().Click += (_, _) => rebuild();
        }
        var srvName = new TextBox { PlaceholderText = "Name (Frontend)", Width = 140 };
        var srvHost = new TextBox { Text = "127.0.0.1", Width = 110 };
        var srvPort = new NumberBox { Minimum = 1, Maximum = 65535, Value = 3000, Width = 100, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden };
        var srvPath = new TextBox { PlaceholderText = "/health (optional)", Width = 140 };
        var srvError = Ui.Text("", 11, p.Error);
        var addServer = Ui.Pill("Add", p, () =>
        {
            if (string.IsNullOrWhiteSpace(srvName.Text) || double.IsNaN(srvPort.Value))
            {
                srvError.Text = "Give the server a name and a port.";
                return;
            }
            var path = string.IsNullOrWhiteSpace(srvPath.Text) ? null : "/" + srvPath.Text.Trim().TrimStart('/');
            var entry = new DevServer { Name = srvName.Text.Trim(), Host = srvHost.Text.Trim(), Port = (int)srvPort.Value, HealthPath = path };
            Update(x => x with { Widgets = x.Widgets with { DevServers = x.Widgets.DevServers with { Servers = [.. x.Widgets.DevServers.Servers, entry] } } });
            // The validator drops entries with a non-local host or bad path; tell the user if that happened.
            var added = S.Widgets.DevServers.Servers.Any(q => q.Name == entry.Name);
            srvError.Text = added ? string.Empty : "Not added: only local hosts (localhost, 127.0.0.1, ::1) and plain paths are allowed.";
            if (added)
            {
                rebuild();
            }
        }, glyph: "\uE710");
        var dev = Studio.Card(p, "Development servers", Ui.Column(Ui.S3,
            Ui.Caption("Opt-in. NotchFlow only connects to the addresses you add here: a TCP check, plus an HTTP GET of the health path if you give one.", p),
            servers.Children.Count == 0 ? Ui.Caption("No servers yet.", p) : servers,
            Studio.Wrap(8, 8, srvName, srvHost, srvPort), Studio.Wrap(8, 8, srvPath, addServer), srvError,
            Studio.Setting(p, "Check every (seconds)", null, Studio.Stepper(5, 300, w.DevServers.IntervalSeconds, 5, v => Update(x => x with { Widgets = x.Widgets with { DevServers = x.Widgets.DevServers with { IntervalSeconds = v } } }))),
            Studio.Setting(p, "Notify when a server goes down", null, Studio.Toggle(w.DevServers.NotifyDown, v => Update(x => x with { Widgets = x.Widgets with { DevServers = x.Widgets.DevServers with { NotifyDown = v } } })))), "\uE968");

        // Git
        var repos = Ui.Column(Ui.S2);
        foreach (var r in w.Git.Repositories)
        {
            var path = r;
            repos.Children.Add(Ui.Grid2(Ui.Text(r, 12, p.Text, wrap: true, maxLines: 2),
                Ui.IconButton("\uE711", "Remove repository", p, () => Update(x => x with { Widgets = x.Widgets with { Git = x.Widgets.Git with { Repositories = [.. x.Widgets.Git.Repositories.Where(q => q != path)] } } }), 28, 11)));
            ((Grid)repos.Children[^1]).Children.OfType<Button>().First().Click += (_, _) => rebuild();
        }
        var git = Studio.Card(p, "Git repositories", Ui.Column(Ui.S3,
            Ui.Caption("Only folders you add are read, with git status. NotchFlow never scans your drives for repositories. Requires Git for Windows.", p),
            repos.Children.Count == 0 ? Ui.Caption("No repositories yet.", p) : repos,
            Ui.Pill("Add repository folder", p, async () =>
            {
                if (await pickFolder() is { } folder)
                {
                    Update(x => x with { Widgets = x.Widgets with { Git = x.Widgets.Git with { Repositories = [.. x.Widgets.Git.Repositories.Where(q => q != folder), folder] } } });
                    rebuild();
                }
            }, glyph: "\uE8F4"),
            Studio.Setting(p, "Refresh every (seconds)", null, Studio.Stepper(10, 600, w.Git.IntervalSeconds, 10, v => Update(x => x with { Widgets = x.Widgets with { Git = x.Widgets.Git with { IntervalSeconds = v } } })))), "\uE8D7");

        // Apps
        var watched = new TextBox { Text = string.Join(", ", w.Apps.Watched), PlaceholderText = "claude, vscode, docker, chrome", Width = 260 };
        Studio.OnCommit(watched, _ => Update(x => x with { Widgets = x.Widgets with { Apps = x.Widgets.Apps with { Watched = [.. watched.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] } } }));
        var known = string.Join(", ", AppCatalogNames());
        var apps = Studio.Card(p, "Running apps", Ui.Column(Ui.S3,
            Ui.Caption("Groups processes into apps by name and shows CPU (from real CPU time) and private memory. Window titles, command lines and app content are never read. Being open does not mean an app is busy.", p),
            Studio.Setting(p, "Apps to always list first", "Leave empty to list the busiest known apps. Known ids: " + known, watched),
            Studio.Setting(p, "Include other apps", null, Studio.Toggle(w.Apps.ShowOtherApps, v => Update(x => x with { Widgets = x.Widgets with { Apps = x.Widgets.Apps with { ShowOtherApps = v } } }))),
            Studio.Setting(p, "Count CPU against all cores", "On: 100% means every core is busy (like Task Manager).", Studio.Toggle(S.Widgets.Monitoring.NormalizeProcessCpuToAllCores, v => Update(x => x with { Widgets = x.Widgets with { Monitoring = x.Widgets.Monitoring with { NormalizeProcessCpuToAllCores = v } } })))), "\uE71D");

        var vscode = Studio.Card(p, "VS Code and AI apps", Ui.Text(
            "VS Code, Cursor, Claude, ChatGPT and other assistants appear as app cards with real CPU, memory and uptime. Workspace, build and debug status need an authorized editor extension, which is not available yet; NotchFlow never reads editor content or conversations.",
            12, p.TextSecondary, wrap: true, maxLines: 6), "\uE943");

        return Ui.Column(Ui.S4,
            Studio.PageHeader("Integrations", "Developer and IT integrations. Everything runs locally and only touches what you configure here.", p),
            Studio.Masonry(340, docker, dev, git, apps, vscode));
    }

    private static IEnumerable<string> AppCatalogNames() => Core.Processes.AppCatalog.Known.Select(a => a.Id).Take(14);

    // ---- Preferences -------------------------------------------------------------------------------------------

    public UIElement PreferencesHeader(Action replayOnboarding)
    {
        var p = P;
        var low = S.Appearance.DisableAdvancedEffects;
        var lowCard = Studio.Card(p, "Low-resource mode", Ui.Column(Ui.S3,
            Ui.Caption("Turns off translucency, the specular rim and other costly effects, and uses the Minimal motion preset. The design stays the same.", p),
            Studio.Setting(p, "Low-resource visuals", null, Studio.Toggle(low, v => Update(x => x with
            {
                Appearance = x.Appearance with { DisableAdvancedEffects = v },
                Motion = v ? x.Motion with { Preset = MotionPresetKind.Minimal } : x.Motion,
            })))), "\uE83E");
        var hotkey = new TextBox { Text = S.General.WorkspaceHotkey, Width = 160 };
        Studio.OnCommit(hotkey, t => Update(x => x with { General = x.General with { WorkspaceHotkey = t.Trim() } }));
        var keys = Studio.Card(p, "Workspace shortcut", Ui.Column(Ui.S3,
            Studio.Setting(p, "Open or close the workspace", "For example Ctrl+Alt+W. Invalid shortcuts are reverted.", hotkey),
            Ui.Caption(s.Commands.HotkeyStatus, p)), "\uE765");
        var onboarding = Studio.Card(p, "Getting started", Ui.Column(Ui.S3,
            Ui.Caption("Pick a theme, profile and position again with the short setup guide.", p),
            Ui.Pill(new Infrastructure.Configuration.OnboardingStore(s.Paths).State == Infrastructure.Configuration.SetupState.InProgress ? "Continue setup" : "Run setup guide", p, replayOnboarding, glyph: "\uE768")), "\uE7BE");
        return Ui.Column(Ui.S4,
            Studio.PageHeader("Preferences", "Startup, performance, accessibility and data.", p),
            Studio.BalancedGrid(220, [3, 2, 1], spanLastWhenOrphan: true, lowCard, keys, onboarding));
    }

    private sealed class Disposer(Action a) : IDisposable
    {
        public void Dispose() => a();
    }
}
