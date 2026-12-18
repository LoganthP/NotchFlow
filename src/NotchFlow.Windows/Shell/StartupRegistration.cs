using Microsoft.Win32;
using NotchFlow.Core.Platform;

namespace NotchFlow.Windows.Shell;

/// <summary>
/// Per-user "launch at sign-in" via HKCU\...\Run. No elevation needed; the uninstaller removes the value.
/// </summary>
public sealed class StartupRegistration(string executablePath) : IStartupRegistration
{
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "NotchFlow";

    public string Command => $"\"{executablePath}\" --background";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string v && string.Equals(v, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
