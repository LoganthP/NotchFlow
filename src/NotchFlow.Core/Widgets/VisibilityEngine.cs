namespace NotchFlow.Core.Widgets;

/// <summary>What the island knows about a widget right now.</summary>
public readonly record struct WidgetRuntime(
    bool ModuleEnabled,
    bool Available,
    bool HasActivity,
    double? Metric,
    string? UnavailableReason = null);

public enum WorkspaceSection
{
    Pinned,
    Layout,
    /// <summary>Enabled modules not in the current layout: always discoverable, never hidden away.</summary>
    More,
}

public sealed record WorkspaceEntry(WidgetDescriptor Descriptor, WidgetConfig Config, WidgetRuntime Runtime, WorkspaceSection Section);

public sealed record VisibilityContext(
    Func<string, WidgetRuntime> Runtime,
    ISet<string> RunningApps,
    bool Fullscreen,
    string? PrimaryWidgetId = null);

/// <summary>
/// Decides which widgets appear in the compact strip and the workspace. Pure and deterministic, so the rules
/// are unit-tested; the UI only renders the result.
/// </summary>
public static class VisibilityEngine
{
    /// <summary>Compact indicators: the profile's compact widgets, in order, filtered by rules, capped.</summary>
    public static IReadOnlyList<WorkspaceEntry> Compact(WorkspaceProfile profile, VisibilityContext ctx)
    {
        var result = new List<WorkspaceEntry>();
        foreach (var id in profile.CompactWidgets)
        {
            if (result.Count >= profile.MaxCompactIndicators)
            {
                break;
            }
            if (id == ctx.PrimaryWidgetId || WidgetCatalog.Find(id) is not { } d || !d.Supports(WidgetPresentation.Compact))
            {
                continue; // the primary activity is already shown in the island itself
            }
            var cfg = profile.ConfigFor(id);
            var rt = ctx.Runtime(id);
            if (rt.ModuleEnabled && rt.Available && IsVisible(cfg, rt, ctx))
            {
                result.Add(new WorkspaceEntry(d, cfg, rt, WorkspaceSection.Layout));
            }
        }
        return result;
    }

    /// <summary>
    /// Unified floating workspace entries: ONLY the widgets explicitly added by the user to the active profile,
    /// preserving pinned-first + user order and respecting visibility rules. Never injects unplaced modules.
    /// </summary>
    public static IReadOnlyList<WorkspaceEntry> UnifiedWorkspace(WorkspaceProfile profile, VisibilityContext ctx)
    {
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<WorkspaceEntry>();

        foreach (var id in profile.WorkspaceWidgets)
        {
            if (WidgetCatalog.Find(id) is not { } d || !placed.Add(id))
            {
                continue;
            }
            var cfg = profile.ConfigFor(id);
            var rt = ctx.Runtime(id);
            if (!rt.ModuleEnabled || cfg.Visibility == WidgetVisibilityRule.Hidden)
            {
                continue;
            }
            if (rt.Available && !IsVisible(cfg, rt, ctx))
            {
                continue;
            }
            entries.Add(new WorkspaceEntry(d, cfg, rt, cfg.Pinned ? WorkspaceSection.Pinned : WorkspaceSection.Layout));
        }

        return [.. entries.OrderBy(e => e.Section)];
    }

