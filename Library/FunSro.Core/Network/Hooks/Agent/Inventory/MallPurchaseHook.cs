#if !LITE
using FunSro.Core.Components;

namespace FunSro.Core.Network.Hooks.Agent.Inventory;

internal class MallPurchaseHook : IPacketHook
{
    public ushort Opcode => 0x7034;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        var bytes = packet.GetBytes();
        if (bytes.Length != 0 && bytes[0] == 24 && VipRepairMall.Busy)
        {
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.MallPurchaseHook.ad8ce75b1b", "Item Mall: wait for auto purchase before buying manually."));
            return null;
        }

        return packet;
    }
}
#endif
