using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class AlliedOrderLanTests
    {
        [Test]
        public void LanGuestCommandsItsAllyAndReceivesPrivateOrderAndVoice() => GuestOrders(null);

        [Test, Explicit("Uses an isolated TLS room service")]
        public void InternetGuestCommandsItsAllyAndReceivesPrivateOrderAndVoice()
        {
            string address = Environment.GetEnvironmentVariable("SPACEWARS_QA_INTERNET_URL");
            string pin = Environment.GetEnvironmentVariable("SPACEWARS_QA_INTERNET_PIN");
            Assert.That(address, Is.Not.Null.And.Not.Empty);
            Assert.That(pin, Is.Not.Null.And.Not.Empty);
            GuestOrders(new InternetRoomService(new Uri(address), pin));
        }

        private static void GuestOrders(InternetRoomService service)
        {
            var setup = new NativeLobbyConfiguration();
            setup.InitializeParticipants();
            setup.Participants.RemoveRange(2, setup.Participants.Count - 2);
            setup.Participants[0].Human = true;
            setup.Participants[0].Team = 2;
            setup.Participants[1].Human = false;
            setup.Participants[1].Team = 1;

            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(), new MossHighlandMap());
            string name = "Ally orders " + Guid.NewGuid().ToString("N");
            using var host = new LanRoomHost("allied-orders", name, "Moss", 4, setup, service: service);
            var time = Stopwatch.StartNew();
            LanAnnouncement listing;
            if (service != null)
            {
                Wait(() => host.Pump(time.Elapsed.TotalSeconds), () => host.Published, "internet registration");
                listing = service.List(CancellationToken.None).GetAwaiter().GetResult().Single(room => room.Name == name);
            }
            else listing = LanJson.Read<LanAnnouncement>(LanPacket.Text(host.ListingForEvidence));

            using var guest = new LanRoomGuest(new IPEndPoint(IPAddress.Loopback, listing.Port),
                listing.RoomId, listing.Version, "Guest", service);
            void Pump() { host.Pump(time.Elapsed.TotalSeconds); guest.Pump(); }
            Wait(Pump, () => guest.Room?.Roster.Length == 3, "guest roster");
            var guestSeat = guest.Room.Roster[guest.Room.Seat];
            if (guestSeat.Player.Team != 1)
            {
                var edit = new LanSeatRequest { Operation = LanSeatOperation.Edit, Id = guestSeat.Id,
                    Team = 1, Color = guestSeat.Player.Color, Name = guestSeat.Player.Name };
                Assert.True(guest.Edit(edit));
                Wait(Pump, () => guest.Room.Roster.Single(row => row.Id == guestSeat.Id).Player.Team == 1, "guest team");
            }

            using var runtime = PlayableRuntime.CreateLobbyMatch(profile, 31, host.Setup, startPaused: true);
            using var routes = new UnityHostRouteService();
            host.Begin(runtime, profile);
            host.MarkHostPrepared();

            void Advance() { Pump(); routes.Service(runtime, profile.NavigationRequestsPerFrame); }
            Wait(Advance, () => guest.Frame != null, "guest frame");
            guest.Ready();
            Wait(Advance, () => guest.Frame.Tick >= 16, "native match running");
            var bot = runtime.MatchConfiguration.Roster.Single(p => p.Control == OfflineControl.Ai);
            var botView = runtime.ParticipantView(bot.Id);
            var point = botView.Entities.First(unit => unit.Owner == botView.Owner).Position;
            var intent = PlayableAlliedOrder.Issue(31, guest.Frame.OwnerId, TeamSignalKind.Defend, botView.Owner, point);
            var wire = LanCommand.From(intent, guest.Start.Seats[0]);
            wire.Sequence = 1;
            Assert.True(guest.Submit(wire.Decode(intent.PlayerId)).Accepted);
            Wait(Advance, () => guest.Frame.AlliedOrders?.Length == 1, "guest sees the accepted order");
            var order = guest.Frame.AlliedOrders.Single();
            Assert.AreEqual(botView.Owner, order.Bot);
            Assert.AreEqual(point, order.Point);
            Assert.AreEqual(AlliedDefenseDuration.FiveMinutes, order.Duration);
            Assert.That(order.Deadline, Is.GreaterThan(guest.Frame.Tick));
            Assert.IsEmpty(runtime.ParticipantView(runtime.MatchConfiguration.Roster[0].Id).AlliedOrders);

            AiCommunication confirmation = null;
            Wait(Advance, () =>
            {
                confirmation = guest.DrainAiChat().FirstOrDefault(message => message.AlliedOrder);
                return confirmation != null;
            }, "guest receives confirmation");
            Assert.AreEqual(order.Id, confirmation.AlliedOrderId);
            Assert.AreEqual("ally-advance", confirmation.VoiceKey);
            Assert.IsEmpty(runtime.AiCommunications(runtime.MatchConfiguration.Roster[0].Id).Where(message => message.AlliedOrder));
        }

        private static void Wait(Action advance, Func<bool> ready, string phase)
        {
            var time = Stopwatch.StartNew();
            while (time.Elapsed < TimeSpan.FromSeconds(15))
            {
                advance();
                if (ready()) return;
                Thread.Sleep(2);
            }
            Assert.Fail(phase);
        }
    }
}
