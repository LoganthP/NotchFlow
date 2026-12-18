using NotchFlow.Core.Activities;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.DevTools;
using NotchFlow.Infrastructure.Docker;
using NotchFlow.Infrastructure.Live;

namespace NotchFlow.Modules.Monitoring;

/// <summary>
/// CPU, memory, GPU, storage and network. The widgets read the shared <see cref="LiveDataHub"/> directly;
/// this module only raises optional, calm alerts (sustained high CPU or memory) with hysteresis and cooldown,
/// and keeps a slow background sample running only while such an alert is enabled.
/// </summary>
public sealed class SystemMonitorModule : ModuleBase
{
    public const string Id = "system";
    public const string CpuAlertId = "system:cpu-high";
    public const string MemoryAlertId = "system:memory-high";

    private LiveDataHub? _hub;
    private IDisposable? _demand;
    private ThresholdTracker? _cpu;
    private ThresholdTracker? _memory;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "System monitoring",
        "Real CPU, memory, GPU, storage and network measurements from Windows performance counters.",
        ModuleCapability.SystemMetrics, [ActivityCategory.System],
        [
            new SettingDescriptor("cpuAlerts", "Alert on sustained high CPU", SettingKind.Toggle, "false"),
            new SettingDescriptor("memoryAlerts", "Alert on sustained high memory", SettingKind.Toggle, "false"),
            new SettingDescriptor("threshold", "Alert threshold (%)", SettingKind.Number, "90", Min: 20, Max: 100),
            new SettingDescriptor("sustain", "Sustained for (seconds)", SettingKind.Number, "10", Min: 2, Max: 300),
        ]);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _hub = Context.GetService<LiveDataHub>();
        if (_hub is null)
        {
            throw new PlatformNotSupportedException("System metrics are unavailable.");
        }
        _hub.System.Updated += OnSample;
        Track(() => _hub.System.Updated -= OnSample);
        Context.Settings.Changed += OnSettingsChanged;
        Track(() => Context.Settings.Changed -= OnSettingsChanged);
        Track(() => _demand?.Dispose());
        OnSettingsChanged(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        var threshold = Context.Settings.GetDouble("threshold") is > 0 and var t ? t : 90;
        var sustain = TimeSpan.FromSeconds(Context.Settings.GetDouble("sustain") is > 0 and var s ? s : 10);
        _cpu = new ThresholdTracker(threshold, 8, sustain, TimeSpan.FromMinutes(5));
        _memory = new ThresholdTracker(threshold, 4, sustain, TimeSpan.FromMinutes(10));

        var wantsAlerts = Context.Settings.GetBool("cpuAlerts") || Context.Settings.GetBool("memoryAlerts");
        if (wantsAlerts && _demand is null)
        {
            _demand = _hub!.System.Request(SamplingDemand.Background);
        }
        else if (!wantsAlerts && _demand is not null)
        {
            _demand.Dispose();
            _demand = null;
            Context.Activities.End(CpuAlertId);
            Context.Activities.End(MemoryAlertId);
        }
    }

    private void OnSample(object? sender, SystemSnapshot s)
    {
        if (Context.Settings.GetBool("cpuAlerts"))
        {
            Handle(_cpu!.Update(s.Cpu.TotalPercent, s.Timestamp), CpuAlertId, "High CPU", s.Cpu.TotalPercent, "\uE950", s.Timestamp);
        }
        if (Context.Settings.GetBool("memoryAlerts"))
        {
            Handle(_memory!.Update(s.Memory.Percent, s.Timestamp), MemoryAlertId, "High memory", s.Memory.Percent, "\uE964", s.Timestamp);
        }
    }

    private void Handle(ThresholdEvent e, string id, string title, double? value, string glyph, DateTimeOffset now)
    {
        if (e == ThresholdEvent.Entered)
        {
            Context.Activities.Publish(new Activity
            {
                Id = id,
                SourceModuleId = Id,
                Category = ActivityCategory.System,
                Priority = ActivityPriority.High,
                Title = title,
                Subtitle = MetricFormat.Percent(value),
                IconGlyph = glyph,
                Progress = value / 100,
                Timestamp = now,
                Persistence = PersistencePolicy.Persistent,
                Modes = PresentationModes.Indicator | PresentationModes.Compact | PresentationModes.Active,
            });
        }
        else if (e == ThresholdEvent.Exited)
        {
            Context.Activities.End(id);
        }
    }
}

/// <summary>Running applications grouped by app. Presentation only reads the hub; no activities.</summary>
public sealed class AppsModule : ModuleBase
{
    public const string Id = "apps";

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Applications",
        "Running apps grouped with their processes, CPU and memory. Process presence only; no app contents are read.",
        ModuleCapability.SystemMetrics | ModuleCapability.ProcessList, [ActivityCategory.System]);

    protected override Task OnStartAsync(CancellationToken ct) =>
        Context.GetService<LiveDataHub>() is null ? throw new PlatformNotSupportedException("Process information is unavailable.") : Task.CompletedTask;
}

/// <summary>Docker Engine. Notifies when a container becomes unhealthy (with cooldown). Never acts on its own.</summary>
public sealed class DockerModule : ModuleBase
{
    public const string Id = "docker";
    public const string UnhealthyId = "docker:unhealthy";

