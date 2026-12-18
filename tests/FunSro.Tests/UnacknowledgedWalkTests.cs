using FunSro.Core.Components;
using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

public class UnacknowledgedWalkTests
{
    [Theory]
    [InlineData("B023StopPosition", 2, 120, false, true, true)]
    [InlineData("B023StopPosition", 2, 120, true, true, false)]
    [InlineData("B023StopPosition", 1, 120, false, true, false)]
    [InlineData("B023StopPosition", 2, 90, false, true, false)]
    [InlineData("B023StopPosition", 2, 120, false, false, false)]
    [InlineData("3028Source", 2, 120, false, true, false)]
    [InlineData("EstimatedPosition", 2, 120, false, true, false)]
    public void ReconciliationRequiresAnOwnedFreshServerStop(string origin, long sequence, long tick,
        bool moving, bool sameSession, bool expected)
    {
        var session = new object();
        var position = new Position(100, 100);
        var move = new WaypointPositions.MoveAttempt(1, 100, session, new object(), "Script", 0,
            new Position(90, 100), position, null, 1, false, 0x7021);
        var stop = new WaypointPositions.Sample(sequence, tick, position, sameSession ? session : new object())
            { Origin = origin };
        Assert.Equal(expected, WaypointPositions.CanReconcileScriptMove(move, stop, null, 150, moving));
    }
}
