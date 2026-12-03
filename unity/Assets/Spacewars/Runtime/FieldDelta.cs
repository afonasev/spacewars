using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Buffers.Binary;
using System.Text;

namespace Spacewars.Runtime
{
    internal sealed class FieldDelta
    {
        private readonly bool predictFloats;
        private enum Instruction : byte { Same, SameObject, Object, Array, Null, True, False, Integer, Float, Number, String, Blob, Reference, RowArray, PredictedFloat }
        private readonly Dictionary<string, int> names = new(StringComparer.Ordinal);
        private readonly List<string> reverse = new();
        private readonly Dictionary<ulong, int> poolIndices = new();
        private readonly List<Node> pool = new();
        private const int MinimumPoolFields = 2;
        private readonly bool columns;
        private readonly bool fogJournal;
        internal int FogPatches { get; private set; }
        internal long FogPixelsChanged { get; private set; }
        private static readonly string[] ColumnFields = { "X", "Z", "Y", "HullHeading", "TurretHeading", "Heading",
            "Progress", "Coverage", "GroundTrailRows", "GroundTrailVisibility", "Distance", "Height", "Tick", "Sequence", "Seconds",
            "Value", "Owner", "Kind", "EntityKind", "Name" };
        private BinaryWriter[] writing;
        private BinaryReader[] reading;
        private int trailShift;

        internal FieldDelta(bool columns = false, bool fogJournal = false, bool predictFloats = false)
        {
            this.columns = columns;
            this.fogJournal = fogJournal;
            this.predictFloats = predictFloats;
        }

        private MatchReplayDelta.Encoder blobEncoder;
        private static readonly Node[] Empty = Array.Empty<Node>();
        internal Node Previous { get; private set; }

        internal void Reset()
        {
            names.Clear();
            reverse.Clear();
            Previous = null;
        }

        internal byte[] Encode(Node previous, Node current, Dictionary<string, long> cost = null, int? trailDrop = null)
        {
            trailShift = trailDrop ?? FindTrailShift(previous?.Find("GroundTrailRows")?.Bytes, current.Find("GroundTrailRows")?.Bytes);
            pool.Clear();
            poolIndices.Clear();
            using var buffer = new MemoryStream();
            using var output = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen:true);
            WriteUnsigned(output, (ulong)trailShift);
            if (columns)
                writing = Enumerable.Range(0, ColumnFields.Length + 5)
                    .Select(_ => new BinaryWriter(new MemoryStream(), Encoding.UTF8, leaveOpen:true)).ToArray();
            Write(output, previous, current, "Root", cost);
            if (!columns) return buffer.ToArray();
            using var mapped = new MemoryStream();
            using var outgoing = new BinaryWriter(mapped, Encoding.UTF8, leaveOpen:true);
            WriteUnsigned(outgoing, (ulong)buffer.Length);
            foreach (var column in writing) WriteUnsigned(outgoing, (ulong)column.BaseStream.Length);
            buffer.WriteTo(mapped);
            foreach (var column in writing)
            {
                ((MemoryStream)column.BaseStream).WriteTo(mapped);
                column.BaseStream.Dispose();
                column.Dispose();
            }
            writing = null;
            return mapped.ToArray();
        }

        internal Node Decode(Node previous, byte[] input, bool reset = false)
        {
            if (reset) Reset();
            pool.Clear();
            using var buffer = new MemoryStream(input, writable:false);
            using var reader = new BinaryReader(buffer);
            if (!columns)
            {
                trailShift = ReadCount(reader);
                Previous = Read(reader, previous, "Root");
                if (buffer.Position != buffer.Length) throw new InvalidDataException("Trailing binary field data.");
                return Previous;
            }
            int structureLength = ReadCount(reader);
            int[] lengths = Enumerable.Range(0, ColumnFields.Length + 5).Select(_ => ReadCount(reader)).ToArray();
            using var structure = new BinaryReader(new MemoryStream(reader.ReadBytes(structureLength), writable:false));
            reading = lengths.Select(length => new BinaryReader(new MemoryStream(reader.ReadBytes(length), writable:false))).ToArray();
            trailShift = ReadCount(structure);
            Previous = Read(structure, previous, "Root");
            if (structure.BaseStream.Position != structure.BaseStream.Length || buffer.Position != buffer.Length ||
                reading.Any(column => column.BaseStream.Position != column.BaseStream.Length))
                throw new InvalidDataException("Trailing binary column data.");
            foreach (var column in reading) column.Dispose();
            reading = null;
            return Previous;
        }

