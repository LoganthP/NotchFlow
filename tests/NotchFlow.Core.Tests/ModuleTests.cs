using Microsoft.Extensions.Time.Testing;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Events;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Settings;
using NotchFlow.Modules;
using NotchFlow.Modules.Media;
using NotchFlow.Modules.Productivity;
using NotchFlow.Modules.SystemInfo;

namespace NotchFlow.Core.Tests;

public class ModuleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));

    private sealed class Services(Dictionary<Type, object> map) : IServiceProvider
    {
        public object? GetService(Type serviceType) => map.GetValueOrDefault(serviceType);
    }

    [Fact]
    public void Weather_excludes_labels_and_checks_boundaries()
    {
        Assert.True(WeatherModule.TryLocation("Home | 51.51 | -0.13", out _, out var coordinates));
        Assert.Equal("latitude=51.51&longitude=-0.13", coordinates);
        Assert.False(WeatherModule.TryLocation("Home | NaN | 11", out _, out _));
        Assert.False(WeatherModule.TryLocation("Home | 92 | 11", out _, out _));
    }

    [Fact]
    public void Weather_parses_provider_data()
    {
        var json = """{"current_units":{"temperature_2m":"°C"},"current":{"time":"2026-12-18T11:15","is_day":1,"temperature_2m":9.8,"apparent_temperature":7.4,"relative_humidity_2m":86,"weather_code":3,"wind_speed_10m":11.9},"hourly":{"time":["2026-12-18T11:00"],"temperature_2m":[9.8],"precipitation_probability":[20]},"daily":{"time":["2026-12-18"],"sunrise":["2026-12-18T08:00"],"sunset":["2026-12-18T16:00"],"temperature_2m_max":[12],"temperature_2m_min":[5]}}""";
        var data = WeatherModule.Parse("London", json, DateTimeOffset.UtcNow);
        Assert.Equal("Overcast", data.Condition);
        Assert.Contains("20%", data.Details);
        Assert.Contains("11:00", data.Hours);
    }

    private sealed class Player : IMediaSessionService
    {
        public bool IsSupported => true;
        public MediaSessionInfo? CurrentSession { get; private set; }
        public IReadOnlyList<MediaSessionInfo> Sessions => CurrentSession is { } s ? [s] : [];
        public string? PreferredSessionId => null;
        public void SelectSession(string? id) { }
        public event EventHandler? SessionsChanged;
        public void Send(PlaybackStatus status, string title = "Song")
        {
            CurrentSession = new("a", "test", "Test", title, "Artist", title, status, null, null, true, true, true, false);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        }
        public Task<byte[]?> GetThumbnailAsync(string id, CancellationToken ct) => Task.FromResult<byte[]?>([1, 2]);
        public Task<bool> NextAsync(string id, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> PreviousAsync(string id, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> TogglePlayPauseAsync(string id, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> SeekAsync(string id, TimeSpan position, CancellationToken ct) => Task.FromResult(false);
    }

    [Fact]
    public async Task Pause_deadline_survives_events_but_resume_cancels_it()
    {
        var player = new Player();
        var (host, scheduler) = CreateHost([new ClockModule(), new MediaModule()], new() { [typeof(IMediaSessionService)] = player });
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);
        player.Send(PlaybackStatus.Playing);
        Assert.NotNull(scheduler.Current.Primary!.ArtworkKey);
        player.Send(PlaybackStatus.Playing, "New");
        Assert.Null(scheduler.Current.Primary!.ArtworkKey);
        player.Send(PlaybackStatus.Paused);
        _time.Advance(TimeSpan.FromSeconds(4));
        player.Send(PlaybackStatus.Paused);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("clock", scheduler.Current.Primary!.SourceModuleId);
        player.Send(PlaybackStatus.Playing);
        player.Send(PlaybackStatus.Paused);
        player.Send(PlaybackStatus.Playing);
        _time.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal("media", scheduler.Current.Primary!.SourceModuleId);
        player.Send(PlaybackStatus.Stopped);
        Assert.Equal("clock", scheduler.Current.Primary!.SourceModuleId);
        await host.DisposeAsync();
    }

    [Theory]
    [InlineData(0, "12.05.01 AM")]
    [InlineData(12, "12.05.01 PM")]
    [InlineData(16, "04.05.01 PM")]
    public void Clock_parts_are_in_display_order(int hour, string expected)
    {
        var instant = new DateTimeOffset(2026, 1, 1, hour, 5, 1, TimeSpan.Zero);
        var options = new Core.Widgets.ClockOptions { Locale = "en-US", Zone = "UTC", ShowSeconds = true, Separator = ".", LeadingZero = true };
        Assert.Equal(expected, Core.Widgets.ClockFormatter.Read(instant, options).Time);
    }

    [Fact]
    public void Clock_observes_DST_and_zone_changes()
    {
        var time = new DateTimeOffset(2026, 3, 8, 6, 59, 0, TimeSpan.Zero);
        var options = new Core.Widgets.ClockOptions { Zone = "America/New_York", Use24Hour = true, Locale = "fr-FR" };
        Assert.Equal("1:59", Core.Widgets.ClockFormatter.Read(time, options).Time);
        Assert.Equal("3:00", Core.Widgets.ClockFormatter.Read(time.AddMinutes(1), options).Time);
        Assert.Equal("12:29", Core.Widgets.ClockFormatter.Read(time, options with { Zone = "Asia/Kolkata" }).Time);
    }

    [Fact]
    public void Legacy_clock_migrates_once()
    {
        var settings = Infrastructure.Configuration.SettingsStore.Deserialize(
            """{ "schemaVersion":2, "modules":{"clock":{"values":{"use24Hour":"true"}}},"widgets":{"clock":{"showSeconds":true}} }""")!;
        Assert.True(settings.Widgets.Clock.Use24Hour);
        Assert.True(settings.Widgets.Clock.ShowSeconds);
    }

    private sealed class FakeAudio : IAudioEndpointService
    {
        public bool IsSupported => true;
        public VolumeState State { get; private set; } = new(0.5, false, new AudioEndpointInfo("spk", "Speakers", true));
        public event EventHandler<(VolumeState State, bool IsOwnChange)>? Changed;
        public event EventHandler? DevicesChanged { add { } remove { } }
        public void SetLevel(double level) { State = State with { Level = level }; Changed?.Invoke(this, (State, true)); }
        public void SetMuted(bool muted) { State = State with { IsMuted = muted }; Changed?.Invoke(this, (State, true)); }
        public IReadOnlyList<AudioEndpointInfo> GetOutputDevices() => [State.Device!];
        public bool TrySetDefaultDevice(string deviceId) => false;
    }

    private sealed class ThrowingModule : IModule
    {
        public ModuleManifest Manifest { get; } = new("broken", "Broken", "", new Version(1, 0), ModuleContract.Current, ModuleCapability.None, [], []);
        public Task StartAsync(IModuleContext context, CancellationToken cancellationToken)
        {
            context.Activities.Publish(new Activity { Id = "x", SourceModuleId = "spoofed", Category = ActivityCategory.Custom, Title = "x" });
            throw new InvalidOperationException("boom");
        }
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private (ModuleHost Host, ActivityScheduler Scheduler) CreateHost(IEnumerable<IModule> modules, Dictionary<Type, object>? services = null)
    {
        var scheduler = new ActivityScheduler(_time);
        var host = new ModuleHost(modules, scheduler, new EventBus(), new Services(services ?? []), BuiltInModules.Capabilities(), time: _time);
        return (host, scheduler);
    }

    [Fact]
    public async Task Faulting_module_is_isolated_and_its_activities_removed()
    {
        var (host, scheduler) = CreateHost([new ThrowingModule(), new ClockModule()]);
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);

        Assert.Equal(ModuleStatus.Faulted, host.States.Single(s => s.Manifest.Id == "broken").Status);
        Assert.Equal(ModuleStatus.Running, host.States.Single(s => s.Manifest.Id == "clock").Status);
        Assert.DoesNotContain(scheduler.Current.All, a => a.Id == "x");
    }

    [Fact]
    public async Task Disabling_a_module_stops_it_and_clears_its_activities()
    {
        var (host, scheduler) = CreateHost([new ClockModule()]);
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);
        Assert.Contains(scheduler.Current.All, a => a.SourceModuleId == "clock");

        await host.ApplySettingsAsync(NotchFlowSettings.Default with { Modules = new() { ["clock"] = new ModuleSettings { Enabled = false } } }, default);
        Assert.Equal(ModuleStatus.Stopped, host.States.Single().Status);
        Assert.Empty(scheduler.Current.All);
    }

    [Fact]
    public async Task Modules_only_receive_services_they_declared()
    {
        var audio = new FakeAudio();
        var services = new Dictionary<Type, object> { [typeof(IAudioEndpointService)] = audio };
        var (host, scheduler) = CreateHost([new VolumeModule(), new ClockModule()], services);
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);

        audio.SetLevel(0.42);
        var vol = Assert.Single(scheduler.Current.All, a => a.Id == VolumeModule.ActivityId);
        Assert.Equal("42%", vol.Title);
        Assert.Equal(scheduler.Current.Primary, vol);

        // The clock module declared no capabilities and must not be able to reach audio.
        var registry = BuiltInModules.Capabilities();
        Assert.False(registry.IsAllowed(typeof(IAudioEndpointService), ModuleCapability.None));
    }

    [Fact]
    public void Media_activity_mapping()
    {
        var session = new MediaSessionInfo("s", "Spotify.exe", "Spotify", "Song", "Artist", "Album", PlaybackStatus.Playing,
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(120), true, true, false, true);
        var a = MediaModule.ToActivity(session, "art", _time.GetUtcNow())!;
        Assert.Equal("Song", a.Title);
        Assert.Equal("Artist", a.Subtitle);
        Assert.Equal(0.25, a.Progress);
        Assert.False(a.Actions.Single(x => x.Id == "previous").IsEnabled);
        Assert.Null(MediaModule.ToActivity(session with { Status = PlaybackStatus.Stopped }, null, _time.GetUtcNow()));
    }

    [Fact]
    public void Battery_policy_low_and_charging()
    {
        var now = _time.GetUtcNow();
        var discharging = new PowerState(true, 15, BatteryChargeState.Discharging, false, TimeSpan.FromMinutes(40));
        var (pub, _) = BatteryModule.Decide(null, discharging, 20, now);
        var low = Assert.Single(pub);
        Assert.Equal(BatteryModule.LowId, low.Id);

        var charging = discharging with { Charge = BatteryChargeState.Charging };
        var (pub2, end2) = BatteryModule.Decide(discharging, charging, 20, now);
        Assert.Contains(pub2, a => a.Id == BatteryModule.ChangeId && a.Title == "Charging");
        Assert.Contains(BatteryModule.LowId, end2);

        var (pub3, end3) = BatteryModule.Decide(null, new PowerState(false, null, BatteryChargeState.NotPresent, false, null), 20, now);
        Assert.Empty(pub3);
        Assert.Contains(BatteryModule.LowId, end3);
    }

    [Fact]
    public void Timer_state_pause_resume_and_completion()
    {
        var t0 = _time.GetUtcNow();
        var s = new TimerState(TimerKind.Countdown, TimeSpan.FromMinutes(1), t0, TimeSpan.Zero);
        s = s.Pause(t0.AddSeconds(20));
        Assert.Equal(TimeSpan.FromSeconds(40), s.Remaining(t0.AddHours(1))); // paused time does not count
        s = s.Resume(t0.AddSeconds(100));
        Assert.False(s.IsComplete(t0.AddSeconds(139)));
        Assert.True(s.IsComplete(t0.AddSeconds(140)));
    }

    [Fact]
    public void Pomodoro_cycles_to_long_break_every_fourth_session()
    {
        var now = _time.GetUtcNow();
        var s = new TimerState(TimerKind.Pomodoro, TimeSpan.FromMinutes(25), now, TimeSpan.Zero);
        var phases = new List<PomodoroPhase>();
        for (var i = 0; i < 8; i++)
        {
            s = s.NextPomodoroPhase(now, TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15));
            phases.Add(s.Phase);
        }
        Assert.Equal(
            [PomodoroPhase.ShortBreak, PomodoroPhase.Focus, PomodoroPhase.ShortBreak, PomodoroPhase.Focus,
             PomodoroPhase.ShortBreak, PomodoroPhase.Focus, PomodoroPhase.LongBreak, PomodoroPhase.Focus], phases);
    }

    [Fact]
    public async Task Timer_module_counts_down_and_notifies_on_completion()
    {
        var timer = new TimerModule();
        var (host, scheduler) = CreateHost([timer]);
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);

        timer.Start(TimerKind.Countdown, TimeSpan.FromSeconds(3));
        Assert.Equal("0:03", scheduler.Current.Primary!.Title);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("0:02", scheduler.Current.Primary!.Title);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimerModule.DoneId, scheduler.Current.Primary!.Id);
        Assert.DoesNotContain(scheduler.Current.All, a => a.Id == TimerModule.ActivityId);
    }

    [Fact]
    public void Clock_formatting_and_minute_alignment()
    {
        var t = new DateTimeOffset(2026, 12, 17, 21, 5, 42, 250, TimeSpan.FromHours(5.5));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal("21:05", ClockModule.FormatTime(t, true, false, inv));
        Assert.Equal("9:05:42 PM", ClockModule.FormatTime(t, false, true, inv));
        Assert.Equal(TimeSpan.FromSeconds(17.75), ClockModule.DelayToNextTick(t, false));
        Assert.Equal(TimeSpan.FromMilliseconds(750), ClockModule.DelayToNextTick(t, true));
    }

    private sealed class UnsupportedModule : IModule
    {
        public ModuleManifest Manifest { get; } = new("unsupported", "Unsupported", "", new Version(1, 0), ModuleContract.Current, ModuleCapability.None, [], []);
        public Task StartAsync(IModuleContext context, CancellationToken cancellationToken) =>
            throw new PlatformNotSupportedException("No hardware");
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ExecuteActionAsync(string activityId, string actionId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public async Task Unsupported_module_is_marked_unavailable_without_affecting_other_modules()
    {
        var (host, _) = CreateHost([new UnsupportedModule(), new ClockModule()]);
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);

        Assert.Equal(ModuleStatus.Unavailable, host.States.Single(s => s.Manifest.Id == "unsupported").Status);
        Assert.Equal(ModuleStatus.Running, host.States.Single(s => s.Manifest.Id == "clock").Status);
    }

    [Fact]
    public async Task Module_cannot_end_another_modules_activity()
    {
        var (host, scheduler) = CreateHost([new ClockModule()]);
        await host.ApplySettingsAsync(NotchFlowSettings.Default, default);
        scheduler.Publish(new Activity { Id = "foreign", SourceModuleId = "other", Category = ActivityCategory.Custom, Title = "f" });

        var publisher = new ModuleHost.ScopedPublisher("clock", scheduler);
        publisher.End("foreign");
        Assert.Contains(scheduler.Current.All, a => a.Id == "foreign");
    }
}
