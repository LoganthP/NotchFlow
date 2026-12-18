using NotchFlow.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Geometry;
using NotchFlow.Core.State;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Media;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Widgets;

namespace NotchFlow.UI.Island;

/// <summary>
/// Widget presentation inside the island: the compact indicator strip, the contextual detail view for the focused
/// widget or primary activity, and the workspace. Widgets are created only while shown, so hidden ones cost nothing.
/// </summary>
public sealed partial class IslandWindow
{
    private WidgetContext _wctx = null!;
    private WidgetView? _detailView;
    private string? _detailWidgetId;
    private WorkspacePanel? _workspacePanel;
    private bool _widgetInteracting;
    private string _compactKey = string.Empty;
    private DispatcherQueueTimer? _compactTimer;
    private IDisposable? _artworkSubscription;
    private SizeD? _requestedExpanded;
    private SizeD? _requestedWorkspace;
    private bool _measureQueued;

    private void InitializeWidgets()
    {
        UiGuard.LogFile = Path.Combine(_s.Paths.LogDirectory, "ui-errors.log");
        _wctx = new WidgetContext(_s, DispatcherQueue, new UiPalette(_tokens), ReducedMotion())
        {
            Material = _material,
            ExpandWidget = id => _s.Coordinator.ExpandWidget(id),
            ContentChanged = ScheduleMeasure,
            OpenSettings = page => _s.Commands.OpenSettings(page ?? "WidgetStudio"),
            Interacting = on =>
            {
                _widgetInteracting = on;
                if (on)
                {
                    _s.Coordinator.InteractionStarted();
                }
                else
                {
                    _s.Coordinator.InteractionEnded();
                }
            },
        };
        _artworkSubscription = _s.Events.Subscribe<MediaArtworkChanged>(e => DispatcherQueue.TryEnqueue(() =>
        {
            if (e.TrackKey == _s.Media?.CurrentSession?.TrackKey) _wctx.LatestArtwork = e;
        }));
        UiGuard.Run(() => RefreshCompactStrip(force: true), "compact init");
        _s.Modules.StatusChanged += OnModuleStatusChanged;

        // Visibility rules that depend on metrics or running apps are re-evaluated on a slow timer, not per frame.
        _compactTimer = DispatcherQueue.CreateTimer();
        _compactTimer.Interval = TimeSpan.FromSeconds(3);
        _compactTimer.Tick += (_, _) => UiGuard.Run(() =>
        {
            AutoSwitchProfile();
            CheckRules();
            RefreshCompactStrip(force: false);
        }, "compact timer");
        _compactTimer.Start();
        StartRules();
    }

    private string? _idleId;
    private string IdleId
    {
        get
        {
            var profile = _settings.Workspace.Active;
            var d = WidgetCatalog.Find(profile.IdleWidget);
            return d != null && profile.ConfigFor(d.Id).Visibility == WidgetVisibilityRule.Always &&
                _s.Modules.States.Any(m => m.Manifest.Id == d.ModuleId && m.Status == Core.Modules.ModuleStatus.Running)
                ? d.Id : WidgetCatalog.Clock;
        }
    }

