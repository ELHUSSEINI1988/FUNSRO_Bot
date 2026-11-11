using FunSro.Core.Network;
using FunSro.General.Components;

namespace FunSro.General.PacketHandler
{
    internal class GatewayLoginRequestHook : IPacketHook
    {
        public ushort Opcode => 0x610A;

        public PacketDestination Destination => PacketDestination.Server;

        public Packet ReplacePacket(Packet packet)
        {
            AutoLogin.Cts?.Cancel();
            if (LoginRecovery.Current(LoginRecovery.Generation))
                LoginRecovery.Policy.TrySubmitAuthentication(LoginRecovery.Generation, System.Environment.TickCount64);
            LoginRecovery.Publish();
            return packet;
        }
    }
}
