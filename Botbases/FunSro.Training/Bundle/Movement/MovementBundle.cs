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
    private long _acceptedSequence, _correctionSince;
    private bool _waitingLogged;
    private readonly List<(Position Goal, long Until)> _failedGoals = new(4);

    internal static bool RejectRecentGoal(Position goal, Position? failed, long until, long now)
        => now < until && failed is Position p && goal.Region.Id == p.Region.Id && goal.DistanceTo(p) <= 3;

    internal static bool MustStopAfterDetour(bool? result, bool unresolvedMovement, bool mandatory)
        => result == false && (unresolvedMovement || mandatory);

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
            if (stopped.Origin == "3028Source" && !moving && ReferenceEquals(stopped.Session, move.Session)
                && now - stopped.Tick is >= 0 and <= 3000 && stopped.Position.Region.Id == move.Goal.Region.Id
                && stopped.Position.DistanceTo(move.Goal) <= 3)
                return "ProgressObservedNearGoal";
        }
        return "ProgressUnconfirmed";
    }

    internal bool HoldUnsettledMovement()
    {
        var move = _optionalMove;
        if (move == null) return false;
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        if (run?.IsCancellationRequested != false || player == null || !ReferenceEquals(player, _optionalPlayer)
            || !ReferenceEquals(move.Session, proxy)
            || !ReferenceEquals(move.Connection, owner)
            || (_correctionSince == 0 && !ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), move)))
        {
            _optionalMove = null;
            return false;
        }
        var now = Environment.TickCount64;
        var accepted = WaypointPositions.ReadDestination(player, proxy);
        if (_acceptedSequence == 0 && WaypointPositions.ConfirmsMove(move, accepted)) _acceptedSequence = accepted.Sequence;
        if (_acceptedSequence != 0 && accepted?.Sequence != _acceptedSequence && _correctionSince == 0)
        {
            WaypointPositions.Snapshot(player, proxy, owner, "MovementSuperseded", "Release optional patrol observation");
            _optionalMove = null;
            return false;
        }
        var sample = WaypointPositions.Read(player, proxy);
        var result = ObserveOptional(move, accepted?.Sequence == _acceptedSequence ? accepted : null,
            sample, now, player.Movement.Moving, _correctionSince != 0);
        if (result is "ArrivalObserved" or "ProgressObservedNearGoal" or "StoppedOffGoal")
        {
            _optionalMove = null;
            if (result != "StoppedOffGoal") return false;
            RememberFailedGoal(move.Goal, now);
            WaypointPositions.Snapshot(player, proxy, owner, result, "Do not repeat the optional destination; check native detour");
            if (Bundles.Loop.SuppressTraining) return false;
            var detour = ObstacleRecovery.TryWalk(move.Goal, run.Token, out var unresolvedMovement);
            if (MustStopAfterDetour(detour, unresolvedMovement, mandatory: false)) Kernel.Bot.StopRun(run);
            return detour.HasValue;
        }
        if (result == "ProgressUnconfirmed")
        {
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
        player.MoveTo(goal, sleep, cancellation, kind);
        var move = WaypointPositions.ReadMove(player, proxy, owner);
        if (move?.Opcode == 0x7021 && move.Generation != previous && !cancellation.IsCancellationRequested)
        {
            _optionalMove = move;
            _optionalPlayer = player;
            var accepted = WaypointPositions.ReadDestination(player, proxy);
            _acceptedSequence = WaypointPositions.ConfirmsMove(move, accepted) ? accepted.Sequence : 0;
            _correctionSince = 0;
            _waitingLogged = false;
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
        if (_correctionSince == 0) { _optionalMove = null; _optionalPlayer = null; }
        _failedGoals.Clear();
    }
}
