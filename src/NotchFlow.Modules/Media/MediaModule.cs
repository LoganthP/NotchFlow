using System.Globalization;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;

namespace NotchFlow.Modules.Media;

/// <summary>Artwork bytes produced for the UI. Published on the event bus; activities carry only the key.</summary>
public sealed record ArtworkAvailable(string Key, byte[] Data);

/// <summary>
/// Current artwork state for the media widget. <see cref="ArtworkKey"/> is genuine track art;
/// <see cref="SourceIconKey"/> is an image the app supplied that turned out to be its own icon (shown small, never as art).
/// </summary>
public sealed record MediaArtworkChanged(string? TrackKey, string? ArtworkKey, string? SourceIconKey, bool Loading);

/// <summary>
/// Shows the current Global SMTC media session (Spotify, browsers, most players that publish to Windows).
/// Event-driven: no polling.
/// <para>
/// Artwork: browsers often publish the title first and the cover a moment later, and until then expose their own
/// app icon as the thumbnail. So artwork is fetched on every track change with short retries, a repeated cover is withheld across
/// unrelated albums, and stale requests are cancelled
/// when the track changes again.
/// </para>
/// </summary>
public sealed class MediaModule : ModuleBase
{
    public const string Id = "media";
    public const string ActivityId = "media:now-playing";

