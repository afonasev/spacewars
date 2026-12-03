using System;
using System.Buffers.Binary;
using System.IO;

namespace Spacewars.Runtime
{
    // Each delta refers to the previous uncompressed frame. Literal bytes and
    // references are interleaved, so a partially recorded timeline is still usable.
    internal static class MatchReplayDelta
    {
        private const int Block = 16;

        internal sealed class Encoder
        {
            private readonly int[] anchors = new int[1 << 19];

            internal void Write(Stream output, byte[] previous, byte[] current)
            {
                Array.Clear(anchors, 0, anchors.Length);
                for (int offset = 0; offset <= previous.Length - Block; offset += Block)
                    anchors[Hash(previous, offset)] = offset + 1;

                int copied = 0, literal = 0, cursor = 0;
                while (cursor <= current.Length - Block)
                {
                    int match = copied + cursor - literal;
                    if (!SameBlock(previous, match, current, cursor))
                    {
                        match = anchors[Hash(current, cursor)] - 1;
                        if (!SameBlock(previous, match, current, cursor))
                        {
                            cursor++;
                            continue;
                        }
                    }

                    // Include bytes immediately before the anchor when a change
                    // shifts the next unchanged region off a block boundary.
                    while (cursor > literal && match > 0 && current[cursor - 1] == previous[match - 1])
                    {
                        cursor--;
                        match--;
                    }
                    WriteLiteral(output, current, literal, cursor);
                    int length = Block;
                    int limit = Math.Min(previous.Length - match, current.Length - cursor);
                    while (length <= limit - sizeof(ulong) && ReadWord(previous, match + length) == ReadWord(current, cursor + length))
                        length += sizeof(ulong);
                    while (length < limit && previous[match + length] == current[cursor + length])
                        length++;
                    WriteInteger(output, length << 1);
                    int distance = match - copied;
                    WriteInteger(output, (distance << 1) ^ (distance >> 31));
                    copied = match + length;
                    cursor += length;
                    literal = cursor;
                }
                WriteLiteral(output, current, literal, current.Length);
            }

            private int Hash(byte[] bytes, int offset)
            {
                ulong value = (ReadWord(bytes, offset) ^ ReadWord(bytes, offset + sizeof(ulong)) * 0x9E3779B97F4A7C15UL)
                    * 0xC2B2AE3D27D4EB4FUL;
                return (int)(value >> 45);
            }

            private static bool SameBlock(byte[] left, int a, byte[] right, int b) =>
                a >= 0 && a <= left.Length - Block && ReadWord(left, a) == ReadWord(right, b) &&
                ReadWord(left, a + sizeof(ulong)) == ReadWord(right, b + sizeof(ulong));

            private static ulong ReadWord(byte[] bytes, int offset) =>
                BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(offset, sizeof(ulong)));

            private static void WriteLiteral(Stream output, byte[] bytes, int start, int end)
            {
                int length = end - start;
                if (length == 0) return;
                WriteInteger(output, (length << 1) | 1);
                output.Write(bytes, start, length);
            }
        }

        internal static byte[] Read(byte[] previous, byte[] delta, int limit)
        {
            using var output = new MemoryStream(previous.Length);
            int position = 0, copied = 0;
            while (position < delta.Length)
            {
                int command = ReadInteger(delta, ref position);
                int length = command >> 1;
                if (length <= 0 || output.Length + length > limit)
                    throw new InvalidDataException("Invalid replay delta length.");
                if ((command & 1) != 0)
                {
                    if (length > delta.Length - position)
                        throw new InvalidDataException("Truncated replay delta.");
                    output.Write(delta, position, length);
                    position += length;
                }
                else
                {
                    int distance = ReadInteger(delta, ref position);
                    long match = (long)copied + ((distance >> 1) ^ -(distance & 1));
                    if (match < 0 || match > previous.Length - length)
                        throw new InvalidDataException("Invalid replay delta reference.");
                    output.Write(previous, (int)match, length);
                    copied = (int)match + length;
                }
            }
            return output.ToArray();
        }

        internal static void WriteInteger(Stream output, int value)
        {
            while (value >= 128)
            {
                output.WriteByte((byte)(value | 128));
                value >>= 7;
            }
            output.WriteByte((byte)value);
        }

        internal static int ReadInteger(byte[] bytes, ref int position)
        {
            int value = 0;
            for (int shift = 0; shift <= 28 && position < bytes.Length; shift += 7)
            {
                int next = bytes[position++];
                if (shift == 28 && next >= 8) break;
                value |= (next & 127) << shift;
                if (next < 128) return value;
            }
            throw new InvalidDataException("Invalid replay integer.");
        }
    }
}
