using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Activities;
using NotchFlow.Core.Modules;
using NotchFlow.Core.Settings;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Settings;

/// <summary>
/// Visual widget editor with true staged editing: changes update the live preview immediately
/// without mutating committed settings or the live island until Apply is clicked. Discard reverts
/// cleanly to the last committed baseline. Enabling a module, assigning it to a layout, and its
/// runtime visibility diagnostic are tracked independently for Compact strip, Expanded detail, and
/// Unified workspace.
/// </summary>
public sealed partial class WidgetStudio : UserControl
{
    private readonly AppServices _s;
    private readonly UiPalette _p;
    private readonly Action<UIElement?> _showInspector;
    private readonly Func<string, Task<string?>> _pickSave;
    private readonly Func<Task<string?>> _pickOpen;
    private readonly Action<NotchFlowSettings?>? _previewDraft;
    private readonly Action<Core.State.IslandState>? _syncPreviewMode;
    private readonly Stack<(WorkspaceSettings W, WidgetOptions O)> _undo = new();
    private readonly Stack<(WorkspaceSettings W, WidgetOptions O)> _redo = new();
    private (WorkspaceSettings W, WidgetOptions O) _baseline;
    private WorkspaceSettings _draftWorkspace;
    private WidgetOptions _draftOptions;
    private string _baselineJson;
    private readonly StackPanel _library = new() { Spacing = 4 };
    private readonly Grid _canvasHost = new();
    private readonly TextBox _search = new() { PlaceholderText = "Search widgets" };
    private readonly TextBlock _status = new() { FontSize = 12 };
    private readonly Button _undoButton, _redoButton, _applyButton, _discardButton;
    private enum StudioViewMode { Compact, Expanded, Workspace }

    private StudioViewMode _viewMode = StudioViewMode.Workspace;
    private WidgetPresentation _mode => _viewMode switch
    {
        StudioViewMode.Compact => WidgetPresentation.Compact,
        StudioViewMode.Expanded => WidgetPresentation.Expanded,
        _ => WidgetPresentation.Workspace,
    };
    private string? _selected;