    internal static readonly TimeSpan[] RetryDelays = [TimeSpan.Zero, TimeSpan.FromMilliseconds(700), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    private readonly Lock _gate = new();
    private readonly ArtworkClassifier _classifier = new();
    private IMediaSessionService? _media;
    private CancellationTokenSource? _artworkCts;
    private string? _trackKey;
    private string? _artworkKey;
    private string? _sourceIconKey;
    private DateTimeOffset? _pausedSince;
    private long _revision;
    private string? _album;
    private bool _sameAlbum;
    private bool _enabled;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Music and media",
        "Now playing from apps that publish to Windows media controls.",
        ModuleCapability.MediaSessions, [ActivityCategory.Media],
        []);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _media = Context.GetService<IMediaSessionService>();
        if (_media is null || !_media.IsSupported)
        {
            throw new PlatformNotSupportedException("Windows media transport controls are unavailable.");
        }
        _media.SessionsChanged += OnSessionsChanged;
        Track(() => _media.SessionsChanged -= OnSessionsChanged);
        Context.Settings.Changed += OnSessionsChanged;
        Track(() => Context.Settings.Changed -= OnSessionsChanged);
        Track(() => { CancelArtwork(); _trackKey = null; _pausedSince = null; });
        OnSessionsChanged(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public override async Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken)
    {
        if (_media is null)
        {
            return;
        }
        if (actionId.StartsWith("session:", StringComparison.Ordinal))
        {
            var target = actionId["session:".Length..];
            _media.SelectSession(target.Length == 0 ? null : target);
            return;
        }
        if (_media.CurrentSession is not { } s)
        {
            return;
        }
        if (actionId.StartsWith("seek:", StringComparison.Ordinal)
            && double.TryParse(actionId.AsSpan(5), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            if (s.CanSeek && s.Duration is { } d)
            {
                await _media.SeekAsync(s.SessionId, TimeSpan.FromSeconds(Math.Clamp(seconds, 0, d.TotalSeconds)), cancellationToken).ConfigureAwait(false);
            }
            return;
        }
        _ = actionId switch
        {
            "playpause" => await _media.TogglePlayPauseAsync(s.SessionId, cancellationToken).ConfigureAwait(false),
            "next" => await _media.NextAsync(s.SessionId, cancellationToken).ConfigureAwait(false),
            "previous" => await _media.PreviousAsync(s.SessionId, cancellationToken).ConfigureAwait(false),
            _ => false,
        };
    }

    /// <summary>Pure mapping from session to activity; separated for testing.</summary>
    public static Activity? ToActivity(MediaSessionInfo? s, string? artworkKey, DateTimeOffset now)
    {
        if (s is null || s.Status is PlaybackStatus.Stopped or PlaybackStatus.Unknown)
        {
            return null;
        }
        var hasTitle = !string.IsNullOrWhiteSpace(s.Title);
        if (!hasTitle && s.Status != PlaybackStatus.Playing)
        {
            return null;
        }

        var position = s.EstimatedPosition(now);
        double? progress = position is { } p && s.Duration is { TotalSeconds: > 0 } d ? Math.Clamp(p / d, 0, 1) : null;
        var playing = s.Status == PlaybackStatus.Playing;
        var title = hasTitle ? s.Title : (s.IsVideo ? $"Playing video in {s.SourceAppName}" : $"Playing in {s.SourceAppName}");
        var subtitle = s.Artist ?? (s.IsVideo ? $"Video · {s.SourceAppName}" : s.SourceAppName);
        var glyph = s.IsVideo ? "\uE714" : (playing ? Glyphs.Play : Glyphs.Pause);
        return new Activity
        {
            Id = ActivityId,
            SourceModuleId = Id,
            Category = ActivityCategory.Media,
            Priority = playing ? ActivityPriority.Normal : ActivityPriority.Low,
            Title = title,
            Subtitle = subtitle,
            ArtworkKey = artworkKey,
            IconGlyph = glyph,
            Progress = progress,
            Timestamp = now,
            Persistence = PersistencePolicy.Persistent,
            Actions =
            [
                new ActivityAction("previous", "Previous track", Glyphs.Previous, s.CanGoPrevious),
                new ActivityAction("playpause", playing ? "Pause" : "Play", playing ? Glyphs.Pause : Glyphs.Play, s.CanPlayPause),
                new ActivityAction("next", "Next track", Glyphs.Next, s.CanGoNext),
            ],
        };
    }

    private void OnSessionsChanged(object? sender, EventArgs e)
    {
        try
        {
            var session = _media?.CurrentSession;
            if (session?.Status == PlaybackStatus.Buffering && session.SessionId == _trackKey?.Split('\u001f')[0]) return;
            if (session is null || session.Status is PlaybackStatus.Unknown or PlaybackStatus.Stopped)
            {
                CancelArtwork();
                lock (_gate)
                {
                    _trackKey = _artworkKey = _sourceIconKey = _album = null;
                    _pausedSince = null;
                }
                Context.Events.Publish(new MediaArtworkChanged(null, null, null, false));
                Context.Activities.End(ActivityId);
                return;
            }

            var showArtwork = Context.Settings.Options.Media.ShowArtwork;
            bool fetch;
            lock (_gate)
            {
                var changed = session.TrackKey != _trackKey;
                fetch = changed || showArtwork != _enabled || _revision != session.ArtworkRevision;
                _revision = session.ArtworkRevision;
                _enabled = showArtwork;
                if (changed || !showArtwork)
                {
                    _sameAlbum = session.Album is not null && session.Album == _album;
                    _album = session.Album;
                    _trackKey = session.TrackKey;
                    _artworkKey = _sourceIconKey = null;
                }
                if (changed || session.Status != PlaybackStatus.Paused) _pausedSince = null;
                if (session.Status == PlaybackStatus.Paused) _pausedSince ??= Context.Time.GetUtcNow();
            }
            if (fetch && showArtwork) StartArtworkFetch(session, RetryDelays);
            else if (!showArtwork)
            {
                CancelArtwork();
                Context.Events.Publish(new MediaArtworkChanged(session.TrackKey, null, null, false));
            }
            Publish(session);
        }
        catch (Exception ex)
        {
            Context.Logger.LogMediaUpdateFailed(ex);
        }
    }

    private void Publish(MediaSessionInfo session)
    {
        string? art;
        lock (_gate)
        {
            // Compare by TrackKey + SessionId rather than full record equality so live position updates
            // or ArtworkRevision bumps never silently suppress publishing the active media activity.
            if (session.TrackKey != _trackKey || _media?.CurrentSession?.TrackKey != session.TrackKey) return;
            art = _artworkKey;
        }
        var activity = ToActivity(session, art, Context.Time.GetUtcNow());
        if (activity is null)
        {
            Context.Activities.End(ActivityId);
        }
        else
        {
            var options = Context.Settings.Options.Media;
            if (session.Status == PlaybackStatus.Paused && !options.KeepPaused && _pausedSince is { } paused)
                activity = activity with { ExpiresAt = paused.AddSeconds(options.PauseSeconds) };
            Context.Activities.Publish(activity);
        }
    }

    private void StartArtworkFetch(MediaSessionInfo session, IReadOnlyList<TimeSpan> delays)
    {
        CancelArtwork();
        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _artworkCts = cts;
        }
        Context.Events.Publish(new MediaArtworkChanged(session.TrackKey, _artworkKey, _sourceIconKey, true));
        _ = FetchArtworkAsync(session, delays, cts.Token);
    }

