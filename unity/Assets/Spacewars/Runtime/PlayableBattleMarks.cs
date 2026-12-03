using System;
using System.Collections.Generic;
using System.IO;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        const int MarkSection = 0x4D524B31;
        readonly List<(BattleMark mark, byte witnesses, int group)> battleMarks = new List<(BattleMark, byte, int)>();
        readonly Dictionary<int, int> flameStrokes = new Dictionary<int, int>();
        readonly Dictionary<int,NavPoint> fallingMarkVelocity = new Dictionary<int,NavPoint>();
        int markGroups;
        readonly int[] witnessedMarks = new int[8];
        readonly MarkProjection[] markProjections = new MarkProjection[9];

        sealed class MarkProjection
        {
            internal int Count = -1;
            internal long Fog = -1;
            internal BattleMarkView View = BattleMarkView.Empty;
            internal readonly List<int> Visible = new List<int>();
            internal byte[] GroupModes = Array.Empty<byte>();
            internal readonly List<byte> Modes = new List<byte>();
        }

        int MarkGround(BattleMarkKind kind, NavPoint point, double size, double heading = 0,
            double? height = null, int? witnesses = null)
        {
            if (size <= 0) return -1;
            var terrain = profile.AuthoredMap;
            if (terrain != null && terrain.SupportAt(point) == null) return -1;
            double y = height ?? terrain?.SurfaceHeight(point) ?? 0;
            int mask = witnesses ?? 0;
            if (!witnesses.HasValue)
                foreach (var owner in Owners)
                    if (Vision(owner).IsVisible(point)) mask |= 1 << (int)owner;
            var mark = new BattleMark(kind, checked((int)Tick), battleMarks.Count, (float)point.X,
                (float)point.Z, (float)y, (float)heading, (float)size);
            AppendMark(mark, (byte)mask, mark.Seed);
            return mark.Seed;
        }

        void AppendMark(BattleMark mark, byte witnesses, int group)
        {
            battleMarks.Add((mark, witnesses, group));
            if (group != mark.Seed) return;
            ++markGroups;
            for (int i = 0; i < witnessedMarks.Length; ++i)
                if ((witnesses & (1 << i)) != 0) ++witnessedMarks[i];
        }

        void MarkFlame(int unit, int side, bool beginning, NavPoint center, double length, double heading, double height)
        {
            int key = checked(unit * 2 + (side > 0 ? 1 : 0));
            if (beginning || !flameStrokes.TryGetValue(key, out int previous))
            {
                int start = MarkGround(BattleMarkKind.Flame, center, length, heading, height);
                if (start >= 0) flameStrokes[key] = start;
                return;
            }
            var last = battleMarks[previous];
            if (Distance(last.mark.Point, center) < length * .18 && Math.Abs(Angle(last.mark.Heading-heading)) < .16 &&
                Math.Abs(last.mark.Size-length) < .20) return;
            if (profile.AuthoredMap != null && profile.AuthoredMap.SupportAt(center) == null) return;
            var mark = new BattleMark(BattleMarkKind.Flame,(int)Tick,battleMarks.Count,(float)center.X,(float)center.Z,
                (float)height,(float)heading,(float)length);
            AppendMark(mark,last.witnesses,last.group);
            flameStrokes[key] = mark.Seed;
        }

        BattleMarkView MarksFor(PlayableOwner? owner, TeamVisionSnapshot vision)
        {
            if (battleMarks.Count == 0) return BattleMarkView.Empty;
            int slot = owner.HasValue ? (int)owner.Value : 8;
            var cache = markProjections[slot] ??= new MarkProjection();
            long fog = vision?.Revision ?? -1;
            if (cache.Count == battleMarks.Count && cache.Fog == fog) return cache.View;
            var indices = cache.Visible; var modes = cache.Modes;
            bool changed = false;
            int visible = 0, seen = slot == 8 ? markGroups : witnessedMarks[slot];
            int other = markGroups, source = 0;
            if (cache.GroupModes.Length < battleMarks.Count)
                Array.Resize(ref cache.GroupModes, Math.Max(battleMarks.Count, cache.GroupModes.Length*2));
            // Both queues run oldest first. Rank counts newer events even when under fog.
            for (int i = 0; i < battleMarks.Count; ++i)
            {
                var row = battleMarks[i];
                bool witnessed = slot == 8 || (row.witnesses & (1 << slot)) != 0;
                if (row.group == i)
                {
                    int rank = witnessed ? seen-- : other--;
                    cache.GroupModes[i] = (byte)(rank <= 100 ? 1 : rank <= 1000 ? 2 : 3);
                }
                if (vision != null && !vision.IsVisible(row.mark.Point, ref source)) continue;
                byte mode = cache.GroupModes[row.group];
                if (visible == indices.Count) { indices.Add(i); modes.Add(mode); changed = true; }
                else if (indices[visible] != i || modes[visible] != mode)
                { indices[visible] = i; modes[visible] = mode; changed = true; }
                ++visible;
            }
            if (indices.Count > visible)
            {
                indices.RemoveRange(visible, indices.Count - visible);
                modes.RemoveRange(visible, modes.Count - visible); changed = true;
            }
            if (changed)
            {
                var rows = new BattleMark[visible];
                for (int i = 0; i < visible; ++i) rows[i] = battleMarks[indices[i]].mark;
                cache.View = new BattleMarkView(rows, modes.ToArray());
            }
            cache.Count = battleMarks.Count; cache.Fog = fog;
            return cache.View;
        }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        // Explicit proving-ground load for long-match rendering and projection measurements.
        void SeedBattleMarkBenchmark()
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable("SPACEWARS_QA_BATTLE_MARK_HISTORY"),out int count)
                || count <= 0 || count > 10000 || battleMarks.Count != 0) return;
            var random = new Random(7);
            for (int i=0; i<count; ++i)
            {
                double x=(random.NextDouble()-.5)*68, z=(random.NextDouble()-.5)*52;
                var kind=(BattleMarkKind)(i%11);
                double size=kind==BattleMarkKind.Nuclear ? 4.5 : kind==BattleMarkKind.Helicopter ? 2 : .45+random.NextDouble();
                MarkGround(kind,new NavPoint(x,z),size,random.NextDouble()*Math.PI*2);
            }
        }
