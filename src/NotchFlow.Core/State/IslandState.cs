namespace NotchFlow.Core.State;

public enum IslandState
{
    Hidden,
    Dormant,
    Idle,
    Compact,
    Active,
    Expanded,
    Interacting,
    Dragging,
    CursorFollowing,
    Notification,
    Suspended,

    /// <summary>The control centre: every enabled widget, in the user's layout. Not interrupted by new activities.</summary>
    Workspace,
}

public enum IslandTrigger
{
    Show,
    Hide,
    Suspend,
    Resume,
    ActivityStarted,
    ActivitiesCleared,
    PointerEntered,
    PointerExited,
    PointerNear,
    Expand,
    Collapse,
    InteractionStarted,
    InteractionEnded,
    DragStarted,
    DragEnded,
    IdleTimeout,
    NotificationArrived,
    NotificationEnded,
    CursorFollowStarted,
    CursorFollowStopped,
    OpenWorkspace,
    CloseWorkspace,
}

/// <summary>Which size token set a state uses. Actual sizes come from appearance settings.</summary>
public enum SizeRole
{
    None,
    Sliver,
    Compact,
    Active,
    Expanded,
    Workspace,
}

public enum HitTestMode
{
    /// <summary>Entire window is click-through.</summary>
    None,
    /// <summary>Only the visible island shape receives input; the rest is click-through.</summary>
    IslandShape,
}

public enum PositioningBehavior
{
    Anchored,
    FollowCursor,
    Free,
    Frozen,
}

/// <summary>Motion choreography key; the motion engine maps it to spring parameters for the active preset.</summary>
public enum TransitionKind
{
    None,
    Hover,
    Grow,
    Expand,
    Collapse,
    Notify,
    Reveal,
    Conceal,
}

/// <summary>Static description of how one state looks and behaves.</summary>
public sealed record StateDefinition(
    IslandState State,
    SizeRole Size,
    PositioningBehavior Positioning,
    HitTestMode HitTest,
    bool AllowsInteraction,
    bool AcceptsFocusOnClick,
    bool ShowsActivityContent,
    TransitionKind EnterTransition,
    TimeSpan? AutoExitAfter,
    IslandTrigger? AutoExitTrigger);

/// <summary>Inputs that guard transitions. Supplied by the host each time it fires a trigger.</summary>
public readonly record struct IslandContext(bool HasActivity, bool HasNotification, IdleBehavior Idle);

/// <summary>How the island rests when there is nothing live to show.</summary>
public enum IdleBehavior
{
    Visible,
    Dormant,
    FollowCursor,
}
