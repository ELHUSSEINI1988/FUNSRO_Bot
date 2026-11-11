using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Core.Components;

public class PickupManager
{
    private sealed class CollectionSummons
    {
        public readonly HashSet<(byte Slot, uint ItemId)> Attempts = new();
        public ItemUseEvidence.Attempt LastAttempt;
        public uint LastActiveUid;
        public long NextSummon;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, CollectionSummons>
        CollectionSessions = new();

    internal static bool CanSummonCollectionPet(bool isGrabPet, InventoryItemState state, bool hasActivePet,
        bool busy, bool alreadyAttempted)
        => isGrabPet && state == InventoryItemState.Active && !hasActivePet && !busy && !alreadyAttempted;

    public static void TrySummonAbilityPet()
    {
        var player = Game.Player;
        var server = Kernel.Proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        if (Kernel.OfflineMode || !Game.Ready || player == null || server?.IsConnected != true
            || Kernel.Bot.Running != true || run == null || run.IsCancellationRequested || !UseAbilityPet)
            return;

        var session = CollectionSessions.GetOrCreateValue(server);
        if (player.AbilityPet is { } active)
        {
            if (session.LastActiveUid != active.UniqueId)
            {
                session.LastActiveUid = active.UniqueId;
                if (session.LastAttempt != null)
                    Log.Notify($"[CollectionPet] Server reports active collection pet UID={active.UniqueId}; last item outcome={session.LastAttempt.Outcome}.");
                session.LastAttempt = null;
                session.Attempts.Clear();
            }
            return;
        }
        session.LastActiveUid = 0;

        bool Busy() => player.InAction || player.Teleportation != null || player.Inventory.IsSorting
            || player.State.LifeState != LifeState.Alive || PacketManager.HasPendingAction(server)
            || ItemUseEvidence.HasPending(server);
        if (Busy() || Environment.TickCount64 < session.NextSummon)
            return;

        foreach (var item in player.Inventory.GetNormalPartItems(i => i.Record.IsGrabPet))
        {
            var key = (item.Slot, item.ItemId);
            if (!CanSummonCollectionPet(true, item.State, false, false, session.Attempts.Contains(key)))
                continue;
            // Active is the native item state. The server adjudicates rental
            // formats; never recharge the pet or retry an unchanged rejection.
            var token = run.Token;
            item.Use(token, () =>
                !token.IsCancellationRequested && ReferenceEquals(Kernel.Bot.TokenSource, run)
                && Kernel.Bot.Running && UseAbilityPet && ReferenceEquals(Game.Player, player)
                && ReferenceEquals(Kernel.Proxy?.Server, server) && !Busy() && !player.HasActiveAbilityPet
                && ReferenceEquals(player.Inventory.GetItemAt(key.Slot), item) && item.ItemId == key.ItemId
                && item.Record.IsGrabPet && item.State == InventoryItemState.Active
                && session.Attempts.Add(key), out var attempt);
            if (attempt != null)
            {
                session.NextSummon = Environment.TickCount64 + 30_000;
                session.LastAttempt = attempt;
                Log.Notify($"[CollectionPet] Native summon slot={key.Slot}; item={key.ItemId}; result={attempt.Outcome}; waiting for active pet state.");
            }
            return;
        }
    }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="PickupManager" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public static bool RunningPlayerPickup { get; private set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this <see cref="PickupManager" /> is running for AbilityPet.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    private static int _abilityPickupLease;
    private static int _pickupGeneration;
    public static bool RunningAbilityPetPickup => Volatile.Read(ref _abilityPickupLease) != 0;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Ability, HashSet<SpawnedItem>>
        FailedAbilityPickups = new();
    private const int MaxUnresolvedAbilityPickupIds = 4096;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<uint>>
        UnresolvedAbilityPickupIds = new();

    /// <summary>
    ///     Gets or sets the pickup items.
    /// </summary>
    /// <value>
    ///     The pickup items.
    /// </value>
    public static List<(string CodeName, bool PickOnlyChar)> PickupFilter { get; } = new();

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup gold].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup gold]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupGold => PlayerConfig.Get("FunSro.Items.Pickup.Gold", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup rare items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup rare items]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupRareItems => PlayerConfig.Get("FunSro.Items.Pickup.Rare", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup rare items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup rare items]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupBlueItems => PlayerConfig.Get("FunSro.Items.Pickup.Blue", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup quest items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup quest items]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupQuestItems => PlayerConfig.Get("FunSro.Items.Pickup.Quest", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup clean equips].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup clean equips]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupAnyEquips => PlayerConfig.Get("FunSro.Items.Pickup.AnyEquips", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [pickup everything].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [pickup everything]; otherwise, <c>false</c>.
    /// </value>
    public static bool PickupEverything => PlayerConfig.Get("FunSro.Items.Pickup.Everything", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [use ability pet].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [use ability pet]; otherwise, <c>false</c>.
    /// </value>
    public static bool UseAbilityPet => PlayerConfig.Get("FunSro.Items.Pickup.EnableAbilityPet", true);

    /// <summary>
    ///     Gets or sets a value indicating whether [just pick my items].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [use ability pet]; otherwise, <c>false</c>.
    /// </value>
    public static bool JustPickMyItems => PlayerConfig.Get("FunSro.Items.Pickup.JustPickMyItems", false);

    /// <summary>
    ///     Runs the specified center position.
    /// </summary>
    /// <param name="playerPosition">The player position.</param>
    /// <param name="centerPosition">The center position.</param>
    /// <param name="radius">The radius.</param>
    public static void RunPlayer(Position playerPosition, Position centerPosition, int radius = 50)
    {
        if (RunningPlayerPickup)
            return;

        RunningPlayerPickup = true;
        try
        {
            var player = Game.Player;
            if (!Game.Ready || player == null) return;
            var flag = UseAbilityPet && player.HasActiveAbilityPet;
            if (
                !SpawnManager.TryGetEntities<SpawnedItem>(
                    i => Condition(i, centerPosition, radius, flag, flag),
                    out var entities
                )
            )
            {
                RunningPlayerPickup = false;
                return;
            }

            foreach (
                var item in entities.OrderBy(item =>
                    item.Movement.Source.DistanceTo(playerPosition) /*.Take(5)*/
                )
            )
            {
                if (!RunningPlayerPickup)
                    return;

                if (!Game.Ready || !ReferenceEquals(Game.Player, player) || player.InAction)
                    return; // Yield to the bot tick and re-evaluate after native action completion.

                if (item.Record.IsSpecialtyGoodBox && player.Job2SpecialtyBag.Full)
                    continue;

                //Make sure the player is at the item's location
                //Game.Player.MoveTo(item.Movement.Source);
                item.Pickup();
            }
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
        finally
        {
            RunningPlayerPickup = false;
        }
    }

    public static void RunAbilityPet(Position centerPosition, int radius = 50)
        => RunAbilityPet(centerPosition, radius, automatic: false);

    public static async void RunAbilityPet(Position centerPosition, int radius, bool automatic)
    {
        var player = Game.Player;
        var pet = player?.AbilityPet;
        var inventory = pet?.Inventory;
        var owner = Kernel.Proxy?.Server;
        if (inventory == null || owner?.IsConnected != true || (automatic && !UseAbilityPet)
            || Interlocked.CompareExchange(ref _abilityPickupLease, 1, 0) != 0) return;
        var generation = Volatile.Read(ref _pickupGeneration);
        bool Current() => generation == Volatile.Read(ref _pickupGeneration) && Game.Ready
            && (!automatic || (UseAbilityPet && Kernel.Bot?.Running == true))
            && ReferenceEquals(Game.Player, player) && ReferenceEquals(player.AbilityPet, pet)
            && ReferenceEquals(Kernel.Proxy?.Server, owner) && owner.IsConnected;

        try
        {
            if (!Current()) return;
            var failed = FailedAbilityPickups.GetOrCreateValue(pet);
            var unresolvedIds = UnresolvedAbilityPickupIds.GetOrCreateValue(owner);
            if (unresolvedIds.Count >= MaxUnresolvedAbilityPickupIds) return;
            failed.RemoveWhere(item => !ReferenceEquals(SpawnManager.GetEntity<SpawnedItem>(item.UniqueId), item));
            if (
                !SpawnManager.TryGetEntities<SpawnedItem>(
                    i => !failed.Contains(i) && !unresolvedIds.Contains(i.UniqueId)
                        && CanPickUpKind(i.Record.IsGold, PickupGold, inventory.Full, false)
                        && Condition(i, centerPosition, radius, true),
                    out var entities
                )
            )
            {
                return;
            }

            foreach (
                var item in entities.OrderBy(item => item.Movement.Source.DistanceTo(pet.Position))
            )
            {
                if (!Current())
                    return;

                if (unresolvedIds.Contains(item.UniqueId)
                    || !CanPickUpKind(item.Record.IsGold, PickupGold, inventory.Full, false)
                    || !ReferenceEquals(SpawnManager.GetEntity<SpawnedItem>(item.UniqueId), item)
                    || (item.Record.IsSpecialtyGoodBox && player.Job2SpecialtyBag.Full))
                    continue;

                // Suppress a repeat on this exact server drop even if a response
                // is delayed, slotless, or received before despawn.
                failed.Add(item);
                if (!await pet.PickupAsync(item.UniqueId))
                {
                    // A fresh spawn object may represent the same ground item.
                    // Keep an unknown UID fenced for this connection.
                    unresolvedIds.Add(item.UniqueId);
                    if (unresolvedIds.Count == MaxUnresolvedAbilityPickupIds)
                        Log.Warn("[PetPickup] Unresolved pickup limit reached; waiting for a new connection.");
                    return;
                }
                await Task.Yield();
            }
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
        finally
        {
            Volatile.Write(ref _abilityPickupLease, 0);
        }
    }

    internal static bool CanPickUpKind(bool gold, bool pickupGold, bool inventoryFull, bool characterOnly)
        => gold ? pickupGold && !characterOnly : !inventoryFull;

    private static bool Condition(
        SpawnedItem e,
        Position centerPosition,
        int radius,
        bool applyPickOnlyChar = false,
        bool pickOnlyChar = false
    )
    {
        var playerJid = Game.Player.JID;

        if (JustPickMyItems && e.OwnerJID != playerJid)
            return false;

        // Check if Item is within the training area + tolerance
        const int tolerance = 15;
        if (e.Movement.Source.DistanceTo(centerPosition) > radius + tolerance)
            return false;

        if (applyPickOnlyChar && e.IsBehindObstacle)
            return false;

        if (!CanPickUpKind(e.Record.IsGold, PickupGold, false, applyPickOnlyChar && pickOnlyChar))
            return false;

        bool isItemAutoShareParty = Game.Party.IsInParty &&
                            Game.Party.Settings.GetPartyType() is 2 or 3 or 6 or 7;

        if (isItemAutoShareParty && PickupGold && e.Record.IsGold)
        {
            if (!(applyPickOnlyChar && pickOnlyChar))
                return true;
        }

        if (e.HasOwner && e.OwnerJID != playerJid)
        {
            if (!isItemAutoShareParty)
                return false;

            if (e.Record.IsQuest && Game.Party.Members.Any(m => m.MemberId == e.OwnerJID))
                return false;
        }

        if (PickupGold && e.Record.IsGold && !(applyPickOnlyChar && pickOnlyChar))
            return true;

        if (
            (PickupRareItems && (byte)e.Rarity >= 2)
            || (PickupBlueItems && (byte)e.Rarity >= 1)
            || (PickupAnyEquips && e.Record.IsEquip)
            || (PickupQuestItems && e.Record.IsQuest)
            || PickupEverything
        )
            return true;

        return applyPickOnlyChar
            ? PickupFilter.Any(p => p.CodeName == e.Record.CodeName && p.PickOnlyChar == pickOnlyChar)
            : PickupFilter.Any(p => p.CodeName == e.Record.CodeName);
    }

    public static void AddFilter(string codeName, bool pickOnlyChar = false)
    {
        PickupFilter.RemoveAll(p => p.CodeName == codeName);
        PickupFilter.Add((codeName, pickOnlyChar));

        SaveFilter();
    }

    public static void RemoveFilter(string codeName)
    {
        PickupFilter.RemoveAll(p => p.CodeName == codeName);
        SaveFilter();
    }

    public static void LoadFilter()
    {
        PickupFilter.Clear();
        var config = PlayerConfig.GetArray<string>("FunSro.Shopping.Pickup");

        foreach (var item in config)
        {
            var split = item.Split('|');
            if (split.Length < 2)
                continue;

            PickupFilter.Add((split[0], Convert.ToBoolean(split[1])));
        }
    }

    public static void SaveFilter()
    {
        var array = PickupFilter.Select(p => $"{p.CodeName}|{p.PickOnlyChar}").ToArray();
        if (array.Length == 0)
            return;

        PlayerConfig.SetArray("FunSro.Shopping.Pickup", array);
    }

    /// <summary>
    ///     Stops this instance.
    /// </summary>
    public static void Stop()
    {
        RunningPlayerPickup = false;
        Interlocked.Increment(ref _pickupGeneration);
    }
}

