using TNBot.Core;
using TNBot.Core.Event;
using TNBot.Core.Objects;

namespace TNBot.Protection.Components.Player;

public class UniversalPillHandler
{
    /// <summary>
    ///     Initialize the <see cref="UniversalPillHandler" />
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
        EventManager.SubscribeEvent("OnTick", OnPlayerBadEffect);
    }

    /// <summary>
    ///     Cores the on player bad effect.
    /// </summary>
    private static void OnPlayerBadEffect()
    {
        if (PlayerConfig.Get("FunSRO.Training.BoundedTrial", false) && !Kernel.Bot.Running)
            return;
        var useUniversalPill = PlayerConfig.Get<bool>("TNBot.Protection.checkUseUniversalPills", true);
        if (!useUniversalPill)
            return;

        if ((Game.Player.BadEffect & BadEffectAll.UniversallPillEffects) != 0)
            Game.Player.UseUniversalPill();

        if ((Game.Player.BadEffect & BadEffectAll.PurificationPillEffects) != 0)
            Game.Player.UsePurificationPill();
    }
}
