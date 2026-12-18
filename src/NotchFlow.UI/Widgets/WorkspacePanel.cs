using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Widgets;

/// <summary>Builds <see cref="WidgetRuntime"/> from module states, live activities and the latest metrics.</summary>
public static class WidgetRuntimes
{
    public static VisibilityContext Context(AppServices s, bool fullscreen, string? primaryWidgetId)
    {
        var states = s.Modules.States.ToDictionary(x => x.Manifest.Id, StringComparer.Ordinal);
        var activities = s.Scheduler.Current.All;
        var running = new HashSet<string>(s.RunningApps.GetApplications().Select(a => a.AppName), StringComparer.OrdinalIgnoreCase);
        var sys = s.Live.System.Latest;

        WidgetRuntime Runtime(string id)
        {
            if (WidgetCatalog.Find(id) is not { } d || !states.TryGetValue(d.ModuleId, out var st))
            {
                return new WidgetRuntime(false, false, false, null);
            }
            var enabled = st.Status is not ModuleStatus.Stopped;
            var available = st.Status is ModuleStatus.Running or ModuleStatus.Starting;
            var reason = st.Status switch
            {
                ModuleStatus.Faulted => "Stopped after an error: " + (st.Error ?? "see Troubleshooting"),
                ModuleStatus.Unavailable or ModuleStatus.Incompatible => st.Error ?? "Not supported on this PC",
                _ => null,
            };
            var hasActivity = d.ActivityCategory is { } cat && activities.Any(a => a.Category == cat && a.SourceModuleId == d.ModuleId);
            double? metric = id switch
            {
                WidgetCatalog.Cpu => sys?.Cpu.TotalPercent,
                WidgetCatalog.Memory => sys?.Memory.Percent,
                WidgetCatalog.Gpu => sys?.Gpu.UtilizationPercent,
                _ => null,
            };
            return new WidgetRuntime(enabled, available, hasActivity, metric, reason);
        }

        return new VisibilityContext(Runtime, running, fullscreen, primaryWidgetId);
    }
}

/// <summary>
/// Unified expanded workspace container. Displays ONLY the widgets explicitly added by the user to the
/// active workspace inside one continuous, adaptive canvas (no category tabs, no dashboard clutter).
/// Shared identically between the floating island and the Settings Studio preview.
/// </summary>
public sealed partial class WorkspacePanel : UserControl
{
    private readonly WidgetContext _ctx;
    private readonly Func<bool> _fullscreen;
    private readonly Action _openStudio;
    private readonly Grid _bodyHost = new();
    private readonly TextBlock _profileLabel;
    private readonly ScrollViewer _scroll;

    public WorkspacePanel(WidgetContext ctx, Func<bool> fullscreen, Action close, Action openStudio)
    {
        _ctx = ctx;
        _fullscreen = fullscreen;
        _openStudio = openStudio;
        var p = ctx.Palette;

        _profileLabel = Ui.Text(ctx.Profile.Name, 12.5, p.Text, FontWeights.SemiBold);
        var dnd = new ToggleButton2(ctx.Settings.Workspace.DoNotDisturb, "\uE708", "Do not disturb", p, on =>
            ctx.S.Settings.Update(s => s with { Workspace = s.Workspace with { DoNotDisturb = on } }));
        if (ctx.Preview) dnd.IsEnabled = false;

        // Clean, minimal header: static workspace name badge + quick utility icons — NO floating dropdown,
        // NO category tabs, NO search bar. Switch workspaces via right-click menu or Settings Studio › Workspaces.
        var header = new Grid { ColumnSpacing = Ui.S2 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Ui.Row(Ui.S2, Ui.Icon("\uF0E2", 13, p.Accent), _profileLabel);
        left.VerticalAlignment = VerticalAlignment.Center;
        var right = Ui.Row(Ui.S1, dnd,
            Ui.IconButton("\uE70F", "Customize workspace widgets", p, openStudio, 28, 12),
            Ui.IconButton("\uE711", "Close workspace (Esc)", p, close, 28, 11));
        Grid.SetColumn(right, 2);
        header.Children.Add(left);
        header.Children.Add(right);

        _scroll = new ScrollViewer
        {
            Content = _bodyHost,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var pad = ctx.Profile.Layout.OuterPadding;
        var root = new Grid { RowSpacing = Ui.S2, Padding = new Thickness(Math.Max(4, pad - 6), 2, Math.Max(4, pad - 6), Math.Max(6, pad - 4)) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_scroll, 1);
        root.Children.Add(header);
        root.Children.Add(_scroll);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == global::Windows.System.VirtualKey.Escape)
            {
                close();
                e.Handled = true;
            }
        };
        Loaded += (_, _) => Rebuild();
    }

