using System;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    // One clock per viewport. Only the displayed pose uses this timeline.
    internal sealed class LanMotionPlayback
    {
        private const double Rate = 30;
        private LanOwnerFrame packet;
        private double lastRender, arrival, jitterTicks, displayTick;
        private long barrier;
        private bool frozen;
        internal double DisplayTick => displayTick;

        internal void Advance(LanOwnerFrame next, double now, bool freeze)
        {
            if (next == null) { packet = null; return; }
            if (packet == null || next.Generation != packet.Generation || next.OwnerId != packet.OwnerId ||
                next.Tick < packet.Tick || freeze || frozen)
            {
                packet = next;
                displayTick = barrier = next.Tick;
                lastRender = arrival = now;
                jitterTicks = 0;
                frozen = freeze;
                return;
            }

            if (next.Tick > packet.Tick)
            {
                double variation = Math.Abs((now - arrival) * Rate - (next.Tick - packet.Tick));
                jitterTicks = Math.Min(3, Math.Max(variation, jitterTicks * .94));
                arrival = now;
            }
            packet = next;
            double elapsed = Math.Max(0, now - lastRender);
            lastRender = now;
            double depth = 2 * LanRoomHost.FrameInterval * Rate + jitterTicks;
            double targetTick = next.Tick - depth + (now - arrival) * Rate;
            double speed = Math.Clamp(1 + (targetTick - displayTick) * .08, .8, 1.2);
            displayTick = Math.Clamp(displayTick + elapsed * Rate * speed,
                Math.Max(barrier, next.Tick - LanMotionHistory.HistoryTicks), next.Tick);
        }

        internal PlayableDisplayPose Sample(PlayableEntitySnapshot entity)
        {
            var latest = new PlayableDisplayPose(entity.Position, entity.HullHeading, entity.TurretHeading,
                entity.Altitude, entity.Pitch, entity.Roll, entity.Location?.SurfaceId);
            if (frozen || packet?.Motion == null || !packet.Motion.TryGetValue(entity.Id, out var samples) || samples == null)
                return latest;
            int stride = LanMotionHistory.Stride(entity.Kind);
            int count = samples.Length / stride;
            if (count == 0 || count > LanMotionHistory.HistoryTicks || samples.Length % stride != 0) return latest;
            double behind = Math.Clamp(packet.Tick - displayTick, 0, count);
            int newer = (int)behind;
            var to = Read(samples, stride, newer, latest);
            if (behind == newer) return to;
            return PlayableUnitMotion.Blend(Read(samples, stride, newer + 1, latest), to, 1 - (behind - newer));
        }

        private static PlayableDisplayPose Read(float[] samples, int stride, int age, PlayableDisplayPose latest)
        {
            if (age == 0) return latest;
            int i = (age - 1) * stride;
            return new PlayableDisplayPose(new NavPoint(samples[i], samples[i + 1]), samples[i + 2], samples[i + 3],
                stride == 7 ? samples[i + 4] : latest.Altitude, stride == 7 ? samples[i + 5] : latest.Pitch,
                stride == 7 ? samples[i + 6] : latest.Roll, latest.SurfaceId);
        }
    }
}
