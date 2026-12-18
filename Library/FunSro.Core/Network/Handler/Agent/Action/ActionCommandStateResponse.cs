using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Core.Network.Handler.Agent.Action;

internal class ActionCommandStateResponse : IPacketHandler
{
    /// <summary>
    ///     Invokes the specified packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        var owner = Kernel.Proxy?.Server;
        var player = Game.Player;
        if (player == null || (packet.ReceivedFrom != null && !ReferenceEquals(owner, packet.ReceivedFrom)))
            return;
        var state = packet.ReadByte();
        var recurring = packet.ReadByte();
        if (SkillManager.DetailedCombatLog)
            Log.Notify($"[Combat] B074 state=0x{state:X2} recurring=0x{recurring:X2} InAction={Game.Player?.InAction} selectedTarget={Game.SelectedEntity?.UniqueId}");
        if (recurring == 0)
        {
            player.InAction = false;
            Log.Notify($"[Combat] B074 player EXITED action");
            if (state == 0x02 && PacketManager.ObserveTrainingCancellationExit(owner, player))
                Log.Notify("[Combat] Training cancellation confirmed by B074 EXITED.");
            PacketManager.ObserveActionResponse(owner, ended: true);
            ItemUseEvidence.ObservePlayerActionState(owner, player, active: false);
            ItemUseEvidence.ReconcilePetRequests(owner, player);
            EventManager.FireEvent("OnPlayerExitAction");
        }
        else
        {
            player.InAction = true;
            Log.Notify($"[Combat] B074 player ENTERED action");
            PacketManager.ObserveRecurringAction(owner);
            ItemUseEvidence.ObservePlayerActionState(owner, player, active: true);
            EventManager.FireEvent("OnPlayerInAction");
        }
        /*
        switch (state)
        {
            case 0x01:
                Game.Player.InAction = true;
                PacketManager.ObserveActionResponse(Kernel.Proxy?.Server);
            EventManager.FireEvent("OnPlayerInAction");
                break;

            case 0x02:
                Game.Player.InAction = recurring != 0;

                PacketManager.ObserveActionResponse(Kernel.Proxy?.Server);
            EventManager.FireEvent("OnPlayerExitAction");
                break;
        }*/
    }

    #region Properites

    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xB074;

    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    #endregion Properites
}
