using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Core.Theming;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Widgets;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace NotchFlow.UI.Settings;

/// <summary>
/// The Settings Studio: custom rail, central workspace and a right region with the desktop simulation and the
/// property inspector. Separate from the island; closing it leaves the island running.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private const double InspectorBreakpoint = 1180;
    private const double RailBreakpoint = 900;

    private static readonly StudioDestination[] Destinations =
    [
        new("Overview", "Overview", "\uE80F", "Studio"),
        new("WidgetStudio", "Widget Studio", "\uE70F", "Studio"),
        new("DesignGallery", "Design Gallery", "\uE790", "Studio"),
        new("Appearance", "Appearance", "\uE771", "Design"),
        new("Motion", "Motion", "\uE7F4", "Design"),
        new("Workspaces", "Workspaces", "\uF0E2", "Design"),
        new("Monitoring", "System monitoring", "\uE950", "Data"),
        new("Integrations", "Integrations", "\uE71D", "Data"),
        new("Triggers", "Triggers", "\uE945", "Behaviour"),
        new("Interaction", "Interaction", "\uE7C9", "Behaviour"),
        new("Preferences", "Preferences", "\uE713", "Behaviour"),
        new("Troubleshooting", "Troubleshooting", "\uE90F", "Behaviour"),
    ];

    /// <summary>Old section tags (from "--settings X" and the island menu) mapped to the new destinations.</summary>
    private static readonly Dictionary<string, string> LegacyTags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["General"] = "Preferences",
        ["Performance"] = "Preferences",
        ["Accessibility"] = "Preferences",
        ["About"] = "Preferences",
        ["Cursor"] = "Interaction",
        ["Position"] = "Interaction",
        ["Shortcuts"] = "Interaction",
        ["Modules"] = "Integrations",
        ["Widgets"] = "WidgetStudio",
    };

    /// <summary>Which existing settings panels each destination shows under its code-built page.</summary>
    private static readonly Dictionary<string, string[]> LegacySections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Appearance"] = ["SectionAppearance"],
        ["Motion"] = ["SectionMotion"],
        ["Integrations"] = ["SectionModules"],
        ["Interaction"] = ["SectionCursor", "SectionPosition", "SectionShortcuts"],
        ["Preferences"] = ["SectionGeneral", "SectionPerformance", "SectionAccessibility", "SectionAbout"],
        ["Troubleshooting"] = ["SectionTroubleshooting"],
    };

    private readonly AppServices _s;
    private readonly DispatcherQueueTimer _performanceTimer;
    private readonly StudioRail _rail;
    private readonly StudioPages _pages;
    private readonly IslandPreview _preview;
    private readonly ContentControl _inspectorContent = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Border _inlineInspector = new();
    private readonly Border _inlinePreview = new();
    private readonly Border _widePreview = new();
    private Border? _previewCard;
    private readonly List<Window> _detached = [];
    private UiPalette _palette;
    private string _section = "Overview";
    private IDisposable? _pageLive;
    private UIElement? _inspector;
    private Border? _inspectorCard;
    private Action<IslandState>? _syncPreviewButtons;
    private bool _closed;
    private bool _rebuildQueued;

    public SettingsWindow(AppServices services, bool welcome = false)
    {
        InitializeComponent();
        _s = services;
        _preview = new IslandPreview(services);
        ViewModel = new SettingsViewModel(services);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SizeToDisplay();
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "NotchFlow.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        StudioMotion.Reduced = _s.SystemPreferences.PrefersReducedMotion || _s.Settings.Current.Motion.Preset == MotionPresetKind.Reduced;
        ApplyWindowTheme(_s.Settings.Current.General.AppTheme);
        _palette = StudioPalette();
        ApplyStudioChrome();

        _rail = new StudioRail(_palette, Destinations);
        _rail.Navigate += ShowSection;
        _rail.CollapsedChanged += _ => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_closed) ApplyResponsive(RootGrid.ActualWidth);
        });
        RailHost.Child = _rail;

        _pages = new StudioPages(_s, () => _palette, DispatcherQueue, ShowSection, ViewModel, RebuildSoon);
        _preview.Apply(_s.Settings.Current, _s.SystemPreferences.IsHighContrast, _s.SystemPreferences.PrefersReducedMotion);
        _preview.ShowState(IslandState.Active);
        BuildInspectorRegion();
        _s.Settings.Changed += OnSettingsChanged;

        _performanceTimer = DispatcherQueue.CreateTimer();
        _performanceTimer.Interval = TimeSpan.FromSeconds(2);
        _performanceTimer.Tick += (_, _) => ViewModel.SamplePerformance();

        RootGrid.SizeChanged += (_, e) => ApplyResponsive(e.NewSize.Width);
        if (UiGuard.TraceEnabled)
        {
            RootGrid.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
            {
                var chain = new List<string>();
                for (var n = e.OriginalSource as DependencyObject; n is not null && chain.Count < 8; n = VisualTreeHelper.GetParent(n))
                {
                    chain.Add(n.GetType().Name + (n is FrameworkElement { Name.Length: > 0 } fe ? "#" + fe.Name : string.Empty));
                }
                UiGuard.Trace("studio press " + e.GetCurrentPoint(RootGrid).Position + " " + string.Join(" < ", chain));
            }), handledEventsToo: true);
        }
        RootGrid.Loaded += (_, _) =>
        {
            ShowSection(_section);
#if DEBUG
            if (!welcome && VisualCheck.Folder is { Length: > 0 }) _ = CheckPagesAsync();
#endif
            if (welcome && !_s.Commands.IsSafeMode)
            {
                welcome = false;
                _ = Onboarding.ShowAsync(_s, _palette, RootGrid.XamlRoot, ViewModel);
            }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            foreach (var child in _detached.ToArray()) child.Close();
            _performanceTimer.Stop();
            _pageLive?.Dispose();
            _s.Settings.Changed -= OnSettingsChanged;
            _preview.Stop();
            ViewModel.Dispose();
        };
    }

