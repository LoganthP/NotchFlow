using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Settings;

/// <summary>A rail destination.</summary>
public sealed record StudioDestination(string Tag, string Label, string Glyph, string Group);

/// <summary>
/// The Settings Studio navigation rail. Real buttons (keyboard and screen-reader accessible) with grouped headings,
/// an indicator bar that slides to the selection, and a collapse toggle that leaves icons only.
/// </summary>
public sealed partial class StudioRail : UserControl
{
    private readonly UiPalette _p;
    private readonly StackPanel _items = new() { Spacing = 2 };
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TextBlock> _labels = [];
    private readonly Border _indicator;
    private readonly TranslateTransform _indicatorMove = new();
    private readonly Canvas _indicatorLayer = new() { Width = 3, IsHitTestVisible = false };
    private bool _collapsed;
    private string? _selected;

    public StudioRail(UiPalette p, IReadOnlyList<StudioDestination> destinations)
    {
        _p = p;
        _indicator = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(2), Background = p.Accent, RenderTransform = _indicatorMove, Opacity = 0 };
        _indicatorLayer.Children.Add(_indicator);

        var toggle = Ui.IconButton("\uE700", "Collapse navigation", p, Toggle, 36, 14);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        toggle.Margin = new Thickness(4, 0, 0, 8);

        string? group = null;
        foreach (var d in destinations)
        {
            if (d.Group != group)
            {
                group = d.Group;
                var heading = Ui.Text(d.Group.ToUpperInvariant(), 10, p.TextSecondary, FontWeights.SemiBold);
                heading.CharacterSpacing = 80;
                heading.Margin = new Thickness(14, _items.Children.Count == 0 ? 0 : 14, 0, 4);
                _labels.Add(heading);
                _items.Children.Add(heading);
            }
            var label = Ui.Text(d.Label, 13, p.Text);
            _labels.Add(label);
            var content = Ui.Row(Ui.S3, Ui.Icon(d.Glyph, 15, p.TextSecondary), label);
            var b = new Button
            {
                Content = content,
                Tag = d.Tag,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8, 12, 8),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
            };
            AutomationProperties.SetName(b, d.Label);
            ToolTipService.SetToolTip(b, d.Label);
            b.Click += (_, _) => Navigate?.Invoke(d.Tag);
            _buttons[d.Tag] = b;
            _items.Children.Add(b);
        }

        var grid = new Grid { ColumnSpacing = 0 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_items, 1);
        grid.Children.Add(_indicatorLayer);
        grid.Children.Add(_items);

        Content = Ui.Column(0, toggle, new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Width = 216;
        SizeChanged += (_, _) => MoveIndicator(animate: false);
    }

    public event Action<string>? Navigate;

    public event Action<bool>? CollapsedChanged;

    public bool IsCollapsed => _collapsed;

    public void Select(string tag)
    {
        _selected = tag;
        foreach (var (key, b) in _buttons)
        {
            var on = string.Equals(key, tag, StringComparison.OrdinalIgnoreCase);
            b.Background = on ? _p.AccentSoft : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            if (b.Content is StackPanel { Children: [FontIcon icon, ..] })
            {
                icon.Foreground = on ? _p.Accent : _p.TextSecondary;
            }
            AutomationProperties.SetItemStatus(b, on ? "Selected" : string.Empty);
        }
        MoveIndicator(animate: true);
    }

    public void SetCollapsed(bool collapsed)
    {
        if (_collapsed == collapsed && Math.Abs(Width - (collapsed ? 64 : 216)) < 1)
        {
            return;
        }
        _collapsed = collapsed;
        foreach (var l in _labels)
        {
            l.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }
        var target = collapsed ? 64.0 : 216.0;
        if (StudioMotion.Reduced || !IsLoaded)
        {
            Width = target;
        }
        else
        {
            var anim = new DoubleAnimation
            {
                To = target,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 },
                EnableDependentAnimation = true,
            };
            Storyboard.SetTarget(anim, this);
            Storyboard.SetTargetProperty(anim, "Width");
            var sb = new Storyboard();
            sb.Children.Add(anim);
            sb.Begin();
        }
        CollapsedChanged?.Invoke(collapsed);
    }

    private void Toggle() => SetCollapsed(!_collapsed);

    private void MoveIndicator(bool animate)
    {
        if (_selected is null || !_buttons.TryGetValue(_selected, out var b) || b.ActualHeight <= 0)
        {
            return;
        }
        var y = b.TransformToVisual(_items).TransformPoint(default).Y + ((b.ActualHeight - _indicator.Height) / 2);
        _indicator.Opacity = 1;
        if (!animate || StudioMotion.Reduced)
        {
            _indicatorMove.Y = y;
            return;
        }
        var anim = new DoubleAnimation
        {
            To = y,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 },
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(anim, _indicatorMove);
        Storyboard.SetTargetProperty(anim, "Y");
        var sb = new Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }
}

