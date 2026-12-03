using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Buffers.Binary;

namespace Spacewars.Runtime
{
    internal static class TrailVisibility
    {
        private readonly struct Circle
        {
            private readonly double x, z, rangeSquared;

            internal Circle(double x, double z, double rangeSquared)
            {
                this.x = x;
                this.z = z;
                this.rangeSquared = rangeSquared;
            }

            internal bool Covers(double x, double z)
            {
                double dx = x - this.x, dz = z - this.z;
                return dx * dx + dz * dz <= rangeSquared;
            }
        }

        // The mask XORs the recorded bitset with the geometry predicted by recorded
        // vision sources and coordinates. Applying the same XOR restores the exact
        // bitset, including differences caused by millimetre rounding.
        internal static Node Toggle(Node frame, byte[] active, out long correctedBits)
        {
            var views = frame.Find("Visions")?.Children;
            var indices = frame.Find("VisionIndices")?.Children;
            var original = frame.Find("GroundTrailVisibility")?.Children;
            if (views == null || original == null || original.Length < 2 || original.Length > 8 ||
                indices?.Length != original.Length + 1)
                throw new InvalidDataException("Invalid replay visibility rows.");
            var output = new Node[original.Length];
            var predicted = new Dictionary<int, byte[]>();
            int rows = active.Length / TrailJournal.RowBytes;
            correctedBits = 0;
            for (int slot = 0; slot < original.Length; slot++)
            {
                var location = indices[slot + 1];
                if (location.Type != Node.Kind.Integer || location.Integer < 0 || location.Integer >= views.Length)
                    throw new InvalidDataException("Invalid replay visibility index.");
                int team = (int)location.Integer;
                if (!predicted.TryGetValue(team, out byte[] visible))
                {
                    var sources = views[team].Find("Sources")?.Children ?? throw new InvalidDataException("Missing replay vision sources.");
                    var circles = sources.Select(source =>
                    {
                        var position = source.Find("Position") ?? throw new InvalidDataException("Missing replay vision position.");
                        double radius = source.Find("Radius").NumberValue() + 0.0001;
                        return new Circle(position.Find("X").NumberValue(), position.Find("Z").NumberValue(), radius * radius);
                    }).ToArray();
                    visible = Predict(circles, active, rows);
                    predicted.Add(team, visible);
                }

                var mask = original[slot].Bytes;
                if (mask?.Length != visible.Length) throw new InvalidDataException("Unexpected ground trail mask size.");
                var difference = new byte[mask.Length];
                for (int i = 0; i < mask.Length; i++)
                {
                    byte value = (byte)(mask[i] ^ visible[i]);
                    difference[i] = value;
                    correctedBits += ReplayNumbers.PopCount(value);
                }
                output[slot] = new Node { Type = Node.Kind.Blob, Bytes = difference };
            }
            return frame.WithField("GroundTrailVisibility", new Node { Type = Node.Kind.Array, Children = output });
        }

        private static byte[] Predict(Circle[] circles, byte[] active, int rows)
        {
            var mask = new byte[(rows + 7) / 8];
            static int Millimetres(ReadOnlySpan<byte> axis) => axis[0] | (axis[1] << 8) | ((sbyte)axis[2] << 16);
            bool Visible(double x, double z)
            {
                foreach (var circle in circles)
                    if (circle.Covers(x, z)) return true;
                return false;
            }
            for (int row = 0; row < rows; row++)
            {
                var bytes = active.AsSpan(row * TrailJournal.RowBytes, TrailJournal.RowBytes);
                int x = Millimetres(bytes), z = Millimetres(bytes[5..]);
                double fromX = x / 1000d, fromZ = z / 1000d;
                double toX = (x + BinaryPrimitives.ReadInt16LittleEndian(bytes[3..])) / 1000d;
                double toZ = (z + BinaryPrimitives.ReadInt16LittleEndian(bytes[8..])) / 1000d;
                if (Visible(fromX, fromZ) && Visible(toX, toZ) && Visible((fromX + toX) * .5, (fromZ + toZ) * .5))
                    mask[row / 8] |= (byte)(1 << (row % 8));
            }
            return mask;
        }
    }
}
