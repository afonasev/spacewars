using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Spacewars.Runtime
{
    internal sealed class InternetCatalogActivity
    {
        public int Waiting { get; set; }
        public int Playing { get; set; }
        public int Day { get; set; }
        public int Week { get; set; }
    }

    internal sealed class InternetCatalogSnapshot
    {
        public LanAnnouncement[] Rooms;
        public InternetCatalogActivity Activity;
    }

    internal sealed class InternetRoomService
    {
        private readonly string host, pin;
        private readonly int port;
        private readonly bool forceRelay;
        internal bool BlockDirect { get; }
        private static readonly TimeSpan ServiceDeadline = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan DirectDeadline = TimeSpan.FromSeconds(1);

        internal InternetRoomService(Uri address, string pin = null, bool forceRelay = false, bool blockDirect = false)
        {
            this.host = address.DnsSafeHost;
            this.port = address.Port;
            this.pin = pin;
            this.forceRelay = forceRelay;
            BlockDirect = blockDirect;
        }

        internal static bool NetworkError(Exception error) => error is IOException or SocketException or
            AuthenticationException or OperationCanceledException or ObjectDisposedException or
            JsonException or TimeoutException or CryptographicException;

        internal static bool IsPin(string value) => value?.Length == 64 &&
            System.Linq.Enumerable.All(value, ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

        internal async Task<InternetRoomWire> Open(object request, CancellationToken cancellation)
        {
            var wire = await InternetRoomWire.Dial(host, port, pin, ServiceDeadline, cancellation).ConfigureAwait(false);
            try
            {
                await wire.SendControl(request, cancellation).ConfigureAwait(false);
                return wire;
            }
            catch { wire.Dispose(); throw; }
        }

        internal async Task<LanAnnouncement[]> List(CancellationToken cancellation) =>
            (await ReadCatalog(cancellation).ConfigureAwait(false)).Rooms;

        internal async Task<InternetCatalogSnapshot> ReadCatalog(CancellationToken cancellation)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(ServiceDeadline);
            using var wire = await Open(new { op = "list" }, deadline.Token).ConfigureAwait(false);
            using var abort = deadline.Token.Register(wire.Dispose);
            var response = await wire.ReadControl(deadline.Token).ConfigureAwait(false);
            return new InternetCatalogSnapshot {
                Rooms = response["rooms"]?.ToObject<LanAnnouncement[]>() ?? throw new InvalidDataException("Internet room directory"),
                Activity = response["activity"]?.ToObject<InternetCatalogActivity>()
            };
        }

        internal ILanRoomConnection Connect(string id, bool resume) => new InternetRoomConnection(async cancellation =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(ServiceDeadline);
            if (!forceRelay)
            {
                try
                {
                    using var lookup = await Open(new { op = "connect", id, resume }, deadline.Token).ConfigureAwait(false);
                    using var abort = deadline.Token.Register(lookup.Dispose);
                    var response = await lookup.ReadControl(deadline.Token).ConfigureAwait(false);
                    string address = (string)response["address"], directPin = (string)response["pin"];
                    int directPort = (int?)response["port"] ?? 0;
                    if (IPAddress.TryParse(address, out _) &&
                        IsPin(directPin) && directPort > 0 && directPort <= 65535)
                    {
                        var direct = await InternetRoomWire.Dial(address, directPort, directPin, DirectDeadline, deadline.Token)
                            .ConfigureAwait(false);
                        return new InternetRoomConnection.Transport { Wire = direct, Path = "direct" };
                    }
                }
                catch (Exception error) when (NetworkError(error) && !deadline.IsCancellationRequested) { }
            }

            var relay = await Open(new { op = "relay", id, resume }, deadline.Token).ConfigureAwait(false);
            using var relayAbort = deadline.Token.Register(relay.Dispose);
            try
            {
                var response = await relay.ReadControl(deadline.Token).ConfigureAwait(false);
                if ((bool?)response["ready"] != true) throw new IOException("Internet relay unavailable");
                return new InternetRoomConnection.Transport { Wire = relay, Path = "relay" };
            }
            catch { relay.Dispose(); throw; }
        });

        internal ILanRoomConnection Attach(string id, string secret, string offer) =>
            new InternetRoomConnection(async cancellation =>
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(ServiceDeadline);
                var wire = await Open(new { op = "attach", id, secret, offer }, deadline.Token).ConfigureAwait(false);
                using var abort = deadline.Token.Register(wire.Dispose);
                try
                {
                    if ((bool?)(await wire.ReadControl(deadline.Token).ConfigureAwait(false))["ready"] != true)
                        throw new IOException("Internet relay attachment failed");
                    return new InternetRoomConnection.Transport { Wire = wire, Path = "relay" };
                }
                catch { wire.Dispose(); throw; }
            });
        internal InternetRoomConnection Communicate(string id, int device, string token) =>
            new InternetRoomConnection(async cancellation =>
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(ServiceDeadline);
                var wire = await Open(new { op = "communications", id, device, token }, deadline.Token).ConfigureAwait(false);
                using var abort = deadline.Token.Register(wire.Dispose);
                try
                {
                    if ((bool?)(await wire.ReadControl(deadline.Token).ConfigureAwait(false))["ready"] != true)
                        throw new IOException("Internet room communication unavailable");
                    return new InternetRoomConnection.Transport { Wire = wire, Path = "communications" };
                }
                catch { wire.Dispose(); throw; }
            });
    }

    internal sealed class InternetRoomPublisher : IDisposable
    {
        private readonly InternetRoomService service;
        private readonly TcpListener listener;
        private readonly X509Certificate2 certificate;
        private readonly string certificatePin, secret;
        private readonly CancellationTokenSource lifetime = new();
        private Task<InternetRoomWire> opening;
        private InternetRoomWire control;
        private Task<JObject> reading;
        private Task writing;
        private readonly Queue<object> communications = new();
        private bool publishDirty = true;
        private bool suspendForEvidence;
        private double nextUpdate;
        internal InternetRoomCommunications Messages { get; } = new();
        private bool closing;
        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        internal InternetRoomService ReplayService => service;
        internal string ReplaySecret => secret;
        internal bool Published { get; private set; }

        internal InternetRoomPublisher(InternetRoomService service)
        {
            this.service = service;
            using var random = RandomNumberGenerator.Create();
            var bytes = new byte[32];
            random.GetBytes(bytes);
            secret = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            certificate = InternetRoomCertificate.Create();
            certificatePin = InternetRoomWire.Fingerprint(certificate);
            listener = new TcpListener(Socket.OSSupportsIPv6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
            try
            {
                if (listener.Server.AddressFamily == AddressFamily.InterNetworkV6) listener.Server.DualMode = true;
                listener.Start(8);
            }
            catch { certificate.Dispose(); throw; }
        }

        internal ILanRoomConnection Accept()
        {
            if (suspendForEvidence || !listener.Pending()) return null;
            var client = listener.AcceptTcpClient();
            if (service.BlockDirect)
            {
                client.Dispose();
                return null;
            }
            return new InternetRoomConnection(async cancellation => new InternetRoomConnection.Transport
            {
                Wire = await InternetRoomWire.Accept(client, certificate, cancellation).ConfigureAwait(false),
                Path = "direct"
            });
        }

        private async Task<InternetRoomWire> Publish(LanAnnouncement room)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            var wire = await service.Open(new { op = "host", room, pin = certificatePin, secret }, deadline.Token)
                .ConfigureAwait(false);
            using var abort = deadline.Token.Register(wire.Dispose);
            try
            {
                var reply = await wire.ReadControl(deadline.Token).ConfigureAwait(false);
                if ((bool?)reply["ready"] != true) throw new IOException("Internet room publication failed");
                return wire;
            }
            catch { wire.Dispose(); throw; }
        }

        private readonly System.Collections.Generic.Dictionary<string, long> pendingStarts = new();

        internal void RecordStart()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var id in pendingStarts.Where(pair => pair.Value <= now - 604800).Select(pair => pair.Key).ToArray())
                pendingStarts.Remove(id);
            pendingStarts.Add(Guid.NewGuid().ToString("N"), now);
            Changed();
        }

        internal void Changed() => publishDirty = true;

