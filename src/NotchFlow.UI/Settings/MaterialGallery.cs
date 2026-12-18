using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Theming;
using NotchFlow.UI.Controls;
using NotchFlow.UI.Visuals;
using Windows.Foundation;
using Windows.UI;

namespace NotchFlow.UI.Settings;

/// <summary>
/// Interactive Glass Material Gallery &amp; Optical Customizer, plus Focus / Gaming HUD configuration.
/// Every preset card renders a genuine <see cref="GlassOpticalLayer"/> and <see cref="GlassMaterialRenderer"/>
/// capsule floating above a colorful refractive backdrop so users can inspect translucency, frost diffusion,
/// edge illumination, and spectral dispersion before applying.
/// </summary>
public sealed partial class MaterialGallery : UserControl
{
    private readonly AppServices _s;
    private readonly UiPalette _p;
    private readonly StackPanel _root = new() { Spacing = Ui.S4 };
    private string? _editingSavedId;
    private string _customName = "";

    public MaterialGallery(AppServices s, UiPalette p)
    {
        _s = s;
        _p = p;
        Content = _root;
        Build();
    }

    private NotchFlowSettings S => _s.Settings.Current;

    private void UpdateAppearance(Func<AppearanceSettings, AppearanceSettings> edit)
    {
        _s.Settings.Update(s => s with { Appearance = edit(s.Appearance) });
        Build();
    }

    private void UpdateMaterial(Func<MaterialSettings, MaterialSettings> edit)
    {
        _s.Settings.Update(s => s with { Appearance = s.Appearance with { Material = edit(s.Appearance.Material) } });
    }

