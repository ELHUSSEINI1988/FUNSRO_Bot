using FunSro.Training.Bundle.Target;
using Xunit;

namespace FunSro.Tests;

public class FailedApproachLifetimeTests
{
    [Fact]
    public void FreshFailure_SameActor_SameRegion_Kept()
    {
        Assert.True(TargetBundle.KeepFailedApproach(1000, true, true, 0, false));
    }

    [Fact]
    public void DifferentActor_NotKept()
    {
        Assert.False(TargetBundle.KeepFailedApproach(1000, false, true, 0, false));
    }

    [Fact]
    public void DifferentRegion_NotKept()
    {
        Assert.False(TargetBundle.KeepFailedApproach(1000, true, false, 0, false));
    }

    [Fact]
    public void NewEvidence_ClearsRestriction()
    {
        Assert.False(TargetBundle.KeepFailedApproach(1000, true, true, 0, true));
    }

    [Fact]
    public void Expired_NotKept()
    {
        Assert.False(TargetBundle.KeepFailedApproach((int)TargetBundle.FailedApproachRetentionMs, true, true, 0, false));
    }

    [Fact]
    public void Boundary_239999_Kept()
    {
        Assert.True(TargetBundle.KeepFailedApproach(239999, true, true, 0, false));
    }

    [Fact]
    public void Boundary_240000_Expired()
    {
        Assert.False(TargetBundle.KeepFailedApproach(240000, true, true, 0, false));
    }

    [Fact]
    public void Boundary_240001_Expired()
    {
        Assert.False(TargetBundle.KeepFailedApproach(240001, true, true, 0, false));
    }

    [Fact]
    public void MeaningfulDisplacement_NotKept()
    {
        Assert.False(TargetBundle.KeepFailedApproach(1000, true, true, 5.0, false));
    }

    [Fact]
    public void MinorDisplacement_Kept()
    {
        Assert.True(TargetBundle.KeepFailedApproach(1000, true, true, 0.5, false));
    }

    [Fact]
    public void NegativeAge_NotKept()
    {
        Assert.False(TargetBundle.KeepFailedApproach(-1, true, true, 0, false));
    }
}
