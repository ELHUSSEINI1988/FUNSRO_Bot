using System;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Training.Bundle.Loop;
using Xunit;

namespace FunSro.Tests;

public class ArrivalDecisionTests
{
    [Theory]
    [InlineData("B023StopPosition", 11, true, true)]
    [InlineData("3028Source", 11, true, true)]
    [InlineData("B023StopPosition", 9, true, false)]
    [InlineData("3028Source", 11, false, false)]
    [InlineData("B021Source", 11, true, false)]
    [InlineData("B021DestinationAccepted", 11, true, false)]
    [InlineData("EstimatedPosition", 11, true, false)]
    public void WorldArrivalRequiresPhysicalEvidenceAfterAcceptance(
        string origin, long sequence, bool sameSession, bool expected)
    {
        var session = new object();
        var accepted = new WaypointPositions.Sample(10, 0, default, session)
            { Origin = "B021DestinationAccepted" };
        var sample = new WaypointPositions.Sample(sequence, 0, default, sameSession ? session : new object())
            { Origin = origin };

        Assert.Equal(expected, LoopBundle.IsWorldArrivalSettlement(sample, accepted));
    }

    private static ArrivalDecision.Inputs Base() => new ArrivalDecision.Inputs
    {
        CurrentRegionId = 1,
        ConfiguredRegionId = 1,
        Center = new Position { Region = new Region { Id = 1 }, XOffset = 0, YOffset = 0 },
        Radius = 100,
        Position = new Position { Region = new Region { Id = 1 }, XOffset = 0, YOffset = 0 },
        Source = ArrivalDecision.SampleSource.ConfirmedPhysical,
        SampleAgeMs = 100,
        MaxSampleAgeMs = 1000,
        SessionMatches = true,
        MovementStopped = true,
        MovementOwnershipClear = true,
        SettlementEvidenceAvailable = true,
    };

