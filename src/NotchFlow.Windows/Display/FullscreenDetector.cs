using NotchFlow.Core.Platform;
using NotchFlow.Windows.Interop;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Display;

/// <summary>
/// Best-effort fullscreen detection: Windows' own "user notification state" (D3D fullscreen, presentation mode,
/// busy) plus a check that the foreground window covers its whole monitor. Borderless-windowed games are caught
/// by the second check; some exclusive-mode cases may only be caught by the first.
/// </summary>
public sealed class FullscreenDetector : IFullscreenDetector
{
    private const int QUNS_BUSY = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    private const int QUNS_PRESENTATION_MODE = 4;

    private readonly Func<nint> _ownWindow;

    public FullscreenDetector(Func<nint> ownWindow) => _ownWindow = ownWindow;

    public bool IsFullscreenActive()
    {
        if (SHQueryUserNotificationState(out var state) == 0 && state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE)
        {
            return true;
        }

        var fg = GetForegroundWindow();
        if (fg == 0 || fg == _ownWindow() || fg == GetShellWindow() || fg == GetDesktopWindow() || IsShellClass(fg))
        {
            return false;
        }
        if (!GetWindowRect(fg, out var wr))
        {
            return false;
        }

        var mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFOEXW { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEXW>() };
        if (!GetMonitorInfo(mon, ref mi))
        {
            return false;
        }
        var m = mi.rcMonitor;
        return wr.Left <= m.Left && wr.Top <= m.Top && wr.Right >= m.Right && wr.Bottom >= m.Bottom;
    }

    private static unsafe bool IsShellClass(nint hwnd)
    {
        var buffer = stackalloc char[64];
        var len = GetClassName(hwnd, buffer, 64);
        var name = new string(buffer, 0, Math.Max(0, len));
        return name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }
}
