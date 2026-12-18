using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Processes;
using NotchFlow.Core.Widgets;
using NotchFlow.Infrastructure.DevTools;
using NotchFlow.Infrastructure.Docker;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Running applications grouped per app, with CPU from real CPU-time differences and private memory.
/// Only process names, counts and usage are read: never window titles, command lines or content.
/// </summary>
public sealed partial class AppsWidget : WidgetView
{
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBlock _summary;

    public AppsWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _summary = Ui.Text("", IsCompact ? Fs(11) : Fs(12), IsCompact ? P.Text : P.TextSecondary, tabular: true);
        Content = IsCompact ? Ui.Row(4, Ui.Icon(d.Glyph, 11, AccentBrush), _summary) : Ui.Column(Ui.S2, Header(_summary), _list);
    }

    protected override IEnumerable<IDisposable> Subscribe() => Watch(Ctx.S.Live.Processes);

    public override void Refresh()
    {
        var src = Ctx.S.Live.Processes;
        if (src.Latest is not { } r)
        {
            _summary.Text = src.Health == SourceHealth.Unavailable ? "Unavailable" : "Collecting…";
            return;
        }
        var opt = Ctx.Settings.Widgets.Apps;
        var known = r.Groups.Where(g => g.IsKnown || opt.ShowOtherApps).ToList();
        _summary.Text = IsCompact ? $"{known.Count} apps" : $"{known.Count} apps · {r.ProcessCount} processes";
        if (IsCompact)
        {
            return;
        }
        _list.Children.Clear();
        var take = Mode == WidgetPresentation.Expanded || IsLargeCard ? 10 : 5;
        foreach (var g in known.Take(take))
        {
            _list.Children.Add(Item(g));
        }
        if (known.Count == 0)
        {
            _list.Children.Add(Ui.Caption("No matching apps are running.", P));
        }
    }

    private Grid Item(AppGroup g)
    {
        var icon = new Image { Width = 20, Height = 20 };
        var glyph = Ui.Icon(g.Glyph, 14, AccentBrush);
        var holder = new Grid { Width = 24, Height = 24, Children = { glyph, icon } };
        _ = LoadIconAsync(g.ExecutablePath, icon, glyph);

        var name = Ui.Text(g.Name, Fs(13), P.Text, FontWeights.SemiBold);
        var meta = Ui.Text($"{g.ProcessCount} process{(g.ProcessCount == 1 ? "" : "es")}" + (g.StartedAt is { } st ? $" · up {MetricFormat.Duration(DateTime.Now - st)}" : ""), Fs(11), P.TextSecondary);
        var cpu = Ui.Text(g.CpuPercent.ToString("0.0", CultureInfo.CurrentCulture) + "%", Fs(12), P.Text, tabular: true);
        var mem = Ui.Text(MetricFormat.Bytes(g.PrivateBytes), Fs(12), P.TextSecondary, tabular: true);
        cpu.HorizontalAlignment = mem.HorizontalAlignment = HorizontalAlignment.Right;

        var grid = new Grid { ColumnSpacing = Ui.S3 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        var text = Ui.Column(0, name, meta);
        Grid.SetColumn(text, 1);
        Grid.SetColumn(cpu, 2);
        Grid.SetColumn(mem, 3);
        grid.Children.Add(holder);
        grid.Children.Add(text);
        grid.Children.Add(cpu);
        grid.Children.Add(mem);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(grid, $"{g.Name}, CPU {cpu.Text}, memory {mem.Text}");
        return grid;
    }

    private async Task LoadIconAsync(string? path, Image target, FontIcon fallback)
    {
        var src = await Ctx.AppIconAsync(path);
        if (src is not null)
        {
            target.Source = src;
            fallback.Visibility = Visibility.Collapsed;
        }
    }
}

