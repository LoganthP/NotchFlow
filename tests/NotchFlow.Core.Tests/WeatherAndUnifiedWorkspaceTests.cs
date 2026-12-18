using System.Text.Json.Nodes;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.Configuration;
using NotchFlow.Infrastructure.Weather;
using NotchFlow.Modules.Productivity;

namespace NotchFlow.Core.Tests;

public sealed class WeatherAndUnifiedWorkspaceTests
{
    private static WidgetRuntime On(bool active = false, double? metric = null) => new(true, true, active, metric);

    [Fact]
    public void Weather_never_defaults_silently_to_London_when_unconfigured()
    {
        var opts = new WeatherOptions();
        var active = WeatherModule.ResolveActiveLocations(opts);
        Assert.Empty(active);
    }

    [Fact]
    public void Weather_resolves_automatic_and_saved_locations_in_priority_order()
    {
        var detected = new WeatherLocation("auto", "Mysuru", "Karnataka", "India", 12.30, 76.64, true);
        var bgl = new WeatherLocation("bgl", "Bengaluru", "Karnataka", "India", 12.97, 77.59, false);
        var tokyo = new WeatherLocation("tyo", "Tokyo", "Tokyo", "Japan", 35.68, 139.65, false);

        var autoOpts = new WeatherOptions
        {
            UseAutomaticLocation = true,
            DetectedLocation = detected,
            SavedLocations = [bgl, tokyo],
            PrimaryLocationId = "tyo",
        };
        var resolvedAuto = WeatherModule.ResolveActiveLocations(autoOpts);
        Assert.Equal(["auto", "tyo", "bgl"], resolvedAuto.Select(l => l.Id));

        var fixedOpts = autoOpts with { UseAutomaticLocation = false };
        var resolvedFixed = WeatherModule.ResolveActiveLocations(fixedOpts);
        Assert.Equal(["tyo", "bgl"], resolvedFixed.Select(l => l.Id));
    }

    [Fact]
    public void Geocoding_parses_city_search_with_region_and_country()
    {
        const string json = """
        {
          "results": [
            {
              "id": 1262321,
              "name": "Mysuru",
              "latitude": 12.29791,
              "longitude": 76.63925,
              "admin1": "Karnataka",
              "country": "India"
            },
            {
              "id": 1277333,
              "name": "Bengaluru",
              "latitude": 12.97194,
              "longitude": 77.59369,
              "admin1": "Karnataka",
              "country": "India"
            }
          ]
        }
        """;
        var results = GeocodingService.ParseSearchResponse(json);
        Assert.Equal(2, results.Count);
        Assert.Equal("Mysuru, Karnataka, India", results[0].DisplayName);
        Assert.Equal(12.2979, results[0].Latitude, 3);
        Assert.Equal("Bengaluru, Karnataka, India", results[1].DisplayName);
    }

    [Fact]
    public void Geocoding_reverse_parses_locality_and_handles_invalid_json()
    {
        const string json = """
        {
          "city": "Mysuru",
          "principalSubdivision": "Karnataka",
          "countryName": "India"
        }
        """;
        var place = GeocodingService.ParseReverseResponse(json, 12.30, 76.64);
        Assert.NotNull(place);
        Assert.Equal("Mysuru, Karnataka, India", place!.DisplayName);
        Assert.True(place.IsAutomatic);

        Assert.Empty(GeocodingService.ParseSearchResponse("not json"));
        Assert.Null(GeocodingService.ParseReverseResponse("{}", 12.3, 76.6));
    }

    [Fact]
    public void Settings_migration_v3_to_v4_converts_legacy_weather_locations_without_losing_profiles()
    {
        var node = JsonNode.Parse("""
        {
          "schemaVersion": 3,
          "widgets": {
            "weather": {
              "locations": "Mysuru | 12.2958 | 76.6394; Tokyo | 35.6762 | 139.6503"
            }
          },
          "workspace": {
            "activeProfileId": "mine",
            "profiles": [
              { "id": "mine", "name": "Mine", "workspaceWidgets": ["clock", "weather"] }
            ]
          }
        }
        """)!.AsObject();

        var version = SettingsMigrations.Migrate(node);
        Assert.Equal(NotchFlowSettings.CurrentSchemaVersion, version);
        Assert.Equal(NotchFlowSettings.CurrentSchemaVersion, node["schemaVersion"]!.GetValue<int>());

        var weather = node["widgets"]!["weather"]!.AsObject();
        var saved = weather["savedLocations"]!.AsArray();
        Assert.Equal(2, saved.Count);
        Assert.Equal("Mysuru", saved[0]!["name"]!.GetValue<string>());
        Assert.Equal("Tokyo", saved[1]!["name"]!.GetValue<string>());
        Assert.False(weather["useAutomaticLocation"]!.GetValue<bool>());
        Assert.NotNull(weather["primaryLocationId"]);
        Assert.Equal("mine", node["workspace"]!["activeProfileId"]!.GetValue<string>());
    }

