using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Spacewars.Runtime
{
    internal static class ReplayMetadata
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static byte[] Encode(object data)
        {
            byte[] json = Utf8.GetBytes(LanJson.Write(data));
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(json, 0, json.Length);
            return output.ToArray();
        }

        private const uint LibraryMagic = 0x444D5753; // SWMD

        internal static byte[] EncodeLibrary(object data)
        {
            var writer = new FieldDelta(columns: true, predictFloats: true);
            byte[] binary = writer.Encode(null, Node.Parse(Utf8.GetBytes(LanJson.Write(data))));
            if (binary.Length > BrotliCheckpointStream.MaximumDecodedBytes) return Encode(data);

            using var compression = new BrotliCheckpointStream();
            using var buffer = new MemoryStream();
            using var output = new BinaryWriter(buffer);
            output.Write(LibraryMagic);
            output.Write(binary.Length);
            output.Write(compression.Encode(binary, checkpoint: true));
            return buffer.ToArray();
        }

        internal static T DecodeLibrary<T>(byte[] bytes)
        {
            if (bytes.Length < 8 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes) != LibraryMagic)
                return Decode<T>(bytes, int.MaxValue);

            int expanded = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
            using var compression = new BrotliCheckpointStream();
            var reader = new FieldDelta(columns: true);
            byte[] json = reader.Decode(null, compression.Decode(bytes.AsSpan(8).ToArray(), expanded)).ToJson(int.MaxValue);
            return LanJson.Read<T>(Utf8.GetString(json));
        }

        internal static T Decode<T>(byte[] bytes, int limit = InternetReplayTransfer.Limit) =>
            LanJson.Read<T>(Utf8.GetString(Inflate(bytes, limit)));

        internal static byte[] Inflate(byte[] bytes, int limit = InternetReplayTransfer.Limit)
        {
            if (bytes.Length < 2 || bytes[0] != 0x1f || bytes[1] != 0x8b) return bytes;
            using var input = new MemoryStream(bytes, writable: false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = gzip.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (output.Length + count > limit) throw new InvalidDataException("Replay metadata exceeds the size limit.");
                output.Write(buffer, 0, count);
            }
            return output.ToArray();
        }
    }

    internal static class InternetReplayTransfer
    {
        internal const int Limit = 32 * 1024 * 1024;

        internal static async Task<MatchReplayLibrary.Recording> Download(InternetRoomService service,
            ReplayTicket ticket, Stream destination, CancellationToken token)
        {
            using var wire = await service.Open(new
            {
                op = "replay-get", replay = ticket.Id.ToString("N"), secret = ticket.Token, tick = ticket.LastTick, left = ticket.Left, packed = true
            }, token).ConfigureAwait(false);
            return await Receive(wire, ticket, destination, token).ConfigureAwait(false);
        }

        internal static async Task<MatchReplayLibrary.Recording> Receive(InternetRoomWire wire,
            ReplayTicket ticket, Stream destination, CancellationToken token)
        {
            using var abort = token.Register(wire.Dispose);
            var reply = await wire.ReadControl(token).ConfigureAwait(false);
            var status = (string)reply["status"];
            if (status != "complete" && status != "interrupted") return null;
            int frames = (int)reply["frames"];
            if (frames < 1) throw new InvalidDataException("Empty replay.");
            var metadata = ReplayMetadata.Decode<MatchReplayLibrary.Recording>(await wire.Read(Limit, token).ConfigureAwait(false));
            if (metadata?.Id != ticket.Id || (metadata.CutoffTick ?? metadata.LastTick) > ticket.LastTick ||
                metadata.CutoffTick < metadata.LastTick)
                throw new InvalidDataException("Wrong replay identity or cutoff.");
            for (int i = 0; i <= frames; i++)
            {
                byte[] part = await wire.Read(Limit + 12, token).ConfigureAwait(false);
                await destination.WriteAsync(part, 0, part.Length, token).ConfigureAwait(false);
            }
            return metadata;
        }

        internal static bool Ok(JObject reply, string name) => (bool?)reply[name] == true;
    }

    // The disk spool belongs to the recorder. Upload reads complete records from
    // a second handle and retries from the last acknowledged record after a failure.
    internal sealed class InternetReplayUpload
    {
        private readonly InternetRoomService service;
        private readonly string id, room, secret;
        private readonly Stream input;
        private readonly byte[] beginning;
        private readonly bool lan;
        private long available;
        private byte[] finish, checkpoint;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();

        internal InternetReplayUpload(InternetRoomService service, string room, string secret,
            MatchReplayLibrary.Recording recording, string[] members, Stream input,
            MatchReplayLibrary.Recording finalized = null, IDictionary<string, long> cutoffs = null, bool lan = false)
        {
            this.service = service;
            this.room = room;
            this.secret = secret;
            this.input = input;
            this.lan = lan;
            id = recording.Id.ToString("N");
            beginning = ReplayMetadata.Encode(new { metadata = recording, members });
            if (finalized != null)
            {
                available = input.Length;
                Finish(finalized, cutoffs);
            }
            Completion = Task.Run(Run);
        }

        internal Task Completion { get; }

        internal void Publish(long offset) => Interlocked.Exchange(ref available, offset);
        internal void Cancel()
        {
            try { lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        internal void Checkpoint(MatchReplayLibrary.Recording metadata)
            => Volatile.Write(ref checkpoint, ReplayMetadata.Encode(metadata));

        internal void Finish(MatchReplayLibrary.Recording metadata, IDictionary<string, long> cutoffs)
            => Volatile.Write(ref finish, ReplayMetadata.Encode(new
            {
                metadata, cutoffs, interrupted = metadata.Interrupted
            }));

        private async Task Run()
        {
            using (input)
            using (lifetime)
            {
                var token = lifetime.Token;
                using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
                long offset = 8;
                int sequence = 0;
                bool begun = false;
                DateTimeOffset retryUntil = DateTimeOffset.UtcNow.AddMinutes(2);
                for (;;)
                {
                    try
                    {
                        if (!begun)
                        {
                            var ready = await SendManifest("replay-begin", beginning, token).ConfigureAwait(false);
                            if (InternetReplayTransfer.Ok(ready, "sealed")) return;
                            int accepted = (int?)ready["next"] ?? 0;
                            while (sequence < accepted)
                            {
                                input.Position = offset + 8;
                                int length = reader.ReadInt32();
                                if (length <= 0 || length > InternetReplayTransfer.Limit)
                                    throw new InvalidDataException("Invalid spooled replay frame.");
                                offset += 12 + length;
                                sequence++;
                            }
                            begun = true;
                        }
                        var summary = Volatile.Read(ref checkpoint);
                        if (summary != null)
                        {
                            await SendManifest("replay-checkpoint", summary, token).ConfigureAwait(false);
                            Interlocked.CompareExchange(ref checkpoint, null, summary);
                        }
                        if (offset >= Interlocked.Read(ref available))
                        {
                            var ending = Volatile.Read(ref finish);
                            if (ending != null)
                            {
                                await SendManifest("replay-finish", ending, token).ConfigureAwait(false);
                                return;
                            }
                            retryUntil = DateTimeOffset.UtcNow.AddMinutes(2);
                            await Task.Delay(150, token).ConfigureAwait(false);
                            continue;
                        }

                        using var session = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                        using var wire = await service.Open(new
                        {
                            op = "replay-upload", replay = id, secret, sequence
                        }, session.Token).ConfigureAwait(false);
                        using var abort = session.Token.Register(wire.Dispose);
                        if (!InternetReplayTransfer.Ok(await wire.ReadControl(session.Token).ConfigureAwait(false), "ready"))
                            throw new IOException("Replay upload refused.");
                        do
                        {
                            input.Position = offset;
                            reader.ReadInt64();
                            int length = reader.ReadInt32();
                            if (length <= 0 || length > InternetReplayTransfer.Limit)
                                throw new InvalidDataException("Invalid spooled replay frame.");
                            input.Position = offset;
                            byte[] record = reader.ReadBytes(12 + length);
                            if (record.Length != 12 + length) throw new EndOfStreamException();
                            await wire.Write(record, session.Token).ConfigureAwait(false);
                            if (!InternetReplayTransfer.Ok(await wire.ReadControl(session.Token).ConfigureAwait(false), "ok"))
                                throw new IOException("Replay record refused.");
                            offset += record.Length;
                            sequence++;
                            retryUntil = DateTimeOffset.UtcNow.AddMinutes(2);
                            if (offset >= Interlocked.Read(ref available) && Volatile.Read(ref finish) == null)
                                await Task.Delay(150, session.Token).ConfigureAwait(false);
                        } while (offset < Interlocked.Read(ref available) && !session.IsCancellationRequested &&
                            Volatile.Read(ref checkpoint) == null);
                    }
                    catch (Exception error) when (InternetRoomService.NetworkError(error) && DateTimeOffset.UtcNow <= retryUntil)
                    {
                        await Task.Delay(500, token).ConfigureAwait(false);
                    }
                }
            }
        }

        private async Task<JObject> SendManifest(string operation, byte[] payload, CancellationToken token)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(12));
            using var wire = await service.Open(new { op = operation, replay = id, secret, id = room, lan }, limit.Token)
                .ConfigureAwait(false);
            using var abort = limit.Token.Register(wire.Dispose);
            var ready = await wire.ReadControl(limit.Token).ConfigureAwait(false);
            if (!InternetReplayTransfer.Ok(ready, "ready"))
                throw new IOException("Replay manifest refused.");
            byte[] data = InternetReplayTransfer.Ok(ready, "packed") ? payload : ReplayMetadata.Inflate(payload);
            await wire.Write(data, limit.Token).ConfigureAwait(false);
            var reply = await wire.ReadControl(limit.Token).ConfigureAwait(false);
            if (!InternetReplayTransfer.Ok(reply, "ok"))
                throw new IOException("Replay manifest was not acknowledged.");
            return reply;
        }
    }

    internal sealed class ReplayTicket
    {
        public Guid Id;
        public string Token, Address, Pin, Title;
        public int Port;
        public bool Pinned;
        public bool Internet, Left;
        public long LastTick;
        public MatchReplayLibrary.Recording Metadata;
    }
}