    private void UpdateIdle(IslandLayout layout)
    {
        var focusHud = _settings.Appearance.FocusGaming.Enabled
            && layout.State is IslandState.Idle or IslandState.CursorFollowing or IslandState.Compact
            && (layout.Primary is null || layout.Primary.Category == Core.Activities.ActivityCategory.Clock);
        var idle = focusHud || (layout.Primary?.Category == Core.Activities.ActivityCategory.Clock && layout.State is IslandState.Idle or IslandState.CursorFollowing or IslandState.Compact);
        var id = focusHud ? "__focus_hud__" : idle ? IdleId : null;
        HeaderText.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        HeaderBadge.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        HeaderRow.ColumnSpacing = idle ? 0 : 9;
        IdleHost.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        if (_idleId == id) return;
        _idleId = id;
        IdleHost.Child = null;
        if (focusHud)
        {
            var hud = new FocusHudStrip(_wctx);
            IdleHost.Child = hud;
            void MeasureHud()
            {
                if (_disposed || IdleHost.Child != hud) return;
                hud.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                _s.Coordinator.MeasureIdle(new SizeD(Math.Ceiling(hud.DesiredSize.Width) + 28, Math.Max(30, Math.Ceiling(hud.DesiredSize.Height) + 10)));
            }
            hud.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => UiGuard.Run(MeasureHud, "focus hud size"));
            DispatcherQueue.TryEnqueue(() => UiGuard.Run(MeasureHud, "focus hud size"));
            return;
        }
        if (id != null && WidgetCatalog.Find(id) is { } descriptor)
        {
            var view = WidgetFactory.Create(_wctx, descriptor, WidgetPresentation.Compact);
            IdleHost.Child = view;
            void Measure()
            {
                if (_disposed || IdleHost.Child != view) return;
                view.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                var fit = id != WidgetCatalog.Clock || _settings.Widgets.Clock.AutoWidth;
                var width = fit ? Math.Ceiling(view.DesiredSize.Width) + 32 : _settings.Appearance.CompactWidth;
                _s.Coordinator.MeasureIdle(new SizeD(width, Math.Ceiling(view.DesiredSize.Height) + 10));
            }
            view.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => UiGuard.Run(Measure, "idle size"));
            DispatcherQueue.TryEnqueue(() => UiGuard.Run(Measure, "idle size"));
        }
    }

    private ProfileSwitchRule? _lastRule;

    /// <summary>Optional, user-configured profile switching. Acts only when the matching rule changes, so a manual
    /// profile choice is kept until a different rule starts to apply.</summary>
    private void AutoSwitchProfile()
    {
        var w = _settings.Workspace;
        if (!w.AutoSwitch)
        {
            _lastRule = null;
            return;
        }
        var running = new HashSet<string>(_s.RunningApps.GetApplications().Select(a => a.AppName), StringComparer.OrdinalIgnoreCase);
        var rule = ProfileSwitcher.Match(w, running, TimeOnly.FromDateTime(DateTime.Now));
        if (Equals(rule, _lastRule))
        {
            return;
        }
        _lastRule = rule;
        if (rule is not null && rule.ProfileId != w.ActiveProfileId)
        {
            _s.Settings.Update(s => s with { Workspace = s.Workspace with { ActiveProfileId = rule.ProfileId } });
        }
    }

    private bool ReducedMotion() =>
        _safeMode || _s.SystemPreferences.PrefersReducedMotion || _settings.Motion.Preset == Core.Settings.MotionPresetKind.Reduced;

    private void OnModuleStatusChanged(object? sender, Core.Modules.ModuleState e) =>
        DispatcherQueue.TryEnqueue(() => UiGuard.Run(() => { if (!_disposed) { RefreshCompactStrip(force: false); UpdateRuleDemand(); UpdateIdle(_layout); } }, "module status"));

    private void UpdateWidgetHosts(IslandLayout previous, IslandLayout layout)
    {
        var workspace = layout.State == IslandState.Workspace;
        HeaderRow.Visibility = workspace ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceHost.Visibility = workspace ? Visibility.Visible : Visibility.Collapsed;

        if (workspace && _workspacePanel is null)
        {
            _workspacePanel = new WorkspacePanel(_wctx, () => _s.Fullscreen?.IsFullscreenActive() ?? false,
                () => _s.Coordinator.CloseWorkspace(),
                () => _s.Commands.OpenSettings("WidgetStudio"));
            _workspacePanel.Rebuild();
            WorkspaceHost.Children.Add(_workspacePanel);
            ScheduleMeasure();
        }
        else if (!workspace && _workspacePanel is not null)
        {
            WorkspaceHost.Children.Clear(); // unloads every card, releasing its sampling demand
            _workspacePanel = null;
            if (_widgetInteracting)
            {
                _widgetInteracting = false;
                _s.Coordinator.ResetInteractions();
            }
        }

        var expanded = layout.State is IslandState.Expanded or IslandState.Interacting;
        var detailId = expanded ? DetailWidgetFor(layout) : null;
        if (detailId != _detailWidgetId)
        {
            _detailWidgetId = detailId;
            _detailView = detailId is not null && WidgetCatalog.Find(detailId) is { } d
                ? WidgetFactory.Create(_wctx, d, WidgetPresentation.Expanded)
                : null;
            DetailHost.Child = _detailView;
            LegacyDetail.Visibility = _detailView is null ? Visibility.Visible : Visibility.Collapsed;
            if (_detailView is not null)
            {
                ScheduleMeasure();
            }
            else if (_requestedExpanded is not null)
            {
                _requestedExpanded = null;
                _s.Coordinator.RequestContentSize(null, _requestedWorkspace);
            }
        }

        var showStrip = !_settings.Appearance.FocusGaming.Enabled
            && layout.State is IslandState.Idle or IslandState.Compact or IslandState.Active or IslandState.CursorFollowing;
        CompactStrip.Visibility = showStrip ? Visibility.Visible : Visibility.Collapsed;
        if (previous.Primary?.Id != layout.Primary?.Id)
        {
            RefreshCompactStrip(force: false);
        }
    }

    /// <summary>Which widget's detail the expanded island shows: the one the user clicked, else the primary activity's.</summary>
    private string? DetailWidgetFor(IslandLayout layout)
    {
        var id = layout.FocusedWidgetId
            ?? (layout.Primary?.Category == Core.Activities.ActivityCategory.Clock ? IdleId : null)
            ?? (layout.Primary is { } p ? WidgetCatalog.ForActivity(p)?.Id : WidgetCatalog.Clock);
        if (id is null || WidgetCatalog.Find(id) is not { } d || !d.Supports(WidgetPresentation.Expanded))
        {
            return null;
        }
        var state = _s.Modules.States.FirstOrDefault(m => m.Manifest.Id == d.ModuleId);
        return state is { Status: Core.Modules.ModuleStatus.Running or Core.Modules.ModuleStatus.Starting } ? id : null;
    }

    private void RefreshCompactStrip(bool force)
    {
        if (_disposed)
        {
            return;
        }
        var primaryWidget = _layout.Primary?.Category == Core.Activities.ActivityCategory.Clock ? IdleId : _layout.Primary is { } p ? WidgetCatalog.ForActivity(p)?.Id : WidgetCatalog.Clock;
        var vc = WidgetRuntimes.Context(_s, _s.Fullscreen?.IsFullscreenActive() ?? false, primaryWidget);
        var entries = VisibilityEngine.Compact(_settings.Workspace.Active, vc);
        var key = string.Join('|', entries.Select(e => e.Descriptor.Id)) + "#" + _settings.Workspace.ActiveProfileId;
        if (!force && key == _compactKey)
        {
            return;
        }
        _compactKey = key;
        CompactStrip.Children.Clear();
        foreach (var e in entries)
        {
            var id = e.Descriptor.Id;
            var widgetView = WidgetFactory.Create(_wctx, e.Descriptor, WidgetPresentation.Compact);
            widgetView.SizeChanged += (_, _) => ScheduleMeasure();
            var button = new Button
            {
                Content = widgetView,
                Padding = new Thickness(7, 2, 7, 2),
                MinHeight = 24,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var interaction = e.Config.Interaction;
            button.IsHitTestVisible = interaction != WidgetInteraction.None;
            button.Click += (_, _) =>
            {
                if (interaction == WidgetInteraction.OpenWorkspace)
                {
                    _s.Coordinator.OpenWorkspace();
                }
                else
                {
                    _s.Coordinator.ExpandWidget(id);
                }
            };
            AutomationProperties.SetName(button, $"{e.Descriptor.Name}: open detail");
            ToolTipService.SetToolTip(button, $"{e.Descriptor.Name} — click for detail");
            CompactStrip.Children.Add(button);
        }
        CompactStrip.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        // Give compact indicators enough room even before async values (e.g. battery %, CPU %) populate.
        var width = entries.Count == 0 ? 0 : Math.Max(CompactStrip.DesiredSize.Width, entries.Count * 72) + 28;
        _s.Coordinator.SetCompactExtraWidth(width);
    }

    /// <summary>Measures the detail or workspace content after it settles and asks the coordinator for that size.</summary>
    private void ScheduleMeasure()
    {
        if (_measureQueued || _disposed)
        {
            return;
        }
        _measureQueued = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => UiGuard.Run(MeasureNow, "measure"));
    }

    private void MeasureNow()
    {
        {
            _measureQueued = false;
            if (_disposed)
            {
                return;
            }
            SizeD? expanded = _requestedExpanded;
            SizeD? workspace = _requestedWorkspace;
            if (_detailView is not null)
            {
                var width = WidgetFactory.DetailWidth(_settings, _detailWidgetId);
                var inner = width - 28;
                ExpandedPanel.Measure(new global::Windows.Foundation.Size(inner, double.PositiveInfinity));
                var height = _settings.Appearance.CompactHeight + ExpandedPanel.DesiredSize.Height + 6;
                expanded = new SizeD(width, Math.Ceiling(height));
            }
            if (_workspacePanel is not null)
            {
                workspace = new SizeD(_workspacePanel.PreferredWidth, _workspacePanel.PreferredHeight);
            }
            if (expanded != _requestedExpanded || workspace != _requestedWorkspace)
            {
                _requestedExpanded = expanded;
                _requestedWorkspace = workspace;
                _s.Coordinator.RequestContentSize(expanded, workspace);
            }
            if (CompactStrip.Children.Count > 0)
            {
                CompactStrip.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                _s.Coordinator.SetCompactExtraWidth(Math.Max(CompactStrip.DesiredSize.Width, CompactStrip.Children.Count * 72) + 28);
            }
        }
    }

    private void OnWidgetSettingsChanged()
    {
        UpdateRuleDemand();
        _wctx.Palette = new UiPalette(_tokens);
        _wctx.Material = _material;
        _wctx.ReducedMotion = ReducedMotion();
        _idleId = null;
        UpdateIdle(_layout);
        RefreshCompactStrip(force: true);
        if (_detailWidgetId is { } id && WidgetCatalog.Find(id) is { } d)
        {
            _detailView = WidgetFactory.Create(_wctx, d, WidgetPresentation.Expanded);
            DetailHost.Child = _detailView;
            ScheduleMeasure();
        }
        if (_workspacePanel is not null)
        {
            _workspacePanel.Rebuild();
            ScheduleMeasure();
        }
    }

    private void OnWorkspaceClicked(object sender, RoutedEventArgs e) => _s.Coordinator.OpenWorkspace();

    private void DisposeWidgets()
    {
        StopRules();
        _compactTimer?.Stop();
        _artworkSubscription?.Dispose();
        _s.Modules.StatusChanged -= OnModuleStatusChanged;
        CompactStrip.Children.Clear();
        DetailHost.Child = null;
        WorkspaceHost.Children.Clear();
    }
}
