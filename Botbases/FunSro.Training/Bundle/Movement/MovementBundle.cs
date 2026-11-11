using System.Threading;
using FunSro.Core;
using System;
using System.Collections.Generic;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.NavMeshApi;

namespace FunSro.Training.Bundle.Movement;

internal class MovementBundle : IBundle
{
    private WaypointPositions.MoveAttempt _optionalMove;
    private Player _optionalPlayer;
    private CancellationTokenSource _optionalRun;
    private Position? _acknowledgedStart;
    private long _acceptedSequence, _correctionSince, _stationaryWithoutStopSince, _resyncSince;
    private bool _waitingLogged, _positionCorrection, _checkedCommandSource, _awaitingRestartStop;
    private readonly List<(Position Goal, long Until)> _failedGoals = new(4);

    internal static bool RejectRecentGoal(Position goal, Position? failed, long until, long now)
        => now < until && failed is Position p && goal.Region.Id == p.Region.Id && goal.DistanceTo(p) <= 3;

    internal static bool MustStopAfterDetour(bool? result, bool unresolvedMovement, bool mandatory)
        => result == false && (unresolvedMovement || mandatory);

    internal static Position? RebaseAcknowledgedStart(WaypointPositions.MoveAttempt move,
        WaypointPositions.Sample accepted, long now, Func<Position, Position, bool> hasClearance)
    {
        if (!WaypointPositions.ConfirmsMove(move, accepted) || accepted.CommandSource is not { } source
            || source.Origin != "B021Source" || !ReferenceEquals(source.Session, move.Session)
            || source.Sequence <= move.Baseline || source.Sequence != accepted.Sequence - 1
            || source.Tick != accepted.Tick || now - source.Tick is < 0 or > 3000)
            return null;

        var position = source.Position;
        if (position.Region.Id != move.EngineStart.Region.Id && position.Region.Id != move.Goal.Region.Id)
            return null;
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.ZOffset)
            || position.DistanceTo(move.EngineStart) > 155 || position.DistanceTo(move.Goal) > 150)
            return null;
        return hasClearance(position, move.Goal) ? position : null;
    }

    internal static bool CanReleaseInterruptedPatrol(WaypointPositions.MoveAttempt move,
        WaypointPositions.Sample stop, WaypointPositions.Sample latestDestination, long acceptedSequence,
        long now, bool moving)
        => WaypointPositions.CanRecover(stop, move.Session, now, true, !moving, latestDestination)
        && stop.Sequence > Math.Max(move.Baseline, acceptedSequence)
        && (stop.Position.Region.Id == move.EngineStart.Region.Id || stop.Position.Region.Id == move.Goal.Region.Id)
        && stop.Position.DistanceTo(move.EngineStart) <= 155;

    private void RememberFailedGoal(Position goal, long now)
    {
        _failedGoals.RemoveAll(failed => failed.Until <= now);
        if (_failedGoals.Count == 4) _failedGoals.RemoveAt(0);
        _failedGoals.Add((goal, now + 15000));
    }

    internal static string ObserveOptional(WaypointPositions.MoveAttempt move, WaypointPositions.Sample accepted,
        WaypointPositions.Sample stopped, long now, bool moving, bool correcting)
    {
        if (!WaypointPositions.ConfirmsMove(move, accepted))
            return correcting ? "CorrectionPending" : "AcceptanceUnconfirmed";
        if (WaypointPositions.IsStoppedAfterMove(stopped, accepted, accepted, move.Session, now, true, moving))
        {
            if (stopped.Position.DistanceTo(move.EngineStart) > 155) return "CorrectionPending";
            return stopped.Position.Region.Id == move.Goal.Region.Id && stopped.Position.DistanceTo(move.Goal) <= 3
                ? "ArrivalObserved" : "StoppedOffGoal";
        }
        if (correcting) return "CorrectionPending";
        if (stopped != null && stopped.Sequence > move.Baseline
            && (stopped.Origin == "B021Source" && stopped.Sequence == accepted.Sequence - 1
                || stopped.Origin == "3028Source" && stopped.Sequence > accepted.Sequence))
        {
            var progress = new WaypointProgress(move.EngineStart, move.Goal, move.Baseline, move.Tick);
            if (progress.ObserveCompatibility(now, stopped.Position, stopped, move.Session, true, true, false, true)
                == "ServerPositionCorrection")
                return "CorrectionPending";
        }
        return "ProgressUnconfirmed";
    }

    internal static bool CanRetireObservedPatrol(WaypointPositions.MoveAttempt move, WaypointPositions.Sample accepted,
        WaypointPositions.Sample stop, Position currentSource, long now, bool moving, bool correcting)
        => move?.Kind == "Patrol" && !moving && !correcting && WaypointPositions.ConfirmsMove(move, accepted)
        && stop is { Origin: "B023StopPosition" } && ReferenceEquals(stop.Session, move.Session)
        && stop.Sequence > accepted.Sequence && stop.Tick >= accepted.Tick && now - stop.Tick > 3000
        && (stop.Position.Region.Id == move.EngineStart.Region.Id || stop.Position.Region.Id == move.Goal.Region.Id)
        && stop.Position.Region.Id == currentSource.Region.Id
        && stop.Position.WorldId == currentSource.WorldId && stop.Position.LayerId == currentSource.LayerId
        && float.IsFinite(stop.Position.ZOffset) && Math.Abs(stop.Position.ZOffset - currentSource.ZOffset) <= .1
        && stop.Position.DistanceTo(currentSource) <= .1 && stop.Position.DistanceTo(move.EngineStart) <= 155;

    internal bool HasUnsettledMovement => _optionalMove != null;

    private static bool TryRecoverUnsettledPatrol(WaypointPositions.MoveAttempt move,
        WaypointPositions.MoveAttempt latest, Player player, Server owner, CancellationTokenSource run)
        => owner != null && move.Kind == "Patrol" && ReferenceEquals(move, latest) && !player.Movement.Moving
        && !player.InAction && player.Teleportation == null && !Bundles.Loop.SuppressTraining
        && !ItemUseEvidence.HasPending(owner) && !PacketManager.HasPendingAction(owner)
        && Kernel.Bot.TryRecoverPatrol(run, owner);

    internal bool HoldUnsettledMovement()
    {
        if (ObstacleRecovery.TakeInterruptedLeg() is { } interrupted)
        {
            Kernel.Bot?.SetTrainingActionsAllowed(false);
            _optionalMove = interrupted.Move;
            _optionalPlayer = interrupted.Player;
            _optionalRun = interrupted.Run;
            _acceptedSequence = 0;
            _correctionSince = Environment.TickCount64;
            _awaitingRestartStop = true;
        }
        var move = _optionalMove;
        if (move == null) return false;
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        if (player == null || !ReferenceEquals(player, _optionalPlayer)
            || !ReferenceEquals(move.Session, proxy)
            || !ReferenceEquals(move.Connection, owner))
        {
            _optionalMove = null;
            return false;
        }
        Kernel.Bot.SetTrainingActionsAllowed(false);
        if (run?.IsCancellationRequested != false) return true;
        var now = Environment.TickCount64;
        var accepted = WaypointPositions.ReadDestination(player, proxy);
        var sample = WaypointPositions.Read(player, proxy);
        var latestMove = WaypointPositions.ReadMove(player, proxy, owner);
        if (_acceptedSequence == 0 && ReferenceEquals(latestMove, move) && WaypointPositions.ConfirmsMove(move, accepted))
            _acceptedSequence = accepted.Sequence;
        if (!ReferenceEquals(_optionalRun, run))
        {
            _optionalRun = run;
            _awaitingRestartStop = true;
            _correctionSince = now;
            WaypointPositions.Snapshot(player, proxy, owner, "InterruptedPatrol", "Await fresh stopped server position before Training", force: true);
        }
        if (_awaitingRestartStop)
        {
            var baseline = Math.Max(_acceptedSequence, latestMove?.Baseline ?? 0);
            if (_acceptedSequence != 0 && CanReleaseInterruptedPatrol(move, sample, accepted, baseline, now, player.Movement.Moving))
            {
                _optionalMove = null;
                RememberFailedGoal(move.Goal, now);
                WaypointPositions.Snapshot(player, proxy, owner, "InterruptedPatrolSettled", "Retire old Patrol without retrying it", force: true);
                return false;
            }
            if (now - _correctionSince >= 5000)
            {
                if (TryRecoverUnsettledPatrol(move, latestMove, player, owner, run)) return true;
                WaypointPositions.Snapshot(player, proxy, owner, "InterruptedPatrolStopUnconfirmed", "Stop Training; old Patrol still lacks a fresh stopped position", force: true);
                Kernel.Bot.StopRun(run);
            }
            return true;
        }
        if (_resyncSince == 0 && _correctionSince == 0 && !ReferenceEquals(latestMove, move))
        {
            _optionalMove = null;
            return false;
        }
        if (_acceptedSequence != 0 && accepted?.Sequence != _acceptedSequence && _correctionSince == 0 && _resyncSince == 0)
        {
            WaypointPositions.Snapshot(player, proxy, owner, "MovementSuperseded", "Release optional patrol observation");
            _optionalMove = null;
            return false;
        }
        var matchingDestination = accepted?.Sequence == _acceptedSequence ? accepted : null;
        if (!_checkedCommandSource && matchingDestination != null)
        {
            _checkedCommandSource = true;
            _acknowledgedStart = RebaseAcknowledgedStart(move, matchingDestination, now,
                (source, goal) => Kernel.EnableCollisionDetection && source.TryGetNavMeshTransform(out var from)
                    && goal.TryGetNavMeshTransform(out var to) && NavMeshManager.Raycast(from, to, NavMeshRaycastType.Move));
            if (_acknowledgedStart is Position corrected && corrected.DistanceTo(move.EngineStart) > 3)
                WaypointPositions.Snapshot(player, proxy, owner, "PatrolSourceRebased", "Validated the accepted segment from its B021 source", force: true);
            else if (_acknowledgedStart == null && matchingDestination.CommandSource is { } source
                && ObserveOptional(move, matchingDestination, source, now, player.Movement.Moving, false) == "CorrectionPending")
                _positionCorrection = true;
        }
        var observedMove = _acknowledgedStart is Position start ? move with { EngineStart = start } : move;
        var result = ObserveOptional(observedMove, matchingDestination,
            sample, now, player.Movement.Moving, _positionCorrection);
        _positionCorrection |= result == "CorrectionPending";
        if (result is "ArrivalObserved" or "StoppedOffGoal")
        {
            _optionalMove = null;
            if (result != "StoppedOffGoal") return false;
            RememberFailedGoal(move.Goal, now);
            WaypointPositions.Snapshot(player, proxy, owner, result, "Do not repeat the optional destination; check native detour");
            if (Bundles.Loop.SuppressTraining) return false;
            var detour = ObstacleRecovery.TryWalk(move.Goal, run.Token, out var unresolvedMovement, move);
            if (MustStopAfterDetour(detour, unresolvedMovement, mandatory: false)) Kernel.Bot.StopRun(run);
            return detour.HasValue;
        }
        if (result == "ProgressUnconfirmed")
        {
            // A late Training tick may still retire an accepted optional command.
            // Old stop evidence must never supply the start of a recovery move.
            if (ReferenceEquals(latestMove, move) && CanRetireObservedPatrol(observedMove, matchingDestination,
                sample, player.Movement.Source, now, player.Movement.Moving, _positionCorrection))
            {
                if (!ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), move)
                    || !ReferenceEquals(WaypointPositions.Read(player, proxy), sample)
                    || !ReferenceEquals(WaypointPositions.ReadDestination(player, proxy), matchingDestination)
                    || player.Movement.Moving)
                    return true;
                _optionalMove = null;
                RememberFailedGoal(move.Goal, now);
                WaypointPositions.Snapshot(player, proxy, owner, "PatrolStopObservedLate",
                    "Retire settled optional Patrol without using the old stop for a detour", force: true);
                return false;
            }
            if (move.Kind == "Patrol")
            {
                if (player.Movement.Moving)
                    _stationaryWithoutStopSince = 0;
                else if (_stationaryWithoutStopSince == 0)
                    _stationaryWithoutStopSince = now;
                if (_resyncSince != 0 || !player.Movement.Moving && _stationaryWithoutStopSince != 0
                    && now - move.Tick >= 12000 && now - _stationaryWithoutStopSince >= 5000)
                {
                    if (_resyncSince == 0)
                    {
                        _resyncSince = now;
                        WaypointPositions.Snapshot(player, proxy, owner, "PatrolResynchronizing",
                            "Pause Training actions and await authoritative movement evidence", force: true);
                    }
                    if (now - _resyncSince < 5000) return true;
                    if (!ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), move)
                        || !ReferenceEquals(WaypointPositions.Read(player, proxy), sample)
                        || !ReferenceEquals(WaypointPositions.ReadDestination(player, proxy), matchingDestination))
                        return true;
                    if (TryRecoverUnsettledPatrol(move, latestMove, player, owner, run)) return true;
                    WaypointPositions.Snapshot(player, proxy, owner, "PatrolResynchronizationUnavailable",
                        "Stop Training; authoritative stop unavailable and owned recovery not admitted", force: true);
                    Kernel.Bot.StopRun(run);
                    return true;
                }
            }
            if (!_waitingLogged && now - move.Tick >= 12000)
            {
                _waitingLogged = true;
                WaypointPositions.Snapshot(player, proxy, owner, result, "Defer another patrol; normal target selection remains available");
            }
            return false;
        }
        if (_correctionSince == 0) _correctionSince = now;
        if (now - _correctionSince >= 5000)
        {
            if (result == "AcceptanceUnconfirmed" && WaypointPositions.ConfirmsMove(move,
                WaypointPositions.ReadDestination(player, proxy)))
                return true;
            if (result == "AcceptanceUnconfirmed" && move.Kind == "Patrol" && move.MoveCallback == false
                && ReferenceEquals(latestMove, move) && !player.Movement.Moving && !player.InAction
                && player.Teleportation == null && !Bundles.Loop.SuppressTraining
                && !ItemUseEvidence.HasPending(owner) && !PacketManager.HasPendingAction(owner)
                && Kernel.Bot.TryRecoverPatrol(run, owner))
                return true;
            WaypointPositions.Snapshot(player, proxy, owner, result, "Stop Training; movement is unresolved", force: true);
            Kernel.Bot.StopRun(run);
        }
        return true;
    }

    internal void TryTrainingMove(Position goal, bool sleep, CancellationToken cancellation, string kind)
    {
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        var now = Environment.TickCount64;
        _failedGoals.RemoveAll(failed => failed.Until <= now);
        if (player == null || _optionalMove != null || cancellation.IsCancellationRequested
            || player.Movement.Moving || player.InAction || PacketManager.HasPendingAction(owner)
            || ItemUseEvidence.HasPending(owner)
            || _failedGoals.Exists(failed => RejectRecentGoal(goal, failed.Goal, failed.Until, now))) return;
        if (!CanWalkDirectly(player.Position, goal))
        {
            WaypointPositions.Snapshot(player, proxy, owner, $"NativeMoveBlocked:{kind}/{goal}", "No input sent");
            return;
        }
        var previous = WaypointPositions.ReadMove(player, proxy, owner)?.Generation;
        var run = Kernel.Bot?.TokenSource;
        Kernel.Bot?.SetTrainingActionsAllowed(false);
        player.MoveTo(goal, sleep, cancellation, kind, requireMatchedDestination: true);
        var move = WaypointPositions.ReadMove(player, proxy, owner);
        if (move?.Opcode == 0x7021 && move.Generation != previous)
        {
            _optionalMove = move;
            _optionalPlayer = player;
            _optionalRun = run;
            var accepted = WaypointPositions.ReadDestination(player, proxy);
            _acceptedSequence = WaypointPositions.ConfirmsMove(move, accepted) ? accepted.Sequence : 0;
            _correctionSince = 0;
            _stationaryWithoutStopSince = 0;
            _resyncSince = 0;
            _waitingLogged = false;
            _positionCorrection = false;
            _acknowledgedStart = null;
            _checkedCommandSource = false;
            _awaitingRestartStop = false;
        }
    }
    internal static bool CanWalkDirectly(Position source, Position destination)
        => !source.HasCollisionBetween(destination, NavMeshRaycastType.Move);

    internal LocalObstacleRecovery ObstacleRecovery { get; } = new();

    internal bool HandleObstacle(Position goal, bool mandatory = true)
    {
        var run = Kernel.Bot?.TokenSource;
        if (run?.IsCancellationRequested != false) return false;
        var now = Environment.TickCount64;
        if (!mandatory && _failedGoals.Exists(failed => RejectRecentGoal(goal, failed.Goal, failed.Until, now)))
            return true;
        var result = ObstacleRecovery.TryWalk(goal, run.Token, out var unresolvedMovement);
        if (MustStopAfterDetour(result, unresolvedMovement, mandatory))
            Kernel.Bot.StopRun(run);
        else if (result == false)
        {
            RememberFailedGoal(goal, Environment.TickCount64);
            Log.Notify("[Movement] Optional centre detour unavailable; continue Training without repeating this goal.");
        }
        return result.HasValue;
    }

    internal bool HandleTargetObstacle(SpawnedEntity target)
    {
        var run = Kernel.Bot?.TokenSource;
        if (run?.IsCancellationRequested != false || Bundles.Loop.SuppressTraining) return false;
        var result = ObstacleRecovery.TryWalk(target.Position, run.Token, out var unresolvedMovement);
        if (!result.HasValue) return false;
        if (result.Value) return true;
        if (run.IsCancellationRequested || !ReferenceEquals(run, Kernel.Bot.TokenSource)) return true;
        if (MustStopAfterDetour(result, unresolvedMovement, mandatory: false))
            Kernel.Bot.StopRun(run);
        else
        {
            Bundles.Target.SkipStalledTarget(target.UniqueId, "NoSafeDetour", target);
        }
        return true;
    }
    /// <summary>
    ///     Gets or sets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public MovementConfig Config { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [last entity was behind obstacle].
    ///     Used to move around even though the player is being attacked.
    /// </summary>
    /// <value>
    ///     <c>true</c> if [last entity was behind obstacle]; otherwise, <c>false</c>.
    /// </value>
    public bool LastEntityWasBehindObstacle { get; set; }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (!Kernel.Bot.Running || !Game.Ready || Game.Player == null) return;
        var cancellation = Kernel.Bot.TokenSource?.Token ?? CancellationToken.None;
        if (cancellation.IsCancellationRequested) return;
        if (Game.SelectedEntity != null && !LastEntityWasBehindObstacle)
            return;

        var playerUnderAttack = SpawnManager.Any<SpawnedMonster>(m =>
            m.AttackingPlayer && Container.Bot.Area.IsInSight(m)
        );
        if (playerUnderAttack && !LastEntityWasBehindObstacle)
            return;

        if (Game.Player.Movement.Moving)
            return;

        if (
            PlayerConfig.Get("FunSro.Party.AlwaysFollowPartyMaster", false)
            && Game.Party.IsInParty
            && !Game.Party.IsLeader
        )
        {
            if (Game.Player.InAction)
                return;

            var player = Game.Party.Leader?.Player;
            if (player != null && player.Position.DistanceToPlayer() >= 10)
                TryTrainingMove(player.Position, true, cancellation, "PartyFollow");

            return;
        }

        var distance = Game.Player.Position.DistanceTo(Container.Bot.Area.Position);
        var clearToCenter = CanWalkDirectly(Game.Player.Position, Container.Bot.Area.Position);

        //Go back if the player is out of the radius
        if ((distance > Container.Bot.Area.Radius || (Config.WalkToCenter && distance > 3))
            && !clearToCenter && HandleObstacle(Container.Bot.Area.Position, mandatory: distance > Container.Bot.Area.Radius))
            return;
        if ((distance > Container.Bot.Area.Radius || (Config.WalkToCenter && distance > 3)) && clearToCenter)
        {
            Log.Status("Walking to center");
            TryTrainingMove(Container.Bot.Area.Position, true, cancellation, "CampCenter");

            return;
        }

        if (Config.WalkToCenter || _optionalMove != null)
            return;

        Log.Status("Walking around");

        //Find a not colliding position. Do it in a while loop to prevent the bot from processing it in the next cycle (tick).
        //This is how we can find our next position very fast instead of waiting for the next circle to come.
        var destination = Container.Bot.Area.GetRandomPosition();

        var attempt = 0;
        while ((!CanWalkDirectly(Game.Player.Position, destination)
            || _failedGoals.Exists(failed => RejectRecentGoal(destination, failed.Goal, failed.Until, Environment.TickCount64)))
            && distance < Container.Bot.Area.Radius)
        {
            if (cancellation.IsCancellationRequested || !Game.Ready) return;
            destination = Container.Bot.Area.GetRandomPosition();
            if (attempt++ > 3)
                break;

            Thread.Sleep(100);
        }

        if (Kernel.Bot.Running && Game.Ready)
            TryTrainingMove(destination, false, cancellation, "Patrol");
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new MovementConfig
        {
            WalkAround = PlayerConfig.Get("FunSro.Training.radioWalkAround", true),
            WalkToCenter = PlayerConfig.Get<bool>("FunSro.Training.radioCenter"),
        };
    }

    public void Stop()
    {
        LastEntityWasBehindObstacle = false;
        // Retain the optional movement fence across a manual or automatic Stop.
        // The next run settles it against the current server session before moving.
        _failedGoals.Clear();
    }
}