        private static int Column(string field, Node.Kind kind)
        {
            int baseIndex = Array.IndexOf(ColumnFields, field);
            if (baseIndex >= 0) return baseIndex;
            return ColumnFields.Length + (kind switch
            {
                Node.Kind.Integer => 0, Node.Kind.Float => 1, Node.Kind.Number => 2,
                Node.Kind.String => 3, Node.Kind.Blob => 4, _ => 0
            });
        }

        private static bool Poolable(Node node) => node.Children?.Length >= MinimumPoolFields;

        private void Remember(Node node)
        {
            poolIndices.TryAdd(node.Digest, pool.Count);
            pool.Add(node);
        }

        private void Write(BinaryWriter output, Node previous, Node current, string field, Dictionary<string,long> cost)
        {
            if (Node.Same(previous, current))
            {
                output.Write((byte)Instruction.Same);
                return;
            }
            if (Poolable(current) && poolIndices.TryGetValue(current.Digest, out int copy) && Node.Same(pool[copy], current))
            {
                output.Write((byte)Instruction.Reference);
                WriteUnsigned(output, (ulong)(pool.Count - 1 - copy));
                return;
            }
            if (current.Type == Node.Kind.Object)
            {
                bool same = previous?.Type == Node.Kind.Object && previous.Names.AsSpan().SequenceEqual(current.Names);
                output.Write((byte)(same ? Instruction.SameObject : Instruction.Object));
                if (!same)
                {
                    WriteUnsigned(output, (ulong)current.Names.Length);
                    foreach (string name in current.Names)
                    {
                        if (names.TryGetValue(name, out int index)) WriteUnsigned(output, (ulong)index + 1);
                        else
                        {
                            WriteUnsigned(output, 0);
                            output.Write(name);
                            names.Add(name, names.Count);
                        }
                    }
                }
                for (int i = 0; i < current.Children.Length; i++)
                {
                    string name = current.Names[i];
                    Write(output, same ? previous.Children[i] : previous?.Find(name), current.Children[i], name, cost);
                }
                if (Poolable(current)) Remember(current);
                return;
            }
            if (current.Type == Node.Kind.Array)
            {
                bool rows = field == "Facts" && previous == null;
                var before = previous?.Type == Node.Kind.Array ? previous.Children : Empty;
                output.Write((byte)(rows ? Instruction.RowArray : Instruction.Array));
                WriteUnsigned(output, (ulong)current.Children.Length);
                Dictionary<long, int> ids = null;
                if (before.Length > 0 && StableId(before[0], field) != null)
                {
                    ids = new();
                    for (int i = 0; i < before.Length; i++)
                        if (StableId(before[i], field) is long id)
                            ids.TryAdd(id, i);
                }
                for (int i = 0; i < current.Children.Length; i++)
                {
                    var currentItem = current.Children[i];
                    var previousItem = rows && i > 0 ? current.Children[i - 1] : i < before.Length ? before[i] : null;
                    long? id = StableId(currentItem, field);
                    if (ids != null && id.HasValue && id != StableId(previousItem, field) && ids.TryGetValue(id.Value, out int index))
                    {
                        output.Write((byte)255);
                        WriteUnsigned(output, (ulong)index);
                        previousItem = before[index];
                    }
                    Write(output, previousItem, currentItem, field, cost);
                }
                if (Poolable(current)) Remember(current);
                return;
            }
            {
                bool predicting = false;
                ulong xor = 0;
                if (current.Type == Node.Kind.Float)
                {
                    ulong baseline = previous?.Type == Node.Kind.Float ? previous.Bits : 0;
                    xor = baseline ^ current.Bits;
                    if (previous?.PastBits != null && predictFloats)
                    {
                        ulong predicted = Predict(previous) ^ current.Bits;
                        if (FloatByteCount(predicted) < FloatByteCount(xor))
                        {
                            predicting = true;
                            xor = predicted;
                        }
                    }
                }
                output.Write(predicting ? (byte)Instruction.PredictedFloat : (byte)current.Type);
                BinaryWriter values = columns ? writing[Column(field, current.Type)] : output;
                long valueStart = values.BaseStream.Position;
                switch (current.Type)
                {
                    case Node.Kind.Integer:
                        long change = unchecked(current.Integer - (previous?.Type == Node.Kind.Integer ? previous.Integer : 0));
                        WriteSigned(values, change);
                        break;
                    case Node.Kind.Float:
                        int low = ReplayNumbers.LowZeroBytes(xor);
                        int high = ReplayNumbers.HighZeroBytes(xor);
                        if (xor == 0) { low = 0; high = 7; }
                        values.Write((byte)((current.FloatStyle << 6) | (low << 3) | high));
                        for (int i = low; i < 8 - high; i++)
                            values.Write((byte)(xor >> (8 * i)));
                        break;
                    case Node.Kind.Number:
                    case Node.Kind.String:
                        values.Write(current.Raw);
                        break;
                    case Node.Kind.Blob:
                        WriteBlob(values, previous?.Type == Node.Kind.Blob ? previous.Bytes : null, current.Bytes, field);
                        break;
                }
                if (cost != null)
                    cost[field + "/" + current.Type] = cost.GetValueOrDefault(field + "/" + current.Type) + 1 + values.BaseStream.Position - valueStart;
            }
        }

