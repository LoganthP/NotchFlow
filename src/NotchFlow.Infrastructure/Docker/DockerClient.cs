using System.IO.Pipes;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace NotchFlow.Infrastructure.Docker;

public enum ContainerHealth
{
    None,
    Starting,
    Healthy,
    Unhealthy,
}

public sealed record ContainerPort(int PrivatePort, int? PublicPort, string Protocol, string? Ip);

public sealed record ContainerStats(double? CpuPercent, ulong? MemoryUsedBytes, ulong? MemoryLimitBytes, ulong NetRxBytes, ulong NetTxBytes, ulong BlockReadBytes, ulong BlockWriteBytes);

public sealed record ContainerInfo(
    string Id,
    string Name,
    string Image,
    string State,
    string Status,
    ContainerHealth Health,
    DateTimeOffset Created,
    IReadOnlyList<ContainerPort> Ports,
    ContainerStats? Stats)
{
    public bool IsRunning => State.Equals("running", StringComparison.OrdinalIgnoreCase);
    public string ShortId => Id.Length > 12 ? Id[..12] : Id;
}

public sealed record DockerReport(bool EngineAvailable, string? ServerVersion, string? OperatingSystem, IReadOnlyList<ContainerInfo> Containers, string? Error)
{
    public int Running => Containers.Count(c => c.IsRunning);
    public int Stopped => Containers.Count - Running;
    public int Unhealthy => Containers.Count(c => c.Health == ContainerHealth.Unhealthy);

    public static DockerReport Unavailable(string error) => new(false, null, null, [], error);
}

public enum ContainerAction
{
    Start,
    Stop,
    Restart,
}

