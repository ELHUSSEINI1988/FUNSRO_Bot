using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;
using FunSro.Core.Objects.Inventory;
using FunSro.Core.Objects.Spawn;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml;
using static FunSro.Core.Game;

namespace FunSro.Core.Components;

public static class ShoppingManager
{
    /// <summary>
    ///     Gets or sets the shopping list.
    /// </summary>
    /// <value>
    ///     The shopping list.
    /// </value>
    public static Dictionary<RefShopGood, int> ShoppingList { get; set; }

    /// <summary>
    ///     Gets a value indicating whether this <see cref="ShoppingManager" /> is finished.
    /// </summary>
    /// <value>
    ///     <c>true</c> if finished; otherwise, <c>false</c>.
    /// </value>
    public static bool Finished { get; private set; }
    public static bool LastRunSucceeded { get; private set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="ShoppingManager" /> is enabled.
    /// </summary>
    /// <value>
    ///     <c>true</c> if enabled; otherwise, <c>false</c>.
    /// </value>
    public static bool Enabled { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [repair gear].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [repair gear]; otherwise, <c>false</c>.
    /// </value>
    public static bool RepairGear { get; set; }

    /// <summary>
    ///     Gets or sets the sell filter.
    /// </summary>
    /// <value>
    ///     The armor sell filter.
    /// </value>
    public static List<string> SellFilter { get; set; }

    /// <summary>
    ///     Gets or sets the store filter.
    /// </summary>
    /// <value>
    ///     The store filter.
    /// </value>
    public static List<string> StoreFilter { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="ShoppingManager" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool Running { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [sell pet items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [sell pet items]; otherwise, <c>false</c>.
    /// </value>
    public static bool SellPetItems { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [store pet items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [store pet items]; otherwise, <c>false</c>.
    /// </value>
    public static bool StorePetItems { get; set; }

    /// <summary>
    ///     Gets or sets the buyback list.
    /// </summary>
    /// <value>
    ///     The buyback list.
    /// </value>
    internal static Dictionary<byte, InventoryItem> BuybackList { get; set; }

    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    internal static void Initialize()
    {
        ShoppingList = new Dictionary<RefShopGood, int>();
        StoreFilter = new List<string>();
        SellFilter = new List<string>();
        BuybackList = new Dictionary<byte, InventoryItem>();

        Log.Debug("Initialized [ShoppingManager]!");
    }

    /// <summary>
    ///     Runs this instance.
    /// </summary>
    public static void Run(string npcCodeName)
    {
        LastRunSucceeded = false;
        if (!Enabled)
            return;

        Finished = false;
        Running = true;
        var player = Game.Player; var proxy = Kernel.Proxy;
        bool Cancelled() => !Running || !Game.Ready || !ReferenceEquals(player, Game.Player) || !ReferenceEquals(proxy, Kernel.Proxy) || ScriptManager.Cancellation.IsCancellationRequested;
        try
        {

        if (!TrySelectNPC(npcCodeName)) { Finished = true; Running = false; return; }

        Log.Status("Selling items");

        //Prevent modification during the for-each loop
        var tempItemSellList = Game.Player.Inventory.GetNormalPartItems(item =>
            SellFilter.Any(p => p == item.Record.CodeName)
        );

        foreach (var item in tempItemSellList)
            if (!ConfirmCharacterSale(player, item)) return;

        if (Game.Player.HasActiveAbilityPet && SellPetItems)
        {
            tempItemSellList = Game.Player.AbilityPet.Inventory.GetItems(item =>
                SellFilter.Any(p => p == item.Record.CodeName)
            );

            foreach (var item in tempItemSellList)
            {
                var playerSlot = Game.Player.AbilityPet.MoveItemToPlayer(item.Slot);
                if (playerSlot == 0xFF || !ConfirmCharacterSale(player, player.Inventory.GetItemAt(playerSlot)))
                    return;
            }
        }

        var shopGroup = ReferenceManager.GetRefShopGroup(npcCodeName);
        if (shopGroup == null)
        {
            Log.Warn("Could not buy anything from this NPC - It's not a shop!");
            CloseShop();

            Finished = true;
            Running = false;

            return;
        }

        var shopGoods = ReferenceManager.GetRefShopGoods(shopGroup);

        foreach (var item in ShoppingList)
        {
            if (!Running)
                return;

            var actualItem = shopGoods.FirstOrDefault(x => x.RefPackageItemCodeName == item.Key.RefPackageItemCodeName);

            if (actualItem == null)
                continue;

            var tabIndex = ReferenceManager.GetRefShopGoodTabIndex(npcCodeName, actualItem);
            if (tabIndex == 0xFF) //Specified item not available in this shop!
                continue;

            var refPackageItem = ReferenceManager.GetRefPackageItem(item.Key.RefPackageItemCodeName);

            var refItem = ReferenceManager.GetRefItem(refPackageItem.RefItemCodeName);
            if (refItem == null) continue;
            Log.Status("Buying items");
            var result = ShoppingSupply.Run(item.Value, refItem.MaxStack,
                () => player.Inventory.GetSumAmount(refPackageItem.RefItemCodeName),
                amount => { if (Cancelled()) return false; PurchaseItem(tabIndex, actualItem.SlotIndex, (ushort)amount); return !Cancelled(); },
                Cancelled, () => player.Inventory.Full);
            if (result != "Completed")
            { Log.Warn("[Shopping] Supply failed: " + result + "; no retry; town script cannot complete."); return; }
            if (refItem.MaxStack > 1)
            {
                var merge = InventoryStackSort.Run(
                    () => player.Inventory.GetNormalPartItems(i => i.Record.CodeName == refPackageItem.RefItemCodeName)
                        .Select(i => new InventoryStackSort.Slot(i.Slot, i.ItemId, i.Amount, i.Record.MaxStack)).ToArray(),
                    (source, target, count) => !Cancelled() && player.Inventory.MoveItem(source, target, count, 5000),
                    Cancelled, player.Inventory.NormalPartSize);
                if (merge != "Completed")
                { Log.Warn("[Shopping] Merge failed: " + merge + "; no retry; town script cannot complete."); return; }
            }
        }
        LastRunSucceeded = !Cancelled();
        }
        finally { try { CloseShop(); } finally { Finished = true; Running = false; } }
    }

    /// <summary>
    ///     Sells the item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="cos"></param>
    private static bool ConfirmCharacterSale(Player player, InventoryItem item)
    {
        var connection = Kernel.Proxy?.Server;
        if (item == null || SelectedEntity == null || !ReferenceEquals(player, Game.Player))
            return false;

        var npc = SelectedEntity;
        var slot = item.Slot;
        var amount = item.Amount;
        if (amount == 0 || !ReferenceEquals(player.Inventory.GetItemAt(slot), item))
            return false;

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_SELL_ITEM);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.WriteUInt(npc.UniqueId);
        var receipt = new AwaitCallback(response =>
            response.Remaining >= 9 && response.ReadByte() == 1
            && response.ReadByte() == (byte)InventoryOperation.SP_SELL_ITEM
            && response.ReadByte() == slot && response.ReadUShort() == amount
            && response.ReadUInt() == npc.UniqueId
            ? AwaitCallbackResult.Success : AwaitCallbackResult.ConditionFailed, 0xB034)
            { ResponseOwner = connection };
        return ConfirmTownService(connection, npc, packet, receipt,
            () => ReferenceEquals(player, Game.Player) && player.Inventory.GetItemAt(slot) == null);
    }

    public static void SellItem(InventoryItem item, SpawnedBionic cos = null)
    {
        if (SelectedEntity == null)
            return;

        var packet = new Packet(0x7034);
        packet.WriteByte(cos == null ? InventoryOperation.SP_SELL_ITEM : InventoryOperation.SP_SELL_ITEM_COS);

        if (cos != null)
            packet.WriteUInt(cos.UniqueId);

        packet.WriteByte(item.Slot);
        packet.WriteUShort(item.Amount);
        packet.WriteUInt(SelectedEntity.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();

        Log.Debug("[Shopping manager] - Sold item: " + item.Record.GetRealName());
    }

    /// <summary>
    ///     Purchases the item.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="amount">The amount.</param>
    public static void PurchaseItem(int tab, int slot, ushort amount)
    {
        if (SelectedEntity == null)
        {
            Log.Debug("Cannot buy items, because no shop is selected!");
            return;
        }

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_BUY_ITEM); //Buy item flag
        packet.WriteByte(tab);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.WriteUInt(SelectedEntity.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();
    }

    /// <summary>
    ///     Purchases the item to the given transport
    /// </summary>
    /// <param name="transport"></param>
    /// <param name="tab"></param>
    /// <param name="slot"></param>
    /// <param name="amount"></param>
    public static void PurchaseItem(Cos transport, int tab, int slot, ushort amount)
    {
        if (SelectedEntity == null)
        {
            Log.Debug("Cannot buy items, because no shop is selected!");
            return;
        }

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_BUY_ITEM_COS); //Buy item flag
        packet.WriteUInt(0); //Always 0 but should actually be the transport's unique id as it would make more sense
        //packet.WriteUInt(transport.UniqueId); //may be 0?
        packet.WriteByte(tab);
        packet.WriteByte(slot);
        packet.WriteUShort(amount);
        packet.WriteUInt(SelectedEntity.UniqueId);

        var awaitResult = new AwaitCallback(null, 0xB034);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();
    }

    public static void ReceiveSupplies(string npcCodeName)
    {
        Finished = false;
        Running = true;

        uint questId = GetQuestId(npcCodeName);
        CloseShop();

        var currentWeapon = Game.Player.Weapon;
        IEnumerable<RefEventRewardItems> items = null;

        var excludedItemCodeNames = new List<string>();

        if (currentWeapon.Record.TypeID4 == 6) // Bow
            excludedItemCodeNames.Add("ITEM_ETC_LEVEL_BOLT");
        else if (currentWeapon.Record.TypeID4 == 12) // Crossbow
            excludedItemCodeNames.Add("ITEM_ETC_LEVEL_ARROW");
        else
            excludedItemCodeNames.AddRange(["ITEM_ETC_LEVEL_ARROW", "ITEM_ETC_LEVEL_BOLT"]);

        items = ReferenceManager
            .GetEventRewardItems(questId)
            .Where(r =>
                Game.Player.Level >= r.MinRequiredLevel
                && Game.Player.Level <= r.MaxRequiredLevel
                && !excludedItemCodeNames.Contains(r.ItemCodeName)
            );

        foreach (var item in items)
        {
            ReceiveQuestReward(npcCodeName, questId, item.Item.ID);
        }

        Finished = true;
        Running = false;
    }

    public static uint GetQuestId(string npcCodeName)
    {
        ChooseTalkOption(npcCodeName, TalkOption.Quest);

        var packet = new Packet(0x30D4); //AGENT_QUEST_TALK
        packet.WriteByte(5);

        uint questId = 0;

        var awaitCallback = new AwaitCallback(
            response =>
            {
                questId = response.ReadUInt();
                return AwaitCallbackResult.Success;
            },
            0x3514
        ); //AGENT_QUEST_REWARD_TALK

        PacketManager.SendPacket(packet, PacketDestination.Server, awaitCallback);
        awaitCallback.AwaitResponse();

        return questId;
    }

    public static void ReceiveQuestReward(string npcCodeName, uint questId, uint rewardId)
    {
        GetQuestId(npcCodeName);

        var packet = new Packet(0x7515); //AGENT_QUEST_REWAD_SELECT
        packet.WriteUInt(questId);
        packet.WriteByte(1);
        packet.WriteUInt(rewardId);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        CloseShop();
    }

    /// <summary>
    ///     Repairs the items.
    /// </summary>
    public static bool RepairItems(string npcCodeName)
    {
        if (!RepairGear)
            return true;

        var connection = Kernel.Proxy?.Server;
        if (!CanRunTownService(connection) || !TrySelectNPC(npcCodeName) || SelectedEntity is not { } npc)
            return false;

        var packet = new Packet(0x703E);
        packet.WriteUInt(npc.UniqueId);
        packet.WriteByte(2);

        var receipt = new AwaitCallback(response => response.Remaining > 0 && response.ReadByte() == 1
            ? AwaitCallbackResult.Success : AwaitCallbackResult.ConditionFailed, 0xB03E)
        { ResponseOwner = connection };
        if (!ConfirmTownService(connection, npc, packet, receipt))
            return false;

        CloseShop();
        return true;
    }

    private static readonly object TownServiceLock = new();
    private static Server _unconfirmedTownService;

    private static bool CanRunTownService(Server connection) =>
        connection?.IsConnected == true && !connection.IsClosing && Game.Ready
        && ReferenceEquals(connection, Kernel.Proxy?.Server) && !ScriptManager.Cancellation.IsCancellationRequested;

    private static bool ConfirmTownService(Server connection, SpawnedBionic npc, Packet packet,
        AwaitCallback receipt, Func<bool> confirmState = null)
    {
        lock (TownServiceLock)
        {
            if (!CanRunTownService(connection) || ReferenceEquals(_unconfirmedTownService, connection)
                || SelectedEntity?.UniqueId != npc.UniqueId)
                return false;

            // These receipts have no request ID. Keep the reservation on an unknown outcome
            // so a late receipt cannot certify an immediate retry on this connection.
            _unconfirmedTownService = connection;
            try
            {
                if (!PacketManager.TrySendTownService(packet, connection, receipt))
                    return false;
                receipt.AwaitResponse(ScriptManager.Cancellation);
                if (CanRunTownService(connection) && receipt.IsCompleted && (confirmState?.Invoke() ?? true))
                {
                    _unconfirmedTownService = null;
                    return true;
                }

                Log.Warn("[Shopping] Town service unconfirmed. Script blocked; reconcile before retrying.");
                return false;
            }
            finally { PacketManager.RemoveCallbacks(receipt); }
        }
    }

    /// <summary>
    ///     Stores the items.
    /// </summary>
    /// <param name="npcCodeName">Name of the NPC code.</param>
    public static bool StoreItems(string npcCodeName) => StoreItems(npcCodeName, out _);

    internal static bool StoreItems(string npcCodeName, out bool skipped)
    {
        skipped = false;
        var connection = Kernel.Proxy?.Server;
        var player = Game.Player;
        if (!CanRunTownService(connection) || player?.Inventory == null) return false;

        int firstSlot = 13;
        if (Game.ClientType == GameClientType.Global
            || Game.ClientType == GameClientType.Korean
            || Game.ClientType == GameClientType.VTC_Game
            || Game.ClientType == GameClientType.RuSro
            || Game.ClientType == GameClientType.Turkey
            || Game.ClientType == GameClientType.Taiwan
            || Game.ClientType == GameClientType.Japanese)
            firstSlot = 17; //4 slots for relics

        var tempInventory = player.Inventory.GetItems(item => item.Slot >= firstSlot && IsSafeStorageItem(item));
        var pet = StorePetItems && player.HasActiveAbilityPet ? player.AbilityPet : null;
        var petItems = pet?.Inventory?.GetItems(IsSafeStorageItem);
        if (tempInventory.Count == 0)
            Log.Notify("[Shopping] StorageSkipped_NoEligibleItems; inventory=Character.");
        if (StorePetItems && (petItems == null || petItems.Count == 0))
            Log.Notify("[Shopping] StorageSkipped_NoEligibleItems; inventory=Pet.");
        if (tempInventory.Count == 0 && (petItems == null || petItems.Count == 0))
        {
            skipped = true;
            return true;
        }

        lock (TownServiceLock)
            if (ReferenceEquals(_unconfirmedTownService, connection)) return false;
        if (!CanRunTownService(connection) || !TrySelectNPC(npcCodeName)) return false;
        var npc = SelectedEntity;
        if (npc == null)
        {
            Log.Debug("Cannot store items because there is no storage NPC selected!");
            return false;
        }

        if (npc.Record.CodeName.Contains("WAREHOUSE"))
        {
            if (!OpenStorage(npc.UniqueId, connection, npc) || Game.Player.Storage == null)
                return false;
        }
        else
        {
            if (!OpenGuildStorage(npc.UniqueId, connection, npc) || Game.Player.GuildStorage == null)
                return false;
        }

        Log.Status("Storing items");
        foreach (var item in tempInventory)
            if (!StoreItem(item, npc, connection)) return false;

        if (petItems != null)
        {
            foreach (var item in petItems)
            {
                if (!CanRunTownService(connection) || !ReferenceEquals(player, Game.Player)
                    || !ReferenceEquals(pet, player.AbilityPet)
                    || !ReferenceEquals(pet.Inventory.GetItemAt(item.Slot), item))
                    return false;

                var playerSlot = pet.MoveItemToPlayer(item.Slot);
                if (playerSlot == 0xFF)
                {
                    lock (TownServiceLock) _unconfirmedTownService = connection;
                    return false;
                }

                var movedItem = player.Inventory.GetItemAt(playerSlot);
                if (!ReferenceEquals(movedItem, item) || !StoreItem(movedItem, npc, connection)) return false;
            }
        }
        if (!npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseGuildStorage(npc.UniqueId);

        if (Game.Clientless || npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseShop();
        else
            CloseGuildShop();

        return CanRunTownService(connection);
    }

    private static bool IsSafeStorageItem(InventoryItem item)
    {
        var record = item?.Record;
        return record is { Rarity: ObjectRarity.ClassA, CodeName: { Length: > 0 } code }
            && !code.Contains("_RARE", StringComparison.OrdinalIgnoreCase)
            && !code.Contains("_SET", StringComparison.OrdinalIgnoreCase)
            && !code.Contains("_UNIQUE", StringComparison.OrdinalIgnoreCase)
            && !code.Contains("_LEGEND", StringComparison.OrdinalIgnoreCase)
            && StoreFilter.Contains(code);
    }

    public static void SortItems(string npcCodeName)
    {
        SelectNPC(npcCodeName);
        var npc = SelectedEntity;
        if (npc == null)
        {
            Log.Debug("Cannot sort items because there is no storage NPC selected!");
            return;
        }

        IList<InventoryItem> allStorageItems = null;

        if (npc.Record.CodeName.Contains("WAREHOUSE"))
        {
            OpenStorage(npc.UniqueId);
            Game.Player.Storage.Sort(npc);
            allStorageItems = Game.Player.Storage.GetItems(item => true);
        }
        else
        {
            OpenGuildStorage(npc.UniqueId);
            Game.Player.GuildStorage.Sort(npc);
            allStorageItems = Game.Player.GuildStorage.GetItems(item => true);
        }
        
        if (allStorageItems == null || allStorageItems.Count == 0)
        {
            if (!npc.Record.CodeName.Contains("WAREHOUSE"))
                CloseGuildStorage(npc.UniqueId);

            if (Game.Clientless || npc.Record.CodeName.Contains("WAREHOUSE"))
                CloseShop();
            else
                CloseGuildShop();

            return;
        }

        byte minSlot = allStorageItems.Min(i => i.Slot);
        byte maxSlot = allStorageItems.Max(i => i.Slot);

        for (byte i = minSlot; i <= maxSlot; i++)
        {
            // Get remaining items at or after slot i, ordered by grouping key
            List<InventoryItem> remaining = null;
            if (npc.Record.CodeName.Contains("WAREHOUSE"))
            { 
                remaining = Game.Player.Storage
                    .GetItems(it => it.Slot >= i)
                    .OrderBy(it => it.ItemId)
                    .ThenBy(it => it.Slot)
                    .ToList();
            }
            else
            {
                remaining = Game.Player.GuildStorage
                    .GetItems(it => it.Slot >= i)
                    .OrderBy(it => it.ItemId)
                    .ThenBy(it => it.Slot)
                    .ToList();
            }

            if (remaining == null || remaining.Count == 0)
                continue;

            var groupKey = remaining[0].Record.CodeName;

            // Find smallest slot among remaining items that match the group key
            var candidateSlots = remaining
                .Where(it => it.Record.CodeName == groupKey)
                .Select(it => it.Slot)
                .OrderBy(s => s)
                .ToList();

            if (candidateSlots == null || candidateSlots.Count == 0)
                break;

            var fromSlot = candidateSlots[0];

            if (fromSlot == i)
                continue;

            Log.Debug($"[ShoppingManager] Reordering storage: moving slot {fromSlot} to slot {i}");

            // Move the entire stack from 'fromSlot' to 'i'
            InventoryItem itemToMove;
            if (npc.Record.CodeName.Contains("WAREHOUSE"))
            {
                itemToMove = Game.Player.Storage.GetItemAt(fromSlot);
                if (itemToMove != null)
                {
                    Game.Player.Storage.MoveItem(fromSlot, i, (ushort)itemToMove.Amount, npc);
                    Thread.Sleep(500);
                }
            }
            else
            {
                itemToMove = Game.Player.GuildStorage.GetItemAt(fromSlot);
                if (itemToMove != null)
                {
                    Game.Player.GuildStorage.MoveItem(fromSlot, i, (ushort)itemToMove.Amount, npc);
                    Thread.Sleep(500);
                }
            }

        }

        if (!npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseGuildStorage(npc.UniqueId);

        if (Game.Clientless || npc.Record.CodeName.Contains("WAREHOUSE"))
            CloseShop();
        else
            CloseGuildShop();
    }

    /// <summary>
    ///     Closes the shop.
    /// </summary>
    public static void CloseShop()
    {
        Running = false;

        if (SelectedEntity != null && SelectedEntity.TryDeselect())
            SelectedEntity = null;
    }

    /// <summary>
    ///     Closes the guild shop.
    /// </summary>
    public static void CloseGuildShop()
    {
        Running = false;

        if (SelectedEntity != null)
            SelectedEntity = null;
    }

    /// <summary>
    ///     Closes the guild storage.
    /// </summary>
    public static void CloseGuildStorage(uint uniqueId)
    {
        var packet = new Packet(0x7251);
        packet.WriteUInt(uniqueId);
        var awaitResult = new AwaitCallback(null, 0xB251);
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse();

        Thread.Sleep(2000);
    }

    /// <summary>
    ///     Opens the storage.
    /// </summary>
    private static bool OpenStorage(uint uniqueId, Server connection = null, SpawnedBionic npc = null)
    {
        if (Game.Player.Storage == null)
        {
            var request = new Packet(0x703C);
            request.WriteInt(uniqueId);
            request.WriteByte(0);
            var data = new AwaitCallback(null, connection == null ? (ushort)0x3049 : (ushort)0x3048)
                { ResponseOwner = connection };
            if (connection != null)
            {
                if (!ConfirmTownService(connection, npc, request, data, () => Game.Player.Storage != null))
                    return false;
            }
            else
            {
                PacketManager.SendPacket(request, PacketDestination.Server, data);
                data.AwaitResponse();
            }
        }
        else if (connection == null)
            return true;

        var packet = new Packet(0x7046);
        packet.WriteUInt(uniqueId);
        packet.WriteByte(TalkOption.Storage);

        return ConfirmStorageDialogue(packet, connection, npc, (byte)TalkOption.Storage);
    }

    private static bool ConfirmStorageDialogue(Packet packet, Server connection, SpawnedBionic npc, byte option)
    {
        var receipt = new AwaitCallback(connection == null ? null : response => MatchDialogue(response, option), 0xB046)
            { ResponseOwner = connection };
        if (connection != null)
            return ConfirmTownService(connection, npc, packet, receipt);
        PacketManager.SendPacket(packet, PacketDestination.Server, receipt);
        receipt.AwaitResponse();
        return receipt.IsCompleted;
    }

    internal static AwaitCallbackResult MatchDialogue(Packet response, byte option) =>
        response.Remaining >= 2 && response.ReadByte() == 1 && response.ReadByte() == option
            ? AwaitCallbackResult.Success : AwaitCallbackResult.ConditionFailed;

    /// <summary>
    ///     Opens the guild storage.
    /// </summary>
    private static bool OpenGuildStorage(uint uniqueId, Server connection = null, SpawnedBionic npc = null)
    {
        var packet = new Packet(0x7046);
        packet.WriteUInt(uniqueId);
        packet.WriteByte(0x0D);
        if (!ConfirmStorageDialogue(packet, connection, npc, 0x0D) && connection != null)
            return false;

        Thread.Sleep(2000);

        if (Game.Clientless)
        {
            packet = new Packet(0x7250);
            packet.WriteInt(uniqueId);
            var awaitResult = new AwaitCallback(null, 0xB250);
            PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
            awaitResult.AwaitResponse();

            packet = new Packet(0x7252);
            packet.WriteInt(uniqueId);
            PacketManager.SendPacket(packet, PacketDestination.Server);
        }

        return true;
    }

    /// <summary>
    ///     Opens the shop.
    /// </summary>
    /// <param name="npcCodeName">Name of the NPC code.</param>
    public static void SelectNPC(string npcCodeName)
        => TrySelectNPC(npcCodeName);

    public static bool TrySelectNPC(string npcCodeName)
    {
        if (Kernel.OfflineMode || !Ready || string.IsNullOrWhiteSpace(npcCodeName)) return false;
        if (SelectedEntity is SpawnedNpcNpc && SelectedEntity.Record.CodeName == npcCodeName)
            return true;

        if (!SpawnManager.TryGetEntity<SpawnedNpcNpc>(p => p.Record.CodeName == npcCodeName, out var entity))
        {
            Log.Warn("Cannot access the NPC [" + npcCodeName + "] because it does not exist nearby.");

            return false;
        }

        return entity.TrySelect() && SelectedEntity?.UniqueId == entity.UniqueId;
    }

    /// <summary>
    ///     Stores an item.
    /// </summary>
    /// <param name="item">Item to put in storage.</param>
    private static bool StoreItem(InventoryItem item, SpawnedBionic npc, Server connection)
    {
        var player = Game.Player;
        if (!CanRunTownService(connection) || player == null || item == null)
            return false;

        var warehouse = npc.Record.CodeName.Contains("WAREHOUSE");
        var storage = warehouse ? player.Storage : player.GuildStorage;
        var destinationSlot = storage?.GetFreeSlot() ?? byte.MaxValue;
        var sourceSlot = item.Slot;
        if (destinationSlot == byte.MaxValue || !ReferenceEquals(player.Inventory.GetItemAt(sourceSlot), item))
            return false;

        var operation = warehouse ? InventoryOperation.SP_DEPOSIT_ITEM : InventoryOperation.SP_GUILD_CHEST_DEPOSIT_ITEM;
        var packet = new Packet(0x7034);
        packet.WriteByte((byte)operation);
        packet.WriteByte(sourceSlot);
        packet.WriteByte(destinationSlot);
        packet.WriteUInt(npc.UniqueId);

        var receipt = new AwaitCallback(response => MatchDepositReceipt(response, operation, sourceSlot, destinationSlot),
            0xB034) { ResponseOwner = connection };
        return ConfirmTownService(connection, npc, packet, receipt,
            () => ReferenceEquals(player, Game.Player)
                && player.Inventory.GetItemAt(sourceSlot) == null
                && ReferenceEquals(storage.GetItemAt(destinationSlot), item));
    }

    internal static AwaitCallbackResult MatchDepositReceipt(Packet response, InventoryOperation operation,
        byte sourceSlot, byte destinationSlot)
    {
        return response.Remaining >= 4 && response.ReadByte() == 1 && response.ReadByte() == (byte)operation
            && response.ReadByte() == sourceSlot && response.ReadByte() == destinationSlot
            ? AwaitCallbackResult.Success : AwaitCallbackResult.ConditionFailed;
    }

    public static void LoadFilters()
    {
        SellFilter.Clear(); StoreFilter.Clear();
        var configSell = PlayerConfig.GetArray<string>("FunSro.Shopping.Sell");
        var configStore = PlayerConfig.GetArray<string>("FunSro.Shopping.Store");

        foreach (var item in configSell)
            SellFilter.Add(item);

        foreach (var item in configStore)
            StoreFilter.Add(item);
    }

    public static void SaveFilters()
    {
        PlayerConfig.SetArray("FunSro.Shopping.Sell", SellFilter);
        PlayerConfig.SetArray("FunSro.Shopping.Store", StoreFilter);
    }

    /// <summary>
    ///     Selects the given NPC and chooses the specified dialog option.
    /// </summary>
    /// <param name="npcCodeName"></param>
    /// <param name="option"></param>
    public static void ChooseTalkOption(string npcCodeName, TalkOption option)
    {
        if (!SpawnManager.TryGetEntity<SpawnedNpcNpc>(p => p.Record.CodeName == npcCodeName, out var entity))
        {
            Log.Debug("Cannot access the NPC [" + npcCodeName + "] because it does not exist nearby.");

            return;
        }

        SelectNPC(npcCodeName);
        //CloseShop();

        var packet = new Packet(0x7046);
        packet.WriteUInt(entity.UniqueId);
        packet.WriteByte(option);

        var awaitResult = new AwaitCallback(
            response =>
            {
                return response.ReadByte() == 0x01 && response.ReadByte() == (byte)option
                    ? AwaitCallbackResult.Success
                    : AwaitCallbackResult.ConditionFailed;
            },
            0xB046
        );
        PacketManager.SendPacket(packet, PacketDestination.Server, awaitResult);
        awaitResult.AwaitResponse(1000);
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public static void Stop()
    {
        Running = false;
        Finished = true;
    }
}