    public void Build()
    {
        _root.Children.Clear();
        var a = S.Appearance;
        var m = a.Material;

        // ---- 1. Visual Quality Mode ------------------------------------------------------------------------
        var qualityModes = Studio.Segmented(_p, "Visual quality mode",
            [
                (VisualQualityMode.Performance, "Performance"),
                (VisualQualityMode.Balanced, "Balanced"),
                (VisualQualityMode.HighQuality, "High quality"),
                (VisualQualityMode.Custom, "Custom"),
            ],
            m.Quality,
            q => UpdateAppearance(ap => ap with { Material = ap.Material with { Quality = q } }));

        var qualityCaption = m.Quality switch
        {
            VisualQualityMode.Performance => "Opaque surface fallback; suspends decorative waveforms and multi-layer optical shaders for minimum GPU/CPU load.",
            VisualQualityMode.Balanced => "Translucent glass and top specular rim at smooth 60 FPS without prism dispersion layers.",
            VisualQualityMode.HighQuality => "Full liquid-glass optical stack: frost veil, diagonal reflection sheen, inner fresnel, and subtle spectral edge dispersion.",
            _ => "Uses your exact custom optical slider intensities below.",
        };

        _root.Children.Add(Studio.Card(_p, "Rendering quality", Ui.Column(Ui.S2,
            qualityModes,
            Ui.Caption(qualityCaption, _p)), "\uE945"));

        // ---- 2. Saved Custom Materials ---------------------------------------------------------------------
        if (a.SavedMaterials.Count > 0)
        {
            var savedCards = new List<(UIElement, int)>();
            foreach (var sm in a.SavedMaterials)
            {
                var item = sm;
                var preview = BuildMaterialSwatch(a with { Material = item.Material });
                var actions = Ui.Grid2(
                    Ui.Pill("Apply", _p, () => UpdateAppearance(ap => ap with { Material = item.Material with { Preset = MaterialPresetKind.Custom } }), primary: _editingSavedId == item.Id),
                    Ui.Row(2,
                        Ui.IconButton("\uE70F", $"Edit {item.Name}", _p, () =>
                        {
                            _editingSavedId = item.Id;
                            _customName = item.Name;
                            UpdateAppearance(ap => ap with { Material = item.Material with { Preset = MaterialPresetKind.Custom } });
                        }, 28, 12),
                        Ui.IconButton("\uE8C8", $"Duplicate {item.Name}", _p, () =>
                        {
                            var copy = item with { Id = "mat-" + Guid.NewGuid().ToString("N")[..8], Name = item.Name + " copy" };
                            UpdateAppearance(ap => ap with { SavedMaterials = [copy, .. ap.SavedMaterials] });
                        }, 28, 12),
                        Ui.IconButton("\uE74D", $"Delete {item.Name}", _p, () =>
                        {
                            if (_editingSavedId == item.Id) _editingSavedId = null;
                            UpdateAppearance(ap => ap with { SavedMaterials = [.. ap.SavedMaterials.Where(x => x.Id != item.Id)] });
                        }, 28, 12)));

                var card = new Border
                {
                    Padding = new Thickness(10),
                    CornerRadius = new CornerRadius(14),
                    Background = _p.Surface,
                    BorderBrush = _editingSavedId == item.Id ? _p.Accent : _p.Stroke,
                    BorderThickness = new Thickness(_editingSavedId == item.Id ? 2 : 1),
                    Child = Ui.Column(Ui.S2, preview, Ui.Text(item.Name, 13, _p.Text, FontWeights.SemiBold), actions),
                };
                Studio.Hover(card, _p);
                savedCards.Add((card, 1));
            }

            _root.Children.Add(Ui.Column(Ui.S2,
                Ui.Text("Saved custom materials", 16, _p.Text, FontWeights.SemiBold),
                Studio.Bento(204, [.. savedCards])));
        }

        // ---- 3. 9 Built-in Material Presets Gallery --------------------------------------------------------
        var presetCards = new List<(UIElement, int)>();
        foreach (var (kind, name, tagline) in MaterialCatalog.Gallery)
        {
            var picked = kind;
            var presetMat = kind == MaterialPresetKind.Custom ? m with { Preset = MaterialPresetKind.Custom } : MaterialCatalog.Preset(kind, a.AccentHex);
            var swatch = BuildMaterialSwatch(a with { Material = presetMat });
            var selected = m.Preset == kind;

            var card = Studio.PresetCard(_p, swatch, name, tagline, selected, () =>
            {
                _editingSavedId = null;
                UpdateAppearance(ap => ap with
                {
                    Material = picked == MaterialPresetKind.Custom
                        ? ap.Material with { Preset = MaterialPresetKind.Custom }
                        : MaterialCatalog.Preset(picked, ap.AccentHex) with { Quality = ap.Material.Quality },
                });
            }, width: 210);
            card.Width = double.NaN;
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            presetCards.Add((card, 1));
        }

        _root.Children.Add(Ui.Column(Ui.S2,
            Ui.Text("Glass material presets", 16, _p.Text, FontWeights.SemiBold),
            Ui.Caption("Select a material surface for the floating island and expanded workspace. Optical edge refraction is simulated cleanly on the GPU without invasive screen capture.", _p),
            Studio.BalancedGrid(195, [3, 2, 1], spanLastWhenOrphan: true, [.. presetCards.Select(x => x.Item1)])));

        // ---- 4. Fine-Grained Optical Properties Editor + Save Preset ---------------------------------------
        _root.Children.Add(BuildOpticalCustomizer(a, m));

        // ---- 5. Minimal Focus & Gaming HUD Mode ------------------------------------------------------------
        _root.Children.Add(BuildFocusGamingCard(a.FocusGaming));
    }

