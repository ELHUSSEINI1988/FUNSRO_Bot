using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;

namespace FunSro.Protection.Components.Town;

public class AmmunitionHandler : AbstractTownHandler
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
        EventManager.SubscribeEvent("OnUpdateAmmunition", OnUpdateAmmunition);
        EventManager.SubscribeEvent("OnTrainingActionsReady", OnStartBot);
    }

    private static void OnStartBot()
    {
        CheckForAmmunition();
    }

    /// <summary>
    ///     Cores the on update ammunition.
    /// </summary>
    private static void OnUpdateAmmunition()
    {
        if (Kernel.Bot.Running)
            CheckForAmmunition();
    }

    private static void CheckForAmmunition()
    {
        if (!PlayerConfig.Get<bool>("FunSro.Protection.checkNoArrows"))
            return;

        var currentAmmunition = Game.Player.GetAmmunitionAmount(true);
        if (currentAmmunition == -1 || currentAmmunition > 10)
            return;

        if (PlayerInTownScriptRegion())
            return;

#if !LITE
        if (VipRepairMall.HasAutomaticSupply(new TypeIdFilter(3, 3, 4, (byte)Game.Player.GetCurrentAmmunitionType())))
            return;
#endif

        if (Kernel.Bot?.RequestTownReturn("NoAmmunition") == true)
            Log.WarnLang("ReturnToTownNoAmmo");
    }
}
