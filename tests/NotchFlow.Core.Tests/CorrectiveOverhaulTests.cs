using NotchFlow.Core.Activities;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Core.Widgets;

namespace NotchFlow.Core.Tests;

public class CorrectiveOverhaulTests
{
    [Fact]
    public void Coordinator_defers_incoming_activity_while_interacting_and_reconciles_on_end()
    {
        var settings = NotchFlowSettings.Default;
        var coordinator = new IslandCoordinator(new IslandStateMachine(), settings, a => a());
        var now = DateTimeOffset.UtcNow;

        var vol = new Activity { Id = "volume", SourceModuleId = "volume", Category = ActivityCategory.Volume, Priority = ActivityPriority.High, Title = "Volume 50%", Timestamp = now };
        var initial = new ActivitySnapshot(vol, [], [vol]);
        coordinator.OnSchedulerChanged(initial);
        coordinator.Clicked();
        coordinator.InteractionStarted();
        Assert.Equal(IslandState.Interacting, coordinator.State);

        var media = new Activity { Id = "media:now-playing", SourceModuleId = "media", Category = ActivityCategory.Media, Priority = ActivityPriority.Normal, Title = "YouTube Short", Timestamp = now.AddSeconds(1) };
        var incomingMedia = new ActivitySnapshot(media, [], [media]);
        coordinator.OnSchedulerChanged(incomingMedia);

        // Must NOT yank controls mid-interaction.
        Assert.Equal(IslandState.Interacting, coordinator.State);
        Assert.Equal("volume", coordinator.Layout.Primary?.Id);

        coordinator.InteractionEnded();
        Assert.Equal(IslandState.Expanded, coordinator.State);
        Assert.Equal("media:now-playing", coordinator.Layout.Primary?.Id);
    }

    [Fact]
    public void Coordinator_tracks_nested_interaction_depth()
    {
        var coordinator = new IslandCoordinator(new IslandStateMachine(), NotchFlowSettings.Default, a => a());
        coordinator.Clicked();
        coordinator.InteractionStarted();
        coordinator.InteractionStarted();
        coordinator.InteractionEnded();
        Assert.Equal(IslandState.Interacting, coordinator.State);
        coordinator.InteractionEnded();
        Assert.Equal(IslandState.Expanded, coordinator.State);
    }

    [Fact]
    public void Visibility_diagnose_reports_exact_suppression_reasons()
    {
        var profile = ProfilePresets.All()[0] with
        {
            CompactWidgets = [WidgetCatalog.Clock, WidgetCatalog.Weather, WidgetCatalog.Battery, WidgetCatalog.Cpu],
            MaxCompactIndicators = 2,
            WorkspaceWidgets = [WidgetCatalog.Clock, WidgetCatalog.Cpu],
            Widgets = new Dictionary<string, WidgetConfig>(StringComparer.Ordinal)
            {
                [WidgetCatalog.Cpu] = new() { Visibility = WidgetVisibilityRule.AboveThreshold, Threshold = 80 },
            },
        };

        var ctx = new VisibilityContext(
            id => id switch
            {
                WidgetCatalog.Clock => new WidgetRuntime(true, true, false, null),
                WidgetCatalog.Weather => new WidgetRuntime(false, false, false, null),
                WidgetCatalog.Battery => new WidgetRuntime(true, true, false, null),
                WidgetCatalog.Cpu => new WidgetRuntime(true, true, false, 40),
                WidgetCatalog.Brightness => new WidgetRuntime(true, false, false, null, "External monitor unsupported"),
                _ => new WidgetRuntime(true, true, false, null),
            },
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            Fullscreen: false);

        var (clockOk, clockMsg) = VisibilityEngine.Diagnose(WidgetCatalog.Find(WidgetCatalog.Clock)!, profile, ctx, WidgetPresentation.Compact);
        Assert.True(clockOk);
        Assert.Equal("Visible", clockMsg);

        var (weatherOk, weatherMsg) = VisibilityEngine.Diagnose(WidgetCatalog.Find(WidgetCatalog.Weather)!, profile, ctx, WidgetPresentation.Compact);
        Assert.False(weatherOk);
        Assert.Equal("Module disabled", weatherMsg);

        var (batOk, batMsg) = VisibilityEngine.Diagnose(WidgetCatalog.Find(WidgetCatalog.Battery)!, profile, ctx, WidgetPresentation.Compact);
        Assert.False(batOk);
        Assert.Equal("Over indicator limit", batMsg);

        var (cpuOk, cpuMsg) = VisibilityEngine.Diagnose(WidgetCatalog.Find(WidgetCatalog.Cpu)!, profile, ctx, WidgetPresentation.Workspace);
        Assert.False(cpuOk);
        Assert.Contains("80%", cpuMsg);

        var (brOk, brMsg) = VisibilityEngine.Diagnose(WidgetCatalog.Find(WidgetCatalog.Brightness)!, profile, ctx, WidgetPresentation.Workspace);
        Assert.False(brOk);
        Assert.Equal("External monitor unsupported", brMsg);
    }

    [Fact]
    public void Trigger_engine_suppress_briefly_prevents_recursive_cascade_and_records_log()
    {
        var engine = new TriggerEngine();
        var rule = new TriggerRule { Event = TriggerEvent.CpuHigh, Action = TriggerAction.ChangeWorkspace, Threshold = 80, Cooldown = 10 };
        var t0 = DateTimeOffset.UnixEpoch.AddSeconds(100);

        Assert.Null(engine.Evaluate([rule], t0, _ => 50));
        var hit = engine.Evaluate([rule], t0.AddSeconds(1), _ => 95);
        Assert.NotNull(hit);
        Assert.Contains(engine.RecentLog, line => line.Contains("Fired"));

        engine.SuppressBriefly(t0.AddSeconds(2), TimeSpan.FromSeconds(5));
        Assert.Null(engine.Evaluate([rule], t0.AddSeconds(3), _ => 99));
    }

    [Fact]
    public void Media_session_info_exposes_video_kind_safely()
    {
        var video = new MediaSessionInfo(
            "brave#1", "Brave", "Brave", "YouTube Short", "Creator", null,
            PlaybackStatus.Playing, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30),
            true, false, false, true, DateTimeOffset.UtcNow, Kind: MediaPlaybackKind.Video);
        Assert.True(video.IsVideo);
        Assert.Equal(MediaPlaybackKind.Video, video.Kind);
    }
}
