using System.Diagnostics;
using System.Net.Sockets;
using NotchFlow.Core.Widgets;

namespace NotchFlow.Infrastructure.DevTools;

public enum ServiceState
{
    Up,
    Down,
    Unhealthy,
}

public sealed record DevServerStatus(DevServer Server, ServiceState State, double? ConnectMs, int? HttpStatus, double? ResponseMs, string? Detail);

public sealed record DevServerReport(DateTimeOffset Timestamp, IReadOnlyList<DevServerStatus> Servers);

/// <summary>
/// Checks only the services the user configured: a TCP connect to host:port, then an optional HTTP GET of the
/// configured health path on that same host and port. No scanning, no other destinations, no redirects followed.
/// </summary>
public sealed class DevServerProbe : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(2) })
    {
        Timeout = TimeSpan.FromSeconds(4),
    };

    public async Task<DevServerReport> CheckAsync(IReadOnlyList<DevServer> servers, CancellationToken ct)
    {
        var results = await Task.WhenAll(servers.Select(s => CheckOneAsync(s, ct))).ConfigureAwait(false);
        return new DevServerReport(DateTimeOffset.UtcNow, results);
    }

    public async Task<DevServerStatus> CheckOneAsync(DevServer s, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(1.5));
            await tcp.ConnectAsync(s.Host, s.Port, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new DevServerStatus(s, ServiceState.Down, null, null, null, ex is SocketException se ? se.SocketErrorCode.ToString() : "Timed out");
        }
        var connectMs = sw.Elapsed.TotalMilliseconds;

        if (string.IsNullOrEmpty(s.HealthPath))
        {
            return new DevServerStatus(s, ServiceState.Up, connectMs, null, null, null);
        }

        var uri = new UriBuilder(s.UseHttps ? "https" : "http", s.Host, s.Port, s.HealthPath).Uri;
        sw.Restart();
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            return new DevServerStatus(s, code is >= 200 and < 400 ? ServiceState.Up : ServiceState.Unhealthy, connectMs, code, sw.Elapsed.TotalMilliseconds, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new DevServerStatus(s, ServiceState.Unhealthy, connectMs, null, null, ex is TaskCanceledException ? "Health check timed out" : "Health check failed");
        }
    }

    public void Dispose() => _http.Dispose();
}
