using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;
using FunSro.Training.Bundle.Loop;

namespace FunSro.Training.Bundle.Movement;

internal sealed class LocalObstacleRecovery
{
    private readonly List<(Position Position, Position Goal, uint Target, long Tick, string Directions)> _attemptedSites = new(2);
    private CancellationTokenSource _run;
    private object _session;
    private long _recoveryEpisodeStart;
    private bool _recoveryEpisodeFailed;
    private Position _failedDestination;
    private readonly List<(Position Pos, long Tick)> _orbitHistory = new(64);
    private long _orbitEpisodeStart;
    private bool _orbitTrackingActive;
    private bool _hasFailedDestination;
    private long _failedDestinationUntil;
    private const long MaximumRecoveryEpisodeMs = 45000;
    private const long FailedDestinationCooldownMs = 120000;
    internal sealed record InterruptedLeg(WaypointPositions.MoveAttempt Move, Player Player, CancellationTokenSource Run);
    private InterruptedLeg _interruptedLeg;
    private RecoveryOutcome _lastOutcome;

    internal RecoveryOutcome LastOutcome => _lastOutcome;

    // Phase 3: Proactive obstacle detection cache
    private Position _lastProactiveCheckStart;
    private Position _lastProactiveCheckGoal;
    private long _lastProactiveCheckTick;
    private bool _lastProactiveBlocked;
    private const long ProactiveCacheTtlMs = 300;

    // Task 3: Bounded corridor/edge memory for reactive recovery
    private readonly Dictionary<CorridorKey, long> _failedCorridors = new(16);
    private readonly Dictionary<EdgeKey, long> _failedEdges = new(16);
    private const long CorridorMemoryTtlMs = 30000; // 30 seconds
    private const long EdgeMemoryTtlMs = 30000;
    private const float CorridorQuantization = 2f;
    private const float EdgeQuantization = 1f;

    // A local obstacle recovery must stay bounded. These caps make an accidental
    // world-wide route a failure instead of an unbounded movement session.
    private const int MaximumProgressiveWaypoints = 256;
    private const double MaximumProgressiveDistance = 600;
    private const long MaximumProgressiveDurationMs = 120000;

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
        public readonly int DirX, DirY;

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

    internal InterruptedLeg TakeInterruptedLeg()
        => Interlocked.Exchange(ref _interruptedLeg, null);

    internal static bool ConfirmedLeg(WaypointPositions.Sample stopped, WaypointPositions.Sample accepted,
        object session, long now, Position start, Position target, bool moving)
        => accepted?.Origin == "B021DestinationAccepted" && ReferenceEquals(accepted.Session, session)
        && accepted.Position.Region.Id == target.Region.Id && accepted.Position.DistanceTo(target) <= .5
        && WaypointPositions.CanRecover(stopped, session, now, true, !moving, accepted)
        && stopped.Sequence > accepted.Sequence && stopped.Position.Region.Id == target.Region.Id
        && stopped.Position.DistanceTo(target) <= .75 && stopped.Position.DistanceTo(start) >= 1;

    // Null leaves the original caller's policy in charge. False means a proven
    // obstacle was handled, but no safe continuation was possible.
    internal bool? TryWalk(Position goal, CancellationToken cancellation)
        => TryWalk(goal, cancellation, out _);

    internal bool? TryWalk(Position goal, CancellationToken cancellation, out bool unresolvedMovement)
        => TryWalk(goal, cancellation, out unresolvedMovement, null);

    internal static bool SuspectsUnmappedObstacle(WaypointPositions.MoveAttempt move, WaypointPositions.Sample accepted,
        WaypointPositions.Sample stop, object session, long now, bool moving)
        => WaypointPositions.ConfirmsMove(move, accepted) && accepted.CommandSource is { } source
        && source.Sequence > move.Baseline && source.Sequence == accepted.Sequence - 1
        && WaypointPositions.IsStoppedAfterMove(stop, accepted, accepted, session, now, true, moving)
        && source.Position.Region.Id == stop.Position.Region.Id
        && stop.Position.DistanceTo(source.Position) <= 2.5 && stop.Position.DistanceTo(move.Goal) >= 5;

