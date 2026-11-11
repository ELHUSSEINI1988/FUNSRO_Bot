using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FunSro.Core.Components;
using FunSro.Core.Network;

namespace FunSro.Core.Objects;

/// <summary>
///     The Character's Invetory with EquippedPart and NormalPart.
/// </summary>
public class CharacterInventory : InventoryItemCollection
{
    /// <summary>
    ///     Minimum slot of NormalPart.
    /// </summary>
    public static byte NORMAL_PART_MIN_SLOT
    {
        get
        {
            return (
                Game.ClientType == GameClientType.Global
                || Game.ClientType == GameClientType.Korean
                || Game.ClientType == GameClientType.VTC_Game
                || Game.ClientType == GameClientType.RuSro
                || Game.ClientType == GameClientType.Turkey
                || Game.ClientType == GameClientType.Taiwan
                || Game.ClientType == GameClientType.Japanese
            )
                ? (byte)17 //4 slots for relics
                : (byte)13;
        }
    }

    /// <summary>
    ///     The constructor.
    /// </summary>
    /// <param name="size">The size.</param>
    public CharacterInventory(Packet packet)
        : base(packet) { }

    /// <summary>
    ///     Gets the size of NormalPart.
    /// </summary>
    public byte NormalPartSize => (byte)(Capacity - NORMAL_PART_MIN_SLOT);

    /// <summary>
    ///     Gets a value indicating whether the NormalPart is full.
    /// </summary>
    /// <value>
    ///     <c>true</c> if the NormalPart is full; otherwise, <c>false</c>.
    /// </value>
    public override bool Full => GetNormalPartItems().Count >= NormalPartSize;

    /// <summary>
    ///     Gets a value indicating whether this instance is sorting.
    /// </summary>
    /// <value>
    ///     <c>true</c> if this instance is sorting; otherwise, <c>false</c>.
    /// </value>
    private int _sortRunning;
    public bool IsSorting => Volatile.Read(ref _sortRunning) != 0;

    /// <summary>
    ///     Gets the number of free slots in NormalPart inventory.
    /// </summary>
    public new byte FreeSlots => (byte)(NormalPartSize - GetNormalPartItems().Count);

    /// <summary>
    ///     Gets the first free slot number inside NormalPart.
    /// </summary>
    /// <returns>if found: the first free slot number; otherwise: 0</returns>
    public override byte GetFreeSlot()
    {
        for (var slot = NORMAL_PART_MIN_SLOT; slot < Capacity; slot++)
            if (GetItemAt(slot) == null)
                return slot;

        return 0;
    }

    /// <summary>
    ///     Gets items of EquippedPart, ordered by slot.
    /// </summary>
    /// <returns>If found: list of item(s), ordered by slot; otherwise empty list</returns>
    public ICollection<InventoryItem> GetEquippedPartItems()
    {
        return GetItems(item => item.Slot < NORMAL_PART_MIN_SLOT);
    }

    /// <summary>
    ///     Gets items of NormalPart, ordered by slot.
    /// </summary>
    /// <returns>If found: list of item(s), ordered by slot; otherwise empty list</returns>
    public ICollection<InventoryItem> GetNormalPartItems()
    {
        return GetItems(item => item.Slot >= NORMAL_PART_MIN_SLOT);
    }

    /// <summary>
    ///     Gets items of NormalPart, ordered by slot.
    /// </summary>
    /// <returns>If found: list of item(s), ordered by slot; otherwise empty list</returns>
    public ICollection<InventoryItem> GetNormalPartItems(Predicate<InventoryItem> predicate)
    {
        return GetItems(item => item.Slot >= NORMAL_PART_MIN_SLOT && predicate(item));
    }

    /// <summary>
    ///     Gets items of NormalPart by ItemId, ordered by slot.
    /// </summary>
    /// <param name="itemId">The identifier of item.</param>
    /// <returns>If found: list of item(s), ordered by slot; otherwise empty list</returns>
    public ICollection<InventoryItem> GetNormalPartItems(uint itemId)
    {
        return GetItems(item => item.Slot >= NORMAL_PART_MIN_SLOT && item.ItemId == itemId);
    }

