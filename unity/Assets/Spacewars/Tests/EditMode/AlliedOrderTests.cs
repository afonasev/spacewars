using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class AlliedOrderTests
    {
        private const long Generation = 79;

        private static PlayableCommand AtSequence(PlayableCommand intent, long sequence)
        {
            var wire = LanCommand.From(intent, 0);
            wire.Sequence = sequence;
            return wire.Decode(intent.PlayerId).AsHuman();
        }

        [Test]
        public void AlliedOrderIsTeamPrivateAndSurvivesRestoreAndTransfer()
        {
            var config = OfflineParticipantAuthorityTests.Config(count: 6);
            var human = config.Roster[0].Id;
            var teammate = config.Roster[2].Id;
            var opponent = config.Roster[1].Id;
            var bot = (PlayableOwner)4;
            var botId = config.Roster[(int)bot].Id;
            var authority = new OfflineParticipantAuthority(config, Generation);
            OfflineParticipantAuthority restored = null;
            try
            {
                var spawn = authority.View(botId).Entities.Single(u => u.Owner == bot).Position;
                var firstPoint = new NavPoint(spawn.X + 1, spawn.Z);
                var issue = PlayableAlliedOrder.Issue(Generation, human, TeamSignalKind.Defend, bot,
                    AlliedOrderForces.All, AlliedDefenseDuration.ThreeMinutes, firstPoint);
                var issued = authority.Apply(AtSequence(issue, 1));
                Assert.AreEqual(PlayableCommandStatus.Applied, issued.Status, issued.Message);
                var order = authority.View(human).AlliedOrders.Single();
                Assert.AreEqual(firstPoint, order.Point);
                Assert.AreEqual(order.Id, authority.View(teammate).AlliedOrders.Single().Id);
                Assert.IsEmpty(authority.View(opponent).AlliedOrders);
                Assert.IsEmpty(authority.View(botId).AlliedOrders);
                var frame = LanJson.Read<LanOwnerFrame>(LanJson.Write(LanOwnerFrame.Project(authority.View(teammate))));
                var remote = frame.Materialize(config.Profile, config.Roster.ToArray());
                Assert.AreEqual(order.Id, remote.AlliedOrders.Single().Id);
                Assert.AreEqual(order.Point, remote.AlliedOrders.Single().Point);
                Assert.AreEqual(PlayableCommandStatus.InvalidTarget, authority.Apply(AtSequence(
                    PlayableAlliedOrder.Edit(Generation, opponent, order.Id, null), 1)).Status);

                restored = OfflineParticipantAuthority.Restore(authority.CaptureBytes(), config);
                Assert.AreEqual(order.Id, restored.View(human).AlliedOrders.Single().Id);
                var rejected = PlayableAlliedOrder.Edit(Generation, teammate, order.Id,
                    new NavPoint(double.MaxValue, double.MaxValue));
                Assert.AreEqual(PlayableCommandStatus.InvalidTarget, restored.Apply(AtSequence(rejected, 1)).Status);
                Assert.AreEqual(order.Id, restored.View(human).AlliedOrders.Single().Id);

                var target = new NavPoint(spawn.X + 2, spawn.Z);
                var transfer = restored.Apply(AtSequence(PlayableAlliedOrder.Edit(Generation, teammate, order.Id, target), 2));
                Assert.AreEqual(PlayableCommandStatus.Applied, transfer.Status, transfer.Message);
                var transferred = restored.View(human).AlliedOrders.Single();
                Assert.AreNotEqual(order.Id, transferred.Id);
                Assert.AreEqual(target, transferred.Point);
                Assert.AreEqual(AlliedDefenseDuration.ThreeMinutes, transferred.Duration);
                var cancel = restored.Apply(AtSequence(PlayableAlliedOrder.Edit(Generation, teammate, transferred.Id, null), 3));
                Assert.AreEqual(PlayableCommandStatus.Applied, cancel.Status, cancel.Message);
                Assert.IsEmpty(restored.View(human).AlliedOrders);
            }
            finally
            {
                restored?.Domain.DestroyOwnedNavigation();
                authority.Domain.DestroyOwnedNavigation();
            }
        }

        [Test]
        public void MainArmyCanTakeOverAFreeGroupWhenNoOtherFightersExist()
        {
            var config = OfflineParticipantAuthorityTests.Config(count: 6);
            var human = config.Roster[0].Id;
            var bot = (PlayableOwner)4;
            var authority = new OfflineParticipantAuthority(config, Generation);
            try
            {
                var spawn = authority.View(config.Roster[(int)bot].Id).Entities.Single(u => u.Owner == bot).Position;
                var first = PlayableAlliedOrder.Issue(Generation, human, TeamSignalKind.Attack, bot,
                    AlliedOrderForces.FreeGroup, AlliedDefenseDuration.Permanent, new NavPoint(spawn.X + 1, spawn.Z));
                Assert.AreEqual(PlayableCommandStatus.Applied, authority.Apply(AtSequence(first, 1)).Status);
                var second = PlayableAlliedOrder.Issue(Generation, human, TeamSignalKind.Defend, bot,
                    AlliedOrderForces.MainArmy, AlliedDefenseDuration.Permanent, new NavPoint(spawn.X + 2, spawn.Z));
                Assert.AreEqual(PlayableCommandStatus.Applied, authority.Apply(AtSequence(second, 2)).Status);
                Assert.AreEqual(AlliedOrderForces.MainArmy, authority.View(human).AlliedOrders.Single().Forces);
            }
            finally { authority.Domain.DestroyOwnedNavigation(); }
        }

        [Test]
        public void AttackInAnEmptyAreaCompletesAfterThirtyGameSeconds()
        {
            var config = OfflineParticipantAuthorityTests.Config(count: 6);
            var human = config.Roster[0].Id;
            var bot = (PlayableOwner)4;
            var authority = new OfflineParticipantAuthority(config, Generation);
            try
            {
                var spawn = authority.View(config.Roster[(int)bot].Id).Entities.Single(u => u.Owner == bot).Position;
                var point = new NavPoint(spawn.X + 1, spawn.Z);
                var issue = PlayableAlliedOrder.Issue(Generation, human, TeamSignalKind.Attack, bot,
                    AlliedOrderForces.All, AlliedDefenseDuration.Permanent, point);
                var receipt = authority.Apply(AtSequence(issue, 1));
                Assert.AreEqual(PlayableCommandStatus.Applied, receipt.Status, receipt.Message);
                for (int i = 0; i < 180 && !authority.View(human).AlliedOrders.Single().Arrived; i++)
                    OfflineParticipantAuthorityTests.Step(authority, 1);
                var order = authority.View(human).AlliedOrders.Single();
                Assert.True(order.Arrived);
                Assert.AreEqual(authority.Tick + 900, order.Deadline);
                OfflineParticipantAuthorityTests.Step(authority, 899);
                Assert.AreEqual(order.Id, authority.View(human).AlliedOrders.Single().Id);
                OfflineParticipantAuthorityTests.Step(authority, 1);
                Assert.IsEmpty(authority.View(human).AlliedOrders);
                Assert.True(authority.Domain.DrainAlliedOrderLines().Any(line => line.Text == "Приказ выполнен."));
            }
            finally { authority.Domain.DestroyOwnedNavigation(); }
        }

        [Test]
        public void AllBotsFreeGroupAssignsOnceAndCanBeMovedByAnotherAlly()
        {
            var config = OfflineParticipantAuthorityTests.Config(count: 8);
            var authority = new OfflineParticipantAuthority(config, Generation);
            try
            {
                var human = config.Roster[0].Id;
                var teammate = config.Roster[2].Id;
                var bot = (PlayableOwner)4;
                var spawn = authority.View(config.Roster[(int)bot].Id).Entities.Single(u => u.Owner == bot).Position;
                var target = new NavPoint(spawn.X + 1, spawn.Z);
                var issue = PlayableAlliedOrder.Issue(Generation, human, TeamSignalKind.Attack, null,
                    AlliedOrderForces.FreeGroup, AlliedDefenseDuration.Permanent, target);
                var receipt = authority.Apply(AtSequence(issue, 1));
                Assert.AreEqual(PlayableCommandStatus.Applied, receipt.Status, receipt.Message);
                var first = authority.View(human).AlliedOrders.Single();
                Assert.AreEqual(bot, first.Bot);

                var newPoint = new NavPoint(spawn.X + 2, spawn.Z);
                var transfer = authority.Apply(AtSequence(
                    PlayableAlliedOrder.Edit(Generation, teammate, first.Id, newPoint), 1));
                Assert.AreEqual(PlayableCommandStatus.Applied, transfer.Status, transfer.Message);
                var current = authority.View(human).AlliedOrders.Single();
                Assert.AreEqual(bot, current.Bot);
                Assert.AreEqual(first.Forces, current.Forces);
                Assert.AreEqual(newPoint, current.Point);
                Assert.AreNotEqual(first.Id, current.Id);
            }
            finally { authority.Domain.DestroyOwnedNavigation(); }
        }
    }
}
