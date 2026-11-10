using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Network;
using TNBot.Core.Objects;

namespace TNBot.Training.Bundle.Attack;

internal class AttackBundle : IBundle
{
    /// <summary>
    ///     The last tick count for checking func call
    /// </summary>
    private int _lastTick = Kernel.TickCount;
    private uint _lastRequestedTarget;
    private object _actionPlayer, _actionOwner;

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (!TrainingTrialGuard.Check())
            return;
        var target = Game.SelectedEntity;
        var player = Game.Player;
        var owner = Kernel.Proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        bool IsCurrent() => ReferenceEquals(Game.SelectedEntity, target)
            && ReferenceEquals(Game.Player, player) && ReferenceEquals(Kernel.Proxy?.Server, owner)
            && Kernel.Bot?.Running == true && run?.IsCancellationRequested == false
            && ReferenceEquals(Kernel.Bot.TokenSource, run);
        if (target == null || player == null || !player.CanAttack || !IsCurrent())
            return;
        if (PacketManager.HasPendingAction(owner) && !player.InAction)
            return;

        if (target.IsBehindObstacle)
        {
            if (!player.InAction && Bundles.Movement.HandleTargetObstacle(target))
                return;
            Log.Debug("Deselecting entity because it moved behind an obstacle!");

            if (Game.Player.InAction)
                SkillManager.CancelAction();

            if (IsCurrent()) target.TryDeselect();
            if (IsCurrent()) Game.SelectedEntity = null;

            return;
        }

        bool dontFollowMobs = PlayerConfig.Get<bool>("TNBot.Training.checkBoxDontFollowMobs");
        if (dontFollowMobs && !Kernel.Bot.Botbase.Area.IsInSight(target))
        {
            Log.Debug("Deselecting entity because it moved far away from training area!");

            if (Game.Player.InAction)
                SkillManager.CancelAction();

            if (IsCurrent()) target.TryDeselect();
            if (IsCurrent()) Game.SelectedEntity = null;

            double distance = Game.Player.Position.DistanceTo(Container.Bot.Area.Position);
            bool clearToCenter = Movement.MovementBundle.CanWalkDirectly(Game.Player.Position, Container.Bot.Area.Position);
            if (distance > Container.Bot.Area.Radius && !clearToCenter && Bundles.Movement.HandleObstacle(Container.Bot.Area.Position))
                return;

            if (distance > Container.Bot.Area.Radius && clearToCenter && Kernel.Bot?.Running == true
                && run?.IsCancellationRequested == false && ReferenceEquals(Kernel.Bot.TokenSource, run))
                Bundles.Movement.TryTrainingMove(Container.Bot.Area.Position, false, run.Token, "TargetOutsideCamp");

            return;
        }

        if (
            SkillManager.ImbueSkill != null
            && !player.InAction
            && !Game.Player.State.HasActiveBuff(SkillManager.ImbueSkill, out _)
            && SkillManager.ImbueSkill.CanBeCasted
        )
        {
            TrainingTrialGuard.SkillRequested(SkillManager.ImbueSkill, Game.Player.UniqueId);
            SkillManager.ImbueSkill.Cast(buff: true);
        }

        // Buff casts can wait for network replies; selection/session may change meanwhile.
        if (!IsCurrent()) return;

        if (Kernel.TickCount - _lastTick < 500)
            return;

        _lastTick = Kernel.TickCount;

        // A recurring B074 means the server is still executing/approaching.
        // Reissuing every tick can replace the pending cast before it lands.
        if (Game.Player.InAction && !SkillManager.IsLastCastedBasic)
        {
            // Selection can change after death/avoidance before the old recurring
            // action ends. Cancel that owned old action once; never clear its flag locally.
            if (_lastRequestedTarget != 0 && _lastRequestedTarget != target.UniqueId
                && ReferenceEquals(_actionPlayer, Game.Player) && ReferenceEquals(_actionOwner, Kernel.Proxy?.Server))
            {
                var oldTarget = _lastRequestedTarget;
                _lastRequestedTarget = 0; // consume before submission: unknown outcome must not retry
                Log.Notify($"[Attack] Target changed during action: {oldTarget}->{target.UniqueId}; requesting native cancellation once.");
                if (!SkillManager.CancelAction())
                {
                    Log.Warn("[Attack] Native cancellation not confirmed; Training stopped without resubmitting skill.");
                    Kernel.Bot?.Stop();
                }
            }
            return;
        }

        var useTeleportSkill = PlayerConfig.Get("TNBot.Skills.checkUseTeleportSkill", false);
        if (useTeleportSkill && CastTeleportation())
            return;

        //var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var skill = SkillManager.GetNextSkill();

        //Log.Debug($"Getnextskill: {stopwatch.ElapsedMilliseconds} Action:{Game.Player.InAction} Entity:{Game.SelectedEntity != null} LA:{SkillManager.IsLastCastedBasic} Skill:{skill}");

        if (!IsCurrent()) return;

        if (skill == null)
        {
            if (Game.Player.InAction)
                return;

            if (PlayerConfig.Get("TNBot.Skills.checkUseDefaultAttack", true)
                && SkillManager.CastAutoAttack(trackTrainingAction: true))
                Log.Status("Attacking");

            return;
        }

        if (Game.Player.InAction && SkillManager.IsLastCastedBasic
            && (!SkillManager.CancelAction() || player.InAction))
            return;

        var uniqueId = target.UniqueId;
        if (!IsCurrent())
            return;

        if (skill != null)
        {
            TrainingTrialGuard.SkillRequested(skill, uniqueId);
            if (SkillManager.CastSkill(skill, uniqueId))
            {
                Log.Status("Attacking");
                _lastRequestedTarget = uniqueId;
                _actionPlayer = player;
                _actionOwner = owner;
            }
        }
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        _lastRequestedTarget = 0;
        _actionPlayer = _actionOwner = null;
    }

    public void Stop()
    {
        Refresh();
    }

    /// <summary>
    ///     Casts the teleportation skill if it's set up.
    /// </summary>
    /// <returns></returns>
    private bool CastTeleportation()
    {
        if (SkillManager.TeleportSkill?.CanBeCasted != true || Game.SelectedEntity?.State.LifeState != LifeState.Alive)
            return false;

        var distanceToMonster = Game.SelectedEntity?.DistanceToPlayer;
        var availableDistance = SkillManager.TeleportSkill.Record.Params[3] / 10;

        if (availableDistance <= 0)
        {
            Log.Warn("The selected teleportation skill does not have a distance. Is this really a teleport skill?");
        }
        else
        {
            var distanceAfterCasting = distanceToMonster - availableDistance;
            if (distanceAfterCasting < 0)
                distanceAfterCasting *= -1;

            if (distanceAfterCasting < distanceToMonster)
            {
                SkillManager.TeleportSkill.CastAt(Game.SelectedEntity.Position);

                Log.Debug(
                    $"Used teleportation skill [{SkillManager.TeleportSkill.Record.GetRealName()}] (before: {distanceToMonster}m, after: {distanceAfterCasting}m, traveled: {availableDistance}m)"
                );

                return true;
            }
        }

        return false;
    }
}

