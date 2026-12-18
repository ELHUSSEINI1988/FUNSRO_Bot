using System.Threading;
using FunSro.Core;
using System;
using System.Collections.Generic;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.NavMeshApi;
using FunSro.Training.Bundle.Loop;

namespace FunSro.Training.Bundle.Movement;

internal class MovementBundle : IBundle
{
    private WaypointPositions.MoveAttempt _optionalMove;
    private Player _optionalPlayer;
    private CancellationTokenSource _optionalRun;
    private Position? _acknowledgedStart;
    private long _acceptedSequence, _correctionSince, _stationaryWithoutStopSince, _resyncSince;
    private bool _waitingLogged, _positionCorrection, _checkedCommandSource, _awaitingRestartStop;
    private WaypointPositions.MoveAttempt _parkedPatrol;
    private long _parkedAcceptanceSequence, _parkedPositionSequence;
    private static readonly bool TraceTargetObstacle =
        Environment.GetEnvironmentVariable("FUNSRO_TRACE_TARGET_OBSTACLE") == "1";
    private (uint Target, RecoveryState State, string Decision, bool Selected) _lastTargetObstacleTrace;
    private long _lastTargetObstacleTraceTick;
    private readonly List<(Position Goal, long Until)> _failedGoals = new(4);

    // Task 3: Bounded corridor/edge memory to prevent repeated failed approaches
    private readonly Dictionary<CorridorKey, long> _failedCorridors = new(16);
    private readonly Dictionary<EdgeKey, long> _failedEdges = new(16);
    private const long CorridorMemoryTtlMs = 30000; // 30 seconds
    private const long EdgeMemoryTtlMs = 30000;
    private const float CorridorQuantization = 2f; // 2m grid for corridor keys
    private const float EdgeQuantization = 1f; // 1m grid for edge keys

    // Prospective obstacle detour state
    private List<Position> _detourWaypoints;
    private Position _detourOriginalGoal;
    private int _detourCurrentWaypointIndex;
    private string _detourKind;
    private long _detourStartedAt;
    private const int MaxDetourWaypoints = 10;
    private const long DetourTimeoutMs = 30000;

    // Proactive obstacle detection cache
    private Position _lastCorridorCheckStart;
    private Position _lastCorridorCheckGoal;
    private long _lastCorridorCheckTick;
    private bool _lastCorridorBlocked;
    private const long CorridorCacheTtlMs = 500;

    internal static bool RejectRecentGoal(Position goal, Position? failed, long until, long now)
        => now < until && failed is Position p && goal.Region.Id == p.Region.Id && goal.DistanceTo(p) <= 3;

    // Task 3: Corridor/Edge memory keys (quantized to avoid floating-point exactness issues)
    private readonly struct CorridorKey : IEquatable<CorridorKey>
    {
        public readonly ushort Region;
        public readonly int X1, Y1, X2, Y2;

        public CorridorKey(Position a, Position b, float quantization)
        {
            Region = a.Region.Id;
            X1 = (int)MathF.Round(a.X / quantization);
            Y1 = (int)MathF.Round(a.Y / quantization);
            X2 = (int)MathF.Round(b.X / quantization);
            Y2 = (int)MathF.Round(b.Y / quantization);
            // Normalize order so A->B and B->A are the same key
            if (X1 > X2 || (X1 == X2 && Y1 > Y2))
            {
                (X1, Y1, X2, Y2) = (X2, Y2, X1, Y1);
            }
        }

        public bool Equals(CorridorKey other)
            => Region == other.Region && X1 == other.X1 && Y1 == other.Y1 && X2 == other.X2 && Y2 == other.Y2;

        public override bool Equals(object obj) => obj is CorridorKey k && Equals(k);
        public override int GetHashCode() => HashCode.Combine(Region, X1, Y1, X2, Y2);
    }

    private readonly struct EdgeKey : IEquatable<EdgeKey>
    {
        public readonly ushort Region;
        public readonly int X, Y;
        public readonly int DirX, DirY; // Normalized direction (8-way)

        public EdgeKey(Position from, Position to, float quantization)
        {
            Region = from.Region.Id;
            X = (int)MathF.Round(from.X / quantization);
            Y = (int)MathF.Round(from.Y / quantization);
            var dx = MathF.Sign(to.X - from.X);
            var dy = MathF.Sign(to.Y - from.Y);
            DirX = dx == 0 ? 0 : dx > 0 ? 1 : -1;
            DirY = dy == 0 ? 0 : dy > 0 ? 1 : -1;
        }

        public bool Equals(EdgeKey other)
            => Region == other.Region && X == other.X && Y == other.Y && DirX == other.DirX && DirY == other.DirY;

        public override bool Equals(object obj) => obj is EdgeKey k && Equals(k);
        public override int GetHashCode() => HashCode.Combine(Region, X, Y, DirX, DirY);
    }

    private void PruneCorridorMemory(long now)
    {
        var keysToRemove = new List<CorridorKey>();
        foreach (var kvp in _failedCorridors)
            if (now - kvp.Value >= CorridorMemoryTtlMs) keysToRemove.Add(kvp.Key);
        foreach (var key in keysToRemove) _failedCorridors.Remove(key);

        var edgeKeysToRemove = new List<EdgeKey>();
        foreach (var kvp in _failedEdges)
            if (now - kvp.Value >= EdgeMemoryTtlMs) edgeKeysToRemove.Add(kvp.Key);
        foreach (var key in edgeKeysToRemove) _failedEdges.Remove(key);
    }

