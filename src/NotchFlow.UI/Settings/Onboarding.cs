using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NotchFlow.Core.Settings;
using NotchFlow.Core.State;
using NotchFlow.Infrastructure.Configuration;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Settings;

/// <summary>
/// Optional first-run guide: theme, profile, widgets, position, idle behaviour, motion and startup. Every choice
/// applies live (the island and the preview update). Skipping keeps the defaults. Existing users never see it
/// automatically (the v2 settings migration marks it complete); it can be replayed from Preferences.
/// </summary>
public static class Onboarding
{
    public static async Task ShowAsync(AppServices s, UiPalette p, XamlRoot root, SettingsViewModel vm)
    {
        var step = 0;
        var store = new OnboardingStore(s.Paths);
        var welcome = store.State == SetupState.InProgress;
        var skipped = false;
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 300 };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Welcome to NotchFlow",
            Content = host,
            PrimaryButtonText = "Next",
            SecondaryButtonText = "Back",
            CloseButtonText = "Skip Setup",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = p.IsLight ? ElementTheme.Light : ElementTheme.Dark,
        };
        void U(Func<NotchFlowSettings, NotchFlowSettings> f) => s.Settings.Update(f);
        NotchFlowSettings S() => s.Settings.Current;

        UIElement Demonstration()
        {
            var preview = new IslandPreview(s);
            preview.Apply(S(), s.SystemPreferences.IsHighContrast, StudioMotion.Reduced);
            preview.ShowState(IslandState.Active);
            UIElement Demo(string name, PreviewScenario sample) => Ui.Pill(name, p, () =>
            {
                preview.Simulate(sample);
                preview.ShowState(IslandState.Expanded);
            });
            return Ui.Column(Ui.S2, preview, Studio.Bento(100,
                (Demo("Music", PreviewScenario.Music), 1), (Demo("Weather", PreviewScenario.Weather), 1),
                (Demo("Clock", PreviewScenario.Clock), 1), (Demo("CPU", PreviewScenario.HighCpu), 1),
                (Demo("Docker", PreviewScenario.Docker), 1),
                (Ui.Pill("Workspace", p, () => preview.ShowState(IslandState.Workspace)), 1)));
        }

        UIElement Widgets()
        {
            var choices = Ui.Column(Ui.S2, Ui.Text("Pick your widgets", 19, p.Text, FontWeights.SemiBold),
                Ui.Caption("Choose which widgets appear in your unified expanded bar. Weather detects your city automatically or lets you search any city.", p));
            foreach (var d in WidgetCatalog.All)
            {
                var box = new CheckBox { Content = d.Name, IsChecked = S().Workspace.Active.WorkspaceWidgets.Contains(d.Id) };
                box.Click += (_, _) => U(x =>
                {
                    var modules = new Dictionary<string, ModuleSettings>(x.Modules);
                    if (box.IsChecked == true)
                        modules[d.ModuleId] = (modules.GetValueOrDefault(d.ModuleId) ?? new ModuleSettings()) with { Enabled = true };
                    var profile = x.Workspace.Active;
                    var layout = profile.WorkspaceWidgets.Where(id => id != d.Id).ToList();
                    if (box.IsChecked == true) layout.Add(d.Id);
                    return x with { Modules = modules, Workspace = x.Workspace with
                    {
                        Profiles = [.. x.Workspace.Profiles.Select(q => q.Id == profile.Id ? q with { WorkspaceWidgets = layout } : q)],
                    } };
                });
                choices.Children.Add(box);
            }
            return choices;
        }

        Func<UIElement>[] steps = null!;
        steps =
        [
            () => Ui.Column(Ui.S3,
                Ui.Row(10, Ui.Icon("\uE7F4", 24, p.Accent), Ui.Text("NotchFlow", 24, p.Text, FontWeights.SemiBold)),
                Ui.Caption("A fluid liquid-glass companion floating above your desktop. Watch it morph between clock, music, weather, developer metrics, and your personalized workspace below.", p),
                Demonstration()),
            () => Ui.Column(Ui.S3,
                Ui.Text("Choose your glass material", 20, p.Text, FontWeights.SemiBold),
                Ui.Text("Pick an optical surface style — from spectral Prism Glass and clear Crystal to diffused Frosted, Smoked Glass, Obsidian, or bright Ceramic.", 13, p.TextSecondary, wrap: true, maxLines: 4),
                Demonstration(),
                Ui.Caption("Glass material", p),
                Studio.Flow(126, 46, MaterialCatalog.Gallery.Where(m => m.Kind != MaterialPresetKind.Custom).Select(m =>
                {
                    var active = S().Appearance.Material.Preset == m.Kind;
                    return (UIElement)Ui.Pill(m.Name, p, () =>
                    {
                        U(x => x with { Appearance = x.Appearance with { Material = MaterialCatalog.Preset(m.Kind, x.Appearance.AccentHex) } });
                        Render();
                    }, primary: active);
                })),
                Ui.Caption("Accent theme", p),
                Studio.Flow(64, 64, ThemeCatalog.Gallery.Where(t => t.Kind != ThemeKind.Custom).Take(8).Select(t =>
                {
                    var tk = ThemeCatalog.Preview(t.Kind);
                    var b = new Button
                    {
                        Width = 52, Height = 52, CornerRadius = new CornerRadius(14),
                        Background = UiPalette.B(tk.Surface),
                        BorderBrush = S().Appearance.Theme == t.Kind ? p.Text : UiPalette.B(tk.Accent),
                        BorderThickness = new Thickness(S().Appearance.Theme == t.Kind ? 3 : 1),
                        Content = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = UiPalette.B(tk.Accent) },
                    };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, t.Name);
                    ToolTipService.SetToolTip(b, t.Name);
                    b.Click += (_, _) => { U(x => x with { Appearance = x.Appearance with { Theme = t.Kind } }); Render(); };
                    return (UIElement)b;
                }))),
            () => Ui.Column(Ui.S3,
                Ui.Text("What do you use your PC for?", 18, p.Text, FontWeights.SemiBold),
                Ui.Caption("This picks a workspace profile: which widgets show in the compact island and the workspace.", p),
                Studio.Flow(180, 96, ProfilePresets.All().Select(pr => (UIElement)Studio.PresetCard(p,
                    Ui.Icon(pr.Glyph, 18, p.Accent), pr.Name,
                    string.Join(", ", pr.WorkspaceWidgets.Select(id => WidgetCatalog.Find(id)?.Name).OfType<string>().Take(4)),
                    S().Workspace.ActiveProfileId == pr.Id,
                    () => { U(x => x with { Workspace = x.Workspace with { ActiveProfileId = pr.Id } }); Render(); }, 170)))),
            Widgets,
            () => Ui.Column(Ui.S3,
                Ui.Text("Where and how should it sit?", 18, p.Text, FontWeights.SemiBold),
                Studio.Setting(p, "Display", null, Studio.Choice(Studio.EnumOptions<MonitorSelection>().Where(o => o.Item1 != MonitorSelection.Specific).ToList(), S().Position.Monitor,
                    v => U(x => x with { Position = x.Position with { Monitor = v } }), 200)),
                Studio.Setting(p, "Top margin", null, Studio.Stepper(0, 120, S().Position.TopMargin, 2,
                    v => U(x => x with { Position = x.Position with { TopMargin = v } }))),
                Studio.Setting(p, "When idle", "Fixed notch stays put; edge reveal hides until you approach the top.", Studio.Choice(Studio.EnumOptions<IdleMode>(), S().Cursor.IdleMode,
                    v => U(x => x with { Cursor = x.Cursor with { IdleMode = v } }), 200)),
                Studio.Setting(p, "Animation", null, Studio.Choice(Studio.EnumOptions<MotionPresetKind>(), S().Motion.Preset,
                    v => U(x => x with { Motion = x.Motion with { Preset = v } }), 200)),
                Studio.Setting(p, "Start with Windows", null, Studio.Toggle(S().General.LaunchAtSignIn, v => vm.LaunchAtSignIn = v))),
            () => Ui.Column(Ui.S3,
                Ui.Text("Try the island", 20, p.Text, FontWeights.SemiBold),
                Ui.Caption("Hover to reveal the active item. Click to open details and click again to collapse.", p),
                Ui.Caption($"Open Workspace with {S().General.WorkspaceHotkey}. Choose Widget Studio in settings to change a card.", p),
                Ui.Caption($"Settings  {S().General.SettingsHotkey}     Hide or show  {S().General.ToggleHotkey}", p),
                Ui.Caption("Right-click the island for settings or Exit. Closing settings leaves the island running.", p),
                Demonstration()),
            () => Ui.Column(Ui.S3, Ui.Text("You're set", 20, p.Text, FontWeights.SemiBold),
                Ui.Caption("You can revisit this guide in Preferences.", p), Demonstration()),
        ];

        void Render()
        {
            host.Content = new ScrollViewer { Content = steps[step](), MaxHeight = Math.Clamp(root.Size.Height - 240, 160, 510) };
            dialog.Title = step == 0 ? "Welcome to NotchFlow" : $"Set up NotchFlow   ·   {step} / {steps.Length - 1}";
            dialog.SecondaryButtonText = step == 0 ? string.Empty : "Back";
            dialog.PrimaryButtonText = step == 0 ? "Get Started" : step == steps.Length - 1 ? "Finish Setup" : "Next";
        }

        dialog.PrimaryButtonClick += (_, e) =>
        {
            if (step < steps.Length - 1)
            {
                e.Cancel = true;
                step++;
                Render();
            }
        };
        dialog.SecondaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            step = Math.Max(0, step - 1);
            Render();
        };

        dialog.CloseButtonClick += (_, _) => skipped = true;
        Render();
#if DEBUG
        if (VisualCheck.Folder is { Length: > 0 }) _ = VisualCheck.CaptureAsync(host, "Welcome");
#endif
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary && !skipped) return;
        if (welcome) store.Finish(!skipped);
        // Finished or skipped: either way it won't open by itself again.
        U(x => x with { OnboardingCompleted = true });
    }
}