#if UNITY_EDITOR || UNITY_INCLUDE_TESTS || DEVELOPMENT_BUILD
        internal void SuspendForEvidence(bool value)
        {
            suspendForEvidence = value;
            if (value) Reset();
            else nextUpdate = 0;
        }
#endif

        internal bool Send(object message)
        {
            if (!Published || communications.Count >= 32) return false;
            communications.Enqueue(message);
            return true;
        }

        internal void Pump(LanAnnouncement room, double now, Action<ILanRoomConnection> relay,
            Func<InternetRoomRights> rightsSnapshot)
        {
            if (suspendForEvidence) return;
            try
            {
                if (control == null)
                {
                    if (now < nextUpdate) return;
                    opening ??= Publish(room);
                    if (!opening.IsCompleted) return;
                    control = opening.GetAwaiter().GetResult();
                    opening = null;
                    Published = true;
                }
                if (writing != null && writing.IsCompleted)
                {
                    writing.GetAwaiter().GetResult();
                    writing = null;
                }
                if (writing == null)
                {
                    if (now >= nextUpdate || publishDirty)
                    {
                        nextUpdate = now + 0.75;
                        publishDirty = false;
                        var starts = pendingStarts.Take(32).Select(pair => new { Id = pair.Key, At = pair.Value }).ToArray();
                        writing = control.SendControl(new { op = "publish", room, rights = rightsSnapshot(), starts }, lifetime.Token);
                    }
                    else if (communications.Count > 0)
                        writing = control.SendControl(communications.Dequeue(), lifetime.Token);
                }
                for (int count = 0; count < 8; count++)
                {
                    reading ??= control.ReadControl(lifetime.Token);
                    if (!reading.IsCompleted) break;
                    var message = reading.GetAwaiter().GetResult();
                    reading = null;
                    if (message["confirmedStarts"] is JArray confirmed)
                    {
                        foreach (string id in confirmed.Values<string>()) pendingStarts.Remove(id);
                        continue;
                    }
                    if ((bool?)message["replayLease"] == true) continue;
                    string offer = (string)message["offer"];
                    if (Guid.TryParseExact(offer, "N", out _))
                        relay(service.Attach(room.RoomId, secret, offer));
                    else Messages.Receive(message);
                }
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error))
            {
                Reset();
                nextUpdate = now + 1;
            }
        }

        private void Reset()
        {
            Published = false;
            publishDirty = true;
            communications.Clear();
            control?.Dispose();
            control = null;
            reading?.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
            writing?.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
            opening?.ContinueWith(task =>
            {
                if (task.Status == TaskStatus.RanToCompletion) task.Result.Dispose();
                else _ = task.Exception;
            }, TaskScheduler.Default);
            reading = null;
            writing = null;
            opening = null;
        }

        public void Dispose()
        {
            if (closing) return;
            closing = true;
            listener.Stop();
            certificate.Dispose();
            var wire = control;
            var pendingWrite = writing;
            control = null;
            Reset();
            if (wire == null)
            {
                lifetime.Cancel();
                lifetime.Dispose();
                return;
            }
            _ = wire.Finish(pendingWrite, token => wire.SendControl(new { op = "close" }, token)).ContinueWith(task =>
            {
                _ = task.Exception;
                lifetime.Cancel();
                lifetime.Dispose();
            }, TaskScheduler.Default);
        }
    }
}
