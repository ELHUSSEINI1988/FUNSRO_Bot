using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;

namespace FunSro.Training.Bundle.Loop;

/// <summary>
///     Builds a walkable route between two outdoor positions using the client NavMesh (A* over a 10m grid).
/// </summary>
internal static class AutoRoutePathfinder
{
    // Preflight only: an observed square plus an explicit configured body buffer.
    // Existing A* supplies every candidate; this never sends or confirms movement.
    internal static bool TryBuildObservedPrefix(Position observed, Position goal, float uncertainty,
        float bodyClearance, ushort expectedRegion, CancellationToken cancellation,
        out List<Position> prefix, out string error, out string evidence)
    {
        prefix = null; error = null; evidence = null;
        if (!float.IsFinite(observed.X) || !float.IsFinite(observed.Y) || !float.IsFinite(observed.ZOffset)
            || !float.IsFinite(uncertainty) || !float.IsFinite(bodyClearance)
            || uncertainty < 0 || uncertainty > 3 || bodyClearance < .25f || bodyClearance > 2
            || observed.Region.Id != expectedRegion || observed.Region.IsDungeon)
        { error = "InvalidObservedAreaOrRegion"; return false; }
        if (cancellation.IsCancellationRequested) { error = "Cancelled"; return false; }
        float radius = uncertainty + bodyClearance;
        if (!CheckObservedEnvelope(observed, observed, radius, cancellation, out error)) return false;
        var anchors = new List<Position> { observed };
        anchors.Add(observed); // Same native A*, second pass retains clearance at expansion/smoothing.
        string firstFailure = null;
        var attempts = new List<object>();
        var rejoinGoal = goal; double remainingTail = 0;
        for (int attempt = 0; attempt < anchors.Count; attempt++)
        {
            if (cancellation.IsCancellationRequested) { error = "Cancelled"; return false; }
            Func<Position,Position,bool> clearanceConstraint = (a,b) => {
                if(a.DistanceTo(observed)>25 && b.DistanceTo(observed)>25) return true;
                bool safe=CheckObservedEnvelope(a,b,radius,cancellation,out var reason);
                if(!safe) firstFailure ??= reason;
                return safe;
            };
            if (!TryBuildLocalCore(anchors[attempt], attempt==0 ? goal : rejoinGoal, out var full, out var planError,
                attempt==0, attempt==0 ? GridSize : 2f,
                attempt == 0 ? null : clearanceConstraint, cancellation))
            { firstFailure ??= planError; attempts.Add(new{attempt,planError}); continue; }
            if(attempt==0 && full.Count>0) {
                rejoinGoal=full[0];var tailPoint=rejoinGoal;
                foreach(var tail in full.Skip(1)){remainingTail+=tailPoint.DistanceTo(tail);tailPoint=tail;}
            }
            var proposed = new List<Position>(); var previous = observed; double length = 0;
            string corridorError = null;
            foreach (var next in full)
            {
                double distance = previous.DistanceTo(next);
                if (distance < .5) continue;
                int divisions = (int)Math.Ceiling(distance / 5);
                var origin = previous;
                for (int step = 1; step <= divisions; step++)
                {
                    var point = new Position(origin.X + (next.X - origin.X) * step / divisions,
                        origin.Y + (next.Y - origin.Y) * step / divisions)
                        { ZOffset = origin.ZOffset + (next.ZOffset - origin.ZOffset) * step / divisions };
                    if (proposed.Count >= 5 || length + previous.DistanceTo(point) > 20.01) break;
                    if (previous.DistanceTo(point) < .5) continue;
                    if (!CheckObservedEnvelope(previous, point, radius, cancellation, out corridorError)) break;
                    length += previous.DistanceTo(point); proposed.Add(point); previous = point;
                }
                if (corridorError != null || proposed.Count >= 5 || length >= 19.9) break;
            }
            firstFailure ??= corridorError;
            attempts.Add(new{attempt,acceptedPoints=proposed.Count,length,corridorError,firstNativePoints=full.Take(3).Select(p=>new{x=p.X,y=p.Y})});
            if (proposed.Count < 1 || length < 4) continue;
            if (cancellation.IsCancellationRequested) { error = "Cancelled"; return false; }
            prefix = proposed;
            double remaining = observed.DistanceTo(anchors[attempt]);
            var last = anchors[attempt]; foreach (var p in full) { remaining += last.DistanceTo(p); last = p; }
            if(attempt>0) remaining+=remainingTail;
            evidence = System.Text.Json.JsonSerializer.Serialize(new {
                uncertainty, bodyClearance, inflatedHalfWidth = radius, candidateAttempt = attempt,
                alternativeChosen = attempt > 0, firstRejectedCorridor = firstFailure,
                points = prefix.Count, totalDistance = length, remaining,
                coverage = "All intersected native tiles and blocking edges; conservative rectangular corridor; native connectivity rays",
                heightEvidence = "Geometric only", positionEvidence = "ClientObserved"
            });
            return true;
        }
        error = cancellation.IsCancellationRequested ? "Cancelled" : "NoCommonClearancePrefix: " + firstFailure;
        evidence = System.Text.Json.JsonSerializer.Serialize(attempts);
        return false;
    }

