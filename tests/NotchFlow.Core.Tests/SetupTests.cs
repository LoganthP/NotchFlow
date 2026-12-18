using NotchFlow.Infrastructure;
using NotchFlow.Infrastructure.Configuration;

namespace NotchFlow.Core.Tests;

public sealed class SetupTests : IDisposable
{
    private readonly AppPaths _paths = new(Directory.CreateTempSubdirectory().FullName);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Finish_survives_configuration_reset_and_restart(bool complete)
    {
        var store = new OnboardingStore(_paths);
        Assert.True(store.Claim(false));
        Assert.True(store.Finish(complete));
        var restart = new OnboardingStore(_paths);
        Assert.False(restart.Claim(false));
        Assert.Equal(complete ? SetupState.Completed : SetupState.Skipped, restart.State);
    }

    [Fact]
    public void Interrupted_setup_never_replays()
    {
        Assert.True(new OnboardingStore(_paths).Claim(false));
        var restart = new OnboardingStore(_paths);
        Assert.False(restart.Claim(false));
        Assert.Equal(SetupState.InProgress, restart.State);
    }

    [Fact]
    public void Upgrade_with_only_backup_is_retained()
    {
        File.WriteAllText(_paths.SettingsBackupFile, "{}");
        Assert.False(new OnboardingStore(_paths).Claim(false));
        File.Delete(_paths.SettingsBackupFile);
        Assert.False(new OnboardingStore(_paths).Claim(false));
    }

    [Fact]
    public void Safe_mode_skips_and_does_not_rearm()
    {
        Assert.False(new OnboardingStore(_paths).Claim(true));
        Assert.False(new OnboardingStore(_paths).Claim(false));
    }

    [Fact]
    public async Task Only_one_concurrent_claim_succeeds()
    {
        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => new OnboardingStore(_paths).Claim(false))));
        Assert.Single(attempts, x => x);
    }

    public void Dispose() => Directory.Delete(_paths.Root, recursive: true);
}
