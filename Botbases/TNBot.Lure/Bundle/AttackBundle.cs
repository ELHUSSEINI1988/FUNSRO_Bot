using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Lure.Components;

namespace TNBot.Lure.Bundle;

internal static class AttackBundle
{
    private static uint _lastTargetId;

    public static void Tick()
    {
        if (
            Game.SelectedEntity == null
            || Game.Player.InAction
            || !Game.Player.CanAttack
            || Game.SelectedEntity.IsBehindObstacle
        )
            return;

        if (_lastTargetId == Game.SelectedEntity.UniqueId)
        {
            if (Game.Player.InAction)
                SkillManager.CancelAction();

            return;
        }

        if (LureConfig.UseAttackingSkills)
        {
            var skill = SkillManager.GetNextSkill();

            if (skill == null && !LureConfig.UseNormalAttack)
                return;

            Log.Status("Attacking");
            SkillManager.CancelAction();

            var uniqueId = Game.SelectedEntity?.UniqueId;
            if (uniqueId == null)
                return;

            skill?.Cast(uniqueId.Value);
            _lastTargetId = uniqueId.Value;
        }

        if (LureConfig.UseNormalAttack && !Game.Player.InAction)
            SkillManager.CastAutoAttack();
    }
}
