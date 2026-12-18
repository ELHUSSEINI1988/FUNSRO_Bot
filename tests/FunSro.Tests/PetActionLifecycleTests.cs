using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Network.Protocol;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;
using FunSro.Core.Objects.Item;
using FunSro.Training;
using Xunit;

namespace FunSro.Tests;

// These tests own Game/Kernel globals and must not overlap other test collections.
[CollectionDefinition("Pet action lifecycle", DisableParallelization = true)]
public sealed class PetActionLifecycleCollection { }

[Collection("Pet action lifecycle")]
public sealed class PetActionLifecycleTests
{
    [Theory]
    [InlineData("estimated")]
    [InlineData("fresh")]
    [InlineData("fresh-3028")]
    [InlineData("stale")]
    [InlineData("wrong-actor")]
    [InlineData("wrong-session")]
    [InlineData("wrong-region")]
    [InlineData("contradictory")]
    [InlineData("moving")]
    [InlineData("cancelled")]
    [InlineData("disconnected")]
    [InlineData("wrong-destination")]
    [InlineData("unreconciled-origin")]
    [InlineData("legacy-estimated")]
    [InlineData("same-region-patrol")]
    public void Generation11_SecondMoveAdmissionBoundary(string receipt)
    {
        using var world = new World();
        var player = world.Player;
        var start = new Position(-8450f, -1240f) { ZOffset = -441.96863f };
        var crossing = new Position(-8440f, -1280f) { ZOffset = -431.106f };
        var next = new Position(-8430f, -1310f) { ZOffset = -431.106f };
        var verified = new Position(-8440.4f, -1280f) { ZOffset = -431.106f };
        Assert.Equal(21850, start.Region.Id);
        Assert.Equal(21851, crossing.Region.Id);
        player.SetSpeed(360, 360);
        player.StopMoving(start);
        WaypointPositions.Record(player, start, world.Proxy, "B021Source");
        var patrol = receipt == "same-region-patrol";
        var generation = (long)InvokeStatic(typeof(WaypointPositions), "BeginMove",
            player, world.Proxy, world.Server, patrol ? start : crossing,
            patrol ? "Patrol" : "Script", (ushort)0x7021);
        WaypointPositions.RecordDestination(player, crossing, world.Proxy);
        InvokeStatic(typeof(WaypointPositions), "CompleteMove", player, generation, true);
        player.StopMoving(crossing);

        var fresh = receipt is "fresh" or "fresh-3028";
        if (fresh)
        {
            WaypointPositions.Record(player, verified, world.Proxy,
                receipt == "fresh" ? "B023StopPosition" : "3028Source");
            player.StopMoving(verified);
        }
        if (receipt == "stale")
        {
            WaypointPositions.Record(player, verified, world.Proxy, "B023StopPosition");
            Thread.Sleep(3100);
        }
        if (receipt == "wrong-actor")
            WaypointPositions.Record(world.NewPlayer(player.UniqueId + 1), verified, world.Proxy, "B023StopPosition");
        if (receipt == "wrong-session")
            WaypointPositions.Record(player, verified, new Proxy(), "B023StopPosition");
        if (receipt == "wrong-region")
            WaypointPositions.Record(player, start, world.Proxy, "B023StopPosition");
        if (receipt == "contradictory")
            WaypointPositions.Record(player, next, world.Proxy, "B023StopPosition");
        if (receipt == "unreconciled-origin")
            WaypointPositions.Record(player, verified, world.Proxy, "B023StopPosition");
        if (receipt == "wrong-destination")
        {
            WaypointPositions.RecordDestination(player, next, world.Proxy);
            WaypointPositions.Record(player, verified, world.Proxy, "B023StopPosition");
            player.StopMoving(verified);
        }
        if (receipt == "moving")
            player.Movement.Moving = true;
        if (receipt == "disconnected")
            world.CloseTransport();

        var ledgerBefore = WaypointPositions.Read(player, world.Proxy);
        using var cancellation = new CancellationTokenSource();
        if (receipt == "cancelled") cancellation.Cancel();
        else cancellation.CancelAfter(250);
        player.MoveTo(next, false, cancellation.Token, patrol ? "Patrol" : "Script",
            requireMatchedDestination: receipt != "legacy-estimated");

        Assert.Same(ledgerBefore, WaypointPositions.Read(player, world.Proxy));
        var submitted = world.Queued.Count(packet => packet.Opcode == 0x7021);
        Assert.True(submitted == (fresh || patrol ? 1 : 0),
            $"Second native movement queue count for {receipt}: {submitted}");
        if (fresh)
        {
            var move = WaypointPositions.ReadMove(player, world.Proxy, world.Server);
            Assert.Equal(generation + 1, move.Generation);
            Assert.Equal(verified, move.EngineStart);
            Assert.Same(ledgerBefore, move.Start);
            using var duplicate = new CancellationTokenSource(250);
            player.MoveTo(next, false, duplicate.Token, "Script", requireMatchedDestination: true);
            Assert.Single(world.Queued, packet => packet.Opcode == 0x7021);
        }
    }

