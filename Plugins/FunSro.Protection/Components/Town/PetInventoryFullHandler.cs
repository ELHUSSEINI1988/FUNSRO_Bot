using FunSro.Core;
using FunSro.Core.Event;

namespace FunSro.Protection.Components.Town;

public class PetInventoryFullHandler : AbstractTownHandler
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
        if (!Kernel.Bot.Running)
            return;

        if (!PlayerConfig.Get<bool>("FunSro.Protection.checkFullPetInventory"))
            return;

        if (Game.Player.AbilityPet == null)
            return;

        if (!Game.Player.AbilityPet.Inventory.Full)
            return;

        if (PlayerInTownScriptRegion())
            return;

        Log.NotifyLang("ReturnToTownPetInventoryFull");
        Game.Player.UseReturnScroll();
    }
}
