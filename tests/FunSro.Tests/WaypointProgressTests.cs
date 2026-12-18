using System;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

public class WaypointProgressTests
{
    private static WaypointPositions.Sample Sample(long sequence, long tick, double x, double y,
        object session, string origin = "B023StopPosition") =>
        new(sequence, tick, TestPositions.At(x, y), session) { Origin = origin };

    [Fact]
    public void CanRecover_AcceptsFreshStopEvidence()
    {
        var session = new object();
        var sample = Sample(5, 950, 1, 1, session);

        Assert.True(WaypointPositions.CanRecover(sample, session, 1000, current: true, stopped: true));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CanRecover_RequiresCurrentAndStoppedState(bool current, bool stopped)
    {
        var session = new object();

        Assert.False(WaypointPositions.CanRecover(Sample(5, 950, 1, 1, session), session, 1000, current, stopped));
    }

    [Fact]
    public void CanRecover_RejectsWrongOrigin()
    {
        var session = new object();
        var sample = Sample(5, 950, 1, 1, session, origin: "ServerPosition");

        Assert.False(WaypointPositions.CanRecover(sample, session, 1000, true, true));
    }

    [Fact]
    public void CanRecover_RejectsForeignSession()
    {
        var session = new object();

        Assert.False(WaypointPositions.CanRecover(Sample(5, 950, 1, 1, session), new object(), 1000, true, true));
    }

    [Fact]
    public void CanRecover_RejectsStaleOrFutureSamples()
    {
        var session = new object();

        Assert.False(WaypointPositions.CanRecover(Sample(5, 0, 1, 1, session), session, 5000, true, true));
        Assert.False(WaypointPositions.CanRecover(Sample(5, 4000, 1, 1, session), session, 1000, true, true));
    }

    [Fact]
    public void CanRecover_RejectsNonFiniteCoordinates()
    {
        var session = new object();
        var position = TestPositions.At(1, 1);
        position.XOffset = float.NaN;
        var sample = new WaypointPositions.Sample(5, 950, position, session) { Origin = "B023StopPosition" };

        Assert.False(WaypointPositions.CanRecover(sample, session, 1000, true, true));
    }

    [Fact]
    public void CanRecover_RejectsANewerDestination()
    {
        var session = new object();
        var sample = Sample(5, 950, 1, 1, session);
        var destination = Sample(6, 950, 1, 1, session);

        Assert.False(WaypointPositions.CanRecover(sample, session, 1000, true, true, destination));
        Assert.True(WaypointPositions.CanRecover(sample, session, 1000, true, true, Sample(5, 950, 1, 1, session)));
        Assert.True(WaypointPositions.CanRecover(sample, session, 1000, true, true, Sample(99, 950, 1, 1, new object())));
    }

    [Fact]
    public void IsStoppedAfterMove_RequiresAStopAfterTheAcceptedDestination()
    {
        var session = new object();
        var accepted = Sample(5, 900, 10, 0, session, "B021DestinationAccepted");
        var latest = Sample(5, 900, 10, 0, session, "B021DestinationAccepted");
        var stopped = Sample(6, 950, 10, 0, session);

        Assert.True(WaypointPositions.IsStoppedAfterMove(stopped, accepted, latest, session, 1000, true, false));
        Assert.False(WaypointPositions.IsStoppedAfterMove(accepted, accepted, latest, session, 1000, true, false));
        Assert.False(WaypointPositions.IsStoppedAfterMove(stopped, accepted, latest, session, 1000, true, moving: true));
    }

    [Fact]
    public void ConfirmsMove_MatchesTheAcceptedDestination()
    {
        var session = new object();
        var connection = new object();
        var start = TestPositions.At(0, 0);
        var goal = TestPositions.At(10, 0);
        var move = new WaypointPositions.MoveAttempt(1, 1000, session, connection, "walk", 0,
            start, goal, null, 0, null, 0x7021);
        var destination = Sample(1, 1100, 10, 0.2, session, "B021DestinationAccepted");

        Assert.True(WaypointPositions.ConfirmsMove(move, destination));
        Assert.False(WaypointPositions.ConfirmsMove(move with { Opcode = 0x7022 }, destination));
        Assert.False(WaypointPositions.ConfirmsMove(move, Sample(1, 1100, 20, 0.2, session, "B021DestinationAccepted")));
    }

    [Fact]
    public void Observe_ReportsArrivalOnlyFromFreshStopEvidence()
    {
        var session = new object();
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("Arrived", progress.Observe(2000, Sample(1, 1900, 10, 0, session), false, true, false));
    }

    [Fact]
    public void Observe_DoesNotReportArrivalWhileStillMoving()
    {
        var session = new object();
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("Waiting", progress.Observe(2000, Sample(1, 1900, 10, 0, session), true, true, false));
    }

    [Fact]
    public void Observe_IgnoresStaleSamples()
    {
        var session = new object();
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("Waiting", progress.Observe(10000, Sample(1, 0, 10, 0, session), false, true, false));
    }

    [Fact]
    public void Observe_ReportsStuckAfterFifteenSecondsWithoutProgress()
    {
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("Waiting", progress.Observe(15999, null, true, true, false));
        Assert.Equal("StuckOrMissingServerProgress", progress.Observe(16000, null, true, true, false));
    }

    [Fact]
    public void Observe_ProgressRefreshesTheStuckTimer()
    {
        var session = new object();
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("Waiting", progress.Observe(14000, Sample(1, 13000, 5, 0, session), true, true, false));
        Assert.Equal("Waiting", progress.Observe(20000, null, true, true, false));
    }

    [Fact]
    public void Observe_ReportsTimeout()
    {
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000, timeout: 5000);

        Assert.Equal("WaypointTimeout", progress.Observe(6000, null, true, true, false));
    }