        private Node Read(BinaryReader reader, Node previous, string field, byte? tag = null, int depth = 0)
        {
            if (depth > 40) throw new InvalidDataException("Replay fields are too deeply nested.");
            var instruction = (Instruction)(tag ?? reader.ReadByte());
            if (instruction == Instruction.Same) return previous ?? throw new InvalidDataException("Missing prior value.");
            if (instruction == Instruction.Reference)
            {
                int distance = ReadCount(reader);
                if (distance >= pool.Count) throw new InvalidDataException("Invalid replay field reference.");
                return pool[pool.Count - 1 - distance];
            }
            var node = new Node { Type = instruction == Instruction.PredictedFloat ? Node.Kind.Float : (Node.Kind)instruction };
            BinaryReader values = columns ? reading[Column(field, node.Type)] : reader;
            switch (instruction)
            {
                case Instruction.SameObject:
                case Instruction.Object:
                    bool same = instruction == Instruction.SameObject;
                    node.Type = Node.Kind.Object;
                    if (same && previous?.Type != Node.Kind.Object)
                        throw new InvalidDataException("Missing replay object base.");
                    node.Names = same ? previous.Names : new string[ReadChildren(reader)];
                    if (!same)
                    {
                        for (int i = 0; i < node.Names.Length; i++)
                        {
                            int id = ReadCount(reader);
                            if (id > reverse.Count) throw new InvalidDataException("Invalid replay property reference.");
                            if (id > 0) node.Names[i] = reverse[id - 1];
                            else
                            {
                                node.Names[i] = reader.ReadString();
                                reverse.Add(node.Names[i]);
                            }
                        }
                    }
                    node.Children = new Node[node.Names.Length];
                    for (int i = 0; i < node.Children.Length; i++)
                        node.Children[i] = Read(reader, same ? previous.Children[i] : previous?.Find(node.Names[i]), node.Names[i], depth: depth + 1);
                    break;
                case Instruction.Array:
                case Instruction.RowArray:
                    bool rows = instruction == Instruction.RowArray;
                    node.Type = Node.Kind.Array;
                    var before = previous?.Type == Node.Kind.Array ? previous.Children : Empty;
                    node.Children = new Node[ReadChildren(reader)];
                    for (int i = 0; i < node.Children.Length; i++)
                    {
                        byte itemTag = reader.ReadByte();
                        var match = rows && i > 0 ? node.Children[i - 1] : i < before.Length ? before[i] : null;
                        if (itemTag == 255)
                        {
                            int index = ReadCount(reader);
                            if (index >= before.Length) throw new InvalidDataException("Invalid replay array reference.");
                            match = before[index];
                            itemTag = reader.ReadByte();
                        }
                        node.Children[i] = Read(reader, match, field, itemTag, depth + 1);
                    }
                    break;
                case Instruction.Integer:
                    node.Integer = unchecked(ReadSigned(values) + (previous?.Type == Node.Kind.Integer ? previous.Integer : 0));
                    break;
                case Instruction.Float:
                case Instruction.PredictedFloat:
                    int range = values.ReadByte();
                    ulong xor = 0;
                    node.FloatStyle = (byte)(range >> 6);
                    for (int i = (range >> 3) & 7; i < 8 - (range & 7); i++)
                        xor |= (ulong)values.ReadByte() << (8 * i);
                    if (instruction == Instruction.PredictedFloat && previous?.PastBits == null)
                        throw new InvalidDataException("Missing replay predictor base.");
                    node.PastBits = previous?.Type == Node.Kind.Float ? previous.Bits : null;
                    node.Bits = xor ^ (instruction == Instruction.PredictedFloat ? Predict(previous) : node.PastBits ?? 0);
                    break;
                case Instruction.Number:
                case Instruction.String:
                    node.Raw = values.ReadString();
                    break;
                case Instruction.Blob:
                    node.Bytes = ReadBlob(values, previous?.Type == Node.Kind.Blob ? previous.Bytes : null);
                    break;
                case Instruction.Null:
                case Instruction.True:
                case Instruction.False:
                    break;
                default:
                    throw new InvalidDataException("Unknown binary field.");
            }
            if (Poolable(node)) pool.Add(node);
            return node;
        }

