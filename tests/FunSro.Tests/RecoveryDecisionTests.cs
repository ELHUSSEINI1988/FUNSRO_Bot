using FunSro.Training.Bundle.Movement;
using Xunit;

namespace FunSro.Tests;

public class RecoveryDecisionTests
{
    [Fact]
    public void PendingMovement_WhenNotSettled()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = false, SessionValid = true, PositionValid = true, Cancelled = false, DeadlineExpired = false, SafeRouteAvailable = true, OwnershipClear = true };
        Assert.Equal(RecoveryState.PendingMovement, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void NoSafeGeometry_WhenNoRoute()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = true, PositionValid = true, Cancelled = false, DeadlineExpired = false, SafeRouteAvailable = false, OwnershipClear = true };
        Assert.Equal(RecoveryState.NoSafeGeometry, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void SafeDetour_WhenAllValid()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = true, PositionValid = true, Cancelled = false, DeadlineExpired = false, SafeRouteAvailable = true, OwnershipClear = true };
        Assert.Equal(RecoveryState.SafeDetourAvailable, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void Cancelled_BlocksRecovery()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = true, PositionValid = true, Cancelled = true, DeadlineExpired = false, SafeRouteAvailable = true, OwnershipClear = true };
        Assert.Equal(RecoveryState.Cancelled, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void InvalidSession_Rejects()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = false, PositionValid = true, Cancelled = false, DeadlineExpired = false, SafeRouteAvailable = true, OwnershipClear = true };
        Assert.Equal(RecoveryState.InvalidSession, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void InvalidPosition_Rejects()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = true, PositionValid = false, Cancelled = false, DeadlineExpired = false, SafeRouteAvailable = true, OwnershipClear = true };
        Assert.Equal(RecoveryState.InvalidPositionEvidence, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void DeadlineExpired_Terminates()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = true, PositionValid = true, Cancelled = false, DeadlineExpired = true, SafeRouteAvailable = true, OwnershipClear = true };
        Assert.Equal(RecoveryState.DeadlineExpired, RecoveryDecision.Classify(i));
    }

    [Fact]
    public void OwnershipNotClear_StaysPending()
    {
        var i = new RecoveryDecision.Inputs { MovementSettled = true, SessionValid = true, PositionValid = true, Cancelled = false, DeadlineExpired = false, SafeRouteAvailable = true, OwnershipClear = false };
        Assert.Equal(RecoveryState.PendingMovement, RecoveryDecision.Classify(i));
    }
}
