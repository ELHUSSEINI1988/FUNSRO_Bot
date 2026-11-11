using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Network;
using FunSro.Core.Network.Protocol;
using FunSro.General.PacketHandler;

namespace FunSro.General.Components;

/// <summary>
///     Polls the gateway server-list endpoint in the background and keeps
///     <see cref="Serverlist" /> up to date (used by the server status label and auto login).
/// </summary>
internal static class ServerStatusMonitor
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    private static CancellationTokenSource _cancellation;
    private static int _started;
    private static bool _reportedOffline;

    /// <summary>
    ///     Starts the monitor. Calling it more than once has no effect.
    /// </summary>
    internal static void Start()
    {
        if (Kernel.OfflineMode)
            return;
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;

        _cancellation = new CancellationTokenSource();
        Application.ApplicationExit += (_, _) => Stop();

        Task.Run(() => RunAsync(_cancellation.Token));
    }

    private static void Stop()
    {
        try
        {
            _cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // ignored
        }
    }

    private static async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await MonitorGatewayAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                ReportOfflineOnce();
            }

            try
            {
                await Task.Delay(RetryInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static async Task MonitorGatewayAsync(CancellationToken cancellationToken)
    {
        // Dùng đúng gateway mà client đang chọn (cùng nguồn với Game.Start), không hardcode
        // IP của SRO VOZ. Nếu dữ liệu client chưa load xong thì thử lại ở vòng sau.
        var host = ResolveGatewayHost();
        if (string.IsNullOrWhiteSpace(host))
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            return;
        }

        var port = Game.ReferenceManager?.GatewayInfo?.Port ?? 15779;

        using var client = new TcpClient(AddressFamily.InterNetwork);
        using (var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            connectCancellation.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(host, port, connectCancellation.Token).ConfigureAwait(false);
        }

        client.NoDelay = true;

        using var stream = client.GetStream();
        var protocol = new SecurityProtocol();
        var buffer = new byte[4096];
        var handshakeComplete = false;
        var requestPending = false;
        var requestSentAt = DateTime.MinValue;
        var nextRequestAt = DateTime.MaxValue;

        while (!cancellationToken.IsCancellationRequested && client.Connected)
        {
            if (stream.DataAvailable)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    throw new SocketException(10054);

                protocol.Recv(buffer, 0, read);

                var packets = protocol.TransferIncoming();
                if (packets != null)
                {
                    foreach (var packet in packets)
                    {
                        if (packet.Opcode == 0x2001)
                        {
                            handshakeComplete = true;
                            nextRequestAt = DateTime.UtcNow;
                        }
                        else if (packet.Opcode == 0xA101)
                        {
                            Serverlist.Update(GatewayServerListResponse.ReadServers(packet, false));
                            _reportedOffline = false;
                            requestPending = false;
                            nextRequestAt = DateTime.UtcNow + RefreshInterval;
                        }
                    }
                }
            }

            var now = DateTime.UtcNow;
            if (handshakeComplete && !requestPending && now >= nextRequestAt)
            {
                protocol.Send(new Packet(0x6101, true));
                requestPending = true;
                requestSentAt = now;
            }

            foreach (var bufferSegment in protocol.TransferOutgoing().ToArray())
                await stream.WriteAsync(bufferSegment, cancellationToken).ConfigureAwait(false);

            if (requestPending && now - requestSentAt >= ResponseTimeout)
                throw new TimeoutException("Gateway server-list response timed out.");

            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }

        if (!cancellationToken.IsCancellationRequested)
            throw new SocketException(10057);
    }

    /// <summary>
    ///     Resolves the gateway host that the client would connect to, using the same
    ///     division/gateway selection as <see cref="Game.Start" /> instead of a fixed IP.
    /// </summary>
    private static string ResolveGatewayHost()
    {
        var divisionInfo = Game.ReferenceManager?.DivisionInfo;
        if (divisionInfo?.Divisions == null || divisionInfo.Divisions.Count == 0)
            return null;

        var divisionIndex = GlobalConfig.Get<int>("FunSro.DivisionIndex");
        if (divisionIndex < 0 || divisionIndex >= divisionInfo.Divisions.Count)
            divisionIndex = 0;

        var gateways = divisionInfo.Divisions[divisionIndex].GatewayServers;
        if (gateways == null || gateways.Count == 0)
            return null;

        var gatewayIndex = GlobalConfig.Get<int>("FunSro.GatewayIndex");
        if (gatewayIndex < 0 || gatewayIndex >= gateways.Count)
            gatewayIndex = 0;

        return gateways[gatewayIndex];
    }

    private static void ReportOfflineOnce()
    {
        if (_reportedOffline)
            return;

        _reportedOffline = true;
        Serverlist.ReportOffline();
    }
}
