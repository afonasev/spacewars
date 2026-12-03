using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class BattleGroundMarksTests
    {
        static readonly PlayableRuntimeMetrics Metrics = new PlayableRuntimeMetrics(0,0,0,0,0);
        static void Deposit(PlayableDomain domain, int witnesses, NavPoint point)
        {
            typeof(PlayableDomain).GetMethod("MarkGround", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(domain,new object[]{BattleMarkKind.Shell,point,1d,0d,null,(int?)witnesses});
        }

        [Test]
        public void StrictPrioritySurvivesRediscoveryWireAndBackwardSeek()
        {
            var map = new CrimsonGroveMap();
            var profile = PlayableProfile.Create(PlayableProfile.Default.CopyData(),map);
            var roster = new[]{new OfflineParticipant("first",1,1,OfflineControl.Ai),
                new OfflineParticipant("second",2,2,OfflineControl.Ai)};
            var config = map.Configuration(profile,838049288,roster);
            var domain = new PlayableDomain(profile,71,config);
            try
            {
                var point = map.Headquarters(PlayableOwner.Player);
                PlayableSpectatorFrame Frame(int sequence) =>
                    domain.SpectatorSnapshot(sequence,RuntimeStatus.Running,false,Metrics,null,config.Seed);
                for (int i=0;i<100;i++) Deposit(domain,1,point);
                var first = Frame(1);
                domain.Step(.1);
                for (int i=0;i<1001;i++) Deposit(domain,0,point);
                var second = Frame(2);
                void Limits(BattleMarkView rows)
                {
                    Assert.That(rows.Count,Is.EqualTo(1101));
                    Assert.That(Enumerable.Range(0,rows.Count).Count(i=>rows.Included(i,1)),Is.EqualTo(100));
                    Assert.That(Enumerable.Range(0,rows.Count).Count(i=>rows.Included(i,2)),Is.EqualTo(1000));
                    Assert.That(rows.Included(0,1),Is.True);
                    Assert.That(rows.Included(1100,1),Is.False);
                    Assert.That(rows.Included(1100,2),Is.True);
                    Assert.That(rows.Included(0,0),Is.False);
                }
                Limits(second.Players[0].BattleMarks);
                Assert.That(second.Players[1].BattleMarks.Count,Is.Zero);
                Assert.That(second.Overview.BattleMarks.Included(0,1),Is.False);
                Assert.That(second.Overview.BattleMarks.Included(1100,1),Is.True);
                var saved = domain.CaptureWorldBytes(config.Seed,"battle-marks");
                var restored = PlayableDomain.RestoreConfiguredWorldBytes(saved,profile,config.Seed,"battle-marks",config);
                try { Limits(restored.SpectatorSnapshot(3,RuntimeStatus.Running,false,Metrics,null,config.Seed).Players[0].BattleMarks); }
                finally { restored.DestroyOwnedNavigation(); }
                var wire = LanJson.Write(LanOwnerFrame.Project(second.Players[0]));
                Limits(LanJson.Read<LanOwnerFrame>(wire).Materialize(profile,roster).BattleMarks);
                using var buffer = new MemoryStream();
                using (var writer = new MatchReplayTimeline.Writer(buffer))
                { writer.Append(first); writer.Append(second); }
                buffer.Position=0;
                using var replay=new MatchReplayTimeline(buffer);
                Limits(replay.ReadAt(second.Overview.Tick,profile,roster).Players[0].BattleMarks);
                Assert.That(replay.ReadAt(first.Overview.Tick,profile,roster).Players[0].BattleMarks.Count,Is.EqualTo(100));
                Limits(replay.ReadAt(second.Overview.Tick,profile,roster).Players[0].BattleMarks);
            }
            finally {domain.DestroyOwnedNavigation();}
        }

        [Test]
        public void HostWaitsForAcknowledgementAndResendsAfterReconnect()
        {
            var receipt=new LanMarkReceipt();
            var bytes=new byte[30];
            LanOwnerFrame Next(long sequence, byte[] rows)
            {
                var frame=new LanOwnerFrame{Sequence=sequence,BattleMarks=rows};
                receipt.Prepare(frame);return frame;
            }
            Assert.That(Next(10,bytes).BattleMarks,Is.SameAs(bytes));
            Assert.That(Next(11,bytes).BattleMarks,Is.SameAs(bytes));
            receipt.Acknowledge(10);
            Assert.That(Next(12,bytes).BattleMarks,Is.Null);
            var different=(byte[])bytes.Clone();
            Assert.That(Next(13,different).BattleMarks,Is.SameAs(different));
            receipt.Acknowledge(10);
            Assert.That(Next(14,different).BattleMarks,Is.SameAs(different));
            receipt=new LanMarkReceipt();
            Assert.That(Next(14,different).BattleMarks,Is.SameAs(different));
        }

        [Test]
        public void AbsentRowsAreCompatibleAndTruncatedRowsFail()
        {
            Assert.That(BattleMarkView.Unpack(null),Is.SameAs(BattleMarkView.Empty));
            Assert.Throws<InvalidDataException>(()=>BattleMarkView.Unpack(new byte[15]));
        }
    }
}
