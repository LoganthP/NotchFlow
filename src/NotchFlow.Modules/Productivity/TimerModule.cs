using System.Globalization;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;

namespace NotchFlow.Modules.Productivity;

public enum TimerKind
{
    Countdown,
    Stopwatch,
    Pomodoro,
}

public enum PomodoroPhase
{
    Focus,
    ShortBreak,
    LongBreak,
}

/// <summary>Raised on the event bus to start a timer from the UI.</summary>
public sealed record StartTimerRequest(TimerKind Kind, TimeSpan Duration);

/// <summary>Pure timer state; all arithmetic in UTC ticks so it survives sleep correctly.</summary>
public sealed record TimerState(TimerKind Kind, TimeSpan Duration, DateTimeOffset? StartedAt, TimeSpan Accumulated, PomodoroPhase Phase = PomodoroPhase.Focus, int CompletedFocusSessions = 0)
{
    public bool IsRunning => StartedAt is not null;

    public TimeSpan Elapsed(DateTimeOffset now) => Accumulated + (StartedAt is { } s ? now - s : TimeSpan.Zero);

    public TimeSpan Remaining(DateTimeOffset now) => Kind == TimerKind.Stopwatch ? TimeSpan.Zero : Max(TimeSpan.Zero, Duration - Elapsed(now));

    public bool IsComplete(DateTimeOffset now) => Kind != TimerKind.Stopwatch && Elapsed(now) >= Duration;

    public TimerState Pause(DateTimeOffset now) => IsRunning ? this with { Accumulated = Elapsed(now), StartedAt = null } : this;

    public TimerState Resume(DateTimeOffset now) => IsRunning ? this : this with { StartedAt = now };

    public TimerState Reset() => this with { StartedAt = null, Accumulated = TimeSpan.Zero };