    private bool IsCorridorFailed(Position a, Position b, long now)
    {
        if (a.Region.Id != b.Region.Id) return false;
        var key = new CorridorKey(a, b, CorridorQuantization);
        return _failedCorridors.TryGetValue(key, out var until) && now < until;
    }

    private bool IsEdgeFailed(Position from, Position to, long now)
    {
        var key = new EdgeKey(from, to, EdgeQuantization);
        return _failedEdges.TryGetValue(key, out var until) && now < until;
    }

    private void RememberFailedCorridor(Position a, Position b, long now)
    {
        if (a.Region.Id != b.Region.Id) return;
        var key = new CorridorKey(a, b, CorridorQuantization);
        _failedCorridors[key] = now + CorridorMemoryTtlMs;
    }

    private void RememberFailedEdge(Position from, Position to, long now)
    {
        var key = new EdgeKey(from, to, EdgeQuantization);
        _failedEdges[key] = now + EdgeMemoryTtlMs;
    }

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

    internal static bool HasPatrolRebaseClearance(Position source, Position goal)
        => !Kernel.EnableCollisionDetection
            || source.TryGetNavMeshTransform(out var from) && goal.TryGetNavMeshTransform(out var to)
            && NavMeshManager.Raycast(from, to, NavMeshRaycastType.Move);

    internal static bool CanReleaseInterruptedPatrol(WaypointPositions.MoveAttempt move,
        WaypointPositions.Sample stop, WaypointPositions.Sample latestDestination, long acceptedSequence,
        long now, bool moving, Position? currentPosition = null)
        => WaypointPositions.CanRecover(stop, move.Session, now, true, !moving, latestDestination)
        && stop.Sequence > Math.Max(move.Baseline, acceptedSequence)
        && (stop.Position.Region.Id == move.EngineStart.Region.Id || stop.Position.Region.Id == move.Goal.Region.Id)
        && stop.Position.DistanceTo(move.EngineStart) <= 155
        || currentPosition.HasValue && !moving
            && stop is { Origin: "B021Source" } && stop.Sequence == acceptedSequence
            && currentPosition.Value.Region.Id == move.Goal.Region.Id
            && currentPosition.Value.DistanceTo(move.Goal) <= 3;