    [Theory]
    [InlineData("revive", "PetRevive", true)]
    [InlineData("summon", "PetSummon", false)]
    [InlineData("ordinary", "ItemUse", false)]
    public void NativeRequests_RecordCharacterGenerationAndDistinctActionOwners(
        string kind, string actionOwner, bool petRecovery)
    {
        using var world = new World();
        world.BeginCharacterSession();
        var packet = world.RequestPacket(kind);
        ItemUseEvidence.Request(world.Server, packet);
        var attempt = ItemUseEvidence.For(packet);

        Assert.NotNull(attempt);
        Assert.Same(world.Server, attempt.Owner);
        Assert.Equal(world.Player.UniqueId, Read<uint>(attempt, "CharacterUid"));
        Assert.Equal(world.Generation, Read<long>(attempt, "SessionGeneration"));
        Assert.True(Read<long>(attempt, "RequestId") > 0);
        Assert.Equal(actionOwner, Read<string>(attempt, "ActionOwner"));
        Assert.Equal(petRecovery, Read<bool>(attempt, "IsPetRecovery"));
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        AssertLifecycle(attempt, "AwaitingResponse");
        Assert.Contains("playerSame=True", ItemUseEvidence.DescribePending(world.Server));
        Assert.Equal(kind == "revive" ? world.Revival.ItemId : kind == "summon" ? world.Pet.ItemId : world.Ordinary.ItemId,
            attempt.ItemId);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Fact]
    public void NativeSummonDiagnostics_IdentifyTheCurrentPlayerWithoutCallingItARevival()
    {
        using var world = new World();
        var attempt = world.Record("summon");

        // Existing diagnostics API makes this a runnable pre-fix regression too:
        // summons previously had no PotionPlayer, reporting playerSame=False.
        var pending = ItemUseEvidence.DescribePending(world.Server);
        Assert.Contains("playerSame=True", pending);
        Assert.Contains("petRecovery=False", pending);
        Assert.Equal(world.Pet.ItemId, attempt.ItemId);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Fact]
    public void UnknownSummonAfterNativeExitStopsFencingTrainingButRetainsItemResponseDebt()
    {
        using var world = new World();
        var attempt = world.Record("summon");
        Age(attempt);
        Assert.True(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        world.NativeActionResponse(active: false);
        Assert.False(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Equal("SafelyIsolated", attempt.Outcome.ToString());
        Assert.False(world.Send("summon", out _));
        Assert.True(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.Single(world.Queued.Where(IsAttack));
    }

    [Fact]
    public void OrdinaryItemStillFencesSkills_ButDoesNotTripThePetSpecificBootstrapHold()
    {
        using var world = new World();
        var attempt = world.Record("ordinary");
        Age(attempt);
        world.Reconcile();

        Assert.False(world.HoldForPet);
        Assert.False(world.UnresolvedPet);
        Assert.True(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.False(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void RecordingTheSamePacketTwice_DoesNotCreateAnotherAttemptOrResponseDebt()
    {
        using var world = new World();
        var packet = world.RequestPacket("revive");
        ItemUseEvidence.Request(world.Server, packet);
        var first = ItemUseEvidence.For(packet);
        ItemUseEvidence.Request(world.Server, packet);

        Assert.Same(first, ItemUseEvidence.For(packet));
        world.Acknowledge(world.Revival.Slot);
        Assert.Equal(ItemUseOutcome.Acknowledged, first.Outcome);
        Assert.False(ItemUseEvidence.HasPending(world.Server));
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    // Intentionally uses the old public evidence API: the pre-fix timeout shortcut
    // fails on the actual classified revival, not on missing new metadata/methods.
    [Fact]
    public void RevivalTimeoutAlone_DoesNotReleaseItemSkillOrMovementAdmission()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        Age(attempt);

        Assert.True(attempt.ResponseTimedOut);
        Assert.False(world.Player.InAction); // default local idle is not server evidence
        Assert.True(ItemUseEvidence.HasPending(world.Server));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(ItemUseEvidence.BlocksTrainingSkill(world.Server, allowStaleFellowPotion: true));
        Assert.True(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.False(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.False(world.Send("revive", out _));
        Assert.Empty(world.Queued);
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
    }

    [Fact]
    public void SummonTimeoutAndLocalIdle_RemainUnresolvedUntilPostSubmissionEvidence()
    {
        using var world = new World();
        world.NativePetState(InventoryItemState.Inactive);
        var attempt = world.Record("summon");
        Age(attempt);
        world.Reconcile();

        Assert.False(Read<bool>(attempt, "IsPetRecovery"));
        Assert.Equal("PetSummon", Read<string>(attempt, "ActionOwner"));
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        AssertLifecycle(attempt, "TimedOutUnresolved");
        Assert.True(world.UnresolvedPet);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.True(world.NeedsReconciliation);
        Assert.False(world.Send("summon", out _));
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void IdleObservationBeforeSubmission_CannotSafelyIsolateALaterRequest()
    {
        using var world = new World();
        world.ObserveAction(false);
        var attempt = world.Record("revive");
        Age(attempt);
        world.Reconcile();

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Fact]
    public void ActiveNativeAction_CannotBeOverruledByAChangedLocalInActionFlag()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        Age(attempt);
        world.ObserveAction(true);
        world.Player.InAction = false;
        world.Reconcile();

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.True(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.True(world.UnresolvedPet);
    }

    [Theory]
    [InlineData("local-only")]
    [InlineData("wrong-session")]
    [InlineData("same-revision")]
    [InlineData("different-item")]
    [InlineData("different-model")]
    public void RevivalRequiresALaterNativeSnapshotWithExactSessionItemAndModel(string invalidEvidence)
    {
        using var world = new World();
        var attempt = world.Record("revive");
        switch (invalidEvidence)
        {
            case "local-only":
                world.Pet.State = InventoryItemState.Inactive;
                break;
            case "wrong-session":
                world.NativePetState(InventoryItemState.Inactive, new object());
                break;
            case "same-revision":
                var revision = world.Pet.CaptureServerState().Revision;
                world.NativePetState(InventoryItemState.Inactive);
                Set(world.Pet, "_serverStateRevision", revision);
                break;
            case "different-item":
                world.Player.Inventory.RemoveAt(world.Pet.Slot);
                var replacement = new InventoryItem
                {
                    Slot = world.Pet.Slot, ItemId = world.Ordinary.ItemId,
                    Cos = world.Pet.Cos, Amount = 1
                };
                world.Player.Inventory.Add(replacement);
                NativeState(replacement, InventoryItemState.Inactive, world.Server);
                break;
            case "different-model":
                var cos = world.Pet.Cos;
                cos.Id++;
                world.Pet.Cos = cos;
                world.NativePetState(InventoryItemState.Inactive);
                break;
        }
        world.Reconcile();

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.UnresolvedPet);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void RevivalNativeDeadToInactive_CompletesByStateButKeepsLateReplyDebt()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        world.NativePetState(InventoryItemState.Inactive);
        world.Reconcile();

        Assert.Equal(ItemUseOutcome.CompletedByState, attempt.Outcome);
        AssertLifecycle(attempt, "Reconciled");
        Assert.False(world.UnresolvedPet);
        Assert.False(world.HoldForPet);
        Assert.False(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.False(world.Send("summon", out _));
        Assert.Empty(world.Queued);

        var completed = attempt.CompletedTick;
        world.Reject();
        Assert.Equal(ItemUseOutcome.CompletedByState, attempt.Outcome);
        Assert.Equal(completed, attempt.CompletedTick);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Theory]
    [InlineData(true, "absent")]
    [InlineData(true, "wrong-owner")]
    [InlineData(true, "wrong-model")]
    [InlineData(true, "zero-uid")]
    [InlineData(false, "absent")]
    [InlineData(false, "wrong-owner")]
    [InlineData(false, "wrong-model")]
    [InlineData(false, "zero-uid")]
    public void SummonedItemWithoutAnIdentifiedMatchingOwnedPet_IsNotSuccess(bool fellow, string invalidPet)
    {
        using var world = new World(fellow);
        world.NativePetState(InventoryItemState.Inactive);
        var attempt = world.Record("summon");
        world.NativePetState(InventoryItemState.Summoned);
        if (invalidPet != "absent")
            world.AttachPet(invalidPet == "wrong-owner" ? world.Player.UniqueId + 1 : world.Player.UniqueId,
                invalidPet == "wrong-model" ? World.PetModel + 1 : World.PetModel,
                invalidPet == "zero-uid" ? 0u : World.PetUid);
        world.Reconcile();

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(world.UnresolvedPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SummonedNativeItemAndMatchingOwnedFellowOrGrowth_ConfirmExactlyThatAttempt(bool fellow)
    {
        using var world = new World(fellow);
        world.NativePetState(InventoryItemState.Inactive);
        var attempt = world.Record("summon");
        world.AttachPet(world.Player.UniqueId, World.PetModel, World.PetUid);
        world.Reconcile();
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome); // spawn alone is insufficient

        world.NativePetState(InventoryItemState.Summoned);
        world.Reconcile();
        Assert.Equal(ItemUseOutcome.CompletedByState, attempt.Outcome);
        Assert.Equal(World.PetUid, attempt.RecipientUid);
        Assert.False(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        var completed = attempt.CompletedTick;
        world.Acknowledge(world.Pet.Slot);
        world.Reconcile();
        Assert.Equal(ItemUseOutcome.CompletedByState, attempt.Outcome);
        Assert.Equal(completed, attempt.CompletedTick);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Theory]
    [InlineData("revive")]
    [InlineData("summon")]
    public void TimedOutPetWithNewNativeIdle_IsSafelyIsolatedWithoutPermittingAnotherItemUse(string kind)
    {
        using var world = new World();
        var attempt = world.Record(kind);
        Age(attempt);
        world.ObserveAction(false);
        world.Reconcile();

        Assert.Equal("SafelyIsolated", attempt.Outcome.ToString());
        AssertLifecycle(attempt, "Reconciled");
        Assert.False(world.HoldForPet);
        Assert.False(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(world.Suspended);
        Assert.False(world.IsSuspended((byte)(world.Pet.Slot + 1), world.Pet.ItemId));
        Assert.False(world.IsSuspended(world.Pet.Slot, world.Pet.ItemId + 1));
        Assert.False(world.Send("revive", out _));
        Assert.False(world.Send("summon", out _));
        Assert.False(world.Send("ordinary", out _));
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void IsolatedPetReplyDebt_DoesNotBlockActualTrainingMovementAdmission()
    {
        using var world = new World();
        var attempt = world.Record("summon");
        Age(attempt);
        world.ObserveAction(false);
        world.Reconcile();
        Assert.Equal("SafelyIsolated", attempt.Outcome.ToString());
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));

        world.SendTrainingMovement();
        Assert.Equal((ushort)0x7021, Assert.Single(world.Queued).Opcode);
        Assert.True((bool)InvokeStatic(typeof(PacketManager), "HasOpenTrainingMovement", world.Server));
        world.Acknowledge(world.Pet.Slot);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True((bool)InvokeStatic(typeof(PacketManager), "HasOpenTrainingMovement", world.Server));
        Assert.Equal("SafelyIsolated", attempt.Outcome.ToString());
        Assert.Single(world.Queued);
    }

    [Fact]
    public void LateAcknowledgementDrainsIsolatedDebt_BeforeANewSlotCanBeSubmitted()
    {
        using var world = new World();
        var old = world.Record("summon");
        Age(old);
        world.ObserveAction(false);
        world.Reconcile();
        Assert.Equal("SafelyIsolated", old.Outcome.ToString());
        var completed = old.CompletedTick;
        Assert.False(world.Send("ordinary", out _));

        world.Acknowledge(world.Pet.Slot);
        Assert.Equal("SafelyIsolated", old.Outcome.ToString());
        Assert.Equal(completed, old.CompletedTick);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(world.Send("ordinary", out var newer));
        Assert.NotSame(old, newer);
        Assert.True(Read<long>(newer, "RequestId") > Read<long>(old, "RequestId"));

        // An extra success for the old, different slot cannot complete the newer use.
        world.Acknowledge(world.Pet.Slot);
        Assert.Equal(ItemUseOutcome.Unknown, newer.Outcome);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        world.Acknowledge(world.Ordinary.Slot);
        Assert.Equal(ItemUseOutcome.Acknowledged, newer.Outcome);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Single(world.Queued);
    }

    [Fact]
    public void LateSlotlessFailureDrainsIsolatedDebt_WithoutOverwritingTerminalOutcome()
    {
        using var world = new World();
        var old = world.Record("revive");
        Age(old);
        world.ObserveAction(false);
        world.Reconcile();
        var completed = old.CompletedTick;
        Assert.False(world.Send("ordinary", out _));
        world.Reject();

        Assert.Equal("SafelyIsolated", old.Outcome.ToString());
        Assert.Equal(completed, old.CompletedTick);
        Assert.True(world.Suspended);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(world.Send("ordinary", out var newer));
        Assert.Equal(ItemUseOutcome.Unknown, newer.Outcome);
        world.Reject();
        Assert.Equal(ItemUseOutcome.Rejected, newer.Outcome);
        Assert.Equal("SafelyIsolated", old.Outcome.ToString());
        Assert.Single(world.Queued);
    }

    [Fact]
    public void ReviveThenUnknownSummon_ReconcilesOnceAndAllowsActualTrainingSkillWithoutDuplicatePetUse()
    {
        using var world = new World();
        world.BeginCharacterSession();
        Assert.True(world.Send("revive", out var revive));
        world.NativePetState(InventoryItemState.Inactive);
        world.Reconcile();
        Assert.Equal(ItemUseOutcome.CompletedByState, revive.Outcome);
        Assert.False(world.Send("summon", out _)); // outstanding revival B04C debt
        world.Acknowledge(world.Revival.Slot);
        Assert.True(world.Send("summon", out var summon));
        Assert.False(Read<bool>(summon, "IsPetRecovery"));
        Age(summon);
        Assert.True(world.HoldForPet);

        world.ReconcileThroughPacketManager();
        world.ReconcileThroughPacketManager();
        Assert.Equal(2, world.Queued.Count(p => p.Opcode == 0x704C));
        Assert.Single(world.Queued.Where(IsCancellation));
        Assert.True(PacketManager.AwaitingTrainingCancellation());
        Assert.True(world.HoldForPet);
        Assert.False(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));

        world.NativeActionResponse(active: false);
        Assert.False(PacketManager.AwaitingTrainingCancellation());
        Assert.Equal("SafelyIsolated", summon.Outcome.ToString());
        Assert.False(world.HoldForPet);
        Assert.True(world.Suspended);
        Assert.False(world.Send("revive", out _));
        Assert.False(world.Send("summon", out _));
        Assert.True(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.False(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.Single(world.Queued.Where(IsAttack));
        Assert.Equal(2, world.Queued.Count(p => p.Opcode == 0x704C));
        Assert.True(PacketManager.HasPendingAction(world.Server));
    }

    [Theory]
    [InlineData("revive")]
    [InlineData("summon")]
    public void AttributedRejection_SuspendsOnlyThatPetUntilANewAuthoritativeSession(string kind)
    {
        using var world = new World();
        world.BeginCharacterSession();
        var attempt = world.Record(kind);
        world.Reject();

        Assert.Equal(ItemUseOutcome.Rejected, attempt.Outcome);
        AssertLifecycle(attempt, "Rejected");
        Assert.True(world.Suspended);
        Assert.False(world.IsSuspended((byte)(world.Pet.Slot + 1), world.Pet.ItemId));
        Assert.False(world.HoldForPet);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        world.BeginCharacterSession();
        Assert.False(world.Suspended);
        Assert.Equal(ItemUseOutcome.Rejected, attempt.Outcome);
    }

    [Fact]
    public void WrongCharacterOrConnectionIdle_CannotReconcileTheCurrentCharactersRequest()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        Age(attempt);
        var stranger = world.NewPlayer(world.Player.UniqueId + 1);
        InvokeStatic(typeof(ItemUseEvidence), "ObservePlayerActionState", world.Server, stranger, false);
        InvokeStatic(typeof(ItemUseEvidence), "ReconcilePetRequests", world.Server, stranger);
        InvokeStatic(typeof(ItemUseEvidence), "ObservePlayerActionState", new object(), world.Player, false);
        world.Reconcile();

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void FreshRequestCannotUsePostSubmissionIdleAsPrematureTimeoutCompletion()
    {
        using var world = new World();
        var attempt = world.Record("summon");
        world.ObserveAction(false);
        world.Reconcile();

        Assert.False(attempt.ResponseTimedOut);
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void AuthoritativeCharacterSwitch_CancelsOldAttemptAndAdmissionButRetainsResponseDebt()
    {
        using var world = new World();
        world.BeginCharacterSession();
        var generation = world.Generation;
        var calls = 0;
        Assert.True(world.Send("revive", out var old, _ =>
        {
            Interlocked.Increment(ref calls);
            return AwaitCallbackResult.Success;
        }));
        InvokeStatic(typeof(PacketManager), "MarkActionRequested", world.Server);
        Assert.True(PacketManager.HasPendingAction(world.Server));

        world.ReplacePlayer(world.Player.UniqueId + 1);
        world.BeginCharacterSession();
        Assert.True(world.Generation > generation);
        Assert.Equal("Cancelled", old.Outcome.ToString());
        AssertLifecycle(old, "Cancelled");
        Assert.False(PacketManager.HasPendingAction(world.Server));
        Assert.False(world.HoldForPet);
        Assert.False(ItemUseEvidence.BlocksTrainingSkill(world.Server, true));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.False(world.Send("revive", out _));

        var completed = old.CompletedTick;
        world.Acknowledge(world.Revival.Slot, invokeCallbacks: true);
        Assert.Equal(0, calls);
        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.Equal(completed, old.CompletedTick);
        Assert.True(world.Send("revive", out var current));
        Assert.Equal(world.Player.UniqueId, Read<uint>(current, "CharacterUid"));
        Assert.Equal(world.Generation, Read<long>(current, "SessionGeneration"));
        Assert.Equal(ItemUseOutcome.Unknown, current.Outcome);
        world.Acknowledge(world.Revival.Slot);
        Assert.Equal(ItemUseOutcome.Acknowledged, current.Outcome);
        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.Equal(2, world.Queued.Count);
    }

    [Fact]
    public void SameUidAuthoritativeSnapshot_StillAdvancesGenerationAndCancelsOldPendingRequest()
    {
        using var world = new World();
        world.BeginCharacterSession();
        var generation = world.Generation;
        var old = world.Record("summon");
        var uid = world.Player.UniqueId;
        world.ReplacePlayer(uid);
        world.BeginCharacterSession();
        world.NativePetState(InventoryItemState.Summoned);
        world.AttachPet(uid, World.PetModel, World.PetUid);
        world.ObserveAction(false);
        world.Reconcile();

        Assert.True(world.Generation > generation);
        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.Equal(generation, Read<long>(old, "SessionGeneration"));
        Assert.False(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        world.Reject();
        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    // Live maintenance-7 regression: an ordinary item request cancelled by an authoritative
    // character snapshot stayed "pending" forever, so LoopBundle.WaitForOtherItemUse logged
    // "Return waiting for a native item response" and stopped Training on every attempt until
    // a relog. The row must stop fencing admission and the town/travel gates, while remaining
    // visible for late replies.
    [Fact]
    public void SupersededCancelledOrdinaryItem_StopsFencingAdmissionButRetainsLedgerRow()
    {
        using var world = new World();
        world.BeginCharacterSession();
        var generation = world.Generation;
        var old = world.Record("ordinary");
        var slot = old.Slot;

        world.ReplacePlayer(world.Player.UniqueId);
        world.BeginCharacterSession();

        Assert.True(world.Generation > generation);
        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.Equal(generation, Read<long>(old, "SessionGeneration"));
        Assert.True(old.Isolated);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.False(ItemUseEvidence.HasPending(world.Server));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        // The evidence row survives for late-reply correlation.
        var pending = ItemUseEvidence.DescribePending(world.Server);
        Assert.Contains("count=1", pending);
        Assert.Contains("slotResponses=", pending);
        Assert.Contains("outcome=Cancelled", pending);

        // A new request is admitted, and the stale row cannot be mutated by a late reply.
        Assert.True(world.Send("ordinary", out var replacement));
        Assert.NotSame(old, replacement);
        Assert.Equal(world.Generation, Read<long>(replacement, "SessionGeneration"));
        var completed = old.CompletedTick;
        world.Acknowledge(slot);
        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.Equal(completed, old.CompletedTick);
    }

    // Live maintenance-8 incident A: the owner used a Return Scroll manually, so the client
    // 0x704C was observed with IsClientItemUse=true at an empty slot (item=0,
    // code=unavailable). The authoritative snapshot cancelled and superseded that row, but the
    // installed root FunSro.Core.dll lacked the superseded-debt exception, so town services
    // stalled with "Item response timed out; item use and route remain fenced" until relog.
    [Fact]
    public void ManualClientReturnScroll_SupersededBySnapshot_DoesNotBlockTownServices()
    {
        using var world = new World();
        world.BeginCharacterSession();
        var generation = world.Generation;

        // Client-originated 0x704C: slot 210 is empty in the local inventory, so item=0.
        var packet = new Packet(0x704C);
        packet.WriteByte(210);
        packet.WriteInt(0);
        packet.Lock();
        Set(packet, "IsClientItemUse", true);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        var attempt = ItemUseEvidence.For(packet);
        Assert.NotNull(attempt);
        Assert.Equal((byte)210, attempt.Slot);
        Assert.Equal(0u, attempt.ItemId);
        Assert.Equal(generation, Read<long>(attempt, "SessionGeneration"));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));

        // An authoritative character snapshot (new connection generation) supersedes the row.
        world.ReplacePlayer(world.Player.UniqueId);
        world.BeginCharacterSession();

        Assert.True(world.Generation > generation);
        Assert.Equal("Cancelled", attempt.Outcome.ToString());
        Assert.True(attempt.Isolated);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.False(ItemUseEvidence.HasPending(world.Server));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));

        var pending = ItemUseEvidence.DescribePending(world.Server);
        Assert.Contains("count=1", pending);
        Assert.Contains("slot=210", pending);
        Assert.Contains("item=0", pending);
        Assert.Contains("code=unavailable", pending);
        Assert.Contains("state=Cancelled", pending);
        Assert.Contains("isolated=True", pending);
        Assert.Contains("outcome=Cancelled", pending);
        Assert.Contains("slotResponses=", pending);

        // A current-generation request is still admitted and fenced; the late B04C for the
        // superseded manual use cannot mutate the old row.
        Assert.True(world.Send("ordinary", out var current));
        Assert.NotSame(attempt, current);
        Assert.Equal(world.Generation, Read<long>(current, "SessionGeneration"));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        var completed = attempt.CompletedTick;
        world.Acknowledge(210);
        Assert.Equal("Cancelled", attempt.Outcome.ToString());
        Assert.Equal(completed, attempt.CompletedTick);
    }

    // Pet revive/summon keep the transport fence after a session boundary: their outcome has
    // no other independent evidence, so superseded pet debt must still block admission.
    [Theory]
    [InlineData("revive")]
    [InlineData("summon")]
    public void SupersededPetDebt_StillFencesAdmission(string kind)
    {
        using var world = new World();
        world.BeginCharacterSession();
        var old = world.Record(kind);

        world.ReplacePlayer(world.Player.UniqueId);
        world.BeginCharacterSession();

        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(ItemUseEvidence.HasPending(world.Server));
        Assert.False(world.Send("ordinary", out _));
    }

    // Targeted Fellow doses are equally unprovable from the packet side; keep their fence.
    [Fact]
    public void SupersededTargetedFellowDose_StillFencesAdmission()
    {
        using var world = new World();
        world.BeginCharacterSession();
        var old = world.Record("ordinary");
        Set(old, "IsTargetedFellowConsumable", true);

        world.ReplacePlayer(world.Player.UniqueId);
        world.BeginCharacterSession();

        Assert.Equal("Cancelled", old.Outcome.ToString());
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(ItemUseEvidence.HasPending(world.Server));
    }

    [Fact]
    public void Disconnect_CancelsPendingLedgerAdmissionAndCallbacksWithoutASendOrLateMutation()
    {
        using var world = new World();
        world.BeginCharacterSession();
        var calls = 0;
        Assert.True(world.Send("summon", out var attempt, _ =>
        {
            Interlocked.Increment(ref calls);
            return AwaitCallbackResult.Success;
        }));
        world.Player.InAction = true;
        Assert.True(PacketManager.RequestTrainingCancellation(world.Server, world.Player, CancellationToken.None));
        Assert.True(PacketManager.AwaitingTrainingCancellation());

        world.EndConnectionSession();
        world.CloseTransport();
        Assert.False(world.Server.IsConnected);
        Assert.False(world.Send("revive", out _));
        Assert.False(world.Send("summon", out _));
        Assert.False(PacketManager.RequestTrainingCancellation(world.Server, world.Player, CancellationToken.None));
        Assert.Equal("Cancelled", attempt.Outcome.ToString());
        Assert.False(ItemUseEvidence.HasPending(world.Server));
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.False(PacketManager.HasPendingAction(world.Server));
        Assert.False(PacketManager.AwaitingTrainingCancellation());
        var completed = attempt.CompletedTick;
        world.Acknowledge(world.Pet.Slot, invokeCallbacks: true);
        world.ReconcileThroughPacketManager();
        Assert.Equal(0, calls);
        Assert.Equal("Cancelled", attempt.Outcome.ToString());
        Assert.Equal(completed, attempt.CompletedTick);
        Assert.Equal(2, world.Queued.Count);
        Assert.Single(world.Queued.Where(IsCancellation));
    }

    [Theory]
    [InlineData("revive")]
    [InlineData("summon")]
    public void ConcurrentObservedSends_EnqueueExactlyOneNativeItemRequest(string kind)
    {
        using var world = new World();
        var sent = 0;
        var attempts = new ItemUseEvidence.Attempt[12];
        Parallel.For(0, attempts.Length, index =>
        {
            if (world.Send(kind, out attempts[index])) Interlocked.Increment(ref sent);
        });

        Assert.Equal(1, sent);
        var attempt = Assert.Single(attempts.Where(a => a != null));
        var packet = Assert.Single(world.Queued);
        Assert.Equal((ushort)0x704C, packet.Opcode);
        Assert.Same(attempt, ItemUseEvidence.For(packet));
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        world.Acknowledge(attempt.Slot);
        Assert.Equal(ItemUseOutcome.Acknowledged, attempt.Outcome);
        Assert.False(ItemUseEvidence.HasPending(world.Server));
    }

    [Fact]
    public void CancellationTokenStop_BlocksNewPetAndReconciliationSendsButKeepsUncertainOutcome()
    {
        using var world = new World();
        Assert.True(world.Send("revive", out var attempt));
        Age(attempt);
        world.Run.Cancel();
        world.ReconcileThroughPacketManager(world.Run.Token);

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(world.HoldForPet);
        Assert.False(world.Send("revive", out _, cancellation: world.Run.Token));
        Assert.False(world.Send("summon", out _, cancellation: world.Run.Token));
        Assert.False(PacketManager.RequestTrainingCancellation(world.Server, world.Player, world.Run.Token));
        Assert.Single(world.Queued);
        Assert.DoesNotContain(world.Queued, IsCancellation);
    }

    [Fact]
    public void TrainingRestartDoesNotForgetUnknownSummonOrSubmitDuplicatePetActions()
    {
        using var world = new World();
        Assert.True(world.Send("summon", out var attempt));
        Age(attempt);
        var generation = world.Generation;
        Kernel.Bot.Running = false;
        world.ReconcileThroughPacketManager();
        Assert.Single(world.Queued);
        Assert.True(world.HoldForPet);
        using var restartedRun = new CancellationTokenSource();
        Kernel.Bot.TokenSource = restartedRun;
        Kernel.Bot.Running = true;
        world.ReconcileThroughPacketManager(restartedRun.Token);
        world.ReconcileThroughPacketManager(restartedRun.Token);
        Assert.Equal(generation, world.Generation);
        Assert.True(world.HoldForPet);
        Assert.Single(world.Queued.Where(IsCancellation));
        Assert.Single(world.Queued.Where(p => p.Opcode == 0x704C));
        Assert.False(world.Send("revive", out _));
        Assert.False(world.Send("summon", out _));
        world.NativeActionResponse(active: false);
        Assert.False(world.HoldForPet);
        Assert.True(Kernel.Bot.Running);
        Assert.Equal("SafelyIsolated", attempt.Outcome.ToString());
        Assert.True(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.Single(world.Queued.Where(IsAttack));
    }

    [Fact]
    public void NativeSkillAcceptanceDoesNotConfirmUnknownPetUseOrReleaseItsItemDebt()
    {
        using var world = new World();
        var attempt = world.Record("summon");
        Age(attempt);
        InvokeStatic(typeof(PacketManager), "ObserveSkillAcceptance", world.Server, 952u, 70001u);
        world.Reconcile();
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    [Theory]
    [InlineData("skill")]
    [InlineData("movement")]
    [InlineData("script")]
    [InlineData("teleport")]
    [InlineData("local-movement")]
    public void PetReconciliationRefusesOverlapWithCurrentTrainingOrWorldTransition(string overlap)
    {
        using var world = new World();
        if (overlap == "skill")
            Assert.True(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        if (overlap == "movement") world.SendTrainingMovement();
        var attempt = world.Record("revive"); // native/client request arriving during another action
        Age(attempt);
        if (overlap == "script") ScriptManager.Running = true;
        if (overlap == "teleport") world.Player.Teleportation = new Teleportation();
        if (overlap == "local-movement") world.Player.Movement.Moving = true;
        var before = world.Queued.Count;
        world.ReconcileThroughPacketManager();
        world.ReconcileThroughPacketManager();

        Assert.Equal(before, world.Queued.Count);
        Assert.DoesNotContain(world.Queued, IsCancellation);
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Fact]
    public void ReconciliationCancellation_IsOneShotEvenWhenLocalPlayerAlreadyLooksIdle()
    {
        using var world = new World();
        var attempt = world.Record("summon");
        Age(attempt);
        Assert.False(world.Player.InAction);
        world.ReconcileThroughPacketManager();
        world.ReconcileThroughPacketManager();
        world.ReconcileThroughPacketManager();

        Assert.Single(world.Queued.Where(IsCancellation));
        Assert.True(Read<bool>(attempt, "ReconciliationRequested"));
        Assert.True(PacketManager.AwaitingTrainingCancellation());
        Assert.True(PacketManager.HasPendingAction(world.Server));
        Assert.False(PacketManager.RequestTrainingCancellation(world.Server, world.Player, CancellationToken.None));
        Assert.False(PacketManager.TrySendSkillAction(world.AttackPacket(), 952, 70001, 100));
        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);

        world.NativeActionResponse(active: false);
        world.ReconcileThroughPacketManager();
        Assert.Equal("SafelyIsolated", attempt.Outcome.ToString());
        Assert.False(world.HoldForPet);
        Assert.False(PacketManager.AwaitingTrainingCancellation());
        Assert.Single(world.Queued.Where(IsCancellation));
    }

    [Fact]
    public void CancellationExitFromAnotherConnection_DoesNotReleaseCurrentPetOrActionFence()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        Age(attempt);
        world.ReconcileThroughPacketManager();
        world.NativeActionResponse(active: false, source: new Server());

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(PacketManager.AwaitingTrainingCancellation());
        Assert.True(world.HoldForPet);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Single(world.Queued.Where(IsCancellation));
    }

    [Fact]
    public void B04CFromAnotherConnection_CannotCompleteOrDrainTheCurrentRequest()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        var packet = new Packet(0xB04C);
        packet.WriteByte(1);
        packet.WriteByte(world.Revival.Slot);
        packet.WriteUShort(1);
        packet.Lock();
        Set(packet, "ReceivedFrom", new Server());
        ItemUseEvidence.Response(world.Server, packet);

        Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Equal(0L, ItemUseEvidence.LastResponseTick(world.Server));
        world.Acknowledge(world.Revival.Slot);
        Assert.Equal(ItemUseOutcome.Acknowledged, attempt.Outcome);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    [Fact]
    public void TerminalOutcomeIsExactlyOnce_WhenNativeStateAndAcknowledgementRace()
    {
        using var world = new World();
        var attempt = world.Record("revive");
        world.NativePetState(InventoryItemState.Inactive);
        Parallel.Invoke(world.Reconcile, () => world.Acknowledge(world.Revival.Slot));

        Assert.Contains(attempt.Outcome, new[] { ItemUseOutcome.Acknowledged, ItemUseOutcome.CompletedByState });
        var outcome = attempt.Outcome;
        var completed = attempt.CompletedTick;
        world.Reject();
        world.Acknowledge(world.Revival.Slot);
        world.Reconcile();
        // Invoke the terminal writer as well: CAS must protect a recorded real request,
        // including its timestamp, regardless of which evidence won the race.
        InvokeInstance(attempt, "Complete", ItemUseOutcome.Rejected, false);
        Assert.Equal(outcome, attempt.Outcome);
        Assert.Equal(completed, attempt.CompletedTick);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.Empty(world.Queued);
    }

    private static bool IsCancellation(Packet packet) => packet.Opcode == 0x7074
        && packet.GetBytes().SequenceEqual(new byte[] { 2 });

    private static bool IsAttack(Packet packet) => packet.Opcode == 0x7074
        && packet.GetBytes().Length > 1 && packet.GetBytes()[0] == 1 && packet.GetBytes()[1] == 4;

    private static void Age(ItemUseEvidence.Attempt attempt) =>
        Set(attempt, "SubmittedTick", Environment.TickCount64 - 11000);

    private static void NativeState(InventoryItem item, InventoryItemState state, object owner) =>
        InvokeInstance(item, "ApplyServerState", state, owner);

    [Fact]
    public void ScriptMovementAdmissionAcceptsReconciledDebtWithoutAnotherItemSend()
    {
        using var world = new World();
        var attempt = world.Record("summon");
        Age(attempt);
        world.NativeActionResponse(active: false);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        var commandType = typeof(ScriptManager).Assembly.GetType(
            "FunSro.Core.Components.Scripting.Commands.MoveScriptCommand", throwOnError: true);
        var command = Activator.CreateInstance(commandType, nonPublic: true);
        Set(command, "IsBusy", true);
        ScriptManager.Running = true;
        var oldCancellation = (CancellationTokenSource)typeof(ScriptManager).GetField("_cancellation", All).GetValue(null);
        using var cancellation = new CancellationTokenSource();
        Set(typeof(ScriptManager), "_cancellation", cancellation);
        try
        {
            Assert.True((bool)InvokeInstance(command, "WaitForAdmission", world.Player, world.Server));
            ScriptManager.Running = false;
            world.SendTrainingMovement();
            Assert.Single(world.Queued);
            Assert.Equal((ushort)0x7021, world.Queued[0].Opcode);
            Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
            Assert.False(world.Send("summon", out _));
        }
        finally { Set(typeof(ScriptManager), "_cancellation", oldCancellation); }
    }

    [Fact]
    public void DispatchAdmissionInterleavingCannotCompleteTheNewItemCallback()
    {
        using var world = new World();
        var firstCalls = 0;
        var secondCalls = 0;
        Assert.True(world.Send("ordinary", out var first, _ => { firstCalls++; return AwaitCallbackResult.Success; }));
        var reply = ItemReply(world, world.Ordinary.Slot);
        ItemUseEvidence.Response(world.Server, reply);
        Assert.True(world.Send("ordinary", out var second, _ => { secondCalls++; return AwaitCallbackResult.Success; }));
        InvokeStatic(typeof(PacketManager), "CallCallbackFrom", reply, world.Server);
        Assert.Equal(1, firstCalls);
        Assert.Equal(0, secondCalls);
        Assert.Equal(ItemUseOutcome.Acknowledged, first.Outcome);
        Assert.Equal(ItemUseOutcome.Unknown, second.Outcome);
        Assert.Equal(2, world.Queued.Count);
        world.Acknowledge(world.Ordinary.Slot, invokeCallbacks: true);
        Assert.Equal(1, secondCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OldGenerationReplyCannotMutateReplacementInventory(bool sameUid)
    {
        using var world = new World();
        var old = world.Record("ordinary");
        world.ReplacePlayer(sameUid ? world.Player.UniqueId : world.Player.UniqueId + 1);
        world.BeginCharacterSession();
        var reply = ItemReply(world, world.Ordinary.Slot, 0);
        ItemUseEvidence.Response(world.Server, reply);
        DispatchInventoryReply(reply);
        Assert.Same(world.Ordinary, world.Player.Inventory.GetItemAt(world.Ordinary.Slot));
        Assert.Equal((ushort)5, world.Ordinary.Amount);
        Assert.Equal(ItemUseOutcome.Cancelled, old.Outcome);
        Assert.False(ItemUseEvidence.HasPending(world.Server));
    }

    [Fact]
    public void ReceiptSnapshotCannotBeReappliedAfterCharacterChanges()
    {
        using var world = new World();
        world.Record("ordinary");
        var reply = ItemReply(world, world.Ordinary.Slot, 0);
        ItemUseEvidence.Response(world.Server, reply);
        world.ReplacePlayer(world.Player.UniqueId);
        world.BeginCharacterSession();
        DispatchInventoryReply(reply);
        Assert.Equal((ushort)5, world.Ordinary.Amount);
        Assert.Same(world.Ordinary, world.Player.Inventory.GetItemAt(world.Ordinary.Slot));
    }

    [Fact]
    public void CurrentUntrackedNativeReplyStillUpdatesInventory()
    {
        using var world = new World();
        var reply = ItemReply(world, world.Ordinary.Slot, 3);
        DispatchInventoryReply(reply);
        Assert.Equal((ushort)3, world.Ordinary.Amount);
    }

    [Fact]
    public void ReplacedItemCannotReceiveOldStackAmount()
    {
        using var world = new World();
        world.Record("ordinary");
        var replacement = new InventoryItem { Slot = world.Ordinary.Slot, ItemId = world.Ordinary.ItemId, Amount = 9 };
        world.Player.Inventory.RemoveAt(world.Ordinary.Slot);
        world.Player.Inventory.Add(replacement);
        DispatchInventoryReply(ItemReply(world, replacement.Slot, 0));
        Assert.Same(replacement, world.Player.Inventory.GetItemAt(replacement.Slot));
        Assert.Equal((ushort)9, replacement.Amount);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("replacement")]
    [InlineData("empty")]
    [InlineData("amount")]
    [InlineData("tid")]
    public void InvalidSelectedSourceNeverEnqueuesOrRegistersCallback(string change)
    {
        using var world = new World();
        var packet = world.RequestPacket("ordinary");
        InvokeStatic(typeof(ItemUseEvidence), "SelectSource", packet, world.Ordinary);
        switch (change)
        {
            case "missing": world.Player.Inventory.RemoveAt(world.Ordinary.Slot); break;
            case "replacement":
                world.Player.Inventory.RemoveAt(world.Ordinary.Slot);
                world.Player.Inventory.Add(new InventoryItem { Slot = world.Ordinary.Slot, ItemId = world.Ordinary.ItemId, Amount = 5 });
                break;
            case "empty": world.Ordinary.Amount = 0; break;
            case "amount": world.Ordinary.Amount = 4; break;
            case "tid": Game.ReferenceManager.ItemData[world.Ordinary.ItemId].TypeID4++; break;
        }
        var callbacks = (IList)typeof(PacketManager).GetField("_callbacks", All).GetValue(null);
        var before = callbacks.Count;
        Assert.False(PacketManager.SendObservedItemUse(packet, world.Proxy, world.Server,
            new AwaitCallback(_ => AwaitCallbackResult.Success, 0xB04C), world.Player));
        Assert.Empty(world.Queued);
        Assert.Equal(before, callbacks.Count);
        Assert.Equal(ItemUseOutcome.LocalValidationFailed, ItemUseEvidence.For(packet).Outcome);
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
    }

    [Fact]
    public void OneSlotlessFailureThenDistinctSlotAckSettlesOnlyIdentifiedRequest()
    {
        using var world = new World();
        var first = world.Record("ordinary");
        var second = world.Record("summon");
        world.Reject();
        Assert.Equal(ItemUseOutcome.Unknown, first.Outcome);
        Assert.Equal(ItemUseOutcome.Unknown, second.Outcome);
        world.Acknowledge(world.Pet.Slot);
        Assert.Equal(ItemUseOutcome.Unknown, first.Outcome);
        Assert.Equal(ItemUseOutcome.Acknowledged, second.Outcome);
        Assert.False(ItemUseEvidence.HasPending(world.Server));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameSlotRepliesDrainWithoutChoosingAnArbitraryRequest(bool failureFirst)
    {
        using var world = new World();
        var first = world.Record("ordinary");
        var second = world.Record("ordinary");
        if (failureFirst) world.Reject(); else world.Acknowledge(world.Ordinary.Slot);
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        world.Acknowledge(world.Ordinary.Slot);
        Assert.Equal(ItemUseOutcome.Unknown, first.Outcome);
        Assert.Equal(ItemUseOutcome.Unknown, second.Outcome);
        Assert.False(ItemUseEvidence.HasPending(world.Server));
    }

    [Fact]
    public void StateConfirmedTransferRetainsDebtUntilItsReplyDrains()
    {
        using var world = new World();
        var first = world.Record("ordinary");
        Assert.True(ItemUseEvidence.ConfirmTransferredUse(world.Server, first));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.False(ItemUseEvidence.BlocksTrainingMovement(world.Server));
        Assert.False(world.Send("ordinary", out _));
        world.Reject();
        Assert.Equal(ItemUseOutcome.CompletedByState, first.Outcome);
        Assert.True(world.Send("ordinary", out var second));
        Assert.Equal(ItemUseOutcome.Unknown, second.Outcome);
        Assert.Single(world.Queued);
    }

    [Fact]
    public void FellowStateHistoryPreservesHealingWithoutAttributingLateFailureToNewItem()
    {
        using var world = new World();
        var first = RecordFellowDose(world);
        InvokeInstance(world.Player.Fellow, "ObserveNativeHealth", 110);
        Assert.Equal(ItemUseOutcome.CompletedByState, first.Outcome);
        Assert.True(ItemUseEvidence.HasPending(world.Server));
        Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        Assert.True(world.Send("ordinary", out var second));
        world.Reject();
        Assert.Equal(ItemUseOutcome.Unknown, second.Outcome);
        world.Acknowledge(world.Ordinary.Slot);
        Assert.Equal(ItemUseOutcome.Acknowledged, second.Outcome);
        Assert.Equal(ItemUseOutcome.CompletedByState, first.Outcome);
        Assert.False(ItemUseEvidence.HasPending(world.Server));
    }

    [Fact]
    public void StateConfirmedHealingDoesNotPermanentlyDisableFellowCure()
    {
        using var world = new World();
        RecordFellowDose(world);
        InvokeInstance(world.Player.Fellow, "ObserveNativeHealth", 110);
        Assert.True((bool)InvokeStatic(typeof(ItemUseEvidence), "MaySubmitFellowCure", world.Server));
        world.Record("ordinary");
        Assert.False((bool)InvokeStatic(typeof(ItemUseEvidence), "MaySubmitFellowCure", world.Server));
        world.Reject();
        Assert.False((bool)InvokeStatic(typeof(ItemUseEvidence), "MaySubmitFellowCure", world.Server));
    }

    [Fact]
    public void OneFellowIncreaseCannotConfirmMultipleOutstandingDoses()
    {
        using var world = new World();
        var first = RecordFellowDose(world);
        var second = RecordFellowDose(world);
        InvokeInstance(world.Player.Fellow, "ObserveNativeHealth", 110);
        ItemUseEvidence.ObserveFellowState(world.Player.Fellow, health: true);
        Assert.Equal(ItemUseOutcome.Unknown, first.Outcome);
        Assert.Equal(ItemUseOutcome.Unknown, second.Outcome);
        Assert.True(ItemUseEvidence.HasPending(world.Server));
    }

    [Fact]
    public void ManyStateConfirmedDosesDoNotOverflowTheLedgerOrLoseResponseCount()
    {
        using var world = new World();
        for (var index = 0; index < 70; index++)
        {
            var dose = RecordFellowDose(world);
            InvokeInstance(world.Player.Fellow, "ObserveNativeHealth", 101 + index);
            Assert.Equal(ItemUseOutcome.CompletedByState, dose.Outcome);
            Assert.False(ItemUseEvidence.HasBlockingUse(world.Server));
        }
        for (var index = 0; index < 69; index++) world.Reject();
        Assert.True(ItemUseEvidence.HasPending(world.Server));
        Assert.True(ItemUseEvidence.HasBlockingUse(world.Server));
        world.Reject();
        Assert.False(ItemUseEvidence.HasPending(world.Server));
    }

    private static ItemUseEvidence.Attempt RecordFellowDose(World world)
    {
        if (world.Player.Fellow == null) world.AttachPet(world.Player.UniqueId, World.PetModel, World.PetUid);
        if (!Game.ReferenceManager.ItemData.ContainsKey(40004))
        {
            Game.ReferenceManager.ItemData.Add(40004, new RefObjItem
            {
                ID = 40004, CodeName = "ITEM_PET2_HP_TEST", TypeID1 = 3, TypeID2 = 3,
                TypeID3 = 1, TypeID4 = 4, Param2 = 1, MaxStack = 250, Service = 1
            });
            world.Player.Inventory.Add(new InventoryItem { Slot = 23, ItemId = 40004, Amount = 100 });
        }
        var item = world.Player.Inventory.GetItemAt(23);
        var packet = new Packet(0x704C);
        packet.WriteByte(item.Slot);
        packet.WriteInt(item.Record.Tid);
        packet.WriteUInt(world.Player.Fellow.UniqueId);
        packet.Lock();
        ItemUseEvidence.Request(world.Server, packet);
        var attempt = ItemUseEvidence.For(packet);
        Assert.True(Read<bool>(attempt, "IsTargetedFellowConsumable"));
        return attempt;
    }

    private static Packet ItemReply(World world, byte slot, ushort amount = 4)
    {
        var packet = new Packet(0xB04C);
        packet.WriteByte(1);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.Lock();
        Set(packet, "ReceivedFrom", world.Server);
        return packet;
    }

    private static void DispatchInventoryReply(Packet packet)
    {
        var handlerType = typeof(PacketManager).Assembly.GetType(
            "FunSro.Core.Network.Handler.Agent.Inventory.InventoryItemUseResponse", throwOnError: true);
        ((IPacketHandler)Activator.CreateInstance(handlerType, nonPublic: true)).Invoke(packet);
    }

    // New lifecycle entry points are reflected to keep the regression fixture compilable
    // against the old Core and to accommodate the concurrently added lifecycle property.
    // A missing contract is an assertion failure, never a skipped/passing test.
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static object InvokeStatic(Type type, string name, params object[] arguments) =>
        FindMethod(type, name, arguments.Length).Invoke(null, arguments);

    private static object InvokeInstance(object target, string name, params object[] arguments) =>
        FindMethod(target.GetType(), name, arguments.Length).Invoke(target, arguments);

    private static MethodInfo FindMethod(Type type, string name, int argumentCount)
    {
        var method = type.GetMethods(All).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == argumentCount);
        Assert.True(method != null, $"Required lifecycle method missing: {type.FullName}.{name}/{argumentCount}");
        return method;
    }

    private static T Read<T>(object target, string name)
    {
        var type = target.GetType();
        var property = type.GetProperty(name, All);
        if (property != null) return (T)property.GetValue(target);
        var field = type.GetField(name, All);
        Assert.True(field != null, $"Required lifecycle metadata missing: {type.FullName}.{name}");
        return (T)field.GetValue(target);
    }

    private static void Set(object target, string name, object value)
    {
        var type = target as Type ?? target.GetType();
        var instance = target is Type ? null : target;
        var property = type.GetProperty(name, All);
        if (property != null)
        {
            property.SetValue(instance, value);
            return;
        }
        for (var current = type; current != null; current = current.BaseType)
        {
            var field = current.GetField(name, All | BindingFlags.DeclaredOnly);
            if (field == null) continue;
            field.SetValue(instance, value);
            return;
        }
        Assert.Fail($"Required fixture member missing: {type.FullName}.{name}");
    }

    private static void AssertLifecycle(ItemUseEvidence.Attempt attempt, string expected)
    {
        var properties = attempt.GetType().GetProperties(All)
            .Where(p => p.PropertyType.IsEnum && p.PropertyType.Name == "ItemActionState").ToArray();
        Assert.True(properties.Length == 1, "Attempt must expose one ItemActionState lifecycle property.");
        Assert.Equal(expected, properties[0].GetValue(attempt).ToString());
    }

    private sealed class World : IDisposable
    {
        internal const uint PetModel = 50001;
        internal const uint PetUid = 60001;
        private readonly Proxy _oldProxy = Kernel.Proxy;
        private readonly Bot _oldBot = Kernel.Bot;
        private readonly Player _oldPlayer = Game.Player;
        private readonly ReferenceManager _oldReferences = Game.ReferenceManager;
        private readonly GameClientType _oldClientType = Game.ClientType;
        private readonly bool _oldReady = Game.Ready;
        private readonly bool _oldOffline = Kernel.OfflineMode;
        private readonly bool _oldScriptRunning = ScriptManager.Running;
        private readonly Type _container = typeof(Bootstrap).Assembly.GetType("FunSro.Training.Container", throwOnError: true);
        private readonly object _oldTrainingBot;
        private readonly IList _callbacks;
        private readonly object[] _oldCallbacks;
        private readonly Socket _socket;
        private readonly Socket _peer;
        private readonly SecurityProtocol _security = new();
        private readonly bool _fellow;
        internal readonly Proxy Proxy = new();
        internal readonly Server Server = new();
        internal readonly CancellationTokenSource Run = new();
        internal Player Player { get; private set; }
        internal InventoryItem Pet { get; private set; }
        internal InventoryItem Revival { get; private set; }
        internal InventoryItem Ordinary { get; private set; }

        internal World(bool fellow = true)
        {
            _fellow = fellow;
            _oldTrainingBot = _container.GetProperty("Bot", All).GetValue(null);
            _callbacks = (IList)typeof(PacketManager).GetField("_callbacks", All).GetValue(null);
            _oldCallbacks = _callbacks.Cast<object>().ToArray();
            _callbacks.Clear();
            // Use an actual connected TCP pair and the real native security queue.
            // Do not start Server.Connect, dispatcher threads, or an external game client.
            using (var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                listener.Listen(1);
                _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                _socket.Connect(listener.LocalEndPoint);
                _peer = listener.Accept();
            }
            Set(Server, "_socket", _socket);
            Set(Server, "_protocol", _security);
            Set(Proxy, "Server", Server);
            Kernel.Proxy = Proxy;
            Kernel.OfflineMode = false;
            Game.ClientType = GameClientType.Global;
            Game.ReferenceManager = new ReferenceManager();
            Game.ReferenceManager.ItemData.Add(40001, ItemRecord(40001, "ITEM_PET2_TEST", 2, 1, fellow ? (byte)3 : (byte)1));
            Game.ReferenceManager.ItemData.Add(40002, ItemRecord(40002, "ITEM_PET2_GOODS_REVIVAL_TEST", 3, 1, 6));
            Game.ReferenceManager.ItemData.Add(40003, ItemRecord(40003, "ITEM_CH_HP_POTION_TEST", 3, 1, 1));
            Game.ReferenceManager.CharacterData.Add(PetModel, new RefObjChar { ID = PetModel, CodeName = "COS_P_TEST", Level = 10 });
            ReplacePlayer(10001);
            Kernel.Bot = new Bot { Running = true, TokenSource = Run };
            Set(Kernel.Bot, "Botbase", new Bootstrap());
            ScriptManager.Running = false;
            Set(typeof(Game), "Ready", true);
            // Optional only in setup, so old-API regression tests can run before the fix.
            // Tests of the new session contract explicitly require BeginCharacterSession.
            var begin = typeof(ItemUseEvidence).GetMethod("BeginSession", All);
            if (begin != null) begin.Invoke(null, new object[] { Server, Player });
            Assert.True(Server.IsConnected);
        }

        private static RefObjItem ItemRecord(uint id, string code, byte type2, byte type3, byte type4) => new()
        {
            ID = id, CodeName = code, TypeID1 = 3, TypeID2 = type2,
            TypeID3 = type3, TypeID4 = type4, Service = 1, MaxStack = 50
        };

        internal Player NewPlayer(uint uid)
        {
            var inventoryPacket = new Packet(0x3013);
            inventoryPacket.WriteByte(64);
            inventoryPacket.WriteByte(0);
            inventoryPacket.Lock();
            var player = new Player(0)
            {
                UniqueId = uid, Level = 10, Health = 100, Mana = 100,
                Inventory = new CharacterInventory(inventoryPacket),
                Movement = new Movement { Source = new Position(100f, 100f, (ushort)20316), HasSource = true }
            };
            return player;
        }

        internal void ReplacePlayer(uint uid)
        {
            Player = NewPlayer(uid);
            Pet = new InventoryItem
            {
                ItemId = 40001, Slot = 20, Amount = 1,
                Cos = new InventoryItemCosInfo { Id = PetModel, Level = 10, Name = "Test pet" }
            };
            Revival = new InventoryItem { ItemId = 40002, Slot = 21, Amount = 5 };
            Ordinary = new InventoryItem { ItemId = 40003, Slot = 22, Amount = 5 };
            Player.Inventory.Add(Pet);
            Player.Inventory.Add(Revival);
            Player.Inventory.Add(Ordinary);
            NativePetState(InventoryItemState.Dead);
            Set(typeof(Game), "Player", Player);
            // This is the actual Training container/Bootstrap area, without registering
            // Botbase constructor subscribers or touching PlayerConfig/saved settings.
            var botbaseType = typeof(Bootstrap).Assembly.GetType("FunSro.Training.Bot.Botbase", throwOnError: true);
            var trainingBot = RuntimeHelpers.GetUninitializedObject(botbaseType);
            Set(trainingBot, "Area", new Area("Test camp", Player.Position, 50));
            Set(_container, "Bot", trainingBot);
        }

        internal long Generation => Convert.ToInt64(InvokeStatic(typeof(ItemUseEvidence), "Generation", Server));
        internal bool UnresolvedPet => (bool)InvokeStatic(typeof(ItemUseEvidence), "HasUnresolvedPetRequest", Server);
        internal bool HoldForPet => (bool)InvokeStatic(typeof(Bootstrap), "HoldForPendingPetAction", Server);
        internal bool NeedsReconciliation => (bool)InvokeStatic(typeof(ItemUseEvidence), "NeedsPetReconciliation", Server, Player);
        internal bool Suspended => IsSuspended(Pet.Slot, Pet.ItemId);
        internal bool IsSuspended(byte slot, uint itemId) =>
            (bool)InvokeStatic(typeof(ItemUseEvidence), "PetAutomationSuspended", Server, slot, itemId);

        internal IReadOnlyList<Packet> Queued =>
            ((List<Packet>)typeof(SecurityProtocol).GetField("m_outgoing_packets", All).GetValue(_security)).ToArray();

        internal void CloseTransport()
        {
            _socket.Dispose();
            Set(Server, "_socket", null);
            Server.IsClosing = true;
        }

        internal void BeginCharacterSession() => InvokeStatic(typeof(PacketManager), "BeginCharacterSession", Server, Player);
        internal void EndConnectionSession() => InvokeStatic(typeof(PacketManager), "EndConnectionSession", Server);
        internal void Reconcile() => InvokeStatic(typeof(ItemUseEvidence), "ReconcilePetRequests", Server, Player);
        internal void ReconcileThroughPacketManager(CancellationToken cancellation = default) =>
            InvokeStatic(typeof(PacketManager), "ReconcilePendingPetActions", Server, Player, cancellation);
        internal void ObserveAction(bool active) =>
            InvokeStatic(typeof(ItemUseEvidence), "ObservePlayerActionState", Server, Player, active);
        internal void NativePetState(InventoryItemState state, object owner = null) => NativeState(Pet, state, owner ?? Server);

        internal void AttachPet(uint ownerUid, uint model, uint uid)
        {
            if (_fellow)
                Player.Fellow = new Fellow { OwnerUniqueId = ownerUid, Id = model, UniqueId = uid, Level = 10, Health = 100 };
            else
                Player.Growth = new Growth { OwnerUniqueId = ownerUid, Id = model, UniqueId = uid, Level = 10, Health = 100 };
        }

        internal Packet RequestPacket(string kind)
        {
            var source = kind == "revive" ? Revival : kind == "summon" ? Pet : Ordinary;
            var packet = new Packet(0x704C);
            packet.WriteByte(source.Slot);
            packet.WriteInt(source.Record.Tid);
            if (kind == "revive") packet.WriteByte(Pet.Slot);
            packet.Lock();
            return packet;
        }

        internal ItemUseEvidence.Attempt Record(string kind)
        {
            var packet = RequestPacket(kind);
            ItemUseEvidence.Request(Server, packet);
            var attempt = ItemUseEvidence.For(packet);
            Assert.NotNull(attempt);
            Assert.Equal(ItemUseOutcome.Unknown, attempt.Outcome);
            return attempt;
        }

        internal bool Send(string kind, out ItemUseEvidence.Attempt attempt,
            AwaitCallbackPredicate predicate = null, CancellationToken cancellation = default)
        {
            var packet = RequestPacket(kind);
            var callback = new AwaitCallback(predicate ?? (_ => AwaitCallbackResult.ConditionFailed), 0xB04C);
            Set(callback, "ResponseOwner", Server);
            var sent = PacketManager.SendObservedItemUse(packet, Proxy, Server, callback, Player, cancellation);
            attempt = ItemUseEvidence.For(packet);
            return sent;
        }

        internal void Acknowledge(byte slot, bool invokeCallbacks = false)
        {
            var packet = new Packet(0xB04C);
            packet.WriteByte(1);
            packet.WriteByte(slot);
            packet.WriteUShort(1);
            packet.Lock();
            ItemUseEvidence.Response(Server, packet);
            if (invokeCallbacks) InvokeStatic(typeof(PacketManager), "CallCallbackFrom", packet, Server);
        }

        internal void Reject()
        {
            var packet = new Packet(0xB04C);
            packet.WriteByte(2);
            packet.WriteUShort(0x2003);
            packet.Lock();
            ItemUseEvidence.Response(Server, packet);
        }

        internal Packet AttackPacket()
        {
            var packet = new Packet(0x7074);
            packet.WriteByte(1);
            packet.WriteByte(4);
            packet.WriteUInt(952);
            packet.WriteByte(1);
            packet.WriteUInt(70001);
            packet.Lock();
            return packet;
        }

        internal void SendTrainingMovement()
        {
            var packet = new Packet(0x7021);
            packet.WriteByte(1);
            packet.WriteUShort(Player.Position.Region.Id);
            packet.WriteShort(110);
            packet.WriteShort(0);
            packet.WriteShort(100);
            packet.Lock();
            var callback = new AwaitCallback(_ => AwaitCallbackResult.ConditionFailed, 0xB021);
            Set(callback, "TrainingMovementOwner", Server);
            Set(callback, "ResponseOwner", Server);
            Assert.True((bool)InvokeStatic(typeof(PacketManager), "TrySendTrainingMovement", packet, Proxy,
                Server, Player, CancellationToken.None, callback, (System.Action)(() => { })));
        }

        internal void NativeActionResponse(bool active, Server source = null)
        {
            var packet = new Packet(0xB074);
            packet.WriteByte(active ? (byte)1 : (byte)2);
            packet.WriteByte(active ? (byte)1 : (byte)0);
            packet.Lock();
            Set(packet, "ReceivedFrom", source ?? Server);
            var handlerType = typeof(PacketManager).Assembly.GetType(
                "FunSro.Core.Network.Handler.Agent.Action.ActionCommandStateResponse", throwOnError: true);
            var handler = (IPacketHandler)Activator.CreateInstance(handlerType, nonPublic: true);
            handler.Invoke(packet);
        }

        public void Dispose()
        {
            // Never invoke Proxy.Shutdown/Server.Disconnect or Bot.Stop: those production
            // event paths can launch recovery or access persistent profile data.
            try
            {
                var end = typeof(PacketManager).GetMethod("EndConnectionSession", All);
                if (end != null) end.Invoke(null, new object[] { Server });
            }
            finally
            {
                _socket.Dispose();
                _peer.Dispose();
                Run.Dispose();
                _callbacks.Clear();
                foreach (var callback in _oldCallbacks) _callbacks.Add(callback);
                Set(_container, "Bot", _oldTrainingBot);
                Kernel.Proxy = _oldProxy;
                Kernel.Bot = _oldBot;
                Kernel.OfflineMode = _oldOffline;
                Game.ReferenceManager = _oldReferences;
                Game.ClientType = _oldClientType;
                Set(typeof(Game), "Player", _oldPlayer);
                Set(typeof(Game), "Ready", _oldReady);
                ScriptManager.Running = _oldScriptRunning;
            }
        }
    }
}
