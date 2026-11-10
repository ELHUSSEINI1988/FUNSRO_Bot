using TNBot.Core.Network;
using TNBot.General.Components;
using TNBot.Core.Components;

namespace TNBot.General.PacketHandler;

internal class CaptchaDataResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0x2322;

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
        LoginRecovery.Fail(LoginFailure.VerificationRequired);
        // The challenge remains in the official client for the user; no retry or automatic solver.
    }
}
