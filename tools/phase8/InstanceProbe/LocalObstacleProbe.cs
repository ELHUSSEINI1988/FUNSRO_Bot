using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.NavMeshApi;

namespace InstanceProbe;

internal static class LocalObstacleProbe
{
    public static int NormalPatrolGuard(string build)
    {
        Kernel.EnableCollisionDetection = true; // Probe's isolated configuration only.
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var canWalk = assembly.GetType("FunSro.Training.Bundle.Movement.MovementBundle", true)
            .GetMethod("CanWalkDirectly", BindingFlags.Static | BindingFlags.NonPublic);
        bool Clear(Position start, Position goal) => (bool)canWalk.Invoke(null, new object[] { start, goal });
        var spawn = new Position(-8387, -2539) { ZOffset = -444.39905f };
        var packet = new Packet(0x34A6);
        packet.WriteUShort(spawn.Region.Id);
        packet.WriteFloat(spawn.XOffset);
        packet.WriteFloat(spawn.ZOffset);
        packet.WriteFloat(spawn.YOffset);
        packet.WriteShort(0);
        packet.WriteBool(false);
        packet.WriteByte(0);
        packet.WriteByte(0);
        packet.WriteShort(0);
        packet.Lock();
        var decoded = Movement.FromPacket(packet).Source;
        if (decoded.Region.Id != spawn.Region.Id || decoded.DistanceTo(spawn) > .01 || decoded.ZOffset != spawn.ZOffset)
            throw new InvalidOperationException("Spawn movement payload did not preserve the server source.");
        Console.WriteLine("PASS Spawn movement payload provides the initial source without a B023 stop");

        var tree = new Position(-8369, -2539) { ZOffset = -436.3714f };
        if (Clear(decoded, tree))
            throw new InvalidOperationException("Native tree collision could still admit the final patrol candidate.");
        Console.WriteLine("PASS The patrol send guard refuses a native tree collision, including the final candidate");

        var safe = new Position(-8384, -2536) { ZOffset = -433.28516f };
        if (!Clear(decoded, safe))
            throw new InvalidOperationException("A clear normal patrol leg was refused.");
        Console.WriteLine("PASS A clear normal patrol leg is admitted without fresh stop evidence");
        Console.WriteLine("NORMAL_PATROL_GUARD 3/3; isolated native NavMesh and fixture spawn payload; no packets sent");
        return 0;
    }

