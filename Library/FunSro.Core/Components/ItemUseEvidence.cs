using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;

namespace FunSro.Core.Components;

public enum ItemUseOutcome { Unknown, Acknowledged, Rejected, NotSent, PendingOtherUse, CompletedByState, PendingAction, LocalValidationFailed, SafelyIsolated, Cancelled }

public enum ItemActionState { Submitted, AwaitingResponse, Confirmed, Rejected, TimedOutUnresolved, Cancelled, Reconciled }

// Correlation metadata only: no payload logging, retry, packet modification or item execution.
public static class ItemUseEvidence
{
    private const long FellowPotionCombatGraceMs = 10000;
    // B04C has no verified ready-at field. These are conservative wait floors,
    // not protocol cooldown values, and elapsed time alone never rearms a dose.
    private const long FellowHealWaitMs = 5000;
    private const long FellowRejectedWaitMs = 15000;

    public sealed class Attempt
    {
        public byte Slot { get; internal set; }
        public uint ItemId { get; internal set; }
        public uint RecipientUid { get; internal set; }
        public string ItemCode { get; internal set; }
        public object Owner { get; internal set; }
        internal string PetTrace { get; set; }
        internal bool IsFellowHealthPotion;
        internal bool IsFellowCure;
        internal bool IsTargetedFellowConsumable;
        public long RequestId { get; } = System.Threading.Interlocked.Increment(ref NextRequestId);
        public uint CharacterUid { get; internal set; }
        public long SessionGeneration { get; internal set; }
        public string ActionOwner { get; internal set; } = "ItemUse";
        public bool IsPetRecovery { get; internal set; }
        public bool IsPetSummon { get; internal set; }
        public byte PetSlot { get; internal set; }
        public uint PetItemId { get; internal set; }
        public uint PetModelId { get; internal set; }
        public bool ReconciliationRequested { get; internal set; }
        internal InventoryItem PetItem;
        internal InventoryItem.ServerState PetStateAtRequest;
        internal bool HasPetStateAtRequest;
        internal bool IsFellowPet;
        internal long ActionRevisionAtRequest;
        internal bool TimeoutLogged;
        internal bool ResponseDebtLogged;
        internal bool SupersededDebtLogged;
        internal Fellow FellowRecipient;
        internal FunSro.Core.Objects.Player PotionPlayer;
        internal FunSro.Core.Objects.Player SelfCurePlayer;
        internal FunSro.Core.Objects.BadEffect SelfCureEffects;
        internal long FellowHealthIncreaseAtRequest;
        internal long FellowSatietyIncreaseAtRequest;
        internal ushort AmountAtRequest;
        internal bool Uncorrelatable;
        internal InventoryItem SourceItem;
        // Compacted, state-completed Fellow doses retain transport debt, not action ownership.
        internal long TransportCount = 1;
        // At most two uninterpreted bytes after failure status; never a full packet/payload.
        public string FailureDetailHex { get; internal set; }
        public long SubmittedTick { get; internal set; }
        public long CompletedTick { get; internal set; }
        public ItemUseOutcome Outcome => (ItemUseOutcome)System.Threading.Volatile.Read(ref _outcome);
        public bool ResponseTimedOut => Outcome == ItemUseOutcome.Unknown
            && System.Environment.TickCount64 - SubmittedTick >= FellowPotionCombatGraceMs;
        public bool Isolated => System.Threading.Volatile.Read(ref _isolated) != 0;
        public bool IsTerminal => System.Threading.Volatile.Read(ref _completion) == 2;
        public ItemActionState Lifecycle => !IsTerminal && ResponseTimedOut
            ? ItemActionState.TimedOutUnresolved
            : (ItemActionState)System.Threading.Volatile.Read(ref _lifecycle);
        private int _outcome;
        private int _completion;
        private int _isolated;
        private int _lifecycle;
        internal void AwaitResponse() => System.Threading.Volatile.Write(ref _lifecycle, (int)ItemActionState.AwaitingResponse);
        internal bool Complete(ItemUseOutcome value, bool isolate = false)
        {
            if (System.Threading.Interlocked.CompareExchange(ref _completion, 1, 0) != 0) return false;
            CompletedTick = System.Environment.TickCount64;
            var lifecycle = value switch
            {
                ItemUseOutcome.Acknowledged => ItemActionState.Confirmed,
                ItemUseOutcome.CompletedByState or ItemUseOutcome.SafelyIsolated => ItemActionState.Reconciled,
                ItemUseOutcome.Cancelled => ItemActionState.Cancelled,
                _ => ItemActionState.Rejected
            };
            System.Threading.Volatile.Write(ref _lifecycle, (int)lifecycle);
            if (isolate) System.Threading.Volatile.Write(ref _isolated, 1);
            System.Threading.Volatile.Write(ref _outcome, (int)value);
            System.Threading.Volatile.Write(ref _completion, 2);
            return true;
        }
    }
    private sealed class State
    {
        public readonly List<Attempt> Pending = new();
        public readonly Dictionary<(byte Slot, uint ItemId), bool> SuspendedPets = new();
        public long Generation;
        public uint CharacterUid;
        public Player Character;
        public long ActionRevision;
        public long ActionTick;
        public bool ActionActive;
        public bool Ended;
        public bool Overflowed;
        public long SlotlessResponses;
        public readonly Dictionary<byte, long> SlotResponses = new();
        public Fellow ObservedFellow;
        public long ObservedHealthIncrease;
        public long ObservedSatietyIncrease;
        public long LastResponseTick;
        public Attempt LastFellowPotion;
        public Attempt LastFellowSatietyPotion;
        public Attempt LastFellowCure;
    }
    // Immutable decision for this received packet. Never infer callback ownership from
    // an attempt's earlier terminal outcome, or re-run correlation after admission changes.
    internal sealed record ReplyDecision(object Owner, Player Player, long Generation,
        Attempt Attempt, ItemUseOutcome Outcome, InventoryItem Source, uint ItemId, bool ApplyInventory);

