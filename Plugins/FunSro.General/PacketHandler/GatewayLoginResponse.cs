using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network;
using FunSro.General.Components;
using View = FunSro.General.Views.View;

namespace FunSro.General.PacketHandler;

internal class GatewayLoginResponse : IPacketHandler
{
    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xA102;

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
        if (packet.ReadByte() == 0x01)
        {
            Log.NotifyLang("AuthGetewaySuccess");
            AutoLogin.Pending = false;
            LoginRecovery.Advance(LoginStage.ConnectingAgent);
            View.PendingWindow?.Hide();
            View.PendingWindow?.StopClientlessQueueTask();

            if (Game.ClientType == GameClientType.Japanese)
            {
                packet.ReadUInt(); //Token
                packet.ReadString(); //IP
                packet.ReadUShort(); //Port
                GlobalConfig.Set("FunSro.JSRO.login", packet.ReadString()); //Login
                packet.ReadByte(); //Channel
            }

            var selectedAccount = Accounts.SavedAccounts?.Find(p =>
                p.Username == GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername")
            );

            if (Game.ClientType == GameClientType.Global && selectedAccount?.Channel == 0x02)
            {
                packet.ReadUInt(); //Token
                packet.ReadString(); //IP
                packet.ReadUShort(); //Port
                packet.ReadByte(); //Channel
                GlobalConfig.Set("FunSro.JCPlanet.login", packet.ReadString()); //Login
            }

            return;
        }

        var code = packet.ReadByte();

        if (code != 26) LoginRecovery.Fail(code switch
        {
            1 => LoginFailure.InvalidCredentials,
            2 => LoginFailure.Banned,
            4 => LoginFailure.Maintenance,
            5 => LoginFailure.GatewayUnavailable,
            _ => LoginFailure.AuthenticationRejected,
        });

        switch (code)
        {
            case 1:
                Log.NotifyLang("AuthGatewayWrongIdPw");
                break;

            case 2:
                Log.NotifyLang("AuthAccountBanned");
                break;

            case 3:
                Log.NotifyLang("AuthAccountAlreadyInGame");
                break;

            case 4:
                Log.WarnLang("ServerCheck");
                break;

            case 28: // isro block
            case 29: // ksro block
            case 5:
                Log.WarnLang("ServerFull");
                break;

            case 15:
                Log.WarnLang("APIServerError");
                break;

            case 26: // queue

                LoginRecovery.Advance(LoginStage.Queued);

                var count = packet.ReadUShort();
                var timestamp = packet.ReadInt();
                var queueGeneration = LoginRecovery.Generation;

                Task.Run(() =>
                {
                    if (!LoginRecovery.Current(queueGeneration) || LoginRecovery.Policy.Stage != LoginStage.Queued) return;
                    var main = Application.OpenForms
                            .OfType<Form>()
                            .FirstOrDefault();

                    main?.BeginInvoke(() =>
                    {
                        if (!LoginRecovery.Current(queueGeneration) || LoginRecovery.Policy.Stage != LoginStage.Queued) return;
                        View.PendingWindow.Start(count, timestamp);
                        if (!GlobalConfig.Get<bool>("FunSro.General.AutoHidePendingWindow"))
                            View.PendingWindow.ShowAtTop(View.Instance);
                    });
                });

                break;

            case 43:
                Log.WarnLang("TooManyAttempts");
                break;

            default:
                Log.WarnLang("AuthFailed", code);
                break;
        }
    }
}