    public static int ReturnRadiusIntegration(string build)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var needsReturn = assembly.GetType("FunSro.Training.Bootstrap", true).GetMethod("NeedsWalkback", flags);
        var cancelReturn = assembly.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true).GetMethod("CanCancelDistanceReturn", flags);
        bool Needs(double distance, int radius, bool town = false)
            => (bool)needsReturn.Invoke(null, new object[] { distance, radius, town });
        bool Cancel(string reason, bool independent, bool stopped, double distance, int radius = 100)
            => (bool)cancelReturn.Invoke(null, new object[] { reason, independent, stopped, distance, radius });
        var cases = new[]
        {
            (!Needs(83, 100) && !Needs(100, 100), "TheOnly stays in camp at 83 m and at the saved 100 m boundary"),
            (Needs(100.1, 100), "Distance Return starts outside the saved boundary"),
            (Needs(26, 25) && !Needs(25, 25), "Small radius is not padded to 80 m"),
            (Needs(10, 100, true), "Town departure is independent of outdoor radius"),
            (Cancel("OutsideTrainingRadius", false, true, 83), "A confirmed inside-camp correction releases distance-only Return"),
            (!Cancel("OutsideTrainingRadius", false, false, 83), "Unsettled or estimated position cannot release a pending Return"),
            (!Cancel("OutsideTrainingRadius", false, true, 100.1), "Confirmed stop outside the radius still needs Return"),
            (!Cancel("OutsideTrainingRadius", true, true, 83) && !Cancel("TownDeparture", false, true, 10)
                && !Cancel("DeathRecovery", false, true, 10), "Independent Return is preserved")
        };
        foreach (var (passed, label) in cases)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        Console.WriteLine($"RETURN_RADIUS_INTEGRATION {cases.Length}/{cases.Length}; no live movement");
        return 0;
    }

    public static int ReturnCorrection(string build, string output)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var needsReturn = assembly.GetType("FunSro.Training.Bootstrap", true).GetMethod("NeedsWalkback", flags);
        var canResume = assembly.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true).GetMethod("CanResumeCorrectedWalk", flags);
        var planner = assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var resolve = planner.GetMethod("TryResolveEndpoint", flags);
        var plan = planner.GetMethod("TryBuildLocal", flags);
        var session = new object();
        var origin = new Position(-8340.2f, -2505.6f);
        var imagePosition = new Position(-8344.3f, -2510.2f);
        var target = new Position(-8347.1f, -2588.3f) { ZOffset = -459.994f };
        int passed = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            passed++;
        }
        bool NeedsReturn(double distance, int radius, bool town)
            => (bool)needsReturn.Invoke(null, new object[] { distance, radius, town });
        bool CanResume(string failure, bool stopped, long seq, long baseline, int attempts = 1)
            => (bool)canResume.Invoke(null, new object[] { failure, stopped, seq, baseline, attempts, 1 });

        Check(origin.DistanceTo(target) > 80 && origin.DistanceTo(target) < 100, "Recorded return start was inside saved radius but outside legacy cutoff");
        Check(!NeedsReturn(origin.DistanceTo(target), 100, false), "Outdoor point already in camp does not start an unnecessary return");
        Check(NeedsReturn(101, 100, false), "An outside-camp return remains required");
        Check(NeedsReturn(18, 10, false), "A short walk outside its saved radius retains its preflight");
        Check(NeedsReturn(83, 100, true), "Town departure remains independent");

        var accepted = new WaypointPositions.Sample(12, 1063, target, session) { Origin = "B021DestinationAccepted" };
        var correction = new WaypointPositions.Sample(11, 1063, imagePosition, session) { Origin = "B021Source" };
        var stopped = new WaypointPositions.Sample(13, 2850, imagePosition, session) { Origin = "B023StopPosition" };
        bool IsStop(WaypointPositions.Sample sample, WaypointPositions.Sample latest, long now = 2900, bool current = true)
            => WaypointPositions.IsStoppedAfterMove(sample, accepted, latest, session, now, current, false);
        var progress = new WaypointProgress(origin, target, 10, 1000);
        Check(progress.ObserveCompatibility(1063, imagePosition, correction, session, true, true, false, true)
            == "ServerPositionCorrection", "Incident-shaped B021 source correction invalidates the estimated route");
        Check(!IsStop(correction, accepted) && !IsStop(null, accepted), "A B021 source or missing arrival cannot release the route");
        Check(IsStop(stopped, accepted) && CanResume("ServerPositionCorrection", true, stopped.Sequence, accepted.Sequence),
            "Fresh stopped evidence arriving after the previous 1.2-second grace permits one replan");
        Check(!IsStop(stopped, accepted, now: 6000), "Old stop sample cannot release a current correction");
        Check(!IsStop(stopped with { Session = new object() }, accepted), "Another session cannot release the current route");
        Check(!IsStop(stopped, accepted with { Sequence = 14 }), "Late superseding movement prevents another send");
        Check(!IsStop(stopped, null) && !IsStop(stopped, accepted, current: false), "Superseded angle movement and Stop both revoke admission");
        Check(!CanResume("PositionEvidenceUnavailable", false, 0, 12)
            && !CanResume("MoveNotAcknowledged", true, 13, 12), "Missing arrival and unacknowledged requests are not corrections or collision");
        Check(!CanResume("ServerPositionCorrection", true, 13, 12, attempts: 2), "Mandatory Return stays fenced after recovery budget is exhausted");

        Position Resolve(Position position)
        {
            object[] args = { position, "ArabiaOffline", null, null };
            Check((bool)resolve.Invoke(null, args), $"NavMesh resolved {position.X:0.0},{position.Y:0.0}");
            return (Position)args[2];
        }
        var actual = Resolve(imagePosition);
        var endpoint = Resolve(target);
        actual.TryGetNavMeshTransform(out var a);
        endpoint.TryGetNavMeshTransform(out var b);
        bool rayClear = NavMeshManager.Raycast(new(a), new(b), NavMeshRaycastType.Move, out var hit);
        object[] call = { actual, endpoint, null, null, false, 10f };
        bool routeFound = (bool)plan.Invoke(null, call);
        var route = routeFound ? (List<Position>)call[2] : new List<Position>();
        var previous = actual;
        double length = 0;
        foreach (var point in route) { length += previous.DistanceTo(point); previous = point; }
        File.WriteAllText(Path.Combine(output, "return-correction.json"), JsonSerializer.Serialize(new
        {
            reportedPosition = new { actual.X, actual.Y, actual.ZOffset },
            target = new { endpoint.X, endpoint.Y, endpoint.ZOffset }, rayClear, hit = hit?.ToString(),
            routeFound, routeError = call[3], length,
            points = route.Select(p => new { p.X, p.Y, p.ZOffset }), live = false
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"RETURN_CORRECTION {passed}/{passed}; rayClear={rayClear}; nativePlan={routeFound}; no live movement");
        return 0;
    }

    public static int Run(string build, string output)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var runner = assembly.GetType("FunSro.Training.Bundle.Movement.LocalObstacleRecovery", true);
        var confirmed = runner.GetMethod("ConfirmedLeg", flags);
        var planner = assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var plan = planner.GetMethod("TryBuildObstacleDetour", flags);
        var retreatPlan = planner.GetMethod("TryBuildObstacleRetreat", flags);
        var resolve = planner.GetMethod("TryResolveEndpoint", flags);
        var session = new object();
        var origin = new Position(-8375, -2539);
        var target = new Position(-8371, -2539);
        var acceptance = new WaypointPositions.Sample(3, 100, target, session) { Origin = "B021DestinationAccepted" };
        var stop = new WaypointPositions.Sample(4, 200, target, session) { Origin = "B023StopPosition" };
        int passed = 0;
        void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            passed++;
        }
        bool Arrived(WaypointPositions.Sample observation, WaypointPositions.Sample ack, bool moving = false)
            => (bool)confirmed.Invoke(null, new object[] { observation, ack, session, 250L, origin, target, moving });

        Check(Arrived(stop, acceptance), "Matching acceptance plus fresh stopped displacement");
        Check(!Arrived(stop, null), "No response cannot authorize the next leg");
        Check(!Arrived(null, acceptance), "Acceptance alone is not physical arrival");
        Check(!Arrived(stop with { Position = origin }, acceptance), "Server correction at the source does not show progress");
        Check(!Arrived(stop with { Sequence = 2 }, acceptance), "Out-of-order stop is rejected");
        Check(!Arrived(stop, acceptance with { Position = origin }), "Unrelated destination is rejected");
        Check(!Arrived(stop, acceptance, true), "Moving actor cannot launch the next leg");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        object[] cancelledPlan = { origin, target, cancelled.Token, null, null };
        Check(!(bool)plan.Invoke(null, cancelledPlan) && cancelledPlan[3] == null, "Stop prevents publishing an alternative");

        bool Resolve(Position input, out Position resolved)
        {
            object[] args = { input, "Probe", null, null };
            bool found = (bool)resolve.Invoke(null, args);
            resolved = (Position)args[2];
            return found;
        }
        var collisionCases = new List<object>();
        var sides = new HashSet<string>();
        var styles = new HashSet<string>();
        int blockedPlans = 0;
        int safeRetreats = 0, blockedRetreats = 0;
        // Bounded offline search close to the reported world coordinates. These
        // destinations are map fixtures, not captured or authorized live commands.
        foreach (var offset in new[] { (0, 0), (12, 0), (-12, 0), (0, 12), (0, -12), (8, 0), (-8, 0), (0, 8), (0, -8) })
        {
            if (!Resolve(new Position(origin.X + offset.Item1, origin.Y + offset.Item2), out var start)
                || !start.TryGetNavMeshTransform(out var from)) continue;
            for (int direction = 0; direction < 8; direction++)
            {
                double angle = direction * Math.PI / 4;
                var candidate = new Position(start.X + (float)Math.Cos(angle) * 18,
                    start.Y + (float)Math.Sin(angle) * 18) { ZOffset = start.ZOffset };
                if (!Resolve(candidate, out var end) || !end.TryGetNavMeshTransform(out var to)
                    || NavMeshManager.Raycast(new(from), new(to), NavMeshRaycastType.Move, out var hit) || hit == null)
                    continue;
                object[] call = { start, end, CancellationToken.None, null, null };
                bool found = (bool)plan.Invoke(null, call);
                object[] retreatCall = { start, end, CancellationToken.None, null };
                bool hasRetreat = (bool)retreatPlan.Invoke(null, retreatCall);
                var retreat = (Position)retreatCall[3];
                if (hasRetreat)
                {
                    if (!retreat.TryGetNavMeshTransform(out var behind)
                        || !NavMeshManager.Raycast(new(from), new(behind), NavMeshRaycastType.Move)
                        || Math.Abs(start.DistanceTo(retreat) - 4) > .1
                        || retreat.DistanceTo(end) <= start.DistanceTo(end))
                        throw new InvalidOperationException("Planner exposed an invalid retreat");
                    safeRetreats++;
                }
                else blockedRetreats++;
                var path = found ? (List<Position>)call[3] : new List<Position>();
                double length = 0;
                var previous = start;
                foreach (var point in path)
                {
                    if (!previous.TryGetNavMeshTransform(out var a) || !point.TryGetNavMeshTransform(out var b)
                        || !NavMeshManager.Raycast(new(a), new(b), NavMeshRaycastType.Move)
                        || previous.DistanceTo(point) > 6.01)
                        throw new InvalidOperationException("Planner exposed an invalid leg");
                    length += previous.DistanceTo(point);
                    previous = point;
                }
                string side = null;
                if (found)
                {
                    var lateral = path.Select(p => (end.X - start.X) * (p.Y - start.Y)
                        - (end.Y - start.Y) * (p.X - start.X)).OrderByDescending(x => Math.Abs(x)).First();
                    side = lateral < 0 ? "right" : "left";
                    sides.Add(side);
                    styles.Add((string)call[4]);
                }
                else blockedPlans++;
                collisionCases.Add(new
                {
                    source = new { start.X, start.Y, z = start.ZOffset },
                    target = new { end.X, end.Y, z = end.ZOffset },
                    hit = hit.ToString(), found, style = call[4], side, length,
                    retreat = hasRetreat ? new { retreat.X, retreat.Y, z = retreat.ZOffset } : null,
                    points = path.Select(p => new { p.X, p.Y, z = p.ZOffset })
                });
                if (sides.Count == 2 && blockedPlans > 0 && styles.Count == 2) break;
            }
            if (sides.Count == 2 && blockedPlans > 0 && styles.Count == 2) break;
        }
        File.WriteAllText(Path.Combine(output, "arabia-obstacle.json"),
            JsonSerializer.Serialize(new { cases = collisionCases, styles, sides, blockedPlans, safeRetreats, blockedRetreats },
                new JsonSerializerOptions { WriteIndented = true }));
        Check(collisionCases.Count > 0, "Original Arabia Coast NavMesh contains a direct collision near the reported location");
        Check(sides.Contains("left"), "Existing local A* finds a safe left bypass");
        Check(sides.Contains("right"), "Existing local A* finds a safe right bypass");
        Check(blockedPlans > 0, "Unusable local paths are refused");
        Check(safeRetreats > 0, "A safe rear step resolves and clears native geometry");
        Check(blockedRetreats > 0, "A rear obstruction refuses the retreat");
        Console.WriteLine($"LOCAL_OBSTACLE {passed}/{passed}; sides={string.Join(',', sides)}; styles={string.Join(',', styles)}; no live movement");
        return 0;
    }
}