    /// <summary>
    ///     Moves the item inside Character's Inventory.
    /// </summary>
    /// <param name="sourceSlot">The source slot.</param>
    /// <param name="destinationSlot">The destination slot.</param>
    /// <param name="amount">The amount.</param>
    /// <returns><c>true</c> if successfully moved; otherwise, <c>false</c>.</returns>
    public bool MoveItem(byte sourceSlot, byte destinationSlot, ushort amount = 0)
        => MoveItem(sourceSlot, destinationSlot, amount, 500);

    internal bool MoveItem(byte sourceSlot, byte destinationSlot, ushort amount, int timeoutMilliseconds)
    {
        var itemAtSource = GetItemAt(sourceSlot);
        if (itemAtSource == null)
            return false;

        if (amount == 0)
            amount = itemAtSource.Amount;

        var packet = new Packet(0x7034);
        packet.WriteByte(0); //kinda flag
        packet.WriteByte(sourceSlot);
        packet.WriteByte(destinationSlot);
        packet.WriteUShort(amount);

        var asyncResult = new AwaitCallback(
            response =>
            {
                var result = response.ReadByte();
                if (result == 0x01)
                {
                    var operation = response.ReadByte();
                    if (operation != 0)
                        return AwaitCallbackResult.ConditionFailed;

                    var source = response.ReadByte();
                    var destination = response.ReadByte();
                    if (source == sourceSlot && destination == destinationSlot)
                        return AwaitCallbackResult.Success;
                    return AwaitCallbackResult.ConditionFailed;
                }

                return AwaitCallbackResult.Fail;
            },
            0xB034
        );

        PacketManager.SendPacket(packet, PacketDestination.Server, asyncResult);
        asyncResult.AwaitResponse(timeoutMilliseconds);

        if (timeoutMilliseconds == 5000 && asyncResult.HasTimedOut)
            Log.Warn($"[Inventory.Sort] ServerConfirmationTimeout; source={sourceSlot}; destination={destinationSlot}; no automatic retry.");

        return asyncResult.IsCompleted;
    }

    public void Sort()
    {
        if (Interlocked.CompareExchange(ref _sortRunning, 1, 0) != 0)
        {
            Log.Notify("[Inventory.Sort] InProgress; duplicate request ignored; no moves sent by this request.");
            return;
        }
        try
        {
            bool Cancelled() => Game.Player?.Inventory != this || !Game.Ready || Kernel.Bot.Running
                || Game.Player.InAction || Game.Player.Exchanging
#if !LITE
                || VipRepairMall.Busy || VipRepairMall.PetTransferPending
#endif
                ;
            if (Cancelled()) { Log.Warn("[Inventory.Sort] PlayerBusy; no moves sent."); return; }
            var run = Guid.NewGuid().ToString("N");
            var operation = 0;
            Log.Notify($"[Inventory.Sort] Started run={run}; slots={GetNormalPartItems().Count}; utc={DateTimeOffset.UtcNow:O}");
            var status = InventoryStackSort.Run(
                () => GetNormalPartItems().Select(i => new InventoryStackSort.Slot(i.Slot, i.ItemId, i.Amount,
                    i.Record.IsStackable ? i.Record.MaxStack : 1)).ToArray(),
                (source, target, amount) =>
                {
                    var sequence = ++operation;
                    Log.Notify($"[Inventory.Sort] Request run={run}; step={sequence}; source={source}; destination={target}; amount={amount}; tick={Environment.TickCount64}");
                    var acknowledged = MoveItem(source, target, amount, 5000);
                    Log.Notify($"[Inventory.Sort] Response run={run}; step={sequence}; matchedAck={acknowledged}; tick={Environment.TickCount64}");
                    return acknowledged;
                }, Cancelled, NormalPartSize);
            Log.Notify($"[Inventory.Sort] Result run={run}; status={status}; operations={operation}; slots={GetNormalPartItems().Count}; tick={Environment.TickCount64}");
            if (status == "Completed" && operation == 0)
                Log.Notify("[Inventory.Sort] NoEligibleStacks; no moves sent; live merge not verified.");
            else if (status == "Completed")
                Log.Notify("[Inventory.Sort] Completed: confirmed operations finished; no mergeable stacks remain.");
            else Log.Warn("[Inventory.Sort] Failed: " + status + "; no automatic retry.");
        }
        catch (Exception ex) { Log.Warn("[Inventory.Sort] Failed: " + ex.GetType().Name); }
        finally { Interlocked.Exchange(ref _sortRunning, 0); Log.Notify("[Inventory.Sort] LeaseReleased"); }
    }
}