/// <summary>Studio-wide motion switch (reduced motion turns page and indicator animation off).</summary>
public static class StudioMotion
{
    public static bool Reduced { get; set; }

    /// <summary>Short fade-and-rise reveal for a page. No delay, interruptible, skipped under reduced motion.</summary>
    public static void Reveal(UIElement e)
    {
        if (Reduced)
        {
            return;
        }
        var t = new TranslateTransform { Y = 8 };
        e.RenderTransform = t;
        e.Opacity = 0;
        var sb = new Storyboard();
        var fade = new DoubleAnimation { To = 1, Duration = TimeSpan.FromMilliseconds(180) };
        Storyboard.SetTarget(fade, e);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var rise = new DoubleAnimation { To = 0, Duration = TimeSpan.FromMilliseconds(240), EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 } };
        Storyboard.SetTarget(rise, t);
        Storyboard.SetTargetProperty(rise, "Y");
        sb.Children.Add(fade);
        sb.Children.Add(rise);
        sb.Begin();
    }
}

/// <summary>Reusable Studio components built on native, accessible primitives.</summary>
public static class Studio
{
    /// <summary>Page heading: crisp 24px title with an optional one-line description.</summary>
    public static StackPanel PageHeader(string title, string? description, UiPalette p, UIElement? actions = null)
    {
        var t = Ui.Text(title, 24, p.Text, FontWeights.SemiBold);
        var head = actions is null ? (UIElement)t : Ui.Grid2(t, actions);
        var col = Ui.Column(Ui.S1, head);
        if (description is not null)
        {
            col.Children.Add(Ui.Text(description, 13, p.TextSecondary, wrap: true, maxLines: 3));
        }
        col.Margin = new Thickness(0, 8, 0, 4);
        return col;
    }

    public static TextBlock SectionTitle(string text, UiPalette p) => Ui.Text(text, 18, p.Text, FontWeights.SemiBold);

