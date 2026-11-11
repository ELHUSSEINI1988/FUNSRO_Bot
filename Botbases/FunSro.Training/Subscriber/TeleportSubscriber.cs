using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Training.Bundle;

namespace FunSro.Training.Subscriber;

internal class TeleportSubscriber
{
    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    public static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnTeleportStart", OnTeleportStart);
        EventManager.SubscribeEvent("OnTeleportComplete", OnTeleportComplete);
    }

    #region Event listeners

    /// <summary>
    ///     Will be triggered when an ingame teleportation was started
    /// </summary>
    private static void OnTeleportStart()
    {
        if (!Kernel.Bot.Running)
            return;

        if (Bundles.Loop.Running)
            Bundles.Loop.Stop();
    }

    /// <summary>
    ///     Will be triggered when an ingame teleportation was complete
    /// </summary>
    private static void OnTeleportComplete()
    {
        // Resolve a submitted Reverse even after Stop, without restarting Training.
        Bundles.Loop.OnTeleportComplete();
    }

    #endregion Event listeners
}
