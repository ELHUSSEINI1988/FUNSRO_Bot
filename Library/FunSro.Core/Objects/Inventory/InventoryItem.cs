#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects.Inventory;
using FunSro.Core.Objects.Item;

namespace FunSro.Core.Objects;

public class InventoryItem
{
    private byte _optLevel;

    /// <summary>
    ///     Gets or sets the state.
    /// </summary>
    /// <value>
    ///     The state.
    /// </value>
    public InventoryItemCosInfo Cos;

    /// <summary>
    ///     Gets or sets the item identifier.
    /// </summary>
    /// <value>
    ///     The item identifier.
    /// </value>
    public uint ItemId { get; set; }

    /// <summary>
    ///     Gets or sets the slot.
    /// </summary>
    /// <value>
    ///     The slot.
    /// </value>
    public byte Slot { get; set; }

    /// <summary>
    ///     Gets or sets the rental.
    /// </summary>
    /// <value>
    ///     The rental.
    /// </value>
    public RentInfo Rental { get; set; }

    /// <summary>
    ///     Gets or sets the record.
    /// </summary>
    /// <value>
    ///     The record.
    /// </value>
    public RefObjItem Record => Game.ReferenceManager.GetRefItem(ItemId);

    /// <summary>
    ///     Gets or sets the opt level.
    /// </summary>
    /// <value>
    ///     The opt level.
    /// </value>
    public byte OptLevel
    {
        get
        {
            if (BindingOptions == null)
                return _optLevel;

            var advancedElixirOptLevel = BindingOptions
                .Where(b => b.Type == BindingOptionType.AdvancedElixir)
                .Sum(b => b.Value);

            if (_optLevel + advancedElixirOptLevel > byte.MaxValue)
                return byte.MaxValue;

            return (byte)(_optLevel + advancedElixirOptLevel);
        }
        set => _optLevel = value;
    }

    /// <summary>
    ///     Gets or sets the variance.
    /// </summary>
    /// <value>
    ///     The variance.
    /// </value>
    public ItemAttributesInfo Attributes { get; set; }

    /// <summary>
    ///     Gets or sets the data.
    /// </summary>
    /// <value>
    ///     The data.
    /// </value>
    public uint Durability { get; set; }

    /// <summary>
    ///     Gets or sets the magic options.
    /// </summary>
    /// <value>
    ///     The magic options.
    /// </value>
    public List<MagicOptionInfo> MagicOptions { get; set; }

    /// <summary>
    ///     Gets or sets the options.
    /// </summary>
    /// <value>
    ///     The options.
    /// </value>
    public List<BindingOption> BindingOptions { get; set; }

    /// <summary>
    ///     Gets or sets the amount.
    /// </summary>
    /// <value>
    ///     The amount.
    /// </value>
    public ushort Amount { get; set; }

    /// <summary>
    ///     Gets or sets the state.
    /// </summary>
    /// <value>
    ///     The state.
    /// </value>
    public InventoryItemState State { get; set; }

    private long _serverStateRevision;
    private object _serverStateSession;
    private long _serverStateTick;
    public readonly record struct ServerState(InventoryItemState State, long Revision, object Session, long Tick);
    public ServerState CaptureServerState()
    { lock (this) return new ServerState(State, _serverStateRevision, _serverStateSession, _serverStateTick); }
    internal void ApplyServerState(InventoryItemState state, object session)
    {
        lock (this)
        {
            State = state; _serverStateSession = session;
            _serverStateTick = System.Environment.TickCount64; _serverStateRevision++;
        }
    }

    /// <summary>
    ///     Gets a value indicating whether [item skill in use].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [item skill in use]; otherwise, <c>false</c>.
    /// </value>
    public bool ItemSkillInUse
    {
        get
        {
            //ToDo: Refine this whole check to act 1:1 like the client. I think Action_Overlap is a bitmap and not an actual value to work with.
            var refSkill = GetRefSkill();

            if (refSkill != null)
                return Game.Player.State.ActiveBuffs.FirstOrDefault(b =>
                        b.Record.ID == refSkill.ID || b.Record.Action_Overlap == refSkill.Action_Overlap
                    ) != null;

            var perk = Game.Player.State.ActiveItemPerks.Values.FirstOrDefault(p =>
                p.ItemId == Record.ID || (Record.Param1 > 0 && p.Item.Param1 == Record.Param1)
            );

            return perk != null;
        }
    }

