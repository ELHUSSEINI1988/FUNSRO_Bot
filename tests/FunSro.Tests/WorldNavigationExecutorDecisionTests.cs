using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

/// <summary>
///     Exercises the production <see cref="WorldNavigationExecutor" /> decision logic
///     (teleport fee policy and arrival acceptance) without a live game session.
///     These are the exact functions the real executor calls during a native world
///     transition, so they pin the negative guarantees the integration flow depends on.
/// </summary>
public class WorldNavigationExecutorDecisionTests
{
    // ---- Arrival acceptance (B021 vs B023, stale, region, distance) ----

    [Fact]
    public void B021AcknowledgedButNoB023Arrival_IsNotAccepted()
    {
        // changed=false means the teleport serial has not advanced: B021-style ack only.
        Assert.False(WorldNavigationExecutor.ArrivalAccepted(current: true, ready: true, changed: false, region: 20316, expected: 20316, distance: 0));
    }

    [Fact]
    public void StaleOrCancelledSession_IsNotAccepted()
    {
        Assert.False(WorldNavigationExecutor.ArrivalAccepted(current: false, ready: true, changed: true, region: 20316, expected: 20316, distance: 0));
    }

    [Fact]
    public void WrongRegionAfterTransition_IsNotAccepted()
    {
        Assert.False(WorldNavigationExecutor.ArrivalAccepted(current: true, ready: true, changed: true, region: 20317, expected: 20316, distance: 0));
    }

    [Fact]
    public void CoarseArrivalBeyondSeventyFiveMeters_IsNotAccepted()
    {
        Assert.False(WorldNavigationExecutor.ArrivalAccepted(current: true, ready: true, changed: true, region: 20316, expected: 20316, distance: 80));
    }

    [Fact]
    public void NonFiniteDistance_IsNotAccepted()
    {
        Assert.False(WorldNavigationExecutor.ArrivalAccepted(current: true, ready: true, changed: true, region: 20316, expected: 20316, distance: double.NaN));
    }

    [Fact]
    public void ValidTransitionArrivalWithinCoarseRadius_IsAccepted()
    {
        Assert.True(WorldNavigationExecutor.ArrivalAccepted(current: true, ready: true, changed: true, region: 20316, expected: 20316, distance: 60));
    }

    // ---- Teleport fee policy (budget zero must not authorize spending) ----

    [Fact]
    public void ZeroBudget_DoesNotAuthorizePaidTeleport()
    {
        Assert.False(WorldNavigationExecutor.FeeAllowed(fee: 50000, spent: 0, budget: 0, gold: 1_000_000));
    }

    [Fact]
    public void ZeroBudget_StillAllowsFreeTeleport()
    {
        Assert.True(WorldNavigationExecutor.FeeAllowed(fee: 0, spent: 0, budget: 0, gold: 0));
    }

    [Fact]
    public void NegativeFee_IsRejected()
    {
        Assert.False(WorldNavigationExecutor.FeeAllowed(fee: -1, spent: 0, budget: 100000, gold: 1_000_000));
    }

    [Fact]
    public void NegativeBudget_IsRejected()
    {
        Assert.False(WorldNavigationExecutor.FeeAllowed(fee: 1000, spent: 0, budget: -1, gold: 1_000_000));
    }

    [Fact]
    public void InsufficientGold_IsRejected()
    {
        Assert.False(WorldNavigationExecutor.FeeAllowed(fee: 50000, spent: 0, budget: 50000, gold: 49999));
    }

    [Fact]
    public void SpentPlusFeeWithinBudgetAndEnoughGold_IsAllowed()
    {
        Assert.True(WorldNavigationExecutor.FeeAllowed(fee: 10000, spent: 20000, budget: 50000, gold: 1_000_000));
    }
}