    private Border BuildOpticalCustomizer(AppearanceSettings a, MaterialSettings m)
    {
        var activeTemplate = m.Preset == MaterialPresetKind.Custom ? m : MaterialCatalog.Preset(m.Preset, a.AccentHex) with { Quality = m.Quality };

        void Tune(Func<MaterialSettings, MaterialSettings> f)
        {
            var seeded = _s.Settings.Current.Appearance.Material;
            if (seeded.Preset != MaterialPresetKind.Custom)
            {
                seeded = MaterialCatalog.Preset(seeded.Preset, _s.Settings.Current.Appearance.AccentHex) with
                {
                    Preset = MaterialPresetKind.Custom,
                    Quality = VisualQualityMode.Custom,
                };
            }
            UpdateMaterial(_ => f(seeded) with { Preset = MaterialPresetKind.Custom });
        }

        var nameBox = new TextBox
        {
            Text = _customName,
            PlaceholderText = "Material name (e.g. Rosé Prism)",
            Width = 220,
        };
        AutomationProperties.SetName(nameBox, "Custom material name");
        nameBox.TextChanged += (_, _) => _customName = nameBox.Text;

        var saveBtn = Ui.Pill(_editingSavedId is null ? "Save material preset" : "Update saved material", _p, () =>
        {
            var curMat = _s.Settings.Current.Appearance.Material;
            if (curMat.Preset != MaterialPresetKind.Custom)
            {
                curMat = MaterialCatalog.Preset(curMat.Preset, _s.Settings.Current.Appearance.AccentHex) with { Preset = MaterialPresetKind.Custom };
            }
            var label = string.IsNullOrWhiteSpace(_customName) ? "Custom glass" : _customName.Trim();
            var id = _editingSavedId ?? ("mat-" + Guid.NewGuid().ToString("N")[..8]);
            var entry = new SavedMaterialPreset(id, label, curMat);
            UpdateAppearance(ap =>
            {
                var list = ap.SavedMaterials.ToList();
                var idx = list.FindIndex(x => x.Id == id);
                if (idx >= 0) list[idx] = entry;
                else list.Insert(0, entry);
                return ap with { Material = curMat, SavedMaterials = list };
            });
            _editingSavedId = null;
            _customName = "";
        }, primary: true, glyph: "\uE74E");

        var sliders = Ui.Column(Ui.S3,
            Ui.Column(Ui.S1,
                Ui.Label("Surface tint", _p),
                Studio.Swatches(_p, activeTemplate.SurfaceTintHex, ["#0C101C", "#0B1628", "#221024", "#121E1A", "#08090E", "#F3F6FC"],
                    v => Tune(x => x with { SurfaceTintHex = v ?? "#0C101C" }), allowDefault: false)),
            Studio.Setting(_p, "Transparency", "Higher values let more of the underlying desktop shine through.",
                Studio.Range(0.0, 0.78, activeTemplate.Transparency, 0.02, v => Tune(x => x with { Transparency = v }), 180)),
            Studio.Setting(_p, "Frost diffusion", "Softens surface luminance for crisp text readability.",
                Studio.Range(0.0, 1.0, activeTemplate.FrostIntensity, 0.05, v => Tune(x => x with { FrostIntensity = v }), 180)),
            Studio.Setting(_p, "Backdrop blur response", null,
                Studio.Range(0.0, 1.0, activeTemplate.BackgroundBlur, 0.05, v => Tune(x => x with { BackgroundBlur = v }), 180)),
            Studio.Setting(_p, "Colour saturation", null,
                Studio.Range(0.5, 1.6, activeTemplate.ColorSaturation, 0.05, v => Tune(x => x with { ColorSaturation = v }), 180)),
            Studio.Setting(_p, "Edge illumination", "Top and perimeter specular light.",
                Studio.Range(0.0, 1.0, activeTemplate.EdgeIllumination, 0.05, v => Tune(x => x with { EdgeIllumination = v }), 180)),
            Studio.Setting(_p, "Inner fresnel highlight", null,
                Studio.Range(0.0, 1.0, activeTemplate.InnerHighlight, 0.05, v => Tune(x => x with { InnerHighlight = v }), 180)),
            Studio.Setting(_p, "Diagonal glass reflection", null,
                Studio.Range(0.0, 1.0, activeTemplate.ReflectionIntensity, 0.05, v => Tune(x => x with { ReflectionIntensity = v }), 180)),
            Studio.Setting(_p, "Simulated optical edge dispersion", "Subtle prism light bending along curved glass edges.",
                Studio.Range(0.0, 1.0, activeTemplate.OpticalDistortion, 0.05, v => Tune(x => x with { OpticalDistortion = v }), 180)),
            Studio.Setting(_p, "Ambient shadow", null,
                Studio.Range(0.0, 1.0, activeTemplate.OuterShadow, 0.05, v => Tune(x => x with { OuterShadow = v }), 180)),
            Ui.Row(Ui.S2, nameBox, saveBtn));

        var expander = new Expander
        {
            Header = Ui.Text("Customize optical properties & save material", 13.5, _p.Text, FontWeights.SemiBold),
            Content = sliders,
            IsExpanded = m.Preset == MaterialPresetKind.Custom || _editingSavedId is not null,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };

        return Studio.Card(_p, null, expander);
    }