    [Fact]
    public void B021AcceptanceOnly_NotAccepted()
    {
        var i = Base();
        i.Source = ArrivalDecision.SampleSource.B021Acceptance;
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    [Fact]
    public void FreshConfirmedInsideRadius_Accepted()
    {
        Assert.True(ArrivalDecision.IsAccepted(Base()));
    }

    [Fact]
    public void OutOfRadius_Rejected()
    {
        var i = Base();
        i.Position = new Position { Region = new Region { Id = 1 }, XOffset = 10000, YOffset = 0 };
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    [Fact]
    public void OldSession_Rejected()
    {
        var i = Base();
        i.SessionMatches = false;
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    [Fact]
    public void StaleSample_Rejected()
    {
        var i = Base();
        i.SampleAgeMs = 5000;
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    [Fact]
    public void UnresolvedMovement_Rejected()
    {
        var i = Base();
        i.MovementOwnershipClear = false;
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    private static ArrivalDecision.Inputs NativeEstimated()
    {
        var i = Base();
        i.WalkingMode = ArrivalDecision.Mode.NativeEstimated;
        i.Source = ArrivalDecision.SampleSource.EstimatedModel;
        i.SettlementEvidenceAvailable = false;
        i.MovementAcknowledged = true;
        i.NativeMovementIdle = true;
        i.ActorSessionConnectionValid = true;
        i.RouteGeometryValidated = true;
        i.TerminalApproachGeometryValidated = true;
        i.NoUnresolvedAction = true;
        i.NoContradictoryServerEvidence = true;
        return i;
    }

    [Theory]
    [InlineData("MovementAcknowledged")]
    [InlineData("NativeMovementIdle")]
    [InlineData("ActorSessionConnectionValid")]
    [InlineData("RouteGeometryValidated")]
    [InlineData("TerminalApproachGeometryValidated")]
    [InlineData("NoUnresolvedAction")]
    [InlineData("NoContradictoryServerEvidence")]
    [InlineData("MovementOwnershipClear")]
    [InlineData("SessionMatches")]
    [InlineData("MovementStopped")]
    [InlineData("StaleSample")]
    [InlineData("WrongRegion")]
    [InlineData("OutsideRadius")]
    public void NativeEstimatedArrival_RequiresEveryGate(string gate)
    {
        var i = NativeEstimated();
        switch (gate)
        {
            case "MovementAcknowledged": i.MovementAcknowledged = false; break;
            case "NativeMovementIdle": i.NativeMovementIdle = false; break;
            case "ActorSessionConnectionValid": i.ActorSessionConnectionValid = false; break;
            case "RouteGeometryValidated": i.RouteGeometryValidated = false; break;
            case "TerminalApproachGeometryValidated": i.TerminalApproachGeometryValidated = false; break;
            case "NoUnresolvedAction": i.NoUnresolvedAction = false; break;
            case "NoContradictoryServerEvidence": i.NoContradictoryServerEvidence = false; break;
            case "MovementOwnershipClear": i.MovementOwnershipClear = false; break;
            case "SessionMatches": i.SessionMatches = false; break;
            case "MovementStopped": i.MovementStopped = false; break;
            case "StaleSample": i.SampleAgeMs = i.MaxSampleAgeMs + 1; break;
            case "WrongRegion": i.CurrentRegionId = 2; break;
            case "OutsideRadius": i.Position = new Position { Region = new Region { Id = 1 }, XOffset = 1010, YOffset = 0 }; break;
        }
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    [Fact]
    public void StrictVerifiedMode_RejectsEstimatedModel()
    {
        var i = NativeEstimated();
        i.WalkingMode = ArrivalDecision.Mode.StrictVerified;
        Assert.False(ArrivalDecision.IsAccepted(i));
    }

    [Fact]
    public void NativeEstimatedArrival_IsAcceptedOnlyWithValidatedAcknowledgedMovement()
    {
        Assert.True(ArrivalDecision.IsAccepted(NativeEstimated()));
    }

    [Fact]
    public void ZeroWaypointPlan_UsesExistingEvidenceAndNeverCreatesMovementEvidence()
    {
        var i = NativeEstimated();
        Assert.True(ArrivalDecision.IsAcceptedWithoutMovementDispatch(0, i));
        Assert.False(ArrivalDecision.IsAcceptedWithoutMovementDispatch(1, i));
        i.MovementAcknowledged = false;
        Assert.False(ArrivalDecision.IsAcceptedWithoutMovementDispatch(0, i));
    }

    [Fact]
    public void EmptyAndZeroDistanceRoutes_AreClassifiedBeforeDispatch()
    {
        var source = new Position { Region = new Region { Id = 1 }, XOffset = 10, YOffset = 20 };
        Assert.True(LoopBundle.IsNoMovementRoute(Array.Empty<Position>(), source));
        Assert.True(LoopBundle.IsNoMovementRoute(new[] { source }, source));
        var nearby = new Position { Region = new Region { Id = 1 }, XOffset = 10.5f, YOffset = 20 };
        Assert.True(LoopBundle.IsNoMovementRoute(new[] { nearby }, source));
        var moved = new Position { Region = new Region { Id = 1 }, XOffset = 20, YOffset = 20 };
        Assert.False(LoopBundle.IsNoMovementRoute(new[] { moved }, source));
    }

    [Theory]
    [InlineData("B023StopPosition", 12, 2, 500, true)]
    [InlineData("3028Source", 12, 1, 1500, true)]
    [InlineData("B023StopPosition", 10, 2, 500, false)]
    [InlineData("B021Source", 12, 2, 500, false)]
    [InlineData("B021DestinationAccepted", 12, 2, 500, false)]
    [InlineData("B023StopPosition", 12, 1, 25, false)]
    public void OnlyLaterContradictoryPhysicalSamplesBlockProvisionalArrival(
        string origin, long sequence, int region, float x, bool expected)
    {
        var session = new object();
        var position = new Position { Region = new Region { Id = checked((ushort)region) }, XOffset = x, YOffset = 0 };
        var sample = new WaypointPositions.Sample(sequence, 100, position, session) { Origin = origin };
        var destination = new Position { Region = new Region { Id = 1 }, XOffset = 0, YOffset = 0 };
        Assert.Equal(expected, LoopBundle.IsContradictoryServerPosition(sample, 11, destination, 100));
    }
}