/// <summary>
/// Docker containers via the Engine API. Read-only by default; start/stop/restart are behind an explicit confirmation
/// dialog for each action and can be turned off entirely. Nothing is ever deleted or changed automatically.
/// </summary>
public sealed partial class DockerWidget : WidgetView
{
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _summary;
    private readonly TextBlock _engine;

    public DockerWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _summary = Ui.Text("", IsCompact ? Fs(11) : Fs(12), IsCompact ? P.Text : P.TextSecondary, tabular: true);
        _engine = Ui.Text("", Fs(11), P.TextSecondary);
        Content = IsCompact ? Ui.Row(4, Ui.Icon(d.Glyph, 11, AccentBrush), _summary) : Ui.Column(Ui.S2, Header(_summary), _engine, _list);
    }

    protected override IEnumerable<IDisposable> Subscribe() => Watch(Ctx.S.Live.Docker);

    public override void Refresh()
    {
        var src = Ctx.S.Live.Docker;
        var r = src.Latest;
        if (r is null || !r.EngineAvailable)
        {
            _summary.Text = IsCompact ? "off" : "Not running";
            if (!IsCompact)
            {
                _engine.Text = string.Empty;
                _list.Children.Clear();
                _list.Children.Add(Unavailable(r?.Error ?? (src.Health == SourceHealth.Unavailable ? src.LastError ?? "Docker Engine is not reachable." : "Checking Docker Engine…")));
                _list.Children.Add(Ui.Pill("Retry", P, () => _ = src.RefreshAsync(), glyph: "\uE72C"));
            }
            return;
        }
        _summary.Text = IsCompact
            ? $"{r.Running}/{r.Containers.Count}" + (r.Unhealthy > 0 ? " !" : "")
            : $"{r.Running} running · {r.Stopped} stopped" + (r.Unhealthy > 0 ? $" · {r.Unhealthy} unhealthy" : "");
        if (IsCompact)
        {
            return;
        }
        _engine.Text = $"Engine {r.ServerVersion} · {r.OperatingSystem}";
        _list.Children.Clear();
        var items = r.Containers.OrderByDescending(c => c.Health == ContainerHealth.Unhealthy).ThenByDescending(c => c.IsRunning).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var c in items.Take(IsLargeCard || IsExpanded ? 12 : 4))
        {
            _list.Children.Add(Item(c));
        }
        if (r.Containers.Count == 0)
        {
            _list.Children.Add(Ui.Caption("No containers.", P));
        }
    }

    private Border Item(ContainerInfo c)
    {
        var (word, brush) = c.Health switch
        {
            ContainerHealth.Unhealthy => ("Unhealthy", P.Error),
            ContainerHealth.Starting => ("Starting", P.Warning),
            ContainerHealth.Healthy => ("Healthy", P.Success),
            _ => c.IsRunning ? ("Running", P.Success) : (Capital(c.State), (SolidColorBrush)P.TextSecondary),
        };
        var title = Ui.Grid2(Ui.Text(c.Name, Fs(13), P.Text, FontWeights.SemiBold), Ui.Status(word, brush, P));
        var col = Ui.Column(4, title, Ui.Text(c.Image, Fs(11), P.TextSecondary));
        var ports = c.Ports.Where(p => p.PublicPort is not null).Select(p => $"{p.PublicPort}→{p.PrivatePort}/{p.Protocol}").Distinct().ToList();
        if (ports.Count > 0)
        {
            col.Children.Add(Ui.Text("Ports " + string.Join(", ", ports), Fs(11), P.TextSecondary, tabular: true));
        }
        if (c.Stats is { } s && c.IsRunning)
        {
            var mem = s.MemoryUsedBytes is { } u ? MetricFormat.Bytes(u) + (s.MemoryLimitBytes is { } l ? " / " + MetricFormat.Bytes(l) : "") : "—";
            col.Children.Add(Ui.Text($"CPU {MetricFormat.Percent(s.CpuPercent)} · Mem {mem} · Net ↓{MetricFormat.Bytes(s.NetRxBytes)} ↑{MetricFormat.Bytes(s.NetTxBytes)} · IO {MetricFormat.Bytes(s.BlockReadBytes)}/{MetricFormat.Bytes(s.BlockWriteBytes)}", Fs(11), P.TextSecondary, tabular: true, wrap: true, maxLines: 2));
        }
        else if (!c.IsRunning)
        {
            col.Children.Add(Ui.Text(c.Status, Fs(11), P.TextSecondary));
        }
        if (Ctx.Settings.Widgets.Docker.AllowContainerActions && (IsLargeCard || IsExpanded))
        {
            var actions = Ui.Row(Ui.S2);
            if (c.IsRunning)
            {
                actions.Children.Add(Ui.Pill("Restart", P, () => _ = ConfirmAsync(c, ContainerAction.Restart), glyph: "\uE72C"));
                actions.Children.Add(Ui.Pill("Stop", P, () => _ = ConfirmAsync(c, ContainerAction.Stop), glyph: "\uE71A"));
            }
            else
            {
                actions.Children.Add(Ui.Pill("Start", P, () => _ = ConfirmAsync(c, ContainerAction.Start), glyph: "\uE768"));
            }
            col.Children.Add(actions);
        }
        return new Border { Child = col, Padding = new Thickness(10), CornerRadius = new CornerRadius(10), Background = P.Interactive };
    }

    private async Task ConfirmAsync(ContainerInfo c, ContainerAction action)
    {
        var verb = action.ToString().ToLowerInvariant();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"{Capital(verb)} {c.Name}?",
            Content = $"This will {verb} the container \"{c.Name}\" ({c.ShortId}, image {c.Image}). Nothing is deleted.",
            PrimaryButtonText = Capital(verb),
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = P.IsLight ? ElementTheme.Light : ElementTheme.Dark,
        };
        Ctx.Interacting?.Invoke(true);
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
            await Ctx.S.Live.PerformContainerActionAsync(c.Id, action, CancellationToken.None);
            await Ctx.S.Live.Docker.RefreshAsync();
        }
        catch (Exception ex) when (ex is DockerUnavailableException or InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            _engine.Text = $"Could not {verb} {c.Name}: {ex.Message}";
        }
        finally
        {
            Ctx.Interacting?.Invoke(false);
        }
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>Local development servers: TCP and optional HTTP health on user-configured destinations only.</summary>
public sealed partial class DevServersWidget : WidgetView
{
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBlock _summary;

