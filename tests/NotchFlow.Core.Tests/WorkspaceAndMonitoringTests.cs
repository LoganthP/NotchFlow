using Microsoft.Extensions.Time.Testing;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Processes;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.Configuration;
using NotchFlow.Infrastructure.DevTools;
using NotchFlow.Infrastructure.Docker;
using NotchFlow.Modules.Media;

namespace NotchFlow.Core.Tests;

public class WidgetRegistryTests
{
    private static WidgetRuntime On(bool active = false, double? metric = null) => new(true, true, active, metric);

    [Fact]
    public void Every_builtin_module_has_a_widget_and_every_widget_is_reachable_somewhere()
    {
        var modules = NotchFlow.Modules.BuiltInModules.Create().Select(m => m.Manifest.Id).ToHashSet();
        foreach (var id in modules)
        {
            Assert.Contains(WidgetCatalog.All, w => w.ModuleId == id);
        }
        Assert.All(WidgetCatalog.All, w => Assert.Contains(w.ModuleId, modules));
        Assert.All(WidgetCatalog.All, w => Assert.True(w.Supports(WidgetPresentation.Workspace) || w.Supports(WidgetPresentation.Compact)));
    }

    [Fact]
    public void Enabled_modules_outside_the_layout_still_appear_under_More()
    {
        var profile = new WorkspaceProfile { Id = "p", Name = "P", WorkspaceWidgets = [WidgetCatalog.Clock] };
        var ctx = new VisibilityContext(id => id is WidgetCatalog.Clock or WidgetCatalog.Timer ? On() : new WidgetRuntime(false, true, false, null), new HashSet<string>(), false);
        var entries = VisibilityEngine.Workspace(profile, ctx);
        Assert.Equal([WidgetCatalog.Clock, WidgetCatalog.Timer], entries.Select(e => e.Descriptor.Id));
        Assert.Equal(WorkspaceSection.More, entries[1].Section);
    }

    [Fact]
    public void Unavailable_widgets_stay_visible_with_their_reason()
    {
        var profile = new WorkspaceProfile { Id = "p", Name = "P", WorkspaceWidgets = [WidgetCatalog.Battery] };
        var ctx = new VisibilityContext(id => new WidgetRuntime(id == WidgetCatalog.Battery, false, false, null, "No battery"), new HashSet<string>(), false);
        var entry = Assert.Single(VisibilityEngine.Workspace(profile, ctx));
        Assert.Equal("No battery", entry.Runtime.UnavailableReason);
    }

    [Fact]
    public void Compact_respects_order_cap_rules_and_skips_the_primary()
    {
        var profile = new WorkspaceProfile
        {
            Id = "p", Name = "P", MaxCompactIndicators = 2,
            CompactWidgets = [WidgetCatalog.Media, WidgetCatalog.Cpu, WidgetCatalog.Timer, WidgetCatalog.Battery],
            Widgets = new() { [WidgetCatalog.Timer] = new WidgetConfig { Visibility = WidgetVisibilityRule.WhenActive } },
        };
        var ctx = new VisibilityContext(_ => On(), new HashSet<string>(), false, PrimaryWidgetId: WidgetCatalog.Media);
        Assert.Equal([WidgetCatalog.Cpu, WidgetCatalog.Battery], VisibilityEngine.Compact(profile, ctx).Select(e => e.Descriptor.Id));
    }

    [Theory]
    [InlineData(WidgetVisibilityRule.AboveThreshold, 50.0, false)]
    [InlineData(WidgetVisibilityRule.AboveThreshold, 95.0, true)]
    [InlineData(WidgetVisibilityRule.Hidden, 95.0, false)]
    [InlineData(WidgetVisibilityRule.Always, 0.0, true)]
    public void Visibility_rules(WidgetVisibilityRule rule, double metric, bool expected)
    {
        var cfg = new WidgetConfig { Visibility = rule, Threshold = 80 };
        Assert.Equal(expected, VisibilityEngine.IsVisible(cfg, On(metric: metric), new VisibilityContext(_ => On(), new HashSet<string>(), false)));
    }