    internal static bool MatchesResponse(Packet packet, Attempt attempt)
        => attempt != null && packet.ItemReply is { } reply && ReferenceEquals(reply.Attempt, attempt)
            && reply.Outcome is ItemUseOutcome.Acknowledged or ItemUseOutcome.Rejected
            && ReferenceEquals(reply.Owner, attempt.Owner) && reply.Generation == attempt.SessionGeneration
            && ReferenceEquals(Kernel.Proxy?.Server, reply.Owner) && ReferenceEquals(Game.Player, reply.Player)
            && Generation(reply.Owner) == reply.Generation;

    public static string Describe(Attempt attempt)
        => attempt == null ? "not-submitted" : $"request={attempt.RequestId}; gen={attempt.SessionGeneration}; ownerId={(attempt.Owner == null ? 0 : RuntimeHelpers.GetHashCode(attempt.Owner))}; uid={attempt.CharacterUid}; sourceSlot={attempt.Slot}; item={attempt.ItemId}; code={BoundedCode(attempt.ItemCode)}; outcome={attempt.Outcome}; failureDetailHex={attempt.FailureDetailHex ?? "unavailable"}";

    private static string BoundedCode(string code)
        => string.IsNullOrEmpty(code) ? "unavailable" : code[..Math.Min(code.Length, 96)].Replace('\r', '_').Replace('\n', '_');

    private sealed class PetMetadata { public string Text; }
    private static readonly ConditionalWeakTable<Packet, PetMetadata> PetTraces = new();
    public static void TracePetUse(Packet packet, FunSro.Core.Objects.InventoryItem item)
    {
        if (packet.Opcode != 0x704C || item == null || !item.Record.IsPet) return;
        var snapshot = item.CaptureServerState();
        PetTraces.GetValue(packet, _ => new PetMetadata { Text = $"petSlot={item.Slot}; item={item.ItemId}; model={item.Cos.Id}; level={item.Cos.Level}; state={snapshot.State}; revision={snapshot.Revision}; stateTick={snapshot.Tick}" });
    }
    private static void TraceResult(Attempt attempt)
    {
        if (attempt.PetTrace != null) Log.Notify($"[PetUse.Trace] response=B04C; sourceSlot={attempt.Slot}; outcome={attempt.Outcome}; failureDetailHex={attempt.FailureDetailHex ?? "unavailable"}; requestTick={attempt.SubmittedTick}; responseTick={attempt.CompletedTick}; {attempt.PetTrace}");
    }
    private static readonly ConditionalWeakTable<object, State> Sessions = new();
    private static readonly ConditionalWeakTable<Packet, Attempt> Packets = new();
    private static long NextRequestId;
    private static long NextGeneration;

    // Begin is an authoritative character snapshot, even when the uid is unchanged.
    // The socket's unanswered B04C debt survives; its action ownership does not.
    public static void BeginSession(object owner, Player player)
    {
        if (owner == null || player == null) return;
        lock (Sessions)
        {
            var state = Sessions.GetOrCreateValue(owner);
            lock (state)
            {
                CancelAttempts(state, "CharacterSnapshot");
                state.Generation = System.Threading.Interlocked.Increment(ref NextGeneration);
                state.Character = player;
                state.CharacterUid = player.UniqueId;
                state.ActionRevision = 0;
                state.ActionTick = 0;
                state.ActionActive = false;
                state.Ended = false;
                state.SuspendedPets.Clear();
                state.LastFellowPotion = state.LastFellowSatietyPotion = state.LastFellowCure = null;
            }
        }
    }

    public static void EndSession(object owner)
    {
        if (owner == null) return;
        lock (Sessions)
        {
            if (!Sessions.TryGetValue(owner, out var state)) return;
            lock (state)
            {
                state.Ended = true;
                CancelAttempts(state, "Disconnect");
                state.Pending.Clear();
                state.SuspendedPets.Clear();
                Sessions.Remove(owner);
            }
        }
    }

    public static long Generation(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return 0;
        lock (state) return state.Ended ? 0 : state.Generation;
    }

    private static void CancelAttempts(State state, string evidence)
    {
        foreach (var attempt in state.Pending)
            if (attempt.Complete(ItemUseOutcome.Cancelled, isolate: true)) TraceLifecycle(attempt, evidence);
    }

    private static bool IsPetRequest(Attempt attempt) => attempt.IsPetRecovery || attempt.IsPetSummon;
    private static bool CurrentAttempt(State state, object owner, Player player, Attempt attempt)
        => !state.Ended && player != null && state.CharacterUid != 0
            && ReferenceEquals(owner, attempt.Owner) && attempt.SessionGeneration == state.Generation
            && attempt.CharacterUid == state.CharacterUid && player.UniqueId == state.CharacterUid
            && SameCharacter(state.Character, player);

    // The native sender may already hold the pet item lock before admission and
    // this ledger lock. Never wait on that item here and invert the sender's locks.
    private static bool TryCapturePetState(InventoryItem item, out InventoryItem.ServerState snapshot)
    {
        snapshot = default;
        if (!System.Threading.Monitor.TryEnter(item)) return false;
        try { snapshot = item.CaptureServerState(); return true; }
        finally { System.Threading.Monitor.Exit(item); }
    }

    private static bool OwnsPetRequest(State state, object owner, Player player, Attempt attempt)
    {
        if (!IsPetRequest(attempt) || !CurrentAttempt(state, owner, player, attempt)
            || !ReferenceEquals(state.Character, player) || player.Inventory == null || attempt.PetItem == null) return false;
        var item = player.Inventory.GetItemAt(attempt.PetSlot);
        if (!ReferenceEquals(item, attempt.PetItem) || item.Slot != attempt.PetSlot
            || item.ItemId != attempt.PetItemId || item.Cos.Id != attempt.PetModelId) return false;
        if (!TryCapturePetState(item, out var snapshot)) return false;
        return (!attempt.HasPetStateAtRequest || attempt.PetStateAtRequest.Session == null
                || ReferenceEquals(attempt.PetStateAtRequest.Session, owner))
            && (snapshot.Session == null || ReferenceEquals(snapshot.Session, owner));
    }

