namespace NotchFlow.Infrastructure.Configuration;

public enum SetupState { NotStarted, InProgress, Completed, Skipped }

/// <summary>The file itself is the launch claim. A malformed or interrupted claim fails closed.</summary>
public sealed class OnboardingStore(AppPaths paths)
{
    private readonly string _path = Path.Combine(paths.Root, "onboarding.state");

    public SetupState State
    {
        get
        {
            try
            {
                if (!File.Exists(_path)) return SetupState.NotStarted;
                if (Enum.TryParse<SetupState>(File.ReadAllText(_path), out var value) &&
                    value is SetupState.Completed or SetupState.Skipped) return value;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return SetupState.InProgress;
        }
    }

    public bool Claim(bool safeMode)
    {
        if (File.Exists(_path)) return false;
        var existing = File.Exists(paths.SettingsFile) || File.Exists(paths.SettingsBackupFile);
        var state = existing ? SetupState.Completed : safeMode ? SetupState.Skipped : SetupState.InProgress;
        return Save(state, replace: false) && state == SetupState.InProgress;
    }

    public bool Finish(bool completed) => Save(completed ? SetupState.Completed : SetupState.Skipped, replace: true);

    private bool Save(SetupState state, bool replace)
    {
        var temporary = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(paths.Root);
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(state.ToString()));
                file.Flush(true);
            }
            File.Move(temporary, _path, replace);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); } catch (Exception) { }
            return false;
        }
    }
}
