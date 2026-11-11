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
    private readonly List<(Position Position, long Tick)> _attemptedSites = new(2);
    private CancellationTokenSource _run;
    private object _session;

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
    {
        unresolvedMovement = false;
        var player = Game.Player;
        var proxy = Kernel.Proxy;
        var owner = proxy?.Server;
        var run = Kernel.Bot?.TokenSource;
        bool Fail(string reason)
        {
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
        var goalDistance = start?.Position.DistanceTo(goal) ?? double.NaN;
        if (!ConfirmedStop(start) || start.Position.Region.IsDungeon || goal.Region.IsDungeon
            || !double.IsFinite(goalDistance) || goalDistance < 2 || goalDistance > 30
            || !start.Position.TryGetNavMeshTransform(out var sourceMesh)
            || !goal.TryGetNavMeshTransform(out var goalMesh)
            || NavMeshManager.Raycast(new(sourceMesh), new(goalMesh), NavMeshRaycastType.Move, out var hit)
            || hit == null)
            return null;

        if (!ReferenceEquals(_run, run) || !ReferenceEquals(_session, owner))
        {
            _run = run;
            _session = owner;
            _attemptedSites.Clear();
        }

        int limit = Math.Clamp(PlayerConfig.Get("FunSro.Training.LocalRecoveryAttempts", 1), 0, 2);
        if (limit == 0) return null;
        var now = Environment.TickCount64;
        _attemptedSites.RemoveAll(site => now - site.Tick >= 30000);
        if (_attemptedSites.Count >= limit || _attemptedSites.Exists(site => site.Position.DistanceTo(start.Position) <= 3))
            return Fail("RecoveryBudgetOrRepeatedSite");
        _attemptedSites.Add((start.Position, now));
        Log.Notify($"[Obstacle] Confirmed collision at {start.Position.X:0.0},{start.Position.Y:0.0}; goal={goal.X:0.0},{goal.Y:0.0}; hit={hit}.");
        WaypointPositions.Snapshot(player, proxy, owner, $"NativeCollision:{hit}", "Preflight local A* or safe retreat");

        if (!AutoRoutePathfinder.TryBuildObstacleDetour(start.Position, goal, cancellation, out var steps, out var plan))
            return Fail(plan);

        double traveled = 0;
        var initial = start.Position;
        Log.Notify($"[Obstacle] {plan}; {steps.Count} bounded legs.");
        foreach (var step in steps)
        {
            if (!ConfirmedStop(start) || WaypointPositions.Read(player, proxy)?.Sequence != start.Sequence
                || !AutoRoutePathfinder.CheckObservedEnvelope(start.Position, step, .75f, cancellation, out _)
                || !ConfirmedStop(start) || WaypointPositions.Read(player, proxy)?.Sequence != start.Sequence)
                return Fail("StoppedSourceOrClearanceChanged");

            var destinationBaseline = WaypointPositions.ReadDestination(player, proxy)?.Sequence ?? 0;
            if (!Current()) return Fail("Interrupted");
            unresolvedMovement = true;
            if (!player.MoveTo(step, false, cancellation, "ObstacleDetour"))
                return Fail("MoveNotAcknowledged");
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
                    traveled += start.Position.DistanceTo(stopped.Position);
                    start = stopped;
                    unresolvedMovement = false;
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
                    return Fail("ServerCorrectionOrNoProgress");
                }
                if (Environment.TickCount64 >= deadline || cancellation.WaitHandle.WaitOne(50))
                    return Fail("NoConfirmedArrival");
            }
            if (!Current()) return Fail("Interrupted");
        }
        Log.Notify($"[Obstacle] Recovery confirmed; traveled={traveled:0.0} m; net={initial.DistanceTo(start.Position):0.0} m.");
        return true;
    }

}
