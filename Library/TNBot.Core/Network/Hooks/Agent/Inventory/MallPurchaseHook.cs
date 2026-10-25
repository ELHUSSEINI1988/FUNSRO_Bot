#if !LITE
using TNBot.Core.Components;

namespace TNBot.Core.Network.Hooks.Agent.Inventory;

internal class MallPurchaseHook : IPacketHook
{
    public ushort Opcode => 0x7034;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        var bytes = packet.GetBytes();
        if (bytes.Length != 0 && bytes[0] == 24 && VipRepairMall.Busy)
        {
            Log.Notify("Item Mall: hãy chờ giao dịch tự mua kết thúc trước khi mua thủ công.");
            return null;
        }

        return packet;
    }
}
#endif
