using NotchFlow.Core.Activities;
using NotchFlow.Core.Geometry;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;

namespace NotchFlow.Core;

/// <summary>Visual target the motion engine animates toward.</summary>
/// <param name="FocusedWidgetId">Widget whose detail the expanded island shows (the clicked indicator), or null for the primary activity.</param>
public sealed record IslandLayout(IslandState State, SizeD Size, double CornerRadius, double Opacity, Activity? Primary, IReadOnlyList<Activity> Secondary, string? FocusedWidgetId = null);

/// <summary>
/// Glue between the activity scheduler, the state machine and settings. It owns the auto-exit timers
/// so the UI layer only forwards pointer input and renders <see cref="Layout"/>.
/// Call every member from the UI thread; scheduler callbacks must be marshalled by the host
/// (see <see cref="OnSchedulerChanged"/>).
/// </summary>
public sealed class IslandCoordinator : IDisposable
{
    private readonly IslandStateMachine _machine;
    private readonly TimeProvider _time;
    private readonly ITimer _autoExitTimer;
    private readonly Action<Action> _dispatch;
    private NotchFlowSettings _settings;
    private ActivitySnapshot _snapshot = ActivitySnapshot.Empty;
    private ActivitySnapshot? _deferredSnapshot;
    private bool _pointerInside;
    private int _interactionDepth;
    private string? _focusedWidget;
    private SizeD? _expandedContent;
    private SizeD? _workspaceContent;
    private double _compactExtraWidth;
    private SizeD? _idleSize;

    public void MeasureIdle(SizeD? size)
    {
        if (_idleSize == size) return;
        _idleSize = size;
        Publish();
    }