    /// <summary>Bento card with optional title, glyph and trailing element.</summary>
    public static Border Card(UiPalette p, string? title, UIElement body, string? glyph = null, UIElement? trailing = null, Brush? accent = null)
    {
        var col = Ui.Column(Ui.S3);
        if (title is not null)
        {
            var heading = Ui.Text(title, 15, p.Text, FontWeights.SemiBold, wrap: true, maxLines: 4);
            UIElement left = heading;
            if (glyph is not null)
            {
                var line = new Grid { ColumnSpacing = Ui.S2 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.Children.Add(Ui.Icon(glyph, 15, accent ?? p.Accent));
                Grid.SetColumn(heading, 1);
                line.Children.Add(heading);
                left = line;
            }
            col.Children.Add(trailing is null ? left : Ui.Grid2(left, trailing));
        }
        col.Children.Add(body);
        var card = Ui.Card(col, p, 18, StudioLayout.CardPadding, p.Surface);
        card.VerticalAlignment = VerticalAlignment.Top;
        if (p.IsLight)
        {
            card.BorderBrush = p.Stroke;
        }
        else
        {
            var topLit = new LinearGradientBrush { StartPoint = new global::Windows.Foundation.Point(0, 0), EndPoint = new global::Windows.Foundation.Point(0, 1) };
            topLit.GradientStops.Add(new GradientStop { Offset = 0.0, Color = global::Windows.UI.Color.FromArgb(42, 255, 255, 255) });
            topLit.GradientStops.Add(new GradientStop { Offset = 1.0, Color = global::Windows.UI.Color.FromArgb(14, 255, 255, 255) });
            card.BorderBrush = topLit;
        }
        card.BorderThickness = new Thickness(1);
        Hover(card, p);
        return card;
    }

    /// <summary>Subtle hover elevation: the border brightens; no layout shift.</summary>
    public static void Hover(Border b, UiPalette p)
    {
        var normal = b.BorderBrush;
        b.PointerEntered += (_, _) => b.BorderBrush = p.StrokeStrong;
        b.PointerExited += (_, _) => b.BorderBrush = normal;
    }

    /// <summary>
    /// Responsive bento grid: lays children in as many columns as fit (min column width), each child optionally spanning.
    /// Re-flows immediately on resize and initial load so narrow windows get fewer columns instead of clipped cards.
    /// </summary>
    public static Grid Bento(double minColumn, params (UIElement Element, int Span)[] items)
    {
        var grid = new Grid { ColumnSpacing = StudioLayout.CardSpacing, RowSpacing = StudioLayout.CardSpacing };
        var lastCols = -1;
        void Flow(double width)
        {
            if (width <= 0)
            {
                return;
            }
            var cols = Math.Max(1, (int)((width + StudioLayout.CardSpacing) / (minColumn + StudioLayout.CardSpacing)));
            if (cols == lastCols)
            {
                return;
            }
            lastCols = cols;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (var i = 0; i < cols; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            }
            int row = 0, col = 0;
            foreach (var (e, span) in items)
            {
                var s = Math.Min(span, cols);
                if (col + s > cols)
                {
                    row++;
                    col = 0;
                }
                while (grid.RowDefinitions.Count <= row)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                Grid.SetRow((FrameworkElement)e, row);
                Grid.SetColumn((FrameworkElement)e, col);
                Grid.SetColumnSpan((FrameworkElement)e, s);
                col += s;
            }
        }
        foreach (var (e, _) in items)
        {
            grid.Children.Add(e);
        }
        grid.Loaded += (_, _) => Flow(grid.ActualWidth > 0 ? grid.ActualWidth : 900);
        grid.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1)
            {
                Flow(e.NewSize.Width);
            }
        };
        Flow(900);
        return grid;
    }

    /// <summary>
    /// Independent flowing columns (masonry): shorter cards tuck cleanly beneath shorter neighbors
    /// with zero wasted row-height gaps while preserving logical reading order.
    /// </summary>
    public static Grid Masonry(double minColumn, params UIElement[] items)
    {
        var grid = new Grid { ColumnSpacing = StudioLayout.CardSpacing, VerticalAlignment = VerticalAlignment.Top };
        var lastCols = -1;
        void Flow(double width)
        {
            if (width <= 0)
            {
                return;
            }
            var cols = Math.Clamp((int)((width + StudioLayout.CardSpacing) / (minColumn + StudioLayout.CardSpacing)), 1, Math.Max(1, Math.Min(3, items.Length)));
            if (cols == lastCols)
            {
                return;
            }
            lastCols = cols;
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            var stacks = new StackPanel[cols];
            for (var i = 0; i < cols; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                stacks[i] = new StackPanel { Spacing = StudioLayout.CardSpacing, VerticalAlignment = VerticalAlignment.Top };
                Grid.SetColumn(stacks[i], i);
                grid.Children.Add(stacks[i]);
            }
            // Detach all items from prior StackPanels cleanly before redistributing.
            for (var i = 0; i < items.Length; i++)
            {
                stacks[i % cols].Children.Add(items[i]);
            }
        }
        grid.Loaded += (_, _) => Flow(grid.ActualWidth > 0 ? grid.ActualWidth : 900);
        grid.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1)
            {
                Flow(e.NewSize.Width);
            }
        };
        Flow(780);
        return grid;
    }

    /// <summary>
    /// Balanced responsive gallery grid: chooses a column count from <paramref name="candidateColumns"/>
    /// (highest first) so cards fill rows cleanly without orphan single-card trailing rows.
    /// If the final row still has one lone item and <paramref name="spanLastWhenOrphan"/> is true, it spans cleanly.
    /// </summary>
    public static Grid BalancedGrid(double minItemWidth, int[] candidateColumns, bool spanLastWhenOrphan, params UIElement[] items)
    {
        var grid = new Grid { ColumnSpacing = StudioLayout.CardSpacing, RowSpacing = StudioLayout.CardSpacing };
        var lastCols = -1;
        void Flow(double width)
        {
            if (width <= 0 || items.Length == 0)
            {
                return;
            }
            var maxFit = Math.Max(1, (int)((width + StudioLayout.CardSpacing) / (minItemWidth + StudioLayout.CardSpacing)));
            var cols = 1;
            foreach (var c in candidateColumns)
            {
                if (c <= maxFit && c <= items.Length)
                {
                    cols = c;
                    break;
                }
            }
            if (cols == lastCols)
            {
                return;
            }
            lastCols = cols;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (var i = 0; i < cols; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            }
            var rows = (int)Math.Ceiling(items.Length / (double)cols);
            for (var r = 0; r < rows; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            for (var i = 0; i < items.Length; i++)
            {
                var r = i / cols;
                var c = i % cols;
                var isOrphanLast = spanLastWhenOrphan && i == items.Length - 1 && c == 0 && cols > 1;
                var fe = (FrameworkElement)items[i];
                fe.HorizontalAlignment = HorizontalAlignment.Stretch;
                fe.VerticalAlignment = VerticalAlignment.Stretch;
                Grid.SetRow(fe, r);
                Grid.SetColumn(fe, c);
                Grid.SetColumnSpan(fe, isOrphanLast ? cols : 1);
            }
        }
        foreach (var item in items)
        {
            grid.Children.Add(item);
        }
        grid.Loaded += (_, _) => Flow(grid.ActualWidth > 0 ? grid.ActualWidth : 900);
        grid.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1)
            {
                Flow(e.NewSize.Width);
            }
        };
        Flow(780);
        return grid;
    }

    /// <summary>True wrapping horizontal layout panel for pills, buttons, checkboxes, and swatches — never clips horizontally.</summary>
    public static Panel Wrap(double hSpacing = 8, double vSpacing = 8, params UIElement[] items)
    {
        var panel = new WrapPanel { HorizontalSpacing = hSpacing, VerticalSpacing = vSpacing };
        foreach (var item in items)
        {
            panel.Children.Add(item);
        }
        return panel;
    }

    /// <summary>Segmented control: a row of radio-like toggle buttons with one selected.</summary>
    public static StackPanel Segmented<T>(UiPalette p, string name, IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> changed)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Padding = new Thickness(3) };
        var host = new Border { Child = row, CornerRadius = new CornerRadius(10), Background = p.Interactive };
        var buttons = new List<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>();
        foreach (var (value, label) in options)
        {
            var b = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
            {
                Content = label,
                IsChecked = EqualityComparer<T>.Default.Equals(value, selected),
                FontSize = 12,
                Padding = new Thickness(12, 5, 12, 5),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(0),
                MinWidth = 0,
            };
            AutomationProperties.SetName(b, $"{name}: {label}");
            var v = value;
            b.Click += (_, _) =>
            {
                foreach (var other in buttons)
                {
                    other.IsChecked = ReferenceEquals(other, b);
                }
                changed(v);
            };
            buttons.Add(b);
            row.Children.Add(b);
        }
        return new StackPanel { Children = { host }, HorizontalAlignment = HorizontalAlignment.Left };
    }

    /// <summary>Labelled setting: label + helper on the left, control on the right. Wraps under on narrow widths.</summary>
    public static Grid Setting(UiPalette p, string label, string? help, UIElement control)
    {
        var text = Ui.Column(2, Ui.Text(label, 13, p.Text, wrap: true, maxLines: 2));
        if (help is not null)
        {
            text.Children.Add(Ui.Text(help, 12, p.TextSecondary, wrap: true, maxLines: 3));
        }
        var g = Ui.Grid2(text, control);
        g.ColumnSpacing = Ui.S4;
        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(fe, label);
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.SizeChanged += (_, args) =>
            {
                var ctrlW = double.IsNaN(fe.Width) ? Math.Max(60, fe.DesiredSize.Width) : fe.Width;
                var stack = args.NewSize.Width < ctrlW + 170;
                Grid.SetColumn(fe, stack ? 0 : 1);
                Grid.SetRow(fe, stack ? 1 : 0);
                Grid.SetColumnSpan(fe, stack ? 2 : 1);
                Grid.SetColumnSpan(text, stack ? 2 : 1);
                fe.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                g.RowSpacing = stack ? 8 : 0;
            };
        }
        return g;
    }

    public static ToggleSwitch Toggle(bool on, Action<bool> changed)
    {
        // Keep the switch's own minimum width: with MinWidth = 0 an Auto column sized it to nothing, so the knob drew
        // outside its bounds and could not be clicked.
        var t = new ToggleSwitch { IsOn = on, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 48, Width = 48 };
        t.Toggled += (_, _) => changed(t.IsOn);
        return t;
    }

    public static Slider Range(double min, double max, double value, double step, Action<double> changed, double width = 180)
    {
        var s = new Slider { Minimum = min, Maximum = max, StepFrequency = step, Value = Math.Clamp(value, min, max), Width = width };
        s.ValueChanged += (_, e) => changed(e.NewValue);
        return s;
    }

    public static NumberBox Stepper(double min, double max, double value, double step, Action<double> changed)
    {
        var n = new NumberBox
        {
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            Value = Math.Clamp(value, min, max),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Width = 130,
            ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
        };
        n.ValueChanged += (_, e) =>
        {
            if (!double.IsNaN(e.NewValue))
            {
                changed(e.NewValue);
            }
        };
        return n;
    }

    public static ComboBox Choice<T>(IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> changed, double width = 200)
    {
        var c = new ComboBox { Width = width, MinWidth = 0 };
        foreach (var (v, l) in options)
        {
            c.Items.Add(new ComboBoxItem { Content = l, Tag = v });
            if (EqualityComparer<T>.Default.Equals(v, selected))
            {
                c.SelectedIndex = c.Items.Count - 1;
            }
        }
        c.SelectionChanged += (_, _) =>
        {
            if (c.SelectedIndex >= 0 && c.SelectedIndex < options.Count)
            {
                var picked = options[c.SelectedIndex].Value;
                if (c.DispatcherQueue is { } dq)
                {
                    dq.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                        Widgets.UiGuard.Run(() => changed(picked), "choice selection"));
                }
                else
                {
                    changed(picked);
                }
            }
        };
        return c;
    }

    public static IReadOnlyList<(T, string)> EnumOptions<T>() where T : struct, Enum =>
        [.. Enum.GetValues<T>().Select(v => (v, Humanize(v.ToString())))];

    public static string Humanize(string s)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1]))
            {
                sb.Append(' ');
                sb.Append(char.ToLowerInvariant(s[i]));
            }
            else
            {
                sb.Append(s[i]);
            }
        }
        return sb.ToString();
    }

    /// <summary>Colour swatches plus a hex box. Invalid hex is flagged (in words) and not applied.</summary>
    public static StackPanel Swatches(UiPalette p, string? current, IReadOnlyList<string> swatches, Action<string?> changed, bool allowDefault = true)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var box = new TextBox { Text = current ?? string.Empty, PlaceholderText = "#RRGGBB", Width = 100, FontSize = 12 };
        var error = Ui.Text("", 11, p.Error);
        if (allowDefault)
        {
            var reset = new Button { Content = "Auto", FontSize = 11, Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(12) };
            AutomationProperties.SetName(reset, "Use default colour");
            reset.Click += (_, _) => { box.Text = string.Empty; changed(null); };
            row.Children.Add(reset);
        }
        foreach (var hex in swatches)
        {
            var sw = new Button
            {
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                Background = UiPalette.Hex(hex),
                BorderBrush = string.Equals(hex, current, StringComparison.OrdinalIgnoreCase) ? p.Text : p.Stroke,
                BorderThickness = new Thickness(2),
            };
            AutomationProperties.SetName(sw, "Colour " + hex);
            ToolTipService.SetToolTip(sw, hex);
            var h = hex;
            sw.Click += (_, _) => { box.Text = h; changed(h); };
            row.Children.Add(sw);
        }
        var lastValue = box.Text;
        box.LostFocus += (_, _) =>
        {
            if (box.Text == lastValue)
            {
                return;
            }
            lastValue = box.Text;
            var t = box.Text.Trim();
            if (t.Length == 0)
            {
                error.Text = string.Empty;
                changed(null);
                return;
            }
            try
            {
                _ = Core.Theming.ColorToken.FromHex(t);
                error.Text = string.Empty;
                changed(t.StartsWith('#') ? t : "#" + t);
            }
            catch (FormatException)
            {
                error.Text = "Not a valid colour (use #RRGGBB)";
            }
        };
        row.Children.Add(box);
        return Ui.Column(2, row, error);
    }

    public static readonly IReadOnlyList<string> AccentSwatches = ["#A78BFA", "#60A5FA", "#34D399", "#F472B6", "#FBBF24", "#22D3EE", "#FB7185", "#F4F5FA"];

    /// <summary>Clickable card with a selected state (theme, motion or layout presets).</summary>
    public static Button PresetCard(UiPalette p, UIElement preview, string title, string? caption, bool selected, Action click, double width = 200)
    {
        var col = Ui.Column(Ui.S2, preview, Ui.Text(title, 13, p.Text, FontWeights.SemiBold));
        if (caption is not null)
        {
            col.Children.Add(Ui.Text(caption, 11.5, p.TextSecondary, wrap: true, maxLines: 4));
        }
        var b = new Button
        {
            Content = col,
            Width = width,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(14),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            Background = p.Surface,
            BorderBrush = selected ? p.Accent : p.Stroke,
            BorderThickness = new Thickness(selected ? 2 : 1),
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        AutomationProperties.SetName(b, title + (selected ? ", selected" : string.Empty));
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Wraps cards in a horizontally flowing panel.</summary>
    public static VariableSizedWrapGrid Flow(double itemWidth, double itemHeight, IEnumerable<UIElement> items)
    {
        var w = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = itemWidth, ItemHeight = itemHeight };
        foreach (var i in items)
        {
            if (i is FrameworkElement fe)
            {
                fe.Margin = new Thickness(0, 0, Ui.S3, Ui.S3);
            }
            w.Children.Add(i);
        }
        return w;
    }

    /// <summary>
    /// Commits a text box when it loses focus or Enter is pressed, and only if the text actually changed. Saving on
    /// every focus change would rebuild pages under the pointer and swallow the click that moved the focus.
    /// </summary>
    public static void OnCommit(TextBox box, Action<string> commit)
    {
        var last = box.Text;
        void Commit()
        {
            if (box.Text != last)
            {
                last = box.Text;
                commit(box.Text);
            }
        }
        box.LostFocus += (_, _) => Commit();
        OnEnter(box, Commit);
    }

    public static void OnEnter(TextBox box, Action action) =>
        box.KeyDown += (_, e) =>
        {
            if (e.Key == global::Windows.System.VirtualKey.Enter)
            {
                action();
                e.Handled = true;
            }
        };
}