    // A parked Patrol never had a matching acceptance, so its stop can never satisfy the
    // 3-second freshness window. The last server stop is still authoritative evidence:
    // once it is settled and the native engine agrees with it, the old move can retire.
    internal static bool CanRecoverParkedPatrol(WaypointPositions.MoveAttempt move, WaypointPositions.Sample stop,
        long now, bool moving, Position position)
        => move?.Kind == "Patrol" && !moving && stop is { Origin: "B023StopPosition" }
        && ReferenceEquals(stop.Session, move.Session) && stop.Sequence > move.Baseline
        && stop.Tick <= now && now - stop.Tick >= 3000
        && (stop.Position.Region.Id == move.EngineStart.Region.Id || stop.Position.Region.Id == move.Goal.Region.Id)
        && float.IsFinite(stop.Position.ZOffset)
        && stop.Position.DistanceTo(move.EngineStart) <= 155
        && position.Region.Id == stop.Position.Region.Id && position.DistanceTo(stop.Position) <= 3;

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
            if (progress.ObserveCompatibility(now, stopped.Position, stopped, accepted, move.Session, true, true, false, true)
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
    internal bool ParkedPatrol => _parkedPatrol != null;

    internal static bool CanSettleNativePatrol(WaypointPositions.MoveAttempt move,
        WaypointPositions.Sample accepted, WaypointPositions.Sample sample, Position position,
        Position? acknowledgedStart, long now, float speed, bool moving, bool blocked)
    {
        if (move.Kind != "Patrol" || moving || blocked
            || !WaypointPositions.ConfirmsMove(move, accepted) || sample == null
            || !ReferenceEquals(sample.Session, move.Session) || position.Region.Id != move.Goal.Region.Id
            || !(position.DistanceTo(move.Goal) <= .75))
            return false;

        if (sample.Origin == "3028Source" && sample.Sequence > accepted.Sequence)
            return sample.Tick >= accepted.Tick && sample.Tick <= now && now - sample.Tick <= 3000
                && sample.Position.Region.Id == move.Goal.Region.Id && sample.Position.DistanceTo(move.Goal) <= .75;

        // A matched and rebased ordinary walk can finish on the native motor.
        // This retires the optional command; it cannot supply a server fix for a detour.
        if (acknowledgedStart is not Position start) return false;
        var distance = start.DistanceTo(move.Goal);
        return ReferenceEquals(sample, accepted.CommandSource) && float.IsFinite(speed) && speed > 0
            && double.IsFinite(distance) && now - accepted.Tick >= distance / (speed * .1) * 1000 + 1000;
    }

    internal static bool HasNewParkedPatrolEvidence(WaypointPositions.Sample accepted,
        WaypointPositions.Sample position, object session, long parkedAcceptance, long parkedPosition)
        => (accepted != null && ReferenceEquals(accepted.Session, session) && accepted.Sequence > parkedAcceptance)
            || (position != null && ReferenceEquals(position.Session, session) && position.Sequence > parkedPosition);

    internal static bool ParkedPatrolStopDue(long resyncSince, long stationarySince, long now)
        => resyncSince != 0 && now - resyncSince >= 60_000
            && stationarySince != 0 && now - stationarySince >= 5_000;

    private bool ParkPatrol(WaypointPositions.MoveAttempt move, WaypointPositions.Sample accepted,
        WaypointPositions.Sample sample, Player player, Proxy proxy, Server owner, long now)
    {
        if (ReferenceEquals(_parkedPatrol, move)) return true;
        _parkedPatrol = move;
        _parkedAcceptanceSequence = accepted?.Sequence ?? 0;
        _parkedPositionSequence = sample?.Sequence ?? 0;
        Log.Status("Patrol paused: waiting for a reliable server position");
        WaypointPositions.Snapshot(player, proxy, owner, "PatrolPositionUnresolved",
            $"Keep current connection and movement fence; accepted={accepted?.Sequence}; "
            + $"source={sample?.Origin}#{sample?.Sequence}; rebased={_acknowledgedStart.HasValue}; "
            + $"correction={_positionCorrection}; moving={player.Movement.Moving}; "
            + $"speed={player.ActualSpeed:0.0}; goalDistance={player.Position.DistanceTo(move.Goal):0.0}; "
            + $"engineRegion={player.Position.Region.Id}; goalRegion={move.Goal.Region.Id}; "
            + $"elapsedAfterAcceptanceMs={now - accepted?.Tick}; pendingAction={PacketManager.HasPendingAction(owner)}; "
            + $"pendingItem={ItemUseEvidence.HasPending(owner)}; inAction={player.InAction}; "
            + $"returnPending={Bundles.Loop.SuppressTraining}; interrupted={_awaitingRestartStop}", force: true);
        return true;
    }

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
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        if (_optionalMove == null && WaypointPositions.ReadMove(player, proxy, owner) is { Kind: "TownConnector" } connector)
        {
            var connectorAcceptance = WaypointPositions.ReadDestination(player, proxy);
            var stopped = WaypointPositions.Read(player, proxy);
            if (WaypointPositions.ConfirmsMove(connector, connectorAcceptance) && stopped?.Sequence > connectorAcceptance.Sequence
                && stopped.Origin == "B023StopPosition" && ReferenceEquals(stopped.Session, proxy)
                && stopped.Position.Region.Id == connector.Goal.Region.Id
                && float.IsFinite(stopped.Position.ZOffset)
                && stopped.Position.DistanceTo(connector.EngineStart) <= 155 && !player.Movement.Moving)
                return false;
            Kernel.Bot.SetTrainingActionsAllowed(false);
            Kernel.Bot.StopRun(run);
            return true;
        }
        var move = _optionalMove;
        if (move == null) return false;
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
        if (_parkedPatrol != null)
        {
            if (!ReferenceEquals(_parkedPatrol, move))
                _parkedPatrol = null;
            else if (WaypointPositions.ConfirmsMove(move, accepted))
            {
                if (!HasNewParkedPatrolEvidence(accepted, sample, proxy,
                    _parkedAcceptanceSequence, _parkedPositionSequence))
                {
                    if (player.Movement.Moving)
                        _stationaryWithoutStopSince = 0;
                    else if (_stationaryWithoutStopSince == 0)
                        _stationaryWithoutStopSince = now;

                    // Preserve the observation window for late evidence without extending it
                    // on repeated ticks or when the same Patrol is parked again.
                    if (ReferenceEquals(_optionalRun, run)
                        && ParkedPatrolStopDue(_resyncSince, _stationaryWithoutStopSince, now)
                        && ReferenceEquals(latestMove, move)
                        && ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), move)
                        && ReferenceEquals(WaypointPositions.Read(player, proxy), sample)
                        && ReferenceEquals(WaypointPositions.ReadDestination(player, proxy), accepted)
                        && !player.Movement.Moving)
                    {
                        WaypointPositions.Snapshot(player, proxy, owner, "PatrolStopEvidenceTimeout",
                            "Stop Training; accepted Patrol still has no reliable settlement. Keep the movement fence",
                            force: true);
                        Kernel.Bot.StopRun(run);
                    }
                    return true;
                }

                _parkedPatrol = null;
                Log.Notify("[Movement] Parked Patrol received new movement evidence; reevaluating settlement.");
            }
            else
            {
                var newerDestination = accepted != null && ReferenceEquals(accepted.Session, proxy)
                    && accepted.Origin == "B021DestinationAccepted"
                    && accepted.Sequence > Math.Max(move.Baseline, _acceptedSequence);
                if (!newerDestination && !CanRecoverParkedPatrol(move, sample, now, player.Movement.Moving, player.Position))
                    return true;

                _optionalMove = null;
                _parkedPatrol = null;
                RememberFailedGoal(move.Goal, now);
                WaypointPositions.Snapshot(player, proxy, owner, "PatrolPositionRecovered",
                    "Resume Training from authoritative server evidence; the old destination is excluded", force: true);
                return false;
            }
        }
        if (!ReferenceEquals(_optionalRun, run))
        {
            _optionalRun = run;
            _awaitingRestartStop = true;
            _waitingLogged = false;
            _correctionSince = now;
            WaypointPositions.Snapshot(player, proxy, owner, "InterruptedPatrol", "Await fresh stopped server position before Training", force: true);
        }
        if (_awaitingRestartStop)
        {
            var baseline = Math.Max(_acceptedSequence, latestMove?.Baseline ?? 0);
            if (_acceptedSequence != 0 && CanReleaseInterruptedPatrol(move, sample, accepted, baseline, now, player.Movement.Moving, player.Position))
            {
                _optionalMove = null;
                RememberFailedGoal(move.Goal, now);
                WaypointPositions.Snapshot(player, proxy, owner, "InterruptedPatrolSettled", "Retire old Patrol without retrying it", force: true);
                return false;
            }
            if (now - _correctionSince >= 5000)
            {
                if (move.Kind == "Patrol")
                {
                    if (!_waitingLogged)
                    {
                        _waitingLogged = true;
                        Log.Status("Waiting for the previous Patrol to settle");
                        WaypointPositions.Snapshot(player, proxy, owner, "InterruptedPatrolWaiting",
                            "Wait for a server stop before independently evaluating recovery; no new movement", force: true);
                    }
                    // Age the observation from this run's first check, never from the old submission.
                    if (now - _correctionSince < 60_000) return true;
                    if (!ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), move)
                        || !ReferenceEquals(WaypointPositions.Read(player, proxy), sample)
                        || !ReferenceEquals(WaypointPositions.ReadDestination(player, proxy), accepted))
                        return true;
                    return ParkPatrol(move, accepted, sample, player, proxy, owner, now);
                }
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
            // With collision detection disabled the native engine never validated the accepted segment,
            // so a clear navmesh ray cannot be required here. RebaseAcknowledgedStart already bounds the
            // source by sequence, age and distance, which keeps the correction anchored to real evidence.
            _acknowledgedStart = RebaseAcknowledgedStart(move, matchingDestination, now, HasPatrolRebaseClearance);
            if (_acknowledgedStart is Position corrected && corrected.DistanceTo(move.EngineStart) > 3)
                WaypointPositions.Snapshot(player, proxy, owner, "PatrolSourceRebased", "Rebased the accepted segment from its B021 source", force: true);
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
            if (_detourWaypoints != null)
            {
                RememberFailedGoal(_detourOriginalGoal, now);
                ClearDetourState();
            }
            if (ReferenceEquals(_parkedPatrol, move))
            {
                WaypointPositions.Snapshot(player, proxy, owner, "PatrolPositionRecovered",
                    "Resume from the new server stop and exclude the old destination", force: true);
                return false;
            }
            WaypointPositions.Snapshot(player, proxy, owner, result, "Do not repeat the optional destination; check native detour");
            if (Bundles.Loop.SuppressTraining) return false;
            var detour = ObstacleRecovery.TryWalk(move.Goal, run.Token, out var unresolvedMovement, move);
            if (MustStopAfterDetour(detour, unresolvedMovement, mandatory: false)) Kernel.Bot.StopRun(run);
            return detour.HasValue;
        }
        if (result == "ProgressUnconfirmed" || result == "CorrectionPending" && sample?.Origin == "3028Source")
        {
            if (ReferenceEquals(latestMove, move) && CanSettleNativePatrol(move, matchingDestination, sample,
                player.Position, _acknowledgedStart, now, player.ActualSpeed, player.Movement.Moving,
                player.InAction || player.Teleportation != null || Bundles.Loop.SuppressTraining
                    || PacketManager.HasPendingAction(owner)))
            {
                if (!ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), move)
                    || !ReferenceEquals(WaypointPositions.Read(player, proxy), sample)
                    || !ReferenceEquals(WaypointPositions.ReadDestination(player, proxy), matchingDestination)
                    || player.Movement.Moving || run.IsCancellationRequested)
                    return true;
                _optionalMove = null;
                RememberFailedGoal(move.Goal, now);
                WaypointPositions.Snapshot(player, proxy, owner, "PatrolSettledLocally",
                    "Resume Training; native motor completion is estimated, not a server stop", force: true);
                return false;
            }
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
                    return ParkPatrol(move, matchingDestination, sample, player, proxy, owner, now);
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
            if (move.Kind == "Patrol")
                return ParkPatrol(move, matchingDestination, sample, player, proxy, owner, now);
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
                || ItemUseEvidence.BlocksTrainingMovement(owner)
                || _failedGoals.Exists(failed => RejectRecentGoal(goal, failed.Goal, failed.Until, now))) return;

            // Check if we're already executing a prospective detour
            if (_detourWaypoints != null && _detourCurrentWaypointIndex < _detourWaypoints.Count)
            {
                ExecuteNextDetourWaypoint(goal, cancellation);
                return;
            }

            if (!CanWalkDirectly(player.Position, goal))
            {
                // For Patrol and other movement kinds, attempt prospective obstacle detour.
                if (kind == "Patrol" || kind == "CampCenter" || kind == "PartyFollow")
                {
                    if (TryPlanProspectiveDetour(player, proxy, owner, goal, cancellation, kind, out var detourSteps, out var plan))
                    {
                        // Start executing the detour
                        _detourWaypoints = detourSteps;
                        _detourOriginalGoal = goal;
                        _detourCurrentWaypointIndex = 0;
                        _detourKind = kind;
                        _detourStartedAt = now;
                        WaypointPositions.Snapshot(player, proxy, owner, $"ProspectiveDetour:{kind}/{goal}", $"Planned {plan} with {detourSteps.Count} waypoints");
                        ExecuteNextDetourWaypoint(goal, cancellation);
                        return;
                    }
                    // No safe detour found
                    WaypointPositions.Snapshot(player, proxy, owner, $"ProspectiveDetourFailed:{kind}/{goal}", "No safe detour found");
                    RememberFailedGoal(goal, now);
                    return;
                }
                else
                {
                    WaypointPositions.Snapshot(player, proxy, owner, $"NativeMoveBlocked:{kind}/{goal}", "No input sent");
                    return;
                }
            }

            // Clear any stale detour state
            ClearDetourState();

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

    /// <summary>
    /// Checks if the forward corridor to the goal is blocked, using cached results
    /// to avoid excessive raycasts when geometry hasn't changed.
    /// </summary>
    private bool IsCorridorBlocked(Position start, Position goal)
    {
        if (!Kernel.EnableCollisionDetection) return false;
        
        var now = Environment.TickCount64;
        
        // Check cache validity
        if (now - _lastCorridorCheckTick < CorridorCacheTtlMs
            && _lastCorridorCheckStart.Region.Id == start.Region.Id
            && _lastCorridorCheckStart.DistanceTo(start) < 1f
            && _lastCorridorCheckGoal.Region.Id == goal.Region.Id
            && _lastCorridorCheckGoal.DistanceTo(goal) < 1f)
        {
            return _lastCorridorBlocked;
        }
        
        // Perform corridor check with adaptive clearance
        var distance = start.DistanceTo(goal);
        var clearance = MathF.Min(1.5f, MathF.Max(0.5f, (float)distance * 0.05f)); // Adaptive: 0.5-1.5m based on distance
        
        bool blocked = start.HasCollisionBetween(goal, NavMeshRaycastType.Move);
        
        // Update cache
        _lastCorridorCheckStart = start;
        _lastCorridorCheckGoal = goal;
        _lastCorridorCheckTick = now;
        _lastCorridorBlocked = blocked;
        
        return blocked;
    }

    internal static Position ProspectiveDetourOrigin(Position current, WaypointPositions.Sample stop,
        WaypointPositions.Sample accepted, object session, long now, bool moving)
        => WaypointPositions.CanRecover(stop, session, now, true, !moving, accepted)
            ? stop.Position : current;