    [Fact]
    public void App_running_rule_and_fullscreen_hiding()
    {
        var running = new HashSet<string> { "vscode" };
        var cfg = new WidgetConfig { Visibility = WidgetVisibilityRule.WhenAppRunning, AppName = "vscode", HideInFullscreen = true };
        Assert.True(VisibilityEngine.IsVisible(cfg, On(), new VisibilityContext(_ => On(), running, false)));
        Assert.False(VisibilityEngine.IsVisible(cfg, On(), new VisibilityContext(_ => On(), running, true)));
    }

    [Fact]
    public void Search_and_category_filter_the_workspace()
    {
        var profile = ProfilePresets.All().Single(p => p.Id == "developer");
        var ctx = new VisibilityContext(_ => On(), new HashSet<string>(), false);
        Assert.All(VisibilityEngine.Workspace(profile, ctx, category: WidgetCategory.System), e => Assert.Equal(WidgetCategory.System, e.Descriptor.Category));
        Assert.Contains(VisibilityEngine.Workspace(profile, ctx, search: "dock"), e => e.Descriptor.Id == WidgetCatalog.Docker);
    }

    [Fact]
    public void Profiles_validate_unknown_widgets_and_keep_presets()
    {
        var bad = new WorkspaceSettings
        {
            ActiveProfileId = "ghost",
            Profiles = [new WorkspaceProfile { Id = "mine", Name = "Mine", CompactWidgets = ["cpu", "nope", "cpu", "brightness"], WorkspaceWidgets = ["nope"] }],
        };
        var issues = new List<ValidationIssue>();
        var ok = WidgetSettingsValidator.Validate(bad, issues);
        var mine = ok.Profiles.Single(p => p.Id == "mine");
        Assert.Equal(["cpu"], mine.CompactWidgets); // unknown dropped, duplicate removed, brightness has no compact form
        Assert.Contains(ok.Profiles, p => p.Id == ProfilePresets.DefaultId);
        Assert.Equal(ProfilePresets.DefaultId, ok.ActiveProfileId);
        Assert.NotEmpty(issues);
    }

    [Fact]
    public void Widget_config_is_clamped_and_unsupported_layout_reset()
    {
        var issues = new List<ValidationIssue>();
        var cfg = WidgetSettingsValidator.ValidateWidget(WidgetCatalog.Find(WidgetCatalog.Clock)!,
            new WidgetConfig { Layout = WidgetLayoutStyle.Graph, Appearance = new WidgetAppearance { CornerRadius = 999, AccentHex = "red", FontSize = 2 } }, issues);
        Assert.Equal(WidgetLayoutStyle.None, cfg.Layout);
        Assert.Equal(40, cfg.Appearance.CornerRadius);
        Assert.Null(cfg.Appearance.AccentHex);
        Assert.Equal(9, cfg.Appearance.FontSize);
    }

    [Fact]
    public void Dev_server_entries_are_validated()
    {
        var issues = new List<ValidationIssue>();
        var o = WidgetSettingsValidator.Validate(new WidgetOptions
        {
            DevServers = new DevServerOptions
            {
                Servers =
                [
                    new DevServer { Name = "web", Port = 5173, HealthPath = "/health" },
                    new DevServer { Name = "bad", Port = 70000 },
                    new DevServer { Name = "evil", Port = 80, Host = "a b;rm" },
                    new DevServer { Name = "traversal", Port = 8080, HealthPath = "/../x" },
                ],
            },
            Docker = new DockerOptions { Endpoint = "http://evil.example" },
        }, issues);
        Assert.Equal(["web", "traversal"], o.DevServers.Servers.Select(s => s.Name));
        Assert.Null(o.DevServers.Servers[1].HealthPath);
        Assert.Equal(new DockerOptions().Endpoint, o.Docker.Endpoint);
    }

