using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Spacewars.Runtime
{
    internal sealed class InternetRoomWire : IDisposable
    {
        private readonly TcpClient client;
        private readonly SslStream stream;
        internal IPEndPoint Remote { get; }
        internal static string Fingerprint(X509Certificate cert)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(cert.GetRawCertData())).Replace("-", "").ToLowerInvariant();
        }

        private InternetRoomWire(TcpClient client, string pin = null)
        {
            this.client = client;
            try
            {
                client.NoDelay = true;
                Remote = (IPEndPoint)client.Client.RemoteEndPoint;
                stream = new SslStream(client.GetStream(), false, (_, cert, chain, errors) =>
                    pin == null ? errors == SslPolicyErrors.None : cert != null && Fingerprint(cert) == pin);
            }
            catch { client.Dispose(); throw; }
        }

        internal static async Task<InternetRoomWire> Dial(string host, int port, string pin, TimeSpan timeout,
            CancellationToken cancellation)
        {
            bool ipv6 = Socket.OSSupportsIPv6;
            var client = new TcpClient(ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
            var socket = client.Client;
            if (ipv6) socket.DualMode = true;
            InternetRoomWire wire = null;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(timeout);
            using var abort = deadline.Token.Register(client.Dispose);
            try
            {
                deadline.Token.ThrowIfCancellationRequested();
                // TcpClient.EndConnect consults the reference cleared by Dispose on
                // Unity Mono. Keep the socket until its pending operation completes.
                await Task.Factory.FromAsync((callback, state) => socket.BeginConnect(host, port, callback, state),
                    socket.EndConnect, null).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                wire = new InternetRoomWire(client, pin);
                await wire.stream.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12, false).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                return wire;
            }
            catch
            {
                wire?.Dispose();
                client.Dispose();
                throw;
            }
        }

        internal static async Task<InternetRoomWire> Accept(TcpClient client, X509Certificate2 certificate,
            CancellationToken cancellation)
        {
            var wire = new InternetRoomWire(client);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var abort = deadline.Token.Register(client.Dispose);
            try
            {
                await wire.stream.AuthenticateAsServerAsync(certificate, false, SslProtocols.Tls12, false)
                    .ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                return wire;
            }
            catch { wire.Dispose(); throw; }
        }

        private async Task Fill(byte[] data, CancellationToken cancellation)
        {
            int offset = 0;
            while (offset < data.Length)
            {
                int count = await stream.ReadAsync(data, offset, data.Length - offset, cancellation).ConfigureAwait(false);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
        }

        internal async Task<byte[]> Read(int limit, CancellationToken cancellation)
        {
            var header = new byte[4];
            await Fill(header, cancellation).ConfigureAwait(false);
            int size = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
            if (size <= 0 || size > limit) throw new InvalidDataException("Internet room frame length");
            var data = new byte[size];
            await Fill(data, cancellation).ConfigureAwait(false);
            return data;
        }

        internal Task Write(byte[] data, CancellationToken cancellation)
        {
            var frame = new byte[4 + data.Length];
            frame[0] = (byte)(data.Length >> 24);
            frame[1] = (byte)(data.Length >> 16);
            frame[2] = (byte)(data.Length >> 8);
            frame[3] = (byte)data.Length;
            Buffer.BlockCopy(data, 0, frame, 4, data.Length);
            return stream.WriteAsync(frame, 0, frame.Length, cancellation);
        }

        internal Task SendControl(object control, CancellationToken cancellation) =>
            Write(System.Text.Encoding.UTF8.GetBytes(LanJson.Write(control)), cancellation);

        internal async Task<JObject> ReadControl(CancellationToken cancellation) =>
            JObject.Parse(LanPacket.Text(await Read(64 * 1024, cancellation).ConfigureAwait(false)));

        internal async Task Finish(Task pending, Func<CancellationToken, Task> finalMessage)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            using var abort = timeout.Token.Register(Dispose);
            try
            {
                if (pending != null) await pending.ConfigureAwait(false);
                await finalMessage(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error)) { }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            client.Dispose();
            stream.Dispose();
        }
    }

    // TLS and network I/O progress asynchronously. Pump retains single-writer
    // ownership of the ordered game protocol and its packet queues.
    internal sealed class InternetRoomConnection : ILanRoomConnection
    {
        internal sealed class Transport
        {
            internal InternetRoomWire Wire;
            internal string Path;
        }

        private readonly CancellationTokenSource lifetime = new();
        private readonly Task<Transport> connecting;
        private readonly Queue<byte[]> controls = new();
        private byte[] newestFrame;
        private int controlBytes, writingBytes;
        private Task<byte[]> reading;
        private Task writing;
        private Transport transport;

        internal InternetRoomConnection(Func<CancellationToken, Task<Transport>> connect) =>
            connecting = connect(lifetime.Token);

        public bool Closed { get; private set; }
        public IPEndPoint Remote => transport?.Wire.Remote;
        internal string Path => transport?.Path;
        internal long SentBytes { get; private set; }
        internal long ReceivedBytes { get; private set; }

        public bool CanQueueFrame => !Closed && newestFrame == null;

        public bool TrySend(byte[] message, bool replaceable = false)
        {
            if (Closed || message == null || message.Length == 0 || message.Length > LanRoomConnection.MaxMessageBytes)
                return false;
            if (replaceable) newestFrame = message;
            else
            {
                if (controls.Count >= 64 || controlBytes + message.Length > LanRoomConnection.MaxMessageBytes) return false;
                controls.Enqueue(message);
                controlBytes += message.Length;
            }
            return true;
        }

        public void Pump(Action<byte[]> receive)
        {
            if (Closed || !connecting.IsCompleted) return;
            try
            {
                if (transport == null) transport = connecting.GetAwaiter().GetResult();
                int budget = 256 * 1024;
                for (int i = 0; i < 64 && budget > 0 && !Closed; i++)
                {
                    reading ??= transport.Wire.Read(LanRoomConnection.MaxMessageBytes, lifetime.Token);
                    if (!reading.IsCompleted) break;
                    var data = reading.GetAwaiter().GetResult();
                    reading = null;
                    budget -= data.Length;
                    ReceivedBytes += data.Length + 4;
                    receive(data);
                }
                if (Closed || writing != null && !writing.IsCompleted) return;
                if (writing != null)
                {
                    writing.GetAwaiter().GetResult();
                    SentBytes += writingBytes;
                    writing = null;
                }
                byte[] next;
                if (controls.Count > 0)
                {
                    next = controls.Dequeue();
                    controlBytes -= next.Length;
                }
                else
                {
                    next = newestFrame;
                    newestFrame = null;
                }
                if (next == null) return;
                writingBytes = next.Length + 4;
                writing = transport.Wire.Write(next, lifetime.Token);
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error)) { Dispose(); }
        }

        public void Dispose() => Close();

        internal void Close(byte[] final = null)
        {
            if (Closed) return;
            Closed = true;
            if (transport != null && final != null)
            {
                var wire = transport.Wire;
                _ = wire.Finish(writing, token => wire.Write(final, token)).ContinueWith(task =>
                {
                    _ = task.Exception;
                    lifetime.Cancel();
                    lifetime.Dispose();
                }, TaskScheduler.Default);
            }
            else
            {
                lifetime.Cancel();
                lifetime.Dispose();
                transport?.Wire.Dispose();
            }
            if (transport == null)
                connecting.ContinueWith(task =>
            {
                if (task.Status == TaskStatus.RanToCompletion) task.Result.Wire.Dispose();
                else _ = task.Exception;
            }, TaskScheduler.Default);
            reading?.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
            writing?.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
            controls.Clear();
            newestFrame = null;
        }
    }
}
