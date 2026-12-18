using System;
using System.Collections.Generic;
using System.Reflection;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

/// <summary>
/// PRODUCTION-COUPLED regressions for the narrow m10 TownConnector evidence-mode correction.
///
/// No live game, no packet I/O, no NavMesh data. These tests call the real production helpers
/// that were introduced to make the correction testable:
///   - ScriptManager.ResolveCommandEvidenceMode  (Core, reached through reflection)
///   - MoveScriptCommand.RequiresFootOnly         (Core, reached through reflection)
///   - WaypointProgress.UseNativeProgress / ObserveCompatibility / Observe / ClassifyFailure
///   - AutoRoutePathfinder.DirectLegCount / Validate  (Training internals are visible to tests)
///
/// The 08:01 Alexandria incident is the concrete anchor: a 127.45m gap to the first script
/// waypoint produced a 2-leg same-region TownConnector prefix. The connector legs were forced
/// into strict server-evidence mode, but the only server data was a matched B021 acceptance
/// (departure + destination ack, explicitly "acceptance only"). With native progress disabled
/// the strict observer froze at 15s and ClassifyFailure relabelled the stale B021Source as
/// PositionEvidenceUnavailable. Connector legs must therefore advance on the same fenced
/// native progress as the town body, while staying on foot; service commands stay strict.
/// </summary>
public class TownConnectorEvidenceModeTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private static void ResolveEvidenceMode(bool runConfirmed, bool runServerArrival, bool townScript,
        bool isService, out bool confirmed, out bool serverArrival)
    {
        var method = typeof(ScriptManager).GetMethod("ResolveCommandEvidenceMode", All);
        Assert.NotNull(method);
        object[] args = { runConfirmed, runServerArrival, townScript, isService, false, false };
        method.Invoke(null, args);
        confirmed = (bool)args[4];
        serverArrival = (bool)args[5];
    }

    private static bool MoveRequiresFootOnly(bool strict, bool connector, bool suppressed)
    {
        var type = typeof(ScriptManager).Assembly.GetType(
            "FunSro.Core.Components.Scripting.Commands.MoveScriptCommand");
        Assert.NotNull(type);
        var method = type.GetMethod("RequiresFootOnly", All);
        Assert.NotNull(method);
        return (bool)method.Invoke(null, new object[] { strict, connector, suppressed });
    }

    private static Position At(double x, double y, ushort region = TestPositions.WorldRegion) =>
        TestPositions.At(x, y, region);

    private static WaypointPositions.Sample Sample(long sequence, long tick, double x, double y,
        ushort region, object session, string origin) =>
        new(sequence, tick, At(x, y, region), session) { Origin = origin };

    // -------------------------------------------------------------------------------------
    // 1. Evidence mode: connector legs vs service commands (real production rule).
    // -------------------------------------------------------------------------------------

    [Fact]
    public void ConnectorMove_UsesFencedNativeProgress_AndNeedsNoServerReceipt()
    {
        // [MODELLED] ScriptManager.RunScript: a town connector move is not a service command.
        ResolveEvidenceMode(runConfirmed: false, runServerArrival: false,
            townScript: true, isService: false, out var confirmed, out var serverArrival);

        Assert.False(confirmed);
        Assert.False(serverArrival);

        // ValidatedRoute is still true for the whole town run (ScriptManager.cs:328).
        // Feeding the production flags into the real progress gate proves the connector leg
        // now advances on native progress instead of the strict server-only observer.
        Assert.True(WaypointProgress.UseNativeProgress(
            validatedRoute: true, experimental: false, strictEvidence: confirmed));
    }

    [Fact]
    public void ServiceCommand_RemainsStrict_ServerReceiptStillRequired()
    {
        ResolveEvidenceMode(runConfirmed: false, runServerArrival: false,
            townScript: true, isService: true, out var confirmed, out var serverArrival);

        Assert.True(confirmed);
        Assert.True(serverArrival);
        Assert.False(WaypointProgress.UseNativeProgress(
            validatedRoute: true, experimental: false, strictEvidence: confirmed));
    }

    [Fact]
    public void ExplicitRunStrictFlag_IsNotWeakenedByConnectorCorrection()
    {
        // An explicit confirmed-waypoint run (or the user's RequireServerWaypointEvidence
        // setting) must keep its opt-in strictness for connector legs too.
        ResolveEvidenceMode(runConfirmed: true, runServerArrival: false,
            townScript: true, isService: false, out var confirmed, out var serverArrival);

        Assert.True(confirmed);
        Assert.False(serverArrival);
        Assert.False(WaypointProgress.UseNativeProgress(true, false, confirmed));
    }

    [Fact]
    public void NonTownRun_ServiceLikeCommandName_DoesNotBecomeStrict()
    {
        // The correction is scoped to townScript; an identically named command in an ordinary
        // script must not inherit the service-server-receipt rule.
        ResolveEvidenceMode(runConfirmed: false, runServerArrival: false,
            townScript: false, isService: true, out var confirmed, out var serverArrival);

        Assert.False(confirmed);
        Assert.False(serverArrival);
    }

    // -------------------------------------------------------------------------------------
    // 2. Foot-only guarantee is independent of the evidence mode.
    // -------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, true, false)]  // connector leg: native progress, but on foot
    [InlineData(false, true, true)]   // connector + suppressed summon: still foot-only
    [InlineData(true, false, false)]  // strict walking: on foot
    [InlineData(false, false, true)]  // suppressed summon: on foot
    public void FootOnly_IsRequiredWheneverMovementIsNotAPlainValidatedWalk(
        bool strict, bool connector, bool suppressed)
    {
        Assert.True(MoveRequiresFootOnly(strict, connector, suppressed));
    }

    [Fact]
    public void PlainValidatedWalk_MayUseLegacyMountPreparation()
    {
        // This is the case the m9 strict gate collapsed into foot-only; restoring native
        // progress for connectors must NOT make every walk foot-only by accident.
        Assert.False(MoveRequiresFootOnly(strict: false, connector: false, suppressed: false));
    }

    // -------------------------------------------------------------------------------------
    // 3. Connector geometry: near-first-waypoint start vs the recorded 127.45m gap.
    // -------------------------------------------------------------------------------------

    [Fact]
    public void NearFirstWaypoint_IsASingleLeg()
    {
        var start = At(0, 0);
        Assert.Equal(1, AutoRoutePathfinder.DirectLegCount(start, At(60, 0)));
        Assert.Equal(1, AutoRoutePathfinder.DirectLegCount(start, At(85, 0)));
    }

    [Fact]
    public void Recorded127_45mGap_SplitsIntoTwoSameRegionLegs()
    {
        // Recorded 08:01:38 start and first script waypoint (region 23088), projected onto
        // readable world coordinates with the same 127.45m separation.
        var start = At(-16560.0, -235.9, 23088);
        var firstWaypoint = At(-16631.8, -341.2, 23088);

        Assert.Equal(127.45, start.DistanceTo(firstWaypoint), 2);
        Assert.Equal(2, AutoRoutePathfinder.DirectLegCount(start, firstWaypoint));

        // The real first connector leg midpoint from the trace: (-16595.9, -288.55), ~63.7m.
        var midpoint = At(-16595.9, -288.55, 23088);
        Assert.Equal(63.72, start.DistanceTo(midpoint), 2);
        Assert.Equal(1, AutoRoutePathfinder.DirectLegCount(start, midpoint));
        Assert.Equal(1, AutoRoutePathfinder.DirectLegCount(midpoint, firstWaypoint));

        // Both legs remain in the same region, so neither is a region-changing step: the
        // cross-region settlement gate is not involved in this incident.
        Assert.Equal(start.Region.Id, midpoint.Region.Id);
        Assert.Equal(midpoint.Region.Id, firstWaypoint.Region.Id);
    }

    [Fact]
    public void ConnectorLegs_PassValidatedGeometry_WhenBothSegmentsAreClear()
    {
        var start = At(0, 0);
        var midpoint = At(63.72, 0);
        var goal = At(127.45, 0);
        var route = new List<Position> { midpoint, goal };

        // [SIMULATED] NavMesh stand-in: every segment is walkable.
        Assert.True(AutoRoutePathfinder.Validate(start, goal, route, out var error,
            (a, b) => a.DistanceTo(b) <= 85.1));
        Assert.Null(error);
    }

    [Fact]
    public void ConnectorLegs_RejectObstructedGeometry()
    {
        var start = At(0, 0);
        var midpoint = At(63.72, 0);
        var goal = At(127.45, 0);

        // [SIMULATED] an obstruction on the second leg: preflight must still refuse it.
        // Leg 1 ends 63.72m from start (clear); leg 2 ends at 127.45m (blocked).
        Assert.False(AutoRoutePathfinder.Validate(start, goal,
            new List<Position> { midpoint, goal }, out var error,
            (a, b) => a.DistanceTo(b) <= 85.1 && (b.X - start.X) < 100));
        Assert.Contains("Unverified navigation segment", error);
    }

    // -------------------------------------------------------------------------------------
    // 4. Progress classification: why the old strict mode failed and the fix does not.
    // -------------------------------------------------------------------------------------

    [Fact]
    public void ConnectorSameRegion_AdvancesOnEngineEstimate_WithNoB023or3028()
    {
        // The 08:01 server data: one B021Source at the origin + one matching B021 acceptance.
        // No B023StopPosition / 3028Source ever arrives. In native mode the connector leg still
        // completes on fenced engine progress, labelled EstimatedStepComplete (UNVERIFIED).
        const ushort region = 23088;
        var session = new object();
        var start = At(0, 0, region);
        var target = At(63.72, 0, region);
        var progress = new WaypointProgress(start, target, baseline: 1, now: 1000);

        var source = Sample(2, 1030, 0, 0, region, session, "B021Source");
        var accepted = new WaypointPositions.Sample(3, 1093, At(63.72, 0, region), session)
        {
            Origin = "B021DestinationAccepted",
            CommandSource = source,
        };

        // First sample: engine still at origin -> Waiting, no false arrival on acceptance.
        Assert.Equal("Waiting", progress.ObserveCompatibility(1100, start, source, accepted,
            session, moving: true, current: true, redirected: false, accepted: true));

        // Mid-leg engine progress is observed (fences the plain "timer-only snap" case).
        Assert.Equal("Waiting", progress.ObserveCompatibility(2000, At(30, 0, region), source, accepted,
            session, moving: true, current: true, redirected: false, accepted: true));

        // Engine reaches the waypoint and stops -> EstimatedStepComplete, not a stuck/evidence
        // failure, even though no server arrival packet was ever seen.
        Assert.Equal("EstimatedStepComplete", progress.ObserveCompatibility(3000, target, source, accepted,
            session, moving: false, current: true, redirected: false, accepted: true));

        // B021 acceptance alone is never labelled "Arrived".
        Assert.NotEqual("Arrived", progress.ObserveCompatibility(3000, target, source, accepted,
            session, moving: false, current: true, redirected: false, accepted: true));
    }

    [Fact]
    public void StrictConnector_WithOnlyStaleB021_BecomesPositionEvidenceUnavailable()
    {
        // Documents the exact m9 failure that the correction removes. In strict mode native
        // progress is off, the stale B021Source cannot refresh _lastProgress, and the 15s
        // StuckOrMissingServerProgress is relabelled by ClassifyFailure.
        const ushort region = 23088;
        var session = new object();
        var start = At(0, 0, region);
        var target = At(63.72, 0, region);
        var strictProgress = new WaypointProgress(start, target, baseline: 1, now: 1000);
        var staleB021 = Sample(2, 1000, 0, 0, region, session, "B021Source");

        var state = strictProgress.Observe(16000, staleB021, moving: false, current: true, redirected: false);
        Assert.Equal("StuckOrMissingServerProgress", state);
        Assert.Equal("PositionEvidenceUnavailable",
            WaypointProgress.ClassifyFailure(state, staleB021, baseline: 1, now: 16000));
    }

    [Fact]
    public void CrossRegionLeg_StillFailsClosed_WithoutTargetRegionSettlement()
    {
        // The 05:33 incident is a different, region-changing script move. The connector
        // correction never touches it: with no fresh target-region B023/3028 the guard halts.
        const ushort sourceRegion = 25001, targetRegion = 25002;
        var session = new object();
        var target = At(10, 0, targetRegion);
        var accepted = Sample(2, 1050, 10, 0, targetRegion, session, "B021DestinationAccepted");
        var staleSourceOnly = Sample(1, 1000, 0, 0, sourceRegion, session, "B021Source");

        Assert.False(WaypointProgress.RegionSettlementObserved(staleSourceOnly, accepted,
            accepted, target, session, 6000, true, false, true));
        Assert.False(WaypointProgress.RegionSettlementObserved(null, accepted,
            accepted, target, session, 6000, true, false, true));

        // A fresh, matching target-region stop still settles the crossing (guard not removed).
        var stop = Sample(3, 1150, 10, 0, targetRegion, session, "B023StopPosition");
        Assert.True(WaypointProgress.RegionSettlementObserved(stop, accepted,
            accepted, target, session, 1200, true, false, true));
    }

    [Fact]
    public void VerifiedContinuation_ConnectorLegsStayFootOnly_ThenServicesGoStrict()
    {
        // Two connector legs (same region, foot-only, native progress), then a service.
        // The service must re-acquire a server receipt even though the connectors did not.
        for (var line = 0; line < 2; line++)
        {
            ResolveEvidenceMode(false, false, townScript: true, isService: false,
                out var confirmed, out var arrival);
            Assert.False(confirmed);
            Assert.False(arrival);
            Assert.True(MoveRequiresFootOnly(strict: confirmed, connector: true, suppressed: false));
        }

        ResolveEvidenceMode(false, false, townScript: true, isService: true,
            out var serviceConfirmed, out var serviceArrival);
        Assert.True(serviceConfirmed);
        Assert.True(serviceArrival);
    }
}
