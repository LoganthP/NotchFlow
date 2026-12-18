using NotchFlow.Core.Settings;
using NotchFlow.Windows.Interop;
using static NotchFlow.Windows.Interop.NativeMethods;

namespace NotchFlow.Windows.Shell;

/// <summary>
/// Global hotkeys via RegisterHotKey on the island window. These keep settings, hide and exit reachable
/// even when the tray icon is disabled. Registration can fail if another app owns the combination;
/// <see cref="Register"/> reports that so the settings UI can say so.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private readonly WindowSubclass _messages;
    private readonly Dictionary<int, Action> _actions = [];
    private int _nextId = 1;

    public HotkeyService(WindowSubclass messages)
    {
        _messages = messages;
        _messages.Add(OnMessage);
    }

    /// <returns>False if the gesture is invalid or already taken by another application.</returns>
    public bool Register(string gestureText, Action action)
    {
        if (!HotkeyGesture.TryParse(gestureText, out var gesture) || VirtualKey(gesture.Key) is not { } vk)
        {
            return false;
        }
        var mods = MOD_NOREPEAT;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Alt)) mods |= MOD_ALT;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Ctrl)) mods |= MOD_CONTROL;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Shift)) mods |= MOD_SHIFT;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Win)) mods |= MOD_WIN;

        var id = _nextId++;
        if (!RegisterHotKey(_messages.Hwnd, id, mods, vk))
        {
            return false;
        }
        _actions[id] = action;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys)
        {
            UnregisterHotKey(_messages.Hwnd, id);
        }
        _actions.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        _messages.Remove(OnMessage);
    }

    /// <summary>Maps a <see cref="HotkeyGesture.Key"/> to a Win32 virtual-key code.</summary>
    internal static uint? VirtualKey(string key)
    {
        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]))
        {
            return char.ToUpperInvariant(key[0]); // VK_0..VK_9, VK_A..VK_Z match ASCII
        }
        if (key.Length is 2 or 3 && (key[0] is 'F' or 'f') && int.TryParse(key.AsSpan(1), out var f) && f is >= 1 and <= 24)
        {
            return (uint)(0x70 + f - 1);
        }
        return key.ToUpperInvariant() switch
        {
            "SPACE" => 0x20,
            "ENTER" => 0x0D,
            "TAB" => 0x09,
            "ESCAPE" => 0x1B,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            "INSERT" => 0x2D,
            "DELETE" => 0x2E,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            _ => null,
        };
    }

    private nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue((int)wParam, out var action))
        {
            action();
            return 0;
        }
        return null;
    }
}
