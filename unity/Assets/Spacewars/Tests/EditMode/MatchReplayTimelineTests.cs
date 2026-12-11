using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class MatchReplayTimelineTests
    {
        [Test]
        public void ReusedTrailRowsMatchIndependentPackingAfterExpiryAndReordering()
        {
            var samples = Enumerable.Range(0, 8).Select(i =>
                new PlayableGroundTrail(new NavPoint(i, i + 1), new NavPoint(i + .5, i + 1),
                    .5, i, 3 * i, PlayableEntityKind.Tank)).ToArray();
            var packer = new MatchReplayTimeline.MatchReplayFrame.TrailPacker();
            var histories = new[]
            {
                samples.Take(4).ToArray(), samples.Take(6).ToArray(), samples.Skip(2).ToArray(),
                samples.Reverse().ToArray(), System.Array.Empty<PlayableGroundTrail>(), samples
            };
            var packed = histories.Select(rows => packer.Pack(rows)).ToArray();
            for (int i = 0; i < histories.Length; i++)
                CollectionAssert.AreEqual(new MatchReplayTimeline.MatchReplayFrame.TrailPacker().Pack(histories[i]), packed[i]);
        }

        [Test]
        public void SavedTimelineForksWithoutDuplicateTicksOrLostTrails()
        {
            var map = new CrimsonGroveMap();
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map);
            var roster = new[]
            {
                new OfflineParticipant("owner-1", 1, 1, OfflineControl.Human),
                new OfflineParticipant("owner-2", 2, 2, OfflineControl.Ai)
            };
            var configuration = map.Configuration(profile, 31, roster);
            var authority = new PlayableDomain(profile, 1, configuration);
            try
            {
                var metrics = new PlayableRuntimeMetrics(0, 0, 0, 0, 0);
                PlayableSpectatorFrame Frame(int sequence, int suffix)
                {
                    var frame = authority.SpectatorSnapshot(sequence, RuntimeStatus.Running, false, metrics, null, configuration.Seed);
                    var trail = new PlayableGroundTrail(new NavPoint(suffix, 1), new NavPoint(suffix + 1, 1),
                        .5, 1, frame.Overview.Tick, PlayableEntityKind.Tank);
                    return new PlayableSpectatorFrame(frame.Overview.WithFrameTrails(new[] { trail }),
                        frame.Players.ToArray(), new long[] { 0, suffix });
                }
                var first = Frame(1, 1);
                authority.Step(.1);
                var seam = Frame(2, 2);
                authority.Step(.1);
                var left = Frame(3, 3);
                var right = Frame(3, 4);

                using var prefix = new MemoryStream();
                using (var writer = new MatchReplayTimeline.Writer(prefix))
                {
                    writer.Append(first);
                    writer.Append(seam);
                }
                byte[] saved = prefix.ToArray();

                foreach (var continuation in new[] { left, right })
                {
                    using var bytes = new MemoryStream();
                    bytes.Write(saved, 0, saved.Length);
                    using (var writer = new MatchReplayTimeline.Writer(bytes, continueExisting: true))
                    {
                        Assert.Throws<System.ArgumentException>(() => writer.Append(seam));
                        writer.Append(continuation);
                    }

                    CollectionAssert.AreEqual(saved, bytes.ToArray().Take(saved.Length));
                    bytes.Position = 0;
                    using var replay = new MatchReplayTimeline(bytes);
                    Assert.AreEqual(3, replay.Count);
                    Assert.AreEqual(seam.Overview.Tick, replay.TickAt(1));
                    var player = new MatchReplayPlayback(replay, profile, roster);
                    Assert.AreEqual(0, player.Start);
                    player.Seek(player.Duration);
                    Assert.AreEqual(continuation.LossCost(PlayableOwner.Enemy), player.Frame.LossCost(PlayableOwner.Enemy));
                    Assert.AreEqual(continuation.Overview.GroundTrails[0].From, player.Frame.Overview.GroundTrails[0].From);
                    player.Seek(0);
                    Assert.AreEqual(first.Overview.Tick, player.Frame.Overview.Tick);
                    player.Seek(PlayableRuntime.MatchSecondsAt(seam.Overview.Tick));
                    Assert.AreEqual(seam.Overview.GroundTrails[0].From, player.Frame.Overview.GroundTrails[0].From);
                }

                using var continuationOnly = new MemoryStream();
                using (var writer = new MatchReplayTimeline.Writer(continuationOnly)) writer.Append(seam);
                continuationOnly.Position = 0;
                using var partial = new MatchReplayTimeline(continuationOnly);
                var partialPlayback = new MatchReplayPlayback(partial, profile, roster);
                Assert.AreEqual(PlayableRuntime.MatchSecondsAt(seam.Overview.Tick), partialPlayback.Position);
                partialPlayback.Seek(0);
                Assert.AreEqual(partialPlayback.Start, partialPlayback.Position);
            }
            finally { authority.Navigation.DestroyNavigationAuthority(); }
        }

        [TestCase(2, false)]
        [TestCase(8, false)]
        [TestCase(8, true)]
        public void SeeksBothWaysAndPreservesPerspectiveAfterBalanceChanges(int playerCount, bool legacy)
        {
            var map = new CrimsonGroveMap();
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map);
            var roster = Enumerable.Range(0, playerCount)
                .Select(i => new OfflineParticipant("owner-" + i, i + 1, i % 2 + 1, OfflineControl.Ai))
                .ToArray();
            var configuration = map.Configuration(profile, 838049288, roster);
            var authority = new PlayableDomain(profile, 71, configuration);
            try
            {
                var metrics = new PlayableRuntimeMetrics(0, 0, 0, 0, 0);
                PlayableSpectatorFrame WithTrail(PlayableSpectatorFrame frame, PlayableGroundTrail prior = null)
                {
                    var trail = new PlayableGroundTrail(new NavPoint(-2.1234, 3.4567), new NavPoint(-1.9997, 3.8729),
                        .7123456, 32.13, frame.Overview.Tick, PlayableEntityKind.Tank);
                    var rows = prior == null ? new[] { trail } : new[] { prior, trail };
                    var players = frame.Players.ToArray();
                    players[1] = players[1].WithFrameTrails(rows);
                    var lossCosts = new long[players.Length];
                    if (prior != null) lossCosts[1] = 730;
                    return new PlayableSpectatorFrame(frame.Overview.WithFrameTrails(rows), players, lossCosts);
                }
                var first = WithTrail(authority.SpectatorSnapshot(1, RuntimeStatus.Running, false, metrics, null, configuration.Seed));
                authority.Step(.1);
                var second = WithTrail(authority.SpectatorSnapshot(2, RuntimeStatus.Running, false, metrics, null, configuration.Seed), first.Overview.GroundTrails[0]);

                using var bytes = new MemoryStream();
                using (var writer = new MatchReplayTimeline.Writer(bytes, legacy))
                {
                    writer.Append(first);
                    writer.Append(second);
                    Assert.Throws<System.ArgumentException>(() => writer.Append(first));
                }

                var observerPacket = LanPacket.Encode(LanMessage.SpectatorFrame,
                    MatchReplayTimeline.MatchReplayFrame.Project(second, compact: true));
                var observer = LanPacket.Decode<MatchReplayTimeline.MatchReplayFrame>(observerPacket);
                Assert.That(observer.Materialize(profile, roster).LossCost(PlayableOwner.Enemy), Is.EqualTo(730));
                observer = LanPacket.Decode<MatchReplayTimeline.MatchReplayFrame>(observerPacket);
                observer.LossCosts = null;
                Assert.That(observer.Materialize(profile, roster).LossCost(PlayableOwner.Enemy), Is.Null);

                var nextBalance = profile.CopyData();
                nextBalance.followDistance += .1;
                var viewerProfile = PlayableProfile.Create(nextBalance, map);

                bytes.Position = 0;
                using var timeline = new MatchReplayTimeline(bytes);
                Assert.That(timeline.Count, Is.EqualTo(2));
                if (!legacy)
                {
                    var projected = MatchReplayTimeline.MatchReplayFrame.Project(second, compact: true);
                    Assert.AreEqual(LanJson.Write(projected), System.Text.Encoding.UTF8.GetString(timeline.ReadSerialized(1)),
                        "The binary writer must restore the exact serialized projection.");
                }
                Assert.That(timeline.LastTick, Is.EqualTo(second.Overview.Tick));
                AssertFrame(second, timeline.ReadAt(second.Overview.Tick + 10, viewerProfile, roster));
                var restoredFirst = timeline.ReadAt(first.Overview.Tick, viewerProfile, roster);
                AssertFrame(first, restoredFirst);
                var restoredSecond = timeline.ReadAt(second.Overview.Tick, viewerProfile, roster);
                AssertFrame(second, restoredSecond);
                Assert.That(restoredSecond.Overview.Sites[0].Site, Is.SameAs(restoredFirst.Overview.Sites[0].Site));
                Assert.That(restoredSecond.Overview.Sites[0].ControlledSeconds, Is.EqualTo(second.Overview.Sites[0].ControlledSeconds));
                Assert.That(restoredSecond.Overview.GroundTrails[0], Is.SameAs(restoredFirst.Overview.GroundTrails[0]));
                Assert.That(restoredSecond.Players[1].GroundTrails[0], Is.SameAs(restoredFirst.Players[1].GroundTrails[0]));
                Assert.That(restoredSecond.Overview.GroundTrails[1], Is.Not.SameAs(restoredFirst.Overview.GroundTrails[0]));

                using (var prefix = new MemoryStream())
                {
                    Assert.That(timeline.CopyThrough(prefix, first.Overview.Tick), Is.EqualTo(first.Overview.Tick));
                    Assert.That(prefix.Length, Is.LessThan(bytes.Length));
                    prefix.Position = 0;
                    using var sliced = new MatchReplayTimeline(prefix);
                    Assert.That(sliced.Count, Is.EqualTo(1));
                    AssertFrame(first, sliced.ReadAt(second.Overview.Tick, viewerProfile, roster));
                }

                var playback = new MatchReplayPlayback(timeline, viewerProfile, roster);
                Assert.That(playback.Speed, Is.EqualTo(1));
                Assert.That(playback.Perspective, Is.Null);
                Assert.That(playback.Position, Is.Zero);
                playback.SetSpeed(2);
                playback.SetPaused(true);
                playback.SelectPerspective(PlayableOwner.Enemy);
                playback.Seek(playback.Duration);
                Assert.That(playback.View.Tick, Is.EqualTo(second.Overview.Tick));
                playback.Seek(0);
                playback.Advance(1);
                Assert.That(playback.View.Tick, Is.EqualTo(first.Overview.Tick));
                Assert.That(playback.View.Owner, Is.EqualTo(PlayableOwner.Enemy));
                Assert.That(playback.Speed, Is.EqualTo(2));
                Assert.That(playback.Paused, Is.True);
                playback.SetPaused(false);
                playback.Advance(playback.Duration / 2);
                Assert.That(playback.Position, Is.EqualTo(playback.Duration));
                Assert.That(playback.Paused, Is.True);

                bytes.SetLength(bytes.Length - 1);
                bytes.Position = 0;
                using var interrupted = new MatchReplayTimeline(bytes);
                Assert.That(interrupted.Count, Is.EqualTo(1));
                AssertFrame(first, interrupted.ReadAt(second.Overview.Tick, viewerProfile, roster));
            }
            finally
            {
                authority.DestroyOwnedNavigation();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CombatBetweenWorldFramesUsesRecordedTicksAndPerspective(bool hasCombatTrack)
        {
            var map = new CrimsonGroveMap();
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map);
            var roster = Enumerable.Range(0, 8).Select(i =>
                new OfflineParticipant("owner-" + i, i + 1, i % 2 + 1, OfflineControl.Ai)).ToArray();
            var config = map.Configuration(profile, 31, roster);
            var domain = new PlayableDomain(profile, 1, config);
            try
            {
                var first = domain.SpectatorSnapshot(1, RuntimeStatus.Running, false,
                    new PlayableRuntimeMetrics(0,0,0,0,0), null, config.Seed);
                var shot = new PlayableProjectileSnapshot(217, 2, 4, new NavPoint(3, 5));
                var shots = new[]{shot};
                var sound = new PlayableSoundEvent(31, 7, PlayableSoundKind.Shot, shot.Position, shot.Kind, unitId:2);
                var sounds = new[]{sound};
                var hidden = first.Players.ToArray();
                hidden[0] = hidden[0].WithReplayCombat(7, sounds, shots, hidden[0].Impacts);
                var combat = ReplayCombatSample.Capture(7, shots, System.Array.Empty<PlayableImpactSnapshot>(), sounds, hidden);
                PlayableSnapshot End(PlayableSnapshot v, bool visible) =>
                    v.WithReplayCombat(30, visible ? sounds : v.Sounds, v.Projectiles, v.Impacts);
                var end = new PlayableSpectatorFrame(End(first.Overview, true),
                    first.Players.Select((v,i) => End(v, i == 0)).ToArray());
                using var stream = new MemoryStream();
                using (var writer = new MatchReplayTimeline.Writer(stream))
                {
                    writer.Append(first);
                    writer.Append(end, hasCombatTrack ? new[]{combat} : null);
                }
                stream.Position = 0;
                using var timeline = new MatchReplayTimeline(stream);
                var playback = new MatchReplayPlayback(timeline, profile, roster);
                playback.Seek(PlayableRuntime.MatchSecondsAt(6));
                Assert.That(playback.PresentationView.Sounds.Any(e => e.Id == sound.Id), Is.False);
                playback.Advance(PlayableRuntime.MatchSecondsAt(1));
                var observed = playback.PresentationView;
                Assert.That(observed.Tick, Is.EqualTo(7));
                Assert.That(observed.Sounds.Single(e => e.Id == sound.Id).Tick, Is.EqualTo(7));
                Assert.That(observed.Projectiles.Any(p => p.Id == shot.Id), Is.EqualTo(hasCombatTrack));
                playback.SetPaused(true);
                playback.Advance(.4);
                Assert.That(playback.PresentationView, Is.SameAs(observed));
                playback.SelectPerspective(PlayableOwner.Enemy);
                Assert.That(playback.PresentationView.Sounds.Any(e => e.Id == sound.Id), Is.False);
                Assert.That(playback.PresentationView.Projectiles.Any(p => p.Id == shot.Id), Is.False);
                playback.SelectPerspective(PlayableOwner.Player);
                Assert.That(playback.PresentationView.Sounds.Single(e => e.Id == sound.Id).Tick, Is.EqualTo(7));
                playback.Seek(PlayableRuntime.MatchSecondsAt(8));
                Assert.That(playback.PresentationView.Projectiles.Any(p => p.Id == shot.Id), Is.False);
                playback.Seek(PlayableRuntime.MatchSecondsAt(6));
                Assert.That(playback.PresentationView.Sounds.Any(e => e.Id == sound.Id), Is.False);
            }
            finally { domain.DestroyOwnedNavigation(); }
        }

        private sealed class DelayedReplayStream : MemoryStream
        {
            internal readonly System.Threading.ManualResetEventSlim Reading = new System.Threading.ManualResetEventSlim();
            internal readonly System.Threading.ManualResetEventSlim Resume = new System.Threading.ManualResetEventSlim(true);
            private readonly int renderingThread = System.Threading.Thread.CurrentThread.ManagedThreadId;

            public override long Position
            {
                get => base.Position;
                set
                {
                    if (!Resume.IsSet)
                    {
                        if (System.Threading.Thread.CurrentThread.ManagedThreadId == renderingThread)
                            throw new System.InvalidOperationException("The render thread tried to read a replay frame.");
                        Reading.Set();
                        if (!Resume.Wait(5000)) throw new System.TimeoutException("Decoder stayed blocked.");
                    }
                    base.Position = value;
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { Reading.Dispose(); Resume.Dispose(); }
                base.Dispose(disposing);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SlowSequentialReadDoesNotBlockRenderingOrOverrideALaterSeek(bool legacy)
        {
            var configuration = OfflineParticipantAuthorityTests.Config(2);
            var authority = new PlayableDomain(configuration.Profile, 1, configuration);
            using var stream = new DelayedReplayStream();
            try
            {
                using (var writer = new MatchReplayTimeline.Writer(stream, legacy))
                    for (int i = 0; i < 5; i++)
                    {
                        var frame = authority.SpectatorSnapshot(i + 1, RuntimeStatus.Running, false,
                            new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, configuration.Seed);
                        writer.Append(frame);
                        authority.Step(.1);
                    }

                stream.Position = 0;
                using var timeline = new MatchReplayTimeline(stream);
                var playback = new MatchReplayPlayback(timeline, configuration.Profile, configuration.Roster.ToArray());
                stream.Resume.Reset();
                playback.Advance(.001);
                Assert.That(stream.Reading.Wait(5000), Is.True, "Decode should start before the next recorded timestamp.");
                double boundary = PlayableRuntime.MatchSecondsAt(timeline.TickAt(1));
                playback.Advance(boundary);
                Assert.That(playback.Position, Is.EqualTo(boundary));
                Assert.That(playback.Frame.Overview.Tick, Is.EqualTo(timeline.TickAt(0)));
                playback.SelectPerspective(PlayableOwner.Enemy);
                var seek = playback.PrepareSeekAsync(playback.Duration);
                Assert.That(seek.IsCompleted, Is.False);
                stream.Resume.Set();
                Assert.That(seek.Wait(5000), Is.True);
                playback.ApplySeek(seek.Result);
                Assert.That(playback.View.Tick, Is.EqualTo(timeline.LastTick));
                Assert.That(playback.View.Owner, Is.EqualTo(PlayableOwner.Enemy));
                Assert.That(playback.Paused, Is.True);

                playback.Seek(0);
                playback.SetPaused(false);
                playback.Advance(0);
                Assert.That(playback.PendingRead.Wait(5000), Is.True);
                playback.Advance(boundary);
                Assert.That(playback.View.Tick, Is.EqualTo(timeline.TickAt(1)));
                Assert.That(playback.Position, Is.EqualTo(boundary));

                Assert.That(playback.PendingRead.Wait(5000), Is.True);
                playback.SetSpeed(4);
                playback.Advance((playback.Duration - boundary) / playback.Speed);
                Assert.That(playback.View.Tick, Is.EqualTo(timeline.LastTick));
                Assert.That(playback.Paused, Is.True);
            }
            finally
            {
                stream.Resume.Set();
                authority.DestroyOwnedNavigation();
            }
        }

        [Test]
        public void LibraryKeepsRenamedMatchAndReplacesOnlyTheUnsavedLastRecording()
        {
            string path = Path.Combine(Path.GetTempPath(), "spacewars-replay-" + System.Guid.NewGuid().ToString("N"));
            var configuration = OfflineParticipantAuthorityTests.Config(2);
            var authority = new PlayableDomain(configuration.Profile, 1, configuration);
            try
            {
                var metrics = new PlayableRuntimeMetrics(0, 0, 0, 0, 0);
                var frame = authority.SpectatorSnapshot(1, RuntimeStatus.Running, false, metrics, null, configuration.Seed);
                authority.Step(.1);
                var later = authority.SpectatorSnapshot(2, RuntimeStatus.Running, false, metrics, null, configuration.Seed);
                using var bytes = new MemoryStream();
                using (var writer = new MatchReplayTimeline.Writer(bytes))
                {
                    writer.Append(frame);
                    writer.Append(later);
                }
                var library = new MatchReplayLibrary(path);
                MatchReplayLibrary.Recording Import(int day, bool keep = false)
                {
                    var match = new MatchReplayLibrary.Recording
                    {
                        Id = System.Guid.NewGuid(),
                        StartedAt = new System.DateTimeOffset(2026, 12, day, 0, 0, 0, System.TimeSpan.Zero),
                        MapName = "Карта",
                        MapId = "test-map",
                        MapRevision = "1",
                        LastTick = later.Overview.Tick,
                        Statistics = new LanMatchResult
                        {
                            WinnerTeam = 3,
                            Tick = later.Overview.Tick,
                            Facts = new[]
                            {
                                new LanResultFact { Tick = frame.Overview.Tick },
                                new LanResultFact { Tick = later.Overview.Tick }
                            }
                        },
                        Players = configuration.Roster.Select(player =>
                            new MatchReplayLibrary.Participant { Name = player.Id, Team = player.Team }).ToArray()
                    };
                    bytes.Position = 0;
                    library.Import(match, bytes, keep);
                    return match;
                }

                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, "library.json"), @"{""Format"":1,""Entries"":[]}");
                var first = Import(1);
                Assert.That(library.Read().Entries.Single().Title, Is.EqualTo("Карта — 1×1"));
                Assert.That(library.Rename(first.Id, "Реванш"), Is.True);
                var second = Import(2);
                var third = Import(3);
                var reopened = new MatchReplayLibrary(path);
                var current = reopened.Read();
                Assert.That(current.Last, Is.EqualTo(third.Id));
                Assert.That(current.Entries.Select(row => row.Match.Id), Is.EqualTo(new[] { third.Id, first.Id }));
                Assert.That(current.Entries[1].Title, Is.EqualTo("Реванш"));
                Assert.Throws<FileNotFoundException>(() => reopened.Open(second.Id));
                using (var stream = reopened.Open(first.Id))
                    Assert.That(new MatchReplayTimeline(stream).LastTick, Is.EqualTo(later.Overview.Tick));
                using (var stream = new MemoryStream())
                {
                    var partial = reopened.CopyMatch(first.Id, frame.Overview.Tick, stream);
                    Assert.That(partial.LeftEarly, Is.True);
                    Assert.That(partial.LastTick, Is.EqualTo(frame.Overview.Tick));
                    Assert.That(partial.Statistics.WinnerTeam, Is.Null);
                    Assert.That(partial.Statistics.Facts.Select(fact => fact.Tick), Is.EqualTo(new[] { frame.Overview.Tick }));
                    stream.Position = 0;
                    Assert.That(new MatchReplayTimeline(stream).LastTick, Is.EqualTo(frame.Overview.Tick));
                }
                Assert.That(reopened.Read().Entries[1].Match.Statistics.WinnerTeam, Is.EqualTo(3));
                var delayed = Import(1);
                var savedDelayed = Import(1, keep: true);
                Assert.That(reopened.Read().Entries.Select(row => row.Match.Id),
                    Is.EquivalentTo(new[] { third.Id, first.Id, savedDelayed.Id }));
                Assert.Throws<FileNotFoundException>(() => reopened.Open(delayed.Id));
                Assert.That(reopened.Delete(third.Id), Is.True);
                Assert.That(reopened.Read().Last, Is.Null);
            }
            finally
            {
                authority.DestroyOwnedNavigation();
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CaptureUsesThreadedAuthorityWithoutGrantingLiveSpectatorAccess(bool finishMatch)
        {
            var configuration = OfflineParticipantAuthorityTests.Config(2);
            using var runtime = new PlayableRuntime(configuration, 12, startPaused: true);
            using var ready = new System.Threading.ManualResetEventSlim();
            MatchResult result = null;
            PlayableSpectatorFrame saved = null;
            using var capture = new MatchReplayCapture(new MemoryStream(), (stream, lastTick, final) =>
            {
                result = final;
                using var timeline = new MatchReplayTimeline(stream);
                saved = timeline.ReadAt(lastTick, configuration.Profile, configuration.Roster.ToArray());
                ready.Set();
            });
            runtime.BindReplayCapture(capture);
            try
            {
                Assert.That(System.Threading.SpinWait.SpinUntil(() => runtime.IsPrepared || runtime.IsStopped, 10000), Is.True);
                Assert.That(runtime.IsStopped, Is.False, runtime.Latest?.Failure);
                Assert.Throws<System.ArgumentException>(() => runtime.SpectatorFrame(PlayableRuntime.LocalSpectatorId));
                if (finishMatch) runtime.RequestFinish();
                else runtime.RequestStop();
                Assert.That(ready.Wait(10000), Is.True,
                    capture.Failure?.ToString() ?? runtime.Latest?.Failure ?? "Replay writer did not finish.");
                Assert.That(result, Is.Not.Null);
                Assert.That(saved.Overview.Tick, Is.EqualTo(result.Tick));
                Assert.That(saved.Overview.Outcome, Is.EqualTo(finishMatch
                    ? PlayableMatchOutcome.ManuallyFinished : PlayableMatchOutcome.Playing));
                Assert.That(saved.Players.Select(player => player.OwnerId),
                    Is.EqualTo(configuration.Roster.Select(player => player.Id)));
            }
            finally
            {
                runtime.RequestStop();
                Assert.That(System.Threading.SpinWait.SpinUntil(() => runtime.IsStopped, 10000), Is.True);
            }
        }

        [Test, Explicit("Uses the preserved ten-minute eight-player replay"), Timeout(360000)]
        public void BinaryFormatPreservesEveryEightPlayerFrameAndMeasuresSeeks()
        {
            string root = System.Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_BENCHMARK_SOURCE");
            Assert.That(root, Is.Not.Null.And.Not.Empty);
            byte[] originalMetadata = File.ReadAllBytes(Path.Combine(root, "metadata.json.gz"));
            var meta = ReplayMetadata.Decode<MatchReplayLibrary.Recording>(originalMetadata);
            Assert.That(meta.Players.Length, Is.EqualTo(8));
            var map = PlayableProfile.Create(meta.Balance, new AiTestMap(), meta.ProfileLabel);
            var roster = meta.Players.Select((player, index) => new OfflineParticipant(player.Id, index + 1,
                player.Team, player.Control, player.Handicap)).ToArray();
            using var input = File.OpenRead(Path.Combine(root, "baseline.swr"));
            using var old = new MatchReplayTimeline(input);
            Assert.That(old.Count, Is.EqualTo(602));
            Assert.That(old.LastTick, Is.EqualTo(18001));
            Assert.That(old.ReadAt(9000, map, roster).Players.Count, Is.EqualTo(8));
            Assert.That(old.ReadAt(60, map, roster).Overview.Tick, Is.EqualTo(60));

            using var compact = new MemoryStream();
            using (var writer = new MatchReplayTimeline.Writer(compact))
                for (int i = 0; i < old.Count; i++)
                    writer.AppendSerialized(old.TickAt(i), old.ReadSerialized(i));

            var packedMeta = ReplayMetadata.EncodeLibrary(meta);
            Assert.That(LanJson.Write(ReplayMetadata.DecodeLibrary<MatchReplayLibrary.Recording>(packedMeta)),
                Is.EqualTo(LanJson.Write(meta)));
            long total = compact.Length + packedMeta.Length;
            TestContext.WriteLine($"profile={map.ProfileId}@{map.Revision}, seed=19092026, frames={old.Count}, ticks={old.LastTick}, " +
                $"timeline_bytes={compact.Length}, library_metadata_bytes={packedMeta.Length}, total_bytes={total}");
            Assert.That(total, Is.LessThan(3_000_000));

            compact.Position = 0;
            using var decoded = new MatchReplayTimeline(compact);
            Assert.That(decoded.Count, Is.EqualTo(old.Count));
            var sequenceClock = System.Diagnostics.Stopwatch.StartNew();
            double worstSequential = 0;
            for (int i = 0; i < old.Count; i++)
            {
                var wanted = old.ReadSerialized(i);
                sequenceClock.Restart();
                var actual = decoded.ReadSerialized(i);
                worstSequential = System.Math.Max(worstSequential, sequenceClock.Elapsed.TotalMilliseconds);
                Assert.That(decoded.TickAt(i), Is.EqualTo(old.TickAt(i)));
                if (!System.MemoryExtensions.SequenceEqual(System.MemoryExtensions.AsSpan(wanted), actual))
                    Assert.Fail($"Replay frame differs at index {i}, tick {old.TickAt(i)}.");
            }
            TestContext.WriteLine($"max_sequential_decode_ms={worstSequential:F2}");

            using (var sliced = new MemoryStream())
            {
                long cutoff = decoded.CopyThrough(sliced, 11563);
                sliced.Position = 0;
                using var prefix = new MatchReplayTimeline(sliced);
                Assert.That(prefix.LastTick, Is.EqualTo(cutoff));
                Assert.That(prefix.ReadAt(cutoff, map, roster).Players.Count, Is.EqualTo(8));
            }

            var playback = new MatchReplayPlayback(decoded, map, roster);
            foreach (int seconds in new[] { 535, 89, 359, 179, 449, 269, 599, 359 })
            {
                playback.SelectPerspective((PlayableOwner)(seconds % roster.Length));
                sequenceClock.Restart();
                playback.Seek(seconds);
                TestContext.WriteLine($"seek_seconds={seconds}, elapsed_ms={sequenceClock.Elapsed.TotalMilliseconds:F2}");
                Assert.That(playback.Frame.Players.Count, Is.EqualTo(8));
                Assert.That(playback.Frame.Overview.Tick, Is.InRange(seconds * 30 - 30, seconds * 30));
                Assert.That(playback.View.OwnerId, Is.EqualTo(roster[seconds % roster.Length].Id));
            }
        }

        [Test, Explicit("Long eight-player replay witness"), Timeout(480000)]
        public void RecordsTenMinuteEightPlayerMatchAndReopensThreePositions() => RecordLongMatch(speed: 4, wallBudget: 410);

        [Test, Explicit("Long eight-player replay at 2×"), Timeout(780000)]
        public void RecordsTenMinuteEightPlayerMatchAtDoubleSpeed() => RecordLongMatch(speed: 2, wallBudget: 700);

        private static void RecordLongMatch(double speed, double wallBudget)
        {
            string root = Path.Combine(Path.GetTempPath(), "spacewars-long-replay-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var store = Spacewars.Presentation.NativeBalanceStore.ForApplication(PlayableProfile.Default,
                    Path.Combine(root, "balance.json"));
                var setup = new NativeLobbyConfiguration { AiTestMap = true, Domination = false,
                    HasExplicitSeed = true, ExplicitSeed = 19092026 };
                setup.InitializeParticipants();
                Assert.That(setup.Participants.Count, Is.EqualTo(8));
                Assert.That(setup.Spectator, Is.True);
                var release = store.ReleasedProfile;
                var profile = PlayableProfile.Create(release.CopyData(), new AiTestMap(), release.DisplayName);
                using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 81, setup, startPaused: true,
                    aiProfile: store.ReleasedAiProfile);
                using var routes = new Spacewars.Presentation.UnityHostRouteService();
                using var complete = new System.Threading.ManualResetEventSlim();
                const long requestedTick = 18000;
                string manifest = null;
                long totalBytes = 0;
                using var recorder = new MatchReplayCapture(ReplayFiles.Spool(root), (data, ticks, result) =>
                {
                    using var timeline = new MatchReplayTimeline(data);
                    var roster = runtime.MatchConfiguration.Roster.ToArray();
                    var early = timeline.ReadAt(60, profile, roster);
                    var late = timeline.ReadAt(ticks, profile, roster);
                    var middle = timeline.ReadAt(ticks / 2, profile, roster);
                    if (ticks < requestedTick || late.Overview.Tick != ticks || result.Tick != ticks ||
                        early.Players.Count != 8 || late.Players.Count != 8 || middle.Players.Count != 8 ||
                        middle.Overview.Tick <= early.Overview.Tick || middle.Overview.Tick >= late.Overview.Tick)
                        throw new InvalidDataException("Long replay does not contain all eight perspectives at the requested times.");
                    manifest = $"profile={profile.ProfileId}@{profile.Revision}, seed=19092026, speed={speed:F0}, ticks={ticks}, " +
                        $"frames={timeline.Count}, bytes={data.Length}, early={early.Overview.Tick}, middle={middle.Overview.Tick}";
                    var metadata = new MatchReplayLibrary.Recording
                    {
                        Id = System.Guid.NewGuid(), StartedAt = System.DateTimeOffset.UtcNow, LastTick = ticks,
                        MapId = profile.AuthoredMap.Id, MapRevision = profile.AuthoredMap.Revision.ToString(),
                        MapName = "Полигон (8)", MatchMapIdentity = runtime.MatchConfiguration.MapIdentity,
                        ProfileLabel = profile.DisplayName, Balance = profile.CopyData(),
                        Statistics = LanMatchResult.Project(runtime.Generation, result),
                        Players = roster.Select((player, index) => new MatchReplayLibrary.Participant
                        {
                            Id = player.Id, Name = setup.ParticipantName(index), Team = player.Team, Control = player.Control,
                            Color = setup.Participants[index].Color, Handicap = player.HealthBonusPercent
                        }).ToArray()
                    };
                    byte[] encodedMetadata = ReplayMetadata.Encode(metadata);
                    string export = System.Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_BENCHMARK_EXPORT");
                    if (!string.IsNullOrEmpty(export))
                    {
                        Directory.CreateDirectory(export);
                        data.Position = 0;
                        using var replay = File.Create(Path.Combine(export, "baseline.swr"));
                        data.CopyTo(replay);
                        File.WriteAllBytes(Path.Combine(export, "metadata.json.gz"), encodedMetadata);
                    }
                    int metadataBytes = encodedMetadata.Length;
                    totalBytes = data.Length + metadataBytes;
                    manifest += $", metadata_bytes={metadataBytes}, total_bytes={totalBytes}";
                    complete.Set();
                });
                runtime.BindReplayCapture(recorder);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!runtime.IsPrepared && !runtime.IsStopped && clock.Elapsed.TotalSeconds < 35)
                {
                    routes.Service(runtime, profile.NavigationRequestsPerFrame);
                    System.Threading.Thread.Sleep(1);
                }
                Assert.That(runtime.IsPrepared, Is.True, runtime.Latest?.Failure);
                runtime.SetSpectatorSpeed(PlayableRuntime.LocalSpectatorId, speed);
                runtime.RequestPause(false);
                while (!runtime.IsStopped && runtime.Result == null && runtime.Latest.Tick < requestedTick &&
                    recorder.Failure == null && clock.Elapsed.TotalSeconds < wallBudget)
                {
                    routes.Service(runtime, profile.NavigationRequestsPerFrame);
                    System.Threading.Thread.Sleep(1);
                }
                TestContext.WriteLine($"profile={profile.ProfileId}@{profile.Revision}, ticks={runtime.Latest.Tick}, wall={clock.Elapsed.TotalSeconds:F2}");
                Assert.That(runtime.Latest.Tick, Is.GreaterThanOrEqualTo(requestedTick),
                    recorder.Failure?.ToString() ?? runtime.Latest.Failure ?? "Match ended or timed out before ten minutes.");
                runtime.RequestFinish();
                Assert.That(complete.Wait(25000), Is.True, recorder.Failure?.ToString() ?? "Replay writer did not finish.");
                TestContext.WriteLine(manifest);
                Assert.That(totalBytes, Is.LessThan(10_000_000), manifest);
                runtime.RequestStop();
                Assert.That(System.Threading.SpinWait.SpinUntil(() => runtime.IsStopped, 10000), Is.True);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }

        private static void AssertFrame(PlayableSpectatorFrame expected, PlayableSpectatorFrame actual)
        {
            Assert.That(actual.Overview.Tick, Is.EqualTo(expected.Overview.Tick));
            Assert.That(actual.Overview.Outcome, Is.EqualTo(expected.Overview.Outcome));
            Assert.That(actual.Players.Count, Is.EqualTo(expected.Players.Count));
            Assert.That(actual.Players.Select(player => actual.LossCost(player.Owner)),
                Is.EqualTo(expected.Players.Select(player => expected.LossCost(player.Owner))));
            AssertView(expected.Overview, actual.Overview);
            for (int i = 0; i < expected.Players.Count; i++)
                AssertView(expected.Players[i], actual.Players[i]);
        }

        private static void AssertView(PlayableSnapshot expected, PlayableSnapshot actual)
        {
            Assert.That(actual.OwnerId, Is.EqualTo(expected.OwnerId));
            Assert.That(actual.Seed, Is.EqualTo(expected.Seed));
            Assert.That(actual.Entities.Select(entity => (entity.Id, entity.Position, entity.Health)),
                Is.EqualTo(expected.Entities.Select(entity => (entity.Id, entity.Position, entity.Health))));
            Assert.That(actual.Buildings.Select(building => (building.Id, building.Health)),
                Is.EqualTo(expected.Buildings.Select(building => (building.Id, building.Health))));
            Assert.That(actual.PublicSites.Select(site => site.Id), Is.EqualTo(expected.PublicSites.Select(site => site.Id)));
            Assert.That(actual.Vision.Team, Is.EqualTo(expected.Vision.Team));
            Assert.That(actual.Vision.Coverage, Is.EqualTo(expected.Vision.Coverage));
            Assert.That(actual.Vision.DiscoveredCells, Is.EqualTo(expected.Vision.DiscoveredCells));
            Assert.That(actual.Sounds.Select(sound => sound.Id), Is.EqualTo(expected.Sounds.Select(sound => sound.Id)));
            Assert.That(actual.GroundTrails.Count, Is.EqualTo(expected.GroundTrails.Count));
            for (int i = 0; i < actual.GroundTrails.Count; i++)
            {
                var before = expected.GroundTrails[i];
                var after = actual.GroundTrails[i];
                Assert.That(after.Tick, Is.EqualTo(before.Tick));
                Assert.That(after.Kind, Is.EqualTo(before.Kind));
                Assert.That(after.From.X, Is.EqualTo(before.From.X).Within(.0005));
                Assert.That(after.From.Z, Is.EqualTo(before.From.Z).Within(.0005));
                Assert.That(after.To.X, Is.EqualTo(before.To.X).Within(.0005));
                Assert.That(after.To.Z, Is.EqualTo(before.To.Z).Within(.0005));
            }
        }
    }
}
