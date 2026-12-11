using System;
using System.Collections.Concurrent;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed class MatchReplayCapture : IDisposable
    {
        private const int PendingFrameLimit = 64;
        internal static int Stride(int players) => players >= 6 ? 30 : 2;
        private readonly Stream stream;
        private readonly Action<Stream, long, MatchResult> complete;
        private readonly Action<long> published;
        private readonly Action<MatchResult> checkpoint;
        private readonly BlockingCollection<Sample> samples = new BlockingCollection<Sample>(PendingFrameLimit);
        private readonly Thread worker;
        private readonly bool hasPrefix;
        private PrefixCopy requestedPrefix;
        private readonly TaskCompletionSource<bool> completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private int closed, checkpointRequested;
        private readonly List<ReplayCombatSample> combat = new List<ReplayCombatSample>();
        private long combatTick = -1;
        private long submitted = -1;
        private Exception failure;

        private sealed class PrefixCopy
        {
            internal readonly Stream Destination;
            internal readonly TaskCompletionSource<bool> Complete = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal PrefixCopy(Stream destination) => Destination = destination;
        }

        private readonly struct Sample
        {
            internal readonly PlayableRuntime.PresentationInput Input;
            internal readonly MatchResult Result;
            internal readonly bool Terminal;
            internal readonly ReplayCombatSample[] Combat;
            internal readonly PrefixCopy Prefix;

            internal Sample(PlayableRuntime.PresentationInput input, MatchResult result, bool terminal, ReplayCombatSample[] combat, PrefixCopy prefix)
            {
                Combat = combat;
                Prefix = prefix;
                Input = input;
                Result = result;
                Terminal = terminal;
            }
        }

        // Capture writes on its own thread so compression and filesystem I/O
        // never delay authority or replace a frame in the live presentation queue.
        internal MatchReplayCapture(Stream stream, Action<Stream, long, MatchResult> complete, Action<long> published = null, Action<MatchResult> checkpoint = null, bool hasPrefix = false)
        {
            this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
            this.complete = complete ?? throw new ArgumentNullException(nameof(complete));
            this.published = published;
            this.checkpoint = checkpoint;
            this.hasPrefix = hasPrefix;
            worker = new Thread(Write) { Name = "Spacewars.ReplayCapture", IsBackground = true };
            worker.Start();
        }

        internal Exception Failure => Volatile.Read(ref failure);
        internal Task Completion => completion.Task;

        // Submit and WantsFrame have the same single authority producer.
        internal bool WantsFrame(long tick, bool terminal, int playerCount)
        {
            // For a large roster use one sample per match second. Motion is
            // interpolated and the authority keeps one second of sound events.
            int stride = Stride(playerCount);
            return Volatile.Read(ref closed) == 0 &&
                (terminal || Volatile.Read(ref requestedPrefix) != null || Volatile.Read(ref checkpointRequested) != 0 || submitted < 0 || tick / stride > submitted / stride);
        }

        internal bool NeedsCheckpoint(long tick) => checkpoint != null &&
            (Interlocked.Exchange(ref checkpointRequested, 0) != 0 || submitted < 0 || submitted / 900 < tick / 900);

        internal void RequestCheckpoint()
        {
            if (checkpoint != null) Interlocked.Exchange(ref checkpointRequested, 1);
        }

        internal Task RequestPrefix(Stream destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            var request = new PrefixCopy(destination);
            if (Volatile.Read(ref closed) != 0 ||
                Interlocked.CompareExchange(ref requestedPrefix, request, null) != null)
                throw new InvalidOperationException("The replay is unavailable or a copy is already pending.");
            if (Volatile.Read(ref closed) != 0 &&
                ReferenceEquals(Interlocked.CompareExchange(ref requestedPrefix, null, request), request))
                request.Complete.TrySetException(new IOException("Replay closed before the save boundary."));
            return request.Complete.Task;
        }

        // A full world frame closes the preceding interval. Empty ticks carry no rows.
        internal void RecordCombat(PlayableDomain domain, PlayableSnapshot[] players)
        {
            if (Stride(players.Length) <= 2 || submitted < 0 || domain.Tick <= submitted ||
                domain.Tick == combatTick || Volatile.Read(ref closed) != 0) return;
            combatTick = domain.Tick;
            if (domain.HasReplayCombat)
                combat.Add(ReplayCombatSample.Capture(domain.Tick, domain.ReplayOverviewProjectiles(),
                    domain.ReplayOverviewImpacts(), domain.ReplayNewSounds(), players));
        }

        internal void Submit(PlayableRuntime.PresentationInput input, MatchResult result, bool terminal)
        {
            if (Volatile.Read(ref closed) != 0) return;
            var prefix = Interlocked.Exchange(ref requestedPrefix, null);
            try
            {
                if (!samples.TryAdd(new Sample(input, result, terminal,
                    Stride(input.Players.Length) > 2 ? combat.ToArray() : null, prefix)))
                {
                    var error = new IOException("Replay writer could not keep up with the match.");
                    prefix?.Complete.TrySetException(error);
                    Fail(error);
                    return;
                }
                combat.Clear();
                submitted = input.Overview.Tick;
                if (terminal) Close();
            }
            catch (InvalidOperationException) when (Volatile.Read(ref closed) != 0)
            {
                prefix?.Complete.TrySetException(new IOException("Replay closed before the save boundary."));
            }
        }

        private void Write()
        {
            PrefixCopy copying = null;
            try
            {
                using (stream)
                {
                    PlayableSpectatorFrame pending = null;
                    ReplayCombatSample[] interval = null;
                    MatchResult result = null;
                    long finalTick;
                    using (var timeline = new MatchReplayTimeline.Writer(stream, continueExisting: hasPrefix))
                    {
                        foreach (var sample in samples.GetConsumingEnumerable())
                        {
                            copying = sample.Prefix;
                            if (Failure != null) return;
                            var frame = new PlayableRuntime.PresentationFrames(sample.Input, null).Spectator;
                            if (pending != null && pending.Overview.Tick != frame.Overview.Tick)
                            {
                                Append(timeline, pending, interval);
                                pending = null;
                            }
                            if (frame.Overview.Tick > timeline.LastTick)
                            {
                                if (pending == null) interval = sample.Combat;
                                pending = frame;
                            }
                            if (copying != null)
                            {
                                // Include the exact paused frame even between normal sample ticks.
                                if (pending != null) Append(timeline, pending, interval);
                                pending = null;
                                CopyPrefix(copying);
                                copying = null;
                            }
                            if (sample.Terminal) result = sample.Result;
                            else if (sample.Result != null) checkpoint?.Invoke(sample.Result);
                        }
                        if (pending != null && Failure == null) Append(timeline, pending, interval);
                        finalTick = timeline.LastTick;
                    }

                    if (finalTick >= 0 && Failure == null)
                    {
                        stream.Position = 0;
                        complete(stream, finalTick, result);
                    }
                }
            }
            catch (Exception error)
            {
                Fail(error);
            }
            finally
            {
                var error = Failure ?? new IOException("Replay closed before the save boundary.");
                copying?.Complete.TrySetException(error);
                Interlocked.Exchange(ref requestedPrefix, null)?.Complete.TrySetException(error);
                while (samples.TryTake(out var abandoned)) abandoned.Prefix?.Complete.TrySetException(error);
                completion.TrySetResult(Failure == null);
            }
        }

        private void CopyPrefix(PrefixCopy prefix)
        {
            long end = stream.Position;
            try
            {
                stream.Flush();
                stream.Position = 0;
                stream.CopyTo(prefix.Destination);
                prefix.Destination.Position = 0;
                prefix.Complete.TrySetResult(true);
            }
            catch (Exception error)
            {
                prefix.Complete.TrySetException(error);
            }
            finally { stream.Position = end; }
        }

        private void Append(MatchReplayTimeline.Writer timeline, PlayableSpectatorFrame frame, ReplayCombatSample[] interval)
        {
            timeline.Append(frame, interval);
            if (published != null)
            {
                stream.Flush();
                published(stream.Position);
            }
        }

        private void Fail(Exception error)
        {
            Interlocked.CompareExchange(ref failure, error, null);
            Close();
        }

        internal void Close()
        {
            if (Interlocked.Exchange(ref closed, 1) == 0) samples.CompleteAdding();
        }

        public void Dispose()
        {
            Close();
            worker.Join();
            samples.Dispose();
        }
    }

    public sealed partial class PlayableRuntime
    {
        private MatchReplayCapture replayCapture;

        internal void RequestReplayCheckpoint()
        {
            Volatile.Read(ref replayCapture)?.RequestCheckpoint();
            PresentationChanged();
            Signal();
        }

        internal Task RequestReplayPrefix(Stream destination)
        {
            var capture = Volatile.Read(ref replayCapture) ??
                throw new InvalidOperationException("This match has no replay recording.");
            var request = capture.RequestPrefix(destination);
            PresentationChanged();
            Signal();
            return request;
        }

        internal void BindReplayCapture(MatchReplayCapture capture)
        {
            if (capture == null) throw new ArgumentNullException(nameof(capture));
            if (offlineConfiguration == null) throw new InvalidOperationException("Replay capture requires a configured match.");
            lock (gate)
            {
                if (IsStopRequested || IsStopped || replayCapture != null)
                    throw new InvalidOperationException("Replay capture cannot be attached to this match.");
                Volatile.Write(ref replayCapture, capture);
            }
            PresentationChanged();
            Signal();
        }
    }
}
