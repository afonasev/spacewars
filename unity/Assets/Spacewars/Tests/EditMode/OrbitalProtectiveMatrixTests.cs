using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class OrbitalProtectiveMatrixTests
    {
        [Test]
        public void DuckingNuclearFireUsesOneStableRollForEachEligibleDifficulty()
        {
            var data=new PlayableProfileData();
            Assert.AreEqual(25,data.orbitalMatrixVeteranCounterPercent);
            Assert.AreEqual(50,data.orbitalMatrixExpertCounterPercent);
            for(long strike=1;strike<=64;strike++)
            {
                uint roll=AiRandom.Key(7,"ai-1","protective-matrix","counter-nuclear",strike);
                foreach(var difficulty in new[]{AiDifficulty.Recruit,AiDifficulty.Fighter,AiDifficulty.Veteran,AiDifficulty.Expert})
                {
                    bool expected=difficulty==AiDifficulty.Veteran?roll<(1u<<30):difficulty==AiDifficulty.Expert && roll<(1u<<31);
                    Assert.AreEqual(expected,AiOrbitalPolicy.MatrixCounterSucceeds(data,difficulty,7,"ai-1",strike));
                }
            }
        }

        [Test]
        public void LaterPulseRestartsFiveSecondsAndNeverStacksAbsorption()
        {
            var data=PlayableProfile.Default.CopyData();
            data.provingGroundOrbitalSeconds=2;
            var setup=new ProvingGroundSetup(PlayableProfile.Create(data));
            var center=new NavPoint(-12,0);
            Assert.IsNull(setup.PlaceUnit(0,PlayableEntityKind.Tank,center));
            var config=setup.Configuration();
            var domain=new PlayableDomain(config.Profile,1,config);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            object Call(string method,params object[] args)=>typeof(PlayableDomain).GetMethod(method,flags).Invoke(domain,args);
            PlayableSnapshot View()=>(PlayableSnapshot)Call("PlayerSnapshot",1L,RuntimeStatus.Running,false,
                new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);
            long sequence=0;
            void Cast()=>Assert.AreEqual(PlayableCommandStatus.Applied,Call("Apply",new PlayableCommand(1,++sequence,"player-1",
                PlayableCommandKind.UseOrbital,null,center,targetId:OrbitalAbilities.ProtectiveMatrix),null));
            try
            {
                Cast();
                for(int i=0;i<61;i++)domain.Step(1d/30);
                Assert.That(View().Orbital.MatrixUnits.Single().Remaining,Is.InRange(3.9,4.0));
                Cast();
                for(int i=0;i<30;i++)domain.Step(1d/30);
                var shield=View().Orbital.MatrixUnits.Single();
                Assert.AreEqual(5,shield.Remaining,1e-8);
                var unit=View().Entities.Single(e=>e.Id==shield.Id);
                Call("Damage",shield.Id,8);
                Assert.AreEqual(unit.ExactHealth.Value-2,View().Entities.Single(e=>e.Id==shield.Id).ExactHealth.Value,1e-8);
            }
            finally {domain.DestroyOwnedNavigation();}
        }

        [Test]
        public void LossOfVisionConsumesCastEvenIfScoutArrivesBeforePulse()
        {
            var data=PlayableProfile.Default.CopyData();
            data.orbitalScanSeconds=.35;
            data.orbitalCommonSeconds=0;
            data.orbitalProgressionVersion=OrbitalAbilities.CompactProgressionVersion;
            var map=new AiTestMap();
            var profile=PlayableProfile.Create(data,map);
            var config=map.Configuration(profile,7,new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Human),
                new OfflineParticipant("player-2",2,2,OfflineControl.Human)});
            var domain=new PlayableDomain(profile,1,config);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            object Call(string method,params object[] args)=>typeof(PlayableDomain).GetMethod(method,flags).Invoke(domain,args);
            PlayableSnapshot View()=>(PlayableSnapshot)Call("PlayerSnapshot",1L,RuntimeStatus.Running,false,
                new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);
            long sequence=0;
            var center=new NavPoint(0,0);
            void Send(PlayableCommandKind kind,int id)=>Assert.AreEqual(PlayableCommandStatus.Applied,
                Call("Apply",new PlayableCommand(1,++sequence,"player-1",kind,null,center,targetId:id),null));
            try
            {
                Call("CreditOrbital",(PlayableOwner?)PlayableOwner.Player,PlayableOwner.Enemy,20000d);
                foreach(int id in new[]{1,3,4,OrbitalAbilities.ProtectiveMatrix})Send(PlayableCommandKind.ChooseOrbital,id);
                Assert.False(View().Vision.IsVisible(center));
                Send(PlayableCommandKind.UseOrbital,1);
                Send(PlayableCommandKind.UseOrbital,OrbitalAbilities.ProtectiveMatrix);
                for(int i=0;i<16;i++)domain.Step(1d/30);
                Assert.False(View().Vision.IsVisible(center));
                Call("SpawnUnit",center,PlayableOwner.Player,PlayableEntityKind.Explorer);
                for(int i=0;i<15;i++)domain.Step(1d/30);
                var view=View();
                Assert.True(view.Vision.IsVisible(center));
                Assert.True(view.Orbital.MatrixPulses.Single().Fired);
                Assert.IsEmpty(view.Orbital.MatrixUnits);
                Assert.Greater(view.Orbital.Abilities.Single(a=>a.Id==OrbitalAbilities.ProtectiveMatrix).Remaining,0);
            }
            finally {domain.DestroyOwnedNavigation();}
        }

        [Test]
        public void PulseGrantsMobileDamageReductionExpiresAndSurvivesRestore()
        {
            var map=new AiTestMap();
            var terms=PlayableProfile.Default.CopyData();
            terms.orbitalProgressionVersion=OrbitalAbilities.CompactProgressionVersion;
            var profile=PlayableProfile.Create(terms,map);
            var config=map.Configuration(profile,7,new[]{new OfflineParticipant("player-1",1,1,OfflineControl.Human),
                new OfflineParticipant("player-2",2,2,OfflineControl.Human)});
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var type=typeof(PlayableDomain);
            object Call(PlayableDomain d,string method,params object[] args)=>type.GetMethod(method,flags).Invoke(d,args);
            PlayableSnapshot View(PlayableDomain d,PlayableOwner owner=PlayableOwner.Player)=>(PlayableSnapshot)Call(d,"PlayerSnapshot",1L,
                RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,owner);
            var domain=new PlayableDomain(profile,1,config);
            try
            {
                var unit=View(domain).Entities.First(e=>e.Owner==PlayableOwner.Player);
                var center=unit.Position;
                double Hp()=>View(domain).Entities.Single(u=>u.Id==unit.Id).ExactHealth.Value;
                Call(domain,"CreditOrbital",(PlayableOwner?)PlayableOwner.Player,PlayableOwner.Enemy,20000d);
                long sequence=0;
                foreach(int id in new[]{1,3,4,OrbitalAbilities.ProtectiveMatrix})
                    Assert.AreEqual(PlayableCommandStatus.Applied,Call(domain,"Apply",new PlayableCommand(1,++sequence,"player-1",PlayableCommandKind.ChooseOrbital,null,targetId:id),null));
                Assert.AreEqual(PlayableCommandStatus.Applied,Call(domain,"Apply",new PlayableCommand(1,++sequence,"player-1",PlayableCommandKind.UseOrbital,null,center,targetId:OrbitalAbilities.ProtectiveMatrix),null));
                Assert.IsTrue(View(domain,PlayableOwner.Enemy).MatchEvents.Any(e=>e.Kind==MatchEventKind.MatrixActivated && !e.Positional));
                for(int i=0;i<29;i++)domain.Step(1d/30);
                Assert.IsEmpty(View(domain).Orbital.MatrixUnits);
                domain.Step(1d/30);
                Assert.IsTrue(View(domain).Orbital.MatrixUnits.Any(s=>s.Id==unit.Id));
                double before=Hp();
                void Hit()=>Call(domain,"TryDamagePrepared",unit.Id,8d,0,(PlayableOwner?)PlayableOwner.Enemy,null,default(NavPoint),null,null,new NavPoint(-1,0),true,null);
                Hit();
                Assert.AreEqual(before-2,Hp(),1e-8);
                var contact=View(domain).Orbital.MatrixUnits.Single(s=>s.Id==unit.Id).Impacts.Single();
                Assert.AreEqual(1,contact.Direction.X,1e-8);
                Call(domain,"TryDamagePrepared",unit.Id,8d,0,(PlayableOwner?)PlayableOwner.Enemy,null,default(NavPoint),null,null,new NavPoint(0,1),true,null);
                var hits=View(domain).Orbital.MatrixUnits.Single(s=>s.Id==unit.Id).Impacts;
                Assert.AreEqual(2,hits.Count);
                Assert.AreEqual(-1,hits[1].Direction.Z,1e-8);
                var bytes=(byte[])Call(domain,"CaptureWorldBytes",7,config.SourceIdentity);
                var restored=OfflineParticipantAuthority.Restore(bytes,config);
                try { CollectionAssert.AreEqual(bytes,restored.CaptureBytes()); }
                finally { ((PlayableDomain)restored.GetType().GetProperty("Domain",flags).GetValue(restored)).DestroyOwnedNavigation(); }
                for(int i=0;i<150;i++)domain.Step(1d/30);
                Assert.IsEmpty(View(domain).Orbital.MatrixUnits);
                before=Hp();Hit();Assert.AreEqual(before-8,Hp(),1e-8);
            }
            finally {domain.DestroyOwnedNavigation();}
        }
    }
}
