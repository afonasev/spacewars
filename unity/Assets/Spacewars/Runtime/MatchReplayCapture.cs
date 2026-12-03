using System;
using System.Collections.Concurrent;
using System.IO;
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
        private readonly TaskCompletionSource<bool> completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private int closed, checkpointRequested;
        private long submitted = -1;
        private Exception failure;

        private readonly struct Sample
        {
            internal readonly PlayableRuntime.PresentationInput Input;
            internal readonly MatchResult Result;
            internal readonly bool Terminal;

            internal Sample(PlayableRuntime.PresentationInput input, MatchResult result, bool terminal)
            {
                Input = input;
                Result = result;
                Terminal = terminal;
            }
        }

        // Capture writes on its own thread so compression and filesystem I/O
        // never delay authority or replace a frame in the live presentation queue.
        internal MatchReplayCapture(Stream stream, Action<Stream, long, MatchResult> complete, Action<long> published = null, Action<MatchResult> checkpoint = null)
        {
            this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
            this.complete = complete ?? throw new ArgumentNullException(nameof(complete));
            this.published = published;
            this.checkpoint = checkpoint;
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
                (terminal || Volatile.Read(ref checkpointRequested) != 0 || submitted < 0 || tick / stride > submitted / stride);
        }

        internal bool NeedsCheckpoint(long tick) => checkpoint != null &&
            (Interlocked.Exchange(ref checkpointRequested, 0) != 0 || submitted < 0 || submitted / 900 < tick / 900);

        internal void RequestCheckpoint()
        {
            if (checkpoint != null) Interlocked.Exchange(ref checkpointRequested, 1);
        }

        internal void Submit(PlayableRuntime.PresentationInput input, MatchResult result, bool terminal)
        {
            if (Volatile.Read(ref closed) != 0) return;
            try
            {
                if (!samples.TryAdd(new Sample(input, result, terminal)))
                {
                    Fail(new IOException("Replay writer could not keep up with the match."));
                    return;
                }
                submitted = input.Overview.Tick;
                if (terminal) Close();
            }
            catch (InvalidOperationException) when (Volatile.Read(ref closed) != 0)
            {
            }
        }

        private void Write()
        {
            try
            {
                using (stream)
                {
                    PlayableSpectatorFrame pending = null;
                    MatchResult result = null;
                    bool finished = false;
                    using (var timeline = new MatchReplayTimeline.Writer(stream))
                    {
                        foreach (var sample in samples.GetConsumingEnumerable())
                        {
                            if (Failure != null) return;
                            var frame = new PlayableRuntime.PresentationFrames(sample.Input, null).Spectator;
                            if (pending != null && pending.Overview.Tick != frame.Overview.Tick)
                                Append(timeline, pending);
                            pending = frame;
                            if (sample.Terminal)
                            {
                                result = sample.Result;
                                finished = true;
                            }
                            else if (sample.Result != null) checkpoint?.Invoke(sample.Result);
                        }
                        if (finished && pending != null) Append(timeline, pending);
                    }

                    if (finished && pending != null && Failure == null)
                    {
                        stream.Position = 0;
                        complete(stream, pending.Overview.Tick, result);
                    }
                }
            }
            catch (Exception error)
            {
                Fail(error);
            }
            finally
            {
                completion.TrySetResult(Failure == null);
            }
        }

        private void Append(MatchReplayTimeline.Writer timeline, PlayableSpectatorFrame frame)
        {
            timeline.Append(frame);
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
