using FunSro.Core;
using FunSro.Core.Network;
using FunSro.Core.Components;
using FunSro.General.Components;

namespace FunSro.General.PacketHandler;

public class GlobalSecondaryPasswordResponse : IPacketHandler
{
    public ushort Opcode => 0xA117;

    public PacketDestination Destination => PacketDestination.Client;

    public void Invoke(Packet packet)
    {
        var type = packet.ReadByte();
        if (type != 4)
            return;

        var result = packet.ReadByte();
        if (result == 1)
        {
            Log.NotifyLang("SecondaryPwSuccess");
            return;
        }

        var errorCode = packet.ReadByte();
        LoginRecovery.Fail(LoginFailure.InvalidCredentials);
        switch (errorCode)
        {
            case 1:
                Log.NotifyLang("SecondaryPwWrong");
                break;
        }
    }
}