    public DevServersWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _summary = Ui.Text("", IsCompact ? Fs(11) : Fs(12), IsCompact ? P.Text : P.TextSecondary, tabular: true);
        Content = IsCompact ? Ui.Row(4, Ui.Icon(d.Glyph, 11, AccentBrush), _summary) : Ui.Column(Ui.S2, Header(_summary), _list);
    }

    protected override IEnumerable<IDisposable> Subscribe() => Watch(Ctx.S.Live.DevServers);

    public override void Refresh()
    {
        var servers = Ctx.Settings.Widgets.DevServers.Servers;
        if (servers.Count == 0)
        {
            _summary.Text = IsCompact ? "—" : "None configured";
            if (!IsCompact)
            {
                _list.Children.Clear();
                _list.Children.Add(Ui.Text("Add a server (for example localhost:3000) in Settings › Integrations. NotchFlow only checks the addresses you add.", Fs(12), P.TextSecondary, wrap: true, maxLines: 3));
            }
            return;
        }
        var r = Ctx.S.Live.DevServers.Latest;
        var up = r?.Servers.Count(s => s.State == ServiceState.Up) ?? 0;
        _summary.Text = r is null ? "Checking…" : $"{up}/{servers.Count} up";
        if (IsCompact || r is null)
        {
            return;
        }
        _list.Children.Clear();
        foreach (var s in r.Servers)
        {
            var (word, brush) = s.State switch
            {
                ServiceState.Up => ("Up", P.Success),
                ServiceState.Unhealthy => ("Unhealthy", P.Warning),
                _ => ("Down", P.Error),
            };
            var detail = $"{s.Server.Host}:{s.Server.Port}" + (s.HttpStatus is { } h ? $" · HTTP {h}" : "") + ((s.ResponseMs ?? s.ConnectMs) is { } ms ? $" · {ms:0} ms" : "");
            _list.Children.Add(Ui.Column(2,
                Ui.Grid2(Ui.Text(s.Server.Name, Fs(13), P.Text, FontWeights.SemiBold), Ui.Status(word, brush, P)),
                Ui.Text(detail + (s.Detail is { } dt && s.State != ServiceState.Up ? " · " + dt : ""), Fs(11), P.TextSecondary, tabular: true)));
        }
    }
}

