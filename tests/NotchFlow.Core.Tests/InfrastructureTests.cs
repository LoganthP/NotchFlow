using NotchFlow.Core.Events;
using NotchFlow.Infrastructure.Caching;
using NotchFlow.Infrastructure.Updates;

namespace NotchFlow.Core.Tests;

public class InfrastructureTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.1", -1)]
    [InlineData("1.2.0", "1.10.0", -1)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10", -1)]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", -1)]
    [InlineData("1.0.0-rc.1", "1.0.0", -1)]
    [InlineData("2.0.0+build.5", "2.0.0", 0)]
    public void SemVer_precedence(string a, string b, int expected)
    {
        Assert.Equal(expected, Math.Sign(SemanticVersion.Parse(a).CompareTo(SemanticVersion.Parse(b))));
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("v1.0.0")]
    [InlineData("1.0.0-")]
    [InlineData("1..0")]
    public void SemVer_rejects_malformed(string text) => Assert.False(SemanticVersion.TryParse(text, out _));

    [Fact]
    public void Update_picker_respects_channel_and_trusted_hosts()
    {
        UpdateChecker.GitHubRelease R(string tag, bool pre = false, string host = "github.com") => new()
        {
            TagName = tag,
            Prerelease = pre,
            HtmlUrl = $"https://{host}/LoganthP/NotchFlow/releases/tag/{tag}",
            Assets = [new() { Name = $"NotchFlow-{tag}-setup-x64.exe", BrowserDownloadUrl = $"https://github.com/LoganthP/NotchFlow/releases/download/{tag}/x.exe" }],
        };
        var releases = new[] { R("v0.9.0"), R("v1.1.0-beta.1", pre: true), R("v1.0.0"), R("v9.9.9", host: "evil.example") };
        var current = SemanticVersion.Parse("0.9.0");

        var stable = UpdateChecker.Pick(releases, current, includePrereleases: false)!;
        Assert.Equal("1.0.0", stable.Version.ToString());
        Assert.NotNull(stable.InstallerUrl);

        var pre = UpdateChecker.Pick(releases, current, includePrereleases: true)!;
        Assert.Equal("1.1.0-beta.1", pre.Version.ToString());

        Assert.Null(UpdateChecker.Pick(releases, SemanticVersion.Parse("1.0.0"), false));
    }

    [Fact]
    public void Artwork_cache_dedupes_and_is_bounded()
    {
        var cache = new ArtworkCache(maxEntries: 2, maxBytes: 1000);
        var k1 = cache.Add(new byte[100]);
        Assert.Equal(k1, cache.Add(new byte[100]));
        Assert.Equal(1, cache.Count);

        cache.Add(Enumerable.Repeat((byte)1, 100).ToArray());
        cache.Add(Enumerable.Repeat((byte)2, 100).ToArray());
        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet(k1, out _)); // least recently used evicted

        cache.Add(new byte[2000]); // larger than the budget: not stored
        Assert.True(cache.Bytes <= 1000);
    }

    [Fact]
    public void Event_bus_isolates_faulty_handlers_and_unsubscribes()
    {
        var bus = new EventBus();
        var received = new List<int>();
        using (bus.Subscribe<int>(_ => throw new InvalidOperationException()))
        using (bus.Subscribe<int>(received.Add))
        {
            bus.Publish(1);
        }
        bus.Publish(2);
        Assert.Equal([1], received);
    }
}
