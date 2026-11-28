using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class BotBanterTests
    {
        [TestCase(5, 5, false)]
        [TestCase(6, 15, true)]
        [TestCase(6, 16, false)]
        [TestCase(20, 50, true)]
        public void LargeBattleRequiresBothThresholds(int count,int start,bool expected)
        {
            Assert.AreEqual(expected,PlayableDomain.LargeBattle(count,start,PlayableProfile.Default.CopyData()));
        }

        [Test]
        public void EveryCommunicationFieldIsEditable()
        {
            var fields=PlayableProfileMetadata.Fields.Where(f=>f.Path.StartsWith("presentation.aiChat.")).ToArray();
            Assert.AreEqual(22,fields.Length);
            foreach(var field in fields)
            {
                Assert.IsTrue(NativeBalanceFields.LabEditable(field),field.Path);
                Assert.AreEqual("Коммуникация ботов",NativeBalanceLabels.Entity(field));
            }
        }

        [Test]
        public void HumanRecipientsAndRepeatedCombatContacts()
        {
            var config=OfflineParticipantAuthorityTests.Config(8,false);
            var settings=PlayableProfile.Default.CopyData();
            settings.banterChance=100;
            var domain=new PlayableDomain(PlayableProfile.Create(settings),1,config);
            try
            {
                Assert.True(domain.EligibleRemark(PlayableOwner.Fifth,PlayableOwner.Player));
                Assert.False(domain.EligibleRemark(PlayableOwner.Fifth,PlayableOwner.Sixth));
                var snapshot=domain.Snapshot(0,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,config.Seed);
                var fighters=snapshot.Entities.GroupBy(u=>u.Owner).OrderBy(g=>g.Key).Select(g=>g.First()).ToArray();
                var winner=fighters[0];
                var bot=fighters[4];
                void Hit(PlayableEntitySnapshot shooter) =>
                    domain.ObserveRemarkHit(winner.Id,winner.Owner,winner.Position,shooter.Id,shooter.Owner);
                foreach(var shooter in fighters.Skip(1))Hit(shooter);
                var time=Stopwatch.StartNew();
                long start=GC.GetAllocatedBytesForCurrentThread();
                for(int i=0;i<10000;i++) Hit(bot);
                long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
                TestContext.WriteLine($"Repeated contacts: {time.Elapsed.TotalMilliseconds:F2} ms for 10000, {bytes} allocated bytes");
                Assert.Zero(bytes);
                domain.FinishQuietEncounters(snapshot.Tick+3000);
                var remark=domain.TakePublicRemark();
                Assert.NotNull(remark);
                Assert.AreEqual(BotRemarkKind.Loss,remark.Kind);
                Assert.That(remark.Speaker,Is.InRange(4,7));
                Assert.IsNull(domain.TakePublicRemark(),"One encounter earns a single chance");
            }
            finally { domain.Navigation.ReleaseCommittedHostRoot(); domain.DestroyOwnedNavigation(); }
        }
    }
}
