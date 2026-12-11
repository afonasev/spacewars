using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class LanRoomTests
    {
        [Test]
        public void ThermalRiftRoomPreviewUsesMatchBanks()
        {
            var setup = new NativeLobbyConfiguration { ThermalRift = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveAt(1);
            using var host = new LanRoomHost("yards", "Thermal Rift", ThermalRiftMap.DisplayName, 4, setup, "thermal-rift");
            var yards = host.Room.RiftRearYards;
            var match = host.Setup;
            Assert.IsTrue(match.HasExplicitSeed);
            Assert.AreEqual(match.ExplicitSeed, host.Setup.ExplicitSeed);
            Assert.That(yards, Is.EqualTo(ThermalRearYards.West).Or.EqualTo(ThermalRearYards.East));
            Assert.AreEqual(ThermalRiftMap.RearYardsForTeams(match.Participants.Select(p => p.Team), match.ExplicitSeed), yards);
        }

        [Test]
        public void SpectatorCapacityIsIndependentOfStartsAndRoleChangesPreserveMembers()
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.Clear();
            var roster = new LanSeatRoster(setup, "host");
            for (int i = 0; i < 12; i++)
                Assert.IsNull(roster.Join("device" + i, "Pilot" + i, 4));
            Assert.AreEqual(4, roster.Ordered.Length);
            Assert.AreEqual(12, roster.Members.Count());
            Assert.NotNull(roster.Join("extra", "Extra", 4));
            var first = roster.Ordered.First();
            Assert.NotNull(roster.ChangeRole(first.Id, first.Device, false, 0, 4));
            var observer = roster.Spectator("device4");
            Assert.NotNull(roster.ChangeRole(observer.Id, observer.Device, false, 2, 4));
            Assert.True(roster.Remove(first.Id, first.Device, false));
            Assert.IsNull(roster.ChangeRole(observer.Id, observer.Device, false, 2, 4));
            Assert.IsNull(roster.ChangeRole(observer.Id, "host", true, 0, 4));
            Assert.AreEqual(-1, observer.Player.Color);
            Assert.AreEqual(3, roster.Ordered.Length);
            Assert.NotNull(roster.Add(observer.Device, 1, "Second", 4));
        }

        [Test]
        public void FourPlayingHumansAndEightViewersJoinOneProtectedRoom()
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            using var host = new LanRoomHost("12", "Room for twelve", "Moss", 4, setup, password: "pass");
            var listing = LanJson.Read<LanAnnouncement>(LanPacket.Text(host.ListingForEvidence));
            var endpoint = new IPEndPoint(IPAddress.Loopback, listing.Port);
            var clock = Stopwatch.StartNew();
            var clients = new System.Collections.Generic.List<LanRoomGuest>();
            try
            {
                void Pump() { host.Pump(clock.Elapsed.TotalSeconds); foreach (var client in clients) client.Pump(); }
                LanRoomGuest Connect()
                {
                    var client = new LanRoomGuest(endpoint, listing.RoomId, listing.Version,
                        "Guest " + (clients.Count + 1), password: "pass");
                    clients.Add(client);
                    return client;
                }

                for (int i = 0; i < 2; i++)
                {
                    var player = Connect();
                    Wait(() => { Pump(); return player.Room != null; });
                    Assert.That(player.Room.Seat, Is.GreaterThanOrEqualTo(0));
                }

                var contenders = new[] { Connect(), Connect() };
                Wait(() => { Pump(); return contenders.All(client => client.Room != null); });
                Assert.AreEqual(1, contenders.Count(client => client.Room.Seat >= 0),
                    "Only one guest can occupy the final playing seat.");
                Assert.AreEqual(1, contenders.Count(client => client.Room.Seat == -1));

                for (int i = 0; i < 6; i++)
                {
                    var viewer = Connect();
                    Wait(() => { Pump(); return viewer.Room != null; });
                    Assert.AreEqual(-1, viewer.Room.Seat);
                }

                contenders = new[] { Connect(), Connect() };
                Wait(() => { Pump(); return contenders.All(client => client.Room != null || client.Failure != null); });
                Assert.AreEqual(1, contenders.Count(client => client.Room?.Seat == -1),
                    "Only one guest can occupy the final spectator seat.");
                Assert.AreEqual(1, contenders.Count(client => client.Room == null && client.Failure != null));
                Assert.AreEqual(12, host.Room.Roster.Length);
                Assert.AreEqual(4, host.Setup.Participants.Count);
            }
            finally { foreach (var client in clients) client.Dispose(); }
        }

        [Test]
        public void SpectatorReceivesLiveViewsAndCanPauseLeaveAndReconnectWithoutStoppingPlayers()
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap());
            using var host = new LanRoomHost("observer", "Observer room", "Moss", setup.Participants.Count, setup);
            var listing = LanJson.Read<LanAnnouncement>(LanPacket.Text(host.ListingForEvidence));
            using var guest = new LanRoomGuest(new IPEndPoint(IPAddress.Loopback, listing.Port), listing.RoomId, listing.Version, "Observer");
            var clock = Stopwatch.StartNew();
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); guest.Pump(); }
            Wait(() => { Pump(); return guest.Room != null; });
            Assert.AreEqual(-1, guest.Room.Seat);
            using var match = PlayableRuntime.CreateLobbyMatch(profile, 31, host.Setup, startPaused: true);
            using var routes = new Spacewars.Presentation.UnityHostRouteService();
            host.Begin(match, profile);
            host.MarkHostPrepared();
            void Advance() { Pump(); routes.Service(match, profile.NavigationRequestsPerFrame); }
            Wait(() => { Advance(); return guest.Frame?.Tick > 0; });
            Assert.True(host.Started);
            Assert.AreEqual(setup.Participants.Count, guest.ObserverFrame.Players.Length);
            var frame = guest.ObserverFrame.Materialize(profile, match.MatchConfiguration.Roster.ToArray());
            Assert.AreEqual(frame.Overview.Tick, frame.Players[0].Tick);
            Assert.That(frame.Players.Select(player => frame.LossCost(player.Owner)), Is.All.EqualTo(0));
            guest.Ready();
            Assert.True(guest.Pause(null, true));
            Wait(() => { Advance(); return guest.PauseState?.Author == "Observer"; });
            Assert.IsNull(guest.PauseState.AuthorColor);
            guest.DropLinkForTests();
            Wait(() => { Advance(); return guest.LostAt.HasValue; });
            Assert.False(host.MissingGuest);
            Assert.True(guest.Reconnect());
            Wait(() => { Advance(); return !guest.LostAt.HasValue; });
            Assert.True(guest.Pause(null, false));
            Wait(() => { Advance(); return guest.Frame.Paused == false; });
            guest.LeaveSpectator();
            Wait(() => { Advance(); return host.DrainChat().Any(line => line.Text == "покинул матч"); });
            Assert.False(host.MissingGuest);
            Assert.False(guest.CanReconnect);
        }

        [Test]
        public void PasswordProtectsNewJoinsWithoutOccupyingASeatOnRejection()
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            using var host = new LanRoomHost("test", "Password room", "Moss", 4, setup, password: "my-room-secret");
            using var discovery = new LanRoomDiscovery(false);
            var clock = Stopwatch.StartNew();
            LanAnnouncement listing = null;
            IPEndPoint endpoint = null;
            discovery.Search();
            Wait(() => {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((data, source) => {
                    var text = LanPacket.Text(data);
                    var room = LanJson.Read<LanAnnouncement>(text);
                    if (room.Name != "Password room") return;
                    Assert.False(text.Contains("my-room-secret"));
                    listing = room;
                    endpoint = new IPEndPoint(source.Address, room.Port);
                });
                return listing != null;
            });
            Assert.True(listing.RequiresPassword);
            using var wrong = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Guest", password: "other");
            Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); wrong.Pump(); return wrong.Failure != null; });
            Assert.AreEqual(LanRoomPassword.Incorrect, wrong.Failure);
            Assert.AreEqual(1, host.Room.Roster.Length);
            using var right = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Guest", password: "my-room-secret");
            Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); right.Pump(); return right.Room != null; });
            Assert.AreEqual(2, host.Room.Roster.Length);
        }

        [Test]
        public void LanGuestCanRetrieveReplayAfterLeavingAndRestartingHost() => GuestReplay(useInternet: false);

        [Test, Explicit("Uses the isolated TLS room service")]
        public void InternetGuestCanRetrieveReplayAfterLeavingAndClosingHost() => GuestReplay(useInternet: true);

        [Test, Explicit("Uses the isolated TLS room service")]
        public void LanHostArchivesCompletedReplayOnServiceWithoutAnInternetRoom() =>
            GuestReplay(useInternet: false, archiveLan: true);

        private void GuestReplay(bool useInternet, bool archiveLan = false)
        {
            string root = Path.Combine(Path.GetTempPath(), "spacewars-network-replay-" + Guid.NewGuid().ToString("N"));
            InternetRoomService internet = null;
            if (useInternet || archiveLan)
            {
                string address = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_TEST_SERVICE");
                string pin = Environment.GetEnvironmentVariable("SPACEWARS_REPLAY_TEST_PIN");
                Assert.That(address, Is.Not.Null.And.Not.Empty, "Run this fixture with the isolated TLS room service.");
                internet = new InternetRoomService(new Uri(address), pin);
            }

            try
            {
                using var archive = useInternet ? null : new LanReplayTransfer(root, 0);
                var setup = new NativeLobbyConfiguration();
                setup.InitializeParticipants();
                setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
                var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap());
                string name = "Replay " + Guid.NewGuid().ToString("N");
                using var host = new LanRoomHost("replay", name, "Moss", 4, setup, service: useInternet ? internet : null);
                using var discovery = useInternet ? null : new LanRoomDiscovery(false);
                var time = Stopwatch.StartNew();
                LanAnnouncement listing = null;
                if (useInternet)
                {
                    Wait(() => { host.Pump(time.Elapsed.TotalSeconds); return host.Published; });
                    listing = internet.List(CancellationToken.None).GetAwaiter().GetResult().Single(room => room.Name == name);
                }
                else
                {
                    discovery.Search();
                    Wait(() =>
                    {
                        host.Pump(time.Elapsed.TotalSeconds);
                        discovery.Collect((data, _) =>
                        {
                            var row = LanJson.Read<LanAnnouncement>(LanPacket.Text(data));
                            if (row.Name == name) listing = row;
                        });
                        return listing != null;
                    });
                }

                using var guest = new LanRoomGuest(new IPEndPoint(IPAddress.Loopback, listing.Port), listing.RoomId,
                    listing.Version, "Guest", useInternet ? internet : null);
                void Pump() { host.Pump(time.Elapsed.TotalSeconds); guest.Pump(); }
                Wait(() => { Pump(); return guest.Room?.Roster.Length == 2; });
                using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 31, host.Setup, startPaused: true);
                using var route = new Spacewars.Presentation.UnityHostRouteService();
                using var sealedArchive = new ManualResetEventSlim();
                var session = host.PrepareReplay(Guid.NewGuid(), archive, archiveLan ? internet : null);
                var metadata = new MatchReplayLibrary.Recording
                {
                    Id = session.Id, MapId = profile.AuthoredMap.Id, MapName = "Moss", StartedAt = DateTimeOffset.UtcNow,
                    LiveStatistics = true,
                    Players = runtime.MatchConfiguration.Roster.Select(row => new MatchReplayLibrary.Participant
                        { Name = row.Id, Team = row.Team, Id = row.Id }).ToArray()
                };
                var outbox = session.Internet != null ? ReplayUploadOutbox.Create(Path.Combine(root, "outbox"), session, metadata) : null;
                var spool = outbox?.OpenWrite() ?? ReplayFiles.Spool(root);
                var uploader = useInternet ? outbox.OpenUpload(internet) : null;
                var recordingLive = archive?.Begin(spool, metadata, session);
                Action<long> publish = uploader != null ? uploader.Publish : recordingLive.Publish;
                using var recorder = new MatchReplayCapture(spool, (recording, finalTick, result) =>
                {
                    metadata.LastTick = finalTick;
                    metadata.Statistics = LanMatchResult.Project(31, result);
                    outbox?.Complete(metadata, session.Cutoffs());
                    archive?.Publish(metadata, recording, session.Tokens, session.Cutoffs());
                    sealedArchive.Set();
                }, publish, result =>
                {
                    metadata.Statistics = LanMatchResult.Project(31, result);
                    uploader?.Checkpoint(metadata);
                });
                runtime.BindReplayCapture(recorder);
                host.Begin(runtime, profile);
                host.MarkHostPrepared();

                void Advance() { Pump(); route.Service(runtime, profile.NavigationRequestsPerFrame); }
                Wait(() => { Advance(); return guest.Frame != null; });
                guest.Ready();
                Wait(() => { Advance(); return guest.Frame.Tick >= 16; });
                var ticket = new ReplayTicket
                {
                    Id = guest.Start.ReplayId, Token = guest.Start.ReplayToken, Internet = useInternet,
                    Address = guest.ReplayAddress, Pin = guest.Start.ReplayPin, Port = guest.Start.ReplayPort,
                    LastTick = guest.Frame.Tick
                };
                var tickets = new ReplayTicketStore(Path.Combine(root, "tickets"));
                tickets.Save(ticket);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                System.Threading.Tasks.Task<MatchReplayLibrary.Recording> Download(ReplayTicket selected, Stream output) =>
                    useInternet ? InternetReplayTransfer.Download(internet, selected, output, deadline.Token) :
                        LanReplayTransfer.Download(selected, output, deadline.Token);
                using var live = new MemoryStream();
                Assert.That(Download(ticket, live).GetAwaiter().GetResult(), Is.Null);
                Assert.That(live.Length, Is.Zero);

                // Keep the host running past the last frame the guest received.
                Wait(() => { Advance(); return runtime.Latest.Tick >= ticket.LastTick + 12; });
                guest.Dispose();
                Wait(() => { host.Pump(time.Elapsed.TotalSeconds); return host.MissingGuest; });
                ticket.Left = true;
                tickets.Save(ticket);
                using var partial = new MemoryStream();
                MatchReplayLibrary.Recording immediate = null;
                Wait(() =>
                {
                    host.Pump(time.Elapsed.TotalSeconds);
                    immediate = Download(ticket, partial).GetAwaiter().GetResult();
                    return immediate != null;
                });
                Assert.That(runtime.Result, Is.Null);
                Assert.That(immediate.CutoffTick, Is.EqualTo(ticket.LastTick));
                Assert.That(immediate.Statistics.Tick, Is.EqualTo(ticket.LastTick));
                Assert.That(immediate.Statistics.Facts.All(fact => fact.Tick <= ticket.LastTick), Is.True);
                partial.Position = 0;
                var prefix = new MatchReplayTimeline(partial);
                Assert.That(prefix.LastTick, Is.InRange(ticket.LastTick - 1, ticket.LastTick));
                var prefixFrame = prefix.ReadAt(prefix.LastTick, profile, runtime.MatchConfiguration.Roster.ToArray());
                CollectionAssert.AreEqual(runtime.MatchConfiguration.Roster.Select(row => row.Id),
                    prefixFrame.Players.Select(row => row.OwnerId));

                if (useInternet)
                {
                    host.SuspendInternetForEvidence(true);
                    host.Pump(time.Elapsed.TotalSeconds + 76);
                    // The authority handles finish requests asynchronously.
                    Assert.That(SpinWait.SpinUntil(() => runtime.Result != null, 500), Is.False);
                    uploader.Cancel();
                }
                runtime.RequestFinish();
                Assert.That(sealedArchive.Wait(10000), Is.True, recorder.Failure?.ToString());
                if (useInternet)
                {
                    Assert.That(System.Threading.SpinWait.SpinUntil(() => uploader.Completion.IsCompleted, 10000), Is.True);
                    Assert.That(uploader.Completion.IsCanceled, Is.True);
                }
                Assert.That(recorder.Completion.Wait(10000), Is.True);
                int port = archive?.Port ?? 0;
                archive?.Dispose();
                host.Dispose();

                // Reopen both sides from disk, with no live room.
                using var restoredHost = useInternet ? null : new LanReplayTransfer(root, port);
                if (useInternet || archiveLan)
                {
                    var resumed = outbox.OpenUpload(internet);
                    Assert.That(resumed.Completion.Wait(20000), Is.True);
                }
                ticket = new ReplayTicketStore(Path.Combine(root, "tickets")).Read().Single();
                using var copy = new MemoryStream();
                var delivered = Download(ticket, copy).GetAwaiter().GetResult();
                Assert.That(delivered, Is.Not.Null);
                Assert.That(delivered.CutoffTick ?? delivered.LastTick, Is.EqualTo(ticket.LastTick));
                Assert.That(delivered.LastTick, Is.InRange(ticket.LastTick - 1, ticket.LastTick));
                Assert.That(delivered.LeftEarly, Is.True);
                Assert.That(delivered.Statistics.WinnerTeam, Is.Null);
                if (archiveLan)
                {
                    using var serverCopy = new MemoryStream();
                    var serverReplay = InternetReplayTransfer.Download(internet, ticket, serverCopy, deadline.Token)
                        .GetAwaiter().GetResult();
                    Assert.That(serverReplay, Is.Not.Null);
                    Assert.That(serverReplay.CutoffTick, Is.EqualTo(ticket.LastTick));
                    CollectionAssert.AreEqual(copy.ToArray(), serverCopy.ToArray());
                    Assert.That(internet.List(CancellationToken.None).GetAwaiter().GetResult()
                        .Any(room => room.RoomId == listing.RoomId), Is.False);
                }
                copy.Position = 0;
                var timeline = new MatchReplayTimeline(copy);
                Assert.That(timeline.LastTick, Is.EqualTo(delivered.LastTick));
                var frame = timeline.ReadAt(timeline.LastTick, profile, runtime.MatchConfiguration.Roster.ToArray());
                Assert.That(frame.Players.Count, Is.EqualTo(2));
                runtime.RequestStop();
                Wait(() => runtime.IsStopped);
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void WrongGenerationSpoofedSeatAndRetriesNeverReachAuthorityTwice()
        {
            var admission = new LanCommandAdmission(27, 1, "foundry-2");
            var order = LanCommand.From(new PlayableCommand(27, 1, "ignored", PlayableCommandKind.QueueTank, new[]{42}), 1);
            int submissions = 0;
            PlayableCommandSubmitResult Submit(PlayableCommand command)
            {
                Assert.That(command.PlayerId, Is.EqualTo("foundry-2"));
                Assert.That(command.Kind, Is.EqualTo(PlayableCommandKind.QueueTank));
                submissions++;
                return new PlayableCommandSubmitResult(PlayableCommandStatus.Accepted);
            }

            order.Generation = 26;
            Assert.That(admission.Submit(order, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.StaleGeneration));
            order.Generation = 27;
            order.Seat = 0;
            Assert.That(admission.Submit(order, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.InvalidOwner));
            order.Seat = 1;
            order.Sequence = long.MaxValue;
            Assert.That(admission.Submit(order, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.InvalidSequence));
            order.Sequence = 1;
            Assert.That(admission.Submit(order, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.Accepted));
            Assert.That(admission.Submit(order, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.Accepted));
            Assert.That(admission.Complete(new PlayableCommandReceipt(1, 5, PlayableCommandStatus.Applied, null, 0, "player-1")), Is.Null);
            admission.Complete(new PlayableCommandReceipt(1, 5, PlayableCommandStatus.Applied, null, 0, "foundry-2"));
            var result = admission.Submit(order, true, Submit);
            Assert.That(result.Status, Is.EqualTo(PlayableCommandStatus.Applied));
            Assert.That(result.AppliedTick, Is.EqualTo(5));
            order.Sequence = 2;
            order.Surface = " ";
            Assert.That(admission.Submit(order, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.Rejected));
            Assert.That(submissions, Is.EqualTo(1));
        }

        [Test]
        public void LobbyCountdownReachesGuestInOrderAndCanBeRestartedAfterRoomChanges()
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            string name = "Countdown " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("Countdown QA", name, "Map", 2, setup);
            using var discovery = new LanRoomDiscovery(false);
            var clock = Stopwatch.StartNew();
            LanAnnouncement listing = null;
            IPEndPoint endpoint = null;
            discovery.Search();
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((data, source) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(data));
                    if (room.Name != name) return;
                    listing = room;
                    endpoint = new IPEndPoint(source.Address, room.Port);
                });
                return listing != null;
            });

            using var guest = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Guest");
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); guest.Pump(); }
            Wait(() => { Pump(); return guest.Room != null; });

            void ExpectMessage(string text)
            {
                var local = host.DrainChat().Single();
                Assert.That(local.Text, Is.EqualTo(text));
                Assert.That(local.Seat, Is.EqualTo(LanChatLine.SystemSeat));
                LanChatLine remote = null;
                Wait(() => { Pump(); remote = guest.DrainChat().SingleOrDefault(); return remote != null; });
                Assert.That(remote.Text, Is.EqualTo(text));
                Assert.That(remote.Id, Is.EqualTo(local.Id));
                Assert.That(remote.Seat, Is.EqualTo(LanChatLine.SystemSeat));
                Assert.That(guest.Start, Is.Null);
            }

            host.RequestStartCountdown(10);
            host.RequestStartCountdown(10.5);
            ExpectMessage("5");
            Assert.That(host.AdvanceStartCountdown(10.99), Is.False);
            Assert.That(host.DrainChat(), Is.Empty);
            host.SetDomination(!host.Setup.Domination);
            ExpectMessage("Отсчёт отменён. Комната изменилась.");
            Assert.That(host.AdvanceStartCountdown(20), Is.False);

            host.RequestStartCountdown(20);
            ExpectMessage("5");
            for (int number = 4; number >= 1; number--)
            {
                Assert.That(host.AdvanceStartCountdown(25 - number), Is.False);
                ExpectMessage(number.ToString());
            }
            Assert.That(host.AdvanceStartCountdown(24.99), Is.False);
            Assert.That(host.CountingDown, Is.True);
            Assert.That(host.AdvanceStartCountdown(25), Is.True);
            Assert.That(host.CountingDown, Is.False);
            Assert.That(host.AdvanceStartCountdown(26), Is.False);
        }

        [Test]
        public void LoopbackDiscoveryListsRoomAndRejectsDifferentVersionBeforeAdmission()
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.RemoveAt(1);
            using var host = new LanRoomHost("Host v2", "Room", "Map", 2, setup, allowSpectators: false);
            using var discovery = new LanRoomDiscovery(false);
            LanAnnouncement listing = null;
            IPEndPoint endpoint = null;
            var clock = Stopwatch.StartNew();
            discovery.Search();
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((bytes, source) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(bytes));
                    if (room.Version != "Host v2" || room.Name != "Room") return;
                    listing = room;
                    endpoint = new IPEndPoint(source.Address, room.Port);
                });
                return listing != null;
            });
            Assert.That(listing.Free, Is.EqualTo(1));

            using (var old = new LanRoomGuest(endpoint, listing.RoomId, "Guest v1", "Guest"))
            {
                Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); old.Pump(); return old.Failure != null; });
                Assert.That(old.Failure, Does.Contain("Host v2").And.Contain("Guest v1"));
                Assert.That(old.Room, Is.Null);
                Assert.That(host.Setup.Participants.Count, Is.EqualTo(1));
            }
            using var guest = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Guest");
            using var contender = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Contender");
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                guest.Pump();
                contender.Pump();
                return (guest.Room != null || guest.Failure != null) && (contender.Room != null || contender.Failure != null);
            });
            var winner = guest.Room != null ? guest : contender;
            var rejected = ReferenceEquals(winner, guest) ? contender : guest;
            Assert.That(winner.Room.Seat, Is.EqualTo(1));
            Assert.That(rejected.Room, Is.Null);
            Assert.That(rejected.Failure, Is.EqualTo("Все места заняты."));
            Assert.That(host.Room.Roster.Length, Is.EqualTo(2));
        }

        [Test]
        public void ActualOwnerPacketRoundTripsFogAndOwnQueuesWithoutHiddenState()
        {
            var configuration = OfflineParticipantAuthorityTests.Config(count: 2, allies: false);
            var authority = new OfflineParticipantAuthority(configuration, 5);
            try
            {
                const int ownBuildingId = 61001, visibleEnemyBuildingId = 61002;
                var own = configuration.Roster[1];
                var view = authority.View(own.Id);
                var source = view.Entities.Single(e => e.Owner == PlayableOwner.Enemy);
                var enemy = authority.View(configuration.Roster[0].Id).Entities.Single(e => e.Owner == PlayableOwner.Player);
                Assert.That(view.Vision.IsVisible(enemy.Position), Is.False);
                Assert.That(view.Entities.Select(e => e.Id), Has.None.EqualTo(enemy.Id));
                var enriched = new PlayableSnapshot(view.ProfileId, view.ProfileRevision, view.Generation, view.Seed, view.Sequence,
                    view.Tick, view.Status, view.Paused, view.Outcome, view.Credits, view.Geometry, view.Entities.ToArray(),
                    view.Buildings.Concat(new[] {
                        new PlayableBuildingSnapshot(ownBuildingId, view.Owner, PlayableBuildingKind.Factory, source.Position,
                            320, 1, 2, .5, source.Position, hasRally: true),
                        new PlayableBuildingSnapshot(visibleEnemyBuildingId, PlayableOwner.Player, PlayableBuildingKind.Factory,
                            source.Position, 320, 1, 909, .78, source.Position, hasRally: true)
                    }).ToArray(), view.Projectiles.ToArray(), view.Metrics, null, sites: view.Sites.ToArray(), vision: view.Vision,
                    population: view.Population, owner: view.Owner, ownerId: view.OwnerId, team: view.Team);

                byte[] packet = LanPacket.Encode(LanMessage.Frame, LanOwnerFrame.Project(enriched));
                var json = JObject.Parse(System.Text.Encoding.UTF8.GetString(packet, 1, packet.Length - 1));
                Assert.That(json["Seed"], Is.Null);
                Assert.That(json["Geometry"], Is.Null);
                Assert.That(json["IntelEnvelopes"], Is.Null);
                Assert.That(json["Entities"].Select(row => (int)row["Id"]), Has.None.EqualTo(enemy.Id));
                var foreign = json["Buildings"].Single(row => (int)row["Id"] == visibleEnemyBuildingId);
                Assert.That(foreign["Orders"], Is.Null);
                Assert.That(foreign["QueueCount"], Is.Null);
                var received = LanPacket.Decode<LanOwnerFrame>(packet).Materialize(configuration.Profile, configuration.Roster.ToArray());
                Assert.That(received.Entities.Single(e => e.Id == source.Id).Position, Is.EqualTo(source.Position));
                Assert.That(received.Vision.IsVisible(source.Position), Is.True);
                Assert.That(received.Vision.IsVisible(enemy.Position), Is.False);
                Assert.That(received.Buildings.Single(b => b.Id == ownBuildingId).PrivateState.QueueCount, Is.EqualTo(2));
                Assert.That(received.Buildings.Single(b => b.Id == visibleEnemyBuildingId).PrivateState, Is.Null);

                var start = LanPacket.Encode(LanMessage.Start, new LanMatchStart
                {
                    Roster = new[]{ LanStartSeat.From(new NativeLobbyParticipant { Name="Guest", DeviceId=413 }) }
                });
                Assert.That(System.Text.Encoding.UTF8.GetString(start), Does.Not.Contain("Seed").And.Not.Contain("DeviceId"));
            }
            finally { authority.Navigation.ReleaseCommittedHostRoot(); authority.Domain.DestroyOwnedNavigation(); }
        }

        [Test]
        public void DuplicatePaidOrderUsesOneReservationAndCannotChargeAnotherOwner()
        {
            var config = OfflineParticipantAuthorityTests.Config(count: 2, allies: false);
            var authority = new OfflineParticipantAuthority(config, 27);
            try
            {
                var guest = config.Roster[1].Id;
                PlayableSnapshot View() => authority.View(guest);
                var headquarters = View().Buildings.Single(b => b.Owner == View().Owner);
                OfflineParticipantAuthorityTests.Call(authority, "AddCredits", View().Owner, 30000d);
                var build = new PlayableCommand(27, 1, guest, PlayableCommandKind.BuildAt, new[]{0},
                    siteId: headquarters.SiteId, slotId: 2, parentId: headquarters.Id, buildingKind: PlayableBuildingKind.Factory);
                Assert.That(authority.Apply(build).Status, Is.EqualTo(PlayableCommandStatus.Applied));
                OfflineParticipantAuthorityTests.Call(authority, "AdvanceFoundations");
                OfflineParticipantAuthorityTests.Call(authority, "AdvanceBuildings", 100d);
                var factory = View().Buildings.Single(b => b.Owner == View().Owner && b.Kind == PlayableBuildingKind.Factory);
                var command = LanCommand.From(new PlayableCommand(27, 2, guest, PlayableCommandKind.QueueTank, new[]{factory.Id}), 1);
                var admission = new LanCommandAdmission(27, 1, guest);
                PlayableCommandReceipt applied = null;
                PlayableCommandSubmitResult Submit(PlayableCommand input)
                {
                    applied = authority.Apply(input);
                    return new PlayableCommandSubmitResult(PlayableCommandStatus.Accepted);
                }
                double initial = View().ExactCredits;

                command.Seat = 0;
                Assert.That(admission.Submit(command, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.InvalidOwner));
                Assert.That(View().ExactCredits, Is.EqualTo(initial));
                command.Seat = 1;
                Assert.That(admission.Submit(command, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.Accepted));
                Assert.That(applied.Status, Is.EqualTo(PlayableCommandStatus.Applied));
                admission.Complete(applied);
                Assert.That(admission.Submit(command, true, Submit).Status, Is.EqualTo(PlayableCommandStatus.Applied));
                Assert.That(View().ExactCredits, Is.EqualTo(initial - config.Profile.TankCreditCost));
                Assert.That(View().Buildings.Single(b => b.Id == factory.Id).PrivateState.Orders.Count, Is.EqualTo(1));
            }
            finally { authority.Navigation.ReleaseCommittedHostRoot(); authority.Domain.DestroyOwnedNavigation(); }
        }

        [Test]
        public void DeviceSlotAccessAndMapCapacityApplyToAllPeopleBeforeTrimmingBots()
        {
            var setup = new NativeLobbyConfiguration { CrimsonGrove = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, 7);
            var roster = new LanSeatRoster(setup, "host");
            foreach (var device in new[]{ "host", "guest" })
                for (int control = device == "host" ? 1 : 0; control < 4; control++)
                    Assert.That(roster.Add(device, control, device + control, 8), Is.Null);
            Assert.That(roster.Ordered.Count(seat => seat.Player.Human), Is.EqualTo(8));
            Assert.That(roster.Add("third", 0, "third", 8), Is.Not.Null);
            Assert.That(roster.TrimBots(4), Is.False);
            var guest = roster.Ordered.First(seat => seat.Device == "guest");
            Assert.That(roster.Edit(guest.Id, "host", true, "other", guest.Player.Team, guest.Player.Color), Is.Not.Null);
            Assert.That(roster.Edit(guest.Id, "guest", false, "renamed", guest.Player.Team, guest.Player.Color), Is.Null);
            Assert.That(roster.Edit(guest.Id, "guest", false, null, guest.Player.Team, roster.Ordered[0].Player.Color), Is.Not.Null);
            foreach (var seat in roster.Ordered.Where(seat => seat.LocalControl > 0))
                Assert.That(roster.Remove(seat.Id, seat.Device, false), Is.True);
            Assert.That(roster.Add(null, -1, null, 8), Is.Null);
            Assert.That(roster.Add(null, -1, null, 8), Is.Null);
            Assert.That(roster.TrimBots(2), Is.True);
            Assert.That(roster.Ordered.Length, Is.EqualTo(2));
            Assert.That(roster.Ordered.All(seat => seat.Player.Human), Is.True);
        }

        [Test]
        public void RoutePartReplayAndStitchDoNotCompleteOriginalOrder()
        {
            NavLocation Point(double x) => new NavLocation(new NavPoint(x, 0), "ground");
            var binding = new LanRouteBinding { Generation = 2, Command = 5, Revision = 8, Incarnation = 1,
                Seat = 1, Unit = 11, Origin = Point(0), Destination = Point(10) };
            var progress = new LanRouteProgress(binding);
            var part = new LanRoutePart { Binding = binding, Number = 2, Start = Point(5),
                Points = new[]{ Point(10) }, Last = true };
            int sweeps = 0;
            bool Sweep(NavLocation from, NavLocation to) { sweeps++; return true; }
            LanRoutePart Send(LanRoutePart value) => LanPacket.Decode<LanRoutePart>(LanPacket.Encode(LanMessage.RoutePart, value));

            Assert.That(progress.TryAccept(Send(part), 30, 3, Sweep).Status, Is.EqualTo(LanRoutePartStatus.Missing));
            var first = new LanRoutePart { Binding = binding, Number = 1, Start = Point(0), Points = new[]{ Point(5) } };
            Assert.That(progress.TryAccept(Send(first), 30, 3, Sweep).Status, Is.EqualTo(LanRoutePartStatus.Accepted));
            Assert.That(progress.TryAccept(Send(first), 30, 3, Sweep).Status, Is.EqualTo(LanRoutePartStatus.Duplicate));
            Assert.That(progress.ConfirmsOrderArrival(Point(5), true), Is.False);
            part.Start = Point(4);
            Assert.That(progress.TryAccept(Send(part), 30, 3, Sweep).Status, Is.EqualTo(LanRoutePartStatus.Invalid));
            part.Start = Point(5);
            Assert.That(progress.TryAccept(Send(part), 30, 3, Sweep).Status, Is.EqualTo(LanRoutePartStatus.Accepted));
            Assert.That(progress.ConfirmsOrderArrival(Point(10), false), Is.False);
            Assert.That(progress.ConfirmsOrderArrival(Point(10), true), Is.True);
            Assert.That(sweeps, Is.EqualTo(2));
        }

        [Test]
        public void ObservedAirRouteIsSplitWithoutASecondSimulation()
        {
            var profile = PlayableProfile.Default;
            var start = new NavLocation(new NavPoint(0, 0), "air");
            var goal = new NavLocation(new NavPoint(100, 0), "air");
            var aircraft = new PlayableEntitySnapshot(11, PlayableOwner.Enemy, PlayableEntityKind.Hawk,
                start.Position, 100, false, 0, 0, 0);
            var observation = new PlayableSnapshot(profile.ProfileId, profile.Revision, 8, 0, 1, 1,
                RuntimeStatus.Running, false, PlayableMatchOutcome.Playing, 0, null, new[]{aircraft},
                Array.Empty<PlayableBuildingSnapshot>(), Array.Empty<PlayableProjectileSnapshot>(),
                new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, owner: PlayableOwner.Enemy, activeProfile: profile);
            var binding = new LanRouteBinding { Generation = 8, Seat = 1, Command = 1, Unit = 11, Origin = start, Destination = goal };
            var parts = LanObservedRoutePlanner.Build(binding, observation, () => false);
            Assert.That(parts.Length, Is.GreaterThan(1));
            var progress = new LanRouteProgress(binding);
            foreach (var part in parts)
                Assert.That(progress.TryAccept(part, 120, PlayableUnitRules.Speed(profile, aircraft), (_, _) => true).Status,
                    Is.EqualTo(LanRoutePartStatus.Accepted));
            Assert.That(parts.Last().Last, Is.True);
            Assert.That(parts.Last().Points.Last(), Is.EqualTo(goal));
            binding.Seat = 0;
            Assert.That(LanObservedRoutePlanner.Build(binding, observation, () => false), Is.Empty);
            Assert.Throws<OperationCanceledException>(() => LanObservedRoutePlanner.Build(binding, observation, () => true));
        }

        [Test]
        public void GuestAirSectionsFlyBeforeContinuationAndPreserveTheAssignedOrders()
        {
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            var data = PlayableProfile.Default.CopyData();
            data.startingCredits = 5000;
            data.hangarBuildSeconds = 1;
            data.hawkProductionSeconds = 1;
            var profile = PlayableProfile.Create(data, new MossHighlandMap(), "LAN air fixture");
            using var host = new LanRoomHost("LAN air fixture", "LAN air fixture", "Moss", 4, setup);
            using var discovery = new LanRoomDiscovery(false);
            using var routes = new Spacewars.Presentation.UnityHostRouteService();
            var clock = Stopwatch.StartNew();
            LanAnnouncement listing = null;
            discovery.Search();
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((packet, _) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(packet));
                    if (room.Name == "LAN air fixture") listing = room;
                });
                return listing != null;
            });
            using var guest = new LanRoomGuest(new IPEndPoint(IPAddress.Loopback, listing.Port),
                listing.RoomId, listing.Version, "Guest");
            void Pump()
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                guest.Pump();
            }
            Wait(() => { Pump(); return guest.Room?.Roster.Length == 2; });
            using var match = PlayableRuntime.CreateLobbyMatch(profile, 7, host.Setup, startPaused: true);
            host.Begin(match, profile);
            host.MarkHostPrepared();
            void Advance()
            {
                Pump();
                routes.Service(match, profile.NavigationRequestsPerFrame);
                guest.PlanRoutes(seat => guest.Frames.Single(frame => (int)frame.Owner == seat)
                    .Materialize(profile, Array.Empty<OfflineParticipant>()));
            }
            Wait(() => { Advance(); return guest.Frame != null; });
            guest.Ready();
            Wait(() => { Advance(); return guest.Frame.Tick > 0; });
            var seat = guest.Start.Seats.Single();
            var owner = (PlayableOwner)seat;
            var ownerId = LanRoomHost.OwnerId(seat);
            PlayableSnapshot View() => guest.Frame.Materialize(profile, Array.Empty<OfflineParticipant>());
            PlayableEntitySnapshot[] Wings() => View().Entities.Where(row => row.Owner == owner &&
                row.Kind == PlayableEntityKind.Hawk && row.Health > 0).OrderBy(row => row.Id).ToArray();
            var hq = View().Buildings.Single(row => row.Owner == owner && row.Kind == PlayableBuildingKind.Headquarters);
            long order = 0;
            void Send(PlayableCommand command)
            {
                Assert.That(guest.Submit(command).Accepted, Is.True, command.Kind.ToString());
                Wait(() =>
                {
                    Advance();
                    var receipt = guest.DrainReceipts().SingleOrDefault(row =>
                        row.OwnerId == ownerId && row.Sequence == command.Sequence);
                    if (receipt == null) return false;
                    Assert.That(receipt.Status, Is.EqualTo(PlayableCommandStatus.Applied), command.Kind.ToString());
                    return true;
                }, step: command.Kind.ToString());
            }
            Send(new PlayableCommand(7, ++order, ownerId, PlayableCommandKind.BuildAt, Array.Empty<int>(),
                siteId: hq.SiteId, slotId: 2, parentId: hq.Id, buildingKind: PlayableBuildingKind.Hangar));
            PlayableBuildingSnapshot hangar = null;
            Wait(() =>
            {
                Advance();
                hangar = View().Buildings.SingleOrDefault(row => row.Owner == owner &&
                    row.Kind == PlayableBuildingKind.Hangar && row.Phase == ConstructionPhase.Ready);
                return hangar != null;
            });
            for (int i = 0; i < 2; i++)
                Send(new PlayableCommand(7, ++order, ownerId, PlayableCommandKind.QueueHawk, new[] { hangar.Id }));
            Wait(() => { Advance(); return Wings().Length == 2 && Wings().All(row => !row.Departing); }, 20, "Aircraft launch");

            var before = Wings().ToDictionary(row => row.Id, row => row.Position);
            var goal = new NavPoint(hq.Position.X, hq.Position.Z > 0 ? -12 : 12);
            var move = new PlayableCommand(7, ++order, ownerId, PlayableCommandKind.Move, before.Keys.ToArray(), goal);
            var parts = new System.Collections.Generic.List<LanRoutePart>();
            host.RoutePartAcceptedForEvidence = part => parts.Add(part);
            guest.AllowRoutePartForEvidence = part => part.Binding.Command != move.Sequence || part.Number == 1;
            Send(move);
            Wait(() =>
            {
                Advance();
                return host.InstalledGuestAirSections >= 2 && Wings().All(row => !row.Position.Equals(before[row.Id]));
            }, step: "Both aircraft move before continuation");
            var prefixes = parts.Where(part => part.Binding.Command == move.Sequence).ToArray();
            Assert.That(prefixes.Length, Is.EqualTo(2));
            Assert.That(prefixes.All(part => part.Number == 1 && !part.Last), Is.True);
            Assert.That(prefixes.Select(part => part.Binding.Destination).Distinct().Count(), Is.EqualTo(2));
            var assigned = prefixes.ToDictionary(part => part.Binding.Unit, part => part.Binding.Destination.Position);
            Assert.That(Wings().All(row => row.NavigationOutcome == NavigationOutcome.Moving &&
                row.CurrentOrder?.Destination.Equals(assigned[row.Id]) == true && row.Altitude > 0), Is.True);
            var capture = match.RequestCaptureBytes();
            Wait(() => { Advance(); return capture.IsCompleted; });

            int streamed = prefixes[0].Binding.Unit;
            int withheld = prefixes[1].Binding.Unit;
            var appended = new PlayableCommand(7, ++order, ownerId, PlayableCommandKind.Hold, new[]{streamed},
                mode: PlayableOrderMode.Append);
            Send(appended);
            Assert.That(Wings().Single(row => row.Id == streamed).CurrentOrder?.CommandSequence, Is.EqualTo(move.Sequence));
            guest.AllowRoutePartForEvidence = part => part.Binding.Command != move.Sequence ||
                part.Binding.Unit != withheld || part.Number == 1;
            Wait(() =>
            {
                Advance();
                return Wings().All(row => row.NavigationOutcome == (row.Id == streamed ? NavigationOutcome.Held : NavigationOutcome.Arrived) &&
                    LayeredNavigationProvider.Distance(row.Position, assigned[row.Id]) <= profile.Navigation.ArrivalTolerance);
            }, 24, "Stock flight arrives at both independent assignments and applies the appended hold");
            Assert.That(parts.Any(part => part.Binding.Command == move.Sequence && part.Last), Is.True);
            foreach (var group in parts.GroupBy(part => part.Binding.Unit))
                TestContext.WriteLine($"Air unit {group.Key}: {string.Join(", ", group.Select(part => $"{part.Number}/{part.Last}"))}.");
            Assert.That(host.GuestAirRouteFallbacks, Is.EqualTo(1));

            var restoredSetup = host.Setup;
            restoredSetup.HasExplicitSeed = true;
            restoredSetup.ExplicitSeed = match.MatchSeed;
            using var restored = PlayableRuntime.RestoreBytesForTests(capture.GetAwaiter().GetResult(),
                NativeLobbyMatch.Create(profile, restoredSetup), _ => {});
            Wait(() =>
            {
                routes.Service(restored, profile.NavigationRequestsPerFrame);
                return restored.OfflineFrame.Views[ownerId].Entities.Where(row => assigned.ContainsKey(row.Id)).Count(row =>
                    row.NavigationOutcome == NavigationOutcome.Arrived &&
                    LayeredNavigationProvider.Distance(row.Position, assigned[row.Id]) <= profile.Navigation.ArrivalTolerance) == 2;
            }, 24, "Restored flight retains assigned destinations");
            TestContext.WriteLine($"Two air sections installed before their continuations. The aircraft reached independent assignments by tick {View().Tick}.");
        }

        [Test]
        public void ObservedGroundRouteUsesAuthoredRampAndKeepsExactEndpoint()
        {
            var map = new MossHighlandMap();
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), map, "LAN route fixture");
            double radius = PlayableUnitRules.Radius(profile, PlayableEntityKind.Explorer);
            Assert.That(map.TryLocate(new NavPoint(18, 0), radius, out var start), Is.True);
            Assert.That(map.TryLocate(new NavPoint(0, 0), radius, out var goal), Is.True);
            Assert.That(goal.SurfaceId, Is.Not.EqualTo(start.SurfaceId));
            var unit = new PlayableEntitySnapshot(11, PlayableOwner.Enemy, PlayableEntityKind.Explorer,
                start.Position, 100, false, 0, 0, 0);
            var observation = new PlayableSnapshot(profile.ProfileId, profile.Revision, 8, 0, 1, 1,
                RuntimeStatus.Running, false, PlayableMatchOutcome.Playing, 0, null, new[]{unit},
                Array.Empty<PlayableBuildingSnapshot>(), Array.Empty<PlayableProjectileSnapshot>(),
                new PlayableRuntimeMetrics(0, 0, 0, 0, 0), null, owner: PlayableOwner.Enemy, activeProfile: profile);
            var binding = new LanRouteBinding { Generation = 8, Seat = 1, Command = 1, Unit = 11, Origin = start, Destination = goal };
            var parts = LanObservedRoutePlanner.Build(binding, observation, () => false);
            Assert.That(parts.Length, Is.GreaterThan(1));
            Assert.That(parts.SelectMany(part => part.Points).Any(point => point.SurfaceId.StartsWith("ramp/")), Is.True);
            Assert.That(parts.Last().Last, Is.True);
            Assert.That(parts.Last().Points.Last(), Is.EqualTo(goal));
        }

        [Test]
        public void ReturningDeviceRetainsBothSeatsAndManualPauseUntilHostResumes()
        {
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap(), "LAN fixture");
            using var host = new LanRoomHost("test v3", "LAN recovery fixture", "Moss", 4, setup);
            using var discovery = new LanRoomDiscovery(false);
            var clock = Stopwatch.StartNew();
            LanAnnouncement listing = null;
            IPEndPoint endpoint = null;
            discovery.Search();
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((data, source) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(data));
                    if (room.Name == "LAN recovery fixture") { listing = room; endpoint = new IPEndPoint(source.Address, room.Port); }
                });
                return listing != null;
            });
            using var guest = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Guest");
            double clockAdvance = 0;
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds + clockAdvance); guest.Pump(); }
            Wait(() => { Pump(); return guest.Room != null; });
            guest.Edit(new LanSeatRequest { Operation = LanSeatOperation.Add, LocalControl = 1, Name = "Guest pad" });
            Wait(() => { Pump(); return guest.Room.Roster.Length == 3; });
            var second = guest.Room.Roster.Single(seat => seat.LocalControl == 1);
            guest.Edit(new LanSeatRequest { Operation = LanSeatOperation.Edit, Id = second.Id, Team = 2, Color = second.Player.Color });
            Wait(() => { Pump(); return guest.Room.Roster[2].Player.Team == 2; });

            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 7, host.Setup, startPaused: true);
            using var routes = new Spacewars.Presentation.UnityHostRouteService();
            void Tick()
            {
                Pump();
                routes.Service(runtime, profile.NavigationRequestsPerFrame);
            }
            host.Begin(runtime, profile);
            host.MarkHostPrepared();
            Wait(() => { Tick(); return guest.Frame != null; });
            Assert.That(guest.Frame.Tick, Is.EqualTo(0));
            Assert.That(guest.Start.Seats, Is.EqualTo(new[]{1,2}));
            string resume = guest.Room.ResumeSecret;
            Assert.That(listing.RoomId, Is.Not.EqualTo(resume));
            guest.Ready();
            Wait(() => { Tick(); return guest.Frame.Tick > 0; });
            Assert.That(guest.Pause("foundry-3", true), Is.True);
            Wait(() => { Tick(); return guest.PauseState?.Author == "Guest pad" && guest.Frame.Paused; });
            long frozenTick = guest.Frame.Tick;
            var explorer = guest.Frame.Entities.Single(unit => unit.Owner == guest.Frame.Owner);
            var pausedMove = new PlayableCommand(7, 1, guest.Frame.OwnerId, PlayableCommandKind.Move,
                new[]{explorer.Id}, new NavPoint(explorer.Position.X + 2, explorer.Position.Z));
            Assert.That(guest.Submit(pausedMove).Accepted, Is.True);
            Wait(() =>
            {
                Tick();
                return guest.DrainReceipts().Any(receipt => receipt.Sequence == 1 && receipt.Status == PlayableCommandStatus.Rejected);
            });
            Assert.That(guest.Frame.Tick, Is.EqualTo(frozenTick));

            guest.DropLinkForTests();
            Wait(() => { Tick(); return host.MissingGuest && guest.CanReconnect; });
            Assert.That(host.PauseState(clock.Elapsed.TotalSeconds).Waiting.Single().Names, Is.EqualTo(new[]{"Guest","Guest pad"}));
            Assert.That(host.Exclude("1", clock.Elapsed.TotalSeconds), Is.False);
            using (var namedOnly = LanRoomConnection.Connect(endpoint))
            {
                Assert.That(namedOnly.TrySend(LanPacket.Encode(LanMessage.Resume, new LanHello
                {
                    Name = "Guest", RoomId = listing.RoomId, Version = listing.Version, Generation = 7
                })), Is.True);
                LanRejection denied = null;
                Wait(() =>
                {
                    Tick();
                    namedOnly.Pump(packet =>
                    {
                        if (LanPacket.Kind(packet) == LanMessage.Reject)
                            denied = LanPacket.Decode<LanRejection>(packet);
                    });
                    return denied != null;
                });
                Assert.That(host.MissingGuest, Is.True);
            }
            Assert.That(guest.Reconnect(), Is.True);
            Wait(() => { Tick(); return !host.MissingGuest && !guest.LostAt.HasValue; });
            Assert.That(guest.Start.Seats, Is.EqualTo(new[]{1,2}));
            Assert.That(guest.Room.ResumeSecret, Is.EqualTo(resume));
            Assert.That(guest.Frame.Paused, Is.True);
            host.SetLocalPause(0, false, clock.Elapsed.TotalSeconds);
            host.SetLocalPause(0, false, clock.Elapsed.TotalSeconds);
            Wait(() => { Tick(); return !guest.Frame.Paused; });
            Wait(() => { Tick(); return guest.Frame.Tick > frozenTick + 3; });
            Assert.That(guest.Frame.Entities.Single(unit => unit.Id == explorer.Id).Position, Is.EqualTo(explorer.Position));

            guest.DropLinkForTests();
            Wait(() => { Tick(); return host.MissingGuest && guest.CanReconnect; });
            clockAdvance += 31;
            Tick();
            Assert.That(host.PauseState(clock.Elapsed.TotalSeconds + clockAdvance).Waiting.Single().Elapsed, Is.GreaterThan(30));
            Assert.That(guest.Reconnect(), Is.True);
            Wait(() => { Tick(); return !host.MissingGuest && !guest.LostAt.HasValue; });
            Assert.That(guest.Start.Seats, Is.EqualTo(new[]{1,2}));
            Assert.That(guest.Room.ResumeSecret, Is.EqualTo(resume));
            Assert.That(host.Exclude("1", clock.Elapsed.TotalSeconds + clockAdvance), Is.False);

            guest.DropLinkForTests();
            Wait(() => { Tick(); return host.MissingGuest; });
            clockAdvance += 31;
            Assert.That(guest.Reconnect(), Is.True);
            guest.Pump();
            Assert.That(host.Exclude("1", clock.Elapsed.TotalSeconds + clockAdvance), Is.True);
            Wait(() => { Tick(); return guest.Failure == "Место возврата недоступно."; });
            Wait(() => { Tick(); return runtime.Result != null; });
            Assert.That(runtime.Result.WinnerTeam, Is.EqualTo(1));
            Assert.That(runtime.Result.VictoryReason, Is.EqualTo(MatchVictoryReason.Disconnected));
            var exits = runtime.Result.Facts.Where(f => f.Kind == MatchFactKind.PlayerDisconnected).ToArray();
            Assert.That(exits.Select(f => f.Owner), Is.EqualTo(new[]{PlayableOwner.Enemy, PlayableOwner.Third}));
            Assert.That(exits.Select(f => f.Tick).Distinct().Count(), Is.EqualTo(1));
        }

        [Test]
        public void RemovedPeerCannotJoinStartAndRemainingDeviceReturnsForNextGeneration()
        {
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            var data = PlayableProfile.Default.CopyData();
            data.startingCredits = 5000;
            data.factoryBuildSeconds = 1;
            data.scienceBuildSeconds = 1;
            data.tankProductionSeconds = 1;
            data.tankChassisSeconds = 1;
            var profile = PlayableProfile.Create(data, new MossHighlandMap(), "LAN lifecycle fixture");
            using var host = new LanRoomHost("LAN lifecycle fixture", "LAN lifecycle fixture", "Moss", 4, setup);
            using var discovery = new LanRoomDiscovery(false);
            using var routes = new Spacewars.Presentation.UnityHostRouteService();
            var clock = Stopwatch.StartNew();
            LanAnnouncement listing = null;
            IPEndPoint endpoint = null;
            discovery.Search();
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((data, source) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(data));
                    if (room.Name != "LAN lifecycle fixture") return;
                    listing = room;
                    endpoint = new IPEndPoint(source.Address, room.Port);
                });
                return listing != null;
            });
            using var guest = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Guest");
            using var removed = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Removed");
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); guest.Pump(measureHostPing: true); removed.Pump(); }
            Wait(() => { Pump(); return guest.Room?.Roster.Length == 3 && removed.Room?.Roster.Length == 3; });
            Assert.That(host.Rename("New room title"), Is.True);
            discovery.Search();
            Wait(() =>
            {
                Pump();
                discovery.Collect((packet, _) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(packet));
                    if (room.RoomId == listing.RoomId) listing = room;
                });
                return listing.Name == "New room title" && guest.Room.Name == listing.Name;
            });
            guest.Edit(new LanSeatRequest { Operation = LanSeatOperation.Add, LocalControl = 1, Name = "Guest pad" });
            Wait(() => { Pump(); return guest.Room.Roster.Length == 4; });
            var removedSeat = host.Room.Roster.Single(seat => seat.Player.Name == "Removed");
            Assert.That(host.EditLocal(new LanSeatRequest { Operation = LanSeatOperation.Remove, Id = removedSeat.Id }), Is.Null);

            using var match = PlayableRuntime.CreateLobbyMatch(profile, 7, host.Setup, startPaused: true);
            void Start(PlayableRuntime runtime, PlayableProfile startupProfile)
            {
                host.Begin(runtime, startupProfile);
                host.MarkHostPrepared();
                void AdvanceStartup()
                {
                    Pump();
                    routes.Service(runtime, startupProfile.NavigationRequestsPerFrame);
                }
                Wait(() => { AdvanceStartup(); return guest.Frame != null; });
                guest.Ready();
                Wait(() => { AdvanceStartup(); return guest.Frame.Tick > 0; });
            }
            Start(match, profile);
            Wait(() => { Pump(); return guest.HostPingMilliseconds.HasValue; });
            Assert.That(removed.Start, Is.Null);
            Assert.That(removed.Failure, Is.EqualTo("Хост освободил ваше место."));
            var seats = guest.Start.Seats;
            var players = guest.Start.Roster.Select(player => player.Name).ToArray();
            var first = LanRoomHost.OwnerId(seats[0]);
            var second = LanRoomHost.OwnerId(seats[1]);
            PlayableSnapshot View() => guest.Frames.Single(frame => frame.OwnerId == first)
                .Materialize(profile, Array.Empty<OfflineParticipant>());
            void Advance() { Pump(); routes.Service(match, profile.NavigationRequestsPerFrame); }
            var own = (PlayableOwner)seats[0];
            var hq = View().Buildings.Single(b => b.Owner == own && b.Kind == PlayableBuildingKind.Headquarters);
            long order = 0;
            var scout = View().Entities.Single(unit => unit.Owner == own);
            LanRoutePart admittedPart = null;
            host.RoutePartAcceptedForEvidence = part => admittedPart = part;
            var move = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move, new[]{scout.Id},
                new NavPoint(scout.Position.X + 4, scout.Position.Z));
            Assert.That(guest.Submit(move).Accepted, Is.True);
            Wait(() =>
            {
                Advance();
                guest.PlanRoutes(seat => guest.Frames.Single(frame => (int)frame.Owner == seat)
                    .Materialize(profile, Array.Empty<OfflineParticipant>()));
                return admittedPart != null;
            });
            Assert.That(admittedPart.Binding.Command, Is.EqualTo(move.Sequence));
            Assert.That(admittedPart.Binding.Unit, Is.EqualTo(scout.Id));
            Assert.That(admittedPart.Binding.Request, Is.GreaterThan(0));
            Assert.That(admittedPart.Number, Is.EqualTo(1));
            Assert.That(admittedPart.Last, Is.True);
            Wait(() =>
            {
                Advance();
                var unit = View().Entities.Single(item => item.Id == scout.Id);
                return host.RegisteredGuestRoutes == 1 &&
                    LayeredNavigationProvider.Distance(unit.Position, admittedPart.Binding.Destination.Position)
                        <= profile.Navigation.ArrivalTolerance;
            });
            var fallback = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move, new[]{scout.Id}, scout.Position);
            Assert.That(guest.Submit(fallback).Accepted, Is.True);
            Wait(() =>
            {
                Advance();
                var unit = View().Entities.Single(item => item.Id == scout.Id);
                return LayeredNavigationProvider.Distance(unit.Position, scout.Position) <= profile.Navigation.ArrivalTolerance;
            });
            Assert.That(host.RegisteredGuestRoutes, Is.EqualTo(1));
            var from = View().Entities.Single(item => item.Id == scout.Id).Position;
            var terrain = (MossHighlandMap)profile.AuthoredMap;
            double radius = PlayableUnitRules.Radius(profile, scout.Kind);
            double distance = LanRouteProgress.HorizonSeconds * PlayableUnitRules.Speed(profile, scout) + 3;
            Assert.That(terrain.TryLocate(from, radius, out var location), Is.True);
            var longGoal = Enumerable.Range(0, 8).Select(i => i * Math.PI / 4)
                .Select(angle => new NavPoint(from.X + distance * Math.Cos(angle), from.Z + distance * Math.Sin(angle)))
                .Where(point => LayeredNavigationProvider.Distance(point, hq.Position) >
                    LayeredNavigationProvider.Distance(from, hq.Position))
                .First(point => terrain.TryTraverse(location, point, radius, out _));
            var longMove = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move, new[]{scout.Id}, longGoal);
            var longParts = new System.Collections.Generic.List<LanRoutePart>();
            host.RoutePartAcceptedForEvidence = part =>
            {
                if (part.Binding.Command == longMove.Sequence) longParts.Add(part);
            };
            int priorFallbacks = host.GuestRouteFallbacks;
            int priorSections = host.RegisteredGuestRoutes;
            guest.AllowRoutePartForEvidence = part => part.Binding.Command != longMove.Sequence || part.Number == 1;
            var started = Stopwatch.StartNew();
            Assert.That(guest.Submit(longMove).Accepted, Is.True);
            void AdvanceRoute()
            {
                Advance();
                guest.PlanRoutes(seat => guest.Frames.Single(frame => (int)frame.Owner == seat)
                    .Materialize(profile, Array.Empty<OfflineParticipant>()));
            }
            PlayableEntitySnapshot MovingScout() => View().Entities.Single(unit => unit.Id == scout.Id);
            Wait(() =>
            {
                AdvanceRoute();
                return host.RegisteredGuestRoutes > priorSections && !MovingScout().Position.Equals(from);
            });
            var firstStepMs = started.ElapsedMilliseconds;
            Assert.That(longParts.Count, Is.EqualTo(1), "First motion must precede delivery of the continuation.");
            Assert.That(longParts[0].Last, Is.False);
            Assert.That(MovingScout().NavigationOutcome, Is.EqualTo(NavigationOutcome.Moving));
            var capture = match.RequestCaptureBytes();
            Wait(() =>
            {
                AdvanceRoute();
                return capture.IsCompleted;
            });
            guest.AllowRoutePartForEvidence = null;
            Wait(() =>
            {
                AdvanceRoute();
                return longParts.Count > 1 && longParts.Last().Last &&
                    LayeredNavigationProvider.Distance(MovingScout().Position, longParts.Last().Binding.Destination.Position)
                    <= profile.Navigation.ArrivalTolerance;
            });
            for (int i = 1; i < longParts.Count; i++)
                Assert.That(longParts[i].Start, Is.EqualTo(longParts[i - 1].Points.Last()));
            Assert.That(host.RegisteredGuestRoutes, Is.EqualTo(priorSections + longParts.Count));
            Assert.That(host.GuestRouteFallbacks, Is.EqualTo(priorFallbacks));
            TestContext.WriteLine($"Long route: first step {firstStepMs} ms, arrival {started.ElapsedMilliseconds} ms, " +
                $"{longParts.Count} parts, {longParts.Sum(part => LanPacket.Encode(LanMessage.RoutePart, part).Length)} packet bytes, " +
                $"{host.GuestRouteFallbacks - priorFallbacks} fallbacks");
            var capturedSetup = match.LobbyConfiguration;
            capturedSetup.HasExplicitSeed = true;
            capturedSetup.ExplicitSeed = match.MatchSeed;
            using (var restored = PlayableRuntime.RestoreBytesForTests(capture.GetAwaiter().GetResult(),
                NativeLobbyMatch.Create(profile, capturedSetup), domain =>
                {
                    Assert.That(domain.Navigation.Crowd.TryGet(scout.Id, out var unit), Is.True);
                    Assert.That(unit.GoalLocation, Is.EqualTo(longParts[0].Binding.Destination));
                    Assert.That(unit.Route.Last(), Is.EqualTo(longParts[0].Points.Last().Position));
                }))
            {
                using var restoredRoutes = new Spacewars.Presentation.UnityHostRouteService();
                Wait(() =>
                {
                    restoredRoutes.Service(restored, profile.NavigationRequestsPerFrame);
                    var unit = restored.OfflineFrame.Views[first].Entities.Single(item => item.Id == scout.Id);
                    return LayeredNavigationProvider.Distance(unit.Position,
                        longParts[0].Binding.Destination.Position) <= profile.Navigation.ArrivalTolerance;
                });
            }
            var reverse = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id }, from);
            var reverseOrigin = MovingScout().Position;
            priorFallbacks = host.GuestRouteFallbacks;
            priorSections = host.RegisteredGuestRoutes;
            guest.AllowRoutePartForEvidence = part => part.Binding.Command != reverse.Sequence || part.Number == 1;
            Assert.That(guest.Submit(reverse).Accepted, Is.True);
            Wait(() =>
            {
                AdvanceRoute();
                return host.RegisteredGuestRoutes > priorSections && !MovingScout().Position.Equals(reverseOrigin);
            });
            Assert.That(host.GuestRouteFallbacks, Is.EqualTo(priorFallbacks));
            Wait(() =>
            {
                AdvanceRoute();
                return host.GuestRouteFallbacks > priorFallbacks &&
                    LayeredNavigationProvider.Distance(MovingScout().Position, from) <= profile.Navigation.ArrivalTolerance;
            });
            Assert.That(host.GuestRouteFallbacks, Is.EqualTo(priorFallbacks + 1));
            Assert.That(host.RegisteredGuestRoutes, Is.EqualTo(priorSections + 1));
            guest.AllowRoutePartForEvidence = null;
            void Send(PlayableCommand command)
            {
                Assert.That(guest.Submit(command).Status, Is.EqualTo(PlayableCommandStatus.Accepted));
                Wait(() =>
                {
                    Advance();
                    var receipt = guest.DrainReceipts().SingleOrDefault(r => r.Sequence == command.Sequence && r.OwnerId == first);
                    if (receipt == null) return false;
                    Assert.That(receipt.Status, Is.EqualTo(PlayableCommandStatus.Applied), command.Kind.ToString());
                    return true;
                });
            }
            var interrupted = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id }, longGoal);
            priorSections = host.RegisteredGuestRoutes;
            guest.AllowRoutePartForEvidence = part => part.Binding.Command != interrupted.Sequence || part.Number == 1;
            Assert.That(guest.Submit(interrupted).Accepted, Is.True);
            Wait(() =>
            {
                AdvanceRoute();
                return host.RegisteredGuestRoutes > priorSections && MovingScout().Moving;
            });
            Send(new PlayableCommand(7, ++order, first, PlayableCommandKind.Stop, new[] { scout.Id }));
            guest.AllowRoutePartForEvidence = null;
            Wait(() => { AdvanceRoute(); return MovingScout().NavigationOutcome == NavigationOutcome.Stopped; });
            long stopTick = View().Tick;
            var stoppedPosition = MovingScout().Position;
            Wait(() => { AdvanceRoute(); return View().Tick >= stopTick + 6; });
            Assert.That(MovingScout().Position, Is.EqualTo(stoppedPosition));
            Assert.That(host.RegisteredGuestRoutes, Is.EqualTo(priorSections + 1));

            int Build(PlayableBuildingKind kind, int slot)
            {
                Send(new PlayableCommand(7, ++order, first, PlayableCommandKind.BuildAt, Array.Empty<int>(),
                    siteId: hq.SiteId, slotId: slot, parentId: hq.Id, buildingKind: kind));
                PlayableBuildingSnapshot finished = null;
                Wait(() =>
                {
                    Advance();
                    finished = View().Buildings.SingleOrDefault(b => b.Owner == own && b.Kind == kind && b.Phase == ConstructionPhase.Ready);
                    return finished != null;
                });
                return finished.Id;
            }
            var beforeFoundation = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id }, longGoal);
            priorSections = host.RegisteredGuestRoutes;
            priorFallbacks = host.GuestRouteFallbacks;
            LanRoutePart beforeFoundationPart = null;
            host.RoutePartAcceptedForEvidence = part =>
            {
                if (part.Binding.Command == beforeFoundation.Sequence) beforeFoundationPart = part;
            };
            guest.AllowRoutePartForEvidence = part => part.Binding.Command != beforeFoundation.Sequence || part.Number == 1;
            Assert.That(guest.Submit(beforeFoundation).Accepted, Is.True);
            Wait(() =>
            {
                AdvanceRoute();
                return beforeFoundationPart != null && host.RegisteredGuestRoutes > priorSections && MovingScout().Moving;
            }, step: "Moving before the navigation geometry changes");
            int oldGeometry = match.NavigationBinding.Admission.Geometry.Revision;
            int factory = Build(PlayableBuildingKind.Factory, 2);
            Assert.That(match.NavigationBinding.Admission.Geometry.Revision, Is.GreaterThan(oldGeometry));
            Wait(() =>
            {
                AdvanceRoute();
                return host.GuestRouteFallbacks > priorFallbacks &&
                    MovingScout().Queue?.Completion?.Order.Sequence == beforeFoundation.Sequence;
            }, step: "Geometry change falls back to a path for the same order");
            Assert.That(host.GuestRouteFallbacks, Is.EqualTo(priorFallbacks + 1));
            Assert.That(host.RegisteredGuestRoutes, Is.EqualTo(priorSections + 1));
            Assert.That(MovingScout().Queue.Completion.AssignedLocation, Is.EqualTo(beforeFoundationPart.Binding.Destination));
            guest.AllowRoutePartForEvidence = null;

            int center = Build(PlayableBuildingKind.ScientificCenter, 1);
            Send(new PlayableCommand(7, ++order, first, PlayableCommandKind.QueueTank, new[]{factory}));
            Send(new PlayableCommand(7, ++order, first, PlayableCommandKind.QueueResearch, new[]{center},
                researchKind: PlayableResearchKind.TankChassis));
            Wait(() =>
            {
                Advance();
                var view = View();
                return view.OwnerResearch.Any(research => research.Kind == PlayableResearchKind.TankChassis && research.Complete)
                    && view.Entities.Any(unit => unit.Owner == own && unit.Kind == PlayableEntityKind.Tank);
            });
            NavLocation Locate(NavPoint point)
            {
                Assert.That(terrain.TryLocate(point, radius, out var result), Is.True);
                return result;
            }
            var approach = Locate(new NavPoint(18, 0));
            var plateau = Locate(new NavPoint(0, 0));
            var afterRamp = Locate(new NavPoint(0, 4));
            Assert.That(approach.SurfaceId, Is.Not.EqualTo(plateau.SurfaceId));
            Send(new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id }, approach.Position).WithResolvedLocation(approach));
            Wait(() => { AdvanceRoute(); return MovingScout().NavigationOutcome == NavigationOutcome.Arrived &&
                LayeredNavigationProvider.Distance(MovingScout().Position, approach.Position) <= profile.Navigation.ArrivalTolerance; },
                25, "Approach the ramp through the ordinary host");
            var cross = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id }, plateau.Position).WithResolvedLocation(plateau);
            var rampParts = new System.Collections.Generic.List<LanRoutePart>();
            host.RoutePartAcceptedForEvidence = part =>
            {
                if (part.Binding.Command == cross.Sequence) rampParts.Add(part);
            };
            LanRouteBinding rampOffer = null;
            LanRoutePart rampProposal = null;
            var rampReceipts = new System.Collections.Generic.List<LanRoutePartReceipt>();
            host.PacketSentForEvidence = (kind, packet) =>
            {
                if (kind == LanMessage.RouteOffer)
                {
                    var binding = LanPacket.Decode<LanRouteBinding>(packet);
                    if (binding.Command == cross.Sequence) rampOffer = binding;
                }
                else if (kind == LanMessage.RoutePartReceipt)
                {
                    var receipt = LanPacket.Decode<LanRoutePartReceipt>(packet);
                    if (receipt.Command == cross.Sequence) rampReceipts.Add(receipt);
                }
            };
            guest.AllowRoutePartForEvidence = part =>
            {
                if (part.Binding.Command != cross.Sequence) return true;
                if (part.Number != 1) return false;
                rampProposal = part;
                return true;
            };
            Assert.That(guest.Submit(cross).Accepted, Is.True);
            try
            {
                Wait(() => { AdvanceRoute(); return rampParts.Count == 1 && MovingScout().Moving; }, step: "First ramp section");
            }
            catch (AssertionException)
            {
                string Location(NavLocation point) => FormattableString.Invariant(
                    $"{point.SurfaceId} ({point.Position.X:R}, {point.Position.Z:R})");
                if (rampOffer != null)
                    TestContext.WriteLine($"Ramp offer {Location(rampOffer.Origin)} → {Location(rampOffer.Destination)}.");
                TestContext.WriteLine($"Ramp parts {rampParts.Count}, receipts {string.Join(",", rampReceipts.Select(receipt => receipt.Status))}, " +
                    $"actor {MovingScout().Position} {MovingScout().NavigationOutcome}.");
                if (rampProposal != null)
                    TestContext.WriteLine("Ramp proposal " + string.Join(", ", rampProposal.Points.Select(Location)));
                throw;
            }
            var queued = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id }, afterRamp.Position, mode: PlayableOrderMode.Append).WithResolvedLocation(afterRamp);
            Send(queued);
            Wait(() =>
            {
                AdvanceRoute();
                var queue = MovingScout().Queue;
                return queue?.Active?.CommandSequence == cross.Sequence &&
                    queue.Deferred.Any(item => item.CommandSequence == queued.Sequence);
            });
            guest.AllowRoutePartForEvidence = null;
            Wait(() =>
            {
                AdvanceRoute();
                var unit = MovingScout();
                return unit.Queue?.Completion?.Order.Sequence == queued.Sequence &&
                    LayeredNavigationProvider.Distance(unit.Position, afterRamp.Position) <= profile.Navigation.ArrivalTolerance;
            }, 12, "Cross the ramp and finish the queued order");
            Assert.That(rampParts.Count, Is.GreaterThan(1));
            Assert.That(rampParts.Any(part => part.Points.Any(point => point.SurfaceId.StartsWith("ramp/"))), Is.True);
            Assert.That(rampParts.Last().Last, Is.True);
            Assert.That(rampParts.Last().Binding.Destination, Is.EqualTo(plateau));
            TestContext.WriteLine($"Ramp route: {rampParts.Count} accepted parts and queued arrival on {afterRamp.SurfaceId}.");
            int tank = View().Entities.Single(unit => unit.Owner == own && unit.Kind == PlayableEntityKind.Tank).Id;
            PlayableEntitySnapshot GroupTank() => View().Entities.Single(unit => unit.Id == tank);
            Wait(() => { AdvanceRoute(); return GroupTank().MaterializationProgress >= 1; });
            var groupGoal = Locate(new NavPoint(-6, 5));
            var groupMove = new PlayableCommand(7, ++order, first, PlayableCommandKind.Move,
                new[] { scout.Id, tank }, groupGoal.Position).WithResolvedLocation(groupGoal);
            var assigned = new System.Collections.Generic.Dictionary<int, NavLocation>();
            host.PacketSentForEvidence = (kind, packet) =>
            {
                if (kind != LanMessage.RouteOffer) return;
                var binding = LanPacket.Decode<LanRouteBinding>(packet);
                if (binding.Command == groupMove.Sequence && !assigned.ContainsKey(binding.Unit))
                    assigned.Add(binding.Unit, binding.Destination);
            };
            Send(groupMove);
            Wait(() => { AdvanceRoute(); return assigned.Count == 2; }, step: "Independent group route offers");
            Assert.That(assigned[scout.Id], Is.Not.EqualTo(assigned[tank]));
            Wait(() =>
            {
                AdvanceRoute();
                return MovingScout().Queue?.Completion?.Order.Sequence == groupMove.Sequence;
            }, step: "First group member arrives");
            long scoutArrival = MovingScout().Queue.Completion.CompletionTick;
            Assert.That(GroupTank().Queue?.Completion?.Order.Sequence, Is.Not.EqualTo(groupMove.Sequence));
            Assert.That(GroupTank().CurrentOrder?.CommandSequence, Is.EqualTo(groupMove.Sequence));
            Wait(() =>
            {
                AdvanceRoute();
                return GroupTank().Queue?.Completion?.Order.Sequence == groupMove.Sequence;
            }, 25, "Other group member arrives");
            Assert.That(GroupTank().Queue.Completion.CompletionTick, Is.GreaterThan(scoutArrival));
            Assert.That(MovingScout().Queue.Completion.AssignedLocation, Is.EqualTo(assigned[scout.Id]));
            Assert.That(GroupTank().Queue.Completion.AssignedLocation, Is.EqualTo(assigned[tank]));
            TestContext.WriteLine($"Group arrivals: scout tick {scoutArrival}, tank tick {GroupTank().Queue.Completion.CompletionTick}.");
            Assert.That(guest.Surrender(first), Is.True);
            Wait(() => { Pump(); return match.OfflineFrame.EliminatedOwners.Contains(first); });
            Assert.That(match.OfflineFrame.EliminatedOwners, Does.Not.Contain(second));
            Assert.That(guest.Result, Is.Null);
            Assert.That(guest.Surrender(second), Is.True);
            Wait(() => { Pump(); return guest.Result != null; });
            Assert.That(guest.Result.VictoryReason, Is.EqualTo(MatchVictoryReason.Surrender));
            Assert.That(guest.Result.Generation, Is.EqualTo(7));
            var departures = guest.DrainChat().Where(line => line.DepartedSeat.HasValue).ToArray();
            Assert.That(departures.Select(line => line.DepartedSeat.Value), Is.EqualTo(guest.Start.Seats));
            Assert.That(departures.All(line => line.Seat == LanChatLine.SystemSeat && line.Generation == 7), Is.True);
            Assert.That(departures.Select(line => line.Name),
                Is.EqualTo(guest.Start.Seats.Select(match.LobbyConfiguration.ParticipantName)));
            Assert.That(guest.Return(), Is.True);
            Wait(() => { Pump(); return host.ReturnRequested; });
            match.RequestStop();
            Wait(() => match.IsStopped);
            host.ReturnToLobby();
            Wait(() => { Pump(); return guest.Start == null; });
            CollectionAssert.AreEqual(players, guest.Room.Players);

            Assert.That(host.AddBot(), Is.True);
            var battleData = profile.CopyData();
            battleData.orbitalThreshold1 = 1;
            battleData.relayCaptureSeconds = 1;
            var battleProfile = PlayableProfile.Create(battleData, terrain, "LAN combat and capture fixture");
            var battleSetup = host.Setup;
            battleSetup.HasExplicitSeed = true;
            battleSetup.ExplicitSeed = 7;
            battleSetup.Domination = false;
            using var next = PlayableRuntime.CreateLobbyMatch(battleProfile, 8, battleSetup, startPaused: true);
            Start(next, battleProfile);
            Assert.That(guest.Start.Generation, Is.EqualTo(8));
            Assert.That(guest.Result, Is.Null);
            CollectionAssert.AreEqual(seats, guest.Start.Seats);

            PlayableSnapshot BattleView(string ownerId) => guest.Frames.Single(frame => frame.OwnerId == ownerId)
                .Materialize(battleProfile, Array.Empty<OfflineParticipant>());
            void AdvanceBattle()
            {
                Pump();
                routes.Service(next, battleProfile.NavigationRequestsPerFrame);
                guest.PlanRoutes(seat => guest.Frames.Single(frame => (int)frame.Owner == seat)
                    .Materialize(battleProfile, Array.Empty<OfflineParticipant>()));
            }
            void SendBattle(PlayableCommand command)
            {
                Assert.That(guest.Submit(command).Accepted, Is.True);
                Wait(() =>
                {
                    AdvanceBattle();
                    var receipt = guest.DrainReceipts().SingleOrDefault(row => row.OwnerId == command.PlayerId &&
                        row.Sequence == command.Sequence);
                    if (receipt == null) return false;
                    Assert.That(receipt.Status, Is.EqualTo(PlayableCommandStatus.Applied), command.Kind.ToString());
                    return true;
                });
            }
            var battle = BattleView(first);
            var battleScout = battle.Entities.Single(unit => unit.Owner == battle.Owner);
            var otherView = BattleView(second);
            var challenger = otherView.Entities.Single(unit => unit.Owner == otherView.Owner);
            Assert.That(battle.Team, Is.Not.EqualTo(otherView.Team));
            var botId = LanRoomHost.OwnerId(3);
            var botView = next.OfflineFrame.Views[botId];
            var botScout = botView.Entities.First(unit => unit.Owner == botView.Owner && unit.Kind == PlayableEntityKind.Explorer);
            var relay = battle.PublicSites.Where(site => site.Kind == PlayableBuildingKind.RelayTower)
                .OrderBy(site => LayeredNavigationProvider.Distance(site.Position, battleScout.Position)).First();
            double distanceToRelay = LayeredNavigationProvider.Distance(relay.Position, battleScout.Position);
            var capturePoint = new NavPoint(relay.Position.X + (battleScout.Position.X - relay.Position.X) * 3 / distanceToRelay,
                relay.Position.Z + (battleScout.Position.Z - relay.Position.Z) * 3 / distanceToRelay);
            var relayApproach = Locate(capturePoint);
            SendBattle(new PlayableCommand(8, 1, first, PlayableCommandKind.Move,
                new[] { battleScout.Id }, relayApproach.Position).WithResolvedLocation(relayApproach));
            Wait(() =>
            {
                AdvanceBattle();
                var state = BattleView(first);
                return state.MapRelayControl.Any(row => row.SiteId == relay.Id && row.Owner == battle.Owner) &&
                    state.IncomePerSecond > battle.IncomePerSecond;
            }, 20, "Remote relay capture increases income");
            Wait(() =>
            {
                AdvanceBattle();
                return next.OfflineFrame.Views[botId].Entities.Any(unit => unit.Id == botScout.Id &&
                    !unit.Position.Equals(botScout.Position));
            }, step: "Host bot moves under ordinary authority");

            SendBattle(new PlayableCommand(8, 1, second, PlayableCommandKind.AttackMove,
                new[] { challenger.Id }, relayApproach.Position).WithResolvedLocation(relayApproach));
            const int scan = 1;
            Wait(() => { AdvanceBattle(); return BattleView(first).Orbital.Options.Contains(scan); },
                25, "Combat damage unlocks the scan");
            SendBattle(new PlayableCommand(8, 2, first, PlayableCommandKind.ChooseOrbital, Array.Empty<int>(), targetId: scan));
            SendBattle(new PlayableCommand(8, 3, first, PlayableCommandKind.UseOrbital, Array.Empty<int>(), relayApproach.Position, targetId: scan));
            Wait(() =>
            {
                AdvanceBattle();
                return BattleView(first).OrbitalScans.Any(row => row.Owner == battle.Owner && row.Point.Equals(relayApproach.Position));
            }, step: "Orbital result reaches the calling seat");
            TestContext.WriteLine($"Battle generation 8: bot moved, relay {relay.Id} produced income, combat unlocked the remote scan.");

        }

        [Test]
        public void DirectLinkContinuesAddressedMessagesWithoutRoomTraffic()
        {
            using var first = new LanDirectChannel();
            using var allied = new LanDirectChannel();
            using var enemy = new LanDirectChannel();
            var key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
            var otherKey = Enumerable.Range(2, 32).Select(i => (byte)i).ToArray();
            LanDirectPeer Peer(int device, int seat, LanDirectChannel link, byte[] token) => new LanDirectPeer
            {
                Device = device, Seats = new[]{seat}, Address = IPAddress.Loopback.ToString(), Port = link.Port, Key = token
            };
            first.Update(new LanDirectDirectory { Generation = 1, Device = 1, Peers = new[]{
                Peer(2, 2, allied, key), Peer(3, 3, enemy, otherKey) } });
            allied.Update(new LanDirectDirectory { Generation = 1, Device = 2, Peers = new[]{Peer(1, 1, first, key)} });
            enemy.Update(new LanDirectDirectory { Generation = 1, Device = 3, Peers = new[]{Peer(1, 1, first, otherKey)} });
            Assert.That(first.Send(new LanDirectMessage { Seat = 1, Team = 2, Text = "Only team two" }, seat => seat == 2), Is.True);
            LanDirectMessage seen = null;
            int leaked = 0, attempts = 0;
            Wait(() =>
            {
                first.Pump(_ => false);
                allied.Pump(line =>
                {
                    if (++attempts == 1) return false;
                    seen = line;
                    return true;
                });
                return seen != null;
            });
            Assert.That(attempts, Is.EqualTo(2));
            enemy.Pump(line => { leaked++; return true; });
            Assert.That(seen.Text, Is.EqualTo("Only team two"));
            Assert.That(leaked, Is.Zero);

            Assert.That(first.Send(new LanDirectMessage { Seat = 1, Team = -1, Text = "All" }, _ => true), Is.True);
            Wait(() =>
            {
                first.Pump(_ => false);
                enemy.Pump(line => { leaked++; return true; });
                allied.Pump(line => { seen = line; return true; });
                return leaked == 1 && seen.Text == "All";
            });
        }

        [Test]
        public void TwoGuestsExchangePrivateChatAndSignalsWhileBothHostLinksAreDown()
        {
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap(), "LAN direct fixture");
            using var host = new LanRoomHost("direct v4", "LAN direct fixture", "Moss", 4, setup);
            using var discovery = new LanRoomDiscovery(false);
            var clock = Stopwatch.StartNew();
            LanAnnouncement listing = null;
            IPEndPoint endpoint = null;
            discovery.Search();
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                discovery.Collect((data, source) =>
                {
                    var room = LanJson.Read<LanAnnouncement>(LanPacket.Text(data));
                    if (room.Name == "LAN direct fixture") { listing = room; endpoint = new IPEndPoint(source.Address, room.Port); }
                });
                return listing != null;
            });

            using var first = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "First guest");
            Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); first.Pump(); return first.Room != null; });
            using var second = new LanRoomGuest(endpoint, listing.RoomId, listing.Version, "Second guest");
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); first.Pump(); second.Pump(); }
            Wait(() => { Pump(); return second.Room != null; });
            var own = second.Room.Roster.Single(seat => seat.LocalControl == 0);
            second.Edit(new LanSeatRequest { Operation = LanSeatOperation.Edit, Id = own.Id, Team = 2, Color = own.Player.Color });
            Wait(() => { Pump(); return second.Room.Roster[second.Room.Seat].Player.Team == 2; });

            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 9, host.Setup, startPaused: true);
            using var routes = new Spacewars.Presentation.UnityHostRouteService();
            void Tick() { Pump(); routes.Service(runtime, profile.NavigationRequestsPerFrame); }
            host.Begin(runtime, profile);
            host.MarkHostPrepared();
            Wait(() => { Tick(); return first.Frame != null && second.Frame != null; });
            first.Ready();
            second.Ready();
            Wait(() => { Tick(); return first.Frame.Tick > 0 && second.Frame.Tick == first.Frame.Tick; });
            Assert.That(first.Pause("foundry-2", true), Is.True);
            Wait(() => { Tick(); return first.Frame.Paused && second.Frame.Paused; });
            long frozenTick = first.Frame.Tick;
            host.DropPeerLinkForTests(second.Start.Seat);
            Wait(() => { Tick(); return second.CanReconnect && host.PauseState(clock.Elapsed.TotalSeconds).Waiting.Length == 1; });
            Assert.That(second.Failure, Is.EqualTo("Ждём хоста"));
            Assert.That(host.PauseState(clock.Elapsed.TotalSeconds).Waiting[0].Names, Is.EqualTo(new[] { "Second guest" }));
            Assert.That(first.CanReconnect, Is.False);
            host.DropPeerLinkForTests(first.Start.Seat);
            Wait(() => { Tick(); return first.CanCommunicateWhileWaiting && second.CanCommunicateWhileWaiting &&
                host.PauseState(clock.Elapsed.TotalSeconds).Waiting.Length == 2; });
            var waiting = host.PauseState(clock.Elapsed.TotalSeconds).Waiting;
            Assert.That(waiting.Single(device => device.Names.Contains("First guest")).Elapsed,
                Is.LessThan(waiting.Single(device => device.Names.Contains("Second guest")).Elapsed));

            Assert.That(waiting[0].Names[0], Is.EqualTo("Second guest"));
            Assert.That(waiting[0].FirstColor, Is.EqualTo(own.Player.Color));

            Assert.That(first.Chat(9, 1, 1, "Wrong team"), Is.False);
            Assert.That(first.Chat(9, 1, 2, "Only the allied guest"), Is.True);
            LanChatLine seen = null;
            Wait(() => { Tick(); seen = second.DrainChat().SingleOrDefault(); return seen != null; });
            Assert.That(seen.Text, Is.EqualTo("Only the allied guest"));
            Assert.That(host.DrainChat(), Is.Empty);
            var point = new NavPoint(3, 4);
            Assert.That(first.Submit(new PlayableCommand(9, 1, "foundry-2", PlayableCommandKind.SignalDefend,
                Array.Empty<int>(), point)).Accepted, Is.True);
            Wait(() => { Tick(); return second.DirectSignals(2, frozenTick, 300).Any(); });
            Assert.That(second.DirectSignals(1, frozenTick, 300), Is.Empty);
            Assert.That(second.DirectSignals(2, frozenTick, 300).Single().Point, Is.EqualTo(point));
            Assert.That(runtime.Latest.Tick, Is.EqualTo(frozenTick));

            using (var replacement = new LanRoomHost(listing.Version, listing.Name, listing.Map, 4, setup))
            {
                using var reused = LanRoomConnection.Connect(new IPEndPoint(endpoint.Address, replacement.PortForTests));
                Assert.That(reused.TrySend(LanPacket.Encode(LanMessage.Resume, new LanHello
                {
                    RoomId = listing.RoomId, Version = listing.Version, Generation = first.Start.Generation,
                    ResumeSecret = first.Room.ResumeSecret
                })), Is.True);
                LanRejection denied = null;
                Wait(() =>
                {
                    replacement.Pump(clock.Elapsed.TotalSeconds);
                    reused.Pump(packet =>
                    {
                        if (LanPacket.Kind(packet) == LanMessage.Reject)
                            denied = LanPacket.Decode<LanRejection>(packet);
                    });
                    return denied != null;
                });
                Assert.That(replacement.Started, Is.False);
                Assert.That(first.CanReconnect && second.CanReconnect, Is.True);
            }

            Assert.That(first.Reconnect(), Is.True);
            Assert.That(second.Reconnect(), Is.True);
            Wait(() => { Tick(); return !host.MissingGuest && second.Frame.Signals.Any(signal => signal.Point.Equals(point)); });
            Assert.That(second.DrainChat(), Is.Empty);
            Assert.That(second.Frame.Signals.Count(signal => signal.Point.Equals(point)), Is.EqualTo(1));
            host.Dispose();
            Wait(() =>
            {
                first.Pump();
                second.Pump();
                return first.Failure != null && second.Failure != null;
            });
            Assert.That(first.Failure, Is.EqualTo("Хост закрыл комнату."));
            Assert.That(second.Failure, Is.EqualTo(first.Failure));
            Assert.That(first.CanReconnect || second.CanReconnect, Is.False);
        }

        [Test]
        public void VisibleCombatAndPrivateBuildingStateSurvivePacketRoundTrip()
        {
            var rocket = new PlayableEntitySnapshot(42, PlayableOwner.Enemy, PlayableEntityKind.Shkval, new NavPoint(1, 2),
                75, false, 0, 0, 0, shkvalCells: new ShkvalCellsSnapshot(new[]{1d, 2d, 3d, 4d}));
            var received = LanPacket.Decode<PlayableEntitySnapshot>(LanPacket.Encode(LanMessage.Frame, rocket));
            Assert.That(Enumerable.Range(0, 4).Select(received.ShkvalCells.Remaining), Is.EqualTo(new[]{1d, 2d, 3d, 4d}));
            var lifecycle = new PlayableBuildingLifecycleSnapshot(false, .2, true, true, 2, 9, "selling", "repairing", 0, 15, false);
            var state = LanPacket.Decode<PlayableBuildingLifecycleSnapshot>(LanPacket.Encode(LanMessage.Frame, lifecycle));
            Assert.That(state.WaitingForCredits, Is.True);
            Assert.That(state.SaleBlockedReason, Is.EqualTo("selling"));
            Assert.That(state.RepairBlockedReason, Is.EqualTo("repairing"));
        }

        private static void Wait(Func<bool> ready, double seconds = 5, string step = "LAN operation")
        {
            var timeout = Stopwatch.StartNew();
            while (!ready())
            {
                Assert.That(timeout.Elapsed.TotalSeconds, Is.LessThan(seconds), step + " timed out.");
                Thread.Sleep(5);
            }
        }
    }
}