    [Fact]
    public void Schema_v1_files_migrate_and_skip_onboarding()
    {
        var parsed = SettingsStore.Deserialize("""{ "schemaVersion": 1, "appearance": { "theme": "Midnight" } }""");
        Assert.NotNull(parsed);
        Assert.True(parsed.OnboardingCompleted);
        Assert.Equal(ThemeKind.Midnight, parsed.Appearance.Theme);
        Assert.False(NotchFlowSettings.Default.OnboardingCompleted);
    }

    [Fact]
    public void Duplicating_a_preset_creates_an_editable_copy()
    {
        var dev = ProfilePresets.All().Single(p => p.Id == "developer");
        var copy = ProfilePresets.Duplicate(dev, "My dev");
        Assert.False(copy.BuiltIn);
        Assert.NotEqual(dev.Id, copy.Id);
        copy.CompactWidgets.Add(WidgetCatalog.Clock);
        Assert.DoesNotContain(WidgetCatalog.Clock, dev.CompactWidgets);
    }
}

public class MonitoringCoreTests
{
    [Fact]
    public void Ring_buffer_is_bounded_and_ordered()
    {
        var r = new RingBuffer<int>(3);
        for (var i = 1; i <= 5; i++) r.Add(i);
        Assert.Equal([3, 4, 5], r.ToArray());
    }

    [Fact]
    public void Series_drops_invalid_numbers_to_gaps()
    {
        var s = new MetricSeries(4);
        s.Add(DateTimeOffset.UnixEpoch, double.NaN);
        s.Add(DateTimeOffset.UnixEpoch, 5);
        Assert.Null(s.Snapshot()[0].Value);
        Assert.Equal(5, s.Latest);
    }

    [Fact]
    public void Percent_charts_never_rescale_and_throughput_has_a_floor()
    {
        Assert.Equal(100, ChartScale.MaxFor(ScaleKind.Percent, [3.0, 4.0]));
        Assert.Equal(100_000, ChartScale.MaxFor(ScaleKind.Throughput, [10.0, 20.0]));   // tiny noise stays tiny
        Assert.Equal(5_000_000, ChartScale.MaxFor(ScaleKind.Throughput, [3_200_000.0]));
        Assert.Equal(0.5, ChartScale.Normalize(50, 100));
    }

    [Fact]
    public void Formatting()
    {
        Assert.Equal("1.5 GB", MetricFormat.Bytes(1.5 * 1024 * 1024 * 1024).Replace(',', '.'));
        Assert.EndsWith("Mbps", MetricFormat.Rate(1_250_000, ThroughputUnit.BitsPerSecond));
        Assert.Equal("—", MetricFormat.Percent(null));
        Assert.Equal(MetricLevel.Critical, MetricFormat.Level(95, 75, 90));
    }

