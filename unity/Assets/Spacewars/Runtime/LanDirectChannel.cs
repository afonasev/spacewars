using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class LanDirectDirectory
    {
        public long Generation;
        public int Device;
        public LanDirectPeer[] Peers;
    }

    internal sealed class LanDirectPeer
    {
        public int Device, Port;
        public string Address;
        public int[] Seats;
        public byte[] Key;
    }

    internal sealed class LanDirectMessage
    {
        public long Generation, Sequence, Tick;
        public int Device, Seat, Team;
        public bool Ack;
        public string Text;
        public TeamSignalKind? Signal;
        public NavPoint Point;
    }

    // Addressed communication among last confirmed members. The room grants an
    // independent key per pair; discovery never carries keys or private content.
    internal sealed class LanDirectChannel : IDisposable
    {
        private const int Header = 32, MaxDatagram = 1024, Batch = 32, Attempts = 5;
        private const double RetrySeconds = .25;
        private readonly Socket socket;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly byte[] buffer = new byte[MaxDatagram + 1];
        private Link[] peers = Array.Empty<Link>();
        private long generation, sequence;
        private int device;

        private sealed class Link
        {
            internal LanDirectPeer Peer;
            internal IPEndPoint Address;
            internal long Received;
            internal readonly Queue<(long Sequence, byte[] Data)> Pending = new();
            internal int AttemptsSent;
            internal double RetryAt;

            internal void Advance()
            {
                Pending.Dequeue();
                AttemptsSent = 0;
                RetryAt = 0;
            }
        }

        internal LanDirectChannel()
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Any, 0));
                socket.Blocking = false;
            }
            catch { socket.Dispose(); throw; }
        }

        internal bool Available => peers.Length > 0;
        internal int Port => ((IPEndPoint)socket.LocalEndPoint).Port;

        internal void Update(LanDirectDirectory directory)
        {
            if (generation != directory.Generation) Reset();
            generation = directory.Generation;
            device = directory.Device;
            peers = directory.Peers.Where(peer => peer.Key?.Length == Header && peer.Seats != null &&
                    peer.Port > 0 && peer.Port <= 65535 && IPAddress.TryParse(peer.Address, out _))
                .Select(peer =>
                {
                    var address = new IPEndPoint(IPAddress.Parse(peer.Address), peer.Port);
                    var link = peers.FirstOrDefault(item => item.Peer.Device == peer.Device &&
                        item.Address.Equals(address) && item.Peer.Key.SequenceEqual(peer.Key));
                    if (link == null) return new Link { Peer = peer, Address = address };
                    link.Peer = peer;
                    return link;
                }).ToArray();
        }

        internal void Reset()
        {
            generation = sequence = 0;
            peers = Array.Empty<Link>();
        }

        internal bool Send(LanDirectMessage message, Func<int, bool> audience)
        {
            if (generation == 0) return false;
            var recipients = peers.Where(link => link.Peer.Seats.Any(audience)).ToArray();
            if (recipients.Any(link => link.Pending.Count == Batch)) return false;
            message.Generation = generation;
            message.Device = device;
            message.Sequence = ++sequence;
            var body = Encoding.UTF8.GetBytes(LanJson.Write(message));
            if (body.Length > MaxDatagram - Header) return false;
            foreach (var link in recipients)
            {
                link.Pending.Enqueue((message.Sequence, Sign(link, body)));
                Flush(link, clock.Elapsed.TotalSeconds);
            }
            return true;
        }

        private static byte[] Sign(Link link, byte[] body)
        {
            var data = new byte[body.Length + Header];
            Buffer.BlockCopy(body, 0, data, Header, body.Length);
            using var hmac = new HMACSHA256(link.Peer.Key);
            Buffer.BlockCopy(hmac.ComputeHash(body), 0, data, 0, Header);
            return data;
        }

        private void SendDatagram(Link link, byte[] data)
        {
            try { socket.SendTo(data, link.Address); }
            catch (SocketException) { }
        }

        private void Flush(Link link, double now)
        {
            if (link.Pending.Count == 0 || now < link.RetryAt) return;
            if (link.AttemptsSent == Attempts) link.Advance();
            if (link.Pending.Count == 0) return;
            SendDatagram(link, link.Pending.Peek().Data);
            link.AttemptsSent++;
            link.RetryAt = now + RetrySeconds;
        }

        internal void Pump(Func<LanDirectMessage, bool> receive)
        {
            if (generation == 0) return;
            EndPoint source = new IPEndPoint(IPAddress.Any, 0);
            for (int i = 0; i < Batch && socket.Poll(0, SelectMode.SelectRead); i++)
            {
                try
                {
                    int length = socket.ReceiveFrom(buffer, ref source);
                    if (length <= Header || length > MaxDatagram) continue;
                    var link = peers.FirstOrDefault(peer => peer.Address.Equals(source));
                    if (link == null) continue;
                    using var hmac = new HMACSHA256(link.Peer.Key);
                    var expected = hmac.ComputeHash(buffer, Header, length - Header);
                    if (!CryptographicOperations.FixedTimeEquals(expected, new ReadOnlySpan<byte>(buffer, 0, Header))) continue;
                    var message = LanJson.Read<LanDirectMessage>(Encoding.UTF8.GetString(buffer, Header, length - Header));
                    if (message == null || message.Generation != generation || message.Device != link.Peer.Device ||
                        message.Sequence <= 0) continue;
                    if (message.Ack)
                    {
                        if (link.Pending.Count != 0 && link.Pending.Peek().Sequence == message.Sequence)
                            link.Advance();
                        continue;
                    }
                    if (!link.Peer.Seats.Contains(message.Seat)) continue;
                    if (message.Sequence > link.Received)
                    {
                        if (!receive(message)) continue;
                        link.Received = message.Sequence;
                    }
                    var ack = new LanDirectMessage { Generation = generation, Device = device, Sequence = message.Sequence, Ack = true };
                    SendDatagram(link, Sign(link, Encoding.UTF8.GetBytes(LanJson.Write(ack))));
                }
                catch (SocketException) { break; }
                catch (JsonException) { }
            }
            double now = clock.Elapsed.TotalSeconds;
            foreach (var link in peers) Flush(link, now);
        }

        public void Dispose() => socket.Dispose();
    }
}
