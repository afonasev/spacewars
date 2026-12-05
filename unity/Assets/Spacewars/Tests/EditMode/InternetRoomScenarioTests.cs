using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class InternetRoomScenarioTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void FullRoomAdmitsAViewerOverTheOrdinaryInternetConnection(bool relay)
        {
            var service = LocalService(relay);
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            string name = "Spectators " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("Viewer QA", name, "Moss", setup.Participants.Count, setup, service: service, password: "pass");
            var clock = Stopwatch.StartNew();
            Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); return host.Published; }, "room published");
            var room = service.List(CancellationToken.None).GetAwaiter().GetResult().Single(item => item.Name == name);
            Assert.AreEqual(0, room.Free);
            Assert.True(room.SpectatorSpace);
            using var viewer = new LanRoomGuest(null, room.RoomId, room.Version, "Viewer", service, "pass");
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); viewer.Pump(); }
            Wait(() => { Pump(); return viewer.Room != null; }, "viewer admitted");
            Assert.AreEqual(relay ? "relay" : "direct", viewer.TransportPath);
            var row = viewer.Room.Roster.Single(item => item.LocalControl == 0);
            Assert.AreEqual(0, row.Player.Team);
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap());
            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 31, host.Setup, startPaused: true);
            using var routes = new UnityHostRouteService();
            host.Begin(runtime, profile);
            host.MarkHostPrepared();
            void Advance() { Pump(); routes.Service(runtime, profile.NavigationRequestsPerFrame); }
            Wait(() => { Advance(); return viewer.ObserverFrame?.Overview.Tick > 0; }, "live spectator frame");
            viewer.Ready();
            Wait(() => { Advance(); return viewer.InternetCommunicationsReady; }, "viewer chat ready");
            Assert.True(viewer.Chat(31, -row.Id - 1, -2, "hello viewers"));
            Wait(() => { Advance(); return viewer.DrainChat().Any(line => line.Text == "hello viewers"); }, "viewer chat delivered");
            Assert.False(host.DrainChat().Any(line => line.Text == "hello viewers"));
        }

        [TestCase(false, "direct")]
        [TestCase(true, "relay")]
        public void InternetGuestStartsWithReplayAccessAndNoLanEndpoint(bool blockDirect, string path)
        {
            var service = LocalService(blockDirect);
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            string name = "Split start " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("Split start QA", name, "Moss", 4, setup, service: service);
            Assert.IsNull(host.EditLocal(new LanSeatRequest
                { Operation = LanSeatOperation.Add, LocalControl = 1, Name = "Second local player" }));
            var clock = Stopwatch.StartNew();
            Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); return host.Published; }, "published room");
            var listing = service.List(CancellationToken.None).GetAwaiter().GetResult().Single(room => room.Name == name);
            using var guest = new LanRoomGuest(null, listing.RoomId, listing.Version, "Guest", service);
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); guest.Pump(); }
            Wait(() => { Pump(); return guest.Room?.Roster.Length == 3; }, "two host players and one guest");
            Assert.That(guest.TransportPath, Is.EqualTo(path));

            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap());
            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 31, host.Setup, startPaused: true);
            using var routes = new UnityHostRouteService();
            var replay = host.PrepareReplay(Guid.NewGuid(), null);
            host.Begin(runtime, profile);
            host.MarkHostPrepared();

            void Advance() { Pump(); routes.Service(runtime, profile.NavigationRequestsPerFrame); }
            Wait(() => { Advance(); return guest.Start != null; }, "received start before reporting readiness");
            Assert.That(host.LocalSeats.Length, Is.EqualTo(2));
            Assert.That(guest.Start.Seats.Length, Is.EqualTo(1));
            Assert.That(guest.Start.ReplayId, Is.EqualTo(replay.Id));
            Assert.That(InternetRoomService.IsPin(guest.Start.ReplayToken), Is.True);
            Assert.That(guest.ReplayAddress, Is.Null, "Internet replay tickets use the archive service.");

            Wait(() => { Advance(); return guest.Frame != null; }, "received initial frame");
            Assert.That(host.Started, Is.False);
            guest.Ready();
            Wait(() => { Advance(); return host.Started && guest.Frame.Tick > 0; }, "match advanced");
        }

        [TestCase(false, "direct")]
        [TestCase(true, "relay")]
        public void LobbyCountdownArrivesOverInternetRoomLink(bool blockDirect, string path)
        {
            var service = LocalService(blockDirect);
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            string name = "Countdown " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("Countdown QA", name, "Map", 2, setup, service: service);
            var clock = Stopwatch.StartNew();
            Wait(() => { host.Pump(clock.Elapsed.TotalSeconds); return host.Published; }, "published room");
            var listing = service.List(CancellationToken.None).GetAwaiter().GetResult().Single(room => room.Name == name);
            using var guest = new LanRoomGuest(null, listing.RoomId, listing.Version, "Guest", service);
            void Pump() { host.Pump(clock.Elapsed.TotalSeconds); guest.Pump(); }
            Wait(() => { Pump(); return guest.Room != null; }, "joined room");
            Assert.That(guest.TransportPath, Is.EqualTo(path));

            host.RequestStartCountdown(0);
            for (int number = 5; number >= 1; number--)
            {
                LanChatLine line = null;
                Wait(() => { Pump(); line = guest.DrainChat().SingleOrDefault(); return line != null; }, "countdown chat");
                Assert.That(line.Text, Is.EqualTo(number.ToString()));
                Assert.That(line.Seat, Is.EqualTo(LanChatLine.SystemSeat));
                Assert.That(host.DrainChat().Single().Text, Is.EqualTo(line.Text));
                Assert.That(guest.Start, Is.Null);
                Assert.That(host.AdvanceStartCountdown(6 - number), Is.EqualTo(number == 1));
            }
        }

        [TestCase(false, "direct")]
        [TestCase(true, "relay")]
        public void RoomRecoversSameSplitSeatsAndRunsNextMatch(bool blockDirect, string path)
        {
            var service = LocalService(blockDirect);
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap(), "Internet recovery fixture");
            string name = "Recovery " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("Internet QA", name, "Moss", 4, setup, service: service);
            using var routes = new UnityHostRouteService();
            var clock = Stopwatch.StartNew();
            double Now() => clock.Elapsed.TotalSeconds;
            void Host() => host.Pump(Now());
            LanAnnouncement Listing(string map, int free)
            {
                Task<LanAnnouncement[]> search = null;
                LanAnnouncement match = null;
                Wait(() =>
                {
                    Host();
                    search ??= service.List(CancellationToken.None);
                    if (!search.IsCompleted) return false;
                    match = search.GetAwaiter().GetResult().SingleOrDefault(room => room.Name == name &&
                        room.Map == map && room.Free == free);
                    search = null;
                    return match != null;
                }, "listed room");
                return match;
            }

            var listing = Listing("Moss", 3);
            using (var wrong = new LanRoomGuest(null, listing.RoomId, "older build", "Old", service))
            {
                Wait(() => { Host(); wrong.Pump(); return wrong.Failure != null; }, "version rejected");
                StringAssert.Contains("older build", wrong.Failure);
                StringAssert.Contains(listing.Version, wrong.Failure);
            }
            Assert.That(host.ChangeMap("moss", "Moss revised", 4, _ => { }), Is.True);
            Assert.That(Listing("Moss revised", 3).RoomId, Is.EqualTo(listing.RoomId));
            using var first = new LanRoomGuest(null, listing.RoomId, listing.Version, "First", service);
            Wait(() => { Host(); first.Pump(); return first.Room != null; }, "first guest");
            Assert.That(first.TransportPath, Is.EqualTo(path));
            using var second = new LanRoomGuest(null, listing.RoomId, listing.Version, "Second", service);

            void Pump()
            {
                Host();
                first.Pump(measureHostPing: true);
                second.Pump();
            }

            Wait(() => { Pump(); return second.Room != null; }, "second guest");
            Assert.That(second.TransportPath, Is.EqualTo(path));
            var other = second.Room.Roster.Single(seat => seat.LocalControl == 0);
            int team = first.Room.Roster.Single(seat => seat.LocalControl == 0).Player.Team;
            Assert.That(second.Edit(new LanSeatRequest { Operation = LanSeatOperation.Edit,
                Id = other.Id, Team = team, Color = other.Player.Color }), Is.True);
            Assert.That(first.Edit(new LanSeatRequest { Operation = LanSeatOperation.Add,
                LocalControl = 1, Name = "Split seat" }), Is.True);
            Wait(() =>
            {
                Pump();
                return first.Room.Roster.Length == 4 && second.Room.Roster.Single(seat => seat.LocalControl == 0).Player.Team == team;
            }, "split roster and alliance");
            Assert.That(Listing("Moss revised", 0).RoomId, Is.EqualTo(listing.RoomId));
            Wait(() =>
            {
                Pump();
                return first.InternetCommunicationsReady && second.InternetCommunicationsReady;
            }, "separate communication connections");

            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 71, host.Setup, startPaused: true);
            void Tick(PlayableRuntime game)
            {
                Pump();
                routes.Service(game, profile.NavigationRequestsPerFrame);
            }

            host.Begin(runtime, profile);
            host.MarkHostPrepared();
            Wait(() => { Tick(runtime); return first.Frame != null && second.Frame != null; }, "both first frames");
            int[] seats = first.Start.Seats.ToArray();
            string membership = first.Room.ResumeSecret;
            Assert.That(seats.Length, Is.EqualTo(2));
            string FirstOwner() => LanRoomHost.OwnerId(seats[0]);
            string SecondOwner() => LanRoomHost.OwnerId(second.Start.Seat);
            first.Ready();
            second.Ready();
            Wait(() => { Tick(runtime); return first.Frame.Tick > 0 && second.Frame.Tick > 0; }, "battle admission");
            Wait(() => { Tick(runtime); return first.HostPingMilliseconds.HasValue; }, "RTT from the match host");
            Assert.That(second.HostPingMilliseconds, Is.Null, "The second guest has not enabled measurement");
            Assert.That(service.List(CancellationToken.None).GetAwaiter().GetResult().Any(room => room.RoomId == listing.RoomId),
                Is.False, "A running battle is absent from join listings");

            Assert.That(first.Pause(LanRoomHost.OwnerId(seats[1]), true), Is.True);
            Wait(() => { Tick(runtime); return first.Frame.Paused && second.Frame.Paused &&
                first.PauseState?.Author == "Split seat"; }, "manual pause requested by split seat");
            long frozen = first.Frame.Tick;
            int explorer = first.Frame.Entities.Single(entity => entity.Owner == first.Frame.Owner).Id;
            var position = first.Frame.Entities.Single(entity => entity.Id == explorer).Position;
            Assert.That(first.Submit(new PlayableCommand(71, 1, FirstOwner(), PlayableCommandKind.Move,
                new[] { explorer }, new NavPoint(position.X + 3, position.Z))).Accepted, Is.True);
            Wait(() => { Tick(runtime); return first.DrainReceipts().Any(receipt => receipt.Sequence == 1 &&
                receipt.Status == PlayableCommandStatus.Rejected); }, "paused order rejected");

            first.DropLinkForTests();
            Assert.That(first.HostPingMilliseconds, Is.Null, "The closed link invalidates the old sample");
            Wait(() => { Tick(runtime); return host.MissingGuest && first.CanReconnect; }, "guest link loss");
            Assert.That(host.PauseState(Now()).Waiting.Single().Names, Is.EqualTo(new[] { "First", "Split seat" }));
            Assert.That(host.Exclude(seats[0].ToString(), Now()), Is.False);
            Wait(() => { Tick(runtime); return host.PauseState(Now()).Waiting.Single().Elapsed > 30; },
                "host keeps both guest seats after 30 seconds", 35);
            Assert.That(first.Reconnect(), Is.True);
            Wait(() => { Tick(runtime); return !host.MissingGuest && first.LostAt == null; }, "return after threshold");
            Assert.That(first.TransportPath, Is.EqualTo(path));
            Assert.That(first.Start.Seats, Is.EqualTo(seats));
            Assert.That(first.Room.ResumeSecret, Is.EqualTo(membership));
            Assert.That(first.Frame.Tick, Is.EqualTo(frozen));
            Assert.That(first.Frame.Entities.Single(entity => entity.Id == explorer).Position, Is.EqualTo(position));
            Assert.That(first.Frame.Paused, Is.True);
            Wait(() => { Tick(runtime); return first.HostPingMilliseconds.HasValue; }, "fresh RTT while manually paused");
            Assert.That(second.Pause(SecondOwner(), false), Is.True);
            Wait(() => { Tick(runtime); return first.Frame.Tick > frozen && !first.Frame.Paused; }, "other guest resumes");

            host.SuspendInternetForEvidence(true);
            Wait(() => { Tick(runtime); return first.CanCommunicateWhileWaiting && second.CanCommunicateWhileWaiting; },
                "only the host disconnected");
            long offlineTick = runtime.OfflineFrame.Tick;
            Assert.That(first.Chat(71, seats[0], team, "private while the host is offline"), Is.True);
            LanChatLine received = null;
            Wait(() =>
            {
                Tick(runtime);
                received = second.DrainChat().SingleOrDefault();
                return received != null;
            }, "independent private chat");
            Assert.That(received.Text, Is.EqualTo("private while the host is offline"));
            var point = new NavPoint(3, 4);
            Assert.That(first.Submit(new PlayableCommand(71, 2, FirstOwner(), PlayableCommandKind.SignalDefend,
                Array.Empty<int>(), point)).Accepted, Is.True);
            Wait(() => { Tick(runtime); return second.InternetSignals(71, team, offlineTick).Length == 1; },
                "independent allied signal");
            Assert.That(second.InternetSignals(71, team, offlineTick).Single().Point, Is.EqualTo(point));
            Assert.That(second.InternetSignals(71, 1, offlineTick), Is.Empty);
            Assert.That(runtime.OfflineFrame.Tick, Is.EqualTo(offlineTick));
            Assert.That(host.DrainChat(), Is.Empty);

            var returned = Stopwatch.StartNew();
            host.SuspendInternetForEvidence(false);
            Wait(() => { Tick(runtime); return host.Published; }, "live host republishes");
            Assert.That(first.Reconnect(), Is.True);
            Assert.That(second.Reconnect(), Is.True);
            Wait(() => { Tick(runtime); return first.LostAt == null && second.LostAt == null && !host.MissingGuest; },
                "both guests return to the live host");
            TestContext.WriteLine($"path={path}, profile={profile.ProfileId}@{profile.Revision}, map={profile.AuthoredMap.Id}, " +
                $"seed={runtime.Latest.Seed}, seats={string.Join(",", seats)}, returnMs={returned.Elapsed.TotalMilliseconds:F1}, " +
                $"sentBytes={host.TransportSentBytes}, receivedBytes={host.TransportReceivedBytes}");
            Assert.That(second.InternetSignals(71, team, offlineTick).Length, Is.EqualTo(1));

            first.DropLinkForTests();
            Wait(() => { Tick(runtime); return host.MissingGuest && first.CanReconnect; }, "guest lost again");
            Wait(() => { Tick(runtime); return host.PauseState(Now()).Waiting.Single().Elapsed > 30; },
                "exclusion window opens after 30 seconds", 35);
            Assert.That(host.Exclude(seats[0].ToString(), Now()), Is.True);
            Wait(() => { Tick(runtime); return seats.All(seat => runtime.OfflineFrame.EliminatedOwners.Contains(LanRoomHost.OwnerId(seat))); },
                "all seats on the lost device excluded");
            Assert.That(first.Reconnect(), Is.True);
            Wait(() => { Tick(runtime); return first.Failure == "Место возврата недоступно."; }, "excluded guest cannot recover");
            Assert.That(second.Surrender(SecondOwner()), Is.True);
            Wait(() => { Tick(runtime); return second.Result != null; }, "ordinary match result");
            Assert.That(runtime.Result.Facts.Where(fact => fact.Kind == MatchFactKind.PlayerDisconnected)
                .Select(fact => fact.Tick).Distinct().Count(), Is.EqualTo(1));
            var departures = second.DrainChat().Where(line => line.DepartedSeat.HasValue).ToArray();
            Assert.That(departures.Select(line => line.DepartedSeat.Value), Is.EqualTo(seats.Append(second.Start.Seat)));
            Assert.That(departures.Select(line => line.Name),
                Is.EqualTo(seats.Append(second.Start.Seat).Select(runtime.LobbyConfiguration.ParticipantName)));
            Assert.That(second.Return(), Is.True);
            Wait(() => { Tick(runtime); return host.ReturnRequested; }, "guest returns to room");
            runtime.RequestStop();
            Wait(() => runtime.IsStopped, "old authority stops");
            host.ReturnToLobby();
            Wait(() => { Pump(); return second.Start == null; }, "same room after result");
            Assert.That(Listing("Moss revised", 2).RoomId, Is.EqualTo(listing.RoomId));

            using var next = PlayableRuntime.CreateLobbyMatch(profile, 72, host.Setup, startPaused: true);
            host.Begin(next, profile);
            host.MarkHostPrepared();
            Wait(() => { Tick(next); return second.Start?.Generation == 72 && second.Frame != null; }, "next generation");
            second.Ready();
            Wait(() => { Tick(next); return second.Frame.Tick > 0; }, "next match advances");
            second.DrainChat();
            second.Chat(71, second.Start.Seat, -1, "stale");
            second.Chat(72, second.Start.Seat, -1, "next match");
            LanChatLine[] nextLines = Array.Empty<LanChatLine>();
            Wait(() => { Tick(next); nextLines = host.DrainChat(); return nextLines.Length > 0; }, "new chat reaches host");
            Assert.That(nextLines.Select(line => line.Text), Is.EqualTo(new[] { "next match" }));
            Assert.That(second.InternetSignals(72, team, 0), Is.Empty);
            host.Dispose();
            Wait(() => { second.Pump(); return second.Failure == "Хост закрыл комнату."; }, "explicit close reaches the guest");
            Assert.That(second.CanReconnect, Is.False);
        }

        [Test]
        public void DirectAndRelayPreserveAuthoritativeMatchWithSameSeed()
        {
            var direct = PlayComparison(blockDirect: false, expectedPath: "direct");
            var relay = PlayComparison(blockDirect: true, expectedPath: "relay");

            Assert.That(relay, Is.EqualTo(direct), "authority checkpoint, roster, debit and outcome");
        }

        private static string PlayComparison(bool blockDirect, string expectedPath)
        {
            const int seed = 7;
            const long generation = 81, checkpointTick = 120;
            var service = LocalService(blockDirect);
            var setup = new NativeLobbyConfiguration { MossHighland = true, NetworkRoom = true,
                HasExplicitSeed = true, ExplicitSeed = seed, Domination = false };
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(1, setup.Participants.Count - 1);
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap(), "Transport comparison fixture");
            string name = "Transport " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("Internet QA", name, "Moss", 4, setup, service: service);
            using var routes = new UnityHostRouteService();
            var clock = Stopwatch.StartNew();
            Task<LanAnnouncement[]> search = null;
            LanAnnouncement listing = null;
            Wait(() =>
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                search ??= service.List(CancellationToken.None);
                if (!search.IsCompleted) return false;
                listing = search.GetAwaiter().GetResult().SingleOrDefault(room => room.Name == name);
                search = null;
                return listing != null;
            }, "room listed");

            using var guest = new LanRoomGuest(null, listing.RoomId, listing.Version, "Guest", service);
            void Pump()
            {
                host.Pump(clock.Elapsed.TotalSeconds);
                guest.Pump();
            }
            Wait(() => { Pump(); return guest.Room != null; }, "same room joined");
            Assert.That(guest.RoomId, Is.EqualTo(listing.RoomId));
            Assert.That(guest.TransportPath, Is.EqualTo(expectedPath));
            Assert.That(host.TransportPaths, Is.EqualTo(expectedPath));

            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, generation, host.Setup, startPaused: true);
            void Advance()
            {
                Pump();
                routes.Service(runtime, profile.NavigationRequestsPerFrame);
                if (guest.Frame != null)
                    guest.PlanRoutes(_ => guest.Frame.Materialize(profile, Array.Empty<OfflineParticipant>()));
            }
            host.Begin(runtime, profile);
            host.MarkHostPrepared();
            Wait(() => { Advance(); return guest.Frame != null; }, "guest receives initial frame");
            Assert.That(guest.Frame.Tick, Is.Zero);
            var roster = host.Setup.Participants.Select(LanStartSeat.From).ToArray();
            Assert.That(roster.Length, Is.EqualTo(2));
            Assert.That(roster.Select(player => player.Team).Distinct().Count(), Is.EqualTo(2));
            Assert.That(LanJson.Write(guest.Start.Roster), Is.EqualTo(LanJson.Write(roster)));
            Assert.That(runtime.Latest.Seed, Is.EqualTo(seed));

            var start = guest.Frame.Materialize(profile, Array.Empty<OfflineParticipant>());
            var scout = start.Entities.Single(entity => entity.Owner == start.Owner);
            var hq = start.Buildings.Single(building => building.Owner == start.Owner && building.Kind == PlayableBuildingKind.Headquarters);
            var goal = new NavPoint(scout.Position.X + 4, scout.Position.Z);
            string owner = start.OwnerId;
            guest.Ready();
            Wait(() => { Advance(); return guest.Frame.Tick > 0 && !guest.Frame.Paused; }, "guest admitted");

            long Send(PlayableCommand command)
            {
                Assert.That(guest.Submit(command).Accepted, Is.True);
                PlayableCommandReceipt receipt = null;
                Wait(() =>
                {
                    Advance();
                    receipt = guest.DrainReceipts().SingleOrDefault(row => row.Sequence == command.Sequence && row.OwnerId == owner);
                    return receipt != null;
                }, command.Kind.ToString());
                Assert.That(receipt.Status, Is.EqualTo(PlayableCommandStatus.Applied));
                return receipt.AppliedTick;
            }
            long buildTick = Send(new PlayableCommand(generation, 1, owner, PlayableCommandKind.BuildAt, Array.Empty<int>(),
                siteId: hq.SiteId, slotId: 2, parentId: hq.Id, buildingKind: PlayableBuildingKind.Hangar));
            long moveTick = Send(new PlayableCommand(generation, 2, owner, PlayableCommandKind.Move, new[] { scout.Id }, goal));

            PlayableSnapshot checkpoint = null;
            Wait(() =>
            {
                Advance();
                var frame = runtime.OfflineFrame;
                if (frame.Tick < checkpointTick) return false;
                checkpoint = frame.Tick == checkpointTick ? frame.Views[owner] : frame.PreviousView(owner);
                return true;
            }, "authority reaches the fixed checkpoint");
            Assert.That(checkpoint?.Tick, Is.EqualTo(checkpointTick));
            var arrived = checkpoint.Entities.Single(entity => entity.Id == scout.Id);
            Assert.That(arrived.Position, Is.Not.EqualTo(scout.Position));
            Assert.That(arrived.NavigationOutcome, Is.EqualTo(NavigationOutcome.Arrived));
            Assert.That(LayeredNavigationProvider.Distance(arrived.Position, goal), Is.LessThanOrEqualTo(profile.Navigation.ArrivalTolerance));
            Assert.That(checkpoint.Buildings.Count(building => building.Owner == start.Owner && building.Kind == PlayableBuildingKind.Hangar),
                Is.EqualTo(1));
            double balanceDebit = start.ExactCredits + checkpoint.SettledIncome - start.SettledIncome - checkpoint.ExactCredits;

            host.SetLocalPause(0, true, clock.Elapsed.TotalSeconds);
            Wait(() =>
            {
                Advance();
                var frame = runtime.OfflineFrame.Views[owner];
                return frame.Paused && guest.Frame.Paused && guest.Frame.Tick == frame.Tick;
            }, "guest receives the same frozen authority tick");
            var frozen = runtime.OfflineFrame.Views[owner];
            Assert.That(guest.Frame.ExactCredits, Is.EqualTo(frozen.ExactCredits));
            Assert.That(guest.Frame.Entities.Single(entity => entity.Id == scout.Id).Position, Is.EqualTo(arrived.Position));
            Assert.That(guest.Frame.Entities.Single(entity => entity.Id == scout.Id).Position,
                Is.EqualTo(frozen.Entities.Single(entity => entity.Id == scout.Id).Position));

            Assert.That(guest.Surrender(owner), Is.True);
            Wait(() => { Advance(); return runtime.Result != null && guest.Result != null; }, "authoritative result reaches guest");
            var result = runtime.Result;
            Assert.That(result.Seed, Is.EqualTo(seed));
            Assert.That(result.Tick, Is.EqualTo(frozen.Tick));
            Assert.That(guest.Result.Tick, Is.EqualTo(result.Tick));
            var departures = guest.DrainChat().Where(line => line.DepartedSeat.HasValue).ToArray();
            Assert.That(departures.Select(line => line.DepartedSeat.Value), Is.EqualTo(new[] { guest.Start.Seat }));
            Assert.That(departures.Single().Seat, Is.EqualTo(LanChatLine.SystemSeat));
            Assert.That(result.WinnerTeam, Is.EqualTo(roster[0].Team));
            Assert.That(result.VictoryReason, Is.EqualTo(MatchVictoryReason.Surrender));
            Assert.That(guest.Result.WinnerTeam, Is.EqualTo(result.WinnerTeam));
            Assert.That(guest.Result.VictoryReason, Is.EqualTo(result.VictoryReason));
            Assert.That(result.Players.Select(player => (player.Slot, player.Id, player.Team, player.IsAi)),
                Is.EqualTo(roster.Select((player, seat) => (seat, LanRoomHost.OwnerId(seat), player.Team, !player.Human))));
            var guestResult = guest.Result.Materialize(profile, runtime.LobbyConfiguration);
            Assert.That(guestResult.Players.Select(player => (player.Name, player.Team)),
                Is.EqualTo(roster.Select(player => (player.Name, player.Team))));
            var order = result.Facts.Single(fact => fact.Owner == start.Owner && fact.Kind == MatchFactKind.BuildingOrdered &&
                fact.EntityKind == (int)PlayableBuildingKind.Hangar);
            Assert.That(order.Tick, Is.EqualTo(buildTick));
            Assert.That(order.Value, Is.EqualTo(profile.HangarCreditCost));
            // Income and the projected balance accumulate fractional credits in double precision.
            Assert.That(balanceDebit, Is.EqualTo(order.Value).Within(1e-10));

            var state = new
            {
                Tick = checkpoint.Tick, StartPosition = scout.Position, EndPosition = arrived.Position,
                CreditsBefore = start.Credits, CreditsAfter = checkpoint.Credits, Spent = order.Value,
                Roster = roster, result.WinnerTeam, result.VictoryReason
            };
            string checkpointRecord = LanJson.Write(state);
            TestContext.WriteLine(LanJson.Write(new
            {
                Path = expectedPath, Seed = seed, profile.ProfileId, profile.Revision, Map = profile.AuthoredMap.Id,
                BuildTick = buildTick, MoveTick = moveTick, ResultTick = result.Tick, BalanceDebit = balanceDebit,
                ExactCreditsBefore = start.ExactCredits, ExactCreditsAfter = checkpoint.ExactCredits,
                HostSentBytes = host.TransportSentBytes, HostReceivedBytes = host.TransportReceivedBytes, State = state
            }));
            return checkpointRecord;
        }

        private static InternetRoomService LocalService(bool blockDirect)
        {
            string url = Environment.GetEnvironmentVariable("SPACEWARS_QA_INTERNET_URL");
            string pin = Environment.GetEnvironmentVariable("SPACEWARS_QA_INTERNET_PIN");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !InternetRoomService.IsPin(pin))
                Assert.Ignore("The local TLS directory fixture is unavailable.");
            return new InternetRoomService(endpoint, pin, blockDirect: blockDirect);
        }

        private static void Wait(Func<bool> condition, string step, double timeout = 12)
        {
            var stopwatch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.That(stopwatch.Elapsed.TotalSeconds, Is.LessThan(timeout), step);
                Thread.Sleep(4);
            }
        }
    }
}