    private static void TraceLifecycle(Attempt attempt, string evidence)
        => Log.Notify($"[PetUse.Ledger] request={attempt.RequestId}; gen={attempt.SessionGeneration}; ownerId={(attempt.Owner == null ? 0 : RuntimeHelpers.GetHashCode(attempt.Owner))}; uid={attempt.CharacterUid}; action={attempt.ActionOwner}; sourceSlot={attempt.Slot}; item={attempt.ItemId}; petSlot={attempt.PetSlot}; petItem={attempt.PetItemId}; model={attempt.PetModelId}; petUid={attempt.RecipientUid}; requestTick={attempt.SubmittedTick}; completedTick={attempt.CompletedTick}; state={attempt.Lifecycle}; outcome={attempt.Outcome}; isolated={attempt.Isolated}; evidence={evidence}");

    private static void ObservePetTimeout(State state, object owner, Player player, Attempt attempt)
    {
        if (!IsPetRequest(attempt) || attempt.IsTerminal || !attempt.ResponseTimedOut
            || !ReferenceEquals(state.Character, player) || !CurrentAttempt(state, owner, player, attempt)) return;
        state.SuspendedPets[(attempt.PetSlot, attempt.PetItemId)] = true;
        if (attempt.TimeoutLogged) return;
        attempt.TimeoutLogged = true;
        TraceLifecycle(attempt, "ResponseWaitExpired.Unresolved.PetAutomationSuspended");
    }

    // Only the native B074 handler may supply this evidence, including EXIT when
    // the local InAction flag was already false. A default false flag is no evidence.
    public static void ObservePlayerActionState(object owner, Player player, bool active)
    {
        if (owner == null || player == null || !Sessions.TryGetValue(owner, out var state)) return;
        lock (state)
        {
            if (state.Ended || state.CharacterUid == 0 || player.UniqueId != state.CharacterUid
                || !ReferenceEquals(state.Character, player)) return;
            state.ActionRevision++;
            state.ActionActive = active;
            state.ActionTick = Environment.TickCount64;
        }
    }

    public static void ReconcilePetRequests(object owner, Player player)
    {
        if (owner == null || player == null || !Sessions.TryGetValue(owner, out var state)) return;
        lock (state)
        {
            foreach (var attempt in state.Pending)
            {
                ObservePetTimeout(state, owner, player, attempt);
                if (attempt.Isolated || attempt.IsTerminal || !OwnsPetRequest(state, owner, player, attempt)) continue;
                if (!TryCapturePetState(attempt.PetItem, out var snapshot)
                    || snapshot.Session != null && !ReferenceEquals(snapshot.Session, owner)) continue;
                var newNativeState = attempt.HasPetStateAtRequest && ReferenceEquals(snapshot.Session, owner)
                    && snapshot.Revision > attempt.PetStateAtRequest.Revision && snapshot.Tick >= attempt.SubmittedTick;
                var revived = attempt.IsPetRecovery && attempt.PetStateAtRequest.State == InventoryItemState.Dead
                    && snapshot.State is InventoryItemState.Inactive or InventoryItemState.Active or InventoryItemState.Summoned;
                var summoned = attempt.IsPetSummon && attempt.PetStateAtRequest.State != InventoryItemState.Summoned
                    && snapshot.State == InventoryItemState.Summoned && MatchesOwnedPet(player, attempt);
                var uniquePetUse = state.Pending.Count(a => !a.IsTerminal && IsPetRequest(a)
                    && CurrentAttempt(state, owner, player, a) && ReferenceEquals(a.PetItem, attempt.PetItem)) == 1;
                if (newNativeState && uniquePetUse && (revived || summoned))
                {
                    if (attempt.Complete(ItemUseOutcome.CompletedByState, isolate: true))
                        TraceLifecycle(attempt, revived ? "3040.NewNonDeadState" : "3040.Summoned.OwnedNativePet");
                }
                else if (attempt.ResponseTimedOut && state.ActionRevision > attempt.ActionRevisionAtRequest
                    && state.ActionTick >= attempt.SubmittedTick && !state.ActionActive && !player.InAction)
                {
                    if (attempt.Complete(ItemUseOutcome.SafelyIsolated, isolate: true))
                        TraceLifecycle(attempt, "B074.PostSubmissionExit.SafetyOnly.NotSuccess");
                }
                // Completion isolates action ownership, not transport debt. Only B04C drains it.
            }
        }
    }

    private static bool MatchesOwnedPet(Player player, Attempt attempt)
    {
        FunSro.Core.Objects.Cos.Cos pet = attempt.IsFellowPet ? player.Fellow : player.Growth;
        if (pet == null || pet.UniqueId == 0 || attempt.PetModelId == 0 || pet.Id != attempt.PetModelId) return false;
        // Fellow's native data has no owner field; its assignment to this exact
        // character's member is ownership evidence. Growth has an explicit owner uid.
        var owned = attempt.IsFellowPet
            ? ReferenceEquals(player.Fellow, pet) && (pet.OwnerUniqueId == 0 || pet.OwnerUniqueId == player.UniqueId)
            : ReferenceEquals(player.Growth, pet) && pet.OwnerUniqueId == player.UniqueId;
        if (owned) attempt.RecipientUid = pet.UniqueId;
        return owned;
    }

    public static bool NeedsPetReconciliation(object owner, Player player)
    {
        if (owner == null || player == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            foreach (var attempt in state.Pending)
            {
                ObservePetTimeout(state, owner, player, attempt);
                if (!attempt.Isolated && !attempt.IsTerminal && attempt.ResponseTimedOut
                    && !attempt.ReconciliationRequested && OwnsPetRequest(state, owner, player, attempt)) return true;
            }
            return false;
        }
    }