    // Certifies the WHOLE conservative rectangular envelope, not merely nine rays.
    // Multi-level object surfaces are deliberately unsupported, never silently flattened.
    internal static bool CheckObservedEnvelope(Position from, Position to, float radius,
        CancellationToken cancellation, out string error)
    {
        error = null;
        float minX = MathF.Min(from.X, to.X) - radius, maxX = MathF.Max(from.X, to.X) + radius;
        float minY = MathF.Min(from.Y, to.Y) - radius, maxY = MathF.Max(from.Y, to.Y) + radius;
        if (!float.IsFinite(minX) || !float.IsFinite(minY) || !float.IsFinite(maxX) || !float.IsFinite(maxY)
            || minX < -25920 || maxX >= 23232 || minY < -17664 || maxY >= 6912)
        { error = "UnprovedMapBoundary"; return false; }
        var lower = new Position(minX, minY); var upper = new Position(maxX, maxY);
        for (int rx = lower.Region.X; rx <= upper.Region.X; rx++)
        for (int ry = lower.Region.Y; ry <= upper.Region.Y; ry++)
        {
            if (cancellation.IsCancellationRequested) { error = "Cancelled"; return false; }
            var region = new Region((byte)rx, (byte)ry);
            if (!NavMeshManager.TryGetNavMeshTerrain((FunSro.NavMeshApi.Mathematics.RID)region.Id, out var terrain))
            { error = "UnknownRegionCoverage"; return false; }
            var origin = new Position(region, 0, 0, 0);
            var area = new FunSro.NavMeshApi.Mathematics.RectangleF(
                new Vector2(MathF.Max(0, (minX-origin.X)*10), MathF.Max(0, (minY-origin.Y)*10)),
                new Vector2(MathF.Min(1919.999f, (maxX-origin.X)*10), MathF.Min(1919.999f, (maxY-origin.Y)*10)));
            for (int tx = (int)(area.Min.X/20); tx <= (int)(area.Max.X/20); tx++)
            for (int ty = (int)(area.Min.Y/20); ty <= (int)(area.Max.Y/20); ty++)
            {
                var tile = terrain.GetTile(tx, ty);
                if (tile.IsBlocked || tile.CellIndex < 0 || tile.CellIndex >= terrain.Cells.Count || terrain.Cells[tile.CellIndex].IsBlocked)
                { error = "BlockedOrUnknownNativeArea"; return false; }
            }
            foreach (var edge in terrain.GlobalEdges.Cast<FunSro.NavMeshApi.Edges.NavMeshEdge>().Concat(terrain.InternalEdges))
                if ((edge.IsBlocked || (edge.IsRailing && edge.IsGlobalLinker) || (!edge.HasNeighbour && !edge.IsGlobalLinker))
                    && area.Intersects(edge.Line))
                { error = "NativeTerrainBoundary: " + edge; return false; }
            foreach (var instance in terrain.Instances)
            {
                if (cancellation.IsCancellationRequested) { error = "Cancelled"; return false; }
                if (instance.NavMeshObj == null) { error = "UnknownObjectGeometry"; return false; }
                var bounds=instance.NavMeshObj.BoundingBox;
                var projected=new[] {
                    Vector3.Transform(new Vector3(bounds.Min.X,0,bounds.Min.Z),instance.LocalToWorld),
                    Vector3.Transform(new Vector3(bounds.Min.X,0,bounds.Max.Z),instance.LocalToWorld),
                    Vector3.Transform(new Vector3(bounds.Max.X,0,bounds.Min.Z),instance.LocalToWorld),
                    Vector3.Transform(new Vector3(bounds.Max.X,0,bounds.Max.Z),instance.LocalToWorld)
                };
                if(projected.Max(p=>p.X)<area.Min.X || projected.Min(p=>p.X)>area.Max.X
                    ||projected.Max(p=>p.Z)<area.Min.Y || projected.Min(p=>p.Z)>area.Max.Y) continue;
                foreach (var edge in instance.NavMeshObj.Edges)
                {
                    bool outline = !edge.HasNeighbour && !instance.TryGetLinkEdge(edge.Index, out _);
                    if (!(edge.IsBlocked || (edge.IsRailing && edge.IsGlobalLinker) || outline
                        || (edge.EventZone.Flag & FunSro.NavMeshApi.Object.NavMeshEventZoneFlag.All) != 0)) continue;
                    var line = new FunSro.NavMeshApi.Mathematics.LineF(
                        Vector3.Transform(edge.Line.Min, instance.LocalToWorld),
                        Vector3.Transform(edge.Line.Max, instance.LocalToWorld));
                    if (area.Intersects(line))
                    { error = "NativeObjectBoundary: " + instance + "; " + edge; return false; }
                }
            }
        }
        var center = new Position((minX+maxX)/2, (minY+maxY)/2) { ZOffset = from.ZOffset };
        if (!center.TryGetNavMeshTransform(out var middle) || middle.Instance != null)
        { error = "UnknownOrMultiLevelArea"; return false; }
        foreach (float x in new[] { minX, (minX+maxX)/2, maxX })
        foreach (float y in new[] { minY, (minY+maxY)/2, maxY })
        {
            if (cancellation.IsCancellationRequested) { error = "Cancelled"; return false; }
            var p = new Position(x,y) { ZOffset = from.ZOffset };
            if (!p.TryGetNavMeshTransform(out var cell) || cell.Instance != null)
            { error = "UnknownOrMultiLevelArea"; return false; }
            if (p.DistanceTo(center) > .01 && !NavMeshManager.Raycast(new(cell),new(middle),NavMeshRaycastType.Move))
            { error = "DisconnectedNativeArea"; return false; }
        }
        if (from.DistanceTo(to) > .01 && !HasLineOfSight(from,to))
        { error = "NativeCenterSegmentBlocked"; return false; }
        return true;
    }
    // Package policy only; developer builds keep global planning available.
    internal static readonly bool DailyLocalRoutesOnly = System.IO.File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "DailyLocalRoutesOnly.flag"));
    private const float GridSize = 10f;
    private const float MaximumMoveStep = 85f;
    private const float SearchMargin = 350f;
    private const int MaximumExpandedNodes = 160000;

    private static readonly (int X, int Y, float Cost)[] Neighbours =
    {
        (1, 0, 1f),
        (-1, 0, 1f),
        (0, 1, 1f),
        (0, -1, 1f),
        (1, 1, 1.414214f),
        (1, -1, 1.414214f),
        (-1, 1, 1.414214f),
        (-1, -1, 1.414214f),
    };

    /// <summary>
    ///     Tries to build a route from <paramref name="source" /> to <paramref name="destination" />.
    /// </summary>
    public static bool TryBuild(Position source, Position destination, out List<Position> route, out string error)
        => TryBuildLocal(source,destination,out route,out error,!DailyLocalRoutesOnly);

    internal static bool TryBuildLocal(Position source, Position destination, out List<Position> route, out string error, bool allowNativeGraph = false, float gridSize = GridSize, CancellationToken cancellation = default)
        => TryBuildLocalCore(source,destination,out route,out error,allowNativeGraph,gridSize,null,cancellation);

    internal static bool TryBuildObstacleDetour(Position start, Position goal, CancellationToken cancellation,
        out List<Position> steps, out string plan)
    {
        const float clearance = .75f;
        const double maxDistance = 48;
        steps = null;
        plan = "NoSafeLocalDetour";
        var distance = start.DistanceTo(goal);
        if (start.Region.IsDungeon || goal.Region.IsDungeon || !double.IsFinite(distance)
            || distance < 2 || distance > 30 || cancellation.IsCancellationRequested)
            return false;

        string failure = null;
        bool Clear(Position a, Position b)
        {
            bool clear = CheckObservedEnvelope(a, b, clearance, cancellation, out var reason);
            if (!clear) failure ??= reason;
            return clear;
        }
        bool Build(Position origin, List<Position> prefix)
        {
            // Validate the same corridor during A* expansion and smoothing.
            // Testing only the shortest centre-line after planning can discard
            // a usable wider route on the opposite side.
            if (!TryBuildLocalCore(origin, goal, out var route, out var error, false, 2f, Clear, cancellation))
            {
                failure ??= error;
                return false;
            }
            return AppendObstacleLegs(start, origin, goal, route, prefix, Clear, maxDistance, out _)
                && prefix.Count >= 2;
        }

        var direct = new List<Position>();
        if (Build(start, direct))
        {
            steps = direct;
            plan = "NativeLocalAStar";
            return true;
        }

// Phase 2: Wide-angle backtrack search - try lateral offsets before retreating
        var blockedOrigin = new Vector2(start.X, start.Y);
        var forward = new Vector2(goal.X, goal.Y) - blockedOrigin;
        var forwardDist = forward.Length();
        if (forwardDist > 0.01f)
        {
            forward = Vector2.Normalize(forward);
            var lateral = new Vector2(-forward.Y, forward.X);

            // Try wide-angle lateral offsets (±90°, ±135°) to find alternate corridors
            foreach (var side in new[] { -1, 1 })
            {
                foreach (var angleMult in new[] { 1.0f, 1.5f }) // 90° and 135°
                {
                    var angle = MathF.PI / 2 * angleMult;
                    var offsetDir = new Vector2(
                        forward.X * MathF.Cos(angle) - forward.Y * MathF.Sin(angle) * side,
                        forward.X * MathF.Sin(angle) * side + forward.Y * MathF.Cos(angle)
                    );
                    var lateralOffset = blockedOrigin + offsetDir * 5f; // 5m lateral shift
                    var pivot = new Position(lateralOffset.X, lateralOffset.Y) { ZOffset = start.ZOffset };

                    if (!TryResolveEndpoint(pivot, "WideLateral", out pivot, out _))
                        continue;

                    var lateralSteps = new List<Position>();
                    if (Build(pivot, lateralSteps))
                    {
                        // Add approach leg from start to pivot
                        var approachSteps = new List<Position>();
                        if (AppendObstacleLegs(start, start, goal, new[] { pivot }, approachSteps, Clear, maxDistance, out _)
                            && approachSteps.Count >= 1)
                        {
                            steps = approachSteps.Concat(lateralSteps).ToList();
                            plan = side < 0 ? "WideLateralLeft" : "WideLateralRight";
                            return true;
                        }
                    }
                }
            }

            // Task 2: True 180° backward search for NEW movements (no B023 history)
            // Search rearward corridor by pivoting behind the start position
            var backward = -forward;
            var backwardOffset = blockedOrigin + backward * 6f; // 6m backward shift
            var backwardPivot = new Position(backwardOffset.X, backwardOffset.Y) { ZOffset = start.ZOffset };

            if (TryResolveEndpoint(backwardPivot, "Backward180", out backwardPivot, out _))
            {
                var backwardSteps = new List<Position>();
                if (Build(backwardPivot, backwardSteps))
                {
                    // Add approach leg from start to backward pivot
                    var approachSteps = new List<Position>();
                    if (AppendObstacleLegs(start, start, goal, new[] { backwardPivot }, approachSteps, Clear, maxDistance, out _)
                        && approachSteps.Count >= 1)
                    {
                        steps = approachSteps.Concat(backwardSteps).ToList();
                        plan = "Backward180";
                        return true;
                    }
                }
            }

            // Also try rearward-left and rearward-right (±135° from backward = ±45° from forward)
            foreach (var side in new[] { -1, 1 })
            {
                var angle = MathF.PI * 0.75f * side; // ±135° from forward = ±45° from backward
                var offsetDir = new Vector2(
                    forward.X * MathF.Cos(angle) - forward.Y * MathF.Sin(angle) * side,
                    forward.X * MathF.Sin(angle) * side + forward.Y * MathF.Cos(angle)
                );
                var rearLateralOffset = blockedOrigin + offsetDir * 6f;
                var rearPivot = new Position(rearLateralOffset.X, rearLateralOffset.Y) { ZOffset = start.ZOffset };

                if (!TryResolveEndpoint(rearPivot, "RearLateral", out rearPivot, out _))
                    continue;

                var rearSteps = new List<Position>();
                if (Build(rearPivot, rearSteps))
                {
                    var approachSteps = new List<Position>();
                    if (AppendObstacleLegs(start, start, goal, new[] { rearPivot }, approachSteps, Clear, maxDistance, out _)
                        && approachSteps.Count >= 1)
                    {
                        steps = approachSteps.Concat(rearSteps).ToList();
                        plan = side < 0 ? "RearLateralLeft" : "RearLateralRight";
                        return true;
                    }
                }
            }
        }

        plan += ": " + (failure ?? "StepOrDistanceBudget");
        return false;
    }

    internal static bool TryBuildObstacleRetreat(Position start, Position goal, CancellationToken cancellation,
        out Position retreat)
    {
        retreat = default;
        var distance = start.DistanceTo(goal);
        if (!double.IsFinite(distance) || distance < 2 || cancellation.IsCancellationRequested)
            return false;
        var candidate = new Position(start.X - (goal.X - start.X) * (float)(4 / distance),
            start.Y - (goal.Y - start.Y) * (float)(4 / distance)) { ZOffset = start.ZOffset };
        return TryResolveEndpoint(candidate, "Retreat", out retreat, out _)
            && CheckObservedEnvelope(start, retreat, .75f, cancellation, out _);
    }

    internal static List<Position> SelectObservedRetreat(Position start, Position goal, IReadOnlyList<Position> history,
        Func<Position, Position, bool> clear)
    {
        var steps = new List<Position>(3);
        var previous = start;
        var forward = new Vector2(goal.X - start.X, goal.Y - start.Y);
        foreach (var point in history)
        {
            var distance = previous.DistanceTo(point);
            if (distance < 1.25) continue;
            var delta = new Vector2(point.X - previous.X, point.Y - previous.Y);
            if (point.Region.Id != start.Region.Id || distance > 6 || start.DistanceTo(point) > 14
                || Vector2.Dot(delta, forward) >= 0 || !clear(previous, point))
                break;
            steps.Add(point);
            previous = point;
            if (steps.Count == 3) break;
        }
        return steps;
    }

    internal static bool TryBuildObservedObstacleDetour(Position start, Position goal, IReadOnlyList<Position> history,
        CancellationToken cancellation, out List<Position> steps, out string plan, string exclude = null,
        Position? blockageStart = null, Position? failedLeg = null)
    {
        steps = null;
        plan = "NoSafeObservedBacktrack";
        var distance = start.DistanceTo(goal);
        if (start.Region.IsDungeon || start.Region.Id != goal.Region.Id || !double.IsFinite(distance)
            || distance < 5 || distance > 30 || cancellation.IsCancellationRequested)
            return false;

        // Keep both candidate routes clear of the approach that just failed.
        var blocked = blockageStart ?? start;
        var blockedOrigin = new Vector2(blocked.X, blocked.Y);
        var forward = Vector2.Normalize(new Vector2(goal.X, goal.Y) - blockedOrigin);
        var lateral = new Vector2(-forward.Y, forward.X);
        var failedApproach = blockedOrigin + forward * 2.5f;
        bool Clear(Position a, Position b)
        {
            var from = new Vector2(a.X, a.Y);
            var delta = new Vector2(b.X, b.Y) - from;
            float lengthSquared = delta.LengthSquared();
            float t = lengthSquared == 0 ? 0 : Math.Clamp(Vector2.Dot(failedApproach - from, delta) / lengthSquared, 0, 1);
            if (failedLeg is Position failed)
            {
                var failedOffset = new Vector2(failed.X, failed.Y) - from;
                float along = lengthSquared == 0 ? 0 : Math.Clamp(Vector2.Dot(failedOffset, delta) / lengthSquared, 0, 1);
                if (Vector2.Distance(failedOffset, delta * along) < 1f) return false;
            }
            return Vector2.Distance(failedApproach, from + delta * t) >= 1.75f
                && CheckObservedEnvelope(a, b, .75f, cancellation, out _);
        }

        var retreat = failedLeg.HasValue ? new List<Position>() : SelectObservedRetreat(start, goal, history, Clear);
        if (!failedLeg.HasValue && retreat.Count < 2) return false;
        var rear = retreat.Count == 0 ? start : retreat[^1];
        double bestLength = 48;
        foreach (int side in new[] { -1, 1 })
        {
            var sidePlan = side < 0 ? "ObservedBacktrackRight" : "ObservedBacktrackLeft";
            if (sidePlan == exclude) continue;
            var offset = blockedOrigin + lateral * (4 * side);
            var pivot = new Position(offset.X, offset.Y) { ZOffset = start.ZOffset };
            if (!TryResolveEndpoint(pivot, "ObstacleSide", out pivot, out _)
                || !TryBuildLocalCore(rear, pivot, out var approach, out _, false, 2f, Clear, cancellation)
                || !TryBuildLocalCore(pivot, goal, out var finish, out _, false, 2f, Clear, cancellation))
                continue;

            var route = new List<Position>(retreat);
            if (!AppendObstacleLegs(start, rear, goal, approach.Concat(finish), route, Clear, bestLength, out var length))
                continue;
            bestLength = length;
            steps = route;
            plan = sidePlan;
        }
        return steps != null;
    }

    private static bool AppendObstacleLegs(Position start, Position origin, Position goal, IEnumerable<Position> route,
        List<Position> steps, Func<Position, Position, bool> clear, double budget, out double length)
    {
        var previous = start;
        length = 0;
        foreach (var point in steps)
        {
            length += previous.DistanceTo(point);
            previous = point;
        }
        previous = origin;
        foreach (var endpoint in route)
        {
            var span = previous.DistanceTo(endpoint);
            if (span < .1) continue;
            var from = previous;
            int count = (int)Math.Ceiling(span / 6);
            for (int i = 1; i <= count; i++)
            {
                float fraction = (float)i / count;
                var point = new Position(from.X + (endpoint.X - from.X) * fraction,
                    from.Y + (endpoint.Y - from.Y) * fraction)
                { ZOffset = from.ZOffset + (endpoint.ZOffset - from.ZOffset) * fraction };
                if (steps.Count >= 10 || !TryResolveEndpoint(point, "ObstacleLeg", out point, out _)
                    || previous.DistanceTo(point) < 1.25 || (length += previous.DistanceTo(point)) > budget
                    || !clear(previous, point))
                    return false;
                steps.Add(point);
                previous = point;
            }
        }
        return previous.DistanceTo(goal) <= .75;
    }

    private static bool TryBuildLocalCore(Position source, Position destination, out List<Position> route,
        out string error, bool allowNativeGraph, float gridSize, Func<Position,Position,bool> segmentConstraint,
        CancellationToken cancellationOverride)
    {
        route = null;
        error = null;

        if (DailyLocalRoutesOnly && source.DistanceTo(destination) > 1000f)
        { error = "Daily release: automatic routes are local only (1000m). Select an existing walkscript or explicitly enable Reverse; settings were not changed."; return false; }

        if (source.Region.IsDungeon || destination.Region.IsDungeon)
        {
            error = FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRoutePathfinder.acf307c452", "Automatic routing supports outdoor maps only.");
            return false;
        }

        if (!TryResolveEndpoint(source, "Start", out source, out error)) return false;
        if (!TryResolveEndpoint(destination, "Training", out destination, out error)) return false;

        if(source.Region.Id==destination.Region.Id && source.DistanceTo(destination)<.01 && Math.Abs(source.ZOffset-destination.ZOffset)<.01)
        {route=new List<Position>{destination};return true;}

        if (HasLineOfSight(source, destination) && (segmentConstraint == null || segmentConstraint(source,destination)))
        {
            route = SplitStraightLine(source, destination);
            return Validate(source, destination, route, out error);
        }

        var cancellation=cancellationOverride.CanBeCanceled ? cancellationOverride
            : Kernel.OfflineMode ? default(System.Threading.CancellationToken) : Kernel.Bot?.TokenSource?.Token ?? default;
        var startNode = GridNode.FromPosition(source,gridSize);
        var goalNode = GridNode.FromPosition(destination,gridSize);

        var minX = (int)MathF.Floor((MathF.Min(source.X, destination.X) - SearchMargin) / gridSize);
        var maxX = (int)MathF.Ceiling((MathF.Max(source.X, destination.X) + SearchMargin) / gridSize);
        var minY = (int)MathF.Floor((MathF.Min(source.Y, destination.Y) - SearchMargin) / gridSize);
        var maxY = (int)MathF.Ceiling((MathF.Max(source.Y, destination.Y) + SearchMargin) / gridSize);

        var open = new PriorityQueue<GridNode, float>();
        var costs = new Dictionary<GridNode, float> { [startNode] = 0f };
        var parents = new Dictionary<GridNode, GridNode>();
        var positions = new Dictionary<GridNode, Position> { [startNode] = source };
        var closed = new HashSet<GridNode>();

        open.Enqueue(startNode, Heuristic(startNode, goalNode));

        var searchWatch=System.Diagnostics.Stopwatch.StartNew();
        var found = false;
        var finalNode = default(GridNode);

        while (open.Count > 0 && closed.Count < MaximumExpandedNodes)
        {
            if(searchWatch.ElapsedMilliseconds>(DailyLocalRoutesOnly?5000:(gridSize<GridSize?3000:30000))){error="Local navigation planning time budget exhausted.";return false;}
            if(cancellation.IsCancellationRequested){error="Navigation cancelled; no route published.";return false;}
            var current = open.Dequeue();
            if (!closed.Add(current))
                continue;

            var currentPosition = positions[current];

            if (current.DistanceSquared(goalNode) <= 2 && HasLineOfSight(currentPosition, destination)
                && (segmentConstraint == null || segmentConstraint(currentPosition,destination)))
            {
                finalNode = current;
                found = true;
                break;
            }

            foreach (var (dx, dy, cost) in Neighbours)
            {
                var neighbour = new GridNode(current.X + dx, current.Y + dy);
                if (neighbour.X < minX || neighbour.X > maxX || neighbour.Y < minY || neighbour.Y > maxY)
                    continue;

                if (closed.Contains(neighbour))
                    continue;

                if (!positions.TryGetValue(neighbour, out var neighbourPosition))
                {
                    if (!TryResolve(new Position(neighbour.X * gridSize, neighbour.Y * gridSize) { ZOffset = currentPosition.ZOffset }, out neighbourPosition))
                        continue;

                    positions[neighbour] = neighbourPosition;
                }

                if (!HasLineOfSight(currentPosition, neighbourPosition))
                    continue;
                if (segmentConstraint != null && !segmentConstraint(currentPosition,neighbourPosition)) continue;

                var newCost = costs[current] + cost;
                if (costs.TryGetValue(neighbour, out var existingCost) && newCost >= existingCost)
                    continue;

                costs[neighbour] = newCost;
                parents[neighbour] = current;
                open.Enqueue(neighbour, newCost + Heuristic(neighbour, goalNode));
            }
        }

        if (found)
        {
            var reversed = new List<Position> { destination, positions[finalNode] };

            var node = finalNode;
            while (parents.TryGetValue(node, out var parent))
            {
                node = parent;
                reversed.Add(positions[node]);
            }

            reversed.Reverse();
            route = Smooth(reversed, segmentConstraint);

            return Validate(source, destination, route, out error);
        }

        if (DailyLocalRoutesOnly)
        { error = "Daily release: no verified local route. Global fallback disabled; select a valid walkscript or explicitly enable Reverse."; return false; }
        if(segmentConstraint != null) {error="No clearance-valid local prefix; no unchecked graph fallback.";return false;}

        string nativeError=null;
        if(allowNativeGraph && NativeRegionGraph.TryBuild(source,destination,out route,out nativeError))
            return Validate(source,destination,route,out error);

        if (AutoRouteGraphPathfinder.TryBuild(source, destination, out route, out var graphError))
            return Validate(source, destination, route, out error);

        error =
            closed.Count >= MaximumExpandedNodes
                ? FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRoutePathfinder.bbb8f19b93", "Search area too large; stopped to avoid freezing.")
                : FunSro.Core.Components.LanguageManager.Text("Legacy.AutoRoutePathfinder.a6d7d2debf", "No valid route on client NavMesh.") + (graphError == null ? string.Empty : " " + graphError);
        if(nativeError!=null)error+=" "+nativeError;

        return false;
    }

    /// <summary>
    ///     Formats a position as an FunSro <c>move</c> command.
    /// </summary>
    public static string ToMoveCommand(Position position)
    {
        return string.Join(
            " ",
            "move",
            position.XOffset.ToString("0.###", CultureInfo.InvariantCulture),
            position.YOffset.ToString("0.###", CultureInfo.InvariantCulture),
            position.ZOffset.ToString("0.###", CultureInfo.InvariantCulture),
            position.Region.X.ToString(CultureInfo.InvariantCulture),
            position.Region.Y.ToString(CultureInfo.InvariantCulture)
        );
    }

    private static List<Position> Smooth(IReadOnlyList<Position> raw, Func<Position,Position,bool> segmentConstraint = null)
    {
        var result = new List<Position>();
        var index = 0;

        while (index < raw.Count - 1)
        {
            var next = index + 1;
            var candidate = next + 1;

            while (candidate < raw.Count && raw[index].DistanceTo(raw[candidate]) <= MaximumMoveStep)
            {
                if (HasLineOfSight(raw[index], raw[candidate])
                    && (segmentConstraint == null || segmentConstraint(raw[index],raw[candidate])))
                    next = candidate;

                candidate++;
            }

            result.Add(raw[next]);
            index = next;
        }

        return result;
    }

    /// <summary>
    ///     Number of native move commands a clear straight segment is split into. A 127.45m
    ///     town-entry gap therefore becomes two ~64m connector legs because no single step may
    ///     exceed <see cref="MaximumMoveStep" />. Pure geometry, no NavMesh lookup: reusable by
    ///     offline production-coupled tests.
    /// </summary>
    internal static int DirectLegCount(Position source, Position destination)
    {
        if (source.Region.IsDungeon || destination.Region.IsDungeon) return 0;
        var distance = source.DistanceTo(destination);
        return !double.IsFinite(distance) ? 0 : Math.Max(1, (int)Math.Ceiling(distance / MaximumMoveStep));
    }

    private static List<Position> SplitStraightLine(Position source, Position destination)
    {
        var distance = source.DistanceTo(destination);
        var steps = DirectLegCount(source, destination);
        var result = new List<Position>(steps);

        for (var i = 1; i <= steps; i++)
        {
            var ratio = (float)i / steps;
            var point = new Position(
                source.X + (destination.X - source.X) * ratio,
                source.Y + (destination.Y - source.Y) * ratio
            ) { ZOffset = source.ZOffset + (destination.ZOffset - source.ZOffset) * ratio };

            if (TryResolve(point, out var resolved))
                result.Add(resolved);
        }

        return result;
    }

    // Endpoint diagnostics preserve the saved training centre; no unverified snapping.
    internal static bool TryResolveEndpoint(Position input, string role, out Position resolved, out string error)
    {
        resolved = input; error = null;
        string details = $"{role}: world=({input.X:0.###},{input.Y:0.###}); region={input.Region.Id}; local=({input.XOffset:0.###},{input.YOffset:0.###},{input.ZOffset:0.###})";
        if (!float.IsFinite(input.X) || !float.IsFinite(input.Y) || !float.IsFinite(input.ZOffset)
            || input.X < -25920 || input.X >= 23232 || input.Y < -17664 || input.Y >= 6912)
        { error = "Coordinate conversion invalid. " + details; return false; }
        var normalized = input.Region.IsDungeon ? input : new Position(input.X, input.Y) { ZOffset = input.ZOffset };
        details += $"; normalizedRegion={normalized.Region.Id}; normalizedLocal=({normalized.XOffset:0.###},{normalized.YOffset:0.###}); navmesh=nv_{normalized.Region.Id:X4}.nvm";
        try
        {
            if (!NavMeshManager.TryGetNavMesh((FunSro.NavMeshApi.Mathematics.RID)normalized.Region.Id, out var mesh) || mesh == null)
            { error = "Region navigation data missing or disabled by MapInfo. " + details; return false; }
            if (!TryResolve(normalized, out resolved))
            { error = role + " position outside NavMesh. " + details; return false; }
            return true;
        }
        catch (Exception ex)
        { error = "Region navigation data unavailable: " + ex.GetType().Name + ". " + details; return false; }
    }

    private static bool TryResolve(Position input, out Position resolved)
    {
        // Native movements may carry negative offsets across sector boundaries.
        if (!input.Region.IsDungeon) input = new Position(input.X, input.Y) { ZOffset = input.ZOffset };
        resolved = input;

        if (!input.TryGetNavMeshTransform(out var transform))
            return false;

        resolved = new Position(
            (Region)(ushort)transform.Region,
            transform.Offset.X,
            transform.Offset.Z,
            transform.Offset.Y
        );

        return true;
    }

    internal static bool HasLineOfSight(Position source, Position destination)
    {
        if (!source.TryGetNavMeshTransform(out var sourceTransform)
            || !destination.TryGetNavMeshTransform(out var destinationTransform)
            || !NavMeshManager.Raycast(new(sourceTransform), new(destinationTransform), NavMeshRaycastType.Move)) return false;
        // Terrain raycasts follow cell edges, but NVM also carries blocked tiles
        // inside those edges. Check every intersected native 2m tile before A*
        // or smoothing accepts a segment. Do not change combat/attack raycasts.
        if (source.Region.IsDungeon || sourceTransform.Instance != null || destinationTransform.Instance != null) return true;
        var line = new FunSro.NavMeshApi.Mathematics.LineF(new System.Numerics.Vector2(source.X,source.Y),new System.Numerics.Vector2(destination.X,destination.Y));
        int minX=(int)MathF.Floor(MathF.Min(source.X,destination.X)/2),maxX=(int)MathF.Floor(MathF.Max(source.X,destination.X)/2);
        int minY=(int)MathF.Floor(MathF.Min(source.Y,destination.Y)/2),maxY=(int)MathF.Floor(MathF.Max(source.Y,destination.Y)/2);
        for(int x=minX;x<=maxX;x++) for(int y=minY;y<=maxY;y++)
        {
            var rectangle=new FunSro.NavMeshApi.Mathematics.RectangleF(x*2,y*2,2,2);
            if(!rectangle.Intersects(line))continue;
            var centre=new Position(x*2+1,y*2+1);
            if(!NavMeshManager.TryGetNavMeshTerrain((FunSro.NavMeshApi.Mathematics.RID)centre.Region.Id,out var terrain))return false;
            if(terrain.GetTile((int)(centre.XOffset/20),(int)(centre.YOffset/20)).IsBlocked)return false;
        }
        return true;
    }

    internal static bool Validate(Position source, Position destination, IReadOnlyList<Position> route, out string error,
        Func<Position,Position,bool> lineOfSight = null)
    {
        error = null;
        if (route == null || route.Count == 0 || route[^1].DistanceTo(destination) > 1)
        { error = "Incomplete navigation route; record a route instead."; return false; }
        var clear = lineOfSight ?? HasLineOfSight;
        var prior = source;
        foreach (var point in route)
        {
            // Same region with no 2D displacement is a height resolution, not a traversal:
            // both ends resolve to the same native cell and Raycast deliberately refuses
            // an empty ray. Callers may carry a stale/scripted Z (town scripts record 0),
            // so comparing raw ZOffset here would reject a leg that cannot cross any tile.
            // Continue from the resolved point so the next real leg is checked from it.
            if(point.Region.Id==prior.Region.Id && point.DistanceTo(prior)<.01)
            { prior = point; continue; }
            if (!double.IsFinite(point.DistanceTo(prior)) || point.DistanceTo(prior) > MaximumMoveStep + .1
                || !float.IsFinite(point.ZOffset) || !clear(prior, point))
            { error = "Unverified navigation segment; record a route instead."; return false; }
            prior = point;
        }
        return true;
    }

    private static float Heuristic(GridNode left, GridNode right)
    {
        var dx = Math.Abs(left.X - right.X);
        var dy = Math.Abs(left.Y - right.Y);

        return Math.Max(dx, dy) + 0.414214f * Math.Min(dx, dy);
    }

    private readonly record struct GridNode(int X, int Y)
    {
        public static GridNode FromPosition(Position position,float gridSize = GridSize)
        {
            return new GridNode(
                (int)MathF.Round(position.X / gridSize),
                (int)MathF.Round(position.Y / gridSize)
            );
        }

        public int DistanceSquared(GridNode other)
        {
            var dx = X - other.X;
            var dy = Y - other.Y;

            return dx * dx + dy * dy;
        }
    }
}

