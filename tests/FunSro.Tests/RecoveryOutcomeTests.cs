using FunSro.Training.Bundle.Movement;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

public class RecoveryOutcomeTests
{
    [Theory]
    [InlineData(836, 834, true, false, 836, 834)]
    [InlineData(836, 837, true, true, 836, 834)]
    [InlineData(838, 834, true, true, 836, 834)]
    [InlineData(838, 837, false, false, 836, 834)]
    [InlineData(2896, 2897, true, true, 2896, 2894)]
    [InlineData(2935, 2933, true, false, 2935, 2933)]
    [InlineData(2935, 2936, true, true, 2935, 2933)]
    public void ParkedPatrolRechecksOnlyAfterNewSameSessionEvidence(
        long acceptanceSequence, long positionSequence, bool sameSession, bool expected,
        long parkedAcceptance, long parkedPosition)
    {
        var session = new object();
        var receiptSession = sameSession ? session : new object();
        var accepted = new WaypointPositions.Sample(acceptanceSequence, 100, default, receiptSession);
        var position = new WaypointPositions.Sample(positionSequence, 100, default, receiptSession);

        Assert.Equal(expected, MovementBundle.HasNewParkedPatrolEvidence(
            accepted, position, session, parkedAcceptance, parkedPosition));
    }

    [Theory]
    [InlineData(1000, 1000, 6000, false)]
    [InlineData(1000, 1000, 9000, false)]
    [InlineData(1000, 1000, 60999, false)]
    [InlineData(1000, 1000, 61000, true)]
    [InlineData(1000, 0, 61000, false)]
    [InlineData(1000, 60000, 61000, false)]
    [InlineData(1000, 60000, 65000, true)]
    [InlineData(0, 1000, 65000, false)]
    public void AcceptedPatrolStopRequiresBoundedWaitAndContinuousStationaryObservation(
        long resyncSince, long stationarySince, long now, bool expected)
        => Assert.Equal(expected, MovementBundle.ParkedPatrolStopDue(resyncSince, stationarySince, now));

    [Theory]
    [InlineData(3, 900, true, false, true)]
    [InlineData(1, 900, true, false, false)]
    [InlineData(3, 900, false, false, false)]
    [InlineData(3, 900, true, true, false)]
    [InlineData(3, 100, true, false, false)]
    public void ProspectiveDetourUsesOnlyCurrentAuthoritativeStop(
        long sequence, long tick, bool sameSession, bool moving, bool usesStop)
    {
        var session = new object();
        var current = new Position(-8315f, -2437.9f);
        var stopped = new Position(-8316.2f, -2437.9f);
        var destination = new Position(-8175.9f, -2429.2f);
        var accepted = new WaypointPositions.Sample(2, 800, destination, session)
            { Origin = "B021DestinationAccepted" };
        var stop = new WaypointPositions.Sample(sequence, tick, stopped, sameSession ? session : new object())
            { Origin = "B023StopPosition" };

        var origin = MovementBundle.ProspectiveDetourOrigin(current, stop, accepted, session, 3500, moving);

        Assert.Equal(usesStop ? stopped : current, origin);
    }

    [Fact]
    public void From_SetsState()
    {
        var o = RecoveryOutcome.From(RecoveryState.PendingMovement, outstanding: true, retry: true, evidence: "pending");
        Assert.Equal(RecoveryState.PendingMovement, o.State);
        Assert.True(o.MovementOutstanding);
        Assert.True(o.RetryPermitted);
        Assert.Equal("pending", o.FailureEvidence);
    }

    [Fact]
    public void From_DefaultsFalse()
    {
        var o = RecoveryOutcome.From(RecoveryState.NoSafeGeometry);
        Assert.Equal(RecoveryState.NoSafeGeometry, o.State);
        Assert.False(o.MovementOutstanding);
        Assert.False(o.RetryPermitted);
        Assert.Null(o.FailureEvidence);
    }

    [Fact]
    public void From_Cancelled()
    {
        var o = RecoveryOutcome.From(RecoveryState.Cancelled);
        Assert.Equal(RecoveryState.Cancelled, o.State);
        Assert.False(o.RetryPermitted);
    }
}
