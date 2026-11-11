#nullable enable annotations

using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Network.Protocol;
using FunSro.General.Models;
using Server = FunSro.General.Models.Server;

namespace FunSro.General.Components;

internal static class AutoLogin
{
    /// <summary>
    ///     Is the auto login pending <c>true</c> otherwise; <c>false</c>
    /// </summary>
    public static volatile bool Pending;

    public static CancellationTokenSource? Cts { get; private set; }

    /// <summary>
    ///     Is the auto login handling <c>true</c> otherwise; <c>false</c>
    /// </summary>
    private static int _busy;

    internal static void CancelPending()
    {
        try { Cts?.Cancel(); } catch (ObjectDisposedException) { }
        Pending = false;
    }

    /// <summary>
    ///     Does the automatic login.
    /// </summary>
    public static async void Handle()
    {
        if (!GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin"))
        {
            Log.StatusLang("WaitingUser");
            return;
        }
        if (Kernel.OfflineMode || Game.Ready || Pending || Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        var generation = LoginRecovery.Generation;
        var proxy = Kernel.Proxy;
        var connection = proxy?.Server;
        CancellationTokenSource delaySource = null;
        try
        {
        if (!LoginRecovery.Current(generation)) return;
        var selectedAccount = Accounts.SavedAccounts?.Find(p =>
            p.Username == GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername")
        );
        if (selectedAccount == null)
        {
            Log.WarnLang("NoHaveAccountForAutoLogin");
            LoginRecovery.Fail(LoginFailure.InvalidCredentials);
            return;
        }

        var server = Serverlist.GetServerByName(selectedAccount.Servername);
        if (server == null)
        {
            Log.NotifyLang("ServerNotFound", selectedAccount.Servername);
            LoginRecovery.Fail(LoginFailure.GatewayUnavailable);
            return;
        }

        // is server check [Lazy :)]
        if (!server.Status)
        {
            Log.NotifyLang("ServerCheck");
            LoginRecovery.Fail(LoginFailure.Maintenance);
            return;
        }

        //Wait for the configured delay before sending the login request
        //It is possible to cancel in case of manual login to the server
        if (GlobalConfig.Get("FunSro.General.EnableLoginDelay", false))
        {
            var delay = Math.Clamp(GlobalConfig.Get("FunSro.General.LoginDelay", 10), 0, 600) * 1000;
            if (!LoginRecovery.Policy.DelayAuthentication(generation, delay, Environment.TickCount64)) return;
            LoginRecovery.Publish();
            delaySource = CancellationTokenSource.CreateLinkedTokenSource(LoginRecovery.Token);
            Cts = delaySource;
            await Task.Delay(delay, delaySource.Token);
        }
        if (!LoginRecovery.Current(generation) || Game.Ready || !GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin")) return;
        SendLoginRequest(selectedAccount, server, generation, proxy, connection);
        }
        catch (OperationCanceledException) { Log.Debug("[Login] Pending authentication cancelled; no automatic resend."); }
        catch (Exception ex) { Log.Warn("[Login] Initialization failed: " + ex.GetType().Name); if (LoginRecovery.Current(generation)) LoginRecovery.Fail(LoginFailure.InitializationTimeout); }
        finally
        {
            if (ReferenceEquals(Cts, delaySource)) Cts = null;
            delaySource?.Dispose();
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>
    ///     Sends the secondary password if have.
    /// </summary>
    internal static void SendSecondaryPassword()
    {
        if (!LoginRecovery.Current(LoginRecovery.Generation) || !LoginRecovery.Policy.AuthenticationSubmitted) return;
        if (Accounts.Joined == null)
            return;

        if (!GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin"))
            return;

        var secondaryPassword = Accounts.Joined.SecondaryPassword;

        if (string.IsNullOrWhiteSpace(secondaryPassword))
            return;

        Blowfish blowfish = new();
        byte[] key = { 0x0F, 0x07, 0x3D, 0x20, 0x56, 0x62, 0xC9, 0xEB };

        if (Game.ClientType == GameClientType.Rigid)
            key = key.Reverse().ToArray();

        blowfish.Initialize(key);

        var encodedBuffer = blowfish.Encode(Encoding.ASCII.GetBytes(secondaryPassword));

        var packet = new Packet(0x6117, true);
        packet.WriteByte(4);
        packet.WriteUShort(secondaryPassword.Length);
        packet.WriteBytes(encodedBuffer);
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Sends the login request.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="server">The server.</param>
    private static void SendLoginRequest(Account account, Server server, long generation, Proxy proxy, FunSro.Core.Network.Server connection)
    {
        if (!LoginRecovery.Current(generation) || !LoginRecovery.Policy.TrySubmitAuthentication(generation, Environment.TickCount64)) return;
        if (Kernel.OfflineMode || !Kernel.TryBeginLoginAttempt())
        {
            LoginRecovery.Fail(LoginFailure.SingleAttemptLimit);
            Log.Warn("[FunSRO] Automated login blocked by offline/single-attempt policy.");
            return;
        }
        Log.NotifyLang("LoginCredentials", server.Name);

        ushort opcode = 0x6102;
        if (Game.ClientType >= GameClientType.Chinese)
            opcode = 0x610A;

        var loginPacket = new Packet(opcode, true);
        loginPacket.WriteByte(Game.ReferenceManager.DivisionInfo.Locale);
        if (Game.ClientType == GameClientType.RuSro)
        {
            loginPacket.WriteString(GlobalConfig.Get<string>("FunSro.RuSro.login"));
            loginPacket.WriteString(GlobalConfig.Get<string>("FunSro.RuSro.password"));
        }
        else if (Game.ClientType == GameClientType.Japanese)
        {
            loginPacket.WriteString(string.Empty);
            loginPacket.WriteString(GlobalConfig.Get<string>("FunSro.JSRO.token"));
        }
        else
        {
            loginPacket.WriteString(account.Username);
            loginPacket.WriteString(account.Password);
        }

        Game.MacAddress = GenerateMacAddress();

        if (
            Game.ClientType == GameClientType.Turkey
            || Game.ClientType == GameClientType.VTC_Game
            || Game.ClientType == GameClientType.RuSro
            || Game.ClientType == GameClientType.Korean
            || Game.ClientType == GameClientType.Japanese
            || Game.ClientType == GameClientType.Taiwan
        )
            loginPacket.WriteBytes(Game.MacAddress);

        loginPacket.WriteUShort(server.Id);

        if (opcode == 0x610A)
            loginPacket.WriteByte(account.Channel);

        Accounts.Joined = account;
        Serverlist.Joining = server;
        LoginRecovery.Publish();
        if (LoginRecovery.Current(generation) && !Game.Ready && !PacketManager.SendIfCurrent(loginPacket, proxy, connection))
            LoginRecovery.Fail(LoginFailure.NetworkFailure);
    }

    /// <summary>
    ///     Generates valid MAC address.
    /// </summary>
    /// <returns></returns>
    private static byte[] GenerateMacAddress()
    {
        Random rand = new Random();
        byte firstByte = (byte)(rand.Next(0, 256) & 0xFE);

        byte[] macBytes = new byte[6];
        macBytes[0] = firstByte;
        for (int i = 1; i < 6; i++)
        {
            macBytes[i] = (byte)rand.Next(0, 256);
        }

        return macBytes;
    }

    /// <summary>
    ///     Sends the static captcha.
    /// </summary>
    public static void SendStaticCaptcha()
    {
        if (
            !GlobalConfig.Get<bool>("FunSro.General.EnableStaticCaptcha")
            || !GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin")
        )
            return;

        var captcha = GlobalConfig.Get<string>("FunSro.General.StaticCaptcha");
        captcha ??= string.Empty;

        Log.Notify("[Login] Verification response submitted; content omitted.");

        var packet = new Packet(0x6323);
        packet.WriteString(captcha);

        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Enters the game.
    /// </summary>
    /// <param name="character">The character.</param>
    public static void EnterGame(string character)
    {
        if (Kernel.OfflineMode || (Kernel.SingleLoginAttempt &&
            !string.Equals(character, ProfileManager.SelectedCharacter, StringComparison.Ordinal)))
        {
            Log.Warn("[FunSRO] Character entry blocked: authorized character mismatch.");
            return;
        }
        if (!GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin"))
            return;

        if (!LoginRecovery.ClaimCharacter()) return;

        var packet = new Packet(0x7001);
        packet.WriteString(character);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        PlayerConfig.Load(character);

        EventManager.FireEvent("OnEnterGame");
    }
}