    /// <summary>
    /// Proactively checks if the path to goal is blocked, using cached results
    /// to avoid excessive raycasts. Returns true if blocked, false if clear,
    /// null if check couldn't be performed.
    /// </summary>
    internal bool? ProactiveCheckBlocked(Position start, Position goal)
    {
        if (!Kernel.EnableCollisionDetection) return false;
        
        var now = Environment.TickCount64;
        
        // Check cache validity
        if (now - _lastProactiveCheckTick < ProactiveCacheTtlMs
            && _lastProactiveCheckStart.Region.Id == start.Region.Id
            && _lastProactiveCheckStart.DistanceTo(start) < 1f
            && _lastProactiveCheckGoal.Region.Id == goal.Region.Id
            && _lastProactiveCheckGoal.DistanceTo(goal) < 1f)
        {
            return _lastProactiveBlocked;
        }
        
        if (!start.TryGetNavMeshTransform(out var sourceMesh)
            || !goal.TryGetNavMeshTransform(out var goalMesh))
            return null;
        
        bool blocked = !NavMeshManager.Raycast(new(sourceMesh), new(goalMesh), NavMeshRaycastType.Move, out _);
        
        // Update cache
        _lastProactiveCheckStart = start;
        _lastProactiveCheckGoal = goal;
        _lastProactiveCheckTick = now;
        _lastProactiveBlocked = blocked;
        
        return blocked;
    }

    internal bool? TryWalk(Position goal, CancellationToken cancellation, out bool unresolvedMovement,
        WaypointPositions.MoveAttempt settledMove)
    {
        unresolvedMovement = false;
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        WaypointPositions.MoveAttempt outstanding = null;
        bool Fail(string reason)
        {
            _lastOutcome = RecoveryOutcome.From(RecoveryState.NoSafeGeometry, retry: false, evidence: reason);
            if (outstanding != null)
                Interlocked.Exchange(ref _interruptedLeg, new InterruptedLeg(outstanding, player, run));
            WaypointPositions.Snapshot(player, proxy, owner, reason, "No repeated recovery movement");
            Log.Warn("[Obstacle] " + reason + "; no repeat movement.");
            return false;
        }
        bool Current() => Game.Ready && player != null && owner?.IsConnected == true
            && ReferenceEquals(Game.Player, player) && ReferenceEquals(Kernel.Proxy, proxy)
            && ReferenceEquals(proxy.Server, owner) && Kernel.Bot?.Running == true
            && run?.IsCancellationRequested == false && ReferenceEquals(Kernel.Bot.TokenSource, run)
            && !cancellation.IsCancellationRequested && !player.HasActiveVehicle
            && player.Teleportation == null && !player.InAction && !PacketManager.HasPendingAction(owner)
            && !ItemUseEvidence.BlocksTrainingMovement(owner);

        bool ConfirmedStop(WaypointPositions.Sample sample) =>
            WaypointPositions.CanRecover(sample, proxy, Environment.TickCount64, Current(),
                player != null && !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy));

        var start = WaypointPositions.Read(player, proxy);
        var destination = WaypointPositions.ReadDestination(player, proxy);
        var latestMove = WaypointPositions.ReadMove(player, proxy, owner);
        var goalDistance = start?.Position.DistanceTo(goal) ?? double.NaN;
        var movementSettled = latestMove?.MoveCallback == true || WaypointPositions.ConfirmsMove(latestMove, destination);
        var sessionValid = Game.Ready && player != null && owner?.IsConnected == true
            && ReferenceEquals(Game.Player, player) && ReferenceEquals(Kernel.Proxy, proxy)
            && ReferenceEquals(proxy.Server, owner) && Kernel.Bot?.Running == true
            && run?.IsCancellationRequested == false && ReferenceEquals(Kernel.Bot.TokenSource, run)
            && !cancellation.IsCancellationRequested;
        var positionValid = start != null && !start.Position.Region.IsDungeon && !goal.Region.IsDungeon
            && double.IsFinite(goalDistance) && goalDistance >= 2 && goalDistance <= 30
            && start.Position.TryGetNavMeshTransform(out _) && goal.TryGetNavMeshTransform(out _);
        var recoveryState = RecoveryDecision.Classify(new RecoveryDecision.Inputs
        {
            MovementSettled = movementSettled,
            OwnershipClear = !player.HasActiveVehicle && player.Teleportation == null && !player.InAction && !PacketManager.HasPendingAction(owner),
            SessionValid = sessionValid,
            PositionValid = positionValid,
            Cancelled = cancellation.IsCancellationRequested || run?.IsCancellationRequested == true,
            DeadlineExpired = _recoveryEpisodeStart > 0 && Environment.TickCount64 - _recoveryEpisodeStart >= MaximumRecoveryEpisodeMs,
            SafeRouteAvailable = true,
        });
        if (recoveryState == RecoveryState.PendingMovement
            || recoveryState == RecoveryState.InvalidPositionEvidence
            || recoveryState == RecoveryState.InvalidSession
            || recoveryState == RecoveryState.Cancelled
            || recoveryState == RecoveryState.DeadlineExpired)
        {
            _lastOutcome = RecoveryOutcome.From(recoveryState,
                outstanding: recoveryState == RecoveryState.PendingMovement,
                retry: recoveryState == RecoveryState.PendingMovement,
                evidence: recoveryState.ToString());
            if (recoveryState != RecoveryState.PendingMovement)
            {
                if (outstanding != null)
                    Interlocked.Exchange(ref _interruptedLeg, new InterruptedLeg(outstanding, player, run));
                WaypointPositions.Snapshot(player, proxy, owner, recoveryState.ToString(), "No repeated recovery movement");
            }
            return null;
        }
        if (!ConfirmedStop(start) || start.Position.Region.IsDungeon || goal.Region.IsDungeon
            || !double.IsFinite(goalDistance) || goalDistance < 2 || goalDistance > 30
            || !start.Position.TryGetNavMeshTransform(out var sourceMesh)
            || !goal.TryGetNavMeshTransform(out var goalMesh)
            || latestMove?.MoveCallback == false && !WaypointPositions.ConfirmsMove(latestMove, destination))
        {
            _lastOutcome = RecoveryOutcome.From(RecoveryState.NoSafeGeometry, retry: false,
                evidence: "PreflightGeometryUnavailable");
            return null;
        }

