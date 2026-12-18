using System.Text.Json.Nodes;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Widgets;
using NotchFlow.Core.Theming;
using NotchFlow.Infrastructure;
using NotchFlow.Infrastructure.Configuration;

namespace NotchFlow.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "notchflow-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task Profiles_keep_independent_graph_settings_and_overrides_after_reload()
    {
        var paths = new AppPaths(_dir);
        var profile = ProfilePresets.Duplicate(ProfilePresets.All()[0], "Metrics") with
        {
            Theme = ThemeKind.Arctic, Favorite = true, Description = "Resources",
            Triggers = [new TriggerRule { Event = TriggerEvent.MemoryHigh, Threshold = 70 }],
            Widgets = new()
            {
                ["cpu"] = new WidgetConfig { Appearance = new() { Graph = GraphStyle.Line, HistorySeconds = 55 } },
                ["memory"] = new WidgetConfig { Appearance = new() { Graph = GraphStyle.Bar } },
                ["gpu"] = new WidgetConfig { Appearance = new() { Graph = GraphStyle.Ring } },
                ["storage"] = new WidgetConfig { Appearance = new() { Graph = GraphStyle.Number } },
                ["network"] = new WidgetConfig { Appearance = new() { Graph = GraphStyle.SplitThroughput } },
            }
        };
        await using (var store = new SettingsStore(paths))
        {
            await store.LoadAsync();
            store.Update(s => s with { Workspace = s.Workspace with { Profiles = [.. s.Workspace.Profiles, profile], ActiveProfileId = profile.Id } });
            await store.FlushAsync();
        }
        await using var restarted = new SettingsStore(paths);
        var loaded = await restarted.LoadAsync();
        Assert.Equal("Metrics", loaded.Workspace.Active.Name);
        Assert.Equal(ThemeKind.Arctic, loaded.ForDisplay().Appearance.Theme);
        Assert.Equal(ThemeKind.Obsidian, loaded.Appearance.Theme);
        foreach (var (id, item) in profile.Widgets)
            Assert.Equal(item.Appearance.Graph, loaded.Workspace.Active.ConfigFor(id).Appearance.Graph);
        Assert.Equal(70, Assert.Single(loaded.Workspace.Active.Triggers).Threshold);
        restarted.Update(s => s with { Workspace = s.Workspace with { Profiles = [] } });
        Assert.Equal(ProfilePresets.DefaultId, restarted.Current.Workspace.Active.Id);
    }

    [Fact]
    public void Defaults_are_valid()
    {
        Assert.True(SettingsValidator.Validate(NotchFlowSettings.Default).IsClean);
    }

    [Fact]
    public void Out_of_range_and_malicious_values_are_repaired()
    {
        var bad = NotchFlowSettings.Default with
        {
            Appearance = new AppearanceSettings { CompactWidth = double.NaN, ExpandedHeight = 99999, AccentHex = "javascript:alert(1)", FontFamily = new string('x', 500) },
            Motion = new MotionSettings { SpeedMultiplier = -4, Stiffness = 1e9 },
            General = new GeneralSettings { SettingsHotkey = "N" },
            Modules = new() { ["../../evil"] = new ModuleSettings(), ["media"] = new ModuleSettings { Enabled = false } },
        };

        var r = SettingsValidator.Validate(bad);
        var s = r.Sanitized;
        Assert.False(r.IsClean);
        Assert.Equal(80, s.Appearance.CompactWidth);
        Assert.Equal(480, s.Appearance.ExpandedHeight);
        Assert.Equal(NotchFlowSettings.Default.Appearance.AccentHex, s.Appearance.AccentHex);
        Assert.Equal(NotchFlowSettings.Default.Appearance.FontFamily, s.Appearance.FontFamily);
        Assert.Equal(0.25, s.Motion.SpeedMultiplier);
        Assert.Equal(2000, s.Motion.Stiffness);
        Assert.Equal("Ctrl+Alt+N", s.General.SettingsHotkey);
        Assert.Equal(["media"], s.Modules.Keys);
        Assert.True(SettingsValidator.Validate(s).IsClean, "validation must be idempotent");
    }

    [Theory]
    [InlineData("Ctrl+Alt+N", true)]
    [InlineData("ctrl+shift+F12", true)]
    [InlineData("Win+Space", true)]
    [InlineData("Alt+Alt+N", false)]
    [InlineData("N", false)]
    [InlineData("Ctrl+F25", false)]
    [InlineData("Ctrl+Banana", false)]
    [InlineData("", false)]
    public void Hotkey_parsing(string text, bool valid)
    {
        Assert.Equal(valid, HotkeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void Hotkey_round_trips_in_canonical_order()
    {
        Assert.True(HotkeyGesture.TryParse("shift+ctrl+k", out var g));
        Assert.Equal("Ctrl+Shift+K", g.ToString());
    }

    [Fact]
    public async Task Store_round_trips_and_keeps_backup()
    {
        var paths = new AppPaths(_dir);
        await using (var store = new SettingsStore(paths, debounce: TimeSpan.Zero))
        {
            await store.LoadAsync();
            store.Update(s => s with { Appearance = s.Appearance with { Theme = ThemeKind.Midnight } });
            await store.FlushAsync();
            store.Update(s => s with { Cursor = s.Cursor with { IdleMode = IdleMode.FollowCursor } });
            await store.FlushAsync();
        }

        Assert.True(File.Exists(paths.SettingsBackupFile));
        await using var reloaded = new SettingsStore(paths);
        var s = await reloaded.LoadAsync();
        Assert.Equal(ThemeKind.Midnight, s.Appearance.Theme);
        Assert.Equal(IdleMode.FollowCursor, s.Cursor.IdleMode);
    }

    [Fact]
    public async Task Corrupt_file_falls_back_to_backup_then_defaults()
    {
        var paths = new AppPaths(_dir);
        paths.EnsureCreated();
        await File.WriteAllTextAsync(paths.SettingsFile, "{ not json");
        await File.WriteAllTextAsync(paths.SettingsBackupFile, """{ "schemaVersion": 1, "appearance": { "theme": "Frost" } }""");

        await using var store = new SettingsStore(paths);
        Assert.Equal(ThemeKind.Frost, (await store.LoadAsync()).Appearance.Theme);

        await File.WriteAllTextAsync(paths.SettingsBackupFile, "garbage");
        await using var store2 = new SettingsStore(paths);
        Assert.Equal(ThemeKind.Obsidian, (await store2.LoadAsync()).Appearance.Theme);
    }

    [Fact]
    public void V0_settings_are_migrated()
    {
        var parsed = SettingsStore.Deserialize("""{ "followCursor": true, "appearance": { "compactWidth": 150 } }""");
        Assert.NotNull(parsed);
        Assert.Equal(IdleMode.FollowCursor, parsed.Cursor.IdleMode);
        Assert.Equal(150, parsed.Appearance.CompactWidth);
        Assert.Equal(NotchFlowSettings.CurrentSchemaVersion, parsed.SchemaVersion);
    }

    [Fact]
    public void Migration_leaves_future_versions_alone()
    {
        var obj = JsonNode.Parse("""{ "schemaVersion": 99 }""")!.AsObject();
        Assert.Equal(99, SettingsMigrations.Migrate(obj));
    }

    [Fact]
    public async Task Oversized_import_is_rejected()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "huge.json");
        await File.WriteAllTextAsync(path, new string(' ', (int)SettingsStore.MaxImportBytes + 1));
        await using var store = new SettingsStore(new AppPaths(_dir));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(path));
    }

    [Fact]
    public async Task Export_then_import_reports_repairs()
    {
        var paths = new AppPaths(_dir);
        await using var store = new SettingsStore(paths);
        await store.LoadAsync();
        var file = Path.Combine(_dir, "export.json");
        await store.ExportAsync(file);
        var text = (await File.ReadAllTextAsync(file)).Replace("\"cornerRadius\": 19", "\"cornerRadius\": 500", StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, text);

        var issues = await store.ImportAsync(file);
        Assert.Contains(issues, i => i.Path == "Appearance.CornerRadius");
        Assert.Equal(60, store.Current.Appearance.CornerRadius);
    }

    [Theory]
    [InlineData(ThemeKind.Obsidian)]
    [InlineData(ThemeKind.Frost)]
    [InlineData(ThemeKind.Aurora)]
    [InlineData(ThemeKind.Fluent)]
    [InlineData(ThemeKind.Midnight)]
    [InlineData(ThemeKind.Arctic)]
    [InlineData(ThemeKind.Graphite)]
    [InlineData(ThemeKind.Cyber)]
    [InlineData(ThemeKind.Minimal)]
    [InlineData(ThemeKind.Chromatic)]
    public void Built_in_themes_have_readable_text(ThemeKind theme)
    {
        var t = ThemeCatalog.Resolve(new AppearanceSettings { Theme = theme }, highContrast: false);
        Assert.True(ColorToken.ContrastRatio(t.TextPrimary, t.Surface) >= 7, "primary text AAA");
        Assert.True(ColorToken.ContrastRatio(t.TextSecondary with { A = 255 }, t.Surface) >= 4.5, "secondary text AA");
    }

    [Fact]
    public void Artwork_accent_is_lifted_to_legible_contrast()
    {
        var dark = ColorToken.FromHex("#101018");
        var adjusted = ThemeCatalog.LegibleAccent(dark, ColorToken.FromHex("#000000"));
        Assert.True(ColorToken.ContrastRatio(adjusted, ColorToken.FromHex("#000000")) >= 3);
    }

    [Fact]
    public void Custom_theme_picks_readable_text()
    {
        var t = ThemeCatalog.Resolve(new AppearanceSettings { Theme = ThemeKind.Custom, BackgroundHex = "#F0F0F0" }, false);
        Assert.Equal(ColorToken.FromHex("#000000"), t.TextPrimary);
    }
}