    public double PreferredWidth { get; private set; } = 560;

    public double PreferredHeight { get; private set; } = 210;

    /// <summary>Content-aware natural dimensions (DIPs) for a widget inside the unified canvas.</summary>
    public static (double Width, double Height) DimensionsFor(WidgetDescriptor d, WidgetConfig cfg)
    {
        var size = cfg.Size ?? d.DefaultSize;
        var (w, h) = (d.Id, size) switch
        {
            (WidgetCatalog.Clock, WidgetSize.Small) => (156.0, 128.0),
            (WidgetCatalog.Clock, WidgetSize.Medium) => (236.0, 152.0),
            (WidgetCatalog.Clock, WidgetSize.Wide) => (310.0, 152.0),
            (WidgetCatalog.Clock, WidgetSize.Large) => (340.0, 196.0),
            (WidgetCatalog.Weather, WidgetSize.Small) => (164.0, 128.0),
            (WidgetCatalog.Weather, WidgetSize.Medium) => (240.0, 156.0),
            (WidgetCatalog.Weather, WidgetSize.Wide) => (320.0, 168.0),
            (WidgetCatalog.Weather, WidgetSize.Large) => (340.0, 210.0),
            (WidgetCatalog.Timer, WidgetSize.Small or WidgetSize.Medium) => (312.0, 152.0),
            (WidgetCatalog.Brightness, WidgetSize.Small) => (182.0, 124.0),
            (WidgetCatalog.Media, WidgetSize.Small) => (220.0, 160.0),
            (WidgetCatalog.Media, WidgetSize.Medium) => (310.0, 188.0),
            (WidgetCatalog.Media, WidgetSize.Wide or WidgetSize.Large) => (340.0, 206.0),
            (_, WidgetSize.Small) => (148.0, 124.0),
            (_, WidgetSize.Medium) => (210.0, 148.0),
            (_, WidgetSize.Wide) => (310.0, 156.0),
            (_, WidgetSize.Large) => (340.0, 200.0),
            _ => (200.0, 148.0),
        };
        return (cfg.CustomWidth ?? w, cfg.CustomHeight ?? h);
    }

    public void Rebuild()
    {
        var s = _ctx.Settings;
        var profile = _ctx.Profile;
        var layout = profile.Layout;
        _profileLabel.Text = profile.Name;

        _bodyHost.Children.Clear();
        var vc = WidgetRuntimes.Context(_ctx.S, _fullscreen(), null);
        var entries = VisibilityEngine.UnifiedWorkspace(profile, vc);

        if (entries.Count == 0)
        {
            var empty = Ui.Row(Ui.S3,
                Ui.Text("No widgets added to this workspace yet.", 13, _ctx.Palette.TextSecondary),
                Ui.Pill("Add widgets in Studio", _ctx.Palette, _openStudio, primary: true, glyph: "\uE710"));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.Padding = new Thickness(12, 20, 12, 20);
            _bodyHost.Children.Add(empty);
            PreferredWidth = 420;
            PreferredHeight = 132;
            return;
        }

        var maxW = Math.Max(360, s.Workspace.MaxWidth - (layout.OuterPadding * 2) - 24);
        var maxH = Math.Max(160, s.Workspace.MaxHeight);
        var spacing = layout.WidgetSpacing;
        var items = entries.Select(e =>
        {
            var (w, h) = DimensionsFor(e.Descriptor, e.Config);
            return (Entry: e, Width: w, Height: h);
        }).ToList();

        var hAlign = layout.Alignment switch
        {
            WorkspaceAlignment.Left => HorizontalAlignment.Left,
            WorkspaceAlignment.Right => HorizontalAlignment.Right,
            WorkspaceAlignment.Stretch => HorizontalAlignment.Stretch,
            _ => HorizontalAlignment.Center,
        };

        // Compose the unified canvas according to the user's selected layout & overflow rules.
        if (layout.Mode == WorkspaceLayoutMode.VerticalColumn)
        {
            BuildVerticalColumn(items, spacing, layout, hAlign, maxW, maxH);
        }
        else if (layout.Mode == WorkspaceLayoutMode.HorizontalRow
                 && layout.Overflow is WorkspaceOverflowMode.HorizontalScroll or WorkspaceOverflowMode.ScaleDown or WorkspaceOverflowMode.HideOptional)
        {
            BuildSingleRow(items, spacing, layout, hAlign, maxW, maxH);
        }
        else
        {
            // HorizontalRow (Wrap / ExpandVertically), MultiRow, CompactGrid, Adaptive:
            // Lays widgets in clean horizontal rows that wrap seamlessly inside one continuous container!
            BuildAdaptiveRows(items, spacing, layout, hAlign, maxW, maxH);
        }
    }

