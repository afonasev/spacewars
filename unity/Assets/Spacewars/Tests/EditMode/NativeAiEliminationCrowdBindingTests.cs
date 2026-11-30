using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class NativeAiEliminationCrowdBindingTests
    {
        private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        private static object Get(object value,string name)
        {
            var field=value.GetType().GetField(name,Flags);if(field!=null)return field.GetValue(value);
            return value.GetType().GetProperty(name,Flags).GetValue(value);
        }
        private static void Set(object value,string name,object fieldValue)=>value.GetType().GetField(name,Flags).SetValue(value,fieldValue);

        [Test]
        public void EliminationPreservesAuthoredTankUpgradeTrueAndFalse()
        {
            var config=OfflineParticipantAuthorityTests.Config(8,allies:false,seed:7109,scenario:true);
            var authority=new OfflineParticipantAuthority(config,72);var owner=(PlayableOwner)7;var ownerId=config.Roster[7].Id;
            var domain=OfflineParticipantAuthorityTests.Domain(authority);
                var tanks=authority.View(ownerId).Entities.Where(entity=>entity.Owner==owner&&entity.Kind==PlayableEntityKind.Tank).OrderBy(entity=>entity.Upgraded).ToArray();
                Assert.AreEqual(2,tanks.Length);Assert.False(tanks[0].Upgraded);Assert.True(tanks[1].Upgraded);
                var unitStates=((IEnumerable)Get(Get(domain,"units"),"Values")).Cast<object>().ToArray();
                Assert.AreEqual((bool?)false,(bool?)Get(unitStates.Single(unit=>(int)Get(unit,"Id")==tanks[0].Id),"AuthoredUpgrade"));
                Assert.AreEqual((bool?)true,(bool?)Get(unitStates.Single(unit=>(int)Get(unit,"Id")==tanks[1].Id),"AuthoredUpgrade"));
                var researchMethod=domain.GetType().GetMethod("Research",Flags);var orders=(IList)researchMethod.Invoke(domain,new object[]{owner});
                var orderType=orders.GetType().GetGenericArguments()[0];var chassis=Activator.CreateInstance(orderType,true);
                Set(chassis,"Id",1L);Set(chassis,"Kind",PlayableResearchKind.TankChassis);Set(chassis,"CenterId",0);Set(chassis,"PaidCost",config.Profile.TankChassisCost);
                Set(chassis,"Elapsed",config.Profile.TankChassisSeconds);Set(chassis,"Duration",config.Profile.TankChassisSeconds);Set(chassis,"Active",false);Set(chassis,"Complete",true);orders.Add(chassis);
                int hq=authority.View(ownerId).Buildings.Single(building=>building.Owner==owner&&building.Kind==PlayableBuildingKind.Headquarters).Id;
                OfflineParticipantAuthorityTests.Call(authority,"Damage",hq,10000);OfflineParticipantAuthorityTests.Step(authority,1);
                CollectionAssert.Contains(authority.EliminatedOwners,ownerId);
                var after=authority.View(ownerId).Entities.Where(entity=>entity.Owner==owner&&entity.Kind==PlayableEntityKind.Tank).OrderBy(entity=>entity.Upgraded).ToArray();
                Assert.AreEqual(2,after.Length);Assert.False(after[0].Upgraded);Assert.True(after[1].Upgraded);
                Assert.IsEmpty((IList)OfflineParticipantAuthorityTests.Call(authority,"Research",owner),"elimination removes dynamic research while authored flags remain authoritative");
                foreach(var unit in after)
                {
                    Assert.True(authority.Navigation.Crowd.TryGet(unit.Id,out var nav));
                    Assert.AreEqual(unit.Upgraded?config.Profile.TankChassisSpeed:config.Profile.TankSpeed,nav.Speed,1e-9,"authored override mobility after elimination for id="+unit.Id);
                }
                var restored=OfflineParticipantAuthority.Restore(authority.CaptureBytes(),config);
                CollectionAssert.AreEqual(authority.CaptureBytes(),restored.CaptureBytes(),"authored elimination state remains strictly restorable");
        }
    }
}