    /// <summary>
    /// Workspace cards. Pinned first, then the layout order, then every other enabled module under "More".
    /// Unavailable widgets are kept (they show why) unless the user hid them.
    /// </summary>
    public static IReadOnlyList<WorkspaceEntry> Workspace(WorkspaceProfile profile, VisibilityContext ctx, string? search = null, WidgetCategory? category = null)
    {
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<WorkspaceEntry>();

        foreach (var id in profile.WorkspaceWidgets)
        {
            if (WidgetCatalog.Find(id) is not { } d || !placed.Add(id))
            {
                continue;
            }
            var cfg = profile.ConfigFor(id);
            var rt = ctx.Runtime(id);
            if (!rt.ModuleEnabled || cfg.Visibility == WidgetVisibilityRule.Hidden)
            {
                continue;
            }
            if (rt.Available && !IsVisible(cfg, rt, ctx))
            {
                continue;
            }
            entries.Add(new WorkspaceEntry(d, cfg, rt, cfg.Pinned ? WorkspaceSection.Pinned : WorkspaceSection.Layout));
        }

        foreach (var d in WidgetCatalog.All)
        {
            if (placed.Contains(d.Id) || !d.Supports(WidgetPresentation.Workspace))
            {
                continue;
            }
            var rt = ctx.Runtime(d.Id);
            if (rt.ModuleEnabled && IsVisible(profile.ConfigFor(d.Id), rt, ctx))
            {
                entries.Add(new WorkspaceEntry(d, profile.ConfigFor(d.Id), rt, WorkspaceSection.More));
            }
        }

        IEnumerable<WorkspaceEntry> q = entries;
        if (category is { } c)
        {
            q = q.Where(e => e.Descriptor.Category == c);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(e => e.Descriptor.Name.Contains(s, StringComparison.CurrentCultureIgnoreCase)
                || e.Descriptor.Description.Contains(s, StringComparison.CurrentCultureIgnoreCase)
                || e.Descriptor.Category.ToString().Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        return [.. q.OrderBy(e => e.Section)];
    }

    public static bool IsVisible(WidgetConfig cfg, WidgetRuntime rt, VisibilityContext ctx)
    {
        if (cfg.HideInFullscreen && ctx.Fullscreen)
        {
            return false;
        }
        return cfg.Visibility switch
        {
            WidgetVisibilityRule.Hidden => false,
            WidgetVisibilityRule.WhenActive => rt.HasActivity,
            WidgetVisibilityRule.AboveThreshold => rt.Metric is { } m && m >= (cfg.Threshold ?? 80),
            WidgetVisibilityRule.WhenAppRunning => cfg.AppName is { Length: > 0 } app && ctx.RunningApps.Contains(app),
            _ => true,
        };
    }

    /// <summary>
    /// Explains why a widget is currently visible or suppressed in the specified layout mode.
    /// Shared by Widget Studio library rows, the inspector, and Troubleshooting diagnostics.
    /// </summary>
    public static (bool IsShown, string Status) Diagnose(
        WidgetDescriptor d,
        WorkspaceProfile profile,
        VisibilityContext ctx,
        WidgetPresentation mode)
    {
        var cfg = profile.ConfigFor(d.Id);
        var rt = ctx.Runtime(d.Id);

        if (!rt.ModuleEnabled)
        {
            return (false, "Module disabled");
        }
        if (!rt.Available)
        {
            return (false, rt.UnavailableReason is { Length: > 0 } r ? r : "Unavailable / unsupported hardware");
        }
        if (mode == WidgetPresentation.Compact)
        {
            if (!d.Supports(WidgetPresentation.Compact))
            {
                return (false, "Expanded-only");
            }
            var idx = -1;
            for (var i = 0; i < profile.CompactWidgets.Count; i++)
            {
                if (profile.CompactWidgets[i] == d.Id) { idx = i; break; }
            }
            if (idx < 0)
            {
                return (false, "Not in compact strip");
            }
            if (idx >= profile.MaxCompactIndicators)
            {
                return (false, "Over indicator limit");
            }
        }
        else if (mode == WidgetPresentation.Workspace)
        {
            if (!profile.WorkspaceWidgets.Contains(d.Id))
            {
                return (false, "Not in workspace");
            }
        }
        else if (!d.Supports(WidgetPresentation.Expanded))
        {
            return (false, "No expanded detail");
        }

        if (cfg.HideInFullscreen && ctx.Fullscreen)
        {
            return (false, "Hidden in fullscreen");
        }
        return cfg.Visibility switch
        {
            WidgetVisibilityRule.Hidden => (false, "Hidden by visibility rule"),
            WidgetVisibilityRule.WhenActive when !rt.HasActivity => (false, "Waiting for activity"),
            WidgetVisibilityRule.AboveThreshold when rt.Metric is not { } m || m < (cfg.Threshold ?? 80) =>
                (false, rt.Metric is null ? "Data unavailable" : $"Below {cfg.Threshold ?? 80:0}% threshold"),
            WidgetVisibilityRule.WhenAppRunning when cfg.AppName is not { Length: > 0 } app || !ctx.RunningApps.Contains(app) =>
                (false, string.IsNullOrWhiteSpace(cfg.AppName) ? "Waiting for configuration" : $"Waiting for {cfg.AppName}"),
            _ => (true, "Visible"),
        };
    }
}