#if DEBUG
    private async Task CheckPagesAsync()
    {
        foreach (var page in Destinations)
        {
            if (_closed) return;
            ShowSection(page.Tag);
            await VisualCheck.CaptureAsync(RootGrid, _section);
        }
        if (_closed) return;
        ShowSection("WidgetStudio");
        foreach (var mode in new[] { IslandState.Expanded, IslandState.Workspace })
        {
            _preview.ShowState(mode);
            await VisualCheck.CaptureAsync(_preview, mode.ToString());
        }
        _preview.Simulate(PreviewScenario.Music);
        _preview.ShowState(IslandState.Expanded);
        await VisualCheck.CaptureAsync(_preview, "Music-Glass");
        _s.Settings.Update(s => s with { Appearance = s.Appearance with { Material = MaterialCatalog.Preset(MaterialPresetKind.Crystal), ExpandedShape = NotchShape.TopAttachedNotch } });
        await VisualCheck.CaptureAsync(_preview, "Material-TopAttached-Crystal");
        _preview.SetEnvironment(true);
        _s.Settings.Update(s => s with { Appearance = s.Appearance with { Material = MaterialCatalog.Preset(MaterialPresetKind.Ceramic), ExpandedShape = NotchShape.FloatingGlass } });
        await VisualCheck.CaptureAsync(_preview, "Material-Ceramic");
        _preview.SetEnvironment(false);
        _s.Settings.Update(s => s with { Appearance = s.Appearance with { Material = MaterialCatalog.Preset(MaterialPresetKind.PrismGlass), FocusGaming = s.Appearance.FocusGaming with { Enabled = true } } });
        _preview.ShowState(IslandState.Compact);
        await VisualCheck.CaptureAsync(_preview, "FocusHud");
        _s.Settings.Update(s => s with { Appearance = s.Appearance with { FocusGaming = s.Appearance.FocusGaming with { Enabled = false } } });
        _preview.Simulate(PreviewScenario.Weather);
        _preview.ShowState(IslandState.Expanded);
        await VisualCheck.CaptureAsync(_preview, "Weather");
        foreach (var style in new[] { Core.Widgets.ClockStyle.Analog, Core.Widgets.ClockStyle.Orbital, Core.Widgets.ClockStyle.Flip, Core.Widgets.ClockStyle.Developer, Core.Widgets.ClockStyle.Gradient, Core.Widgets.ClockStyle.Celestial, Core.Widgets.ClockStyle.Weather })
        {
            if (_closed) return;
            _s.Settings.Update(s => s with { Widgets = s.Widgets with { Clock = s.Widgets.Clock with { Style = style } } });
            _preview.InspectWidget(Core.Widgets.WidgetCatalog.Clock);
            await VisualCheck.CaptureAsync(_preview, "Clock-" + style);
        }
        if (_closed) return;
        var galleryHost = new Border { Width = 920, Background = _palette.Background, Padding = new Thickness(16), Child = new DesignGallery(_s, _palette, _ => { }, _ => { }) };
        PageHost.Children.Clear();
        PageHost.Children.Add(galleryHost);
        await VisualCheck.CaptureAsync(galleryHost, "DesignGallery");
        var locHost = new Border { Width = 440, Background = _palette.Surface, Padding = new Thickness(16), Child = new WeatherLocationPanel(_s, _palette, _ => { }, () => { }) };
        PageHost.Children.Clear();
        PageHost.Children.Add(locHost);
        await VisualCheck.CaptureAsync(locHost, "WeatherLocationPanel");
        ShowSection("WidgetStudio");
        if (_closed || Environment.GetEnvironmentVariable("NOTCHFLOW_TEST_ROOT") is null) return;
        _preview.SetLive(true);
        await Task.Delay(3500);
        if (_closed) return;
        await VisualCheck.CaptureAsync(_preview, "LiveWeather");
        _s.Coordinator.OpenWorkspace();
        await Task.Delay(1500);
        if (_closed) return;
        _s.Coordinator.ExpandWidget("clock");
        await Task.Delay(1500);
        if (_closed) return;
        _s.Coordinator.Collapse();
        _preview.SetLive(false);
        foreach (var id in new[] { "cpu", "gpu", "memory", "storage", "network", "volume" })
        {
            if (_closed) return;
            _preview.InspectWidget(id);
            await VisualCheck.CaptureAsync(_preview, "Sample-" + id);
        }
        if (_closed) return;
        AppWindow.Resize(new SizeInt32(960, 760));
        ShowSection("Overview");
        await VisualCheck.CaptureAsync(RootGrid, "Narrow");
        if (!_closed) SizeToDisplay();
    }
