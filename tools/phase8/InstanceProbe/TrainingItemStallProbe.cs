using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;
using FunSro.Core.Plugins;

namespace InstanceProbe;

internal static class TrainingItemStallProbe
{
    public static int Run(string trainingDll, bool singleButtonFellow = false)
    {
        Kernel.OfflineMode = true;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        socket.Connect(listener.LocalEndpoint);
        using var peer = listener.AcceptSocket();
        var server = new Server();
        typeof(Server).BaseType.GetField("_socket", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(server, socket);
        var proxy = new Proxy();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, server);
        Kernel.Proxy = proxy;

        Game.ClientType = GameClientType.Rigid;
        Game.ReferenceManager = new ReferenceManager();
        Game.ReferenceManager.CharacterData[1] = new RefObjChar();
        Game.ReferenceManager.ItemData[41194] = new RefObjItem
        {
            TypeID2 = 3, TypeID3 = 1, TypeID4 = 4, Param2 = 1, CodeName = "ITEM_PET2_GOODS_HP_POTION_A_07"
        };
        var bag = new Packet(0);
        bag.WriteByte(96);
        bag.WriteByte(0);
        bag.Lock();
        var player = new Player(1) { Fellow = new Fellow { UniqueId = 55 }, Inventory = new CharacterInventory(bag) };
        player.Inventory.Add(new InventoryItem { Slot = 20, ItemId = 41194, Amount = 10 });
        player.Movement.Source = new Position(20059, 1009, 997, -460);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        typeof(Game).GetProperty("Ready").SetValue(null, true);

        var training = Assembly.LoadFrom(Path.GetFullPath(trainingDll));
        var container = training.GetType("FunSro.Training.Container", true);
        var botbase = (IBotbase)Activator.CreateInstance(training.GetType("FunSro.Training.Bootstrap", true));
        var worker = Activator.CreateInstance(training.GetType("FunSro.Training.Bot.Botbase", true));
        worker.GetType().GetProperty("Area").SetValue(worker, new Area("incident", player.Position, 100));
        container.GetProperty("Bot").SetValue(null, worker);
        container.GetProperty("Lock").SetValue(null, new object());
        using var run = new CancellationTokenSource();
        Kernel.Bot = new Bot { Running = true, TokenSource = run };
        typeof(Bot).GetProperty("Botbase").SetValue(Kernel.Bot, botbase);
        var loopType = training.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        var loop = Activator.CreateInstance(loopType);
        const BindingFlags InstanceInternal = BindingFlags.Instance | BindingFlags.NonPublic;
        var wait = loopType.GetMethod("WaitForOtherItemUse", InstanceInternal);
        var resume = loopType.GetMethod("ResumeCombatFromItemWait", InstanceInternal);
        var suppress = loopType.GetProperty("SuppressTraining");
        var deadline = loopType.GetField("_otherItemUseDeadline", InstanceInternal);
        bool Wait() => (bool)wait.Invoke(loop, null);
        bool Suppressed() => (bool)suppress.GetValue(loop);
        void Resume(bool insideCamp) => resume.Invoke(loop, new object[] { insideCamp });
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }

        ItemUseEvidence.Attempt Submit(uint target)
        {
            var packet = new Packet(0x704C);
            packet.WriteByte(20);
            packet.WriteUInt(0);
            packet.WriteUInt(target);
            packet.Lock();
            ItemUseEvidence.Request(server, packet);
            return ItemUseEvidence.For(packet);
        }
        void Age(ItemUseEvidence.Attempt attempt, long age = 204219) => typeof(ItemUseEvidence.Attempt)
            .GetProperty("SubmittedTick").SetValue(attempt, Environment.TickCount64 - age);
        void Reply(Server owner, byte status = 1, byte slot = 20)
        {
            var packet = new Packet(0xB04C);
            packet.WriteByte(status);
            if (status == 1) { packet.WriteByte(slot); packet.WriteUShort(9); }
            else packet.WriteUShort(1);
            packet.Lock();
            ItemUseEvidence.Response(owner, packet);
        }