/// <summary>
/// Minimal Docker Engine API client (the API Docker Desktop and the CLI use). Read-only except for explicit
/// start/stop/restart requested by the user. Never deletes containers or images, never changes configuration.
/// Endpoints: npipe://./pipe/docker_engine (Docker Desktop on Windows), unix:///var/run/docker.sock, tcp://localhost:2375.
/// </summary>
public sealed partial class DockerClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly Dictionary<string, (ulong Container, ulong System, int Cpus, DateTimeOffset At)> _cpuHistory = [];
    private readonly Lock _gate = new();

    public DockerClient(string endpoint, HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? CreateHandler(endpoint), disposeHandler: true)
        {
            BaseAddress = new Uri("http://docker/"),
            Timeout = TimeSpan.FromSeconds(8),
        };
    }

    public static HttpMessageHandler CreateHandler(string endpoint)
    {
        if (endpoint.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri("http://" + endpoint[6..]);
            return new RedirectingHandler(uri);
        }
        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
        if (endpoint.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase))
        {
            // npipe://./pipe/docker_engine → server ".", pipe "docker_engine"
            var rest = endpoint["npipe://".Length..];
            var parts = rest.Split('/', 3);
            var server = parts[0] is "" or "." ? "." : parts[0];
            var pipe = parts.Length == 3 ? parts[2] : "docker_engine";
            handler.ConnectCallback = async (_, ct) =>
            {
                var stream = new NamedPipeClientStream(server, pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                await stream.ConnectAsync(2000, ct).ConfigureAwait(false);
                return stream;
            };
        }
        else if (endpoint.StartsWith("unix://", StringComparison.OrdinalIgnoreCase))
        {
            var path = endpoint["unix://".Length..];
            handler.ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            };
        }
        else
        {
            throw new ArgumentException("Unsupported Docker endpoint.", nameof(endpoint));
        }
        return handler;
    }

    public async Task<DockerReport> GetReportAsync(bool includeStats, CancellationToken ct)
    {
        DockerInfoDto? info;
        List<ContainerDto> list;
        try
        {
            info = await _http.GetFromJsonAsync("info", DockerJson.Default.DockerInfoDto, ct).ConfigureAwait(false);
            list = await _http.GetFromJsonAsync("containers/json?all=true", DockerJson.Default.ListContainerDto, ct).ConfigureAwait(false) ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or TaskCanceledException or UnauthorizedAccessException or JsonException)
        {
            if (ct.IsCancellationRequested)
            {
                throw;
            }
            // Throwing lets the polling source back off while the engine is unavailable.
            throw new DockerUnavailableException(Describe(ex), ex);
        }

        var containers = list.Select(Map).ToList();
        if (includeStats)
        {
            using var throttle = new SemaphoreSlim(6);
            var snapshot = containers.ToArray();
            var tasks = snapshot.Select(async (c, i) =>
            {
                if (!c.IsRunning)
                {
                    return;
                }
                await throttle.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    containers[i] = c with { Stats = await GetStatsAsync(c.Id, ct).ConfigureAwait(false) };
                }
                finally
                {
                    throttle.Release();
                }
            }).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        lock (_gate)
        {
            foreach (var gone in _cpuHistory.Keys.Where(k => containers.All(c => c.Id != k)).ToList())
            {
                _cpuHistory.Remove(gone);
            }
        }
        return new DockerReport(true, info?.ServerVersion, info?.OperatingSystem, containers, null);
    }

    public async Task PerformAsync(string containerId, ContainerAction action, CancellationToken ct)
    {
        if (!ContainerId().IsMatch(containerId))
        {
            throw new ArgumentException("Invalid container id.", nameof(containerId));
        }
        var verb = action switch
        {
            ContainerAction.Start => "start",
            ContainerAction.Stop => "stop",
            ContainerAction.Restart => "restart",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        using var response = await _http.PostAsync($"containers/{containerId}/{verb}", null, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && (int)response.StatusCode != 304)
        {
            throw new InvalidOperationException($"Docker refused to {verb} the container ({(int)response.StatusCode}).");
        }
    }

    public void Dispose() => _http.Dispose();

    internal static ContainerInfo Map(ContainerDto d)
    {
        var name = d.Names?.FirstOrDefault()?.TrimStart('/') ?? (d.Id.Length > 12 ? d.Id[..12] : d.Id);
        var ports = (d.Ports ?? []).Select(p => new ContainerPort(p.PrivatePort, p.PublicPort is > 0 ? p.PublicPort : null, p.Type ?? "tcp", p.IP))
            .DistinctBy(p => (p.PrivatePort, p.PublicPort, p.Protocol)).ToList();
        return new ContainerInfo(d.Id, name, d.Image ?? "", d.State ?? "unknown", d.Status ?? "", ParseHealth(d.Status),
            DateTimeOffset.FromUnixTimeSeconds(d.Created), ports, null);
    }

    internal static ContainerHealth ParseHealth(string? status) => status switch
    {
        null => ContainerHealth.None,
        _ when status.Contains("(unhealthy)", StringComparison.OrdinalIgnoreCase) => ContainerHealth.Unhealthy,
        _ when status.Contains("(healthy)", StringComparison.OrdinalIgnoreCase) => ContainerHealth.Healthy,
        _ when status.Contains("health: starting", StringComparison.OrdinalIgnoreCase) => ContainerHealth.Starting,
        _ => ContainerHealth.None,
    };

    /// <summary>CPU % the way <c>docker stats</c> computes it, from two successive one-shot samples.</summary>
    internal ContainerStats ToStats(string id, StatsDto s, DateTimeOffset now)
    {
        double? cpu = null;
        var total = s.CpuStats?.CpuUsage?.TotalUsage ?? 0;
        var system = s.CpuStats?.SystemCpuUsage ?? 0;
        var cpus = s.CpuStats?.OnlineCpus is > 0 ? s.CpuStats.OnlineCpus : (s.CpuStats?.CpuUsage?.PercpuUsage?.Count ?? 1);

        // Prefer the engine's own previous sample when present; otherwise our last one.
        var preTotal = s.PreCpuStats?.CpuUsage?.TotalUsage ?? 0;
        var preSystem = s.PreCpuStats?.SystemCpuUsage ?? 0;
        lock (_gate)
        {
            if (preSystem == 0 && _cpuHistory.TryGetValue(id, out var prev))
            {
                preTotal = prev.Container;
                preSystem = prev.System;
            }
            _cpuHistory[id] = (total, system, cpus, now);
        }
        if (system > preSystem && total >= preTotal && preSystem > 0)
        {
            cpu = (double)(total - preTotal) / (system - preSystem) * cpus * 100.0;
        }

        ulong? mem = s.MemoryStats?.Usage;
        if (mem is { } m && s.MemoryStats?.Stats is { } ms)
        {
            // Match `docker stats`: exclude reclaimable page cache.
            var cache = ms.GetValueOrDefault("inactive_file", ms.GetValueOrDefault("total_inactive_file", ms.GetValueOrDefault("cache")));
            mem = m > cache ? m - cache : m;
        }

        ulong rx = 0, tx = 0;
        foreach (var n in (s.Networks ?? []).Values)
        {
            rx += n.RxBytes;
            tx += n.TxBytes;
        }
        ulong read = 0, write = 0;
        foreach (var b in s.BlkioStats?.IoServiceBytesRecursive ?? [])
        {
            if (string.Equals(b.Op, "read", StringComparison.OrdinalIgnoreCase)) read += b.Value;
            else if (string.Equals(b.Op, "write", StringComparison.OrdinalIgnoreCase)) write += b.Value;
        }
        return new ContainerStats(cpu, mem, s.MemoryStats?.Limit, rx, tx, read, write);
    }

    private async Task<ContainerStats?> GetStatsAsync(string id, CancellationToken ct)
    {
        try
        {
            var s = await _http.GetFromJsonAsync($"containers/{id}/stats?stream=false&one-shot=true", DockerJson.Default.StatsDto, ct).ConfigureAwait(false);
            return s is null ? null : ToStats(id, s, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or JsonException)
        {
            return null; // container may have stopped mid-request
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        TimeoutException or TaskCanceledException => "Docker Engine did not respond.",
        UnauthorizedAccessException => "Access to Docker Engine was denied.",
        IOException or HttpRequestException => "Docker Engine is not running or not reachable at the configured endpoint.",
        _ => ex.Message,
    };

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,128}$")]
    private static partial Regex ContainerId();

    /// <summary>Sends requests addressed to http://docker/ to a TCP endpoint.</summary>
    private sealed class RedirectingHandler(Uri target) : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri = new Uri(target, request.RequestUri!.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }
}

public sealed class DockerUnavailableException(string message, Exception inner) : Exception(message, inner);

// ---- JSON (source-generated) -------------------------------------------------------------------------------------

internal sealed class DockerInfoDto
{
    public string? ServerVersion { get; set; }
    public string? OperatingSystem { get; set; }
    public int Containers { get; set; }
}

internal sealed class ContainerDto
{
    public string Id { get; set; } = "";
    public List<string>? Names { get; set; }
    public string? Image { get; set; }
    public string? State { get; set; }
    public string? Status { get; set; }
    public long Created { get; set; }
    public List<PortDto>? Ports { get; set; }
}

internal sealed class PortDto
{
    public string? IP { get; set; }
    public int PrivatePort { get; set; }
    public int? PublicPort { get; set; }
    public string? Type { get; set; }
}

internal sealed class StatsDto
{
    [JsonPropertyName("cpu_stats")] public CpuStatsDto? CpuStats { get; set; }
    [JsonPropertyName("precpu_stats")] public CpuStatsDto? PreCpuStats { get; set; }
    [JsonPropertyName("memory_stats")] public MemoryStatsDto? MemoryStats { get; set; }
    [JsonPropertyName("networks")] public Dictionary<string, NetworkDto>? Networks { get; set; }
    [JsonPropertyName("blkio_stats")] public BlkioDto? BlkioStats { get; set; }
}

internal sealed class CpuStatsDto
{
    [JsonPropertyName("cpu_usage")] public CpuUsageDto? CpuUsage { get; set; }
    [JsonPropertyName("system_cpu_usage")] public ulong SystemCpuUsage { get; set; }
    [JsonPropertyName("online_cpus")] public int OnlineCpus { get; set; }
}

internal sealed class CpuUsageDto
{
    [JsonPropertyName("total_usage")] public ulong TotalUsage { get; set; }
    [JsonPropertyName("percpu_usage")] public List<ulong>? PercpuUsage { get; set; }
}

internal sealed class MemoryStatsDto
{
    [JsonPropertyName("usage")] public ulong? Usage { get; set; }
    [JsonPropertyName("limit")] public ulong? Limit { get; set; }
    [JsonPropertyName("stats")] public Dictionary<string, ulong>? Stats { get; set; }
}

internal sealed class NetworkDto
{
    [JsonPropertyName("rx_bytes")] public ulong RxBytes { get; set; }
    [JsonPropertyName("tx_bytes")] public ulong TxBytes { get; set; }
}

internal sealed class BlkioDto
{
    [JsonPropertyName("io_service_bytes_recursive")] public List<BlkioEntryDto>? IoServiceBytesRecursive { get; set; }
}

internal sealed class BlkioEntryDto
{
    [JsonPropertyName("op")] public string? Op { get; set; }
    [JsonPropertyName("value")] public ulong Value { get; set; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(DockerInfoDto))]
[JsonSerializable(typeof(List<ContainerDto>), TypeInfoPropertyName = "ListContainerDto")]
[JsonSerializable(typeof(StatsDto))]
internal sealed partial class DockerJson : JsonSerializerContext;