#endif

    public SettingsViewModel ViewModel { get; }

    /// <summary>Opens at a comfortable size for the display (in physical pixels, so it is DPI-correct), centred.</summary>
    private void SizeToDisplay()
    {
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest).WorkArea;
        var scale = Math.Max(1.0, WindowNative.GetWindowHandle(this) is var h && h != 0 ? GetDpiForWindow(h) / 96.0 : 1.0);
        var w = (int)Math.Min(area.Width * 0.92, 1480 * scale);
        var hgt = (int)Math.Min(area.Height * 0.92, 960 * scale);
        AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - w) / 2), area.Y + ((area.Height - hgt) / 2), w, hgt));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    /// <summary>x:Bind helper.</summary>
    public static bool HasText(string? value) => !string.IsNullOrEmpty(value);

    /// <summary>Opens a specific section, e.g. from a "--settings Troubleshooting" activation. Old tags still work.</summary>
    public void ShowSection(string tag)
    {
        if (LegacyTags.TryGetValue(tag, out var mapped))
        {
            tag = mapped;
        }
        if (!Destinations.Any(d => string.Equals(d.Tag, tag, StringComparison.OrdinalIgnoreCase)))
        {
            tag = "Overview";
        }
        _section = tag;
        _rail?.Select(tag);
        if (PageHost is null)
        {
            return;
        }
        UiGuard.Run(BuildPage, "studio page " + tag);
    }

    private void BuildPage()
    {
        _pageLive?.Dispose();
        _pageLive = null;
        _inspector = null;
        PageHost.Children.Clear();

        UIElement page = _section switch
        {
            "Overview" => Live(_pages.Overview()),
            "WidgetStudio" => new WidgetStudio(
                _s, _palette, ShowInspector, PickSaveAsync, PickOpenAsync,
                draft => _preview.Apply(draft ?? _s.Settings.Current, _s.SystemPreferences.IsHighContrast, _s.SystemPreferences.PrefersReducedMotion),
                SyncPreviewState),
            "DesignGallery" => BuildDesignGalleryPage(),
            "Appearance" => _pages.Appearance(PickSaveAsync, PickOpenAsync),
            "Motion" => _pages.Motion(),
            "Workspaces" => _pages.Workspaces(RootGrid.XamlRoot),
            "Monitoring" => _pages.Monitoring(),
            "Integrations" => _pages.Integrations(PickFolderAsync),
            "Triggers" => _pages.Triggers(),
            "Interaction" => Studio.PageHeader("Interaction", "How the island follows the cursor, where it sits, and keyboard shortcuts.", _palette),
            "Preferences" => _pages.PreferencesHeader(() => _ = Onboarding.ShowAsync(_s, _palette, RootGrid.XamlRoot, ViewModel)),
            "Troubleshooting" => BuildTroubleshootingPage(),
            _ => new Border(),
        };
        PageHost.Children.Add(page);
        PageHost.Children.Add(_inlineInspector);
        PageHost.Children.Add(_inlinePreview);
        StudioMotion.Reveal(PageHost);

        var legacy = LegacySections.GetValueOrDefault(_section) ?? [];
        foreach (var child in Sections.Children.OfType<FrameworkElement>())
        {
            if (ReferenceEquals(child, PageHost))
            {
                continue;
            }
            child.Visibility = legacy.Contains(child.Name) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_section is "Preferences" or "Troubleshooting")
        {
            ViewModel.SamplePerformance();
            _performanceTimer.Start();
        }
        else
        {
            _performanceTimer.Stop();
        }
        ShowInspector(null);
        SectionScroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    private UIElement Live((UIElement Page, IDisposable Live) p)
    {
        _pageLive = p.Live;
        return p.Page;
    }

    private StackPanel BuildTroubleshootingPage()
    {
        var p = _palette;
        var diagBody = Ui.Column(Ui.S2);

        void RefreshDiag()
        {
            diagBody.Children.Clear();
            var layout = _s.Coordinator.Layout;
            var profile = _s.Settings.Current.Workspace.Active;
            var media = _s.Media;
            var curMedia = media?.CurrentSession;
            diagBody.Children.Add(Studio.Setting(p, "Presentation state", null, Ui.Text(layout.State.ToString(), 12, p.Text)));
            diagBody.Children.Add(Studio.Setting(p, "Active workspace", null, Ui.Text(profile.Name, 12, p.Text)));
            diagBody.Children.Add(Studio.Setting(p, "Primary activity", null, Ui.Text(layout.Primary is { } pa ? $"{pa.Category}: {pa.Title}" : "None", 12, p.Text)));
            diagBody.Children.Add(Studio.Setting(p, "Secondary indicators", null, Ui.Text(layout.Secondary.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 12, p.Text)));
            diagBody.Children.Add(Studio.Setting(p, "Media sessions (GSMTC)",
                curMedia is not null ? $"{curMedia.SourceAppName} · {curMedia.Kind} · {curMedia.Status} · {curMedia.Title}" : "No active session reported by Windows",
                Ui.Text(media is null ? "Unavailable" : $"{media.Sessions.Count} live", 12, curMedia?.Status == Core.Platform.PlaybackStatus.Playing ? p.Success : p.TextSecondary)));

            var vc = Widgets.WidgetRuntimes.Context(_s, _s.Fullscreen?.IsFullscreenActive() ?? false, null);
            var lines = new List<string>();
            foreach (var d in Core.Widgets.WidgetCatalog.All.Where(w => profile.WorkspaceWidgets.Contains(w.Id) || profile.CompactWidgets.Contains(w.Id)))
            {
                var (_, ws) = Core.Widgets.VisibilityEngine.Diagnose(d, profile, vc, Core.Widgets.WidgetPresentation.Workspace);
                var (_, cp) = Core.Widgets.VisibilityEngine.Diagnose(d, profile, vc, Core.Widgets.WidgetPresentation.Compact);
                lines.Add($"{d.Name}: Workspace={ws} · Compact={cp}");
            }
            if (lines.Count > 0)
            {
                diagBody.Children.Add(Ui.Caption("Widget visibility diagnostics:", p));
                diagBody.Children.Add(Ui.Text(string.Join("\n", lines), 11.5, p.TextSecondary, wrap: true, maxLines: 20));
            }
        }

        RefreshDiag();

        var simButtons = Ui.Row(Ui.S2,
            Ui.Pill("Refresh", p, RefreshDiag, glyph: "\uE72C"),
            Ui.Pill("Simulate Media", p, () =>
            {
                var now = DateTimeOffset.UtcNow;
                _s.Scheduler.Publish(new Core.Activities.Activity
                {
                    Id = "debug:media",
                    SourceModuleId = "debug",
                    Category = Core.Activities.ActivityCategory.Notification,
                    Priority = Core.Activities.ActivityPriority.High,
                    Title = "Simulated Media Started",
                    Subtitle = "Test event · expires in 5s",
                    IconGlyph = "\uE8D6",
                    Timestamp = now,
                    ExpiresAt = now.AddSeconds(5),
                    Persistence = Core.Activities.PersistencePolicy.Temporary,
                });
                RefreshDiag();
            }),
            Ui.Pill("Simulate High CPU", p, () =>
            {
                var now = DateTimeOffset.UtcNow;
                _s.Scheduler.Publish(new Core.Activities.Activity
                {
                    Id = "debug:cpu",
                    SourceModuleId = "debug",
                    Category = Core.Activities.ActivityCategory.Notification,
                    Priority = Core.Activities.ActivityPriority.High,
                    Title = "Simulated CPU 92%",
                    Subtitle = "Test event · expires in 5s",
                    IconGlyph = "\uE950",
                    Timestamp = now,
                    ExpiresAt = now.AddSeconds(5),
                    Persistence = Core.Activities.PersistencePolicy.Temporary,
                });
                RefreshDiag();
            }),
            Ui.Pill("Reset Island State", p, () =>
            {
                _s.Coordinator.ResetInteractions();
                _s.Coordinator.Collapse();
                RefreshDiag();
            }));

        var debuggerCard = Studio.Card(p, "Activity & Trigger Debugger",
            Ui.Column(Ui.S3,
                Ui.Caption("Live presentation pipeline status, Windows media sessions, and per-widget visibility diagnostics. Simulated events are temporary and never touch real hardware.", p),
                diagBody,
                new ScrollViewer { Content = simButtons, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled }),
            "\uEBE8");

        return Ui.Column(Ui.S4,
            Studio.PageHeader("Troubleshooting", "Module health, safe mode, logs, activity debugger and recovery.", p),
            debuggerCard);
    }

    private StackPanel BuildDesignGalleryPage()
    {
        void EditOptions(Func<Core.Widgets.WidgetOptions, Core.Widgets.WidgetOptions> change) =>
            _s.Settings.Update(s => s with { Widgets = change(s.Widgets) });

        void EditConfig(string id, Func<Core.Widgets.WidgetConfig, Core.Widgets.WidgetConfig> change) =>
            _s.Settings.Update(s => s with
            {
                Workspace = s.Workspace with
                {
                    Profiles = [.. s.Workspace.Profiles.Select(pr => pr.Id == s.Workspace.ActiveProfileId
                        ? pr with { Widgets = new Dictionary<string, Core.Widgets.WidgetConfig>(pr.Widgets, StringComparer.Ordinal) { [id] = change(pr.ConfigFor(id)) } }
                        : pr)],
                },
            });

        void OpenInspectorFor(string widgetId)
        {
            if (Core.Widgets.WidgetCatalog.Find(widgetId) is { } desc)
            {
                ShowInspector(new WidgetInspector(_s, _palette, desc, EditConfig, EditOptions, () => DispatcherQueue.TryEnqueue(() => OpenInspectorFor(widgetId))));
                _preview.InspectWidget(widgetId);
            }
        }

        var gallery = new DesignGallery(_s, _palette, EditOptions, OpenInspectorFor);
        var page = Ui.Column(Ui.S4,
            Studio.PageHeader("Design Gallery", "Click any animated clock or weather design to apply it immediately. Customize colours, hands, animations and location in the inspector on the right.", _palette),
            gallery);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => OpenInspectorFor(Core.Widgets.WidgetCatalog.Clock));
        return page;
    }

    // ---- Right region ------------------------------------------------------------------------------------------

    private void Detach(bool full)
    {
        var window = new Window { Title = "NotchFlow preview" };
        var preview = new IslandPreview(_s);
        void Refresh(object? sender, NotchFlowSettings s) => DispatcherQueue.TryEnqueue(() =>
            preview.Apply(s, _s.SystemPreferences.IsHighContrast, _s.SystemPreferences.PrefersReducedMotion));
        _s.Settings.Changed += Refresh;
        preview.Apply(_s.Settings.Current, _s.SystemPreferences.IsHighContrast, _s.SystemPreferences.PrefersReducedMotion);
        preview.Simulate(_preview.Scenario);
        preview.ShowState(_preview.State);
        preview.SetLarge(true);
        var bar = Ui.Row(6, Ui.Pill("Player", _palette, () => { preview.Simulate(PreviewScenario.Music); preview.ShowState(IslandState.Expanded); }),
            Ui.Pill("Clock", _palette, () => { preview.Simulate(PreviewScenario.Clock); preview.ShowState(IslandState.Expanded); }),
            Ui.Pill("Workspace", _palette, () => preview.ShowState(IslandState.Workspace)),
            Ui.Pill("Close", _palette, window.Close));
        var panel = Ui.Column(12, bar, preview, Studio.Setting(_palette, "Actual size", "Turn off to fit", Studio.Toggle(false, preview.SetActualSize)),
            Studio.Setting(_palette, "Live data", null, Studio.Toggle(false, preview.SetLive)));
        panel.Padding = new Thickness(24);
        window.Content = new ScrollViewer { Content = panel, Background = _palette.Background };
        _detached.Add(window);
        window.Closed += (_, _) => { _detached.Remove(window); preview.Stop(); _s.Settings.Changed -= Refresh; };
        window.Activate();
        if (full) window.AppWindow.SetPresenter(Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen);
    }

    private void BuildInspectorRegion()
    {
        var p = _palette;
        var modes = Studio.Segmented(p, "Preview mode",
            [(IslandState.Compact, "Compact"), (IslandState.Active, "Active"), (IslandState.Expanded, "Expanded"), (IslandState.Workspace, "Workspace")],
            IslandState.Active, st => _preview.ShowState(st));
        _syncPreviewButtons = state =>
        {
            if (modes.Children.FirstOrDefault() is Border { Child: StackPanel row })
            {
                var states = new[] { IslandState.Compact, IslandState.Active, IslandState.Expanded, IslandState.Workspace };
                for (var i = 0; i < states.Length && i < row.Children.Count; i++)
                {
                    if (row.Children[i] is Microsoft.UI.Xaml.Controls.Primitives.ToggleButton tb)
                    {
                        tb.IsChecked = states[i] == state;
                    }
                }
            }
        };
        var scenarios = new List<UIElement>();
        foreach (var (sc, label) in new[]
        {
            (PreviewScenario.Weather, "Weather"), (PreviewScenario.Music, "Music"), (PreviewScenario.Volume, "Volume"), (PreviewScenario.TimerDone, "Timer done"),
            (PreviewScenario.HighCpu, "High CPU"), (PreviewScenario.Docker, "Docker"), (PreviewScenario.BuildNotice, "Build"), (PreviewScenario.Clock, "Idle"),
        })
        {
            scenarios.Add(Ui.Pill(label, p, () => _preview.Simulate(sc)));
        }
        var env = Studio.Segmented(p, "Desktop", [(false, "Dark desktop"), (true, "Light desktop")], false, _preview.SetEnvironment);
        var zoom = Studio.Range(50, 125, 100, 5, v => _preview.SetZoom(v / 100), 120);
        var large = Studio.Toggle(false, _preview.SetLarge);

        _previewCard = Studio.Card(p, "Live preview", Ui.Column(Ui.S3,
            _preview,
            modes,
            Ui.Row(6, Ui.Pill("Idle", p, () => _preview.ShowState(IslandState.Idle)),
                Ui.Pill("Hidden", p, () => _preview.ShowState(IslandState.Hidden)),
                Ui.Pill("Follow", p, () => _preview.ShowState(IslandState.CursorFollowing))),
            Studio.Setting(p, "Live data", "Read only", Studio.Toggle(false, _preview.SetLive)),
            Ui.Row(6, Ui.Pill("Detach", p, () => Detach(false)), Ui.Pill("Full screen", p, () => Detach(true))),
            Ui.Caption("Simulate an activity (sample data):", p),
            Studio.Bento(104, scenarios.Select(x => (x, 1)).ToArray()),
            env,
            Studio.Setting(p, "Scale", null, zoom),
            Studio.Setting(p, "Large preview", null, large)), "\uE7B3");

        _widePreview.Child = _previewCard;
        var column = Ui.Column(Ui.S4, _widePreview, _inspectorContent);
        InspectorHost.Child = new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) };
    }

    /// <summary>Shows a property inspector (or clears it). On narrow windows it appears under the page instead.</summary>
    private void SyncPreviewState(IslandState state)
    {
        _preview.ShowState(state);
        _syncPreviewButtons?.Invoke(state);
    }

    private void ShowInspector(UIElement? content)
    {
        if (content is null || !ReferenceEquals(content, _inspector) || _inspectorCard is null)
        {
            // An element can have only one parent: wrap each inspector once and move that wrapper between regions.
            _inspectorContent.Content = null;
            _inlineInspector.Child = null;
            _inspectorCard = content is null ? null : Studio.Card(_palette, "Inspector", content, "\uE90F");
        }
        if (content is WidgetInspector selected && !ReferenceEquals(content, _inspector))
        {
            _preview.InspectWidget(selected.WidgetId);
            _syncPreviewButtons?.Invoke(IslandState.Expanded);
        }
        _inspector = content;
        var wrapped = _inspectorCard;
        _inspectorContent.Content = null;
        _inlineInspector.Child = null;
        var wide = RootGrid.ActualWidth <= 0 || RootGrid.ActualWidth >= InspectorBreakpoint;
        _inspectorContent.Content = wide ? wrapped : null;
        _inlineInspector.Child = wide ? null : wrapped;
    }

    private void ApplyResponsive(double width)
    {
        var wide = width >= InspectorBreakpoint;
        if (wide != (_widePreview.Child != null))
        {
            _widePreview.Child = _inlinePreview.Child = null;
            if (wide) _widePreview.Child = _previewCard;
            else _inlinePreview.Child = _previewCard;
        }
        InspectorHost.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        if (_rail is not null)
        {
            _rail.SetCollapsed(width < RailBreakpoint);
        }
        ShowInspector(_inspector);
    }

    // ---- Theme -------------------------------------------------------------------------------------------------

    private bool IsLight() => RootGrid.ActualTheme == ElementTheme.Light;

    /// <summary>The Studio uses Obsidian Studio in dark mode and Arctic in light mode; high contrast keeps system colours.</summary>
    private UiPalette StudioPalette() => new(ThemeCatalog.Preview(IsLight() ? ThemeKind.Arctic : ThemeKind.Obsidian));

    private void ApplyStudioChrome()
    {
        if (_s.SystemPreferences.IsHighContrast)
        {
            RootGrid.Background = null;
            return;
        }
        var t = _palette.Tokens;
        RootGrid.Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(IsLight() ? (byte)235 : (byte)246, t.Surface.R, t.Surface.G, t.Surface.B));
        foreach (var section in Sections.Children.OfType<StackPanel>().Where(x => x.Name.StartsWith("Section", StringComparison.Ordinal)))
        {
            section.Background = _palette.Surface;
            section.BorderBrush = _palette.Stroke;
            section.BorderThickness = new Thickness(1);
            section.CornerRadius = new CornerRadius(16);
            section.Padding = new Thickness(20);
        }
    }

    private void ApplyWindowTheme(AppThemeMode mode)
    {
        RootGrid.RequestedTheme = mode switch
        {
            AppThemeMode.Dark => ElementTheme.Dark,
            AppThemeMode.Light => ElementTheme.Light,
            _ => ElementTheme.Default,
        };
    }

    private void OnSettingsChanged(object? sender, NotchFlowSettings settings) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            var wasLight = _palette.IsLight;
            ApplyWindowTheme(settings.General.AppTheme);
            StudioMotion.Reduced = _s.SystemPreferences.PrefersReducedMotion || settings.Motion.Preset == MotionPresetKind.Reduced;
            _preview.Apply(settings, _s.SystemPreferences.IsHighContrast, _s.SystemPreferences.PrefersReducedMotion);
            _palette = StudioPalette();
            ApplyStudioChrome();
            // Only pages that show a selection (themes, presets, profiles) rebuild on any change. Other pages keep their
            // controls (rebuilding under the pointer would swallow clicks) and ask for a rebuild when a list changes.
            if (_section is "Appearance" or "Motion" or "Workspaces" && !IsEditingText())
            {
                RebuildSoon();
            }
            _ = wasLight;
        });

    private void RebuildSoon()
    {
        if (_rebuildQueued)
        {
            return;
        }
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _rebuildQueued = false;
            if (!_closed)
            {
                var offset = SectionScroll.VerticalOffset;
                UiGuard.Run(BuildPage, "studio page " + _section);
                SectionScroll.ChangeView(null, offset, null, disableAnimation: true);
            }
        });
    }

    /// <summary>Avoid rebuilding a page under the user's caret or while dragging a slider.</summary>
    private bool IsEditingText() =>
        Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot) is TextBox or NumberBox or Slider or Microsoft.UI.Xaml.Controls.Primitives.Thumb or AutoSuggestBox or TimePicker;

    // ---- Legacy XAML handlers (sections kept from the previous Studio) -----------------------------------------

    private async void OnOpenSoundSettings(object sender, RoutedEventArgs e) =>
        await global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound"));

    private async void OnImportConfig(object sender, RoutedEventArgs e)
    {
        if (await PickOpenAsync() is { } path)
        {
            await ViewModel.ImportAsync(path);
        }
    }

    private async void OnExportConfig(object sender, RoutedEventArgs e)
    {
        if (await PickSaveAsync("notchflow-settings") is { } path)
        {
            await ViewModel.ExportAsync(path);
        }
    }

    private async void OnImportTheme(object sender, RoutedEventArgs e)
    {
        if (await PickOpenAsync() is { } path)
        {
            await ViewModel.ImportThemeAsync(path);
        }
    }

    private async void OnExportTheme(object sender, RoutedEventArgs e)
    {
        if (await PickSaveAsync("notchflow-theme") is { } path)
        {
            await ViewModel.ExportThemeAsync(path);
        }
    }

    private async Task<string?> PickOpenAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".json");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    private async Task<string?> PickSaveAsync(string suggestedName)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add("JSON", [".json"]);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
