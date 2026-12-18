using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Processes;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.DevTools;
using NotchFlow.Infrastructure.Docker;

namespace NotchFlow.Infrastructure.Live;

/// <summary>
/// Shared, demand-driven data sources for monitoring widgets and alerts. Each source runs only while a visible
/// widget or an enabled alert asks for it (see <see cref="PollingSource{T}.Request"/>), with intervals from settings.
/// All sampling happens off the UI thread; histories are bounded ring buffers.
/// </summary>
public sealed class LiveDataHub : IDisposable
{
    private readonly Func<WidgetOptions> _options;
    private readonly AppGrouper _grouper = new();
    private readonly DevServerProbe _probe = new();
    private readonly Lock _dockerGate = new();
    private DockerClient? _docker;
    private string? _dockerEndpoint;

    public LiveDataHub(ISystemMetricsCollector? collector, IProcessSampler? sampler, Func<WidgetOptions> options, TimeProvider? time = null, ILoggerFactory? loggers = null)
    {
        _options = options;
        var t = time ?? TimeProvider.System;
        var log = (loggers ?? NullLoggerFactory.Instance).CreateLogger("NotchFlow.LiveData");
        var historyPoints = 900;

        Cpu = new MetricSeries(historyPoints);
        Memory = new MetricSeries(historyPoints);
        Gpu = new MetricSeries(historyPoints);
        DiskRead = new MetricSeries(historyPoints);
        DiskWrite = new MetricSeries(historyPoints);
        NetDown = new MetricSeries(historyPoints);
        NetUp = new MetricSeries(historyPoints);

        TimeSpan Interval(SamplingDemand d, double visible, double background) =>
            TimeSpan.FromSeconds(d == SamplingDemand.Visible ? visible : background);

        System = new PollingSource<SystemSnapshot>("System metrics",
            _ => collector is null ? throw new PlatformNotSupportedException("System metrics are not available on this platform.") : Task.Run(collector.Sample),
            d => Interval(d, Mon.VisibleIntervalSeconds, Mon.BackgroundIntervalSeconds), t, log);
        System.Updated += (_, s) => Record(s);

        Processes = new PollingSource<ProcessReport>("Processes",
            _ => sampler is null ? throw new PlatformNotSupportedException("Process information is not available.") : Task.Run(() => SampleProcesses(sampler, t)),
            d => Interval(d, Mon.ProcessIntervalSeconds, Math.Max(10, Mon.ProcessIntervalSeconds * 3)), t, log);

        Docker = new PollingSource<DockerReport>("Docker",
            ct => DockerFetchAsync(ct),
            d => Interval(d, _options().Docker.IntervalSeconds, Math.Max(15, _options().Docker.IntervalSeconds * 3)), t, log);

        DevServers = new PollingSource<DevServerReport>("Dev servers",
            ct => _probe.CheckAsync(_options().DevServers.Servers, ct),
            _ => TimeSpan.FromSeconds(_options().DevServers.IntervalSeconds), t, log);

        Git = new PollingSource<GitReport>("Git",
            ct => GitStatusReader.ReadAsync(_options().Git.Repositories, ct),
            _ => TimeSpan.FromSeconds(_options().Git.IntervalSeconds), t, log);
    }

    private MonitoringOptions Mon => _options().Monitoring;

    public PollingSource<SystemSnapshot> System { get; }
    public PollingSource<ProcessReport> Processes { get; }
    public PollingSource<DockerReport> Docker { get; }
    public PollingSource<DevServerReport> DevServers { get; }
    public PollingSource<GitReport> Git { get; }

    public MetricSeries Cpu { get; }
    public MetricSeries Memory { get; }
    public MetricSeries Gpu { get; }
    public MetricSeries DiskRead { get; }
    public MetricSeries DiskWrite { get; }
    public MetricSeries NetDown { get; }
    public MetricSeries NetUp { get; }

    /// <summary>Docker start/stop/restart, only ever called from an explicit, confirmed user action.</summary>
    public async Task PerformContainerActionAsync(string containerId, ContainerAction action, CancellationToken ct)
    {
        if (!_options().Docker.AllowContainerActions)
        {
            throw new InvalidOperationException("Container actions are turned off in settings.");
        }
        await DockerClientFor().PerformAsync(containerId, action, ct).ConfigureAwait(false);
        await Docker.RefreshAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        System.Dispose();
        Processes.Dispose();
        Docker.Dispose();
        DevServers.Dispose();
        Git.Dispose();
        _probe.Dispose();
        lock (_dockerGate)
        {
            _docker?.Dispose();
        }
    }

    internal void Record(SystemSnapshot s)
    {
        Cpu.Add(s.Timestamp, s.Cpu.TotalPercent);
        Memory.Add(s.Timestamp, s.Memory.TotalBytes == 0 ? null : s.Memory.Percent);
        Gpu.Add(s.Timestamp, s.Gpu.UtilizationPercent);
        DiskRead.Add(s.Timestamp, s.Disk.ReadBytesPerSecond);
        DiskWrite.Add(s.Timestamp, s.Disk.WriteBytesPerSecond);
        NetDown.Add(s.Timestamp, s.Network.Connected ? s.Network.DownBytesPerSecond : null);
        NetUp.Add(s.Timestamp, s.Network.Connected ? s.Network.UpBytesPerSecond : null);
    }

    private ProcessReport SampleProcesses(IProcessSampler sampler, TimeProvider t)
    {
        var apps = _options().Apps;
        var watched = apps.Watched.Count > 0 ? new HashSet<string>(apps.Watched, StringComparer.Ordinal) : null;
        lock (_grouper)
        {
            return _grouper.Update(sampler.Sample(), t.GetUtcNow(), Environment.ProcessorCount,
                Mon.NormalizeProcessCpuToAllCores, watched, apps.ShowOtherApps, apps.MaxGroups);
        }
    }

    private async Task<DockerReport> DockerFetchAsync(CancellationToken ct)
    {
        if (!_options().Docker.Enabled)
        {
            return DockerReport.Unavailable("Docker monitoring is turned off.");
        }
        // Stats cost one request per running container: only while a Docker card is on screen.
        var visibleStats = _options().Docker.StatsWhenVisible && Docker.HasVisibleDemand;
        return await DockerClientFor().GetReportAsync(visibleStats, ct).ConfigureAwait(false);
    }

    private DockerClient DockerClientFor()
    {
        var endpoint = _options().Docker.Endpoint;
        lock (_dockerGate)
        {
            if (_docker is null || _dockerEndpoint != endpoint)
            {
                _docker?.Dispose();
                _docker = new DockerClient(endpoint);
                _dockerEndpoint = endpoint;
            }
            return _docker;
        }
    }
}
