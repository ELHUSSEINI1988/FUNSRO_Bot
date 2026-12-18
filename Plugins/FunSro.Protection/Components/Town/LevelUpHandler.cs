using FunSro.Core;
using FunSro.Core.Event;

namespace FunSro.Protection.Components.Town;

public class LevelUpHandler : AbstractTownHandler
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
        EventManager.SubscribeEvent("OnLevelUp", OnPlayerLevelUp);
    }

    /// <summary>
    ///     Cores the on player level up.
    /// </summary>
    private static void OnPlayerLevelUp()
    {
        if (!Kernel.Bot.Running)
            return;

        if (!PlayerConfig.Get<bool>("FunSro.Protection.checkLevelUp"))
            return;

        if (PlayerInTownScriptRegion())
            return;

        if (Kernel.Bot?.RequestTownReturn("LevelUp") == true)
            Log.NotifyLang("ReturnToTownLevelUpAchieved");
    }
}
