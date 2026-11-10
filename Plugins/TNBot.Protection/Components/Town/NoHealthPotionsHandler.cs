using System;
using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Event;
using TNBot.Core.Objects;

namespace TNBot.Protection.Components.Town;

public class NoHealthPotionsHandler : AbstractTownHandler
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
        EventManager.SubscribeEvent("OnUseItem", new Action<byte>(OnUseItem));
        EventManager.SubscribeEvent("OnStartBot", OnStartBot);
    }

    private static void OnStartBot()
    {
        //Check if we need to return to town right after the bot started.
        CheckForHpPotions();
    }

    /// <summary>
    ///     Cores the on use item.
    /// </summary>
    private static void OnUseItem(byte slot)
    {
        if (Kernel.Bot.Running)
            CheckForHpPotions();
    }

    private static void CheckForHpPotions()
    {
        if (!Game.Ready || Game.Player == null) return;
        if (!PlayerConfig.Get<bool>("TNBot.Protection.checkNoHPPotions"))
            return;

        if (PlayerInTownScriptRegion())
            return;

        if (Game.Player.State.LifeState == LifeState.Dead)
            return;

        var typeIdFilter = new TypeIdFilter(3, 3, 1, 1);
        if (!TownReturnConditions.LowPotions(Game.Ready, Kernel.Bot.Running, true, true, false,
            Game.Player.Inventory.GetSumAmount(typeIdFilter), PlayerConfig.Get<int>("TNBot.Protection.numHPPotionsLeft")))
            return;

#if !LITE
        if (VipRepairMall.HasAutomaticSupply(typeIdFilter))
            return;
#endif

        Game.Player.UseReturnScroll();

        Log.WarnLang("ReturnToTownNoHealth");
    }
}
