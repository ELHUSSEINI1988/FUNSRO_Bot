using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Training.Bundle.Attack;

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
        if (target == null || player == null || !player.CanAttack || !IsCurrent()
            || PacketManager.AwaitingTrainingCancellation())
            return;
        if (PacketManager.HasPendingAction(owner) && !player.InAction)
            return;

        // Check for Impotent status - cannot attack while this status is active
        if ((player.BadEffect & FunSro.Core.Objects.BadEffect.Impotent) != 0)
        {
            if (!player.InAction && !PacketManager.HasPendingAction(owner))
            {
                Log.Status("Waiting for Impotent status to clear before attacking");
            }
            return;
        }

        // Obstacle and out-of-camp handling both cancel the owned action and clear the selection.
        void DeselectCurrentTarget()
        {
            if (Game.Player.InAction)
                PacketManager.RequestTrainingCancellation(owner, player, run.Token);

            if (IsCurrent()) target.TryDeselect();
            if (IsCurrent()) Game.SelectedEntity = null;
        }

        // Proactive obstacle detection before game-reported obstruction
        if (!target.IsBehindObstacle && player != null && !player.InAction)
        {
            var proactive = Bundles.Movement.ObstacleRecovery.ProactiveCheckBlocked(player.Position, target.Position);
            if (proactive == true)
            {
                Log.Notify("[Attack] Proactive collision detected for target " + target.UniqueId + "; entering recovery.");
                if (Bundles.Movement.HandleTargetObstacle(target))
                    return;
            }
        }

        // Orbit detection during combat chase
        if (!target.IsBehindObstacle && player != null && !player.InAction)
        {
            if (Bundles.Movement.ObstacleRecovery.DetectOrbit(player.Position, target.Position, System.Environment.TickCount64, out var orbitReason))
            {
                Log.Notify("[Attack] " + orbitReason + " for target " + target.UniqueId + "; attempting recovery.");
                Bundles.Movement.ObstacleRecovery.ResetOrbitTracking();
                // Attempt recovery via HandleTargetObstacle (includes TryWalk with backtracking)
                if (Bundles.Movement.HandleTargetObstacle(target))
                    return;
                return;
            }
        }

        if (target.IsBehindObstacle)
        {
            if (!player.InAction && Bundles.Movement.HandleTargetObstacle(target))
                return;
            Log.Debug("Deselecting entity because it moved behind an obstacle!");

            DeselectCurrentTarget();

            return;
        }

        bool dontFollowMobs = PlayerConfig.Get<bool>("FunSro.Training.checkBoxDontFollowMobs");
        if (dontFollowMobs && !Kernel.Bot.Botbase.Area.IsInSight(target))
        {
            Log.Debug("Deselecting entity because it moved far away from training area!");

            DeselectCurrentTarget();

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
            CancelOwnedActionForTargetChange(target.UniqueId);
            return;
        }

        var useTeleportSkill = PlayerConfig.Get("FunSro.Skills.checkUseTeleportSkill", false);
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

            if (PlayerConfig.Get("FunSro.Skills.checkUseDefaultAttack", true)
                && SkillManager.CastAutoAttack(trackTrainingAction: true))
                Log.Status("Attacking");

            return;
        }

        if (player.InAction && SkillManager.IsLastCastedBasic)
        {
            PacketManager.RequestTrainingCancellation(owner, player, run.Token);
            return;
        }

        var uniqueId = target.UniqueId;
        if (!IsCurrent())
            return;

        if (skill != null)
        {
            TrainingTrialGuard.SkillRequested(skill, uniqueId);
            if (SkillManager.CastSkill(skill, uniqueId))
            {
                if (SkillManager.DetailedCombatLog)
                    Log.Notify($"[Combat] CastSkill success skill={skill.Id} target={uniqueId}");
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
    ///     Cancels the action that is still running on the previous target, at most once.
    /// </summary>
    /// <remarks>
    ///     Selection can change after death or avoidance while the old recurring action ends. The
    ///     request is consumed before submission because the outcome is unknown: it is never
    ///     retried, and its flag is never cleared locally.
    /// </remarks>
    private void CancelOwnedActionForTargetChange(uint targetId)
    {
        if (_lastRequestedTarget == 0 || _lastRequestedTarget == targetId
            || !ReferenceEquals(_actionPlayer, Game.Player) || !ReferenceEquals(_actionOwner, Kernel.Proxy?.Server))
            return;

        // Guard: use CancellationAdmission to decide whether native cancellation is appropriate.
        var oldTarget = SpawnManager.GetEntity<SpawnedMonster>(_lastRequestedTarget);
        var decision = CancellationAdmission.Decide(new CancellationAdmission.Inputs
        {
            OldTargetAlive = oldTarget != null && oldTarget.State.LifeState == LifeState.Alive,
            OldTargetSpawned = oldTarget != null,
            ActionPending = _lastRequestedTarget != 0,
            AlreadyCancelled = false,
            CancellationPending = false,
            OwnershipValid = _actionPlayer != null && ReferenceEquals(_actionPlayer, Game.Player)
                && _actionOwner != null && ReferenceEquals(_actionOwner, Kernel.Proxy?.Server),
            SessionMatches = ReferenceEquals(_actionPlayer, Game.Player) && ReferenceEquals(_actionOwner, Kernel.Proxy?.Server),
            ManualStop = false,
        });

        if (decision == CancellationDecision.SkipDeadTarget
            || decision == CancellationDecision.AlreadyCancelled
            || decision == CancellationDecision.PendingCancellation
            || decision == CancellationDecision.InvalidOwnership
            || decision == CancellationDecision.SessionChanged)
        {
            if (decision == CancellationDecision.SkipDeadTarget)
                _lastRequestedTarget = 0;
            Log.Notify($"[Combat] TargetSwitch old={_lastRequestedTarget} new={targetId}; cancellation decision={decision}, skipping native cancellation.");
            return;
        }

        if (decision == CancellationDecision.ManualStop)
        {
            _lastRequestedTarget = 0;
            return;
        }

        _lastRequestedTarget = 0; // consume before submission: unknown outcome must not retry
        Log.Notify($"[Combat] TargetSwitch old={oldTarget?.UniqueId} new={targetId} requesting native cancellation");
        if (Kernel.Bot?.TokenSource is { } run)
            PacketManager.RequestTrainingCancellation(Kernel.Proxy?.Server, Game.Player, run.Token);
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

