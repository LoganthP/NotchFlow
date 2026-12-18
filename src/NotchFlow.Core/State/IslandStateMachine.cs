using System.Collections.Frozen;

namespace NotchFlow.Core.State;

public sealed record StateTransition(IslandState From, IslandState To, IslandTrigger Trigger);

/// <summary>
/// Deterministic island state machine. All visual state changes flow through <see cref="Fire"/>;
/// the UI renders <see cref="Definition"/> and never decides states on its own.
/// Not thread-safe by design: call it from the UI thread only.
/// </summary>
public sealed class IslandStateMachine
{
    private delegate IslandState? Rule(IslandContext context);

    private static readonly FrozenDictionary<IslandState, StateDefinition> Definitions = BuildDefinitions();
    private readonly Dictionary<(IslandState, IslandTrigger), Rule> _rules = [];
    private IslandState _stateBeforeSuspend = IslandState.Idle;

    public IslandStateMachine(IslandState initial = IslandState.Idle)
    {
        State = initial;
        BuildRules();
    }

    public IslandState State { get; private set; }

    public StateDefinition Definition => Definitions[State];

    public event EventHandler<StateTransition>? Transitioned;

    public static StateDefinition DefinitionOf(IslandState state) => Definitions[state];

    /// <summary>Returns true if the trigger caused a state change.</summary>
    public bool Fire(IslandTrigger trigger, IslandContext context)
    {
        var next = Resolve(State, trigger, context);
        if (next is not { } to || to == State)
        {
            return false;
        }

        var from = State;
        if (to == IslandState.Suspended)
        {
            _stateBeforeSuspend = from;
        }
        State = to;
        Transitioned?.Invoke(this, new StateTransition(from, to, trigger));
        return true;
    }

    /// <summary>Pure query: what state would this trigger lead to? Useful for tests and for previews.</summary>
    public IslandState? Peek(IslandTrigger trigger, IslandContext context) => Resolve(State, trigger, context);

    public bool CanFire(IslandTrigger trigger, IslandContext context) => Peek(trigger, context) is { } s && s != State;

    private IslandState? Resolve(IslandState from, IslandTrigger trigger, IslandContext ctx)
    {
        // Global rules first: hide and suspend win from any visible state.
        if (from is not IslandState.Hidden and not IslandState.Suspended)
        {
            if (trigger == IslandTrigger.Hide)
            {
                return IslandState.Hidden;
            }
            if (trigger == IslandTrigger.Suspend)
            {
                return IslandState.Suspended;
            }
        }

        return _rules.TryGetValue((from, trigger), out var rule) ? rule(ctx) : null;
    }

    /// <summary>Where the island settles when nothing is being interacted with.</summary>
    public static IslandState RestingState(IslandContext ctx) => ctx switch
    {
        { HasNotification: true } => IslandState.Notification,
        { HasActivity: true } => IslandState.Compact,
        { Idle: IdleBehavior.Dormant } => IslandState.Dormant,
        { Idle: IdleBehavior.FollowCursor } => IslandState.CursorFollowing,
        _ => IslandState.Idle,
    };

    private void On(IslandState from, IslandTrigger trigger, Rule rule) => _rules[(from, trigger)] = rule;

    private void On(IslandState from, IslandTrigger trigger, IslandState to) => _rules[(from, trigger)] = _ => to;

