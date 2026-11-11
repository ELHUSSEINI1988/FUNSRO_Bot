using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace InstanceProbe;

internal static class ContinuousObstacleProbe
{
    public static int Integration(string build)
    {
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var stopPolicy = assembly.GetType("FunSro.Training.Bundle.Movement.MovementBundle", true)
            .GetMethod("MustStopAfterDetour", BindingFlags.Static | BindingFlags.NonPublic);
        bool Stop(bool? result, bool unresolved, bool mandatory)
            => (bool)stopPolicy.Invoke(null, new object[] { result, unresolved, mandatory });
        var cases = new[]
        {
            (!Stop(false, false, false), "Optional blocked centre with no unresolved move does not stop Training"),
            (Stop(false, true, false), "Unknown optional recovery movement still stops Training"),
            (Stop(false, false, true), "An exhausted mandatory detour still stops Training"),
            (!Stop(null, false, false) && !Stop(true, false, false), "No attempt and confirmed success do not trigger a stop")
        };
        foreach (var (passed, label) in cases)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        Console.WriteLine($"OBSTACLE_INTEGRATION {cases.Length}/{cases.Length}; no live input");
        return 0;
    }

    public static int Run(string build)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        var dll = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var movement = dll.GetType("FunSro.Training.Bundle.Movement.MovementBundle", true);
        var observe = movement.GetMethod("ObserveOptional", hidden);
        var recent = movement.GetMethod("RejectRecentGoal", hidden);
        var session = new object();
        var origin = new Position(-8387, -2539) { ZOffset = -444.39905f };
        var tree = new Position(-8369, -2539) { ZOffset = -436.3714f };
        var safe = new Position(-8384, -2536) { ZOffset = -433.28516f };
        var start = new WaypointPositions.Sample(10, 900, origin, session) { Origin = "CharacterSpawnSource" };
        var move = new WaypointPositions.MoveAttempt(1, 1000, session, new object(), "Patrol",
            0, origin, tree, start, 10, true, 0x7021);
        var ack = new WaypointPositions.Sample(12, 1100, tree, session) { Origin = "B021DestinationAccepted" };
        var stop = new WaypointPositions.Sample(13, 1300, origin, session) { Origin = "B023StopPosition" };
        string Status(WaypointPositions.Sample destination, WaypointPositions.Sample position,
            bool correcting = false, bool moving = false)
            => (string)observe.Invoke(null, new object[] { move, destination, position, 1500L, moving, correcting });
        int passed = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            passed++;
        }

        Check(Status(ack, null) == "ProgressUnconfirmed", "B021 alone does not authorize another optional move or prove arrival");
        Check(Status(null, stop) == "AcceptanceUnconfirmed", "Unmatched movement remains fenced");
        Check(Status(ack, stop) == "StoppedOffGoal", "A matched native stop off the goal is a settled miss");
        Check(Status(ack, stop with { Position = tree }) == "ArrivalObserved", "Newer matching B023 proves arrival");
        var correction = start with { Origin = "B021Source", Sequence = 11, Tick = 1100,
            Position = new Position(origin.X, origin.Y + 5) };
        Check(Status(ack, correction) == "CorrectionPending" && Status(ack, null, correcting: true) == "CorrectionPending",
            "Correction remains fenced until new stopped evidence");
        Check(Status(ack, stop, correcting: true, moving: true) == "CorrectionPending",
            "A still-moving correction does not authorize replanning");
        Check((bool)recent.Invoke(null, new object[] { tree, tree, 2000L, 1500L })
            && !(bool)recent.Invoke(null, new object[] { safe, tree, 2000L, 1500L }),
            "Patrol failure suppresses the same goal without suppressing a distinct candidate");
        var approach = typeof(PacketManager).GetMethod("HasConfirmedApproach", hidden);
        Check((bool)approach.Invoke(null, new object[] { start, stop with { Position = safe }, tree, 1500L })
            && !(bool)approach.Invoke(null, new object[] { start, stop, tree, 1500L }),
            "Watchdog credit requires actual server displacement towards the tracked goal");
        Check(!(bool)approach.Invoke(null, new object[] { start, stop with { Session = new object(), Position = safe }, tree, 1500L }),
            "Another session cannot supply watchdog progress");

        Kernel.EnableCollisionDetection = true;
        var player = new Player(0) { UniqueId = 1 };
        player.SetSource(origin);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        Kernel.Bot = new Bot { Running = true, TokenSource = new CancellationTokenSource() };
        var botbase = Activator.CreateInstance(dll.GetType("FunSro.Training.Bot.Botbase", true));
        botbase.GetType().GetProperty("Area").SetValue(botbase, new Area("ArabiaFixture", origin, 100));
        dll.GetType("FunSro.Training.Container", true).GetProperty("Bot").SetValue(null, botbase);
        var id = Game.ReferenceManager.CharacterData.Values.First(r => r.CodeName.StartsWith("MOB_CH_", StringComparison.Ordinal)).ID;
        var blocked = new SpawnedMonster(id) { UniqueId = 2 };
        var alternative = new SpawnedMonster(id) { UniqueId = 3 };
        blocked.SetSource(tree);
        alternative.SetSource(safe);
        blocked.State.LifeState = alternative.State.LifeState = LifeState.Alive;
        var entities = (List<SpawnedEntity>)typeof(SpawnManager).GetField("_entities", hidden).GetValue(null);
        entities.Add(blocked);
        entities.Add(alternative);
        var targetType = dll.GetType("FunSro.Training.Bundle.Target.TargetBundle", true);
        var targets = Activator.CreateInstance(targetType);
        targetType.GetMethod("Refresh").Invoke(targets, null);
        var select = targetType.GetMethod("GetNearestEnemy", instance);
        Game.SelectedEntity = blocked;
        targetType.GetMethod("SkipStalledTarget", instance).Invoke(targets, new object[] { 2u, "FixtureNoSafeDetour", blocked });
        Check(Game.SelectedEntity == null && Kernel.Bot.Running
            && ReferenceEquals(select.Invoke(targets, new object[] { false }), alternative),
            "Deferring the obstructed target returns the real selector to a reachable monster without Stop");
        entities.Remove(alternative);
        Check(select.Invoke(targets, new object[] { false }) == null && Kernel.Bot.Running,
            "No reachable target leaves Training running");
        var keep = targetType.GetMethod("KeepDeferred", hidden);
        Check(!(bool)keep.Invoke(null, new object[] { 100, true, true, 4d })
            && !(bool)keep.Invoke(null, new object[] { 10000, true, true, 0d }),
            "An optional target can be reconsidered after a position change or expiry");
        var loop = dll.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        var cancel = loop.GetMethod("CanCancelDistanceReturn", hidden);
        Check(!(bool)cancel.Invoke(null, new object[] { "OutsideTrainingRadius", true, true, 8d, 100 }),
            "Optional handling cannot waive independent Return");
        Kernel.Bot.TokenSource.Cancel();
        var recovery = Activator.CreateInstance(dll.GetType("FunSro.Training.Bundle.Movement.LocalObstacleRecovery", true));
        var walk = recovery.GetType().GetMethods(instance).Single(m => m.Name == "TryWalk" && m.GetParameters().Length == 3);
        object[] args = { tree, Kernel.Bot.TokenSource.Token, null };
        Check(walk.Invoke(recovery, args) == null && args[2] is false, "Stop does not admit a recovery move");
        Console.WriteLine($"CONTINUOUS_OBSTACLE {passed}/{passed}; Offline; no packets sent");
        return 0;
    }
}