    /// <summary>Pomodoro: focus → short break (or long break after every 4th focus) → focus.</summary>
    public TimerState NextPomodoroPhase(DateTimeOffset now, TimeSpan focus, TimeSpan shortBreak, TimeSpan longBreak)
    {
        if (Phase == PomodoroPhase.Focus)
        {
            var done = CompletedFocusSessions + 1;
            var isLong = done % 4 == 0;
            return new TimerState(TimerKind.Pomodoro, isLong ? longBreak : shortBreak, now, TimeSpan.Zero, isLong ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak, done);
        }
        return new TimerState(TimerKind.Pomodoro, focus, now, TimeSpan.Zero, PomodoroPhase.Focus, CompletedFocusSessions);
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

/// <summary>
/// Countdown, stopwatch and Pomodoro. Updates once per second only while a timer runs
/// (the UI animates the progress ring between updates).
/// </summary>
public sealed class TimerModule : ModuleBase
{
    public const string Id = "timer";
    public const string ActivityId = "timer:main";
    public const string DoneId = "timer:done";

    private readonly Lock _gate = new();
    private TimerState? _state;
    private ITimer? _tick;

    public override ModuleManifest Manifest { get; } = Manifest_(Id, "Timers",
        "Countdown, stopwatch and Pomodoro focus sessions.",
        ModuleCapability.None, [ActivityCategory.Timer],
        [
            new SettingDescriptor("focusMinutes", "Focus length (minutes)", SettingKind.Number, "25", Min: 1, Max: 180),
            new SettingDescriptor("shortBreakMinutes", "Short break (minutes)", SettingKind.Number, "5", Min: 1, Max: 60),
            new SettingDescriptor("longBreakMinutes", "Long break (minutes)", SettingKind.Number, "15", Min: 1, Max: 90),
        ]);

    public TimerState? State
    {
        get { lock (_gate) { return _state; } }
    }

    protected override Task OnStartAsync(CancellationToken ct)
    {
        Track(Context.Events.Subscribe<StartTimerRequest>(r => Start(r.Kind, r.Duration)));
        _tick = Context.Time.CreateTimer(_ => Tick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Track(_tick);
        return Task.CompletedTask;
    }

    public void Start(TimerKind kind, TimeSpan duration)
    {
        var now = Context.Time.GetUtcNow();
        if (kind == TimerKind.Pomodoro)
        {
            duration = TimeSpan.FromMinutes(Context.Settings.GetDouble("focusMinutes") is > 0 and var f ? f : 25);
        }
        lock (_gate)
        {
            _state = new TimerState(kind, duration, now, TimeSpan.Zero);
        }
        Context.Activities.End(DoneId);
        Publish();
        _tick?.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public override Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken)
    {
        var now = Context.Time.GetUtcNow();
        lock (_gate)
        {
            if (_state is null)
            {
                return Task.CompletedTask;
            }
            _state = actionId switch
            {
                "pause" => _state.Pause(now),
                "resume" => _state.Resume(now),
                "reset" => _state.Reset(),
                _ => _state,
            };
        }
        if (actionId == "stop")
        {
            Stop();
            return Task.CompletedTask;
        }
        _tick?.Change(State?.IsRunning == true ? TimeSpan.FromSeconds(1) : Timeout.InfiniteTimeSpan, TimeSpan.FromSeconds(1));
        Publish();
        return Task.CompletedTask;
    }

    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1
            ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    public static Activity ToActivity(TimerState s, DateTimeOffset now)
    {
        var shown = s.Kind == TimerKind.Stopwatch ? s.Elapsed(now) : s.Remaining(now);
        var title = s.Kind switch
        {
            TimerKind.Stopwatch => "Stopwatch",
            TimerKind.Pomodoro => s.Phase == PomodoroPhase.Focus ? "Focus" : "Break",
            _ => "Timer",
        };
        double? progress = s.Kind == TimerKind.Stopwatch || s.Duration <= TimeSpan.Zero ? null : Math.Clamp(s.Elapsed(now) / s.Duration, 0, 1);
        return new Activity
        {
            Id = ActivityId,
            SourceModuleId = Id,
            Category = ActivityCategory.Timer,
            Priority = ActivityPriority.Normal,
            Title = Format(shown),
            Subtitle = s.IsRunning ? title : $"{title} · paused",
            IconGlyph = Glyphs.Timer,
            Progress = progress,
            Timestamp = now,
            Persistence = PersistencePolicy.Persistent,
            Actions =
            [
                s.IsRunning ? new ActivityAction("pause", "Pause", Glyphs.Pause) : new ActivityAction("resume", "Resume", Glyphs.Play),
                new ActivityAction("reset", "Reset", Glyphs.Reset),
                new ActivityAction("stop", "Stop", Glyphs.Stop),
            ],
        };
    }

    private void Tick()
    {
        var now = Context.Time.GetUtcNow();
        TimerState? s;
        string? completedTitle = null;
        lock (_gate)
        {
            s = _state;
            if (s is null)
            {
                return;
            }
            if (s.IsComplete(now))
            {
                if (s.Kind == TimerKind.Pomodoro)
                {
                    completedTitle = s.Phase == PomodoroPhase.Focus ? "Focus session done" : "Break over";
                    _state = s.NextPomodoroPhase(now,
                        TimeSpan.FromMinutes(Positive(Context.Settings.GetDouble("focusMinutes"), 25)),
                        TimeSpan.FromMinutes(Positive(Context.Settings.GetDouble("shortBreakMinutes"), 5)),
                        TimeSpan.FromMinutes(Positive(Context.Settings.GetDouble("longBreakMinutes"), 15)));
                }
                else
                {
                    completedTitle = "Timer done";
                    _state = null;
                }
            }
        }

        if (completedTitle is not null)
        {
            Context.Activities.Publish(new Activity
            {
                Id = DoneId,
                SourceModuleId = Id,
                Category = ActivityCategory.Notification,
                Priority = ActivityPriority.High,
                Title = completedTitle,
                IconGlyph = Glyphs.Timer,
                Timestamp = now,
                ExpiresAt = now.AddSeconds(6),
                Persistence = PersistencePolicy.Temporary,
            });
            if (State is null)
            {
                Stop();
                return;
            }
        }
        Publish();
    }

    private void Stop()
    {
        lock (_gate)
        {
            _state = null;
        }
        _tick?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Context.Activities.End(ActivityId);
    }

    private void Publish()
    {
        var s = State;
        if (s is not null)
        {
            Context.Activities.Publish(ToActivity(s, Context.Time.GetUtcNow()));
        }
    }

    private static double Positive(double v, double fallback) => v > 0 ? v : fallback;
}