/// <summary>Git status for repositories the user added explicitly. No scanning of the disk.</summary>
public sealed partial class GitWidget : WidgetView
{
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBlock _summary;

    public GitWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _summary = Ui.Text("", IsCompact ? Fs(11) : Fs(12), IsCompact ? P.Text : P.TextSecondary, tabular: true);
        Content = IsCompact ? Ui.Row(4, Ui.Icon(d.Glyph, 11, AccentBrush), _summary) : Ui.Column(Ui.S2, Header(_summary), _list);
    }

    protected override IEnumerable<IDisposable> Subscribe() => Watch(Ctx.S.Live.Git);

    public override void Refresh()
    {
        if (Ctx.Settings.Widgets.Git.Repositories.Count == 0)
        {
            _summary.Text = IsCompact ? "—" : "No repositories";
            if (!IsCompact)
            {
                _list.Children.Clear();
                _list.Children.Add(Ui.Text("Add repository folders in Settings › Integrations. Only folders you add are read.", Fs(12), P.TextSecondary, wrap: true, maxLines: 3));
            }
            return;
        }
        var r = Ctx.S.Live.Git.Latest;
        if (r is null)
        {
            _summary.Text = "Checking…";
            return;
        }
        var dirty = r.Repositories.Count(x => x.Uncommitted > 0);
        var first = r.Repositories.FirstOrDefault(x => x.Available);
        _summary.Text = IsCompact ? (first?.Branch ?? "—") + (dirty > 0 ? " •" : "") : $"{r.Repositories.Count} repos · {dirty} with changes";
        if (IsCompact)
        {
            return;
        }
        _list.Children.Clear();
        foreach (var g in r.Repositories)
        {
            if (!g.Available)
            {
                _list.Children.Add(Ui.Column(2, Ui.Text(g.Name, Fs(13), P.Text, FontWeights.SemiBold), Ui.Text(g.Error ?? "Unavailable", Fs(11), P.Warning, wrap: true, maxLines: 2)));
                continue;
            }
            var parts = new List<string>();
            if (g.Ahead > 0) parts.Add($"↑{g.Ahead}");
            if (g.Behind > 0) parts.Add($"↓{g.Behind}");
            if (g.Staged > 0) parts.Add($"{g.Staged} staged");
            if (g.Modified > 0) parts.Add($"{g.Modified} modified");
            if (g.Untracked > 0) parts.Add($"{g.Untracked} untracked");
            if (g.Conflicts > 0) parts.Add($"{g.Conflicts} conflicts");
            var state = g.Conflicts > 0 ? ("Conflicts", P.Error) : g.Uncommitted > 0 ? ("Changes", P.Warning) : ("Clean", P.Success);
            _list.Children.Add(Ui.Column(2,
                Ui.Grid2(Ui.Row(Ui.S2, Ui.Text(g.Name, Fs(13), P.Text, FontWeights.SemiBold), Ui.Text(g.Branch ?? "detached", Fs(12), AccentBrush)), Ui.Status(state.Item1, state.Item2, P)),
                Ui.Text(parts.Count == 0 ? "Up to date, nothing to commit" : string.Join(" · ", parts), Fs(11), P.TextSecondary, tabular: true)));
        }
    }
}
