using NotchFlow.Windows.Interop;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Shell;

public enum TrayCommand
{
    OpenSettings = 1,
    ToggleIsland = 2,
    TogglePause = 3,
    Exit = 4,
}

/// <summary>
/// Optional notification-area icon (off by default). Uses Shell_NotifyIcon with the island window as owner.
/// Left click opens settings; right click shows a small menu.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WM_APP + 0x4E;
    private const uint IconId = 1;
    private readonly WindowSubclass _messages;
    private readonly Action<TrayCommand> _onCommand;
    private nint _icon;
    private bool _visible;

    public TrayIcon(WindowSubclass messages, string iconPath, Action<TrayCommand> onCommand)
    {
        _messages = messages;
        _onCommand = onCommand;
        _icon = LoadImage(0, iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE);
        _messages.Add(OnMessage);
    }

    public bool IsPaused { get; set; }

    public bool IsVisible => _visible;

    public void Show()
    {
        if (_visible)
        {
            return;
        }
        var data = Create();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        SetTip(ref data, "NotchFlow");
        if (Shell_NotifyIcon(NIM_ADD, ref data))
        {
            data.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, ref data);
            _visible = true;
        }
    }

    public void Hide()
    {
        if (!_visible)
        {
            return;
        }
        var data = Create();
        Shell_NotifyIcon(NIM_DELETE, ref data);
        _visible = false;
    }

    public void Dispose()
    {
        Hide();
        _messages.Remove(OnMessage);
        if (_icon != 0)
        {
            DestroyIcon(_icon);
            _icon = 0;
        }
    }

    private NOTIFYICONDATAW Create() => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = _messages.Hwnd,
        uID = IconId,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
    };

    private static void SetTip(ref NOTIFYICONDATAW data, string text)
    {
        fixed (char* tip = data.szTip)
        {
            text.AsSpan(0, Math.Min(text.Length, 127)).CopyTo(new Span<char>(tip, 128));
        }
    }

    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg != CallbackMessage)
        {
            return null;
        }
        // NOTIFYICON_VERSION_4: LOWORD(lParam) is the mouse message.
        var evt = (uint)(lParam & 0xFFFF);
        if (evt == WM_LBUTTONUP)
        {
            _onCommand(TrayCommand.OpenSettings);
        }
        else if (evt is WM_RBUTTONUP or WM_CONTEXTMENU)
        {
            ShowMenu();
        }
        return 0;
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, MF_STRING, (nuint)TrayCommand.OpenSettings, "Settings");
            AppendMenu(menu, MF_STRING, (nuint)TrayCommand.ToggleIsland, "Show or hide island");
            AppendMenu(menu, MF_STRING, (nuint)TrayCommand.TogglePause, IsPaused ? "Resume" : "Pause");
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING, (nuint)TrayCommand.Exit, "Exit NotchFlow");

            GetCursorPos(out var p);
            // The owner must be foreground for the menu to dismiss correctly (documented TrackPopupMenu caveat).
            SetForegroundWindow(_messages.Hwnd);
            var cmd = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, p.X, p.Y, _messages.Hwnd, 0);
            if (cmd > 0)
            {
                _onCommand((TrayCommand)cmd);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }
}