private bool TryPlanProspectiveDetour(Player player, Proxy proxy, Server owner, Position goal, CancellationToken cancellation, string kind, out List<Position> steps, out string plan)
        {
            steps = null;
            plan = "NoSafeProspectiveDetour";
            var now = Environment.TickCount64;
            var start = ProspectiveDetourOrigin(player.Position, WaypointPositions.Read(player, proxy),
                WaypointPositions.ReadDestination(player, proxy), proxy, now, player.Movement.Moving);
            var distance = start.DistanceTo(goal);
            if (start.Region.IsDungeon || goal.Region.IsDungeon || !double.IsFinite(distance)
                || distance < 2 || distance > 60 || cancellation.IsCancellationRequested)
                return false;

            PruneCorridorMemory(now);

            // Try prospective detour using AutoRoutePathfinder
            if (AutoRoutePathfinder.TryBuildObstacleDetour(start, goal, cancellation, out steps, out plan))
            {
                if (steps != null && steps.Count >= 2 && steps.Count <= MaxDetourWaypoints)
                {
                    // Validate corridors and edges against memory
                    var previous = start;
                    bool valid = true;
                    foreach (var step in steps)
                    {
                        if (IsCorridorFailed(previous, step, now) || IsEdgeFailed(previous, step, now))
                        {
                            valid = false;
                            break;
                        }
                        previous = step;
                    }
                    // Also check final leg to goal
                    if (valid && (IsCorridorFailed(previous, goal, now) || IsEdgeFailed(previous, goal, now)))
                        valid = false;

                    if (valid)
                    {
                        Log.Notify($"[Movement] Prospective detour planned for {kind}: {plan} with {steps.Count} waypoints from {start.X:0.0},{start.Y:0.0} to {goal.X:0.0},{goal.Y:0.0}");
                        return true;
                    }
                    Log.Notify($"[Movement] Prospective detour rejected by corridor/edge memory: {plan}");
                }
            }
            return false;
        }

