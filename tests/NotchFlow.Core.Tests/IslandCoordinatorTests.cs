using Microsoft.Extensions.Time.Testing;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;

namespace NotchFlow.Core.Tests;

public class IslandCoordinatorTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);

    private (IslandCoordinator Coordinator, ActivityScheduler Scheduler) Create(NotchFlowSettings? settings = null)
    {
        var scheduler = new ActivityScheduler(_time);
        var coordinator = new IslandCoordinator(new IslandStateMachine(), settings ?? NotchFlowSettings.Default, a => a(), _time);
        scheduler.Changed += (_, s) => coordinator.OnSchedulerChanged(s);
        return (coordinator, scheduler);
    }

    [Fact]
    public void Return_to_ambient_preserves_clock_and_expanded_ticks()
    {
        var (coordinator, scheduler) = Create();
        var clock = new Activity { Id = "time", SourceModuleId = "clock", Category = ActivityCategory.Clock,
            Priority = ActivityPriority.Ambient, Title = "01:00" };
        scheduler.Publish(clock);
        scheduler.Publish(Music);
        coordinator.ExpandWidget("media");
        scheduler.End("music");
        Assert.Equal(IslandState.Idle, coordinator.State);
        Assert.Equal("time", coordinator.Layout.Primary?.Id);
        coordinator.ExpandWidget("clock");
        scheduler.Publish(clock with { Title = "01:01" });
        Assert.Equal(IslandState.Expanded, coordinator.State);
        Assert.Equal("01:01", coordinator.Layout.Primary?.Title);
    }

    [Fact]
    public void Pinned_paused_track_expires_only_after_unpinning()
    {
        var (_, scheduler) = Create();
        scheduler.Publish(Music with { ExpiresAt = _time.GetUtcNow().AddSeconds(5) });
        scheduler.Pin("music");
        _time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal("music", scheduler.Current.Primary?.Id);
        scheduler.Unpin("music");
        Assert.Null(scheduler.Current.Primary);
    }

    private static Activity Music => new() { Id = "music", SourceModuleId = "media", Category = ActivityCategory.Media, Title = "Song" };

    [Fact]
    public void Music_then_volume_then_back_to_music_compact()
    {
        var (c, s) = Create();
        s.Publish(Music);
        Assert.Equal(IslandState.Active, c.State);

        _time.Advance(TimeSpan.FromSeconds(5)); // active auto-collapse (4 s default)
        Assert.Equal(IslandState.Compact, c.State);

        s.Publish(new Activity
        {
            Id = "vol", SourceModuleId = "volume", Category = ActivityCategory.Volume, Title = "40%",
            Persistence = PersistencePolicy.Temporary, ExpiresAt = _time.GetUtcNow().AddSeconds(2),
        });
        Assert.Equal(IslandState.Active, c.State);
        Assert.Equal("vol", c.Layout.Primary?.Id);

        _time.Advance(TimeSpan.FromSeconds(2.5));
        Assert.Equal("music", c.Layout.Primary?.Id);
    }

    [Fact]
    public void Layout_sizes_follow_appearance_tokens()
    {
        var settings = NotchFlowSettings.Default with { Appearance = NotchFlowSettings.Default.Appearance with { CompactWidth = 170, ActiveWidth = 320 } };
        var (c, s) = Create(settings);
        Assert.Equal(170, c.Layout.Size.Width);
        s.Publish(Music);
        Assert.Equal(320, c.Layout.Size.Width);
    }

    [Fact]
    public void Pointer_inside_prevents_auto_collapse()
    {
        var (c, s) = Create();
        s.Publish(Music);
        c.PointerEntered();
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(IslandState.Active, c.State);
    }

    [Fact]
    public void Click_toggles_expanded()
    {
        var (c, s) = Create();
        s.Publish(Music);
        c.PointerEntered();
        c.Clicked();
        Assert.Equal(IslandState.Expanded, c.State);
        c.Clicked();
        Assert.Equal(IslandState.Compact, c.State);
    }

    [Fact]
    public void Hidden_idle_mode_goes_dormant_after_timeout()
    {
        var settings = NotchFlowSettings.Default with { Cursor = new CursorSettings { IdleMode = IdleMode.TopEdgeReveal, IdleTimeoutSeconds = 3 } };
        var (c, _) = Create(settings);
        c.PointerNear();
        c.PointerExited();
        _time.Advance(TimeSpan.FromSeconds(3.5));
        Assert.Equal(IslandState.Dormant, c.State);
    }

    [Fact]
    public void Toggle_visibility_hides_and_restores()
    {
        var (c, s) = Create();
        s.Publish(Music);
        c.ToggleVisibility();
        Assert.Equal(IslandState.Hidden, c.State);
        Assert.Equal(0, c.Layout.Opacity);
        c.ToggleVisibility();
        Assert.Equal(IslandState.Compact, c.State);
    }
}
