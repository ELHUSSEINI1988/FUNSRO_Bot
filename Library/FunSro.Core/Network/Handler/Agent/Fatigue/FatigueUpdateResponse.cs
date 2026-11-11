using FunSro.Core.Objects;

namespace FunSro.Core.Network.Handler.Agent;

internal class FatigueUpdateResponse : IPacketHandler
{
    public ushort Opcode => 0x3122;

    public PacketDestination Destination => PacketDestination.Client;

    public void Invoke(Packet packet) => FatigueStatus.Parse(packet);
}

internal class FatigueExtendedUpdateResponse : IPacketHandler
{
    public ushort Opcode => 0x3123;

    public PacketDestination Destination => PacketDestination.Client;

    public void Invoke(Packet packet) => FatigueStatus.Parse(packet);
}
