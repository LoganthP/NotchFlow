namespace NotchFlow.App;

/// <summary>
/// Command-line switches. Also used for redirected activations from a second launch.
/// <list type="bullet">
/// <item><c>--background</c>: start without opening settings (used by the sign-in registration).</item>
/// <item><c>--settings [section]</c>: open settings (default when launched from the Start menu).</item>
/// <item><c>--toggle</c>: show or hide the island.</item>
/// <item><c>--safe-mode</c>: start with only essential clock module and reduced visual effects.</item>
/// <item><c>--exit</c>: shut down the running instance.</item>
/// </list>
/// </summary>
public sealed record LaunchOptions(bool Background, bool OpenSettings, string? Section, bool Toggle, bool Exit, bool SafeMode = false)
{
    public static LaunchOptions Parse(IEnumerable<string> args)
    {
        var list = args.Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        bool Has(string flag) => list.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        string? section = null;
        var idx = list.FindIndex(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase));
        if (idx >= 0 && idx + 1 < list.Count && !list[idx + 1].StartsWith("--", StringComparison.Ordinal))
        {
            section = list[idx + 1];
        }

        var background = Has("--background");
        var exit = Has("--exit");
        var toggle = Has("--toggle");
        var safeMode = Has("--safe-mode");
        // A plain launch (no switches) means the user opened the app: show settings.
        var openSettings = idx >= 0 || (!background && !exit && !toggle);
        return new LaunchOptions(background, openSettings, section, toggle, exit, safeMode);
    }

    /// <summary>Splits a raw command line (as delivered with a redirected activation) into arguments.</summary>
    public static IEnumerable<string> SplitCommandLine(string commandLine)
    {
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in commandLine)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }
        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }
}
