using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Components.Scripting;
using FunSro.Core.Network;
using FunSro.Core.Network.Protocol;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Skill;
using FunSro.Core.Plugins;

namespace InstanceProbe;

internal static class MaintenanceWireProbe
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private sealed class Transport : IDisposable
    {
        public readonly Server Server = new();
        public readonly SecurityProtocol Protocol = new();
        private readonly Socket _socket;
        private readonly Socket _peer;

        public Transport()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            _socket.Connect(listener.LocalEndpoint);
            _peer = listener.AcceptSocket();
            typeof(NetBase).GetField("_socket", Hidden).SetValue(Server, _socket);
            typeof(NetBase).GetField("_protocol", Hidden).SetValue(Server, Protocol);
            typeof(SecurityProtocol).GetField("m_accepted_handshake", Hidden).SetValue(Protocol, true);
        }

        public void Dispose()
        {
            _socket.Dispose();
            _peer.Dispose();
        }
    }

    private sealed class Service : IScriptCommand
    {
        private readonly List<string> _calls;
        private readonly Func<bool> _result;
        public Service(string name, List<string> calls, Func<bool> result = null) { Name = name; _calls = calls; _result = result; }
        public string Name { get; }
        public bool IsBusy => false;
        public Dictionary<string, string> Arguments => new();
        public bool Execute(string[] arguments = null) { _calls.Add(Name); return _result?.Invoke() ?? true; }
        public void Stop() { }
    }

    private static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    private static (Player Player, Proxy Proxy) Start(Transport transport, Position position, CancellationTokenSource run)
    {
        Kernel.OfflineMode = false; // Packet admission is exercised against a loopback socket only.
        var proxy = Kernel.Proxy = new Proxy();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, transport.Server);
        var player = new Player(0) { UniqueId = 17 };
        player.State.LifeState = LifeState.Alive;
        player.State.RunSpeed = 50;
        player.SetSource(position);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        typeof(Game).GetProperty("Ready").SetValue(null, true);
        Kernel.Bot = new Bot { Running = true, TokenSource = run };
        WaypointPositions.Record(player, position, proxy, "CharacterSpawnSource");
        return (player, proxy);
    }

    private static void Dispatch(Proxy proxy, Server source, Packet packet)
    {
        packet.Lock();
        typeof(Proxy).GetMethod("HandleReceivedPacket", Hidden)
            .Invoke(proxy, new object[] { packet, PacketDestination.Client, source });
    }

    private static void RegisterHandler(string name)
    {
        var type = typeof(PacketManager).Assembly.GetTypes().Single(t => t.Name == name);
        var handler = (IPacketHandler)Activator.CreateInstance(type, nonPublic: true);
        typeof(PacketManager).GetMethod("RegisterHandler", BindingFlags.Public | BindingFlags.Static,
            null, new[] { typeof(IPacketHandler) }, null).Invoke(null, new object[] { handler });
    }

    private sealed class AdmissionFixture : IBotbase
    {
        public string Name => "FunSro.Training";
        public string Author => "Fixture";
        public string Description => Name;
        public string Title => Name;
        public string Version => "0";
        public bool Enabled { get; set; }
        public System.Windows.Forms.Control View => null;
        public Area Area { get; init; }
        public void Initialize() { }
        public void Enable() { }
        public void Disable() { }
        public void Translate() { }
        public void Start() { }
        public void Stop() { }
        public void Tick() { }
    }

    public static int PatrolLifecycle(string build, string temporaryDirectory, string scenario, bool selectTargets = false)
    {
        Kernel.UserPath = Path.GetFullPath(temporaryDirectory);
        Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("PatrolFixture");
        ProfileManager.SetSelectedProfile("PatrolFixture");
        GlobalConfig.Load();
        foreach (var key in new[] { "FunSRO.Login.AutoReconnect", "FunSRO.Login.RestartOwnedClient",
                     "FunSRO.Login.KeepReconnecting", "FunSro.General.EnableAutomatedLogin", "FunSro.General.StartBot" })
            GlobalConfig.Set(key, true);
        GlobalConfig.Set("FunSRO.Login.MaximumAttempts", 2);
        if (!selectTargets) Game.ReferenceManager = new ReferenceManager();
        RegisterHandler("EntityUpdateMovementResponse");
        RegisterHandler("EntityUpdatePositionResponse");
        RegisterHandler("ActionSkillCastResponse");
        RegisterHandler("ActionSelectResponse");
        Game.ClientType = GameClientType.Rigid;
        var general = Assembly.LoadFrom(Path.Combine(build, "Data/Plugins/FunSro.General.dll"));
        var recovery = general.GetType("FunSro.General.Components.LoginRecovery", true);
        var policy = (LoginRecoveryPolicy)recovery.GetField("Policy", Hidden).GetValue(null);
        var training = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var bundles = training.GetType("FunSro.Training.Bundle.Bundles", true);
        var movement = bundles.GetProperty("Movement").GetValue(null);
        var loop = bundles.GetProperty("Loop").GetValue(null);
        var targets = bundles.GetProperty("Target").GetValue(null);
        var attack = bundles.GetProperty("Attack").GetValue(null);
        var movementType = movement.GetType();
        void SetMovement(string name, object value) => movementType.GetField(name, Hidden).SetValue(movement, value);
        bool Hold() => (bool)movementType.GetMethod("HoldUnsettledMovement", Hidden).Invoke(movement, null);
        var bot = Kernel.Bot = new Bot();
        bot.SetBotbase(new AdmissionFixture());
        var clients = new List<Process>();
        var transports = new List<Transport>();
        var position = selectTargets ? new Position(-8350.6f, -2567.4f) { ZOffset = -432 }
            : new Position(-9262.5f, -847.8f) { ZOffset = 21.6f };
        var entities = (List<FunSro.Core.Objects.Spawn.SpawnedEntity>)typeof(SpawnManager).GetField("_entities", Hidden).GetValue(null);
        var nativeMonster = selectTargets ? Game.ReferenceManager.CharacterData.Values
            .First(record => record.CodeName.StartsWith("MOB_AR_", StringComparison.Ordinal)
                && !record.IsPandora && !record.IsDimensionPillar).ID : 0;
        if (selectTargets)
        {
            var botbase = Activator.CreateInstance(training.GetType("FunSro.Training.Bot.Botbase", true));
            botbase.GetType().GetProperty("Area").SetValue(botbase, new Area("ArabiaCoast", position, 100));
            training.GetType("FunSro.Training.Container", true).GetProperty("Bot").SetValue(null, botbase);
            typeof(SkillManager).GetMethod("Initialize", Hidden).Invoke(null, null);
            bundles.GetMethod("Reload").Invoke(null, null);
            Kernel.EnableCollisionDetection = true;
        }
        var launches = 0;
        Player player = null;
        Proxy proxy = null;
        Transport transport = null;
        var processField = typeof(ClientManager).GetField("_process", Hidden);
        var ownedField = typeof(ClientManager).GetField("_ownedIdentity", Hidden);
        var ready = typeof(Game).GetProperty("Ready");
        Process FixtureProcess()
        {
            var process = Process.Start(new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -Command Start-Sleep -Seconds 120")
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
            clients.Add(process);
            return process;
        }
        void Spawn()
        {
            var client = FixtureProcess();
            processField.SetValue(null, client);
            var identity = (OwnedClientIdentity)typeof(ClientManager).GetMethod("IdentityOf", Hidden).Invoke(null, new object[] { client });
            ownedField.SetValue(null, scenario == "close-failure" && launches == 0
                ? identity with { StartTimeUtcTicks = identity.StartTimeUtcTicks + 1 } : identity);
            transport = new Transport();
            transports.Add(transport);
            var connection = transport.Server;
            proxy = Kernel.Proxy = new Proxy();
            var currentProxy = proxy;
            typeof(Proxy).GetProperty("Server").SetValue(proxy, connection);
            typeof(Proxy).GetProperty("IsConnectedToAgentserver").SetValue(proxy, true);
            connection.Disconnected += () =>
            {
                typeof(Proxy).GetProperty("IsConnectedToAgentserver").SetValue(currentProxy, false);
                ready.SetValue(null, false);
                var autoResume = recovery.GetField("AutoResumeAllowed", Hidden);
                var saved = autoResume.GetValue(null);
                bot.Stop();
                autoResume.SetValue(null, saved);
            };
            player = new Player(0) { UniqueId = 17 };
            player.State.LifeState = LifeState.Alive;
            player.State.RunSpeed = 50;
            player.SetSource(position);
            typeof(Game).GetProperty("Player").SetValue(null, player);
            WaypointPositions.Record(player, position, proxy, "CharacterSpawnSource");
            ready.SetValue(null, true);
            policy.Advance(policy.Generation, LoginStage.Ready, Environment.TickCount64);
            bot.StartIfUnchanged(connection, bot.StopRevision);
        }
        Task<bool> Replace()
        {
            Check(clients[^1].HasExited && !clients[0].HasExited, "Verified owned exit precedes replacement and bystander survives");
            launches++;
            if (scenario == "login-failure" && launches >= 2) return Task.FromResult(false);
            Spawn();
            return Task.FromResult(true);
        }
        void TickRecovery()
        {
            typeof(LoginRecoveryPolicy).GetProperty("NextRetry").SetValue(policy, Environment.TickCount64);
            recovery.GetMethod("Tick", Hidden).Invoke(null, null);
            Check(SpinWait.SpinUntil(() => (int)recovery.GetField("_ticking", Hidden).GetValue(null) == 0, 8500),
                "Production recovery tick completed");
        }
        void Attack(uint targetId)
        {
            FunSro.Core.Objects.Spawn.SpawnedMonster Monster(uint id, Position at, LifeState life)
            {
                var monster = new FunSro.Core.Objects.Spawn.SpawnedMonster(nativeMonster) { UniqueId = id };
                monster.State.LifeState = life;
                monster.SetSource(at);
                return monster;
            }
            var nearby = new Position(position.X + 2, position.Y) { ZOffset = position.ZOffset };
            var target = Monster(targetId, nearby, LifeState.Alive);
            if (selectTargets)
            {
                entities.Clear();
                targets.GetType().GetMethod("Invoke").Invoke(targets, null);
                Check(bot.Running && Game.SelectedEntity == null && !transport.Protocol.TransferOutgoing().Any(),
                    "Empty spawn list leaves Training active without a selection request");
                entities.Add(Monster(targetId + 100, position, LifeState.Dead));
                entities.Add(Monster(targetId + 200, new Position(position.X + 250, position.Y), LifeState.Alive));
                entities.Add(target);
                var selection = Task.Run(() => targets.GetType().GetMethod("Invoke").Invoke(targets, null));
                byte[] request = null;
                Check(SpinWait.SpinUntil(() => (request = transport.Protocol.TransferOutgoing().FirstOrDefault()) != null, 1500)
                    && request[2] == 0x45 && request[3] == 0x70 && BitConverter.ToUInt32(request, 6) == targetId,
                    "Production selector requests the eligible native monster after respawn");
                using var reply = new Packet(0xB045);
                reply.WriteByte(1);
                reply.WriteUInt(targetId);
                reply.WriteBool(false);
                Dispatch(proxy, transport.Server, reply);
                Check(selection.Wait(1500) && ReferenceEquals(Game.SelectedEntity, target), "Native selection reply selects the requested monster");
                attack.GetType().GetField("_lastTick", Hidden).SetValue(attack, Kernel.TickCount - 1000);
                attack.GetType().GetMethod("Invoke").Invoke(attack, null);
            }
            else Game.SelectedEntity = target;
            Check((selectTargets || SkillManager.CastAutoAttack(trackTrainingAction: true))
                && transport.Protocol.TransferOutgoing().Any() && PacketManager.HasPendingAction(transport.Server),
                "Training sends a native attack on the current connection");
            using var accepted = new Packet(0xB070);
            accepted.WriteByte(1);
            accepted.WriteByte(1);
            accepted.WriteByte(0x30);
            accepted.WriteUInt(0);
            accepted.WriteUInt(player.UniqueId);
            accepted.WriteUInt(targetId);
            accepted.WriteUInt(0);
            accepted.WriteUInt(targetId);
            accepted.WriteByte(0);
            accepted.WriteByte(0);
            Dispatch(proxy, transport.Server, accepted);
            Check(!PacketManager.HasPendingAction(transport.Server), "Native B070 handler accepts the attack");
        }
        void UnsettledPatrol()
        {
            var goal = new Position(position.X + 8, position.Y) { ZOffset = position.ZOffset };
            var send = Task.Run(() => player.MoveTo(goal, false, bot.TokenSource.Token, "Patrol", true));
            Check(SpinWait.SpinUntil(() => transport.Protocol.TransferOutgoing().Any(), 1500), "Patrol queued on current transport");
            using var accepted = new Packet(0xB021);
            accepted.WriteUInt(player.UniqueId);
            accepted.WriteBool(true);
            accepted.WriteUShort(goal.Region.Id);
            accepted.WriteShort(goal.XOffset);
            accepted.WriteShort(goal.ZOffset);
            accepted.WriteShort(goal.YOffset);
            accepted.WriteBool(false);
            Dispatch(proxy, transport.Server, accepted);
            Check(send.Wait(1500) && send.Result, "Real dispatcher matches B021");
            player.Movement.Moving = false;
            var move = WaypointPositions.ReadMove(player, proxy, transport.Server);
            var aged = move with { Tick = Environment.TickCount64 - 18000 };
            // Advance only elapsed-time inputs. The ledger still holds the real command and receipt.
            var ledger = typeof(WaypointPositions).GetField("States", Hidden);
            if (ledger == null) throw new InvalidOperationException("Missing movement ledger");
            var state = ledger.FieldType.GetMethod("GetOrCreateValue").Invoke(ledger.GetValue(null), new object[] { player });
            state.GetType().GetField("Move").SetValue(state, aged);
            SetMovement("_optionalMove", aged);
            SetMovement("_optionalPlayer", player);
            SetMovement("_optionalRun", bot.TokenSource);
            SetMovement("_acceptedSequence", 0L);
            SetMovement("_correctionSince", 0L);
            SetMovement("_awaitingRestartStop", false);
            SetMovement("_checkedCommandSource", false);
            SetMovement("_positionCorrection", false);
            SetMovement("_resyncSince", Environment.TickCount64 - 5100);
            if (scenario is "manual-restart" or "manual-restart-recovery")
            {
                bot.StopByUser();
                var worker = (Task)typeof(Bot).GetField("_runTask", Hidden).GetValue(bot);
                Check(worker.Wait(1500), "Previous Training worker exits");
                bot.ApplyTrainingButton(false, bot.TokenSource, bot.StopRevision);
                Check(Hold() && bot.Running, "Manual Start fences the previous Patrol");
                SetMovement("_correctionSince", Environment.TickCount64 - 6000);
                Check(Hold() && bot.Running && !bot.TrainingActionsAllowed && transport.Server.IsConnected
                    && policy.Stage == LoginStage.Ready && !transport.Protocol.TransferOutgoing().Any(),
                    "Expired grace preserves the healthy connection and sends no command");
                if (scenario == "manual-restart-recovery")
                {
                    SetMovement("_correctionSince", Environment.TickCount64 - 61_000);
                    Check(Hold() && bot.DesiredTraining && !transport.Server.IsConnected
                        && policy.Stage == LoginStage.Retrying && !transport.Protocol.TransferOutgoing().Any(),
                        "Independent deadline admits owned recovery without replaying the previous Patrol");
                    return;
                }
                using var stop = new Packet(0xB023);
                stop.WriteUInt(player.UniqueId);
                stop.WriteUShort(goal.Region.Id);
                stop.WriteFloat(goal.XOffset);
                stop.WriteFloat(goal.ZOffset);
                stop.WriteFloat(goal.YOffset);
                stop.WriteShort(0);
                Dispatch(proxy, transport.Server, stop);
                Check(!Hold() && bot.Running && transport.Server.IsConnected, "Fresh server stop retires the old fence");
                Attack(41);
                return;
            }
            bot.SetTrainingActionsAllowed(true);
            if (scenario == "pending") typeof(PacketManager).GetMethod("MarkActionRequested", Hidden)
                .Invoke(null, new object[] { transport.Server });
            if (scenario == "item")
            {
                using var item = new Packet(0x704C);
                item.WriteByte(37);
                Check(PacketManager.SendObservedItemUse(item, proxy, transport.Server,
                    new AwaitCallback(_ => AwaitCallbackResult.ConditionFailed, 0xB04C), player)
                    && transport.Protocol.TransferOutgoing().Any()
                    && ItemUseEvidence.HasPending(transport.Server), "Seeded unresolved item use on loopback");
            }
            if (scenario == "return") loop.GetType().GetField("_returnBlocked", Hidden).SetValue(loop, true);
            Check(Hold() && !bot.TrainingActionsAllowed && !transport.Protocol.TransferOutgoing().Any(),
                "Unresolved Patrol closes admission without repeating the destination");
            Check(!bot.TrainingActionsAllowed, "Training item admission remains closed");
        }
        try
        {
            Kernel.OfflineMode = false;
            FixtureProcess(); // Independent bystander, never assigned to ClientManager.
            recovery.GetMethod("Configure", Hidden).Invoke(null, new object[] { (Func<Task<bool>>)Replace });
            ((System.Threading.Timer)recovery.GetField("_timer", Hidden).GetValue(null)).Change(Timeout.Infinite, Timeout.Infinite);
            recovery.GetMethod("Begin", Hidden).Invoke(null, null);
            Spawn();
            if (scenario == "return-preflight")
            {
                loop.GetType().GetMethod("WaitForReturnPreflight", Hidden).Invoke(loop, new object[] { "fixture" });
                loop.GetType().GetMethod("Start").Invoke(loop, new object[] { null });
                Check(bot.Running && bot.DesiredTraining && !bot.TrainingActionsAllowed
                    && (bool)loop.GetType().GetProperty("SuppressTraining").GetValue(loop)
                    && !transport.Protocol.TransferOutgoing().Any(),
                    "Return preflight wait preserves the mandatory route and emits no commands");
                bot.StopByUser();
                Check(!bot.DesiredTraining && !bot.Running, "Manual Stop clears intent during Return wait");
                return 0;
            }
            if (scenario == "success") Attack(31);
            UnsettledPatrol();
            if (scenario == "manual-restart") return 0;
            if (scenario == "manual-restart-recovery")
            {
                TickRecovery();
                Check(launches == 1 && policy.Stage == LoginStage.Ready && bot.Running && bot.DesiredTraining
                    && WaypointPositions.Read(player, proxy)?.Origin == "CharacterSpawnSource" && !Hold(),
                    "Owned replacement reaches Ready, clears the old fence and resumes Training");
                Attack(42);
                return 0;
            }
            if (scenario is "pending" or "item" or "return")
            {
                Check(launches == 0 && policy.Stage == LoginStage.Ready && transport.Server.IsConnected
                    && (scenario == "return" ? !bot.Running : bot.Running && bot.DesiredTraining),
                    "Pending action or mandatory Return denies disconnect");
                return 0;
            }
            if (scenario == "stop")
            {
                bot.StopByUser();
                TickRecovery();
                Check(launches == 0 && policy.Stage == LoginStage.Stopped && !clients[^1].HasExited,
                    "Manual Stop cancels owned shutdown and replacement");
                return 0;
            }
            for (var cycle = 1; cycle <= 2; cycle++)
            {
                var oldProxy = proxy;
                var oldServer = transport.Server;
                TickRecovery();
                if (scenario == "close-failure")
                {
                    Check(launches == 0 && policy.Failure == LoginFailure.UnsafeClientOwnership && !clients[^1].HasExited,
                        "Ownership failure blocks shutdown and startup");
                    return 0;
                }
                if (scenario == "login-failure" && cycle == 2)
                {
                    TickRecovery();
                    TickRecovery();
                    Check(launches == 3 && policy.Stage == LoginStage.ManualInterventionRequired && !bot.Running,
                        "Second recovery login failures exhaust the configured attempts");
                    return 0;
                }
                using var stale = new Packet(0xB023);
                stale.WriteUInt(player.UniqueId);
                stale.WriteUShort(position.Region.Id);
                stale.WriteFloat(position.XOffset);
                stale.WriteFloat(position.ZOffset);
                stale.WriteFloat(position.YOffset);
                stale.WriteShort(0);
                Dispatch(oldProxy, oldServer, stale);
                Check(launches == cycle && policy.Stage == LoginStage.Ready && bot.Running
                    && WaypointPositions.Read(player, proxy)?.Origin == "CharacterSpawnSource"
                    && !PacketManager.HasPendingAction(transport.Server) && !Hold(),
                    "Replacement reaches Ready and Auto Start with new spawn and no old movement fence");
                bot.SetTrainingActionsAllowed(true);
                Check(bot.TrainingActionsAllowed, "Replacement Training admission opens");
                if (scenario == "success") Attack((uint)(31 + cycle));
                typeof(Bot).GetField("_lastPatrolRecoveryTick", Hidden).SetValue(bot, Environment.TickCount64 - 61000);
                UnsettledPatrol();
            }
            Check(launches == 2 && bot.Running && bot.DesiredTraining
                && policy.Stage == LoginStage.Ready && transport.Server.IsConnected,
                "Third unresolved Patrol waits without disconnecting or dropping training intent");
            var cooldownField = typeof(Bot).GetField("_lastPatrolRecoveryTick", Hidden);
            var admittedAt = (long)cooldownField.GetValue(bot);
            SetMovement("_patrolRecoveryRetryAt", Environment.TickCount64 - 1);
            Check(Hold() && (long)cooldownField.GetValue(bot) == admittedAt
                && bot.PatrolRecoveryRetryAt(bot.TokenSource, transport.Server) == admittedAt + 300000
                && !transport.Protocol.TransferOutgoing().Any(),
                "Waiting reevaluation preserves the original cooldown deadline and sends no command");
            typeof(Bot).GetField("_lastPatrolRecoveryTick", Hidden).SetValue(bot, Environment.TickCount64 - 301000);
            SetMovement("_patrolRecoveryRetryAt", Environment.TickCount64 - 1);
            Check(Hold() && !transport.Protocol.TransferOutgoing().Any(), "Expired cooldown permits recovery without replay");
            TickRecovery();
            Check(launches == 3 && policy.Stage == LoginStage.Ready && bot.Running && !Hold(),
                "Training resumes on a fresh spawn after the cooldown");
            Attack(34);
            var stoppedRun = bot.TokenSource;
            var previousRevision = bot.StopRevision;
            bot.StopByUser();
            bot.StartIfUnchanged(transport.Server, previousRevision);
            Check(stoppedRun.IsCancellationRequested && !bot.DesiredTraining && !bot.Running,
                "Delayed Auto Start cannot restart after manual Stop");
            return 0;
        }
        finally
        {
            bot.Stop();
            foreach (var connection in transports) connection.Dispose();
            foreach (var client in clients)
            {
                if (!client.HasExited) client.Kill();
                client.Dispose();
            }
        }
    }

    public static int Buff()
    {
        var camp = new Area("sector crossing", new Position(20815, 1616, 225, 0), 100);
        var patrolGoal = new Position(-10572f, -2153.6f);
        Check(patrolGoal.Region.Id == 20559 && camp.ContainsTrainingPosition(patrolGoal),
            "Recorded adjacent-sector Patrol destination remains in the training circle");
        Check(!camp.ContainsTrainingPosition(new Position(-10572f, -2253.6f))
            && !camp.ContainsTrainingPosition(new Position(0x8050, 1616, 225, 0)),
            "Out-of-radius and dungeon positions do not qualify");
        Game.ReferenceManager = new ReferenceManager();
        Game.ReferenceManager.SkillData[123] = new RefSkill
        {
            Basic_Code = "SKILL_FIXTURE", UI_SkillName = "SKILL_FIXTURE", ReqCommon_Mastery1 = 1,
            Basic_Activity = 1, TargetGroup_Self = true,
            Action_CastingTime = 3000
        };
        RegisterHandler("ActionSkillCastResponse");
        RegisterHandler("ActionBuffAddResponse");
        RegisterHandler("ActionCommandStateResponse");
        using var a = new Transport();
        using var b = new Transport();
        using var run = new CancellationTokenSource();
        var (player, proxy) = Start(a, patrolGoal, run);
        player.Skills = new Skills { KnownSkills = new List<SkillInfo>() };
        Kernel.Bot.SetBotbase(new AdmissionFixture { Area = camp });
        var skill = new SkillInfo(123, 0);
        var submissions = 0;
        Task<bool> Send() => Task.Run(() => SkillManager.TryCastBuff(skill,
            submitted: () => Interlocked.Increment(ref submissions), cancellation: run.Token));
        void WaitForSend(Transport transport)
        {
            Check(SpinWait.SpinUntil(() => transport.Protocol.TransferOutgoing().Any(), 1500)
                && PacketManager.HasPendingAction(transport.Server), "Buff submitted with pending admission");
        }
        void Reject(Transport transport)
        {
            using var packet = new Packet(0xB070);
            packet.WriteByte(0);
            packet.WriteByte(5);
            Dispatch(proxy, transport.Server, packet);
        }
        var rejected = Send();
        WaitForSend(a);
        Reject(a);
        Check(rejected.Wait(1500) && !rejected.Result && !PacketManager.HasPendingAction(a.Server)
            && PacketManager.IsSkillDeferred(skill.Id) && player.State.ActiveBuffs.Count == 0,
            "B070 rejection releases A, defers skill, and registers no buff");

        Check(!SkillManager.TryCastBuff(skill, submitted: () => Interlocked.Increment(ref submissions),
            cancellation: run.Token) && !a.Protocol.TransferOutgoing().Any() && submissions == 1,
            "Deferred buff cannot immediately resubmit or publish Buffing");
        Check(SpinWait.SpinUntil(() => !PacketManager.IsSkillDeferred(skill.Id), 3500), "Native retry window expires");
        Game.ClientType = GameClientType.Rigid;
        Game.ReferenceManager.ItemData[41194] = new RefObjItem
        {
            TypeID2 = 3, TypeID3 = 1, TypeID4 = 4, Param2 = 1, CodeName = "ITEM_PET2_GOODS_HP_POTION_A_07"
        };
        using var bag = new Packet(0);
        bag.WriteByte(96);
        bag.WriteByte(0);
        bag.Lock();
        player.Inventory = new CharacterInventory(bag);
        player.Inventory.Add(new InventoryItem { Slot = 20, ItemId = 41194, Amount = 10 });
        player.Fellow = new FunSro.Core.Objects.Cos.Fellow { UniqueId = 55 };
        using var dose = new Packet(0x704C);
        dose.WriteByte(20);
        dose.WriteUInt(0);
        dose.WriteUInt(55);
        dose.Lock();
        ItemUseEvidence.Request(a.Server, dose);
        typeof(ItemUseEvidence.Attempt).GetProperty("SubmittedTick")
            .SetValue(ItemUseEvidence.For(dose), Environment.TickCount64 - 11000);
        player.Fellow = null;
        var accepted = Send();
        WaitForSend(a);
        using (var registration = new Packet(0xB0BD))
        {
            registration.WriteUInt(player.UniqueId);
            registration.WriteUInt(skill.Id);
            registration.WriteUInt(1);
            Dispatch(proxy, a.Server, registration);
        }
        Check(accepted.Wait(1500) && accepted.Result && player.State.ActiveBuffs.Exists(active => active.Id == skill.Id)
            && ItemUseEvidence.HasPending(a.Server), "Cross-sector buff registers without clearing the stale Fellow request");
        PacketManager.ObserveActionResponse(a.Server, ended: true);
        using (var attack = new Packet(0x7074))
        {
            attack.WriteByte(1);
            attack.WriteByte(4);
            attack.WriteUInt(124);
            Check(PacketManager.TrySendSkillAction(attack, 124, 90, 1000)
                && a.Protocol.TransferOutgoing().Any(), "Combat is admitted after buff settlement in the adjacent sector");
        }
        PacketManager.ObserveActionResponse(a.Server, ended: true);
        player.State.ActiveBuffs.Clear();
        var interrupted = Send();
        WaitForSend(a);
        a.Server.Disconnect();
        typeof(Proxy).GetProperty("Server").SetValue(proxy, b.Server);
        Check(interrupted.Wait(1500) && !interrupted.Result, "Disconnect cancels A's wait");
        var replacement = Send();
        WaitForSend(b);
        Reject(a);
        using (var oldRegistration = new Packet(0xB0BD))
        {
            oldRegistration.WriteUInt(player.UniqueId);
            oldRegistration.WriteUInt(skill.Id);
            oldRegistration.WriteUInt(1);
            Dispatch(proxy, a.Server, oldRegistration);
        }
        Check(PacketManager.HasPendingAction(b.Server) && !replacement.IsCompleted && player.State.ActiveBuffs.Count == 0,
            "Late rejection and registration from A leave B unchanged");
        Kernel.Bot.StopByUser();
        Check(replacement.Wait(1500) && !replacement.Result && PacketManager.HasPendingAction(b.Server),
            "Manual Stop cancels the wait while the unknown action remains fenced");
        return 0;
    }

    public static int TrainingCancellation()
    {
        Game.ReferenceManager = new ReferenceManager();
        RegisterHandler("ActionCommandStateResponse");
        using var active = new Transport();
        using var retired = new Transport();
        using var run = new CancellationTokenSource();
        var (player, proxy) = Start(active, new Position(0, 0), run);
        player.InAction = true;
        Check(PacketManager.RequestTrainingCancellation(active.Server, player, run.Token), "One native cancel admitted");
        Check(PacketManager.AwaitingTrainingCancellation() && PacketManager.HasPendingAction(active.Server),
            "Movement and attacks remain fenced");
        Check(!PacketManager.RequestTrainingCancellation(active.Server, player, run.Token), "Target changes cannot send a second cancel");
        void Exit(Server owner, byte state, byte recurring)
        {
            using var packet = new Packet(0xB074);
            packet.WriteByte(state);
            packet.WriteByte(recurring);
            Dispatch(proxy, owner, packet);
        }
        Exit(retired.Server, 2, 0);
        Exit(active.Server, 1, 1);
        Check(PacketManager.AwaitingTrainingCancellation(), "Retired connection and recurring action do not release cancellation");
        Thread.Sleep(3000);
        Check(Kernel.Bot.Running && PacketManager.AwaitingTrainingCancellation(), "Three-second delay holds the current run");
        Exit(active.Server, 2, 0);
        Check(!player.InAction && !PacketManager.HasPendingAction(active.Server)
            && !PacketManager.AwaitingTrainingCancellation(), "Matching B074 exit releases the fence");
        player.InAction = true;
        Check(PacketManager.RequestTrainingCancellation(active.Server, player, run.Token), "Next action can be cancelled after settlement");
        run.Cancel();
        Exit(active.Server, 2, 0);
        Check(!PacketManager.RequestTrainingCancellation(active.Server, player, run.Token),
            "Cancellation completion does not override manual Stop");
        return 0;
    }

    public static int TownResume()
    {
        Game.ReferenceManager = new ReferenceManager();
        using var transport = new Transport();
        using var run = new CancellationTokenSource();
        Start(transport, new Position(0, 0), run);
        var calls = new List<string>();
        var moveResolved = false;
        typeof(ScriptManager).GetProperty("CommandHandlers").SetValue(null, new List<IScriptCommand>
        {
            new Service("buy", calls),
            new Service("move", calls, () => moveResolved),
            new Service("store", calls),
            new Service("repair", calls)
        });
        var script = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(script, new[] { "buy", "move", "store", "repair" });
            ScriptManager.Load(script);
            ScriptManager.RunTownScript(0);
            Check(!ScriptManager.LastRunSucceeded && calls.SequenceEqual(new[] { "buy", "move" }), "Checkpoint retains pre-storage progress");
            ScriptManager.Load(script);
            Kernel.Bot.Running = false;
            ScriptManager.RunTownScript(0);
            Check(calls.Count == 2, "Stopped bot cannot resume");
            Kernel.Bot.Running = true;
            moveResolved = true;
            File.AppendAllText(script, "# changed\n");
            ScriptManager.Load(script);
            ScriptManager.RunTownScript(0);
            Check(calls.Count == 2 && !ScriptManager.LastRunSucceeded, "Changed script cannot replay services");
            File.WriteAllLines(script, new[] { "buy", "move", "store", "repair" });
            ScriptManager.Load(script);
            ScriptManager.RunTownScript(0);
            Check(ScriptManager.LastRunSucceeded && calls.SequenceEqual(new[] { "buy", "move", "move", "store", "repair" }),
                "Resume preserves remaining order and does not repeat purchase");
            var unresolvedScript = script + ".unresolved";
            try
            {
                ScriptManager.CommandHandlers.Add(new Service("sell", calls, () => false));
                File.WriteAllLines(unresolvedScript, new[] { "sell", "repair" });
                ScriptManager.Load(unresolvedScript);
                ScriptManager.RunTownScript(0);
                ScriptManager.Load(unresolvedScript);
                ScriptManager.RunTownScript(0);
                Check(!ScriptManager.LastRunSucceeded && calls.Count(call => call == "sell") == 1,
                    "An unresolved sale is never repeated");
            }
            finally { File.Delete(unresolvedScript); }
            return 0;
        }
        finally { File.Delete(script); }
    }

    public static int StorageSkip()
    {
        Game.ReferenceManager = new ReferenceManager();
        Game.ClientType = GameClientType.Rigid;
        Game.ReferenceManager.ItemData.Add(1, new RefObjItem { CodeName = "ITEM_RARE", Rarity = ObjectRarity.ClassC });
        ShoppingManager.StoreFilter = new List<string> { "ITEM_RARE" };
        ShoppingManager.StorePetItems = true;

        foreach (var hasItems in new[] { false, true })
        {
            using var transport = new Transport();
            using var run = new CancellationTokenSource();
            var (player, _) = Start(transport, new Position(0, 0), run);
            using var inventory = new Packet(0);
            inventory.WriteByte(40);
            inventory.WriteByte(0);
            inventory.Lock();
            player.Inventory = new CharacterInventory(inventory);
            player.AbilityPet = new FunSro.Core.Objects.Cos.Ability { Inventory = new InventoryItemCollection(20) };
            if (hasItems)
            {
                player.Inventory.Add(new InventoryItem { ItemId = 1, Slot = 13 });
                player.AbilityPet.Inventory.Add(new InventoryItem { ItemId = 42, Slot = 0 });
                player.AbilityPet.Inventory.Add(new InventoryItem { ItemId = 1, Slot = 1 });
            }

            var calls = new List<string>();
            var store = typeof(ScriptManager).Assembly.GetTypes().Single(t => t.Name == "StoreScriptCommand");
            typeof(ScriptManager).GetProperty("CommandHandlers").SetValue(null, new List<IScriptCommand>
            {
                (IScriptCommand)Activator.CreateInstance(store, nonPublic: true),
                new Service("next", calls)
            });
            ScriptManager.Load(new[] { "store NPC_SD_M_AREA_WAREHOUSE", "next" });
            ScriptManager.RunTownScript(0);
            Check(ScriptManager.LastRunSucceeded && calls.SequenceEqual(new[] { "next" }),
                hasItems ? "Rare and unidentified items excluded; next command runs once" : "Empty inventories continue town script");
            Check(!transport.Protocol.TransferOutgoing().Any(), "No NPC selection, inventory transfer or sort sent");
        }
        return 0;
    }

    public static int OrdinaryReturn()
    {
        Game.ReferenceManager = new ReferenceManager();
        Game.ClientType = GameClientType.Rigid;
        foreach (var (id, name, kind) in new[] {
            (61u, "ITEM_ETC_SCROLL_RETURN_01", (byte)1),
            (2199u, "ITEM_ETC_SCROLL_RETURN_03", (byte)1),
            (3795u, "ITEM_MALL_REVERSE_RETURN_SCROLL", (byte)3) })
            Game.ReferenceManager.ItemData.Add(id, new RefObjItem
            { CodeName = name, TypeID1 = 3, TypeID2 = 3, TypeID3 = 3, TypeID4 = kind });

        foreach (var scenario in new[] { "ordinary", "instant", "reverse", "mixed", "empty", "reject", "delay", "reconnect" })
        {
            using var transport = new Transport();
            using var replacement = new Transport();
            using var run = new CancellationTokenSource();
            var (player, proxy) = Start(transport, new Position(0, 0), run);
            Kernel.Bot = null;
            using var inventory = new Packet(0);
            inventory.WriteByte(40);
            inventory.WriteByte(0);
            inventory.Lock();
            player.Inventory = new CharacterInventory(inventory);
            if (scenario is "instant" or "mixed") player.Inventory.Add(new InventoryItem { ItemId = 2199, Slot = 13, Amount = 2 });
            if (scenario is "reverse" or "mixed") player.Inventory.Add(new InventoryItem { ItemId = 3795, Slot = 14, Amount = 2 });
            if (scenario is "instant" or "reverse" or "empty")
            {
                Check(!player.UseReturnScroll() && !transport.Protocol.TransferOutgoing().Any(), scenario + " sends no request");
                continue;
            }

            var ordinary = new InventoryItem { ItemId = 61, Slot = 15, Amount = 2 };
            player.Inventory.Add(ordinary);
            if (scenario == "mixed")
            {
                player.Inventory.RemoveAt(15);
                var guardedUse = typeof(InventoryItem).GetMethods(Hidden).Single(method =>
                    method.Name == "Use" && method.GetParameters().Length == 4);
                Func<bool> stillInSelectedSlot = () => ReferenceEquals(player.Inventory.GetItemAt(15), ordinary);
                Check(!(bool)guardedUse.Invoke(ordinary, new object[] { run.Token, stillInSelectedSlot, null, (byte)15 })
                    && !ItemUseEvidence.HasPending(transport.Server), "Stale selected slot is rejected before wire submission");
                player.Inventory.Add(ordinary);
            }
            var operation = Task.Run(player.UseReturnScroll);
            Check(SpinWait.SpinUntil(() => ItemUseEvidence.HasPending(transport.Server), 1000)
                && ItemUseEvidence.DescribePending(transport.Server).Contains("slot=15; item=61"), scenario + " submits only ordinary slot");
            using var response = new Packet(0xB04C);
            if (scenario == "reject") response.WriteByte(2);
            else response.WriteBytes(new byte[] { 1, 15, 1, 0 });
            if (scenario == "delay")
                Check(operation.Wait(1500) && !operation.Result && ItemUseEvidence.HasPending(transport.Server)
                    && !player.UseReturnScroll(), "No success or repeat while Return acknowledgement is delayed");
            if (scenario == "reconnect")
                typeof(Proxy).GetProperty("Server").SetValue(proxy, replacement.Server);
            Dispatch(proxy, transport.Server, response);
            Check(operation.Wait(1500) && operation.Result == (scenario is "ordinary" or "mixed"), scenario + " yields expected result");
            if (scenario == "delay")
                Check(!ItemUseEvidence.HasPending(transport.Server), "Late receipt settles the original request");
        }
        return 0;
    }

    public static int TownReceipts()
    {
        var match = typeof(ShoppingManager).GetMethod("MatchDepositReceipt", Hidden);
        var deposit = FunSro.Core.Objects.Inventory.InventoryOperation.SP_DEPOSIT_ITEM;
        AwaitCallbackResult Match(params byte[] bytes)
        {
            using var packet = new Packet(0xB034);
            packet.WriteBytes(bytes);
            packet.Lock();
            return (AwaitCallbackResult)match.Invoke(null, new object[] { packet, deposit, (byte)13, (byte)10 });
        }

        Check(Match(1, 2, 13, 10) == AwaitCallbackResult.Success, "Matching storage receipt");
        Check(Match(1, 8, 13, 10) == AwaitCallbackResult.ConditionFailed, "Unrelated purchase ignored");
        Check(Match(1, 2, 14, 10) == AwaitCallbackResult.ConditionFailed, "Wrong source slot ignored");
        Check(Match(1, 2, 13, 11) == AwaitCallbackResult.ConditionFailed, "Wrong destination slot ignored");
        Check(Match(2, 2) == AwaitCallbackResult.ConditionFailed, "Rejection cannot complete storage");
        Check(Match(1, 2, 13) == AwaitCallbackResult.ConditionFailed, "Truncated receipt cannot complete storage");
        var petMatch = typeof(FunSro.Core.Objects.Cos.Ability).GetMethod("MatchPlayerTransfer", Hidden);
        AwaitCallbackResult Pet(uint uid, byte source, byte destination)
        {
            using var packet = new Packet(0xB034);
            packet.WriteByte(1);
            packet.WriteByte(26);
            packet.WriteUInt(uid);
            packet.WriteByte(source);
            packet.WriteByte(destination);
            packet.Lock();
            return (AwaitCallbackResult)petMatch.Invoke(null, new object[] { packet, (uint)10, (byte)1, (byte)13 });
        }
        Check(Pet(10, 1, 13) == AwaitCallbackResult.Success, "Pet transfer matches entity and both slots");
        Check(Pet(11, 1, 13) == AwaitCallbackResult.ConditionFailed, "Other pet cannot confirm transfer");
        Check(Pet(10, 1, 14) == AwaitCallbackResult.ConditionFailed, "Other player slot cannot confirm transfer");
        var dialogue = typeof(ShoppingManager).GetMethod("MatchDialogue", Hidden);
        AwaitCallbackResult Dialogue(params byte[] bytes)
        {
            using var packet = new Packet(0xB046);
            packet.WriteBytes(bytes);
            packet.Lock();
            return (AwaitCallbackResult)dialogue.Invoke(null, new object[] { packet, (byte)TalkOption.Storage });
        }
        Check(Dialogue(1, 3) == AwaitCallbackResult.Success, "Successful warehouse dialogue with the storage option");
        Check(Dialogue(1, 4) == AwaitCallbackResult.ConditionFailed, "Repair dialogue cannot unlock storage");
        Check(Dialogue(1, 13) == AwaitCallbackResult.ConditionFailed, "Unrelated dialogue ignored");
        Check(Dialogue(2, 3) == AwaitCallbackResult.ConditionFailed, "Rejected dialogue cannot unlock storage");

        Game.ReferenceManager = new ReferenceManager();
        const uint smithId = 80001;
        const string smithCode = "NPC_FIXTURE_SMITH";
        Game.ReferenceManager.CharacterData.Add(smithId, new RefObjChar { CodeName = smithCode });
        ShoppingManager.RepairGear = true;
        using var stale = new Transport();
        foreach (var confirmed in new[] { true, false })
        {
            using var transport = new Transport();
            using var run = new CancellationTokenSource();
            var (_, proxy) = Start(transport, new Position(0, 0), run);
            Game.SelectedEntity = new FunSro.Core.Objects.Spawn.SpawnedNpcNpc(smithId) { UniqueId = 90001 };
            var work = Task.Run(() => ShoppingManager.RepairItems(smithCode));
            Check(SpinWait.SpinUntil(() => transport.Protocol.TransferOutgoing().Any(), 1500),
                "Repair submits a production request");
            using var wrongOwner = new Packet(0xB03E);
            wrongOwner.WriteByte(1);
            Dispatch(proxy, stale.Server, wrongOwner);
            Check(!work.Wait(150), "Retired connection cannot confirm repair");

            using var response = new Packet(0xB03E);
            response.WriteByte(confirmed ? (byte)1 : (byte)2);
            Dispatch(proxy, transport.Server, response);
            Check(work.Wait(11000) && work.Result == confirmed,
                confirmed ? "Current B03E confirms repair" : "Rejected repair blocks the script");
            if (!confirmed)
                Check(!ShoppingManager.RepairItems(smithCode) && !transport.Protocol.TransferOutgoing().Any(),
                    "Unconfirmed repair cannot be submitted twice");
        }
        RegisterHandler("InventoryOperationResponse");
        Game.ReferenceManager.CharacterData.Add(80002, new RefObjChar { CodeName = "NPC_FIXTURE_WAREHOUSE" });
        using var storageTransport = new Transport();
        using var storageRun = new CancellationTokenSource();
        var (player, storageProxy) = Start(storageTransport, new Position(0, 0), storageRun);
        var npc = new FunSro.Core.Objects.Spawn.SpawnedNpcNpc(80002) { UniqueId = 90002 };
        Game.SelectedEntity = npc;
        using var emptyInventory = new Packet(0);
        emptyInventory.WriteByte(40);
        emptyInventory.WriteByte(0);
        emptyInventory.Lock();
        player.Inventory = new CharacterInventory(emptyInventory);
        player.Storage = new FunSro.Core.Objects.Inventory.Storage();
        var item = new InventoryItem { Slot = 13, ItemId = 1 };
        Game.ReferenceManager.ItemData.Add(1, new RefObjItem { CodeName = "ITEM_FIXTURE", NameStrID = "SN_FIXTURE" });
        player.Inventory.Add(item);
        var store = typeof(ShoppingManager).GetMethod("StoreItem", Hidden);
        var transfer = Task.Run(() => (bool)store.Invoke(null, new object[] { item, npc, storageTransport.Server }));
        Check(SpinWait.SpinUntil(() => storageTransport.Protocol.TransferOutgoing().Any(), 1500),
            "Storage submits a production request");
        using var depositResponse = new Packet(0xB034);
        depositResponse.WriteBytes(new byte[] { 1, 2, 13, 0 });
        Dispatch(storageProxy, storageTransport.Server, depositResponse);
        Check(transfer.Wait(1500) && transfer.Result && player.Inventory.GetItemAt(13) == null
            && ReferenceEquals(player.Storage.GetItemAt(0), item), "Dispatch confirms both storage slots");
        return 0;
    }

    public static int Town(string build)
    {
        RegisterHandler("EntityUpdateMovementResponse");
        RegisterHandler("EntityUpdatePositionResponse");
        RegisterHandler("EntitySourcePositionUpdate");
        var training = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var loop = training.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        var plan = loop.GetMethod("TryPrepareTownEntry", Hidden);
        var start = new Position(-16639.991425f, -332.66381f) { ZOffset = 863.3252f };
        var recorded = File.ReadAllLines(Path.Combine(build, "Data/Scripts/Towns/23088.rbs"));
        var prefix = recorded.TakeWhile(line => WalkRoutePlan.TryReadMove(line, out _)).Take(1);
        var script = new[] { "move 722 1580 863 48 90" }.Concat(prefix).Concat(new[] { "buy", "repair", "store" }).ToArray();
        object[] args = { script, start, start, null, 0 };
        Check((bool)plan.Invoke(null, args) && (int)args[4] > 0, "Town planner selected a connector");
        var steps = (int)args[4];
        var moveType = typeof(ScriptManager).Assembly.GetTypes().Single(t => t.Name == "MoveScriptCommand");
        typeof(ScriptManager).GetProperty("CommandHandlers").SetValue(null, new List<IScriptCommand>
        {
            (IScriptCommand)Activator.CreateInstance(moveType, nonPublic: true)
        });
        using (var atWaypoint = new Transport())
        using (var atWaypointRun = new CancellationTokenSource())
        {
            WalkRoutePlan.TryReadMove(prefix.Single(), out var waypoint);
            Start(atWaypoint, waypoint, atWaypointRun);
            var reached = new List<string>();
            ScriptManager.CommandHandlers.Add(new Service("buy", reached));
            ScriptManager.Load(prefix.Concat(new[] { "buy" }).ToArray());
            ScriptManager.RunTownScript(0);
            Check(ScriptManager.LastRunSucceeded && reached.SequenceEqual(new[] { "buy" })
                && !atWaypoint.Protocol.TransferOutgoing().Any(),
                "Trusted spawn already at the waypoint advances without a zero-length 7021");
        }
        foreach (var scenario in new[] { "town-body", "arrival", "missing", "off-goal", "region", "manual-stop" })
        {
            using var transport = new Transport();
            using var run = new CancellationTokenSource();
            var (player, proxy) = Start(transport, start, run);
            var services = new List<string>();
            ScriptManager.CommandHandlers.RemoveAll(command => command.Name != "move");
            ScriptManager.CommandHandlers.AddRange(new[] { "buy", "repair", "store" }.Select(name => new Service(name, services)));
            var path = Path.GetTempFileName();
            File.WriteAllLines(path, scenario == "town-body"
                ? prefix.Concat(new[] { "buy", "repair", "store" }) : script);
            var execution = Task.Run(() =>
            {
                try
                {
                    var prepare = loop.GetMethod("PrepareTownScript", Hidden);
                    object[] preparation = { path, 0 };
                    if (!(bool)prepare.Invoke(null, preparation)) throw new InvalidOperationException("Town preparation refused");
                    ScriptManager.RunTownScript((int)preparation[1]);
                }
                finally { File.Delete(path); }
            });
            long generation = 0;
            for (var index = 0; index < (scenario == "town-body" ? 1 : steps); index++)
            {
                WaypointPositions.MoveAttempt move = null;
                Check(SpinWait.SpinUntil(() => (move = WaypointPositions.ReadMove(player, proxy, transport.Server))
                    ?.Generation > generation || execution.IsCompleted, 2000) && !execution.IsCompleted
                    && SpinWait.SpinUntil(() => transport.Protocol.TransferOutgoing().Any(), 1500),
                    scenario + " dispatches a real movement request");
                generation = move.Generation;
                var goal = move.Goal;
                if (scenario == "missing") break;
                using var acceptance = new Packet(0xB021);
                acceptance.WriteUInt(player.UniqueId);
                acceptance.WriteBool(true);
                acceptance.WriteUShort(goal.Region.Id);
                acceptance.WriteShort(goal.XOffset);
                acceptance.WriteShort(goal.ZOffset);
                acceptance.WriteShort(goal.YOffset);
                acceptance.WriteBool(false);
                Dispatch(proxy, transport.Server, acceptance);
                Check(!SpinWait.SpinUntil(() => execution.IsCompleted || services.Count != 0
                    || WaypointPositions.ReadMove(player, proxy, transport.Server)?.Generation != generation, 150),
                    scenario == "town-body" ? "B021 alone cannot advance the town script body" : "B021 alone cannot advance the connector");
                if (scenario == "manual-stop") { Kernel.Bot.StopByUser(); break; }
                var stopAt = scenario == "off-goal" ? new Position(goal.X + 6, goal.Y) { ZOffset = goal.ZOffset }
                    : scenario == "region" ? new Position(goal.X + 192, goal.Y) { ZOffset = goal.ZOffset } : goal;
                var useCorrection = scenario == "town-body";
                using var stopped = new Packet(useCorrection ? (ushort)0x3028 : (ushort)0xB023);
                if (!useCorrection) stopped.WriteUInt(player.UniqueId);
                stopped.WriteUShort(stopAt.Region.Id);
                stopped.WriteFloat(stopAt.XOffset);
                stopped.WriteFloat(stopAt.ZOffset);
                stopped.WriteFloat(stopAt.YOffset);
                stopped.WriteShort(0);
                if (useCorrection) stopped.WriteUInt(player.UniqueId);
                Dispatch(proxy, transport.Server, stopped);
                if (scenario is not ("arrival" or "town-body")) break;
            }
            Check(execution.Wait(7000), scenario + " finishes within its bounded wait");
            Check(scenario is "arrival" or "town-body"
                ? ScriptManager.LastRunSucceeded && services.SequenceEqual(new[] { "buy", "repair", "store" })
                : !ScriptManager.LastRunSucceeded && services.Count == 0
                    && WaypointPositions.ReadMove(player, proxy, transport.Server)?.Generation == generation,
                scenario + " preserves service order or halts without a second move");
            Check(!transport.Protocol.TransferOutgoing().Any(), scenario + " emits no extra movement or stop packet");
            if (scenario is "missing" or "manual-stop")
            {
                using var restart = new CancellationTokenSource();
                Kernel.Bot = new Bot { Running = true, TokenSource = restart };
                var movement = training.GetType("FunSro.Training.Bundle.Movement.MovementBundle", true);
                Check((bool)movement.GetMethod("HoldUnsettledMovement", Hidden)
                    .Invoke(Activator.CreateInstance(movement, nonPublic: true), null) && restart.IsCancellationRequested,
                    "Restart preserves the unresolved town movement fence");
            }
        }
        return 0;
    }

    public static int TownReturn(string build)
    {
        RegisterHandler("EntityUpdateMovementResponse");
        RegisterHandler("EntityUpdatePositionResponse");
        RegisterHandler("ActionSelectResponse");
        RegisterHandler("ActionSkillCastResponse");
        var training = Assembly.LoadFrom(Path.Combine(build, "Data/Bots/FunSro.Training.dll"));
        var loopType = training.GetType("FunSro.Training.Bundle.Loop.LoopBundle", true);
        var loop = Activator.CreateInstance(loopType, nonPublic: true);
        var moveType = typeof(ScriptManager).Assembly.GetTypes().Single(t => t.Name == "MoveScriptCommand");
        var calls = new List<string>();
        typeof(ScriptManager).GetProperty("CommandHandlers").SetValue(null, new List<IScriptCommand>
        {
            (IScriptCommand)Activator.CreateInstance(moveType, nonPublic: true),
            new Service("repair", calls), new Service("buy", calls), new Service("store", calls)
        });
        var start = new Position(-16639.991425f, -332.66381f) { ZOffset = 863.3252f };
        var original = File.ReadLines(Path.Combine(build, "Data/Scripts/Towns/23088.rbs")).First();
        WalkRoutePlan.TryReadMove(original, out var entry);
        var camp = new Position(start.X, start.Y) { ZOffset = start.ZOffset };
        var pathfinder = training.GetType("FunSro.Training.Bundle.Loop.AutoRoutePathfinder", true);
        var plan = pathfinder.GetMethod("TryBuildLocal", Hidden);
        object[] routeArgs = { entry, camp, null, null, false, 2f };
        Check((bool)plan.Invoke(null, routeArgs), "Native NavMesh validates the fixture walkback");
        var format = pathfinder.GetMethod("ToMoveCommand");
        var walk = Path.GetTempFileName();
        var townDirectory = Path.Combine(ScriptManager.InitialDirectory, "Towns");
        Directory.CreateDirectory(townDirectory);
        var town = Path.Combine(townDirectory, "23088.rbs");
        using var transport = new Transport();
        using var run = new CancellationTokenSource();
        var (player, proxy) = Start(transport, start, run);
        Kernel.Bot.SetBotbase(new AdmissionFixture { Area = new Area("TownReturnFixture", camp, 3) });
        var config = Activator.CreateInstance(training.GetType("FunSro.Training.Bundle.Loop.LoopConfig", true));
        config.GetType().GetProperty("WalkScript").SetValue(config, walk);
        loopType.GetProperty("Config").SetValue(loop, config);
        loopType.GetField("_returnReason", Hidden).SetValue(loop, "InventoryFull");
        var createdTown = false;
        try
        {
            using (var writer = new StreamWriter(new FileStream(town, FileMode.CreateNew)))
            {
                createdTown = true;
                foreach (var line in new[] { "move 722 1580 863 48 90", original, "repair", "buy", "store" })
                    writer.WriteLine(line);
            }
            File.WriteAllLines(walk, ((List<Position>)routeArgs[2]).Select(point => (string)format.Invoke(null, new object[] { point })));
            var task = Task.Run(() => loopType.GetMethod("CheckForTownScript").Invoke(loop, null));
            long generation = 0;
            while (!task.IsCompleted)
            {
                WaypointPositions.MoveAttempt move = null;
                Check(SpinWait.SpinUntil(() => task.IsCompleted ||
                    (move = WaypointPositions.ReadMove(player, proxy, transport.Server))?.Generation > generation, 3500),
                    "Return progresses to the next movement or completes");
                if (task.IsCompleted) break;
                generation = move.Generation;
                var goal = move.Goal;
                Check(SpinWait.SpinUntil(() => transport.Protocol.TransferOutgoing().Any(), 1500), "Return emits native movement");
                using var accepted = new Packet(0xB021);
                accepted.WriteUInt(player.UniqueId);
                accepted.WriteBool(true);
                accepted.WriteUShort(goal.Region.Id);
                accepted.WriteShort(goal.XOffset);
                accepted.WriteShort(goal.ZOffset);
                accepted.WriteShort(goal.YOffset);
                accepted.WriteBool(false);
                Dispatch(proxy, transport.Server, accepted);
                using var stopped = new Packet(0xB023);
                stopped.WriteUInt(player.UniqueId);
                stopped.WriteUShort(goal.Region.Id);
                stopped.WriteFloat(goal.XOffset);
                stopped.WriteFloat(goal.ZOffset);
                stopped.WriteFloat(goal.YOffset);
                stopped.WriteShort(0);
                Dispatch(proxy, transport.Server, stopped);
            }
            task.GetAwaiter().GetResult();
            Check(calls.SequenceEqual(new[] { "repair", "buy", "store" }) && ScriptManager.LastRunSucceeded
                && player.Position.DistanceTo(camp) <= 3 && Kernel.Bot.Running
                && loopType.GetField("_returnReason", Hidden).GetValue(loop) == null,
                "Town services run once in order and walkback clears mandatory Return at the fixture camp");
            var bundles = training.GetType("FunSro.Training.Bundle.Bundles", true);
            var botbase = Activator.CreateInstance(training.GetType("FunSro.Training.Bot.Botbase", true));
            botbase.GetType().GetProperty("Area").SetValue(botbase, Kernel.Bot.Botbase.Area);
            training.GetType("FunSro.Training.Container", true).GetProperty("Bot").SetValue(null, botbase);
            typeof(SkillManager).GetMethod("Initialize", Hidden).Invoke(null, null);
            bundles.GetMethod("Reload").Invoke(null, null);
            var record = Game.ReferenceManager.CharacterData.Values.First(r =>
                r.CodeName.StartsWith("MOB_AR_", StringComparison.Ordinal) && !r.IsPandora && !r.IsDimensionPillar);
            var monster = new FunSro.Core.Objects.Spawn.SpawnedMonster(record.ID) { UniqueId = 91 };
            monster.State.LifeState = LifeState.Alive;
            monster.SetSource(new Position(camp.X + 1, camp.Y) { ZOffset = camp.ZOffset });
            ((List<FunSro.Core.Objects.Spawn.SpawnedEntity>)typeof(SpawnManager).GetField("_entities", Hidden).GetValue(null)).Add(monster);
            var target = bundles.GetProperty("Target").GetValue(null);
            var select = Task.Run(() => target.GetType().GetMethod("Invoke").Invoke(target, null));
            Check(SpinWait.SpinUntil(() => transport.Protocol.TransferOutgoing().Any(frame =>
                frame[2] == 0x45 && frame[3] == 0x70 && BitConverter.ToUInt32(frame, 6) == monster.UniqueId), 1500),
                "Target selector requests a new target after Return");
            using var selected = new Packet(0xB045);
            selected.WriteByte(1);
            selected.WriteUInt(monster.UniqueId);
            selected.WriteBool(false);
            Dispatch(proxy, transport.Server, selected);
            Check(select.Wait(1500) && ReferenceEquals(Game.SelectedEntity, monster), "Selection is confirmed by B045");
            var attack = bundles.GetProperty("Attack").GetValue(null);
            attack.GetType().GetField("_lastTick", Hidden).SetValue(attack, Kernel.TickCount - 1000);
            attack.GetType().GetMethod("Invoke").Invoke(attack, null);
            Check(transport.Protocol.TransferOutgoing().Any(frame => frame[2] == 0x74 && frame[3] == 0x70)
                && PacketManager.HasPendingAction(transport.Server), "AttackBundle admits combat after Return");
            using var hit = new Packet(0xB070);
            hit.WriteByte(1);
            hit.WriteByte(1);
            hit.WriteByte(0x30);
            hit.WriteUInt(0);
            hit.WriteUInt(player.UniqueId);
            hit.WriteUInt(1);
            hit.WriteUInt(0);
            hit.WriteUInt(monster.UniqueId);
            hit.WriteByte(0);
            hit.WriteByte(0);
            Dispatch(proxy, transport.Server, hit);
            Check(!PacketManager.HasPendingAction(transport.Server), "B070 accepts the post-Return attack");
            return 0;
        }
        finally
        {
            File.Delete(walk);
            if (createdTown) File.Delete(town);
        }
    }
}

