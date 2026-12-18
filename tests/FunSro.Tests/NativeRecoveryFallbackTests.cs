using FunSro.Core.Components;
using FunSro.Training.Bundle.Movement;
using Xunit;

namespace FunSro.Tests;

public class NativeRecoveryFallbackTests
{
    [Theory]
    [InlineData(true, false, true, false, true, 0)]
    [InlineData(false, false, true, true, false, 0)]
    [InlineData(false, true, false, true, false, 0)]
    [InlineData(false, true, true, false, false, 1)]
    [InlineData(false, true, true, true, true, 1)]
    public void ProductionGraphContinuationAttemptsAtMostOneReplan(bool succeeded, bool preDispatchClearanceFailure,
        bool ownsStop, bool widerResult, bool expected, int expectedAttempts)
    {
        var attempts = 0;
        var result = LocalObstacleRecovery.CompleteNativeGraphRecovery(succeeded, preDispatchClearanceFailure,
            () => ownsStop, () => { attempts++; return widerResult; });
        Assert.Equal(expected, result);
        Assert.Equal(expectedAttempts, attempts);
    }

    [Theory]
    [InlineData("EstimatedPosition", true, true, 0, false)]
    [InlineData("B021Source", true, true, 0, false)]
    [InlineData("B023StopPosition", false, true, 0, false)]
    [InlineData("B023StopPosition", true, false, 0, false)]
    [InlineData("B023StopPosition", true, true, 3001, false)]
    [InlineData("B023StopPosition", true, true, 10, true)]
    public void ReplanAdmissionRequiresCurrentAuthoritativeStop(string origin, bool sameSession, bool current,
        int age, bool expected)
    {
        var session = new object();
        var sample = new WaypointPositions.Sample(1, 100, default, session) { Origin = origin };
        var admitted = LocalObstacleRecovery.CompleteNativeGraphRecovery(false, true,
            () => WaypointPositions.CanRecover(sample, sameSession ? session : new object(), 100 + age, current, true),
            () => true);
        Assert.Equal(expected, admitted);
    }
}
