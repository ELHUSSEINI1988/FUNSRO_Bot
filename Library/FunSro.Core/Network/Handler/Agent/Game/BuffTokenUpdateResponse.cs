using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Core.Network.Handler.Agent;

internal class BuffTokenUpdateResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x3077;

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
        //The player object is created at the end of the character data packet.
        //When that packet could not be parsed, the game must not be marked as ready,
        //because every component would start working with a missing player.
        if (Game.Player == null)
        {
            Log.Error("Received the buff token update before the player was loaded. Skipping packet.");
            return;
        }

        Game.Ready = true;
        Game.Player.Teleportation = null;

        Log.Debug("Game loaded!");
        EventManager.FireEvent("OnTeleportComplete");

        var itemCount = packet.ReadByte();
        for (var i = 0; i < itemCount; i++)
        {
            var itemId = packet.ReadUInt();
            var milliseconds = packet.ReadInt();
        }

        var skillCount = packet.ReadByte();
        for (var i = 0; i < skillCount; i++)
        {
            var skillId = packet.ReadUInt();
            var milliseconds = packet.ReadInt();

            var skillInfo = Game.Player.Skills.GetSkillInfoById(skillId);
            skillInfo ??= SkillManager.Buffs.Find(p => p.Id == skillId);

            skillInfo?.SetCoolDown(milliseconds);
        }
    }
}