    private void BuildSingleRow(List<(WorkspaceEntry Entry, double Width, double Height)> items, double spacing, WorkspaceLayoutOptions layout, HorizontalAlignment hAlign, double maxW, double maxH)
    {
        var visible = new List<(WorkspaceEntry Entry, double Width, double Height)>(items);
        var sepWidth = layout.ShowSeparators ? 1 + spacing : 0;
        double TotalWidth(List<(WorkspaceEntry Entry, double Width, double Height)> list) =>
            list.Sum(x => x.Width) + (Math.Max(0, list.Count - 1) * (spacing + sepWidth));

        if (layout.Overflow == WorkspaceOverflowMode.HideOptional && TotalWidth(visible) > maxW)
        {
            for (var i = visible.Count - 1; i >= 1 && TotalWidth(visible) > maxW; i--)
            {
                if (!visible[i].Entry.Config.Pinned)
                {
                    visible.RemoveAt(i);
                }
            }
        }

        var scale = 1.0;
        if (layout.Overflow == WorkspaceOverflowMode.ScaleDown && TotalWidth(visible) > maxW && visible.Count > 0)
        {
            var availForCards = Math.Max(visible.Count * 110, maxW - (Math.Max(0, visible.Count - 1) * (spacing + sepWidth)));
            var rawCards = visible.Sum(x => x.Width);
            scale = Math.Clamp(availForCards / Math.Max(1, rawCards), 0.62, 1.0);
        }

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = spacing,
            HorizontalAlignment = hAlign,
            VerticalAlignment = VerticalAlignment.Center,
        };

        double rowH = 0;
        for (var i = 0; i < visible.Count; i++)
        {
            if (i > 0 && layout.ShowSeparators)
            {
                row.Children.Add(Separator(vertical: true));
            }
            var (entry, w, h) = visible[i];
            var cw = Math.Max(110, Math.Round(w * scale));
            var ch = Math.Round(h);
            rowH = Math.Max(rowH, ch);
            row.Children.Add(Card(entry, cw, ch, layout.InternalPadding));
        }

        _scroll.HorizontalScrollMode = layout.Overflow == WorkspaceOverflowMode.HorizontalScroll ? ScrollMode.Auto : ScrollMode.Disabled;
        _scroll.VerticalScrollMode = ScrollMode.Disabled;
        _bodyHost.Children.Add(row);

