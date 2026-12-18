using FunSro.Core.Event;

namespace FunSro.Core.Network.Handler.Agent.Inventory;

internal class InventoryItemUseResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xB04C;

    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Handles the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        if (packet.Remaining < 4 || packet.ReadByte() != 0x01)
            return;

        var sourceSlot = packet.ReadByte();
        var newAmount = packet.ReadUShort();

        if (!PacketManager.ApplyItemResponseInventory(packet, sourceSlot, newAmount)) return;

        // Subscribers may block or submit another item. Never hold admission/ledger locks here.
        EventManager.FireEvent("OnUseItem", sourceSlot);
    }
}
