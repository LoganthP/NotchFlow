using Microsoft.Extensions.Time.Testing;
using NotchFlow.Core.Activities;

namespace NotchFlow.Core.Tests;

public class ActivitySchedulerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));

    private static Activity Make(string id, ActivityPriority p = ActivityPriority.Normal, PersistencePolicy persistence = PersistencePolicy.Persistent,
        string module = "m", DateTimeOffset? expires = null, string title = "t", string? replacement = null, string? group = null) => new()
    {
        Id = id,
        SourceModuleId = module,
        Category = ActivityCategory.Custom,
        Priority = p,
        Title = title,
        Persistence = persistence,
        ExpiresAt = expires,
        ReplacementKey = replacement,
        GroupKey = group,
    };

    [Fact]
    public void Highest_priority_persistent_activity_is_primary()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("low", ActivityPriority.Low));
        s.Publish(Make("high", ActivityPriority.High));
        s.Publish(Make("normal"));

        Assert.Equal("high", s.Current.Primary!.Id);
        Assert.Equal(["high", "normal", "low"], s.Current.All.Select(a => a.Id));
    }

    [Fact]
    public void Temporary_overrides_then_returns_to_previous_after_expiry()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("music"));
        s.Publish(Make("volume", persistence: PersistencePolicy.Temporary, expires: _time.GetUtcNow().AddSeconds(2)));

        Assert.Equal("volume", s.Current.Primary!.Id);

        _time.Advance(TimeSpan.FromSeconds(2.1)); // fires the internal expiry timer
        Assert.Equal("music", s.Current.Primary!.Id);
        Assert.DoesNotContain(s.Current.All, a => a.Id == "volume");
    }

    [Fact]
    public void Lower_priority_temporary_does_not_override()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("music", ActivityPriority.High));
        s.Publish(Make("hint", ActivityPriority.Low, PersistencePolicy.Temporary, expires: _time.GetUtcNow().AddSeconds(5)));

        Assert.Equal("music", s.Current.Primary!.Id);
    }

    [Fact]
    public void Duplicate_publication_does_not_raise_change()
    {
        using var s = new ActivityScheduler(_time);
        var raised = 0;
        s.Changed += (_, _) => raised++;

        Assert.True(s.Publish(Make("a")));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(s.Publish(Make("a") with { Timestamp = _time.GetUtcNow() }));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Replacement_key_supersedes_older_activity_from_same_module()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("dl-1", replacement: "download"));
        s.Publish(Make("dl-2", replacement: "download"));
        s.Publish(Make("other-module", module: "x", replacement: "download"));

        Assert.Equal(["dl-2", "other-module"], s.Current.All.Select(a => a.Id).Order());
    }

    [Fact]
    public void Grouped_notifications_collapse_with_count()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("n1", group: "mail"));
        s.Publish(Make("n2", group: "mail"));
        s.Publish(Make("n3", group: "mail"));

        var only = Assert.Single(s.Current.All);
        Assert.Equal("n3", only.Id);
        Assert.Equal(3, only.GroupCount);
    }

    [Fact]
    public void Pinned_activity_wins_over_higher_priority_persistent()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("timer", ActivityPriority.Low));
        s.Publish(Make("music", ActivityPriority.High));
        s.Pin("timer");

        Assert.Equal("timer", s.Current.Primary!.Id);
        s.Unpin("timer");
        Assert.Equal("music", s.Current.Primary!.Id);
    }

    [Fact]
    public void User_selected_primary_is_honoured_until_it_ends()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("music", ActivityPriority.High));
        s.Publish(Make("timer"));
        s.SelectPrimary("timer");
        Assert.Equal("timer", s.Current.Primary!.Id);

        s.End("timer");
        Assert.Equal("music", s.Current.Primary!.Id);
    }

    [Fact]
    public void Dismissed_activity_is_suppressed_until_module_ends_it()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("music"));
        s.Dismiss("music");
        Assert.False(s.Publish(Make("music", title: "next song")));
        Assert.Null(s.Current.Primary);

        s.End("music");
        Assert.True(s.Publish(Make("music", title: "later")));
    }

    [Fact]
    public void Disabled_module_is_ignored_and_its_activities_removed()
    {
        using var s = new ActivityScheduler(_time);
        s.Publish(Make("a", module: "media"));
        s.SetModulePreference("media", new ModulePreference(Enabled: false));

        Assert.Empty(s.Current.All);
        Assert.False(s.Publish(Make("b", module: "media")));
    }

    [Fact]
    public void Module_priority_override_is_applied()
    {
        using var s = new ActivityScheduler(_time);
        s.SetModulePreference("clock", new ModulePreference(true, ActivityPriority.Urgent));
        s.Publish(Make("clock", ActivityPriority.Ambient, module: "clock"));
        s.Publish(Make("music", ActivityPriority.High));

        Assert.Equal("clock", s.Current.Primary!.Id);
    }

    [Fact]
    public void Capacity_is_bounded_and_evicts_least_important()
    {
        using var s = new ActivityScheduler(_time, capacity: 3);
        s.Publish(Make("keep-high", ActivityPriority.High));
        s.Publish(Make("low", ActivityPriority.Low));
        _time.Advance(TimeSpan.FromSeconds(1));
        s.Publish(Make("normal"));
        s.Publish(Make("normal-2"));

        Assert.Equal(3, s.Current.All.Count);
        Assert.DoesNotContain(s.Current.All, a => a.Id == "low");
    }

    [Fact]
    public void Already_expired_activity_is_rejected()
    {
        using var s = new ActivityScheduler(_time);
        Assert.False(s.Publish(Make("old", expires: _time.GetUtcNow().AddSeconds(-1))));
    }

    [Fact]
    public void Secondary_indicators_are_limited_and_exclude_primary()
    {
        using var s = new ActivityScheduler(_time, maxSecondary: 2);
        s.Publish(Make("a", ActivityPriority.Urgent));
        s.Publish(Make("b", ActivityPriority.High));
        s.Publish(Make("c"));
        s.Publish(Make("d", ActivityPriority.Low));

        Assert.Equal("a", s.Current.Primary!.Id);
        Assert.Equal(["b", "c"], s.Current.Secondary.Select(x => x.Id));
    }

    [Fact]
    public void Max_secondary_can_change_live()
    {
        using var s = new ActivityScheduler(_time, maxSecondary: 2);
        s.Publish(Make("a", ActivityPriority.Urgent));
        s.Publish(Make("b", ActivityPriority.High));
        s.Publish(Make("c"));
        s.SetMaxSecondary(0);
        Assert.Empty(s.Current.Secondary);
        s.SetMaxSecondary(9);
        Assert.Equal(2, s.Current.Secondary.Count);
    }

    [Fact]
    public void Concurrent_publishing_is_safe()
    {
        using var s = new ActivityScheduler(_time, capacity: 1000);
        Parallel.For(0, 500, i => s.Publish(Make($"a{i}", (ActivityPriority)(i % 5 * 10))));
        Assert.Equal(500, s.Current.All.Count);
        Assert.Equal(ActivityPriority.Urgent, s.Current.Primary!.Priority);
    }
}
