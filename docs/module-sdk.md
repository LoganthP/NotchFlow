# Module SDK (contract 1.0)

Modules turn system state into activities. In this release only the built-in, trusted modules are loaded;
the contract is documented and versioned so third-party modules can follow (see "Third-party modules").

## Contract

```csharp
public interface IModule
{
    ModuleManifest Manifest { get; }
    Task StartAsync(IModuleContext context, CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
    Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken);
}

public sealed record ModuleManifest(
    string Id,                      // ^[a-z0-9][a-z0-9._-]{0,63}$
    string Name, string Description,
    Version Version,
    Version ContractVersion,        // ModuleContract.Current; the major must match the host
    ModuleCapability Capabilities,  // what platform services the module may use
    IReadOnlyList<ActivityCategory> ActivityCategories,
    IReadOnlyList<SettingDescriptor> Settings,   // rendered generically by the settings studio
    bool EnabledByDefault = true);
```

`IModuleContext` gives a module:

| Member | Purpose |
|---|---|
| `Activities` | `Publish(Activity)` / `End(id)`. The source module id is forced to yours; you can only end your own activities. |
| `Events` | In-process event bus (e.g. `StartTimerRequest`). |
| `Settings` | Your settings values, keyed by `SettingDescriptor.Key`; unknown keys are ignored. `Changed` event. |
| `Time` | `TimeProvider`: use it for all timers so tests can control time. |
| `GetService<T>()` | Platform service, or `null` if you did not declare the capability or the OS lacks it. |
| `Logger` | Local log. Never log personal content (titles, cursor positions, keystrokes). |

## Writing a module

```csharp
public sealed class CoffeeModule : ModuleBase
{
    public override ModuleManifest Manifest { get; } = Manifest_("coffee", "Coffee", "Reminds you to stand up.",
        ModuleCapability.None, [ActivityCategory.Custom],
        [new SettingDescriptor("minutes", "Every (minutes)", SettingKind.Number, "50", Min: 10, Max: 180)]);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        var every = TimeSpan.FromMinutes(Context.Settings.GetDouble("minutes"));
        Track(Context.Time.CreateTimer(_ =>
        {
            var now = Context.Time.GetUtcNow();
            Context.Activities.Publish(new Activity
            {
                Id = "coffee:nudge", SourceModuleId = "coffee", Category = ActivityCategory.Custom,
                Title = "Stand up and stretch", Timestamp = now, ExpiresAt = now.AddSeconds(8),
                Persistence = PersistencePolicy.Temporary, Priority = ActivityPriority.Low,
            });
        }, null, every, every));
        return Task.CompletedTask;
    }
}
```

Register it in `BuiltInModules.Create()`. Test it with `ModuleHost` and a `FakeTimeProvider`
(see `tests/NotchFlow.Core.Tests/ModuleTests.cs`).

## Rules

- Be event-driven. If you must poll, poll slowly and only while your activity is visible.
- A module that throws during start is marked *Faulted* and its activities are removed; the island keeps running.
- Never claim capabilities the OS does not give you. If data needs an account or another app's cooperation,
  it needs a user-authorised connector and the `Network`/`CredentialStore` capabilities, with tokens stored in
  the Windows Credential Locker (`NotchFlow.Windows.Security.CredentialStore`).

## Third-party modules (planned)

Not loaded in this release. The intended design:

1. A manifest file declares id, version, contract version, capabilities and a publisher.
2. Packages are signed; NotchFlow verifies the signature before loading.
3. The user approves the requested capabilities once, per module and per version.
4. Modules run out of process and talk to NotchFlow over a narrow IPC channel carrying activities and actions,
   so a misbehaving module cannot read memory, hook input or crash the island.
5. Nothing is ever downloaded and executed automatically.