    public IslandCoordinator(IslandStateMachine machine, NotchFlowSettings settings, Action<Action> dispatchToUi, TimeProvider? time = null)
    {
        _machine = machine;
        _settings = settings;
        _dispatch = dispatchToUi;
        _time = time ?? TimeProvider.System;
        _autoExitTimer = _time.CreateTimer(_ => _dispatch(OnAutoExit), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _machine.Transitioned += (_, t) => OnTransition(t);
        Layout = BuildLayout();
        ApplySettings(settings);
    }

    public IslandLayout Layout { get; private set; }

    public IslandState State => _machine.State;

    public event EventHandler<IslandLayout>? LayoutChanged;

    public IslandContext Context => new(
        HasActivity: _snapshot.Primary is { Category: not ActivityCategory.Clock },
        HasNotification: _snapshot.Primary?.Category == ActivityCategory.Notification,
        Idle: _settings.Cursor.IdleMode switch
        {
            IdleMode.TopEdgeReveal or IdleMode.Hidden or IdleMode.ProximityActivation => IdleBehavior.Dormant,
            IdleMode.FollowCursor => IdleBehavior.FollowCursor,
            _ => IdleBehavior.Visible,
        });

    public void ApplySettings(NotchFlowSettings settings)
    {
        _settings = settings;
        // Re-settle so a changed idle mode takes effect immediately.
        if (_machine.State is IslandState.Idle or IslandState.Dormant or IslandState.CursorFollowing)
        {
            var target = IslandStateMachine.RestingState(Context);
            if (target == IslandState.CursorFollowing)
            {
                _machine.Fire(IslandTrigger.CursorFollowStarted, Context);
            }
            else if (target == IslandState.Dormant)
            {
                _machine.Fire(IslandTrigger.IdleTimeout, Context);
            }
            else if (_machine.State == IslandState.CursorFollowing)
            {
                _machine.Fire(IslandTrigger.CursorFollowStopped, Context);
            }
            else if (_machine.State == IslandState.Dormant)
            {
                _machine.Fire(IslandTrigger.PointerNear, Context);
            }
        }
        Publish();
    }

    /// <summary>Feed scheduler snapshots here (already on the UI thread).</summary>
    public void OnSchedulerChanged(ActivitySnapshot snapshot)
    {
        // Conflict resolution: never yank the displayed primary activity while the user is actively dragging a
        // slider, navigating a menu, or dragging the island. Reconcile automatically once interaction ends.
        if (_machine.State is IslandState.Interacting or IslandState.Dragging)
        {
            _deferredSnapshot = snapshot;
            return;
        }
        ApplySnapshot(snapshot);
    }

    private void ApplySnapshot(ActivitySnapshot snapshot)
    {
        var previous = _snapshot;
        _snapshot = snapshot;
        _deferredSnapshot = null;
        var ctx = Context;

        if (snapshot.Primary is null || snapshot.Primary.Category == ActivityCategory.Clock)
        {
            if (previous.Primary?.Category == ActivityCategory.Media && _machine.State == IslandState.Expanded)
            {
                _focusedWidget = null;
                _machine.Fire(IslandTrigger.Collapse, ctx);
            }
            if (snapshot.Primary?.Category == ActivityCategory.Clock && previous.Primary?.Category == ActivityCategory.Clock)
            {
                Publish();
                return;
            }
            if (previous.Primary?.Category == ActivityCategory.Notification)
            {
                _machine.Fire(IslandTrigger.NotificationEnded, ctx);
            }
            _machine.Fire(IslandTrigger.ActivitiesCleared, ctx);
        }
        else if (snapshot.Primary.Category == ActivityCategory.Notification && previous.Primary?.Id != snapshot.Primary.Id)
        {
            if (MayInterrupt(snapshot.Primary))
            {
                _machine.Fire(IslandTrigger.NotificationArrived, ctx);
            }
        }
        else if (previous.Primary?.Category == ActivityCategory.Notification)
        {
            _machine.Fire(IslandTrigger.NotificationEnded, ctx);
        }
        else if (previous.Primary?.Id != snapshot.Primary.Id || (snapshot.Primary.IsTemporary && !ReferenceEquals(previous.Primary, snapshot.Primary)))
        {
            // A new primary, or a fresh update to a temporary one (volume/brightness): surface it unless already expanded/interacting.
            if (MayInterrupt(snapshot.Primary)
                && (!_pointerInside || _machine.State is IslandState.Idle or IslandState.Compact or IslandState.CursorFollowing or IslandState.Dormant))
            {
                _machine.Fire(IslandTrigger.ActivityStarted, ctx);
                if (!_pointerInside)
                {
                    ArmAutoExit();
                }
            }
        }
        Publish();
    }

    public void PointerEntered()
    {
        _pointerInside = true;
        _machine.Fire(IslandTrigger.PointerEntered, Context);
        CancelAutoExit();
        Publish();
    }

    public void PointerExited()
    {
        _pointerInside = false;
        if (_machine.State is IslandState.Interacting or IslandState.Dragging)
        {
            return;
        }
        _machine.Fire(IslandTrigger.PointerExited, Context);
        ArmAutoExit();
        Publish();
    }

    public void PointerNear() => FireAndPublish(IslandTrigger.PointerNear);

    public void Clicked()
    {
        if (_machine.State == IslandState.Workspace)
        {
            return; // clicks inside the workspace belong to its controls
        }
        if (_machine.State == IslandState.Expanded)
        {
            FireAndPublish(IslandTrigger.Collapse);
            return;
        }
        _focusedWidget = null;
        FireAndPublish(IslandTrigger.Expand);
    }

    /// <summary>Contextual expansion: show the detail view of one widget (a clicked compact indicator).</summary>
    public void ExpandWidget(string widgetId)
    {
        _focusedWidget = widgetId;
        if (_machine.State is IslandState.Expanded or IslandState.Interacting)
        {
            Publish();
            return;
        }
        if (_machine.State == IslandState.Workspace)
        {
            // Idle islands have no activity to expand into, but a widget detail is still meaningful.
            if (!_machine.Fire(IslandTrigger.Expand, Context))
            {
                _machine.Fire(IslandTrigger.CloseWorkspace, Context);
                _machine.Fire(IslandTrigger.Expand, Context);
            }
            Publish();
            return;
        }
        FireAndPublish(IslandTrigger.Expand);
    }

    public void OpenWorkspace()
    {
        _focusedWidget = null;
        FireAndPublish(IslandTrigger.OpenWorkspace);
    }

    public void CloseWorkspace() => FireAndPublish(IslandTrigger.CloseWorkspace);

    public void ToggleWorkspace()
    {
        if (_machine.State == IslandState.Workspace)
        {
            CloseWorkspace();
        }
        else
        {
            OpenWorkspace();
        }
    }

    /// <summary>
    /// The UI measures its content and asks for the size it needs, so panels fit their content instead of a fixed box.
    /// Values are clamped to the user's limits.
    /// </summary>
    public void RequestContentSize(SizeD? expanded, SizeD? workspace)
    {
        _expandedContent = expanded;
        _workspaceContent = workspace;
        Publish();
    }

    /// <summary>Compact width grows by the measured width of the visible indicators (capped so it never runs off-screen).</summary>
    public void SetCompactExtraWidth(double width)
    {
        width = Math.Clamp(Math.Round(width), 0, MaxCompactExtraWidth);
        if (Math.Abs(_compactExtraWidth - width) < 1)
        {
            return;
        }
        _compactExtraWidth = width;
        Publish();
    }

    public const double MaxCompactExtraWidth = 360;

    public void Collapse()
    {
        if (_machine.State is IslandState.Expanded or IslandState.Workspace)
        {
            FireAndPublish(IslandTrigger.Collapse);
        }
    }

    public void InteractionStarted()
    {
        _interactionDepth++;
        if (_interactionDepth == 1)
        {
            FireAndPublish(IslandTrigger.InteractionStarted);
        }
    }

    public void InteractionEnded()
    {
        if (_interactionDepth > 0)
        {
            _interactionDepth--;
        }
        if (_interactionDepth == 0)
        {
            _machine.Fire(IslandTrigger.InteractionEnded, Context);
            if (_deferredSnapshot is { } pending)
            {
                _deferredSnapshot = null;
                ApplySnapshot(pending);
                return;
            }
            Publish();
        }
    }

    public void ResetInteractions()
    {
        _interactionDepth = 0;
        _machine.Fire(IslandTrigger.InteractionEnded, Context);
        if (_deferredSnapshot is { } pending)
        {
            _deferredSnapshot = null;
            ApplySnapshot(pending);
            return;
        }
        Publish();
    }

    public void DragStarted() => FireAndPublish(IslandTrigger.DragStarted);

    public void DragEnded()
    {
        _machine.Fire(IslandTrigger.DragEnded, Context);
        if (_deferredSnapshot is { } pending)
        {
            _deferredSnapshot = null;
            ApplySnapshot(pending);
            return;
        }
        Publish();
    }

    public void Show() => FireAndPublish(IslandTrigger.Show);

    public void Hide() => FireAndPublish(IslandTrigger.Hide);

    public void ToggleVisibility() => FireAndPublish(_machine.State == IslandState.Hidden ? IslandTrigger.Show : IslandTrigger.Hide);

    public void Suspend() => FireAndPublish(IslandTrigger.Suspend);

    public void Resume() => FireAndPublish(IslandTrigger.Resume);

    public void Dispose() => _autoExitTimer.Dispose();

    /// <summary>Sizes per <see cref="SizeRole"/>. Expanded height grows with secondary rows.</summary>
    public static SizeD SizeFor(SizeRole role, AppearanceSettings a, int secondaryCount = 0) => role switch
    {
        SizeRole.None => SizeD.Empty,
        SizeRole.Sliver => new SizeD(a.CompactWidth * 0.6, a.SliverHeight),
        SizeRole.Compact => new SizeD(a.CompactWidth, a.CompactHeight),
        SizeRole.Active => new SizeD(a.ActiveWidth, a.CompactHeight),
        SizeRole.Expanded => new SizeD(a.ExpandedWidth, a.ExpandedHeight + (Math.Min(secondaryCount, 2) * 36)),
        SizeRole.Workspace => new SizeD(Math.Max(a.ExpandedWidth, 640), Math.Max(a.ExpandedHeight, 440)),
        _ => SizeD.Empty,
    };

    private void FireAndPublish(IslandTrigger trigger)
    {
        _machine.Fire(trigger, Context);
        Publish();
    }

    private void OnTransition(StateTransition t)
    {
        if (_machine.Definition.AutoExitAfter is null || _pointerInside)
        {
            CancelAutoExit();
        }
        else
        {
            ArmAutoExit();
        }
    }

    private void ArmAutoExit()
    {
        var def = _machine.Definition;
        if (def.AutoExitAfter is not { } after || _pointerInside)
        {
            return;
        }
        if (def.State == IslandState.Active)
        {
            after = TimeSpan.FromSeconds(_settings.Activities.ActiveAutoCollapseSeconds);
        }
        else if (def.State == IslandState.Idle)
        {
            after = TimeSpan.FromSeconds(_settings.Cursor.IdleTimeoutSeconds);
        }
        _autoExitTimer.Change(after, Timeout.InfiniteTimeSpan);
    }

    private void CancelAutoExit() => _autoExitTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    private void OnAutoExit()
    {
        if (_pointerInside || _machine.Definition.AutoExitTrigger is not { } trigger)
        {
            return;
        }
        _machine.Fire(trigger, Context);
        Publish();
    }

    /// <summary>Only Critical activities may expand the island while Do Not Disturb is on.</summary>
    private bool MayInterrupt(Activity activity) =>
        !_settings.Workspace.DoNotDisturb || activity.Priority >= ActivityPriority.Critical;

    private IslandLayout BuildLayout()
    {
        var def = _machine.Definition;
        var a = _settings.Appearance;
        var w = _settings.Workspace;
        var size = SizeFor(def.Size, a, _snapshot.Secondary.Count);
        if (def.Size == SizeRole.Expanded && _expandedContent is { } e)
        {
            size = new SizeD(Math.Clamp(Math.Max(e.Width, a.ExpandedWidth), a.ActiveWidth, Math.Max(a.ActiveWidth, w.MaxWidth)), Math.Clamp(e.Height, a.CompactHeight * 2, w.MaxHeight));
        }
        else if (def.Size == SizeRole.Workspace)
        {
            var want = _workspaceContent ?? new SizeD(w.MaxWidth, w.MaxHeight);
            size = new SizeD(Math.Clamp(want.Width, a.ExpandedWidth, Math.Max(w.MaxWidth, a.ExpandedWidth)), Math.Clamp(want.Height, a.ExpandedHeight, Math.Max(w.MaxHeight, a.ExpandedHeight)));
        }
        else if (def.Size is SizeRole.Compact or SizeRole.Active && _compactExtraWidth > 0)
        {
            size = size with { Width = size.Width + _compactExtraWidth };
        }
        if (def.Size == SizeRole.Compact && _snapshot.Primary?.Category == ActivityCategory.Clock && _idleSize is { } measured)
        {
            size = new SizeD(Math.Clamp(measured.Width + _compactExtraWidth, 80, a.ActiveWidth + MaxCompactExtraWidth),
                Math.Clamp(Math.Max(a.CompactHeight, measured.Height), 20, 96));
        }
        if (def.Size is not (SizeRole.Expanded or SizeRole.Workspace))
        {
            _focusedWidget = null;
        }
        var radius = def.Size is SizeRole.Expanded or SizeRole.Workspace
            ? NotchGeometry.ExpandedRadius(a.ExpandedShape, size.Height, a.ExpandedCornerRadius)
            : NotchGeometry.Radius(a.CompactShape, size.Height, a.CornerRadius);
        var opacity = def.Size == SizeRole.None ? 0 : 1;
        return new IslandLayout(def.State, size, radius, opacity, def.ShowsActivityContent || (def.State is IslandState.Idle or IslandState.CursorFollowing && _snapshot.Primary?.Category == ActivityCategory.Clock) ? _snapshot.Primary : null, _snapshot.Secondary, _focusedWidget);
    }

    private void Publish()
    {
        var next = BuildLayout();
        if (next == Layout)
        {
            return;
        }
        Layout = next;
        LayoutChanged?.Invoke(this, next);
    }
}
