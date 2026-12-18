using System;
using System.IO;
using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Core.Network;

public class Proxy
{
    /// <summary>
    ///     Gets a value indicating whether [client connected].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [client connected]; otherwise, <c>false</c>.
    /// </value>
    public bool ClientConnected { get; private set; }

    /// <summary>
    ///     Gets the port.
    /// </summary>
    /// <value>
    ///     The port.
    /// </value>
    public ushort Port { get; private set; }

    /// <summary>
    ///     Gets the client.
    /// </summary>
    /// <value>
    ///     The client.
    /// </value>
    public Client Client { get; private set; }

    /// <summary>
    ///     Gets the server.
    /// </summary>
    /// <value>
    ///     The server.
    /// </value>
    public Server Server { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether [connected to gatewayserver].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [connected to gatewayserver]; otherwise, <c>false</c>.
    /// </value>
    public bool IsConnectedToGatewayserver { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether [connected to agentserver].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [connected to agentserver]; otherwise, <c>false</c>.
    /// </value>
    public bool IsConnectedToAgentserver { get; private set; }

    /// <summary>
    ///     Gets the session.
    /// </summary>
    /// <value>
    ///     The session.
    /// </value>
    public uint Token { get; internal set; }

    /// <summary>
    ///     Starts the specified client port.
    /// </summary>
    /// <param name="clientPort">The client port.</param>
    /// <param name="gatewayIp">The gateway ip.</param>
    /// <param name="gatewayPort">The gateway port.</param>
    public void Start(ushort clientPort, string gatewayIp, ushort gatewayPort)
    {
        if (Kernel.OfflineMode)
            throw new InvalidOperationException("OFFLINE mode blocks proxy startup.");
        Port = clientPort;
        _gatewayIp = gatewayIp;
        _gatewayPort = gatewayPort;

        if (!Game.Clientless)
            CreateNewClientInstance(clientPort);
        else
            ConnectToGatewayserver();
    }

    /// <summary>
    ///     Shutdowns this instance.
    /// </summary>
    public void Shutdown()
    {
        Client?.Shutdown();
        Client = null;

        PacketManager.EndConnectionSession(Server);
        Server?.Disconnect();
        Server = null;

        _agentIp = null;
        _agentPort = 0;
        _gatewayIp = null;
        _gatewayPort = 0;
    }

    /// <summary>
    ///     Connects to gatewayserver.
    /// </summary>
    private void ConnectToGatewayserver()
    {
        Log.Notify($"Connecting to gateway server [{_gatewayIp}:{_gatewayPort}]...");

        CreateNewServerInstance();

        IsConnectedToAgentserver = false;
        IsConnectedToGatewayserver = true;

        Server.Connect(_gatewayIp, _gatewayPort);
    }

    /// <summary>
    ///     Connects to agentserver.
    /// </summary>
    private void ConnectToAgentserver()
    {
        Log.Notify($"Connecting to agentserver [{_agentIp}:{_agentPort}]...");
        CreateNewServerInstance();

        IsConnectedToGatewayserver = false;
        IsConnectedToAgentserver = true;

        Server.Connect(_agentIp, _agentPort);
    }

    /// <summary>
    ///     Initializes the new server instance.
    /// </summary>
    private void CreateNewServerInstance()
    {
        var previous = Server;
        PacketManager.EndConnectionSession(previous);
        Server = null; // Old gateway events cannot mutate the replacement agent connection.
        IsConnectedToGatewayserver = false;
        IsConnectedToAgentserver = false;
        if (previous != null && previous.IsConnected) previous.Disconnect();

        var connection = new Server();
        Server = connection;
        bool Current() => ReferenceEquals(Kernel.Proxy, this) && ReferenceEquals(Server, connection);
        connection.Connected += () => { if (Current()) Server_OnConnected(); };
        connection.Disconnected += () => { if (Current()) Server_OnDisconnected(); };
        connection.PacketReceived += packet => { if (Current()) Server_OnPacketReceived(connection, packet); };
    }

    /// <summary>
    ///     Creates the new client instance.
    /// </summary>
    /// <param name="clientPort">The client port.</param>
    private void CreateNewClientInstance(ushort clientPort)
    {
        Client = new Client();
        Client.Connected += Client_OnConnected;
        Client.PacketReceived += Client_OnPacketReceived;
        Client.Disconnected += Client_OnDisconnected;
        Client.Listen(clientPort);
    }

    /// <summary>
    ///     Handle received packet
    /// </summary>
    /// <param name="packet">The packet</param>
    private void HandleReceivedPacket(Packet packet, PacketDestination destination, Server source = null)
    {
        if (!ReferenceEquals(Kernel.Proxy, this)) return;
        //if(packet.Opcode != 0x2002)
        //   Log.Notify(packet.ToString());

        try
        {
            packet = PacketManager.CallHook(packet, destination);
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
        finally
        {
            if (packet != null && (source == null || ReferenceEquals(Server, source)))
                try
                {
                    // Bind receipt identity before ledger, inventory handler and callbacks.
                    packet.ReceivedFrom = source;
                    if (source != null) PacketManager.ObserveItemResponse(source, packet);
                    if (destination == PacketDestination.Server && packet.Opcode == 0x704C)
                        packet.IsClientItemUse = true;
                    PacketManager.SendPacket(packet, destination);

                    packet.SeekRead(0, SeekOrigin.Begin);

                    PacketManager.CallHandler(packet, destination);
                    if (packet.ScriptReceiptGeneration != 0)
                        Log.Notify($"[ScriptMove] handler stage returned; opcode={packet.HexCode}; generation={packet.ScriptReceiptGeneration}; starting callback lookup.");
                    PacketManager.CallCallbackFrom(packet, source);
                }
                catch (Exception e)
                {
                    Log.Fatal(e);
                }
        }
    }

    #region Fields

    private string _agentIp;
    private ushort _agentPort;
    private string _gatewayIp;
    private ushort _gatewayPort;

    #endregion Fields

    #region Event Listeners

    #region Client

    /// <summary>
    ///     Fired when the client connected.
    /// </summary>
    private void Client_OnConnected()
    {
        if (!ReferenceEquals(Kernel.Proxy, this)) return;
        Log.Notify("A new silkroad client connected.");

        EventManager.FireEvent("OnClientConnected");

        ClientConnected = true;

        if (!IsConnectedToGatewayserver && !IsConnectedToAgentserver)
            ConnectToGatewayserver();
    }

    /// <summary>
    ///     Fired when the client disconnected.
    /// </summary>
    private void Client_OnDisconnected()
    {
        ClientConnected = false;
    }

    /// <summary>
    ///     Fired when a client packet was received
    /// </summary>
    /// <param name="packet">The packet.</param>
    private void Client_OnPacketReceived(Packet packet)
    {
        if (IsConnectedToAgentserver && packet.Opcode == 0x6100)
            return;

        if (MovementComparisonEnabled && IsConnectedToAgentserver && Game.Ready
            && packet.Opcode == 0x7021 && Server is { } agent)
        {
            var bytes = packet.GetBytes();
            if (bytes.Length == 9 && bytes[0] == 1)
            {
                var region = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1));
                var x = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(3));
                var z = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(5));
                var y = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(7));
                _nativeTraceConnection = agent;
                _nativeTraceTick = Environment.TickCount64;
                packet.PatrolTraceGeneration = -1;
                Log.Notify($"[MoveCompare] client-to-agent decoded 7021; connection={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(agent)}; length={bytes.Length}; mode=1; region={region}; offsets={x},{y},{z}; tick={_nativeTraceTick}.");
            }
        }
        HandleReceivedPacket(packet, PacketDestination.Server);
        EventManager.FireEvent("OnClientPacketReceive", packet);
    }

    #endregion Client

    #region Server

    /// <summary>
    ///     Fired when a server packet was received
    /// </summary>
    /// <param name="packet">The packet.</param>
    private WaypointPositions.MoveAttempt _tracedScriptMove;
    private int _scriptReceiptCount;
    internal static readonly bool MovementComparisonEnabled =
        Environment.GetEnvironmentVariable("FUNSRO_MOVEMENT_COMPARISON") == "1";
    private Server _nativeTraceConnection;
    private long _nativeTraceTick;
    private long _comparisonWindow;
    private int _decodedCount;

    private void Server_OnPacketReceived(Server connection, Packet packet)
    {
        var player = Game.Player;
        if (MovementComparisonEnabled && Game.Ready && ReferenceEquals(Server, connection))
        {
            var activeMove = WaypointPositions.ReadMove(player, this, connection);
            var tick = activeMove?.Kind is "Script" or "TownConnector" ? activeMove.Tick : 0;
            if (ReferenceEquals(_nativeTraceConnection, connection))
                tick = Math.Max(tick, _nativeTraceTick);
            var elapsed = Environment.TickCount64 - tick;
            if (tick != 0 && elapsed <= 6000)
            {
                if (_comparisonWindow != tick)
                {
                    _comparisonWindow = tick;
                    _decodedCount = 0;
                }
                var movement = packet.Opcode is 0xB021 or 0xB023 or 0x3028;
                if (_decodedCount++ < 24 || (movement && _decodedCount <= 64))
                {
                    var handlers = PacketManager.GetHandlers(packet.Opcode)?.FindAll(h => h.Destination == PacketDestination.Client);
                    Log.Notify($"[MoveCompare] agent-to-client decoded {packet.HexCode}; connection={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(connection)}; length={packet.Length}; elapsedMs={elapsed}; generation={activeMove?.Generation}; handlers={handlers?.Count ?? 0}; before proxy filters.");
                }
            }
        }
        var patrol = Packet.PatrolTraceEnabled && player != null && ReferenceEquals(Server, connection)
            && packet.Opcode is 0xB021 or 0xB023 or 0x3028 or 0xB04C
            ? FunSro.Core.Components.WaypointPositions.ReadMove(player, this, connection) : null;
        bool trace = patrol?.Kind == "Patrol" && Environment.TickCount64 - patrol.Tick <= 30000
            && (packet.Opcode == 0xB04C || IsForActor(packet, player.UniqueId));
        var context = trace ? $"session={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)}; "
            + $"connection={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(connection)}; actor={player.UniqueId}; "
            + $"generation={patrol.Generation}; goalRegion={patrol.Goal.Region.Id}; goal={patrol.Goal}" : null;
        if (trace)
            Log.Notify($"[PatrolReceipt] received {packet.HexCode}; {context}; tick={Environment.TickCount64}.");
        var script = player != null && packet.Opcode is 0xB021 or 0xB023 or 0x3028
            ? WaypointPositions.ReadMove(player, this, connection) : null;
        if (script?.Kind is "Script" or "TownConnector" && Environment.TickCount64 - script.Tick <= 15000)
        {
            if (_tracedScriptMove?.Generation != script.Generation || !ReferenceEquals(_tracedScriptMove?.Connection, connection))
            {
                _tracedScriptMove = script;
                _scriptReceiptCount = 0;
            }
            if (_scriptReceiptCount < 8 && (packet.Opcode == 0xB021 || IsForActor(packet, player.UniqueId)))
            {
                _scriptReceiptCount++;
                packet.ScriptReceiptGeneration = script.Generation;
                Log.Notify($"[ScriptMove] decoded dispatch {packet.HexCode}; generation={script.Generation}; connection={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(connection)}; actorMatched={IsForActor(packet, player.UniqueId)}; elapsedMs={Environment.TickCount64 - script.Tick}.");
            }
        }
        HandleReceivedPacket(packet, PacketDestination.Client, connection);
        if (MovementComparisonEnabled && ReferenceEquals(_nativeTraceConnection, connection)
            && Environment.TickCount64 - _nativeTraceTick <= 6000
            && packet.Opcode is 0xB021 or 0xB023 or 0x3028 && player != null && IsForActor(packet, player.UniqueId))
        {
            var sample = WaypointPositions.Read(player, this);
            Log.Notify($"[MoveCompare] native movement handler returned {packet.HexCode}; sample={sample?.Origin}#{sample?.Sequence}; position={sample?.Position}; tick={Environment.TickCount64}.");
        }
        if (trace)
        {
            var matched = FunSro.Core.Components.WaypointPositions.ConfirmsMove(patrol,
                FunSro.Core.Components.WaypointPositions.ReadDestination(player, this));
            var sample = FunSro.Core.Components.WaypointPositions.Read(player, this);
            var now = Environment.TickCount64;
            Log.Notify($"[PatrolReceipt] dispatch returned {packet.HexCode}; {context}; matchedLedger={matched}; "
                + $"sample={sample?.Origin}#{sample?.Sequence}; sampleAgeMs={now - sample?.Tick}; tick={now}.");
        }

        if (packet.ScriptReceiptGeneration != 0)
        {
            var sample = WaypointPositions.Read(player, this);
            Log.Notify($"[ScriptMove] dispatch ended {packet.HexCode}; generation={packet.ScriptReceiptGeneration}; sample={sample?.Origin}#{sample?.Sequence}; ageMs={Environment.TickCount64 - sample?.Tick}.");
        }
        EventManager.FireEvent("OnServerPacketReceive", packet);
    }

    private static bool IsForActor(Packet packet, uint actor)
    {
        var bytes = packet.GetBytes();
        // 3028 carries the position (region, XYZ and angle) before the entity UID.
        int offset = packet.Opcode == 0x3028 ? 16 : 0;
        return bytes.Length >= offset + sizeof(uint)
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)) == actor;
    }

    /// <summary>
    ///     Sets the agentserver address.
    /// </summary>
    /// <param name="ip">The ip.</param>
    /// <param name="port">The port.</param>
    internal void SetAgentserverAddress(string ip, ushort port)
    {
        _agentIp = ip;
        _agentPort = port;

        ConnectToAgentserver();
    }

    /// <summary>
    ///     Fired when the server disconnected
    /// </summary>
    private void Server_OnDisconnected()
    {
        if (IsConnectedToAgentserver)
        {
            Log.Warn("Disconnected from game server!");
            Log.Notify("[Recovery] Disconnect Detected; source=currentAgentSocket; readyWillClear=true");

            IsConnectedToAgentserver = false;

            Game.Ready = false;
            Game.Started = false;
            PacketManager.EndConnectionSession(Server);

            EventManager.FireEvent("OnAgentServerDisconnected");
        }
        else if (IsConnectedToGatewayserver)
        {
            Log.Debug("Disconnected from login server!");
            Log.Notify("[Recovery] Disconnect Detected; source=currentGatewaySocket");

            IsConnectedToGatewayserver = false;

            EventManager.FireEvent("OnGatewayServerDisconnected");
        }
    }

    /// <summary>
    ///     Fired when the server conntected
    /// </summary>
    private void Server_OnConnected()
    {
        if (IsConnectedToGatewayserver)
            EventManager.FireEvent("OnGatewayServerConntected");
        else if (IsConnectedToAgentserver)
            EventManager.FireEvent("OnAgentServerConnected");
    }

    #endregion Server

    #endregion Event Listeners
}
