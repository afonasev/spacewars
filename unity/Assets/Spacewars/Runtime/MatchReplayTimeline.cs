using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class MatchReplayTimeline : IDisposable
    {
        private const uint Magic = 0x50525753;
        private const int Version = 1;
        private const byte LegacyGzip = 31, Checkpoint = 0, Delta = 1, BinaryCheckpoint = 8, BinaryDelta = 9;
        private const int CheckpointTicks = 90 * 30;
        private const int MaxFrameBytes = 32 * 1024 * 1024;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly Stream input;
        private int decodedIndex = -1;
        private int lastMaterializedIndex = -1;
        private PlayableSpectatorFrame lastMaterialized;
        private byte[] decoded;
        private List<TrailJournal.Entry> trails;
        private BrotliCheckpointStream binaryCompression;
        private FieldDelta binaryFields;
        private TrailJournal.Decoder trailDecoder;
        private byte[] activeTrails;
        private int activeTrailIndex = -1;
        private readonly List<IndexEntry> entries = new List<IndexEntry>();

        private readonly struct IndexEntry
        {
            internal readonly long Tick;
            internal readonly long Offset;
            internal readonly int Length;
            internal readonly byte Encoding;
            internal readonly int BaseFrame;

            internal IndexEntry(long tick, long offset, int length, byte encoding, int baseFrame)
            {
                Tick = tick;
                Offset = offset;
                Length = length;
                Encoding = encoding;
                BaseFrame = baseFrame;
            }
        }

        internal long LastTick => entries.Count == 0 ? 0 : entries[entries.Count - 1].Tick;
        internal int Count => entries.Count;
        internal long FirstTick => entries.Count == 0 ? 0 : entries[0].Tick;

        // The caller owns the stream. The reader indexes completed frames without
        // allocating or decompressing their contents and tolerates a cut-off tail.
        internal MatchReplayTimeline(Stream input, long publishedLength = long.MaxValue)
        {
            this.input = input ?? throw new ArgumentNullException(nameof(input));
            using var reader = new BinaryReader(input, Utf8, leaveOpen: true);
            long lengthLimit = Math.Min(input.Length, publishedLength);
            if (lengthLimit < sizeof(uint) + sizeof(int) || reader.ReadUInt32() != Magic)
                throw new InvalidDataException("Unrecognized replay timeline.");
            if (reader.ReadInt32() != Version)
                throw new InvalidDataException("Unsupported replay timeline version.");

            int checkpoint = -1;
            while (lengthLimit - input.Position >= sizeof(long) + sizeof(int))
            {
                long tick = reader.ReadInt64();
                int length = reader.ReadInt32();
                if (tick < 0 || (entries.Count > 0 && tick <= LastTick) || length <= 0 || length > MaxFrameBytes)
                    throw new InvalidDataException("Invalid replay frame index.");
                if (length > lengthLimit - input.Position) break;
                long offset = input.Position;
                byte encoding = reader.ReadByte();
                bool binary = encoding == BinaryCheckpoint || encoding == BinaryDelta;
                if (entries.Count != 0 && binary != (trails != null))
                    throw new InvalidDataException("Replay frame encoding changed within the timeline.");

                if (encoding == Checkpoint || encoding == LegacyGzip || encoding == BinaryCheckpoint)
                    checkpoint = entries.Count;
                else if (checkpoint < 0 || !(encoding == Delta && entries[checkpoint].Encoding == Checkpoint ||
                    encoding == BinaryDelta && entries[checkpoint].Encoding == BinaryCheckpoint))
                    throw new InvalidDataException("Unrecognized replay frame encoding.");

                if (binary)
                {
                    trails ??= new List<TrailJournal.Entry>();
                    reader.ReadInt32();
                    var trail = TrailJournal.Index(reader, trails.Count, trails.Count == 0 ? -1 : trails[trails.Count - 1].BlockStart);
                    if (trail.AddedAt != (trails.Count == 0 ? 0 : trails[trails.Count - 1].End) ||
                        input.Position >= offset + length)
                        throw new InvalidDataException("Invalid replay trail journal.");
                    trails.Add(trail);
                }
                entries.Add(new IndexEntry(tick, offset, length, encoding, checkpoint));
                input.Position = offset + length;
            }
        }

        internal PlayableSpectatorFrame ReadAt(long tick, PlayableProfile profile, OfflineParticipant[] roster)
            => ReadFrame(FindFrame(tick), profile, roster);

        internal int FindFrame(long tick)
        {
            if (entries.Count == 0) throw new InvalidDataException("Replay timeline has no frames.");
            int low = 0;
            int high = entries.Count - 1;
            while (low < high)
            {
                int middle = low + (high - low + 1) / 2;
                if (entries[middle].Tick <= tick) low = middle;
                else high = middle - 1;
            }

            return low;
        }

        // The receiving client gets a standalone valid timeline. Bytes belonging
        // to later ticks never go into the returned stream.
        internal long CopyThrough(Stream destination, long endTick)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (ReferenceEquals(destination, input))
                throw new ArgumentException("Cannot overwrite the replay being read.", nameof(destination));
            var final = entries[FindFrame(endTick)];
            if (final.Tick > endTick) throw new InvalidDataException("Replay starts after the requested cutoff.");
            long remaining = final.Offset + final.Length;
            input.Position = 0;
            var buffer = new byte[8192];
            while (remaining > 0)
            {
                int count = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (count == 0) throw new EndOfStreamException();
                destination.Write(buffer, 0, count);
                remaining -= count;
            }
            return final.Tick;
        }

        internal PlayableSpectatorFrame ReadFrame(int index, PlayableProfile profile, OfflineParticipant[] roster)
        {
            var frame = LanJson.Read<MatchReplayFrame>(Utf8.GetString(ReadSerialized(index)));
            if (frame?.Overview == null || frame.Overview.Tick != entries[index].Tick)
                throw new InvalidDataException("Replay frame tick differs from its index.");
            var previous = index == lastMaterializedIndex + 1 ? lastMaterialized : null;
            lastMaterialized = frame.Materialize(profile, roster, previous);
            lastMaterializedIndex = index;
            return lastMaterialized;
        }

        internal long TickAt(int index) => entries[index].Tick;

        internal byte[] ReadSerialized(int index)
        {
            var entry = entries[index];
            if (trails != null) return ReadBinary(index, entry);

            if (decodedIndex < entry.BaseFrame || decodedIndex > index)
            {
                decoded = null;
                decodedIndex = entry.BaseFrame - 1;
            }
            for (int i = decodedIndex + 1; i <= index; i++)
            {
                var body = Decompress(entries[i]);
                decoded = entries[i].Encoding == Delta ? MatchReplayDelta.Read(decoded, body, MaxFrameBytes) : body;
                decodedIndex = i;
            }
            return decoded;
        }

        private byte[] ReadBinary(int index, IndexEntry final)
        {
            binaryCompression ??= new BrotliCheckpointStream();
            binaryFields ??= new FieldDelta();
            trailDecoder ??= new TrailJournal.Decoder();
            if (decodedIndex < final.BaseFrame || decodedIndex > index)
                decodedIndex = final.BaseFrame - 1;

            using var reader = new BinaryReader(input, Utf8, leaveOpen: true);
            for (int i = decodedIndex + 1; i <= index; i++)
            {
                var entry = entries[i];
                if (entry.Encoding == BinaryCheckpoint)
                {
                    binaryCompression.ResetReader();
                    binaryFields.Reset();
                }
                input.Position = entry.Offset + 1;
                int expanded = reader.ReadInt32();
                var trail = trails[i];
                input.Position = trail.BodyAt + trail.BodySize;
                int size = checked((int)(entry.Offset + entry.Length - input.Position));
                byte[] body = reader.ReadBytes(size);
                if (body.Length != size) throw new EndOfStreamException();
                binaryFields.Decode(binaryFields.Previous, binaryCompression.Decode(body, expanded));
                decodedIndex = i;
            }

            // World fields decode independently of cosmetic trail history. When
            // seeking, rebuild that history only for the requested frame.
            if (activeTrailIndex != index)
            {
                var previous = activeTrailIndex == index - 1 && activeTrailIndex >= 0
                    ? trails[activeTrailIndex] : (TrailJournal.Entry?)null;
                activeTrails = trailDecoder.Restore(reader, trails, index, activeTrails, previous);
                activeTrailIndex = index;
            }
            var restored = binaryFields.Previous.WithBlob("GroundTrailRows", activeTrails);
            return TrailVisibility.Toggle(restored, activeTrails, out _).ToJson();
        }

        public void Dispose()
        {
            binaryCompression?.Dispose();
            trailDecoder?.Dispose();
        }

        private byte[] Decompress(IndexEntry entry)
        {
            int prefix = entry.Encoding == LegacyGzip ? 0 : 1;
            input.Position = entry.Offset + prefix;
            var bytes = new byte[entry.Length - prefix];
            int read = 0;
            while (read < bytes.Length)
            {
                int count = input.Read(bytes, read, bytes.Length - read);
                if (count == 0) throw new EndOfStreamException();
                read += count;
            }

            using var source = new MemoryStream(bytes, writable: false);
            using var gzip = new GZipStream(source, CompressionMode.Decompress);
            using var json = new MemoryStream();
            var buffer = new byte[8192];
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (json.Length + read > MaxFrameBytes)
                    throw new InvalidDataException("Replay frame exceeds the decoded size limit.");
                json.Write(buffer, 0, read);
            }

            return json.ToArray();
        }

        internal sealed class Writer : IDisposable
        {
            private readonly BinaryWriter output;
            private readonly bool legacy;
            private readonly TrailJournal trails;
            private readonly BrotliCheckpointStream compression;
            private readonly FieldDelta fields;
            private readonly FieldDelta predictor;
            private readonly MatchReplayFrame.TrailPacker trailPacker;
            private long lastTick = -1, lastCheckpoint;
            private bool startsCheckpoint = true;

            internal long LastTick => lastTick;

            internal Writer(Stream stream, bool legacy = false, bool continueExisting = false)
            {
                if (stream == null) throw new ArgumentNullException(nameof(stream));
                this.legacy = legacy;
                int firstTrailSegment = 0;
                if (continueExisting)
                {
                    if (legacy) throw new ArgumentException("Cannot continue a legacy timeline writer.", nameof(legacy));
                    stream.Position = 0;
                    using var prefix = new MatchReplayTimeline(stream);
                    if (prefix.Count == 0 || prefix.trails == null ||
                        prefix.entries[prefix.Count - 1].Offset + prefix.entries[prefix.Count - 1].Length != stream.Length)
                        throw new InvalidDataException("Invalid replay prefix.");
                    lastTick = prefix.LastTick;
                    firstTrailSegment = prefix.trails[prefix.Count - 1].End;
                    stream.Position = stream.Length;
                }
                if (!legacy)
                {
                    trails = new TrailJournal(firstSegment: firstTrailSegment);
                    compression = new BrotliCheckpointStream();
                    fields = new FieldDelta(fogJournal: true, predictFloats: true);
                    predictor = new FieldDelta();
                    trailPacker = new MatchReplayFrame.TrailPacker();
                }
                output = new BinaryWriter(stream, Utf8, leaveOpen: true);
                if (!continueExisting)
                {
                    output.Write(Magic);
                    output.Write(Version);
                }
            }

            internal void Append(PlayableSpectatorFrame frame, ReplayCombatSample[] combat = null)
            {
                if (frame == null) throw new ArgumentNullException(nameof(frame));
                // High-rate recordings have 67 ms between frames. Level 9 keeps
                // the same lossless stream without the costly optimal parse.
                int quality = MatchReplayCapture.Stride(frame.Players.Count) < 30 ? 9 : 11;
                var projected = MatchReplayFrame.Project(frame, compact: !legacy, trailPacker);
                projected.Combat = combat;
                if (!legacy && ReplayNodeWriter.TryProject(projected, MaxFrameBytes, out var fields))
                {
                    AppendBinary(frame.Overview.Tick, fields, quality);
                    return;
                }
                AppendSerialized(frame.Overview.Tick, Utf8.GetBytes(LanJson.Write(projected)), quality);
            }

            internal void AppendSerialized(long tick, byte[] bytes, int quality = 11)
            {
                RequireNextTick(tick);
                if (bytes.Length > MaxFrameBytes) throw new InvalidDataException("Replay frame exceeds the size limit.");
                if (legacy)
                {
                    using var compressed = new MemoryStream();
                    using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                        gzip.Write(bytes, 0, bytes.Length);
                    output.Write(tick);
                    output.Write((int)compressed.Length);
                    output.Write(compressed.GetBuffer(), 0, (int)compressed.Length);
                }
                else
                {
                    AppendBinary(tick, Node.Parse(bytes), quality);
                    return;
                }
                lastTick = tick;
            }

            private void RequireNextTick(long tick)
            {
                if (tick <= lastTick) throw new ArgumentException("Replay frame ticks must increase.", nameof(tick));
            }

            private void AppendBinary(long tick, Node frame, int quality)
            {
                RequireNextTick(tick);
                bool checkpoint = startsCheckpoint || tick - lastCheckpoint >= CheckpointTicks;
                if (checkpoint)
                {
                    startsCheckpoint = false;
                    lastCheckpoint = tick;
                    fields.Reset();
                    predictor.Reset();
                }
                byte[] active = frame.Find("GroundTrailRows")?.Bytes ?? throw new InvalidDataException("Missing replay trails.");
                var batch = trails.Capture(active, tick, quality);
                frame = TrailVisibility.Toggle(frame.WithBlob("GroundTrailRows", Array.Empty<byte>()), active, out _);
                byte[] delta = fields.Encode(predictor.Previous, frame, trailDrop: batch.Dropped);
                predictor.Decode(predictor.Previous, delta);
                byte[] chunk = compression.Encode(delta, checkpoint, quality);
                int length = sizeof(byte) + sizeof(int) + batch.Data.Length + chunk.Length;
                if (length > MaxFrameBytes) throw new InvalidDataException("Compressed replay frame exceeds the size limit.");
                output.Write(tick);
                output.Write(length);
                output.Write(checkpoint ? BinaryCheckpoint : BinaryDelta);
                output.Write(delta.Length);
                output.Write(batch.Data);
                output.Write(chunk);
                lastTick = tick;
            }

            public void Dispose()
            {
                compression?.Dispose();
                trails?.Dispose();
                output.Dispose();
            }
        }

        internal sealed class MatchReplayFrame
        {
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
            public ReplayCombatSample[] Combat;
            public int Seed;
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
            public BotCameraActivity[] CameraActivities;
            [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
            public long[] LossCosts;
            public LanOwnerFrame Overview;
            public LanOwnerFrame[] Players;
            public PlayableEntitySnapshot[] Entities;
            public LanVisionFrame[] Visions;
            public byte[][] Discovery;
            public byte[] GroundTrailRows;
            public byte[][] GroundTrailVisibility;
            public byte[][] BattleMarkVisibility;
            public PlayableSoundEvent[] SoundRows;
            public int[][] SoundIndices;
            public int[][] EntityIndices;
            public int[] VisionIndices;

            internal static MatchReplayFrame Project(PlayableSpectatorFrame frame, bool compact, TrailPacker packer = null)
            {
                int count = frame.Players.Count + 1;
                var projected = new LanOwnerFrame[count - 1];
                var entityPool = new List<PlayableEntitySnapshot>();
                var byEntity = new Dictionary<PlayableEntitySnapshot, int>();
                var visionPool = new List<LanVisionFrame>();
                var byVision = new Dictionary<TeamVisionSnapshot, int>();
                var entityIndices = new int[count][];
                var visionIndices = new int[count];
                var soundPool = compact ? new List<PlayableSoundEvent>() : null;
                var bySound = compact ? new Dictionary<PlayableSoundEvent, int>() : null;
                var soundIndices = compact ? new int[count][] : null;
                var trails = compact ? frame.Overview.GroundTrails : null;
                var byTrail = compact ? new Dictionary<PlayableGroundTrail, int>(trails.Count) : null;
                if (compact)
                {
                    for (int i = 0; i < trails.Count; i++)
                        byTrail.Add(trails[i], i);
                }
                var trailVisibility = compact ? new byte[count - 1][] : null;
                int markCount=frame.Overview.BattleMarks.Count;
                var markVisibility=compact && markCount>0 ? new byte[count-1][] : null;
                LanOwnerFrame overview = null;
                for (int slot = 0; slot < count; slot++)
                {
                    var view = slot == 0 ? frame.Overview : frame.Players[slot - 1];
                    var fields = LanOwnerFrame.ProjectReplay(view,includeBattleMarks:slot==0 || markVisibility==null, includeHistory:!compact);
                    if (slot>0 && markVisibility!=null)
                        markVisibility[slot-1]=view.BattleMarks.ReplayVisibility(markCount);
                    if (compact)
                    {
                        if (slot != 0)
                        {
                            var visibility = new byte[(trails.Count + 7) / 8];
                            foreach (var trail in view.GroundTrails)
                            {
                                int index = byTrail[trail];
                                visibility[index / 8] |= (byte)(1 << (index % 8));
                            }
                            trailVisibility[slot - 1] = visibility;
                        }
                        fields.GroundTrails = null;

                        var sounds = new int[view.Sounds.Count];
                        int n = 0;
                        foreach (var sound in view.Sounds)
                        {
                            if (!bySound.TryGetValue(sound, out int index))
                            {
                                index = soundPool.Count;
                                bySound.Add(sound, index);
                                soundPool.Add(sound);
                            }
                            sounds[n++] = index;
                        }
                        soundIndices[slot] = sounds;
                        fields.Sounds = null;
                    }
                    if (slot == 0) overview = fields;
                    else projected[slot - 1] = fields;

                    var indices = new int[view.Entities.Count];
                    int i = 0;
                    foreach (var actor in view.Entities)
                    {
                        if (!byEntity.TryGetValue(actor, out int index))
                        {
                            index = entityPool.Count;
                            byEntity.Add(actor, index);
                            entityPool.Add(actor);
                        }
                        indices[i++] = index;
                    }
                    entityIndices[slot] = indices;
                    if (!byVision.TryGetValue(view.Vision, out int fog))
                    {
                        fog = visionPool.Count;
                        byVision.Add(view.Vision, fog);
                        visionPool.Add(LanVisionFrame.Project(view.Vision));
                    }
                    visionIndices[slot] = fog;
                }
                var discovery = compact ? new byte[visionPool.Count][] : null;
                if (discovery != null)
                {
                    for (int i = 0; i < visionPool.Count; i++)
                    {
                        discovery[i] = PackDiscovery(visionPool[i].Discovered);
                        visionPool[i].Discovered = null;
                    }
                }
                return new MatchReplayFrame
                {
                    Seed = frame.Overview.Seed, Overview = overview, Players = projected,
                    LossCosts = frame.LossCosts?.ToArray(),
                    Entities = entityPool.ToArray(), Visions = visionPool.ToArray(), Discovery = discovery,
                    EntityIndices = entityIndices, VisionIndices = visionIndices,
                    GroundTrailRows = compact ? (packer?.Pack(trails) ?? PackTrails(trails)) : null, GroundTrailVisibility = trailVisibility, BattleMarkVisibility=markVisibility,
                    SoundRows = soundPool?.ToArray(), SoundIndices = soundIndices
                };
            }

            private const int TrailRowBytes = 24;
            private const double TrailMillimeters = 1000;

            private static void WriteTrailAxis(BinaryWriter writer, double from, double to)
            {
                int start = checked((int)Math.Round(from * TrailMillimeters));
                int end = checked((int)Math.Round(to * TrailMillimeters));
                if (start < -0x800000 || start >= 0x800000)
                    throw new InvalidDataException("Replay ground trail is outside the grid.");
                writer.Write(unchecked((ushort)start));
                writer.Write(unchecked((byte)(start >> 16)));
                writer.Write(checked((short)(end - start)));
            }

            private static (double From, double To) ReadTrailAxis(BinaryReader reader)
            {
                int start = reader.ReadUInt16() | (reader.ReadSByte() << 16);
                return (start / TrailMillimeters, (start + reader.ReadInt16()) / TrailMillimeters);
            }

            // The live journal appends immutable samples and expires a prefix.
            // Reuse a row only after checking the actual sample identity. Restores
            // and arbitrary histories can fall back to encoding every changed row.
            internal sealed class TrailPacker
            {
                private IReadOnlyList<PlayableGroundTrail> previous;
                private byte[] bytes;

                internal byte[] Pack(IReadOnlyList<PlayableGroundTrail> trails)
                {
                    if (ReferenceEquals(trails, previous)) return bytes;
                    int first = 0, overlap = 0;
                    if (previous != null && trails.Count != 0)
                    {
                        while (first < previous.Count && !ReferenceEquals(previous[first], trails[0])) first++;
                        int limit = Math.Min(previous.Count - first, trails.Count);
                        while (overlap < limit && ReferenceEquals(previous[first + overlap], trails[overlap])) overlap++;
                    }
                    if (bytes == null || first != 0 || overlap != trails.Count || previous.Count != trails.Count)
                        bytes = PackTrails(trails, bytes, first, overlap);
                    previous = trails;
                    return bytes;
                }
            }

            internal static byte[] PackTrails(IReadOnlyList<PlayableGroundTrail> trails, byte[] prior = null, int first = 0, int overlap = 0)
            {
                var result = new byte[checked(trails.Count * TrailRowBytes)];
                int prefix = checked(overlap * TrailRowBytes);
                if (prefix != 0) Buffer.BlockCopy(prior, checked(first * TrailRowBytes), result, 0, prefix);
                if (overlap == trails.Count) return result;
                using var buffer = new MemoryStream(result);
                buffer.Position = prefix;
                using var writer = new BinaryWriter(buffer, Utf8, leaveOpen: true);
                for (int i = overlap; i < trails.Count; i++)
                {
                    var trail = trails[i];
                    // Ground impressions are cosmetic. Store millimetre positions
                    // and float headings without quantizing units, projectiles or fog.
                    WriteTrailAxis(writer, trail.From.X, trail.To.X);
                    WriteTrailAxis(writer, trail.From.Z, trail.To.Z);
                    writer.Write((float)trail.Heading);
                    writer.Write((float)trail.Distance);
                    writer.Write(unchecked((uint)trail.Tick));
                    writer.Write(checked((ushort)trail.Kind));
                }
                return result;
            }

            // The renderer caches each immutable impression's tessellated geometry by identity.
            // Recorded histories are in tick order. Keep the matching impressions while still
            // using the new frame's order and visibility, including for legacy recordings.
            internal static void ReuseTrails(PlayableGroundTrail[] current, IReadOnlyList<PlayableGroundTrail> previous)
            {
                if (current == null || previous == null) return;
                int prior = 0;
                for (int i = 0; i < current.Length && prior < previous.Count; i++)
                {
                    var trail = current[i];
                    while (prior < previous.Count && previous[prior].Tick < trail.Tick) prior++;
                    if (prior == previous.Count) break;
                    var old = previous[prior];
                    if (old.Tick == trail.Tick && old.Kind == trail.Kind && old.From.Equals(trail.From) &&
                        old.To.Equals(trail.To) && old.Heading == trail.Heading && old.Distance == trail.Distance)
                    {
                        current[i] = old;
                        prior++;
                    }
                }
            }

            // Ready sites cache their terrain-dependent defensive pad layout. Keep that
            // immutable geometry across snapshots while applying all live ownership,
            // construction and mine state from the newly recorded perspective.
            private static void ReuseSiteLayouts(LanOwnerFrame current, PlayableSnapshot previous)
            {
                if (previous == null || current.Sites == null) return;
                int count = Math.Min(current.Sites.Length, previous.Sites.Count);
                for (int i = 0; i < count; i++)
                {
                    var state = current.Sites[i];
                    var site = state.Site;
                    var old = previous.Sites[i].Site;
                    if (site.Id != old.Id || site.Kind != old.Kind || !site.Position.Equals(old.Position) ||
                        site.Slots.Count != old.Slots.Count) continue;
                    bool same = true;
                    for (int j = 0; j < site.Slots.Count; j++)
                    {
                        var a = site.Slots[j];
                        var b = old.Slots[j];
                        if (a.Id == b.Id && a.Position.Equals(b.Position) && a.Heading == b.Heading) continue;
                        same = false;
                        break;
                    }
                    if (same) current.Sites[i] = state.WithLayout(old);
                }
            }

            internal static PlayableGroundTrail[] UnpackTrails(byte[] data, long currentTick)
            {
                int count = data.Length / TrailRowBytes;
                if (data.Length % TrailRowBytes != 0 || count > GroundTrailJournal.Capacity)
                    throw new InvalidDataException("Invalid trail row count.");
                using var bytes = new MemoryStream(data, writable: false);
                using var rows = new BinaryReader(bytes, Utf8);
                var trails = new PlayableGroundTrail[count];
                for (int i = 0; i < count; i++)
                {
                    var x = ReadTrailAxis(rows);
                    var z = ReadTrailAxis(rows);
                    double heading = rows.ReadSingle(), distance = rows.ReadSingle();
                    uint tick = rows.ReadUInt32();
                    long expandedTick = currentTick - unchecked((uint)currentTick - tick);
                    trails[i] = new PlayableGroundTrail(new NavPoint(x.From, z.From), new NavPoint(x.To, z.To),
                        heading, distance, expandedTick, (PlayableEntityKind)rows.ReadUInt16());
                }
                return trails;
            }

            private void HydrateTrails(PlayableSpectatorFrame previous)
            {
                if (GroundTrailRows == null)
                {
                    if (previous != null)
                    {
                        ReuseTrails(Overview.GroundTrails, previous.Overview.GroundTrails);
                        for (int i = 0; i < Players.Length; i++)
                            ReuseTrails(Players[i].GroundTrails, previous.Players[i].GroundTrails);
                    }
                    return;
                }
                int count = GroundTrailRows.Length / TrailRowBytes;
                if (GroundTrailRows.Length % TrailRowBytes != 0 || count > GroundTrailJournal.Capacity ||
                    GroundTrailVisibility?.Length != Players.Length)
                    throw new InvalidDataException("Invalid replay ground trails.");
                var trails = UnpackTrails(GroundTrailRows, Overview.Tick);
                ReuseTrails(trails, previous?.Overview.GroundTrails);
                Overview.GroundTrails = trails;
                for (int slot = 0; slot < Players.Length; slot++)
                {
                    var mask = GroundTrailVisibility[slot];
                    if (mask?.Length != (count + 7) / 8)
                        throw new InvalidDataException("Invalid replay ground-trail visibility.");
                    var visible = new List<PlayableGroundTrail>();
                    for (int i = 0; i < count; i++)
                        if ((mask[i / 8] & (1 << (i % 8))) != 0)
                            visible.Add(trails[i]);
                    Players[slot].GroundTrails = visible.ToArray();
                }
            }

            // The cell list is sorted by X and then unsigned Z. Encode runs of
            // consecutive cells rather than decimal coordinate keys per cell.
            internal static byte[] PackDiscovery(long[] cells)
            {
                using var packed = new MemoryStream();
                for (int i = 0; i < cells.Length;)
                {
                    long start = cells[i];
                    int end = i + 1;
                    while (end < cells.Length && (cells[end] >> 32) == (start >> 32) &&
                        cells[end] == start + end - i)
                        end++;
                    int x = (int)(start >> 32), z = unchecked((int)start);
                    MatchReplayDelta.WriteInteger(packed, (x << 1) ^ (x >> 31));
                    MatchReplayDelta.WriteInteger(packed, (z << 1) ^ (z >> 31));
                    MatchReplayDelta.WriteInteger(packed, end - i);
                    i = end;
                }
                return packed.ToArray();
            }

            internal static long[] UnpackDiscovery(byte[] packed)
            {
                var cells = new List<long>();
                for (int offset = 0; offset < packed.Length;)
                {
                    int x = MatchReplayDelta.ReadInteger(packed, ref offset);
                    int z = MatchReplayDelta.ReadInteger(packed, ref offset);
                    int length = MatchReplayDelta.ReadInteger(packed, ref offset);
                    if (length <= 0 || cells.Count + (long)length > MaxFrameBytes / sizeof(long))
                        throw new InvalidDataException("Invalid replay discovery run.");
                    x = (x >> 1) ^ -(x & 1);
                    z = (z >> 1) ^ -(z & 1);
                    for (int step = 0; step < length; step++)
                        cells.Add(PlayableVision.CellKey(x, z + step));
                }
                return cells.ToArray();
            }

            private void HydrateRows(LanOwnerFrame view, int slot)
            {
                // Older timeline bodies store rows directly in each perspective.
                if (EntityIndices == null && VisionIndices == null) return;
                if (EntityIndices?.Length != Players.Length + 1 || VisionIndices?.Length != Players.Length + 1 ||
                    EntityIndices[slot] == null || Entities == null || Visions == null)
                    throw new InvalidDataException("Invalid replay perspective rows.");
                int vision = VisionIndices[slot];
                if (vision < 0 || vision >= Visions.Length || Visions[vision] == null)
                    throw new InvalidDataException("Invalid replay vision index.");
                view.Vision = Visions[vision];
                if (SoundIndices != null)
                {
                    if (SoundIndices.Length != Players.Length + 1 || SoundIndices[slot] == null || SoundRows == null)
                        throw new InvalidDataException("Invalid replay sound rows.");
                    var sounds = SoundIndices[slot];
                    view.Sounds = new PlayableSoundEvent[sounds.Length];
                    for (int i = 0; i < sounds.Length; i++)
                    {
                        if (sounds[i] < 0 || sounds[i] >= SoundRows.Length || SoundRows[sounds[i]] == null)
                            throw new InvalidDataException("Invalid replay sound index.");
                        view.Sounds[i] = SoundRows[sounds[i]];
                    }
                }
                var source = EntityIndices[slot];
                view.Entities = new PlayableEntitySnapshot[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    int index = source[i];
                    if (index < 0 || index >= Entities.Length || Entities[index] == null)
                        throw new InvalidDataException("Invalid replay entity index.");
                    view.Entities[i] = Entities[index];
                }
            }

            internal PlayableSpectatorFrame Materialize(PlayableProfile profile, OfflineParticipant[] roster, PlayableSpectatorFrame previous = null)
            {
                if (Players == null || Players.Length != roster.Length || Players.Length < 2 || Players.Length > 8)
                    throw new InvalidDataException("Invalid replay roster.");
                if (Discovery != null)
                {
                    if (Visions?.Length != Discovery.Length)
                        throw new InvalidDataException("Invalid replay discovery pool.");
                    for (int i = 0; i < Visions.Length; i++)
                        Visions[i].Discovered = UnpackDiscovery(Discovery[i]);
                }
                if (Players.Any(player => player == null))
                    throw new InvalidDataException("Missing replay perspective.");
                HydrateTrails(previous);
                if (BattleMarkVisibility!=null)
                {
                    if (BattleMarkVisibility.Length!=Players.Length) throw new InvalidDataException("Invalid replay mark perspectives.");
                    var marks=Overview.DecodeMarks();
                    for (int slot=0;slot<Players.Length;slot++) Players[slot].RestoreReplayMarks(marks.VisibleRows(BattleMarkVisibility[slot]));
                }
                var players = new PlayableSnapshot[Players.Length];
                for (int i = 0; i < players.Length; i++)
                {
                    if (Players[i]?.OwnerId != roster[i].Id || Players[i].Owner != (PlayableOwner)i)
                        throw new InvalidDataException("Replay perspective does not match the roster.");
                    ReuseSiteLayouts(Players[i], previous?.Players[i]);
                    HydrateRows(Players[i], i + 1);
                    players[i] = Players[i].MaterializeReplay(profile, roster, Seed);
                }
                ReuseSiteLayouts(Overview, previous?.Overview);
                HydrateRows(Overview, 0);
                return new PlayableSpectatorFrame(Overview.MaterializeReplay(profile, roster, Seed), players, LossCosts) { ReplayCombat = Combat };
            }
        }
    }
}
