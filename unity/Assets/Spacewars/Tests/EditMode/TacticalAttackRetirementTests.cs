using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Newtonsoft.Json;
using Spacewars.Runtime;
using Spacewars.Simulation;

namespace Spacewars.Tests.EditMode
{
    public sealed class TacticalAttackRetirementTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static object Call(object d,string name,params object[] args)=>typeof(PlayableDomain).GetMethod(name,F).Invoke(d,args);
        static object Field(object o,string name)=>o.GetType().GetField(name,F).GetValue(o);

        [TestCase(PlayableEntityKind.Tank,false)]
        [TestCase(PlayableEntityKind.Shkval,false)]
        [TestCase(PlayableEntityKind.Explorer,true)]
        public void AirTargetCombatAndQueueLifecycleRestoreExactlyWithoutAdvancingTime(PlayableEntityKind kind,bool retainsAttack)
        {
            var d=new PlayableDomain(PlayableProfile.Default,1,false);PlayableDomain restored=null;
            try
            {
                int id=(int)Call(d,"SpawnUnit",new NavPoint(-14,-26),PlayableOwner.Player,kind);
                int enemy=(int)Call(d,"SpawnUnit",new NavPoint(-8,-26),PlayableOwner.Enemy,PlayableEntityKind.Hawk);
                var command=new PlayableCommand(1,1,"player-1",PlayableCommandKind.Attack,new[]{id},default,targetId:enemy);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",command,null));
                var before=d.TacticalQueueProjection(id,PlayableOwner.Player);Assert.NotNull(before.Active);
                Assert.AreEqual(PlayableCommandKind.Attack,before.Active.Kind);
                long tick=d.Tick;
                Call(d,"AdvanceCombat",0d);Call(d,"RefreshTacticalQueues");
                var after=d.TacticalQueueProjection(id,PlayableOwner.Player);
                var units=(System.Collections.IDictionary)Field(d,"units");var unit=units[id];
                TestContext.WriteLine(JsonConvert.SerializeObject(new{kind,id,enemy,tick,AfterTick=d.Tick,Target=Field(unit,"Target"),CurrentOrder=Field(unit,"CurrentOrder"),before,after}));
                Assert.AreEqual(tick,d.Tick,"Component calls must not advance world time.");
                var bytes=(byte[])Call(d,"CaptureWorldBytes",7,"queue-test");
                restored=PlayableDomain.RestoreWorldBytes(bytes,PlayableProfile.Default,7,"queue-test");
                CollectionAssert.AreEqual(bytes,(byte[])Call(restored,"CaptureWorldBytes",7,"queue-test"));
                Assert.AreEqual(retainsAttack,after.Active!=null,"Combat and queue agree about whether this actor can retain Attack.");
                Assert.AreEqual(retainsAttack,Field(unit,"CurrentOrder")!=null);
                if(!retainsAttack){Assert.NotNull(after.Completion);Assert.AreEqual(enemy,after.Completion.TargetId);}
            }
            finally{restored?.DestroyOwnedNavigation();d.DestroyOwnedNavigation();}
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RetiringUnsupportedAttackPreservesAcceptedMoveAndRestoresExactly(bool pendingReplacement)
        {
            var d=new PlayableDomain(PlayableProfile.Default,1,false);PlayableDomain restored=null;
            try
            {
                int id=(int)Call(d,"SpawnUnit",new NavPoint(-14,-26),PlayableOwner.Player,PlayableEntityKind.Tank);
                int enemy=(int)Call(d,"SpawnUnit",new NavPoint(-8,-26),PlayableOwner.Enemy,PlayableEntityKind.Hawk);
                Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,1,"player-1",PlayableCommandKind.Attack,new[]{id},default,targetId:enemy),null));
                var mode=pendingReplacement?PlayableOrderMode.Replace:PlayableOrderMode.Append;
                Assert.AreEqual(PlayableCommandStatus.Applied,Call(d,"Apply",new PlayableCommand(1,2,"player-1",PlayableCommandKind.Move,new[]{id},new NavPoint(-14,-20),mode:mode),null));
                var before=d.TacticalQueueProjection(id,PlayableOwner.Player);
                Assert.NotNull(before.Active);
                if(pendingReplacement){Assert.NotNull(before.Pending);Assert.Zero(before.Deferred.Count);}
                else{Assert.Null(before.Pending);Assert.AreEqual(1,before.Deferred.Count);}
                long tick=d.Tick;Call(d,"AdvanceCombat",0d);Call(d,"RefreshTacticalQueues");
                var after=d.TacticalQueueProjection(id,PlayableOwner.Player);
                Assert.AreEqual(tick,d.Tick);Assert.Null(after.Active);Assert.NotNull(after.Pending);
                Assert.AreEqual(2,after.Pending.CommandSequence);Assert.Zero(after.Deferred.Count);
                var bytes=(byte[])Call(d,"CaptureWorldBytes",7,"queue-test");
                restored=PlayableDomain.RestoreWorldBytes(bytes,PlayableProfile.Default,7,"queue-test");
                CollectionAssert.AreEqual(bytes,(byte[])Call(restored,"CaptureWorldBytes",7,"queue-test"));
                Assert.AreEqual(2,restored.TacticalQueueProjection(id,PlayableOwner.Player).Pending.CommandSequence);
            }
            finally{restored?.DestroyOwnedNavigation();d.DestroyOwnedNavigation();}
        }

        [TestCase(false,null)]
        [TestCase(true,null)]
        [TestCase(false,"last-order")]
        [TestCase(false,"terminal-proof")]
        public void RetiredAiAttackRetainsChaseBindingBehindFailedReplacement(bool chasePending,string corruption)
        {
            const double dt=1d/30;
            var profile=PlayableProfile.Default;
            var domain=new PlayableDomain(profile,1,false);
            var nav=domain.Navigation;
            var routes=new CertifiedRouteKernel();
            PlayableDomain restored=null;
            try
            {
                int id=(int)Call(domain,"SpawnUnit",new NavPoint(-14,-26),PlayableOwner.Player,PlayableEntityKind.Tank);
                int target=(int)Call(domain,"SpawnUnit",new NavPoint(-3,-26),PlayableOwner.Enemy,PlayableEntityKind.Tank);
                void Send(PlayableCommandKind kind,NavPoint goal,int targetId=0)
                {
                    long action=domain.AllocateAiSequence();
                    var command=new PlayableCommand(1,action,"player-1",kind,new[]{id},goal,
                        targetId:targetId,origin:PlayableOrderOrigin.Ai,
                        source:PlayableAiOpeningComposition.SourceIdentity,jobId:action,actionId:action);
                    Assert.AreEqual(PlayableCommandStatus.Applied,Call(domain,"Apply",command,null));
                }

                Send(PlayableCommandKind.Attack,default,target);
                var attack=domain.TacticalQueueProjection(id,PlayableOwner.Player).Active;
                Send(PlayableCommandKind.AttackMove,new NavPoint(-14,-10));
                routes.PauseAtPhysicalBoundary=()=>nav.Requests.Count>0;
                for(int pump=0;pump<20000&&nav.Requests.Count==0;pump++)
                {
                    routes.Pump(new PlayableRouteBinding(domain.Geometry,profile,nav.Admission,nav.RoutePort),4);
                    nav.ApplyResults();
                }
                Assert.True(nav.Requests.TryDequeue(out var rejected));
                Assert.AreEqual(PlayableCommandKind.AttackMove,nav.GroupFor(id).Kind);
                Assert.AreEqual(nav.GroupFor(id).GroupId,rejected.MemberIdentity.GroupId);
                Assert.True(nav.Answers.TryEnqueue(new NavigationAnswer(rejected,Array.Empty<NavPoint>())));
                nav.ApplyResults();
                Assert.False(nav.IsPending(id));

                // Start a real chase through the older Attack's own binding.
                Assert.True((bool)Call(domain,"CombatMove",id,new NavPoint(-14,-24)));
                routes.PauseAtPhysicalBoundary=null;
                if(chasePending)
                {
                    var chase=nav.PendingRequestFor(id);
                    Assert.NotNull(chase);
                    Assert.AreEqual(attack.GroupId,chase.MemberIdentity.GroupId);
                }
                else
                {
                    for(int pump=0;pump<20000&&nav.IsPending(id);pump++)
                    {
                        routes.Pump(new PlayableRouteBinding(domain.Geometry,profile,nav.Admission,nav.RoutePort),4);
                        nav.ApplyResults();
                    }
                    Assert.False(nav.IsPending(id));
                    Assert.True(nav.Crowd.TryGet(id,out var actor));
                    Assert.AreEqual(attack.GroupId,actor.InstalledGroupId);
                    Assert.Greater(actor.InstalledRequest,rejected.Request);
                    for(int step=0;step<180&&actor.Outcome!=NavigationOutcome.Arrived;step++)nav.Step(dt);
                    Assert.AreEqual(NavigationOutcome.Arrived,actor.Outcome);
                }

                // Stop observing a live target, as the normal combat phase does.
                Assert.True(nav.Crowd.TryGet(target,out var enemy));
                var hidden=new NavPoint(22,22);
                typeof(NavUnit).GetProperty("Position").SetValue(enemy,hidden);
                typeof(NavUnit).GetProperty("Location").SetValue(enemy,new NavLocation(hidden,NavLocation.FlatSurface));
                Call(domain,"RefreshVision");
                Assert.True((bool)Call(domain,"TargetAlive",target));
                Assert.True((bool)Call(domain,"RetireLostTargetOrder",((System.Collections.IDictionary)Field(domain,"units"))[id]));
                var parked=domain.TacticalQueueProjection(id,PlayableOwner.Player);
                Assert.Null(parked.Active);
                Assert.NotNull(parked.Pending);
                Assert.Null(parked.Completion);
                Assert.AreEqual(attack.GroupId,nav.GroupFor(id).GroupId);

                var unit=((System.Collections.IDictionary)Field(domain,"units"))[id];
                var queue=((System.Collections.IDictionary)Field(domain,"tacticalQueues"))[id];
                if(corruption=="last-order")
                {
                    var stamp=(PlayableOrderStamp)Field(unit,"LastOrder");
                    unit.GetType().GetField("LastOrder",F).SetValue(unit,new PlayableOrderStamp(
                        stamp.UnitId,stamp.Owner,stamp.Generation,stamp.Revision,stamp.Sequence+1,stamp.Tick,
                        stamp.Origin,stamp.Kind,stamp.Source,stamp.JobId,stamp.ActionId));
                }
                if(corruption=="terminal-proof")
                {
                    var proof=Field(Field(queue,"Pending"),"TerminalFailure");
                    proof.GetType().GetField("Order",F).SetValue(proof,rejected.Order+1);
                }

                var bytes=domain.CaptureWorldBytes(7,"queue-test");
                if(corruption!=null)
                {
                    var error=Assert.Throws<ArgumentException>(()=>PlayableDomain.RestoreWorldBytes(bytes,profile,7,"queue-test"));
                    Assert.AreEqual("Invalid group/domain command binding.",error.Message);
                    return;
                }

                restored=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"queue-test");
                CollectionAssert.AreEqual(bytes,restored.CaptureWorldBytes(7,"queue-test"));
                if(chasePending)
                {
                    Assert.AreEqual(nav.PendingRequestFor(id).Request,restored.Navigation.PendingRequestFor(id).Request);
                    return;
                }
                for(int step=0;step<30;step++)
                {
                    domain.Step(dt);
                    restored.Step(dt);
                    CollectionAssert.AreEqual(domain.CaptureWorldBytes(7,"queue-test"),restored.CaptureWorldBytes(7,"queue-test"));
                }
                Assert.AreEqual(30,restored.Tick);
            }
            finally
            {
                restored?.DestroyOwnedNavigation();
                routes.Clear();
                nav.ReleaseCommittedHostRoot();
                domain.DestroyOwnedNavigation();
            }
        }
    }
}
