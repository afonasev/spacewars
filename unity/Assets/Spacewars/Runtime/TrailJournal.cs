using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


namespace Spacewars.Runtime
{
    // The event ID is the row index in match order. A checkpoint reuses earlier
    // batches for visible history, so a recorded segment is written only once.
    internal sealed class TrailJournal : IDisposable
    {
        internal const int RowBytes = 24;
        internal const int DefaultBlockSeconds = 90;
        private readonly int blockTicks;
        private const int PredictorRows = 2048;
        internal const int MaximumRows = 262144;

        internal readonly struct Batch
        {
            internal readonly byte[] Data;
            internal readonly int Dropped;

            internal Batch(byte[] data, int dropped)
            {
                Data = data;
                Dropped = dropped;
            }
        }

        internal readonly struct Entry
        {
            internal readonly int First, AddedAt, Added, BodySize, BlockStart;
            internal readonly long BodyAt;
            internal int End => checked(AddedAt + Added);

            internal Entry(int first, int addedAt, int added, long bodyAt, int bodySize, int blockStart)
            {
                First = first;
                AddedAt = addedAt;
                Added = added;
                BodyAt = bodyAt;
                BodySize = bodySize;
                BlockStart = blockStart;
            }
        }

        private readonly BrotliCheckpointStream compression = new();
        private byte[] prior = Array.Empty<byte>();
        private byte[] history = Array.Empty<byte>();
        private int next;
        private long blockTick;
        private bool beginCompression;
        internal int Segments => next;

        internal TrailJournal(int blockSeconds = DefaultBlockSeconds, int firstSegment = 0)
        {
            if (blockSeconds < 1 || blockSeconds > 180) throw new ArgumentOutOfRangeException(nameof(blockSeconds));
            if (firstSegment < 0) throw new ArgumentOutOfRangeException(nameof(firstSegment));
            next = firstSegment;
            blockTicks = blockSeconds * 30;
            blockTick = -blockTicks;
        }

        internal Batch Capture(byte[] current, long tick, int quality = 11)
        {
            if (current.Length % RowBytes != 0)
                throw new InvalidDataException("Invalid ground-trail row length.");
            bool startBlock = tick - blockTick >= blockTicks;
            if (startBlock)
            {
                history = Array.Empty<byte>();
                blockTick = tick;
                beginCompression = true;
            }

            int overlap = FindOverlap(prior, current);
            int dropped = (prior.Length - overlap) / RowBytes;
            byte[] appended = current.AsSpan(overlap).ToArray();
            int added = appended.Length / RowBytes;
            int first = next - overlap / RowBytes;
            if (added != 0 && prior.Length != 0 && FirstTick(appended) < FirstTick(prior.AsSpan(prior.Length - RowBytes)))
                throw new InvalidDataException("Ground-trail history did not expire in capture order.");

            byte[] body = Array.Empty<byte>();
            if (added != 0)
            {
                byte[] fields = FieldDelta.PackNewTrails(history, appended);
                byte[] compressed = compression.Encode(fields, beginCompression, quality);
                beginCompression = false;
                using var storage = new MemoryStream();
                using var binary = new BinaryWriter(storage);
                FieldDelta.WriteUnsigned(binary, (ulong)(fields.Length));
                binary.Write(compressed);
                body = storage.ToArray();
                history = AdvanceHistory(history, appended);
            }

            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            FieldDelta.WriteUnsigned(writer, (ulong)(first));
            FieldDelta.WriteUnsigned(writer, (ulong)(next));
            FieldDelta.WriteUnsigned(writer, (ulong)(added));
            FieldDelta.WriteUnsigned(writer, (ulong)(checked((body.Length << 1) | (startBlock ? 1 : 0))));
            writer.Write(body);
            next = checked(next + added);
            prior = current;
            return new Batch(buffer.ToArray(), dropped);
        }

        private static uint FirstTick(ReadOnlySpan<byte> row) =>
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(row[18..]);

        private static byte[] AdvanceHistory(byte[] history, byte[] added)
        {
            int limit = PredictorRows * RowBytes;
            if (added.Length >= limit) return added.AsSpan(added.Length - limit).ToArray();
            int keep = Math.Min(history.Length, limit - added.Length);
            var next = new byte[keep + added.Length];
            history.AsSpan(history.Length - keep).CopyTo(next);
            added.CopyTo(next, keep);
            return next;
        }