private void ExecuteNextDetourWaypoint(Position originalGoal, CancellationToken cancellation)
        {
            var player = Game.Player;
            var proxy = Kernel.Proxy;
            var owner = proxy?.Server;
            if (player == null || proxy == null || owner == null || cancellation.IsCancellationRequested)
            {
                ClearDetourState();
                return;
            }

            // Check for timeout
            if (Environment.TickCount64 - _detourStartedAt > DetourTimeoutMs)
            {
                Log.Warn($"[Movement] Detour timeout after {DetourTimeoutMs}ms, clearing detour state");
                ClearDetourState();
                RememberFailedGoal(_detourOriginalGoal, Environment.TickCount64);
                return;
            }

            if (_detourCurrentWaypointIndex >= _detourWaypoints.Count)
            {
                // All waypoints executed, try to move to original goal
                Log.Notify($"[Movement] Detour waypoints complete, attempting original goal {_detourOriginalGoal}");
                ClearDetourState();
                TryTrainingMove(_detourOriginalGoal, true, cancellation, _detourKind);
                return;
            }

            var nextWaypoint = _detourWaypoints[_detourCurrentWaypointIndex];
            var now = Environment.TickCount64;
            PruneCorridorMemory(now);

            // Validate waypoint is still reachable
            var currentPos = player.Position;
            if (currentPos.HasCollisionBetween(nextWaypoint, NavMeshRaycastType.Move))
            {
                // Remember this failed corridor and edge
                RememberFailedCorridor(currentPos, nextWaypoint, now);
                RememberFailedEdge(currentPos, nextWaypoint, now);
                Log.Notify($"[Movement] Detour waypoint {_detourCurrentWaypointIndex} blocked, remembering failed corridor/edge, replanning from {currentPos}");
                ClearDetourState();
                // Replan from current position
                if (TryPlanProspectiveDetour(player, proxy, owner, _detourOriginalGoal, cancellation, _detourKind, out var newSteps, out var newPlan))
                {
                    _detourWaypoints = newSteps;
                    _detourCurrentWaypointIndex = 0;
                    _detourStartedAt = Environment.TickCount64;
                    WaypointPositions.Snapshot(player, proxy, owner, $"DetourReplan:{_detourKind}/{_detourOriginalGoal}", $"Replanned {newPlan} with {newSteps.Count} waypoints");
                    ExecuteNextDetourWaypoint(originalGoal, cancellation);
                }
                else
                {
                    RememberFailedGoal(_detourOriginalGoal, Environment.TickCount64);
                }
                return;
            }

            var previous = WaypointPositions.ReadMove(player, proxy, owner)?.Generation;
            Kernel.Bot?.SetTrainingActionsAllowed(false);
            bool moved = player.MoveTo(nextWaypoint, false, cancellation, $"Detour{_detourKind}", requireMatchedDestination: true);
            var move = WaypointPositions.ReadMove(player, proxy, owner);

            if (move?.Opcode == 0x7021 && move.Generation != previous)
            {
                _optionalMove = move;
                _optionalPlayer = player;
                _optionalRun = Kernel.Bot?.TokenSource;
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

                Log.Notify($"[Movement] Submitted detour waypoint {_detourCurrentWaypointIndex + 1}/{_detourWaypoints.Count}: {nextWaypoint.X:0.0},{nextWaypoint.Y:0.0}");
                _detourCurrentWaypointIndex++;
            }
            else
            {
                Log.Warn($"[Movement] Failed to submit detour waypoint {_detourCurrentWaypointIndex + 1}");
                ClearDetourState();
                RememberFailedGoal(_detourOriginalGoal, Environment.TickCount64);
            }
        }

    private void ClearDetourState()
    {
        _detourWaypoints = null;
        _detourOriginalGoal = default;
        _detourCurrentWaypointIndex = 0;
        _detourKind = null;
        _detourStartedAt = 0;
    }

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
        else if (result == null && mandatory)
        {
            // Obstacle recovery not applicable (e.g., no prior settled move), but this is a mandatory return.
            // Use prospective detour planning instead of direct move.
            Log.Notify($"[Movement] Obstacle recovery not applicable for mandatory return to {goal}; planning prospective detour.");
            TryTrainingMove(goal, true, run.Token, "CampCenter");
            return true;
        }
        return result.HasValue;
    }

    internal bool HandleTargetObstacle(SpawnedEntity target)
    {
        bool Report(bool handled, string decision, bool unresolved = false)
        {
            if (!TraceTargetObstacle) return handled;

            var outcome = ObstacleRecovery.LastOutcome;
            var selected = ReferenceEquals(Game.SelectedEntity, target);
            var key = (target.UniqueId, outcome.State, decision, selected);
            var now = Environment.TickCount64;
            if (key == _lastTargetObstacleTrace && now - _lastTargetObstacleTraceTick < 10_000)
                return handled;

            _lastTargetObstacleTrace = key;
            _lastTargetObstacleTraceTick = now;
            Log.Notify($"[TargetObstacle] uid={target.UniqueId}; handled={handled}; state={outcome.State}; "
                + $"decision={decision}; selected={selected}; unresolved={unresolved || outcome.MovementOutstanding}; "
                + $"evidence={outcome.FailureEvidence}");
            return handled;
        }

        var run = Kernel.Bot?.TokenSource;
        if (run?.IsCancellationRequested != false || Bundles.Loop.SuppressTraining) return false;

        // Proactive collision check before attempting recovery
        var player = Game.Player;
        if (player != null)
        {
            var proactive = ObstacleRecovery.ProactiveCheckBlocked(player.Position, target.Position);
            if (proactive == true)
            {
                Log.Notify("[Movement] Proactive collision detected for target " + target.UniqueId + "; entering recovery.");
            }
        }

        // Orbit detection using current position evidence
        if (player != null)
        {
            if (ObstacleRecovery.DetectOrbit(player.Position, target.Position, Environment.TickCount64, out var orbitReason))
            {
                Log.Notify("[Movement] " + orbitReason + " for target " + target.UniqueId + "; attempting recovery.");
                ObstacleRecovery.ResetOrbitTracking();

                // Attempt recovery via existing TryWalk (which includes backtracking and detour)
                var recoveryResult = ObstacleRecovery.TryWalk(target.Position, run.Token, out var orbitUnresolvedMovement);
                if (recoveryResult == true)
                {
                    Log.Notify("[Movement] Recovery succeeded for target " + target.UniqueId + "; resuming chase.");
                    return Report(true, "OrbitRecovered");
                }
                if (run.IsCancellationRequested || !ReferenceEquals(run, Kernel.Bot.TokenSource))
                    return Report(true, "RunChanged", orbitUnresolvedMovement);
                if (MustStopAfterDetour(recoveryResult, orbitUnresolvedMovement, mandatory: false))
                {
                    Kernel.Bot.StopRun(run);
                    return Report(true, "StoppedAfterOrbit", orbitUnresolvedMovement);
                }
                Bundles.Target.SkipStalledTarget(target.UniqueId, "OrbitRecoveryFailed", target);
                return Report(true, "DeferredOrbitFailure", orbitUnresolvedMovement);
            }
        }

        var result = ObstacleRecovery.TryWalk(target.Position, run.Token, out var unresolvedMovement);
        if (!result.HasValue)
        {
            // Distinguish the classifier states that must NOT start a new movement.
            // PendingMovement: an outstanding move is still fenced; do not reprison.
            // Cancelled/InvalidSession/InvalidPositionEvidence/DeadlineExpired: no late movement.
            var state = ObstacleRecovery.LastOutcome.State;
            if (state == RecoveryState.PendingMovement || state == RecoveryState.Cancelled
                || state == RecoveryState.InvalidSession || state == RecoveryState.InvalidPositionEvidence
                || state == RecoveryState.DeadlineExpired)
            {
                Log.Debug("[Movement] Recovery outcome " + state + " for target " + target.UniqueId
                    + "; keeping movement fenced, no reposition.");
                return Report(true, "KeptRecoveryFence", unresolvedMovement);
            }
            // Only preflight geometry-unavailable (NoSafeGeometry) may use prospective reposition.
            var reposition = TryCombatReposition(target, run.Token, out var decision);
            return Report(reposition, decision, unresolvedMovement);
        }
        if (result.Value)
        {
            ObstacleRecovery.ResetOrbitTracking();
            return Report(true, "Recovered");
        }
        if (run.IsCancellationRequested || !ReferenceEquals(run, Kernel.Bot.TokenSource))
            return Report(true, "RunChanged", unresolvedMovement);
        if (MustStopAfterDetour(result, unresolvedMovement, mandatory: false))
        {
            Kernel.Bot.StopRun(run);
            return Report(true, "StoppedAfterDetour", unresolvedMovement);
        }
        Bundles.Target.SkipStalledTarget(target.UniqueId, "NoSafeDetour", target);
        return Report(true, "DeferredDetourFailure", unresolvedMovement);
    }

    private bool TryCombatReposition(SpawnedEntity target, CancellationToken cancellation, out string decision)
    {
        decision = "RepositionUnavailable";
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        if (player == null || proxy == null || owner == null || cancellation.IsCancellationRequested)
            return false;

        var targetPos = target.Position;
        var now = Environment.TickCount64;

        // Combat reposition only makes sense when player is within reasonable distance of target.
        // TryBuildObstacleDetour has a hard limit of 30 units. Use a slightly smaller threshold
        // to account for the firing position being offset from the target.
        var maxRepositionDistance = 25f;
        var authoritativeStart = WaypointPositions.ReadDestination(player, proxy)?.Position ?? player.Position;
        if (authoritativeStart.DistanceTo(targetPos) > maxRepositionDistance)
        {
            // Too far for combat reposition - let normal patrol/movement logic handle approach
            decision = "RepositionOutOfRange";
            return false;
        }

        // Check if we're already executing a prospective detour for this target
        if (_detourWaypoints != null && _detourCurrentWaypointIndex < _detourWaypoints.Count
            && _detourKind == "CombatReposition" && _detourOriginalGoal.DistanceTo(targetPos) <= 1)
        {
            ExecuteNextDetourWaypoint(targetPos, cancellation);
            decision = "ContinuedReposition";
            return true;
        }

        // Determine a safe firing position near the target
        var firingPosition = FindSafeFiringPosition(player, target, targetPos);
        if (firingPosition == null)
        {
            WaypointPositions.Snapshot(player, proxy, owner, $"CombatRepositionFailed:{targetPos}", "No safe firing position found near target");
            RememberFailedGoal(targetPos, now);
            Bundles.Target.SkipStalledTarget(target.UniqueId, "NoSafeCombatReposition", target);
            decision = "DeferredNoFiringPosition";
            return false;
        }

        // Plan a prospective detour to the safe firing position
        if (TryPlanProspectiveDetour(player, proxy, owner, firingPosition.Value, cancellation, "CombatReposition", out var detourSteps, out var plan))
        {
            _detourWaypoints = detourSteps;
            _detourOriginalGoal = firingPosition.Value;
            _detourCurrentWaypointIndex = 0;
            _detourKind = "CombatReposition";
            _detourStartedAt = now;
            WaypointPositions.Snapshot(player, proxy, owner, $"CombatReposition:{firingPosition.Value}", $"Planned {plan} with {detourSteps.Count} waypoints to firing position for target {target.UniqueId}");
            ExecuteNextDetourWaypoint(firingPosition.Value, cancellation);
            decision = "PlannedReposition";
            return true;
        }

        // No safe detour found - skip this target
        WaypointPositions.Snapshot(player, proxy, owner, $"CombatRepositionFailed:{targetPos}", "No safe detour to firing position");
        RememberFailedGoal(targetPos, now);
        Bundles.Target.SkipStalledTarget(target.UniqueId, "NoSafeCombatReposition", target);
        decision = "DeferredNoRepositionRoute";
        return false;
    }

