using System.Text.Json.Nodes;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.Configuration;

namespace NotchFlow.Core.Tests;

public sealed class MaterialAndGlassTests
{
    [Theory]
    [InlineData(MaterialPresetKind.PrismGlass)]
    [InlineData(MaterialPresetKind.Crystal)]
    [InlineData(MaterialPresetKind.Frosted)]
    [InlineData(MaterialPresetKind.Obsidian)]
    [InlineData(MaterialPresetKind.SmokedGlass)]
    [InlineData(MaterialPresetKind.Aurora)]
    [InlineData(MaterialPresetKind.Ceramic)]
    [InlineData(MaterialPresetKind.Chromatic)]
    [InlineData(MaterialPresetKind.Custom)]
    public void All_material_presets_resolve_with_legible_text_contrast(MaterialPresetKind preset)
    {
        var appearance = new AppearanceSettings { Material = MaterialCatalog.Preset(preset, "#EC4899") };
        var baseTokens = ThemeCatalog.Resolve(appearance, highContrast: false);
        var resolved = MaterialCatalog.Resolve(appearance, baseTokens, ColorToken.FromHex("#F472B6"), highContrast: false, safeMode: false);
        var adapted = MaterialCatalog.AdaptTokens(baseTokens, resolved);

        Assert.Equal(preset, resolved.Preset);
        Assert.InRange(resolved.SurfaceAlpha, 0.22, 1.0);
        // Verify contrast of primary text against base surface tint
        Assert.True(ColorToken.ContrastRatio(adapted.TextPrimary, resolved.BaseTint) >= 4.5);
    }

    [Fact]
    public void Performance_safe_mode_and_high_contrast_use_opaque_fallback()
    {
        var baseTokens = ThemeCatalog.Preview(ThemeKind.Obsidian);
        var perfApp = new AppearanceSettings
        {
            Material = MaterialCatalog.Preset(MaterialPresetKind.Crystal) with { Quality = VisualQualityMode.Performance },
        };
        var perfMat = MaterialCatalog.Resolve(perfApp, baseTokens, null, highContrast: false, safeMode: false);
        Assert.True(perfMat.IsOpaqueFallback);
        Assert.False(perfMat.UseAcrylicFrost);
        Assert.Equal(0, perfMat.PrismDispersionAlpha);

        var safeMat = MaterialCatalog.Resolve(new AppearanceSettings(), baseTokens, null, highContrast: false, safeMode: true);
        Assert.True(safeMat.IsOpaqueFallback);

        var hcMat = MaterialCatalog.Resolve(new AppearanceSettings(), baseTokens, null, highContrast: true, safeMode: false);
        Assert.True(hcMat.IsOpaqueFallback);
        Assert.Equal(1.0, hcMat.SurfaceAlpha);
    }

    [Fact]
    public void Migration_v4_to_v5_preserves_onboarding_and_existing_settings()
    {
        var node = JsonNode.Parse("""
        {
          "schemaVersion": 4,
          "onboardingCompleted": true,
          "appearance": {
            "theme": "Aurora",
            "compactWidth": 180
          },
          "workspace": {
            "activeProfileId": "developer"
          }
        }
        """)!.AsObject();

        var version = SettingsMigrations.Migrate(node);
        Assert.Equal(NotchFlowSettings.CurrentSchemaVersion, version);
        Assert.True(node["onboardingCompleted"]!.GetValue<bool>());
        Assert.Equal("Aurora", node["appearance"]!["material"]!["preset"]!.GetValue<string>());
        Assert.Equal(180, node["appearance"]!["compactWidth"]!.GetValue<int>());
        Assert.Equal("developer", node["workspace"]!["activeProfileId"]!.GetValue<string>());
    }

    [Fact]
    public void Validator_clamps_material_properties_saved_materials_and_notch_shapes()
    {
        var input = NotchFlowSettings.Default with
        {
            Appearance = new AppearanceSettings
            {
                CompactShape = NotchShape.TopAttachedNotch,
                ExpandedShape = NotchShape.GlassStrip,
                Material = new MaterialSettings
                {
                    Preset = MaterialPresetKind.Custom,
                    Transparency = 0.99,
                    FrostIntensity = -1.0,
                    ColorSaturation = 9.0,
                    OpticalDistortion = 2.5,
                    SurfaceTintHex = "invalid",
                },
                SavedMaterials =
                [
                    new SavedMaterialPreset("m1", "My Prism", MaterialCatalog.Preset(MaterialPresetKind.PrismGlass)),
                    new SavedMaterialPreset("", "Bad", MaterialCatalog.Preset(MaterialPresetKind.Custom)),
                ],
                FocusGaming = new FocusGamingSettings { Enabled = true, AllowOverBorderlessFullscreen = true },
            },
        };

        var result = SettingsValidator.Validate(input);
        var a = result.Sanitized.Appearance;
        Assert.Equal(NotchShape.TopAttachedNotch, a.CompactShape);
        Assert.Equal(NotchShape.GlassStrip, a.ExpandedShape);
        Assert.Equal(0.82, a.Material.Transparency);
        Assert.Equal(0.0, a.Material.FrostIntensity);
        Assert.Equal(1.6, a.Material.ColorSaturation);
        Assert.Equal(1.0, a.Material.OpticalDistortion);
        Assert.Equal("#0C101C", a.Material.SurfaceTintHex);
        Assert.Single(a.SavedMaterials);
        Assert.Equal("My Prism", a.SavedMaterials[0].Name);
        Assert.True(a.FocusGaming.Enabled);
        Assert.Equal(ProgressStyle.Wave, result.Sanitized.Widgets.Media.Progress);
    }
}
