using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Settings;

namespace NotchFlow.Infrastructure.Configuration;

public interface ISettingsStore
{
    NotchFlowSettings Current { get; }
    event EventHandler<NotchFlowSettings>? Changed;

    /// <summary>Loads settings, migrating and repairing them. Never throws for bad files: falls back to defaults.</summary>
    Task<NotchFlowSettings> LoadAsync(CancellationToken ct = default);

    /// <summary>Applies a change immediately (raising <see cref="Changed"/>) and saves after a short debounce.</summary>
    void Update(Func<NotchFlowSettings, NotchFlowSettings> change);

    Task FlushAsync(CancellationToken ct = default);

    Task ExportAsync(string path, CancellationToken ct = default);

    /// <summary>Imports a configuration file. Returns the validation issues that were repaired.</summary>
    Task<IReadOnlyList<ValidationIssue>> ImportAsync(string path, CancellationToken ct = default);

    void ResetToDefaults();
}

/// <summary>
/// JSON settings persisted atomically (write temp file, then replace) with a backup of the last good file.
/// Writes are debounced so dragging a slider does not hammer the disk.
/// </summary>
public sealed class SettingsStore : ISettingsStore, IAsyncDisposable
{
    public const long MaxImportBytes = 256 * 1024;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 16,
    };

    private readonly AppPaths _paths;
    private readonly ILogger _logger;
    private readonly TimeSpan _debounce;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly Lock _gate = new();
    private CancellationTokenSource? _pendingSave;
    private NotchFlowSettings _current = NotchFlowSettings.Default;

    public SettingsStore(AppPaths paths, ILogger<SettingsStore>? logger = null, TimeSpan? debounce = null)
    {
        _paths = paths;
        _logger = logger ?? NullLogger<SettingsStore>.Instance;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(400);
    }

    public NotchFlowSettings Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<NotchFlowSettings>? Changed;

    public async Task<NotchFlowSettings> LoadAsync(CancellationToken ct = default)
    {
        _paths.EnsureCreated();
        var loaded = await TryReadAsync(_paths.SettingsFile, ct).ConfigureAwait(false)
            ?? await TryReadAsync(_paths.SettingsBackupFile, ct).ConfigureAwait(false)
            ?? NotchFlowSettings.Default;

        var result = SettingsValidator.Validate(loaded);
        foreach (var issue in result.Issues)
        {
            _logger.LogWarning("Settings repaired at {Path}: {Message}", issue.Path, issue.Message);
        }
        Set(result.Sanitized, raise: true);
        return result.Sanitized;
    }

    public void Update(Func<NotchFlowSettings, NotchFlowSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        NotchFlowSettings next;
        lock (_gate)
        {
            next = SettingsValidator.Validate(change(_current)).Sanitized;
        }
        Set(next, raise: true);
        ScheduleSave();
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        CancellationTokenSource? pending;
        lock (_gate)
        {
            pending = _pendingSave;
            _pendingSave = null;
        }
        if (pending is not null)
        {
            await pending.CancelAsync().ConfigureAwait(false);
            pending.Dispose();
        }
        await WriteAsync(Current, ct).ConfigureAwait(false);
    }

    public async Task ExportAsync(string path, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(Current, JsonOptions);
        await File.WriteAllTextAsync(path, json, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ValidationIssue>> ImportAsync(string path, CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Configuration file not found.", path);
        }
        if (info.Length > MaxImportBytes)
        {
            throw new InvalidDataException($"Configuration file is larger than {MaxImportBytes / 1024} KB.");
        }

        var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        var parsed = Deserialize(text) ?? throw new InvalidDataException("The file is not a NotchFlow configuration.");
        var result = SettingsValidator.Validate(parsed);
        Set(result.Sanitized, raise: true);
        await FlushAsync(ct).ConfigureAwait(false);
        return result.Issues;
    }

    public void ResetToDefaults()
    {
        Set(NotchFlowSettings.Default, raise: true);
        ScheduleSave();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "Could not save settings on shutdown");
        }
        _ioLock.Dispose();
    }

    /// <summary>Parses JSON and applies schema migrations. Returns null for unreadable content.</summary>
    public static NotchFlowSettings? Deserialize(string json)
    {
        try
        {
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 });
            if (node is not JsonObject obj)
            {
                return null;
            }
            SettingsMigrations.Migrate(obj);
            return obj.Deserialize<NotchFlowSettings>(JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Set(NotchFlowSettings next, bool raise)
    {
        // Always raise: records compare nested dictionaries by reference, so equality cannot detect every change.
        lock (_gate)
        {
            _current = next;
        }
        if (raise)
        {
            Changed?.Invoke(this, next);
        }
    }

    private void ScheduleSave()
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            _pendingSave?.Cancel();
            _pendingSave?.Dispose();
            cts = _pendingSave = new CancellationTokenSource();
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_debounce, cts.Token).ConfigureAwait(false);
                await WriteAsync(Current, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Saving settings failed");
            }
        });
    }

    private async Task WriteAsync(NotchFlowSettings settings, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _paths.EnsureCreated();
            var temp = _paths.SettingsFile + ".tmp";
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, ct).ConfigureAwait(false);
            }

            if (File.Exists(_paths.SettingsFile))
            {
                File.Replace(temp, _paths.SettingsFile, _paths.SettingsBackupFile, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, _paths.SettingsFile);
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<NotchFlowSettings?> TryReadAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            var result = Deserialize(text);
            if (result is null)
            {
                _logger.LogWarning("Settings file {Path} is corrupt; ignoring it", path);
            }
            return result;
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not read {Path}", path);
            return null;
        }
    }
}
