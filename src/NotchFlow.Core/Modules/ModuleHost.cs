using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Events;
using NotchFlow.Core.Settings;

namespace NotchFlow.Core.Modules;

public enum ModuleStatus
{
    Stopped,
    Starting,
    Running,
    Faulted,
    Incompatible,
    Unavailable,
}

public sealed record ModuleState(ModuleManifest Manifest, ModuleStatus Status, string? Error);

/// <summary>
/// Starts, stops and isolates modules. A module that throws is marked <see cref="ModuleStatus.Faulted"/>
/// and its activities are removed; recoverable start failures use bounded retries with backoff.
/// A failing module never takes the island down.
/// </summary>
public sealed class ModuleHost : IAsyncDisposable
{
    private const int MaxStartRetries = 3;
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(15)];

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly IActivityScheduler _scheduler;
    private readonly IEventBus _events;
    private readonly ILoggerFactory _loggers;
    private readonly IServiceProvider _services;
    private readonly CapabilityRegistry _capabilities;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private bool _disposed;

    public ModuleHost(
        IEnumerable<IModule> modules,
        IActivityScheduler scheduler,
        IEventBus events,
        IServiceProvider services,
        CapabilityRegistry capabilities,
        ILoggerFactory? loggers = null,
        TimeProvider? time = null)
    {
        _scheduler = scheduler;
        _events = events;
        _services = services;
        _capabilities = capabilities;
        _loggers = loggers ?? NullLoggerFactory.Instance;
        _time = time ?? TimeProvider.System;
        _logger = _loggers.CreateLogger<ModuleHost>();

        foreach (var module in modules)
        {
            if (!_entries.TryAdd(module.Manifest.Id, new Entry(module)))
            {
                _logger.LogWarning("Duplicate module id {ModuleId} ignored", module.Manifest.Id);
            }
        }
    }

    public IReadOnlyList<ModuleState> States =>
        [.. _entries.Values.Select(e => new ModuleState(e.Module.Manifest, e.Status, e.Error))];

    public event EventHandler<ModuleState>? StatusChanged;

    /// <summary>Starts every module enabled in settings; stops those that were disabled.</summary>
    public async Task ApplySettingsAsync(NotchFlowSettings settings, CancellationToken ct)
    {
        if (_disposed)
        {
            return;
        }
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }
            foreach (var entry in _entries.Values)
            {
                var manifest = entry.Module.Manifest;
                var ms = settings.Modules.GetValueOrDefault(manifest.Id);
                var enabled = ms?.Enabled ?? manifest.EnabledByDefault;
                var widgets = Widgets.WidgetCatalog.All.Where(d => d.ModuleId == manifest.Id)
                    .Select(d => settings.Workspace.Active.ConfigFor(d.Id)).ToList();
                var priority = widgets.Select(d => d.Priority).FirstOrDefault(p => p != null);
                entry.Settings.Notifications = widgets.All(d => d.Notifications);
                _scheduler.SetModulePreference(manifest.Id, new ModulePreference(enabled, priority ?? ms?.Priority));
                entry.Settings.Update(manifest, ms, settings.Widgets);

                if (enabled && entry.Status is ModuleStatus.Stopped or ModuleStatus.Faulted)
                {
                    entry.CancelPendingRetry();
                    await StartAsync(entry, scheduleRetryOnFailure: true, ct).ConfigureAwait(false);
                }
                else if (!enabled && entry.Status is ModuleStatus.Running or ModuleStatus.Faulted or ModuleStatus.Starting)
                {
                    entry.CancelPendingRetry();
                    await StopAsync(entry, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    /// <summary>Explicitly restarts a single module (e.g. from Troubleshooting).</summary>
    public async Task RestartModuleAsync(string moduleId, CancellationToken ct)
    {
        if (_disposed || !_entries.TryGetValue(moduleId, out var entry))
        {
            return;
        }
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            entry.CancelPendingRetry();
            entry.RetryCount = 0;
            if (entry.Status is ModuleStatus.Running or ModuleStatus.Starting)
            {
                await StopAsync(entry, ct).ConfigureAwait(false);
            }
            await StartAsync(entry, scheduleRetryOnFailure: false, ct).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task ExecuteActionAsync(string moduleId, string activityId, string actionId, CancellationToken ct)
    {
        if (_disposed || !_entries.TryGetValue(moduleId, out var entry) || entry.Status != ModuleStatus.Running)
        {
            return;
        }
        try
        {
            await entry.Module.ExecuteActionAsync(activityId, actionId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Action {ActionId} on module {ModuleId} failed", actionId, moduleId);
        }
    }

    public async Task StopAllAsync(CancellationToken ct)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var entry in _entries.Values)
            {
                entry.CancelPendingRetry();
                if (entry.Status is ModuleStatus.Running or ModuleStatus.Starting)
                {
                    await StopAsync(entry, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await StopAllAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error stopping modules during disposal");
        }
        finally
        {
            _lifecycleLock.Dispose();
        }
    }

    private async Task StartAsync(Entry entry, bool scheduleRetryOnFailure, CancellationToken ct)
    {
        var manifest = entry.Module.Manifest;
        if (manifest.ContractVersion.Major != ModuleContract.Current.Major)
        {
            SetStatus(entry, ModuleStatus.Incompatible, $"Built for contract {manifest.ContractVersion}, host is {ModuleContract.Current}.");
            return;
        }

        SetStatus(entry, ModuleStatus.Starting, null);
        entry.Cancellation?.Dispose();
        entry.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var context = new ModuleContext(manifest, new ScopedPublisher(manifest.Id, _scheduler, () => entry.Settings.Notifications), _events,
            _loggers.CreateLogger($"NotchFlow.Modules.{manifest.Id}"), entry.Settings, _time, _services, _capabilities);
        entry.Context = context;
        try
        {
            await entry.Module.StartAsync(context, entry.Cancellation.Token).ConfigureAwait(false);
            entry.RetryCount = 0;
            SetStatus(entry, ModuleStatus.Running, null);
        }
        catch (PlatformNotSupportedException ex)
        {
            _logger.LogInformation(ex, "Module {ModuleId} is unavailable on this device", manifest.Id);
            context.Publisher.EndAll();
            SetStatus(entry, ModuleStatus.Unavailable, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Module {ModuleId} failed to start (attempt {Attempt}/{Max})", manifest.Id, entry.RetryCount + 1, MaxStartRetries + 1);
            context.Publisher.EndAll();
            entry.Cancellation?.Dispose();
            entry.Cancellation = null;
            SetStatus(entry, ModuleStatus.Faulted, ex.Message);

            if (scheduleRetryOnFailure && !_disposed && entry.RetryCount < MaxStartRetries)
            {
                ScheduleRetry(entry);
            }
        }
    }

    private void ScheduleRetry(Entry entry)
    {
        var attempt = entry.RetryCount++;
        var delay = RetryDelays[Math.Min(attempt, RetryDelays.Length - 1)];
        entry.CancelPendingRetry();
        var cts = entry.RetryCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, _time, cts.Token).ConfigureAwait(false);
                if (_disposed || cts.IsCancellationRequested)
                {
                    return;
                }
                await _lifecycleLock.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    if (!_disposed && entry.Status == ModuleStatus.Faulted)
                    {
                        await StartAsync(entry, scheduleRetryOnFailure: true, cts.Token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    _lifecycleLock.Release();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Retry for module {ModuleId} failed", entry.Module.Manifest.Id);
            }
        });
    }

    private async Task StopAsync(Entry entry, CancellationToken ct)
    {
        try
        {
            entry.Cancellation?.Cancel();
            await entry.Module.StopAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Module {ModuleId} failed to stop cleanly", entry.Module.Manifest.Id);
        }
        finally
        {
            entry.Context?.Publisher.EndAll();
            entry.Cancellation?.Dispose();
            entry.Cancellation = null;
            SetStatus(entry, ModuleStatus.Stopped, null);
        }
    }

    private void SetStatus(Entry entry, ModuleStatus status, string? error)
    {
        entry.Status = status;
        entry.Error = error;
        StatusChanged?.Invoke(this, new ModuleState(entry.Module.Manifest, status, error));
    }

    private sealed class Entry(IModule module)
    {
        public IModule Module { get; } = module;
        public ModuleStatus Status { get; set; }
        public string? Error { get; set; }
        public int RetryCount { get; set; }
        public CancellationTokenSource? Cancellation { get; set; }
        public CancellationTokenSource? RetryCts { get; set; }
        public ModuleContext? Context { get; set; }
        public ModuleSettingsView Settings { get; } = new();

        public void CancelPendingRetry()
        {
            if (RetryCts is not null)
            {
                try { RetryCts.Cancel(); } catch (ObjectDisposedException) { }
                RetryCts.Dispose();
                RetryCts = null;
            }
        }
    }

    /// <summary>Forces the source module id and tracks what the module published so it can be cleaned up.</summary>
    internal sealed class ScopedPublisher(string moduleId, IActivityPublisher inner, Func<bool>? notifications = null) : IActivityPublisher
    {
        private readonly Lock _gate = new();
        private readonly HashSet<string> _published = [];

        public bool Publish(Activity activity)
        {
            if (activity.Category == ActivityCategory.Notification && notifications?.Invoke() == false) return false;
            var scoped = activity with { SourceModuleId = moduleId };
            lock (_gate)
            {
                _published.Add(scoped.Id);
            }
            return inner.Publish(scoped);
        }

        public void End(string activityId)
        {
            lock (_gate)
            {
                if (!_published.Remove(activityId))
                {
                    return; // a module may only end its own activities
                }
            }
            inner.End(activityId);
        }

        public void EndAll()
        {
            string[] ids;
            lock (_gate)
            {
                ids = [.. _published];
                _published.Clear();
            }
            foreach (var id in ids)
            {
                inner.End(id);
            }
        }
    }

    private sealed class ModuleContext(
        ModuleManifest manifest,
        ScopedPublisher publisher,
        IEventBus events,
        ILogger logger,
        IModuleSettings settings,
        TimeProvider time,
        IServiceProvider services,
        CapabilityRegistry capabilities) : IModuleContext
    {
        public ModuleManifest Manifest => manifest;
        public ScopedPublisher Publisher => publisher;
        public IActivityPublisher Activities => publisher;
        public IEventBus Events => events;
        public ILogger Logger => logger;
        public IModuleSettings Settings => settings;
        public TimeProvider Time => time;

        public T? GetService<T>() where T : class =>
            capabilities.IsAllowed(typeof(T), manifest.Capabilities) ? services.GetService(typeof(T)) as T : null;
    }

    private sealed class ModuleSettingsView : IModuleSettings
    {
        private Dictionary<string, string> _values = [];

        public event EventHandler? Changed;

        public string Get(string key) => _values.TryGetValue(key, out var v) ? v : string.Empty;

        public bool Notifications { get; set; } = true;
        public Widgets.WidgetOptions Options { get; private set; } = new();

        public void Update(ModuleManifest manifest, ModuleSettings? settings, Widgets.WidgetOptions options)
        {
            var next = manifest.Settings.ToDictionary(s => s.Key, s => s.DefaultValue, StringComparer.Ordinal);
            if (settings is not null)
            {
                foreach (var (k, v) in settings.Values)
                {
                    if (next.ContainsKey(k))
                    {
                        next[k] = v; // unknown keys from imported files are ignored
                    }
                }
            }
            var changed = Options != options || next.Count != _values.Count || next.Any(kv => !_values.TryGetValue(kv.Key, out var old) || old != kv.Value);
            Options = options;
            _values = next;
            if (changed)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