    private Border BuildFocusGamingCard(FocusGamingSettings fg)
    {
        void Set(Func<FocusGamingSettings, FocusGamingSettings> f) =>
            _s.Settings.Update(s => s with { Appearance = s.Appearance with { FocusGaming = f(s.Appearance.FocusGaming) } });

        var body = Ui.Column(Ui.S3,
            Studio.Setting(_p, "Enable Focus / Gaming HUD", "Replaces the idle island with a minimal single-line telemetry bar and disables decorative animations.",
                Studio.Toggle(fg.Enabled, v => Set(x => x with { Enabled = v }))),
            Studio.Setting(_p, "Keep visible over borderless fullscreen", "Displays over compatible borderless/windowed-fullscreen apps. Never injects into games or bypasses exclusive fullscreen.",
                Studio.Toggle(fg.AllowOverBorderlessFullscreen, v => Set(x => x with { AllowOverBorderlessFullscreen = v }))),
            Studio.Wrap(14, 6,
                MetricCheck("CPU", fg.ShowCpu, v => Set(x => x with { ShowCpu = v })),
                MetricCheck("GPU", fg.ShowGpu, v => Set(x => x with { ShowGpu = v })),
                MetricCheck("RAM", fg.ShowMemory, v => Set(x => x with { ShowMemory = v })),
                MetricCheck("Network", fg.ShowNetwork, v => Set(x => x with { ShowNetwork = v })),
                MetricCheck("Clock", fg.ShowClock, v => Set(x => x with { ShowClock = v }))));

        return Studio.Card(_p, "Focus & Gaming HUD", body, "\uE7FC");
    }

    private static CheckBox MetricCheck(string label, bool isChecked, Action<bool> changed)
    {
        var cb = new CheckBox { Content = label, IsChecked = isChecked, MinWidth = 0 };
        cb.Click += (_, _) => changed(cb.IsChecked == true);
        return cb;
    }

    /// <summary>Live production-rendered glass swatch over a colorful prism-ribbon backdrop.</summary>
    private static Grid BuildMaterialSwatch(AppearanceSettings sampleAppearance)
    {
        var baseTokens = ThemeCatalog.Resolve(sampleAppearance, highContrast: false);
        var resolved = MaterialCatalog.Resolve(sampleAppearance, baseTokens, ColorToken.FromHex("#F472B6"), highContrast: false, safeMode: false);
        var adapted = MaterialCatalog.AdaptTokens(baseTokens, resolved);
        var tp = new UiPalette(adapted);

        // Iridescent flowing ribbon backdrop so glass translucency and frost are immediately visible
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        if (resolved.IsLightSurface)
        {
            bg.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(255, 0xC7, 0xD2, 0xFE) });
            bg.GradientStops.Add(new GradientStop { Offset = 0.5, Color = Color.FromArgb(255, 0xFB, 0xCF, 0xE8) });
            bg.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(255, 0xBA, 0xE6, 0xFD) });
        }
        else
        {
            bg.GradientStops.Add(new GradientStop { Offset = 0.0, Color = Color.FromArgb(255, 0x1E, 0x1B, 0x4B) });
            bg.GradientStops.Add(new GradientStop { Offset = 0.45, Color = Color.FromArgb(255, 0x4C, 0x1D, 0x95) });
            bg.GradientStops.Add(new GradientStop { Offset = 0.78, Color = Color.FromArgb(255, 0x0F, 0x76, 0x6E) });
            bg.GradientStops.Add(new GradientStop { Offset = 1.0, Color = Color.FromArgb(255, 0x11, 0x18, 0x27) });
        }

        var stage = new Grid { Height = 108, CornerRadius = new CornerRadius(11), Background = bg };

        // Decorative glowing color ribbon behind the glass pill to demonstrate translucency
        var ribbon = new Ellipse
        {
            Width = 110,
            Height = 42,
            Fill = new SolidColorBrush(Color.FromArgb(140, 0xF4, 0x72, 0xB6)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-20, -14, 0, 0),
        };
        stage.Children.Add(ribbon);

        var optical = new GlassOpticalLayer();
        optical.Apply(resolved, GlassMaterialRenderer.ToColor(resolved.BaseTint.WithAlpha(resolved.SurfaceAlpha)));
        optical.UpdateCornerRadius(new CornerRadius(16), topAttached: false);

        var pillContent = Ui.Row(6,
            new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(5), Background = tp.Accent },
            Ui.Column(0,
                Ui.Text("Lightfall", 10.5, tp.Text, FontWeights.SemiBold),
                Ui.Text("0:31 · Glass", 9, tp.TextSecondary)));
        pillContent.VerticalAlignment = VerticalAlignment.Center;
        pillContent.Margin = new Thickness(10, 0, 10, 0);

        var glassPill = new Grid
        {
            Width = 148,
            Height = 44,
            CornerRadius = new CornerRadius(16),
            Background = GlassMaterialRenderer.CreateSurfaceBrush(resolved),
            BorderBrush = GlassMaterialRenderer.CreatePerimeterStroke(resolved),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { optical, pillContent },
        };
        stage.Children.Add(glassPill);
        return stage;
    }
}
