using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using NotchFlow.Core;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Events;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Infrastructure;
using NotchFlow.Infrastructure.Caching;
using NotchFlow.Infrastructure.Configuration;
using NotchFlow.Infrastructure.Logging;
using NotchFlow.Infrastructure.Updates;
using NotchFlow.Modules;
using NotchFlow.Modules.Media;
using NotchFlow.UI;
using NotchFlow.UI.Island;
using NotchFlow.UI.Settings;
using NotchFlow.Windows.Apps;
using NotchFlow.Windows.Audio;
using NotchFlow.Windows.Display;
using NotchFlow.Windows.Media;
using NotchFlow.Windows.Power;
using NotchFlow.Windows.Shell;

namespace NotchFlow.App;

/// <summary>
/// Composition root and lifecycle owner. Runs as an ordinary per-user process (not a service):
/// one persistent island overlay, an on-demand settings window, optional tray icon, and global hotkeys.
/// Process lifetime is independent of any individual window closing.
/// </summary>
#pragma warning disable CA1001 // Resources are disposed explicitly during Exit().
public partial class App : Application, IAppCommands
#pragma warning restore CA1001
{
    private readonly LaunchOptions _launch;
#if DEBUG
    private readonly AppPaths _paths = new(Environment.GetEnvironmentVariable("NOTCHFLOW_TEST_ROOT"));
#else
    private readonly AppPaths _paths = new();
#endif
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly Queue<DateTimeOffset> _recentUiErrors = new();
    private DispatcherQueue _dispatcher = null!;
    private ServiceProvider? _provider;
    private NotchFlow.Infrastructure.Live.LiveDataHub? _live;
    private FileLoggerProvider? _fileLogs;
    private ILoggerFactory _loggers = null!;
    private ILogger _log = null!;
    private AppServices? _services;
    private IslandWindow? _island;
    private SettingsWindow? _settingsWindow;
    private bool _welcomePending;
    private HotkeyService? _hotkeys;
    private TrayIcon? _tray;
    private DispatcherQueueTimer? _healthyTimer;
    private DispatcherQueueTimer? _tempHideTimer;
    private CancellationTokenSource? _shutdownCts;
    private string? _registeredHotkeys;
    private string _hotkeyStatus = "All shortcuts active";
    private bool _paused;
    private bool _exiting;
    private bool _safeMode;
    private bool _started;

    public App(string[] args)
    {
        _launch = LaunchOptions.Parse(args);
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    public bool IsPaused => _paused;

    public bool IsSafeMode => _safeMode;

    public bool IsIslandHidden => _services?.Coordinator.State == IslandState.Hidden;

    public string HotkeyStatus => _hotkeyStatus;

    public string HealthSummary
    {
        get
        {
            if (_services is null)
            {
                return "Initializing…";
            }
            var states = _services.Modules.States;
            var running = states.Count(s => s.Status == ModuleStatus.Running);
            var faulted = states.Count(s => s.Status == ModuleStatus.Faulted);
            var unavailable = states.Count(s => s.Status == ModuleStatus.Unavailable);
            var uptime = DateTimeOffset.UtcNow - _startedAt;
            var mode = _safeMode ? "Safe mode" : _paused ? "Paused" : "Healthy";
            return $"{mode} · {running}/{states.Count} modules running"
                + (faulted > 0 ? $" · {faulted} faulted" : string.Empty)
                + (unavailable > 0 ? $" · {unavailable} unavailable" : string.Empty)
                + $" · uptime {(int)uptime.TotalMinutes}m {uptime.Seconds}s";
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _shutdownCts = new CancellationTokenSource();

        // 1. Initialize logging first.
        try
        {
            _paths.EnsureCreated();
            _fileLogs = new FileLoggerProvider(_paths.LogDirectory);
            _loggers = LoggerFactory.Create(b => b.AddProvider(_fileLogs).SetMinimumLevel(LogLevel.Information));
            _log = _loggers.CreateLogger("NotchFlow.App");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"NotchFlow logger initialization failed: {ex}");
            _loggers = LoggerFactory.Create(_ => { });
            _log = _loggers.CreateLogger("NotchFlow.App");
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            _log.LogCritical(e.ExceptionObject as Exception, "Fatal domain exception (terminating={IsTerminating})", e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _log.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        if (_launch.Exit)
        {
            Exit(); // "--exit" with no running instance: nothing to do
            return;
        }

        _safeMode = _launch.SafeMode || CrashGuard.Enter(_paths, _log);
        _welcomePending = new OnboardingStore(_paths).Claim(_safeMode);
        var firstRun = _welcomePending;

        try
        {
            await StartAsync(firstRun, _shutdownCts.Token);
            _started = true;
        }
        catch (Exception ex)
        {
            _log.LogCritical(ex, "Startup failed cleanly; shutting down to avoid hung background process");
            Exit();
            return;
        }

        // After 60 seconds of healthy uptime, clear accumulated crash count so isolated past issues don't stick.
        _healthyTimer = _dispatcher.CreateTimer();
        _healthyTimer.Interval = TimeSpan.FromSeconds(60);
        _healthyTimer.IsRepeating = false;
        _healthyTimer.Tick += (_, _) => CrashGuard.MarkHealthy(_paths);
        _healthyTimer.Start();

        if (_launch.Toggle)
        {
            ToggleIsland();
        }
        if (firstRun || _safeMode || (_launch.OpenSettings && !_launch.Background))
        {
            OpenSettings(_safeMode && _launch.Section is null ? "Troubleshooting" : _launch.Section);
        }
    }

    private async Task StartAsync(bool firstRun, CancellationToken ct)
    {
        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.0.0-dev";
        _log.LogInformation("NotchFlow {Version} starting (safeMode={SafeMode})", version, _safeMode);

        // 2. Load and validate configuration (never throws on corrupt files).
        var store = new SettingsStore(_paths, _loggers.CreateLogger<SettingsStore>());
        NotchFlowSettings settings;
        try
        {
            settings = await store.LoadAsync(ct);
            if (settings.Workspace.DefaultProfileId is { } defaultId && !_safeMode)
            {
                store.Update(x => x with { Workspace = x.Workspace with { ActiveProfileId = defaultId } });
                settings = store.Current;
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Falling back to default settings after load error");
            settings = NotchFlowSettings.Default;
        }

        // 3. Essential platform services (each isolated so missing capabilities cannot break startup).
        var monitors = new MonitorService();
        var preferences = new SystemPreferences(_loggers.CreateLogger<SystemPreferences>());

        // 4. Optional platform services — each initialized inside its own fault boundary.
        var power = CreateSafe(() => new PowerService(_loggers.CreateLogger<PowerService>()), "PowerService");
        var audio = CreateSafe(() => new AudioEndpointService(_loggers.CreateLogger<AudioEndpointService>()), "AudioEndpointService");
        var media = CreateSafe(() => new MediaSessionService(_loggers.CreateLogger<MediaSessionService>()), "MediaSessionService");
        var brightness = CreateSafe(() => new BrightnessService(_loggers.CreateLogger<BrightnessService>()), "BrightnessService");
        var location = CreateSafe(() => new NotchFlow.Windows.Location.WindowsLocationService(_loggers.CreateLogger<NotchFlow.Windows.Location.WindowsLocationService>()), "WindowsLocationService");
        var geocoding = CreateSafe(() => new NotchFlow.Infrastructure.Weather.GeocodingService(logger: _loggers.CreateLogger<NotchFlow.Infrastructure.Weather.GeocodingService>()), "GeocodingService");
        var runningApps = CreateSafe(() =>
        {
            var svc = new RunningApplicationsService();
            svc.Start();
            return svc;
        }, "RunningApplicationsService");

        // 5. Shared monitoring sources (CPU, memory, GPU, disks, network, processes, Docker, dev servers, git).
        //    They sample only while a visible widget or an enabled alert asks for data.
        var metricsCollector = CreateSafe(() => new NotchFlow.Windows.Metrics.SystemMetricsCollector(
            () => store.Current.Widgets.Monitoring.NetworkInterface,
            () => store.Current.Widgets.Monitoring.Drives), "SystemMetricsCollector");
        _live = new NotchFlow.Infrastructure.Live.LiveDataHub(metricsCollector, new NotchFlow.Windows.Metrics.ProcessSampler(),
            () => store.Current.Widgets, loggers: _loggers);

        var services = new ServiceCollection()
            .AddSingleton<IMonitorService>(monitors)
            .AddSingleton<ISystemPreferences>(preferences)
            .AddSingleton(_live);
        if (media is not null) services.AddSingleton<IMediaSessionService>(media);
        if (audio is not null) services.AddSingleton<IAudioEndpointService>(audio);
        if (power is not null) services.AddSingleton<IPowerService>(power);
        if (brightness is not null) services.AddSingleton<IBrightnessService>(brightness);
        if (location is not null) services.AddSingleton<ILocationService>(location);
        if (geocoding is not null) services.AddSingleton<IGeocodingService>(geocoding);
        if (runningApps is not null) services.AddSingleton<IRunningApplicationsService>(runningApps);
        _provider = services.BuildServiceProvider();

        var bus = new EventBus(_loggers.CreateLogger<EventBus>());
        var artwork = new ArtworkCache();
        bus.Subscribe<ArtworkAvailable>(a => artwork.Add(a.Data));

        var scheduler = new ActivityScheduler(logger: _loggers.CreateLogger<ActivityScheduler>(), maxSecondary: settings.Activities.MaxSecondaryIndicators);
        var coordinator = new IslandCoordinator(new IslandStateMachine(), settings, a =>
        {
            if (!_exiting)
            {
                _dispatcher.TryEnqueue(() =>
                {
                    if (!_exiting)
                    {
                        a();
                    }
                });
            }
        });
        scheduler.Changed += (_, snapshot) =>
        {
            if (!_exiting)
            {
                _dispatcher.TryEnqueue(() =>
                {
                    if (!_exiting)
                    {
                        coordinator.OnSchedulerChanged(snapshot);
                    }
                });
            }
        };

        var host = new ModuleHost(BuiltInModules.Create(), scheduler, bus, _provider, BuiltInModules.Capabilities(), _loggers);
        host.StatusChanged += (_, s) => _log.LogInformation("Module {Module}: {Status} {Error}", s.Manifest.Id, s.Status, s.Error ?? string.Empty);

        var powerFallback = power ?? new PowerService(_loggers.CreateLogger<PowerService>());
        var appsFallback = runningApps ?? new RunningApplicationsService();
        _services = new AppServices(_paths, store, bus, scheduler, coordinator, host, monitors,
            new FullscreenDetector(() => _island?.Overlay.Hwnd ?? 0), preferences, powerFallback, appsFallback,
            new StartupRegistration(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NotchFlow.exe")),
            artwork, this, version, _live, media, audio, brightness, location, geocoding);

        // Adopt existing startup registration on first run rather than clearing it.
        try
        {
            if (firstRun && _services.Startup.IsEnabled && !settings.General.LaunchAtSignIn)
            {
                store.Update(s => s with { General = s.General with { LaunchAtSignIn = true } });
                settings = store.Current;
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not inspect startup registration");
        }

        // 5. Create and display the essential native island overlay FIRST.
        _island = new IslandWindow(_services);
        _island.Overlay.SessionEnding += (_, _) =>
        {
            _log.LogInformation("Windows session ending; saving state and exiting cleanly");
            CrashGuard.Leave(_paths);
            Exit();
        };
        _island.ShowOverlay();

        // 6. Register recovery controls, global hotkeys, and optional tray icon.
        _hotkeys = new HotkeyService(_island.Overlay.Messages);
        _tray = new TrayIcon(_island.Overlay.Messages, Path.Combine(AppContext.BaseDirectory, "Assets", "NotchFlow.ico"), OnTrayCommand);
        ApplyShellSettings(settings);

        // 7. Initialize optional media service asynchronously (non-blocking fault boundary) and start modules.
        if (media is not null && !_safeMode)
        {
            await TryInitMediaAsync(media, host, ct);
        }

        await ApplyModulesSafeAsync(host, settings, ct);

        store.Changed += (_, s) => _dispatcher.TryEnqueue(() => _ = OnSettingsChangedAsync(s));

        if (!_safeMode && settings.Privacy.CheckForUpdates)
        {
            _ = CheckForUpdatesLaterAsync(version, settings.Privacy.IncludePrereleases, ct);
        }
    }

    private async Task OnSettingsChangedAsync(NotchFlowSettings s)
    {
        if (_exiting || _services is null)
        {
            return;
        }
        try
        {
            ApplyShellSettings(s);
            _services.Scheduler.SetMaxSecondary(s.Activities.MaxSecondaryIndicators);
            await ApplyModulesSafeAsync(_services.Modules, s, _shutdownCts?.Token ?? CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Applying updated settings failed");
        }
    }

    private async Task ApplyModulesSafeAsync(ModuleHost host, NotchFlowSettings settings, CancellationToken ct)
    {
        try
        {
            await host.ApplySettingsAsync(EffectiveSettings(settings), ct);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Applying module settings failed");
        }
    }

    private T? CreateSafe<T>(Func<T> factory, string name) where T : class
    {
        try
        {
            return factory();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "{Service} failed to initialize; affected features will be unavailable", name);
            return null;
        }
    }

    /// <summary>In safe mode only the clock runs and advanced visual effects are disabled.</summary>
    private NotchFlowSettings EffectiveSettings(NotchFlowSettings s)
    {
        if (!_safeMode)
        {
            return s;
        }
        var modules = BuiltInModules.Create().ToDictionary(
            m => m.Manifest.Id,
            m => new ModuleSettings { Enabled = m.Manifest.Id == "clock" });
        return s with
        {
            Modules = modules,
            Appearance = s.Appearance with { DisableAdvancedEffects = true },
            Motion = s.Motion with { Preset = MotionPresetKind.Reduced },
        };
    }

    private void ApplyShellSettings(NotchFlowSettings s)
    {
        var hotkeyKey = s.General.SettingsHotkey + "|" + s.General.ToggleHotkey + "|" + s.General.WorkspaceHotkey;
        if (_hotkeys is not null && hotkeyKey != _registeredHotkeys)
        {
            _hotkeys.UnregisterAll();
            var failures = new List<string>();
            if (!_hotkeys.Register(s.General.SettingsHotkey, () => OpenSettings()))
            {
                _log.LogWarning("Settings hotkey {Hotkey} is unavailable", s.General.SettingsHotkey);
                failures.Add($"Settings ({s.General.SettingsHotkey})");
            }
            if (!_hotkeys.Register(s.General.ToggleHotkey, ToggleIsland))
            {
                _log.LogWarning("Toggle hotkey {Hotkey} is unavailable", s.General.ToggleHotkey);
                failures.Add($"Toggle ({s.General.ToggleHotkey})");
            }
            if (!_hotkeys.Register(s.General.WorkspaceHotkey, () => _services?.Coordinator.ToggleWorkspace()))
            {
                _log.LogWarning("Workspace hotkey {Hotkey} is unavailable", s.General.WorkspaceHotkey);
                failures.Add($"Workspace ({s.General.WorkspaceHotkey})");
            }
            _hotkeyStatus = failures.Count == 0
                ? $"Active: {s.General.SettingsHotkey} (Settings), {s.General.ToggleHotkey} (Toggle), {s.General.WorkspaceHotkey} (Workspace)"
                : $"Conflict with another app: {string.Join(", ", failures)}";
            _registeredHotkeys = hotkeyKey;
        }

        if (s.General.ShowTrayIcon)
        {
            _tray?.Show();
        }
        else
        {
            _tray?.Hide();
        }

        if (_services is null)
        {
            return;
        }

        try
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("NOTCHFLOW_TEST_ROOT") != null) return;
#endif
            if (_services.Startup.IsEnabled != s.General.LaunchAtSignIn)
            {
                _services.Startup.SetEnabled(s.General.LaunchAtSignIn);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _log.LogWarning(ex, "Could not update the sign-in registration");
        }
    }

    // ---- IAppCommands -----------------------------------------------------------------------------------------

    private async Task TryInitMediaAsync(MediaSessionService media, ModuleHost host, CancellationToken ct)
    {
        try
        {
            using var mediaInitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            mediaInitCts.CancelAfter(TimeSpan.FromSeconds(5));
            await media.InitializeAsync(mediaInitCts.Token);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "MediaSessionService initialization failed; scheduling bounded retry");
        }
        if (!media.IsSupported && !_exiting && !ct.IsCancellationRequested)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(6), ct).ConfigureAwait(false);
                    if (_exiting || _safeMode || media.IsSupported) return;
                    using var retryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    retryCts.CancelAfter(TimeSpan.FromSeconds(8));
                    await media.InitializeAsync(retryCts.Token).ConfigureAwait(false);
                    if (media.IsSupported && _services is not null)
                    {
                        _dispatcher.TryEnqueue(() => _ = ApplyModulesSafeAsync(host, _services.Settings.Current, _shutdownCts?.Token ?? CancellationToken.None));
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "MediaSessionService retry failed");
                }
            }, ct);
        }
    }

    public void OpenSettings(string? section = null)
    {
        if (_exiting || _services is null)
        {
            return;
        }
        try
        {
            if (_settingsWindow is null)
            {
                _settingsWindow = new SettingsWindow(_services, _welcomePending);
                _welcomePending = false;
                _settingsWindow.Closed += (_, _) => _settingsWindow = null; // closing settings never exits the app
            }
            if (section is not null)
            {
                _settingsWindow.ShowSection(section);
            }
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_settingsWindow);
            if (hwnd != 0)
            {
                if (IsIconic(hwnd))
                {
                    _ = ShowWindow(hwnd, SwRestore);
                }
                _settingsWindow.AppWindow.MoveInZOrderAtTop();
                _ = SetForegroundWindow(hwnd);
            }
            _settingsWindow.Activate();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to open Settings Studio");
        }
    }

    private const int SwRestore = 9;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    public void ToggleIsland()
    {
        if (_exiting || _services is null)
        {
            return;
        }
        CancelTempHide();
        _services.Coordinator.ToggleVisibility();
    }

    public void ShowIsland()
    {
        if (_exiting || _services is null)
        {
            return;
        }
        CancelTempHide();
        _services.Coordinator.Show();
    }

    public void HideIslandTemporarily(TimeSpan duration)
    {
        if (_exiting || _services is null)
        {
            return;
        }
        CancelTempHide();
        _services.Coordinator.Hide();
        if (duration > TimeSpan.Zero)
        {
            _tempHideTimer = _dispatcher.CreateTimer();
            _tempHideTimer.Interval = duration;
            _tempHideTimer.IsRepeating = false;
            _tempHideTimer.Tick += (_, _) => ShowIsland();
            _tempHideTimer.Start();
        }
    }

    public void TogglePause()
    {
        if (_exiting)
        {
            return;
        }
        _paused = !_paused;
        _island?.SetPaused(_paused);
        if (_tray is not null)
        {
            _tray.IsPaused = _paused;
        }
        _log.LogInformation("NotchFlow pause state changed: paused={Paused}", _paused);
    }

    public void SetSafeMode(bool enabled)
    {
        if (_exiting || _services is null || _safeMode == enabled)
        {
            return;
        }
        _safeMode = enabled;
        _log.LogInformation("Safe mode changed: safeMode={SafeMode}", _safeMode);
        if (!enabled)
        {
            CrashGuard.MarkHealthy(_paths);
            if (_provider?.GetService<IMediaSessionService>() is MediaSessionService media && !media.IsSupported)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await media.InitializeAsync(_shutdownCts?.Token ?? CancellationToken.None).ConfigureAwait(false);
                        _dispatcher.TryEnqueue(() => _ = ApplyModulesSafeAsync(_services.Modules, _services.Settings.Current, _shutdownCts?.Token ?? CancellationToken.None));
                    }
                    catch (Exception ex)
                    {
                        _log.LogWarning(ex, "Deferred media initialization failed");
                    }
                });
            }
        }
        _island?.SetSafeMode(_safeMode);
        _ = ApplyModulesSafeAsync(_services.Modules, _services.Settings.Current, _shutdownCts?.Token ?? CancellationToken.None);
    }

    public void Restart(bool safeMode = false)
    {
        if (_exiting)
        {
            return;
        }
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NotchFlow.exe");
        var args = safeMode ? "--safe-mode" : "--background";
        _ = ExitAndMaybeRelaunchAsync(exe, args);
    }

    public new void Exit() => _ = ExitAndMaybeRelaunchAsync(null, null);

    private async Task ExitAndMaybeRelaunchAsync(string? relaunchExe, string? relaunchArgs)
    {
        if (_exiting)
        {
            return;
        }
        _exiting = true;
        _log?.LogInformation("Exiting (relaunch={Relaunch})", relaunchExe is not null);

        try
        {
            _healthyTimer?.Stop();
            CancelTempHide();
            if (_shutdownCts is not null)
            {
                await _shutdownCts.CancelAsync();
            }

            if (_services is not null)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _services.Modules.StopAllAsync(cts.Token);
                await _services.Settings.FlushAsync(cts.Token);
                _services.Scheduler.Dispose();
                _services.Coordinator.Dispose();
                _services.Power.Dispose();
                _services.RunningApps.Dispose();
            }

            _tray?.Dispose();
            _hotkeys?.Dispose();

            if (_settingsWindow is not null)
            {
                var sw = _settingsWindow;
                _settingsWindow = null;
                sw.Close();
            }
            if (_island is not null)
            {
                var iw = _island;
                _island = null;
                iw.AllowClose();
                iw.Close();
            }
            _live?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "Error during shutdown");
        }
        finally
        {
            CrashGuard.Leave(_paths);
            _shutdownCts?.Dispose();
            _loggers?.Dispose();
            _fileLogs?.Dispose();

            if (relaunchExe is not null)
            {
                try
                {
                    // Slight delay via cmd/powershell is unnecessary; launch after AppInstance exits or directly.
                    Process.Start(new ProcessStartInfo(relaunchExe, relaunchArgs ?? string.Empty) { UseShellExecute = true });
                }
                catch
                {
                }
            }
            base.Exit();
        }
    }

    private void CancelTempHide()
    {
        if (_tempHideTimer is not null)
        {
            _tempHideTimer.Stop();
            _tempHideTimer = null;
        }
    }

    // ---- Activation and events ----------------------------------------------------------------------------------

    internal void OnRedirectedActivation(AppActivationArguments e) => _dispatcher.TryEnqueue(() =>
    {
        if (_exiting || !_started)
        {
            return;
        }
        var commandLine = e.Kind == ExtendedActivationKind.Launch && e.Data is global::Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch
            ? launch.Arguments
            : string.Empty;
        // For unpackaged apps the first token is the executable path.
        var options = LaunchOptions.Parse(LaunchOptions.SplitCommandLine(commandLine).Skip(1));
        if (options.Exit)
        {
            Exit();
        }
        else if (options.Toggle)
        {
            ToggleIsland();
        }
        else if (options.SafeMode)
        {
            SetSafeMode(true);
            OpenSettings("Troubleshooting");
        }
        else if (options.OpenSettings)
        {
            ShowIsland();
            OpenSettings(options.Section);
        }
    });

    private void OnTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.OpenSettings: OpenSettings(); break;
            case TrayCommand.ToggleIsland: ToggleIsland(); break;
            case TrayCommand.TogglePause: TogglePause(); break;
            case TrayCommand.Exit: Exit(); break;
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        _log?.LogError(e.Exception, "Unhandled UI exception: {Message}", e.Message);

        // Guard against fatal crash loops: if 5+ unhandled UI exceptions happen within 10 seconds, let the app exit
        // cleanly so CrashGuard triggers safe mode on next start instead of freezing in a broken UI state.
        var now = DateTimeOffset.UtcNow;
        _recentUiErrors.Enqueue(now);
        while (_recentUiErrors.Count > 0 && now - _recentUiErrors.Peek() > TimeSpan.FromSeconds(10))
        {
            _recentUiErrors.Dequeue();
        }

        if (_recentUiErrors.Count < 5 && !_exiting && _started)
        {
            e.Handled = true;
        }
    }

    private async Task CheckForUpdatesLaterAsync(string version, bool prereleases, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), ct);
            if (_exiting || _services is null || !SemanticVersion.TryParse(version, out var current))
            {
                return;
            }
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            var release = await new UpdateChecker(http, "LoganthP", "NotchFlow", _loggers.CreateLogger<UpdateChecker>())
                .FindNewerAsync(current, prereleases, ct);
            if (release is null || _exiting)
            {
                return;
            }
            var now = DateTimeOffset.UtcNow;
            _services.Scheduler.Publish(new NotchFlow.Core.Activities.Activity
            {
                Id = "app:update",
                SourceModuleId = "app",
                Category = ActivityCategory.System,
                Priority = ActivityPriority.Low,
                Title = $"NotchFlow {release.Version} is available",
                Subtitle = "Open settings › About",
                IconGlyph = "\uE896",
                Timestamp = now,
                ExpiresAt = now.AddSeconds(12),
                Persistence = PersistencePolicy.Temporary,
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log?.LogDebug(ex, "Background update check failed");
        }
    }
}

/// <summary>
/// Detects unclean shutdowns with a marker file. Two crashes in a row start the next session in safe mode.
/// Resets the counter after a healthy uptime window so unrelated past events never trap the user in safe mode.
/// </summary>
internal static class CrashGuard
{
    public static bool Enter(AppPaths paths, ILogger log)
    {
        var count = 0;
        try
        {
            if (File.Exists(paths.CrashMarkerFile) && int.TryParse(File.ReadAllText(paths.CrashMarkerFile), out var previous))
            {
                count = previous + 1;
                log.LogWarning("Previous session did not exit cleanly ({Count} in a row)", count);
            }
            File.WriteAllText(paths.CrashMarkerFile, count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (IOException ex)
        {
            log.LogDebug(ex, "Could not update crash marker");
        }
        return count >= 2;
    }

    public static void MarkHealthy(AppPaths paths)
    {
        try
        {
            File.WriteAllText(paths.CrashMarkerFile, "0");
        }
        catch (IOException)
        {
        }
    }

    public static void Leave(AppPaths paths)
    {
        try
        {
            File.Delete(paths.CrashMarkerFile);
        }
        catch (IOException)
        {
        }
    }
}
