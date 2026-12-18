using NotchFlow.Core.Activities;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Platform;
using NotchFlow.Core.State;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.Docker;
using NotchFlow.Modules.Productivity;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Widgets;

namespace NotchFlow.UI.Island;

#pragma warning disable CA1001 // Released through the Window.Closed path in DisposeResources.
public sealed partial class IslandWindow
{
    private readonly TriggerEngine _rules = new();
    private IDisposable? _manual, _metrics, _containers;
    private CancellationTokenSource? _promotion;
    private string? _promotedId;

    private void StartRules()
    {
        _manual = _s.Events.Subscribe<RunManualRule>(e => DispatcherQueue.TryEnqueue(() => UiGuard.Run(() => CheckRules(e.Id), "manual trigger")));
        if (_s.Media != null) _s.Media.SessionsChanged += MediaChanged;
        _s.Scheduler.Changed += ActivityChanged;
        UpdateRuleDemand();
    }

    private void StopRules()
    {
        _manual?.Dispose();
        _metrics?.Dispose();
        _containers?.Dispose();
        _promotion?.Cancel();
        if (_s.Media != null) _s.Media.SessionsChanged -= MediaChanged;
        _s.Scheduler.Changed -= ActivityChanged;
    }

    private void MediaChanged(object? sender, EventArgs e) => QueueRules();
    private void ActivityChanged(object? sender, ActivitySnapshot e) => QueueRules();

    private void QueueRules()
    {
        if (_settings.Workspace.Active.Triggers.Count != 0)
            DispatcherQueue.TryEnqueue(() => UiGuard.Run(() => CheckRules(), "activity trigger"));
    }

    private void UpdateRuleDemand()
    {
        var rules = _settings.Workspace.Active.Triggers;
        if (!_safeMode && rules.Any(r => r.Event is TriggerEvent.CpuHigh or TriggerEvent.GpuHigh or TriggerEvent.MemoryHigh))
            _metrics ??= _s.Live.System.Request(SamplingDemand.Background);
        else { _metrics?.Dispose(); _metrics = null; }
        if (!_safeMode && rules.Any(r => r.Event is TriggerEvent.ContainerStarts or TriggerEvent.ContainerStops or TriggerEvent.ContainerUnhealthy)
            && _s.Modules.States.Any(m => m.Manifest.Id == "docker" && m.Status == Core.Modules.ModuleStatus.Running))
            _containers ??= _s.Live.Docker.Request(SamplingDemand.Background);
        else { _containers?.Dispose(); _containers = null; }
        QueueRules();
    }

