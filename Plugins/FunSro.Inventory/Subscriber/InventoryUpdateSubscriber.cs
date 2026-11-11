using System.Threading;
using System.Threading.Tasks;
using System;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Event;

namespace FunSro.Inventory.Subscriber;

internal static class InventoryUpdateSubscriber
{
    private static int _queued;

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    public static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnInventoryUpdate", OnInventoryUpdate);
        EventManager.SubscribeEvent("OnLoadCharacter", () => RecordValidationSnapshot("Loaded"));
    }

    // Explicit, character-scoped validation only; no account, packet or authentication data.
    private static void RecordValidationSnapshot(string reason)
    {
        var player = Game.Player;
        var expected = GlobalConfig.Get("FunSRO.Diagnostics.InventoryCharacter", string.Empty);
        if (string.IsNullOrEmpty(expected) || player?.Inventory == null
            || !string.Equals(player.Name, expected, StringComparison.Ordinal)) return;
        var inventory = player.Inventory;
        var rows = inventory.GetNormalPartItems().OrderBy(i => i.Slot)
            .Select(i => $"{i.Slot}:{i.ItemId}:{i.Amount}:{(i.Record.IsStackable ? i.Record.MaxStack : 1)}")
            .ToArray();
        Log.Notify($"[Inventory.Validation] reason={reason}; tick={Environment.TickCount64}; sorting={inventory.IsSorting}; training={Kernel.Bot.Running}; slots={rows.Length}; slot:item:count:max={string.Join(",", rows)}");
    }

    private static void OnInventoryUpdate()
    {
        RecordValidationSnapshot("Updated");
        if (Components.SmartInventorySorter.IsRunning)
            return;

        var autoSort = PlayerConfig.Get("FunSro.Inventory.AutoSort", false);
        if (!autoSort)
            return;

        if (Interlocked.CompareExchange(ref _queued, 1, 0) != 0) return;
        var inventory = Game.Player?.Inventory;
        Task.Run(() =>
        {
            try { inventory?.Sort(); }
            finally { Interlocked.Exchange(ref _queued, 0); }
        });
    }
}
