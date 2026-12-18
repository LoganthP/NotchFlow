using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NotchFlow.Core.Platform;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NotchFlow.Windows.Media;

using WinRTStatus = GlobalSystemMediaTransportControlsSessionPlaybackStatus;

/// <summary>
/// Global System Media Transport Controls (GSMTC). Sees only sessions that apps publish to Windows
/// (Spotify, Chromium/Edge/Firefox tabs with media session, Media Player, many others). No credentials, no scraping.
/// Rebuilds are serialized and coalesced so rapid session switches never race or overwhelm WinRT.
/// </summary>
public sealed class MediaSessionService : IMediaSessionService, IAsyncDisposable
{
    private const int MaxThumbnailBytes = 4 * 1024 * 1024;

    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _rebuildLock = new(1, 1);
    private readonly Dictionary<string, GlobalSystemMediaTransportControlsSession> _sessions = [];
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private Timer? _reconcileTimer;
    private string? _lastReconcileSignature;
    private IReadOnlyList<MediaSessionInfo> _snapshot = [];
    private MediaSessionInfo? _current;
    private int _rebuildPending;
    private long _nextSession;
    private long _revision;
    private bool _disposed;

    public MediaSessionService(ILogger<MediaSessionService>? logger = null) =>
        _logger = logger ?? NullLogger<MediaSessionService>.Instance;

    public bool IsSupported => !_disposed && _manager is not null;

    public IReadOnlyList<MediaSessionInfo> Sessions
    {
        get { lock (_gate) { return _snapshot; } }
    }

    public MediaSessionInfo? CurrentSession
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler? SessionsChanged;

    private volatile string? _preferredSessionId;

    public string? PreferredSessionId => _preferredSessionId;

