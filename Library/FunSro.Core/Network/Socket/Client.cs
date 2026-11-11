using System;
using System.Net;
using System.Net.Sockets;
using FunSro.Core.Network.Protocol;

namespace FunSro.Core.Network;

public class Client() : NetBase(isClient: true)
{
    private sealed record ReceiveContext(Socket Socket, SecurityProtocol Protocol, byte[] Buffer);
    /// <summary>
    ///     Gets or sets the listener.
    /// </summary>
    /// <value>
    ///     The listener.
    /// </value>
    public Socket _listener;

    /// <summary>
    ///     Listens the specified port.
    /// </summary>
    /// <param name="port">The port.</param>
    public void Listen(ushort port)
    {
        try
        {
            _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            StartNetWorker();

            _listener.Bind(new IPEndPoint(IPAddress.Loopback, port));
            _listener.Listen(1);
            _listener.BeginAccept(OnClientConnect, null);
        }
        catch { }
    }

    /// <summary>
    ///     Listens this instance.
    /// </summary>
    private void Listen()
    {
        try
        {
            EnablePacketDispatcher = false;

            _socket?.Shutdown(SocketShutdown.Both);
            _socket?.Close();

            _listener.BeginAccept(OnClientConnect, null);
        }
        catch { }
    }

    /// <summary>
    ///     Shutdowns this instance.
    /// </summary>
    public void Shutdown()
    {
        try
        {
            EnablePacketDispatcher = false;
            IsClosing = true;

            _dispatcherThread?.Join();

            //Close Socket
            if (_socket != null)
            {
                if (_socket.Connected)
                    _socket.Shutdown(SocketShutdown.Both);

                _socket.Close();
                _socket = null;
            }

            //Close listener
            if (_listener != null)
            {
                _listener.Close();
                _listener = null;
            }

            _protocol = null;
            _dispatcherThread = null;
        }
        catch { }
    }

    /// <summary>
    ///     Called when [client connect].
    /// </summary>
    /// <param name="ar">The ar.</param>
    private void OnClientConnect(IAsyncResult ar)
    {
        try
        {
            if (IsClosing)
                return;

            EnablePacketDispatcher = true;
            _socket = _listener.EndAccept(ar);

            _protocol = new SecurityProtocol();
            _protocol.GenerateSecurity(true, true, true);

            var receive = new ReceiveContext(_socket, _protocol, new byte[_buffer.Length]);
            receive.Socket.BeginReceive(receive.Buffer, 0, receive.Buffer.Length, SocketFlags.None, OnBeginReceiveCallback, receive);

            OnConnected();
        }
        catch (Exception)
        {
            OnDisconnected();
            Listen();
        }
    }

    /// <summary>
    ///     Waits for data.
    /// </summary>
    /// <param name="ar">The ar.</param>
    private void OnBeginReceiveCallback(IAsyncResult ar)
    {
        if (IsClosing || !EnablePacketDispatcher || !ReferenceEquals(Kernel.Proxy?.Client, this))
            return;
        if (ar?.AsyncState is not ReceiveContext receive) return;
        bool Current() => !IsClosing && EnablePacketDispatcher && ReferenceEquals(Kernel.Proxy?.Client,this)
            && ReferenceEquals(_socket,receive.Socket) && ReferenceEquals(_protocol,receive.Protocol);
        if (!Current()) return;

        var receivedSize = 0;

        try
        {
            receivedSize = receive.Socket.EndReceive(ar, out var error);
            if (!Current()) return;
            if (receivedSize == 0 || error != SocketError.Success)
            {
                OnDisconnected();
                Listen();
                return;
            }

            receive.Protocol.Recv(receive.Buffer, 0, receivedSize);
        }
        catch (SocketException se)
        {
            if (Current() && se.SocketErrorCode == SocketError.ConnectionReset) //Client OnDisconnected > Mostly occurs during GW->AS switch
            {
                OnDisconnected();

                Listen();
            }
        }
        catch (HandshakeSecurityException)
        {
            if (!Current()) return;
            Log.Error("[Fatal]: Could not handshake the client, restarting client process now...");
            var owner=Kernel.Proxy;
            if (ReferenceEquals(owner?.Client,this)) owner.Shutdown();
        }
        finally
        {
            try
            {
                if (receivedSize != 0 && Current() && receive.Socket.Connected)
                    receive.Socket.BeginReceive(receive.Buffer, 0, receive.Buffer.Length, SocketFlags.None, OnBeginReceiveCallback, receive);
            }
            catch { }
        }
    }
}
