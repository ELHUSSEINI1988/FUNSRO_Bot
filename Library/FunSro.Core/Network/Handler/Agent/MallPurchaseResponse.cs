#if !LITE
using FunSro.Core.Components;

namespace FunSro.Core.Network.Handler.Agent;

internal class MallPurchaseResponse : IPacketHandler
{
    public ushort Opcode => 0x7034;

    public PacketDestination Destination => PacketDestination.Server;

    public void Invoke(Packet packet)
    {
        var bytes = packet.GetBytes();
        if (bytes.Length != 0 && bytes[0] == 24)
            VipRepairMall.ObserveManualPurchase();
    }
}
#endif
