using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace Spacewars.Runtime
{
    internal interface ILanRoomConnection : IDisposable
    {
        bool Closed { get; }
        bool CanQueueFrame { get; }
        IPEndPoint Remote { get; }
        bool TrySend(byte[] message, bool replaceable = false);
        void Pump(Action<byte[]> receive);
    }

    // Pumped by the room's single writer. TCP supplies ordered delivery; this layer
    // bounds memory and work per frame before the room decodes a message.
    internal sealed class LanRoomConnection : ILanRoomConnection
    {
        internal const int MaxMessageBytes = 2 * 1024 * 1024;
        private const int MaxControlMessages = 64;
        internal const int FrameBudget = 256 * 1024;
        private readonly Socket socket;
        private readonly Queue<byte[]> controls = new Queue<byte[]>();
        private readonly byte[] header = new byte[4];
        private byte[] incoming, current, newestFrame;
        private int received, sent, controlBytes;
        private bool connecting;

        internal LanRoomConnection(Socket socket, bool connecting = false)
        {
            this.socket = socket;
            this.connecting = connecting;
            socket.Blocking = false;
            socket.NoDelay = true;
        }

        public bool Closed { get; private set; }
        public bool CanQueueFrame => !Closed && newestFrame == null;
        public IPEndPoint Remote => (IPEndPoint)socket.RemoteEndPoint;

        internal static LanRoomConnection Connect(IPEndPoint endpoint)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                var connection = new LanRoomConnection(socket);
                try { socket.Connect(endpoint); }
                catch (SocketException error) when (Pending(error)) { connection.connecting = true; }
                return connection;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        public bool TrySend(byte[] message, bool replaceable = false)
        {
            if (Closed || message == null || message.Length == 0 || message.Length > MaxMessageBytes) return false;
            if (!replaceable && (controls.Count >= MaxControlMessages || controlBytes + message.Length + 4 > MaxMessageBytes)) return false;
            var framed = new byte[message.Length + 4];
            framed[0] = (byte)(message.Length >> 24);
            framed[1] = (byte)(message.Length >> 16);
            framed[2] = (byte)(message.Length >> 8);
            framed[3] = (byte)message.Length;
            Buffer.BlockCopy(message, 0, framed, 4, message.Length);
            if (replaceable) newestFrame = framed;
            else
            {
                controls.Enqueue(framed);
                controlBytes += framed.Length;
            }
            return true;
        }

        public void Pump(Action<byte[]> receive)
        {
            if (Closed) return;
            try
            {
                if (connecting)
                {
                    if (socket.Poll(0, SelectMode.SelectError)) { Dispose(); return; }
                    if (!socket.Poll(0, SelectMode.SelectWrite)) return;
                    if ((int)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error) != 0) { Dispose(); return; }
                    connecting = false;
                }
                Read(receive);
                if (!Closed) Write();
            }
            catch (SocketException error) when (Pending(error)) { }
            catch (SocketException) { Dispose(); }
        }

        private void Read(Action<byte[]> receive)
        {
            int budget = FrameBudget;
            for (int messages = 0; budget > 0 && messages < MaxControlMessages && !Closed;)
            {
                var buffer = incoming ?? header;
                int count = socket.Receive(buffer, received, Math.Min(buffer.Length - received, budget), SocketFlags.None, out var error);
                if (error == SocketError.WouldBlock) return;
                if (error != SocketError.Success || count == 0) { Dispose(); return; }
                budget -= count;
                received += count;
                if (received != buffer.Length) continue;
                received = 0;
                if (incoming == null)
                {
                    int size = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
                    if (size <= 0 || size > MaxMessageBytes) { Dispose(); return; }
                    incoming = new byte[size];
                }
                else
                {
                    incoming = null;
                    messages++;
                    receive(buffer);
                }
            }
        }

        private void Write()
        {
            int budget = FrameBudget;
            while (budget > 0)
            {
                if (current == null)
                {
                    if (controls.Count > 0)
                    {
                        current = controls.Dequeue();
                        controlBytes -= current.Length;
                    }
                    else
                    {
                        current = newestFrame;
                        newestFrame = null;
                        if (current == null) return;
                    }
                }
                int count = socket.Send(current, sent, Math.Min(current.Length - sent, budget), SocketFlags.None, out var error);
                if (error == SocketError.WouldBlock) return;
                if (error != SocketError.Success || count == 0) { Dispose(); return; }
                sent += count;
                budget -= count;
                if (sent != current.Length) continue;
                current = null;
                sent = 0;
            }
        }

        private static bool Pending(SocketException error) =>
            error.SocketErrorCode == SocketError.WouldBlock || error.SocketErrorCode == SocketError.InProgress ||
            error.SocketErrorCode == SocketError.AlreadyInProgress;

        public void Dispose()
        {
            if (Closed) return;
            Closed = true;
            socket.Dispose();
            controls.Clear();
            incoming = current = newestFrame = null;
        }
    }

    internal sealed class LanRoomListener : IDisposable
    {
        private readonly Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        internal LanRoomListener()
        {
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Any, 0));
                socket.Listen(8);
                socket.Blocking = false;
            }
            catch { socket.Dispose(); throw; }
        }

        internal int Port => ((IPEndPoint)socket.LocalEndPoint).Port;

        internal ILanRoomConnection Accept()
        {
            if (!socket.Poll(0, SelectMode.SelectRead)) return null;
            var accepted = socket.Accept();
            try { return new LanRoomConnection(accepted); }
            catch { accepted.Dispose(); throw; }
        }

        public void Dispose() => socket.Dispose();
    }

    internal sealed class LanRoomDiscovery : IDisposable
    {
        private const int DefaultDiscoveryPort = 42543;
        private readonly int discoveryPort = DefaultDiscoveryPort;
        private const int DatagramSize = 1024;
        private static readonly byte[] Query = { 83, 87, 76, 65, 78, 1 };
        private readonly Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        private readonly byte[] datagram = new byte[DatagramSize + 1];

        internal LanRoomDiscovery(bool host)
        {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (int.TryParse(Environment.GetEnvironmentVariable("SPACEWARS_QA_LAN_DISCOVERY_PORT"), out int qaPort)
                && qaPort >= 1024 && qaPort <= 65535)
                discoveryPort = qaPort;
#endif
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
                if (host) socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.Bind(new IPEndPoint(IPAddress.Any, host ? discoveryPort : 0));
                socket.Blocking = false;
            }
            catch { socket.Dispose(); throw; }
        }

        internal void Search()
        {
            Send(Query, new IPEndPoint(IPAddress.Broadcast, discoveryPort));
            Send(Query, new IPEndPoint(IPAddress.Loopback, discoveryPort));
        }

        internal void Reply(byte[] announcement) => Read((count, sender) =>
        {
            if (count != Query.Length) return;
            for (int i = 0; i < count; i++) if (datagram[i] != Query[i]) return;
            Send(announcement, sender);
        });

        internal void Collect(Action<byte[], IPEndPoint> found) => Read((count, sender) =>
        {
            var bytes = new byte[count];
            Buffer.BlockCopy(datagram, 0, bytes, 0, count);
            found(bytes, (IPEndPoint)sender);
        });

        private void Read(Action<int, EndPoint> read)
        {
            EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
            for (int i = 0; i < 32 && socket.Poll(0, SelectMode.SelectRead); i++)
            {
                try
                {
                    int count = socket.ReceiveFrom(datagram, ref sender);
                    if (count > 0 && count <= DatagramSize) read(count, sender);
                }
                catch (SocketException) { return; }
            }
        }

        private void Send(byte[] bytes, EndPoint target)
        {
            if (bytes == null || bytes.Length > DatagramSize) return;
            try { socket.SendTo(bytes, target); }
            catch (SocketException) { } // The next discovery poll retries if an interface was unavailable.
        }

        public void Dispose() => socket.Dispose();
    }
}