        var nativeCollision = !NavMeshManager.Raycast(new(sourceMesh), new(goalMesh), NavMeshRaycastType.Move, out var hit)
            && hit != null;
        var observed = settledMove ?? latestMove;
        bool suspected = !nativeCollision && observed != null && ReferenceEquals(observed, latestMove)
            && observed.Goal.Region.Id == goal.Region.Id && observed.Goal.DistanceTo(goal) <= .75
            && SuspectsUnmappedObstacle(observed, destination, start, proxy, Environment.TickCount64, player.Movement.Moving);
        if (!nativeCollision && !suspected) return null;

        if (!ReferenceEquals(_run, run) || !ReferenceEquals(_session, owner))
        {
            _run = run;
            _session = owner;
            _attemptedSites.Clear();
            _recoveryEpisodeStart = 0;
            _recoveryEpisodeFailed = false;
            _hasFailedDestination = false;
            _failedDestination = default;
            _failedDestinationUntil = 0;
            ResetOrbitTracking();
        }

        var now = Environment.TickCount64;
        if (_recoveryEpisodeFailed && now - _recoveryEpisodeStart < MaximumRecoveryEpisodeMs + 60000)
            return Fail("RecoveryEpisodeFailed");
        if (_hasFailedDestination && goal.DistanceTo(_failedDestination) <= 3f && now < _failedDestinationUntil + FailedDestinationCooldownMs)
            return Fail("FailedDestinationCooldown");
        if (_recoveryEpisodeStart == 0)
            _recoveryEpisodeStart = now;
        else if (now - _recoveryEpisodeStart >= MaximumRecoveryEpisodeMs)
        {
            _recoveryEpisodeFailed = true;
            _failedDestination = goal;
            _hasFailedDestination = true;
            _failedDestinationUntil = now + FailedDestinationCooldownMs;
            return Fail("RecoveryEpisodeTimeout");
        }
        int limit = Math.Clamp(PlayerConfig.Get("FunSro.Training.LocalRecoveryAttempts", 1), 0, 2);
        if (limit == 0) return null;
        _attemptedSites.RemoveAll(site => now - site.Tick >= 30000 || site.Position.Region.Id != start.Position.Region.Id);
        var target = settledMove?.TargetId ?? Game.SelectedEntity?.UniqueId ?? 0;
        if (_attemptedSites.Count >= limit || _attemptedSites.Exists(site => site.Position.DistanceTo(start.Position) <= 3
            || site.Goal.DistanceTo(goal) <= 3 || target != 0 && site.Target == target))
        {
            _failedDestination = goal;
            _hasFailedDestination = true;
            _failedDestinationUntil = now + FailedDestinationCooldownMs;
            return Fail("RecoveryBudgetOrRepeatedSite");
        }
        _attemptedSites.Add((start.Position, goal, target, now, ""));
        Log.Notify($"[Obstacle] {(nativeCollision ? $"Confirmed collision: {hit}" : "Suspected unmapped blockage after settled low progress")} at {start.Position.X:0.0},{start.Position.Y:0.0}; goal={goal.X:0.0},{goal.Y:0.0}.");
        WaypointPositions.Snapshot(player, proxy, owner, nativeCollision ? $"NativeCollision:{hit}" : "SettledLowProgress", "Preflight local A* or safe retreat");