    private async Task FetchArtworkAsync(MediaSessionInfo session, IReadOnlyList<TimeSpan> delays, CancellationToken ct)
    {
        try
        {
            foreach (var delay in delays)
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, Context.Time, ct).ConfigureAwait(false);
                }
                var bytes = await _media!.GetThumbnailAsync(session.SessionId, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (bytes is not { Length: > 0 })
                {
                    continue; // app has not published art yet
                }

                var key = ArtworkClassifier.KeyFor(bytes);
                var verdict = _classifier.Classify(session.SourceAppId, session.TrackKey, key);
                if (verdict == ArtworkVerdict.PossiblyStale && !_sameAlbum) continue;
                ct.ThrowIfCancellationRequested();
                Context.Events.Publish(new ArtworkAvailable(key, bytes));
                lock (_gate)
                {
                    if (ct.IsCancellationRequested || _trackKey != session.TrackKey)
                    {
                        return; // track changed meanwhile
                    }
                    if (verdict == ArtworkVerdict.AppIcon)
                    {
                        _sourceIconKey = key;
                    }
                    else
                    {
                        _artworkKey = key;
                    }
                }
                Context.Events.Publish(new MediaArtworkChanged(session.TrackKey, _artworkKey, _sourceIconKey, verdict != ArtworkVerdict.Track));
                if (verdict == ArtworkVerdict.Track && delay > TimeSpan.Zero) break;
                if (verdict == ArtworkVerdict.Track) Publish(session);
            }

            ct.ThrowIfCancellationRequested();
            if (_media?.CurrentSession is { } current && current.TrackKey == session.TrackKey)
            {
                Publish(current);
            }
            Context.Events.Publish(new MediaArtworkChanged(session.TrackKey, _artworkKey, _sourceIconKey, false));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Context.Logger.LogMediaUpdateFailed(ex);
        }
    }

    private void CancelArtwork()
    {
        CancellationTokenSource? old;
        lock (_gate)
        {
            old = _artworkCts;
            _artworkCts = null;
        }
        old?.Cancel();
        old?.Dispose();
    }
}

public enum ArtworkVerdict
{
    /// <summary>Looks like genuine artwork for this track.</summary>
    Track,
    /// <summary>Same image the previous track ended with: may be the old cover lingering.</summary>
    PossiblyStale,
    /// <summary>An image this app keeps showing first and then replacing: its own placeholder icon.</summary>
    AppIcon,
}

/// <summary>
/// Learns, in memory for this session only, which image each app uses as a placeholder.
/// An image counts as a placeholder once the app has replaced it with different art for two different tracks.
/// Album covers shared by many tracks are never replaced, so they are never mistaken for an icon.
/// </summary>
public sealed class ArtworkClassifier
{
    private readonly Dictionary<string, AppState> _apps = [];
    private readonly Lock _gate = new();

    public static string KeyFor(ReadOnlySpan<byte> bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..32];

    public ArtworkVerdict Classify(string appId, string trackKey, string imageKey)
    {
        lock (_gate)
        {
            if (!_apps.TryGetValue(appId, out var app))
            {
                if (_apps.Count >= 32) _apps.Remove(_apps.Keys.First());
                app = new AppState();
                _apps[appId] = app;
            }

            if (app.Counted.Count >= 128) { app.Counted.Clear(); app.Replacements.Clear(); }
            if (app.CurrentTrack != trackKey)
            {
                app.PreviousTrackImage = app.CurrentImage;
                app.CurrentTrack = trackKey;
                app.FirstImage = null;
                app.CurrentImage = null;
            }

            if (app.FirstImage is { } first && first != imageKey && app.Counted.Add((trackKey, first)))
            {
                // The app swapped the first image for this track: count it toward being a placeholder.
                app.Replacements[first] = app.Replacements.GetValueOrDefault(first) + 1;
            }
            app.FirstImage ??= imageKey;
            app.CurrentImage = imageKey;

            if (app.Replacements.GetValueOrDefault(imageKey) >= 2)
            {
                return ArtworkVerdict.AppIcon;
            }
            return imageKey == app.PreviousTrackImage ? ArtworkVerdict.PossiblyStale : ArtworkVerdict.Track;
        }
    }

    private sealed class AppState
    {
        public string? CurrentTrack;
        public string? FirstImage;
        public string? CurrentImage;
        public string? PreviousTrackImage;
        public readonly Dictionary<string, int> Replacements = [];
        public readonly HashSet<(string, string)> Counted = [];
    }
}

internal static partial class MediaLog
{
    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Warning, Message = "Media session update failed")]
    public static partial void LogMediaUpdateFailed(this Microsoft.Extensions.Logging.ILogger logger, Exception ex);
}