    private void BuildRules()
    {
        Rule resting = c => RestingState(c);

        On(IslandState.Hidden, IslandTrigger.Show, resting);
        On(IslandState.Suspended, IslandTrigger.Resume, c =>
            _stateBeforeSuspend == IslandState.Hidden ? IslandState.Hidden : RestingState(c));

        foreach (var s in new[] { IslandState.Dormant, IslandState.Idle, IslandState.CursorFollowing, IslandState.Compact, IslandState.Active, IslandState.Expanded })
        {
            On(s, IslandTrigger.NotificationArrived, IslandState.Notification);
            On(s, IslandTrigger.DragStarted, IslandState.Dragging);
        }

        // Dormant: a sliver at the edge until revealed.
        On(IslandState.Dormant, IslandTrigger.PointerNear, IslandState.Idle);
        On(IslandState.Dormant, IslandTrigger.PointerEntered, IslandState.Idle);
        On(IslandState.Dormant, IslandTrigger.ActivityStarted, IslandState.Active);
        On(IslandState.Dormant, IslandTrigger.Expand, IslandState.Expanded);

        // Idle: nothing live, visible pill.
        On(IslandState.Idle, IslandTrigger.ActivityStarted, IslandState.Active);
        On(IslandState.Idle, IslandTrigger.Expand, IslandState.Expanded);
        On(IslandState.Idle, IslandTrigger.IdleTimeout, c => c.Idle == IdleBehavior.Dormant ? IslandState.Dormant : null);
        On(IslandState.Idle, IslandTrigger.PointerExited, c => c.Idle == IdleBehavior.FollowCursor ? IslandState.CursorFollowing : null);
        On(IslandState.Idle, IslandTrigger.CursorFollowStarted, IslandState.CursorFollowing);

        // CursorFollowing: following pauses as soon as the pointer reaches the island.
        On(IslandState.CursorFollowing, IslandTrigger.PointerEntered, IslandState.Idle);
        On(IslandState.CursorFollowing, IslandTrigger.ActivityStarted, IslandState.Active);
        On(IslandState.CursorFollowing, IslandTrigger.CursorFollowStopped, IslandState.Idle);
        On(IslandState.CursorFollowing, IslandTrigger.Expand, IslandState.Expanded);

        // Compact: activity shown small.
        On(IslandState.Compact, IslandTrigger.PointerEntered, IslandState.Active);
        On(IslandState.Compact, IslandTrigger.ActivityStarted, IslandState.Active);
        On(IslandState.Compact, IslandTrigger.Expand, IslandState.Expanded);
        On(IslandState.Compact, IslandTrigger.ActivitiesCleared, resting);

        // Active: activity shown with room for a title.
        On(IslandState.Active, IslandTrigger.PointerExited, c => c.HasActivity ? IslandState.Compact : RestingState(c));
        On(IslandState.Active, IslandTrigger.IdleTimeout, c => c.HasActivity ? IslandState.Compact : RestingState(c));
        On(IslandState.Active, IslandTrigger.Expand, IslandState.Expanded);
        On(IslandState.Active, IslandTrigger.ActivitiesCleared, resting);

        // Expanded: full controls.
        On(IslandState.Expanded, IslandTrigger.Collapse, c => c.HasActivity ? IslandState.Compact : RestingState(c));
        On(IslandState.Expanded, IslandTrigger.PointerExited, c => c.HasActivity ? IslandState.Compact : RestingState(c));
        On(IslandState.Expanded, IslandTrigger.InteractionStarted, IslandState.Interacting);
        On(IslandState.Expanded, IslandTrigger.ActivitiesCleared, c => RestingState(c) == IslandState.Idle ? null : RestingState(c));

        // Interacting: a control is being manipulated; nothing may yank the layout away.
        On(IslandState.Interacting, IslandTrigger.InteractionEnded, IslandState.Expanded);

        // Workspace: reachable from every visible resting/expanded state; only closed deliberately.
        foreach (var st in new[] { IslandState.Dormant, IslandState.Idle, IslandState.CursorFollowing, IslandState.Compact, IslandState.Active, IslandState.Expanded, IslandState.Notification })
        {
            On(st, IslandTrigger.OpenWorkspace, IslandState.Workspace);
        }
        On(IslandState.Workspace, IslandTrigger.CloseWorkspace, resting);
        On(IslandState.Workspace, IslandTrigger.Collapse, resting);
        On(IslandState.Workspace, IslandTrigger.Expand, IslandState.Expanded); // a widget's detail view needs no live activity

        // Dragging.
        On(IslandState.Dragging, IslandTrigger.DragEnded, resting);

        // Notification: temporary takeover, then return to wherever the content now belongs.
        On(IslandState.Notification, IslandTrigger.NotificationEnded, c => RestingState(c with { HasNotification = false }));
        On(IslandState.Notification, IslandTrigger.Expand, IslandState.Expanded);
    }

    private static FrozenDictionary<IslandState, StateDefinition> BuildDefinitions()
    {
        static StateDefinition D(IslandState s, SizeRole size, PositioningBehavior pos, HitTestMode hit, bool interact, bool focus, bool content, TransitionKind enter, TimeSpan? autoAfter = null, IslandTrigger? autoTrigger = null) =>
            new(s, size, pos, hit, interact, focus, content, enter, autoAfter, autoTrigger);

        var list = new[]
        {
            D(IslandState.Hidden, SizeRole.None, PositioningBehavior.Frozen, HitTestMode.None, false, false, false, TransitionKind.Conceal),
            D(IslandState.Suspended, SizeRole.None, PositioningBehavior.Frozen, HitTestMode.None, false, false, false, TransitionKind.Conceal),
            D(IslandState.Dormant, SizeRole.Sliver, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, false, false, TransitionKind.Collapse),
            D(IslandState.Idle, SizeRole.Compact, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, false, false, TransitionKind.Reveal, TimeSpan.FromSeconds(8), IslandTrigger.IdleTimeout),
            D(IslandState.CursorFollowing, SizeRole.Compact, PositioningBehavior.FollowCursor, HitTestMode.IslandShape, true, false, false, TransitionKind.Hover),
            D(IslandState.Compact, SizeRole.Compact, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, false, true, TransitionKind.Collapse),
            D(IslandState.Active, SizeRole.Active, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, false, true, TransitionKind.Grow, TimeSpan.FromSeconds(4), IslandTrigger.IdleTimeout),
            D(IslandState.Expanded, SizeRole.Expanded, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, true, true, TransitionKind.Expand),
            D(IslandState.Interacting, SizeRole.Expanded, PositioningBehavior.Frozen, HitTestMode.IslandShape, true, true, true, TransitionKind.None),
            D(IslandState.Dragging, SizeRole.Compact, PositioningBehavior.Free, HitTestMode.IslandShape, true, false, true, TransitionKind.Hover),
            D(IslandState.Workspace, SizeRole.Workspace, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, true, true, TransitionKind.Expand),
            D(IslandState.Notification, SizeRole.Active, PositioningBehavior.Anchored, HitTestMode.IslandShape, true, false, true, TransitionKind.Notify),
        };
        return list.ToFrozenDictionary(d => d.State);
    }
}
