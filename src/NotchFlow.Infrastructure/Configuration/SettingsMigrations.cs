using System.Text.Json.Nodes;
using NotchFlow.Core.Settings;

namespace NotchFlow.Infrastructure.Configuration;

/// <summary>
/// Upgrades raw settings JSON from older schema versions in place. Each step handles exactly one version bump.
/// Schema 0 = files written before versioning existed (pre-release builds).
/// </summary>
public static class SettingsMigrations
{
    private static readonly SortedDictionary<int, Action<JsonObject>> Steps = new()
    {
        [0] = MigrateV0ToV1,
        [1] = MigrateV1ToV2,
        [2] = MigrateV2ToV3,
        [3] = MigrateV3ToV4,
        [4] = MigrateV4ToV5,
    };

    /// <summary>
    /// v5 introduces the centralized liquid-glass Material system, Focus/Gaming HUD settings, and Waveform timeline.
    /// Existing users strictly retain their onboarding completion state, themes, workspaces, and customizations.
    /// </summary>
    private static void MigrateV4ToV5(JsonObject root)
    {
        // Never reset onboarding for an existing user upgrading from v4.
        if (root["onboardingCompleted"] is null)
        {
            root["onboardingCompleted"] = true;
        }
        var appearance = (root["appearance"] ??= new JsonObject()).AsObject();
        if (appearance["material"] is null)
        {
            var theme = appearance["theme"]?.ToString();
            var preset = theme switch
            {
                "Frost" => "Frosted",
                "Aurora" => "Aurora",
                "Arctic" => "Ceramic",
                "Chromatic" => "Chromatic",
                _ => "PrismGlass",
            };
            appearance["material"] = new JsonObject
            {
                ["preset"] = preset,
                ["quality"] = "HighQuality",
            };
        }
    }

    /// <summary>
    /// v4 migrates legacy manual weather coordinate strings ("Name | lat | lon") into structured savedLocations
    /// and initializes unified workspace layout defaults while preserving existing profiles and widgets.
    /// </summary>
    private static void MigrateV3ToV4(JsonObject root)
    {
        var widgets = (root["widgets"] ??= new JsonObject()).AsObject();
        var weather = (widgets["weather"] ??= new JsonObject()).AsObject();
        var legacyLocations = weather["locations"]?.ToString();
        var saved = weather["savedLocations"] as JsonArray ?? new JsonArray();

        if (!string.IsNullOrWhiteSpace(legacyLocations) && saved.Count == 0)
        {
            string? firstId = null;
            foreach (var raw in legacyLocations.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(8))
            {
                var parts = raw.Split('|', StringSplitOptions.TrimEntries);
                if (parts.Length == 3
                    && parts[0].Length > 0
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat)
                    && lat is >= -90 and <= 90
                    && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lon)
                    && lon is >= -180 and <= 180)
                {
                    var id = "loc-" + (saved.Count + 1);
                    firstId ??= id;
                    saved.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["name"] = parts[0],
                        ["latitude"] = lat,
                        ["longitude"] = lon,
                        ["isAutomatic"] = false,
                    });
                }
            }

            if (saved.Count > 0)
            {
                weather["savedLocations"] = saved;
                weather["primaryLocationId"] ??= firstId;
                weather["useAutomaticLocation"] ??= false;
                weather["autoLocationDecided"] ??= true;
            }
        }
    }

    private static void MigrateV2ToV3(JsonObject root)
    {
        var widgets = (root["widgets"] ??= new JsonObject()).AsObject();
        var clock = (widgets["clock"] ??= new JsonObject()).AsObject();
        if (root["modules"]?["clock"]?["values"] is JsonObject legacy)
        {
            foreach (var key in new[] { "use24Hour", "showSeconds" })
            {
                if (bool.TryParse(legacy[key]?.ToString(), out var value)) clock[key] = value;
            }
            if (legacy["timeZones"]?.ToString() is { Length: > 0 } zones && clock["timeZones"] is not JsonArray { Count: > 0 })
                clock["timeZones"] = System.Text.Json.JsonSerializer.SerializeToNode(zones.Split(',', StringSplitOptions.TrimEntries));
        }
        if (bool.TryParse(root["modules"]?["media"]?["values"]?["showArtwork"]?.ToString(), out var art) && !art)
            (widgets["media"] ??= new JsonObject())["showArtwork"] = false;
    }

    public static int Migrate(JsonObject root)
    {
        var version = root["schemaVersion"]?.GetValue<int>() ?? 0;
        if (version > NotchFlowSettings.CurrentSchemaVersion)
        {
            // Written by a newer build: keep known fields, let the validator repair the rest.
            return version;
        }

        while (version < NotchFlowSettings.CurrentSchemaVersion && Steps.TryGetValue(version, out var step))
        {
            step(root);
            version++;
            root["schemaVersion"] = version;
        }
        return version;
    }

    /// <summary>
    /// v2 adds workspace profiles, widget options and first-run onboarding. Anyone upgrading already has a working
    /// setup, so onboarding is marked complete; the new sections take their defaults.
    /// </summary>
    /// <summary>
    /// v2 adds the workspace, widgets and onboarding. Existing users skip onboarding and keep their exact corner
    /// radii (the new notch styles start on "Custom", which uses those radii).
    /// </summary>
    private static void MigrateV1ToV2(JsonObject root)
    {
        root["onboardingCompleted"] = true;
        if (root["appearance"] is JsonObject appearance)
        {
            appearance["compactShape"] ??= "Custom";
            appearance["expandedShape"] ??= "Custom";
        }
    }

    /// <summary>v0 stored "followCursor": true at the root; v1 uses cursor.idleMode.</summary>
    private static void MigrateV0ToV1(JsonObject root)
    {
        if (root["followCursor"] is JsonValue follow && follow.TryGetValue<bool>(out var enabled))
        {
            var cursor = root["cursor"] as JsonObject ?? [];
            if (enabled && cursor["idleMode"] is null)
            {
                cursor["idleMode"] = nameof(IdleMode.FollowCursor);
            }
            root["cursor"] = cursor;
            root.Remove("followCursor");
        }
    }
}
