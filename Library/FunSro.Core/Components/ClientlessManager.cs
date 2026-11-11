using System.Threading.Tasks;
using FunSro.Core.Event;
using FunSro.Core.Network;

namespace FunSro.Core.Components;

public class ClientlessManager
{
    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    internal static void Initialize()
    {
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnAgentServerConnected", OnAgentServerConnected);
    }

    /// <summary>
    ///     Kills the client.
    /// </summary>
    public static void GoClientless()
    {
        if (Kernel.Proxy.Client != null)
            Kernel.Proxy.Client.Shutdown();

        Game.Clientless = true;

        KeepAlivePacketWorker();
    }

    /// <summary>
    ///     Requests the server list.
    /// </summary>
    public static void RequestServerList()
    {
        if (!Kernel.Proxy.IsConnectedToGatewayserver)
            return;

        PacketManager.SendPacket(new Packet(0x6101, true), PacketDestination.Server);
    }

    /// <summary>
    ///     Called when [agent server disconnected].
    /// </summary>
    private static void OnAgentServerDisconnected()
    {
        if (!Game.Clientless)
            return;

        // Recovery is owned by General's bounded, opt-in controller; no second reconnect loop here.
        EventManager.FireEvent("OnClientlessReconnectRequested");
    }

    /// <summary>
    ///     Called when [agent server connected].
    /// </summary>
    private static void OnAgentServerConnected()
    {
        if (!Game.Clientless)
            return;

        KeepAlivePacketWorker();
    }

    /// <summary>
    ///     Pings the server.
    /// </summary>
    private static async void KeepAlivePacketWorker()
    {
        var proxy = Kernel.Proxy;
        while (ReferenceEquals(proxy, Kernel.Proxy) && proxy.IsConnectedToAgentserver)
        {
            await Task.Delay(10000);
            if (!ReferenceEquals(proxy, Kernel.Proxy) || !proxy.IsConnectedToAgentserver) return;
            PacketManager.SendPacket(new Packet(0x2002), PacketDestination.Server);
        }
    }
}