    [Fact]
    public void UnifiedWorkspace_shows_only_user_added_widgets_and_never_injects_unplaced_modules()
    {
        var profile = new WorkspaceProfile
        {
            Id = "personal",
            Name = "Personal",
            WorkspaceWidgets = [WidgetCatalog.Clock, WidgetCatalog.Weather, WidgetCatalog.Volume],
            Widgets = new Dictionary<string, WidgetConfig>
            {
                [WidgetCatalog.Volume] = new WidgetConfig { Pinned = true },
            },
        };
        // Even though Battery, Cpu, Timer, Media are all enabled, UnifiedWorkspace must NOT add them.
        var ctx = new VisibilityContext(_ => On(active: true), new HashSet<string>(), false);
        var entries = VisibilityEngine.UnifiedWorkspace(profile, ctx);

        Assert.Equal([WidgetCatalog.Volume, WidgetCatalog.Clock, WidgetCatalog.Weather], entries.Select(e => e.Descriptor.Id));
        Assert.DoesNotContain(entries, e => e.Section == WorkspaceSection.More);
    }

    [Fact]
    public void Validator_clamps_workspace_layout_custom_dimensions_and_weather_design_options()
    {
        var issues = new List<ValidationIssue>();
        var ws = WidgetSettingsValidator.Validate(new WorkspaceSettings
        {
            MaxWidth = 5000,
            Profiles =
            [
                new WorkspaceProfile
                {
                    Id = "custom",
                    Name = "Custom",
                    WorkspaceWidgets = [WidgetCatalog.Clock],
                    Layout = new WorkspaceLayoutOptions
                    {
                        WidgetSpacing = 999,
                        OuterPadding = -5,
                        InternalPadding = 2,
                    },
                    Widgets = new Dictionary<string, WidgetConfig>
                    {
                        [WidgetCatalog.Clock] = new WidgetConfig { CustomWidth = 20, CustomHeight = 999 },
                    },
                },
            ],
        }, issues);

        Assert.Equal(1800, ws.MaxWidth);
        var p = ws.Profiles.Single(x => x.Id == "custom");
        Assert.Equal(32, p.Layout.WidgetSpacing);
        Assert.Equal(4, p.Layout.OuterPadding);
        Assert.Equal(4, p.Layout.InternalPadding);
        Assert.Equal(90, p.Widgets[WidgetCatalog.Clock].CustomWidth);
        Assert.Equal(480, p.Widgets[WidgetCatalog.Clock].CustomHeight);

        var wOpts = WidgetSettingsValidator.Validate(new WidgetOptions
        {
            Clock = new ClockOptions { FaceColorHex = "not-a-color", HandColorHex = "#ABCDEF" },
            Weather = new WeatherOptions
            {
                IllustrationScale = 5.0,
                AnimationIntensity = 0.01,
                AnimationSpeed = 10.0,
                SavedLocations =
                [
                    new WeatherLocation("ok", "Mysuru", "Karnataka", "India", 12.30, 76.64),
                    new WeatherLocation("bad", "Invalid", null, null, 200, 300),
                ],
            },
            CustomPresets =
            [
                new DesignPreset("p1", "My Analog", WidgetCatalog.Clock, Clock: new ClockOptions { Style = ClockStyle.Analog }),
                new DesignPreset("bad", "", WidgetCatalog.Clock),
            ],
        }, issues);

        Assert.Null(wOpts.Clock.FaceColorHex);
        Assert.Equal("#ABCDEF", wOpts.Clock.HandColorHex);
        Assert.Equal(1.5, wOpts.Weather.IllustrationScale);
        Assert.Equal(0.2, wOpts.Weather.AnimationIntensity);
        Assert.Equal(2.0, wOpts.Weather.AnimationSpeed);
        Assert.Single(wOpts.Weather.SavedLocations);
        Assert.Equal("Mysuru", wOpts.Weather.SavedLocations[0].Name);
        Assert.Single(wOpts.CustomPresets);
    }
}