    public static bool MarkPetReconciliationRequested(object owner, Player player)
    {
        if (owner == null || player == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            foreach (var attempt in state.Pending)
            {
                ObservePetTimeout(state, owner, player, attempt);
                if (attempt.Isolated || attempt.IsTerminal || !attempt.ResponseTimedOut || attempt.ReconciliationRequested
                    || !OwnsPetRequest(state, owner, player, attempt)) continue;
                attempt.ReconciliationRequested = true;
                TraceLifecycle(attempt, "NativeActionCancel.OneShotProbeRequested");
                return true;
            }
            return false;
        }
    }

    public static bool HasUnresolvedPetRequest(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            foreach (var attempt in state.Pending)
            {
                ObservePetTimeout(state, owner, state.Character, attempt);
                if (IsPetRequest(attempt) && !attempt.Isolated && !attempt.IsTerminal
                    && CurrentAttempt(state, owner, state.Character, attempt)) return true;
            }
            return false;
        }
    }

    public static bool PetAutomationSuspended(object owner, byte petSlot, uint petItemId)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            if (state.Ended) return false;
            foreach (var attempt in state.Pending) ObservePetTimeout(state, owner, state.Character, attempt);
            return state.SuspendedPets.ContainsKey((petSlot, petItemId));
        }
    }

    public static Attempt Unsent(ItemUseOutcome outcome)
    { var result = new Attempt(); result.Complete(outcome); return result; }
    public static bool HasPending(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            if (state.Overflowed) return true;
            foreach (var attempt in state.Pending)
                if (!IsSupersededTerminalDebt(state, attempt)) return true;
            return false;
        }
    }

    // A request cancelled by an authoritative character snapshot keeps its ledger row for
    // late-reply visibility, but reply correlation is generation-scoped (MatchesResponse,
    // CurrentAttempt and ConfirmTransferredUse all require the current generation), so a
    // superseded row can never be reconciled on this connection. Retaining it as active
    // debt fences native item admission and the town/travel gates for the rest of the
    // session: the live maintenance-7 acceptance stalled with "Return waiting for a native
    // item response" against a row cancelled 6 s after submission and still reported 166 s
    // later. Non-pet requests therefore become non-blocking history once superseded. Pet
    // revive/summon and targeted Fellow doses keep their fence: their outcome has no other
    // independent evidence.
    private static bool IsSupersededTerminalDebt(State state, Attempt attempt)
        => attempt.IsTerminal && attempt.Isolated
            && attempt.Outcome == ItemUseOutcome.Cancelled
            && attempt.SessionGeneration != state.Generation
            && !attempt.IsPetRecovery && !attempt.IsPetSummon
            && !attempt.IsTargetedFellowConsumable;

    // The single-in-flight rule still guards fresh requests and every ambiguous answer.
    // Old targeted Fellow doses retain their existing independent-action allowance.
    // Pet revival/summon response debt still fences every later native item send,
    // even after authoritative evidence safely isolates its Training ownership.
    public static bool HasBlockingUse(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        var player = Game.Player;
        lock (state)
        {
            if (state.Overflowed || state.SlotlessResponses != 0 || state.SlotResponses.Count != 0) return true;
            foreach (var attempt in state.Pending)
            {
                if (IsReleasedFellowDose(state, attempt, player)) continue;
                if (!attempt.Isolated && IsStaleFellowDose(attempt, player)) continue;
                if (!attempt.Isolated && attempt.ResponseTimedOut && !attempt.IsTargetedFellowConsumable
                    && !attempt.IsPetRecovery && !attempt.IsPetSummon) continue;
                if (IsSupersededTerminalDebt(state, attempt))
                {
                    if (!attempt.SupersededDebtLogged)
                    {
                        attempt.SupersededDebtLogged = true;
                        Log.Warn("[ItemUse] Superseded session debt no longer blocks admission; correlation is"
                            + " impossible across a generation change. No resend was issued. " + Describe(attempt));
                    }
                    continue;
                }
                return true;
            }
            return false;
        }
    }

    // CharacterDataEndResponse rebuilds the Player instance on every 0x3013, so a
    // reference comparison alone would detach the evidence from its own character.
    // The unique id is stable for the same connection and same character.
    private static bool SameCharacter(FunSro.Core.Objects.Player left, FunSro.Core.Objects.Player right)
        => left != null && right != null
            && (ReferenceEquals(left, right) || left.UniqueId != 0 && left.UniqueId == right.UniqueId);

    // The pet can be rebuilt together with its owner; the unique id still identifies it.
    private static bool SameFellow(Fellow left, Fellow right)
        => left != null && right != null
            && (ReferenceEquals(left, right) || left.UniqueId != 0 && left.UniqueId == right.UniqueId);

    // A targeted Fellow consumable that never answered is stale only once the
    // response wait has expired. Until then it still fences everything.
    private static bool IsStaleFellowDose(Attempt attempt, FunSro.Core.Objects.Player player)
        => attempt.IsTargetedFellowConsumable && attempt.ResponseTimedOut
            && SameCharacter(player, attempt.PotionPlayer);

    private static bool IsReleasedFellowDose(State state, Attempt attempt, Player player)
        => attempt.IsTargetedFellowConsumable && attempt.Outcome == ItemUseOutcome.CompletedByState
            && attempt.SessionGeneration == state.Generation && !state.Ended
            && ReferenceEquals(state.Character, player) && !attempt.Uncorrelatable;

    // A positive B04C identifies the source slot. Keep old doses in the ledger
    // for late replies, and allow recovery only when that slot cannot collide.
    // A slotless failure remains ambiguous and cannot authorize a retry.
    public static bool BlocksPetRecovery(object owner, FunSro.Core.Objects.Player player, byte sourceSlot)
    {
        if (owner == null || player == null) return true;
        if (!Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
            return state.Overflowed || state.SlotlessResponses != 0 || state.SlotResponses.Count != 0
                || state.Pending.Any(attempt => attempt.Slot == sourceSlot
                    || !IsReleasedFellowDose(state, attempt, player) && (attempt.Isolated || !attempt.IsTargetedFellowConsumable
                        || !attempt.ResponseTimedOut || attempt.Uncorrelatable
                        || !SameCharacter(attempt.PotionPlayer, player)));
    }

    // Movement and a targeted pet action are independent actions. Only a request that
    // belongs to the player (or an ambiguous answer) keeps the movement fence.
    public static bool BlocksTrainingMovement(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
            return state.Overflowed || state.SlotlessResponses != 0 && state.Pending.Any(a => !a.Isolated)
                || state.Pending.Any(a => !a.Isolated && !a.IsTargetedFellowConsumable && !IsInactiveSelfCure(a));
    }

    // A native status ending is evidence that the condition no longer inhibits
    // training. It does not prove that the pill was consumed.
    private static bool IsInactiveSelfCure(Attempt attempt)
        => attempt.SelfCurePlayer != null && !attempt.Uncorrelatable && attempt.ResponseTimedOut
            && Game.Player is { } player && SameCharacter(player, attempt.SelfCurePlayer)
            && (player.BadEffect & attempt.SelfCureEffects) == 0;

    // Native pet state is the only success evidence for a targeted consumable here.
    // It settles that unique dose; it is never reported as a packet acknowledgement.
    public static void ObserveFellowState(Fellow fellow, bool health)
    {
        if (fellow == null) return;
        var owner = Kernel.Proxy?.Server;
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return;
        lock (state)
        {
            if (!ReferenceEquals(Game.Player?.Fellow, fellow)) return;
            if (!ReferenceEquals(state.ObservedFellow, fellow))
            {
                state.ObservedFellow = fellow;
                state.ObservedHealthIncrease = state.ObservedSatietyIncrease = 0;
            }
            var increase = health ? fellow.NativeHealthIncrease : fellow.NativeSatietyIncrease;
            if (increase <= (health ? state.ObservedHealthIncrease : state.ObservedSatietyIncrease)) return;
            if (health) state.ObservedHealthIncrease = increase; else state.ObservedSatietyIncrease = increase;
            var candidates = state.Pending.Where(a => !a.IsTerminal && CurrentAttempt(state, owner, Game.Player, a)
                && a.IsTargetedFellowConsumable && SameFellow(a.FellowRecipient, fellow)
                && !a.IsFellowCure && health == a.IsFellowHealthPotion
                && increase > (health ? a.FellowHealthIncreaseAtRequest : a.FellowSatietyIncreaseAtRequest)).ToArray();
            // An ambiguous dose still competes for the same native increase. Never
            // assign one increase to multiple doses, even across repeated observations.
            if (candidates.Length != 1 || candidates[0].Uncorrelatable) return;
            var attempt = candidates[0];
            attempt.Complete(ItemUseOutcome.CompletedByState, isolate: true);
            // Targeted native healing may never emit B04C. Compact terminal history
            // by slot/generation so normal state-confirmed healing does not fill the
            // bounded active ledger, while every possible late failure still counts.
            var history = state.Pending.FirstOrDefault(a => !ReferenceEquals(a, attempt)
                && a.SessionGeneration == attempt.SessionGeneration && a.Slot == attempt.Slot
                && a.IsTargetedFellowConsumable && a.Outcome == ItemUseOutcome.CompletedByState);
            if (history != null)
            {
                history.TransportCount += attempt.TransportCount;
                state.Pending.Remove(attempt);
            }
            Log.Debug($"[FellowPotion] Native state confirmed unique dose; {Describe(attempt)}; health={health}.");
        }
    }

    internal static bool MaySubmitFellowPotion(object owner, Fellow fellow, byte slot, uint itemId, ushort amount, long now)
        => MaySubmitFellowDose(owner, fellow, slot, itemId, amount, now, health: true);

    internal static bool MaySubmitFellowSatietyPotion(object owner, Fellow fellow, byte slot, uint itemId, ushort amount, long now)
        => MaySubmitFellowDose(owner, fellow, slot, itemId, amount, now, health: false);

    internal static bool MaySubmitFellowCure(object owner)
    {
        if (owner == null) return false;
        if (!Sessions.TryGetValue(owner, out var state)) return true;
        lock (state)
        {
            var previous = state.LastFellowCure;
            return !state.Overflowed && state.SlotlessResponses == 0 && state.SlotResponses.Count == 0
                && state.Pending.All(attempt => IsReleasedFellowDose(state, attempt, Game.Player))
                && (previous == null || (previous.Outcome != ItemUseOutcome.Unknown
                    && Environment.TickCount64 - previous.CompletedTick >= FellowRejectedWaitMs));
        }
    }

    internal static bool HasPendingFellowCureInSlot(object owner, byte slot)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state) return state.Pending.Any(attempt => attempt.IsFellowCure && attempt.Slot == slot);
    }

    private static bool MaySubmitFellowDose(object owner, Fellow fellow, byte slot, uint itemId, ushort amount,
        long now, bool health)
    {
        if (owner == null || fellow == null) return false;
        if (!Sessions.TryGetValue(owner, out var state)) return true;
        lock (state)
        {
            if (state.Overflowed || state.SlotlessResponses != 0 || state.SlotResponses.Count != 0) return false;
            foreach (var pending in state.Pending)
            {
                if (pending.Uncorrelatable) return false;
                if (IsReleasedFellowDose(state, pending, Game.Player)) continue;
                if (pending.IsTargetedFellowConsumable && !pending.IsFellowCure && pending.ResponseTimedOut) continue;
                return false;
            }

            var nativeIncrease = health ? fellow.NativeHealthIncrease : fellow.NativeSatietyIncrease;
            var previous = health ? state.LastFellowPotion : state.LastFellowSatietyPotion;
            if (!ReferenceEquals(previous?.FellowRecipient, fellow)) return true;
            var increaseAtRequest = health ? previous.FellowHealthIncreaseAtRequest : previous.FellowSatietyIncreaseAtRequest;
            if (previous.Outcome is ItemUseOutcome.Acknowledged or ItemUseOutcome.CompletedByState)
                return now - previous.CompletedTick >= FellowHealWaitMs && nativeIncrease > increaseAtRequest;
            if (previous.Outcome == ItemUseOutcome.Rejected)
                return now - previous.CompletedTick >= FellowRejectedWaitMs && nativeIncrease > increaseAtRequest;
            // No response and no native evidence: a consumed dose lowers the stack, so
            // resubmitting is permitted only while the original amount is unchanged.
            return now - previous.SubmittedTick >= FellowRejectedWaitMs
                && (previous.Slot != slot || previous.ItemId != itemId || amount >= previous.AmountAtRequest);
        }
    }
    // Retain the item evidence for transport while letting stale targeted Fellow
    // doses coexist with Training's separately tracked skill action. Pet revive and
    // summon requests release Training ownership only after authoritative reconciliation.
    // Admission, area, teleport, native InAction and movement checks stay independent
    // in PacketManager; unsafe, fresh and non-pet requests still fence here.
    public static bool BlocksTrainingSkill(object owner, bool allowStaleFellowPotion)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            if (state.Overflowed) return true;
            if (!state.Pending.Any(attempt => !attempt.Isolated)) return false;
            if (!allowStaleFellowPotion) return true;
            var player = Game.Player;
            return state.Pending.Any(attempt => !attempt.Isolated && !IsStaleFellowDose(attempt, player)
                && !IsInactiveSelfCure(attempt));
        }
    }
    public static long LastResponseTick(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return 0;
        lock (state) return state.LastResponseTick;
    }
    public static string DescribePending(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return "none";
        lock (state) return $"count={state.Pending.Count}; overflow={state.Overflowed}; slotless={state.SlotlessResponses}; slotResponses={state.SlotResponses.Count}; "
            + string.Join(" | ", state.Pending.Select(a =>
            {
                var character = a.PotionPlayer ?? a.SelfCurePlayer;
                return $"slot={a.Slot}; item={a.ItemId}; code={a.ItemCode ?? "unavailable"}; target={a.RecipientUid}"
                    + $"; fellow={a.FellowRecipient?.UniqueId}; player={character?.UniqueId}"
                    + $"; playerSame={SameCharacter(Game.Player, character)}; fellowDose={a.IsTargetedFellowConsumable}" 
                    + $"; request={a.RequestId}; gen={a.SessionGeneration}; uid={a.CharacterUid}; action={a.ActionOwner}"
                    + $"; petRecovery={a.IsPetRecovery}; petSummon={a.IsPetSummon}; petSlot={a.PetSlot}; petItem={a.PetItemId}; model={a.PetModelId}"
                    + $"; state={a.Lifecycle}; isolated={a.Isolated}; reconciliationRequested={a.ReconciliationRequested}"
                    + $"; cure={a.IsFellowCure}; uncorrelatable={a.Uncorrelatable}; requestTick={a.SubmittedTick}"
                    + $"; ageMs={System.Environment.TickCount64-a.SubmittedTick}; timedOut={a.ResponseTimedOut}; outcome={a.Outcome}";
            }));
    }
    // Caller must have native transfer + exact one-item consumption evidence.
    // Resolve only this unique use, never another outstanding or ambiguous request.
    public static bool ConfirmTransferredUse(object owner, Attempt attempt)
    {
        if (owner == null || attempt == null || !ReferenceEquals(owner, attempt.Owner)
            || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            if (attempt.SessionGeneration != state.Generation || state.Ended) return false;
            if (attempt.Outcome == ItemUseOutcome.Acknowledged) return true;
            if (attempt.IsTerminal || state.Overflowed || state.SlotlessResponses != 0 || state.Pending.Count != 1
                || !ReferenceEquals(state.Pending[0], attempt) || attempt.Uncorrelatable) return false;
            // Transfer evidence releases action ownership, not unanswered B04C debt.
            attempt.Complete(ItemUseOutcome.CompletedByState, isolate: true);
            return true;
        }
    }
    private static void CapturePetIdentity(Attempt attempt, InventoryItem item, bool fellow, bool summon)
    {
        attempt.IsPetSummon = summon;
        attempt.IsPetRecovery = !summon;
        attempt.ActionOwner = summon ? "PetSummon" : "PetRevive";
        attempt.PetSlot = item.Slot;
        attempt.PetItemId = item.ItemId;
        attempt.PetModelId = item.Cos.Id;
        attempt.PetItem = item;
        attempt.HasPetStateAtRequest = TryCapturePetState(item, out var snapshot);
        attempt.PetStateAtRequest = snapshot;
        attempt.IsFellowPet = fellow;
    }

    internal sealed record SourceSelection(InventoryItem Item, uint ItemId, byte Slot, ushort Amount,
        Player Player, object Owner, long Generation);

    internal static void SelectSource(Packet packet, InventoryItem item)
    {
        var owner = Kernel.Proxy?.Server;
        packet.ItemSource = new SourceSelection(item, item.ItemId, item.Slot, item.Amount,
            Game.Player, owner, Generation(owner));
    }

    internal static bool ValidSource(object owner, Packet packet, Player player)
    {
        var data = packet.GetBytes();
        var tidLength = Game.ClientType > GameClientType.Vietnam ? 5 : 3;
        if (data.Length < tidLength || player?.Inventory == null) return false;
        var source = player.Inventory.GetItemAt(data[0]);
        var record = source == null ? null : Game.ReferenceManager?.GetRefItem(source.ItemId);
        if (record == null || source.Slot != data[0] || source.Amount == 0
            || (tidLength == 5 ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(1)) != record.Tid
                : System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1)) != unchecked((ushort)record.Tid))) return false;
        if (Sessions.TryGetValue(owner, out var state))
            lock (state)
                if (state.Ended || state.Generation != 0 && !ReferenceEquals(state.Character, player)) return false;
        return packet.ItemSource is not { } selection || ReferenceEquals(selection.Item, source)
            && selection.ItemId == source.ItemId && selection.Slot == source.Slot && selection.Amount == source.Amount
            && ReferenceEquals(selection.Player, player) && ReferenceEquals(selection.Owner, owner)
            && selection.Generation == Generation(owner);
    }

    public static Attempt For(Packet packet) => Packets.TryGetValue(packet, out var value) ? value : null;
    public static void Request(object owner, Packet packet)
    {
        if (owner == null || packet.Opcode != 0x704C) return;
        var data = packet.GetBytes();
        if (data.Length == 0) return;
        var state = Sessions.GetOrCreateValue(owner);
        lock (state)
        {
            if (state.Ended || Packets.TryGetValue(packet, out _)) return;
            var isRealConnection = ReferenceEquals(owner, Kernel.Proxy?.Server);
            var requestPlayer = isRealConnection ? Game.Player : state.Character;
            var validSource = !isRealConnection || packet.IsClientItemUse || ValidSource(owner, packet, requestPlayer);
            if (state.Generation == 0)
            {
                state.Generation = System.Threading.Interlocked.Increment(ref NextGeneration);
                state.Character = requestPlayer;
                state.CharacterUid = requestPlayer?.UniqueId ?? 0;
            }
            var attempt = new Attempt
            {
                Slot = data[0], Owner = owner, SubmittedTick = System.Environment.TickCount64,
                CharacterUid = state.CharacterUid, SessionGeneration = state.Generation,
                ActionRevisionAtRequest = state.ActionRevision, PotionPlayer = requestPlayer
            };
            var source = requestPlayer?.Inventory?.GetItemAt(attempt.Slot);
            var targetOffset = Game.ClientType > GameClientType.Vietnam ? 5 : 3;
            uint targetUid = 0;
            if (data.Length >= targetOffset + sizeof(uint))
                targetUid = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(targetOffset));
            attempt.SourceItem = source;
            attempt.ItemId = source?.ItemId ?? 0;
            if (!validSource)
            {
                attempt.Complete(ItemUseOutcome.LocalValidationFailed);
                Packets.Add(packet, attempt);
                Log.Warn($"[ItemUse] Local source identity/amount/session/TID validation failed; {Describe(attempt)}");
                return;
            }
            var record = source == null ? null : Game.ReferenceManager?.GetRefItem(source.ItemId);
            attempt.ItemCode = record?.CodeName;
            // Only the native targeted-use shape qualifies, never a generic use
            // of the same slot or a request for another item.
            if (record?.IsAbnormalPotion == true && data.Length == targetOffset && Game.Player is { } player)
            {
                var effects = player.BadEffect & (FunSro.Core.Objects.BadEffectAll.UniversallPillEffects
                    | FunSro.Core.Objects.BadEffectAll.PurificationPillEffects);
                if (effects != FunSro.Core.Objects.BadEffect.None)
                {
                    attempt.SelfCurePlayer = player;
                    attempt.SelfCureEffects = effects;
                    attempt.RecipientUid = player.UniqueId;
                }
            }
            attempt.IsTargetedFellowConsumable = (record?.IsFellowHpPotion == true || record?.IsPet2SatietyPotion == true
                || record?.IsCosCurePotion == true)
                && data.Length == targetOffset + sizeof(uint)
                && Game.Player?.Fellow is { } fellow && fellow.UniqueId != 0
                && targetUid == fellow.UniqueId;
            attempt.IsFellowHealthPotion = attempt.IsTargetedFellowConsumable && record.IsFellowHpPotion;
            attempt.IsFellowCure = attempt.IsTargetedFellowConsumable && record.IsCosCurePotion;
            // Native pet use is modern slot + int Tid (5 bytes), or legacy slot
            // + ushort Tid (3 bytes). Revival adds exactly one destination pet slot;
            // summon does not. A summon is not a revival or a targeted Fellow dose.
            var nativeTidMatches = record != null && data.Length >= targetOffset
                && (targetOffset == 5
                    ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(1)) == record.Tid
                    : System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1)) == unchecked((ushort)record.Tid));
            if (!attempt.IsTargetedFellowConsumable && nativeTidMatches
                && ReferenceEquals(state.Character, requestPlayer) && CurrentAttempt(state, owner, requestPlayer, attempt))
            {
                if (record.IsCosRevivalPotion && data.Length == targetOffset + 1)
                {
                    var petItem = requestPlayer.Inventory.GetItemAt(data[targetOffset]);
                    var petRecord = petItem == null ? null : Game.ReferenceManager?.GetRefItem(petItem.ItemId);
                    if (petRecord?.IsPet == true) CapturePetIdentity(attempt, petItem, petRecord.IsFellowPet, summon: false);
                }
                else if ((record.IsFellowPet || record.IsGrowthPet) && data.Length == targetOffset
                    && source.State != InventoryItemState.Summoned)
                    CapturePetIdentity(attempt, source, record.IsFellowPet, summon: true);
            }
            if (attempt.IsTargetedFellowConsumable)
            {
                attempt.RecipientUid = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(targetOffset));
                attempt.FellowRecipient = Game.Player.Fellow;
                attempt.PotionPlayer = Game.Player;
                attempt.AmountAtRequest = source?.Amount ?? 0;
                attempt.FellowHealthIncreaseAtRequest = attempt.FellowRecipient.NativeHealthIncrease;
                attempt.FellowSatietyIncreaseAtRequest = attempt.FellowRecipient.NativeSatietyIncrease;
                if (attempt.IsFellowCure)
                    state.LastFellowCure = attempt;
                else if (attempt.IsFellowHealthPotion)
                    state.LastFellowPotion = attempt;
                else
                    state.LastFellowSatietyPotion = attempt;
            }
            if (PetTraces.TryGetValue(packet, out var trace))
            { attempt.PetTrace = trace.Text; Log.Notify($"[PetUse.Trace] request=704C; sourceSlot={attempt.Slot}; tick={attempt.SubmittedTick}; {trace.Text}"); }
            Packets.Add(packet, attempt);
            if (state.Pending.Count >= 64) { state.Overflowed = true; return; }
            state.Pending.Add(attempt);
            attempt.AwaitResponse();
            if (IsPetRequest(attempt)) TraceLifecycle(attempt, attempt.HasPetStateAtRequest
                ? "704C.NativePetRequest" : "704C.NativePetRequest.StateSnapshotContended.NoSuccessInference");
            Log.Debug($"[ItemUse] submitted704C; slot={attempt.Slot}; item={attempt.ItemId}; target={attempt.RecipientUid}; pending={state.Pending.Count}; tick={attempt.SubmittedTick}");
        }
    }
    private static void TraceResponseDebt(Attempt attempt)
    {
        if (!attempt.IsTerminal || attempt.ResponseDebtLogged) return;
        attempt.ResponseDebtLogged = true;
        TraceLifecycle(attempt, "B04C.ResponseDebtDrained.TerminalUnchanged");
    }

    public static void Response(object owner, Packet packet)
    {
        if (owner == null || packet.Opcode != 0xB04C || packet.ItemReply != null
            || packet.ReceivedFrom != null && !ReferenceEquals(owner, packet.ReceivedFrom)) return;
        var data = packet.GetBytes();
        var acknowledged = data.Length >= 4 && data[0] == 1;
        var player = Game.Player;
        var source = acknowledged ? player?.Inventory?.GetItemAt(data[1]) : null;
        if (!Sessions.TryGetValue(owner, out var state))
        {
            // Legitimate current manual use can arrive without a bot ledger entry.
            packet.ItemReply = new ReplyDecision(owner, player, 0, null, ItemUseOutcome.Unknown,
                source, source?.ItemId ?? 0, acknowledged && ReferenceEquals(owner, Kernel.Proxy?.Server));
            return;
        }
        lock (state)
        {
            if (packet.ItemReply != null) return;
            var decision = new ReplyDecision(owner, player, state.Generation, null, ItemUseOutcome.Unknown,
                source, source?.ItemId ?? 0, false);
            packet.ItemReply = decision;
            if (state.Ended || data.Length == 0) return;
            foreach (var attempt in state.Pending) ObservePetTimeout(state, owner, state.Character, attempt);
            if (acknowledged || data[0] == 2) state.LastResponseTick = Environment.TickCount64;
            // An overflow means not all transport candidates are known. Do not invent ownership.
            if (state.Overflowed) return;
            if (acknowledged)
            {
                var matching = state.Pending.Where(x => x.Slot == data[1]).ToArray();
                decision = decision with { ApplyInventory = source != null && ReferenceEquals(state.Character, player)
                    && matching.All(a => CurrentAttempt(state, owner, player, a)
                        && ReferenceEquals(a.SourceItem, source) && a.ItemId == source.ItemId) };
                // A prior slotless failure does not erase a later unique source-slot ACK.
                // Same-slot candidates stay together until their response count drains.
                if (matching.Length == 1 && matching[0].TransportCount == 1 && !state.SlotResponses.ContainsKey(data[1]))
                {
                    var attempt = matching[0];
                    if (attempt.Complete(ItemUseOutcome.Acknowledged))
                    {
                        decision = decision with { Attempt = attempt, Outcome = ItemUseOutcome.Acknowledged };
                        TraceResult(attempt);
                        if (IsPetRequest(attempt)) TraceLifecycle(attempt, "B04C.UniqueSlotAcknowledgement");
                    }
                    else TraceResponseDebt(attempt);
                    state.Pending.Remove(attempt);
                }
                else if (matching.Length != 0)
                {
                    foreach (var attempt in matching)
                        if (!attempt.IsTerminal) attempt.Uncorrelatable = true;
                    state.SlotResponses.TryGetValue(data[1], out var count);
                    state.SlotResponses[data[1]] = ++count;
                    if (count == matching.Sum(a => a.TransportCount))
                    {
                        foreach (var attempt in matching)
                        {
                            TraceResponseDebt(attempt);
                            state.Pending.Remove(attempt);
                        }
                        state.SlotResponses.Remove(data[1]);
                    }
                }
            }
            else if (data[0] == 2)
            {
                if (state.Pending.Count == 1 && state.Pending[0].TransportCount == 1
                    && !state.Pending[0].Uncorrelatable && state.SlotlessResponses == 0 && state.SlotResponses.Count == 0)
                {
                    var attempt = state.Pending[0];
                    if (!attempt.IsTerminal)
                        attempt.FailureDetailHex = data.Length > 1 ? Convert.ToHexString(data, 1, Math.Min(2, data.Length - 1)) : null;
                    if (attempt.Complete(ItemUseOutcome.Rejected))
                    {
                        decision = decision with { Attempt = attempt, Outcome = ItemUseOutcome.Rejected };
                        if (attempt.IsTargetedFellowConsumable)
                        {
                            attempt.FellowHealthIncreaseAtRequest = attempt.FellowRecipient.NativeHealthIncrease;
                            attempt.FellowSatietyIncreaseAtRequest = attempt.FellowRecipient.NativeSatietyIncrease;
                        }
                        if (IsPetRequest(attempt) && CurrentAttempt(state, owner, state.Character, attempt))
                        {
                            state.SuspendedPets[(attempt.PetSlot, attempt.PetItemId)] = true;
                            TraceLifecycle(attempt, "B04C.UniqueRejection.PetAutomationSuspended");
                        }
                        TraceResult(attempt);
                    }
                    else TraceResponseDebt(attempt);
                    state.Pending.Clear();
                }
                else if (state.Pending.Sum(a => a.TransportCount) > state.SlotlessResponses + state.SlotResponses.Values.Sum())
                {
                    foreach (var attempt in state.Pending)
                        if (!attempt.IsTerminal) attempt.Uncorrelatable = true;
                    state.SlotlessResponses++;
                }
            }
            packet.ItemReply = decision;
            if (decision.Attempt != null) Log.Debug($"[ItemUse] receivedB04C; {Describe(decision.Attempt)}");
            // Count responses without choosing an arbitrary member of an ambiguous group.
            if (state.Pending.Sum(a => a.TransportCount) == state.SlotlessResponses + state.SlotResponses.Values.Sum())
            {
                foreach (var attempt in state.Pending) TraceResponseDebt(attempt);
                state.Pending.Clear(); state.SlotlessResponses = 0; state.SlotResponses.Clear();
            }
        }
    }
}