    /// <summary>
    ///     Uses the item
    /// </summary>
    /// <returns></returns>
    public bool Use() => Use(default);

    public bool Use(CancellationToken cancellation)
        => Use(cancellation, null, out _);

    public bool Use(CancellationToken cancellation, out ItemUseEvidence.Attempt attempt)
        => Use(cancellation, null, out attempt);

    public bool UseTrainingItem(Bot bot, CancellationToken cancellation, out ItemUseEvidence.Attempt attempt)
    {
        attempt = null;
        return bot?.TrainingActionsAllowed == true && Use(cancellation,
            () => ReferenceEquals(bot, Kernel.Bot) && bot.TrainingActionsAllowed, out attempt);
    }

    internal bool Use(CancellationToken cancellation, Func<bool> reserve,
        out FunSro.Core.Components.ItemUseEvidence.Attempt attempt, byte? confirmedSlot = null)
    {
        attempt = null;
        if (cancellation.IsCancellationRequested) return false;

        var record = Record;
        if (record == null) return false;

        var packet = new Packet(0x704C);
        ItemUseEvidence.SelectSource(packet, this);
        packet.WriteByte(confirmedSlot ?? Slot);

        if (Game.ClientType > GameClientType.Vietnam)
            packet.WriteInt(record.Tid);
        else
            packet.WriteUShort(record.Tid);

        var owner = Kernel.Proxy;
        var connection = owner?.Server;
        var asyncCallback = new AwaitCallback(
            response => response.ReadByte() == 0x01 ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail,
            0xB04C
        );

        if (record.IsPet) FunSro.Core.Components.ItemUseEvidence.TracePetUse(packet, this);
        if (!PacketManager.SendObservedItemUse(packet, owner, connection, asyncCallback, Game.Player, cancellation,
            () => ReferenceEquals(record, Record)
                && (record.TypeID2 != 3 || record.TypeID3 != 13 || (!Game.Player.InAction && !PacketManager.HasPendingAction(connection)))
                && (reserve == null || reserve())))
        {
            attempt = ItemUseEvidence.For(packet);
            return false;
        }
        attempt = FunSro.Core.Components.ItemUseEvidence.For(packet);
        Log.Debug($"Using item tid: 0x{record.Tid:x2} {record.CodeName} {record}");
        asyncCallback.AwaitResponse(500);

        return ReferenceEquals(connection, Kernel.Proxy?.Server) && asyncCallback.IsCompleted;
    }

    /// <summary>
    ///     Use the item for destination item
    /// </summary>
    /// <param name="destinationSlot">The destination item slot</param>
    public bool UseTo(byte destinationSlot, int mapId = -1)
    {
        if (Record == null) return false;
        var packet = new Packet(0x704C);
        ItemUseEvidence.SelectSource(packet, this);
        packet.WriteByte(Slot);

        if (Game.ClientType > GameClientType.Vietnam)
            packet.WriteInt(Record.Tid);
        else
            packet.WriteUShort(Record.Tid);

        packet.WriteByte(destinationSlot);

        if (mapId > -1)
            packet.WriteInt(mapId);

        var asyncCallback = new AwaitCallback(
            response => response.ReadByte() == 0x01 ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail,
            0xB04C
        );

        var owner = Kernel.Proxy;
        if (!PacketManager.SendObservedItemUse(packet, owner, owner?.Server, asyncCallback, Game.Player)) return false;
        asyncCallback.AwaitResponse(500);

        return asyncCallback.IsCompleted;
    }