    public void SelectSession(string? sessionId)
    {
        _preferredSessionId = sessionId;
        RequestRebuild();
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_disposed || _manager is not null)
        {
            return;
        }
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(ct).ConfigureAwait(false);
            if (_disposed)
            {
                return;
            }
            _manager.SessionsChanged += OnManagerChanged;
            _manager.CurrentSessionChanged += OnManagerChanged;
            await RebuildAsync().ConfigureAwait(false);
            // Lightweight reconciliation catches Chromium/Brave sessions (e.g. YouTube Shorts) that occasionally
            // update without raising GSMTC manager-level SessionsChanged notifications.
            _reconcileTimer = new Timer(OnReconcileTick, null, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogWarning("Media transport controls initialization timed out");
            _manager = null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Media transport controls are unavailable");
            _manager = null;
        }
    }

    public async Task<byte[]?> GetThumbnailAsync(string sessionId, CancellationToken ct)
    {
        if (_disposed)
        {
            return null;
        }
        var session = Find(sessionId);
        if (session is null)
        {
            return null;
        }
        try
        {
            var props = await session.TryGetMediaPropertiesAsync().AsTask(ct).ConfigureAwait(false);
            var expected = CurrentSession;
            if (props?.Thumbnail is null || expected?.SessionId != sessionId || props.Title != expected.Title
                || Normalize(props.Artist) != expected.Artist || Normalize(props.AlbumTitle) != expected.Album)
            {
                return null;
            }
            using var stream = await props.Thumbnail.OpenReadAsync().AsTask(ct).ConfigureAwait(false);
            if (stream.Size is 0 or > MaxThumbnailBytes)
            {
                return null;
            }
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            if (await reader.LoadAsync((uint)stream.Size).AsTask(ct).ConfigureAwait(false) != stream.Size) return null;
            var bytes = new byte[stream.Size];
            reader.ReadBytes(bytes);
            using var input = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(input);
            writer.WriteBytes(bytes);
            await writer.StoreAsync().AsTask(ct).ConfigureAwait(false);
            input.Seek(0);
            var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(input).AsTask(ct).ConfigureAwait(false);
            if ((ulong)decoder.PixelWidth * decoder.PixelHeight is 0 or > 32000000) return null;
            return CurrentSession?.TrackKey == expected.TrackKey ? bytes : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Thumbnail unavailable");
            return null;
        }
    }

    public Task<bool> TogglePlayPauseAsync(string sessionId, CancellationToken ct) =>
        Invoke(sessionId, s => s.TryTogglePlayPauseAsync().AsTask(ct));

    public Task<bool> NextAsync(string sessionId, CancellationToken ct) =>
        Invoke(sessionId, s => s.TrySkipNextAsync().AsTask(ct));

    public Task<bool> PreviousAsync(string sessionId, CancellationToken ct) =>
        Invoke(sessionId, s => s.TrySkipPreviousAsync().AsTask(ct));

    public Task<bool> SeekAsync(string sessionId, TimeSpan position, CancellationToken ct) =>
        Invoke(sessionId, s => s.TryChangePlaybackPositionAsync(position.Ticks).AsTask(ct));

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }
        _disposed = true;
        _reconcileTimer?.Dispose();
        _reconcileTimer = null;
        if (_manager is not null)
        {
            try
            {
                _manager.SessionsChanged -= OnManagerChanged;
                _manager.CurrentSessionChanged -= OnManagerChanged;
            }
            catch
            {
            }
        }
        lock (_gate)
        {
            foreach (var s in _sessions.Values)
            {
                UnsubscribeSession(s);
            }
            _sessions.Clear();
        }
        _rebuildLock.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<bool> Invoke(string sessionId, Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        if (_disposed)
        {
            return false;
        }
        var s = Find(sessionId);
        if (s is null)
        {
            return false;
        }
        try
        {
            return await action(s).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Media command failed");
            return false;
        }
    }

    private GlobalSystemMediaTransportControlsSession? Find(string sessionId)
    {
        lock (_gate)
        {
            return _sessions.GetValueOrDefault(sessionId);
        }
    }

    private void OnReconcileTick(object? state)
    {
        if (_disposed || _manager is null)
        {
            return;
        }
        try
        {
            var sessions = _manager.GetSessions();
            var cur = TryGetAppId(_manager.GetCurrentSession()) ?? string.Empty;
            var parts = new List<string>(sessions.Count + 1) { cur };
            foreach (var s in sessions)
            {
                try
                {
                    var id = TryGetAppId(s) ?? string.Empty;
                    var pb = s.GetPlaybackInfo();
                    parts.Add($"{id}:{(int)pb.PlaybackStatus}:{(int)(pb.PlaybackType ?? 0)}");
                }
                catch
                {
                    // Session torn down mid-poll.
                }
            }
            var sig = string.Join('|', parts);
            if (!string.Equals(sig, _lastReconcileSignature, StringComparison.Ordinal))
            {
                _lastReconcileSignature = sig;
                RequestRebuild();
            }
        }
        catch
        {
            // Keep reconciliation completely silent on transient WinRT proxy errors.
        }
    }

    private void OnManagerChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args) => RequestRebuild();

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        Interlocked.Increment(ref _revision);
        RequestRebuild();
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) => RequestRebuild();

    private void RequestRebuild()
    {
        if (_disposed)
        {
            return;
        }
        Interlocked.Exchange(ref _rebuildPending, 1);
        _ = RebuildAsync();
    }

    private async Task RebuildAsync()
    {
        if (_disposed || _manager is null)
        {
            return;
        }
        try
        {
            if (!await _rebuildLock.WaitAsync(0).ConfigureAwait(false))
            {
                return; // another rebuild is already running and will pick up _rebuildPending
            }
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            do
            {
                Interlocked.Exchange(ref _rebuildPending, 0);
                if (_disposed || _manager is null)
                {
                    break;
                }
                await RebuildOnceAsync().ConfigureAwait(false);
            }
            while (!_disposed && Interlocked.CompareExchange(ref _rebuildPending, 0, 0) == 1);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Rebuilding media sessions failed");
        }
        finally
        {
            try { _rebuildLock.Release(); } catch (ObjectDisposedException) { }
            if (!_disposed && Volatile.Read(ref _rebuildPending) != 0) _ = RebuildAsync();
        }
    }

    private async Task RebuildOnceAsync()
    {
        var manager = _manager;
        if (manager is null)
        {
            return;
        }
        var live = manager.GetSessions();
        var current = manager.GetCurrentSession();
        var revision = Interlocked.Read(ref _revision);

        var liveWithIds = new List<(string Id, GlobalSystemMediaTransportControlsSession Session)>(live.Count);
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var appCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in live)
        {
            var appId = TryGetAppId(s);
            if (string.IsNullOrWhiteSpace(appId))
            {
                continue;
            }
            var slot = appCounts.GetValueOrDefault(appId);
            appCounts[appId] = slot + 1;
            lock (_gate)
            {
                // Match by COM equality first; fall back to stable appId+slot so CsWinRT proxy churn never
                // generates new SessionIds (which would break artwork sync, pause timers, and Buffering guards).
                var existing = _sessions.FirstOrDefault(pair => !usedIds.Contains(pair.Key) && SafeEquals(pair.Value, s)).Key
                    ?? _sessions.Keys.FirstOrDefault(k => !usedIds.Contains(k) && k.StartsWith(appId + "#", StringComparison.OrdinalIgnoreCase));
                var assigned = existing ?? $"{appId}#{++_nextSession}";
                usedIds.Add(assigned);
                liveWithIds.Add((assigned, s));
            }
        }

        lock (_gate)
        {
            var ids = new HashSet<string>(liveWithIds.Select(x => x.Id));
            foreach (var gone in _sessions.Keys.Where(k => !ids.Contains(k)).ToList())
            {
                UnsubscribeSession(_sessions[gone]);
                _sessions.Remove(gone);
            }
            foreach (var (id, s) in liveWithIds)
            {
                if (!_sessions.TryGetValue(id, out var prev) || !SafeEquals(prev, s))
                {
                    if (prev is not null)
                    {
                        UnsubscribeSession(prev);
                    }
                    _sessions[id] = s;
                    try
                    {
                        s.MediaPropertiesChanged += OnPropertiesChanged;
                        s.PlaybackInfoChanged += OnSessionChanged;
                        s.TimelinePropertiesChanged += OnSessionChanged;
                    }
                    catch
                    {
                        _sessions.Remove(id);
                    }
                }
            }
        }

        var infos = new List<MediaSessionInfo>(liveWithIds.Count);
        MediaSessionInfo? currentInfo = null;
        foreach (var (id, s) in liveWithIds)
        {
            var appId = TryGetAppId(s) ?? id.Split('#')[0];
            var info = await DescribeAsync(appId, s).ConfigureAwait(false);
            if (info is null)
            {
                continue;
            }
            info = info with { SessionId = id, ArtworkRevision = revision };
            if (info.Status == PlaybackStatus.Stopped) continue;
            infos.Add(info);
            if (current is not null && SafeEquals(s, current))
            {
                currentInfo = info;
            }
        }

        var preferred = _preferredSessionId is { } pid ? infos.FirstOrDefault(i => i.SessionId == pid) : null;
        if (preferred == null && _preferredSessionId is { } stale && liveWithIds.All(pair => pair.Id != stale))
            _preferredSessionId = null;

        currentInfo = SelectActiveSession(infos, currentInfo, preferred);

        var prevCurrentId = _current?.SessionId;
        var prevCurrentTitle = _current?.Title;
        var prevCurrentStatus = _current?.Status;
        lock (_gate)
        {
            _snapshot = infos;
            _current = currentInfo;
        }
        if (prevCurrentId != currentInfo?.SessionId || prevCurrentTitle != currentInfo?.Title || prevCurrentStatus != currentInfo?.Status)
        {
            _logger.LogInformation("Media active session: app={App} kind={Kind} status={Status} title={Title} totalSessions={Count}",
                currentInfo?.SourceAppName ?? "none", currentInfo?.Kind, currentInfo?.Status, currentInfo?.Title ?? string.Empty, infos.Count);
        }
        if (!_disposed)
        {
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Deterministic active-session ranking:
    /// user choice → Windows current (Playing/Buffering) → any Playing (with title, newest update) →
    /// any Buffering → Windows current (Paused) → newest Paused.
    /// </summary>
    public static MediaSessionInfo? SelectActiveSession(IReadOnlyList<MediaSessionInfo> infos, MediaSessionInfo? windowsCurrent, MediaSessionInfo? preferred)
    {
        if (preferred is not null)
        {
            return preferred;
        }
        if (windowsCurrent is { Status: PlaybackStatus.Playing or PlaybackStatus.Buffering })
        {
            return windowsCurrent;
        }
        var playing = infos
            .Where(i => i.Status == PlaybackStatus.Playing)
            .OrderByDescending(i => !string.IsNullOrWhiteSpace(i.Title))
            .ThenByDescending(i => i.PositionUpdatedAt ?? DateTimeOffset.MinValue)
            .FirstOrDefault();
        if (playing is not null)
        {
            return playing;
        }
        var buffering = infos.FirstOrDefault(i => i.Status == PlaybackStatus.Buffering);
        if (buffering is not null)
        {
            return buffering;
        }
        return windowsCurrent
            ?? infos.OrderByDescending(i => i.PositionUpdatedAt ?? DateTimeOffset.MinValue).FirstOrDefault();
    }

    private static bool SafeEquals(GlobalSystemMediaTransportControlsSession a, GlobalSystemMediaTransportControlsSession b)
    {
        try
        {
            return a.Equals(b);
        }
        catch
        {
            return false;
        }
    }

    private void UnsubscribeSession(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            s.MediaPropertiesChanged -= OnPropertiesChanged;
            s.PlaybackInfoChanged -= OnSessionChanged;
            s.TimelinePropertiesChanged -= OnSessionChanged;
        }
        catch
        {
            // Session COM proxy may already be torn down when an app exits abruptly.
        }
    }

    private static string? TryGetAppId(GlobalSystemMediaTransportControlsSession? s)
    {
        if (s is null)
        {
            return null;
        }
        try
        {
            return s.SourceAppUserModelId;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<MediaSessionInfo?> DescribeAsync(string appId, GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            var playback = s.GetPlaybackInfo();
            var timeline = s.GetTimelineProperties();
            var controls = playback.Controls;
            var status = playback.PlaybackStatus switch
            {
                WinRTStatus.Playing => PlaybackStatus.Playing,
                WinRTStatus.Changing => PlaybackStatus.Buffering,
                WinRTStatus.Paused => PlaybackStatus.Paused,
                WinRTStatus.Stopped or WinRTStatus.Closed => PlaybackStatus.Stopped,
                _ => PlaybackStatus.Unknown,
            };
            var kind = playback.PlaybackType switch
            {
                global::Windows.Media.MediaPlaybackType.Music => MediaPlaybackKind.Music,
                global::Windows.Media.MediaPlaybackType.Video => MediaPlaybackKind.Video,
                global::Windows.Media.MediaPlaybackType.Image => MediaPlaybackKind.Image,
                _ => MediaPlaybackKind.Unknown,
            };
            // Guard against Chromium reporting EndTime < StartTime (e.g. negative duration -100ns while Position is valid).
            TimeSpan? duration = timeline.EndTime > timeline.StartTime && timeline.EndTime > TimeSpan.Zero
                ? timeline.EndTime - timeline.StartTime
                : null;
            TimeSpan? position = timeline.Position >= TimeSpan.Zero
                ? (timeline.StartTime > TimeSpan.Zero && timeline.Position >= timeline.StartTime ? timeline.Position - timeline.StartTime : timeline.Position)
                : null;
            if (duration is { } d && position is { } p && p > d)
            {
                position = d;
            }
            // LastUpdatedTime tells us when Position was true, so the UI can advance it smoothly without polling the app.
            DateTimeOffset? updatedAt = timeline.LastUpdatedTime.Year < 2000 ? null : timeline.LastUpdatedTime;
            var rate = playback.PlaybackRate is { } r && r > 0 ? r : 1.0;
            return new MediaSessionInfo(appId, appId, FriendlyAppName(appId), props?.Title ?? string.Empty,
                string.IsNullOrWhiteSpace(props?.Artist) ? null : props!.Artist,
                string.IsNullOrWhiteSpace(props?.AlbumTitle) ? null : props!.AlbumTitle,
                status, position, duration, controls.IsPlayPauseToggleEnabled, controls.IsNextEnabled, controls.IsPreviousEnabled,
                controls.IsPlaybackPositionEnabled, updatedAt, rate,
                string.IsNullOrWhiteSpace(props?.AlbumArtist) ? null : props!.AlbumArtist,
                kind);
        }
        catch
        {
            return null; // session vanished mid-query
        }
    }

    internal static string FriendlyAppName(string appUserModelId)
    {
        var name = appUserModelId;
        var bang = name.LastIndexOf('!');
        if (bang >= 0)
        {
            name = name[(bang + 1)..];
        }
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }
        var underscore = name.IndexOf('_', StringComparison.Ordinal);
        if (underscore > 0 && appUserModelId.Contains('!', StringComparison.Ordinal))
        {
            name = name[..underscore];
        }
        var dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1)
        {
            name = name[(dot + 1)..];
        }
        return name.ToLowerInvariant() switch
        {
            "msedge" => "Microsoft Edge",
            "chrome" => "Google Chrome",
            "brave" => "Brave",
            "firefox" => "Firefox",
            "opera" => "Opera",
            "vivaldi" => "Vivaldi",
            "arc" => "Arc",
            "spotify" or "spotifymusic" => "Spotify",
            "applemusic" => "Apple Music",
            "zunemusic" or "windowsmediaplayer" => "Media Player",
            "vlc" => "VLC",
            "mpv" => "mpv",
            _ => name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : appUserModelId,
        };
    }
}
