using System.Globalization;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;

namespace NotchFlow.Modules.SystemInfo;

/// <summary>
/// Temporary volume HUD: when the master volume changes from anywhere, the island briefly shows a slider,
/// then returns to whatever it showed before (handled by the scheduler's temporary-override rule).
/// </summary>
public sealed class VolumeModule : ModuleBase
{
    public const string Id = "volume";
    public const string ActivityId = "volume:hud";

    private IAudioEndpointService? _audio;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Volume",
        "Shows the master volume when it changes and lets you adjust it.",
        ModuleCapability.AudioEndpoint, [ActivityCategory.Volume],
        [new SettingDescriptor("seconds", "Show for (seconds)", SettingKind.Number, "2.2", Min: 0.5, Max: 10)]);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _audio = Context.GetService<IAudioEndpointService>();
        if (_audio is null || !_audio.IsSupported)
        {
            throw new PlatformNotSupportedException("No active Windows audio output device is available.");
        }
        _audio.Changed += OnChanged;
        Track(() => _audio.Changed -= OnChanged);
        return Task.CompletedTask;
    }

    public override Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken)
    {
        if (_audio is null)
        {
            return Task.CompletedTask;
        }
        if (actionId == "mute")
        {
            _audio.SetMuted(!_audio.State.IsMuted);
        }
        else if (actionId.StartsWith("set:", StringComparison.Ordinal)
            && double.TryParse(actionId.AsSpan(4), NumberStyles.Float, CultureInfo.InvariantCulture, out var level))
        {
            _audio.SetLevel(Math.Clamp(level, 0, 1));
        }
        return Task.CompletedTask;
    }

    public static Activity ToActivity(VolumeState state, DateTimeOffset now, TimeSpan showFor)
    {
        var pct = (int)Math.Round(state.Level * 100);
        return new Activity
        {
            Id = ActivityId,
            SourceModuleId = Id,
            Category = ActivityCategory.Volume,
            Priority = ActivityPriority.Normal,
            Title = state.IsMuted ? "Muted" : $"{pct}%",
            Subtitle = state.Device?.Name,
            IconGlyph = state.IsMuted || pct == 0 ? Glyphs.Mute : Glyphs.Volume,
            Progress = state.IsMuted ? 0 : state.Level,
            Timestamp = now,
            ExpiresAt = now + showFor,
            Persistence = PersistencePolicy.Temporary,
            Modes = PresentationModes.Compact | PresentationModes.Active | PresentationModes.Expanded,
            Actions = [new ActivityAction("mute", state.IsMuted ? "Unmute" : "Mute", state.IsMuted ? Glyphs.Volume : Glyphs.Mute)],
        };
    }

    private void OnChanged(object? sender, (VolumeState State, bool IsOwnChange) e)
    {
        var seconds = Context.Settings.GetDouble("seconds");
        var showFor = TimeSpan.FromSeconds(seconds > 0 ? seconds : 2.2);
        Context.Activities.Publish(ToActivity(e.State, Context.Time.GetUtcNow(), showFor));
    }
}
