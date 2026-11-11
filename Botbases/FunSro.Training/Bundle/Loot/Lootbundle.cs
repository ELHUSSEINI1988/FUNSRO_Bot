using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Training.Bundle.Loot;

internal class LootBundle : IBundle
{
    /// <summary>
    ///     Gets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public LootConfig Config { get; private set; }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (Config.UseAbilityPet)
            PickupManager.TrySummonAbilityPet();

        //If we use the ability pet, we can attack during the work of the Pickup manager
        if (Config.UseAbilityPet && Game.Player.HasActiveAbilityPet)
        {
            PickupManager.RunAbilityPet(Container.Bot.Area.Position, Container.Bot.Area.Radius, automatic: true);
            return;
        }

        if (Config.DontPickupWhileBotting)
            return;

        if ((Bundles.Loot.Config.DontPickupInBerzerk && Game.Player.Berzerking) || ScriptManager.Running)
            return;

        //Don't pickup if a mob is selected
        if (Game.SelectedEntity is SpawnedMonster monster && monster.State.LifeState == LifeState.Alive)
            return;

        PickupManager.RunPlayer(Game.Player.Position, Container.Bot.Area.Position, Container.Bot.Area.Radius);
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new LootConfig
        {
            UseAbilityPet = PlayerConfig.Get("FunSro.Items.Pickup.EnableAbilityPet", true),
            DontPickupWhileBotting = PlayerConfig.Get("FunSro.Items.Pickup.DontPickupWhileBotting", false),
            DontPickupInBerzerk = PlayerConfig.Get("FunSro.Items.Pickup.DontPickupInBerzerk", true),
        };
    }

    public void Stop()
    {
        PickupManager.Stop();
    }
}
