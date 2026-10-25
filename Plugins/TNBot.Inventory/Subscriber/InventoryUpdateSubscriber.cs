using TNBot.Core;
using TNBot.Core.Event;

namespace TNBot.Inventory.Subscriber;

internal static class InventoryUpdateSubscriber
{
    private static object _lock;

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    public static void SubscribeEvents()
    {
        _lock = new object();
        EventManager.SubscribeEvent("OnInventoryUpdate", OnInventoryUpdate);
    }

    private static void OnInventoryUpdate()
    {
        if (Components.SmartInventorySorter.IsRunning)
            return;

        var autoSort = PlayerConfig.Get("TNBot.Inventory.AutoSort", false);
        if (!autoSort)
            return;

        lock (_lock)
        {
            Game.Player.Inventory.Sort();
        }
    }
}