        var history = WaypointPositions.ReadTraversed(player, proxy, start.Position.Region.Id, now);
        PruneCorridorMemory(now);
        bool localDetourSucceeded = AutoRoutePathfinder.TryBuildObservedObstacleDetour(start.Position, goal, history, cancellation, out var steps, out var plan)
            || (nativeCollision && AutoRoutePathfinder.TryBuildObstacleDetour(start.Position, goal, cancellation, out steps, out plan));
        
        if (!localDetourSucceeded)
        {
            // Progressive recovery: try global navmesh when local detour fails
            var progressiveResult = TryProgressiveRecovery(start.Position, goal, player, proxy, owner, cancellation, plan, Current, out unresolvedMovement);
            if (progressiveResult.HasValue)
            {
                return progressiveResult.Value ? true : Fail($"ProgressiveRecoveryFailed: {plan}");
            }
            // If progressive recovery returns null (not attempted), fall back to original failure
            return Fail(plan);
        }

        // Filter steps against corridor/edge memory
        var filteredSteps = new List<Position>();
        var previous = start.Position;
        foreach (var step in steps)
        {
            if (!IsCorridorFailed(previous, step, now) && !IsEdgeFailed(previous, step, now))
                filteredSteps.Add(step);
            previous = step;
        }
        // Also check final leg to goal
        if (filteredSteps.Count > 0 && (IsCorridorFailed(filteredSteps[^1], goal, now) || IsEdgeFailed(filteredSteps[^1], goal, now)))
        {
            Log.Notify($"[Obstacle] Final leg to goal blocked by corridor/edge memory");
            return Fail("FinalLegBlockedByMemory");
        }
        if (filteredSteps.Count < 2)
        {
            Log.Notify($"[Obstacle] All detour legs blocked by corridor/edge memory");
            return Fail("AllLegsBlockedByMemory");
        }
        steps = filteredSteps;

