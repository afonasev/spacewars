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
            internal readonly double X, Z, Radius;
            private readonly double rangeSquared;

            internal Circle(double x, double z, double radius)
            {
                X = x; Z = z; Radius = Math.Abs(radius);
                rangeSquared = radius * radius;
            }

            internal bool Covers(double x, double z)
            {
                double dx = x - X, dz = z - Z;
                return dx * dx + dz * dz <= rangeSquared;
            }
        }

        // A full trail history has many nearby points. Index only candidate
        // circles; the original double-precision predicate decides every bit.
        private sealed class CircleGrid
        {
            private const int Side = 16;
            private readonly List<int>[] cells = new List<int>[Side * Side];
            private readonly double left, bottom, scaleX, scaleZ;
            private readonly Circle[] circles;
            private int last = -1;

            internal CircleGrid(Circle[] circles)
            {
                this.circles = circles;
                left = circles.Min(c => c.X - c.Radius);
                bottom = circles.Min(c => c.Z - c.Radius);
                scaleX = Side / (circles.Max(c => c.X + c.Radius) - left);
                scaleZ = Side / (circles.Max(c => c.Z + c.Radius) - bottom);
                for (int i = 0; i < circles.Length; ++i) {
                    var c = circles[i];
                    int x0 = Cell(c.X - c.Radius, left, scaleX), x1 = Cell(c.X + c.Radius, left, scaleX);
                    int z0 = Cell(c.Z - c.Radius, bottom, scaleZ), z1 = Cell(c.Z + c.Radius, bottom, scaleZ);
                    // Include adjacent cells at a rounded AABB boundary.
                    for (int z = Math.Max(0,z0-1); z <= Math.Min(Side-1,z1+1); ++z)
                    for (int x = Math.Max(0,x0-1); x <= Math.Min(Side-1,x1+1); ++x)
                        (cells[z * Side + x] ??= new List<int>()).Add(i);
                }
            }

            private static int Cell(double v, double origin, double scale)
                => (int)Math.Min(Side - 1, Math.Max(0, (v - origin) * scale));

            internal bool Covers(double x, double z)
            {
                if (last >= 0 && circles[last].Covers(x,z)) return true;
                var candidates = cells[Cell(z,bottom,scaleZ) * Side + Cell(x,left,scaleX)];
                if (candidates != null) foreach (int i in candidates) {
                    if (!circles[i].Covers(x,z)) continue;
                    last = i;
                    return true;
                }
                return false;
            }

            internal static bool CanIndex(Circle[] circles)
            {
                if (circles.Length < 8) return false;
                foreach (var c in circles)
                    if (!(Math.Abs(c.X) <= 1e9 && Math.Abs(c.Z) <= 1e9 && c.Radius >= 1e-8 && c.Radius <= 1e9))
                        return false;
                // With large coordinates a tiny radius may not span any representable value.
                return circles.Max(c => c.X+c.Radius)>circles.Min(c => c.X-c.Radius)
                    && circles.Max(c => c.Z+c.Radius)>circles.Min(c => c.Z-c.Radius);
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
                        return new Circle(position.Find("X").NumberValue(), position.Find("Z").NumberValue(), radius);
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
            var grid = rows >= 256 && CircleGrid.CanIndex(circles) ? new CircleGrid(circles) : null;
            bool Visible(double x, double z)
            {
                if (grid != null) return grid.Covers(x,z);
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
