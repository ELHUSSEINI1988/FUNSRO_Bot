using System;
using System.Collections.Generic;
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
    internal sealed record InterruptedLeg(WaypointPositions.MoveAttempt Move, Player Player, CancellationTokenSource Run);
    private InterruptedLeg _interruptedLeg;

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
            && !ItemUseEvidence.HasPending(owner);

        bool ConfirmedStop(WaypointPositions.Sample sample) =>
            WaypointPositions.CanRecover(sample, proxy, Environment.TickCount64, Current(),
                player != null && !player.Movement.Moving, WaypointPositions.ReadDestination(player, proxy));

        var start = WaypointPositions.Read(player, proxy);
        var destination = WaypointPositions.ReadDestination(player, proxy);
        var latestMove = WaypointPositions.ReadMove(player, proxy, owner);
        var goalDistance = start?.Position.DistanceTo(goal) ?? double.NaN;
        if (!ConfirmedStop(start) || start.Position.Region.IsDungeon || goal.Region.IsDungeon
            || !double.IsFinite(goalDistance) || goalDistance < 2 || goalDistance > 30
            || !start.Position.TryGetNavMeshTransform(out var sourceMesh)
            || !goal.TryGetNavMeshTransform(out var goalMesh)
            || latestMove?.MoveCallback == false && !WaypointPositions.ConfirmsMove(latestMove, destination))
            return null;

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
        }

        int limit = Math.Clamp(PlayerConfig.Get("FunSro.Training.LocalRecoveryAttempts", 1), 0, 2);
        if (limit == 0) return null;
        var now = Environment.TickCount64;
        _attemptedSites.RemoveAll(site => now - site.Tick >= 30000 || site.Position.Region.Id != start.Position.Region.Id);
        var target = settledMove?.TargetId ?? Game.SelectedEntity?.UniqueId ?? 0;
        if (_attemptedSites.Count >= limit || _attemptedSites.Exists(site => site.Position.DistanceTo(start.Position) <= 3
            || site.Goal.DistanceTo(goal) <= 3 || target != 0 && site.Target == target))
            return Fail("RecoveryBudgetOrRepeatedSite");
        _attemptedSites.Add((start.Position, goal, target, now, ""));
        Log.Notify($"[Obstacle] {(nativeCollision ? $"Confirmed collision: {hit}" : "Suspected unmapped blockage after settled low progress")} at {start.Position.X:0.0},{start.Position.Y:0.0}; goal={goal.X:0.0},{goal.Y:0.0}.");
        WaypointPositions.Snapshot(player, proxy, owner, nativeCollision ? $"NativeCollision:{hit}" : "SettledLowProgress", "Preflight local A* or safe retreat");

        var history = WaypointPositions.ReadTraversed(player, proxy, start.Position.Region.Id, now);
        if (!AutoRoutePathfinder.TryBuildObservedObstacleDetour(start.Position, goal, history, cancellation, out var steps, out var plan)
            && (!nativeCollision || !AutoRoutePathfinder.TryBuildObstacleDetour(start.Position, goal, cancellation, out steps, out plan)))
            return Fail(plan);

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

                var deadline = Environment.TickCount64 + 4000;
                while (Current())
                {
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
            return true;
        }
        return false;
    }

}
