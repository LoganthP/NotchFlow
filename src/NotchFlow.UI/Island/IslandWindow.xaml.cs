using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using NotchFlow.Core;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Geometry;
using NotchFlow.Core.Positioning;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Core.Theming;
using NotchFlow.Modules.Productivity;
using NotchFlow.Modules.SystemInfo;
using NotchFlow.Motion;
using NotchFlow.Windows.Display;
using NotchFlow.UI.Widgets;
using NotchFlow.Windows.Overlay;
using WinRT.Interop;
using VirtualKey = Windows.System.VirtualKey;

namespace NotchFlow.UI.Island;

/// <summary>
/// The floating island window. Renders <see cref="IslandCoordinator.Layout"/> and forwards pointer,
/// keyboard, drag, and right-click context menu interactions cleanly.
/// </summary>
#pragma warning disable CA1001 // Resources are disposed in Closed handler (DisposeResources).
public sealed partial class IslandWindow : Window
#pragma warning restore CA1001
{
    /// <summary>Margin around the largest island inside the envelope (DIPs).</summary>
    private const double EnvelopePadding = 20;

    /// <summary>Extra hit area around the shape so antialiased edges and hover scale are not clipped (DIPs).</summary>
    private const double RegionSlop = 3;

    private const double DragThreshold = 6;

    private readonly AppServices _s;
    private readonly OverlayWindowController _overlay;
    private readonly IslandMotionHost _motion;
    private readonly CursorTracker _tracker = new();
    private readonly DispatcherQueueTimer _cursorTimer;
    private readonly DispatcherQueueTimer _hoverExitTimer;
    private readonly List<IDisposable> _subscriptions = [];

    private NotchFlowSettings _settings;
    private MotionProfile _profile;
    private DesignTokens _tokens;
    private ResolvedMaterial _material = null!;
    private ColorToken? _artworkAccent;
    private MonitorInfo _monitor;
    private SizeD _envelope;
    private IslandLayout _layout;
    private string? _shownPrimaryId;
    private string? _loadedArtworkKey;
    private bool _pointerInside;
    private bool _paused;
    private bool _safeMode;
    private bool _fullscreen;
    private bool _contextMenuOpen;
    private bool _disposed;
    private int _stillTicks;
    private DateTimeOffset _lastCursorMove = DateTimeOffset.UtcNow;

    private bool _pressed;
    private bool _dragging;
    private bool _suppressTap;
    private PointD _dragStartCursor;
    private PointD _dragStartOrigin;
    private bool _sliderInteracting;

    public IslandWindow(AppServices services)
    {
        InitializeComponent();
        _s = services;
        _settings = services.Settings.Current.ForDisplay();
        _safeMode = services.Commands.IsSafeMode;
        ViewModel.IsSafeMode = _safeMode;

        // Transparent envelope; the island shape paints itself cleanly via DirectComposition.
        SystemBackdrop = new WinUIEx.TransparentTintBackdrop();
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }

        _overlay = new OverlayWindowController(WindowNative.GetWindowHandle(this));
        _overlay.Deactivated += OnOverlayDeactivated;
        _overlay.CloseIntercepted += OnOverlayCloseIntercepted;
        _s.Monitors.Attach(_overlay.Messages);
        _s.SystemPreferences.Attach(_overlay.Messages);
        _s.Power.Attach(_overlay.Messages);

        _profile = ResolveMotionProfile();
        _tokens = ResolveTokens(out _material);
        ApplyMaterialVisuals();

        _monitor = CurrentMonitor();
        _envelope = EnvelopeSize(_settings);
        _layout = _s.Coordinator.Layout;
        ViewModel.ApplyLayout(_layout, InvokeActionAsync, id => _s.Scheduler.SelectPrimary(id));
        _shownPrimaryId = _layout.Primary?.Id;

        _motion = new IslandMotionHost(FrameFor(_layout), AnchorOrigin(), _profile, ApplyFrame);
        _motion.Snap(FrameFor(_layout), AnchorOrigin(), IsExpandedOrWorkspace(_layout.State));

        _cursorTimer = DispatcherQueue.CreateTimer();
        _cursorTimer.Interval = TimeSpan.FromMilliseconds(16);
        _cursorTimer.Tick += (_, _) => OnCursorTick();

        _hoverExitTimer = DispatcherQueue.CreateTimer();
        _hoverExitTimer.IsRepeating = false;
        _hoverExitTimer.Tick += (_, _) => OnHoverExitGraceElapsed();

        InitializeWidgets();
#if DEBUG
        Surface.Loaded += (_, _) => { _ = VisualCheck.CaptureAsync(Surface, "Island"); };
#endif
        _s.Coordinator.LayoutChanged += OnLayoutChanged;
        _s.Settings.Changed += OnSettingsChanged;
        _s.SystemPreferences.Changed += OnSystemPreferencesChanged;
        _s.Monitors.DisplaysChanged += OnDisplaysChanged;
        _s.Power.SuspendResume += OnSuspendResume;
        _s.RunningApps.ForegroundChanged += OnForegroundChanged;

        VolumeSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnSliderInteractionStarted), handledEventsToo: true);
        VolumeSlider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnSliderInteractionEnded), handledEventsToo: true);
        VolumeSlider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnSliderInteractionEnded), handledEventsToo: true);

        AppWindow.Closing += OnAppWindowClosing;
        Closed += (_, _) => DisposeResources();
        UpdateCursorTimer();
    }

    public IslandViewModel ViewModel { get; } = new();

    public OverlayWindowController Overlay => _overlay;

    /// <summary>x:Bind helper.</summary>
    public static Visibility Not(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>x:Bind helper: visible when <paramref name="a"/> is true and <paramref name="b"/> is false.</summary>
    public static Visibility AndNot(bool a, bool b) => (a && !b) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows the overlay window cleanly without stealing focus.</summary>
    public void ShowOverlay()
    {
        // Initialise x:Bind now. Without this the first frames can paint the XAML defaults (no surface brush, every
        // header control visible) until the window first loads, which looked like a transparent, garbled island.
        Bindings.Update();
        AppWindow.Show(false);
        _overlay.ApplyStyles();
        _motion.Snap(FrameFor(_layout), AnchorOrigin(), IsExpandedOrWorkspace(_layout.State));
    }

    /// <summary>Permits intentional closing during explicit application shutdown.</summary>
    public void AllowClose() => _overlay.AllowClose = true;

    public void SetPaused(bool paused)
    {
        _paused = paused;
        UpdateSuspension();
    }

    public void SetSafeMode(bool safeMode)
    {
        _safeMode = safeMode;
        ViewModel.IsSafeMode = safeMode;
        RefreshAppearance();
    }

    // ---- Layout -------------------------------------------------------------------------------------------------

    private void OnLayoutChanged(object? sender, IslandLayout layout)
    {
        if (_disposed)
        {
            return;
        }
        var previous = _layout;
        _layout = layout;
        var def = IslandStateMachine.DefinitionOf(layout.State);
        _overlay.AllowActivation = def.AcceptsFocusOnClick || _contextMenuOpen;

        if (layout.Primary?.Id != _shownPrimaryId)
        {
            _shownPrimaryId = layout.Primary?.Id;
            _motion.CrossfadeContent(() =>
            {
                ApplyContent(_layout);
                AnnounceIfEnabled();
            });
        }
        else
        {
            ApplyContent(layout);
        }

#if DEBUG
        if (VisualCheck.Folder is { Length: > 0 } && Environment.GetEnvironmentVariable("NOTCHFLOW_TEST_ROOT") != null &&
            (previous.State != layout.State || previous.Primary?.ArtworkKey != layout.Primary?.ArtworkKey))
        {
            _ = VisualCheck.CaptureAsync(Surface, "Actual" + layout.State + (layout.Primary?.ArtworkKey ?? ""));
        }
#endif
        var transition = previous.State == layout.State ? TransitionKind.Hover : def.EnterTransition;
        if (previous.State != layout.State)
        {
            UiGuard.Trace($"{previous.State} -> {layout.State} focus={layout.FocusedWidgetId} primary={layout.Primary?.Id} size={layout.Size}");
        }
        UiGuard.Run(() => UpdateWidgetHosts(previous, layout), "widget hosts");
        _motion.AnimateShape(FrameFor(layout), transition, IsExpandedOrWorkspace(layout.State));

        if (def.Positioning == PositioningBehavior.Anchored && !_dragging)
        {
            _motion.MoveWindow(AnchorOrigin());
        }
        UpdateCursorTimer();
    }

    private void ApplyContent(IslandLayout layout)
    {
        ViewModel.ApplyLayout(layout, InvokeActionAsync, id => _s.Scheduler.SelectPrimary(id), suppressVolumeUpdate: _sliderInteracting);
        CompactRowDefinition.Height = new GridLength(layout.State is IslandState.Idle or IslandState.CursorFollowing or IslandState.Compact ? layout.Size.Height : _settings.Appearance.CompactHeight);
        var clock = layout.Primary?.Category == ActivityCategory.Clock;
        HeaderRow.HorizontalAlignment = clock && !ViewModel.IsExpanded ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        UpdateIdle(layout);
        _ = LoadArtworkSafeAsync(ViewModel.ArtworkKey);
    }

    private void AnnounceIfEnabled()
    {
        if (!_settings.Accessibility.AnnounceActivities || _layout.Primary is null)
        {
            return;
        }
        try
        {
            Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(Surface)
                ?.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }
        catch
        {
        }
    }

    private async Task LoadArtworkSafeAsync(string? key)
    {
        try
        {
            if (key == _loadedArtworkKey)
            {
                return;
            }
            _loadedArtworkKey = key;
            if (key is null || !_s.Artwork.TryGet(key, out var bytes))
            {
                ViewModel.SetArtwork(null);
                _artworkAccent = null;
                _tokens = ResolveTokens(out _material);
                ApplyMaterialVisuals();
                return;
            }

            ViewModel.SetArtwork(null);
            var image = await _wctx.ArtworkAsync(key);
            if (_disposed || _loadedArtworkKey != key) return;
            var accent = _wctx.ArtworkAccents.GetValueOrDefault(key);
            ViewModel.SetArtwork(image);
            _artworkAccent = accent;
            _tokens = ResolveTokens(out _material);
            ApplyMaterialVisuals();
        }
        catch
        {
            // Never let artwork decode failures affect the island.
        }
    }

    private IslandFrame FrameFor(IslandLayout layout)
    {
        var size = layout.Size;
        var x = (_envelope.Width - size.Width) / 2;

        // Only clamp horizontally against AnchorOrigin when anchored; during cursor-following/drag the envelope itself moves.
        if (layout.State is not IslandState.CursorFollowing and not IslandState.Dragging)
        {
            var originX = AnchorOrigin().X;
            var work = _monitor.WorkArea;
            var screenLeft = Math.Clamp(originX + x, work.Left, Math.Max(work.Left, work.Right - size.Width));
            x = screenLeft - originX;
        }

        var hidden = layout.State is IslandState.Hidden or IslandState.Suspended;
        var dormantHidden = layout.State == IslandState.Dormant && _settings.Cursor.IdleMode == IdleMode.Hidden;
        var opacity = hidden || dormantHidden ? 0 : layout.Opacity;
        var w = hidden ? _settings.Appearance.CompactWidth * 0.5 : size.Width;
        var h = hidden ? _settings.Appearance.SliverHeight : size.Height;
        if (hidden)
        {
            x = (_envelope.Width - w) / 2;
        }
        return new IslandFrame(x, EnvelopePadding, w, h, layout.CornerRadius, opacity, layout.Primary is null && !IsExpandedState(layout.State) ? 0.85 : 1);
    }

    private static bool IsExpandedState(IslandState s) => s is IslandState.Expanded or IslandState.Interacting;
    private static bool IsExpandedOrWorkspace(IslandState s) => s is IslandState.Expanded or IslandState.Interacting or IslandState.Workspace;

    private NotchShape ActiveShapeFor(IslandState state) =>
        IsExpandedOrWorkspace(state) ? _settings.Appearance.ExpandedShape : _settings.Appearance.CompactShape;

    private void ApplyFrame(IslandFrame f, PointD origin, double scale, double reveal, bool windowMoved)
    {
        if (_disposed)
        {
            return;
        }
        var shape = ActiveShapeFor(_layout.State);
        var topAttached = shape == NotchShape.TopAttachedNotch;
        var cr = Visuals.GlassMaterialRenderer.ResolveCornerRadius(shape, f.CornerRadius);

        Canvas.SetLeft(Surface, f.X);
        Canvas.SetTop(Surface, f.Y);
        Surface.Width = Math.Max(0, f.Width);
        Surface.Height = Math.Max(0, f.Height);
        Surface.CornerRadius = cr;
        Surface.Opacity = f.Opacity;
        ContentHost.Opacity = f.ContentOpacity;
        SurfaceScale.ScaleX = scale;
        SurfaceScale.ScaleY = scale;
        OpticalLayer.UpdateCornerRadius(cr, topAttached);

        // Coordinated liquid-surface content reveal during expansion/collapse
        var rev = _profile.IsReduced ? 1.0 : Math.Clamp(reveal, 0.0, 1.0);
        var slideY = (1.0 - rev) * -6.0;
        var innerScale = 0.975 + (0.025 * rev);
        ExpandedPanel.Opacity = Math.Clamp(rev * 1.15, 0.0, 1.0);
        ExpandedTranslate.Y = slideY;
        ExpandedScale.ScaleX = ExpandedScale.ScaleY = innerScale;
        WorkspaceHost.Opacity = Math.Clamp(rev * 1.15, 0.0, 1.0);
        WorkspaceTranslate.Y = slideY;
        WorkspaceScale.ScaleX = WorkspaceScale.ScaleY = innerScale;

        if (windowMoved)
        {
            var (px, py) = _s.Monitors.ToPhysical(_monitor, origin);
            var dpiScale = _monitor.Scale;
            _overlay.SetBounds(
                px, py,
                (int)Math.Ceiling(_envelope.Width * dpiScale),
                (int)Math.Ceiling(_envelope.Height * dpiScale));
        }

        if (f.Opacity < 0.01)
        {
            _overlay.ClearRegion();
        }
        else
        {
            // Account for hover/press scale and top-attached concave ears so the hit/clip region never cuts off edges.
            var earExtra = topAttached ? 11.0 : 0.0;
            var scaledW = (f.Width * scale) + (earExtra * 2);
            var scaledH = f.Height * scale;
            var rx = f.X - ((scaledW - f.Width) / 2);
            var ry = f.Y - ((scaledH - f.Height) / 2);
            _overlay.SetIslandRegion(new RectD(rx, ry, scaledW, scaledH), topAttached ? Math.Min(12, f.CornerRadius * scale) : f.CornerRadius * scale, RegionSlop);
        }
    }

    // ---- Geometry -----------------------------------------------------------------------------------------------

    private static SizeD EnvelopeSize(NotchFlowSettings s)
    {
        var a = s.Appearance;
        var largest = IslandCoordinator.SizeFor(SizeRole.Expanded, a, secondaryCount: 2);
        // Room for content-sized expansions, the workspace and the widest compact strip.
        var width = Math.Max(Math.Max(largest.Width, a.ActiveWidth + IslandCoordinator.MaxCompactExtraWidth), s.Workspace.MaxWidth);
        var height = Math.Max(largest.Height, s.Workspace.MaxHeight);
        return new SizeD(width + (2 * EnvelopePadding), height + (2 * EnvelopePadding));
    }

    private MonitorInfo CurrentMonitor() =>
        IslandPlacement.SelectMonitor(_s.Monitors.Monitors, _settings.Position, _s.Monitors.GetCursorPosition());

    private RectD AnchorRect()
    {
        var a = _settings.Appearance;
        var topAttached = ActiveShapeFor(_layout.State) == NotchShape.TopAttachedNotch;
        var settings = topAttached
            ? _settings.Position with { TopMargin = 0 }
            : _settings.Cursor.IdleMode == IdleMode.FloatingAmbient
                ? _settings.Position with { TopMargin = _settings.Position.TopMargin + 14 }
                : _settings.Position;
        var rect = IslandPlacement.Anchor(_monitor, new SizeD(a.CompactWidth, a.CompactHeight), settings);
        if (topAttached)
        {
            rect = new RectD(rect.X, _monitor.Bounds.Top, rect.Width, rect.Height);
        }
        return rect;
    }

    private PointD AnchorOrigin()
    {
        var anchor = AnchorRect();
        return new PointD(anchor.Center.X - (_envelope.Width / 2), anchor.Top - EnvelopePadding);
    }

    private PointD OriginForIslandRect(RectD islandScreen) =>
        new(islandScreen.Center.X - (_envelope.Width / 2), islandScreen.Top - EnvelopePadding);

    private RectD IslandScreenRect()
    {
        var f = _motion.Current;
        var o = _motion.WindowOrigin;
        return new RectD(o.X + f.X, o.Y + f.Y, f.Width, f.Height);
    }

    private void Reanchor(bool snap)
    {
        if (_disposed)
        {
            return;
        }
        _monitor = CurrentMonitor();
        _envelope = EnvelopeSize(_settings);
        if (snap)
        {
            _motion.Snap(FrameFor(_layout), AnchorOrigin(), IsExpandedOrWorkspace(_layout.State));
        }
        else
        {
            _motion.AnimateShape(FrameFor(_layout), TransitionKind.Hover);
            _motion.MoveWindow(AnchorOrigin());
        }
    }

    // ---- Cursor-aware idle behaviour -----------------------------------------------------------------------------

    private void UpdateCursorTimer()
    {
        if (_disposed)
        {
            return;
        }
        var mode = _settings.Cursor.IdleMode;
        var state = _layout.State;
        var follows = _profile.AllowsCursorFollowing
            && !_dragging
            && !_contextMenuOpen
            && mode is IdleMode.FollowCursor or IdleMode.Magnetic
            && state is IslandState.CursorFollowing or IslandState.Idle;
        var reveals = mode is IdleMode.TopEdgeReveal or IdleMode.ProximityActivation && state == IslandState.Dormant;

        if (follows || reveals)
        {
            _cursorTimer.Interval = TimeSpan.FromMilliseconds(reveals ? 90 : 16);
            if (!_cursorTimer.IsRunning)
            {
                _tracker.Reset();
                _stillTicks = 0;
                _cursorTimer.Start();
            }
        }
        else if (_cursorTimer.IsRunning)
        {
            _cursorTimer.Stop();
            _tracker.Reset();
            if (mode is IdleMode.FollowCursor or IdleMode.Magnetic && _layout.State is not IslandState.Dragging)
            {
                _motion.MoveWindow(AnchorOrigin());
                if (!_pointerInside)
                {
                    _motion.AnimateScale(1.0);
                }
            }
        }
    }

    private void OnCursorTick()
    {
        if (_disposed || _dragging || _contextMenuOpen)
        {
            return;
        }

        var cursor = _s.Monitors.GetCursorPosition(); // used only for this tick; never stored or logged
        var anchor = AnchorRect();
        var cursorSettings = _settings.Cursor;

        if (_layout.State == IslandState.Dormant)
        {
            if (CursorTracker.IsWithinActivationDistance(cursor, anchor, cursorSettings.ActivationDistance))
            {
                _s.Coordinator.PointerNear();
            }
            return;
        }

        if (MonitorService.IsPrimaryButtonDown())
        {
            return; // user is dragging or selecting text somewhere: do not move under them
        }

        // Subtle magnetic proximity scale feedback.
        if (cursorSettings.IdleMode == IdleMode.Magnetic && !_pointerInside)
        {
            var prox = CursorTracker.MagneticProximity(cursor, anchor, cursorSettings.ActivationDistance);
            _motion.AnimateScale(1.0 + (prox * 0.022));
        }

        var target = _tracker.Update(cursor, anchor, _monitor, cursorSettings, _pointerInside, IslandScreenRect());
        if (target is { } rect)
        {
            _stillTicks = 0;
            _lastCursorMove = DateTimeOffset.UtcNow;
            _cursorTimer.Interval = TimeSpan.FromMilliseconds(16);
            _motion.MoveWindow(OriginForIslandRect(rect), _profile.Follow(cursorSettings.TrackingSpeed));
            return;
        }

        // Pointer still or caught: back off to a low-CPU poll, and optionally drift home when idle.
        if (++_stillTicks == 30)
        {
            _cursorTimer.Interval = TimeSpan.FromMilliseconds(120);
        }
        if (!_tracker.IsPausedForCatch && !_pointerInside
            && cursorSettings.ReturnToAnchorWhenStill && cursorSettings.IdleMode == IdleMode.FollowCursor
            && DateTimeOffset.UtcNow - _lastCursorMove > TimeSpan.FromSeconds(cursorSettings.IdleTimeoutSeconds))
        {
            _lastCursorMove = DateTimeOffset.MaxValue.AddYears(-1); // only once until the cursor moves again
            _motion.MoveWindow(AnchorOrigin(), _profile.Follow(cursorSettings.TrackingSpeed * 0.5));
        }
    }

    // ---- Pointer, context menu, and keyboard --------------------------------------------------------------------

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _hoverExitTimer.Stop();
        _pointerInside = true;
        QueueRules();
        if (!IsExpandedState(_layout.State))
        {
            _motion.AnimateScale(1.02);
        }
        _s.Coordinator.PointerEntered();
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging || _contextMenuOpen)
        {
            return;
        }
        _pointerInside = false;
        QueueRules();
        _motion.AnimateScale(1.0);

        // Use a brief grace period so brushing past an edge or aiming at a button never causes jarring flicker.
        _hoverExitTimer.Interval = IsExpandedState(_layout.State)
            ? TimeSpan.FromMilliseconds(480)
            : TimeSpan.FromMilliseconds(110);
        _hoverExitTimer.Start();
    }

    private void OnHoverExitGraceElapsed()
    {
        if (_disposed || _pointerInside || _dragging || _contextMenuOpen || _sliderInteracting)
        {
            return;
        }
        _s.Coordinator.PointerExited();
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(Surface).Properties;
        if (!props.IsLeftButtonPressed)
        {
            return;
        }
        if (e.OriginalSource is DependencyObject d && IsInsideInteractiveControl(d))
        {
            return;
        }
        _pressed = true;
        _suppressTap = false;
        _motion.AnimateScale(0.985);
        _dragStartCursor = _s.Monitors.GetCursorPosition();
        _dragStartOrigin = _motion.WindowOrigin;
        Surface.CapturePointer(e.Pointer);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed || _settings.Position.IsLocked)
        {
            return;
        }
        var cursor = _s.Monitors.GetCursorPosition();
        var delta = cursor - _dragStartCursor;
        if (!_dragging && Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y)) > DragThreshold)
        {
            _dragging = true;
            _suppressTap = true;
            _motion.AnimateScale(1.02);
            _s.Coordinator.DragStarted();
        }
        if (_dragging)
        {
            _motion.MoveWindow(_dragStartOrigin + delta, SpringParameters.FromResponse(0.08, 1));
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        Surface.ReleasePointerCapture(e.Pointer);
        _motion.AnimateScale(_pointerInside && !IsExpandedState(_layout.State) ? 1.02 : 1.0);
        EndDrag();
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _motion.AnimateScale(_pointerInside && !IsExpandedState(_layout.State) ? 1.02 : 1.0);
        EndDrag();
    }

    private void EndDrag()
    {
        _pressed = false;
        if (!_dragging)
        {
            return;
        }
        _dragging = false;

        var dropped = IslandScreenRect();
        var monitors = _s.Monitors.Monitors;
        var target = monitors.FirstOrDefault(m => m.Bounds.Contains(dropped.Center)) ?? _monitor;
        var offset = IslandPlacement.OffsetFromDrag(target, dropped);

        _s.Settings.Update(s =>
        {
            var offsets = new Dictionary<string, double>(s.Position.SavedHorizontalOffsets) { [target.DeviceId] = offset };
            var position = s.Position with { SavedHorizontalOffsets = offsets };
            if (!target.IsPrimary || s.Position.Monitor == MonitorSelection.Specific)
            {
                position = position with { Monitor = MonitorSelection.Specific, MonitorDeviceId = target.DeviceId };
            }
            return s with { Position = position };
        });
        _s.Coordinator.DragEnded();
        Reanchor(snap: false);
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_suppressTap || e.OriginalSource is FrameworkElement { DataContext: ActionViewModel or IndicatorViewModel })
        {
            _suppressTap = false;
            return;
        }
        if (e.OriginalSource is DependencyObject d && IsInsideInteractiveControl(d))
        {
            return;
        }
        _motion.AnimateScale(1.0);
        if (_layout.State is IslandState.Idle or IslandState.Compact or IslandState.Active or IslandState.CursorFollowing
            && _settings.Workspace.CompactClick == Core.Widgets.CompactClickBehavior.UnifiedWorkspace)
        {
            // Also expose quick Settings access when Workspace/Expanded button is pressed during Interacting state.
        if (_layout.State is IslandState.Interacting)
        {
            _s.Coordinator.InteractionEnded();
        }
        _s.Coordinator.OpenWorkspace();
            return;
        }
        _s.Coordinator.Clicked();
    }

    private void OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        ShowContextMenu(e.GetPosition(Surface));
    }

    private void ShowContextMenu(global::Windows.Foundation.Point position)
    {
        if (_disposed)
        {
            return;
        }
        var flyout = new MenuFlyout { ShouldConstrainToRootBounds = false };

        var openSettings = new MenuFlyoutItem { Text = "Open Settings", Icon = new FontIcon { Glyph = "\uE713" } };
        openSettings.Click += (_, _) => _s.Commands.OpenSettings();
        flyout.Items.Add(openSettings);

        if (_s.Scheduler.Current.All.Any(a => a.Id == Modules.Media.MediaModule.ActivityId))
        {
            var pin = new ToggleMenuFlyoutItem { Text = "Keep paused track visible", IsChecked = _s.Scheduler.IsPinned(Modules.Media.MediaModule.ActivityId) };
            pin.Click += (_, _) =>
            {
                if (pin.IsChecked) _s.Scheduler.Pin(Modules.Media.MediaModule.ActivityId);
                else _s.Scheduler.Unpin(Modules.Media.MediaModule.ActivityId);
            };
            flyout.Items.Add(pin);
        }

        // Quick Switch Workspace submenu (replaces the removed floating dropdown on the island).
        var wsSub = new MenuFlyoutSubItem { Text = "Switch Workspace", Icon = new FontIcon { Glyph = "\uF0E2" } };
        foreach (var prof in _settings.Workspace.Profiles.Where(q => !q.Hidden).OrderByDescending(q => q.Favorite))
        {
            var pid = prof.Id;
            var item = new ToggleMenuFlyoutItem { Text = prof.Name, IsChecked = pid == _settings.Workspace.ActiveProfileId };
            item.Click += (_, _) => _s.Settings.Update(s => s with { Workspace = s.Workspace with { ActiveProfileId = pid } });
            wsSub.Items.Add(item);
        }
        flyout.Items.Add(wsSub);

        // Quick Glass Material submenu
        var matSub = new MenuFlyoutSubItem { Text = "Glass Material", Icon = new FontIcon { Glyph = "\uE790" } };
        foreach (var (kind, name, _) in MaterialCatalog.Gallery)
        {
            var k = kind;
            var item = new ToggleMenuFlyoutItem { Text = name, IsChecked = _settings.Appearance.Material.Preset == k };
            item.Click += (_, _) => _s.Settings.Update(s => s with
            {
                Appearance = s.Appearance with { Material = k == MaterialPresetKind.Custom ? s.Appearance.Material with { Preset = k } : MaterialCatalog.Preset(k, s.Appearance.AccentHex) with { Quality = s.Appearance.Material.Quality } },
            });
            matSub.Items.Add(item);
        }
        flyout.Items.Add(matSub);

        // Focus / Gaming HUD quick toggle
        var focusHud = new ToggleMenuFlyoutItem
        {
            Text = "Focus / Gaming HUD",
            Icon = new FontIcon { Glyph = "\uE7FC" },
            IsChecked = _settings.Appearance.FocusGaming.Enabled,
        };
        focusHud.Click += (_, _) => _s.Settings.Update(s => s with
        {
            Appearance = s.Appearance with { FocusGaming = s.Appearance.FocusGaming with { Enabled = !s.Appearance.FocusGaming.Enabled } },
        });
        flyout.Items.Add(focusHud);

        // Idle mode submenu
        var idleSub = new MenuFlyoutSubItem { Text = "Idle Mode", Icon = new FontIcon { Glyph = "\uE8B0" } };
        AddIdleModeItem(idleSub, "Fixed top-center", IdleMode.FixedNotch);
        AddIdleModeItem(idleSub, "Magnetic cursor-aware", IdleMode.Magnetic);
        AddIdleModeItem(idleSub, "Follow cursor", IdleMode.FollowCursor);
        AddIdleModeItem(idleSub, "Reveal from top edge", IdleMode.TopEdgeReveal);
        AddIdleModeItem(idleSub, "Floating", IdleMode.FloatingAmbient);
        AddIdleModeItem(idleSub, "Hidden when idle", IdleMode.Hidden);
        flyout.Items.Add(idleSub);

        var lockPos = new ToggleMenuFlyoutItem { Text = "Lock Position", IsChecked = _settings.Position.IsLocked };
        lockPos.Click += (_, _) => _s.Settings.Update(s => s with { Position = s.Position with { IsLocked = !s.Position.IsLocked } });
        flyout.Items.Add(lockPos);

        var pauseItem = new MenuFlyoutItem
        {
            Text = _s.Commands.IsPaused ? "Resume Activities" : "Pause Activities",
            Icon = new FontIcon { Glyph = _s.Commands.IsPaused ? "\uE768" : "\uE769" },
        };
        pauseItem.Click += (_, _) => _s.Commands.TogglePause();
        flyout.Items.Add(pauseItem);

        // Hide temporarily submenu
        var hideSub = new MenuFlyoutSubItem { Text = "Hide Temporarily", Icon = new FontIcon { Glyph = "\uED1A" } };
        AddTempHideItem(hideSub, "For 5 minutes", TimeSpan.FromMinutes(5));
        AddTempHideItem(hideSub, "For 15 minutes", TimeSpan.FromMinutes(15));
        AddTempHideItem(hideSub, "For 1 hour", TimeSpan.FromHours(1));
        AddTempHideItem(hideSub, "Until restored (Ctrl+Alt+H)", TimeSpan.Zero);
        flyout.Items.Add(hideSub);

        var showOrCollapse = new MenuFlyoutItem
        {
            Text = IsExpandedState(_layout.State) ? "Collapse Island" : "Restore Island Anchor",
            Icon = new FontIcon { Glyph = IsExpandedState(_layout.State) ? "\uE70E" : "\uE72C" },
        };
        showOrCollapse.Click += (_, _) =>
        {
            if (IsExpandedState(_layout.State))
            {
                _s.Coordinator.Collapse();
            }
            else
            {
                _s.Commands.ShowIsland();
                Reanchor(snap: false);
            }
        };
        flyout.Items.Add(showOrCollapse);

        var trayItem = new ToggleMenuFlyoutItem { Text = "Show Tray Icon", IsChecked = _settings.General.ShowTrayIcon };
        trayItem.Click += (_, _) => _s.Settings.Update(s => s with { General = s.General with { ShowTrayIcon = !s.General.ShowTrayIcon } });
        flyout.Items.Add(trayItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var quitItem = new MenuFlyoutItem { Text = "Quit NotchFlow", Icon = new FontIcon { Glyph = "\uE7E8" } };
        quitItem.Click += (_, _) => _s.Commands.Exit();
        flyout.Items.Add(quitItem);

        _contextMenuOpen = true;
        _hoverExitTimer.Stop();
        _overlay.AllowActivation = true;
        _s.Coordinator.InteractionStarted();
        flyout.Closed += (_, _) =>
        {
            _contextMenuOpen = false;
            _s.Coordinator.InteractionEnded();
            _overlay.AllowActivation = IslandStateMachine.DefinitionOf(_layout.State).AcceptsFocusOnClick;
            UpdateCursorTimer();
        };

        try
        {
            flyout.ShowAt(Surface, new FlyoutShowOptions { Position = position, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        }
        catch
        {
            _contextMenuOpen = false;
            _s.Coordinator.InteractionEnded();
        }
    }

    private void AddIdleModeItem(MenuFlyoutSubItem parent, string label, IdleMode mode)
    {
        var item = new ToggleMenuFlyoutItem { Text = label, IsChecked = _settings.Cursor.IdleMode == mode };
        item.Click += (_, _) => _s.Settings.Update(s => s with { Cursor = s.Cursor with { IdleMode = mode } });
        parent.Items.Add(item);
    }

    private void AddTempHideItem(MenuFlyoutSubItem parent, string label, TimeSpan duration)
    {
        var item = new MenuFlyoutItem { Text = label };
        item.Click += (_, _) => _s.Commands.HideIslandTemporarily(duration);
        parent.Items.Add(item);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter or VirtualKey.Space:
                _s.Coordinator.Clicked();
                e.Handled = true;
                break;
            case VirtualKey.Escape when IsExpandedState(_layout.State) || _layout.State == IslandState.Workspace:
                _s.Coordinator.Collapse();
                e.Handled = true;
                break;
        }
    }

    private void OnOverlayDeactivated(object? sender, EventArgs e)
    {
        if (_disposed || _contextMenuOpen || _sliderInteracting || _widgetInteracting)
        {
            return;
        }
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_disposed && !_contextMenuOpen && !_sliderInteracting && !_widgetInteracting && _layout.State is IslandState.Expanded or IslandState.Workspace)
            {
                _s.Coordinator.Collapse();
            }
        });
    }

    private void OnOverlayCloseIntercepted(object? sender, EventArgs e)
    {
        // Alt+F4 while focused on the island collapses it instead of killing the background app.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_disposed)
            {
                _s.Coordinator.Collapse();
            }
        });
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_overlay.AllowClose)
        {
            args.Cancel = true;
            _s.Coordinator.Collapse();
        }
    }

    private bool IsInsideInteractiveControl(DependencyObject d)
    {
        for (var node = d; node is not null && node != Surface; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or Slider or TextBox or Microsoft.UI.Xaml.Controls.Primitives.Selector || ReferenceEquals(node, WorkspaceHost) || ReferenceEquals(node, DetailHost))
            {
                return true;
            }
        }
        return false;
    }

    // ---- Controls -----------------------------------------------------------------------------------------------

    private Task InvokeActionAsync(ActivityAction action, string moduleId) =>
        ViewModel.PrimaryId is { } id ? _s.Modules.ExecuteActionAsync(moduleId, id, action.Id, CancellationToken.None) : Task.CompletedTask;

    private void OnSliderInteractionStarted(object sender, PointerRoutedEventArgs e)
    {
        _sliderInteracting = true;
        _hoverExitTimer.Stop();
        _s.Coordinator.InteractionStarted();
    }

    private void OnSliderInteractionEnded(object sender, PointerRoutedEventArgs e)
    {
        if (!_sliderInteracting)
        {
            return;
        }
        _sliderInteracting = false;
        _s.Coordinator.InteractionEnded();
    }

    private void OnVolumeSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_sliderInteracting || ViewModel.PrimaryId is not { } id)
        {
            return;
        }
        var action = "set:" + (e.NewValue / 100).ToString("0.###", CultureInfo.InvariantCulture);
        _ = _s.Modules.ExecuteActionAsync(VolumeModule.Id, id, action, CancellationToken.None);
    }

    private void OnStartTimer5(object sender, RoutedEventArgs e) => _s.Events.Publish(new StartTimerRequest(TimerKind.Countdown, TimeSpan.FromMinutes(5)));

    private void OnStartPomodoro(object sender, RoutedEventArgs e) => _s.Events.Publish(new StartTimerRequest(TimerKind.Pomodoro, TimeSpan.FromMinutes(25)));

    private void OnStartStopwatch(object sender, RoutedEventArgs e) => _s.Events.Publish(new StartTimerRequest(TimerKind.Stopwatch, TimeSpan.Zero));

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        _hoverExitTimer.Stop();
        UiGuard.Run(() => _s.Commands.OpenSettings(), "open settings button");
    }

    private void OnOpenTroubleshooting(object sender, RoutedEventArgs e)
    {
        _hoverExitTimer.Stop();
        UiGuard.Run(() => _s.Commands.OpenSettings("Troubleshooting"), "open troubleshooting button");
    }

    private void OnCollapseClicked(object sender, RoutedEventArgs e)
    {
        _hoverExitTimer.Stop();
        _s.Coordinator.Collapse();
    }

    // ---- System events ------------------------------------------------------------------------------------------

    private void OnSettingsChanged(object? sender, NotchFlowSettings settings) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_disposed)
        {
            return;
        }
        _settings = settings.ForDisplay();
        RefreshAppearance();
        _s.Coordinator.ApplySettings(_settings);
        ApplyContent(_layout);
        OnWidgetSettingsChanged();
        Reanchor(snap: false);
        UpdateCursorTimer();
        UpdateSuspension();
    });

    private void OnSystemPreferencesChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_disposed)
        {
            RefreshAppearance();
        }
    });

    private MotionProfile ResolveMotionProfile() =>
        MotionProfile.Resolve(_settings.Motion, _safeMode || _s.SystemPreferences.PrefersReducedMotion);

    private void RefreshAppearance()
    {
        _profile = ResolveMotionProfile();
        _motion.SetProfile(_profile);
        _tokens = ResolveTokens(out _material);
        ApplyMaterialVisuals();
    }

    private void ApplyMaterialVisuals()
    {
        var simple = _safeMode || _settings.Appearance.DisableAdvancedEffects || _material.IsOpaqueFallback;
        ViewModel.ApplyTokens(_tokens, _artworkAccent, simple, _material, _settings.Appearance.UseArtworkAccent);
        var earColor = Visuals.GlassMaterialRenderer.ToColor(_material.BaseTint.WithAlpha(_material.SurfaceAlpha));
        OpticalLayer.Apply(_material, earColor);
        if (_wctx is not null)
        {
            _wctx.Material = _material;
            _wctx.Palette = new Controls.UiPalette(_tokens);
        }
    }

    private DesignTokens ResolveTokens(out ResolvedMaterial material)
    {
        var hc = _settings.Accessibility.FollowHighContrast && _s.SystemPreferences.IsHighContrast;
        var t = ThemeCatalog.Resolve(_settings.Appearance, hc);
        if (_settings.Workspace.Active.Accent is { } hex && !_s.SystemPreferences.IsHighContrast)
            t = t with { Accent = ThemeCatalog.LegibleAccent(ColorToken.FromHex(hex), t.Surface) };
        t = t with { FontSize = t.FontSize * _settings.Accessibility.TextScale };
        material = MaterialCatalog.Resolve(_settings.Appearance, t, _artworkAccent, hc, _safeMode);
        return MaterialCatalog.AdaptTokens(t, material);
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_disposed)
        {
            return;
        }
        _overlay.ApplyStyles();
        Reanchor(snap: true);
        UpdateSuspension();
    });

    private void OnSuspendResume(object? sender, bool suspending) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_disposed)
        {
            return;
        }
        if (suspending)
        {
            _motion.Stop();
            _cursorTimer.Stop();
            _hoverExitTimer.Stop();
            return;
        }
        _s.Monitors.Refresh();
        _overlay.ApplyStyles();
        Reanchor(snap: true);
        UpdateCursorTimer();
        UpdateSuspension();
    });

    private void OnForegroundChanged(object? sender, EventArgs e)
    {
        if (_disposed || _s.Fullscreen is null)
        {
            return;
        }
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_disposed || _s.Fullscreen is null)
            {
                return;
            }
            var fullscreen = _s.Fullscreen.IsFullscreenActive();
            if (fullscreen != _fullscreen)
            {
                _fullscreen = fullscreen;
                UpdateSuspension();
            }
        });
    }

    private void UpdateSuspension()
    {
        if (_disposed)
        {
            return;
        }
        var allowFocusHud = _settings.Appearance.FocusGaming.Enabled && _settings.Appearance.FocusGaming.AllowOverBorderlessFullscreen;
        var shouldSuspend = _paused || (_settings.General.SuppressInFullscreen && _fullscreen && !allowFocusHud);
        var isSuspended = _layout.State == IslandState.Suspended;
        if (shouldSuspend && !isSuspended)
        {
            _s.Coordinator.Suspend();
        }
        else if (!shouldSuspend && isSuspended)
        {
            _s.Coordinator.Resume();
        }
        _overlay.SetTopmost(!shouldSuspend);
    }

    private void DisposeResources()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        DisposeWidgets();
        _cursorTimer.Stop();
        _hoverExitTimer.Stop();
        _motion.Stop();
        _overlay.Deactivated -= OnOverlayDeactivated;
        _overlay.CloseIntercepted -= OnOverlayCloseIntercepted;
        _s.Coordinator.LayoutChanged -= OnLayoutChanged;
        _s.Settings.Changed -= OnSettingsChanged;
        _s.SystemPreferences.Changed -= OnSystemPreferencesChanged;
        _s.Monitors.DisplaysChanged -= OnDisplaysChanged;
        _s.Power.SuspendResume -= OnSuspendResume;
        _s.RunningApps.ForegroundChanged -= OnForegroundChanged;
        foreach (var d in _subscriptions)
        {
            d.Dispose();
        }
        _overlay.Dispose();
    }
}
