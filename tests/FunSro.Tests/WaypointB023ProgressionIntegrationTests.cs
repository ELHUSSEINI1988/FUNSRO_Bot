using System;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using Xunit;

namespace FunSro.Tests;

// These tests own the Game.ReferenceManager global (needed to construct Player)
// and must not overlap other test collections.
[CollectionDefinition("Waypoint B023 progression", DisableParallelization = true)]
public sealed class WaypointB023ProgressionCollection { }

[Collection("Waypoint B023 progression")]
public class WaypointB023ProgressionIntegrationTests : IDisposable
{
    private readonly ReferenceManager _oldReferences;

    public WaypointB023ProgressionIntegrationTests()
    {
        _oldReferences = Game.ReferenceManager;
        Game.ReferenceManager = new ReferenceManager();
    }

    public void Dispose()
    {
        Game.ReferenceManager = _oldReferences;
    }

    private static Position At(double x, double y) => TestPositions.At(x, y);

    [Fact]
    public void B021WithoutB023_NeverProvesArrival()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session); // B021 accepted

        var progress = new WaypointProgress(start, target, 0, 1000);
        var sample = WaypointPositions.Read(player, session);
        var state = progress.Observe(1100, sample, moving: false, current: true, redirected: false);

        Assert.Null(sample);
        Assert.Equal("Waiting", state);
    }

    [Fact]
    public void FreshMatchingB023_ConfirmsArrival()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session); // B021
        var baseline = WaypointPositions.Read(player, session)?.Sequence ?? 0;

        WaypointPositions.Record(player, target, session, "B023StopPosition"); // B023 at target
        var sample = WaypointPositions.Read(player, session);
        var progress = new WaypointProgress(start, target, baseline, 1000);

        var state = progress.Observe(sample.Tick, sample, moving: false, current: true, redirected: false);

        Assert.Equal("Arrived", state);
    }

    [Fact]
    public void StaleSessionB023_IsIgnored()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        var foreign = new object();
        WaypointPositions.RecordDestination(player, target, session);
        WaypointPositions.Record(player, target, foreign, "B023StopPosition"); // foreign session

        var sample = WaypointPositions.Read(player, session);
        var progress = new WaypointProgress(start, target, 0, 1000);
        var state = progress.Observe(1100, sample, moving: false, current: true, redirected: false);

        Assert.Null(sample);
        Assert.Equal("Waiting", state);
    }

    [Fact]
    public void B023AtWrongDestination_DoesNotCompleteWaypoint()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session);
        var baseline = WaypointPositions.Read(player, session)?.Sequence ?? 0;

        WaypointPositions.Record(player, At(20, 0), session, "B023StopPosition"); // 10m from target
        var sample = WaypointPositions.Read(player, session);
        var progress = new WaypointProgress(start, target, baseline, 1000);

        var state = progress.Observe(1100, sample, moving: false, current: true, redirected: false);

        Assert.NotEqual("Arrived", state);
    }

    [Fact]
    public void B023WithStaleTick_DoesNotCompleteWaypoint()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session);
        var baseline = WaypointPositions.Read(player, session)?.Sequence ?? 0;
        WaypointPositions.Record(player, target, session, "B023StopPosition");
        var sample = WaypointPositions.Read(player, session);

        var progress = new WaypointProgress(start, target, baseline, 1000);
        // now - sample.Tick > 3000 => stale, must not arrive.
        var state = progress.Observe(1000 + 3001, sample, moving: false, current: true, redirected: false);

        Assert.NotEqual("Arrived", state);
    }

    [Fact]
    public void MovementNotAdmitted_DoesNotAdvance()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session);
        WaypointPositions.Record(player, target, session, "B023StopPosition");
        var sample = WaypointPositions.Read(player, session);

        var progress = new WaypointProgress(start, target, 0, 1000);
        var state = progress.Observe(1100, sample, moving: false, current: true, redirected: true);

        Assert.Equal("MovementRedirected", state);
    }

    [Fact]
    public void MissingProgress_TimesOutSafely()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session);
        var baseline = WaypointPositions.Read(player, session)?.Sequence ?? 0;
        var progress = new WaypointProgress(start, target, baseline, 1000, timeout: 5000);

        var state = progress.Observe(1000 + 5001, WaypointPositions.Read(player, session), moving: true, current: true, redirected: false);

        Assert.Equal("WaypointTimeout", state);
    }

    [Fact]
    public void ManualStopOrCancellation_ReturnsInterrupted()
    {
        var player = new Player(0);
        var session = new object();
        var start = At(0, 0);
        var target = At(10, 0);
        WaypointPositions.RecordDestination(player, target, session);
        WaypointPositions.Record(player, target, session, "B023StopPosition");
        var sample = WaypointPositions.Read(player, session);
        var progress = new WaypointProgress(start, target, 0, 1000);

        var state = progress.Observe(1100, sample, moving: false, current: false, redirected: false);

        Assert.Equal("Interrupted", state);
    }
}
