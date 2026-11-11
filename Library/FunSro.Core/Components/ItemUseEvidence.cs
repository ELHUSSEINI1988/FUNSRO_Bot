using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using FunSro.Core.Network;
using FunSro.Core.Objects.Cos;

namespace FunSro.Core.Components;

public enum ItemUseOutcome { Unknown, Acknowledged, Rejected, NotSent, PendingOtherUse, CompletedByState, PendingAction }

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
        internal Fellow FellowRecipient;
        internal long FellowHealthIncreaseAtRequest;
        internal bool Uncorrelatable;
        // At most two uninterpreted bytes after failure status; never a full packet/payload.
        public string FailureDetailHex { get; internal set; }
        public long SubmittedTick { get; internal set; }
        public long CompletedTick { get; internal set; }
        public ItemUseOutcome Outcome => (ItemUseOutcome)System.Threading.Volatile.Read(ref _outcome);
        public bool ResponseTimedOut => Outcome == ItemUseOutcome.Unknown
            && System.Environment.TickCount64 - SubmittedTick >= FellowPotionCombatGraceMs;
        private int _outcome;
        internal void Complete(ItemUseOutcome value)
        { CompletedTick = System.Environment.TickCount64; System.Threading.Volatile.Write(ref _outcome, (int)value); }
    }
    private sealed class State
    {
        public readonly List<Attempt> Pending = new();
        public bool Overflowed;
        public int SlotlessResponses;
        public long LastResponseTick;
        public Attempt LastFellowPotion;
    }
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
    public static Attempt Unsent(ItemUseOutcome outcome)
    { var result = new Attempt(); result.Complete(outcome); return result; }
    public static bool HasPending(object owner)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state) return state.Overflowed || state.Pending.Count != 0;
    }

    internal static bool MaySubmitFellowPotion(object owner, Fellow fellow, long now)
    {
        if (owner == null || fellow == null) return false;
        if (!Sessions.TryGetValue(owner, out var state)) return true;
        lock (state)
        {
            if (state.Overflowed || state.Pending.Count != 0) return false;
            var previous = state.LastFellowPotion;
            if (!ReferenceEquals(previous?.FellowRecipient, fellow)) return true;
            if (previous.Outcome is not (ItemUseOutcome.Acknowledged or ItemUseOutcome.Rejected)) return false;
            var wait = previous.Outcome == ItemUseOutcome.Acknowledged ? FellowHealWaitMs : FellowRejectedWaitMs;
            return now - previous.CompletedTick >= wait
                && fellow.NativeHealthIncrease > previous.FellowHealthIncreaseAtRequest;
        }
    }
    // A stale Fellow heal must still fence all item use and transport. It targets
    // the pet and can be isolated from Training's separately tracked skill action.
    public static bool BlocksTrainingSkill(object owner, bool allowStaleFellowPotion)
    {
        if (owner == null || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            if (state.Overflowed) return true;
            if (state.Pending.Count == 0) return false;
            if (!allowStaleFellowPotion || state.Pending.Count != 1 || state.SlotlessResponses != 0) return true;
            var attempt = state.Pending[0];
            return !attempt.IsFellowHealthPotion || attempt.Uncorrelatable
                || !attempt.ResponseTimedOut || Game.Player?.Fellow?.UniqueId != attempt.RecipientUid;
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
        lock (state) return $"count={state.Pending.Count}; overflow={state.Overflowed}; " + string.Join(" | ",
            state.Pending.Select(a => $"slot={a.Slot}; item={a.ItemId}; code={a.ItemCode ?? "unavailable"}; target={a.RecipientUid}; ageMs={System.Environment.TickCount64-a.SubmittedTick}; timedOut={a.ResponseTimedOut}; outcome={a.Outcome}"));
    }
    // Caller must have native transfer + exact one-item consumption evidence.
    // Resolve only this unique use, never another outstanding or ambiguous request.
    public static bool ConfirmTransferredUse(object owner, Attempt attempt)
    {
        if (owner == null || attempt == null || !ReferenceEquals(owner, attempt.Owner)
            || !Sessions.TryGetValue(owner, out var state)) return false;
        lock (state)
        {
            if (attempt.Outcome == ItemUseOutcome.Acknowledged) return true;
            if (state.Overflowed || state.SlotlessResponses != 0 || state.Pending.Count != 1
                || !ReferenceEquals(state.Pending[0], attempt) || attempt.Uncorrelatable) return false;
            attempt.Complete(ItemUseOutcome.CompletedByState);
            state.Pending.Remove(attempt);
            return true;
        }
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
            if (Packets.TryGetValue(packet, out _)) return;
            var attempt = new Attempt { Slot = data[0], Owner = owner, SubmittedTick = System.Environment.TickCount64 };
            var source = ReferenceEquals(owner, Kernel.Proxy?.Server) ? Game.Player?.Inventory?.GetItemAt(attempt.Slot) : null;
            attempt.ItemId = source?.ItemId ?? 0;
            var record = source == null ? null : Game.ReferenceManager?.GetRefItem(source.ItemId);
            attempt.ItemCode = record?.CodeName;
            // Only the native targeted-use shape qualifies, never a generic use
            // of the same slot or a request for another item.
            var targetOffset = Game.ClientType > GameClientType.Vietnam ? 5 : 3;
            attempt.IsFellowHealthPotion = record?.IsFellowHpPotion == true
                && data.Length == targetOffset + sizeof(uint)
                && Game.Player?.Fellow is { } fellow && fellow.UniqueId != 0
                && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(targetOffset)) == fellow.UniqueId;
            if (attempt.IsFellowHealthPotion)
            {
                attempt.RecipientUid = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(targetOffset));
                attempt.FellowRecipient = Game.Player.Fellow;
                attempt.FellowHealthIncreaseAtRequest = attempt.FellowRecipient.NativeHealthIncrease;
                state.LastFellowPotion = attempt;
            }
            if (PetTraces.TryGetValue(packet, out var trace))
            { attempt.PetTrace = trace.Text; Log.Notify($"[PetUse.Trace] request=704C; sourceSlot={attempt.Slot}; tick={attempt.SubmittedTick}; {trace.Text}"); }
            Packets.Add(packet, attempt);
            if (state.Pending.Count >= 64) { state.Overflowed = true; return; }
            state.Pending.Add(attempt);
            Log.Debug($"[ItemUse] submitted704C; slot={attempt.Slot}; item={attempt.ItemId}; target={attempt.RecipientUid}; pending={state.Pending.Count}; tick={attempt.SubmittedTick}");
        }
    }
    public static void Response(object owner, Packet packet)
    {
        if (owner == null || packet.Opcode != 0xB04C || !Sessions.TryGetValue(owner, out var state)) return;
        var data = packet.GetBytes();
        Log.Debug($"[ItemUse] receivedB04C; bytes={data.Length}; status={(data.Length > 0 ? data[0].ToString("X2") : "missing")}; slot={(data.Length > 1 && data[0] == 1 ? data[1].ToString() : "not-present")}");
        if (data.Length == 0) return;
        lock (state)
        {
            if ((data[0] == 1 && data.Length >= 4) || data[0] == 2)
                state.LastResponseTick = System.Environment.TickCount64;
            if (data[0] == 1 && data.Length >= 4)
            {
                var matching = state.Pending.Where(x => x.Slot == data[1]).ToArray();
                if (matching.Length == 1 && !matching[0].Uncorrelatable && state.SlotlessResponses == 0)
                { matching[0].Complete(ItemUseOutcome.Acknowledged); TraceResult(matching[0]); state.Pending.Remove(matching[0]); }
                else if (matching.Length != 0)
                {
                    // One native slot ACK accounts for one response, but does not
                    // identify which overlapping request succeeded. Keep outcomes Unknown.
                    foreach (var attempt in matching) attempt.Uncorrelatable = true;
                    state.Pending.Remove(matching[0]);
                }
            }
            else if (data[0] == 2)
            {
                // Failure has no slot. It is attributable only with one known outstanding use.
                if (state.Pending.Count == 1 && !state.Pending[0].Uncorrelatable && state.SlotlessResponses == 0)
                {
                    state.Pending[0].FailureDetailHex = data.Length > 1
                        ? System.Convert.ToHexString(data, 1, System.Math.Min(2, data.Length - 1)) : null;
                    var attempt = state.Pending[0];
                    attempt.Complete(ItemUseOutcome.Rejected);
                    if (attempt.IsFellowHealthPotion)
                    {
                        attempt.FellowHealthIncreaseAtRequest = attempt.FellowRecipient.NativeHealthIncrease;
                        Log.Debug($"[FellowPotion] Rejected; pet={attempt.RecipientUid}; slot={attempt.Slot}; item={attempt.ItemId}; detail={attempt.FailureDetailHex ?? "unavailable"}.");
                    }
                    TraceResult(attempt);
                    state.Pending.Clear();
                }
                else if (state.Pending.Count > state.SlotlessResponses)
                {
                    foreach (var attempt in state.Pending) attempt.Uncorrelatable = true;
                    state.SlotlessResponses++;
                }
            }
            // Every outstanding native request has a response, although slotless
            // failures may prevent attribution. Release only the global in-flight
            // fence; never turn an ambiguous pet attempt into success or retry it.
            if (state.Pending.Count == state.SlotlessResponses)
            { state.Pending.Clear(); state.SlotlessResponses = 0; }
            // Timeout/unknown packets never silently remove an unresolved request.
        }
    }
}
