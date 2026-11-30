using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class AuthoredSpatialCompletionTests
    {
        private static readonly Type D=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.PlayableDomain",true);
        private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        private static object Call(object d,string name,params object[] args)=>D.GetMethod(name,F).Invoke(d,args);
        private static NavigationSession Nav(object d)=>(NavigationSession)D.GetProperty("Navigation",F).GetValue(d);
        private static PlayableSpatialCompletion Receipt(object d,int id)=>(PlayableSpatialCompletion)Call(d,"SpatialCompletion",id,PlayableOwner.Player);
        private CertifiedRouteKernel routes;
        private NavigationSession served;
        [TearDown] public void ReleaseRoutes()=>routes?.Clear();
        private void Deliver(NavigationSession nav,PlayableProfile profile)
        {
            if(!ReferenceEquals(served,nav))
            {
                routes?.Clear();
                routes=new CertifiedRouteKernel();
                served=nav;
            }
            var binding=new PlayableRouteBinding(nav.Admission.Geometry,profile,nav.Admission,nav.RoutePort);
            for(int attempts=0;nav.PendingCount>0;attempts++)
            {
                Assert.Less(attempts,20000,"route worker must finish the authored request");
                routes.Pump(binding,64);
                nav.ApplyResults();
            }
        }
        private static int SpatialTag(byte[] domain){var tag=BitConverter.GetBytes(0x53505231);for(int i=0;i<domain.Length-4;i++)if(domain.Skip(i).Take(4).SequenceEqual(tag))return i;throw new Exception("No spatial tag.");}
        [TestCase(false,0)][TestCase(false,6)][TestCase(false,500)][TestCase(true,0)][TestCase(true,6)][TestCase(true,500)]
        public void AuthoredPendingInstalledCompletedWorldsPreserveOriginalAssignedCurrentAndHistory(bool foundry,int cut)
        {
            var p=foundry?PlayableProfile.Create(PlayableProfile.Default.CopyData(),new FoundryMap(new FoundryProfileData())):PlayableProfile.ThreeCrossingsDefault;
            var d=Activator.CreateInstance(D,F,null,new object[]{p,1L,false},null);var nav=Nav(d);
            var start=foundry?new NavPoint(0,35):new NavPoint(-20,0);var goal=foundry?new NavPoint(77,35):new NavPoint(20,0);
            int id=(int)Call(d,"SpawnUnit",start,PlayableOwner.Player,PlayableEntityKind.Tank);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,1,"player-1",PlayableCommandKind.Move,new[]{id},goal,origin:PlayableOrderOrigin.Ai,source:"authored-receipt",jobId:13,actionId:17),null));
            var original=nav.GroupFor(id).OriginalLocation.Value;Assert.AreEqual(goal,original.Position);Assert.AreNotEqual("flat",original.SurfaceId);
            if(cut>0)Deliver(nav,p);for(int i=0;i<cut;i++){Deliver(nav,p);Call(d,"Step",1d/30);}
            var bytes=(byte[])Call(d,"CaptureWorldBytes",7,"authored-surface-test");var before=PlayableWorldState.Decode(bytes);
            var restore=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic);
            var changedData=p.CopyData();
            changedData.revision++;
            var changed=PlayableProfile.Create(changedData,p.AuthoredMap);
            var error=Assert.Throws<TargetInvocationException>(()=>restore.Invoke(null,new object[]{bytes,changed,7,"authored-surface-test"}));
            Assert.That(error.InnerException,Is.TypeOf<ArgumentException>());
            StringAssert.Contains("binding mismatch",error.InnerException.Message);
            var restored=restore.Invoke(null,new object[]{bytes,p,7,"authored-surface-test"});var restoredNav=Nav(restored);
            var after=PlayableWorldState.Decode((byte[])Call(restored,"CaptureWorldBytes",7,"authored-surface-test"));
            CollectionAssert.AreEqual(before.Binding,after.Binding);CollectionAssert.AreEqual(before.Domain.Take(SpatialTag(before.Domain)),after.Domain.Take(SpatialTag(after.Domain)),"Existing positional domain, stats and MatchHistory bytes");
            Assert.AreEqual(nav.Crowd.Units.Single(u=>u.Id==id).Location,restoredNav.Crowd.Units.Single(u=>u.Id==id).Location);
            Assert.AreEqual(original,restoredNav.GroupFor(id).OriginalLocation.Value);
            for(int i=0;i<1500&&Receipt(restored,id)==null;i++){Deliver(restoredNav,p);Call(restored,"Step",1d/30);}
            var receipt=Receipt(restored,id);Assert.NotNull(receipt);Assert.AreEqual(original,receipt.OriginalLocation);Assert.AreEqual(17,receipt.Order.ActionId);
            var actor=restoredNav.Crowd.Units.Single(u=>u.Id==id);Assert.AreEqual(receipt.AssignedLocation,actor.GoalLocation.Value);Assert.True(p.AuthoredMap.IsValidLocation(actor.Location,actor.Radius));
            var own=(PlayableSnapshot)Call(restored,"PlayerSnapshot",1L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);
            var observation=PlayableAiObservation.From(own);Assert.AreEqual(receipt,observation.Entities.Single(u=>u.Id==id).Completion);Assert.AreEqual(actor.Location,observation.Entities.Single(u=>u.Id==id).Location.Value);
        }
        [Test] public void InstalledOldRouteAndPendingDifferentSurfaceReplacementRestoreIndependently()
        {
            var p=PlayableProfile.ThreeCrossingsDefault;var d=Activator.CreateInstance(D,F,null,new object[]{p,1L,false},null);var nav=Nav(d);int id=(int)Call(d,"SpawnUnit",new NavPoint(-20,0),PlayableOwner.Player,PlayableEntityKind.Tank);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,1,"player-1",PlayableCommandKind.Move,new[]{id},new NavPoint(-18,0)).AsHuman(),null));Deliver(nav,p);Call(d,"Step",1d/30);
            var oldGoal=nav.Crowd.Units.Single(u=>u.Id==id).GoalLocation.Value;
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,2,"player-1",PlayableCommandKind.Move,new[]{id},new NavPoint(20,0)).AsHuman(),null));
            var pending=nav.GroupFor(id).Members.Single(m=>m.Entity==id).GoalLocation.Value;Assert.AreNotEqual(oldGoal.SurfaceId,pending.SurfaceId);
            var bytes=(byte[])Call(d,"CaptureWorldBytes",7,"authored-replacement-test");var restored=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,p,7,"authored-replacement-test"});nav=Nav(restored);
            Assert.True(nav.IsPending(id));Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.AreEqual(oldGoal,nav.Crowd.Units.Single(u=>u.Id==id).GoalLocation.Value);Assert.AreEqual(pending,nav.GroupFor(id).Members.Single(m=>m.Entity==id).GoalLocation.Value);
            for(int i=0;i<100;i++)Call(restored,"Step",1d/30);Assert.True(nav.IsPending(id));Assert.Null(Receipt(restored,id));
            for(int i=0;i<1500&&Receipt(restored,id)==null;i++){Deliver(nav,p);Call(restored,"Step",1d/30);}Assert.NotNull(Receipt(restored,id));Assert.AreEqual(2,Receipt(restored,id).Order.Sequence);Assert.AreEqual(pending,Receipt(restored,id).AssignedLocation);
        }
        private static byte[] NavigationBytes(NavigationSessionState state)
        {
            var wire=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.WorldWire",true);
            var write=wire.GetMethod("Write",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(BinaryWriter),typeof(NavigationSessionState)},null);
            using(var stream=new MemoryStream()){using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))write.Invoke(null,new object[]{writer,state});return stream.ToArray();}
        }
        [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)][TestCase(5)][TestCase(6)][TestCase(7)]
        public void PresentV2WrongSemanticsProviderOriginalPendingAndInstalledSurfacesReject(int corruption)
        {
            var p=PlayableProfile.ThreeCrossingsDefault;var d=Activator.CreateInstance(D,F,null,new object[]{p,1L,false},null);var nav=Nav(d);int id=(int)Call(d,"SpawnUnit",new NavPoint(-20,0),PlayableOwner.Player,PlayableEntityKind.Tank);var goal=new NavPoint(-p.AuthoredMap.Supports.Single(s=>s.SurfaceId=="bridge/central").Bounds.MaxX,0);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,1,"player-1",corruption==5?PlayableCommandKind.AttackMove:PlayableCommandKind.Move,new[]{id},goal).AsHuman(),null));
            if(corruption==4)Deliver(nav,p);
            var world=PlayableWorldState.Decode((byte[])Call(d,"CaptureWorldBytes",7,"authored-negative-test"));var state=nav.CaptureState();var other=new NavLocation(goal,"bridge/central");Assert.True(p.AuthoredMap.IsValidLocation(other,0));
            if(corruption==0)state.SurfaceSemanticsVersion=0;
            if(corruption==1)state.SurfaceProviderId="other-provider";
            if(corruption==2)state.Groups.Single(g=>g.Members.Any(m=>m.Entity==id)).OriginalLocation=other;
            if(corruption==3||corruption==5)state.Requests.Single(r=>r.Entity==id).GoalLocation=other;
            if(corruption==4)state.Crowd.Units.Single(u=>u.Id==id).GoalLocation=other;
            if(corruption==6)state.Groups.Single(g=>g.Members.Any(m=>m.Entity==id)).Members.Single(m=>m.Entity==id).GoalLocation=other;
            if(corruption==7)state.Reservations.Single(r=>r.Entity==id).Point=new NavPoint(-18,0);
            world.Navigation=NavigationBytes(state);
            Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{world.Encode(),p,7,"authored-negative-test"}));
        }
        [TestCase(PlayableCommandKind.Move)][TestCase(PlayableCommandKind.AttackMove)]
        public void TacticalSnapshotAnchorSurvivesRestoreWithoutChangingPositionalCodec(PlayableCommandKind kind)
        {
            var p=PlayableProfile.ThreeCrossingsDefault;var d=Activator.CreateInstance(D,F,null,new object[]{p,1L,false},null);var nav=Nav(d);int id=(int)Call(d,"SpawnUnit",new NavPoint(-20,0),PlayableOwner.Player,PlayableEntityKind.Tank);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,1,"player-1",kind,new[]{id},new NavPoint(20,0)).AsHuman(),null));
            var original=nav.GroupFor(id).OriginalLocation.Value;var bytes=(byte[])Call(d,"CaptureWorldBytes",7,"authored-anchor-test");
            var restored=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,p,7,"authored-anchor-test"});
            var view=(PlayableSnapshot)Call(restored,"PlayerSnapshot",1L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);
            Assert.Null(view.Entities.Single(u=>u.Id==id).CurrentOrder);Assert.AreEqual(original,view.Entities.Single(u=>u.Id==id).Queue.Pending.Anchor.Value);Deliver(Nav(restored),p);view=(PlayableSnapshot)Call(restored,"PlayerSnapshot",2L,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,PlayableOwner.Player);Assert.AreEqual(original,view.Entities.Single(u=>u.Id==id).CurrentOrder.DestinationLocation.Value);Assert.AreEqual(original,PlayableAiObservation.From(view).Entities.Single(u=>u.Id==id).CurrentOrder.DestinationLocation.Value);
        }
    }
}
