using NotchFlow.Core.State;

namespace NotchFlow.Core.Tests;

public class IslandStateMachineTests
{
    private static readonly IslandContext NoActivity = new(false, false, IdleBehavior.Visible);
    private static readonly IslandContext WithActivity = new(true, false, IdleBehavior.Visible);

    [Fact]
    public void Activity_grows_idle_to_active_then_settles_to_compact()
    {
        var m = new IslandStateMachine(IslandState.Idle);
        Assert.True(m.Fire(IslandTrigger.ActivityStarted, WithActivity));
        Assert.Equal(IslandState.Active, m.State);

        Assert.True(m.Fire(IslandTrigger.IdleTimeout, WithActivity));
        Assert.Equal(IslandState.Compact, m.State);
    }

    [Fact]
    public void Hover_and_click_expand_then_pointer_exit_collapses()
    {
        var m = new IslandStateMachine(IslandState.Compact);
        m.Fire(IslandTrigger.PointerEntered, WithActivity);
        Assert.Equal(IslandState.Active, m.State);
        m.Fire(IslandTrigger.Expand, WithActivity);
        Assert.Equal(IslandState.Expanded, m.State);
        m.Fire(IslandTrigger.PointerExited, WithActivity);
        Assert.Equal(IslandState.Compact, m.State);
    }

    [Fact]
    public void Interacting_ignores_everything_except_interaction_end_hide_and_suspend()
    {
        var m = new IslandStateMachine(IslandState.Expanded);
        m.Fire(IslandTrigger.InteractionStarted, WithActivity);
        Assert.Equal(IslandState.Interacting, m.State);

        foreach (var t in new[] { IslandTrigger.PointerExited, IslandTrigger.NotificationArrived, IslandTrigger.ActivitiesCleared, IslandTrigger.IdleTimeout, IslandTrigger.Collapse })
        {
            Assert.False(m.Fire(t, NoActivity));
            Assert.Equal(IslandState.Interacting, m.State);
        }

        m.Fire(IslandTrigger.InteractionEnded, WithActivity);
        Assert.Equal(IslandState.Expanded, m.State);
    }

    [Fact]
    public void Hide_and_suspend_work_from_every_visible_state()
    {
        foreach (var s in Enum.GetValues<IslandState>().Where(s => s is not IslandState.Hidden and not IslandState.Suspended))
        {
            var hide = new IslandStateMachine(s);
            Assert.True(hide.Fire(IslandTrigger.Hide, WithActivity), $"Hide from {s}");
            Assert.Equal(IslandState.Hidden, hide.State);

            var suspend = new IslandStateMachine(s);
            Assert.True(suspend.Fire(IslandTrigger.Suspend, WithActivity), $"Suspend from {s}");
            Assert.Equal(IslandState.Suspended, suspend.State);
        }
    }

    [Theory]
    [InlineData(false, IdleBehavior.Visible, IslandState.Idle)]
    [InlineData(false, IdleBehavior.Dormant, IslandState.Dormant)]
    [InlineData(false, IdleBehavior.FollowCursor, IslandState.CursorFollowing)]
    [InlineData(true, IdleBehavior.Dormant, IslandState.Compact)]
    public void Resume_returns_to_resting_state(bool hasActivity, IdleBehavior idle, IslandState expected)
    {
        var m = new IslandStateMachine(IslandState.Expanded);
        m.Fire(IslandTrigger.Suspend, default);
        m.Fire(IslandTrigger.Resume, new IslandContext(hasActivity, false, idle));
        Assert.Equal(expected, m.State);
    }

    [Fact]
    public void Notification_takes_over_and_returns_to_content()
    {
        var m = new IslandStateMachine(IslandState.Compact);
        m.Fire(IslandTrigger.NotificationArrived, WithActivity with { HasNotification = true });
        Assert.Equal(IslandState.Notification, m.State);
        m.Fire(IslandTrigger.NotificationEnded, WithActivity);
        Assert.Equal(IslandState.Compact, m.State);
    }

    [Fact]
    public void Cursor_following_pauses_when_pointer_reaches_island()
    {
        var follow = new IslandContext(false, false, IdleBehavior.FollowCursor);
        var m = new IslandStateMachine(IslandState.CursorFollowing);
        m.Fire(IslandTrigger.PointerEntered, follow);
        Assert.Equal(IslandState.Idle, m.State);
        m.Fire(IslandTrigger.PointerExited, follow);
        Assert.Equal(IslandState.CursorFollowing, m.State);
    }

    [Fact]
    public void Dragging_ends_at_resting_state()
    {
        var m = new IslandStateMachine(IslandState.Active);
        m.Fire(IslandTrigger.DragStarted, WithActivity);
        Assert.Equal(IslandState.Dragging, m.State);
        m.Fire(IslandTrigger.DragEnded, WithActivity);
        Assert.Equal(IslandState.Compact, m.State);
    }

    [Fact]
    public void Transition_event_reports_from_to_and_trigger()
    {
        var m = new IslandStateMachine(IslandState.Idle);
        StateTransition? seen = null;
        m.Transitioned += (_, t) => seen = t;
        m.Fire(IslandTrigger.ActivityStarted, WithActivity);
        Assert.Equal(new StateTransition(IslandState.Idle, IslandState.Active, IslandTrigger.ActivityStarted), seen);
    }

    [Fact]
    public void Every_state_has_a_definition_and_hidden_states_are_click_through()
    {
        foreach (var s in Enum.GetValues<IslandState>())
        {
            var d = IslandStateMachine.DefinitionOf(s);
            Assert.Equal(s, d.State);
            if (d.Size == SizeRole.None)
            {
                Assert.Equal(HitTestMode.None, d.HitTest);
            }
        }
    }

    [Fact]
    public void Passive_states_never_take_focus()
    {
        foreach (var s in new[] { IslandState.Idle, IslandState.Compact, IslandState.Active, IslandState.Notification, IslandState.CursorFollowing, IslandState.Dormant })
        {
            Assert.False(IslandStateMachine.DefinitionOf(s).AcceptsFocusOnClick, s.ToString());
        }
    }

    [Fact]
    public void Random_trigger_sequences_always_land_in_a_defined_state()
    {
        var rng = new Random(1234);
        var triggers = Enum.GetValues<IslandTrigger>();
        var m = new IslandStateMachine();
        for (var i = 0; i < 10_000; i++)
        {
            var ctx = new IslandContext(rng.Next(2) == 0, rng.Next(5) == 0, (IdleBehavior)rng.Next(3));
            m.Fire(triggers[rng.Next(triggers.Length)], ctx);
            Assert.True(Enum.IsDefined(m.State));
            _ = m.Definition;
        }
    }
}