        double traveled = 0;
        var initial = start.Position;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var site = _attemptedSites[^1];
            _attemptedSites[^1] = site with { Directions = site.Directions.Length == 0 ? plan : site.Directions + ", " + plan };
            Position? failedLeg = null;
            int confirmedLegs = 0;
            Log.Notify($"[Obstacle] {plan}; {steps.Count} bounded legs.");
            foreach (var step in steps)
            {
                if (!ConfirmedStop(start) || WaypointPositions.Read(player, proxy)?.Sequence != start.Sequence
                    || !AutoRoutePathfinder.CheckObservedEnvelope(start.Position, step, .75f, cancellation, out _)
                    || !ConfirmedStop(start) || WaypointPositions.Read(player, proxy)?.Sequence != start.Sequence)
                    return Fail("StoppedSourceOrClearanceChanged");

                var destinationBaseline = WaypointPositions.ReadDestination(player, proxy)?.Sequence ?? 0;
                if (!Current()) return Fail("Interrupted");
                var previousMove = WaypointPositions.ReadMove(player, proxy, owner)?.Generation;
                unresolvedMovement = true;
                bool moved = player.MoveTo(step, false, cancellation, "ObstacleDetour", requireMatchedDestination: true);
                var sent = WaypointPositions.ReadMove(player, proxy, owner);
                outstanding = sent?.Generation != previousMove ? sent : null;
                if (!moved)
                {
                    unresolvedMovement = outstanding != null;
                    return Fail("MoveNotAcknowledged");
                }
                var accepted = WaypointPositions.ReadDestination(player, proxy);
                if (accepted == null || accepted.Sequence <= Math.Max(destinationBaseline, start.Sequence)
                    || accepted.Position.Region.Id != step.Region.Id || accepted.Position.DistanceTo(step) > .5)
                    return Fail("MatchingDestinationMissing");

                var deadline = Math.Min(Environment.TickCount64 + 4000, _recoveryEpisodeStart + MaximumRecoveryEpisodeMs);
                while (Current())
                {
                    if (Environment.TickCount64 >= _recoveryEpisodeStart + MaximumRecoveryEpisodeMs)
                        return Fail("RecoveryEpisodeTimeout");
                    var stopped = WaypointPositions.Read(player, proxy);
                    if (WaypointPositions.ReadDestination(player, proxy)?.Sequence != accepted.Sequence)
                        return Fail("MovementRedirected");
                    if (ConfirmedLeg(stopped, accepted, proxy, Environment.TickCount64, start.Position, step, player.Movement.Moving))
                    {
                        confirmedLegs++;
                        traveled += start.Position.DistanceTo(stopped.Position);
                        start = stopped;
                        unresolvedMovement = false;
                        outstanding = null;
                        Log.Notify($"[Obstacle] Confirmed leg to {stopped.Position.X:0.0},{stopped.Position.Y:0.0}; total={traveled:0.0} m.");
                        break;
                    }
                    if (WaypointPositions.IsStoppedAfterMove(stopped, accepted, accepted, proxy,
                        Environment.TickCount64, Current(), player.Movement.Moving))
                    {
                        // Remember this failed corridor and edge
                        var failNow = Environment.TickCount64;
                        RememberFailedCorridor(start.Position, step, failNow);
                        RememberFailedEdge(start.Position, step, failNow);
                        
                        // An off-goal but settled leg may be abandoned for an optional
                        // target. A mandatory Return still fails.
                        unresolvedMovement = stopped.Position.Region.Id != start.Position.Region.Id
                            || stopped.Position.DistanceTo(start.Position) > 30;
                        if (!unresolvedMovement) outstanding = null;
                        if (unresolvedMovement || attempt != 0
                            || plan is not ("ObservedBacktrackLeft" or "ObservedBacktrackRight"))
                            return Fail("ServerCorrectionOrNoProgress");
                        start = stopped;
                        failedLeg = step;
                        break;
                    }
                    if (Environment.TickCount64 >= deadline || cancellation.WaitHandle.WaitOne(50))
                        return Fail("NoConfirmedArrival");
                }
                if (!Current()) return Fail("Interrupted");
                if (failedLeg.HasValue) break;
            }
            if (failedLeg is Position failed)
            {
                var previousPlan = plan;
                history = WaypointPositions.ReadTraversed(player, proxy, start.Position.Region.Id, Environment.TickCount64);
                if (!ConfirmedStop(start) || !AutoRoutePathfinder.TryBuildObservedObstacleDetour(start.Position, goal,
                    history, cancellation, out steps, out plan, previousPlan, initial,
                    confirmedLegs >= 2 ? failed : null)
                    || steps.Exists(step => step.DistanceTo(failed) < 1))
                    return Fail("NoSafeOppositeSideAfterSettledStop");
                continue;
            }
            Log.Notify($"[Obstacle] Recovery confirmed; traveled={traveled:0.0} m; net={initial.DistanceTo(start.Position):0.0} m.");
            _lastOutcome = RecoveryOutcome.From(RecoveryState.SafeDetourAvailable, retry: false,
                evidence: "RecoverySucceeded");
            return true;
        }
        _lastOutcome = RecoveryOutcome.From(RecoveryState.NoSafeGeometry, retry: false,
            evidence: "RecoveryFailed");
        return false;
    }

    /// <summary>
    /// Attempts progressive recovery when local obstacle detour fails.
    /// Escalates from local A* to global navmesh pathfinding to find a wider-area route around the obstacle.
    /// Returns true if recovery succeeded, false if no route exists, null if recovery not attempted.
    /// </summary>
    private bool? TryProgressiveRecovery(Position start, Position goal, Player player, Proxy proxy, object owner,
        CancellationToken cancellation, string localFailureReason, Func<bool> current, out bool unresolvedMovement)
    {
        unresolvedMovement = false;
        bool WithinEpisode() => current() && Environment.TickCount64 - _recoveryEpisodeStart < MaximumRecoveryEpisodeMs;
        var failureText = localFailureReason ?? "local detour unavailable";
        var failureType = failureText.Contains("Search area too large") || failureText.Contains("time budget")
            ? "SEARCH_LIMIT_EXHAUSTED" : "NO_REACHABLE_PATH";

        Log.Notify($"[Obstacle] ProgressiveRecovery: local failure={failureText} type={failureType}; attempting global navmesh");

        // Phase 1: Try global graph pathfinding (AutoRouteGraphPathfinder - uses precomputed linkage)
        if (AutoRouteGraphPathfinder.TryBuild(start, goal, out var globalRoute, out var graphError))
        {
            Log.Notify($"[Obstacle] ProgressiveRecovery: global graph route found ({globalRoute.Count} waypoints)");
            return ExecuteMultiWaypointRoute(start, goal, globalRoute, player, proxy, owner, cancellation, "GlobalGraph", current, out unresolvedMovement, out _);
        }

        // Phase 2: Try native region graph (NativeRegionGraph - uses native A* connectors between regions)
        if (NativeRegionGraph.TryBuild(start, goal, out var nativeRoute, out var nativeError))
        {
            Log.Notify($"[Obstacle] ProgressiveRecovery: native region graph route found ({nativeRoute.Count} waypoints)");
            var baselineMove = WaypointPositions.ReadMove(player, proxy, owner);
            var succeeded = ExecuteMultiWaypointRoute(start, goal, nativeRoute, player, proxy, owner,
                cancellation, "NativeRegionGraph", current, out unresolvedMovement, out var firstLegBlocked);
            var freshStop = WaypointPositions.Read(player, proxy);

            bool StillOwnsStop() => WithinEpisode()
                && ReferenceEquals(WaypointPositions.ReadMove(player, proxy, owner), baselineMove)
                && ReferenceEquals(WaypointPositions.Read(player, proxy), freshStop)
                && WaypointPositions.CanRecover(freshStop, proxy, Environment.TickCount64, current(),
                    !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy));

            var fallbackUnresolved = false;
            var recovered = CompleteNativeGraphRecovery(succeeded, firstLegBlocked, StillOwnsStop, () =>
            {
                Log.Notify("[Obstacle] Native graph first leg blocked before dispatch; attempting one wider local A* replan.");
                return TryWiderLocalRoute(freshStop.Position, goal, player, proxy, owner, cancellation,
                    current, StillOwnsStop, out fallbackUnresolved);
            });
            unresolvedMovement |= fallbackUnresolved;
            return recovered;
        }

        // Preserve the existing fallback when neither graph produces a route.
        if (WithinEpisode() && TryWiderLocalRoute(start, goal, player, proxy, owner, cancellation,
            current, null, out unresolvedMovement))
            return true;
        Log.Notify($"[Obstacle] ProgressiveRecovery: all phases failed; graphError={graphError}, nativeError={nativeError}, wider local A* unavailable or rejected");
        return false;
    }

    internal static bool CompleteNativeGraphRecovery(bool succeeded, bool firstLegBlocked,
        Func<bool> ownsFreshStop, Func<bool> tryWider)
    {
        if (succeeded || !firstLegBlocked) return succeeded;
        if (ownsFreshStop()) return tryWider();
        Log.Notify("[Obstacle] Wider local A* suppressed: fresh server stop or recovery ownership unavailable.");
        return false;
    }

    private bool TryWiderLocalRoute(Position start, Position goal, Player player, Proxy proxy, object owner,
        CancellationToken cancellation, Func<bool> current, Func<bool> ownsInitialStop, out bool unresolvedMovement)
    {
        unresolvedMovement = false;
        if (!AutoRoutePathfinder.TryBuildLocal(start, goal, out var route, out var error, false, 5f, cancellation))
        {
            Log.Notify($"[Obstacle] WiderLocalAStar: replan failed: {error}");
            return false;
        }

        Log.Notify($"[Obstacle] WiderLocalAStar: route found ({route.Count} waypoints)");
        return ExecuteMultiWaypointRoute(start, goal, route, player, proxy, owner, cancellation,
            "WiderLocalAStar", current, out unresolvedMovement, out _, ownsInitialStop);
    }
    /// <summary>
    /// Executes a multi-waypoint route with B023 confirmation at each step.
    /// </summary>
    private bool ExecuteMultiWaypointRoute(Position start, Position goal, List<Position> route,
        Player player, Proxy proxy, object owner, CancellationToken cancellation,
        string phaseName, Func<bool> current, out bool unresolvedMovement, out bool firstLegBlocked,
        Func<bool> ownsInitialStop = null)
    {
        unresolvedMovement = false;
        firstLegBlocked = false;
        if (route == null || route.Count == 0 || route.Count > MaximumProgressiveWaypoints)
        {
            Log.Notify($"[Obstacle] {phaseName}: route rejected (waypoints={(route == null ? 0 : route.Count)}, limit={MaximumProgressiveWaypoints})");
            return false;
        }

        double plannedLength = 0;
        var plannedPrevious = start;
        foreach (var point in route)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
            {
                Log.Notify($"[Obstacle] {phaseName}: route contains a non-finite waypoint");
                return false;
            }
            plannedLength += plannedPrevious.DistanceTo(point);
            plannedPrevious = point;
        }
        if (plannedLength > MaximumProgressiveDistance)
        {
            Log.Notify($"[Obstacle] {phaseName}: route rejected (planned={plannedLength:0} m, limit={MaximumProgressiveDistance:0} m)");
            return false;
        }
        // A graph snap to a node far from the obstacle is not a local recovery.
        if (route[0].DistanceTo(start) > 60 || route[^1].DistanceTo(goal) > 60)
        {
            Log.Notify($"[Obstacle] {phaseName}: route rejected (start snap={route[0].DistanceTo(start):0} m, goal snap={route[^1].DistanceTo(goal):0} m)");
            return false;
        }

        var overallDeadline = Math.Min(Environment.TickCount64 + MaximumProgressiveDurationMs, _recoveryEpisodeStart + MaximumRecoveryEpisodeMs);
        if (ownsInitialStop != null)
        {
            var previous = start;
            foreach (var point in route)
            {
                if (!ownsInitialStop() || Environment.TickCount64 >= overallDeadline) return false;
                if (!AutoRoutePathfinder.CheckObservedEnvelope(previous, point, .75f, cancellation, out var reason))
                {
                    Log.Notify($"[Obstacle] {phaseName}: preflight clearance rejected: {reason}");
                    return false;
                }
                previous = point;
            }
        }
        var currentPos = start;
        double totalTraveled = 0;
        int confirmedLegs = 0;
        ushort routeRegion = start.Region.Id;

        foreach (var waypoint in route)
        {
            if (!current()) return false;
            if (Environment.TickCount64 >= overallDeadline)
            {
                Log.Notify($"[Obstacle] {phaseName}: progressive route time budget exhausted");
                return false;
            }
            if (waypoint.Region.Id != routeRegion)
            {
                Log.Notify($"[Obstacle] {phaseName}: route crosses region {routeRegion}->{waypoint.Region.Id} at {waypoint.X:0.0},{waypoint.Y:0.0}");
                routeRegion = waypoint.Region.Id;
            }

            // Validate clearance for this leg
            if (!AutoRoutePathfinder.CheckObservedEnvelope(currentPos, waypoint, .75f, cancellation, out _))
            {
                firstLegBlocked = confirmedLegs == 0;
                Log.Notify($"[Obstacle] {phaseName}: leg to {waypoint.X:0.0},{waypoint.Y:0.0} failed clearance check");
                return false;
            }

            var destinationBaseline = WaypointPositions.ReadDestination(player, proxy)?.Sequence ?? 0;
            var previousMove = WaypointPositions.ReadMove(player, proxy, owner)?.Generation;
            if (!current() || Environment.TickCount64 >= overallDeadline
                || (confirmedLegs == 0 && ownsInitialStop != null && !ownsInitialStop()))
                return false;
            unresolvedMovement = true;

            bool moved = player.MoveTo(waypoint, false, cancellation, $"ObstacleDetour:{phaseName}", requireMatchedDestination: true);
            var sent = WaypointPositions.ReadMove(player, proxy, owner);
            var outstanding = sent?.Generation != previousMove ? sent : null;

            if (!moved)
            {
                unresolvedMovement = outstanding != null;
                Log.Notify($"[Obstacle] {phaseName}: move to {waypoint.X:0.0},{waypoint.Y:0.0} not acknowledged");
                return false;
            }

            var accepted = WaypointPositions.ReadDestination(player, proxy);
            if (accepted == null || accepted.Sequence <= Math.Max(destinationBaseline, WaypointPositions.Read(player, proxy)?.Sequence ?? 0)
                || accepted.Position.Region.Id != waypoint.Region.Id || accepted.Position.DistanceTo(waypoint) > .5)
            {
                Log.Notify($"[Obstacle] {phaseName}: matching destination missing for {waypoint.X:0.0},{waypoint.Y:0.0}");
                return false;
            }

            var deadline = Math.Min(Environment.TickCount64 + 6000, overallDeadline); // Longer deadline for progressive recovery
            while (current())
            {
                var stopped = WaypointPositions.Read(player, proxy);
                if (WaypointPositions.ReadDestination(player, proxy)?.Sequence != accepted.Sequence)
                {
                    Log.Notify($"[Obstacle] {phaseName}: movement redirected");
                    return false;
                }
                if (ConfirmedLeg(stopped, accepted, proxy, Environment.TickCount64, currentPos, waypoint, player.Movement.Moving))
                {
                    confirmedLegs++;
                    totalTraveled += currentPos.DistanceTo(stopped.Position);
                    currentPos = stopped.Position;
                    unresolvedMovement = false;
                    outstanding = null;
                    Log.Notify($"[Obstacle] {phaseName}: confirmed leg to {stopped.Position.X:0.0},{stopped.Position.Y:0.0}; total={totalTraveled:0.0} m.");
                    break;
                }
                if (WaypointPositions.IsStoppedAfterMove(stopped, accepted, accepted, proxy,
                    Environment.TickCount64, current(), player.Movement.Moving))
                {
                    // Remember failed corridor/edge
                    var failNow = Environment.TickCount64;
                    RememberFailedCorridor(currentPos, waypoint, failNow);
                    RememberFailedEdge(currentPos, waypoint, failNow);

                    unresolvedMovement = stopped.Position.Region.Id != currentPos.Region.Id
                        || stopped.Position.DistanceTo(currentPos) > 30;
                    if (!unresolvedMovement) outstanding = null;
                    Log.Notify($"[Obstacle] {phaseName}: server correction at {stopped.Position.X:0.0},{stopped.Position.Y:0.0}");
                    return false;
                }
                if (Environment.TickCount64 >= deadline || cancellation.WaitHandle.WaitOne(50))
                {
                    Log.Notify($"[Obstacle] {phaseName}: no confirmed arrival at {waypoint.X:0.0},{waypoint.Y:0.0}");
                    return false;
                }
            }
        }

        // Final check: are we close enough to goal?
        var finalDistance = currentPos.DistanceTo(goal);
        if (finalDistance > 1.5)
        {
            Log.Notify($"[Obstacle] {phaseName}: route completed but {finalDistance:0.0}m from goal");
            return false;
        }

        Log.Notify($"[Obstacle] {phaseName}: progressive recovery confirmed; traveled={totalTraveled:0.0} m; net={start.DistanceTo(currentPos):0.0} m; legs={confirmedLegs}");
        return true;

    }

    /// <summary>
    ///     Detects whether the character is orbiting an obstacle based on bounded position history.
    /// </summary>
    internal bool DetectOrbit(Position current, Position goal, long now, out string reason)
    {
        reason = null;
        if (!_orbitTrackingActive)
        {
            _orbitEpisodeStart = now;
            _orbitHistory.Clear();
            _orbitTrackingActive = true;
            _orbitHistory.Add(new (current, now));
            return false;
        }

        while (_orbitHistory.Count > 0 && now - _orbitHistory[0].Tick > 10000)
            _orbitHistory.RemoveAt(0);

        _orbitHistory.Add(new (current, now));

        if (_orbitHistory.Count < 5) return false;

        var first = _orbitHistory[0].Pos;
        var netDisplacement = first.DistanceTo(current);

        double totalDistance = 0;
        for (int i = 1; i < _orbitHistory.Count; i++)
            totalDistance += _orbitHistory[i - 1].Pos.DistanceTo(_orbitHistory[i].Pos);

        if (totalDistance >= 8.0 && netDisplacement < 3.0)
        {
            reason = "OrbitDetected:Traveled=" + totalDistance.ToString("0.0") + "m,Net=" + netDisplacement.ToString("0.0") + "m";
            return true;
        }

        int revisitCount = 0;
        for (int i = 0; i < _orbitHistory.Count - 1; i++)
            for (int j = i + 1; j < _orbitHistory.Count; j++)
                if (_orbitHistory[i].Pos.DistanceTo(_orbitHistory[j].Pos) < 2.0)
                    revisitCount++;
        if (revisitCount >= 3)
        {
            reason = "OrbitDetected:Revisits=" + revisitCount;
            return true;
        }

        if (_orbitHistory.Count >= 8)
        {
            var midIdx = _orbitHistory.Count / 2;
            var midDist = _orbitHistory[midIdx].Pos.DistanceTo(goal);
            var startDist = _orbitHistory[0].Pos.DistanceTo(goal);
            var endDist = current.DistanceTo(goal);
            if (totalDistance >= 5.0 && endDist >= startDist - 1.0 && midDist >= startDist - 1.0)
            {
                reason = "OrbitDetected:NoProgressToGoal";
                return true;
            }
        }

        return false;
    }

    internal void ResetOrbitTracking()
    {
        _orbitHistory.Clear();
        _orbitTrackingActive = false;
        _orbitEpisodeStart = 0;
    }

}