        private static int FindOverlap(byte[] previous, byte[] current)
        {
            // Expiration removes a prefix. A new frame starts with the suffix that
            // survived, then appends events in capture order.
            for (int first = Math.Max(0, previous.Length - current.Length); first < previous.Length; first += RowBytes)
            {
                var suffix = previous.AsSpan(first);
                if (suffix.SequenceEqual(current.AsSpan(0, suffix.Length)))
                    return suffix.Length;
            }
            return 0;
        }

        internal static Entry Index(BinaryReader reader, int index, int previousBlock)
        {
            int first = FieldDelta.ReadCount(reader);
            int addedAt = FieldDelta.ReadCount(reader);
            int added = FieldDelta.ReadCount(reader);
            int flags = FieldDelta.ReadCount(reader);
            int size = flags >> 1;
            int block = (flags & 1) != 0 ? index : previousBlock;
            if (first < 0 || addedAt < first || added < 0 || size < 0 || block < 0 || (added == 0) != (size == 0) ||
                (long)addedAt + added - first > MaximumRows)
                throw new InvalidDataException("Invalid trail journal index.");
            var result = new Entry(first, addedAt, added, reader.BaseStream.Position, size, block);
            reader.BaseStream.Position += size;
            return result;
        }

        public void Dispose() => compression.Dispose();

        internal sealed class Decoder : IDisposable
        {
            private readonly BrotliCheckpointStream compression = new();
            private byte[] history = Array.Empty<byte>();
            private byte[] rows = Array.Empty<byte>();
            private int block = -1;
            private int decoded = -1;

            internal byte[] Restore(BinaryReader reader, List<Entry> journal, int frame, byte[] priorRows, Entry? priorEntry)
            {
                var target = journal[frame];
                var active = new byte[checked((target.End - target.First) * RowBytes)];
                if (active.Length == 0) return active;

                if (priorEntry is Entry previous && previous.End == target.AddedAt)
                {
                    if (target.First < previous.First) throw new InvalidDataException("Trail window moved backwards.");
                    int retained = target.AddedAt - target.First;
                    if (retained > 0) priorRows.AsSpan((target.First - previous.First) * RowBytes, retained * RowBytes).CopyTo(active);
                    if (target.Added != 0) ReadBatch(reader, journal, frame).CopyTo(active, retained * RowBytes);
                    return active;
                }

                // Read only blocks that overlap the active window. The independent
                // stream can start before the world checkpoint and uses no future batches.
                int firstFrame = frame;
                while (firstFrame > 0 && journal[firstFrame].AddedAt > target.First) firstFrame--;
                int filled = target.First;
                for (int i = firstFrame; i <= frame; i++)
                {
                    var entry = journal[i];
                    if (entry.End <= filled) continue;
                    if (entry.AddedAt > filled) throw new InvalidDataException("Trail journal has a gap.");
                    ReadBatch(reader, journal, i).AsSpan((filled - entry.AddedAt) * RowBytes)
                        .CopyTo(active.AsSpan((filled - target.First) * RowBytes));
                    filled = entry.End;
                }
                if (filled != target.End) throw new InvalidDataException("Trail journal starts too late.");
                return active;
            }

            private byte[] ReadBatch(BinaryReader reader, List<Entry> journal, int frame)
            {
                int wantedBlock = journal[frame].BlockStart;
                if (block != wantedBlock || frame < decoded)
                {
                    compression.ResetReader();
                    history = Array.Empty<byte>();
                    block = wantedBlock;
                    decoded = block - 1;
                }

                long position = reader.BaseStream.Position;
                try
                {
                    while (decoded < frame)
                    {
                        var entry = journal[++decoded];
                        rows = Array.Empty<byte>();
                        if (entry.Added == 0) continue;
                        reader.BaseStream.Position = entry.BodyAt;
                        int expanded = FieldDelta.ReadCount(reader);
                        int size = checked((int)(entry.BodyAt + entry.BodySize - reader.BaseStream.Position));
                        byte[] body = reader.ReadBytes(size);
                        if (body.Length != size) throw new EndOfStreamException();
                        rows = FieldDelta.UnpackNewTrails(history, compression.Decode(body, expanded));
                        if (rows.Length != checked(entry.Added * RowBytes))
                            throw new InvalidDataException("Trail batch differs from its index.");
                        history = AdvanceHistory(history, rows);
                    }
                    return rows;
                }
                finally
                {
                    reader.BaseStream.Position = position;
                }
            }

            public void Dispose() => compression.Dispose();
        }
    }
}
