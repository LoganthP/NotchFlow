using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NotchFlow.Core.Metrics;

public enum SamplingDemand
{
    /// <summary>A widget showing this data is on screen: sample at the visible interval.</summary>
    Visible,
    /// <summary>Only alerts need it: sample at the slower background interval.</summary>
    Background,
}

public enum SourceHealth
{
    Idle,
    Ok,
    Unavailable,
}

/// <summary>
/// Polls one data source only while something wants it. Visible demand samples fast, background demand slowly,
/// no demand stops the timer. Failures back off exponentially (up to <see cref="MaxBackoff"/>) so an unavailable
/// integration (Docker not running) costs almost nothing. One fetch runs at a time.
/// </summary>
public sealed class PollingSource<T> : IDisposable where T : class
{
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(2);

    private readonly Func<CancellationToken, Task<T>> _fetch;
    private readonly Func<SamplingDemand, TimeSpan> _interval;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private int _visible;
    private int _background;
    private int _failures;
    private int _running;
    private bool _disposed;

    public PollingSource(string name, Func<CancellationToken, Task<T>> fetch, Func<SamplingDemand, TimeSpan> interval, TimeProvider? time = null, ILogger? logger = null)
    {
        Name = name;
        _fetch = fetch;
        _interval = interval;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger.Instance;
        _timer = _time.CreateTimer(_ => _ = TickAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public string Name { get; }
    public T? Latest { get; private set; }
    public DateTimeOffset? LastSuccess { get; private set; }
    public SourceHealth Health { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>Raised on a worker thread after each successful fetch.</summary>
    public event EventHandler<T>? Updated;

    /// <summary>Raised when <see cref="Health"/> changes.</summary>
    public event EventHandler<SourceHealth>? HealthChanged;

    /// <summary>True while a widget showing this data is on screen (used to skip costly detail when hidden).</summary>
    public bool HasVisibleDemand
    {
        get { lock (_gate) { return _visible > 0; } }
    }

    public bool IsStale(TimeSpan tolerance) => LastSuccess is not { } t || _time.GetUtcNow() - t > tolerance;

    /// <summary>Registers interest. Dispose the token when the widget leaves the screen.</summary>
    public IDisposable Request(SamplingDemand demand)
    {
        lock (_gate)
        {
            if (demand == SamplingDemand.Visible) _visible++;
            else _background++;
        }
        Reschedule(immediate: true);
        return new Token(this, demand);
    }

    /// <summary>Fetches now regardless of schedule (e.g. after the user performs an action).</summary>
    public Task RefreshAsync() => TickAsync();

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
        _disposeCts.Cancel();
        _timer.Dispose();
        _disposeCts.Dispose();
    }

    private void Release(SamplingDemand demand)
    {
        lock (_gate)
        {
            if (demand == SamplingDemand.Visible) _visible = Math.Max(0, _visible - 1);
            else _background = Math.Max(0, _background - 1);
        }
        Reschedule(immediate: false);
    }

    private TimeSpan? CurrentInterval()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }
            if (_visible > 0) return _interval(SamplingDemand.Visible);
            if (_background > 0) return _interval(SamplingDemand.Background);
            return null;
        }
    }

    private void Reschedule(bool immediate)
    {
        var interval = CurrentInterval();
        if (interval is not { } i || i <= TimeSpan.Zero)
        {
            if (!_disposed) _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            if (Health != SourceHealth.Idle && interval is null) SetHealth(SourceHealth.Idle);
            return;
        }
        var due = _failures > 0 ? Backoff(i) : (immediate ? TimeSpan.Zero : i);
        try
        {
            _timer.Change(due, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private TimeSpan Backoff(TimeSpan baseInterval)
    {
        var factor = Math.Pow(2, Math.Min(_failures, 8));
        var t = TimeSpan.FromTicks((long)Math.Min(baseInterval.Ticks * factor, MaxBackoff.Ticks));
        return t < baseInterval ? baseInterval : t;
    }

    private async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return; // previous fetch still running: skip, never pile up
        }
        try
        {
            if (CurrentInterval() is null)
            {
                return;
            }
            var result = await _fetch(_disposeCts.Token).ConfigureAwait(false);
            _failures = 0;
            Latest = result;
            LastSuccess = _time.GetUtcNow();
            LastError = null;
            SetHealth(SourceHealth.Ok);
            Updated?.Invoke(this, result);
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _failures++;
            LastError = ex.Message;
            if (_failures == 1)
            {
                _logger.LogInformation("{Source} unavailable: {Message}", Name, ex.Message);
            }
            SetHealth(SourceHealth.Unavailable);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
            Reschedule(immediate: false);
        }
    }

    private void SetHealth(SourceHealth health)
    {
        if (Health == health)
        {
            return;
        }
        Health = health;
        HealthChanged?.Invoke(this, health);
    }

    private sealed class Token(PollingSource<T> owner, SamplingDemand demand) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Release(demand);
            }
        }
    }
}
