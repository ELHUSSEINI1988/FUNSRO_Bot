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
        var state = packet.ReadByte();
        var recurring = packet.ReadByte();
        Log.Debug($"[ActionState] B074 state=0x{state:X2}; recurring=0x{recurring:X2}; selectedTarget={Game.SelectedEntity?.UniqueId}");
        if (recurring == 0)
        {
            Game.Player.InAction = false;
            Log.Debug("Player has exited in action!");
            PacketManager.ObserveActionResponse(Kernel.Proxy?.Server, ended: true);
            EventManager.FireEvent("OnPlayerExitAction");
        }
        else
        {
            Game.Player.InAction = true;
            Log.Debug("Player has entered in action!");
            PacketManager.ObserveRecurringAction(Kernel.Proxy?.Server);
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