    [Fact]
    public void Observe_ReportsInterruptionAndRedirect()
    {
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("Interrupted", progress.Observe(2000, null, true, false, false));
        Assert.Equal("MovementRedirected", progress.Observe(2000, null, true, true, true));
    }

    [Fact]
    public void Observe_RejectsUnexpectedAndInvalidPositions()
    {
        var session = new object();
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);
        var unexpected = new WaypointPositions.Sample(1, 1900, TestPositions.At(1, 1, TestPositions.WorldRegion), session)
        {
            Origin = "B023StopPosition"
        };
        var broken = TestPositions.At(1, 1);
        broken.XOffset = float.NaN;
        var invalid = new WaypointPositions.Sample(2, 1900, broken, session) { Origin = "B023StopPosition" };

        Assert.Equal("UnexpectedPosition", progress.Observe(2000, unexpected, true, true, false));
        Assert.Equal("InvalidPosition", progress.Observe(2000, invalid, true, true, false));
    }

    [Fact]
    public void ObserveEngine_RequiresAnAcknowledgedMove()
    {
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.Equal("MoveNotAcknowledged", progress.ObserveEngine(2000, TestPositions.At(5, 0), true, true, false, false));
        Assert.Equal("ArrivedByEngine", progress.ObserveEngine(2000, TestPositions.At(10, 0), false, true, false, true));
    }

    [Fact]
    public void TryBeginVerification_IsIssuedOnce()
    {
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.True(progress.TryBeginVerification(true, true, true));
        Assert.False(progress.TryBeginVerification(true, true, true));
    }

    [Fact]
    public void TryBeginVerification_RequiresAnEngineCandidate()
    {
        var progress = new WaypointProgress(TestPositions.At(0, 0), TestPositions.At(10, 0), 0, 1000);

        Assert.False(progress.TryBeginVerification(false, true, true));
        Assert.False(progress.TryBeginVerification(true, false, true));
        Assert.False(progress.TryBeginVerification(true, true, false));
    }

    [Fact]
    public void CheckVerification_ReportsArrivalOrCorrection()
    {
        var session = new object();
        var target = TestPositions.At(10, 0);

        Assert.Equal("ArrivalUnobserved", WaypointProgress.CheckVerification(null, 0, 1000, target));
        Assert.Equal("ArrivalUnobserved", WaypointProgress.CheckVerification(Sample(1, 0, 10, 0, session), 0, 10000, target));
        Assert.Equal("ArrivalUnobserved", WaypointProgress.CheckVerification(Sample(0, 1900, 10, 0, session), 0, 2000, target));
        Assert.Equal("ArrivalObserved", WaypointProgress.CheckVerification(Sample(1, 1900, 10, 0, session), 0, 2000, target));
        Assert.Equal("ServerPositionCorrection", WaypointProgress.CheckVerification(Sample(1, 1900, 50, 0, session), 0, 2000, target));
    }

    [Fact]
    public void CheckVerification_RejectsNonFiniteHeight()
    {
        var session = new object();
        var position = TestPositions.At(10, 0);
        position.ZOffset = float.NaN;
        var sample = new WaypointPositions.Sample(1, 1900, position, session) { Origin = "B023StopPosition" };

        Assert.Equal("InvalidPosition", WaypointProgress.CheckVerification(sample, 0, 2000, TestPositions.At(10, 0)));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    public void UseNativeProgress_FollowsRouteFlags(bool validatedRoute, bool experimental, bool strictEvidence, bool expected)
    {
        Assert.Equal(expected, WaypointProgress.UseNativeProgress(validatedRoute, experimental, strictEvidence));
    }

    [Fact]
    public void ClassifyFailure_OnlyRewritesEvidenceFailures()
    {
        var session = new object();

        Assert.Equal("Other", WaypointProgress.ClassifyFailure("Other", null, 0, 1000));
        Assert.Equal("PositionEvidenceUnavailable",
            WaypointProgress.ClassifyFailure("WaypointTimeout", null, 0, 1000));
        Assert.Equal("PositionEvidenceUnavailable",
            WaypointProgress.ClassifyFailure("WaypointTimeout", null, 0, 1000));
    }

    // Maintenance-8 incident B: a region-changing step must not be completed on the engine
    // estimate alone. B021 acceptance is a command acknowledgement, not physical arrival.
    private static WaypointPositions.Sample RegionSample(long sequence, long tick, double x, double y,
        ushort region, object session, string origin = "B023StopPosition") =>
        new(sequence, tick, TestPositions.At(x, y, region), session) { Origin = origin };

    private static Position RegionAt(double x, double y, ushort region) => TestPositions.At(x, y, region);

    [Fact]
    public void RegionSettlementObserved_RejectsB021AcceptanceOnly()
    {
        const ushort sourceRegion = 25001, targetRegion = 25002;
        var session = new object();
        var target = RegionAt(10, 0, targetRegion);
        var source = RegionSample(1, 1000, 0, 0, sourceRegion, session, "B021Source");
        var accepted = RegionSample(2, 1050, 10, 0, targetRegion, session, "B021DestinationAccepted");

        Assert.False(WaypointProgress.RegionSettlementObserved(source, accepted, accepted,
            target, session, 1200, true, false, true));
        Assert.False(WaypointProgress.RegionSettlementObserved(null, accepted, accepted,
            target, session, 1200, true, false, true));
    }

    [Fact]
    public void RegionSettlementObserved_AcceptsFreshStopInTargetRegion()
    {
        const ushort targetRegion = 25002;
        var session = new object();
        var target = RegionAt(10, 0, targetRegion);
        var accepted = RegionSample(2, 1050, 10, 0, targetRegion, session, "B021DestinationAccepted");
        var stop = RegionSample(3, 1150, 10, 0, targetRegion, session);

        Assert.True(WaypointProgress.RegionSettlementObserved(stop, accepted, accepted,
            target, session, 1200, true, false, true));
    }

    [Fact]
    public void RegionSettlementObserved_RejectsStopInOriginRegionOrStaleOrMoving()
    {
        const ushort sourceRegion = 25001, targetRegion = 25002;
        var session = new object();
        var target = RegionAt(10, 0, targetRegion);
        var accepted = RegionSample(2, 1050, 10, 0, targetRegion, session, "B021DestinationAccepted");
        var originRegionStop = RegionSample(3, 1150, 10, 0, sourceRegion, session);
        var staleStop = RegionSample(3, 0, 10, 0, targetRegion, session);
        var freshStop = RegionSample(3, 1150, 10, 0, targetRegion, session);

        Assert.False(WaypointProgress.RegionSettlementObserved(originRegionStop, accepted, accepted,
            target, session, 1200, true, false, true));
        // tick 0 is >3000ms old at now=4000; it must not be mistaken for fresh settlement.
        Assert.False(WaypointProgress.RegionSettlementObserved(staleStop, accepted, accepted,
            target, session, 4000, true, false, true));
        Assert.False(WaypointProgress.RegionSettlementObserved(freshStop, accepted, accepted,
            target, session, 1200, true, true, true));
        Assert.False(WaypointProgress.RegionSettlementObserved(freshStop, accepted, accepted,
            target, session, 1200, false, false, true));
    }

    [Fact]
    public void RegionSettlementObserved_RequiresOptInForCorrectionEvidence()
    {
        const ushort targetRegion = 25002;
        var session = new object();
        var target = RegionAt(10, 0, targetRegion);
        var accepted = RegionSample(2, 1050, 10, 0, targetRegion, session, "B021DestinationAccepted");
        var correction = RegionSample(3, 1150, 10, 0, targetRegion, session, "3028Source");

        Assert.True(WaypointProgress.RegionSettlementObserved(correction, accepted, accepted,
            target, session, 1200, true, false, true));
        Assert.False(WaypointProgress.RegionSettlementObserved(correction, accepted, accepted,
            target, session, 1200, true, false, false));
    }

    [Fact]
    public void ObserveCompatibility_RegionChangingEstimate_StillRequiresSettlement()
    {
        // Dungeon regions keep X/Y equal to the readable offsets, so the engine estimate stays
        // inside the 155m corridor while still crossing a distinct region id.
        const ushort sourceRegion = 0x8000 | 1, targetRegion = 0x8000 | 2;
        var session = new object();
        var start = RegionAt(0, 0, sourceRegion);
        var target = RegionAt(10, 0, targetRegion);
        var progress = new WaypointProgress(start, target, 0, 1000);
        var accepted = RegionSample(2, 1050, 10, 0, targetRegion, session, "B021DestinationAccepted");

        // Moving estimate in the source region advances native progress and yields Waiting.
        Assert.Equal("Waiting", progress.ObserveCompatibility(1100, RegionAt(5, 0, sourceRegion), null,
            accepted, session, true, true, false, true));
        // Engine deadline reckoning alone still labels the step estimated, never Arrived.
        Assert.Equal("EstimatedStepComplete", progress.ObserveCompatibility(1200, target, null,
            accepted, session, false, true, false, true));
        Assert.False(WaypointProgress.RegionSettlementObserved(null, accepted, accepted,
            target, session, 1200, true, false, true));
    }

    [Fact]
    public void ObserveCompatibility_RegionChangingWithFreshStop_ReportsArrived()
    {
        var session = new object();
        var start = RegionAt(0, 0, 25001);
        var target = RegionAt(10, 0, 25002);
        var progress = new WaypointProgress(start, target, 0, 1000);
        var accepted = RegionSample(2, 1050, 10, 0, 25002, session, "B021DestinationAccepted");
        Assert.Equal("Waiting", progress.ObserveCompatibility(1100, RegionAt(5, 0, 25001), null,
            accepted, session, true, true, false, true));

        var stop = RegionSample(3, 1150, 10, 0, 25002, session);
        Assert.Equal("Arrived", progress.ObserveCompatibility(1200, target, stop,
            accepted, session, false, true, false, true));
        Assert.True(WaypointProgress.RegionSettlementObserved(stop, accepted, accepted,
            target, session, 1200, true, false, true));
    }

}
