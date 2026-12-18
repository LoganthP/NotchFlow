using NotchFlow.Windows.Display;
using NotchFlow.Windows.Media;
using NotchFlow.Windows.Shell;

namespace NotchFlow.Windows.Tests;

/// <summary>Skips on non-Windows hosts so the suite can run in Linux CI too.</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Requires Windows.";
        }
    }
}

public class MappingTests
{
    [Theory]
    [InlineData("N", 0x4Eu)]
    [InlineData("7", 0x37u)]
    [InlineData("F1", 0x70u)]
    [InlineData("F24", 0x87u)]
    [InlineData("Space", 0x20u)]
    [InlineData("PageDown", 0x22u)]
    public void Hotkey_keys_map_to_virtual_keys(string key, uint vk) => Assert.Equal(vk, HotkeyService.VirtualKey(key));

    [Fact]
    public void Unknown_key_has_no_virtual_key() => Assert.Null(HotkeyService.VirtualKey("Banana"));

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("msedge.exe", "Microsoft Edge")]
    [InlineData("Brave", "Brave")]
    [InlineData("chrome.exe", "Google Chrome")]
    [InlineData("AppleMusic", "Apple Music")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    public void Media_app_names_are_friendly(string aumid, string expected) => Assert.Equal(expected, MediaSessionService.FriendlyAppName(aumid));

    [Fact]
    public void Active_session_prefers_playing_browser_video_over_paused_windows_current()
    {
        var t0 = DateTimeOffset.UtcNow;
        var pausedMusic = new Core.Platform.MediaSessionInfo(
            "spotify#1", "Spotify.exe", "Spotify", "Song", "Artist", "Album",
            Core.Platform.PlaybackStatus.Paused, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(180), true, true, true, true, t0);
        var playingVideo = new Core.Platform.MediaSessionInfo(
            "brave#1", "Brave", "Brave", "Short Clip", "Creator", null,
            Core.Platform.PlaybackStatus.Playing, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(45), true, false, false, true, t0.AddSeconds(1),
            Kind: Core.Platform.MediaPlaybackKind.Video);

        var picked = MediaSessionService.SelectActiveSession([pausedMusic, playingVideo], pausedMusic, preferred: null);
        Assert.Same(playingVideo, picked);
    }

    [Fact]
    public void Active_session_honors_user_preference_over_other_playing_session()
    {
        var t0 = DateTimeOffset.UtcNow;
        var paused = new Core.Platform.MediaSessionInfo(
            "chrome#1", "Chrome", "Google Chrome", "Track", "Artist", null,
            Core.Platform.PlaybackStatus.Paused, null, null, true, false, false, false, t0);
        var playing = new Core.Platform.MediaSessionInfo(
            "brave#1", "Brave", "Brave", "Video", null, null,
            Core.Platform.PlaybackStatus.Playing, null, null, true, false, false, false, t0,
            Kind: Core.Platform.MediaPlaybackKind.Video);

        var picked = MediaSessionService.SelectActiveSession([paused, playing], playing, preferred: paused);
        Assert.Same(paused, picked);
    }

    [Fact]
    public void Active_session_keeps_buffering_session_when_nothing_is_playing()
    {
        var t0 = DateTimeOffset.UtcNow;
        var paused = new Core.Platform.MediaSessionInfo(
            "spotify#1", "Spotify.exe", "Spotify", "Old", "Artist", null,
            Core.Platform.PlaybackStatus.Paused, null, null, true, false, false, false, t0);
        var buffering = new Core.Platform.MediaSessionInfo(
            "brave#1", "Brave", "Brave", "Next Short", "Creator", null,
            Core.Platform.PlaybackStatus.Buffering, null, null, true, false, false, false, t0,
            Kind: Core.Platform.MediaPlaybackKind.Video);

        var picked = MediaSessionService.SelectActiveSession([paused, buffering], paused, preferred: null);
        Assert.Same(buffering, picked);
    }

    [Fact]
    public void Startup_command_quotes_path_and_starts_in_background()
    {
        var reg = new StartupRegistration(@"C:\Users\me\AppData\Local\Programs\NotchFlow\NotchFlow.exe");
        Assert.Equal("\"C:\\Users\\me\\AppData\\Local\\Programs\\NotchFlow\\NotchFlow.exe\" --background", reg.Command);
    }
}

public class WindowsIntegrationTests
{
    [WindowsFact]
    public void Monitors_are_enumerated_with_a_primary_and_sane_scale()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new MonitorService();
        Assert.NotEmpty(service.Monitors);
        Assert.Single(service.Monitors, m => m.IsPrimary);
        Assert.All(service.Monitors, m => Assert.InRange(m.Scale, 1.0, 5.0));
    }

    [WindowsFact]
    public void Startup_registration_round_trips_in_hkcu()
    {
        if (!OperatingSystem.IsWindows()) return;
        var reg = new StartupRegistration(Path.Combine(Path.GetTempPath(), "NotchFlowTest.exe"));
        var before = reg.IsEnabled;
        try
        {
            reg.SetEnabled(true);
            Assert.True(reg.IsEnabled);
            reg.SetEnabled(false);
            Assert.False(reg.IsEnabled);
        }
        finally
        {
            reg.SetEnabled(before);
        }
    }

    [WindowsFact]
    public void Fullscreen_detector_does_not_throw()
    {
        if (!OperatingSystem.IsWindows()) return;
        _ = new FullscreenDetector(() => 0).IsFullscreenActive();
    }
}
