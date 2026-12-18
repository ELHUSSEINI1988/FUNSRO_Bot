using FunSro.Training.Bundle.Target;
using Xunit;

namespace FunSro.Tests;

public class CorridorAdmissionTests
{
    private static CorridorAdmission.FailedApproach Failed(uint monster, int region, double x, double y, int session, string approach) => new CorridorAdmission.FailedApproach
    {
        MonsterId = monster, RegionId = region, TargetX = x, TargetY = y, SessionGeneration = session, ApproachKey = approach, FailedAt = 1000, HasNewEvidence = false,
    };

    [Fact]
    public void SameBlockedCorridor_Excluded()
    {
        var f = Failed(1, 1, 10, 20, 1, "corridor-A");
        Assert.True(CorridorAdmission.IsExcluded(f, 1, 1, 10, 20, 1, false));
    }

    [Fact]
    public void DifferentMonster_Allowed()
    {
        var f = Failed(1, 1, 10, 20, 1, "corridor-A");
        Assert.False(CorridorAdmission.IsExcluded(f, 2, 1, 10, 20, 1, false));
    }

    [Fact]
    public void ExpiredTargetTimeout_DoesNotBypass()
    {
        var f = Failed(1, 1, 10, 20, 1, "corridor-A");
        Assert.True(CorridorAdmission.IsExcluded(f, 1, 1, 10, 20, 1, false));
    }

    [Fact]
    public void NewEvidence_PermitReconsideration()
    {
        var f = Failed(1, 1, 10, 20, 1, "corridor-A");
        Assert.False(CorridorAdmission.IsExcluded(f, 1, 1, 10, 20, 1, true));
    }

    [Fact]
    public void MinorDisplacement_DoesNotClear()
    {
        var f = Failed(1, 1, 10, 20, 1, "corridor-A");
        Assert.True(CorridorAdmission.IsExcluded(f, 1, 1, 10.1, 20.1, 1, false));
    }

    [Fact]
    public void SessionChange_Invalidates()
    {
        var f = Failed(1, 1, 10, 20, 1, "corridor-A");
        Assert.False(CorridorAdmission.IsExcluded(f, 1, 1, 10, 20, 2, false));
    }
}
