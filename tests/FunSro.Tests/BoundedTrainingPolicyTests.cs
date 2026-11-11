using FunSro.Core.Objects;
using FunSro.Training;
using Xunit;

namespace FunSro.Tests;

public class BoundedTrainingPolicyTests
{
    [Theory]
    [InlineData("MOB_CH_MANGNYANG", 1, MonsterRarity.General, true)]
    [InlineData("MOB_CH_MANGNYANG", 5, MonsterRarity.Champion, true)]
    [InlineData("MOB_CH_MANGNYANG", 0, MonsterRarity.General, false)]
    [InlineData("MOB_CH_MANGNYANG", 6, MonsterRarity.General, false)]
    [InlineData("MOB_CH_MANGNYANG", 3, MonsterRarity.Unique, false)]
    [InlineData("MOB_CH_MANGNYANG", 3, MonsterRarity.Giant, false)]
    [InlineData("MOB_T_OTHER", 3, MonsterRarity.General, false)]
    [InlineData(null, 3, MonsterRarity.General, false)]
    public void AllowsMonster_OnlyAcceptsTheExpectedMob(string code, int level, MonsterRarity rarity, bool expected)
    {
        Assert.Equal(expected, BoundedTrainingPolicy.AllowsMonster(code, level, rarity));
    }

    [Fact]
    public void Record_CountsOnlyConfirmedAttacks()
    {
        var policy = new BoundedTrainingPolicy(0, false);

        policy.Record(952, targetId: 1, damage: 10, dead: false, allowedMonster: true);
        policy.Record(951, targetId: 1, damage: 10, dead: false, allowedMonster: true); // wrong skill
        policy.Record(952, targetId: 1, damage: 0, dead: false, allowedMonster: true);  // no damage
        policy.Record(952, targetId: 0, damage: 10, dead: false, allowedMonster: true); // no target
        policy.Record(952, targetId: 1, damage: 10, dead: false, allowedMonster: false); // wrong mob

        Assert.Equal(1, policy.ConfirmedAttacks);
        Assert.Equal(0, policy.ConfirmedKills);
        Assert.False(policy.AdvancedStage);
    }

    [Fact]
    public void Record_CountsEachKilledTargetOnce()
    {
        var policy = new BoundedTrainingPolicy(0, false);

        policy.Record(952, 1, 10, dead: true, allowedMonster: true);
        policy.Record(952, 1, 10, dead: true, allowedMonster: true);
        policy.Record(952, 2, 10, dead: true, allowedMonster: true);

        Assert.Equal(3, policy.ConfirmedAttacks);
        Assert.Equal(2, policy.ConfirmedKills);
        Assert.True(policy.AdvancedStage);
    }

    [Fact]
    public void Record_IsIgnoredAfterCancellation()
    {
        var policy = new BoundedTrainingPolicy(0, false);
        policy.Cancel();

        policy.Record(952, 1, 10, dead: true, allowedMonster: true);

        Assert.True(policy.Cancelled);
        Assert.Equal(0, policy.ConfirmedAttacks);
    }

    [Fact]
    public void StopReason_HealthyStateKeepsRunning()
    {
        var policy = new BoundedTrainingPolicy(0);

        Assert.Null(policy.StopReason(1000, identityValid: true, ready: true, hpPercent: 100, mp: 100));
    }

    [Fact]
    public void StopReason_CancellationWins()
    {
        var policy = new BoundedTrainingPolicy(0);
        policy.Cancel();

        Assert.Equal("Cancelled", policy.StopReason(1000, false, false, 0, 0));
    }

    [Theory]
    [InlineData(false, true, 100, 100, "IdentityLost")]
    [InlineData(true, false, 100, 100, "WorldNotReady")]
    [InlineData(true, true, 69, 100, "HpBelow70Percent")]
    [InlineData(true, true, 100, 67, "InsufficientAttackMP")]
    public void StopReason_ReportsBasicFailures(bool identityValid, bool ready, int hp, int mp, string expected)
    {
        var policy = new BoundedTrainingPolicy(0);

        Assert.Equal(expected, policy.StopReason(1000, identityValid, ready, hp, mp));
    }

    [Fact]
    public void StopReason_HealthIsCheckedBeforeKillCount()
    {
        var policy = new BoundedTrainingPolicy(0, false);
        for (uint id = 1; id <= 3; id++)
            policy.Record(952, id, 10, dead: true, allowedMonster: true);

        Assert.Equal("HpBelow70Percent", policy.StopReason(1000, true, true, 50, 100));
    }

    [Fact]
    public void StopReason_StopsAfterThreeConfirmedKills()
    {
        var policy = new BoundedTrainingPolicy(0, false);
        for (uint id = 1; id <= 3; id++)
            policy.Record(952, id, 10, dead: true, allowedMonster: true);

        Assert.Equal("ThreeConfirmedKills", policy.StopReason(1000, true, true, 100, 100));
    }

    [Fact]
    public void StopReason_StopsAtTheDeadline()
    {
        var policy = new BoundedTrainingPolicy(0, requireCombatProof: false);

        Assert.Null(policy.StopReason(44999, true, true, 100, 100));
        Assert.Equal("45SecondDeadline", policy.StopReason(45000, true, true, 100, 100));
    }

    [Fact]
    public void StopReason_RequiresCombatEvidenceWhenEnabled()
    {
        var policy = new BoundedTrainingPolicy(0);

        Assert.Null(policy.StopReason(14999, true, true, 100, 100));
        Assert.Equal("FirstCombatNotProvenWithin15Seconds", policy.StopReason(15000, true, true, 100, 100));
    }

    [Fact]
    public void StopReason_CombatEvidenceDisablesTheEarlyStop()
    {
        var policy = new BoundedTrainingPolicy(0);
        policy.Record(952, 1, 10, dead: true, allowedMonster: true);

        Assert.Null(policy.StopReason(15000, true, true, 100, 100));
    }
}
