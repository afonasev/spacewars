using System;
using System.Collections.Generic;
using System.IO;

namespace Spacewars.Simulation
{
    public enum BattleMarkKind : byte
    {
        Shell, Splash, Mine, Nuclear, Vehicle, Helicopter, Drone, Building, Flame, Rocket, Kinetic, HelicopterDrop
    }

    // One surface impact. Size is its half length along Heading.
    public readonly struct BattleMark
    {
        public readonly BattleMarkKind Kind;
        public readonly int Tick, Seed;
        public readonly float X, Z, Height, Heading, Size;
        public NavPoint Point => new NavPoint(X, Z);

        public BattleMark(BattleMarkKind kind, int tick, int seed, float x, float z, float height, float heading, float size)
        {
            Kind = kind; Tick = tick; Seed = seed;
            X = x; Z = z; Height = height; Heading = heading; Size = size;
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write((byte)Kind); writer.Write(Tick); writer.Write(Seed);
            writer.Write(X); writer.Write(Z); writer.Write(Height); writer.Write(Heading); writer.Write(Size);
        }

        public static BattleMark Read(BinaryReader reader)
        {
            var mark = new BattleMark((BattleMarkKind)reader.ReadByte(), reader.ReadInt32(), reader.ReadInt32(),
                reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            if (mark.Kind > BattleMarkKind.HelicopterDrop || mark.Tick < 0 || !(mark.Size > 0) ||
                double.IsNaN((double)mark.X + mark.Z + mark.Height + mark.Heading + mark.Size) ||
                double.IsInfinity((double)mark.X + mark.Z + mark.Height + mark.Heading + mark.Size))
                throw new InvalidDataException("Invalid battlefield mark.");
            return mark;
        }
    }

    // Rows are chronological and already filtered to the recipient's current vision.
    public sealed class BattleMarkView
    {
        public static readonly BattleMarkView Empty = new BattleMarkView(Array.Empty<BattleMark>(), Array.Empty<byte>());
        readonly BattleMark[] marks;
        readonly byte[] minimumMode;
        byte[] wire;

        internal BattleMarkView(BattleMark[] marks, byte[] minimumMode)
        {
            this.marks = marks; this.minimumMode = minimumMode;
        }

        public int Count => marks.Length;
        public BattleMark this[int index] => marks[index];
        public bool Included(int index, int mode) => mode >= minimumMode[index];

        byte[] replayMask;
        int maskLength = -1;
        internal byte[] ReplayVisibility(int total)
        {
            if (maskLength == total) return replayMask;
            byte[] mask=new byte[(total+3)/4];
            for (int i=0;i<Count;i++)
            {
                int index=marks[i].Seed;
                if ((uint)index >= (uint)total) throw new InvalidDataException("Replay mark outside overview.");
                mask[index/4] |= (byte)(minimumMode[i] << ((index%4)*2));
            }
            maskLength=total;
            return replayMask=mask;
        }

        internal BattleMarkView VisibleRows(byte[] mask)
        {
            if (mask==null || mask.Length!=(Count+3)/4) throw new InvalidDataException("Invalid replay mark mask.");
            var rows=new List<BattleMark>(); var modes=new List<byte>();
            for (int i=0;i<Count;i++)
            {
                byte mode=(byte)((mask[i/4]>>((i%4)*2))&3);
                if (mode==0) continue;
                rows.Add(marks[i]); modes.Add(mode);
            }
            return rows.Count==0 ? Empty : new BattleMarkView(rows.ToArray(),modes.ToArray());
        }

        internal byte[] Pack()
        {
            if (Count == 0) return null;
            if (wire != null) return wire;
            using var bytes = new MemoryStream(30 * Count);
            using var writer = new BinaryWriter(bytes);
            for (int i = 0; i < Count; ++i) { marks[i].Write(writer); writer.Write(minimumMode[i]); }
            return wire = bytes.ToArray();
        }

        internal static BattleMarkView Unpack(byte[] wire)
        {
            if (wire == null || wire.Length == 0) return Empty;
            if (wire.Length % 30 != 0) throw new InvalidDataException("Truncated battlefield marks.");
            using var reader = new BinaryReader(new MemoryStream(wire, false));
            var marks = new BattleMark[wire.Length / 30];
            var modes = new byte[marks.Length];
            for (int i = 0; i < marks.Length; ++i)
            {
                marks[i] = BattleMark.Read(reader); modes[i] = reader.ReadByte();
                if (modes[i] < 1 || modes[i] > 3) throw new InvalidDataException("Invalid mark visibility tier.");
            }
            return new BattleMarkView(marks, modes) { wire = wire };
        }
    }
}
