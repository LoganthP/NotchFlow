using System.Runtime.InteropServices;
using NotchFlow.Core.Geometry;
using NotchFlow.Core.Platform;
using NotchFlow.Windows.Interop;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Display;

/// <summary>
/// Enumerates monitors with their per-monitor DPI and converts to DIPs. Refreshed on WM_DISPLAYCHANGE,
/// WM_DPICHANGED and WM_SETTINGCHANGE (work area / taskbar moves) forwarded by the island window.
/// Coordinates in <see cref="MonitorInfo"/> are DIPs of a virtual space where each monitor's origin is its
/// physical origin divided by its own scale; use <see cref="ToPhysical"/> to go back for Win32 calls.
/// </summary>
public sealed class MonitorService : IMonitorService
{
    private static readonly MonitorInfo FallbackMonitor =
        new("\\\\.\\DISPLAY1", new RectD(0, 0, 1920, 1080), new RectD(0, 0, 1920, 1040), 1.0, true);

    private readonly Lock _gate = new();
    private IReadOnlyList<MonitorInfo> _monitors = [FallbackMonitor];
    private Dictionary<string, (RECT Bounds, double Scale)> _physical = [];

    public MonitorService() => Refresh();

    public IReadOnlyList<MonitorInfo> Monitors
    {
        get { lock (_gate) { return _monitors; } }
    }

    public event EventHandler? DisplaysChanged;

    public void Attach(WindowSubclass messages) => messages.Add((msg, _, _) =>
    {
        if (msg is WM_DISPLAYCHANGE or WM_DPICHANGED or WM_SETTINGCHANGE)
        {
            Refresh();
            DisplaysChanged?.Invoke(this, EventArgs.Empty);
        }
        return null;
    });

    public PointD GetCursorPosition()
    {
        if (!GetCursorPos(out var p))
        {
            return default;
        }
        var mon = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
        var scale = ScaleOf(mon);
        return new PointD(p.X / scale, p.Y / scale);
    }

    /// <summary>True while the primary mouse button is held anywhere (dragging, selecting text).</summary>
    public static bool IsPrimaryButtonDown() => (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

    /// <summary>Converts a DIP point on a given monitor back to physical screen pixels.</summary>
    public (int X, int Y) ToPhysical(MonitorInfo monitor, PointD dip)
    {
        lock (_gate)
        {
            var scale = _physical.TryGetValue(monitor.DeviceId, out var m) ? m.Scale : monitor.Scale;
            return ((int)Math.Round(dip.X * scale), (int)Math.Round(dip.Y * scale));
        }
    }

    public unsafe void Refresh()
    {
        var list = new List<(MonitorInfo Info, RECT Bounds)>();
        var handle = GCHandle.Alloc(list);
        try
        {
            EnumDisplayMonitors(0, 0, &EnumProc, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        if (list.Count == 0)
        {
            // During rapid GPU driver resets / docking, keep the last valid monitor list (or fallback) so callers never crash.
            lock (_gate)
            {
                if (_monitors.Count == 0)
                {
                    _monitors = [FallbackMonitor];
                }
            }
            return;
        }

        lock (_gate)
        {
            _monitors = [.. list.Select(x => x.Info)];
            _physical = list.GroupBy(x => x.Info.DeviceId).ToDictionary(g => g.Key, g => (g.First().Bounds, g.First().Info.Scale));
        }
    }

    private static double ScaleOf(nint monitor) =>
        monitor != 0 && GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;

    [UnmanagedCallersOnly]
    private static unsafe int EnumProc(nint hMonitor, nint hdc, RECT* rect, nint data)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is not List<(MonitorInfo, RECT)> list)
            {
                return 0;
            }
            var info = new MONITORINFOEXW { cbSize = sizeof(MONITORINFOEXW) };
            if (!GetMonitorInfo(hMonitor, ref info))
            {
                return 1;
            }

            var scale = ScaleOf(hMonitor);
            var device = new string(info.szDevice);
            var nul = device.IndexOf('\0', StringComparison.Ordinal);
            if (nul >= 0)
            {
                device = device[..nul];
            }
            if (string.IsNullOrWhiteSpace(device))
            {
                device = $"DISPLAY_{list.Count + 1}";
            }

            static RectD Dip(RECT r, double s) => new(r.Left / s, r.Top / s, r.Width / s, r.Height / s);
            list.Add((new MonitorInfo(device, Dip(info.rcMonitor, scale), Dip(info.rcWork, scale), scale,
                (info.dwFlags & MONITORINFOF_PRIMARY) != 0), info.rcMonitor));
        }
        catch
        {
            // Never allow managed exceptions to cross the native callback boundary.
        }
        return 1;
    }
}