        if (singleButtonFellow)
        {
            var fellow = player.Fellow;
            fellow.Health = 1;
            var dispatches = 0;
            server.PacketSent += packet => { if (packet.Opcode == 0x704C) dispatches++; };
            var attemptField = typeof(ItemUseEvidence).GetField("Sessions", BindingFlags.Static | BindingFlags.NonPublic);
            var sessions = attemptField.GetValue(null);
            var lookup = new object[] { server, null };
            ItemUseEvidence.Attempt LastPotion()
            {
                sessions.GetType().GetMethod("TryGetValue").Invoke(sessions, lookup);
                return (ItemUseEvidence.Attempt)lookup[1].GetType().GetField("LastFellowPotion").GetValue(lookup[1]);
            }
            void AdvanceResponseAge() => typeof(ItemUseEvidence.Attempt).GetProperty("CompletedTick")
                .SetValue(LastPotion(), Environment.TickCount64 - 16000);
            var core = typeof(Fellow).Assembly;
            var update = core.GetType("FunSro.Core.Network.Handler.Agent.Entity.EntityUpdateStatusResponse", true)
                .GetMethod("UpdateFellowStatus", BindingFlags.Static | BindingFlags.NonPublic);
            var flagType = update.GetParameters()[1].ParameterType;
            var healthEvents = 0;
            FunSro.Core.Event.EventManager.SubscribeEvent("OnFellowHealthUpdate", new System.Action(() => healthEvents++));
            void NativeStatus(byte flags, int hp = 0)
            {
                var packet = new Packet(0);
                if ((flags & 1) != 0) packet.WriteInt(hp);
                if ((flags & 2) != 0) packet.WriteUInt(0);
                packet.Lock();
                update.Invoke(null, new[] { (object)packet, Enum.ToObject(flagType, flags) });
            }
            NativeStatus(2);
            Check(healthEvents == 0, "An MP-only packet cannot trigger the Fellow HP potion event");
            NativeStatus(3, 1);
            Check(healthEvents == 1, "A combined HP/MP packet triggers exactly one Fellow HP event");
            Kernel.OfflineMode = false; // Only the loopback fixture exists. No native dispatcher.
            Check(fellow.UseHealthPotion() && dispatches == 1, "Active Fellow dispatches one targeted 704C");
            Check(!fellow.UseHealthPotion() && dispatches == 1, "Unresolved request cannot dispatch a second dose");
            Reply(server);
            NativeStatus(1, 2);
            Check(!fellow.UseHealthPotion() && dispatches == 1, "Native healing alone cannot bypass the conservative post-ACK floor");
            AdvanceResponseAge();
            Check(fellow.UseHealthPotion() && dispatches == 2, "A later eligible HP event can submit normally");
            Reply(server, status: 2);
            AdvanceResponseAge();
            NativeStatus(1, 1);
            Check(!fellow.UseHealthPotion() && dispatches == 2, "Elapsed time and another damage tick do not probe after rejection");
            NativeStatus(3, 3);
            Check(fellow.UseHealthPotion() && dispatches == 3, "Response timeout case has one tracked dispatch");
            var potionAttempt = LastPotion();
            Age(potionAttempt);
            Check(!ItemUseEvidence.BlocksTrainingSkill(server, true) && ItemUseEvidence.HasPending(server),
                "Stale targeted heal can isolate combat without releasing item admission");
            var recoveryAttack = new Packet(0x7074);
            recoveryAttack.WriteByte(1);
            recoveryAttack.WriteByte(1);
            Check(PacketManager.TrySendSkillAction(recoveryAttack, 0, 114952, 0),
                "Native action can be tracked by the existing watchdog during the heal wait");
            var recurring = typeof(PacketManager).GetMethod("ObserveRecurringAction", BindingFlags.Static | BindingFlags.NonPublic);
            var acceptance = typeof(PacketManager).GetMethod("ObserveSkillAcceptance", BindingFlags.Static | BindingFlags.NonPublic);
            recurring.Invoke(null, new object[] { server });
            acceptance.Invoke(null, new object[] { server, 0u, 114953u });
            Check(PacketManager.HasPendingAction(server), "Recurring B074 and mismatched B070 cannot release the pending attack");
            var actionStates = typeof(PacketManager).GetField("PendingActions", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
            var actionLookup = new object[] { server, null };
            actionStates.GetType().GetMethod("TryGetValue").Invoke(actionStates, actionLookup);
            actionLookup[1].GetType().GetField("LastProgress").SetValue(actionLookup[1], Environment.TickCount64 - 6000);
            Check(PacketManager.TryBeginTrainingActionRecovery(5000, out _, out var stalledTarget, out var exhausted)
                && stalledTarget == 114952 && !exhausted && ItemUseEvidence.HasPending(server),
                "The existing watchdog detects a stalled action while the potion remains pending");
            acceptance.Invoke(null, new object[] { server, 0u, 114952u });
            Check(!PacketManager.HasPendingAction(server), "Only the matching B070 releases skill admission");
            PacketManager.ObserveActionResponse(server, ended: true);
            Packet SkillPacket()
            {
                var packet = new Packet(0x7074);
                packet.WriteByte(1);
                packet.WriteByte(4);
                return packet;
            }
            Check(PacketManager.TrySendSkillAction(SkillPacket(), 8698, 114952, 0), "A different eligible skill can be dispatched");
            actionLookup[1].GetType().GetField("LastProgress").SetValue(actionLookup[1], Environment.TickCount64 - 6000);
            actionLookup[1].GetType().GetField("Recoveries").SetValue(actionLookup[1], 2);
            Check(PacketManager.TryBeginTrainingActionRecovery(5000, out _, out _, out exhausted) && exhausted,
                "The existing recovery budget exhausts rather than retrying an unaccepted attack indefinitely");
            PacketManager.ObserveActionResponse(server, ended: true);
            Check(PacketManager.TrySendSkillAction(SkillPacket(), 8578, 114955, 0), "Invalid-target fixture dispatches a known target");
            recurring.Invoke(null, new object[] { server });
            var reject = typeof(PacketManager).GetMethod("ObserveSkillRejection", BindingFlags.Static | BindingFlags.NonPublic);
            Check((uint)reject.Invoke(null, new object[] { server, true }) == 114955,
                "A native rejection after recurring B074 still identifies the fenced target");
            player.Fellow = null;
            Check(ItemUseEvidence.BlocksTrainingSkill(server, true) && !fellow.UseHealthPotion(),
                "Despawn revokes the combat exception and cannot submit another dose");
            Reply(server);
            Check(!ItemUseEvidence.HasPending(server), "Late matching response reconciles the original request");

            var trainingRunBot = Kernel.Bot;
            var stopGestureRun = trainingRunBot.TokenSource;
            var stopGestureRevision = trainingRunBot.StopRevision;
            trainingRunBot.StopRun(stopGestureRun);
            trainingRunBot.ApplyTrainingButton(true, stopGestureRun, stopGestureRevision);
            Check(!trainingRunBot.Running && run.IsCancellationRequested, "Stop pressed before watchdog completes as Stop only");
            trainingRunBot.ApplyTrainingButton(false, stopGestureRun, stopGestureRevision);
            Check(!trainingRunBot.Running, "A stale Start gesture cannot cross a stop revision");
            var freshBot = new Bot();
            Kernel.Bot = freshBot;
            var freshFixture = new RunFixture();
            freshBot.SetBotbase(freshFixture);
            freshBot.ApplyTrainingButton(false, freshBot.TokenSource, freshBot.StopRevision);
            Check(SpinWait.SpinUntil(() => Volatile.Read(ref freshFixture.Starts) == 1, 1500),
                "A fresh Start gesture starts exactly one run");
            freshBot.ApplyTrainingButton(true, stopGestureRun, stopGestureRevision);
            Check(freshBot.Running, "A Stop gesture from another run cannot cancel the new run");
            freshBot.StopByUser();
            Kernel.OfflineMode = true;
            Console.WriteLine("TRAINING_SINGLE_BUTTON_FELLOW PASS");
            return 0;
        }

        var heal = Submit(55);
        Check(Wait() && Suppressed() && ItemUseEvidence.BlocksTrainingSkill(server, true),
            "Fresh targeted heal waits and prevents overlapping skill submission");
        Age(heal, 10000);
        Check(heal.ResponseTimedOut && heal.Outcome == ItemUseOutcome.Unknown && heal.RecipientUid == 55,
            "At ten seconds only the response wait has timed out, with recipient retained");
        Age(heal, 143172);
        Reply(new Server());
        Reply(server, slot: 21);
        Check(ItemUseEvidence.HasPending(server) && heal.Outcome == ItemUseOutcome.Unknown,
            "The 143-second request survives wrong-session and wrong-slot replies");
        Resume(false);
        Check(Suppressed(), "Being outside the camp does not bypass Return");
        Resume(true);
        Check(!Suppressed() && ItemUseEvidence.HasPending(server) && heal.Outcome == ItemUseOutcome.Unknown,
            "Stationary camp recovery releases only the Return wait, preserving item evidence");

        var attack = new Packet(0x7074);
        attack.WriteByte(1);
        attack.WriteByte(1);
        // Connected loopback fixture has no native protocol dispatcher, so no packet is transmitted.
        Kernel.OfflineMode = false;
        Check(PacketManager.TrySendSkillAction(attack, 0, 114952, 0) && PacketManager.HasPendingAction(server),
            "The real sender admits a new attack while the stale heal remains fenced");
        Check(!PacketManager.TrySendSkillAction(attack, 0, 114952, 0),
            "Another skill cannot bypass the native action fence");
        PacketManager.ObserveActionResponse(server, ended: true);
        Check(!PacketManager.HasPendingAction(server) && ItemUseEvidence.HasPending(server)
            && !PacketManager.SendObservedItemUse(new Packet(0x704C), proxy, server, null, player),
            "Native action completion does not clear the heal or permit another item use");
        Age(heal);
        var buff = new Packet(0x7074);
        buff.WriteByte(1);
        buff.WriteByte(4);
        Check(PacketManager.TrySendSkillAction(buff, 8482, player.UniqueId, 0) && ItemUseEvidence.HasPending(server),
            "The 204-second request permits a native Buff while leaving item use fenced");
        PacketManager.ObserveActionResponse(server, ended: true);
        player.Fellow.UniqueId = 57;
        Check(ItemUseEvidence.BlocksTrainingSkill(server, true),
            "A replacement Fellow does not inherit the previous recipient's combat exception");
        player.Fellow.UniqueId = 55;
        Reply(server);
        Check(!ItemUseEvidence.HasPending(server) && heal.Outcome == ItemUseOutcome.Acknowledged,
            "Late matching native item ACK releases the original heal fence");

        var mismatched = Submit(56);
        Age(mismatched);
        Check(ItemUseEvidence.BlocksTrainingSkill(server, true), "A different recipient is never allowed through the skill gate");
        Reply(server, status: 2);
        Check(mismatched.Outcome == ItemUseOutcome.Rejected, "A sole pending request can receive a native rejection");
        var first = Submit(55);
        var second = Submit(55);
        Age(first);
        Age(second);
        Check(ItemUseEvidence.BlocksTrainingSkill(server, true), "Multiple native requests prevent combat isolation");
        Reply(server);
        Reply(server);
        heal = Submit(55);
        Age(heal);
        Check(Wait(), "Unresolved heal still fences Return outside camp");
        deadline.SetValue(loop, Environment.TickCount64 - 1);
        Check(Wait() && !Kernel.Bot.Running && run.IsCancellationRequested
            && ItemUseEvidence.HasPending(server), "Return expiry stops Training and leaves the native item fence intact");
        Check(!PacketManager.TrySendSkillAction(attack, 0, 114952, 0), "Stop prevents another attack with unresolved heal");
        var trainingBot = Kernel.Bot;
        var beforeStop = trainingBot.StopRevision;
        trainingBot.StopByUser();
        trainingBot.StartIfUnchanged(server, beforeStop);
        trainingBot.StartIfUnchanged(server, trainingBot.StopRevision);
        Check(!trainingBot.Running && !trainingBot.MayResume(server, trainingBot.StopRevision),
            "A manual Stop arriving after automatic Stop cannot start Training or admit a late callback");
        var replacement = new Server();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, replacement);
        Check(trainingBot.MayResume(replacement, trainingBot.StopRevision)
            && !trainingBot.MayResume(server, trainingBot.StopRevision) && !ItemUseEvidence.HasPending(replacement),
            "New Ready session can auto-start without inheriting an old fence or callback");

