using FontWeight = global::Windows.UI.Text.FontWeight;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Last line of defence for UI callbacks. An exception escaping a DispatcherQueue callback or timer tick terminates
/// a WinUI process (stowed exception), so widget and Studio callbacks run through here: the error is written to
/// ui-errors.log in the log folder and that one update is skipped, instead of taking the island down.
/// </summary>
public static class UiGuard
{
    private static readonly Lock Gate = new();

    public static string? LogFile { get; set; }

    /// <summary>Diagnostic tracing of island state changes, on when NOTCHFLOW_UI_TRACE=1 is set.</summary>
    public static bool TraceEnabled { get; } = Environment.GetEnvironmentVariable("NOTCHFLOW_UI_TRACE") == "1";

    public static void Trace(string message)
    {
        if (TraceEnabled && LogFile is not null)
        {
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(LogFile, $"{DateTimeOffset.Now:O} trace: {message}{Environment.NewLine}");
                }
            }
            catch (IOException)
            {
            }
        }
    }

    public static void Run(Action action, string where)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Report(ex, where);
        }
    }

    public static void Report(Exception ex, string where)
    {
        System.Diagnostics.Debug.WriteLine($"[NotchFlow UI] {where}: {ex}");
        if (LogFile is null)
        {
            return;
        }
        try
        {
            lock (Gate)
            {
                var info = new FileInfo(LogFile);
                if (info.Exists && info.Length > 512 * 1024)
                {
                    File.WriteAllText(LogFile, string.Empty); // bounded: never grows without limit
                }
                File.AppendAllText(LogFile, $"{DateTimeOffset.Now:O} {where}: {ex}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Shared state every widget view needs. One instance per window.</summary>
public sealed class WidgetContext
{
    private readonly Dictionary<string, BitmapImage> _art = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);

    public WidgetContext(AppServices services, DispatcherQueue dispatcher, UiPalette palette, bool reducedMotion)
    {
        S = services;
        Dispatcher = dispatcher;
        Palette = palette;
        ReducedMotion = reducedMotion;
    }

    public bool Simulated { get; init; }
    public bool Preview { get; init; }
    public AppServices S { get; }
    public DispatcherQueue Dispatcher { get; }
    public UiPalette Palette { get; set; }
    public Core.Theming.ResolvedMaterial? Material { get; set; }
    public bool ReducedMotion { get; set; }
    public NotchFlowSettings Settings => S.Settings.Current;
    public WorkspaceProfile Profile => Settings.Workspace.Active;

    /// <summary>Accent colour extracted from each decoded cover.</summary>
    public Dictionary<string, Core.Theming.ColorToken?> ArtworkAccents { get; } = new(StringComparer.Ordinal);

    /// <summary>Latest artwork state from the media module (kept so views created later start correct).</summary>
    public Modules.Media.MediaArtworkChanged? LatestArtwork { get; set; }

    /// <summary>Called when a control in the view starts or ends a drag (slider), to lock the island open.</summary>
    public Action<bool>? Interacting { get; set; }

    /// <summary>Asks the island to open the contextual detail of a widget.</summary>
    public Action<string>? ExpandWidget { get; set; }

    /// <summary>Raised by views when their content size changes, so the island can re-measure.</summary>
    public Action? ContentChanged { get; set; }

    /// <summary>Asks the host to open Settings optionally focused on a page/widget id.</summary>
    public Action<string?>? OpenSettings { get; set; }

    /// <summary>Decoded album art, bounded (the bytes are already bounded in the ArtworkCache).</summary>
    public async Task<BitmapImage?> ArtworkAsync(string key)
    {
        if (_art.TryGetValue(key, out var cached))
        {
            return cached;
        }
        if (!S.Artwork.TryGet(key, out var bytes))
        {
            return null;
        }
        var (image, accent, _) = await Island.ArtworkLoader.LoadAsync(bytes);
        if (image is null)
        {
            return null;
        }
        ArtworkAccents[key] = accent;
        if (_art.Count >= 12)
        {
            ArtworkAccents.Remove(_art.Keys.First());
            _art.Remove(_art.Keys.First());
        }
        _art[key] = image;
        return image;
    }

    /// <summary>Application icon from the executable, cached per path. Null when Windows has none.</summary>
    public async Task<ImageSource?> AppIconAsync(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath))
        {
            return null;
        }
        if (_icons.TryGetValue(exePath, out var cached))
        {
            return cached;
        }
        ImageSource? result = null;
        try
        {
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(exePath);
            using var thumb = await file.GetThumbnailAsync(global::Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 32);
            if (thumb is not null)
            {
                var bmp = new BitmapImage();
                await bmp.SetSourceAsync(thumb);
                result = bmp;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or FileNotFoundException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
        }
        if (_icons.Count > 96)
        {
            _icons.Clear();
        }
        _icons[exePath] = result;
        return result;
    }
}

/// <summary>
/// Base for every widget view. Views are built in code (type-checked, no runtime XAML parsing) and refresh only when
/// their data changes. Data demand is registered while the view is loaded and released when it unloads, so a hidden
/// widget costs nothing.
/// </summary>
public abstract partial class WidgetView : UserControl
{
    private readonly List<IDisposable> _subscriptions = [];

    protected WidgetView(WidgetContext ctx, WidgetDescriptor descriptor, WidgetPresentation mode)
    {
        Ctx = ctx;
        Descriptor = descriptor;
        Mode = mode;
        Config = ctx.Profile.ConfigFor(descriptor.Id);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        AutomationProperties.SetName(this, descriptor.Name);
    }

    protected WidgetContext Ctx { get; }
    public WidgetDescriptor Descriptor { get; }
    public WidgetPresentation Mode { get; }
    protected WidgetConfig Config { get; }
    protected UiPalette P => Ctx.Palette;
    protected SolidColorBrush AccentBrush => P.AccentFor(Descriptor, Config);
    protected bool IsCompact => Mode == WidgetPresentation.Compact;
    protected bool IsExpanded => Mode == WidgetPresentation.Expanded;
    protected WidgetSize CardSize => Config.Size ?? Descriptor.DefaultSize;
    protected bool IsLargeCard => Mode == WidgetPresentation.Expanded || CardSize is WidgetSize.Wide or WidgetSize.Large;

    /// <summary>Text size, honouring the per-widget override and accessibility text scale.</summary>
    protected double Fs(double size) => (Config.Appearance.FontSize is { } f ? size * f / 13 : size) * Ctx.Settings.Accessibility.TextScale;

    protected FontWeight Weight(FontWeight fallback) => Ui.Weight(Config.Appearance.FontWeight, fallback);

    /// <summary>Re-reads data and updates the visuals. Always called on the UI thread.</summary>
    public abstract void Refresh();

    /// <summary>Registers data demand and events. Returned tokens are disposed on unload.</summary>
    protected virtual IEnumerable<IDisposable> Subscribe() => [];

    /// <summary>Subscribes to a polling source with visible demand; refreshes on each update.</summary>
    protected IEnumerable<IDisposable> Watch<T>(PollingSource<T> source) where T : class
    {
        void Handler(object? s, T e) => OnUi(Refresh);
        void Health(object? s, SourceHealth h) => OnUi(Refresh);
        source.Updated += Handler;
        source.HealthChanged += Health;
        yield return new ActionDisposable(() =>
        {
            source.Updated -= Handler;
            source.HealthChanged -= Health;
        });
        yield return source.Request(SamplingDemand.Visible);
    }

    protected IDisposable Every(TimeSpan interval, Action tick)
    {
        var timer = Ctx.Dispatcher.CreateTimer();
        timer.Interval = interval;
        timer.Tick += (_, _) => UiGuard.Run(tick, Descriptor.Id + " timer");
        timer.Start();
        return new ActionDisposable(timer.Stop);
    }

    protected void OnUi(Action action) => Ctx.Dispatcher.TryEnqueue(() =>
    {
        if (IsLoaded)
        {
            UiGuard.Run(action, Descriptor.Id + " refresh");
        }
    });

    /// <summary>A labelled "unavailable" state: what is missing and why, never a fake value.</summary>
    protected UIElement Unavailable(string reason) => Ui.Column(Ui.S1,
        Ui.Row(Ui.S2, Ui.Icon("\uE946", 14, P.TextSecondary), Ui.Text("Unavailable", Fs(13), P.Text, FontWeights.SemiBold)),
        Ui.Text(reason, Fs(12), P.TextSecondary, wrap: true, maxLines: 3));

    /// <summary>Card header: icon, name and an optional trailing element.</summary>
    protected Grid Header(UIElement? trailing = null)
    {
        var left = Ui.Row(Ui.S2,
            Config.Appearance.ShowIcon ? Ui.Icon(Descriptor.Glyph, Config.Appearance.IconSize ?? 14, AccentBrush) : new Border(),
            Config.Appearance.ShowLabel ? Ui.Text(Descriptor.Name, Fs(13), P.TextSecondary, FontWeights.SemiBold) : new Border());
        return Ui.Grid2(left, trailing ?? new Border());
    }

    private void Attach()
    {
        Detach();
        try
        {
            _subscriptions.AddRange(Subscribe());
        }
        catch (Exception ex)
        {
            UiGuard.Report(ex, Descriptor.Id + " subscribe");
        }
        UiGuard.Run(Refresh, Descriptor.Id + " first refresh");
    }

    private void Detach()
    {
        foreach (var s in _subscriptions)
        {
            s.Dispose();
        }
        _subscriptions.Clear();
    }

    protected sealed class ActionDisposable(Action action) : IDisposable
    {
        private Action? _action = action;
        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }
}

/// <summary>Creates the view for a widget in a given presentation.</summary>
public static class WidgetFactory
{
    public static double DetailWidth(Core.Settings.NotchFlowSettings _settings, string? id)
    {
        var a = _settings.Appearance;
        var media = _settings.Widgets.Media;
        var natural = id switch
        {
            WidgetCatalog.Media => media.Layout switch
            {
                MediaLayoutPreset.ArtworkFocused => 360,
                MediaLayoutPreset.Compact or MediaLayoutPreset.MinimalHorizontal => 420,
                MediaLayoutPreset.WideBanner => 560,
                _ => 460,
            },
            WidgetCatalog.Apps or WidgetCatalog.Docker or WidgetCatalog.Cpu or WidgetCatalog.Memory or WidgetCatalog.Storage
                or WidgetCatalog.Network or WidgetCatalog.Gpu or WidgetCatalog.Git or WidgetCatalog.DevServers => 480,
            WidgetCatalog.Weather => 440,
            WidgetCatalog.Clock => _settings.Widgets.Clock.Style switch
            {
                ClockStyle.Flip or ClockStyle.Weather or ClockStyle.Developer or ClockStyle.Orbital => 400,
                ClockStyle.Celestial or ClockStyle.Analog or ClockStyle.Gradient => 380,
                _ => 360,
            },
            _ => a.ExpandedWidth,
        };
        return Math.Clamp(Math.Max(natural, a.ExpandedWidth), a.ActiveWidth, Math.Max(a.ActiveWidth, _settings.Workspace.MaxWidth));
    }

    public static bool HasSample(string id) => id is WidgetCatalog.Media or WidgetCatalog.Clock or WidgetCatalog.Weather or WidgetCatalog.Volume
        or WidgetCatalog.Cpu or WidgetCatalog.Gpu or WidgetCatalog.Memory or WidgetCatalog.Storage or WidgetCatalog.Network;

    public static WidgetView Create(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) => d.Id switch
    {
        WidgetCatalog.Media => new MediaWidget(ctx, d, mode),
        WidgetCatalog.Weather => new WeatherWidget(ctx, d, mode),
        WidgetCatalog.Clock => new ClockWidget(ctx, d, mode),
        WidgetCatalog.Timer => new TimerWidget(ctx, d, mode),
        WidgetCatalog.Volume => new VolumeWidget(ctx, d, mode),
        WidgetCatalog.Battery => new BatteryWidget(ctx, d, mode),
        WidgetCatalog.Brightness => new BrightnessWidget(ctx, d, mode),
        WidgetCatalog.Cpu => new CpuWidget(ctx, d, mode),
        WidgetCatalog.Memory => new MemoryWidget(ctx, d, mode),
        WidgetCatalog.Gpu => new GpuWidget(ctx, d, mode),
        WidgetCatalog.Storage => new StorageWidget(ctx, d, mode),
        WidgetCatalog.Network => new NetworkWidget(ctx, d, mode),
        WidgetCatalog.Apps => new AppsWidget(ctx, d, mode),
        WidgetCatalog.Docker => new DockerWidget(ctx, d, mode),
        WidgetCatalog.DevServers => new DevServersWidget(ctx, d, mode),
        WidgetCatalog.Git => new GitWidget(ctx, d, mode),
        _ => throw new ArgumentOutOfRangeException(nameof(d), d.Id, "No view for widget."),
    };

    /// <summary>Grid cells a workspace card spans (columns, rows).</summary>
    public static (int Columns, int Rows) Span(WidgetSize size) => size switch
    {
        WidgetSize.Small => (1, 1),
        WidgetSize.Medium => (2, 1),
        WidgetSize.Wide => (4, 1),
        WidgetSize.Large => (4, 2),
        _ => (2, 1),
    };
}
