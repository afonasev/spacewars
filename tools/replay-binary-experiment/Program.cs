using System.IO.Compression;
using System.Text.Json;
using Spacewars.Runtime;

// Standalone benchmark for the experimental replay envelope. Game loaders still
// use MatchReplayTimeline; the output here is checked by the probe itself.
if (args.Length < 3)
    throw new ArgumentException("Expected source timeline, compressed metadata and report path.");

var source = args[0];
var metadata = args[1];
var report = args[2];
int frameLimit = args.Length > 3 ? int.Parse(args[3]) : int.MaxValue;
bool full = frameLimit == int.MaxValue;
using var input = File.OpenRead(source);
using var reader = new BinaryReader(input);
var envelope = reader.ReadBytes(8);
if (!envelope.AsSpan().SequenceEqual(new byte[] { 83, 87, 82, 80, 1, 0, 0, 0 }))
    throw new InvalidDataException("Unexpected source envelope.");
string directory = Path.GetDirectoryName(Path.GetFullPath(report));
Directory.CreateDirectory(directory);
using var packed = new BinaryWriter(File.Create(Path.Combine(directory, "field-delta.swr")));
string streamingPath = Path.Combine(directory, "stream-field-delta.swr");
using var streaming = new BinaryWriter(new FileStream(streamingPath, FileMode.Create, FileAccess.Write, FileShare.Read));
using var plain = new BinaryWriter(File.Create(Path.Combine(directory, "binary-byte-delta.swr")));
packed.Write(envelope);
streaming.Write(envelope);
using var blocks = new BrotliCheckpointStream();
plain.Write(envelope);
byte[] previousJson = null, previousBinary = null;
Node previousSource = null;
bool useColumns = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_COLUMNS") == "1";
bool useTrailJournal = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_TRAIL_JOURNAL") == "1";
bool useFogJournal = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_FOG_JOURNAL") == "1";
bool predictTrailVisibility = useTrailJournal && Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_TRAIL_VISIBILITY") == "1";
long visibilityCorrections = 0;
int trailBlockSeconds = int.TryParse(Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_TRAIL_BLOCK_SECONDS"), out int trailSeconds) ? trailSeconds : 30;
bool predictFloats = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_PREDICT_FLOATS") == "1";
using var trails = useTrailJournal ? new TrailJournal(trailBlockSeconds) : null;
long trailJournalBytes = 0;
var encoder = new FieldDelta(useColumns, useFogJournal, predictFloats);
var decoder = new FieldDelta(useColumns);
var delta = new MatchReplayDelta.Encoder();
var sourceHash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
var decodeHash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
int frames = 0, viewpoints = 0;
int checkpointTicks = 30 * (int.TryParse(Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_CHECKPOINT_SECONDS"), out int seconds) ? seconds : 60);
long tick = -1, lastCheckpoint = -checkpointTicks;
var cost = new Dictionary<string, long>();
var frameHash = new List<byte[]>();
var frameTicks = new List<long>();
long sourceBytes = 8;
var clock = System.Diagnostics.Stopwatch.StartNew();
while (input.Position < input.Length && frames < frameLimit)
{
    tick = reader.ReadInt64();
    int size = reader.ReadInt32();
    var record = reader.ReadBytes(size);
    if (record.Length != size) throw new EndOfStreamException();
    sourceBytes += 12 + size;
    bool sourceCheckpoint = record[0] == 0;
    bool checkpoint = tick - lastCheckpoint >= checkpointTicks;
    if (checkpoint) lastCheckpoint = tick;
    using var gzip = new GZipStream(new MemoryStream(record, 1, record.Length - 1), CompressionMode.Decompress);
    using var body = new MemoryStream();
    gzip.CopyTo(body);
    byte[] json = sourceCheckpoint ? body.ToArray() : MatchReplayDelta.Read(previousJson, body.ToArray(), 32 * 1024 * 1024);
    previousJson = json;
    var current = Node.Parse(json);
    if (current.Find("Overview")?.Find("Tick")?.Integer != tick || current.Find("Players")?.Children.Length != 8)
        throw new InvalidDataException("Unexpected replay tick or player count.");
    viewpoints += 9;
    if (checkpoint)
    {
        previousSource = null;
        previousBinary = null;
        encoder.Reset();
        decoder.Reset();
    }

    var binary = new FieldDelta();
    byte[] snapshot = binary.Encode(null, current);
    byte[] snapshotDelta;
    if (checkpoint) snapshotDelta = snapshot;
    else
    {
        using var buffer = new MemoryStream();
        delta.Write(buffer, previousBinary, snapshot);
        snapshotDelta = buffer.ToArray();
        if (!MatchReplayDelta.Read(previousBinary, snapshotDelta, 32 * 1024 * 1024).AsSpan().SequenceEqual(snapshot))
            throw new InvalidDataException("Binary byte delta differs.");
    }
    WriteFrame(plain, tick, checkpoint, snapshotDelta);

    var writtenFrame = current;
    TrailJournal.Batch batch = default;
    byte[] activeTrails = null;
    if (useTrailJournal)
    {
        activeTrails = current.Find("GroundTrailRows")?.Bytes ?? throw new InvalidDataException("Missing ground trails.");
        batch = trails.Capture(activeTrails, tick);
        writtenFrame = current.WithBlob("GroundTrailRows", Array.Empty<byte>());
        if (predictTrailVisibility)
        {
            writtenFrame = TrailVisibility.Toggle(writtenFrame, activeTrails, out long corrections);
            visibilityCorrections += corrections;
        }
        trailJournalBytes += batch.Data.Length;
    }
    byte[] fieldDelta = encoder.Encode(previousSource, writtenFrame, cost, useTrailJournal ? batch.Dropped : null);
    byte[] compressed = WriteFrame(packed, tick, checkpoint, fieldDelta);
    byte[] chunk = blocks.Encode(fieldDelta, checkpoint);
    streaming.Write(tick);
    streaming.Write(chunk.Length + 5 + (useTrailJournal ? batch.Data.Length : 0));
    streaming.Write((byte)((predictTrailVisibility ? 8 : useTrailJournal ? 6 : 4) + (checkpoint ? 0 : 1)));
    streaming.Write(fieldDelta.Length);
    if (useTrailJournal) streaming.Write(batch.Data);
    streaming.Write(chunk);
    byte[] fromStream = blocks.Decode(chunk, fieldDelta.Length);
    if (!fromStream.AsSpan().SequenceEqual(Decompress(compressed)))
        throw new InvalidDataException($"Streaming delta differs at {tick}.");
    var restored = decoder.Decode(checkpoint ? null : decoder.Previous, fromStream);
    var reconstructed = useTrailJournal ? restored.WithBlob("GroundTrailRows", activeTrails) : restored;
    if (predictTrailVisibility) reconstructed = TrailVisibility.Toggle(reconstructed, activeTrails, out _);
    byte[] decodedJson = reconstructed.ToJson();
    if (!decodedJson.AsSpan().SequenceEqual(json))
        throw new InvalidDataException($"Round-trip changed source JSON at tick {tick}.");
    if (!binary.Decode(null, snapshot, reset: true).ToJson().AsSpan().SequenceEqual(json))
        throw new InvalidDataException($"Binary snapshot changed source JSON at tick {tick}.");

    frameHash.Add(System.Security.Cryptography.SHA256.HashData(json));
    frameTicks.Add(tick);
    sourceHash.AppendData(json);
    decodeHash.AppendData(decodedJson);
    previousSource = restored;
    previousBinary = snapshot;
    frames++;
    if (frames % 60 == 0)
        Console.WriteLine($"frames={frames} tick={tick} source={sourceBytes} binary={plain.BaseStream.Position} field={packed.BaseStream.Position} streaming={streaming.BaseStream.Position}");
}
if (full && (tick < 18000 || frames < 600))
    throw new InvalidDataException("Incomplete ten-minute recording.");
long metadataBytes = new FileInfo(metadata).Length;
int packedMetadataBytes = full ? PackMetadata(metadata, directory) : (int)metadataBytes;
string originalHash = Convert.ToHexString(sourceHash.GetHashAndReset());
string restoredHash = Convert.ToHexString(decodeHash.GetHashAndReset());
if (originalHash != restoredHash) throw new InvalidDataException("Round-trip hash differs.");
streaming.Flush();
var seekTicks = VerifyStoredTimeline(streamingPath, frameTicks, frameHash, useColumns);
var results = new
{
    frames, tick, viewpoints,
    sourceTimelineBytes = sourceBytes,
    metadataBytes,
    sourceTotalBytes = sourceBytes + metadataBytes,
    binaryByteDeltaTimelineBytes = plain.BaseStream.Position,
    binaryByteDeltaTotalBytes = plain.BaseStream.Position + metadataBytes,
    fieldDeltaTimelineBytes = packed.BaseStream.Position,
    fieldDeltaTotalBytes = packed.BaseStream.Position + metadataBytes,
    streamingTimelineBytes = streaming.BaseStream.Position,
    streamingTotalBytes = streaming.BaseStream.Position + metadataBytes,
    packedMetadataBytes,
    combinedBinaryTotalBytes = streaming.BaseStream.Position + packedMetadataBytes,
    originalHash, restoredHash,
    columns = useColumns,
    predictsFloats = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_PREDICT_FLOATS") == "1",
    checkpointTicks,
    useTrailJournal,
    useFogJournal,
    predictTrailVisibility,
    visibilityCorrections,
    trailJournalBytes,
    trailBlockSeconds = useTrailJournal ? trailBlockSeconds : 0,
    trailSegments = trails?.Segments ?? 0,
    fogPatches = encoder.FogPatches,
    fogPixelsChanged = encoder.FogPixelsChanged,
    seekTicks,
    elapsedSeconds = clock.Elapsed.TotalSeconds,
    uncompressedFieldCosts = cost.OrderByDescending(row => row.Value).ToDictionary()
};
string result = JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true });
File.WriteAllText(report, result + Environment.NewLine);
Console.WriteLine(result);

static int PackMetadata(string path, string directory)
{
    using var baseline = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
    using var expanded = new MemoryStream();
    baseline.CopyTo(expanded);
    byte[] original = expanded.ToArray();
    var encoder = new FieldDelta(columns: true, predictFloats: Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_PREDICT_FLOATS") == "1");
    var decoder = new FieldDelta(columns: true);
    byte[] fields = encoder.Encode(null, Node.Parse(original));
    string target = Path.Combine(directory, "metadata.fields.br");
    using (var output = new BrotliStream(File.Create(target), CompressionLevel.SmallestSize))
        output.Write(fields);
    byte[] reconstructed = decoder.Decode(null, Decompress(File.ReadAllBytes(target))).ToJson();
    if (!reconstructed.AsSpan().SequenceEqual(original))
        throw new InvalidDataException("Metadata or statistics changed.");
    return checked((int)new FileInfo(target).Length);
}

static long[] VerifyStoredTimeline(string path, List<long> ticks, List<byte[]> hashes, bool columns)
{
    using var input = File.OpenRead(path);
    using var reader = new BinaryReader(input);
    input.Position = 8;
    var index = new List<(int Key, long Offset)>();
    var trailIndex = new List<TrailJournal.Entry>();
    int checkpoint = -1;
    while (input.Position < input.Length)
    {
        long offset = input.Position;
        long tick = reader.ReadInt64();
        int length = reader.ReadInt32();
        byte marker = reader.ReadByte();
        if (marker is 4 or 6 or 8) checkpoint = index.Count;
        else if (marker is not (5 or 7 or 9) || checkpoint < 0) throw new InvalidDataException("Wrong stored binary marker.");
        if (tick != ticks[index.Count]) throw new InvalidDataException("Stored frame tick differs.");
        index.Add((checkpoint, offset));
        if (marker is 6 or 7 or 8 or 9)
        {
            reader.ReadInt32();
            var entry = TrailJournal.Index(reader, trailIndex.Count, trailIndex.Count == 0 ? -1 : trailIndex[^1].BlockStart);
            if (entry.AddedAt != (trailIndex.Count == 0 ? 0 : trailIndex[^1].End))
                throw new InvalidDataException("Trail journal sequence differs.");
            trailIndex.Add(entry);
        }
        input.Position = offset + 12 + length;
    }
    if (index.Count != ticks.Count) throw new InvalidDataException("Stored frame count differs.");

    using var compression = new BrotliCheckpointStream();
    var codec = new FieldDelta(columns);
    void ReadAndCheck(int first, int last)
    {
        input.Position = index[first].Offset;
        byte[] active = null;
        TrailJournal.Entry? previousTrail = null;
        using var trails = new TrailJournal.Decoder();
        for (int i = first; i <= last; i++)
        {
            long tick = reader.ReadInt64();
            int size = reader.ReadInt32();
            byte marker = reader.ReadByte();
            int expanded = reader.ReadInt32();
            if (marker is 6 or 7 or 8 or 9)
            {
                input.Position = trailIndex[i].BodyAt + trailIndex[i].BodySize;
                active = trails.Restore(reader, trailIndex, i, active, previousTrail);
                previousTrail = trailIndex[i];
            }
            if (marker is 4 or 6 or 8)
            {
                compression.ResetReader();
                codec.Reset();
            }
            int payloadLength = checked((int)(index[i].Offset + 12 + size - input.Position));
            byte[] body = reader.ReadBytes(payloadLength);
            var decodedFrame = codec.Decode(codec.Previous, compression.Decode(body, expanded));
            if (active != null) decodedFrame = decodedFrame.WithBlob("GroundTrailRows", active);
            if (marker is 8 or 9) decodedFrame = TrailVisibility.Toggle(decodedFrame, active, out _);
            byte[] decoded = decodedFrame.ToJson();
            if (tick != ticks[i] ||
                !System.Security.Cryptography.SHA256.HashData(decoded).AsSpan().SequenceEqual(hashes[i]))
                throw new InvalidDataException($"Stored frame does not match source at {tick}.");
        }
    }

    ReadAndCheck(0, index.Count - 1);
    // Seek non-monotonically, including a cropped prefix ending between checkpoints.
    int[] seekIndices = { index.Count - 1, index.Count / 2 + Math.Min(7, index.Count / 4), 0, index.Count / 3 };
    foreach (int wanted in seekIndices) ReadAndCheck(index[wanted].Key, wanted);
    return seekIndices.Select(i => ticks[i]).ToArray();
}

static byte[] WriteFrame(BinaryWriter writer, long tick, bool checkpoint, byte[] raw)
{
    using var buffer = new MemoryStream();
    using (var compression = new BrotliStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        compression.Write(raw);
    byte[] compressed = buffer.ToArray();
    writer.Write(tick);
    writer.Write(compressed.Length + 1);
    writer.Write(checkpoint ? (byte)2 : (byte)3);
    writer.Write(compressed);
    return compressed;
}

static byte[] Decompress(byte[] body)
{
    using var compression = new BrotliStream(new MemoryStream(body), CompressionMode.Decompress);
    using var output = new MemoryStream();
    compression.CopyTo(output);
    return output.ToArray();
}
