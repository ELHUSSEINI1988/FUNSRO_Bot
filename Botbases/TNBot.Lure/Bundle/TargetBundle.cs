using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Objects.Spawn;
using TNBot.Lure.Components;

namespace TNBot.Lure.Bundle;

internal class TargetBundle
{
    public static void Tick()
    {
        if (!LureConfig.UseAttackingSkills && !LureConfig.UseNormalAttack)
            return;

        SpawnManager.TryGetEntity<SpawnedMonster>(
            f =>
                f.AttackingPlayer == false
                && Game.SelectedEntity?.UniqueId != f.UniqueId
                && f.Position.DistanceTo(LureConfig.Area.Position) > 15
                && f.Position.DistanceTo(LureConfig.Area.Position) <= LureConfig.Area.Radius,
            out var mob
        );

        if (Game.Player.InAction)
            SkillManager.CancelAction();

        mob?.TrySelect();
    }
}