private Position? FindSafeFiringPosition(Player player, SpawnedEntity target, Position targetPos)
        {
            // Get the maximum attack range from configured skills
            var maxRange = GetMaxAttackRange(player);
            if (maxRange <= 0) maxRange = 8; // Default fallback

            // Use authoritative player position if available
            var authoritativeStart = WaypointPositions.ReadDestination(player, Kernel.Proxy)?.Position ?? player.Position;

            // Check if current position already works
            if (authoritativeStart.DistanceTo(targetPos) <= maxRange &&
                !authoritativeStart.HasCollisionBetween(targetPos, NavMeshRaycastType.Move))
            {
                return authoritativeStart; // Already in range and clear
            }

            // Sample candidate positions around the target at attack range
            const int candidates = 8; // 8 directions
            const float angleStep = 360f / candidates;
            var bestPosition = (Position?)null;
            var bestScore = double.MaxValue;

            for (int i = 0; i < candidates; i++)
            {
                var angle = i * angleStep;
                var rad = angle * MathF.PI / 180f;
                var offsetX = MathF.Cos(rad) * maxRange * 0.85f; // Slightly inside max range
                var offsetY = MathF.Sin(rad) * maxRange * 0.85f;

                var candidate = new Position(
                    targetPos.X + offsetX,
                    targetPos.Y + offsetY,
                    targetPos.Region
                ) { ZOffset = targetPos.ZOffset };

                // Validate candidate: reachable, clear to target, not inside obstacle
                if (!candidate.TryGetNavMeshTransform(out _)) continue;
                if (candidate.HasCollisionBetween(targetPos, NavMeshRaycastType.Move)) continue;

                // Task 4: Do NOT reject based on direct collision from player to candidate.
                // Instead, verify a curved path exists via pathfinding.
                // The old check: if (authoritativeStart.HasCollisionBetween(candidate, NavMeshRaycastType.Move)) continue;
                // was causing false rejections when a curved path exists but direct line is blocked.

                // Phase 4: Verify pathfindable from player position using lightweight A* check
                // Try a quick local pathfind to ensure we can actually reach this firing position
                if (!AutoRoutePathfinder.TryBuildLocal(authoritativeStart, candidate, out _, out _))
                    continue;

                // Prefer positions closer to current position (shorter movement)
                var distance = authoritativeStart.DistanceTo(candidate);
                if (distance < bestScore)
                {
                    bestScore = distance;
                    bestPosition = candidate;
                }
            }

            return bestPosition;
        }

    private float GetMaxAttackRange(Player player)
    {
        var maxRange = 0f;
        if (player.Skills?.KnownSkills != null)
        {
            foreach (var skill in player.Skills.KnownSkills)
            {
                if (skill.Enabled && skill.Record != null)
                {
                    var range = skill.Record.Params.Count > 3 ? skill.Record.Params[3] / 10f : 0f;
                    if (range > maxRange) maxRange = range;
                }
            }
        }
        return maxRange;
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
        
        // Check for active detour continuation first
        if (_detourWaypoints != null && _detourCurrentWaypointIndex > 0 && _detourCurrentWaypointIndex < _detourWaypoints.Count)
        {
            var proxy = Kernel.Proxy;
            var owner = proxy?.Server;
            var player = Game.Player;
            if (player != null && proxy != null && owner != null)
            {
                var accepted = WaypointPositions.ReadDestination(player, proxy);
                var currentPos = WaypointPositions.Read(player, proxy);
                
                // Check if we've arrived at the last submitted waypoint (B023 confirmation)
                if (accepted != null && _acceptedSequence > 0 && accepted.Sequence >= _acceptedSequence)
                {
                    // Verify we're actually at the waypoint position
                    var lastWaypoint = _detourWaypoints[_detourCurrentWaypointIndex - 1];
                    if (currentPos != null && currentPos.Position.DistanceTo(lastWaypoint) <= 1.0)
                    {
                        Log.Notify($"[Movement] Detour waypoint {_detourCurrentWaypointIndex}/{_detourWaypoints.Count} confirmed at {lastWaypoint.X:0.0},{lastWaypoint.Y:0.0}");
                        _acceptedSequence = 0; // Reset to avoid re-triggering
                        ExecuteNextDetourWaypoint(_detourOriginalGoal, Kernel.Bot.TokenSource?.Token ?? CancellationToken.None);
                        return;
                    }
                }
                
                // Check for timeout/stuck
                if (Environment.TickCount64 - _detourStartedAt > DetourTimeoutMs)
                {
                    Log.Warn($"[Movement] Detour timeout in Invoke, clearing state");
                    ClearDetourState();
                    RememberFailedGoal(_detourOriginalGoal, Environment.TickCount64);
                }
            }
        }
        
        // A parked Patrol keeps the movement fence; Training may still fight in place.
        if (_parkedPatrol != null) return;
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
