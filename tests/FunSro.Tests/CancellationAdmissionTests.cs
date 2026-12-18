using FunSro.Training.Bundle.Attack;
using Xunit;

namespace FunSro.Tests;

public class CancellationAdmissionTests
{
    [Fact]
    public void DeadTarget_Skipped()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = false, OldTargetSpawned = false, ActionPending = true, AlreadyCancelled = false, CancellationPending = false, OwnershipValid = true, SessionMatches = true, ManualStop = false };
        Assert.Equal(CancellationDecision.SkipDeadTarget, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void DespawnedTarget_Skipped()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = false, ActionPending = true, AlreadyCancelled = false, CancellationPending = false, OwnershipValid = true, SessionMatches = true, ManualStop = false };
        Assert.Equal(CancellationDecision.SkipDeadTarget, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void AliveTarget_ValidCancellation()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = true, ActionPending = true, AlreadyCancelled = false, CancellationPending = false, OwnershipValid = true, SessionMatches = true, ManualStop = false };
        Assert.Equal(CancellationDecision.ValidCancellation, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void DuplicateCancellation_Rejected()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = true, ActionPending = true, AlreadyCancelled = true, CancellationPending = false, OwnershipValid = true, SessionMatches = true, ManualStop = false };
        Assert.Equal(CancellationDecision.AlreadyCancelled, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void PendingCancellation_Detected()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = true, ActionPending = true, AlreadyCancelled = false, CancellationPending = true, OwnershipValid = true, SessionMatches = true, ManualStop = false };
        Assert.Equal(CancellationDecision.PendingCancellation, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void StaleSession_Rejected()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = true, ActionPending = true, AlreadyCancelled = false, CancellationPending = false, OwnershipValid = true, SessionMatches = false, ManualStop = false };
        Assert.Equal(CancellationDecision.SessionChanged, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void InvalidOwnership_Rejected()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = true, ActionPending = true, AlreadyCancelled = false, CancellationPending = false, OwnershipValid = false, SessionMatches = true, ManualStop = false };
        Assert.Equal(CancellationDecision.InvalidOwnership, CancellationAdmission.Decide(i));
    }

    [Fact]
    public void ManualStop_Preserved()
    {
        var i = new CancellationAdmission.Inputs { OldTargetAlive = true, OldTargetSpawned = true, ActionPending = true, AlreadyCancelled = false, CancellationPending = false, OwnershipValid = true, SessionMatches = true, ManualStop = true };
        Assert.Equal(CancellationDecision.ManualStop, CancellationAdmission.Decide(i));
    }
}
