using NotchFlow.Core;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Events;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;
using NotchFlow.Infrastructure;
using NotchFlow.Infrastructure.Caching;
using NotchFlow.Infrastructure.Configuration;
using NotchFlow.Windows.Apps;
using NotchFlow.Windows.Display;
using NotchFlow.Windows.Power;

namespace NotchFlow.UI;

/// <summary>Application-level commands the UI can invoke without knowing about the app lifecycle.</summary>
public interface IAppCommands
{
    void OpenSettings(string? section = null);
    void ToggleIsland();
    void ShowIsland();
    void HideIslandTemporarily(TimeSpan duration);
    void TogglePause();
    bool IsPaused { get; }
    bool IsSafeMode { get; }
    bool IsIslandHidden { get; }
    string HotkeyStatus { get; }
    string HealthSummary { get; }
    void SetSafeMode(bool enabled);
    void Restart(bool safeMode = false);
    void Exit();
}

/// <summary>Everything the windows need, assembled once by the composition root in NotchFlow.App.</summary>
public sealed record AppServices(
    AppPaths Paths,
    ISettingsStore Settings,
    IEventBus Events,
    IActivityScheduler Scheduler,
    IslandCoordinator Coordinator,
    ModuleHost Modules,
    MonitorService Monitors,
    FullscreenDetector? Fullscreen,
    SystemPreferences SystemPreferences,
    PowerService Power,
    RunningApplicationsService RunningApps,
    IStartupRegistration Startup,
    ArtworkCache Artwork,
    IAppCommands Commands,
    string Version,
    NotchFlow.Infrastructure.Live.LiveDataHub Live,
    IMediaSessionService? Media,
    IAudioEndpointService? Audio,
    IBrightnessService? Brightness,
    ILocationService? Location = null,
    IGeocodingService? Geocoding = null);
