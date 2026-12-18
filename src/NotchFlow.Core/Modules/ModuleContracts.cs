using Microsoft.Extensions.Logging;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Events;

namespace NotchFlow.Core.Modules;

/// <summary>Version of the module contract. Modules declare the version they were built against.</summary>
public static class ModuleContract
{
    public static readonly Version Current = new(1, 1);
}

/// <summary>Capabilities a module must declare. The host grants only what is declared and allowed.</summary>
[Flags]
public enum ModuleCapability
{
    None = 0,
    MediaSessions = 1 << 0,
    AudioEndpoint = 1 << 1,
    Power = 1 << 2,
    Brightness = 1 << 3,
    RunningApplications = 1 << 4,
    Network = 1 << 5,
    Notifications = 1 << 6,
    Calendar = 1 << 7,
    CredentialStore = 1 << 8,
    SystemMetrics = 1 << 9,
    ProcessList = 1 << 10,
    ContainerEngine = 1 << 11,
    Repositories = 1 << 12,
}

public enum SettingKind
{
    Toggle,
    Number,
    Text,
    Choice,
}

/// <summary>One entry of a module's settings schema; the settings UI renders these generically.</summary>
public sealed record SettingDescriptor(
    string Key,
    string Label,
    SettingKind Kind,
    string DefaultValue,
    string? Description = null,
    double? Min = null,
    double? Max = null,
    IReadOnlyList<string>? Choices = null);

public sealed record ModuleManifest(
    string Id,
    string Name,
    string Description,
    Version Version,
    Version ContractVersion,
    ModuleCapability Capabilities,
    IReadOnlyList<ActivityCategory> ActivityCategories,
    IReadOnlyList<SettingDescriptor> Settings,
    bool EnabledByDefault = true);

/// <summary>Read access to the module's own settings values (strings keyed by <see cref="SettingDescriptor.Key"/>).</summary>
public interface IModuleSettings
{
    Widgets.WidgetOptions Options => new();
    string Get(string key);
    bool GetBool(string key) => bool.TryParse(Get(key), out var b) && b;
    double GetDouble(string key) =>
        double.TryParse(Get(key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
    event EventHandler? Changed;
}

/// <summary>Everything a module may touch. Platform services are resolved through <see cref="GetService{T}"/>
/// and are only returned when the module declared the matching capability.</summary>
public interface IModuleContext
{
    ModuleManifest Manifest { get; }
    IActivityPublisher Activities { get; }
    IEventBus Events { get; }
    ILogger Logger { get; }
    IModuleSettings Settings { get; }
    TimeProvider Time { get; }
    T? GetService<T>() where T : class;
}

/// <summary>Lifecycle contract every module implements.</summary>
public interface IModule
{
    ModuleManifest Manifest { get; }

    Task StartAsync(IModuleContext context, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);

    /// <summary>Executes a user-invoked action on one of this module's activities.</summary>
    Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken);
}

/// <summary>Maps service types to the capability that unlocks them. Registered by the host.</summary>
public sealed class CapabilityRegistry
{
    private readonly Dictionary<Type, ModuleCapability> _requirements = [];

    public CapabilityRegistry Require<T>(ModuleCapability capability)
    {
        _requirements[typeof(T)] = capability;
        return this;
    }

    public bool IsAllowed(Type serviceType, ModuleCapability granted) =>
        !_requirements.TryGetValue(serviceType, out var needed) || granted.HasFlag(needed);
}
