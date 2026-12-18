using NotchFlow.Core.Geometry;
using NotchFlow.Windows.Interop;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Overlay;

/// <summary>
/// Turns a WinUI 3 top-level window into a persistent, borderless floating island overlay:
/// <list type="bullet">
/// <item>WS_POPUP, no caption or frame; WS_EX_TOOLWINDOW (no taskbar button, not in Alt+Tab); topmost.</item>
/// <item>WS_EX_NOACTIVATE plus MA_NOACTIVATE so passive states never steal focus from the user's app.
/// Activation is allowed only while <see cref="AllowActivation"/> is true (expanded state).</item>
/// <item>A rounded window region updated with <c>bRedraw = false</c> so DirectComposition renders smoothly
/// without synchronous GDI repaints, while everything outside the pill is click-through.</item>
/// <item>Intercepts accidental WM_CLOSE (e.g. Alt+F4) unless <see cref="AllowClose"/> is true, and surfaces
/// WM_ACTIVATE (deactivation) and WM_ENDSESSION cleanly.</item>
/// </list>
/// </summary>
public sealed class OverlayWindowController : IDisposable
{
    private readonly nint _hwnd;
    private readonly WindowSubclass _subclass;
    private RECT _lastRegion;
    private int _lastDiameter = -1;
    private bool _regionEmpty;
    private bool _clickThrough;
    private bool _topmost = true;
    private bool _disposed;

    public OverlayWindowController(nint hwnd)
    {
        _hwnd = hwnd;
        ApplyStyles();
        _subclass = new WindowSubclass(hwnd);
        _subclass.Add(OnMessage);
    }

    public nint Hwnd => _hwnd;

    public WindowSubclass Messages => _subclass;

    /// <summary>When false (default) the island never becomes the foreground window.</summary>
    public bool AllowActivation { get; set; }

    /// <summary>When false (default) WM_CLOSE is intercepted and reported via <see cref="CloseIntercepted"/>.</summary>
    public bool AllowClose { get; set; }

    /// <summary>Raised when the overlay loses foreground activation (e.g. user clicked outside while expanded).</summary>
    public event EventHandler? Deactivated;

    /// <summary>Raised when WM_CLOSE arrives while <see cref="AllowClose"/> is false (e.g. Alt+F4).</summary>
    public event EventHandler? CloseIntercepted;

    /// <summary>Raised when Windows is logging off or shutting down (WM_ENDSESSION).</summary>
    public event EventHandler? SessionEnding;

    /// <summary>Current DPI scale of the monitor the window is on (1.0 = 96 DPI).</summary>
    public double Scale => IsValid && GetDpiForWindow(_hwnd) is var dpi and > 0 ? dpi / 96.0 : 1.0;

    private bool IsValid => !_disposed && _hwnd != 0 && IsWindow(_hwnd);

    public void ApplyStyles()
    {
        if (!IsValid)
        {
            return;
        }
        var style = (long)GetWindowLongPtr(_hwnd, GWL_STYLE);
        style &= ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
        style |= WS_POPUP;
        SetWindowLongPtr(_hwnd, GWL_STYLE, (nint)style);

        var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        ex &= ~WS_EX_APPWINDOW;
        ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
        if (_clickThrough)
        {
            ex |= WS_EX_TRANSPARENT;
        }
        else
        {
            ex &= ~WS_EX_TRANSPARENT;
        }
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (nint)ex);

        // We draw our own corners; stop Windows 11 from rounding the envelope.
        var pref = DWMWCP_DONOTROUND;
        _ = DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));

        SetWindowPos(_hwnd, _topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>Positions the envelope in physical pixels without activating it.</summary>
    public void SetBounds(int x, int y, int width, int height)
    {
        if (!IsValid || width <= 0 || height <= 0)
        {
            return;
        }
        SetWindowPos(_hwnd, _topmost ? HWND_TOPMOST : HWND_NOTOPMOST, x, y, width, height, SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public void SetTopmost(bool topmost)
    {
        _topmost = topmost;
        if (!IsValid)
        {
            return;
        }
        SetWindowPos(_hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Show()
    {
        if (IsValid)
        {
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
        }
    }

    public void Hide()
    {
        if (IsValid)
        {
            ShowWindow(_hwnd, SW_HIDE);
        }
    }

    /// <summary>
    /// Sets the hit/paint region to a rounded rectangle given in DIPs relative to the window.
    /// Skips the system call when neither bounds nor radius changed by at least one physical pixel.
    /// Uses <c>bRedraw = false</c> so DirectComposition animates without synchronous GDI repaints.
    /// </summary>
    public void SetIslandRegion(RectD islandDip, double cornerRadiusDip, double slopDip)
    {
        if (!IsValid)
        {
            return;
        }
        var s = Scale;
        var r = islandDip.Inflate(slopDip, slopDip);
        var rect = new RECT
        {
            Left = (int)Math.Floor(r.Left * s),
            Top = (int)Math.Floor(r.Top * s),
            Right = (int)Math.Ceiling(r.Right * s),
            Bottom = (int)Math.Ceiling(r.Bottom * s),
        };
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            ClearRegion();
            return;
        }

        var diameter = Math.Max(0, (int)Math.Round((cornerRadiusDip + slopDip) * 2 * s));
        if (!_regionEmpty && rect.Equals(_lastRegion) && diameter == _lastDiameter)
        {
            return;
        }

        if (_clickThrough)
        {
            SetClickThrough(false);
        }

        // CreateRoundRectRgn's right/bottom are exclusive and the ellipse size is a diameter.
        var region = CreateRoundRectRgn(rect.Left, rect.Top, rect.Right + 1, rect.Bottom + 1, diameter, diameter);
        if (region == 0)
        {
            return;
        }
        if (SetWindowRgn(_hwnd, region, false) == 0)
        {
            DeleteObject(region); // ownership only transfers on success
            return;
        }
        _lastRegion = rect;
        _lastDiameter = diameter;
        _regionEmpty = false;
    }

    /// <summary>Whole window click-through and invisible (Hidden/Suspended states).</summary>
    public void ClearRegion()
    {
        if (!IsValid)
        {
            return;
        }
        if (!_clickThrough)
        {
            SetClickThrough(true);
        }
        if (_regionEmpty)
        {
            return;
        }
        var empty = CreateRectRgn(0, 0, 0, 0);
        if (empty == 0)
        {
            return;
        }
        if (SetWindowRgn(_hwnd, empty, false) == 0)
        {
            DeleteObject(empty);
            return;
        }
        _lastDiameter = -1;
        _regionEmpty = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _subclass.Dispose();
    }

    private void SetClickThrough(bool clickThrough)
    {
        _clickThrough = clickThrough;
        if (!IsValid)
        {
            return;
        }
        var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        if (clickThrough)
        {
            ex |= WS_EX_TRANSPARENT;
        }
        else
        {
            ex &= ~WS_EX_TRANSPARENT;
        }
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (nint)ex);
    }

    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE when !AllowActivation:
                return MA_NOACTIVATE;

            case WM_ACTIVATE when ((int)wParam & 0xFFFF) == WA_INACTIVE:
                Deactivated?.Invoke(this, EventArgs.Empty);
                return null;

            case WM_CLOSE when !AllowClose:
                CloseIntercepted?.Invoke(this, EventArgs.Empty);
                return 0;

            case WM_QUERYENDSESSION:
                return 1;

            case WM_ENDSESSION when wParam != 0:
                SessionEnding?.Invoke(this, EventArgs.Empty);
                return 0;

            default:
                return null;
        }
    }
}