        var naturalW = TotalWidth(visible.Select(x => (x.Entry, Math.Max(110, Math.Round(x.Width * scale)), x.Height)).ToList());
        PreferredWidth = Math.Clamp(naturalW + (layout.OuterPadding * 2) + 28, 320, _ctx.Settings.Workspace.MaxWidth);
        PreferredHeight = Math.Clamp(rowH + 64 + (layout.OuterPadding * 2), 156, maxH);
    }

    private void BuildAdaptiveRows(List<(WorkspaceEntry Entry, double Width, double Height)> items, double spacing, WorkspaceLayoutOptions layout, HorizontalAlignment hAlign, double maxW, double maxH)
    {
        var maxPerRow = layout.Mode == WorkspaceLayoutMode.CompactGrid ? 3 : int.MaxValue;
        var sepWidth = layout.ShowSeparators ? 1 + spacing : 0;

        // Partition widgets into balanced horizontal rows within maxW
        var rows = new List<List<(WorkspaceEntry Entry, double Width, double Height)>>();
        var current = new List<(WorkspaceEntry Entry, double Width, double Height)>();
        double curW = 0;

        foreach (var item in items)
        {
            var clampedW = Math.Min(item.Width, maxW);
            var addW = current.Count == 0 ? clampedW : spacing + sepWidth + clampedW;
            var forceWrap = current.Count >= maxPerRow
                || (layout.Mode == WorkspaceLayoutMode.MultiRow && items.Count > 3 && current.Count >= Math.Ceiling(items.Count / 2.0))
                || (current.Count > 0 && curW + addW > maxW);

            if (forceWrap)
            {
                rows.Add(current);
                current = [];
                curW = 0;
                addW = clampedW;
            }
            current.Add((item.Entry, clampedW, item.Height));
            curW += addW;
        }
        if (current.Count > 0)
        {
            rows.Add(current);
        }

        var stack = new StackPanel { Spacing = spacing, HorizontalAlignment = hAlign };
        double widestRow = 0;
        double totalH = 0;

        for (var r = 0; r < rows.Count; r++)
        {
            if (r > 0 && layout.ShowSeparators)
            {
                stack.Children.Add(Separator(vertical: false));
                totalH += 1 + spacing;
            }
            var rowPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = spacing,
                HorizontalAlignment = hAlign,
                VerticalAlignment = VerticalAlignment.Top,
            };
            double rowW = 0;
            double rowH = 0;
            for (var c = 0; c < rows[r].Count; c++)
            {
                if (c > 0 && layout.ShowSeparators)
                {
                    rowPanel.Children.Add(Separator(vertical: true));
                    rowW += 1 + spacing;
                }
                var (entry, w, h) = rows[r][c];
                rowW += (c > 0 ? spacing : 0) + w;
                rowH = Math.Max(rowH, h);
                rowPanel.Children.Add(Card(entry, w, h, layout.InternalPadding));
            }
            widestRow = Math.Max(widestRow, rowW);
            totalH += (r > 0 ? spacing : 0) + rowH;
            stack.Children.Add(rowPanel);
        }

        _scroll.HorizontalScrollMode = ScrollMode.Disabled;
        _scroll.VerticalScrollMode = ScrollMode.Auto;
        _bodyHost.Children.Add(stack);

        PreferredWidth = Math.Clamp(widestRow + (layout.OuterPadding * 2) + 28, 320, _ctx.Settings.Workspace.MaxWidth);
        var heightCap = layout.Overflow == WorkspaceOverflowMode.ExpandVertically ? Math.Max(maxH, 720) : maxH;
        PreferredHeight = Math.Clamp(totalH + 64 + (layout.OuterPadding * 2), 156, heightCap);
    }

    private void BuildVerticalColumn(List<(WorkspaceEntry Entry, double Width, double Height)> items, double spacing, WorkspaceLayoutOptions layout, HorizontalAlignment hAlign, double maxW, double maxH)
    {
        var stack = new StackPanel { Spacing = spacing, HorizontalAlignment = hAlign };
        double maxCardW = 0;
        double totalH = 0;

        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0 && layout.ShowSeparators)
            {
                stack.Children.Add(Separator(vertical: false));
                totalH += 1 + spacing;
            }
            var (entry, w, h) = items[i];
            var cw = Math.Min(Math.Max(w, 240), maxW);
            maxCardW = Math.Max(maxCardW, cw);
            totalH += (i > 0 ? spacing : 0) + h;
            stack.Children.Add(Card(entry, cw, h, layout.InternalPadding));
        }

        _scroll.HorizontalScrollMode = ScrollMode.Disabled;
        _scroll.VerticalScrollMode = ScrollMode.Auto;
        _bodyHost.Children.Add(stack);

        PreferredWidth = Math.Clamp(maxCardW + (layout.OuterPadding * 2) + 28, 300, _ctx.Settings.Workspace.MaxWidth);
        PreferredHeight = Math.Clamp(totalH + 64 + (layout.OuterPadding * 2), 160, maxH);
    }

    private Border Separator(bool vertical) => new()
    {
        Width = vertical ? 1 : double.NaN,
        Height = vertical ? double.NaN : 1,
        Background = _ctx.Palette.Stroke,
        Opacity = 0.55,
        Margin = vertical ? new Thickness(0, 12, 0, 12) : new Thickness(12, 0, 12, 0),
        HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
        VerticalAlignment = vertical ? VerticalAlignment.Stretch : VerticalAlignment.Center,
    };

    private Border Card(WorkspaceEntry e, double width, double height, double defaultPadding)
    {
        var p = _ctx.Palette;
        var a = e.Config.Appearance;
        var size = e.Config.Size ?? e.Descriptor.DefaultSize;

        UIElement content;
        if (!e.Runtime.Available)
        {
            content = Ui.Column(Ui.S2,
                Ui.Row(Ui.S2, Ui.Icon(e.Descriptor.Glyph, 14, p.TextSecondary), Ui.Text(e.Descriptor.Name, 13, p.TextSecondary, FontWeights.SemiBold)),
                Ui.Text(e.Runtime.UnavailableReason ?? "Unavailable", 12, p.TextSecondary, wrap: true, maxLines: 4));
        }
        else
        {
            content = _ctx.Simulated && !WidgetFactory.HasSample(e.Descriptor.Id)
                ? Ui.Column(Ui.S2, Ui.Icon(e.Descriptor.Glyph, 20, p.AccentFor(e.Descriptor, e.Config)),
                    Ui.Text(e.Descriptor.Name, 14, p.Text, FontWeights.SemiBold),
                    Ui.Caption(e.Descriptor.Id switch
                    {
                        WidgetCatalog.Cpu => "32%", WidgetCatalog.Memory => "8.2 GB", WidgetCatalog.Volume => "45%",
                        WidgetCatalog.Battery => "78%", WidgetCatalog.Network => "2.3 MB/s", _ => "Sample"
                    }, p))
                : WidgetFactory.Create(_ctx, e.Descriptor, WidgetPresentation.Workspace);
            if (_ctx.Preview && content is Control view)
            {
                view.IsHitTestVisible = _ctx.Simulated && e.Descriptor.Id == WidgetCatalog.Volume;
                view.AllowFocusOnInteraction = false;
                view.IsTabStop = false;
                if (!_ctx.Simulated && e.Descriptor.Id is not (WidgetCatalog.Media or WidgetCatalog.Clock or WidgetCatalog.Weather))
                {
                    view.IsEnabled = false;
                }
            }
        }

        var resolvedCardMat = _ctx.Material;
        if (a.MaterialOverride is { } mo)
        {
            var overrideAppearance = _ctx.Settings.Appearance with { Material = Core.Theming.MaterialCatalog.Preset(mo, a.AccentHex ?? _ctx.Settings.Appearance.AccentHex) };
            resolvedCardMat = Core.Theming.MaterialCatalog.Resolve(overrideAppearance, p.Tokens, null, false, false);
        }
        var cardBg = resolvedCardMat is not null
            ? Visuals.GlassMaterialRenderer.CreateSubCardFill(
                resolvedCardMat,
                a.BackgroundHex,
                a.TransparencyOverride is { } tr ? (1.0 - tr) : a.SurfaceOpacity)
            : (a.BackgroundHex is { } bg ? UiPalette.Hex(bg) : new SolidColorBrush(p.Surface.Color));
        var cardStroke = resolvedCardMat is not null
            ? Visuals.GlassMaterialRenderer.CreateSubCardStroke(resolvedCardMat)
            : p.Stroke;

        var card = new Border
        {
            Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Disabled },
            Width = width,
            Height = height,
            Padding = new Thickness(a.Padding ?? defaultPadding),
            CornerRadius = new CornerRadius(a.CornerRadius ?? 18),
            Background = cardBg,
            BorderBrush = cardStroke,
            BorderThickness = new Thickness(1),
        };
        if (a.SurfaceOpacity is { } op && resolvedCardMat is null)
        {
            card.Background.Opacity = op;
        }

        card.DoubleTapped += (_, ev) =>
        {
            _ctx.ExpandWidget?.Invoke(e.Descriptor.Id);
            ev.Handled = true;
        };
        if (_ctx.Preview) return card;

        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        var detail = new MenuFlyoutItem { Text = "Open detailed view", Icon = new FontIcon { Glyph = "\uE740" } };
        detail.Click += (_, _) => _ctx.ExpandWidget?.Invoke(e.Descriptor.Id);
        menu.Items.Add(detail);

        var pin = new MenuFlyoutItem { Text = e.Config.Pinned ? "Unpin" : "Pin first", Icon = new FontIcon { Glyph = "\uE718" } };
        pin.Click += (_, _) => UpdateConfig(e.Descriptor.Id, c => c with { Pinned = !c.Pinned });
        menu.Items.Add(pin);

        var sizes = new MenuFlyoutSubItem { Text = "Size" };
        foreach (var sz in new[] { WidgetSize.Small, WidgetSize.Medium, WidgetSize.Wide, WidgetSize.Large })
        {
            var item = new ToggleMenuFlyoutItem { Text = sz.ToString(), IsChecked = sz == size && e.Config.CustomWidth is null };
            item.Click += (_, _) => UpdateConfig(e.Descriptor.Id, c => c with { Size = sz, CustomWidth = null, CustomHeight = null });
            sizes.Items.Add(item);
        }
        menu.Items.Add(sizes);

        menu.Items.Add(new MenuFlyoutSeparator());
        var remove = new MenuFlyoutItem { Text = "Remove from workspace", Icon = new FontIcon { Glyph = "\uE738" } };
        remove.Click += (_, _) => _ctx.S.Settings.Update(s => s with
        {
            Workspace = ProfileEdit(s.Workspace, _ctx.Profile.Id, pr => pr with { WorkspaceWidgets = [.. pr.WorkspaceWidgets.Where(x => x != e.Descriptor.Id)] }),
        });
        menu.Items.Add(remove);

        card.ContextFlyout = menu;
        AutomationProperties.SetName(card, e.Descriptor.Name + " widget");
        ToolTipService.SetToolTip(card, $"{e.Descriptor.Name} — double-click for detail, right-click to resize or remove");
        return card;
    }

    private void UpdateConfig(string widgetId, Func<WidgetConfig, WidgetConfig> edit) =>
        _ctx.S.Settings.Update(s => s with
        {
            Workspace = ProfileEdit(s.Workspace, _ctx.Profile.Id, pr =>
            {
                var widgets = new Dictionary<string, WidgetConfig>(pr.Widgets, StringComparer.Ordinal) { [widgetId] = edit(pr.ConfigFor(widgetId)) };
                return pr with { Widgets = widgets };
            }),
        });

    internal static WorkspaceSettings ProfileEdit(WorkspaceSettings w, string profileId, Func<WorkspaceProfile, WorkspaceProfile> edit) =>
        w with { Profiles = [.. w.Profiles.Select(p => p.Id == profileId ? edit(p) : p)] };

    private sealed partial class ToggleButton2 : Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
    {
        public ToggleButton2(bool isOn, string glyph, string name, UiPalette p, Action<bool> changed)
        {
            IsChecked = isOn;
            Content = Ui.Icon(glyph, 12, p.Text);
            Width = Height = 28;
            Padding = new Thickness(0);
            CornerRadius = new CornerRadius(14);
            AutomationProperties.SetName(this, name);
            ToolTipService.SetToolTip(this, name);
            Click += (_, _) => changed(IsChecked == true);
        }
    }
}
