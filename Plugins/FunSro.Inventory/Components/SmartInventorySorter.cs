using System;
using System.Linq;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Objects;

namespace FunSro.Inventory.Components;

internal static class SmartInventorySorter
{
    private static int _running;

    public static bool IsRunning => Volatile.Read(ref _running) != 0;

    public static SmartSortResult Sort(CharacterInventory inventory)
    {
        if (inventory == null || Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return SmartSortResult.Busy;

        try
        {
            if (inventory.IsSorting || Kernel.Bot.Running || Game.Player == null || Game.Player.InAction || Game.Player.Exchanging)
                return SmartSortResult.PlayerBusy;

            if (!MergeStacks(inventory, out var stackMoves))
                return SmartSortResult.MoveFailed;

            var queue = inventory
                .GetNormalPartItems()
                .OrderBy(GetCategory)
                .ThenByDescending(item => item.Record.CodeName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(item => item.ItemId)
                .ThenByDescending(item => item.Amount)
                .ToList();

            var positionMoves = 0;
            for (var i = 0; i < queue.Count; i++)
            {
                if (Game.Player == null || Game.Player.Inventory != inventory || Kernel.Bot.Running || Game.Player.InAction || Game.Player.Exchanging)
                    return SmartSortResult.Interrupted;

                if (inventory.GetNormalPartItems().Count != queue.Count)
                    return SmartSortResult.InventoryChanged;

                var item = queue[i];
                if (!inventory.Any(current => current == item))
                    return SmartSortResult.InventoryChanged;

                var destination = (byte)(13 + i);
                if (item.Slot == destination)
                    continue;

                if (!inventory.MoveItem(item.Slot, destination, 0))
                    return SmartSortResult.MoveFailed;

                positionMoves++;
                Thread.Sleep(40);
            }

            return new SmartSortResult(true, stackMoves, positionMoves, null);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    internal static int GetCategory(InventoryItem item)
    {
        var record = item.Record;

        if (record.IsHpPotion) return 0;
        if (record.IsMpPotion) return 1;
        if (record.IsAllPotion) return 2;
        if (record.IsPurificationPill || record.IsUniversalPill || record.IsAbnormalPotion) return 3;
        if (record.IsPotion) return 4;
        if (record.IsAmmunition) return 5;
        if (record.IsEquip && record.IsWeapon) return 10;
        if (record.IsEquip && record.IsShield) return 11;
        if (record.IsEquip && record.IsArmor) return 12;
        if (record.IsEquip && record.IsAccessory) return 13;
        if (record.IsEquip || record.IsJobEquip || record.IsFellowEquip) return 14;
        if (record.IsSkill) return 20;
        if (record.IsStackable && record.TypeID3 == 11) return 21;
        if (record.IsQuest) return 30;
        if (record.IsPet || record.IsTransmonster) return 40;
        if (record.IsStackable) return 50;

        return 60;
    }

    private static bool MergeStacks(CharacterInventory inventory, out int moves)
    {
        moves = 0;
        var maxMoves = Math.Max(32, inventory.NormalPartSize * 2);

        while (moves < maxMoves)
        {
            if (Game.Player == null || Game.Player.Inventory != inventory || Kernel.Bot.Running || Game.Player.InAction || Game.Player.Exchanging)
                return false;

            var group = inventory
                .GetNormalPartItems()
                .Where(item => item.Record.IsStackable && item.Record.MaxStack > item.Amount)
                .GroupBy(item => item.ItemId)
                .FirstOrDefault(items => items.Count() > 1);

            if (group == null)
                return true;

            var sorted = group.OrderByDescending(item => item.Amount).ThenBy(item => item.Slot).ToList();
            var target = sorted[0];
            var source = sorted[sorted.Count - 1];

            var freeSpace = target.Record.MaxStack - target.Amount;
            var amount = (ushort)Math.Min(source.Amount, freeSpace);

            if (amount == 0 || !inventory.MoveItem(source.Slot, target.Slot, amount))
                return false;

            moves++;
            Thread.Sleep(40);
        }

        return !inventory
            .GetNormalPartItems()
            .Where(item => item.Record.IsStackable && item.Record.MaxStack > item.Amount)
            .GroupBy(item => item.ItemId)
            .Any(items => items.Count() > 1);
    }
}
