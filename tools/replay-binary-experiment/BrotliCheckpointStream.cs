using System.Buffers;
using System.IO.Compression;

sealed class BrotliCheckpointStream : IDisposable
{
    private static readonly int Quality = int.TryParse(Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_BROTLI_QUALITY"), out int quality) ? quality : 7;
    private BrotliEncoder encoder = new(Quality, 22);
    private BrotliDecoder decoder = new();

    internal byte[] Encode(byte[] bytes, bool checkpoint)
    {
        if (checkpoint)
        {
            encoder.Dispose();
            decoder.Dispose();
            encoder = new BrotliEncoder(Quality, 22);
            decoder = new BrotliDecoder();
        }
        byte[] buffer = new byte[BrotliEncoder.GetMaxCompressedLength(bytes.Length) + 32];
        var status = encoder.Compress(bytes, buffer, out int used, out int written, isFinalBlock: false);
        if (used != bytes.Length || status != OperationStatus.Done)
            throw new InvalidDataException($"Could not encode Brotli frame ({status}).");
        status = encoder.Flush(buffer.AsSpan(written), out int flushed);
        if (status != OperationStatus.Done) throw new InvalidDataException("Could not flush Brotli frame.");
        return buffer.AsSpan(0, written + flushed).ToArray();
    }

    internal void ResetReader()
    {
        decoder.Dispose();
        decoder = new BrotliDecoder();
    }

    internal byte[] Decode(byte[] chunk, int length)
    {
        var buffer = new byte[length + 1];
        var status = decoder.Decompress(chunk, buffer, out int consumed, out int written);
        if (consumed != chunk.Length || written != length || status is OperationStatus.InvalidData or OperationStatus.DestinationTooSmall)
            throw new InvalidDataException($"Unexpected Brotli stream chunk ({status}, {written}/{length}, {consumed}/{chunk.Length}).");
        return buffer.AsSpan(0, written).ToArray();
    }

    public void Dispose()
    {
        encoder.Dispose();
        decoder.Dispose();
    }
}