    [Fact]
    public void Threshold_needs_sustain_uses_hysteresis_and_cooldown()
    {
        var t0 = DateTimeOffset.UnixEpoch;
        var tr = new ThresholdTracker(90, 8, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5));
        Assert.Equal(ThresholdEvent.None, tr.Update(95, t0));
        Assert.Equal(ThresholdEvent.None, tr.Update(95, t0.AddSeconds(5)));
        Assert.Equal(ThresholdEvent.Entered, tr.Update(95, t0.AddSeconds(10)));
        Assert.Equal(ThresholdEvent.None, tr.Update(85, t0.AddSeconds(11)));      // inside hysteresis band
        Assert.Equal(ThresholdEvent.Exited, tr.Update(80, t0.AddSeconds(12)));
        Assert.Equal(ThresholdEvent.None, tr.Update(99, t0.AddSeconds(30)));      // cooldown
        Assert.Equal(ThresholdEvent.None, tr.Update(99, t0.AddSeconds(60)));
        Assert.Equal(ThresholdEvent.Entered, tr.Update(99, t0.AddMinutes(6)));
    }

    [Fact]
    public void Polling_source_only_runs_with_demand_and_backs_off_on_failure()
    {
        var time = new FakeTimeProvider();
        var calls = 0;
        var fail = true;
        using var src = new PollingSource<string>("t", _ => { calls++; return fail ? throw new IOException("down") : Task.FromResult("ok"); },
            d => d == SamplingDemand.Visible ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(5), time);

        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, calls); // no demand, no work

        var token = src.Request(SamplingDemand.Visible);
        Assert.Equal(1, calls);
        Assert.Equal(SourceHealth.Unavailable, src.Health);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, calls); // backed off (2 s)
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, calls);

        fail = false;
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal("ok", src.Latest);
        Assert.Equal(SourceHealth.Ok, src.Health);

        token.Dispose();
        var before = calls;
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(before, calls);
    }

    [Fact]
    public void App_grouping_computes_cpu_from_deltas_and_survives_pid_reuse()
    {
        var g = new AppGrouper();
        var t0 = DateTimeOffset.UnixEpoch;
        var start = new DateTime(2026, 1, 1);
        ProcessSample P(int pid, string name, double cpuSeconds, DateTime? started = null) =>
            new(pid, name, null, TimeSpan.FromSeconds(cpuSeconds), 100_000_000, 0, started ?? start, pid == 1);

        var first = g.Update([P(1, "Code", 10), P(2, "Code", 5), P(3, "node", 1)], t0, 4, normalizeToAllCores: true);
        Assert.All(first.Groups, x => Assert.Equal(0, x.CpuPercent)); // first sight: unknown, not guessed

        var second = g.Update([P(1, "Code", 12), P(2, "Code", 6), P(3, "node", 1, start.AddMinutes(1))], t0.AddSeconds(1), 4, normalizeToAllCores: true);
        var code = second.Groups.Single(x => x.Id == "vscode");
        Assert.Equal(2, code.ProcessCount);
        Assert.Equal(75, code.CpuPercent, 3); // (2 + 1) s over 1 s × 4 cores
        Assert.Equal(0, second.Groups.Single(x => x.Id == "node").CpuPercent); // pid reused by a new process
    }

    [Fact]
    public void App_catalog_matches_executables_case_insensitively()
    {
        Assert.Equal("claude", AppCatalog.Match("Claude.exe")?.Id);
        Assert.Equal("docker", AppCatalog.Match("com.docker.backend")?.Id);
        Assert.Null(AppCatalog.Match("notepad"));
    }

    [Fact]
    public void Media_position_is_extrapolated_only_while_playing()
    {
        var now = DateTimeOffset.UnixEpoch.AddMinutes(1);
        var s = new MediaSessionInfo("s", "a", "App", "T", null, null, PlaybackStatus.Playing, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(200),
            true, true, true, true, now.AddSeconds(-10));
        Assert.Equal(TimeSpan.FromSeconds(40), s.EstimatedPosition(now));
        Assert.Equal(TimeSpan.FromSeconds(30), (s with { Status = PlaybackStatus.Paused }).EstimatedPosition(now));
        Assert.Null((s with { Position = null }).EstimatedPosition(now));
        Assert.Equal(TimeSpan.FromSeconds(200), s.EstimatedPosition(now.AddHours(1)));
    }

    [Fact]
    public void Artwork_classifier_learns_placeholders_but_not_shared_album_covers()
    {
        var c = new ArtworkClassifier();
        // Album: same cover for three tracks, never replaced → always track art.
        Assert.Equal(ArtworkVerdict.Track, c.Classify("spotify", "t1", "album"));
        Assert.Equal(ArtworkVerdict.PossiblyStale, c.Classify("spotify", "t2", "album"));
        Assert.NotEqual(ArtworkVerdict.AppIcon, c.Classify("spotify", "t3", "album"));

        // Browser: shows its icon first, then the real cover, for each track.
        c.Classify("chrome", "a", "icon"); c.Classify("chrome", "a", "coverA");
        c.Classify("chrome", "b", "icon"); c.Classify("chrome", "b", "coverB");
        Assert.Equal(ArtworkVerdict.AppIcon, c.Classify("chrome", "c", "icon"));
        Assert.Equal(ArtworkVerdict.Track, c.Classify("chrome", "c", "coverC"));
    }
}