    private readonly Dictionary<string, DateTimeOffset> _lastNotified = [];
    private HashSet<string> _unhealthy = [];
    private LiveDataHub? _hub;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Docker",
        "Containers, health and resource use from Docker Engine (Docker Desktop's named pipe by default).",
        ModuleCapability.SystemMetrics | ModuleCapability.ContainerEngine, [ActivityCategory.System],
        [new SettingDescriptor("notifyUnhealthy", "Notify when a container becomes unhealthy", SettingKind.Toggle, "true")],
        enabledByDefault: true);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _hub = Context.GetService<LiveDataHub>();
        if (_hub is null)
        {
            throw new PlatformNotSupportedException("Docker monitoring is unavailable.");
        }
        _hub.Docker.Updated += OnReport;
        Track(() => _hub.Docker.Updated -= OnReport);
        Track(_hub.Docker.Request(SamplingDemand.Background));
        return Task.CompletedTask;
    }

    /// <summary>Pure: which containers newly became unhealthy, honouring a per-container cooldown.</summary>
    public static IReadOnlyList<ContainerInfo> NewlyUnhealthy(DockerReport report, ISet<string> previouslyUnhealthy, IDictionary<string, DateTimeOffset> lastNotified, DateTimeOffset now, TimeSpan cooldown) =>
        report.Containers
            .Where(c => c.Health == ContainerHealth.Unhealthy && !previouslyUnhealthy.Contains(c.Id)
                && (!lastNotified.TryGetValue(c.Id, out var at) || now - at >= cooldown))
            .ToList();

    private void OnReport(object? sender, DockerReport report)
    {
        var now = Context.Time.GetUtcNow();
        var fresh = NewlyUnhealthy(report, _unhealthy, _lastNotified, now, TimeSpan.FromMinutes(15));
        _unhealthy = report.Containers.Where(c => c.Health == ContainerHealth.Unhealthy).Select(c => c.Id).ToHashSet();

        if (fresh.Count > 0 && Context.Settings.GetBool("notifyUnhealthy"))
        {
            foreach (var c in fresh)
            {
                _lastNotified[c.Id] = now;
            }
            Context.Activities.Publish(new Activity
            {
                Id = UnhealthyId,
                SourceModuleId = Id,
                Category = ActivityCategory.Notification,
                Priority = ActivityPriority.High,
                Title = fresh.Count == 1 ? $"{fresh[0].Name} is unhealthy" : $"{fresh.Count} containers unhealthy",
                Subtitle = "Docker",
                IconGlyph = "\uE7BA",
                Timestamp = now,
                ExpiresAt = now.AddSeconds(8),
                Persistence = PersistencePolicy.Temporary,
                GroupKey = "docker-health",
            });
        }
    }
}

/// <summary>User-configured local services. Opt-in: nothing is probed unless the user adds a server.</summary>
public sealed class DevServersModule : ModuleBase
{
    public const string Id = "devservers";
    private readonly Dictionary<string, ServiceState> _last = [];
    private LiveDataHub? _hub;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Dev servers",
        "Reachability and optional health checks for local services you configure.",
        ModuleCapability.SystemMetrics | ModuleCapability.Network, [ActivityCategory.Notification],
        [new SettingDescriptor("notifyDown", "Notify when a service goes down", SettingKind.Toggle, "true")]);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _hub = Context.GetService<LiveDataHub>() ?? throw new PlatformNotSupportedException("Dev server checks are unavailable.");
        _hub.DevServers.Updated += OnReport;
        Track(() => _hub.DevServers.Updated -= OnReport);
        Track(_hub.DevServers.Request(SamplingDemand.Background));
        return Task.CompletedTask;
    }

    private void OnReport(object? sender, DevServerReport report)
    {
        foreach (var s in report.Servers)
        {
            var key = $"{s.Server.Name}:{s.Server.Port}";
            var had = _last.TryGetValue(key, out var previous);
            _last[key] = s.State;
            if (had && previous == ServiceState.Up && s.State != ServiceState.Up && Context.Settings.GetBool("notifyDown"))
            {
                var now = Context.Time.GetUtcNow();
                Context.Activities.Publish(new Activity
                {
                    Id = "devservers:" + key,
                    SourceModuleId = Id,
                    Category = ActivityCategory.Notification,
                    Priority = ActivityPriority.High,
                    Title = $"{s.Server.Name} is {(s.State == ServiceState.Down ? "down" : "unhealthy")}",
                    Subtitle = $"{s.Server.Host}:{s.Server.Port}",
                    IconGlyph = "\uE774",
                    Timestamp = now,
                    ExpiresAt = now.AddSeconds(8),
                    Persistence = PersistencePolicy.Temporary,
                    GroupKey = "devservers",
                });
            }
        }
    }
}

/// <summary>Git status for user-listed repositories. Presentation only.</summary>
public sealed class GitModule : ModuleBase
{
    public const string Id = "git";

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Git",
        "Branch and uncommitted changes for repositories you choose. Runs read-only `git status`.",
        ModuleCapability.SystemMetrics | ModuleCapability.Repositories, [ActivityCategory.System]);

    protected override Task OnStartAsync(CancellationToken ct) =>
        Context.GetService<LiveDataHub>() is null ? throw new PlatformNotSupportedException("Git status is unavailable.") : Task.CompletedTask;
}
