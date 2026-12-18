namespace NotchFlow.Infrastructure;

/// <summary>Per-user locations. Everything lives under %LOCALAPPDATA%\NotchFlow; nothing is written elsewhere.</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotchFlow");
    }

    public string Root { get; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string SettingsBackupFile => Path.Combine(Root, "settings.backup.json");
    public string LogDirectory => Path.Combine(Root, "logs");
    public string ThemesDirectory => Path.Combine(Root, "themes");
    public string CrashMarkerFile => Path.Combine(Root, ".running");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(ThemesDirectory);
    }
}
