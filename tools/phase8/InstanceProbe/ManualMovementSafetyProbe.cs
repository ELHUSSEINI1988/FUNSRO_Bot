using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Components.Scripting;
using FunSro.Core.Network;
using FunSro.Core.Network.Protocol;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Cos;

namespace InstanceProbe;

/// <summary>
///     Offline scenarios A-N for the manual <c>move</c> command safety fix.
///     Every scenario drives the production ScriptManager/MoveScriptCommand/Player.MoveTo path over a real
///     loopback socket and the real B021/B023/B0CB/0x300C handlers. Nothing here is a parallel implementation:
///     the probe only plays the server side and observes outgoing frames.
/// </summary>
internal static class ManualMovementSafetyProbe
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private const ushort Actor = 4711;
    private const byte XSector = 86;
    private const byte YSector = 87;
    private const byte VehicleUidByte = 44;

    private static readonly Position Start = new(XSector, YSector, 1000, 2000, 100);
    private static readonly Position Goal = new(XSector, YSector, 1100, 2000, 100);
    private static IScriptCommand _move;
    private static int _checks;

    public static int Run(string[] args)
    {
        PrepareEnvironment();
        RegisterCommands();
        RegisterHandlers();
        if (args.Contains("socket"))
        {
            SocketWriteWithoutAcknowledgment();
            return 0;
        }

        Console.WriteLine("SCENARIO A start");
        A();
        Console.WriteLine("SCENARIO B start");
        B();
        Console.WriteLine("SCENARIO C start");
        C();
        Console.WriteLine("SCENARIO D start");
        D();
        Console.WriteLine("SCENARIO E start");
        E();
        Console.WriteLine("SCENARIO F start");
        F();
        Console.WriteLine("SCENARIO G start");
        G();
        Console.WriteLine("SCENARIO H start");
        H();
        Console.WriteLine("SCENARIO I start");
        I();
        Console.WriteLine("SCENARIO J start");
        J();
        Console.WriteLine("SCENARIO K start");
        K();
        Console.WriteLine("SCENARIO L start");
        L();
        Console.WriteLine("SCENARIO M start");
        M();
        Console.WriteLine("SCENARIO N start");
        N();

        Console.WriteLine("MANUAL_MOVEMENT_SAFETY_PASS scenarios=14 checks=" + _checks);
        return 0;
    }

    #region Scenarios

    private static void SocketWriteWithoutAcknowledgment()
    {
        using var fixture = new Fixture(Start, drainProtocol: false);
        StartScript(fixture, MoveLine(Goal), MoveLine(Goal));
        var attempt = SpinWait.SpinUntil(() =>
            WaypointPositions.ReadMove(fixture.Player, fixture.Proxy, fixture.Server) != null, 2000);
        Check(attempt, "Manual movement admitted before the socket worker");
        var frame = fixture.WriteAndReadFrame();
        Check(frame.Length == 15 && frame[2] == 0x21 && frame[3] == 0x70, "Full 7021 frame reached the TCP peer");
        StopAt(fixture, Goal);
        WaitRun(fixture, 8000);
        Check(!ScriptManager.LastRunSucceeded && ScriptManager.LastMovementFailure == "MoveNotAcknowledged"
            && ScriptManager.CurrentLineIndex == 0, "B023 without matched B021 cannot advance the script");
        Check(fixture.WriteAndReadFrame().Length == 0, "No retry reached the socket");
    }

    // A: one admitted 0x7021, matched B021 acceptance and a B023 stop at the goal -> Arrived.
    private static void A()
    {
        using var f = new Fixture(Start);
        StartScript(f, MoveLine(Goal));
        WaitFrame(f, 0x7021, "A requested 0x7021");
        AcceptMove(f, Goal);
        WaitSubmitted("A acceptance observed");
        StopAt(f, Goal);
        WaitRun(f);
        Check(ScriptManager.LastRunSucceeded, "A run succeeded");
        Check(ScriptManager.LastMovementFailure == null, "A no movement failure; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x7021) == 1, "A exactly one walking request");
        Check(f.Count(0x70C5) == 0 && f.Count(0x70CB) == 0, "A no vehicle request");
        var sample = PlayerSample();
        Check(sample?.Origin == "B023StopPosition" && sample.Position.DistanceTo(Goal) < .01,
            "A arrival evidence is the server stop position");
    }

    // B: B021 reports a different destination -> the request is not accepted, no resend.
    private static void B()
    {
        using var f = new Fixture(Start);
        StartScript(f, MoveLine(Goal));
        WaitFrame(f, 0x7021, "B requested 0x7021");
        AcceptMove(f, new Position(XSector, YSector, 1140, 2000, 100));
        WaitRun(f, 12000);
        Check(ScriptManager.LastMovementFailure == "MoveNotAcknowledged",
            "B mismatched destination is not acknowledged; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x7021) == 1, "B no retry after a mismatched destination");
        Check(!ScriptManager.LastRunSucceeded, "B route halted");
    }

    // C: no B021 at all -> bounded timeout, no resend.
    private static void C()
    {
        using var f = new Fixture(Start);
        StartScript(f, MoveLine(Goal));
        WaitFrame(f, 0x7021, "C requested 0x7021");
        WaitRun(f, 12000);
        Check(ScriptManager.LastMovementFailure == "MoveNotAcknowledged",
            "C missing acceptance times out; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x7021) == 1, "C no blind retry after silence");
        Check(!ScriptManager.LastRunSucceeded, "C route halted");
    }

    // D: server stop 6m off the segment -> ServerPositionCorrection, no second movement.
    private static void D()
    {
        using var f = new Fixture(Start);
        StartScript(f, MoveLine(Goal));
        WaitFrame(f, 0x7021, "D requested 0x7021");
        AcceptMove(f, Goal);
        WaitSubmitted("D acceptance observed");
        StopAt(f, new Position(XSector, YSector, 1100, 2060, 100));
        WaitRun(f);
        Check(ScriptManager.LastMovementFailure == "ServerPositionCorrection",
            "D off-corridor correction detected; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x7021) == 1, "D correction does not authorize a second movement");
        Check(!ScriptManager.LastRunSucceeded, "D route halted for replanning");
    }

    // E: a second B021 redirects the accepted movement -> MovementRedirected, no resend.
    private static void E()
    {
        using var f = new Fixture(Start);
        StartScript(f, MoveLine(Goal));
        WaitFrame(f, 0x7021, "E requested 0x7021");
        AcceptMove(f, Goal);
        WaitSubmitted("E acceptance observed");
        AcceptMove(f, new Position(XSector, YSector, 1300, 2000, 100));
        WaitRun(f);
        Check(ScriptManager.LastMovementFailure == "MovementRedirected",
            "E redirect detected; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x7021) == 1, "E redirect is not chased with a new command");
        Check(!ScriptManager.LastRunSucceeded, "E route halted");
    }

    // F: an unresolved training movement fences manual movement (no overlapping admission).
    private static void F()
    {
        using var f = new Fixture(Start);
        var seed = SeedTrainingMovement(f);
        try
        {
            StartScript(f, MoveLine(Goal));
            WaitRun(f, 12000);
            Check(ScriptManager.LastMovementFailure == "MovementNotAdmitted",
                "F open training movement blocks admission; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
            Check(f.Count(0x7021) == 1, "F only the seeded request exists; manual move sent nothing");
        }
        finally { RemoveCallbacks(seed); }
    }

    // G: a pending item use fences manual movement.
    private static void G()
    {
        using var f = new Fixture(Start);
        var callback = SeedItemUse(f);
        try
        {
            StartScript(f, MoveLine(Goal));
            WaitRun(f, 12000);
            Check(ScriptManager.LastMovementFailure == "MovementNotAdmitted",
                "G pending item use blocks admission; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
            Check(f.Count(0x7021) == 0, "G nothing is submitted while an item use is unresolved");
        }
        finally
        {
            using var response = new Packet(0xB04C);
            response.WriteByte(2);
            ItemUseEvidence.Response(f.Server, response);
            RemoveCallbacks(callback);
        }
    }

    // H: a pending skill/attack action fences manual movement.
    private static void H()
    {
        using var f = new Fixture(Start);
        typeof(PacketManager).GetMethod("MarkActionRequested", Hidden).Invoke(null, new object[] { f.Server });
        try
        {
            StartScript(f, MoveLine(Goal));
            WaitRun(f, 12000);
            Check(ScriptManager.LastMovementFailure == "MovementNotAdmitted",
                "H pending action blocks admission; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
            Check(f.Count(0x7021) == 0, "H nothing is submitted while an action is unresolved");
        }
        finally { PacketManager.ObserveActionResponse(f.Server, true); }
    }

    // I: mounted movement is exactly one 0x70C5 with the same admission gate.
    private static void I()
    {
        using var f = new Fixture(Start, VehicleUidByte);
        StartScript(f, MoveLine(Goal));
        WaitFrame(f, 0x70C5, "I requested mounted 0x70C5");
        f.Player.SetSource(Goal);
        AcceptMove(f, Goal, VehicleUidByte);
        WaitRun(f);
        Check(ScriptManager.LastRunSucceeded, "I mounted run succeeded");
        Check(ScriptManager.LastMovementFailure == null, "I no mounted failure; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x70C5) == 1, "I exactly one mounted request");
        Check(f.Count(0x7021) == 0, "I walking command is not mixed into a mounted leg");
    }

    // J: mounted movement is fenced by the admission gate instead of being sent unconfirmed.
    private static void J()
    {
        using var f = new Fixture(Start, VehicleUidByte);
        typeof(PacketManager).GetMethod("MarkActionRequested", Hidden).Invoke(null, new object[] { f.Server });
        try
        {
            StartScript(f, MoveLine(Goal));
            WaitRun(f, 12000);
            Check(ScriptManager.LastMovementFailure == "VehicleMovementNotAdmitted",
                "J mounted admission refused; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
            Check(f.Count(0x70C5) == 0, "J no mounted request while the gate is closed");
        }
        finally { PacketManager.ObserveActionResponse(f.Server, true); }
    }

    // K: 0x300C dismount notice without a vehicle -> one foot command, no 0x70CB.
    private static void K()
    {
        using var f = new Fixture(Start);
        GateCommand.Reset();
        StartScript(f, "gate", MoveLine(Goal));
        WaitGate();
        DismountNotice(f);
        GateCommand.ReleaseNow();
        WaitFrame(f, 0x7021, "K requested 0x7021 after the notice");
        AcceptMove(f, Goal);
        WaitSubmitted("K acceptance observed");
        StopAt(f, Goal);
        WaitRun(f);
        Check(ScriptManager.LastRunSucceeded, "K foot route succeeded after the teleport notice");
        Check(f.Count(0x70CB) == 0, "K no dismount request without a vehicle");
        Check(f.Count(0x70C5) == 0, "K no mounted request after the notice");
        Check(f.Count(0x7021) == 1, "K exactly one foot command");
    }

    // L: 0x300C dismount notice with a vehicle -> one 0x70CB, handed B0CB, then one foot command.
    private static void L()
    {
        using var f = new Fixture(Start, VehicleUidByte);
        GateCommand.Reset();
        StartScript(f, "gate", MoveLine(Goal));
        WaitGate();
        DismountNotice(f);
        GateCommand.ReleaseNow();
        WaitFrame(f, 0x70CB, "L requested dismount 0x70CB");
        Unmounted(f, VehicleUidByte);
        WaitFrame(f, 0x7021, "L requested 0x7021 after dismount");
        AcceptMove(f, Goal);
        WaitSubmitted("L acceptance observed");
        StopAt(f, Goal);
        WaitRun(f);
        Check(ScriptManager.LastRunSucceeded, "L foot route succeeded after dismount");
        Check(f.Count(0x70CB) == 1, "L exactly one dismount request");
        Check(f.Count(0x70C5) == 0, "L no mounted movement after the notice");
        Check(f.Count(0x7021) == 1, "L exactly one foot command");
    }

    // M: the dismount command suppresses the automatic mount, and a new run resets that state.
    private static void M()
    {
        using (var f = new Fixture(Start))
        {
            StartScript(f, "dismount");
            WaitRun(f);
            Check(ScriptManager.LastRunSucceeded, "M1 dismount command succeeded without a vehicle");
            Check(SummonSuppressed(), "M1 dismount command sets the foot-only flag");
            Check(f.Count(0x70CB) == 0, "M1 nothing is sent when there is no vehicle");
        }

        using (var f = new Fixture(Start))
        {
            StartScript(f, MoveLine(Goal));
            WaitFrame(f, 0x7021, "M2 requested 0x7021");
            Check(!SummonSuppressed(), "M2 a new run resets the foot-only flag");
            AcceptMove(f, Goal);
            WaitSubmitted("M2 acceptance observed");
            StopAt(f, Goal);
            WaitRun(f);
            Check(ScriptManager.LastRunSucceeded, "M2 reset run succeeded");
        }
    }

    // N: a two-line script whose first movement is unconfirmed sends one frame and stops at line 1.
    private static void N()
    {
        using var f = new Fixture(Start);
        StartScript(f, MoveLine(Goal), MoveLine(new Position(XSector, YSector, 1300, 2000, 100)));
        WaitFrame(f, 0x7021, "N requested the first 0x7021");
        WaitRun(f, 12000);
        Check(ScriptManager.LastMovementFailure == "MoveNotAcknowledged",
            "N unconfirmed first line halts the script; failure=" + (ScriptManager.LastMovementFailure ?? "none"));
        Check(f.Count(0x7021) == 1, "N only one frame is written for two script lines");
        Check(ScriptManager.CurrentLineIndex == 0, "N halted on the first line; line=" + ScriptManager.CurrentLineIndex);
        Check(!ScriptManager.LastRunSucceeded, "N route halted");
    }

    #endregion

    #region Fixture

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

        public byte[] WriteAndReadFrame()
        {
            Server.EnablePacketDispatcher = true;
            typeof(NetBase).GetMethod("ProcessQueuedPackets", Hidden).Invoke(Server, null);
            if (!_peer.Poll(250_000, SelectMode.SelectRead)) return Array.Empty<byte>();
            Span<byte> header = stackalloc byte[2];
            ReadExactly(header);
            var frame = new byte[(header[0] | (header[1] << 8)) + 6];
            header.CopyTo(frame);
            ReadExactly(frame.AsSpan(2));
            return frame;

            void ReadExactly(Span<byte> destination)
            {
                while (!destination.IsEmpty)
                {
                    var count = _peer.Receive(destination);
                    if (count == 0) throw new EndOfStreamException();
                    destination = destination[count..];
                }
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Transport _net;
        private readonly List<ushort> _sent = new();
        private readonly Thread _drain;
        private volatile bool _stopped;

        public readonly Proxy Proxy;
        public readonly Player Player;
        public readonly Bot Bot;
        public readonly CancellationTokenSource Run = new();
        public Task RunTask;

        public Fixture(Position start, byte vehicle = 0, bool drainProtocol = true)
        {
            _net = new Transport();
            Kernel.OfflineMode = false;
            Game.ReferenceManager = new FunSro.Core.Client.ReferenceManager();
            Proxy = Kernel.Proxy = new Proxy();
            typeof(Proxy).GetProperty("Server").SetValue(Proxy, _net.Server);
            Player = new Player(0) { UniqueId = Actor };
            Player.State.LifeState = LifeState.Alive;
            Player.State.WalkSpeed = 50;
            Player.State.RunSpeed = 50;
            Player.SetSource(start);
            if (vehicle != 0) Player.Vehicle = new Cos { UniqueId = vehicle };
            typeof(Game).GetProperty("Player").SetValue(null, Player);
            typeof(Game).GetProperty("Ready").SetValue(null, true);
            Bot = new Bot { Running = true, TokenSource = Run };
            Kernel.Bot = Bot;
            WaypointPositions.Record(Player, start, Proxy, "CharacterSpawnSource");
            _drain = new Thread(Drain) { IsBackground = true, Name = "manual-movement-drain" };
            if (drainProtocol) _drain.Start();
        }

        public Server Server => _net.Server;
        public byte[] WriteAndReadFrame() => _net.WriteAndReadFrame();

        public int Count(ushort opcode)
        {
            lock (_sent) return _sent.Count(value => value == opcode);
        }

        private void Drain()
        {
            while (!_stopped)
            {
                var any = false;
                try
                {
                    foreach (var frame in _net.Protocol.TransferOutgoing())
                    {
                        any = true;
                        if (frame.Length < 4) continue;
                        lock (_sent) _sent.Add((ushort)(frame[2] | frame[3] << 8));
                    }
                }
                catch (Exception) when (_stopped) { return; }
                catch (Exception) { }
                if (!any) Thread.Sleep(2);
            }
        }

        public void Dispose()
        {
            if (RunTask != null && !RunTask.IsCompleted)
            {
                ScriptManager.Stop();
                RunTask.Wait(3000);
            }

            Run.Cancel();
            _stopped = true;
            if (_drain.IsAlive) _drain.Join(1000);
            _net.Dispose();
        }
    }

    private sealed class GateCommand : IScriptCommand
    {
        private static readonly ManualResetEventSlim Entered = new(false);
        private static readonly ManualResetEventSlim Release = new(false);

        public string Name => "gate";
        public bool IsBusy { get; private set; }
        public Dictionary<string, string> Arguments => null;

        public bool Execute(string[] arguments = null)
        {
            IsBusy = true;
            try
            {
                Entered.Set();
                return Release.Wait(10000);
            }
            finally { IsBusy = false; }
        }

        public void Stop() => Release.Set();

        public static void Reset()
        {
            Entered.Reset();
            Release.Reset();
        }

        public static void WaitEntered() => Entered.Wait(5000);
        public static void ReleaseNow() => Release.Set();
    }

    #endregion

    #region Setup

    private static void PrepareEnvironment()
    {
        var userPath = Path.Combine(Path.GetTempPath(), "FunSro-ManualMovementProbe");
        Directory.CreateDirectory(userPath);
        Kernel.UserPath = userPath;
        ProfileManager.Add("ManualMovementFixture");
        ProfileManager.SetSelectedProfile("ManualMovementFixture");
        PlayerConfig.Load("ManualMovementProbe");
        // Determinism: the legacy mount/speed-drug preference must not add unrelated frames.
        PlayerConfig.Set("FunSro.Training.checkUseSpeedDrug", false);
        PlayerConfig.Set("FunSro.Training.checkUseMount", false);
        PlayerConfig.Set("FunSro.Training.RequireServerWaypointEvidence", false);
        Game.ClientType = GameClientType.Rigid;

        var hooks = typeof(PacketManager).GetField("Hooks", Hidden);
        if (hooks.GetValue(null) == null)
            hooks.SetValue(null, Activator.CreateInstance(hooks.FieldType));
    }

    private static void RegisterCommands()
    {
        var property = typeof(ScriptManager).GetProperty("CommandHandlers", BindingFlags.Public | BindingFlags.Static);
        var handlers = (List<IScriptCommand>)property.GetValue(null);
        if (handlers == null)
        {
            handlers = new List<IScriptCommand>();
            property.SetValue(null, handlers);
        }

        var core = typeof(PacketManager).Assembly;
        _move = Add(core.GetType("FunSro.Core.Components.Scripting.Commands.MoveScriptCommand", true));
        Add(core.GetType("FunSro.Core.Components.Scripting.Commands.DismountScriptCommand", true));
        if (!handlers.Any(handler => handler is GateCommand)) handlers.Add(new GateCommand());
        return;

        IScriptCommand Add(Type type)
        {
            var instance = (IScriptCommand)Activator.CreateInstance(type, nonPublic: true);
            if (!handlers.Any(handler => handler.Name == instance.Name)) handlers.Add(instance);
            return instance;
        }
    }

    private static void RegisterHandlers()
    {
        foreach (var name in new[]
                 {
                     "FunSro.Core.Network.Handler.Agent.Entity.EntityUpdateMovementResponse",
                     "FunSro.Core.Network.Handler.Agent.Entity.EntityUpdatePositionResponse",
                     "FunSro.Core.Network.Handler.Agent.UpdateMountStateResponse",
                     "FunSro.Core.Network.Handler.Agent.AgentNotifyResponse"
                 })
        {
            var type = typeof(PacketManager).Assembly.GetType(name, true);
            var handler = (IPacketHandler)Activator.CreateInstance(type, nonPublic: true);
            PacketManager.RegisterHandler(handler);
        }
    }

    #endregion

    #region Script helpers

    private static string MoveLine(Position position)
        => FormattableString.Invariant(
            $"move {position.XOffset:0.###} {position.YOffset:0.###} {position.ZOffset:0.###} {position.Region.X} {position.Region.Y}");

    private static void StartScript(Fixture fixture, params string[] lines)
    {
        ScriptManager.Load(lines);
        fixture.RunTask = Task.Run(() => ScriptManager.RunScript(false, true));
    }

    private static void WaitRun(Fixture fixture, int milliseconds = 15000)
    {
        if (!fixture.RunTask.Wait(milliseconds))
            throw new InvalidOperationException("Script run did not complete within " + milliseconds + "ms");
    }

    private static int Submitted()
        => (int)_move.GetType().GetField("_movementSubmitted", Hidden).GetValue(_move);

    private static bool SummonSuppressed()
        => (bool)_move.GetType().GetProperty("SummonSuppressed", BindingFlags.Public | BindingFlags.Static).GetValue(null);

    private static WaypointPositions.Sample PlayerSample()
        => WaypointPositions.Read(Game.Player, Kernel.Proxy);

    private static void WaitSubmitted(string label)
    {
        if (!Wait(() => Submitted() == 1, 3000))
            throw new InvalidOperationException(label + " (movement submission not observed)");
    }

    private static void WaitGate()
    {
        GateCommand.WaitEntered();
        Check(true, "gate command entered the script");
    }

    private static void WaitFrame(Fixture fixture, ushort opcode, string label)
    {
        if (!Wait(() => fixture.Count(opcode) > 0, 4000))
            throw new InvalidOperationException(label + " (timeout)");
        Check(true, label);
    }

    private static bool Wait(Func<bool> condition, int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (condition()) return true;
            Thread.Sleep(5);
        }

        return condition();
    }

    #endregion

    #region Server-side replies

    private static void AcceptMove(Fixture fixture, Position destination, byte uniqueId = 0)
    {
        using var packet = new Packet(0xB021);
        packet.WriteUInt(uniqueId == 0 ? Actor : uniqueId);
        packet.WriteBool(true);
        packet.WriteUShort(destination.Region.Id);
        packet.WriteShort((short)destination.XOffset);
        packet.WriteShort((short)destination.ZOffset);
        packet.WriteShort((short)destination.YOffset);
        packet.WriteBool(false);
        Dispatch(fixture, packet);
    }

    private static void StopAt(Fixture fixture, Position position)
    {
        using var packet = new Packet(0xB023);
        packet.WriteUInt(Actor);
        packet.WriteUShort(position.Region.Id);
        packet.WriteFloat(position.XOffset);
        packet.WriteFloat(position.ZOffset);
        packet.WriteFloat(position.YOffset);
        packet.WriteShort(0);
        Dispatch(fixture, packet);
    }

    private static void Unmounted(Fixture fixture, byte cosUniqueId)
    {
        using var packet = new Packet(0xB0CB);
        packet.WriteByte(1);
        packet.WriteUInt(Actor);
        packet.WriteBool(false);
        packet.WriteUInt(cosUniqueId);
        Dispatch(fixture, packet);
    }

    private static void DismountNotice(Fixture fixture)
    {
        using var packet = new Packet(0x300C);
        packet.WriteByte(4);
        packet.WriteByte(0);
        Dispatch(fixture, packet);
        Check(MustDismount(), "0x300C notice requested a dismount");
    }

    private static bool MustDismount()
        => (bool)_move.GetType().GetProperty("MustDismount", BindingFlags.Public | BindingFlags.Static).GetValue(null);

    private static void Dispatch(Fixture fixture, Packet packet)
    {
        packet.Lock();
        typeof(Proxy).GetMethod("HandleReceivedPacket", Hidden)
            .Invoke(fixture.Proxy, new object[] { packet, PacketDestination.Client, fixture.Server });
    }

    private static AwaitCallback SeedTrainingMovement(Fixture fixture)
    {
        var callback = new AwaitCallback(_ => AwaitCallbackResult.ConditionFailed, 0xB021);
        typeof(AwaitCallback).GetProperty("TrainingMovementOwner", Hidden).SetValue(callback, fixture.Server);
        var packet = new Packet(0x7021);
        packet.WriteByte(1);
        var sent = (bool)typeof(PacketManager).GetMethod("TrySendTrainingMovement", Hidden)
            .Invoke(null, new object[] { packet, fixture.Proxy, fixture.Server, fixture.Player,
                CancellationToken.None, callback, (System.Action)(() => { }) });
        var open = (bool)typeof(PacketManager).GetMethod("HasOpenTrainingMovement", Hidden)
            .Invoke(null, new object[] { fixture.Server });
        Check(sent && open, "F seeded an unresolved training movement");
        return callback;
    }

    private static AwaitCallback SeedItemUse(Fixture fixture)
    {
        var receipt = new AwaitCallback(_ => AwaitCallbackResult.ConditionFailed, 0xB04C);
        typeof(AwaitCallback).GetProperty("ResponseOwner", Hidden).SetValue(receipt, fixture.Server);
        using var packet = new Packet(0x704C);
        packet.WriteByte(37);
        var sent = PacketManager.SendObservedItemUse(packet, fixture.Proxy, fixture.Server, receipt, fixture.Player);
        Check(sent && ItemUseEvidence.HasPending(fixture.Server), "G seeded a pending item use");
        return receipt;
    }

    private static void RemoveCallbacks(AwaitCallback callback)
        => typeof(PacketManager).GetMethod("RemoveCallbacks", Hidden)
            .Invoke(null, new object[] { new[] { callback } });

    #endregion

    private static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException(label);
        _checks++;
        Console.WriteLine("PASS " + label);
    }
}
