using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;
using NotchFlow.Infrastructure.Live;
using NotchFlow.Modules.Media;
using NotchFlow.Modules.Monitoring;
using NotchFlow.Modules.Productivity;
using NotchFlow.Modules.SystemInfo;

namespace NotchFlow.Modules;

public static class BuiltInModules
{
    /// <summary>All trusted, in-box modules. Third-party modules are not loaded in this release.</summary>
    public static IReadOnlyList<IModule> Create() =>
    [
        new ClockModule(),
        new WeatherModule(),
        new MediaModule(),
        new VolumeModule(),
        new BatteryModule(),
        new TimerModule(),
        new BrightnessModule(),
        new SystemMonitorModule(),
        new AppsModule(),
        new DockerModule(),
        new DevServersModule(),
        new GitModule(),
    ];

    /// <summary>Which capability unlocks which platform service.</summary>
    public static CapabilityRegistry Capabilities() => new CapabilityRegistry()
        .Require<IMediaSessionService>(ModuleCapability.MediaSessions)
        .Require<IAudioEndpointService>(ModuleCapability.AudioEndpoint)
        .Require<IPowerService>(ModuleCapability.Power)
        .Require<IBrightnessService>(ModuleCapability.Brightness)
        .Require<IRunningApplicationsService>(ModuleCapability.RunningApplications)
        .Require<LiveDataHub>(ModuleCapability.SystemMetrics);
}
