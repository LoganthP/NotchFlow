using NotchFlow.Core.Modules;

namespace NotchFlow.Modules;

/// <summary>Convenience base: stores the context, tracks disposables, cleans up on stop.</summary>
public abstract class ModuleBase : IModule
{
    private readonly List<IDisposable> _disposables = [];

    protected IModuleContext Context { get; private set; } = null!;

    public abstract ModuleManifest Manifest { get; }

    public async Task StartAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        Context = context;
        await OnStartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await OnStopAsync(cancellationToken).ConfigureAwait(false);
        foreach (var d in _disposables)
        {
            d.Dispose();
        }
        _disposables.Clear();
    }

    public virtual Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken) => Task.CompletedTask;

    protected abstract Task OnStartAsync(CancellationToken ct);

    protected virtual Task OnStopAsync(CancellationToken ct) => Task.CompletedTask;

    protected void Track(IDisposable disposable) => _disposables.Add(disposable);

    protected void Track(Action unsubscribe) => _disposables.Add(new ActionDisposable(unsubscribe));

    protected static ModuleManifest Manifest_(string id, string name, string description, ModuleCapability caps,
        Core.Activities.ActivityCategory[] categories, SettingDescriptor[]? settings = null, bool enabledByDefault = true) =>
        new(id, name, description, new Version(1, 0, 0), ModuleContract.Current, caps, categories, settings ?? [], enabledByDefault);

    private sealed class ActionDisposable(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}

/// <summary>Segoe Fluent Icons glyphs used by built-in modules.</summary>
public static class Glyphs
{
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string Next = "\uE893";
    public const string Previous = "\uE892";
    public const string Volume = "\uE767";
    public const string Mute = "\uE74F";
    public const string Battery = "\uE83F";
    public const string BatteryCharging = "\uEA93";
    public const string Brightness = "\uE706";
    public const string Timer = "\uE916";
    public const string Clock = "\uE823";
    public const string Stop = "\uE71A";
    public const string Reset = "\uE72C";
    public const string Apps = "\uE71D";
}