public class IntegrationParsingTests
{
    [Fact]
    public void Git_porcelain_v2_is_parsed()
    {
        const string output = "# branch.oid abc\n# branch.head main\n# branch.upstream origin/main\n# branch.ab +2 -1\n" +
            "1 M. N... 100644 100644 100644 a b src/a.cs\n1 .M N... 100644 100644 100644 a b src/b.cs\n" +
            "2 RM N... 100644 100644 100644 a b R100 new.cs\told.cs\nu UU N... 1 1 1 1 a b c conflict.cs\n? notes.txt\n";
        var s = GitStatusReader.Parse("C:/repo", "repo", output);
        Assert.Equal("main", s.Branch);
        Assert.Equal((2, 1), (s.Ahead, s.Behind));
        Assert.Equal(2, s.Staged);
        Assert.Equal(2, s.Modified);
        Assert.Equal(1, s.Conflicts);
        Assert.Equal(1, s.Untracked);
        Assert.Equal(6, s.Uncommitted);
    }

    [Fact]
    public async Task Git_reader_rejects_non_repositories_without_running_git()
    {
        var s = await GitStatusReader.ReadOneAsync(Path.GetTempPath(), CancellationToken.None);
        Assert.False(s.Available);
    }

    [Theory]
    [InlineData("Up 2 hours (healthy)", ContainerHealth.Healthy)]
    [InlineData("Up 5 seconds (health: starting)", ContainerHealth.Starting)]
    [InlineData("Up 3 minutes (unhealthy)", ContainerHealth.Unhealthy)]
    [InlineData("Exited (0) 2 days ago", ContainerHealth.None)]
    public void Docker_health_is_read_from_status(string status, ContainerHealth expected) =>
        Assert.Equal(expected, DockerClient.ParseHealth(status));

    [Fact]
    public async Task Docker_client_reads_engine_through_a_handler_and_computes_cpu_like_docker_stats()
    {
        var handler = new FakeDocker();
        using var client = new DockerClient("tcp://localhost:2375", handler);
        var report = await client.GetReportAsync(includeStats: true, CancellationToken.None);
        Assert.True(report.EngineAvailable);
        Assert.Equal(2, report.Containers.Count);
        Assert.Equal(1, report.Running);
        var web = report.Containers.Single(c => c.Name == "web");
        Assert.Equal(8080, web.Ports.Single().PublicPort);
        Assert.Equal(ContainerHealth.Unhealthy, web.Health);
        Assert.Equal(40, web.Stats!.CpuPercent!.Value, 3);       // (400-200)/(2000-1000) × 2 cpus × 100
        Assert.Equal(90UL, web.Stats.MemoryUsedBytes);          // usage − inactive_file
        Assert.Null(report.Containers.Single(c => c.Name == "db").Stats);
    }

    [Fact]
    public async Task Docker_unavailable_raises_so_the_poller_backs_off()
    {
        using var client = new DockerClient("tcp://localhost:2375", new FakeDocker { Down = true });
        await Assert.ThrowsAsync<DockerUnavailableException>(() => client.GetReportAsync(false, CancellationToken.None));
    }

    [Fact]
    public async Task Container_ids_are_validated_before_actions()
    {
        using var client = new DockerClient("tcp://localhost:2375", new FakeDocker());
        await Assert.ThrowsAsync<ArgumentException>(() => client.PerformAsync("../../images/prune", ContainerAction.Stop, CancellationToken.None));
    }

