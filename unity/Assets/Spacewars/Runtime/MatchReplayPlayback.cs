using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class MatchReplayPlayback
    {
        private readonly MatchReplayTimeline timeline;
        private readonly PlayableProfile profile;
        private readonly OfflineParticipant[] roster;
        private readonly double secondsPerTick = PlayableRuntime.MatchSecondsAt(1);
        private int displayedFrame = -1;
        // Small rosters can record 15 snapshots per second. Keep two decoded successors
        // in flight beyond the interpolation pair, independent of render cadence.
        private const int ReadAheadCount = 2;
        private readonly Queue<Task<PlayableSpectatorFrame>> readAhead = new Queue<Task<PlayableSpectatorFrame>>(ReadAheadCount);
        private Task lastRead;
        internal Task PendingRead => lastRead;
        private PlayableSpectatorFrame following;
        private readonly Dictionary<int, PlayableEntitySnapshot> followingEntities = new Dictionary<int, PlayableEntitySnapshot>();

        internal double Duration { get; }
        internal double Position { get; private set; }
        internal bool Paused { get; private set; }
        internal double Speed { get; private set; } = 1;
        internal PlayableOwner? Perspective { get; private set; }
        internal PlayableSpectatorFrame Frame { get; private set; }
        internal PlayableSnapshot FollowingView { get; private set; }
        internal PlayableSnapshot View => Frame.Perspective(Perspective);

        internal MatchReplayPlayback(MatchReplayTimeline timeline, PlayableProfile profile, OfflineParticipant[] roster,
            long? cutoff = null)
        {
            this.timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));
            this.profile = profile ?? throw new ArgumentNullException(nameof(profile));
            this.roster = (OfflineParticipant[])(roster ?? throw new ArgumentNullException(nameof(roster))).Clone();
            Duration = PlayableRuntime.MatchSecondsAt(Math.Max(timeline.LastTick, cutoff ?? 0));
            ApplySeek(ReadSeek(timeline.FindFrame(0), 0));
        }

        internal void SelectPerspective(PlayableOwner? owner)
        {
            if (owner.HasValue && ((int)owner < 0 || (int)owner >= roster.Length))
                throw new ArgumentOutOfRangeException(nameof(owner));
            if (Perspective == owner) return;
            Perspective = owner;
            IndexFollowing();
        }

        private void IndexFollowing()
        {
            followingEntities.Clear();
            FollowingView = following?.Perspective(Perspective);
            if (FollowingView == null) return;
            foreach (var actor in FollowingView.Entities) followingEntities[actor.Id] = actor;
        }

        internal bool TryFollowing(PlayableEntitySnapshot actor, out PlayableEntitySnapshot next, out double fraction)
        {
            fraction = 0;
            if (following == null || !followingEntities.TryGetValue(actor.Id, out next) ||
                actor.Owner != next.Owner || actor.Kind != next.Kind || actor.Location?.SurfaceId != next.Location?.SurfaceId)
            {
                next = null;
                return false;
            }
            double secondsFromFrame = Position - PlayableRuntime.MatchSecondsAt(Frame.Overview.Tick);
            double interval = PlayableRuntime.MatchSecondsAt(following.Overview.Tick - Frame.Overview.Tick);
            fraction = Math.Max(0, Math.Min(1, secondsFromFrame / interval));
            return true;
        }

        internal void SetPaused(bool paused) => Paused = paused || Position >= Duration;

        internal void SetSpeed(double speed)
        {
            bool supportsTriple = profile.AuthoredMap is ThreeCrossingsMap || profile.AuthoredMap is AntennaCityMap;
            if (speed != .5 && speed != 1 && speed != 2 && speed != 4 && !(speed == 3 && supportsTriple))
                throw new ArgumentOutOfRangeException(nameof(speed));
            Speed = speed;
        }

        internal void Advance(double unscaledSeconds)
        {
            if (double.IsNaN(unscaledSeconds) || double.IsInfinity(unscaledSeconds) || unscaledSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(unscaledSeconds));
            if (Paused) return;
            double target = Math.Min(Duration, Position + unscaledSeconds * Speed);
            FillReadAhead();
            int previousIndex = displayedFrame;
            while (following != null && target >= PlayableRuntime.MatchSecondsAt(following.Overview.Tick))
            {
                if (readAhead.Count != 0 && !readAhead.Peek().IsCompleted)
                {
                    // Render up to the last available pose without waiting for I/O.
                    target = PlayableRuntime.MatchSecondsAt(following.Overview.Tick);
                    break;
                }
                Frame = following;
                following = readAhead.Count == 0 ? null : readAhead.Dequeue().GetAwaiter().GetResult();
                displayedFrame++;
                FillReadAhead();
            }
            if (previousIndex != displayedFrame) IndexFollowing();
            Position = target;
            if (Position == Duration) Paused = true;
        }

        private void FillReadAhead()
        {
            while (readAhead.Count < ReadAheadCount)
            {
                int index = displayedFrame + 2 + readAhead.Count;
                if (index >= timeline.Count) break;
                var read = ReadAfterAsync(lastRead, index);
                readAhead.Enqueue(read);
                lastRead = read;
            }
        }

        private Task<PlayableSpectatorFrame> ReadAfterAsync(Task previous, int index) =>
            Task.Run(async () =>
            {
                if (previous != null) await previous.ConfigureAwait(false);
                return timeline.ReadFrame(index, profile, roster);
            });

        internal void Seek(double seconds) => ApplySeek(PrepareSeekAsync(seconds).GetAwaiter().GetResult());

        internal readonly struct PreparedSeek
        {
            internal readonly int Index;
            internal readonly double Position;
            internal readonly PlayableSpectatorFrame Frame, Following;

            internal PreparedSeek(int index, double position, PlayableSpectatorFrame frame, PlayableSpectatorFrame following)
            {
                Index = index;
                Position = position;
                Frame = frame;
                Following = following;
            }
        }

        internal Task<PreparedSeek> PrepareSeekAsync(double seconds)
        {
            if (double.IsNaN(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            double next = Math.Max(0, Math.Min(seconds, Duration));
            long tick = next == Duration ? timeline.LastTick : (long)Math.Floor(next / secondsPerTick);
            int index = timeline.FindFrame(tick);
            if (index == displayedFrame)
                return Task.FromResult(new PreparedSeek(index, next, Frame, following));

            // Random reads and sequential prefetch share one stateful delta decoder.
            // Transfer its outstanding read to the seek before giving it the stream.
            var pending = lastRead;
            readAhead.Clear();
            lastRead = null;
            var cached = index == displayedFrame + 1 ? following : null;
            return Task.Run(async () =>
            {
                if (pending != null) await pending.ConfigureAwait(false);
                return ReadSeek(index, next, cached);
            });
        }

        private PreparedSeek ReadSeek(int index, double seconds, PlayableSpectatorFrame cached = null)
        {
            var frame = cached ?? timeline.ReadFrame(index, profile, roster);
            var successor = index + 1 < timeline.Count ? timeline.ReadFrame(index + 1, profile, roster) : null;
            return new PreparedSeek(index, seconds, frame, successor);
        }

        internal void ApplySeek(PreparedSeek seek)
        {
            if (seek.Index != displayedFrame)
            {
                displayedFrame = seek.Index;
                Frame = seek.Frame;
                following = seek.Following;
                IndexFollowing();
            }
            Position = seek.Position;
            if (Position == Duration) Paused = true;
        }
    }
}