    public WidgetStudio(
        AppServices s,
        UiPalette p,
        Action<UIElement?> showInspector,
        Func<string, Task<string?>> pickSave,
        Func<Task<string?>> pickOpen,
        Action<NotchFlowSettings?>? previewDraft = null,
        Action<Core.State.IslandState>? syncPreviewMode = null)
    {
        _s = s;
        _p = p;
        _showInspector = showInspector;
        _pickSave = pickSave;
        _pickOpen = pickOpen;
        _previewDraft = previewDraft;
        _syncPreviewMode = syncPreviewMode;
        _baseline = SnapshotCommitted();
        _draftWorkspace = DeepClone(_baseline.W);
        _draftOptions = DeepClone(_baseline.O);
        _baselineJson = Serialize(_baseline.W, _baseline.O);
        _status.Foreground = p.TextSecondary;

        _undoButton = Ui.IconButton("\uE7A7", "Undo (Ctrl+Z)", p, Undo, 34, 14);
        _redoButton = Ui.IconButton("\uE7A6", "Redo (Ctrl+Y)", p, Redo, 34, 14);
        _discardButton = Ui.Pill("Discard", p, Discard);
        _applyButton = Ui.Pill("Apply", p, Apply, primary: true, glyph: "\uE73E");
        var actions = Studio.Wrap(8, 8, _undoButton, _redoButton,
            Ui.Pill("Save as workspace", p, SaveAsNewWorkspace, glyph: "\uE74E"),
            Ui.Pill("Import", p, () => _ = ImportAsync(), glyph: "\uE8B5"),
            Ui.Pill("Export", p, () => _ = ExportAsync(), glyph: "\uEDE1"),
            Ui.Pill("Reset layout", p, ResetLayout, glyph: "\uE72C"),
            _discardButton, _applyButton);

        var modes = Studio.Segmented(p, "Studio view",
            [
                (StudioViewMode.Workspace, "Unified workspace"),
                (StudioViewMode.Compact, "Compact strip"),
                (StudioViewMode.Expanded, "Expanded detail"),
            ],
            _viewMode, m =>
            {
                _viewMode = m;
                _syncPreviewMode?.Invoke(m switch
                {
                    StudioViewMode.Compact => Core.State.IslandState.Compact,
                    StudioViewMode.Expanded => Core.State.IslandState.Expanded,
                    _ => Core.State.IslandState.Workspace,
                });
                Render();
            });

        _search.TextChanged += (_, _) => RenderLibrary();
        AutomationProperties.SetName(_search, "Search widget library");

        var libraryCard = Studio.Card(p, "Library", Ui.Column(Ui.S3, _search, new ScrollViewer { Content = _library, MaxHeight = 520 }), "\uE8F1");
        libraryCard.VerticalAlignment = VerticalAlignment.Top;
        var canvasCard = Studio.Card(p, "Canvas", _canvasHost, "\uE8A9", _status);
        canvasCard.VerticalAlignment = VerticalAlignment.Top;

        var body = new Grid { ColumnSpacing = StudioLayout.CardSpacing };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(canvasCard, 1);
        body.Children.Add(libraryCard);
        body.Children.Add(canvasCard);
        // Keep Library + Canvas side-by-side smoothly even with the sidebar expanded; stack only below 540 DIP.
        body.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 540;
            body.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(e.NewSize.Width < 720 ? 226 : 260);
            body.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            if (narrow)
            {
                Grid.SetColumn(canvasCard, 0);
                Grid.SetRow(canvasCard, 1);
                if (body.RowDefinitions.Count < 2)
                {
                    body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                body.RowSpacing = StudioLayout.CardSpacing;
            }
            else
            {
                Grid.SetColumn(canvasCard, 1);
                Grid.SetRow(canvasCard, 0);
                body.RowSpacing = 0;
            }
        };

        var contextBar = Ui.Status($"Editing workspace: {Profile.Name}", p.Accent, p);
        Content = Ui.Column(Ui.S4,
            Studio.PageHeader("Widget Studio", "Each layout tab edits independently. Drag cards to reorder, click one to inspect. Changes preview live and save only when you click Apply.", p),
            Studio.Wrap(10, 8, modes, contextBar),
            actions,
            body);

        KeyDown += (_, e) =>
        {
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Control)
                .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (ctrl && e.Key == global::Windows.System.VirtualKey.Z) { Undo(); e.Handled = true; }
            if (ctrl && e.Key == global::Windows.System.VirtualKey.Y) { Redo(); e.Handled = true; }
        };
        Loaded += (_, _) => _syncPreviewMode?.Invoke(Core.State.IslandState.Workspace);
        Unloaded += (_, _) => _previewDraft?.Invoke(null);
        Render();
    }

    private NotchFlowSettings S => _s.Settings.Current with { Workspace = _draftWorkspace, Widgets = _draftOptions };

    private WorkspaceProfile Profile => _draftWorkspace.Active;

    private (WorkspaceSettings W, WidgetOptions O) SnapshotCommitted() => (_s.Settings.Current.Workspace, _s.Settings.Current.Widgets);

    private (WorkspaceSettings W, WidgetOptions O) SnapshotDraft() => (DeepClone(_draftWorkspace), DeepClone(_draftOptions));

    private static string Serialize(WorkspaceSettings w, WidgetOptions o) => JsonSerializer.Serialize(new { w, o }, Json);

    private static T DeepClone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!;

    /// <summary>Stages an edit in memory, pushes it to the live preview, and records an undo checkpoint.</summary>
    private void Edit(Func<NotchFlowSettings, NotchFlowSettings> change)
    {
        var now = DateTime.UtcNow;
        if (now - _lastEdit > TimeSpan.FromMilliseconds(700) || _undo.Count == 0)
        {
            _undo.Push(SnapshotDraft());
        }
        _lastEdit = now;
        _redo.Clear();
        var next = change(S);
        _draftWorkspace = DeepClone(next.Workspace);
        _draftOptions = DeepClone(next.Widgets);
        _previewDraft?.Invoke(S);
        Render(inspector: false);
    }

    private DateTime _lastEdit;

    private void EditProfile(Func<WorkspaceProfile, WorkspaceProfile> change) =>
        Edit(s => s with
        {
            Workspace = s.Workspace with
            {
                Profiles = [.. s.Workspace.Profiles.Select(p => p.Id == s.Workspace.ActiveProfileId ? DeepClone(change(DeepClone(p))) : p)],
            },
        });

    private void EditConfig(string id, Func<WidgetConfig, WidgetConfig> change) =>
        EditProfile(p => p with { Widgets = new Dictionary<string, WidgetConfig>(p.Widgets, StringComparer.Ordinal) { [id] = change(p.ConfigFor(id)) } });

    private void EditOptions(Func<WidgetOptions, WidgetOptions> change) => Edit(s => s with { Widgets = change(s.Widgets) });

    private void RestoreDraft((WorkspaceSettings W, WidgetOptions O) state)
    {
        _draftWorkspace = DeepClone(state.W);
        _draftOptions = DeepClone(state.O);
        _previewDraft?.Invoke(Dirty ? S : null);
    }

    private void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Push(SnapshotDraft());
        RestoreDraft(_undo.Pop());
        _lastEdit = default;
        Render();
    }

    private void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Push(SnapshotDraft());
        RestoreDraft(_redo.Pop());
        Render();
    }

    private void Apply()
    {
        var committedW = DeepClone(_draftWorkspace);
        var committedO = DeepClone(_draftOptions);
        _s.Settings.Update(s => s with { Workspace = committedW, Widgets = committedO });
        _baseline = SnapshotCommitted();
        _draftWorkspace = DeepClone(_baseline.W);
        _draftOptions = DeepClone(_baseline.O);
        _baselineJson = Serialize(_baseline.W, _baseline.O);
        _undo.Clear();
        _redo.Clear();
        _previewDraft?.Invoke(null);
        _status.Text = "Applied & saved to disk.";
        Render();
    }

    private void Discard()
    {
        RestoreDraft(_baseline);
        _undo.Clear();
        _redo.Clear();
        _previewDraft?.Invoke(null);
        _status.Text = "Changes discarded.";
        Render();
    }

    private void ResetLayout()
    {
        var preset = ProfilePresets.All().FirstOrDefault(p => p.Id == Profile.Id);
        if (preset is null)
        {
            EditProfile(p => p with { CompactWidgets = [], WorkspaceWidgets = [], Widgets = [], Layout = new WorkspaceLayoutOptions() });
            return;
        }
        EditProfile(p => p with { CompactWidgets = [.. preset.CompactWidgets], WorkspaceWidgets = [.. preset.WorkspaceWidgets], MaxCompactIndicators = preset.MaxCompactIndicators, Widgets = new Dictionary<string, WidgetConfig>(preset.Widgets, StringComparer.Ordinal), Layout = new WorkspaceLayoutOptions() });
    }

    private void SaveAsNewWorkspace()
    {
        var copy = DeepClone(Profile) with
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..6],
            Name = Profile.Name + " copy",
            BuiltIn = false,
        };
        Edit(s => s with
        {
            Workspace = s.Workspace with
            {
                Profiles = [.. s.Workspace.Profiles, copy],
                ActiveProfileId = copy.Id,
            },
        });
        _status.Text = $"Created \"{copy.Name}\" draft. Click Apply to save it.";
    }

    private bool Dirty => !string.Equals(_baselineJson, Serialize(_draftWorkspace, _draftOptions), StringComparison.Ordinal);

    // ---- Rendering ---------------------------------------------------------------------------------------------

    private void Render(bool inspector = true)
    {
        var dirty = Dirty;
        _undoButton.IsEnabled = _undo.Count > 0;
        _redoButton.IsEnabled = _redo.Count > 0;
        _applyButton.IsEnabled = _discardButton.IsEnabled = dirty;
        if (dirty)
        {
            _status.Text = "Unsaved changes — previewing live (click Apply to commit)";
        }
        RenderLibrary();
        RenderCanvas();
        if (!inspector)
        {
            return;
        }
        _showInspector(_selected is { } id && WidgetCatalog.Find(id) is { } d ? new WidgetInspector(_s, _p, d, EditConfig, EditOptions, () => DispatcherQueue.TryEnqueue(() => Render()), () => S) : null);
    }

    private IReadOnlyList<string> Layout => _mode == WidgetPresentation.Compact ? Profile.CompactWidgets : Profile.WorkspaceWidgets;

    private void SetLayout(List<string> ids) => EditProfile(p => _mode == WidgetPresentation.Compact ? p with { CompactWidgets = ids } : p with { WorkspaceWidgets = ids });

    private void RenderLibrary()
    {
        _library.Children.Clear();
        var states = _s.Modules.States.ToDictionary(x => x.Manifest.Id, StringComparer.Ordinal);
        var q = _search.Text?.Trim() ?? string.Empty;
        var vc = Widgets.WidgetRuntimes.Context(_s, _s.Fullscreen?.IsFullscreenActive() ?? false, null);
        foreach (var group in WidgetCatalog.All.Where(d => d.Supports(_mode == WidgetPresentation.Expanded ? WidgetPresentation.Expanded : _mode))
                     .Where(d => q.Length == 0 || d.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || d.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                     .GroupBy(d => d.Category))
        {
            var heading = Ui.Text(group.Key.ToString().ToUpperInvariant(), 10, _p.TextSecondary, FontWeights.SemiBold);
            heading.Margin = new Thickness(2, 8, 0, 2);
            _library.Children.Add(heading);
            foreach (var d in group)
            {
                states.TryGetValue(d.ModuleId, out var st);
                var enabled = st is not null && st.Status != ModuleStatus.Stopped;
                var inLayout = Layout.Contains(d.Id);
                var (isShown, diag) = VisibilityEngine.Diagnose(d, Profile, vc, _mode);
                var statusBrush = !enabled || (!isShown && inLayout) ? _p.Warning : (isShown ? _p.Success : _p.TextSecondary);
                var action = _mode == WidgetPresentation.Expanded
                    ? Ui.IconButton("\uE70F", "Edit " + d.Name, _p, () => Select(d.Id), 30, 12)
                    : inLayout
                        ? Ui.IconButton("\uE738", "Remove " + d.Name + " from layout", _p, () => SetLayout([.. Layout.Where(x => x != d.Id)]), 30, 12)
                        : Ui.IconButton("\uE710", "Add " + d.Name + " to layout", _p, () => SetLayout([.. Layout, d.Id]), 30, 12, _p.AccentSoft);
                var row = Ui.Grid2(
                    Ui.Row(Ui.S3, Ui.Icon(d.Glyph, 16, _p.AccentFor(d, Profile.ConfigFor(d.Id))),
                        Ui.Column(0, Ui.Text(d.Name, 13, _p.Text, FontWeights.SemiBold), Ui.Text(diag, 11, statusBrush))),
                    action);
                var item = new Border { Child = row, Padding = new Thickness(8), CornerRadius = new CornerRadius(10), Background = _selected == d.Id ? _p.AccentSoft : null };
                item.Tapped += (_, _) => Select(d.Id);
                ToolTipService.SetToolTip(item, $"{d.Description}\nStatus: {diag}");
                _library.Children.Add(item);
            }
        }
    }

    private void Select(string id)
    {
        _selected = id;
        Render();
    }

    private void RenderCanvas()
    {
        _canvasHost.Children.Clear();
        UIElement content = _viewMode switch
        {
            StudioViewMode.Compact => CompactCanvas(),
            StudioViewMode.Expanded => ExpandedCanvas(),
            _ => WorkspaceCanvas(),
        };
        _canvasHost.Children.Add(content);
    }

    private StackPanel CompactCanvas()
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        strip.Children.Add(Ui.Row(Ui.S1, Ui.Icon("\uE768", 12, _p.Accent), Ui.Text("Primary activity", 12, _p.Text, FontWeights.SemiBold)));
        var shown = 0;
        foreach (var id in Profile.CompactWidgets)
        {
            if (WidgetCatalog.Find(id) is not { } d)
            {
                continue;
            }
            var over = shown++ >= Profile.MaxCompactIndicators;
            strip.Children.Add(Chip(d, over));
        }
        var capsule = new Border
        {
            Child = strip,
            Padding = new Thickness(14, 8, 14, 8),
            CornerRadius = new CornerRadius(22),
            Background = _p.Background,
            BorderBrush = _p.StrokeStrong,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var max = Studio.Stepper(0, 6, Profile.MaxCompactIndicators, 1, v => EditProfile(p => p with { MaxCompactIndicators = (int)v }));
        return Ui.Column(Ui.S4,
            Ui.Text("The island shows the most important activity, then these indicators in order. Indicators past the limit stay hidden until space frees up. Drag chips to reorder.", 12, _p.TextSecondary, wrap: true, maxLines: 3),
            new ScrollViewer { Content = capsule, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, Padding = new Thickness(0, 12, 0, 12) },
            Studio.Setting(_p, "Indicators shown at once", "0 hides the strip; the primary activity still shows.", max));
    }

    private Border Chip(WidgetDescriptor d, bool overLimit)
    {
        var cfg = Profile.ConfigFor(d.Id);
        var chip = new Border
        {
            Child = Ui.Row(Ui.S1, Ui.Icon(d.Glyph, 12, _p.AccentFor(d, cfg)), Ui.Text(d.Name, 12, _p.Text)),
            Padding = new Thickness(10, 5, 10, 5),
            CornerRadius = new CornerRadius(14),
            Background = _p.Interactive,
            BorderBrush = _selected == d.Id ? _p.Accent : _p.Stroke,
            BorderThickness = new Thickness(_selected == d.Id ? 2 : 1),
            Opacity = overLimit ? 0.45 : 1,
        };
        if (overLimit)
        {
            ToolTipService.SetToolTip(chip, "Over the indicator limit: hidden until space frees up");
        }
        Draggable(chip, d.Id);
        chip.Tapped += (_, _) => Select(d.Id);
        AutomationProperties.SetName(chip, d.Name + (overLimit ? ", over the limit" : string.Empty));
        return chip;
    }

    private StackPanel ExpandedCanvas()
    {
        var list = Ui.Column(Ui.S2,
            Ui.Text("Clicking an activity or indicator opens its detail. Choose a widget to adjust how its detail looks; media and clock have the most options.", 12, _p.TextSecondary, wrap: true, maxLines: 3));
        foreach (var d in WidgetCatalog.All.Where(x => x.Supports(WidgetPresentation.Expanded)))
        {
            var b = new Button
            {
                Content = Ui.Column(3, Ui.Row(Ui.S3, Ui.Icon(d.Glyph, 14, _p.AccentFor(d, Profile.ConfigFor(d.Id))), Ui.Text(d.Name, 13, _p.Text)),
                    Ui.Text(d.Description, 11, _p.TextSecondary, wrap: true, maxLines: 3)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                BorderBrush = _selected == d.Id ? _p.Accent : _p.Stroke,
                Background = _p.Interactive,
                CornerRadius = new CornerRadius(10),
            };
            b.Click += (_, _) => Select(d.Id);
            list.Children.Add(b);
        }
        return list;
    }

    private StackPanel WorkspaceCanvas()
    {
        var layout = Profile.Layout ?? new WorkspaceLayoutOptions();
        Panel cardsPanel = layout.Mode switch
        {
            WorkspaceLayoutMode.VerticalColumn => new StackPanel { Orientation = Orientation.Vertical, Spacing = layout.WidgetSpacing },
            WorkspaceLayoutMode.HorizontalRow => new StackPanel { Orientation = Orientation.Horizontal, Spacing = layout.WidgetSpacing },
            _ => new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 148, ItemHeight = 84, MaximumRowsOrColumns = 4, Width = 4 * 148 },
        };

        var idx = 0;
        foreach (var id in Profile.WorkspaceWidgets)
        {
            if (WidgetCatalog.Find(id) is not { } d)
            {
                continue;
            }
            var cfg = Profile.ConfigFor(id);
            var size = cfg.Size ?? d.DefaultSize;
            var (cols, rows) = Widgets.WidgetFactory.Span(size);
            var selected = _selected == id;
            var resize = Ui.IconButton("\uE740", $"Resize {d.Name} (now {size})", _p, () => EditConfig(id, c => c with { Size = Next(size) }), 22, 10, _p.Interactive);
            resize.HorizontalAlignment = HorizontalAlignment.Right;
            resize.VerticalAlignment = VerticalAlignment.Bottom;
            resize.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            var dimLabel = cfg.CustomWidth is > 0 || cfg.CustomHeight is > 0
                ? $" · {(cfg.CustomWidth is > 0 ? $"{cfg.CustomWidth:0}w" : "auto")}×{(cfg.CustomHeight is > 0 ? $"{cfg.CustomHeight:0}h" : "auto")}"
                : string.Empty;
            var inner = new Grid
            {
                Children =
                {
                    Ui.Column(Ui.S1,
                        Ui.Row(Ui.S2, Ui.Icon(d.Glyph, 14, _p.AccentFor(d, cfg)), Ui.Text(d.Name, 12, _p.Text, FontWeights.SemiBold)),
                        Ui.Text($"{size}{dimLabel}{(cfg.Pinned ? " · pinned" : string.Empty)}{(cfg.Visibility != WidgetVisibilityRule.Always ? " · " + Studio.Humanize(cfg.Visibility.ToString()) : string.Empty)}", 10, _p.TextSecondary)),
                    resize,
                },
            };
            var cardW = layout.Mode == WorkspaceLayoutMode.HorizontalRow
                ? (cfg.CustomWidth is > 0 ? Math.Clamp(cfg.CustomWidth.Value * 0.55, 110, 260) : size switch { WidgetSize.Small => 124, WidgetSize.Wide or WidgetSize.Large => 200, _ => 156 })
                : layout.Mode == WorkspaceLayoutMode.VerticalColumn ? 280
                : (cols * 148) - 8;
            var cardH = layout.Mode == WorkspaceLayoutMode.HorizontalRow ? 78
                : layout.Mode == WorkspaceLayoutMode.VerticalColumn ? 64
                : (rows * 84) - 8;

            var card = new Border
            {
                Child = inner,
                Width = cardW,
                Height = cardH,
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(12),
                Background = _p.Interactive,
                BorderBrush = selected ? _p.Accent : _p.Stroke,
                BorderThickness = new Thickness(selected ? 2 : 1),
            };
            if (cardsPanel is VariableSizedWrapGrid)
            {
                VariableSizedWrapGrid.SetColumnSpan(card, cols);
                VariableSizedWrapGrid.SetRowSpan(card, rows);
            }
            card.Tapped += (_, _) => Select(id);
            Draggable(card, id);
            AutomationProperties.SetName(card, $"{d.Name}, size {size}{(selected ? ", selected" : string.Empty)}");

            if (layout.ShowSeparators && idx > 0 && cardsPanel is StackPanel)
            {
                cardsPanel.Children.Add(new Border
                {
                    Width = layout.Mode == WorkspaceLayoutMode.HorizontalRow ? 1 : double.NaN,
                    Height = layout.Mode == WorkspaceLayoutMode.VerticalColumn ? 1 : 48,
                    Background = _p.Stroke,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            cardsPanel.Children.Add(card);
            idx++;
        }

        if (idx == 0)
        {
            cardsPanel.Children.Add(Ui.Caption("No widgets in this workspace yet. Click + in the Library to add widgets.", _p));
        }

        var bar = _selected is { } sel && Profile.WorkspaceWidgets.Contains(sel)
            ? (UIElement)Studio.Wrap(8, 8,
                Ui.Pill("Move earlier", _p, () => Move(sel, -1), glyph: "\uE76B"),
                Ui.Pill("Move later", _p, () => Move(sel, +1), glyph: "\uE76C"),
                Ui.Pill(Profile.ConfigFor(sel).Pinned ? "Unpin" : "Pin", _p, () => EditConfig(sel, c => c with { Pinned = !c.Pinned }), glyph: "\uE718"),
                Ui.Pill("Remove", _p, () => SetLayout([.. Layout.Where(x => x != sel)]), glyph: "\uE738"))
            : Ui.Text("Select a widget to reorder, pin, resize or remove it. Drag any card onto another to reorder.", 12, _p.TextSecondary, wrap: true, maxLines: 3);

        void EditLayout(Func<WorkspaceLayoutOptions, WorkspaceLayoutOptions> f) =>
            EditProfile(p => p with { Layout = f(p.Layout ?? new WorkspaceLayoutOptions()) });

        var stageContent = layout.Mode == WorkspaceLayoutMode.HorizontalRow
            ? (UIElement)new ScrollViewer { Content = cardsPanel, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled }
            : new Viewbox { Child = cardsPanel, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };

        var layoutControls = Ui.Column(Ui.S3,
            Ui.Text("Unified bar layout", 14, _p.Text, FontWeights.SemiBold),
            Studio.Setting(_p, "Arrangement", "Single horizontal row is the cleanest default.",
                Studio.Choice(Studio.EnumOptions<WorkspaceLayoutMode>(), layout.Mode, v => { EditLayout(l => l with { Mode = v }); Render(inspector: false); }, 170)),
            Studio.Setting(_p, "Overflow behavior", "What happens when widgets exceed available monitor width.",
                Studio.Choice(Studio.EnumOptions<WorkspaceOverflowMode>(), layout.Overflow, v => EditLayout(l => l with { Overflow = v }), 170)),
            Studio.Setting(_p, "Alignment", null,
                Studio.Choice(Studio.EnumOptions<WorkspaceAlignment>(), layout.Alignment, v => EditLayout(l => l with { Alignment = v }), 170)),
            Studio.Setting(_p, "Widget spacing", null,
                Studio.Range(4, 24, layout.WidgetSpacing, 1, v => EditLayout(l => l with { WidgetSpacing = v }), 160)),
            Studio.Setting(_p, "Outer padding", null,
                Studio.Range(4, 28, layout.OuterPadding, 1, v => EditLayout(l => l with { OuterPadding = v }), 160)),
            Studio.Setting(_p, "Card padding", null,
                Studio.Range(6, 24, layout.InternalPadding, 1, v => EditLayout(l => l with { InternalPadding = v }), 160)),
            Studio.Setting(_p, "Subtle separators", "Hairline divider between adjacent widgets.",
                Studio.Toggle(layout.ShowSeparators, v => { EditLayout(l => l with { ShowSeparators = v }); Render(inspector: false); })),
            Studio.Setting(_p, "Clicking compact island", "Choose whether clicking the compact bar opens the active widget's detail or your unified workspace.",
                Studio.Choice(Studio.EnumOptions<CompactClickBehavior>(), S.Workspace.CompactClick,
                    v => Edit(s => s with { Workspace = s.Workspace with { CompactClick = v } }), 170)));

        return Ui.Column(Ui.S3,
            bar,
            new Border
            {
                Child = stageContent,
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(14),
                Background = _p.Background,
                BorderBrush = _p.Stroke,
                BorderThickness = new Thickness(1),
            },
            Ui.Text("Only the widgets added here appear in the expanded floating bar — no category tabs or extra pages are shown in the overlay.", 12, _p.TextSecondary, wrap: true, maxLines: 3),
            new Border
            {
                Padding = new Thickness(0, Ui.S3, 0, 0),
                BorderBrush = _p.Stroke,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = layoutControls,
            });
    }

    private static WidgetSize Next(WidgetSize s) => s switch
    {
        WidgetSize.Small => WidgetSize.Medium,
        WidgetSize.Medium => WidgetSize.Wide,
        WidgetSize.Wide => WidgetSize.Large,
        _ => WidgetSize.Small,
    };

    private void Move(string id, int delta)
    {
        var list = Layout.ToList();
        var i = list.IndexOf(id);
        var j = Math.Clamp(i + delta, 0, list.Count - 1);
        if (i < 0 || i == j)
        {
            return;
        }
        list.RemoveAt(i);
        list.Insert(j, id);
        SetLayout(list);
    }

    /// <summary>Native drag and drop: drag an element onto another to move it to that position.</summary>
    private void Draggable(Border element, string id)
    {
        element.CanDrag = true;
        element.AllowDrop = true;
        element.DragStarting += (_, e) =>
        {
            e.Data.SetText("notchflow-widget:" + id);
            e.Data.RequestedOperation = global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
        };
        element.DragOver += (_, e) =>
        {
            e.AcceptedOperation = global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
            e.DragUIOverride.Caption = "Place here";
            element.BorderBrush = _p.Accent;
        };
        element.DragLeave += (_, _) => element.BorderBrush = _selected == id ? _p.Accent : _p.Stroke;
        element.Drop += async (_, e) =>
        {
            if (!e.DataView.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
            {
                return;
            }
            var text = await e.DataView.GetTextAsync();
            if (!text.StartsWith("notchflow-widget:", StringComparison.Ordinal))
            {
                return;
            }
            var moving = text["notchflow-widget:".Length..];
            var list = Layout.ToList();
            if (moving == id || !list.Contains(moving))
            {
                Render();
                return;
            }
            list.Remove(moving);
            list.Insert(Math.Max(0, list.IndexOf(id)), moving);
            _selected = moving;
            SetLayout(list);
        };
    }

    // ---- Import / export ---------------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private sealed record LayoutFile(int Version, WorkspaceProfile Profile, WidgetOptions Options);

    private async Task ExportAsync()
    {
        if (await _pickSave("notchflow-layout-" + Profile.Id) is not { } path)
        {
            return;
        }
        try
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new LayoutFile(1, Profile, S.Widgets), Json));
            _status.Text = "Exported " + Path.GetFileName(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = "Export failed: " + ex.Message;
        }
    }

    private async Task ImportAsync()
    {
        if (await _pickOpen() is not { } path)
        {
            return;
        }
        try
        {
            var file = JsonSerializer.Deserialize<LayoutFile>(await File.ReadAllTextAsync(path), Json)
                ?? throw new JsonException("Empty file.");
            // Imported layouts are data only: the validator drops unknown widgets and clamps every value.
            var imported = file.Profile with { Id = "imported-" + Guid.NewGuid().ToString("N")[..6], Name = file.Profile.Name + " (imported)", BuiltIn = false };
            Edit(s => s with
            {
                Workspace = s.Workspace with { Profiles = [.. s.Workspace.Profiles, imported], ActiveProfileId = imported.Id },
                Widgets = file.Options,
            });
            _status.Text = $"Imported \"{imported.Name}\". Apply to keep it.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _status.Text = "Could not import: " + ex.Message;
        }
    }
}

/// <summary>
/// Property inspector for one widget: only the controls that widget supports. Writes go through the Studio's edit
/// path so they preview live and can be undone.
/// </summary>
public sealed partial class WidgetInspector : UserControl
{
    private readonly AppServices _s;
    private readonly UiPalette _p;
    private readonly WidgetDescriptor _d;
    private readonly Action<string, Func<WidgetConfig, WidgetConfig>> _editConfig;
    private readonly Action<Func<WidgetOptions, WidgetOptions>> _editOptions;

    public WidgetInspector(AppServices s, UiPalette p, WidgetDescriptor d, Action<string, Func<WidgetConfig, WidgetConfig>> editConfig, Action<Func<WidgetOptions, WidgetOptions>> editOptions, Action rebuild, Func<NotchFlowSettings>? getSettings = null)
    {
        _s = s;
        _p = p;
        _d = d;
        _editConfig = editConfig;
        _editOptions = editOptions;
        var current = getSettings?.Invoke() ?? s.Settings.Current;
        var c = current.Workspace.Active.ConfigFor(d.Id);
        var o = current.Widgets;
        var vc = Widgets.WidgetRuntimes.Context(s, s.Fullscreen?.IsFullscreenActive() ?? false, null);
        var (wsShown, wsStatus) = VisibilityEngine.Diagnose(d, current.Workspace.Active, vc, WidgetPresentation.Workspace);
        var (cpShown, cpStatus) = VisibilityEngine.Diagnose(d, current.Workspace.Active, vc, WidgetPresentation.Compact);

        var col = Ui.Column(Ui.S4,
            Ui.Row(Ui.S3, Ui.Icon(d.Glyph, 18, p.AccentFor(d, c)), Ui.Column(0, Ui.Text(d.Name, 17, p.Text, FontWeights.SemiBold), Ui.Text(d.Description, 12, p.TextSecondary, wrap: true, maxLines: 2))),
            Ui.Row(Ui.S2,
                Ui.Status("Workspace: " + wsStatus, wsShown ? p.Success : p.TextSecondary, p),
                Ui.Status("Compact: " + cpStatus, cpShown ? p.Success : p.TextSecondary, p)));

        col.Children.Add(Group("Layout",
            Studio.Setting(p, "Card size", null, Studio.Choice(Studio.EnumOptions<WidgetSize>(), c.Size ?? d.DefaultSize, v => Cfg(x => x with { Size = v }), 140)),
            Studio.Setting(p, "Custom width (px)", "0 uses automatic content width.", Studio.Range(0, 560, c.CustomWidth ?? 0, 10, v => Cfg(x => x with { CustomWidth = v < 100 ? null : v }), 150)),
            Studio.Setting(p, "Custom height (px)", "0 uses automatic height.", Studio.Range(0, 420, c.CustomHeight ?? 0, 10, v => Cfg(x => x with { CustomHeight = v < 80 ? null : v }), 150)),
            d.Category == WidgetCategory.System ? Layouts(c) : new Border(),
            Studio.Setting(p, "Pinned", "Pinned cards appear first in the unified bar.", Studio.Toggle(c.Pinned, v => Cfg(x => x with { Pinned = v })))));

        col.Children.Add(Group("Visibility",
            Studio.Setting(p, "Show", null, Studio.Choice(Studio.EnumOptions<WidgetVisibilityRule>(), c.Visibility, v => { Cfg(x => x with { Visibility = v }); rebuild(); }, 170)),
            c.Visibility == WidgetVisibilityRule.AboveThreshold
                ? Studio.Setting(p, "Threshold %", "Shown in compact only above this value.", Studio.Stepper(1, 100, c.Threshold ?? 80, 5, v => Cfg(x => x with { Threshold = v })))
                : new Border(),
            c.Visibility == WidgetVisibilityRule.WhenAppRunning ? AppNameBox(c) : new Border(),
            Studio.Setting(p, "Hide during fullscreen", null, Studio.Toggle(c.HideInFullscreen, v => Cfg(x => x with { HideInFullscreen = v })))));

        col.Children.Add(Group("Interaction and priority",
            Studio.Setting(p, "On click", null, Studio.Choice(Studio.EnumOptions<WidgetInteraction>().Where(x => x.Item1 != WidgetInteraction.OpenApp).ToList(), c.Interaction, v => Cfg(x => x with { Interaction = v }), 170)),
            Studio.Setting(p, "Priority override", "Higher priority activities may replace lower ones; never during your interaction.",
                Studio.Choice([((ActivityPriority?)null, "Module default"), .. Enum.GetValues<ActivityPriority>().Select(v => ((ActivityPriority?)v, v.ToString()))], c.Priority, v => Cfg(x => x with { Priority = v }), 170)),
            Studio.Setting(p, "Module notifications", "Shared by widgets in this module.", Studio.Toggle(c.Notifications, v => Cfg(x => x with { Notifications = v })))));

        var a = c.Appearance;
        var matOptions = new List<(Core.Theming.MaterialPresetKind?, string)> { (null, "Inherit island material") };
        matOptions.AddRange(Core.Theming.MaterialCatalog.Gallery.Where(g => g.Kind != Core.Theming.MaterialPresetKind.Custom).Select(g => ((Core.Theming.MaterialPresetKind?)g.Kind, g.Name)));

        col.Children.Add(Group("Appearance",
            Studio.Setting(p, "Card material", "Override the glass surface for this widget only.",
                Studio.Choice(matOptions, a.MaterialOverride, v => App(x => x with { MaterialOverride = v }), 170)),
            Studio.Setting(p, "Card transparency", null,
                Studio.Range(0, 0.80, a.TransparencyOverride ?? (1.0 - (a.SurfaceOpacity ?? 0.88)), 0.05, v => App(x => x with { TransparencyOverride = v }), 150)),
            Ui.Column(Ui.S1, Ui.Label("Accent colour", p), Studio.Swatches(p, a.AccentHex, Studio.AccentSwatches, v => App(x => x with { AccentHex = v }))),
            Ui.Column(Ui.S1, Ui.Label("Card background", p), Studio.Swatches(p, a.BackgroundHex, ["#11141C", "#191D29", "#222738", "#0B0D12", "#1E293B"], v => App(x => x with { BackgroundHex = v }))),
            Studio.Setting(p, "Surface opacity", null, Studio.Range(0.3, 1, a.SurfaceOpacity ?? 1, 0.05, v => App(x => x with { SurfaceOpacity = v }), 150)),
            Studio.Setting(p, "Corner radius", null, Studio.Range(0, 28, a.CornerRadius ?? 14, 1, v => App(x => x with { CornerRadius = v }), 150)),
            Studio.Setting(p, "Padding", null, Studio.Range(6, 24, a.Padding ?? 14, 1, v => App(x => x with { Padding = v }), 150)),
            Studio.Setting(p, "Text size", null, Studio.Range(10, 20, a.FontSize ?? 13, 0.5, v => App(x => x with { FontSize = v }), 150)),
            Studio.Setting(p, "Text weight", null, Studio.Choice(Studio.EnumOptions<FontWeightKind>(), a.FontWeight, v => App(x => x with { FontWeight = v }), 140)),
            Studio.Setting(p, "Show icon", null, Studio.Toggle(a.ShowIcon, v => App(x => x with { ShowIcon = v }))),
            Studio.Setting(p, "Show label", null, Studio.Toggle(a.ShowLabel, v => App(x => x with { ShowLabel = v })))));

        if (d.Category == WidgetCategory.System && d.Id is not WidgetCatalog.Apps)
        {
            var family = new TextBox { Text = a.FontFamily ?? "", PlaceholderText = "Theme font", Width = 155 };
            Studio.OnCommit(family, t => App(x => x with { FontFamily = t }));
            col.Children.Add(Group("Graph",
                Studio.Setting(p, "Font family", null, family),
                Studio.Setting(p, "Chart height", null, Studio.Stepper(20, 240, a.ChartHeight ?? 64, 4, v => App(x => x with { ChartHeight = v }))),
                Studio.Setting(p, "Refresh (seconds)", "Limited by the shared sampling rate.", Studio.Stepper(0.5, 60, a.RefreshSeconds ?? o.Monitoring.VisibleIntervalSeconds, 0.5, v => App(x => x with { RefreshSeconds = v }))),
                d.Id == WidgetCatalog.Network ? new Border() : Studio.Setting(p, "Decimal places", null, Studio.Stepper(0, 2, a.Precision, 1, v => App(x => x with { Precision = (int)v }))),
                Studio.Setting(p, "History (seconds)", null, Studio.Stepper(10, 600, a.HistorySeconds ?? o.Monitoring.HistorySeconds, 10, v => App(x => x with { HistorySeconds = v }))),
                Studio.Setting(p, "Fill opacity", null, Studio.Range(0, 0.6, a.FillOpacity ?? o.Monitoring.GraphFillOpacity, 0.05, v => App(x => x with { FillOpacity = v }), 150)),
                Studio.Setting(p, "Grid", null, Studio.Toggle(a.ShowGrid, v => App(x => x with { ShowGrid = v }))),
                d.Id == WidgetCatalog.Network ? new Border() : Ui.Column(Ui.S1, Ui.Caption("Warning colour", p), Studio.Swatches(p, a.WarningColor, Studio.AccentSwatches, v => App(x => x with { WarningColor = v }))),
                d.Id == WidgetCatalog.Network ? new Border() : Ui.Column(Ui.S1, Ui.Caption("Critical colour", p), Studio.Swatches(p, a.CriticalColor, Studio.AccentSwatches, v => App(x => x with { CriticalColor = v }))),
                d.Id == WidgetCatalog.Network ? new Border() : Studio.Setting(p, "Warning %", null, Studio.Stepper(0, 100, a.WarningPercent ?? o.Monitoring.WarningPercent, 1, v => App(x => x with { WarningPercent = v }))),
                d.Id == WidgetCatalog.Network ? new Border() : Studio.Setting(p, "Critical %", null, Studio.Stepper(0, 100, a.CriticalPercent ?? o.Monitoring.CriticalPercent, 1, v => App(x => x with { CriticalPercent = v }))),
                Studio.Setting(p, "Style", null, Studio.Choice(Studio.EnumOptions<GraphStyle>().Where(x => (x.Item1 != GraphStyle.SplitThroughput || d.Id is WidgetCatalog.Network or WidgetCatalog.Storage) && (d.Id != WidgetCatalog.Network || x.Item1 is not (GraphStyle.Ring or GraphStyle.Bar or GraphStyle.Segmented))).ToList(), a.Graph, v => App(x => x with { Graph = v }), 140)),
                Studio.Setting(p, "Line thickness", null, Studio.Range(1, 4, a.LineThickness ?? o.Monitoring.GraphLineThickness, 0.5, v => App(x => x with { LineThickness = v }), 150))));
        }

        if (d.Id == WidgetCatalog.Clock)
        {
            col.Children.Add(ClockGroup(o.Clock, rebuild));
        }
        else if (d.Id == WidgetCatalog.Weather)
        {
            var weather = o.Weather;
            void Change(Func<WeatherOptions, WeatherOptions> f) => _editOptions(x => x with { Weather = f(x.Weather) });

            col.Children.Add(Group("Weather location", new WeatherLocationPanel(_s, p, Change, rebuild)));
            col.Children.Add(Group("Weather design & animation",
                Studio.Setting(p, "Illustration style", null, Studio.Choice(Studio.EnumOptions<WeatherIllustrationStyle>(), weather.Style, v => Change(x => x with { Style = v }), 160)),
                Studio.Setting(p, "Illustration placement", null, Studio.Choice(Studio.EnumOptions<WeatherIllustrationPlacement>(), weather.Placement, v => Change(x => x with { Placement = v }), 160)),
                Studio.Setting(p, "Illustration scale", null, Studio.Range(0.6, 1.5, weather.IllustrationScale, 0.05, v => Change(x => x with { IllustrationScale = v }), 150)),
                Studio.Setting(p, "Animate illustrations", "Automatically pauses when hidden or in reduced motion.", Studio.Toggle(weather.Animated, v => Change(x => x with { Animated = v }))),
                Studio.Setting(p, "Animation intensity", null, Studio.Range(0.2, 1.5, weather.AnimationIntensity, 0.1, v => Change(x => x with { AnimationIntensity = v }), 150)),
                Studio.Setting(p, "Animation speed", null, Studio.Range(0.3, 2.0, weather.AnimationSpeed, 0.1, v => Change(x => x with { AnimationSpeed = v }), 150)),
                Studio.Setting(p, "Atmospheric background", null, Studio.Toggle(weather.ShowBackground, v => Change(x => x with { ShowBackground = v }))),
                Studio.Setting(p, "Fahrenheit", null, Studio.Toggle(weather.Fahrenheit, v => Change(x => x with { Fahrenheit = v }))),
                Studio.Setting(p, "Show city name", null, Studio.Toggle(weather.ShowLocation, v => Change(x => x with { ShowLocation = v }))),
                Studio.Setting(p, "Show condition", null, Studio.Toggle(weather.ShowCondition, v => Change(x => x with { ShowCondition = v }))),
                Studio.Setting(p, "Show daily high / low", null, Studio.Toggle(weather.ShowHighLow, v => Change(x => x with { ShowHighLow = v }))),
                Studio.Setting(p, "Detailed metrics", null, Studio.Toggle(weather.ShowDetails, v => Change(x => x with { ShowDetails = v }))),
                Studio.Setting(p, "Refresh minutes", null, Studio.Stepper(15, 180, weather.Minutes, 15, v => Change(x => x with { Minutes = (int)v }))),
                Studio.Setting(p, "Forecast days", null, Studio.Stepper(1, 7, weather.Days, 1, v => Change(x => x with { Days = (int)v })))));
        }
        else if (d.Id == WidgetCatalog.Media)
        {
            col.Children.Add(MediaGroup(o.Media));
        }

        col.Children.Add(Ui.Pill("Reset this widget's look", p, () => Cfg(_ => new WidgetConfig()), glyph: "\uE72C"));
        Content = col;
    }

    private void Cfg(Func<WidgetConfig, WidgetConfig> f) => _editConfig(_d.Id, f);

    public string WidgetId => _d.Id;

    private void App(Func<WidgetAppearance, WidgetAppearance> f) => _editConfig(_d.Id, c => c with { Appearance = f(c.Appearance) });

    private StackPanel Group(string title, params UIElement[] rows)
    {
        var col = Ui.Column(Ui.S3, Ui.Text(title, 14, _p.Text, FontWeights.SemiBold));
        foreach (var r in rows)
        {
            col.Children.Add(r);
        }
        col.Padding = new Thickness(0, Ui.S3, 0, 0);
        col.BorderBrush = _p.Stroke;
        col.BorderThickness = new Thickness(0, 1, 0, 0);
        return col;
    }

    private UIElement Layouts(WidgetConfig c)
    {
        var supported = Enum.GetValues<WidgetLayoutStyle>().Where(l => l != 0 && _d.Layouts.HasFlag(l) && System.Numerics.BitOperations.PopCount((uint)l) == 1).ToList();
        if (supported.Count <= 1)
        {
            return new Border();
        }
        var current = c.Layout == 0 ? _d.DefaultLayout : c.Layout;
        return Studio.Setting(_p, "Content layout", "Only layouts this widget supports are listed.", Studio.Choice([.. supported.Select(l => (l, Studio.Humanize(l.ToString())))], current, v => { Cfg(x => x with { Layout = v, Appearance = x.Appearance with { Graph = GraphStyle.Default } }); }, 150));
    }

    private Grid AppNameBox(WidgetConfig c)
    {
        var box = new TextBox { Text = c.AppName ?? string.Empty, PlaceholderText = "e.g. Visual Studio Code", Width = 170 };
        Studio.OnCommit(box, t => Cfg(x => x with { AppName = string.IsNullOrWhiteSpace(t) ? null : t.Trim() }));
        return Studio.Setting(_p, "App", "Shown while this app (by its NotchFlow app name) is running.", box);
    }

    private StackPanel ClockGroup(ClockOptions k, Action rebuild)
    {
        void C(Func<ClockOptions, ClockOptions> f) => _editOptions(o => o with { Clock = f(o.Clock) });
        var zones = new TextBox { Text = string.Join(", ", k.TimeZones), PlaceholderText = "Asia/Kolkata, Europe/London", Width = 200 };
        Studio.OnCommit(zones, t => C(x => x with { TimeZones = [.. t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] }));
        var date = new TextBox { Text = k.DateFormat, Width = 140 };
        Studio.OnCommit(date, t => C(x => x with { DateFormat = t }));
        var sep = new TextBox { Text = k.Separator, Width = 60, MaxLength = 2 };
        Studio.OnCommit(sep, t => C(x => x with { Separator = t.Length == 0 ? ":" : t }));
        var font = new TextBox { Text = k.FontFamily ?? string.Empty, PlaceholderText = "Theme font", Width = 160 };
        Studio.OnCommit(font, t => C(x => x with { FontFamily = string.IsNullOrWhiteSpace(t) ? null : t.Trim() }));
        var locale = new TextBox { Text = k.Locale, Width = 150, PlaceholderText = "System locale" };
        Studio.OnCommit(locale, t => C(x => x with { Locale = t.Trim() }));
        var zone = new TextBox { Text = k.Zone, Width = 180, PlaceholderText = "Local time" };
        Studio.OnCommit(zone, t => C(x => x with { Zone = t.Trim() }));
        var custom = new TextBox { Text = k.CustomIcon, Width = 80, MaxLength = 4 };
        Studio.OnCommit(custom, t => C(x => x with { CustomIcon = t }));

        var items = new List<UIElement>
        {
            Studio.Setting(_p, "Clock design", "Preview all designs live in the Design gallery tab.",
                Studio.Choice(Studio.EnumOptions<ClockStyle>(), k.Style, v => { C(x => x with { Style = v }); rebuild(); }, 170)),
            Studio.Setting(_p, "24-hour time", null, Studio.Toggle(k.Use24Hour, v => C(x => x with { Use24Hour = v }))),
            Studio.Setting(_p, "Seconds", null, Studio.Toggle(k.ShowSeconds, v => C(x => x with { ShowSeconds = v }))),
            Studio.Setting(_p, "AM / PM", null, Studio.Toggle(k.ShowPeriod, v => C(x => x with { ShowPeriod = v }))),
            Studio.Setting(_p, "Date", null, Studio.Toggle(k.ShowDate, v => C(x => x with { ShowDate = v }))),
            Studio.Setting(_p, "Weekday", null, Studio.Toggle(k.ShowWeekday, v => C(x => x with { ShowWeekday = v }))),
        };

        // Design-specific customization controls
        if (k.Style == ClockStyle.Analog)
        {
            items.Add(Studio.Setting(_p, "Smooth second hand", null, Studio.Toggle(k.ShowSmoothSeconds, v => C(x => x with { ShowSmoothSeconds = v }))));
            items.Add(Studio.Setting(_p, "Glass reflection", null, Studio.Toggle(k.ShowGlassReflection, v => C(x => x with { ShowGlassReflection = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Dial colour", _p), Studio.Swatches(_p, k.FaceColorHex, ["#4F249E", "#1D4ED8", "#0F766E", "#9F1239", "#18181B"], v => C(x => x with { FaceColorHex = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Hands colour", _p), Studio.Swatches(_p, k.HandColorHex, ["#F8FAFF", "#FDE047", "#38BDF8", "#F472B6", "#34D399"], v => C(x => x with { HandColorHex = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Markers colour", _p), Studio.Swatches(_p, k.MarkerColorHex, ["#E8EEFF", "#94A3B8", "#C4B5FD", "#67E8F9", "#FCD34D"], v => C(x => x with { MarkerColorHex = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Outer bezel", _p), Studio.Swatches(_p, k.BackgroundColorHex, ["#0B0D17", "#111827", "#1E1B4B", "#0F172A", "#1C1917"], v => C(x => x with { BackgroundColorHex = v }))));
        }
        else if (k.Style == ClockStyle.Orbital)
        {
            items.Add(Studio.Setting(_p, "Atmospheric glow", null, Studio.Toggle(k.ShowOrbitalGlow, v => C(x => x with { ShowOrbitalGlow = v }))));
            items.Add(Studio.Setting(_p, "Stars & particles", null, Studio.Toggle(k.ShowParticles, v => C(x => x with { ShowParticles = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Secondary orbital accent", _p), Studio.Swatches(_p, k.SecondaryAccentHex, Studio.AccentSwatches, v => C(x => x with { SecondaryAccentHex = v }))));
        }
        else if (k.Style == ClockStyle.Flip)
        {
            items.Add(Ui.Column(Ui.S1, Ui.Label("Card background", _p), Studio.Swatches(_p, k.BackgroundColorHex, ["#14151C", "#1F2430", "#1E1B4B", "#18181B", "#0F172A"], v => C(x => x with { BackgroundColorHex = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Digit colour", _p), Studio.Swatches(_p, k.HandColorHex, ["#E6E8F0", "#FFFFFF", "#FCD34D", "#67E8F9", "#F472B6"], v => C(x => x with { HandColorHex = v }))));
        }
        else if (k.Style == ClockStyle.Developer)
        {
            items.Add(Studio.Setting(_p, "Terminal palette", null, Studio.Choice(Studio.EnumOptions<DeveloperClockVariant>(), k.DeveloperVariant, v => { C(x => x with { DeveloperVariant = v }); rebuild(); }, 160)));
            items.Add(Studio.Setting(_p, "Segmented digital display", null, Studio.Toggle(k.SegmentedDigits, v => C(x => x with { SegmentedDigits = v }))));
            items.Add(Studio.Setting(_p, "System uptime", null, Studio.Toggle(k.ShowSystemUptime, v => C(x => x with { ShowSystemUptime = v }))));
            if (k.DeveloperVariant == DeveloperClockVariant.Custom)
            {
                items.Add(Ui.Column(Ui.S1, Ui.Label("Custom ink colour", _p), Studio.Swatches(_p, k.HandColorHex, Studio.AccentSwatches, v => C(x => x with { HandColorHex = v }))));
            }
            items.Add(Ui.Column(Ui.S1, Ui.Label("Terminal background", _p), Studio.Swatches(_p, k.BackgroundColorHex, ["#111315", "#0A0E14", "#0C1410", "#16120B", "#000000"], v => C(x => x with { BackgroundColorHex = v }))));
        }
        else if (k.Style == ClockStyle.Gradient)
        {
            items.Add(Studio.Setting(_p, "Animate gradient", null, Studio.Toggle(k.AnimateGradient, v => C(x => x with { AnimateGradient = v }))));
            items.Add(Ui.Column(Ui.S1, Ui.Label("Secondary gradient stop", _p), Studio.Swatches(_p, k.SecondaryAccentHex, Studio.AccentSwatches, v => C(x => x with { SecondaryAccentHex = v }))));
        }
        else if (k.Style == ClockStyle.Celestial)
        {
            items.Add(Studio.Setting(_p, "Daylight-aware sky", "Switches sun and moon scenes using your location's day/night state.", Studio.Toggle(k.DaylightAware, v => C(x => x with { DaylightAware = v }))));
        }
        else if (k.Style == ClockStyle.Weather)
        {
            items.Add(Studio.Setting(_p, "Arrangement", null, Studio.Choice(Studio.EnumOptions<ClockWeatherOrder>(), k.CombinedOrder, v => C(x => x with { CombinedOrder = v }), 160)));
            items.Add(Studio.Setting(_p, "Show clock", null, Studio.Toggle(k.CombinedShowClock, v => C(x => x with { CombinedShowClock = v }))));
            items.Add(Studio.Setting(_p, "Show weather", null, Studio.Toggle(k.CombinedShowWeather, v => C(x => x with { CombinedShowWeather = v }))));
            items.Add(Studio.Setting(_p, "Show daily high / low", null, Studio.Toggle(k.CombinedShowHighLow, v => C(x => x with { CombinedShowHighLow = v }))));
        }

        items.AddRange([
            Studio.Setting(_p, "Fit idle clock", null, Studio.Toggle(k.AutoWidth, v => C(x => x with { AutoWidth = v }))),
            Studio.Setting(_p, "Compact font size", null, Studio.Range(10, 24, k.CompactSize, 1, v => C(x => x with { CompactSize = v }), 140)),
            Studio.Setting(_p, "Clock icon", null, Studio.Choice(Studio.EnumOptions<ClockIcon>(), k.Icon, v => C(x => x with { Icon = v }), 140)),
            Studio.Setting(_p, "Custom symbol", null, custom),
            Studio.Setting(_p, "Icon position", null, Studio.Choice(Studio.EnumOptions<ClockIconPosition>(), k.IconPosition, v => C(x => x with { IconPosition = v }), 140)),
            Studio.Setting(_p, "Gap", null, Studio.Range(0, 18, k.Gap, 1, v => C(x => x with { Gap = v }), 140)),
            Studio.Setting(_p, "Header icon", null, Studio.Toggle(k.ShowIcon, v => C(x => x with { ShowIcon = v }))),
            Studio.Setting(_p, "Time zone", "Windows or IANA ID. Invalid IDs use local time.", zone),
            Studio.Setting(_p, "Locale", "For example en-IN", locale),
            Studio.Setting(_p, "Leading zero", null, Studio.Toggle(k.LeadingZero, v => C(x => x with { LeadingZero = v }))),
            Studio.Setting(_p, "Separator", null, sep),
            Studio.Setting(_p, "Date format", ".NET format, e.g. dddd d MMMM", date),
            Studio.Setting(_p, "Time size", null, Studio.Range(18, 72, k.TimeSize, 1, v => C(x => x with { TimeSize = v }), 150)),
            Studio.Setting(_p, "Seconds size", null, Studio.Range(10, 40, k.SecondsSize, 1, v => C(x => x with { SecondsSize = v }), 150)),
            Studio.Setting(_p, "Weight", null, Studio.Choice(Studio.EnumOptions<FontWeightKind>(), k.Weight, v => C(x => x with { Weight = v }), 140)),
            Studio.Setting(_p, "Letter spacing", null, Studio.Range(-40, 200, k.LetterSpacing, 10, v => C(x => x with { LetterSpacing = v }), 150)),
            Studio.Setting(_p, "Alignment", null, Studio.Choice(Studio.EnumOptions<ClockAlignment>(), k.Alignment, v => C(x => x with { Alignment = v }), 140)),
            Studio.Setting(_p, "Font", "Falls back to the theme font if not installed.", font),
            Studio.Setting(_p, "Time zones", "IANA or Windows ids, comma separated. Used by Developer, World & Dual styles.", zones),
        ]);

        return Group("Clock", [.. items]);
    }

    private StackPanel MediaGroup(MediaOptions m)
    {
        void M(Func<MediaOptions, MediaOptions> f) => _editOptions(o => o with { Media = f(o.Media) });
        return Group("Media player",
            Studio.Setting(_p, "Keep paused media", null, Studio.Toggle(m.KeepPaused, v => M(x => x with { KeepPaused = v }))),
            Studio.Setting(_p, "Pause timeout (seconds)", "0 returns immediately unless kept or pinned.", Studio.Range(0, 120, m.PauseSeconds, 1, v => M(x => x with { PauseSeconds = v }), 150)),
            Studio.Setting(_p, "Artwork opacity", null, Studio.Range(0, 1, m.ArtworkOpacity, 0.05, v => M(x => x with { ArtworkOpacity = v }), 150)),
            Studio.Setting(_p, "Artwork on right", "Detailed layout", Studio.Toggle(m.ArtworkRight, v => M(x => x with { ArtworkRight = v }))),
            Studio.Setting(_p, "Album", null, Studio.Toggle(m.ShowAlbum, v => M(x => x with { ShowAlbum = v }))),
            Studio.Setting(_p, "Layout preset", null, Studio.Choice(Studio.EnumOptions<MediaLayoutPreset>(), m.Layout, v => M(x => x with { Layout = v }), 170)),
            Studio.Setting(_p, "Show artwork", null, Studio.Toggle(m.ShowArtwork, v => M(x => x with { ShowArtwork = v }))),
            Studio.Setting(_p, "Artwork size", null, Studio.Range(48, 200, m.ArtworkSize, 4, v => M(x => x with { ArtworkSize = v }), 150)),
            Studio.Setting(_p, "Artwork shape", null, Studio.Choice(Studio.EnumOptions<ArtworkShape>(), m.ArtworkShape, v => M(x => x with { ArtworkShape = v }), 140)),
            Studio.Setting(_p, "Artwork-tinted background", "Subtle, keeps text contrast.", Studio.Toggle(m.ArtworkBackground, v => M(x => x with { ArtworkBackground = v }))),
            Studio.Setting(_p, "Title size", null, Studio.Range(12, 24, m.TitleSize, 0.5, v => M(x => x with { TitleSize = v }), 150)),
            Studio.Setting(_p, "Title weight", null, Studio.Choice(Studio.EnumOptions<FontWeightKind>(), m.TitleWeight, v => M(x => x with { TitleWeight = v }), 140)),
            Studio.Setting(_p, "Single-line titles", "Long titles are trimmed with … instead of wrapping to two lines.", Studio.Toggle(m.Marquee, v => M(x => x with { Marquee = v }))),
            Studio.Setting(_p, "Progress", "Wave is a decorative playback animation.", Studio.Choice(Studio.EnumOptions<ProgressStyle>(), m.Progress, v => M(x => x with { Progress = v }), 140)),
            Studio.Setting(_p, "Control size", null, Studio.Range(28, 56, m.ControlSize, 2, v => M(x => x with { ControlSize = v }), 150)),
            Studio.Setting(_p, "Playback bars", null, Studio.Toggle(m.ShowWaveform, v => M(x => x with { ShowWaveform = v }))),
            Studio.Setting(_p, "Source app name", null, Studio.Toggle(m.ShowSourceIcon, v => M(x => x with { ShowSourceIcon = v }))));
    }
}
