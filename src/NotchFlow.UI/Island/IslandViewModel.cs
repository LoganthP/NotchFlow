using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NotchFlow.Core;
using NotchFlow.Core.Activities;
using NotchFlow.Core.State;
using NotchFlow.Core.Theming;

namespace NotchFlow.UI.Island;

public sealed partial class ActionViewModel(ActivityAction action, Func<ActivityAction, Task> invoke) : ObservableObject
{
    public string Id => action.Id;
    public string Label => action.Label;
    public string Glyph => action.IconGlyph ?? "\uE10C";
    public bool IsEnabled => action.IsEnabled;

    [RelayCommand]
    private Task InvokeAsync() => invoke(action);
}

public sealed partial class IndicatorViewModel(Activity activity, Action<string> select) : ObservableObject
{
    public string Id => activity.Id;
    public string Glyph => activity.IconGlyph ?? "\uE946";
    public string Title => activity.Title;
    public double Progress => (activity.Progress ?? 0) * 100;
    public bool HasProgress => activity.Progress is not null;

    [RelayCommand]
    private void Select() => select(activity.Id);
}

/// <summary>Bindable state of the island content. The shape itself is driven by the motion host, not bindings.</summary>
public sealed partial class IslandViewModel : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string? _subtitle;
    [ObservableProperty] private bool _hasSubtitle;
    [ObservableProperty] private string _glyph = "\uE823";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _hasProgress;
    [ObservableProperty] private ImageSource? _artwork;
    [ObservableProperty] private bool _hasArtwork;
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isActiveOrExpanded;
    [ObservableProperty] private bool _showsVolumeSlider;
    [ObservableProperty] private bool _showsCompactBar;
    [ObservableProperty] private bool _showsTimerShortcuts;
    [ObservableProperty] private bool _hasSecondary;
    [ObservableProperty] private bool _hasActions;
    [ObservableProperty] private bool _isSafeMode;
    [ObservableProperty] private double _volumeLevel;
    [ObservableProperty] private Brush _surfaceBrush = new SolidColorBrush(Microsoft.UI.Colors.Black);
    [ObservableProperty] private Brush _surfaceElevatedBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 24, 24, 28));
    [ObservableProperty] private Brush _strokeBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(36, 255, 255, 255));
    [ObservableProperty] private Brush _textBrush = new SolidColorBrush(Microsoft.UI.Colors.White);
    [ObservableProperty] private Brush _secondaryTextBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 160, 164, 174));
    [ObservableProperty] private Brush _accentBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 124, 92, 255));
    [ObservableProperty] private string _fontFamily = "Segoe UI Variable Text";
    [ObservableProperty] private double _fontSize = 13;
    [ObservableProperty] private double _subtitleFontSize = 11.5;
    [ObservableProperty] private string _automationName = "NotchFlow";

    public ObservableCollection<ActionViewModel> Actions { get; } = [];
    public ObservableCollection<IndicatorViewModel> Secondary { get; } = [];

    public string? PrimaryId { get; private set; }
    public string? PrimaryModuleId { get; private set; }
    public ActivityCategory? PrimaryCategory { get; private set; }
    public string? ArtworkKey { get; private set; }

    public void ApplyTokens(DesignTokens t, ColorToken? artworkAccent, bool disableAdvancedEffects = false, ResolvedMaterial? material = null, bool useArtworkSurfaceTint = true)
    {
        var opacity = disableAdvancedEffects ? 1.0 : t.SurfaceOpacity;
        if (material is not null)
        {
            SurfaceBrush = Visuals.GlassMaterialRenderer.CreateSurfaceBrush(material, artworkAccent, useArtworkSurfaceTint && t.DynamicAccent);
            StrokeBrush = Visuals.GlassMaterialRenderer.CreatePerimeterStroke(material);
            SurfaceElevatedBrush = Visuals.GlassMaterialRenderer.CreateSubCardFill(material);
        }
        else
        {
            SurfaceBrush = new SolidColorBrush(ToColor(t.Surface.WithAlpha(opacity)));
            SurfaceElevatedBrush = new SolidColorBrush(ToColor(t.SurfaceElevated.WithAlpha(Math.Min(1.0, opacity + 0.08))));
            StrokeBrush = new SolidColorBrush(ToColor(t.Stroke));
        }
        TextBrush = new SolidColorBrush(ToColor(t.TextPrimary));
        SecondaryTextBrush = new SolidColorBrush(ToColor(t.TextSecondary));
        var accent = t.DynamicAccent && artworkAccent is { } a ? ThemeCatalog.LegibleAccent(a, t.Surface) : t.Accent;
        AccentBrush = new SolidColorBrush(ToColor(accent));
        FontFamily = t.FontFamily;
        FontSize = t.FontSize;
        SubtitleFontSize = Math.Max(10, t.FontSize - 1.5);
    }

    public void ApplyLayout(IslandLayout layout, Func<ActivityAction, string, Task> invoke, Action<string> selectPrimary, bool suppressVolumeUpdate = false)
    {
        IsExpanded = layout.State is IslandState.Expanded or IslandState.Interacting;
        IsActiveOrExpanded = IsExpanded || layout.State is IslandState.Active or IslandState.Notification;

        var p = layout.Primary;
        PrimaryId = p?.Id;
        PrimaryModuleId = p?.SourceModuleId;
        PrimaryCategory = p?.Category;
        Title = p?.Title ?? "NotchFlow";
        Subtitle = p?.Subtitle;
        HasSubtitle = !string.IsNullOrWhiteSpace(p?.Subtitle) && IsActiveOrExpanded;
        if (IsExpanded && layout.FocusedWidgetId is { } focusedId && Core.Widgets.WidgetCatalog.Find(focusedId) is { } focusedDesc)
        {
            Title = focusedDesc.Name;
            Glyph = focusedDesc.Glyph;
            HasSubtitle = false;
            ArtworkKey = focusedDesc.Id == Core.Widgets.WidgetCatalog.Media ? p?.ArtworkKey : null;
        }
        else if (IsExpanded && p?.Category is ActivityCategory.Media or ActivityCategory.Clock)
        {
            Title = p.Category == ActivityCategory.Media ? "Now playing" : "Clock";
            HasSubtitle = false;
            Glyph = p.IconGlyph ?? "\uE823";
        }
        else
        {
            Glyph = p?.IconGlyph ?? "\uE823";
        }

        var isVolume = p?.Category == ActivityCategory.Volume;
        var isBrightness = p?.Category == ActivityCategory.Brightness;
        HasProgress = p?.Progress is not null && !isVolume && !isBrightness;
        Progress = (p?.Progress ?? 0) * 100;
        ShowsVolumeSlider = isVolume && IsExpanded;
        ShowsCompactBar = (isVolume || isBrightness) && !IsExpanded && p?.Progress is not null;

        if (isVolume && !suppressVolumeUpdate)
        {
            VolumeLevel = Math.Round((p?.Progress ?? 0) * 100);
        }

        ShowsTimerShortcuts = IsExpanded && (p is null || p.Category == ActivityCategory.Clock);
        if (!(IsExpanded && layout.FocusedWidgetId is { } fId && fId != Core.Widgets.WidgetCatalog.Media))
        {
            ArtworkKey = p?.ArtworkKey;
        }
        AutomationName = p is null ? "NotchFlow" : $"{p.Title}{(string.IsNullOrWhiteSpace(p.Subtitle) ? string.Empty : ", " + p.Subtitle)}";

        SyncActions(p, invoke);
        SyncSecondary(layout.Secondary, selectPrimary);
    }

    public void SetArtwork(BitmapImage? image)
    {
        Artwork = image;
        HasArtwork = image is not null;
    }

    private void SyncActions(Activity? primary, Func<ActivityAction, string, Task> invoke)
    {
        var next = primary?.Actions ?? [];
        var same = Actions.Count == next.Count;
        if (same)
        {
            for (var i = 0; i < next.Count; i++)
            {
                if (Actions[i].Id != next[i].Id || Actions[i].Glyph != (next[i].IconGlyph ?? "\uE10C")
                    || Actions[i].Label != next[i].Label || Actions[i].IsEnabled != next[i].IsEnabled)
                {
                    same = false;
                    break;
                }
            }
        }
        if (!same)
        {
            Actions.Clear();
            if (primary is not null)
            {
                var moduleId = primary.SourceModuleId;
                foreach (var a in next)
                {
                    Actions.Add(new ActionViewModel(a, act => invoke(act, moduleId)));
                }
            }
        }
        HasActions = Actions.Count > 0;
    }

    private void SyncSecondary(IReadOnlyList<Activity> secondary, Action<string> selectPrimary)
    {
        var same = Secondary.Count == secondary.Count;
        if (same)
        {
            for (var i = 0; i < secondary.Count; i++)
            {
                if (Secondary[i].Id != secondary[i].Id || Secondary[i].Title != secondary[i].Title
                    || Math.Abs(Secondary[i].Progress - ((secondary[i].Progress ?? 0) * 100)) > 0.5)
                {
                    same = false;
                    break;
                }
            }
        }
        if (!same)
        {
            Secondary.Clear();
            foreach (var s in secondary)
            {
                Secondary.Add(new IndicatorViewModel(s, selectPrimary));
            }
        }
        HasSecondary = Secondary.Count > 0;
    }

    private static global::Windows.UI.Color ToColor(ColorToken c) => global::Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B);
}
