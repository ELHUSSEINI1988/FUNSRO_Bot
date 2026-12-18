using System;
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
        var player = Game.Player;
        var connection = Kernel.Proxy?.Server;
        var item = Inventory.GetItemAt(slot);
        if (player == null || item == null || connection?.IsConnected != true
            || player.Inventory.Full || player.Inventory.IsSorting)
            return 0xFF;

#if !LITE
        if (!VipRepairMall.BeginPetTransfer())
            return 0xFF;

        var success = false;
#endif
        byte result;

        try
        {
            var destinationSlot = player.Inventory.GetFreeSlot();
            if (destinationSlot == byte.MaxValue) return byte.MaxValue;

            var packet = new Packet(0x7034);
            packet.WriteByte(0x1A);
            packet.WriteUInt(UniqueId);
            packet.WriteByte(slot);
            packet.WriteByte(destinationSlot);

            var callback = new AwaitCallback(response => MatchPlayerTransfer(response, UniqueId, slot, destinationSlot),
                0xB034) { ResponseOwner = connection };
            if (!PacketManager.TrySendTownService(packet, connection, callback)) return byte.MaxValue;
            try { callback.AwaitResponse(5000); }
            finally { PacketManager.RemoveCallbacks(callback); }

            if (callback.IsCompleted && ReferenceEquals(connection, Kernel.Proxy?.Server)
                && ReferenceEquals(player, Game.Player) && Inventory.GetItemAt(slot) == null
                && ReferenceEquals(player.Inventory.GetItemAt(destinationSlot), item))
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

    internal static AwaitCallbackResult MatchPlayerTransfer(Packet packet, uint pet, byte source, byte destination)
    {
        return packet.Remaining >= 8 && packet.ReadByte() == 1 && packet.ReadByte() == 26
            && packet.ReadUInt() == pet && packet.ReadByte() == source && packet.ReadByte() == destination
            ? AwaitCallbackResult.Success : AwaitCallbackResult.ConditionFailed;
    }
}
