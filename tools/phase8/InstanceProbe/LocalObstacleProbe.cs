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
    public static int ObservedBacktrack(string build, bool replay = false, bool failBoth = false)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var planner = assembly.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var select = planner.GetMethod("SelectObservedRetreat", flags);
        var buildRoute = planner.GetMethod("TryBuildObservedObstacleDetour", flags);
        var resolve = planner.GetMethod("TryResolveEndpoint", flags);
        var recovery = assembly.GetType("FunSro.Training.Bundle.Movement.LocalObstacleRecovery", true);
        var suspects = recovery.GetMethod("SuspectsUnmappedObstacle", flags);
        var session = new object();
        var start = new Position(-8342, -2585);
        var goal = new Position(-8330, -2585);
        var move = new WaypointPositions.MoveAttempt(1, 1000, session, new object(), "Patrol", 0, start, goal,
            null, 1, true, 0x7021);
        var source = new WaypointPositions.Sample(2, 1100, start, session) { Origin = "B021Source" };
        var accepted = new WaypointPositions.Sample(3, 1100, goal, session)
            { Origin = "B021DestinationAccepted", CommandSource = source };
        var stop = new WaypointPositions.Sample(4, 1200, new Position(start.X + 1, start.Y), session)
            { Origin = "B023StopPosition" };
        bool Suspect(WaypointPositions.Sample ack, WaypointPositions.Sample fix, bool moving = false)
            => (bool)suspects.Invoke(null, new object[] { move, ack, fix, session, 1250L, moving });
        var rear = new[] { new Position(-8345, -2585), new Position(-8349, -2585) };
        List<Position> Retreat(Func<Position, Position, bool> clear)
            => (List<Position>)select.Invoke(null, new object[] { start, goal, rear, clear });
        int count = 0;
        void Check(bool success, string label)
        {
            if (!success) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            count++;
        }
        Check(Suspect(accepted, stop), "A settled low-progress Patrol can suspect an unmapped obstacle");
        Check(!Suspect(null, stop) && !Suspect(accepted, null) && !Suspect(accepted, stop, true),
            "Unknown movement cannot authorize backtracking");
        Check(!Suspect(accepted, stop with { Position = new Position(start.X + 6, start.Y) })
            && !Suspect(accepted, stop with { Session = new object() }), "A correction or another session cannot masquerade as low progress");
        Check(Retreat((_, _) => true).Count == 2 && Retreat((_, _) => false).Count == 0,
            "Use two short historical steps only where the rear corridor is clear");

        Position? Resolve(float x, float y)
        {
            object[] args = { new Position(x, y), "BacktrackFixture", null, null };
            return (bool)resolve.Invoke(null, args) ? (Position)args[2] : null;
        }
        bool Plan(Position from, Position to, Position[] history, string excluded, CancellationToken token)
        {
            object[] args = { from, to, history, token, null, null, excluded, null, null };
            if (!(bool)buildRoute.Invoke(null, args)) return false;
            var path = (List<Position>)args[4];
            if (path.Count < 3 || path.Count > 10 || path[0].DistanceTo(history[0]) > .1
                || path[1].DistanceTo(history[1]) > .1 || path[^1].DistanceTo(to) > .75
                || (string)args[5] == excluded) throw new InvalidOperationException("Invalid route or repeated side");
            foreach (var step in path)
            {
                if (from.DistanceTo(step) > 6.05 || from.HasCollisionBetween(step, NavMeshRaycastType.Move))
                    throw new InvalidOperationException("Backtrack planner exposed a blocked or oversized leg");
                from = step;
            }
            return true;
        }
        Kernel.EnableCollisionDetection = true;
        bool left = false, right = false;
        foreach (var (x, y) in new[] { (-8342, -2585), (-8358, -2575), (-8325, -2570), (-8310, -2516), (-8362, -2597) })
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            if (left && right) break;
            if (Resolve(x, y) is not Position a || Resolve(x + 12 * dx, y + 12 * dy) is not Position b
                || Resolve(x - 3 * dx, y - 3 * dy) is not Position rear1
                || Resolve(x - 6 * dx, y - 6 * dy) is not Position rear2) continue;
            var history = new[] { rear1, rear2 };
            left |= Plan(a, b, history, "ObservedBacktrackRight", CancellationToken.None);
            right |= Plan(a, b, history, "ObservedBacktrackLeft", CancellationToken.None);
            if (replay && left && right && Plan(a, b, history, null, CancellationToken.None))
                return ReplayBacktrack(assembly, a, b, history, failBoth);
        }
        if (replay) throw new InvalidOperationException("No Arabia Coast replay fixture");
        Check(left && right, "Arabia Coast A* independently validates both lateral alternatives");
        Check(!Plan(start, goal, Array.Empty<Position>(), null, CancellationToken.None),
            "Insufficient history denies both speculative sides");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Check(!Plan(start, goal, rear, null, cancelled.Token), "Stop prevents publication of a backtrack route");
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var actor = new Player(0);
        var record = typeof(WaypointPositions).GetMethod("RecordDestination", flags, null,
            new[] { typeof(Player), typeof(Position), typeof(object), typeof(Position?) }, null);
        var reached = new Position(start.X + 3, start.Y);
        record.Invoke(null, new object[] { actor, reached, session, start });
        WaypointPositions.Record(actor, stop.Position, session, "B023StopPosition");
        var now = Environment.TickCount64;
        Check(WaypointPositions.ReadTraversed(actor, session, start.Region.Id, now).Count == 0,
            "An off-goal stop cannot create historical traversal evidence");
        WaypointPositions.Record(actor, reached, session, "B023StopPosition");
        var trail = WaypointPositions.ReadTraversed(actor, session, start.Region.Id, now + 10);
        Check(trail.Count == 2 && trail[0].DistanceTo(reached) < .01 && trail[1].DistanceTo(start) < .01
            && WaypointPositions.ReadTraversed(actor, new object(), start.Region.Id, now + 10).Count == 0
            && WaypointPositions.ReadTraversed(actor, session, start.Region.Id, now + 61000).Count == 0,
            "Only recent packet-derived traversal endpoints for the current session are exposed");
        Console.WriteLine($"OBSERVED_BACKTRACK {count}/{count}; no live input");
        return 0;
    }

    private static int ReplayBacktrack(Assembly training, Position start, Position goal, Position[] rear, bool failBoth)
    {
        const BindingFlags hidden = BindingFlags.NonPublic;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream,
            System.Net.Sockets.ProtocolType.Tcp);
        socket.Connect(listener.LocalEndpoint);
        using var peer = listener.AcceptSocket();
        var server = new Server();
        typeof(NetBase).GetField("_socket", BindingFlags.Instance | hidden).SetValue(server, socket);
        typeof(NetBase).GetField("_protocol", BindingFlags.Instance | hidden).SetValue(server,
            new FunSro.Core.Network.Protocol.SecurityProtocol());
        Kernel.OfflineMode = false;
        var proxy = Kernel.Proxy = new Proxy();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, server);
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var actor = new Player(0) { UniqueId = 17 };
        actor.State.LifeState = LifeState.Alive;
        using var bag = new Packet(0);
        bag.WriteByte(48);
        bag.WriteByte(0);
        bag.Lock();
        actor.Inventory = new CharacterInventory(bag);
        typeof(Game).GetProperty("Party").SetValue(null, new FunSro.Core.Objects.Party.Party());
        actor.State.RunSpeed = 50;
        actor.SetSource(start);
        typeof(Game).GetProperty("Player").SetValue(null, actor);
        typeof(Game).GetProperty("Ready").SetValue(null, true);
        using var run = new CancellationTokenSource();
        Kernel.Bot = new Bot { Running = true, TokenSource = run };
        var ledger = typeof(WaypointPositions);
        var record = ledger.GetMethod("RecordDestination", BindingFlags.Static | hidden, null,
            new[] { typeof(Player), typeof(Position), typeof(object), typeof(Position?) }, null);
        void Destination(Position at, Position to) => record.Invoke(null, new object[] { actor, to, proxy, at });
        void Stop(Position at)
        {
            WaypointPositions.Record(actor, at, proxy, "B023StopPosition");
            actor.StopMoving(at);
        }
        Destination(rear[1], rear[0]);
        Stop(rear[0]);
        Destination(rear[0], start);
        Stop(start);
        var trail = WaypointPositions.ReadTraversed(actor, proxy, start.Region.Id, Environment.TickCount64);
        if (rear.Any(point => !trail.Any(sample => sample.DistanceTo(point) < .1)))
            throw new InvalidOperationException("Rear trail was not recorded");
        var moveGeneration = (long)ledger.GetMethod("BeginMove", BindingFlags.Static | hidden).Invoke(null,
            new object[] { actor, proxy, server, goal, "Patrol", (ushort)0x7021 });
        Destination(start, goal);
        Stop(start);
        var type = training.GetType("FunSro.Training.Bundle.Movement.LocalObstacleRecovery", true);
        var execute = type.GetMethods(BindingFlags.Instance | hidden).Single(m => m.Name == "TryWalk" && m.GetParameters().Length == 4);
        var recovery = Activator.CreateInstance(type, nonPublic: true);
        var callback = typeof(PacketManager).GetMethod("CallCallback", BindingFlags.Static | hidden);
        var original = WaypointPositions.ReadMove(actor, proxy, server);
        object[] args = { goal, run.Token, false, original };
        var botbase = Activator.CreateInstance(training.GetType("FunSro.Training.Bot.Botbase", true));
        botbase.GetType().GetProperty("Area").SetValue(botbase, new Area("ArabiaFixture", start, 100));
        training.GetType("FunSro.Training.Container", true).GetProperty("Bot").SetValue(null, botbase);
        var bundles = training.GetType("FunSro.Training.Bundle.Bundles", true);
        typeof(SkillManager).GetMethod("Initialize", BindingFlags.Static | hidden).Invoke(null, null);
        bundles.GetMethod("Reload").Invoke(null, null);
        var movement = bundles.GetProperty("Movement").GetValue(null);
        var targets = bundles.GetProperty("Target").GetValue(null);
        var attack = bundles.GetProperty("Attack").GetValue(null);
        var entities = (List<FunSro.Core.Objects.Spawn.SpawnedEntity>)typeof(SpawnManager)
            .GetField("_entities", BindingFlags.Static | hidden).GetValue(null);
        var recordChar = new FunSro.Core.Client.ReferenceObjects.RefObjChar { ID = 1, CodeName = "MOB_CH_FIXTURE" };
        Game.ReferenceManager.CharacterData[1] = recordChar;
        FunSro.Core.Objects.Spawn.SpawnedMonster Mob(uint id, Position at)
        {
            var monster = new FunSro.Core.Objects.Spawn.SpawnedMonster(1) { UniqueId = id };
            monster.SetSource(at);
            monster.State.LifeState = LifeState.Alive;
            entities.Add(monster);
            return monster;
        }
        Position Nearby(Position at)
        {
            foreach (var (dx, dy) in new[] { (2, 0), (-2, 0), (0, 2), (0, -2) })
            {
                var spot = new Position(at.X + dx, at.Y + dy) { ZOffset = at.ZOffset };
                if (!at.HasCollisionBetween(spot, NavMeshRaycastType.Move)) return spot;
            }
            throw new InvalidOperationException("No reachable nearby fixture target");
        }
        var target = Mob(31, failBoth ? goal : Nearby(goal));
        var alternative = failBoth ? Mob(32, Nearby(rear[1])) : target;
        Game.SelectedEntity = target;
        var handle = movement.GetType().GetMethod("HandleTargetObstacle", BindingFlags.Instance | hidden);
        var task = System.Threading.Tasks.Task.Run(() => failBoth
            ? handle.Invoke(movement, new object[] { target })
            : execute.Invoke(recovery, args));
        Position? failedSide = null;
        var last = start;
        double distance = 0;
        int legs = 0;
        try
        {
            while (!task.IsCompleted && legs < 10)
            {
                WaypointPositions.MoveAttempt leg = null;
                if (!SpinWait.SpinUntil(() => task.IsCompleted ||
                    (leg = WaypointPositions.ReadMove(actor, proxy, server))?.Generation > moveGeneration, 3000))
                    throw new InvalidOperationException("Next recovery request did not arrive");
                if (task.IsCompleted) break;
                if (leg.Kind != "ObstacleDetour" || leg.Goal.DistanceTo(last) > 6.05
                    || legs < rear.Length && leg.Goal.DistanceTo(rear[legs]) > .1)
                    throw new InvalidOperationException("Unexpected recovery step");
                var to = leg.Goal;
                Destination(last, to);
                using var reply = new Packet(0xB021);
                reply.WriteUInt(actor.UniqueId);
                reply.WriteBool(true);
                reply.WriteUShort(to.Region.Id);
                reply.WriteShort(to.XOffset);
                reply.WriteShort(to.ZOffset);
                reply.WriteShort(to.YOffset);
                reply.WriteBool(false);
                reply.Lock();
                callback.Invoke(null, new object[] { reply });
                if (!SpinWait.SpinUntil(() => WaypointPositions.ReadMove(actor, proxy, server)?.MoveCallback == true, 800))
                    throw new InvalidOperationException("Real movement callback did not match the fixture reply");
                if (SpinWait.SpinUntil(() => task.IsCompleted ||
                    WaypointPositions.ReadMove(actor, proxy, server)?.Generation != leg.Generation, 80))
                    throw new InvalidOperationException("Advanced on acceptance without a fresh stop");
                if (failBoth && legs >= 2)
                {
                    if (failedSide is Position first && (to.Y - start.Y) * (first.Y - start.Y) >= 0)
                        throw new InvalidOperationException("Alternate side was not opposite");
                    failedSide ??= to;
                    Stop(last);
                    moveGeneration = leg.Generation;
                    legs++;
                    continue;
                }
                Stop(to);
                distance += last.DistanceTo(to);
                Console.WriteLine(FormattableString.Invariant($"SIMULATED_SERVER_LEG {leg.Generation}: {last.X:0.00},{last.Y:0.00} -> {to.X:0.00},{to.Y:0.00}"));
                last = to;
                moveGeneration = leg.Generation;
                legs++;
            }
            if (!task.Wait(2000) || task.Result is not true || !Kernel.Bot.Running)
                throw new InvalidOperationException("Training recovery did not complete");
            if (failBoth)
            {
                var selected = targets.GetType().GetMethod("GetNearestEnemy", BindingFlags.Instance | hidden);
                if (legs != 4 || Game.SelectedEntity != null ||
                    !ReferenceEquals(selected.Invoke(targets, new object[] { false }), alternative))
                    throw new InvalidOperationException($"Expected exactly two failed sides and a reachable replacement; legs={legs}");
                Console.WriteLine("BACKTRACK_ALTERNATE PASS; opposite side sent once; both misses settled; blocked target deferred; reachable replacement selected by production selector");
                return 0;
            }
            if ((bool)args[2] || legs <= 2 || last.DistanceTo(goal) > .75 || actor.InAction
                || PacketManager.HasPendingAction(server) || ItemUseEvidence.HasPending(server))
                throw new InvalidOperationException("Recovery left movement or action state busy");
            attack.GetType().GetField("_lastTick", BindingFlags.Instance | hidden).SetValue(attack, Kernel.TickCount - 1000);
            FunSro.Core.Event.EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>((message, level) => Console.WriteLine($"TRAINING {level}: {message}")));
            var bootstrap = Activator.CreateInstance(training.GetType("FunSro.Training.Bootstrap", true));
            bootstrap.GetType().GetMethod("Tick").Invoke(bootstrap, null);
            if (!Kernel.Bot.Running || !ReferenceEquals(Game.SelectedEntity, target) || !PacketManager.HasPendingAction(server))
                throw new InvalidOperationException($"Next Training tick did not admit a new attack: running={Kernel.Bot.Running}, selected={Game.SelectedEntity?.UniqueId}, canAttack={actor.CanAttack}");
            Console.WriteLine("BACKTRACK_NEXT_TICK PASS; production Training tick retained its target and admitted a new attack after recovery");
            return 0;
        }
        finally { run.Cancel(); }
    }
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
