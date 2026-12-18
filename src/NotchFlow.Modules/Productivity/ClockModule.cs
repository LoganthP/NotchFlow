using System.Globalization;
using NotchFlow.Core.Widgets;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;

namespace NotchFlow.Modules.Productivity;

/// <summary>
/// Ambient clock shown when nothing else is live. Wakes once per minute (once per second only when seconds are shown),
/// aligned to the minute boundary, so idle CPU stays near zero.
/// </summary>
public sealed class ClockModule : ModuleBase
{
    public const string Id = "clock";
    public const string ActivityId = "clock:now";
    private ITimer? _timer;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Clock",
        "Time and date when nothing else is happening.", ModuleCapability.None, [ActivityCategory.Clock],
        []);

    protected override Task OnStartAsync(CancellationToken ct)
    {
        _timer = Context.Time.CreateTimer(_ => Update(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Track(_timer);
        Context.Settings.Changed += OnSettingsChanged;
        Track(() => Context.Settings.Changed -= OnSettingsChanged);
        Update();
        return Task.CompletedTask;
    }

    public static string FormatTime(DateTimeOffset local, bool use24Hour, bool seconds, CultureInfo culture)
    {
        return ClockFormatter.Read(local, new ClockOptions { Use24Hour = use24Hour, LeadingZero = use24Hour, ShowSeconds = seconds },
            TimeZoneInfo.CreateCustomTimeZone("offset", local.Offset, "offset", "offset"), culture).Time;
    }

    /// <summary>Delay until the next visible change, so the timer fires exactly when the text changes.</summary>
    public static TimeSpan DelayToNextTick(DateTimeOffset now, bool seconds)
    {
        if (seconds)
        {
            return TimeSpan.FromMilliseconds(1000 - now.Millisecond);
        }
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Offset).AddMinutes(1);
        return next - now;
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        var utc = Context.Time.GetUtcNow();
        var options = Context.Settings.Options.Clock;
        var reading = ClockFormatter.Read(utc, options, Context.Time.LocalTimeZone);
        var seconds = reading.Seconds.Length > 0;
        var zones = options.TimeZones.Take(3)
            .Select(id => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz) ? $"{ShortName(tz)} {ClockFormatter.Read(utc, options with { Zone = id }).Time}" : null)
            .OfType<string>();
        var subtitle = string.Join( " · ", new[] { reading.Date }.Concat(zones).Where(x => x.Length > 0));

        Context.Activities.Publish(new Activity
        {
            Id = ActivityId,
            SourceModuleId = Id,
            Category = ActivityCategory.Clock,
            Priority = ActivityPriority.Ambient,
            Title = reading.Time,
            Subtitle = subtitle,
            IconGlyph = Glyphs.Clock,
            Timestamp = utc,
            Persistence = PersistencePolicy.Persistent,
            Modes = PresentationModes.Compact | PresentationModes.Active | PresentationModes.Expanded,
        });

        _timer?.Change(DelayToNextTick(reading.Local, seconds), Timeout.InfiniteTimeSpan);
    }

    private static string ShortName(TimeZoneInfo tz)
    {
        var id = tz.Id;
        var slash = id.LastIndexOf('/');
        return slash >= 0 ? id[(slash + 1)..].Replace('_', ' ') : tz.StandardName;
    }
}