    /// <summary>Same native item-use format, with correlated outcome retained after timeout.</summary>
    public FunSro.Core.Components.ItemUseEvidence.Attempt UseToObserved(byte destinationSlot, int mapId = -1,
        CancellationToken cancellation = default)
    {
        var owner = Kernel.Proxy;
        var connection = owner?.Server;
        var player = Game.Player;
        if (Kernel.OfflineMode || owner?.Server?.IsConnected != true || !Game.Ready || cancellation.IsCancellationRequested
            || player == null || !ReferenceEquals(player.Inventory.GetItemAt(Slot), this))
            return FunSro.Core.Components.ItemUseEvidence.Unsent(FunSro.Core.Components.ItemUseOutcome.NotSent);
        if (FunSro.Core.Components.ItemUseEvidence.HasBlockingUse(connection))
            return FunSro.Core.Components.ItemUseEvidence.Unsent(FunSro.Core.Components.ItemUseOutcome.PendingOtherUse);
        if (player.InAction || PacketManager.HasPendingAction(connection))
            return FunSro.Core.Components.ItemUseEvidence.Unsent(FunSro.Core.Components.ItemUseOutcome.PendingAction);
        var packet = new Packet(0x704C);
        ItemUseEvidence.SelectSource(packet, this);
        packet.WriteByte(Slot);
        if (Game.ClientType > GameClientType.Vietnam) packet.WriteInt(Record.Tid); else packet.WriteUShort(Record.Tid);
        packet.WriteByte(destinationSlot);
        if (mapId > -1) packet.WriteInt(mapId);
        var callback = new AwaitCallback(response => response.ReadByte() == 1
            ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail, 0xB04C);
        if (!ReferenceEquals(owner, Kernel.Proxy) || !ReferenceEquals(player, Game.Player) || cancellation.IsCancellationRequested)
            return FunSro.Core.Components.ItemUseEvidence.Unsent(FunSro.Core.Components.ItemUseOutcome.NotSent);
        try
        {
            if (!PacketManager.SendObservedItemUse(packet, owner, connection, callback, player, cancellation,
                () => !player.InAction && !PacketManager.HasPendingAction(connection)))
                return ItemUseEvidence.For(packet) ?? FunSro.Core.Components.ItemUseEvidence.Unsent(
                    FunSro.Core.Components.ItemUseEvidence.HasBlockingUse(connection) ? FunSro.Core.Components.ItemUseOutcome.PendingOtherUse :
                    player.InAction || PacketManager.HasPendingAction(connection) ? FunSro.Core.Components.ItemUseOutcome.PendingAction :
                    FunSro.Core.Components.ItemUseOutcome.NotSent);
        }
        catch (System.Exception ex)
        {
            Log.Warn("[Reverse] Item-use submission failed; outcome unknown: " + ex.GetType().Name);
            return FunSro.Core.Components.ItemUseEvidence.For(packet)
                ?? FunSro.Core.Components.ItemUseEvidence.Unsent(FunSro.Core.Components.ItemUseOutcome.Unknown);
        }
        if (SynchronizationContext.Current != null) callback.AwaitResponse(500);
        else callback.AwaitResponseAsync(500, cancellation).GetAwaiter().GetResult();
        return FunSro.Core.Components.ItemUseEvidence.For(packet)
            ?? FunSro.Core.Components.ItemUseEvidence.Unsent(FunSro.Core.Components.ItemUseOutcome.Unknown);
    }

    /// <summary>
    ///     Use the item for destination item
    /// </summary>
    /// <param name="destinationSlot">The destination item slot</param>
    public void UseFor(uint uniqueId) => TryUseFor(uniqueId);

    internal bool TryUseFor(uint uniqueId, System.Func<bool> reserve = null)
    {
        var owner = Kernel.Proxy; var player = Game.Player;
        if (Kernel.OfflineMode || !Game.Ready || player == null || Record == null || FunSro.Core.Components.ItemUseEvidence.HasBlockingUse(owner?.Server)) return false;
        var packet = new Packet(0x704C);
        ItemUseEvidence.SelectSource(packet, this);
        packet.WriteByte(Slot);

        if (Game.ClientType > GameClientType.Vietnam)
            packet.WriteInt(Record.Tid);
        else
            packet.WriteUShort(Record.Tid);

        packet.WriteUInt(uniqueId);

        var callback = new AwaitCallback(response => response.ReadByte() == 1 ? AwaitCallbackResult.Success : AwaitCallbackResult.Fail, 0xB04C);
        return PacketManager.SendObservedItemUse(packet, owner, owner?.Server, callback, player, default, reserve);
    }

