using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NotchFlow.Core.Metrics;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using NotchFlow.UI.Controls;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Minimal Focus / Gaming single-line telemetry HUD inspired by unobtrusive in-game overlays:
/// displays real CPU, GPU, RAM, Network, and Clock readouts with micro level bars and zero decorative animation.
/// </summary>
public sealed partial class FocusHudStrip : UserControl
{
    private readonly WidgetContext _ctx;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly (StackPanel Host, Border Fill, TextBlock Text) _cpu, _gpu, _ram;
    private readonly StackPanel _netHost;
    private readonly TextBlock _netText;
    private readonly TextBlock _clockText;
    private readonly List<IDisposable> _subs = [];

    public FocusHudStrip(WidgetContext ctx)
    {
        _ctx = ctx;
        var p = ctx.Palette;

        _cpu = MakeMeter("CPU", p, UiPalette.Hex("#A78BFA"));
        _gpu = MakeMeter("GPU", p, UiPalette.Hex("#38BDF8"));
        _ram = MakeMeter("RAM", p, UiPalette.Hex("#F59E0B"));

        _netText = Mono("↓ 0 KB/s", p.TextSecondary);
        _netHost = Ui.Row(4, _netText);
        _netHost.VerticalAlignment = VerticalAlignment.Center;

        _clockText = Mono("", p.TextSecondary);
        _clockText.Opacity = 0.85;

        _row.Children.Add(_cpu.Host);
        _row.Children.Add(_gpu.Host);
        _row.Children.Add(_ram.Host);
        _row.Children.Add(_netHost);
        _row.Children.Add(_clockText);

        Content = _row;
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    private void Attach()
    {
        Detach();
        var timer = _ctx.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(15);
        timer.Tick += (_, _) => UiGuard.Run(RefreshClock, "focus clock");
        timer.Start();
        _subs.Add(new StopDisposable(timer.Stop));

        if (!_ctx.Simulated)
        {
            void OnSys(object? s, SystemSnapshot snap) => _ctx.Dispatcher.TryEnqueue(() => { if (IsLoaded) UiGuard.Run(Refresh, "focus hud"); });
            _ctx.S.Live.System.Updated += OnSys;
            _subs.Add(new StopDisposable(() => _ctx.S.Live.System.Updated -= OnSys));
            _subs.Add(_ctx.S.Live.System.Request(SamplingDemand.Visible));
        }
        Refresh();
    }

    private void Detach()
    {
        foreach (var s in _subs) s.Dispose();
        _subs.Clear();
    }

    public void Refresh()
    {
        var fg = _ctx.Settings.Appearance.FocusGaming;
        _cpu.Host.Visibility = fg.ShowCpu ? Visibility.Visible : Visibility.Collapsed;
        _ram.Host.Visibility = fg.ShowMemory ? Visibility.Visible : Visibility.Collapsed;
        _netHost.Visibility = fg.ShowNetwork ? Visibility.Visible : Visibility.Collapsed;
        _clockText.Visibility = fg.ShowClock ? Visibility.Visible : Visibility.Collapsed;

        RefreshClock();

        if (_ctx.Simulated)
        {
            _gpu.Host.Visibility = fg.ShowGpu ? Visibility.Visible : Visibility.Collapsed;
            ApplyMeter(_cpu, 14, UiPalette.Hex("#A78BFA"));
            ApplyMeter(_gpu, 28, UiPalette.Hex("#38BDF8"));
            ApplyMeter(_ram, 64, UiPalette.Hex("#F59E0B"));
            _netText.Text = "↓ 48 KB/s";
            return;
        }

        var snap = _ctx.S.Live.System.Latest;
        if (snap is null)
        {
            _cpu.Text.Text = "—";
            _ram.Text.Text = "—";
            _gpu.Host.Visibility = Visibility.Collapsed;
            return;
        }

        ApplyMeter(_cpu, snap.Cpu.TotalPercent, LevelBrush(snap.Cpu.TotalPercent, "#A78BFA"));
        if (fg.ShowGpu && snap.Gpu.Available)
        {
            _gpu.Host.Visibility = Visibility.Visible;
            ApplyMeter(_gpu, snap.Gpu.UtilizationPercent, LevelBrush(snap.Gpu.UtilizationPercent, "#38BDF8"));
        }
        else
        {
            _gpu.Host.Visibility = Visibility.Collapsed;
        }
        ApplyMeter(_ram, snap.Memory.Percent, LevelBrush(snap.Memory.Percent, "#F59E0B"));

        _netText.Text = snap.Network.Connected
            ? "↓ " + MetricFormat.Rate(snap.Network.DownBytesPerSecond, _ctx.Settings.Widgets.Monitoring.NetworkUnit)
            : "Offline";
    }

    private void RefreshClock()
    {
        _clockText.Text = ClockFormatter.Read(DateTimeOffset.UtcNow, _ctx.Settings.Widgets.Clock).Time;
    }

    private SolidColorBrush LevelBrush(double? pct, string normalHex)
    {
        var mon = _ctx.Settings.Widgets.Monitoring;
        var level = MetricFormat.Level(pct, mon.WarningPercent, mon.CriticalPercent);
        return level switch
        {
            MetricLevel.Critical => _ctx.Palette.Error,
            MetricLevel.Warning => _ctx.Palette.Warning,
            _ => UiPalette.Hex(normalHex),
        };
    }

    private static void ApplyMeter((StackPanel Host, Border Fill, TextBlock Text) m, double? pct, Brush brush)
    {
        var val = Math.Clamp(pct ?? 0, 0, 100);
        m.Fill.Width = Math.Max(3, 28.0 * (val / 100.0));
        m.Fill.Background = brush;
        m.Text.Text = pct is { } v ? $"{Math.Round(v).ToString("0", CultureInfo.CurrentCulture)}%" : "—";
    }

    private static (StackPanel Host, Border Fill, TextBlock Text) MakeMeter(string label, UiPalette p, Brush accent)
    {
        var lbl = Mono(label, p.TextSecondary);
        var fill = new Border
        {
            Width = 6,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = accent,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var track = new Grid
        {
            Width = 28,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = p.Interactive,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { fill },
        };
        var txt = Mono("—", p.Text);
        var host = Ui.Row(5, lbl, track, txt);
        host.VerticalAlignment = VerticalAlignment.Center;
        return (host, fill, txt);
    }

    private static TextBlock Mono(string text, Brush brush)
    {
        var tb = Ui.Text(text, 11.5, brush, FontWeights.SemiBold, tabular: true);
        tb.FontFamily = new FontFamily(Ui.MonoFont);
        tb.VerticalAlignment = VerticalAlignment.Center;
        return tb;
    }

    private sealed class StopDisposable(Action stop) : IDisposable
    {
        private Action? _stop = stop;
        public void Dispose() => Interlocked.Exchange(ref _stop, null)?.Invoke();
    }
}
