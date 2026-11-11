using System.Linq;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Core.Network.Handler.Agent.Teleport;

internal class TeleportRequest : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x705A;

    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Server;

    /// <summary>
    ///     Handles the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        var teleporterUniqueId = packet.ReadUInt();
        var teleportType = (TeleportType)packet.ReadByte();
        if (teleportType == TeleportType.Guide || teleportType == TeleportType.RUNTIME_PORTAL)
        {
            var operation = packet.ReadByte();
            return;
        }

        var destination = packet.ReadUInt();

        if (!SpawnManager.TryGetEntity<SpawnedBionic>(teleporterUniqueId, out var portal))
        {
            Log.Warn($"[Gate] Native client transition: runtimeUID={teleporterUniqueId}; type={(byte)teleportType}; destinationRef={destination}; spawnedObject=unresolved");
            return;
        }

        Log.Notify($"[Gate] Native client transition: runtimeUID={teleporterUniqueId}; refObject={portal.Id}; type={(byte)teleportType}; destinationRef={destination}; sourceRegion={Game.Player.Position.Region.Id}");

        Game.Player.Teleportation = new Teleportation
        {
            Destination = Game.ReferenceManager.TeleportData.FirstOrDefault(t => t.ID == destination),
        };

        EventManager.FireEvent("OnRequestTeleport", destination, portal.Record.CodeName);
    }
}
