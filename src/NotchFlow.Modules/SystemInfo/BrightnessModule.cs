using System.Globalization;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;

namespace NotchFlow.Modules.SystemInfo;

/// <summary>Raised on the event bus by the island UI's brightness control.</summary>
public sealed record BrightnessRequest(int Percent);

/// <summary>
/// Brightness for displays that expose WMI brightness (most laptop panels). External monitors
/// (DDC/CI) are a later milestone; when unsupported the module publishes nothing.
/// </summary>
public sealed class BrightnessModule : ModuleBase
{
    public const string Id = "brightness";
    public const string ActivityId = "brightness:hud";
    private IBrightnessService? _brightness;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Brightness",
        "Adjust built-in display brightness where Windows allows it.",
        ModuleCapability.Brightness, [ActivityCategory.Brightness]);

    public bool IsSupported => _brightness?.Get().IsSupported == true;

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _brightness = Context.GetService<IBrightnessService>();
        if (_brightness is null || !_brightness.Get().IsSupported)
        {
            throw new PlatformNotSupportedException("Built-in display brightness control is not supported on this monitor.");
        }
        Track(Context.Events.Subscribe<BrightnessRequest>(r => Set(r.Percent)));
        return Task.CompletedTask;
    }

    public override Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken)
    {
        if (actionId.StartsWith("set:", StringComparison.Ordinal)
            && int.TryParse(actionId.AsSpan(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pct))
        {
            Set(pct);
        }
        return Task.CompletedTask;
    }

    private void Set(int percent)
    {
        if (_brightness is null || !_brightness.TrySet(Math.Clamp(percent, 0, 100)))
        {
            return;
        }
        var now = Context.Time.GetUtcNow();
        var state = _brightness.Get();
        Context.Activities.Publish(new Activity
        {
            Id = ActivityId,
            SourceModuleId = Id,
            Category = ActivityCategory.Brightness,
            Title = $"{state.Percent}%",
            IconGlyph = Glyphs.Brightness,
            Progress = state.Percent / 100.0,
            Timestamp = now,
            ExpiresAt = now.AddSeconds(2),
            Persistence = PersistencePolicy.Temporary,
        });
    }
}
