using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Core.Theming;
using NotchFlow.Motion;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Visuals;
using NotchFlow.UI.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Settings;

/// <summary>What the desktop simulation is showing. Everything here is sample data and is labelled as such.</summary>
public enum PreviewScenario
{
    Clock,
    Music,
    Volume,
    TimerDone,
    Weather,
    HighCpu,
    Docker,
    BuildNotice,
}

/// <summary>
/// Desktop simulation for the Settings Studio. A small desktop (dark or light wallpaper) with the island drawn using
/// the same tokens, notch geometry, size rules and spring motion as the real one, so changes show immediately.
/// Content is clearly labelled sample data; the real island always uses live data.
/// </summary>
public sealed partial class IslandPreview : UserControl
{
    private readonly Grid _desktop = new() { CornerRadius = new CornerRadius(16) };
    private readonly Grid _wallpaperDecor = new() { IsHitTestVisible = false };
    private readonly Canvas _canvas = new();
    private readonly Grid _shape = new() { BorderThickness = new Thickness(1) };
    private readonly GlassOpticalLayer _optical = new();
    private readonly ContentControl _content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Padding = new Thickness(12, 0, 12, 0) };
    private readonly ScaleTransform _scale = new();
    private readonly TextBlock _caption = new();
    private IslandShapeAnimator? _animator;
    private NotchFlowSettings _settings = NotchFlowSettings.Default;
    private DesignTokens _t = ThemeCatalog.Preview(ThemeKind.Obsidian);
    private ResolvedMaterial _material = MaterialCatalog.Resolve(NotchFlowSettings.Default.Appearance, ThemeCatalog.Preview(ThemeKind.Obsidian), null, false, false);
    private UiPalette _p;
    private IslandState _state = IslandState.Compact;
    private PreviewScenario _scenario = PreviewScenario.Music;
    private bool _lightDesktop;
    private double _zoom = 1;
    private DateTime _last;
    private bool _running;

    private readonly AppServices _services;
    private readonly TextBlock _label;
    private bool _live;
    private bool _actual;
    private bool _large;
    private double _idleWidth = 160, _idleHeight = 38;
    private double _detailHeight = 260;
    private double _workspaceWidth = 560, _workspaceHeight = 260;
    private string? _detail;
    public void SetLive(bool live) { _live = live; BuildContent(); Retarget(TransitionKind.None, true); }
    public void SetActualSize(bool actual) { _actual = actual; Retarget(TransitionKind.None, true); }

    public IslandPreview(AppServices services)
    {
        _services = services;
        _p = new UiPalette(_t);
        _shape.Children.Add(_optical);
        _shape.Children.Add(_content);
        _canvas.Children.Add(_shape);
        _canvas.RenderTransform = _scale;

        var badge = new Border
        {
            Child = _label = Ui.Text("SIMULATED PREVIEW", 9, new SolidColorBrush(Microsoft.UI.Colors.White), FontWeights.SemiBold),
            Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(120, 0, 0, 0)),
            Padding = new Thickness(8, 3, 8, 3),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(10),
        };
        _desktop.Children.Add(_wallpaperDecor);
        _desktop.Children.Add(_canvas);
        _desktop.Children.Add(badge);
        _desktop.Height = 210;
        Content = _desktop;
        AutomationProperties.SetName(this, "Simulated island preview with sample data");

        _desktop.PointerMoved += (_, e) =>
        {
            if (_state != IslandState.CursorFollowing) return;
            var point = e.GetCurrentPoint(_desktop).Position;
            Canvas.SetLeft(_shape, Math.Clamp(point.X / _scale.ScaleX - _shape.Width / 2, 0, Math.Max(0, _desktop.ActualWidth / _scale.ScaleX - _shape.Width)));
            Canvas.SetTop(_shape, Math.Clamp(point.Y / _scale.ScaleY, 0, Math.Max(0, _desktop.Height / _scale.ScaleY - _shape.Height)));
        };
        _shape.Tapped += (_, e) =>
        {
            if (_state == IslandState.Workspace) return;
            for (var source = e.OriginalSource as DependencyObject; source != null && source != _shape; source = VisualTreeHelper.GetParent(source))
                if (source is Button or Slider or ComboBox) return;
            ShowState(_state switch
        {
            IslandState.Compact => IslandState.Active,
            IslandState.Active => IslandState.Expanded,
            _ => IslandState.Compact,
        }); };
        SizeChanged += (_, _) => Retarget(TransitionKind.None, snap: true);
        Unloaded += (_, _) => Stop();
        ApplyWallpaper();
    }

    public IslandState State => _state;

    public PreviewScenario Scenario => _scenario;

    private bool _highContrast;
    private bool _systemReduced;

    public void Apply(NotchFlowSettings settings, bool highContrast, bool systemReducedMotion)
    {
        settings = settings.ForDisplay();
        _settings = settings;
        _highContrast = highContrast;
        _systemReduced = systemReducedMotion;
        var hc = highContrast && settings.Accessibility.FollowHighContrast;
        var baseTokens = ThemeCatalog.Resolve(settings.Appearance, hc);
        if (!highContrast && settings.Workspace.Active.Accent is { } hex)
            baseTokens = baseTokens with { Accent = ThemeCatalog.LegibleAccent(ColorToken.FromHex(hex), baseTokens.Surface) };
        var sampleArtAccent = !_live && _scenario == PreviewScenario.Music ? ColorToken.FromHex("#F472B6") : (ColorToken?)null;
        _material = MaterialCatalog.Resolve(settings.Appearance, baseTokens, sampleArtAccent, hc, _services.Commands.IsSafeMode);
        _t = MaterialCatalog.AdaptTokens(baseTokens, _material);
        _p = new UiPalette(_t);

        _shape.Background = GlassMaterialRenderer.CreateSurfaceBrush(_material, sampleArtAccent, settings.Appearance.UseArtworkAccent);
        _shape.BorderBrush = GlassMaterialRenderer.CreatePerimeterStroke(_material);
        _optical.Apply(_material, GlassMaterialRenderer.ToColor(_material.BaseTint.WithAlpha(_material.SurfaceAlpha)));
        var profile = MotionProfile.Resolve(settings.Motion, systemReducedMotion);
        if (_animator is null)
        {
            _animator = new IslandShapeAnimator(Target(), profile);
        }
        else
        {
            _animator.SetProfile(profile);
        }
        BuildContent();
        Retarget(TransitionKind.Hover, snap: false);
    }

    public void InspectWidget(string id)
    {
        if (!WidgetFactory.HasSample(id) && !_live) return;
        _detail = id;
        ShowState(IslandState.Expanded);
    }

    public void ShowState(IslandState state)
    {
        var kind = state switch
        {
            IslandState.Expanded or IslandState.Workspace => TransitionKind.Expand,
            IslandState.Active => _state is IslandState.Expanded or IslandState.Workspace ? TransitionKind.Collapse : TransitionKind.Grow,
            _ => TransitionKind.Collapse,
        };
        _state = state;
        Apply(_settings, _highContrast, _systemReduced);
        Retarget(kind, snap: false);
    }

    public void Simulate(PreviewScenario scenario)
    {
        _detail = null;
        _scenario = scenario;
        if (_state is IslandState.Compact && scenario is not PreviewScenario.Clock)
        {
            _state = IslandState.Active; // a new activity grows the island, as it would live
        }
        BuildContent();
        Retarget(TransitionKind.Grow, snap: false);
    }

    public void SetEnvironment(bool light)
    {
        _lightDesktop = light;
        ApplyWallpaper();
    }

    public void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.5, 1.25);
        Retarget(TransitionKind.None, snap: true);
    }

    public void SetLarge(bool large)
    {
        _large = large;
        Retarget(TransitionKind.None, true);
    }

    public void Stop()
    {
        if (_running)
        {
            CompositionTarget.Rendering -= OnRendering;
            _running = false;
        }
    }

    private void ApplyWallpaper()
    {
        var brush = new LinearGradientBrush { StartPoint = new global::Windows.Foundation.Point(0, 0), EndPoint = new global::Windows.Foundation.Point(1, 1) };
        _wallpaperDecor.Children.Clear();
        if (_lightDesktop)
        {
            brush.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0xDF, 0xE8, 0xFA), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0xF5, 0xE6, 0xF7), Offset = 0.55 });
            brush.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0xD8, 0xF1, 0xF8), Offset = 1 });
            _wallpaperDecor.Children.Add(new Ellipse
            {
                Width = 220, Height = 90,
                Fill = new SolidColorBrush(global::Windows.UI.Color.FromArgb(110, 0x93, 0xC5, 0xFD)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-60, 4, 0, 0),
            });
        }
        else
        {
            brush.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0x16, 0x1B, 0x38), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0x0C, 0x10, 0x1D), Offset = 0.5 });
            brush.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0x26, 0x15, 0x3B), Offset = 1 });
            // Subtle iridescent prism ribbons behind the island so glass translucency & frost are clearly visible
            _wallpaperDecor.Children.Add(new Ellipse
            {
                Width = 240, Height = 86,
                Fill = new SolidColorBrush(global::Windows.UI.Color.FromArgb(85, 0x8B, 0x5C, 0xF6)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-80, 2, 0, 0),
            });
            _wallpaperDecor.Children.Add(new Ellipse
            {
                Width = 200, Height = 74,
                Fill = new SolidColorBrush(global::Windows.UI.Color.FromArgb(72, 0x14, 0xB8, 0xA6)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(90, 12, 0, 0),
            });
            _wallpaperDecor.Children.Add(new Ellipse
            {
                Width = 170, Height = 64,
                Fill = new SolidColorBrush(global::Windows.UI.Color.FromArgb(64, 0xEC, 0x48, 0x99)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(10, 28, 0, 0),
            });
        }
        _desktop.Background = brush;
    }

    private (double W, double H) NaturalSize()
    {
        var a = _settings.Appearance;
        return _state switch
        {
            IslandState.Workspace => (Math.Min(_workspaceWidth, _settings.Workspace.MaxWidth), Math.Min(_workspaceHeight, _settings.Workspace.MaxHeight)),
            IslandState.Expanded => (WidgetFactory.DetailWidth(_settings, DetailId), _detailHeight),
            IslandState.Active => (a.ActiveWidth, a.CompactHeight),
            _ => (_idleWidth, _idleHeight),
        };
    }

    private IslandFrame Target()
    {
        var (nw, nh) = NaturalSize();
        _desktop.Height = _large ? 430 : _state is IslandState.Expanded or IslandState.Workspace ? 310 : 140;
        var viewport = ActualWidth > 40 ? ActualWidth : 364;
        var scale = _actual ? 1 : Math.Min(_zoom, Math.Min((viewport - 24) / nw, (_desktop.Height - 42) / nh));
        _scale.ScaleX = _scale.ScaleY = Math.Max(0.1, scale);
        var w = nw;
        var h = nh;
        const double fit = 1;
        var a = _settings.Appearance;
        var activeShape = _state is IslandState.Expanded or IslandState.Workspace ? a.ExpandedShape : a.CompactShape;
        var topY = activeShape == NotchShape.TopAttachedNotch ? 0 : 10;
        var radius = _state is IslandState.Expanded or IslandState.Workspace
            ? NotchGeometry.ExpandedRadius(a.ExpandedShape, h, a.ExpandedCornerRadius * fit)
            : NotchGeometry.Radius(a.CompactShape, h, a.CornerRadius * fit);
        var width = viewport / _scale.ScaleX;
        return new IslandFrame((width - w) / 2, topY, w, h, radius, 1, 1);
    }

    private void Retarget(TransitionKind kind, bool snap)
    {
        if (_animator is null)
        {
            return;
        }
        _shape.Visibility = _state == IslandState.Hidden ? Visibility.Collapsed : Visibility.Visible;
        if (_state == IslandState.Hidden) { Stop(); _content.Content = null; return; }
        if (snap || StudioMotion.Reduced)
        {
            _animator.Snap(Target());
            Render(_animator.Current);
            return;
        }
        _animator.AnimateTo(Target(), kind);
        if (!_running)
        {
            _running = true;
            _last = DateTime.UtcNow;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void OnRendering(object? sender, object e)
    {
        var now = DateTime.UtcNow;
        var dt = (now - _last).TotalSeconds;
        _last = now;
        var moving = _animator!.Tick(dt);
        Render(_animator.Current);
        if (!moving)
        {
            Stop();
        }
    }

    private void Render(IslandFrame f)
    {
        var activeShape = _state is IslandState.Expanded or IslandState.Workspace ? _settings.Appearance.ExpandedShape : _settings.Appearance.CompactShape;
        var topAttached = activeShape == NotchShape.TopAttachedNotch;
        var cr = GlassMaterialRenderer.ResolveCornerRadius(activeShape, f.CornerRadius);
        Canvas.SetLeft(_shape, f.X);
        Canvas.SetTop(_shape, f.Y);
        _shape.Width = Math.Max(0, f.Width);
        _shape.Height = Math.Max(0, f.Height);
        _shape.CornerRadius = cr;
        _shape.Opacity = f.Opacity;
        _optical.UpdateCornerRadius(cr, topAttached);
    }

    // ---- Sample content -----------------------------------------------------------------------------------------

    private void BuildContent()
    {
        var p = _p;
        _label.Text = _live ? "LIVE · READ ONLY" : "SIMULATED PREVIEW";
        var fs = _t.FontSize;
        var mono = _settings.Appearance.CompactShape == NotchShape.DeveloperStrip;
        _content.FontFamily = new FontFamily(mono ? Ui.MonoFont : _t.FontFamily);
        var clock = Ui.Text(NotchFlow.Core.Widgets.ClockFormatter.Read(DateTimeOffset.UtcNow, _settings.Widgets.Clock).Time, fs, p.Text, FontWeights.SemiBold, tabular: true);

        var live = _services.Scheduler.Current.Primary;
        if (_state is IslandState.Compact or IslandState.Idle or IslandState.CursorFollowing)
        {
            if (_settings.Appearance.FocusGaming.Enabled)
            {
                var hud = new FocusHudStrip(Context()) { IsHitTestVisible = false };
                hud.Refresh();
                _content.Content = Center(hud);
                hud.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                _idleWidth = Math.Max(160, Math.Ceiling(hud.DesiredSize.Width) + 28);
                _idleHeight = Math.Max(30, Math.Ceiling(hud.DesiredSize.Height) + 10);
                return;
            }
            var idle = _settings.Workspace.Active.IdleWidget;
            var d = WidgetCatalog.Find(idle)!;
            if (!_live && idle is not (WidgetCatalog.Clock or WidgetCatalog.Weather) ||
                _live && !_services.Modules.States.Any(m => m.Manifest.Id == d.ModuleId && m.Status == Core.Modules.ModuleStatus.Running))
                d = WidgetCatalog.Find(WidgetCatalog.Clock)!;
            var compact = WidgetFactory.Create(Context(), d, WidgetPresentation.Compact);
            compact.IsHitTestVisible = false;
            if (d.Id is not (WidgetCatalog.Clock or WidgetCatalog.Weather)) compact.IsEnabled = false;
            compact.Refresh();
            _content.Content = Center(compact);
            compact.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            _idleWidth = _settings.Widgets.Clock.AutoWidth ? Math.Max(80, Math.Ceiling(compact.DesiredSize.Width) + 40) : _settings.Appearance.CompactWidth;
            _idleHeight = Math.Max(_settings.Appearance.CompactHeight, Math.Ceiling(compact.DesiredSize.Height) + 12);
            return;
        }
        UIElement body = _state switch
        {
            IslandState.Workspace => Workspace(p),
            IslandState.Expanded => Expanded(p, fs),
            IslandState.Active when _live => Center(Ui.Row(Ui.S2, Ui.Icon(live?.IconGlyph ?? "\uE823", 14, p.Accent),
                Ui.Text(live?.Title ?? clock.Text, fs, p.Text, FontWeights.SemiBold))),
            IslandState.Active => Center(Ui.Row(Ui.S2, Leading(p, 22), Ui.Text(Title, fs, p.Text, FontWeights.SemiBold), Ui.Text(Subtitle, fs - 1.5, p.TextSecondary))),
            _ => Center(Ui.Row(Ui.S2, _settings.Widgets.Clock.ShowIcon ? Ui.Icon("\uE823", 13, p.Accent) : new Border(), clock)),
        };
        _content.Content = body;
        if (_state == IslandState.Expanded)
        {
            body.Measure(new global::Windows.Foundation.Size(WidgetFactory.DetailWidth(_settings, DetailId) - 28, double.PositiveInfinity));
            _detailHeight = Math.Clamp(body.DesiredSize.Height + 12, 100, _settings.Workspace.MaxHeight);
        }
        _caption.Text = $"{Studio.Humanize(_state.ToString())} · {Studio.Humanize(_scenario.ToString())} (sample data)";
    }

    private string Title => _scenario switch
    {
        PreviewScenario.Weather => "Weather",
        PreviewScenario.Music => "Midnight Drive",
        PreviewScenario.Volume => "Volume",
        PreviewScenario.TimerDone => "Focus session complete",
        PreviewScenario.HighCpu => "CPU 92%",
        PreviewScenario.Docker => "1 container unhealthy",
        PreviewScenario.BuildNotice => "Build succeeded",
        _ => ClockFormatter.Read(DateTimeOffset.Now, _settings.Widgets.Clock).Time,
    };

    private string Subtitle => _scenario switch
    {
        PreviewScenario.Weather => "22°C",
        PreviewScenario.Music => "Sample Artist",
        PreviewScenario.Volume => "64%",
        PreviewScenario.TimerDone => "25:00",
        PreviewScenario.HighCpu => "sustained 30 s",
        PreviewScenario.Docker => "api-gateway",
        PreviewScenario.BuildNotice => "web-app · 42 s",
        _ => ClockFormatter.Read(DateTimeOffset.Now, _settings.Widgets.Clock).Date,
    };

    private UIElement Leading(UiPalette p, double size) => _scenario switch
    {
        PreviewScenario.Weather => NotchFlow.UI.Visuals.WeatherVisuals.DrawCondition(
            2, false, size, _settings.Widgets.Weather.Style,
            _settings.Widgets.Weather.Animated && !StudioMotion.Reduced && !_settings.Appearance.DisableAdvancedEffects),
        PreviewScenario.Music => Art(size),
        PreviewScenario.Volume => Ui.Icon("\uE767", 13, p.Accent),
        PreviewScenario.TimerDone => Ui.Icon("\uE916", 13, p.Success),
        PreviewScenario.HighCpu => Ui.Icon("\uE950", 13, UiPalette.Hex("#A78BFA")),
        PreviewScenario.Docker => Ui.Icon("\uE7B8", 13, p.Error),
        PreviewScenario.BuildNotice => Ui.Icon("\uE73E", 13, p.Success),
        _ => Ui.Icon("\uE823", 13, p.Accent),
    };



    private static Border Art(double size)
    {
        var g = new LinearGradientBrush { StartPoint = new global::Windows.Foundation.Point(0, 0), EndPoint = new global::Windows.Foundation.Point(1, 1) };
        g.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0xF4, 0x72, 0xB6), Offset = 0 });
        g.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(255, 0x60, 0xA5, 0xFA), Offset = 1 });
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.2), Background = g };
    }

    private string? DetailId => _detail ?? _scenario switch
    {
        PreviewScenario.Weather => WidgetCatalog.Weather,
        PreviewScenario.Music => WidgetCatalog.Media,
        PreviewScenario.Clock => WidgetCatalog.Clock,
        PreviewScenario.HighCpu => WidgetCatalog.Cpu,
        PreviewScenario.Volume => WidgetCatalog.Volume,
        PreviewScenario.Docker => WidgetCatalog.Docker,
        PreviewScenario.TimerDone => WidgetCatalog.Timer,
        _ => null,
    };

    private WidgetContext Context() => new(_services, DispatcherQueue, _p, StudioMotion.Reduced)
    {
        Preview = true, Simulated = !_live,
        Material = _material,
        ExpandWidget = id => { _detail = id; ShowState(IslandState.Expanded); },
        ContentChanged = () => DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || _state != IslandState.Expanded || _content.Content is not FrameworkElement body) return;
            body.InvalidateMeasure();
            body.Measure(new global::Windows.Foundation.Size(WidgetFactory.DetailWidth(_settings, DetailId) - 28, double.PositiveInfinity));
            var next = Math.Clamp(body.DesiredSize.Height + 12, 100, _settings.Workspace.MaxHeight);
            if (Math.Abs(next - _detailHeight) < 1) return;
            _detailHeight = next;
            Retarget(TransitionKind.Hover, false);
        }),
    };

    private StackPanel Expanded(UiPalette p, double fs)
    {
        var descriptor = DetailId is { } id ? WidgetCatalog.Find(id) : null;
        var header = Ui.Grid2(Ui.Row(Ui.S2, Ui.Icon(descriptor?.Glyph ?? "\uE73E", 14, p.Accent), Ui.Text(descriptor?.Name ?? Title, fs, p.Text, FontWeights.SemiBold)),
            Ui.Row(Ui.S1, Ui.Pill("Workspace", p, () => ShowState(IslandState.Workspace), glyph: "\uF0E2")));
        UIElement detail;
        if (descriptor is not null && (_live || WidgetFactory.HasSample(descriptor.Id)))
        {
            var widget = WidgetFactory.Create(Context(), descriptor, WidgetPresentation.Expanded);
            widget.IsHitTestVisible = !_live && descriptor.Id == WidgetCatalog.Volume;
            if (_live && descriptor.Id is not (WidgetCatalog.Clock or WidgetCatalog.Media)) widget.IsEnabled = false;
            widget.Refresh();
            detail = widget;
        }
        else detail = _scenario switch
        {
            PreviewScenario.HighCpu => Ui.Column(Ui.S2, Ui.Text("92%", 28, p.Text, FontWeights.SemiBold, tabular: true), Spark(p, UiPalette.Hex("#A78BFA"))),
            PreviewScenario.Docker => Ui.Column(Ui.S2,
                Ui.Grid2(Ui.Text("api-gateway", 13, p.Text, FontWeights.SemiBold), Ui.Status("Unhealthy", p.Error, p)),
                Ui.Grid2(Ui.Text("postgres", 13, p.Text, FontWeights.SemiBold), Ui.Status("Healthy", p.Success, p))),
            PreviewScenario.Volume => Progress(p, 0.64, "0", "100"),
            _ => Ui.Column(Ui.S1, Ui.Text(Title, 26, p.Text, FontWeights.SemiBold, tabular: true), Ui.Text(Subtitle, 13, p.TextSecondary)),
        };
        var col = Ui.Column(Ui.S3, header, detail);
        col.Padding = new Thickness(4, 10, 4, 10);
        return col;
    }

    private static StackPanel Progress(UiPalette p, double value, string left, string right)
    {
        var track = new Grid { Height = 3, Width = 180, Background = p.Interactive, CornerRadius = new CornerRadius(2) };
        track.Children.Add(new Border { Width = 180 * value, HorizontalAlignment = HorizontalAlignment.Left, Background = p.Accent, CornerRadius = new CornerRadius(2) });
        return Ui.Row(Ui.S2, Ui.Text(left, 10, p.TextSecondary, tabular: true), track, Ui.Text(right, 10, p.TextSecondary, tabular: true));
    }

    private static Polyline Spark(UiPalette p, Brush brush)
    {
        double[] v = [30, 34, 31, 45, 52, 61, 70, 78, 86, 92, 90, 93, 92];
        var pl = new Polyline { Stroke = brush, StrokeThickness = 2, Height = 40, Width = 200 };
        for (var i = 0; i < v.Length; i++)
        {
            pl.Points.Add(new global::Windows.Foundation.Point(i * (200.0 / (v.Length - 1)), 40 - (v[i] * 0.4)));
        }
        _ = p;
        return pl;
    }

    private WorkspacePanel Workspace(UiPalette p)
    {
        var panel = new WorkspacePanel(Context(), () => false, () => ShowState(IslandState.Compact),
            () => _services.Commands.OpenSettings("WidgetStudio"));
        panel.Rebuild();
        _workspaceWidth = Math.Clamp(panel.PreferredWidth, _settings.Appearance.ExpandedWidth, _settings.Workspace.MaxWidth);
        _workspaceHeight = Math.Clamp(panel.PreferredHeight, 140, _settings.Workspace.MaxHeight);
        return panel;
    }

    private static FrameworkElement Center(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }

    /// <summary>A description of what is showing, for the caption under the preview.</summary>
    public TextBlock Caption => _caption;
}
