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
    public static int Run(string trainingDll, bool singleButtonFellow = false, bool petRevivalPending = false,
        bool playerCurePending = false)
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
            TypeID2 = 3, TypeID3 = 1, TypeID4 = 4, Param2 = 10, CodeName = "ITEM_PET2_GOODS_HP_POTION_A_07",
            ReqLevelType1 = ObjectReqLevelType.FellowLevel, ReqLevel1 = 121,
            ReqLevelType2 = ObjectReqLevelType.FellowLevel, ReqLevel2 = 130
        };
        var bag = new Packet(0);
        bag.WriteByte(96);
        bag.WriteByte(0);
        bag.Lock();
        var player = new Player(1) { Fellow = new Fellow { UniqueId = 55, Level = 130 }, Inventory = new CharacterInventory(bag) };
        player.Inventory.Add(new InventoryItem { Slot = 20, ItemId = 41194, Amount = 10 });
        player.Movement.Source = new Position(20059, 1009, 997, -460);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        typeof(Game).GetProperty("Ready").SetValue(null, true);

        if (playerCurePending)
        {
            Game.ReferenceManager.ItemData[40652] = new RefObjItem
            {
                TypeID1 = 3, TypeID2 = 3, TypeID3 = 2, TypeID4 = 9, CodeName = "ITEM_ETC_CURE_SUPER_04"
            };
            player.UniqueId = 224968;
            player.BadEffect = BadEffect.Impotent;
            player.Inventory.Add(new InventoryItem { Slot = 36, ItemId = 40652, Amount = 5 });
            using var request = new Packet(0x704C);
            request.WriteByte(36);
            request.WriteUInt(0);
            request.Lock();
            ItemUseEvidence.Request(server, request);
            var cure = ItemUseEvidence.For(request);
            Require(ItemUseEvidence.BlocksTrainingSkill(server, true), "fresh cure fences skills");
            typeof(ItemUseEvidence.Attempt).GetProperty("SubmittedTick").SetValue(cure, Environment.TickCount64 - 15000);
            Require(ItemUseEvidence.BlocksTrainingSkill(server, true), "timeout with debuff active stays fenced");
            player.BadEffect = BadEffect.None;
            Require(!ItemUseEvidence.BlocksTrainingSkill(server, true) && !ItemUseEvidence.BlocksTrainingMovement(server),
                "cleared debuff releases training admission");
            Require(ItemUseEvidence.BlocksTrainingSkill(server, false) && ItemUseEvidence.HasBlockingUse(server)
                && ItemUseEvidence.HasPending(server) && cure.Outcome == ItemUseOutcome.Unknown,
                "cure is still unknown and all item submissions stay fenced");
            typeof(Game).GetProperty("Player").SetValue(null, new Player(2) { UniqueId = 224968 });
            Require(!ItemUseEvidence.BlocksTrainingSkill(server, true),
                "a rebuilt player instance with the same character id inherits the exception");
            typeof(Game).GetProperty("Player").SetValue(null, new Player(2));
            Require(ItemUseEvidence.BlocksTrainingSkill(server, true), "replacement character cannot inherit exception");
            typeof(Game).GetProperty("Player").SetValue(null, player);
            using var response = new Packet(0xB04C);
            response.WriteByte(1);
            response.WriteByte(36);
            response.WriteUShort(0);
            response.Lock();
            ItemUseEvidence.Response(new Server(), response);
            Require(cure.Outcome == ItemUseOutcome.Unknown, "foreign reply cannot settle request");
            ItemUseEvidence.Response(server, response);
            Require(cure.Outcome == ItemUseOutcome.Acknowledged && !ItemUseEvidence.HasPending(server), "late matching ACK settles request");
            Console.WriteLine("PLAYER_CURE_PENDING 9/9 PASS");
            return 0;

            static void Require(bool condition, string name)
            {
                if (!condition) throw new InvalidOperationException(name);
            }
        }

        if (petRevivalPending)
        {
            player.UniqueId = 224968;
            Game.ReferenceManager.ItemData[41206] = new RefObjItem
            {
                TypeID2 = 3, TypeID3 = 1, TypeID4 = 9, Param1 = 11, CodeName = "ITEM_PET2_GOODS_SATIETY_07"
            };
            player.Inventory.Add(new InventoryItem { Slot = 18, ItemId = 41206, Amount = 2 });
            Game.ReferenceManager.ItemData[9227] = new RefObjItem
            {
                TypeID1 = 3, TypeID2 = 3, TypeID3 = 2, TypeID4 = 7, CodeName = "ITEM_COS_P_CURE_ALL_02"
            };
            player.Inventory.Add(new InventoryItem { Slot = 108, ItemId = 9227, Amount = 2 });
            var fellow = player.Fellow;
            foreach (byte doseSlot in new byte[] { 20, 18, 108 })
            {
                player.Fellow = fellow;
                var dose = Request(doseSlot, fellow.UniqueId, null);
                Require(ItemUseEvidence.BlocksPetRecovery(server, player, 19), "fresh dose remains fenced");
                typeof(ItemUseEvidence.Attempt).GetProperty("SubmittedTick")
                    .SetValue(dose, Environment.TickCount64 - 11000);
                player.Fellow = null;
                Require(ItemUseEvidence.HasPending(server) && !ItemUseEvidence.BlocksPetRecovery(server, player, 19)
                    && !ItemUseEvidence.BlocksTrainingSkill(server, true), "stale dose survives despawn without fencing revive or combat");
                if (doseSlot == 108)
                {
                    var allowCure = typeof(ItemUseEvidence).GetMethod("MaySubmitFellowCure",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    Require(!(bool)allowCure.Invoke(null, new object[] { server })
                        && dose.RecipientUid == fellow.UniqueId && dose.Outcome == ItemUseOutcome.Unknown,
                        "an unknown cure remains owned by the original Fellow and cannot be repeated");
                    var pendingCure = typeof(ItemUseEvidence).GetMethod("HasPendingFellowCureInSlot",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    Require((bool)pendingCure.Invoke(null, new object[] { server, (byte)108 }),
                        "the pending cure source slot remains fenced");
                }
                Require(ItemUseEvidence.BlocksPetRecovery(server, player, doseSlot)
                    && ItemUseEvidence.BlocksPetRecovery(server, new Player(1), 19), "source-slot and player identities guard recovery");
                Require(!ItemUseEvidence.BlocksPetRecovery(server, new Player(2) { UniqueId = 224968 }, 19)
                    && ItemUseEvidence.BlocksPetRecovery(server, new Player(2) { UniqueId = 224969 }, 19),
                    "a rebuilt instance of the same character keeps the stale dose non-blocking");
                var revive = Request(19, null, 94);
                Require(ItemUseEvidence.BlocksPetRecovery(server, player, 19)
                    && ItemUseEvidence.BlocksPetRecovery(server, player, 94), "unknown revive prevents duplicate and premature summon");
                Acknowledge(doseSlot);
                Require(revive.Outcome == ItemUseOutcome.Unknown && dose.Outcome == ItemUseOutcome.Acknowledged,
                    "late dose acknowledgement cannot complete revival");
                Acknowledge(19);
                Require(revive.Outcome == ItemUseOutcome.Acknowledged
                    && !ItemUseEvidence.BlocksPetRecovery(server, player, 94), "late revive acknowledgement releases the item gate");
                Console.WriteLine($"PASS stale Fellow slot {doseSlot} and late revive correlation");
            }

            // A revival item used on the dead pet item is a pet action. Its request
            // must stay recorded, block duplicate revival, and stop fencing combat
            // once the response wait expires.
            Game.ReferenceManager.ItemData[41202] = new RefObjItem
            {
                ID = 41202, TypeID1 = 3, TypeID2 = 3, TypeID3 = 1, TypeID4 = 6,
                CodeName = "ITEM_PET2_GOODS_REVIVAL_EXP0_07",
                ReqLevelType1 = ObjectReqLevelType.FellowLevel, ReqLevel1 = 121,
                ReqLevelType2 = ObjectReqLevelType.FellowLevel, ReqLevel2 = 130
            };
            player.Inventory.Add(new InventoryItem { Slot = 19, ItemId = 41202, Amount = 3 });
            Game.ReferenceManager.ItemData[41181] = new RefObjItem
            {
                ID = 41181, TypeID1 = 3, TypeID2 = 2, TypeID3 = 1, TypeID4 = 3,
                CodeName = "ITEM_COS_P_NIGHT_FANG"
            };
            player.Inventory.Add(new InventoryItem
            {
                Slot = 71, ItemId = 41181, Amount = 1,
                Cos = new FunSro.Core.Objects.Item.InventoryItemCosInfo { Id = 41225, Level = 130 }
            });
            player.Fellow = null;
            var revival = Request(19, null, 71);
            const BindingFlags AttemptInternal = BindingFlags.Instance | BindingFlags.NonPublic;
            object Field(string name) => typeof(ItemUseEvidence.Attempt).GetField(name, AttemptInternal).GetValue(revival);
            Require((bool)Field("IsPetRecovery") && (byte)Field("PetSlot") == 71
                && ReferenceEquals(Field("PotionPlayer"), player),
                "pet revival records the stable character and pet-slot identity");
            Require(ItemUseEvidence.BlocksTrainingSkill(server, true)
                && ItemUseEvidence.BlocksTrainingMovement(server)
                && ItemUseEvidence.BlocksPetRecovery(server, player, 19),
                "fresh pet revival fences combat, movement and duplicate recovery");
            typeof(ItemUseEvidence.Attempt).GetProperty("SubmittedTick")
                .SetValue(revival, Environment.TickCount64 - 11000);
            Require(!ItemUseEvidence.BlocksTrainingSkill(server, true)
                && !ItemUseEvidence.BlocksTrainingMovement(server) && !ItemUseEvidence.HasBlockingUse(server),
                "stale pet revival releases combat, movement and the item gate");
            Require(ItemUseEvidence.HasPending(server) && revival.Outcome == ItemUseOutcome.Unknown
                && ItemUseEvidence.BlocksPetRecovery(server, player, 19),
                "stale pet revival stays recorded and blocks another revival");
            Game.ReferenceManager.ItemData[9227] = new RefObjItem
            {
                TypeID1 = 3, TypeID2 = 3, TypeID3 = 2, TypeID4 = 7, CodeName = "ITEM_COS_P_CURE_ALL_02"
            };
            player.Inventory.Add(new InventoryItem { Slot = 84, ItemId = 9227, Amount = 1 });
            var unrelated = Request(84, null, 71);
            typeof(ItemUseEvidence.Attempt).GetProperty("SubmittedTick")
                .SetValue(unrelated, Environment.TickCount64 - 11000);
            Require(ItemUseEvidence.BlocksTrainingSkill(server, true)
                && ItemUseEvidence.BlocksTrainingMovement(server),
                "another stale non-revival use still fences combat and movement");
            Acknowledge(19);
            Require(revival.Outcome == ItemUseOutcome.Acknowledged
                && ItemUseEvidence.HasPending(server)
                && ItemUseEvidence.BlocksPetRecovery(server, player, 19),
                "a late revival acknowledgement settles only its own request");
            Acknowledge(84);
            Require(!ItemUseEvidence.BlocksPetRecovery(server, player, 19)
                && !ItemUseEvidence.HasPending(server),
                "the unrelated stale use is settled by its own slot acknowledgement");
            return 0;

            ItemUseEvidence.Attempt Request(byte slot, uint? target, byte? petSlot)
            {
                var packet = new Packet(0x704C);
                packet.WriteByte(slot);
                packet.WriteUInt(0);
                if (target.HasValue) packet.WriteUInt(target.Value);
                if (petSlot.HasValue) packet.WriteByte(petSlot.Value);
                packet.Lock();
                ItemUseEvidence.Request(server, packet);
                return ItemUseEvidence.For(packet);
            }
            void Acknowledge(byte slot)
            {
                var packet = new Packet(0xB04C);
                packet.WriteByte(1);
                packet.WriteByte(slot);
                packet.WriteUShort(1);
                packet.Lock();
                ItemUseEvidence.Response(server, packet);
            }
            static void Require(bool condition, string name)
            {
                if (!condition) throw new InvalidOperationException(name);
            }
        }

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
        const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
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

        ItemUseEvidence.Attempt Submit(uint target, byte slot = 20)
        {
            var packet = new Packet(0x704C);
            packet.WriteByte(slot);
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

        var ghost = Submit(0, 210);
        Check(ghost != null && ghost.Outcome == ItemUseOutcome.LocalValidationFailed
            && !ItemUseEvidence.HasPending(server) && !ItemUseEvidence.BlocksTrainingSkill(server, true)
            && !ItemUseEvidence.BlocksTrainingMovement(server),
            "An item use for an empty self slot is refused locally and never becomes pending");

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
            void NativeFellow(int hp, int satiety)
            {
                var packet = new Packet(0);
                packet.WriteInt(hp);
                packet.WriteInt(satiety);
                packet.WriteUInt(0); // BadEffect: bit 4 is part of the Fellow flag.
                packet.Lock();
                update.Invoke(null, new[] { (object)packet, Enum.ToObject(flagType, (byte)13) });
            }
            NativeStatus(2);
            Check(healthEvents == 0, "An MP-only packet cannot trigger the Fellow HP potion event");
            NativeStatus(3, 1);
            Check(healthEvents == 1, "A combined HP/MP packet triggers exactly one Fellow HP event");
            Kernel.OfflineMode = false; // Only the loopback fixture exists. No native dispatcher.
            Check(fellow.UseHealthPotion() && dispatches == 1, "Active Fellow dispatches one targeted 704C");
            Check(ItemUseEvidence.HasBlockingUse(server) && !ItemUseEvidence.BlocksTrainingMovement(server),
                "An unresolved targeted pet dose fences item use but not movement");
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
            Game.ReferenceManager.ItemData[41206] = new RefObjItem
            {
                TypeID2 = 3, TypeID3 = 1, TypeID4 = 9, Param1 = 11,
                ReqLevelType1 = ObjectReqLevelType.None, CodeName = "ITEM_PET2_GOODS_SATIETY_07"
            };
            player.Inventory.Add(new InventoryItem { Slot = 18, ItemId = 41206, Amount = 2 });
            fellow.Satiety = 10;
            Check(!ItemUseEvidence.HasBlockingUse(server),
                "A timed-out targeted heal no longer pins the item gate");
            Check(fellow.UseSatietyPotion() && dispatches == 4,
                "Satiety potion dispatches through its own targeted 704C path");
            ItemUseEvidence.Attempt LastSatiety()
            {
                sessions.GetType().GetMethod("TryGetValue").Invoke(sessions, lookup);
                return (ItemUseEvidence.Attempt)lookup[1].GetType().GetField("LastFellowSatietyPotion").GetValue(lookup[1]);
            }
            var satietyDose = LastSatiety();
            NativeFellow(3, 11);
            Check(satietyDose?.Outcome == ItemUseOutcome.CompletedByState && satietyDose.Slot == 18,
                "Native Satiety increase settles only the matching dose without a B04C");
            Check(ItemUseEvidence.HasPending(server) && !ItemUseEvidence.HasBlockingUse(server),
                "Satiety settlement keeps the original HP evidence but leaves the item gate open");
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
            var admission = core.GetType("FunSro.Core.Network.ActionAdmission", true);
            var actionStates = admission.GetField("States", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
            var actionLookup = new object[] { server, null };
            actionStates.GetType().GetMethod("TryGetValue").Invoke(actionStates, actionLookup);
            actionLookup[1].GetType().GetField("LastProgress", InstanceAny).SetValue(actionLookup[1], Environment.TickCount64 - 6000);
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
            actionLookup[1].GetType().GetField("LastProgress", InstanceAny).SetValue(actionLookup[1], Environment.TickCount64 - 6000);
            actionLookup[1].GetType().GetField("Recoveries", InstanceAny).SetValue(actionLookup[1], 2);
            Check(PacketManager.TryBeginTrainingActionRecovery(5000, out _, out _, out exhausted) && exhausted,
                "The existing recovery budget exhausts rather than retrying an unaccepted attack indefinitely");
            PacketManager.ObserveActionResponse(server, ended: true);
            Check(PacketManager.TrySendSkillAction(SkillPacket(), 8578, 114955, 0), "Invalid-target fixture dispatches a known target");
            recurring.Invoke(null, new object[] { server });
            var reject = typeof(PacketManager).GetMethod("ObserveSkillRejection", BindingFlags.Static | BindingFlags.NonPublic);
            Check((uint)reject.Invoke(null, new object[] { server, true }) == 114955,
                "A native rejection after recurring B074 still identifies the fenced target");
            player.Fellow = null;
            Check(!ItemUseEvidence.BlocksTrainingSkill(server, true) && !fellow.UseHealthPotion(),
                "Despawn leaves player combat independent and cannot submit another dose");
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

        var noSupply = new Fellow { UniqueId = 55, Health = 1, Level = 130 };
        var stockedInventory = player.Inventory;
        using var emptyBag = new Packet(0);
        emptyBag.WriteByte(96);
        emptyBag.WriteByte(0);
        emptyBag.Lock();
        player.Inventory = new CharacterInventory(emptyBag);
        Check(!noSupply.UseHealthPotion() && !ItemUseEvidence.HasPending(server),
            "Missing supply creates no item request");
        player.Inventory = stockedInventory;
        var heal = Submit(55);
        Check(Wait() && Suppressed() && ItemUseEvidence.BlocksTrainingSkill(server, true),
            "Fresh targeted heal waits and prevents overlapping skill submission");
        Check(ItemUseEvidence.HasBlockingUse(server) && !ItemUseEvidence.BlocksTrainingMovement(server),
            "A fresh targeted heal keeps the item gate but not the movement gate");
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
            && heal.Outcome == ItemUseOutcome.Unknown && !ItemUseEvidence.HasBlockingUse(server),
            "Native action completion does not clear the stale heal, and item admission no longer waits on it");
        Age(heal);
        var buff = new Packet(0x7074);
        buff.WriteByte(1);
        buff.WriteByte(4);
        Check(PacketManager.TrySendSkillAction(buff, 8482, player.UniqueId, 0) && ItemUseEvidence.HasPending(server),
            "The 204-second request permits a native Buff while the heal stays recorded");
        PacketManager.ObserveActionResponse(server, ended: true);
        var originalFellow = player.Fellow;
        player.Fellow = null;
        Check(PacketManager.TrySendSkillAction(attack, 0, 114952, 0)
            && !originalFellow.UseHealthPotion() && ItemUseEvidence.HasPending(server),
            "The same player can attack after Fellow despawn while the dose stays recorded");
        PacketManager.ObserveActionResponse(server, ended: true);
        player.Fellow = new Fellow { UniqueId = 57, Health = 1 };
        Check(!ItemUseEvidence.HasBlockingUse(server) && !ItemUseEvidence.BlocksTrainingSkill(server, true),
            "A stale targeted heal does not fence a replacement pet or player combat");
        player.Fellow = originalFellow;
        Reply(server);
        Check(!ItemUseEvidence.HasPending(server) && heal.Outcome == ItemUseOutcome.Acknowledged,
            "Late matching native item ACK releases the original heal fence");
        var completed = heal.CompletedTick;
        Reply(server);
        Check(heal.CompletedTick == completed, "Duplicate late ACK does not settle the original heal twice");

        Game.ReferenceManager.ItemData[41206] = new RefObjItem
        {
            TypeID2 = 3, TypeID3 = 1, TypeID4 = 9, Param1 = 11, CodeName = "ITEM_PET2_GOODS_SATIETY_07"
        };
        player.Inventory.Add(new InventoryItem { Slot = 18, ItemId = 41206, Amount = 2 });
        var satiety = Submit(55, 18);
        Age(satiety);
        Check(!ItemUseEvidence.BlocksTrainingSkill(server, true) && ItemUseEvidence.HasPending(server),
            "Known targeted satiety request is isolated from combat");
        Reply(server, slot: 18);
        Check(satiety.Outcome == ItemUseOutcome.Acknowledged && !ItemUseEvidence.HasPending(server),
            "Late satiety acknowledgement resolves its own slot");

        var mismatched = Submit(56);
        Age(mismatched);
        Check(ItemUseEvidence.BlocksTrainingSkill(server, true), "A different recipient is never allowed through the skill gate");
        Reply(server, status: 2);
        Check(mismatched.Outcome == ItemUseOutcome.Rejected, "A sole pending request can receive a native rejection");
        var first = Submit(55);
        var second = Submit(55);
        Check(ItemUseEvidence.BlocksTrainingSkill(server, true), "Fresh overlapping native requests prevent combat isolation");
        Age(first);
        Age(second);
        Check(!ItemUseEvidence.BlocksTrainingSkill(server, true),
            "Multiple stale targeted doses for this character are all isolated from combat");
        Reply(server);
        Reply(server);
        heal = Submit(55);
        Age(heal);
        Check(!Wait() && !Suppressed(), "A stale targeted heal no longer fences the return route");
        var fresh = Submit(55);
        Check(Wait() && Suppressed(), "A fresh targeted heal still fences the return route");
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