    /// <summary>
    ///     Equip the item
    /// </summary>
    /// <param name="slot">The slot</param>
    public bool Equip(byte slot)
    {
        var attempt = 0;
        while (
            !Game.Player.Inventory.MoveItem(Slot, slot)
            && Kernel.Bot.Running
            && Game.Player.State.ScrollState == ScrollState.Cancel
        )
        {
            if (attempt++ > 5)
                return false;

            Thread.Sleep(250);
        }

        return true;
    }

    /// <summary>
    ///     Drop the item
    /// </summary>
    public bool Drop(bool cos = false, uint? cosUniqueId = 0)
    {
        if (Record.CanDrop == ObjectDropType.No)
            return false;

        var packet = new Packet(0x7034);
        if (cos)
        {
            packet.WriteByte(InventoryOperation.SP_DROP_ITEM_COS);
            packet.WriteUInt(cosUniqueId);
        }
        else
        {
            packet.WriteByte(InventoryOperation.SP_DROP_ITEM);
        }

        packet.WriteByte(Slot);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        return true;
    }

    /// <summary>
    ///     Parse from incoming packet
    /// </summary>
    /// <param name="packet">The packet</param>
    /// <param name="destinationSlot">The destination slot</param>
    /// <param name="hasDestinationSlot">The has destination slot</param>
    /// <returns></returns>
    public static InventoryItem FromPacket(Packet packet, byte destinationSlot = 0xFE)
    {
        var item = new InventoryItem
        {
            MagicOptions = new List<MagicOptionInfo>(),
            BindingOptions = new List<BindingOption>(),
            Amount = 1,
            Slot = destinationSlot,
        };

        if (destinationSlot == 0xFE)
            item.Slot = packet.ReadByte();

        if (Game.ClientType > GameClientType.Thailand)
            item.Rental = RentInfo.FromPacket(packet);

        item.ItemId = packet.ReadUInt();

        var record = item.Record;
        if (record == null)
        {
            Log.Notify("No item found for " + item.ItemId);

            return null;
        }

        if (record.IsEquip || record.IsFellowEquip || record.IsJobEquip)
        {
            item.OptLevel = packet.ReadByte();
            item.Attributes = new ItemAttributesInfo(packet.ReadULong());
            item.Durability = packet.ReadUInt();

            //Read magic options for the item
            var magicOptionsAmount = packet.ReadByte();
            for (var iMagicOption = 0; iMagicOption < magicOptionsAmount; iMagicOption++)
                item.MagicOptions.Add(MagicOptionInfo.FromPacket(packet));

            if (Game.ClientType > GameClientType.Thailand)
            {
                //Read sockets & advanced elixirs

                var bindingCount = 2;
                switch (Game.ClientType)
                {
                    case GameClientType.Chinese_Old:
                    case GameClientType.Chinese:
                    case GameClientType.Global:
                    case GameClientType.Turkey:
                    case GameClientType.Rigid:
                    case GameClientType.RuSro:
                    case GameClientType.VTC_Game:
                    case GameClientType.Japanese:
                    case GameClientType.Taiwan:
                        bindingCount = 4;
                        break;
                    case GameClientType.Korean:
                        bindingCount = 3;
                        break;
                }

                for (var bindingIndex = 0; bindingIndex < bindingCount; bindingIndex++)
                {
                    var bindingType = (BindingOptionType)packet.ReadByte();
                    var bindingAmount = packet.ReadByte();
                    for (var iSocketAmount = 0; iSocketAmount < bindingAmount; iSocketAmount++)
                        item.BindingOptions.Add(BindingOption.FromPacket(packet, bindingType));
                }
            }
        }
        else if (record.IsPet)
        {
            item.State = (InventoryItemState)packet.ReadByte();
            item.Amount = 1;

            if (item.State != InventoryItemState.Inactive)
            {
                item.Cos.Id = packet.ReadUInt(); //RefCharID
                item.Cos.Name = packet.ReadString(); //Name

                if (record.TypeID4 == 2)
                    item.Cos.Rental = RentInfo.FromPacket(packet);
                else if (Game.ClientType >= GameClientType.Chinese_Old)
                    item.Cos.Level = packet.ReadByte(); // cos level

                var buffCount = packet.ReadByte();
                for (var i = 0; i < buffCount; i++)
                {
                    var buffType = packet.ReadByte();
                    if (buffType == 0 || buffType == 20 || buffType == 6)
                    {
                        var itemId = packet.ReadUInt(); // buffType: 0 => skillId ? 20 => itemId
                        var leftTime = packet.ReadUInt();
                    }

                    if (buffType == 5)
                    {
                        var itemId = packet.ReadUInt();
                        var leftTime = packet.ReadUInt();
                        var leftTime2 = packet.ReadUInt();
                        var unk2 = packet.ReadByte();
                    }
                }
            }
        }
        else if (record.IsTransmonster)
        {
            item.Cos.Id = packet.ReadUInt(); //Monster ObjectId
        }
        else if (record.IsMagicCube)
        {
            item.Amount = (ushort)packet.ReadUInt(); //Quantity
        }
        else if (record.IsSpecialtyGoodBox)
        {
            item.Amount = (ushort)packet.ReadUInt(); //Quantity
        }
        else if (record.IsStackable) //ITEM_ETC
        {
            item.Amount = packet.ReadUShort();

            if (record.TypeID3 == 11) //Magic/Attr stone
            {
                if (record.TypeID4 == 1 || record.TypeID4 == 2)
                    packet.ReadByte();
            }
            else if (record.TypeID3 == 14 && record.TypeID4 == 2)
            {
                //ITEM_MALL_GACHA_CARD_WIN
                //ITEM_MALL_GACHA_CARD_LOSE
                var magParamCount = packet.ReadByte();
                for (var i = 0; i < magParamCount; i++)
                {
                    packet.ReadUInt();
                    packet.ReadUInt();
                }
            }

            if (record.IsTrading)
                //Owner name (Player name)
                packet.ReadString();
        }

        return item;
    }

