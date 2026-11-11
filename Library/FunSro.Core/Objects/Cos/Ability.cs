using FunSro.Core.Components;
using FunSro.Core.Network;

namespace FunSro.Core.Objects.Cos;

public class Ability : Cos
{
    /// <summary>
    ///     Deserialize the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public override void Deserialize(Packet packet)
    {
        Settings = packet.ReadInt();
        Name = packet.ReadString();

        Inventory = new InventoryItemCollection(packet);
        OwnerUniqueId = packet.ReadUInt();
        packet.ReadByte(); // inventorySlot

        if (string.IsNullOrWhiteSpace(Name))
            Name = LanguageManager.GetLangBySpecificKey("FunSro", "LabelPetName");
    }

    public override bool Terminate()
    {
        var packet = new Packet(0x7116);
        packet.WriteInt(UniqueId);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        return true;
    }

    /// <summary>
    ///     Moves the item to player.
    /// </summary>
    /// <param name="slot">The slot.</param>
    public byte MoveItemToPlayer(byte slot)
    {
        if (Game.Player.Inventory.Full || Game.Player.Inventory.IsSorting)
            return 0xFF;

#if !LITE
        if (!VipRepairMall.BeginPetTransfer())
            return 0xFF;

        var success = false;
#endif
        byte result;

        try
        {
            var destinationSlot = Game.Player.Inventory.GetFreeSlot();

            var packet = new Packet(0x7034);
            packet.WriteByte(0x1A);
            packet.WriteUInt(UniqueId);
            packet.WriteByte(slot);
            packet.WriteByte(destinationSlot);

            var callback = new AwaitCallback(MoveItemToPlayerResponse, 0xB034);
            PacketManager.SendPacket(packet, PacketDestination.Server, callback);
            callback.AwaitResponse(5000);

            if (callback.IsCompleted)
            {
#if !LITE
                success = true;
#endif
                result = destinationSlot;
            }
            else
            {
                result = 0xFF;
            }
        }
        finally
        {
#if !LITE
            VipRepairMall.EndPetTransfer(success);
#endif
        }

        return result;
    }

    private AwaitCallbackResult MoveItemToPlayerResponse(Packet packet)
    {
        if (packet.ReadByte() != 1)
            return AwaitCallbackResult.Fail;

        if (packet.ReadByte() != 26)
            return AwaitCallbackResult.ConditionFailed;

        if (packet.ReadUInt() != UniqueId)
            return AwaitCallbackResult.ConditionFailed;

        return AwaitCallbackResult.Success;
    }
}
