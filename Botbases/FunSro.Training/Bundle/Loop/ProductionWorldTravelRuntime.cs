using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.Core.Client.ReferenceObjects;

namespace FunSro.Training.Bundle.Loop;

/// <summary>
///     Production implementation of <see cref="IWorldTravelRuntime" /> forwarding to the
///     existing Kernel, Proxy, ScriptManager, SpawnManager and PacketManager APIs. This is
///     the only runtime used by the shipped bot; tests use their own deterministic adapter.
/// </summary>
internal sealed class ProductionWorldTravelRuntime : IWorldTravelRuntime
{
    private AwaitCallback _teleportCallback;
    private CancellationToken _teleportToken;
    public bool Offline => Kernel.OfflineMode;

    public string Actor => Game.Player?.Name;

    public bool Current
    {
        get
        {
            var token = Kernel.Bot?.TokenSource?.Token ?? new CancellationToken(true);
            var proxy = Kernel.Proxy;
            var server = proxy?.Server;
            return !token.IsCancellationRequested
                && Kernel.Bot?.Running == true
                && ReferenceEquals(server, Kernel.Proxy?.Server)
                && server?.IsConnected == true;
        }
    }

    public bool Ready => Game.Ready;

    public Position PlayerPosition => Game.Player.Position;

    public Position MovementSource => Game.Player.Movement.Source;

    public bool PlayerMoving => Game.Player.Movement.Moving;

    public ulong PlayerGold => Game.Player.Gold;

    public bool PlayerInAction => Game.Player.InAction;

    public bool HasPendingItemUse => ItemUseEvidence.HasPending(Kernel.Proxy?.Server);

    public object Server => Kernel.Proxy?.Server;

    public int IntConfig(string key, int fallback) => PlayerConfig.Get(key, fallback);

    public bool BoolConfig(string key, bool fallback) => PlayerConfig.Get(key, fallback);

    public bool PrepareFootTravel(out string error)
    {
        error = null;
        var player = Game.Player;
        var token = Kernel.Bot?.TokenSource?.Token ?? new CancellationToken(true);
        var proxy = Kernel.Proxy;
        var server = proxy?.Server;
        var actor = player?.Name;
        var profile = ProfileManager.SelectedProfile;
        bool CurrentLocal() => !token.IsCancellationRequested && Kernel.Bot?.Running == true
            && ReferenceEquals(proxy, Kernel.Proxy) && ReferenceEquals(server, Kernel.Proxy?.Server)
            && server?.IsConnected == true && profile == ProfileManager.SelectedProfile;
        var deadline = Environment.TickCount64 + 5000;
        while (CurrentLocal() && player.Movement.Moving && Environment.TickCount64 < deadline) Thread.Sleep(10);
        if (!CurrentLocal() || player.Movement.Moving)
        {
            error = "Existing movement/Stop unresolved before strict walking; no command sent";
            return false;
        }
        var vehicle = player.Vehicle;
        if (vehicle == null) return true;
        Log.Notify($"[WorldNav] Strict route requires walking; native dismount submitted once: UID={vehicle.UniqueId}");
        vehicle.Dismount();
        deadline = Environment.TickCount64 + 5000;
        while (CurrentLocal() && player.HasActiveVehicle && Environment.TickCount64 < deadline) Thread.Sleep(10);
        if (!CurrentLocal() || player.HasActiveVehicle)
        {
            error = "Native dismount not confirmed or Stop; no walk or retry sent";
            return false;
        }
        return true;
    }

    public bool RunWalkSegment(Position from, Position to, out string error)
    {
        error = null;
        if (BoolConfig("FunSro.Training.checkSkipTownNpcs", false)
            && LoopBundle.TownScriptRegion(from.Region, true) == 23088
            && to.Region.Id == 23088
            && Game.ReferenceManager.TeleportData.Any(gate => gate.ID == 175
                && gate.GetApproachPosition().DistanceTo(to) <= .25))
        {
            var town = Path.Combine(ScriptManager.InitialDirectory, "Towns", "23088.rbs");
            if (!File.Exists(town))
            {
                error = "Packaged Alexandria town script unavailable";
                return false;
            }
            var player = Game.Player;
            var session = Kernel.Proxy;
            var connection = session?.Server;
            var run = Kernel.Bot?.TokenSource;
            var sample = WaypointPositions.Read(player, session);
            var destination = WaypointPositions.ReadDestination(player, session);
            var stationary = !player.Movement.Moving && !player.InAction && player.Teleportation == null;
            var trusted = stationary && sample != null && ReferenceEquals(sample.Session, session)
                && (sample.Origin == "CharacterSpawnSource" && destination == null
                    || WaypointPositions.CanRecover(sample, session, Environment.TickCount64, Current, true, destination))
                && sample.Position.Region.Id == from.Region.Id && sample.Position.DistanceTo(from) <= 1
                && Math.Abs(sample.Position.ZOffset - from.ZOffset) <= 1;
            if (!TryBuildRecordedGateApproach(File.ReadLines(town), from, to, trusted ? sample.Position : null, out var route, out error))
                return false;
            if (!Current || !ReferenceEquals(player, Game.Player) || !ReferenceEquals(session, Kernel.Proxy)
                || !ReferenceEquals(connection, session?.Server) || !ReferenceEquals(run, Kernel.Bot?.TokenSource)
                || !ReferenceEquals(sample, WaypointPositions.Read(player, session))
                || !ReferenceEquals(destination, WaypointPositions.ReadDestination(player, session))
                || player.Movement.Moving || player.InAction || player.Teleportation != null
                || PacketManager.HasPendingAction(connection) || ItemUseEvidence.HasPending(connection))
            {
                error = "Owner changed during Alexandria gate preflight";
                return false;
            }
            Log.Notify($"[WorldNav] Alexandria recorded walk prefix and validated gate connector; "
                + $"first={route[0]}; waypoints={route.Count}; services skipped.");
            return RunValidatedWalk(route, out error, onFoot: true);
        }
        if (!WorldNavigationPlanner.TryPlan(from, to, false, 0, out var fresh, out error))
            return false;
        foreach (var part in fresh.Steps)
        {
            if (part.Kind != "walk")
            {
                error = "Unexpected walk stage";
                return false;
            }
            if (!RunValidatedWalk(part.Waypoints, out error)) return false;
        }
        return true;
    }

