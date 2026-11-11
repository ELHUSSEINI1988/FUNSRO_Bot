using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Core.Network.Handler.Agent.Entity;

internal class EntitySourcePositionUpdate : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x3028;

    /// <summary>
    ///     Invoke the packet handler
    /// </summary>
    /// <param name="packet"></param>
    public void Invoke(Packet packet)
    {
        var position = Position.FromPacket(packet);
        var uniqueId = packet.ReadUInt();

        if (uniqueId == Game.Player.UniqueId)
        {
            WaypointPositions.Record(Game.Player, position, Kernel.Proxy, "3028Source");
            Game.Player.SetSource(position);
            return;
        }

        if (!SpawnManager.TryGetEntity<SpawnedEntity>(uniqueId, out var entity))
            return;

        entity.SetSource(position);
    }
}
