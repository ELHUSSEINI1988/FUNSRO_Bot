using TNBot.Core.Network;
using TNBot.General.Components;

namespace TNBot.General.PacketHandler;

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