    [Fact]
    public void Docker_unhealthy_notifications_respect_cooldown()
    {
        var report = new DockerReport(true, "27", "Docker Desktop",
            [new ContainerInfo("a", "web", "nginx", "running", "Up (unhealthy)", ContainerHealth.Unhealthy, DateTimeOffset.UnixEpoch, [], null)], null);
        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        var last = new Dictionary<string, DateTimeOffset>();
        Assert.Single(NotchFlow.Modules.Monitoring.DockerModule.NewlyUnhealthy(report, new HashSet<string>(), last, now, TimeSpan.FromMinutes(15)));
        Assert.Empty(NotchFlow.Modules.Monitoring.DockerModule.NewlyUnhealthy(report, new HashSet<string> { "a" }, last, now, TimeSpan.FromMinutes(15)));
        last["a"] = now.AddMinutes(-5);
        Assert.Empty(NotchFlow.Modules.Monitoring.DockerModule.NewlyUnhealthy(report, new HashSet<string>(), last, now, TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public async Task Dev_server_probe_reports_up_and_down()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        using var probe = new DevServerProbe();
        var up = await probe.CheckOneAsync(new DevServer { Name = "api", Port = port }, CancellationToken.None);
        listener.Stop();
        var down = await probe.CheckOneAsync(new DevServer { Name = "api", Port = port }, CancellationToken.None);
        Assert.Equal(ServiceState.Up, up.State);
        Assert.Equal(ServiceState.Down, down.State);
    }

    private sealed class FakeDocker : HttpMessageHandler
    {
        public bool Down { get; init; }
        private int _statsCalls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
            {
                throw new HttpRequestException("connection refused");
            }
            var path = request.RequestUri!.PathAndQuery;
            string body = path switch
            {
                "/info" => """{"ServerVersion":"27.1","OperatingSystem":"Docker Desktop"}""",
                "/containers/json?all=true" => """
                    [{"Id":"aaaaaaaaaaaaaaaa","Names":["/web"],"Image":"nginx","State":"running","Status":"Up 3 minutes (unhealthy)","Created":1700000000,
                      "Ports":[{"IP":"0.0.0.0","PrivatePort":80,"PublicPort":8080,"Type":"tcp"},{"IP":"::","PrivatePort":80,"PublicPort":8080,"Type":"tcp"}]},
                     {"Id":"bbbbbbbbbbbbbbbb","Names":["/db"],"Image":"postgres","State":"exited","Status":"Exited (0) 1 hour ago","Created":1700000000,"Ports":[]}]
                    """,
                _ when path.StartsWith("/containers/aaaaaaaaaaaaaaaa/stats", StringComparison.Ordinal) => Interlocked.Increment(ref _statsCalls) > 0 ? """
                    {"cpu_stats":{"cpu_usage":{"total_usage":400},"system_cpu_usage":2000,"online_cpus":2},
                     "precpu_stats":{"cpu_usage":{"total_usage":200},"system_cpu_usage":1000},
                     "memory_stats":{"usage":100,"limit":1000,"stats":{"inactive_file":10}},
                     "networks":{"eth0":{"rx_bytes":5,"tx_bytes":6}},"blkio_stats":{"io_service_bytes_recursive":[{"op":"read","value":7}]}}
                    """ : "",
                _ => "{}",
            };
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }
}

public class WorkspaceStateTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);

    private (IslandCoordinator C, ActivityScheduler S) Create(NotchFlowSettings? settings = null)
    {
        var s = new ActivityScheduler(_time);
        var c = new IslandCoordinator(new IslandStateMachine(), settings ?? NotchFlowSettings.Default, a => a(), _time);
        s.Changed += (_, snap) => c.OnSchedulerChanged(snap);
        return (c, s);
    }

    [Fact]
    public void Workspace_opens_from_idle_and_is_not_interrupted_by_activities()
    {
        var (c, s) = Create();
        c.OpenWorkspace();
        Assert.Equal(IslandState.Workspace, c.State);
        s.Publish(new Activity { Id = "v", SourceModuleId = "volume", Category = ActivityCategory.Volume, Title = "40%", Persistence = PersistencePolicy.Temporary, ExpiresAt = _time.GetUtcNow().AddSeconds(2) });
        c.Clicked();
        c.PointerExited();
        Assert.Equal(IslandState.Workspace, c.State);
        c.CloseWorkspace();
        Assert.NotEqual(IslandState.Workspace, c.State);
    }

