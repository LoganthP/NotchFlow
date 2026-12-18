using NotchFlow.Core.Geometry;

namespace NotchFlow.Core.Platform;

// Platform service contracts. NotchFlow.Windows implements them; modules depend only on these,
// which keeps modules testable and the boundary between "native OS capability" and "module logic" explicit.

public enum PlaybackStatus
{
    Unknown,
    Stopped,
    Paused,
    Buffering,
    Playing,
}

public enum MediaPlaybackKind
{
    Unknown,
    Music,
    Video,
    Image,
}

public sealed record MediaSessionInfo(
    string SessionId,
    string SourceAppId,
    string SourceAppName,
    string Title,
    string? Artist,
    string? Album,
    PlaybackStatus Status,
    TimeSpan? Position,
    TimeSpan? Duration,
    bool CanPlayPause,
    bool CanGoNext,
    bool CanGoPrevious,
    bool CanSeek,
    DateTimeOffset? PositionUpdatedAt = null,
    double PlaybackRate = 1,
    string? AlbumArtist = null,
    MediaPlaybackKind Kind = MediaPlaybackKind.Unknown)
{
    public bool IsVideo => Kind == MediaPlaybackKind.Video;

    /// <summary>
    /// Apps report position only occasionally; between reports it advances at the playback rate while playing.
    /// Returns null when the app does not report a timeline at all (never invented).
    /// </summary>
    public TimeSpan? EstimatedPosition(DateTimeOffset now)
    {
        if (Position is not { } p)
        {
            return null;
        }
        if (Status != PlaybackStatus.Playing || PositionUpdatedAt is not { } at || at > now)
        {
            return p;
        }
        var estimate = p + TimeSpan.FromTicks((long)((now - at).Ticks * Math.Clamp(PlaybackRate, 0, 4)));
        return Duration is { } d && estimate > d ? d : estimate;
    }

    /// <summary>Identifies the track, so artwork can be refreshed when it changes.</summary>
    public long ArtworkRevision { get; init; }
    public string TrackKey => $"{SessionId}\u001f{Title}\u001f{Artist}\u001f{Album}";
}

/// <summary>Global System Media Transport Controls. Only sessions that apps publish to Windows are visible.</summary>
public interface IMediaSessionService
{
    bool IsSupported { get; }
    IReadOnlyList<MediaSessionInfo> Sessions { get; }
    MediaSessionInfo? CurrentSession { get; }
    event EventHandler? SessionsChanged;

    Task<byte[]?> GetThumbnailAsync(string sessionId, CancellationToken ct);
    Task<bool> TogglePlayPauseAsync(string sessionId, CancellationToken ct);
    Task<bool> NextAsync(string sessionId, CancellationToken ct);
    Task<bool> PreviousAsync(string sessionId, CancellationToken ct);
    Task<bool> SeekAsync(string sessionId, TimeSpan position, CancellationToken ct);

    /// <summary>Session the user picked in the media player; null follows whatever is playing.</summary>
    string? PreferredSessionId { get; }

    void SelectSession(string? sessionId);
}

public sealed record AudioEndpointInfo(string Id, string Name, bool IsDefault);

public sealed record VolumeState(double Level, bool IsMuted, AudioEndpointInfo? Device);

/// <summary>Default render endpoint via Core Audio.</summary>
public interface IAudioEndpointService
{
    bool IsSupported { get; }
    VolumeState State { get; }

    /// <summary>Raised for external changes (keyboard, other apps) and our own. <c>IsOwnChange</c> lets the UI avoid feedback loops.</summary>
    event EventHandler<(VolumeState State, bool IsOwnChange)>? Changed;
    event EventHandler? DevicesChanged;

    void SetLevel(double level);
    void SetMuted(bool muted);
    IReadOnlyList<AudioEndpointInfo> GetOutputDevices();

    /// <summary>Switching the default device uses an undocumented Windows interface; returns false when unavailable.</summary>
    bool TrySetDefaultDevice(string deviceId);
}

public enum BatteryChargeState
{
    NotPresent,
    Discharging,
    Charging,
    Full,
    Unknown,
}

public sealed record PowerState(bool HasBattery, int? Percent, BatteryChargeState Charge, bool EnergySaverOn, TimeSpan? EstimatedRemaining);

public interface IPowerService
{
    PowerState State { get; }
    event EventHandler<PowerState>? Changed;

    /// <summary>Raised on system suspend (true) and resume (false).</summary>
    event EventHandler<bool>? SuspendResume;
}

public sealed record BrightnessState(bool IsSupported, int Percent);

public interface IBrightnessService
{
    BrightnessState Get();
    bool TrySet(int percent);
}

public sealed record RunningApplication(string WindowId, string AppName, string? ExecutablePath, bool IsForeground);

/// <summary>Top-level user-facing windows only. No process scanning, no command lines, no window titles.</summary>
public interface IRunningApplicationsService
{
    IReadOnlyList<RunningApplication> GetApplications();
    bool TryActivate(string windowId);
    event EventHandler? ForegroundChanged;
}

public interface IMonitorService
{
    IReadOnlyList<MonitorInfo> Monitors { get; }
    event EventHandler? DisplaysChanged;
    PointD GetCursorPosition();
}

public interface IFullscreenDetector
{
    /// <summary>True when a fullscreen app, presentation or game is in front (best effort).</summary>
    bool IsFullscreenActive();
}

public interface IStartupRegistration
{
    bool IsEnabled { get; }
    void SetEnabled(bool enabled);
}

public interface ISystemPreferences
{
    bool PrefersReducedMotion { get; }
    bool IsHighContrast { get; }
    bool IsDarkMode { get; }
    event EventHandler? Changed;
}

public enum LocationPermissionState
{
    Unknown,
    Allowed,
    Denied,
    Disabled,
    Unavailable,
}

public sealed record LocationResult(
    LocationPermissionState Permission,
    double? Latitude,
    double? Longitude,
    string? Message = null)
{
    public bool HasCoordinates => Permission == LocationPermissionState.Allowed && Latitude is not null && Longitude is not null;
}

/// <summary>Approximate city-level location using Windows Location Services. Never tracks continuous GPS.</summary>
public interface ILocationService
{
    Task<LocationPermissionState> GetPermissionStatusAsync(CancellationToken ct = default);
    Task<LocationResult> DetectApproximateLocationAsync(CancellationToken ct = default);
}

/// <summary>City search and reverse geocoding into human-readable city, region, and country names.</summary>
public interface IGeocodingService
{
    Task<IReadOnlyList<Widgets.WeatherLocation>> SearchCitiesAsync(string query, CancellationToken ct = default);
    Task<Widgets.WeatherLocation?> ReverseGeocodeAsync(double latitude, double longitude, CancellationToken ct = default);
}