    /// <summary>
    ///     Gets the filter.
    /// </summary>
    /// <returns></returns>
    public TypeIdFilter GetFilter()
    {
        return new TypeIdFilter(Record.TypeID1, Record.TypeID2, Record.TypeID3, Record.TypeID4);
    }

    public override string ToString()
    {
        return Record.CodeName;
    }

    public bool CanBeEquipped()
    {
        if (Record.IsAmmunition)
            return true;
        if (!Record.IsEquip)
            return false;
        if (Record.ReqLevel1 > Game.Player.Level)
            return false;
        if (Record.ReqGender != 2 && Record.ReqGender != (byte)Game.Player.Gender)
            return false;
        if (Record.Country != Game.Player.Record.Country)
            return false;

        return true;
    }

    public bool HasAbility(out RefAbilityByItemOptLevel abilityItem)
    {
        abilityItem = Game.ReferenceManager.GetAbilityItem(ItemId, OptLevel);

        return abilityItem != null;
    }

    public bool HasExtraAbility(out IEnumerable<RefExtraAbilityByEquipItemOptLevel> abilityItems)
    {
        abilityItems = Game.ReferenceManager.GetExtraAbilityItems(ItemId, OptLevel);

        return abilityItems != null;
    }

    public override bool Equals(object obj)
    {
        if (obj is TypeIdFilter filter)
            return filter.EqualsRefItem(Record);

        return false;
    }

    public RefSkill? GetRefSkill()
    {
        if (string.IsNullOrEmpty(Record.Desc1))
            return null;

        return Game.ReferenceManager.GetRefSkill(Record.Desc1);
    }

    public InventoryItem Clone()
    {
        return (InventoryItem)MemberwiseClone();
    }

    public override int GetHashCode()
    {
        return Record.GetHashCode();
    }
}
