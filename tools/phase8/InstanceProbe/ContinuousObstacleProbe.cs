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
    public static int PatrolTransportLock()
    {
        var protocol = new FunSro.Core.Network.Protocol.SecurityProtocol();
        typeof(FunSro.Core.Network.Protocol.SecurityProtocol)
            .GetField("m_accepted_handshake", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(protocol, true);
        using var first = new Packet(0x7021);
        using var second = new Packet(0x704C);
        protocol.Send(first);
        using var frames = protocol.TransferOutgoing().GetEnumerator();
        int count = 0;
        void Check(bool passed, string label)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            count++;
        }
        Check(frames.MoveNext(), "Worker dequeues the first frame");
        var initial = frames.Current;
        var concurrent = System.Threading.Tasks.Task.Run(() =>
        {
            protocol.TransferIncoming();
            protocol.Send(second);
        });
        Check(concurrent.Wait(1000), "Receive and enqueue can acquire the protocol lock while the writer holds a frame");
        Check(frames.MoveNext() && initial[2] == 0x21 && initial[3] == 0x70
            && frames.Current[2] == 0x4C && frames.Current[3] == 0x70 && !frames.MoveNext(),
            "Movement and item frames retain their FIFO order");
        Console.WriteLine($"PATROL_TRANSPORT_LOCK {count}/{count}");
        return 0;
    }

    public static int PatrolReconnect()
    {
        int count = 0;
        void Check(bool passed, string label)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            count++;
        }
        var policy = new LoginRecoveryPolicy();
        var options = new LoginRecoveryOptions(true, 60, 10, 2, true) { KeepReconnecting = true };
        long generation = policy.Begin(options, 0);
        policy.Advance(generation, LoginStage.Ready, 1);
        Check(policy.TryBeginPatrolRecovery(generation, 2), "Ready owned-restart policy can schedule recovery");
        policy.CheckTimeout(3, ready: true);
        Check(policy.Stage == LoginStage.Retrying && !policy.TryClaimRecovery(20000, true, out _),
            "Recovery is retained during disconnect and cannot restart a ready client");
        Check(policy.TryClaimRecovery(20000, false, out var claim) && policy.RestartAfterRecovery(claim, 20000)
            && policy.Generation != generation, "Recovery allocates a new login generation");
        policy.Fail(policy.Generation, LoginFailure.NetworkFailure, 30000);
        Check(policy.TryClaimRecovery(50000, false, out claim) && policy.RestartAfterRecovery(claim, 50000),
            "The configured retry budget permits its second attempt");
        policy.Fail(policy.Generation, LoginFailure.NetworkFailure, 60000);
        Check(policy.Stage == LoginStage.ManualInterventionRequired,
            "Patrol recovery remains bounded even with KeepReconnecting enabled");
        generation = policy.Begin(options with { Enabled = false }, 0);
        policy.Advance(generation, LoginStage.Ready, 1);
        Check(!policy.TryBeginPatrolRecovery(generation, 2), "Disabled reconnect cannot schedule Patrol recovery");
        generation = policy.Begin(options, 0);
        policy.Advance(generation, LoginStage.Ready, 1);
        Check(policy.TryBeginPatrolRecovery(generation, 2), "Movement recovery can be pending before the manual Stop");

        var proxy = Kernel.Proxy = new Proxy();
        var server = new Server();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, server);
        using var run = new CancellationTokenSource();
        var bot = Kernel.Bot = new Bot { Running = true, TokenSource = run };
          var activeGeneration = policy.Begin(options, 0);
          policy.Advance(activeGeneration, LoginStage.Ready, 1);
          long policyTick = 2;
        int requests = 0;
          bool Recover(Server _)
          {
              requests++;
              return policy.TryBeginPatrolRecovery(activeGeneration, policyTick);
          }
        Bot.PatrolRecoveryRequested += Recover;
        try
        {
            Check(bot.TryRecoverPatrol(run, server) && !bot.TryRecoverPatrol(run, server) && requests == 1,
                  "The same connection cannot recover twice");
              var replacement = new Server();
              Check(policy.TryClaimRecovery(20000, false, out claim) && policy.RestartAfterRecovery(claim, 20000),
                  "First owned recovery transitions to a new login generation");
              activeGeneration = policy.Generation;
              Check(policy.Advance(activeGeneration, LoginStage.Ready, 30000), "Replacement login reaches Ready");
              policyTick = 95000;
              typeof(Proxy).GetProperty("Server").SetValue(proxy, replacement);
              using var replacementRun = new CancellationTokenSource();
              bot.TokenSource = replacementRun;
              Check(!bot.TryRecoverPatrol(run, replacement) && !bot.TryRecoverPatrol(replacementRun, replacement),
                  "Replacement must use the current run and observe the recovery cooldown");
              typeof(Bot).GetField("_lastPatrolRecoveryTick", BindingFlags.Instance | BindingFlags.NonPublic)
                  .SetValue(bot, Environment.TickCount64 - 61_000);
              Check(bot.TryRecoverPatrol(replacementRun, replacement) && requests == 2,
                  "A current replacement connection can use the second recovery");
              var third = new Server();
              typeof(Proxy).GetProperty("Server").SetValue(proxy, third);
              Check(!bot.TryRecoverPatrol(replacementRun, third) && requests == 2,
                  "Further connections cannot renew the autonomous budget");
            FunSro.Core.Event.EventManager.SubscribeEvent("OnManualTrainingStop", () =>
            {
                policy.Stop();
                Bot.SetPatrolRecoveryPending(false);
            });
            Bot.SetPatrolRecoveryPending(true);
            bot.Running = false; // The previous Training run has already stopped after disconnect.
              bot.ApplyTrainingButton(true, replacementRun, bot.StopRevision);
            Check(policy.Stage == LoginStage.Stopped && !Bot.PatrolRecoveryPending
                && !policy.TryClaimRecovery(50000, false, out _)
                  && !bot.TryRecoverPatrol(replacementRun, third) && requests == 2,
                "The original Stop command cancels recovery even after Training stopped");
        }
        finally { Bot.PatrolRecoveryRequested -= Recover; }
        Console.WriteLine($"PATROL_RECONNECT {count}/{count}; no live input");
        return 0;
    }

    public static int MovementAdmission()
    {
        const BindingFlags hidden = BindingFlags.NonPublic;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        socket.Connect(listener.LocalEndpoint);
        using var peer = listener.AcceptSocket();
        var connection = new Server();
        typeof(NetBase).GetField("_socket", BindingFlags.Instance | hidden).SetValue(connection, socket);
        typeof(NetBase).GetField("_protocol", BindingFlags.Instance | hidden).SetValue(connection,
            new FunSro.Core.Network.Protocol.SecurityProtocol());
        var proxy = Kernel.Proxy = new Proxy();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, connection);
        Kernel.OfflineMode = false;
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0) { UniqueId = 17 };
        typeof(Game).GetProperty("Player").SetValue(null, player);
        typeof(Game).GetProperty("Ready").SetValue(null, true);

        var sendMove = typeof(PacketManager).GetMethod("TrySendTrainingMovement", BindingFlags.Static | hidden);
        var remove = typeof(PacketManager).GetMethod("RemoveTrainingMovementCallback", BindingFlags.Static | hidden);
        var responseOwner = typeof(AwaitCallback).GetProperty("TrainingMovementOwner", BindingFlags.Instance | hidden);
        var prepared = 0;
        AwaitCallback NewMoveCallback()
        {
            var cb = new AwaitCallback(_ => AwaitCallbackResult.Success, 0xB021);
            responseOwner.SetValue(cb, connection);
            return cb;
        }
        bool Move(AwaitCallback cb, CancellationToken cancellation = default)
            => (bool)sendMove.Invoke(null, new object[] { new Packet(0x7021), proxy, connection, player,
                cancellation, cb, (System.Action)(() => Interlocked.Increment(ref prepared)) });
        bool Item()
        {
            var packet = new Packet(0x704C);
            packet.WriteByte(37);
            return PacketManager.SendObservedItemUse(packet, proxy, connection,
                new AwaitCallback(_ => AwaitCallbackResult.ConditionFailed, 0xB04C), player);
        }
        void ItemAck()
        {
            using var packet = new Packet(0xB04C);
            packet.WriteByte(1);
            packet.WriteByte(37);
            packet.WriteUShort(0);
            packet.Lock();
            ItemUseEvidence.Response(connection, packet);
        }
        int count = 0;
        void Check(bool passed, string label)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            count++;
        }

        Check(Item() && !Move(NewMoveCallback()) && prepared == 0,
            "An item admitted before final Patrol dispatch prevents registration and sending");
        ItemAck();
        var movement = NewMoveCallback();
        Check(Move(movement) && prepared == 1 && !Item(),
            "A movement registered before sending excludes overlapping automated items");
        using (var skill = new Packet(0x7074))
            Check(!PacketManager.TrySendSkillAction(skill, 0, 20, 100),
                "Attack or Buff admission cannot enter during the movement receipt window");
        movement.AwaitResponse(1);
        remove.Invoke(null, new object[] { movement });
        Check(movement.HasTimedOut && !movement.IsCompleted && Item(),
            "Timeout is not success and releases the callback admission fence");
        ItemAck();
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            Check(!Move(NewMoveCallback(), cancelled.Token) && prepared == 1,
                "Stop cancellation before admission does not register a movement");
        }
        using (var stopped = new CancellationTokenSource())
        {
            var pending = NewMoveCallback();
            Check(Move(pending) && !Move(NewMoveCallback()), "A second movement cannot enter while the first awaits a reply");
            var waiting = pending.AwaitResponseAsync(5000, stopped.Token);
            stopped.Cancel();
            waiting.GetAwaiter().GetResult();
            remove.Invoke(null, new object[] { pending });
            Check(pending.IsClosed && !pending.IsCompleted && !pending.HasTimedOut && Item(),
                "Stop cancels a live callback wait without success or a retained admission lock");
            ItemAck();
        }
        using var start = new ManualResetEventSlim();
        var concurrent = NewMoveCallback();
        var moveTask = System.Threading.Tasks.Task.Run(() => { start.Wait(); return Move(concurrent); });
        var itemTask = System.Threading.Tasks.Task.Run(() => { start.Wait(); return Item(); });
        start.Set();
        Check(System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { moveTask, itemTask }, 2000)
            && moveTask.Result != itemTask.Result, "Concurrent admissions finish and exactly one operation enters");
        Console.WriteLine($"MOVEMENT_ADMISSION {count}/{count}; loopback transport with no packet worker");
        return 0;
    }

    public static int PatrolCorrection(string build)
    {
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var bundle = assembly.GetType("FunSro.Training.Bundle.Movement.MovementBundle", true);
        var observe = bundle.GetMethod("ObserveOptional", hidden);
        var rebase = bundle.GetMethod("RebaseAcknowledgedStart", hidden);
        var nativeClearance = bundle.GetMethod("HasPatrolRebaseClearance", hidden)
            .CreateDelegate<Func<Position, Position, bool>>();
        var release = bundle.GetMethod("CanReleaseInterruptedPatrol", hidden);
        var session = new object();
        var origin = new Position(-8368.1f, -2596.1f);
        var goal = new Position(-8413.8f, -2588.3f);
        var corrected = new Position(-8362.6f, -2597.4f) { ZOffset = -406.2f };
        var move = new WaypointPositions.MoveAttempt(1, 1000, session, new object(), "Patrol", 0, origin, goal,
            null, 5, true, 0x7021);
        var source = new WaypointPositions.Sample(6, 1100, corrected, session) { Origin = "B021Source" };
        var ack = new WaypointPositions.Sample(7, 1100, goal, session)
            { Origin = "B021DestinationAccepted", CommandSource = source };
        var later = source with { Sequence = 8, Tick = 1200, Origin = "3028Source",
            Position = new Position(-8370, -2588) };
        var stopped = source with { Sequence = 9, Tick = 1300, Origin = "B023StopPosition" };
        var settle = bundle.GetMethod("CanSettleNativePatrol", hidden);
        bool Settles(WaypointPositions.Sample sample, long now, bool blocked = false)
            => (bool)settle.Invoke(null, new object[] { move, ack, sample, goal, corrected, now, 100f, false, blocked });
        if (!Settles(source, 12000) || Settles(source, 1500) || Settles(source, 12000, true)
            || Settles(source with { Session = new object() }, 12000)
            || !Settles(later with { Position = goal }, 1500))
            throw new InvalidOperationException("Native Patrol settlement ignored time, connection, pending action or position evidence");
        Console.WriteLine("PASS matched Patrol can settle locally without B023; early, pending and retired-session evidence refused");
        string Observe(WaypointPositions.MoveAttempt candidate, WaypointPositions.Sample sample)
            => (string)observe.Invoke(null, new object[] { candidate, ack, sample, 1500L, false, false });
        Position? Rebase(WaypointPositions.Sample receipt, Func<Position, Position, bool> clear)
            => (Position?)rebase.Invoke(null, new object[] { move, receipt, 1500L, clear });
        bool Release(WaypointPositions.Sample sample, WaypointPositions.Sample destination = null,
            bool moving = false, long now = 1500)
            => (bool)release.Invoke(null, new object[] { move, sample, destination ?? ack, ack.Sequence, now, moving, null });

        var rebased = Rebase(ack, (from, to) => from.DistanceTo(corrected) < .01 && to.DistanceTo(goal) < .01);
        var originalCollision = Kernel.EnableCollisionDetection;
        Kernel.EnableCollisionDetection = false;
        var disabledCollisionStillRequiresEvidence = Rebase(ack, nativeClearance) is Position
            && Rebase(ack with { CommandSource = source with { Sequence = 5 } }, nativeClearance) == null
            && Rebase(ack with { CommandSource = source with { Session = new object() } }, nativeClearance) == null;
        Kernel.EnableCollisionDetection = originalCollision;
        Kernel.OfflineMode = true;
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0) { UniqueId = 17 };
        player.SetSource(corrected);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        var proxy = Kernel.Proxy = new Proxy();
        using var oldRun = new CancellationTokenSource();
        using var newRun = new CancellationTokenSource();
        oldRun.Cancel();
        Kernel.Bot = new Bot { Running = true, TokenSource = newRun };
        var record = typeof(WaypointPositions).GetMethod("RecordDestination", hidden, null,
            new[] { typeof(Player), typeof(Position), typeof(object), typeof(Position?) }, null);
        record.Invoke(null, new object[] { player, goal, proxy, corrected });
        var recorded = WaypointPositions.ReadDestination(player, proxy);
        var observer = Activator.CreateInstance(bundle, nonPublic: true);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(string name, object value) => bundle.GetField(name, fields).SetValue(observer, value);
        Set("_optionalMove", move with { Session = proxy, Connection = null, Baseline = 0 });
        Set("_optionalPlayer", player);
        Set("_optionalRun", oldRun);
        Set("_acceptedSequence", recorded.Sequence);
        Set("_correctionSince", Environment.TickCount64 - 10000);
        var hold = bundle.GetMethod("HoldUnsettledMovement", fields);
        WaypointPositions.Record(player, corrected, proxy, "CharacterSpawnSource");
        var cleanObserver = Activator.CreateInstance(bundle, nonPublic: true);
        var cleanStart = !(bool)hold.Invoke(cleanObserver, null)
            && WaypointPositions.ReadDestination(player, proxy) == null;
        var freshWait = (bool)hold.Invoke(observer, null) && Kernel.Bot.Running
            && (long)bundle.GetField("_correctionSince", fields).GetValue(observer) > Environment.TickCount64 - 5000;
        WaypointPositions.Record(player, corrected, proxy, "B023StopPosition");
        var retired = !(bool)hold.Invoke(observer, null) && bundle.GetField("_optionalMove", fields).GetValue(observer) == null;
        typeof(WaypointPositions).GetMethod("BeginMove", hidden).Invoke(null,
            new object[] { player, proxy, null, goal, "Patrol", (ushort)0x7021 });
        Set("_optionalMove", WaypointPositions.ReadMove(player, proxy, null));
        Set("_acceptedSequence", 0L);
        Set("_correctionSince", 0L);
        Set("_awaitingRestartStop", false);
        var unconfirmedHeld = (bool)hold.Invoke(observer, null);
        WaypointPositions.Record(player, corrected, proxy, "B023StopPosition");
        var stopAloneHeld = (bool)hold.Invoke(observer, null);
        using var retryRun = new CancellationTokenSource();
        Kernel.Bot.TokenSource = retryRun;
        var restartStillHeld = (bool)hold.Invoke(observer, null);
        WaypointPositions.RecordDestination(player, goal, proxy);
        var lateAckAloneHeld = (bool)hold.Invoke(observer, null);
        WaypointPositions.Record(player, corrected, proxy, "B023StopPosition");
        var unconfirmedRetired = !(bool)hold.Invoke(observer, null)
            && bundle.GetField("_optionalMove", fields).GetValue(observer) == null;
        typeof(WaypointPositions).GetMethod("BeginMove", hidden).Invoke(null,
            new object[] { player, proxy, null, goal, "Patrol", (ushort)0x7021 });
        Set("_optionalMove", WaypointPositions.ReadMove(player, proxy, null));
        Set("_acceptedSequence", 0L);
        Set("_correctionSince", Environment.TickCount64 - 61000);
        var expiredParksSafely = (bool)hold.Invoke(observer, null) && Kernel.Bot.Running
            && bundle.GetField("_parkedPatrol", fields).GetValue(observer) != null
            && !retryRun.IsCancellationRequested && bundle.GetField("_optionalMove", fields).GetValue(observer) != null;
        var parkedStillFenced = (bool)hold.Invoke(observer, null);
        WaypointPositions.RecordDestination(player, goal, proxy);
        WaypointPositions.Record(player, goal, proxy, "B023StopPosition");
        var parkedResumesOnEvidence = !(bool)hold.Invoke(observer, null) && Kernel.Bot.Running
            && bundle.GetField("_optionalMove", fields).GetValue(observer) == null;
        var replacement = new Player(0) { UniqueId = player.UniqueId };
        replacement.SetSource(corrected);
        typeof(Game).GetProperty("Player").SetValue(null, replacement);
        var newProxy = Kernel.Proxy = new Proxy();
        WaypointPositions.Record(replacement, corrected, newProxy, "CharacterSpawnSource");
        WaypointPositions.RecordDestination(player, goal, proxy);
        using var reconnectedRun = new CancellationTokenSource();
        Kernel.Bot = new Bot { Running = true, TokenSource = reconnectedRun };
        var reconnectStarts = !(bool)hold.Invoke(observer, null)
            && bundle.GetField("_optionalMove", fields).GetValue(observer) == null
            && WaypointPositions.ReadDestination(replacement, newProxy) == null
            && WaypointPositions.Read(replacement, newProxy)?.Origin == "CharacterSpawnSource";
        typeof(WaypointPositions).GetMethod("BeginMove", hidden).Invoke(null,
            new object[] { replacement, newProxy, null, goal, "ObstacleDetour", (ushort)0x7021 });
        var detourMove = WaypointPositions.ReadMove(replacement, newProxy, null);
        var recovery = bundle.GetProperty("ObstacleRecovery", fields | BindingFlags.Public).GetValue(observer);
        var interruptedField = recovery.GetType().GetField("_interruptedLeg", fields);
        var interruptedLeg = Activator.CreateInstance(interruptedField.FieldType, detourMove, replacement, oldRun);
        interruptedField.SetValue(recovery, interruptedLeg);
        var detourHeld = (bool)hold.Invoke(observer, null)
            && Equals(bundle.GetField("_optionalMove", fields).GetValue(observer), detourMove);
        WaypointPositions.Record(replacement, corrected, newProxy, "B023StopPosition");
        var detourStopAloneHeld = (bool)hold.Invoke(observer, null);
        WaypointPositions.RecordDestination(replacement, goal, newProxy);
        WaypointPositions.Record(replacement, corrected, newProxy, "B023StopPosition");
        var detourRetired = !(bool)hold.Invoke(observer, null);
        var boundaryProxy = Kernel.Proxy = new Proxy();
        Player BoundaryPlayer(Position at)
        {
            var value = new Player(0) { UniqueId = 21 };
            typeof(Game).GetProperty("Player").SetValue(null, value);
            WaypointPositions.Record(value, at, boundaryProxy, "3028Source");
            return value;
        }
        void BeginAt(Player player, Position target)
            => typeof(WaypointPositions).GetMethod("BeginMove", hidden).Invoke(null,
                new object[] { player, boundaryProxy, null, target, "Patrol", (ushort)0x7021 });
        var regionA = new Position(new Region(20815), 100, 100, 0);
        var regionB = new Position(new Region(20559), -40, 60, 0);
        var regionC = new Position(new Region(20382), 10, -10, 0);
        var keepPlayer = BoundaryPlayer(regionA);
        BeginAt(keepPlayer, regionB);
        WaypointPositions.RecordDestination(keepPlayer, regionB, boundaryProxy);
        WaypointPositions.Record(keepPlayer, regionB, boundaryProxy, "3028Source");
        var keptAcrossGoalBoundary = WaypointPositions.ReadDestination(keepPlayer, boundaryProxy)?.Position.Region.Id
            == regionB.Region.Id;
        var foreignPlayer = BoundaryPlayer(regionA);
        BeginAt(foreignPlayer, regionB);
        WaypointPositions.RecordDestination(foreignPlayer, regionB, boundaryProxy);
        WaypointPositions.Record(foreignPlayer, regionC, boundaryProxy, "3028Source");
        var clearedOnForeignBoundary = WaypointPositions.ReadDestination(foreignPlayer, boundaryProxy) == null;
        var stalePlayer = BoundaryPlayer(regionA);
        BeginAt(stalePlayer, regionB);
        WaypointPositions.RecordDestination(stalePlayer, regionC, boundaryProxy);
        WaypointPositions.Record(stalePlayer, regionB, boundaryProxy, "3028Source");
        var clearedOnStaleDestination = WaypointPositions.ReadDestination(stalePlayer, boundaryProxy) == null;
        var spawnPlayer = BoundaryPlayer(regionA);
        BeginAt(spawnPlayer, regionB);
        WaypointPositions.RecordDestination(spawnPlayer, regionB, boundaryProxy);
        WaypointPositions.Record(spawnPlayer, regionB, boundaryProxy, "CharacterSpawnSource");
        var spawnClearsBoundary = WaypointPositions.ReadDestination(spawnPlayer, boundaryProxy) == null;
        var cases = new[]
        {
            (disabledCollisionStillRequiresEvidence, "Collision disabled still requires paired current-session evidence"),
            (Observe(move, source) == "CorrectionPending", "Incident reproduces the old estimated-start corridor failure"),
            (rebased is Position position && position.DistanceTo(corrected) < .01
                && Observe(move with { EngineStart = position }, source) == "ProgressUnconfirmed",
                "Paired B021 source rebases a clear segment without proving arrival"),
            (Rebase(ack, (_, _) => false) == null, "Missing native clearance cannot rebase a corrected segment"),
            (Rebase(ack with { CommandSource = source with { Sequence = 5 } }, (_, _) => true) == null,
                "A source from before the command cannot rebase it"),
            (Rebase(ack with { CommandSource = source with { Session = new object() } }, (_, _) => true) == null,
                "A foreign source cannot rebase the segment"),
            (Observe(move with { EngineStart = corrected }, later) == "CorrectionPending",
                "Subsequent off-corridor correction remains fenced"),
            (!Release(source) && !Release(null), "Restart does not release on B021 or missing evidence"),
            (!Release(stopped with { Sequence = 7 }) && !Release(stopped, now: 4301),
                "Restart rejects pre-acceptance and stale stopped positions"),
            (!Release(stopped, ack with { Sequence = 10 }) && !Release(stopped, moving: true),
                "Newer movement or active motion prevents restart release"),
            (!Release(stopped with { Session = new object() }), "Restart rejects a different session"),
            (Release(stopped), "Fresh stopped server position can retire the old optional patrol"),
            (recorded.CommandSource == source with { Sequence = 1, Tick = recorded.Tick, Session = proxy }
                && recorded.Sequence == 2, "Ledger keeps the source paired with the command receipt"),
            (freshWait && retired, "Real restart guard ignores the expired run timer, fences input, then retires the old patrol on a newer stop"),
            (unconfirmedHeld && stopAloneHeld && restartStillHeld && lateAckAloneHeld && unconfirmedRetired,
                "Without B021 the optional move stays fenced across Start until late matching acceptance and a newer server stop"),
            (cleanStart, "Clean Start uses spawn and discards prior receipts without an outstanding move"),
            (expiredParksSafely && parkedStillFenced && parkedResumesOnEvidence,
                "Timed-out Patrol keeps the run and fence, then resumes on matching acceptance and stop"),
            (reconnectStarts, "Replacement session starts from spawn and cannot read an old player's late receipt"),
            (detourHeld && detourStopAloneHeld && detourRetired, "An interrupted detour is fenced across Start until matching acceptance and a newer stop"),
            (keptAcrossGoalBoundary, "Crossing into the region a live Patrol already targets keeps the accepted destination"),
            (clearedOnForeignBoundary, "Crossing into an untargeted region still clears the destination"),
            (clearedOnStaleDestination, "A destination recorded in another region cannot survive the crossing"),
            (spawnClearsBoundary, "Spawn discards a destination even when it matched the move goal")
        };
        foreach (var (passed, label) in cases)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        Console.WriteLine($"PATROL_CORRECTION {cases.Length}/{cases.Length}; no live input");
        return 0;
    }

    public static int PatrolLateStop(string build)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var type = assembly.GetType("FunSro.Training.Bundle.Movement.MovementBundle", true);
        var observer = Activator.CreateInstance(type, nonPublic: true);
        var observe = type.GetMethod("ObserveOptional", hidden);
        var retire = type.GetMethod("CanRetireObservedPatrol", hidden);
        var hold = type.GetMethod("HoldUnsettledMovement", instance);
        var ledger = typeof(WaypointPositions);
        var proxy = Kernel.Proxy = new Proxy();
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0) { UniqueId = 17 };
        typeof(Game).GetProperty("Player").SetValue(null, player);
        using var run = new CancellationTokenSource();
        Kernel.Bot = new Bot { Running = true, TokenSource = run };
        var start = new Position(-8290.4f, -2534.2f) { ZOffset = -411 };
        var goal = new Position(-8285.3f, -2613.3f);
        var stoppedAt = new Position(-8289.7f, -2544.9f) { ZOffset = -432.9f };
        player.SetSource(start);
        WaypointPositions.Record(player, start, proxy, "CharacterSpawnSource");
        ledger.GetMethod("BeginMove", hidden).Invoke(null,
            new object[] { player, proxy, null, goal, "Patrol", (ushort)0x7021 });
        var move = WaypointPositions.ReadMove(player, proxy, null);
        WaypointPositions.RecordDestination(player, goal, proxy);
        player.StopMoving(stoppedAt);
        WaypointPositions.Record(player, stoppedAt, proxy, "B023StopPosition");
        var now = Environment.TickCount64;
        var ack = WaypointPositions.ReadDestination(player, proxy) with { Tick = now - 12000 };
        var stop = WaypointPositions.Read(player, proxy) with { Tick = now - 5000 };
        var states = ledger.GetField("States", hidden).GetValue(null);
        object[] stateLookup = { player, null };
        states.GetType().GetMethod("TryGetValue").Invoke(states, stateLookup);
        var state = stateLookup[1];
        state.GetType().GetField("Destination").SetValue(state, ack);
        state.GetType().GetField("Last").SetValue(state, stop);
        void Set(string key, object value) => type.GetField(key, instance).SetValue(observer, value);
        Set("_optionalMove", move);
        Set("_optionalPlayer", player);
        Set("_optionalRun", run);
        bool Retire(WaypointPositions.Sample accepted, WaypointPositions.Sample sample, Position source,
            bool moving = false, bool correcting = false, WaypointPositions.MoveAttempt request = null)
            => (bool)retire.Invoke(null, new object[] { request ?? move, accepted, sample, source, now, moving, correcting });
        int count = 0;
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
            count++;
        }
        Check((string)observe.Invoke(null, new object[] { move, ack, stop, now, false, false }) == "ProgressUnconfirmed",
            "The late B023 reproduces ProgressUnconfirmed under the original freshness rule");
        Check(!WaypointPositions.CanRecover(stop, proxy, now, true, true, ack),
            "The historical stop remains ineligible as a recovery start");
        Check(!Retire(null, stop, stoppedAt) && !Retire(ack, null, stoppedAt)
            && !Retire(ack, stop with { Sequence = ack.Sequence }, stoppedAt)
            && !Retire(ack, stop with { Session = new object() }, stoppedAt)
            && !Retire(ack, stop with { Tick = ack.Tick - 1 }, stoppedAt),
            "No acceptance, missing stop, older packet and foreign session cannot retire Patrol");
        Check(!Retire(ack, stop, start) && !Retire(ack, stop, stoppedAt, moving: true)
            && !Retire(ack, stop, stoppedAt, correcting: true)
            && !Retire(ack, stop, stoppedAt, request: move with { Kind = "ObstacleDetour" }),
            "Changed source, active movement, correction and detour retain their guards");
        Check(!(bool)hold.Invoke(observer, null) && type.GetField("_optionalMove", instance).GetValue(observer) == null
            && ReferenceEquals(move, WaypointPositions.ReadMove(player, proxy, null))
            && Kernel.Bot.Running && !run.IsCancellationRequested,
            "Production gate retires the settled Patrol without a detour command and allows the next Training tick");
        var failed = (List<(Position Goal, long Until)>)type.GetField("_failedGoals", instance).GetValue(observer);
        Check(failed.Count == 1 && failed[0].Goal.DistanceTo(goal) < .01 && failed[0].Until > now,
            "The failed Patrol destination is suppressed temporarily");
        Set("_optionalMove", move);
        Set("_awaitingRestartStop", true);
        Set("_correctionSince", Environment.TickCount64);
        Check((bool)hold.Invoke(observer, null) && type.GetField("_optionalMove", instance).GetValue(observer) != null,
            "Restart still requires fresh stopped evidence");
        using var pendingRun = new CancellationTokenSource();
        Kernel.Bot = new Bot { Running = true, TokenSource = pendingRun };
        var pending = move with { Tick = Environment.TickCount64 - 15000 };
        var departure = stop with { Origin = "B021Source", Sequence = ack.Sequence - 1, Position = start };
        state.GetType().GetField("Move").SetValue(state, pending);
        state.GetType().GetField("Last").SetValue(state, departure);
        player.SetSource(start);
        Set("_optionalMove", pending);
        Set("_optionalRun", pendingRun);
        Set("_awaitingRestartStop", false);
        Set("_correctionSince", 0L);
        Set("_stationaryWithoutStopSince", Environment.TickCount64 - 6000);
        player.Movement.Moving = true;
        Check(!(bool)hold.Invoke(observer, null) && Kernel.Bot.Running
            && (long)type.GetField("_stationaryWithoutStopSince", instance).GetValue(observer) == 0,
            "Active accepted movement does not exhaust the stationary stop-evidence wait");
        player.Movement.Moving = false;
        Check(!(bool)hold.Invoke(observer, null) && Kernel.Bot.Running
            && ReferenceEquals(pending, type.GetField("_optionalMove", instance).GetValue(observer)),
            "An accepted Patrol without B023 remains fenced during the grace window");
        Set("_stationaryWithoutStopSince", Environment.TickCount64 - 6000);
        Check((bool)hold.Invoke(observer, null) && Kernel.Bot.Running && !pendingRun.IsCancellationRequested,
            "Missing stop evidence pauses Training for bounded resynchronization");
        var sourceOnly = stop with { Origin = "3028Source", Sequence = ack.Sequence + 1,
            Tick = Environment.TickCount64, Position = goal };
        Check((string)observe.Invoke(null, new object[] { pending, ack, sourceOnly, Environment.TickCount64, false, false })
            == "ProgressUnconfirmed", "3028 near the goal and local stationary do not prove a server stop");
        player.StopMoving(goal);
        WaypointPositions.Record(player, goal, proxy, "B023StopPosition");
        Check(!(bool)hold.Invoke(observer, null) && Kernel.Bot.Running && !pendingRun.IsCancellationRequested
            && type.GetField("_optionalMove", instance).GetValue(observer) == null,
            "A fresh B023 during resynchronization resumes Training on the same session");
        player.SetSource(start);
        state.GetType().GetField("Last").SetValue(state, departure);
        Set("_optionalMove", pending);

        Set("_resyncSince", Environment.TickCount64 - 6000);
        Check((bool)hold.Invoke(observer, null) && !Kernel.Bot.Running && pendingRun.IsCancellationRequested
            && ReferenceEquals(pending, WaypointPositions.ReadMove(player, proxy, null)),
            "Unavailable owned recovery stops safely without another movement generation");
        type.GetMethod("Stop").Invoke(observer, null);
        using var restarted = new CancellationTokenSource();
        Kernel.Bot = new Bot { Running = true, TokenSource = restarted };
        Check((bool)hold.Invoke(observer, null) && ReferenceEquals(pending, type.GetField("_optionalMove", instance).GetValue(observer)),
            "Stop and Start preserve the outstanding movement fence without B023");
        player.StopMoving(goal);
        WaypointPositions.Record(player, goal, proxy, "B023StopPosition");
        Check(!(bool)hold.Invoke(observer, null) && Kernel.Bot.Running
            && type.GetField("_optionalMove", instance).GetValue(observer) == null,
            "A newer genuine B023 still settles the interrupted accepted Patrol");

        var owner = new Server();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, owner);
        var recoveryMove = pending with { Connection = owner };
        state.GetType().GetField("Move").SetValue(state, recoveryMove);
        state.GetType().GetField("Last").SetValue(state, departure);
        player.SetSource(start);
        Set("_optionalMove", recoveryMove);
        Set("_optionalRun", restarted);
        Set("_awaitingRestartStop", false);
        Set("_correctionSince", 0L);
        Set("_resyncSince", Environment.TickCount64 - 6000);
        int recoveries = 0;
        bool Request(Server connection)
        {
            if (!ReferenceEquals(connection, owner)) return false;
            recoveries++;
            return true;
        }
        Bot.PatrolRecoveryRequested += Request;
        try
        {
            Check((bool)hold.Invoke(observer, null) && Kernel.Bot.Running && recoveries == 1
                && ReferenceEquals(recoveryMove, WaypointPositions.ReadMove(player, proxy, owner)),
                "An accepted Patrol requests the existing owned recovery once when admitted without replaying motion");
        }
        finally { Bot.PatrolRecoveryRequested -= Request; }


        using var trainingRun = new CancellationTokenSource();
        var gated = Kernel.Bot = new Bot { Running = true, TokenSource = trainingRun };
        var bootstrap = (FunSro.Core.Plugins.IBotbase)Activator.CreateInstance(
            assembly.GetType("FunSro.Training.Bootstrap", true));
        typeof(Bot).GetProperty("Botbase").SetValue(gated, bootstrap);
        var item = new InventoryItem();
        Check(!gated.TrainingActionsAllowed && !item.UseTrainingItem(gated, trainingRun.Token, out var blockedUse)
            && blockedUse == null && !player.UseReturnScroll(),
            "A blocked Start admits neither training item nor Return scroll");
        int admissions = 0;
        FunSro.Core.Event.EventManager.SubscribeEvent("OnTrainingActionsReady", () => admissions++);
        gated.SetTrainingActionsAllowed(true);
        gated.SetTrainingActionsAllowed(false);
        gated.SetTrainingActionsAllowed(true);
        Check(gated.TrainingActionsAllowed && admissions == 1,
            "Training actions reopen after settlement and startup checks run only once");
        trainingRun.Cancel();
        using var correction = new Packet(0x3028);
        correction.WriteUShort(start.Region.Id);
        correction.WriteFloat(start.XOffset);
        correction.WriteFloat(start.ZOffset);
        correction.WriteFloat(start.YOffset);
        correction.WriteShort(0);
        correction.WriteUInt(player.UniqueId);
        correction.Lock();
        using var stopPacket = new Packet(0xB023);
        stopPacket.WriteUInt(player.UniqueId);
        stopPacket.Lock();
        var filter = typeof(Proxy).GetMethod("IsForActor", hidden);
        bool TraceActor(Packet packet, uint actor) => (bool)filter.Invoke(null, new object[] { packet, actor });
        Check(TraceActor(correction, player.UniqueId) && TraceActor(stopPacket, player.UniqueId)
            && !TraceActor(correction, player.UniqueId + 1), "Trace matches 3028's trailing UID and B023's leading UID");

        Console.WriteLine($"PATROL_LATE_STOP {count}/{count}; Offline; no packets sent");
        return 0;
    }

    public static int PatrolReceipt()
    {
        var session = new object();
        var goal = new Position(-8301.6f, -2539.5f);
        var move = new WaypointPositions.MoveAttempt(1, 1000, session, new object(), "Patrol",
            0, new Position(-8360, -2541.2f), goal, null, 0, null, 0x7021);
        var matcher = typeof(WaypointPositions).GetMethod("ConfirmsCallback", BindingFlags.Static | BindingFlags.NonPublic);
        Movement Decode(Position? destination)
        {
            var packet = new Packet(0xB021);
            packet.WriteUInt(17u);
            packet.WriteBool(destination.HasValue);
            if (destination is Position position)
            {
                packet.WriteUShort(position.Region);
                packet.WriteShort(position.XOffset);
                packet.WriteShort(position.ZOffset);
                packet.WriteShort(position.YOffset);
            }
            else
            {
                packet.WriteByte(0);
                packet.WriteShort(0);
            }
            packet.WriteBool(false);
            packet.Lock();
            if (packet.ReadUInt() != 17u) throw new InvalidOperationException("Wrong fixture actor");
            return Movement.MotionFromPacket(packet);
        }
        bool Match(long generation, Movement movement, WaypointPositions.Sample sample)
            => (bool)matcher.Invoke(null, new object[] { move, generation, movement, sample });
        var matching = Decode(goal);
        Kernel.OfflineMode = true;
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0) { UniqueId = 17 };
        WaypointPositions.RecordDestination(player, matching.Destination, session);
        var receipt = WaypointPositions.ReadDestination(player, session);
        var cases = new[]
        {
            (receipt?.Origin == "B021DestinationAccepted" && WaypointPositions.Read(player, session) == null,
                "Ledger labels the destination without creating a server position fix"),
            (Match(1, matching, receipt), "Decoded matching destination confirms receipt"),
            (!Match(1, Decode(null), receipt), "Same actor angle update is not a patrol receipt"),
            (!Match(1, Decode(new Position(-8305, -2539.5f)), receipt), "Same actor different destination is rejected"),
            (!Match(2, matching, receipt), "Superseded generation is rejected"),
            (!Match(1, matching, receipt with { Sequence = 0 }), "Old ledger receipt is rejected"),
            (!Match(1, matching, receipt with { Session = new object() }), "Foreign session is rejected"),
            (!Match(1, matching, null), "Matching packet alone cannot bypass the ledger"),
            (!WaypointPositions.IsStoppedAfterMove(null, receipt, receipt, session, 1100, true, false),
                "Matched receipt alone does not prove arrival")
        };
        foreach (var (passed, label) in cases)
        {
            if (!passed) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        Console.WriteLine($"PATROL_RECEIPT {cases.Length}/{cases.Length}; no live input");
        return 0;
    }

    public static int TownEntry(string build)
    {
        var training = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var loop = training.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var plan = loop.GetMethod("TryPrepareTownEntry", hidden);
        var native = training.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var resolve = native.GetMethod("TryResolveEndpoint", hidden);
        var recorded = File.ReadAllLines(Path.Combine(build, "Data/Scripts/Towns/23088.rbs"));
        var source = new Position(-16639.991425f, -332.66381f) { ZOffset = 863.3252f };
        // The November 13 log omitted its source coordinates. Use the documented November 3
        // Alexandria source and a synthetic distant prefix before the original service sequence.
        var script = new[] { "move 722 1580 863 48 90" }.Concat(recorded).ToArray();
        WalkRoutePlan.TryReadMove(script[0], out var first);
        object[] origin = { source, "fixture", null, null };
        if (!(bool)resolve.Invoke(null, origin))
            throw new InvalidOperationException((string)origin[3]);
        bool Prepare(Position current, Position? evidence, out string[] commands, out int count)
        {
            object[] args = { script, current, evidence, null, 0 };
            var result = (bool)plan.Invoke(null, args);
            commands = (string[])args[3];
            count = (int)args[4];
            return result;
        }
        void Check(bool success, string label)
        {
            if (!success) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        Check(source.DistanceTo(first) > 100, "Original command reproduces the distance guard on native town data");
        Check(Prepare(source, source, out var adjusted, out var count) && count > 0
            && adjusted.Where(line => !WalkRoutePlan.TryReadMove(line, out _))
                .SequenceEqual(script.Where(line => !WalkRoutePlan.TryReadMove(line, out _))),
            "Verified entry preserves every town service in order");
        Check(!Prepare(source, null, out _, out _), "Untrusted origin cannot admit an entry");
        var badHeight = source;
        badHeight.ZOffset += 2000;
        Check(!Prepare(badHeight, badHeight, out _, out _), "Wrong elevation cannot admit an entry");
        Check(Prepare(first, null, out var original, out count) && ReferenceEquals(original, script) && count == 0,
            "Ordinary start retains the original script");
        Check(WalkRoutePlan.TryReadMove(recorded[1], out var second) &&
            Prepare(second, second, out var resumed, out count) && count == 0 &&
            resumed.SequenceEqual(recorded.Skip(1)), "Trusted second waypoint skips only the earlier approach");
        Check(!Prepare(second, null, out var withoutEvidence, out _) && ReferenceEquals(withoutEvidence, script),
            "Estimated second waypoint cannot skip any approach step");
        var warehouse = new Position(49, 90, 305, 859, 786.4f);
        var choose = loop.GetMethod("TownScriptRegion", hidden);
        Check((ushort)choose.Invoke(null, new object[] { warehouse.Region, true }) == 23088
            && (ushort)choose.Invoke(null, new object[] { warehouse.Region, false }) == 23089,
            "Alexandria warehouse resolves to its city script only for a town sector");
        object[] fromWarehouse = { recorded, warehouse, warehouse, null, 0 };
        Check((bool)plan.Invoke(null, fromWarehouse)
            && ((string[])fromWarehouse[3]).Where(line => !WalkRoutePlan.TryReadMove(line, out _))
                .SequenceEqual(recorded.Where(line => !WalkRoutePlan.TryReadMove(line, out _))),
            "Live warehouse coordinates admit the full service sequence");
        Console.WriteLine($"TOWN_ENTRY 9/9; region={source.Region.Id}");
        return 0;
    }

    public static int BuffRegistration(string build)
    {
        var training = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var type = training.GetType("FunSro.Training.Bundle.Buff.BuffBundle", true);
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var bundle = Activator.CreateInstance(type, nonPublic: true);
        var pending = (System.Collections.IDictionary)type.GetField("_pendingRegistration", hidden).GetValue(bundle);
        var settle = type.GetMethod("SettlePendingRegistrations", hidden);
        var deferred = type.GetMethod("IsDeferredUnconfirmed", hidden);
        Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
        var player = new Player(0);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        var skill = new FunSro.Core.Objects.Skill.SkillInfo(123, 0);
        void Check(bool success, string label)
        {
            if (!success) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        Check(typeof(FunSro.Core.Objects.Skill.SkillInfo).GetMethod("Cast").ReturnType == typeof(void)
            && typeof(SkillManager).GetMethod("CastBuff").ReturnType == typeof(void)
            && typeof(SkillManager).GetMethod("TryCastBuff").ReturnType == typeof(bool), "Original cast ABI preserved");
        Check(!SkillManager.TryCastBuff(new FunSro.Core.Objects.Skill.SkillInfo(0, 0)), "Refused submission returns false");
        pending[skill.Id] = (Environment.TickCount64, skill);
        settle.Invoke(bundle, null);
        Check(pending.Contains(skill.Id), "Registration grace retains the pending retry guard");
        player.State.ActiveBuffs.Add(skill);
        settle.Invoke(bundle, null);
        Check(!pending.Contains(skill.Id) && !(bool)deferred.Invoke(bundle, new object[] { skill }),
            "Late registration within grace clears retry state");
        player.State.ActiveBuffs.Clear();
        pending[skill.Id] = (Environment.TickCount64 - 2000, skill);
        settle.Invoke(bundle, null);
        Check(!pending.Contains(skill.Id) && (bool)deferred.Invoke(bundle, new object[] { skill }),
            "Missing registration enters backoff");
        pending[skill.Id] = (Environment.TickCount64, skill);
        type.GetMethod("Stop").Invoke(bundle, null);
        Check(pending.Count == 0, "Stop clears the registration wait");
        Console.WriteLine("BUFF_REGISTRATION 6/6");
        return 0;
    }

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
