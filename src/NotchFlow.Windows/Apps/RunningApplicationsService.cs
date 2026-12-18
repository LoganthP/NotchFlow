using System.Globalization;
using System.Runtime.InteropServices;
using NotchFlow.Core.Platform;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Apps;

/// <summary>
/// Lists user-facing top-level windows the way Alt+Tab would (visible, not cloaked, not tool windows, root owner).
/// Only the app name and executable path are read: no window titles, no command lines, no process scanning.
/// Called on demand when the expanded view opens; foreground changes are pushed via a WinEvent hook.
/// </summary>
public sealed unsafe class RunningApplicationsService : IRunningApplicationsService, IDisposable
{
    private static RunningApplicationsService? s_instance;
    private nint _hook;

    public event EventHandler? ForegroundChanged;

    /// <summary>Installs the foreground hook. Call on the UI thread (it needs a message loop).</summary>
    public void Start()
    {
        s_instance = this;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, &OnWinEvent, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    public IReadOnlyList<RunningApplication> GetApplications()
    {
        var handles = new List<nint>();
        var gc = GCHandle.Alloc(handles);
        try
        {
            EnumWindows(&EnumProc, GCHandle.ToIntPtr(gc));
        }
        finally
        {
            gc.Free();
        }

        var fg = GetForegroundWindow();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RunningApplication>();
        foreach (var hwnd in handles)
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)Environment.ProcessId)
            {
                continue;
            }
            var path = ImagePath(pid);
            var name = path is null ? "App" : Path.GetFileNameWithoutExtension(path);
            if (!seen.Add(path ?? name))
            {
                continue; // one entry per app
            }
            result.Add(new RunningApplication(hwnd.ToString(CultureInfo.InvariantCulture), name, path, hwnd == fg));
        }
        return result;
    }

    public bool TryActivate(string windowId) =>
        long.TryParse(windowId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && SetForegroundWindow((nint)h);

    public void Dispose()
    {
        if (_hook != 0)
        {
            UnhookWinEvent(_hook);
            _hook = 0;
        }
        if (ReferenceEquals(s_instance, this))
        {
            s_instance = null;
        }
    }

    internal static string? ImagePath(uint pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == 0)
        {
            return null;
        }
        try
        {
            var buffer = stackalloc char[1024];
            uint size = 1024;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    [UnmanagedCallersOnly]
    private static int EnumProc(nint hwnd, nint data)
    {
        if (!IsWindowVisible(hwnd) || GetAncestor(hwnd, GA_ROOTOWNER) != hwnd)
        {
            return 1;
        }
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_TOOLWINDOW) != 0)
        {
            return 1;
        }
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return 1; // hidden UWP frames, other virtual desktops
        }
        ((List<nint>)GCHandle.FromIntPtr(data).Target!).Add(hwnd);
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void OnWinEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            s_instance?.ForegroundChanged?.Invoke(s_instance, EventArgs.Empty);
        }
        catch
        {
            // never throw across the native boundary
        }
    }
}
