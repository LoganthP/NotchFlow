using NotchFlow.App;

namespace NotchFlow.Core.Tests;

public class LaunchOptionsTests
{
    [Fact]
    public void Plain_launch_opens_settings()
    {
        var o = LaunchOptions.Parse([]);
        Assert.True(o.OpenSettings);
        Assert.False(o.Background);
    }

    [Fact]
    public void Background_launch_does_not_open_settings()
    {
        var o = LaunchOptions.Parse(["--background"]);
        Assert.True(o.Background);
        Assert.False(o.OpenSettings);
    }

    [Fact]
    public void Settings_section_is_parsed()
    {
        var o = LaunchOptions.Parse(["--settings", "Shortcuts"]);
        Assert.True(o.OpenSettings);
        Assert.Equal("Shortcuts", o.Section);
    }

    [Fact]
    public void Exit_and_toggle_are_recognised_case_insensitively()
    {
        Assert.True(LaunchOptions.Parse(["--EXIT"]).Exit);
        Assert.True(LaunchOptions.Parse(["--toggle"]).Toggle);
        Assert.False(LaunchOptions.Parse(["--toggle"]).OpenSettings);
    }

    [Fact]
    public void Safe_mode_switch_is_parsed()
    {
        var o = LaunchOptions.Parse(["--safe-mode"]);
        Assert.True(o.SafeMode);
        Assert.True(o.OpenSettings);
    }

    [Fact]
    public void Redirected_command_line_is_split_with_quotes()
    {
        var parts = LaunchOptions.SplitCommandLine("\"C:\\Program Files\\NotchFlow\\NotchFlow.exe\" --settings  About").ToList();
        Assert.Equal(["C:\\Program Files\\NotchFlow\\NotchFlow.exe", "--settings", "About"], parts);
    }
}