    private void CheckRules(string? manual = null)
    {
        if (_disposed || _safeMode || _s.Commands.IsPaused || _layout.State is IslandState.Suspended or IslandState.Interacting or IslandState.Dragging) return;
        var rules = _settings.Workspace.Active.Triggers;
        if (rules.Count == 0) return;
        var now = DateTimeOffset.Now;
        var sys = _s.Live.System.Latest;
        var docker = _s.Live.Docker.Latest;
        var status = _s.Media?.CurrentSession?.Status;
        IReadOnlyList<RunningApplication>? apps = null;
        bool? fullscreen = null;
        double? Sample(TriggerRule rule)
        {
            bool Match(string name) => name.Equals(rule.Match, StringComparison.OrdinalIgnoreCase);
            if (rule.Event is TriggerEvent.ContainerStarts or TriggerEvent.ContainerStops or TriggerEvent.ContainerUnhealthy)
            {
                if (docker?.EngineAvailable != true || _containers == null) return null;
                return docker.Containers.Any(c => (rule.Match.Length == 0 || Match(c.Name)) &&
                    (rule.Event == TriggerEvent.ContainerUnhealthy ? c.Health == ContainerHealth.Unhealthy : c.IsRunning)) ? 1 : 0;
            }
            return rule.Event switch
            {
                TriggerEvent.MusicStarts => status == PlaybackStatus.Playing ? 1 : 0,
                TriggerEvent.MusicPauses => status == PlaybackStatus.Paused ? 1 : 0,
                TriggerEvent.MusicStops => status is null or PlaybackStatus.Stopped ? 1 : 0,
                TriggerEvent.CpuHigh => sys?.Cpu.TotalPercent,
                TriggerEvent.MemoryHigh => sys?.Memory.Percent,
                TriggerEvent.GpuHigh => sys?.Gpu.UtilizationPercent,
                TriggerEvent.BatteryLow => _s.Power.State.Percent,
                TriggerEvent.CursorApproaches => _pointerInside ? 1 : 0,
                TriggerEvent.TimerCompletes => _s.Scheduler.Current.All.Any(a => a.Id == TimerModule.DoneId) ? 1 : 0,
                TriggerEvent.EnterFullscreen or TriggerEvent.ExitFullscreen => (fullscreen ??= _s.Fullscreen?.IsFullscreenActive() ?? false) ? 1 : 0,
                TriggerEvent.ApplicationOpens or TriggerEvent.ApplicationCloses =>
                    (apps ??= _s.RunningApps.GetApplications()).Any(a => Match(a.AppName)) ? 1 : 0,
                TriggerEvent.Schedule => rule.At.Hour == now.Hour && rule.At.Minute == now.Minute ? 1 : 0,
                TriggerEvent.Manual => manual == rule.Id ? 1 : 0,
                _ => null,
            };
        }
        if (_rules.Evaluate(rules, now, Sample) is not { } hit) return;
        var coordinator = _s.Coordinator;
        var widget = WidgetCatalog.Find(hit.Widget)!;
        switch (hit.Action)
        {
            case TriggerAction.ShowWidget:
                _s.Settings.Update(x => x with { Workspace = WorkspacePanel.ProfileEdit(x.Workspace, x.Workspace.ActiveProfileId, profile =>
                    profile with { CompactWidgets = [hit.Widget, .. profile.CompactWidgets.Where(id => id != hit.Widget).Take(7)],
                        MaxCompactIndicators = Math.Max(1, profile.MaxCompactIndicators),
                        Widgets = new(profile.Widgets) { [hit.Widget] = profile.ConfigFor(hit.Widget) with { Visibility = WidgetVisibilityRule.Always } } }) });
                break;
            case TriggerAction.HideWidget:
                _s.Settings.Update(x => x with { Workspace = WorkspacePanel.ProfileEdit(x.Workspace, x.Workspace.ActiveProfileId, profile =>
                    profile with { Widgets = new(profile.Widgets) { [hit.Widget] = profile.ConfigFor(hit.Widget) with { Visibility = WidgetVisibilityRule.Hidden } } }) });
                break;
            case TriggerAction.Expand: coordinator.ExpandWidget(hit.Widget); break;
            case TriggerAction.Collapse: coordinator.Collapse(); break;
            case TriggerAction.ChangeWorkspace:
                if (_settings.Workspace.Profiles.Any(p => !p.Hidden && p.Id == hit.Profile))
                {
                    _rules.SuppressBriefly(now, TimeSpan.FromMilliseconds(500));
                    _s.Settings.Update(x => x with { Workspace = x.Workspace with { ActiveProfileId = hit.Profile! } });
                }
                break;
            case TriggerAction.ChangeTheme:
                _s.Settings.Update(x => x with { Workspace = WorkspacePanel.ProfileEdit(x.Workspace, x.Workspace.ActiveProfileId, profile => profile with { Theme = hit.Theme }) });
                break;
            case TriggerAction.Notify:
                _s.Scheduler.Publish(new Activity { Id = "rule:" + hit.Id, SourceModuleId = "triggers", Title = Settings.Studio.Humanize(hit.Event.ToString()),
                    Category = ActivityCategory.Notification, Priority = ActivityPriority.High, Timestamp = now,
                    Persistence = PersistencePolicy.Temporary, ExpiresAt = now.AddSeconds(5) });
                break;
            case TriggerAction.PromoteForTenSeconds:
                if (_s.Scheduler.Current.All.FirstOrDefault(a => WidgetCatalog.ForActivity(a)?.Id == hit.Widget) is { } target)
                    Promote(target.Id);
                break;
            case TriggerAction.RestoreClock:
                coordinator.Collapse();
                _s.Scheduler.SelectPrimary(ClockModule.ActivityId);
                break;
        }
    }

    private void Promote(string id)
    {
        if (_s.Scheduler.IsPinned(id) && id != _promotedId) return;
        _promotion?.Cancel();
        if (_promotedId != null) _s.Scheduler.Unpin(_promotedId);
        _promotedId = id;
        _s.Scheduler.Pin(id);
        _promotion = new CancellationTokenSource();
        _ = ReleaseAsync(_promotion);
    }

    private async Task ReleaseAsync(CancellationTokenSource source)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), source.Token);
            if (!_disposed && source == _promotion && _promotedId is { } id)
            {
                _s.Scheduler.Unpin(id);
                _promotedId = null;
                _promotion = null;
            }
        }
        catch (OperationCanceledException) { }
        finally { source.Dispose(); }
    }
}
