namespace NotchFlow.Core.Settings;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A parsed global hotkey such as "Ctrl+Alt+N". <see cref="Key"/> is the key name;
/// the Windows layer maps it to a virtual-key code.
/// </summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    private static readonly HashSet<string> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Space", "Enter", "Tab", "Escape", "Home", "End", "PageUp", "PageDown", "Insert", "Delete",
        "Up", "Down", "Left", "Right",
    };

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false; // a global hotkey without a modifier would hijack normal typing
        }

        var mods = HotkeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            var mod = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => HotkeyModifiers.Ctrl,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                "WIN" or "WINDOWS" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (mod == HotkeyModifiers.None || mods.HasFlag(mod))
            {
                return false;
            }
            mods |= mod;
        }

        var key = parts[^1];
        var valid = (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]))
            || NamedKeys.Contains(key)
            || (key.Length is 2 or 3 && (key[0] is 'F' or 'f') && int.TryParse(key[1..], out var f) && f is >= 1 and <= 24);
        if (!valid)
        {
            return false;
        }

        gesture = new HotkeyGesture(mods, key.Length == 1 ? key.ToUpperInvariant() : key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(Key);
        return string.Join('+', parts);
    }
}