#endif

        void WriteBattleMarks(BinaryWriter writer)
        {
            if (battleMarks.Count == 0 && fallingMarkVelocity.Count == 0) return;
            writer.Write(MarkSection); writer.Write(battleMarks.Count);
            foreach (var row in battleMarks) { row.mark.Write(writer); writer.Write(row.witnesses); writer.Write(row.group); }
            writer.Write(flameStrokes.Count);
            foreach (var arm in flameStrokes) { writer.Write(arm.Key); writer.Write(arm.Value); }
            writer.Write(fallingMarkVelocity.Count);
            foreach (var item in fallingMarkVelocity)
            { writer.Write(item.Key); writer.Write(item.Value.X); writer.Write(item.Value.Z); }
        }

        void ReadBattleMarks(BinaryReader reader)
        {
            if (reader.ReadInt32() != MarkSection) { reader.BaseStream.Position -= sizeof(int); return; }
            int count = reader.ReadInt32();
            if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / 34)
                throw new InvalidDataException("Invalid mark journal.");
            for (int i = 0; i < count; ++i)
            {
                var mark = BattleMark.Read(reader);
                byte witnesses = reader.ReadByte(); int group = reader.ReadInt32();
                if (mark.Seed != i || group < 0 || group > i || (group < i && battleMarks[group].group != group))
                    throw new InvalidDataException("Invalid battlefield mark group.");
                AppendMark(mark,witnesses,group);
            }
            int arms = reader.ReadInt32();
            if (arms < 0 || arms > count) throw new InvalidDataException("Invalid flame stroke count.");
            for (int i = 0; i < arms; ++i)
            {
                int arm = reader.ReadInt32(), last = reader.ReadInt32();
                if (arm < 0 || last < 0 || last >= count || battleMarks[last].mark.Kind != BattleMarkKind.Flame)
                    throw new InvalidDataException("Invalid flame stroke cursor.");
                flameStrokes.Add(arm,last);
            }
            int falling = reader.ReadInt32();
            if (falling < 0 || falling > (reader.BaseStream.Length-reader.BaseStream.Position)/20)
                throw new InvalidDataException("Invalid falling debris count.");
            for (int i=0;i<falling;i++)
                fallingMarkVelocity.Add(reader.ReadInt32(),new NavPoint(WorldWire.Number(reader),WorldWire.Number(reader)));
        }
    }
}
