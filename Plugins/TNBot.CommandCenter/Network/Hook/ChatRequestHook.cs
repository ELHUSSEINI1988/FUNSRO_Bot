using TNBot.CommandCenter.Components;
using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Extensions;
using TNBot.Core.Network;
using TNBot.Core.Objects;

namespace TNBot.CommandCenter.Network.Hook;

internal class ChatRequestHook : IPacketHook
{
    public ushort Opcode => 0x7025;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        if (!PluginConfig.Enabled)
            return packet;

        var type = (ChatType)packet.ReadByte();
        if (type == ChatType.Private)
            return packet;

        packet.ReadByte(); // chatIndex

        if (Game.ClientType > GameClientType.Vietnam)
            packet.ReadByte(); // has linking

        if (Game.ClientType >= GameClientType.Chinese_Old)
            packet.ReadByte();

        var message = packet.ReadConditonalString();
        if (!message.StartsWith("\\"))
            return packet;

        var commandName = message.Split('\\')[1];

        CommandManager.Execute(commandName);

        return null;
    }
}