        typeof(Proxy).GetProperty("Server").SetValue(proxy, server);
        Kernel.Bot = new Bot();
        var bot = Kernel.Bot;
        var fixture = new RunFixture();
        bot.SetBotbase(fixture);
        var runTaskField = typeof(Bot).GetField("_runTask", InstanceInternal);
        bot.Start();
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref fixture.Starts) == 1, 1500), "Explicit Start creates a worker");
        var originalRun = bot.TokenSource;
        var revision = bot.StopRevision;
        bot.Start();
        Check(ReferenceEquals(originalRun, bot.TokenSource), "Double Start preserves a single worker");
        bot.StopByUser();
        bot.StopRun(originalRun); // Watchdog delivered after manual Stop.
        Check(((System.Threading.Tasks.Task)runTaskField.GetValue(bot)).Wait(1500) && fixture.Stops == 1,
            "Manual Stop before Watchdog cancels the worker and cleans up once");
        bot.StartIfUnchanged(server, revision);
        Check(!bot.Running, "Delayed Start cannot restart the stopped run");
        bot.Start();
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref fixture.Starts) == 2, 1500),
            "A fresh explicit Start may run after manual Stop");
        bot.StopRun(originalRun);
        Check(bot.Running && fixture.Stops == 1, "A late Watchdog from the previous run cannot stop the new run");
        bot.StopByUser();
        Kernel.OfflineMode = true;
        Console.WriteLine("TRAINING_ITEM_STALL_AND_STOP PASS");
        return 0;
    }

    private sealed class RunFixture : IBotbase
    {
        public int Starts;
        public int Stops;
        public Area Area => default;
        public string Author => "Offline fixture";
        public string Description => Name;
        public string Name => "RunFixture";
        public string Title => Name;
        public string Version => "1";
        public bool Enabled { get; set; }
        public System.Windows.Forms.Control View => null;
        public void Initialize() { }
        public void Translate() { }
        public void Enable() { }
        public void Disable() { }
        public void Tick() { }
        public void Start() => Interlocked.Increment(ref Starts);
        public void Stop() => Interlocked.Increment(ref Stops);
    }
}
