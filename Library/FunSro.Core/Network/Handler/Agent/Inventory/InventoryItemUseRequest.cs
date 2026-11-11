using FunSro.Core.Components;

namespace FunSro.Core.Network.Handler.Agent.Inventory;

internal sealed class InventoryItemUseRequest : IPacketHandler
{
    public ushort Opcode => 0x704C;
    public PacketDestination Destination => PacketDestination.Server;
    public void Invoke(Packet packet) => ItemUseEvidence.Request(Kernel.Proxy?.Server, packet);
}
