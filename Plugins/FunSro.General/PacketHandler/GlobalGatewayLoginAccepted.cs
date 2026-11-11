using FunSro.Core.Network;
using FunSro.General.Components;

namespace FunSro.General.PacketHandler;

public class GlobalGatewayLoginAccepted : IPacketHandler
{
    public ushort Opcode => 0x2116;

    public PacketDestination Destination => PacketDestination.Client;

    public void Invoke(Packet packet)
    {
        var isAccepted = packet.ReadByte() != 2;
        if (isAccepted)
            AutoLogin.SendSecondaryPassword();
    }
}
