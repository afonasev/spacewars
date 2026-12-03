using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Spacewars.Runtime
{
    internal sealed class LanReplayTransfer : IDisposable
    {
        internal const int DefaultPort = 42545;
        private const int DiscoveryPort = 42546;
        private const string DiscoveryQuery = "spacewars-replays-v1";
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly SemaphoreSlim capacity = new SemaphoreSlim(4);
        private readonly TcpListener listener;
        private readonly UdpClient discovery;
        private readonly X509Certificate2 certificate;
        private readonly string directory;
        private int disposed;
        private readonly MatchReplayLibrary library;
        private readonly ConcurrentDictionary<Guid, LiveRecording> active = new ConcurrentDictionary<Guid, LiveRecording>();

        internal sealed class LiveRecording
        {
            internal readonly string Path;
            internal readonly MatchReplayLibrary.Recording Metadata;
            internal readonly NetworkReplaySession Session;
            internal long Length;

            internal LiveRecording(string path, MatchReplayLibrary.Recording metadata, NetworkReplaySession session)
            {
                Path = path;
                Metadata = metadata;
                Session = session;
            }

            internal void Publish(long length) => Interlocked.Exchange(ref Length, length);
        }

        internal LiveRecording Begin(FileStream spool, MatchReplayLibrary.Recording metadata, NetworkReplaySession session)
        {
            var recording = new LiveRecording(spool.Name, metadata, session);
            if (!active.TryAdd(metadata.Id, recording)) throw new InvalidOperationException("Replay is already recording.");
            return recording;
        }

        internal void End(Guid id) => active.TryRemove(id, out _);

        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        internal string Pin { get; }

        internal LanReplayTransfer(string directory, int port = DefaultPort)
        {
            this.directory = directory;
            Directory.CreateDirectory(directory);
            library = new MatchReplayLibrary(Path.Combine(directory, "matches"));
            string identity = Path.Combine(directory, "host.pfx");
            if (File.Exists(identity)) certificate = new X509Certificate2(File.ReadAllBytes(identity), "",
                X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
            else
            {
                certificate = InternetRoomCertificate.Create(lifetimeDays: 3650);
                File.WriteAllBytes(identity, certificate.Export(X509ContentType.Pkcs12, ""));
            }
            Pin = InternetRoomWire.Fingerprint(certificate);

            listener = new TcpListener(IPAddress.Any, port);
            try
            {
                listener.Start(8);
                if (port == DefaultPort)
                    discovery = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                _ = Accept(lifetime.Token);
                if (discovery != null) _ = Announce(lifetime.Token);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Publish(MatchReplayLibrary.Recording match, Stream recording, IEnumerable<string> members,
            IDictionary<string, long> cutoffs)
        {
            library.Import(match, recording, keep: true);
            var permissions = members.ToDictionary(Hash, token => cutoffs.TryGetValue(token, out var tick) ? tick : match.LastTick);
            ReplayFiles.Write(GrantPath(match.Id), LanJson.Write(permissions));
        }

        private string GrantPath(Guid id) => Path.Combine(directory, id.ToString("N") + ".grants");

        private static string Hash(string token)
        {
            if (!InternetRoomService.IsPin(token)) throw new InvalidDataException("Invalid replay ticket.");
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(Encoding.ASCII.GetBytes(token))).Replace("-", "");
        }

        private async Task Accept(CancellationToken cancellation)
        {
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    if (capacity.Wait(0)) _ = Serve(client, cancellation);
                    else client.Dispose();
                }
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error)) { }
        }

        private async Task Announce(CancellationToken cancellation)
        {
            try
            {
                byte[] answer = Encoding.ASCII.GetBytes(Pin);
                while (!cancellation.IsCancellationRequested)
                {
                    var query = await discovery.ReceiveAsync().ConfigureAwait(false);
                    if (query.Buffer.Length == DiscoveryQuery.Length && Encoding.ASCII.GetString(query.Buffer) == DiscoveryQuery)
                        await discovery.SendAsync(answer, answer.Length, query.RemoteEndPoint).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error)) { }
        }

        private async Task Serve(TcpClient client, CancellationToken cancellation)
        {
            try
            {
                using (client)
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    limit.CancelAfter(TimeSpan.FromMinutes(5));
                    CancellationToken token = limit.Token;
                    using var abort = token.Register(client.Dispose);
                    using var wire = await InternetRoomWire.Accept(client, certificate, token).ConfigureAwait(false);
                    var request = await wire.ReadControl(token).ConfigureAwait(false);
                    if (!Guid.TryParseExact((string)request["id"], "N", out var id) ||
                        !InternetRoomService.IsPin((string)request["secret"]) || (long?)request["tick"] is not long tick || tick < 0)
                        return;
                    string secret = (string)request["secret"];
                    using var payload = ReplayFiles.Spool(directory);
                    var header = CopyAvailable(id, secret, tick, (bool?)request["left"] == true, payload);
                    if (header == null)
                    {
                        await wire.SendControl(new { status = "waiting" }, token).ConfigureAwait(false);
                        return;
                    }
                    payload.Position = 0;
                    using var timeline = new MatchReplayTimeline(payload);
                    await wire.SendControl(new { status = "complete", frames = timeline.Count }, token).ConfigureAwait(false);
                    byte[] metadata = (bool?)request["packed"] == true ? ReplayMetadata.Encode(header) :
                        Encoding.UTF8.GetBytes(LanJson.Write(header));
                    await wire.Write(metadata, token).ConfigureAwait(false);

                    payload.Position = 0;
                    using var reader = new BinaryReader(payload, Encoding.UTF8, leaveOpen: true);
                    await wire.Write(reader.ReadBytes(8), token).ConfigureAwait(false);
                    for (int i = 0; i < timeline.Count; i++)
                    {
                        long position = payload.Position;
                        reader.ReadInt64();
                        int length = reader.ReadInt32();
                        payload.Position = position;
                        await wire.Write(reader.ReadBytes(length + 12), token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error) || error is ArgumentException or FormatException) { }
            finally { capacity.Release(); }
        }

        private MatchReplayLibrary.Recording CopyAvailable(Guid id, string secret, long tick, bool left, Stream output)
        {
            string path = GrantPath(id);
            if (File.Exists(path)) return CopyArchived(path, id, secret, tick, output);
            if (!active.TryGetValue(id, out var live)) return CopyArchived(path, id, secret, tick, output);

            long? departure = live.Session.PersonalCutoff(secret, tick, left);
            long length = Interlocked.Read(ref live.Length);
            if (departure == null || length <= 8) return null;
            long bound = Math.Min(departure.Value, tick);
            if (live.Metadata.LiveStatistics && (live.Metadata.Statistics?.Tick ?? -1) < bound) return null;
            try
            {
                using var input = new FileStream(live.Path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var timeline = new MatchReplayTimeline(input, length);
                if (timeline.Count == 0 || timeline.LastTick < bound - 2 * MatchReplayCapture.Stride(live.Metadata.Players.Length)) return null;
                long recordedTick = timeline.CopyThrough(output, bound);
                return live.Metadata.Through(recordedTick, bound, live: true);
            }
            catch (FileNotFoundException)
            {
                return CopyArchived(path, id, secret, tick, output);
            }
        }

        private MatchReplayLibrary.Recording CopyArchived(string path, Guid id, string secret, long tick, Stream output)
        {
            if (!File.Exists(path)) return null;
            var grants = LanJson.Read<Dictionary<string, long>>(File.ReadAllText(path));
            return grants.TryGetValue(Hash(secret), out long cutoff)
                ? library.CopyMatch(id, Math.Min(cutoff, tick), output) : null;
        }

        internal static async Task<MatchReplayLibrary.Recording> Download(ReplayTicket ticket, Stream output,
            CancellationToken token)
        {
            InternetRoomWire wire;
            try
            {
                wire = await InternetRoomWire.Dial(ticket.Address, ticket.Port, ticket.Pin,
                    TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error) && ticket.Port == DefaultPort && !token.IsCancellationRequested)
            {
                string address = await Locate(ticket.Pin, token).ConfigureAwait(false);
                if (address == null) return null;
                wire = await InternetRoomWire.Dial(address, ticket.Port, ticket.Pin,
                    TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
            using (wire)
            using (token.Register(wire.Dispose))
            {
                await wire.SendControl(new { id = ticket.Id.ToString("N"), secret = ticket.Token, tick = ticket.LastTick, left = ticket.Left, packed = true },
                    token).ConfigureAwait(false);
                return await InternetReplayTransfer.Receive(wire, ticket, output, token).ConfigureAwait(false);
            }
        }

        private static async Task<string> Locate(string pin, CancellationToken cancellation)
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(1));
            using var abort = deadline.Token.Register(udp.Dispose);
            byte[] query = Encoding.ASCII.GetBytes(DiscoveryQuery);
            try
            {
                await udp.SendAsync(query, query.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort)).ConfigureAwait(false);
                while (!deadline.IsCancellationRequested)
                {
                    var response = await udp.ReceiveAsync().ConfigureAwait(false);
                    if (response.Buffer.Length == 64 && Encoding.ASCII.GetString(response.Buffer) == pin)
                        return response.RemoteEndPoint.Address.ToString();
                }
            }
            catch (Exception error) when (InternetRoomService.NetworkError(error)) { }
            return null;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lifetime.Cancel();
            listener.Stop();
            discovery?.Dispose();
            certificate.Dispose();
            lifetime.Dispose();
        }
    }

    internal static class ReplayFiles
    {
        internal static void Write(string path, string contents) =>
            WriteAtomic(path, temporary => File.WriteAllText(temporary, contents));

        internal static void Write(string path, byte[] contents) =>
            WriteAtomic(path, temporary => File.WriteAllBytes(temporary, contents));

        private static void WriteAtomic(string path, Action<string> write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".new";
            try
            {
                write(temporary);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }

        internal static FileStream Spool(string directory)
        {
            Directory.CreateDirectory(directory);
            return new FileStream(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.DeleteOnClose);
        }
    }
}
