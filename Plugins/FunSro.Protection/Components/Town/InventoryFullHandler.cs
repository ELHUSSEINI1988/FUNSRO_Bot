using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Core.Components;

namespace FunSro.Protection.Components.Town;

public class InventoryFullHandler : AbstractTownHandler
{
    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    public static void Initialize()
    {
        SubscribeEvents();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnInventoryUpdate", OnUpdateInventory);
    }

    /// <summary>
    /// </summary>
    private static void OnUpdateInventory()
    {
        if (!Game.Ready || Game.Player == null || !Kernel.Bot.Running)
            return;

        if (!PlayerConfig.Get<bool>("FunSro.Protection.checkInventory"))
            return;

        if (!Game.Player.Inventory.Full)
            return;

        if (!TownReturnConditions.InventoryFull(Game.Ready, Kernel.Bot.Running, true, Game.Player.Inventory.Full, PlayerInTownScriptRegion()))
            return;

        if (Kernel.Bot?.RequestTownReturn("InventoryFull") == true)
            Log.NotifyLang("ReturnToTownInventoryFull");
    }
}