    [Fact]
    public void Workspace_size_adapts_to_content_within_limits()
    {
        var (c, _) = Create();
        c.OpenWorkspace();
        c.RequestContentSize(null, new SizeDHelper(500, 300).Value);
        Assert.Equal(500, c.Layout.Size.Width);
        c.RequestContentSize(null, new SizeDHelper(5000, 5000).Value);
        Assert.Equal(NotchFlowSettings.Default.Workspace.MaxWidth, c.Layout.Size.Width);
        Assert.Equal(NotchFlowSettings.Default.Workspace.MaxHeight, c.Layout.Size.Height);
    }

    [Fact]
    public void Clicking_an_indicator_expands_that_widget()
    {
        var (c, s) = Create();
        s.Publish(new Activity { Id = "m", SourceModuleId = "media", Category = ActivityCategory.Media, Title = "Song" });
        c.ExpandWidget(WidgetCatalog.Cpu);
        Assert.Equal(IslandState.Expanded, c.State);
        Assert.Equal(WidgetCatalog.Cpu, c.Layout.FocusedWidgetId);
        c.Clicked();
        Assert.Null(c.Layout.FocusedWidgetId);
    }

    [Fact]
    public void Do_not_disturb_blocks_non_critical_expansion()
    {
        var settings = NotchFlowSettings.Default with { Workspace = new WorkspaceSettings { DoNotDisturb = true } };
        var (c, s) = Create(settings);
        s.Publish(new Activity { Id = "m", SourceModuleId = "media", Category = ActivityCategory.Media, Title = "Song" });
        Assert.NotEqual(IslandState.Active, c.State);
        s.Publish(new Activity { Id = "x", SourceModuleId = "system", Category = ActivityCategory.System, Title = "!", Priority = ActivityPriority.Critical });
        Assert.Equal(IslandState.Active, c.State);
    }

    [Fact]
    public void Compact_width_grows_with_indicators()
    {
        var (c, _) = Create();
        var before = c.Layout.Size.Width;
        c.SetCompactExtraWidth(120);
        Assert.Equal(before + 120, c.Layout.Size.Width);
        c.SetCompactExtraWidth(5000);
        Assert.Equal(before + IslandCoordinator.MaxCompactExtraWidth, c.Layout.Size.Width);
    }

    private readonly record struct SizeDHelper(double W, double H)
    {
        public Geometry.SizeD Value => new(W, H);
    }
}

public sealed class ProfileSwitcherTests
{
    private static WorkspaceSettings W(bool auto, params ProfileSwitchRule[] rules) => new() { AutoSwitch = auto, SwitchRules = [.. rules] };

    [Fact]
    public void Disabled_never_matches()
    {
        var w = W(false, new ProfileSwitchRule { ProfileId = "developer", WhenAppRunning = "Code" });
        Assert.Null(ProfileSwitcher.Match(w, new HashSet<string> { "Code" }, new TimeOnly(10, 0)));
    }

    [Fact]
    public void First_matching_rule_wins_and_unknown_profiles_are_skipped()
    {
        var w = W(true,
            new ProfileSwitchRule { ProfileId = "nope", WhenAppRunning = "Code" },
            new ProfileSwitchRule { ProfileId = "developer", WhenAppRunning = "Code" },
            new ProfileSwitchRule { ProfileId = "music", WhenAppRunning = "Spotify" });
        var apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "code", "spotify" };
        Assert.Equal("developer", ProfileSwitcher.Match(w, apps, new TimeOnly(9, 0))?.ProfileId);
    }

    [Fact]
    public void Time_windows_wrap_midnight_and_empty_rules_are_ignored()
    {
        var w = W(true,
            new ProfileSwitchRule { ProfileId = "minimal" },
            new ProfileSwitchRule { ProfileId = "music", From = new TimeOnly(22, 0), To = new TimeOnly(6, 0) });
        var none = new HashSet<string>();
        Assert.Equal("music", ProfileSwitcher.Match(w, none, new TimeOnly(23, 30))?.ProfileId);
        Assert.Equal("music", ProfileSwitcher.Match(w, none, new TimeOnly(1, 0))?.ProfileId);
        Assert.Null(ProfileSwitcher.Match(w, none, new TimeOnly(12, 0)));
    }
}