        private void WriteBlob(BinaryWriter output, byte[] previous, byte[] bytes, string field)
        {
            if (fogJournal && field == "Coverage" && previous?.Length == bytes.Length && bytes.Length != 0)
            {
                byte[] changes = PackFogChanges(previous, bytes, out int changed);
                FogPatches++;
                FogPixelsChanged += changed;
                WriteUnsigned(output, ((ulong)changes.Length << 3) | 5);
                output.Write(changes);
                return;
            }
            byte[] body = bytes;
            int mode = 0;
            if (previous != null && previous.Length >= 32 && bytes.Length >= 32)
            {
                using var references = new MemoryStream();
                blobEncoder ??= new MatchReplayDelta.Encoder();
                blobEncoder.Write(references, previous, bytes);
                if (references.Length < body.Length)
                {
                    body = references.ToArray();
                    mode = 1;
                }
            }
            if (field == "GroundTrailRows" && bytes.Length >= TrailRow.Width &&
                bytes.Length % TrailRow.Width == 0 && (previous?.Length ?? 0) % TrailRow.Width == 0)
            {
                byte[] trails = PackTrails(previous ?? Array.Empty<byte>(), bytes);
                if (trails.Length < body.Length)
                {
                    body = trails;
                    mode = 2;
                }
            }
            if (field == "Coverage" && previous?.Length == bytes.Length && bytes.Length != 0)
            {
                byte[] sparse = PackCoverage(previous, bytes);
                if (sparse.Length < body.Length)
                {
                    body = sparse;
                    mode = 3;
                }
            }
            if (field == "GroundTrailVisibility" && previous != null && trailShift > 0 && bytes.Length != 0)
            {
                var shifted = ShiftMask(previous, trailShift, bytes.Length);
                var changes = PackCoverage(shifted, bytes);
                if (changes.Length + 2 < body.Length)
                {
                    using var buffer = new MemoryStream();
                    using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen:true);
                    WriteUnsigned(writer, (ulong)bytes.Length);
                    writer.Write(changes);
                    body = buffer.ToArray();
                    mode = 4;
                }
            }
            WriteUnsigned(output, ((ulong)body.Length << 3) | (uint)mode);
            output.Write(body);
        }

        private byte[] ReadBlob(BinaryReader reader, byte[] previous)
        {
            int command = ReadCount(reader);
            int size = command >> 3;
            if (size > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new EndOfStreamException();
            if ((command & 7) is 1 or 3 or 4 or 5 && previous == null)
                throw new InvalidDataException("Missing replay blob base.");
            var body = reader.ReadBytes(size);
            if (body.Length != size) throw new EndOfStreamException();
            return (command & 7) switch
            {
                0 => body,
                1 => MatchReplayDelta.Read(previous, body, 32 * 1024 * 1024),
                2 => UnpackTrails(previous ?? Array.Empty<byte>(), body),
                3 => UnpackCoverage(previous, body),
                4 => UnpackShiftedMask(previous, body, trailShift),
                5 => UnpackFogChanges(previous, body),
                _ => throw new InvalidDataException("Unknown binary blob.")
            };
        }

        // Coverage is a team history raster. Unchanged pixels follow from the
        // preceding frame; a change to full visibility needs no value byte.
        private static byte[] PackFogChanges(byte[] previous, byte[] current, out int changed)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen:true);
            int cursor = 0, prior = 0;
            changed = 0;
            while (cursor < current.Length)
            {
                if (current[cursor] == previous[cursor])
                {
                    cursor++;
                    continue;
                }

                int start = cursor++;
                bool full = current[start] == 255;
                while (cursor < current.Length && current[cursor] != previous[cursor] &&
                    (current[cursor] == 255) == full)
                    cursor++;

                int length = cursor - start;
                WriteUnsigned(writer, (ulong)(start - prior));
                WriteUnsigned(writer, ((ulong)length << 1) | (full ? 1UL : 0));
                if (!full) writer.Write(current, start, length);
                changed += length;
                prior = cursor;
            }
            return buffer.ToArray();
        }

        private static byte[] UnpackFogChanges(byte[] previous, byte[] body)
        {
            var current = (byte[])previous.Clone();
            using var data = new MemoryStream(body);
            using var reader = new BinaryReader(data);
            int cursor = 0;
            while (data.Position < data.Length)
            {
                cursor = checked(cursor + ReadCount(reader));
                int operation = ReadCount(reader);
                int length = operation >> 1;
                if (length <= 0 || length > current.Length - cursor)
                    throw new InvalidDataException("Invalid fog history range.");
                if ((operation & 1) != 0) current.AsSpan(cursor, length).Fill(255);
                else if (reader.Read(current, cursor, length) != length) throw new EndOfStreamException();
                cursor += length;
            }
            return current;
        }

        internal static byte[] PackNewTrails(byte[] history, byte[] bytes) => PackTrails(history, bytes);
        internal static byte[] UnpackNewTrails(byte[] history, byte[] bytes) => UnpackTrails(history, bytes);

        private static int FindTrailShift(byte[] previous, byte[] current)
        {
            if (previous == null || current == null || current.Length < TrailRow.Width) return 0;
            var first = current.AsSpan(0, TrailRow.Width);
            for (int position = 0; position + TrailRow.Width <= previous.Length; position += TrailRow.Width)
                if (first.SequenceEqual(previous.AsSpan(position, TrailRow.Width)))
                    return position / TrailRow.Width;
            return 0;
        }

        private static byte[] ShiftMask(byte[] previous, int shift, int length)
        {
            var result = new byte[length];
            int offset = shift / 8;
            int bits = shift % 8;
            for (int i = 0; i < length && offset + i < previous.Length; i++)
            {
                int value = previous[offset + i] >> bits;
                if (bits != 0 && offset + i + 1 < previous.Length)
                    value |= previous[offset + i + 1] << (8 - bits);
                result[i] = (byte)value;
            }
            return result;
        }

        private static byte[] UnpackShiftedMask(byte[] previous, byte[] body, int shift)
        {
            using var data = new MemoryStream(body);
            using var reader = new BinaryReader(data);
            var predicted = ShiftMask(previous, shift, ReadCount(reader));
            return UnpackCoverage(predicted, reader.ReadBytes(checked((int)(data.Length - data.Position))));
        }

        private static byte[] PackCoverage(byte[] previous, byte[] current)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen:true);
            int cursor = 0, prior = 0;
            while (cursor < current.Length)
            {
                if (current[cursor] == previous[cursor])
                {
                    cursor++;
                    continue;
                }
                int start = cursor++;
                while (cursor < current.Length && (current[cursor] != previous[cursor] ||
                    cursor + 1 < current.Length && current[cursor + 1] != previous[cursor + 1]))
                    cursor++;
                WriteUnsigned(writer, (ulong)(start - prior));
                WriteUnsigned(writer, (ulong)(cursor - start));
                writer.Write(current, start, cursor - start);
                prior = cursor;
            }
            return buffer.ToArray();
        }

        private static byte[] UnpackCoverage(byte[] previous, byte[] body)
        {
            using var data = new MemoryStream(body);
            using var reader = new BinaryReader(data);
            var current = (byte[])previous.Clone();
            int cursor = 0;
            while (data.Position < data.Length)
            {
                cursor += ReadCount(reader);
                int length = ReadCount(reader);
                if (reader.Read(current, cursor, length) != length) throw new EndOfStreamException();
                cursor += length;
            }
            return current;
        }

        private readonly struct TrailRow
        {
            internal readonly int X, Z;
            internal readonly short Dx, Dz;
            internal readonly uint Heading, Distance, Tick;
            internal readonly ushort Kind;

            internal TrailRow(int x, int z, short dx, short dz, uint heading, uint distance, uint tick, ushort kind)
            {
                X = x;
                Z = z;
                Dx = dx;
                Dz = dz;
                Heading = heading;
                Distance = distance;
                Tick = tick;
                Kind = kind;
            }

            internal const int Width = TrailJournal.RowBytes;
            internal (int,int) From => (X, Z);
            internal (int,int) To => (X + Dx, Z + Dz);

            internal static TrailRow Read(byte[] bytes, int row)
            {
                var data = bytes.AsSpan(row * Width, Width);
                static int Coordinate(ReadOnlySpan<byte> axis) =>
                    axis[0] | (axis[1] << 8) | ((sbyte)axis[2] << 16);
                return new TrailRow(Coordinate(data), Coordinate(data[5..]),
                    BinaryPrimitives.ReadInt16LittleEndian(data[3..]), BinaryPrimitives.ReadInt16LittleEndian(data[8..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[10..]), BinaryPrimitives.ReadUInt32LittleEndian(data[14..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[18..]), BinaryPrimitives.ReadUInt16LittleEndian(data[22..]));
            }

            internal void Write(byte[] bytes, int row)
            {
                var data = bytes.AsSpan(row * Width, Width);
                static void Coordinate(Span<byte> axis, int value)
                {
                    axis[0] = (byte)value;
                    axis[1] = (byte)(value >> 8);
                    axis[2] = (byte)(value >> 16);
                }
                Coordinate(data, X);
                Coordinate(data[5..], Z);
                BinaryPrimitives.WriteInt16LittleEndian(data[3..], Dx);
                BinaryPrimitives.WriteInt16LittleEndian(data[8..], Dz);
                BinaryPrimitives.WriteUInt32LittleEndian(data[10..], Heading);
                BinaryPrimitives.WriteUInt32LittleEndian(data[14..], Distance);
                BinaryPrimitives.WriteUInt32LittleEndian(data[18..], Tick);
                BinaryPrimitives.WriteUInt16LittleEndian(data[22..], Kind);
            }
        }

        private static byte[] PackTrails(byte[] previous, byte[] current)
        {
            using var buffer = new MemoryStream();
            using var output = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen:true);
            int previousRows = previous.Length / TrailRow.Width;
            int currentRows = current.Length / TrailRow.Width;
            var endpoints = new Dictionary<(int, int), int>();
            int start = 0, same = 0;
            for (int i = 0; i < previousRows; i++)
            {
                if (same == 0 && previous.AsSpan(i * TrailRow.Width, TrailRow.Width)
                    .SequenceEqual(current.AsSpan(0, TrailRow.Width)))
                {
                    start = i;
                    while (start + same < previousRows && same < currentRows &&
                        previous.AsSpan((start + same) * TrailRow.Width, TrailRow.Width)
                            .SequenceEqual(current.AsSpan(same * TrailRow.Width, TrailRow.Width)))
                        same++;
                }
                endpoints[TrailRow.Read(previous, i).To] = i;
            }
            WriteUnsigned(output, (ulong)start);
            WriteUnsigned(output, (ulong)same);
            WriteUnsigned(output, (ulong)(currentRows - same));
            uint clock = previousRows == 0 ? 0 : TrailRow.Read(previous, previousRows - 1).Tick;
            for (int i = same; i < currentRows; i++)
            {
                var row = TrailRow.Read(current, i);
                int next = previousRows + i - same;
                TrailRow track = default;
                if (endpoints.TryGetValue(row.From, out int index))
                {
                    WriteUnsigned(output, (ulong)(next - index));
                    track = index < previousRows ? TrailRow.Read(previous, index) :
                        TrailRow.Read(current, index - previousRows + same);
                }
                else
                {
                    WriteUnsigned(output, 0);
                    WriteSigned(output, row.X);
                    WriteSigned(output, row.Z);
                }
                WriteSigned(output, row.Dx - track.Dx);
                WriteSigned(output, row.Dz - track.Dz);
                WriteSigned(output, unchecked((int)(row.Heading - track.Heading)));
                WriteSigned(output, unchecked((int)(row.Distance - track.Distance)));
                WriteSigned(output, unchecked((int)(row.Tick - clock)));
                WriteSigned(output, row.Kind - track.Kind);
                clock = row.Tick;
                endpoints[row.To] = next;
            }
            return buffer.ToArray();
        }

        private static byte[] UnpackTrails(byte[] previous, byte[] body)
        {
            using var reader = new BinaryReader(new MemoryStream(body));
            int start = ReadCount(reader), same = ReadCount(reader), added = ReadCount(reader);
            int previousRows = previous.Length / TrailRow.Width;
            if (start > previousRows || same > previousRows - start || (long)same + added > TrailJournal.MaximumRows)
                throw new InvalidDataException("Invalid replay ground-trail range.");
            var current = new byte[(same + added) * TrailRow.Width];
            Buffer.BlockCopy(previous, checked(start * TrailRow.Width), current, 0, checked(same * TrailRow.Width));
            uint clock = previousRows == 0 ? 0 : TrailRow.Read(previous, previousRows - 1).Tick;
            for (int i = same; i < same + added; i++)
            {
                int distance = ReadCount(reader);
                TrailRow track = default;
                int x, z;
                if (distance == 0)
                {
                    x = checked((int)ReadSigned(reader));
                    z = checked((int)ReadSigned(reader));
                }
                else
                {
                    int index = previousRows + i - same - distance;
                    if (index < 0) throw new InvalidDataException("Invalid prior trail row.");
                    track = index < previousRows ? TrailRow.Read(previous, index) :
                        TrailRow.Read(current, index - previousRows + same);
                    (x, z) = track.To;
                }
                var row = new TrailRow(x, z,
                    checked((short)(track.Dx + ReadSigned(reader))), checked((short)(track.Dz + ReadSigned(reader))),
                    unchecked(track.Heading + (uint)ReadSigned(reader)), unchecked(track.Distance + (uint)ReadSigned(reader)),
                    unchecked(clock + (uint)ReadSigned(reader)), checked((ushort)(track.Kind + ReadSigned(reader))));
                clock = row.Tick;
                row.Write(current, i);
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException("Unexpected end of ground trails.");
            return current;
        }

        private static ulong Predict(Node previous)
        {
            double last = ReplayNumbers.ToDouble(previous.Bits);
            double older = ReplayNumbers.ToDouble(previous.PastBits.Value);
            return ReplayNumbers.ToBits(last + (last - older));
        }

        private static int FloatByteCount(ulong value) => value == 0 ? 1 :
            8 - ReplayNumbers.LowZeroBytes(value) -
            ReplayNumbers.HighZeroBytes(value);

        private long? StableId(Node node, string field)
        {
            var id = node?.Find(fogJournal && field == "Visions" ? "Team" : "Id");
            return id?.Type == Node.Kind.Integer ? id.Integer : null;
        }

        internal static void WriteUnsigned(BinaryWriter output, ulong value)
        {
            while (value >= 128)
            {
                output.Write((byte)(value | 128));
                value >>= 7;
            }
            output.Write((byte)value);
        }

        private static ulong ReadUnsigned(BinaryReader reader)
        {
            ulong result = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte value = reader.ReadByte();
                if (shift == 63 && value > 1) throw new InvalidDataException("Invalid replay varint.");
                result |= (ulong)(value & 127) << shift;
                if (value < 128) return result;
            }
            throw new InvalidDataException("Invalid binary varint.");
        }

        private static int ReadChildren(BinaryReader reader)
        {
            int count = ReadCount(reader);
            if (count > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Replay field count exceeds its payload.");
            return count;
        }

        internal static int ReadCount(BinaryReader reader)
        {
            ulong count = ReadUnsigned(reader);
            if (count > int.MaxValue) throw new InvalidDataException("Replay field size overflow.");
            return (int)count;
        }
        private static void WriteSigned(BinaryWriter output, long value) => WriteUnsigned(output, unchecked((ulong)((value << 1) ^ (value >> 63))));
        private static long ReadSigned(BinaryReader reader)
        {
            ulong value = ReadUnsigned(reader);
            return ((long)(value >> 1)) ^ -((long)(value & 1));
        }
    }
}