/// <summary>Centralized Settings Studio responsive layout tokens (DIPs).</summary>
public static class StudioLayout
{
    public const double PagePadding = 24;
    public const double CardSpacing = 16;
    public const double CardPadding = 20;
    public const double ControlSpacing = 10;
    public const double SectionSpacing = 24;
    public const double MinControlHeight = 36;
}

/// <summary>Lightweight native WinUI 3 wrapping panel for pills, buttons, checkboxes, and swatches.</summary>
public sealed partial class WrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 8;
    public double VerticalSpacing { get; set; } = 8;

    protected override global::Windows.Foundation.Size MeasureOverride(global::Windows.Foundation.Size availableSize)
    {
        var maxW = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0 ? 10000 : availableSize.Width;
        double x = 0, y = 0, rowH = 0, usedW = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new global::Windows.Foundation.Size(maxW, double.PositiveInfinity));
            var sz = child.DesiredSize;
            if (x > 0 && x + HorizontalSpacing + sz.Width > maxW)
            {
                usedW = Math.Max(usedW, x);
                x = 0;
                y += rowH + VerticalSpacing;
                rowH = 0;
            }
            if (x > 0) x += HorizontalSpacing;
            x += sz.Width;
            rowH = Math.Max(rowH, sz.Height);
        }
        usedW = Math.Max(usedW, x);
        return new global::Windows.Foundation.Size(usedW, y + rowH);
    }

    protected override global::Windows.Foundation.Size ArrangeOverride(global::Windows.Foundation.Size finalSize)
    {
        var maxW = finalSize.Width > 0 ? finalSize.Width : 10000;
        double x = 0, y = 0, rowH = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var sz = child.DesiredSize;
            if (x > 0 && x + HorizontalSpacing + sz.Width > maxW)
            {
                x = 0;
                y += rowH + VerticalSpacing;
                rowH = 0;
            }
            if (x > 0) x += HorizontalSpacing;
            child.Arrange(new global::Windows.Foundation.Rect(x, y, sz.Width, sz.Height));
            x += sz.Width;
            rowH = Math.Max(rowH, sz.Height);
        }
        return finalSize;
    }
}
