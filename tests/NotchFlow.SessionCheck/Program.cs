using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using NotchFlow.Windows.Media;
using NotchFlow.Core.Platform;

using var player = new MediaPlayer();
player.CommandManager.IsEnabled = false;
var smtc = player.SystemMediaTransportControls;
smtc.IsEnabled = true;
smtc.IsPlayEnabled = true;
smtc.IsPauseEnabled = true;
smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
var display = smtc.DisplayUpdater;
display.Type = MediaPlaybackType.Music;
await using var reader = new MediaSessionService();
await reader.InitializeAsync();
try
{
    foreach (var title in new[] { "NF Test A", "NF Test B", "NF Test C" })
    {
        var bytes = File.ReadAllBytes(title == "NF Test A" ? "assets/notchflow-1024.png" : "docs/verification/Weather.png");
        using var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream);
        writer.WriteBytes(bytes);
        await writer.StoreAsync();
        stream.Seek(0);
        display.MusicProperties.Title = title;
        display.MusicProperties.Artist = "NotchFlow QA";
        display.Thumbnail = title == "NF Test C" ? null : RandomAccessStreamReference.CreateFromStream(stream);
        display.Update();
        for (int i = 0; i < 40 && !reader.Sessions.Any(x=>x.Title == title); i++) await Task.Delay(100);
        var session = reader.Sessions.SingleOrDefault(x=>x.Title == title);
        if (session == null) { Console.WriteLine("No test session registered"); return 1; }
        reader.SelectSession(session.SessionId);
        await Task.Delay(500);
        var art = await reader.GetThumbnailAsync(session.SessionId, default);
        Console.WriteLine($"{title}: identity {session.SessionId}, input {bytes.Length}, output {art?.Length}, equal {art?.SequenceEqual(bytes)}");
        if (title == "NF Test C" ? art != null : art == null || !art.SequenceEqual(bytes)) return 2;
        await Task.Delay(900);
    }
    smtc.PlaybackStatus = MediaPlaybackStatus.Paused;
    await Task.Delay(1000);
    Console.WriteLine("Paused: " + reader.CurrentSession?.Status);
    if (reader.CurrentSession?.Status != PlaybackStatus.Paused) return 3;
    smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
    await Task.Delay(1000);
    if (reader.Sessions.Any(s => s.Title.StartsWith("NF Test", StringComparison.Ordinal))) return 4;
    Console.WriteLine("Removed: " + !reader.Sessions.Any(s => s.Title.StartsWith("NF Test", StringComparison.Ordinal)));
}
finally { smtc.IsEnabled = false; }
return 0;