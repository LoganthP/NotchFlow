using NotchFlow.Core.Widgets;

namespace NotchFlow.Core.Tests;

public class TriggerTests
{
    [Fact]
    public void First_rule_wins_and_threshold_requires_recovery_and_cooldown()
    {
        var engine = new TriggerEngine();
        TriggerRule[] rules = [new() { Event = TriggerEvent.CpuHigh }, new() { Event = TriggerEvent.MemoryHigh }];
        TriggerRule? Evaluate(int time, int value) => engine.Evaluate(rules, DateTimeOffset.UnixEpoch.AddSeconds(time), _ => value);
        Assert.Null(Evaluate(0, 50));
        Assert.Same(rules[0], Evaluate(1, 88));
        Assert.Null(Evaluate(2, 89));
        Assert.Null(Evaluate(3, 79));
        Assert.Null(Evaluate(4, 90) is { } hit && hit.Id == rules[0].Id ? hit : null);
        Assert.Null(Evaluate(40, 81));
        Assert.Null(Evaluate(42, 90));
        Assert.Null(Evaluate(43, 78));
        Assert.Same(rules[0], Evaluate(44, 86));
    }

    [Fact]
    public void Absent_application_does_not_emit_close_on_startup()
    {
        var engine = new TriggerEngine();
        TriggerRule[] rules = [new() { Event = TriggerEvent.ApplicationCloses }];
        TriggerRule? Read(double? present) => engine.Evaluate(rules, DateTimeOffset.UtcNow, _ => present);
        Assert.Null(Read(0));
        Assert.Null(Read(1));
        Assert.Null(Read(null));
        Assert.Same(rules[0], Read(0));
        Assert.Null(Read(0));
    }
}