    internal static string[] RecordedWalkPrefix(IEnumerable<string> lines)
        => lines.Select(line => line.Trim())
            .Where(line => line.Length != 0 && !line.StartsWith("//") && !line.StartsWith("#"))
            .TakeWhile(line => WalkRoutePlan.TryReadMove(line, out _))
            .ToArray();

    internal static bool TryBuildRecordedGateApproach(IEnumerable<string> lines, Position from, Position gate,
        Position? trusted, out List<Position> route, out string error)
    {
        route = null;
        var prefix = RecordedWalkPrefix(lines);
        if (prefix.Length == 0 || !LoopBundle.TryPrepareTownEntry(prefix, from, trusted, out var prepared, out _))
        {
            error = "No verified entry to the recorded Alexandria walk prefix";
            return false;
        }
        var source = trusted ?? from;
        if (!WalkRoutePlan.TryValidate(prepared, source, out var recorded, out error)
            || !AutoRoutePathfinder.Validate(source, recorded[^1], recorded, out error))
            return false;
        var end = recorded[^1];
        if (end.Region.Id != gate.Region.Id || end.DistanceTo(gate) > 1)
        {
            if (!AutoRoutePathfinder.TryBuildLocal(end, gate, out var connector, out error))
                return false;
            recorded.AddRange(connector);
        }
        if (!AutoRoutePathfinder.Validate(source, gate, recorded, out error)) return false;
        route = recorded;
        return true;
    }

    private bool RunValidatedWalk(List<Position> waypoints, out string error, bool onFoot = false)
    {
        ScriptManager.Load(waypoints.ConvertAll(AutoRoutePathfinder.ToMoveCommand).ToArray());
        ScriptManager.RunValidatedWorldWalk(onFoot);
        if (Current && ScriptManager.LastRunSucceeded)
        {
            error = null;
            return true;
        }
        error = Current && ScriptManager.LastMovementFailure == "MovementOutcomeUnknown"
            ? ScriptManager.LastMovementFailure : "World walking cancelled/failed; no automatic retry";
        return false;
    }

    public bool TrySelectNpc(RefTeleportLink link, out string error)
    {
        error = null;
        var npc = default(SpawnedBionic);
        if (!SpawnManager.TryGetEntity<SpawnedBionic>(
                p => p.Id == link.Owner.AssocRefObjId && p.Record.CodeName == link.Owner.Character.CodeName, out npc))
        {
            error = $"Native NPC not in current spawn state: {link.Owner.Character.CodeName}; region={PlayerPosition.Region.Id}; actual=({PlayerPosition.X},{PlayerPosition.Y}); no teleport request sent";
            return false;
        }
        if (!npc.TrySelect())
        {
            error = $"Native NPC selection not confirmed: {link.Owner.Character.CodeName}; UID={npc.UniqueId}; distance={npc.DistanceToPlayer:0.###}; no teleport request sent";
            return false;
        }
        return true;
    }

    public void SendTeleportPacket(RefTeleportLink link)
    {
        var npc = SpawnManager.TryGetEntity<SpawnedBionic>(
            p => p.Id == link.Owner.AssocRefObjId && p.Record.CodeName == link.Owner.Character.CodeName, out var e) ? e : null;
        var packet = new Packet(0x705A);
        packet.WriteUInt(npc.UniqueId);
        packet.WriteByte(2);
        packet.WriteUInt(link.Target.ID);
        _teleportCallback = new AwaitCallback(null, (ushort)(Game.ClientType == GameClientType.Rigid ? 0x3077 : 0x3012));
        _teleportToken = Kernel.Bot?.TokenSource?.Token ?? new CancellationToken(true);
        Log.Notify($"[WorldNav] NPC transition submitted once: {link.Owner.CodeName}/{link.OwnerTeleport}->{link.Target.CodeName}/{link.TargetTeleport}; runtimeUID={npc.UniqueId}; refObject={npc.Id}; fee={link.Fee}; native restrictions remain server-authoritative");
        PacketManager.SendPacket(packet, PacketDestination.Server, _teleportCallback);
    }

    public TeleportOutcome AwaitTeleport(long before, Func<long> serial)
    {
        var outcome = new TeleportOutcome { Cancelled = false, Completed = false };
        try
        {
            _teleportCallback.AwaitResponseAsync(60000, _teleportToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            outcome.Cancelled = true;
            return outcome;
        }
        var deadline = Environment.TickCount64 + 10000;
        while (Current && Environment.TickCount64 < deadline && (!Game.Ready || serial() <= before))
            Thread.Sleep(50);
        var player = Game.Player;
        outcome.Completed = _teleportCallback.IsCompleted && player != null && Game.Ready;
        outcome.SerialAdvanced = serial() > before;
        outcome.Ready = Game.Ready;
        outcome.ArrivalPosition = player?.Position ?? default;
        outcome.Actor = player?.Name;
        return outcome;
    }
}
