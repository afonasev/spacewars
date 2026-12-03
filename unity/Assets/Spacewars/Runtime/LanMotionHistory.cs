using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    // Per-seat history taken at publication, before slow readers can coalesce frames.
    internal sealed class LanMotionHistory
    {
        internal const int HistoryTicks = 8;
        private sealed class Frame
        {
            internal long Tick;
            internal Dictionary<int, PlayableEntitySnapshot> Entities;
        }

        private readonly Frame[] frames = new Frame[HistoryTicks * 2];
        private bool paused;

        internal void Record(PlayableSnapshot view)
        {
            if (view.Paused != paused)
            {
                for (int i = 0; i < frames.Length; i++) Volatile.Write(ref frames[i], null);
                paused = view.Paused;
            }
            if (paused) return;
            var frame = new Frame { Tick = view.Tick, Entities = view.Entities.ToDictionary(e => e.Id) };
            Volatile.Write(ref frames[view.Tick % frames.Length], frame);
        }

        // Newest past pose first. An absent unit means its current pose is sufficient.
        internal Dictionary<int, float[]> Project(PlayableSnapshot view)
        {
            var result = new Dictionary<int, float[]>();
            if (view.Paused) return result;
            var history = new List<Frame>(HistoryTicks);
            for (long tick = view.Tick - 1; tick >= 0 && history.Count < HistoryTicks; tick--)
            {
                var frame = Volatile.Read(ref frames[tick % frames.Length]);
                if (frame == null || frame.Tick != tick) break;
                history.Add(frame);
            }
            foreach (var unit in view.Entities)
            {
                if (Stopped(unit)) continue;
                int stride = Stride(unit.Kind);
                var previous = unit;
                float[] values = null;
                int count = 0;
                foreach (var frame in history)
                {
                    if (!frame.Entities.TryGetValue(unit.Id, out var prior) || prior.Owner != unit.Owner ||
                        prior.Kind != unit.Kind || prior.Location?.SurfaceId != unit.Location?.SurfaceId || Stopped(prior)) break;
                    if (values == null && (!prior.Position.Equals(previous.Position) || prior.HullHeading != previous.HullHeading ||
                        prior.TurretHeading != previous.TurretHeading || prior.Altitude != previous.Altitude ||
                        prior.Pitch != previous.Pitch || prior.Roll != previous.Roll))
                    {
                        values = new float[history.Count * stride];
                        for (int i = 0; i < count; i++) Pack(values, i * stride, stride, unit);
                    }
                    if (values != null) Pack(values, count * stride, stride, prior);
                    previous = prior;
                    count++;
                }
                if (values != null)
                {
                    Array.Resize(ref values, count * stride);
                    result.Add(unit.Id, values);
                }
            }
            return result;
        }

        private static bool Stopped(PlayableEntitySnapshot e) =>
            e.StasisRemaining > 0 || e.Held && e.Kind != PlayableEntityKind.Hawk;

        internal static int Stride(PlayableEntityKind kind) => PlayableUnitRules.Aircraft(kind) ? 7 : 4;

        private static void Pack(float[] values, int offset, int stride, PlayableEntitySnapshot e)
        {
            values[offset] = (float)e.Position.X;
            values[offset + 1] = (float)e.Position.Z;
            values[offset + 2] = (float)e.HullHeading;
            values[offset + 3] = (float)e.TurretHeading;
            if (stride == 4) return;
            values[offset + 4] = (float)e.Altitude;
            values[offset + 5] = (float)e.Pitch;
            values[offset + 6] = (float)e.Roll;
        }
    }
}
