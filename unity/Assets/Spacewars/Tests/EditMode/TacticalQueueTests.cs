using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Presentation;
using Spacewars.Simulation;
namespace Spacewars.Tests.EditMode
{
    public sealed class TacticalQueueTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly Type D=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.PlayableDomain",true);
        object domain;NavigationSession nav;long sequence;
        PlayableProfile profile;
        UnityHostRouteService actualHost;bool actualRoutes;int actualRestores;
        object Call(string name,params object[] args)=>D.GetMethod(name,F).Invoke(domain,args);
        object InternalExecution(int id,string slot){var queues=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);return queues[id].GetType().GetField(slot,F).GetValue(queues[id]);}
        [SetUp]public void Setup(){CreateWorld(PlayableProfile.Default);sequence=0;actualRoutes=false;actualHost=null;actualRestores=0;failureFixtureWorlds=null;failureFixtureHosts=null;}
        private void CreateWorld(PlayableProfile terms)
        {
            profile=terms;
            domain=new PlayableDomain(profile,1L,false);
            nav=((PlayableDomain)domain).Navigation;
        }
        private void UseCertifiedFlatArrival()
        {
            ((PlayableDomain)domain).DestroyOwnedNavigation();
            var terms=profile.CopyData();
            terms.groundRouteBackend=0;
            CreateWorld(PlayableProfile.Create(terms));
        }
        // Cases covering installed typed routes use the certified host.
        // Manual-answer fixtures retain control of the injected result.
        void UseActualRoutes(){actualRoutes=true;actualHost=new UnityHostRouteService();}
        void ReleaseActualWorld()
        {
            try{actualHost?.Dispose();}finally{actualHost=null;Call("DestroyOwnedNavigation");}
            Assert.Zero(nav.PhysicalHostBudget.PhysicalBytes);Assert.Zero(nav.PhysicalHostBudget.HeldBytes);Assert.Zero(nav.PhysicalHostBudget.ActiveScopes);
        }
        [TearDown]public void CleanupActualRoutes(){if(actualRoutes){ReleaseActualWorld();TestContext.WriteLine("A6 actual-host cleanup; restores="+actualRestores);}}
        List<object> failureFixtureWorlds;Dictionary<object,CertifiedRouteKernel> failureFixtureHosts;
        void UseArrivalFailureFixture(){failureFixtureWorlds=new List<object>();failureFixtureHosts=new Dictionary<object,CertifiedRouteKernel>();RememberFailureWorld();}
        void RememberFailureWorld(){if(failureFixtureWorlds!=null&&!failureFixtureWorlds.Contains(domain))failureFixtureWorlds.Add(domain);}
        void MaterializeReplacementRequest(int id)
        {
            RememberFailureWorld();Assert.NotNull(failureFixtureHosts,"explicit fixture opt-in");
            if(!failureFixtureHosts.TryGetValue(domain,out var kernel)){kernel=new CertifiedRouteKernel();failureFixtureHosts.Add(domain,kernel);}
            kernel.PauseAtPhysicalBoundary=()=>nav.Requests.Count>0;
            var binding=new PlayableRouteBinding(((PlayableDomain)domain).Geometry,profile,nav.Admission,nav.RoutePort);
            for(int pump=0;pump<20000&&nav.Requests.Count==0;pump++){kernel.Pump(binding,4);nav.ApplyResults();binding=new PlayableRouteBinding(((PlayableDomain)domain).Geometry,profile,nav.Admission,nav.RoutePort);}
            Assert.Greater(nav.Requests.Count,0,"real arrival publication must expose the replacement before manual failure injection");Assert.Zero(nav.AllocationCount);Assert.True(nav.IsPending(id));Assert.NotNull(nav.PendingRequestFor(id));
        }
        void DeliverCertified()
        {
            RememberFailureWorld();
            Assert.NotNull(failureFixtureHosts);
            if(!failureFixtureHosts.TryGetValue(domain,out var kernel))
            {
                kernel=new CertifiedRouteKernel();
                failureFixtureHosts.Add(domain,kernel);
            }
            for(int pump=0;pump<20000&&nav.PendingCount>0;pump++)
            {
                kernel.Pump(new PlayableRouteBinding((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain),
                    profile,nav.Admission,nav.RoutePort),4);
                nav.ApplyResults();
            }
            Assert.Zero(nav.PendingCount,"The certified fixture must deliver the accepted route.");
        }
        [TearDown]public void CleanupArrivalFailureFixture()
        {
            if(failureFixtureWorlds==null)return;RememberFailureWorld();Exception cleanup=null;TestContext.WriteLine("Primary before arrival cleanup: "+TestContext.CurrentContext.Result.Outcome+" "+TestContext.CurrentContext.Result.Message);
            foreach(var world in failureFixtureWorlds){try{
                if(failureFixtureHosts.TryGetValue(world,out var kernel)){kernel.PauseAtPhysicalBoundary=null;kernel.Clear();}
                var n=(NavigationSession)D.GetProperty("Navigation",F).GetValue(world);n.ReleaseCommittedHostRoot();D.GetMethod("DestroyOwnedNavigation",F).Invoke(world,null);
                TestContext.WriteLine("Arrival fixture census: Physical="+n.PhysicalHostBudget.PhysicalBytes+" Held="+n.PhysicalHostBudget.HeldBytes+" Scopes="+n.PhysicalHostBudget.ActiveScopes);Assert.Zero(n.PhysicalHostBudget.PhysicalBytes);Assert.Zero(n.PhysicalHostBudget.HeldBytes);Assert.Zero(n.PhysicalHostBudget.ActiveScopes);
            }catch(Exception error){if(cleanup==null)cleanup=error;else PlayableDomain.PreserveTacticalSecondary(cleanup,error);TestContext.Error.WriteLine("Arrival fixture cleanup: "+error);}}
            failureFixtureWorlds=null;failureFixtureHosts=null;if(cleanup!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanup).Throw();
        }
        int Spawn(double x,double z,PlayableOwner owner=PlayableOwner.Player,PlayableEntityKind kind=PlayableEntityKind.Tank)=>(int)Call("SpawnUnit",new NavPoint(x,z),owner,kind);
        PlayableCommandStatus Send(int[] ids,NavPoint goal,PlayableCommandKind kind=PlayableCommandKind.Move,bool append=false,int target=0)=>(PlayableCommandStatus)Call("Apply",new PlayableCommand(1,++sequence,"player-1",kind,ids,goal,targetId:target,origin:PlayableOrderOrigin.Human,mode:append?PlayableOrderMode.Append:PlayableOrderMode.Replace),null);
        PlayableCommandStatus SendAiAttackMove(int id,NavPoint goal,int site=77)
        {long action=(long)Call("AllocateAiSequence");return (PlayableCommandStatus)Call("Apply",new PlayableCommand(1,action,"player-1",PlayableCommandKind.AttackMove,new[]{id},goal,siteId:site,origin:PlayableOrderOrigin.Ai,source:PlayableAiOpeningComposition.SourceIdentity,jobId:action,actionId:action),null);}
        PlayableCommandStatus SendAiMove(int id,NavPoint goal)
        {long action=(long)Call("AllocateAiSequence");return (PlayableCommandStatus)Call("Apply",new PlayableCommand(1,action,"player-1",PlayableCommandKind.Move,new[]{id},goal,origin:PlayableOrderOrigin.Ai,source:PlayableAiOpeningComposition.SourceIdentity,jobId:action,actionId:action),null);}
        PlayableUnitQueueSnapshot Queue(int id,PlayableOwner owner=PlayableOwner.Player)=>(PlayableUnitQueueSnapshot)Call("TacticalQueueProjection",id,owner);
        void Deliver()
        {
            if(!actualRoutes){while(nav.Requests.TryDequeue(out var r))nav.Answers.TryEnqueue(new NavigationAnswer(r,new SharedFlowRouter(r.Geometry,r.Profile).FindPath(r.Start,r.Goal)));nav.ApplyResults();return;}
            // Match the old helper's synchronous drain without advancing the
            // world. Arrival-owned groups have no ordinary mailbox request yet.
            if(nav.AllocationCount>0)TestContext.WriteLine("A6 owned arrival allocation="+nav.AllocationCount+" mailbox="+nav.Requests.Count);
            for(int pump=0;pump<20000&&nav.PendingCount>0;pump++){
                actualHost.Service(new PlayableRouteBinding(((PlayableDomain)domain).Geometry,profile,nav.Admission,nav.RoutePort),4);
                nav.ApplyResults();
            }
            Assert.Zero(nav.PendingCount,"actual host must drain current work without a world step: "+actualHost.LastProjectionFailure);
            nav.ApplyResults();
        }
        void Step(int n=1){for(int k=0;k<n;k++)Call("Step",1d/30);}
        void Advance(int n=200){for(int k=0;k<n;k++){Deliver();Step();}}
        void Restore(bool keepSource=false)
        {
            RememberFailureWorld();
            var bytes=((PlayableDomain)domain).CaptureWorldBytes(7,"queue-test");
            if(actualRoutes)
            {
                if(keepSource)actualHost.Dispose();
                else ReleaseActualWorld();
            }
            domain=PlayableDomain.RestoreWorldBytes(bytes,profile,7,"queue-test");
            nav=((PlayableDomain)domain).Navigation;
            if(actualRoutes){actualHost=new UnityHostRouteService();actualRestores++;}
        }
        [Test]public void DeferredTailDoesNotRouteAndLimitIsPerMember()
        {
            UseActualRoutes();
            int a=Spawn(-14,-14),b=Spawn(-18,-14);Send(new[]{a,b},new NavPoint(-12,-14));Deliver();
            var count=nav.CaptureState().RequestSequence;
            for(int k=0;k<64;k++)Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{a},new NavPoint(-10,-14),append:true));
            Assert.AreEqual(64,Queue(a).Deferred.Count);Assert.AreEqual(count,nav.CaptureState().RequestSequence);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{a,b},new NavPoint(-10,-12),append:true));Assert.AreEqual(64,Queue(a).Deferred.Count);Assert.AreEqual(1,Queue(b).Deferred.Count);Assert.Null(Queue(a,PlayableOwner.Enemy));
            Restore();Assert.AreEqual(64,Queue(a).Deferred.Count);Assert.AreEqual(1,Queue(b).Deferred.Count);
        }
        [Test]public void PendingAiRouteProjectionRequiresExactLiveBindingAndSurvivesColdRestore()
        {
            int id=Spawn(-14,-14);var target=new NavPoint(-12,-14);Assert.AreEqual(PlayableCommandStatus.Applied,SendAiAttackMove(id,target));
            var before=Queue(id);Assert.NotNull(before.Pending);Assert.True(before.PendingAiRouteViable);Assert.Greater(before.Pending.AiActionId,0);Assert.AreEqual(77,before.Pending.PublicObjectiveId);Assert.Null(Queue(id,PlayableOwner.Enemy));
            var request=nav.PendingRequestFor(id);Assert.NotNull(request);var requestId=request.Request;var order=request.Order;var group=before.Pending.GroupId;
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Restore();
            var after=Queue(id);var restored=nav.PendingRequestFor(id);Assert.True(after.PendingAiRouteViable);Assert.AreEqual(group,after.Pending.GroupId);Assert.AreEqual(requestId,restored.Request);Assert.AreEqual(order,restored.Order);
            CollectionAssert.AreEqual(bytes,(byte[])Call("CaptureWorldBytes",7,"queue-test"));
        }
        [TestCase("failed")][TestCase("interrupted")]public void FailedOrInterruptedPendingAiRouteProjectionAllowsRetry(string mode)
        {
            int id=Spawn(-14,-14);Assert.AreEqual(PlayableCommandStatus.Applied,SendAiAttackMove(id,new NavPoint(-12,-14)));
            if(mode=="failed")
            {
                // The owned arrival allocator may retain the exact request before
                // publishing it to a route mailbox. Exercise the same domain
                // failure callback used by NavigationSession with that live binding.
                var request=nav.PendingRequestFor(id);Assert.NotNull(request);
                D.GetMethod("RecordTacticalRouteFailure",F).Invoke(domain,new object[]{request,NavigationOutcome.Unreachable});
            }
            else Assert.True(nav.Move(id,new NavPoint(-10,-10)));
            Assert.NotNull(Queue(id).Pending,mode+" route keeps the original issuance for controlled retry");
            Assert.False(Queue(id).PendingAiRouteViable,mode+" route must not suppress a new owner proposal");
            if(mode=="interrupted"){Restore();Assert.False(Queue(id).PendingAiRouteViable,"interrupted binding remains non-viable after restore");}
        }
        [Test]public void PendingAiMoveDeduplicatesOnlyExactLiveMissionRouteAndReleasesOnTerminalOrHumanChange()
        {
            int id=Spawn(-14,-14,PlayableOwner.Player,PlayableEntityKind.Shkval);var goal=new NavPoint(-10,-14);
            Assert.AreEqual(PlayableCommandStatus.Applied,SendAiMove(id,goal));var queue=Queue(id);Assert.NotNull(queue.Pending);Assert.True(queue.PendingAiRouteViable);
            var request=nav.PendingRequestFor(id);Assert.NotNull(request);
            bool SameOrder(PlayableAiAction action,PlayableUnitQueueSnapshot q,string policy=AiArmyPlanner.Policy)
            {
                var actor=new PlayableEntitySnapshot(id,PlayableOwner.Player,PlayableEntityKind.Shkval,new NavPoint(-14,-14),100,false,0,0,0,queue:q);
                var method=typeof(PlayableAiOwnerLoop).GetMethod("SameOrder",BindingFlags.Static|BindingFlags.NonPublic);Assert.NotNull(method,"SameOrder helper");
                return (bool)method.Invoke(null,new object[]{action,actor,policy,true,"player-1",1L});
            }
            var profile=PlayableProfile.Default;
            PlayableAiAction Action(NavPoint target,PlayableCommandKind kind=PlayableCommandKind.Move)=>new PlayableAiAction(900,"player-1",profile.ProfileId,profile.Revision,1,1,kind,new[]{id},target,seed:19092026,sourceIdentity:PlayableAiOpeningComposition.SourceIdentity);
            var hasLiveMove=typeof(AiTacticalExecutor).GetMethod("HasLivePendingMove",BindingFlags.Static|BindingFlags.NonPublic);Assert.NotNull(hasLiveMove);
            var actor=new PlayableEntitySnapshot(id,PlayableOwner.Player,PlayableEntityKind.Shkval,new NavPoint(-14,-14),100,false,0,0,0,queue:queue);
            Assert.True((bool)hasLiveMove.Invoke(null,new object[]{actor,goal}),"The tactical helper must skip its exact viable owner-bound pending Move.");
            Assert.False((bool)hasLiveMove.Invoke(null,new object[]{actor,new NavPoint(goal.X,goal.Z+1)}),"A changed artillery position remains eligible.");
            Assert.True(SameOrder(Action(goal),queue),"An exact owner-bound live Move route is already the selected mission order.");
            Assert.False(SameOrder(Action(new NavPoint(goal.X,goal.Z+1)),queue),"A changed target must remain eligible for a new command.");
            Assert.False(SameOrder(Action(goal),queue,"scout"),"The mission deduplication must not consume another policy's command.");
            Assert.False(SameOrder(Action(goal,PlayableCommandKind.AttackMove),queue),"A changed command kind must not be hidden by the pending Move.");
            Call("RecordTacticalRouteFailure",request,NavigationOutcome.Unreachable);queue=Queue(id);
            actor=new PlayableEntitySnapshot(id,PlayableOwner.Player,PlayableEntityKind.Shkval,new NavPoint(-14,-14),100,false,0,0,0,queue:queue);
            Assert.False(queue.PendingAiRouteViable);Assert.False((bool)hasLiveMove.Invoke(null,new object[]{actor,goal}),"A terminal route remains retryable.");Assert.False(SameOrder(Action(goal),queue),"A terminal route must leave the normal retry path available.");
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},goal),"A human replacement still preempts the AI route.");queue=Queue(id);
            actor=new PlayableEntitySnapshot(id,PlayableOwner.Player,PlayableEntityKind.Shkval,new NavPoint(-14,-14),100,false,0,0,0,queue:queue);
            Assert.False((bool)hasLiveMove.Invoke(null,new object[]{actor,goal}),"A human-owned route is never treated as the native AI Move.");
            Assert.False(queue.PendingAiRouteViable);Assert.False(SameOrder(Action(goal),queue),"A human-owned pending order is never mistaken for the AI mission route.");
        }
        [Test]public void PresentGroupAllocationMetadataRejectsPartialUnknownAndMalformedTails()
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14);Send(new[]{a},new NavPoint(-12,-14));Send(new[]{b},new NavPoint(-16,-14));
            foreach(Action<NavigationSessionState> corrupt in new Action<NavigationSessionState>[]{s=>s.GroupLayoutVersion=2,s=>s.GroupLayouts=null,s=>s.GroupKeys[1]=s.GroupKeys[0],s=>s.MemberGroupKeys[0]=99999,s=>s.GroupLayouts[0]=new[]{-1}})
            {
                using var state=nav.CaptureState();
                corrupt(state);
                var sourceGeometry=((PlayableDomain)domain).Geometry;
                var detachedGeometry=new NavGeometry(sourceGeometry.HalfExtent,sourceGeometry.Obstacles.ToArray(),sourceGeometry.Revision);
                var restored=new NavigationSession(1,detachedGeometry,profile.Navigation){UsesRecastGroundRoutes=profile.UsesRecastGroundRoutes};
                try{Assert.Throws<ArgumentException>(()=>restored.RestoreState(state));}
                finally{restored.DestroyNavigationAuthority();}
            }
        }
        [Test]public void PriorGroupWireThreeRetainsTerminalAttemptProof()
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));Assert.True(nav.Requests.TryDequeue(out var request));nav.Answers.TryEnqueue(new NavigationAnswer(request,Array.Empty<NavPoint>()));nav.ApplyResults();var state=nav.CaptureState();Assert.Greater(state.Crowd.Units.Single(u=>u.Id==id).FailedRequest,0);
            Assert.AreEqual(0,state.Requests.Length);Assert.AreEqual(0,state.InstalledExecutions.Length);
            var world=PlayableWorldState.Decode((byte[])Call("CaptureWorldBytes",7,"queue-test"));int tag=QueueLegacyLayout.Tag(world.Navigation,0x47525031);BitConverter.GetBytes(3).CopyTo(world.Navigation,tag+4);int tail=12+8*state.GroupKeys.Length+4*state.MemberGroupKeys.Length+state.GroupLayouts.Sum(layout=>4+4*layout.Length)+
                12+4*(state.ProbeAnswers.Length+state.AnswerMailbox.Length+state.BarrierAnswers.Length)+4+16*state.TechnicalFailures.Length+
                20+4+state.Groups.Sum(g=>37+12*g.Members.Length)+QueueLegacyLayout.InstalledLayoutTailBytes(state); // v6 corridor, v7 march, v8 allocation layout
            world.Navigation=world.Navigation.Take(world.Navigation.Length-tail).ToArray();domain=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{world.Encode(),PlayableProfile.Default,7,"queue-test"});nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);Assert.AreEqual(request.Request,nav.Crowd.Units.Single(u=>u.Id==id).FailedRequest);Assert.NotNull(Queue(id).Pending);Restore();Assert.NotNull(Queue(id).Pending);
        }
        [Test]public void SpatialAndQueueSlotReuseSurvivesNonSortedAndEmptyMapRestore()
        {
            UseActualRoutes();
            Call("BindMatchSeed",7);int a=Spawn(-14,-14),b=Spawn(-18,-14),c=Spawn(-22,-14);
            Send(new[]{b},new NavPoint(-18,-14));Deliver();Step();Send(new[]{a},new NavPoint(-14,-14));Deliver();Step();Send(new[]{c},new NavPoint(-20,-14));Deliver();Step();
            Send(new[]{b},default,PlayableCommandKind.Stop);Send(new[]{a},default,PlayableCommandKind.Stop);
            void CompareAndReuse(int id)
            {
                var original=(PlayableDomain)domain;
                try
                {
                    Restore(keepSource:true);
                    // The independent oracle compares the lazy port binding on both worlds.
                    _=original.Navigation.RoutePort;
                    _=nav.RoutePort;
                    var expected=PlayableWorldRestoreTests.FactBytes(original,true);
                    var actual=PlayableWorldRestoreTests.FactBytes(domain,true);
                    CollectionAssert.AreEqual(expected,actual,"Exact authority after restoring slot layout");
                    CollectionAssert.AreEqual(PlayableWorldRestoreTests.FactBytes(original,true,false),PlayableWorldRestoreTests.FactBytes(original,true,true),"uncached original authority");
                    CollectionAssert.AreEqual(PlayableWorldRestoreTests.FactBytes(domain,true,false),PlayableWorldRestoreTests.FactBytes(domain,true,true),"uncached restored authority");
                    var command=new PlayableCommand(1,++sequence,"player-1",PlayableCommandKind.Move,new[]{id},new NavPoint(-12,-14)).AsHuman();
                    Assert.AreEqual(Call("Apply",command,null),original.Apply(command,out _));
                    Assert.AreEqual(PlayableWorldRestoreTests.Facts(original,true),PlayableWorldRestoreTests.Facts(domain,true),"identical live order and LIFO reuse after restore");
                }
                finally
                {
                    if(!ReferenceEquals(original,domain))original.DestroyOwnedNavigation();
                }
            }
            CompareAndReuse(b);Send(new[]{a,b,c},default,PlayableCommandKind.Stop);CompareAndReuse(a);
        }
        [TestCase(3)][TestCase(4)]public void PriorQueueWireWithoutLayoutTailRemainsExplicitlyReadable(int version)
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));var world=PlayableWorldState.Decode((byte[])Call("CaptureWorldBytes",7,"queue-test"));int size=0;
            foreach(string name in new[]{"spatialExecutions","spatialCompletions","tacticalQueues"}){var map=(System.Collections.IDictionary)D.GetField(name,F).GetValue(domain);var layout=(int[])map.GetType().GetMethod("CaptureLayout").Invoke(map,null);size+=8+4*(map.Count+layout.Length);}
            int tag=QueueLegacyLayout.Tag(world.Domain,0x54514631);BitConverter.GetBytes(4).CopyTo(world.Domain,tag+4);world.Domain=world.Domain.Take(world.Domain.Length-size).ToArray();if(version==3)world.Domain=QueueLegacyLayout.QueueFourToThree(world.Domain);domain=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{world.Encode(),PlayableProfile.Default,7,"queue-test"});nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);Assert.NotNull(Queue(id).Pending);Restore();Assert.NotNull(Queue(id).Pending);
        }
        [TestCase(false)][TestCase(true)]public void QueueSlotTailRejectsDuplicateAndUnknownLiveKeys(bool unknown)
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14);Send(new[]{a},new NavPoint(-12,-14));Send(new[]{b},new NavPoint(-16,-14));var world=PlayableWorldState.Decode((byte[])Call("CaptureWorldBytes",7,"queue-test"));var map=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);var layout=(int[])map.GetType().GetMethod("CaptureLayout").Invoke(map,null);int start=world.Domain.Length-8-4*(map.Count+layout.Length);BitConverter.GetBytes(unknown?99999:BitConverter.ToInt32(world.Domain,start+4)).CopyTo(world.Domain,start+8);
            var error=Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{world.Encode(),PlayableProfile.Default,7,"queue-test"}));Assert.IsInstanceOf<ArgumentException>(error.InnerException);
        }
        [Test]public void InvalidPresentQueueSlotLayoutIsRejectedWithoutWeakeningWorldBinding()
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");var world=PlayableWorldState.Decode(bytes);Array.Copy(BitConverter.GetBytes(-1),0,world.Domain,world.Domain.Length-4,4);
            var error=Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{world.Encode(),PlayableProfile.Default,7,"queue-test"}));Assert.IsInstanceOf<ArgumentException>(error.InnerException);
        }
        [Test]public void QueuedCommandRetainsAllConstructorFieldsAcrossRestore()
        {
            int id=Spawn(-14,-14);var command=new PlayableCommand(1,++sequence,"player-1",PlayableCommandKind.Move,new[]{id},new NavPoint(-12,-14),pad:1,siteId:1,slotId:2,buildingKind:PlayableBuildingKind.Factory,parentId:1,productionOrderId:9,unitKind:PlayableEntityKind.Shkval,researchKind:PlayableResearchKind.ShkvalGuidance,origin:PlayableOrderOrigin.Human);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call("Apply",command,null));Restore();var execution=InternalExecution(id,"Pending");var issuance=execution.GetType().GetField("Issuance",F).GetValue(execution);var saved=(PlayableCommand)issuance.GetType().GetField("Command",F).GetValue(issuance);
            Assert.AreEqual(command.Pad,saved.Pad);Assert.AreEqual(command.SiteId,saved.SiteId);Assert.AreEqual(command.SlotId,saved.SlotId);Assert.AreEqual(command.BuildingKind,saved.BuildingKind);Assert.AreEqual(command.ParentId,saved.ParentId);Assert.AreEqual(command.ProductionOrderId,saved.ProductionOrderId);Assert.AreEqual(command.UnitKind,saved.UnitKind);Assert.AreEqual(command.ResearchKind,saved.ResearchKind);
        }
        [Test]public void PendingReplacementPreservesOldBehaviorAndSurvivesOldArrival()
        {
            UseActualRoutes();
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));Deliver();Step(2);var old=Queue(id).Active;
            Send(new[]{id},new NavPoint(-14,-10));Assert.AreEqual(old.CommandSequence,Queue(id).Active.CommandSequence);Assert.NotNull(Queue(id).Pending);Restore();Assert.AreEqual(old.CommandSequence,Queue(id).Active.CommandSequence);
            Step(100);Assert.True(nav.IsPending(id));Assert.Null(Queue(id).Active);Assert.Null(Queue(id).Completion);Restore();Assert.NotNull(Queue(id).Pending);
            Advance();Assert.AreEqual(2,Queue(id).Completion.Order.Sequence);Assert.Null(Queue(id).Pending);
        }
        [Test]public void IndependentRecipientsShareIssuanceAndRootWithDifferentActivationRevision()
        {
            UseActualRoutes();
            int a=Spawn(-14,-14),b=Spawn(-22,-14);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{a},new NavPoint(-12,-14)));
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{b},new NavPoint(-18,-14)));
            Deliver();
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{a,b},new NavPoint(-10,-12),append:true));
            long issuance=Queue(a).Deferred[0].IssuanceId;Assert.AreEqual(issuance,Queue(b).Deferred[0].IssuanceId);
            long ga=0,gb=0,ra=0,rb=0;
            for(int k=0;k<350;k++){Deliver();Step();var qa=Queue(a);var qb=Queue(b);if(qa.Active?.IssuanceId==issuance){ga=qa.Active.GroupId;ra=qa.Active.ActivationRevision;}if(qb.Active?.IssuanceId==issuance){gb=qb.Active.GroupId;rb=qb.Active.ActivationRevision;}}
            TestContext.WriteLine(Newtonsoft.Json.JsonConvert.SerializeObject(new{queueA=Queue(a),queueB=Queue(b),
                actors=nav.Crowd.Units.Where(u=>u.Id==a||u.Id==b).Select(u=>new{u.Id,u.Position,u.Goal,u.Outcome})}));
            Assert.Greater(ga,0);Assert.AreEqual(ga,gb);Assert.AreNotEqual(ra,rb);
        }
        [Test]public void MixedChainAndDeadTargetSkipActivateFollowingMoveInSameTick()
        {
            UseActualRoutes();
            int id=Spawn(-14,-14),enemy=Spawn(-10,-14,PlayableOwner.Enemy);
            Send(new[]{id},new NavPoint(-12,-14));Send(new[]{id},new NavPoint(-12,-12),PlayableCommandKind.AttackMove,true);
            Send(new[]{id},default,PlayableCommandKind.Attack,true,enemy);Send(new[]{id},new NavPoint(-14,-12),append:true);
            Call("Damage",enemy,10000);Advance(350);Assert.AreEqual(4,Queue(id).Completion.Order.Sequence);Assert.Null(Queue(id).Active);Assert.Zero(Queue(id).Deferred.Count);
        }
        [TestCase(PlayableCommandKind.Stop)][TestCase(PlayableCommandKind.Hold)]public void StopAndHoldCancelRecipientOnly(PlayableCommandKind kind)
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14);Send(new[]{a,b},new NavPoint(-12,-14));Send(new[]{a,b},new NavPoint(-10,-14),append:true);
            Send(new[]{a},default,kind);Assert.Null(Queue(a));Assert.AreEqual(1,Queue(b).Deferred.Count);Assert.False(nav.IsPending(a));
        }
        [Test]public void AppendFollowIsSilentNoOp()
        {
            int a=Spawn(-14,-14),leader=Spawn(-18,-14);Send(new[]{a},new NavPoint(-12,-14));Send(new[]{a},new NavPoint(-10,-14),append:true);var before=Queue(a);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{a},default,PlayableCommandKind.Follow,true,leader));Assert.AreEqual(before.Pending.IssuanceId,Queue(a).Pending.IssuanceId);Assert.AreEqual(1,Queue(a).Deferred.Count);
        }
        [Test]public void QueueMetadataRejectsFractionalAndInvalidValues()
        {
            var data=PlayableProfile.Default.CopyData();Assert.AreEqual(64,PlayableProfile.Default.UnitOrderQueueLimit);Assert.AreEqual("orders",PlayableProfileMetadata.Fields.Single(f=>f.Path=="system.unitOrderQueueLimit").Unit);
            data.unitOrderQueueLimit=64.5;Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));data.unitOrderQueueLimit=0;Assert.Throws<ArgumentException>(()=>PlayableProfile.Create(data));
        }
        void Relocate(int id,NavPoint p){Assert.True(nav.Crowd.TryGet(id,out var actor));typeof(NavUnit).GetProperty("Position").SetValue(actor,p);typeof(NavUnit).GetProperty("Location").SetValue(actor,new NavLocation(p,NavLocation.FlatSurface));Call("RefreshVision");}
        [Test]public void AliveAnchorClearanceHoldsThenLeavingAnchorActivatesNext()
        {
            int id=Spawn(-12,-26),enemy=Spawn(2,-26,PlayableOwner.Enemy);Send(new[]{id},new NavPoint(-10,-26),PlayableCommandKind.AttackMove);Send(new[]{id},new NavPoint(-14,-26),append:true);
            Advance(180);Assert.AreEqual(1,Queue(id).Active.CommandSequence);Assert.Null(Queue(id).Completion);Assert.AreEqual(1,Queue(id).Deferred.Count);Assert.AreEqual(NavigationOutcome.Arrived,nav.Crowd.Units.Single(u=>u.Id==id).Outcome);
            Restore();Assert.AreEqual(1,Queue(id).Active.CommandSequence);Relocate(enemy,new NavPoint(4,-26));Step();Assert.AreEqual(2,Queue(id).Pending.CommandSequence);Assert.Zero(Queue(id).Deferred.Count);Advance();Assert.AreEqual(2,Queue(id).Completion.Order.Sequence);
        }
        [Test]public void HiddenAliveDirectAttackRetainsIntentWithoutHiddenRoutesAndDeathAdvancesSameTick()
        {
            Assert.True(((PlayableDomain)domain).TrySetUnitWrecksEnabled(false),"Isolate unit death from explicit wreck clearing.");
            int id=Spawn(-14,-14),enemy=Spawn(-9,-14,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{id},new NavPoint(-12,-12),append:true);Step();
            Relocate(enemy,new NavPoint(20,20));long requests=nav.CaptureState().RequestSequence;Step(5);Assert.AreEqual(requests,nav.CaptureState().RequestSequence);Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);Assert.Zero(Queue(id).Active.VisibleTargetId);Assert.Null(Queue(id).Completion);Assert.Null(Queue(id,PlayableOwner.Enemy));
            Restore();Assert.Zero(Queue(id).Active.VisibleTargetId);Call("Damage",enemy,10000);Step();Assert.AreEqual(2,Queue(id).Pending.CommandSequence);Assert.Zero(Queue(id).Deferred.Count);
        }
        [Test]public void OldCombatResumesWithPendingReplacementAndLatePreRestoreResultCannotApply()
        {
            UseActualRoutes();
            int id=Spawn(-14,-14),enemy=Spawn(-8,-14,PlayableOwner.Enemy);Send(new[]{id},new NavPoint(-4,-14),PlayableCommandKind.AttackMove);Deliver();Step();Assert.False(nav.Crowd.Units.Single(u=>u.Id==id).Moving);
            Send(new[]{id},new NavPoint(-14,-10));Assert.True(nav.Requests.TryDequeue(out var old));Assert.True(nav.Requests.TryEnqueue(old));
            Relocate(enemy,new NavPoint(20,20));Step();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.True(nav.IsPending(id));Restore();
            Assert.Throws<InvalidOperationException>(()=>nav.Answers.TryEnqueue(new NavigationAnswer(old,new[]{old.Goal})));
            nav.ApplyResults();Assert.True(nav.IsPending(id));Assert.AreEqual(1,Queue(id).Active.CommandSequence);Deliver();Assert.AreEqual(2,Queue(id).Active.CommandSequence);Assert.Null(Queue(id).Pending);
        }
        [Test]
        public void ReinforcementFindsUnoccupiedVisibleSlotWithinArrivalZone()
        {
            var rally = new NavPoint(-8, -14);
            int mover = Spawn(-14, -14);
            int occupant = Spawn(rally.X, rally.Z);
            var blocked = nav.FindNearbyFreeArrival(mover, rally, 3, _ => true);
            Assert.IsTrue(blocked.HasValue);
            Assert.That(NavFormationLayout.SquaredDistance(rally, blocked.Value.Position), Is.InRange(1.44 * 1.44, 9));
            Assert.IsFalse(nav.FindNearbyFreeArrival(mover, rally, 3, _ => false).HasValue);
            Assert.IsFalse(nav.FindNearbyFreeArrival(mover, rally, 1, _ => true).HasValue);

            Relocate(occupant, new NavPoint(-8, -18));
            Assert.AreEqual(rally, nav.FindNearbyFreeArrival(mover, rally, 3, _ => true)?.Position);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FollowResumesAfterItsReplacementRouteFails(bool restore)
        {
            UseArrivalFailureFixture();
            int follower = Spawn(-20, -14);
            int leader = Spawn(-12, -14);
            Assert.AreEqual(PlayableCommandStatus.Applied,
                Send(new[]{follower}, default, PlayableCommandKind.Follow, target:leader));
            Assert.AreEqual(PlayableCommandStatus.Applied, Send(new[]{follower}, new NavPoint(-20,-9)));
            Assert.True(nav.Requests.TryDequeue(out var replacement));
            Assert.True(nav.Answers.TryEnqueue(new NavigationAnswer(replacement, Array.Empty<NavPoint>())));
            nav.ApplyResults();
            Assert.False(nav.IsPending(follower));
            Assert.AreEqual(2, Queue(follower).Pending.CommandSequence);
            Assert.AreEqual(PlayableCommandStatus.Applied,
                Send(new[]{follower}, new NavPoint(-19,-8), append:true));
            Assert.AreEqual(1, Queue(follower).Deferred.Count);

            if (restore) Restore();
            var actor = nav.Crowd.Units.Single(u => u.Id == follower);
            Assert.True((bool)Call("TerminalProofMatches", InternalExecution(follower, "Pending"), actor));
            Call("RefreshTacticalQueues");
            Assert.IsNull(Queue(follower).Pending);
            Assert.AreEqual(3, Queue(follower).Deferred.Single().CommandSequence);
            Assert.IsNull(Queue(follower).Completion);

            Step(2);
            var follow = nav.PendingRequestFor(follower);
            Assert.NotNull(follow, "The prior Follow must request a route again.");
            Assert.Greater(follow.Request, replacement.Request);
            Assert.False(follow.Goal.Equals(replacement.Goal));
            var target = nav.Crowd.Units.Single(u => u.Id == leader);
            Assert.LessOrEqual(Math.Sqrt(NavFormationLayout.SquaredDistance(follow.Goal,target.Position)),
                profile.FollowDistance + profile.FollowArrivalTolerance + 1e-9);

            var state = ((PlayableDomain)domain).PlayerSnapshot(0, RuntimeStatus.Running, false,
                new PlayableRuntimeMetrics(0,0,0,0,0), null, 7).Entities.Single(u => u.Id == follower);
            Assert.AreEqual(PlayableTacticalOrderKind.Follow, state.CurrentOrder.Kind);
            Assert.AreEqual(leader, state.CurrentOrder.TargetId);
            Assert.AreEqual(1, state.CurrentOrder.CommandSequence);
            Assert.AreEqual(2, state.OrderStamp.Sequence);
        }

        [Test]
        public void FailedReplacementReleasesHeadWhenOldRouteCannotResume()
        {
            int id = Spawn(-14, -14);
            Send(new[] { id }, new NavPoint(-4, -14), PlayableCommandKind.AttackMove);
            Deliver();
            Send(new[] { id }, new NavPoint(-14, -10));
            while (nav.Requests.TryDequeue(out var request))
                nav.Answers.TryEnqueue(new NavigationAnswer(request, Array.Empty<NavPoint>()));
            nav.ApplyResults();
            Assert.IsFalse(nav.IsPending(id));
            Assert.IsNotNull(Queue(id).Active);

            // Model an old route lost to geometry while a replacement was pending.
            nav.Crowd.Stop(id, false);
            Call("RefreshTacticalQueues");
            Assert.IsNull(Queue(id).Active);
            Assert.IsNull(Queue(id).Completion);
            Assert.IsNotNull(Queue(id).Pending);

            Send(new[] { id }, new NavPoint(-10, -14));
            Deliver();
            Assert.IsTrue(nav.Crowd.Units.Single(u => u.Id == id).Moving);
        }

        [Test]
        public void FailedAttackMoveDoesNotReissueItsTerminalDestination()
        {
            UseArrivalFailureFixture();
            int id = Spawn(-14, -14);
            Assert.AreEqual(PlayableCommandStatus.Applied, SendAiAttackMove(id, new NavPoint(-4, -14)));
            DeliverCertified();
            var actor = nav.Crowd.Units.Single(u => u.Id == id);
            Assert.IsTrue(actor.Moving);
            Assert.IsTrue(nav.Move(id, actor.Goal));
            Assert.IsTrue(nav.Requests.TryDequeue(out var request));
            nav.Answers.TryEnqueue(new NavigationAnswer(request, Array.Empty<NavPoint>()));
            nav.ApplyResults();
            Assert.IsTrue((bool)Call("TerminalProofMatches", InternalExecution(id, "Active"), actor));
            nav.Crowd.Stop(id, false);

            Step();

            Assert.IsFalse(nav.IsPending(id));
            Assert.IsNull(Queue(id).Active);
            Assert.IsNull(Queue(id).Completion);
        }

        [Test]public void FailedReplacementPreservesSuspendedActiveAndDeferredIntentThroughRestore()
        {
            int id=Spawn(-14,-14),enemy=Spawn(-8,-14,PlayableOwner.Enemy);Send(new[]{id},new NavPoint(-4,-14),PlayableCommandKind.AttackMove);Deliver();Step();Send(new[]{id},new NavPoint(-14,-10));
            while(nav.Requests.TryDequeue(out var r))nav.Answers.TryEnqueue(new NavigationAnswer(r,Array.Empty<NavPoint>()));nav.ApplyResults();Assert.False(nav.IsPending(id));Assert.NotNull(Queue(id).Pending);Assert.Greater(nav.Crowd.Units.Single(u=>u.Id==id).Route.Count,0);
            Send(new[]{id},new NavPoint(-12,-10),append:true);Restore();Assert.NotNull(Queue(id).Pending);Assert.AreEqual(1,Queue(id).Deferred.Count);Relocate(enemy,new NavPoint(20,20));Step();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.NotNull(Queue(id).Pending);
        }
        [Test]public void SubsetFollowAndUnitDeathClearOnlyAddressedQueueAndRestartStartsEmpty()
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14),leader=Spawn(-20,-12);Send(new[]{a,b},new NavPoint(-12,-14));Send(new[]{a,b},new NavPoint(-10,-14),append:true);
            Send(new[]{a},default,PlayableCommandKind.Follow,target:leader);Assert.Null(Queue(a));Assert.AreEqual(1,Queue(b).Deferred.Count);Call("Damage",b,10000);Assert.Null(Queue(b));Restore();Assert.Null(Queue(b));Setup();Assert.Null(Queue(a));
        }
        [TestCase(0)][TestCase(1)][TestCase(2)]public void UnknownTruncatedOrMissingQueueExtensionRejects(int mode)
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));Send(new[]{id},new NavPoint(-10,-14),append:true);var w=PlayableWorldState.Decode((byte[])Call("CaptureWorldBytes",7,"queue-test"));int tag=FindTag(w.Domain,0x54514631);
            if(mode==0)w.Domain[tag]^=1;if(mode==1)w.Domain=w.Domain.Take(w.Domain.Length-1).ToArray();if(mode==2)w.Domain=w.Domain.Take(tag).ToArray();
            Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{w.Encode(),PlayableProfile.Default,7,"queue-test"}));
        }
        static int FindTag(byte[] bytes,int tag){for(int k=0;k<bytes.Length-3;k++)if(BitConverter.ToInt32(bytes,k)==tag)return k;Assert.Fail("Missing tag");return -1;}
        [TestCase("prea1")][TestCase("group")][TestCase("surface")]public void RealSchema9ProducerWorldsPreserveBindingStatsAndNoInventedQueue(string format)
        {
            var root=new System.IO.DirectoryInfo(System.IO.Directory.GetCurrentDirectory());while(root!=null&&!System.IO.File.Exists(System.IO.Path.Combine(root.FullName,"unity/Tests/Fixtures/a1q-core-legacy/manifest.json")))root=root.Parent;Assert.NotNull(root);
            var bytes=System.IO.File.ReadAllBytes(System.IO.Path.Combine(root.FullName,"unity/Tests/Fixtures/a1q-core-legacy",format+"-installed.world"));var before=PlayableWorldState.Decode(bytes);
            domain=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,19092026,"a1q-surface-legacy"});nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);
            Assert.AreEqual(9,BitConverter.ToInt32(before.Binding,0));Assert.True(nav.Crowd.Units.Any(u=>u.Moving));Assert.True(nav.Crowd.Units.All(u=>Queue(u.Id)==null));
            var after=PlayableWorldState.Decode((byte[])Call("CaptureWorldBytes",19092026,"a1q-surface-legacy"));Assert.AreEqual(10,BitConverter.ToInt32(after.Binding,0));
            var wire=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.WorldWire",true);CollectionAssert.AreEqual(before.Binding,(byte[])wire.GetMethod("Binding",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{PlayableProfile.Default,true}));
        }
        [TestCase("Arrived")][TestCase("Failed")]public void ImpossibleActivePhaseCannotMintCompletionAfterRestore(string flag)
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-10,-14));Deliver();Step();
            var queues=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);var q=queues[id];var active=q.GetType().GetField("Active",F).GetValue(q);active.GetType().GetField(flag,F).SetValue(active,true);
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-test"}));
        }
        [TestCase("sparse")][TestCase("reordered")][TestCase("empty")]public void SparseArrivalLedgerKeepsLayoutThroughColdRestoreAndNextCommandCopy(string shape)
        {
            UseCertifiedFlatArrival();
            UseActualRoutes();int actors=shape=="empty"?1:7;var ids=Enumerable.Range(0,actors).Select(i=>Spawn(-18+i*2,-26)).ToArray();
            // Single human Move uses an exact endpoint and bypasses reservations.
            foreach(int id in ids){var actor=nav.Crowd.Units.Single(u=>u.Id==id);Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(actor.Position.X,-23),PlayableCommandKind.AttackMove));}Deliver();Assert.AreEqual(actors,nav.ArrivalReservations.Count);
            if(shape=="reordered"){Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{ids[0]},default,PlayableCommandKind.Stop));Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{ids[0]},new NavPoint(-18,-23),PlayableCommandKind.AttackMove));Deliver();Assert.AreEqual(7,nav.ArrivalReservations.Count);}
            else if(shape=="empty"){Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{ids[0]},default,PlayableCommandKind.Stop));Assert.Zero(nav.ArrivalReservations.Count);}
            else{foreach(int id in ids.Take(6))Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},default,PlayableCommandKind.Stop));Assert.AreEqual(1,nav.ArrivalReservations.Count);}
            string CopyInfo()
            {
                var map=(System.Collections.Generic.IDictionary<long,NavigationArrivalReservation>)typeof(NavigationSession).GetField("arrivalLedger",F).GetValue(nav);
                var budget=nav.PhysicalHostBudget;long operation=(long)typeof(NavigationSession).GetField("authorityOperationIdentity",F).GetValue(nav);
                Assert.True(budget.TryOpenScope(NavigationPreparationKind.Reconstruction,nav.Generation,nav.Admission.PublicationIdentity,out var scope));
                using(scope){
                    var method=typeof(NavigationSession).GetMethod("CopyCommandMap",F).MakeGenericMethod(typeof(long),typeof(NavigationArrivalReservation));var copy=(NavigationCommandSlots<long,NavigationArrivalReservation>)method.Invoke(nav,new object[]{map,0,scope,operation,null,-1});
                    try{
                        string Slots()=>string.Join(",",Enumerable.Range(0,copy.Capacity).Select(i=>copy.TryReadSlot(i,out var key,out _)?i+":"+key:i+":hole"));
                        var prior=copy.Count+"/"+copy.Capacity+" layout="+string.Join(",",copy.CaptureLayout())+" slots="+Slots();if(copy.Count==copy.Capacity)return prior+" full";if(copy.Count==0)return prior+" empty";var row=map.First();copy.AddPreparing(long.MaxValue,row.Value,(map as NavigationCommandSlots<long,NavigationArrivalReservation>)?.OwnerFor(row.Key));return prior+" inserted="+Slots();
                    }finally{copy.ReleaseStorage();}
                }
            }
            var before=CopyInfo();var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Restore();CollectionAssert.AreEqual(bytes,(byte[])Call("CaptureWorldBytes",7,"queue-test"));var after=CopyInfo();TestContext.Out.WriteLine("hot "+before+" cold "+after);Assert.AreEqual(before,after,"same CopyCommandMap added0 and one free-slot insertion");
            var prior=(byte[])Call("CaptureWorldBytes",7,"queue-test");var budget=new NavigationRetentionBudget();NavigationHostRoot host=null;NavigationAuthorityOwners authority=null;
            try{
                NavigationSession.DecodeDetachedHostAuthority(nav.CaptureState().HostAuthority,budget,out host,out authority);Assert.True(authority.HasLedgerLayout);var order=authority.LedgerRowOrder.ReadOnlyBacking;var mutation=order.Length==0?authority.LedgerLayout.ReadOnlyBacking:order;int mutationIndex=order.Length==0?1:0,original=mutation[mutationIndex],invalid=order.Length==0?authority.LedgerLayout[0]:order.Length;
                byte[] malformed;
                Assert.True(budget.TryOpenScope(NavigationPreparationKind.Capture,nav.Generation,1,out var capture));
                using(capture){
                    NavigationHostEnvelope envelope=null;NavigationCaptureBytes output=null;
                    try{mutation[mutationIndex]=invalid;envelope=NavigationHostEnvelope.CreateOwned(host,authority,capture.OwnedReservation(),nav.Admission.PublicationIdentity);output=NavigationCaptureBytes.Write(capture.OwnedReservation(),writer=>NavPhysicalBodyWire.WriteTo(writer,envelope,capture.OwnedReservation()));malformed=(byte[])output.Bytes.Clone();}
                    finally{mutation[mutationIndex]=original;output?.Dispose();envelope?.ReleaseStorage();}
                }
                var rejectedBudget=new NavigationRetentionBudget();Assert.Throws<ArgumentException>(()=>NavigationSession.DecodeDetachedHostAuthority(malformed,rejectedBudget,out _,out _));Assert.Zero(rejectedBudget.PhysicalBytes);Assert.Zero(rejectedBudget.HeldBytes);Assert.Zero(rejectedBudget.ActiveScopes);
                var stagingBudget=new NavigationRetentionBudget();int stagingDenied=0;long stagingRequest=64L+2048L+128L*(authority.LedgerRowOrder.Count+(long)authority.LedgerLayout[0]);
                stagingBudget.AllocationAdmission=amount=>{if(amount==stagingRequest&&stagingBudget.ActiveScopes==4){stagingDenied++;return false;}return true;};
                object unexpected=null;
                try{var error=Assert.Throws<TargetInvocationException>(()=>unexpected=D.GetMethod("RestoreWorldBytesAdmitted",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{prior,profile,7,"queue-test",stagingBudget}));Assert.IsInstanceOf<InvalidOperationException>(error.InnerException);Assert.AreEqual(1,stagingDenied);Assert.Zero(stagingBudget.PhysicalBytes);Assert.Zero(stagingBudget.HeldBytes);Assert.Zero(stagingBudget.ActiveScopes);}
                finally{stagingBudget.AllocationAdmission=null;if(unexpected!=null)D.GetMethod("DestroyOwnedNavigation",F).Invoke(unexpected,null);}

                Assert.True(budget.TryOpenScope(NavigationPreparationKind.Reconstruction,nav.Generation,1,out var scope));
                using(scope){
                    long physical=budget.PhysicalBytes,held=budget.HeldBytes;
                    try{mutation[mutationIndex]=invalid;Assert.Throws<ArgumentException>(()=>authority.ValidateLedgerLayout(scope.OwnedReservation()));}
                    finally{mutation[mutationIndex]=original;}
                    Assert.AreEqual(physical,budget.PhysicalBytes);Assert.AreEqual(held,budget.HeldBytes);int denied=0;long request=128L+authority.LedgerLayout[0]+order.Length;
                    budget.AllocationAdmission=bytes=>{if(bytes==request){denied++;return false;}return true;};
                    try{Assert.Throws<InvalidOperationException>(()=>authority.ValidateLedgerLayout(scope.OwnedReservation()));Assert.AreEqual(1,denied);Assert.AreEqual(physical,budget.PhysicalBytes);Assert.AreEqual(held,budget.HeldBytes);}
                    finally{budget.AllocationAdmission=null;}
                }
            }finally{host?.Release();authority?.Release();}Assert.Zero(budget.PhysicalBytes);Assert.Zero(budget.HeldBytes);Assert.Zero(budget.ActiveScopes);CollectionAssert.AreEqual(prior,(byte[])Call("CaptureWorldBytes",7,"queue-test"),"malformed/refused detached metadata leaves live world unchanged");
        }
        [TestCase(false)][TestCase(true)]public void CombatStopRetiresCancelledChaseAttemptAndRestoresExactly(bool installed)
        {
            UseActualRoutes();int id=Spawn(-14,-26),enemy=Spawn(-2,-26,PlayableOwner.Enemy);
            Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Step();Assert.True(nav.IsPending(id));
            if(installed){Deliver();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.True((bool)Call("CombatMove",id,new NavPoint(-14,-24)));Assert.True(nav.IsPending(id));}
            var active=InternalExecution(id,"Active");var type=active.GetType();long cancelled=(long)type.GetField("AttemptRequest",F).GetValue(active),route=(long)type.GetField("RouteRequest",F).GetValue(active);
            Assert.Greater(cancelled,route);Call("CombatStop",id);Assert.False(nav.IsPending(id));Assert.False(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.AreEqual(route,type.GetField("AttemptRequest",F).GetValue(active));Assert.Null(type.GetField("TerminalFailure",F).GetValue(active));
            var before=(byte[])Call("CaptureWorldBytes",7,"queue-test");Restore();CollectionAssert.AreEqual(before,(byte[])Call("CaptureWorldBytes",7,"queue-test"));Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);
            Assert.True((bool)Call("CombatMove",id,new NavPoint(-14,-24)));Deliver();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Restore();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);
        }
        [Test]public void AttackAfterHostFrontierAdvanceCommitsOrderAndQueueExactlyOnce()
        {
            int id=Spawn(-14,-26),enemy=Spawn(-8,-26,PlayableOwner.Enemy),neighbor=Spawn(-18,-26);var kernel=new CertifiedRouteKernel();NavigationHostRoot newest=null;int rendezvous=0,boundaries=0;
            var geometry=(NavGeometry)D.GetProperty("Geometry",F).GetValue(domain);PlayableRouteBinding Binding()=>new PlayableRouteBinding(geometry,PlayableProfile.Default,nav.Admission,nav.RoutePort);
            var units=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);var unit=units[id];object Field(string name)=>unit.GetType().GetField(name).GetValue(unit);
            try{
                Assert.True(nav.Move(neighbor,new NavPoint(-16,-26)));nav.SetFormationContact(neighbor,false,1);
                kernel.PauseAtPhysicalBoundary=()=>true;kernel.Pump(Binding(),4);long revision=(long)D.GetField("nextOrderRevision",F).GetValue(domain);
                nav.AfterStopPreparationForQa=_=>{
                    rendezvous++;Assert.AreEqual(0,(int)Field("Target"),"Stop preparation precedes the attack mutation");Assert.Null(Field("LastOrder"),"Order stamping must still be pending");
                    kernel.PauseAtPhysicalBoundary=()=>++boundaries>1;kernel.Pump(Binding(),4);newest=nav.PinCommittedHostRoot();Assert.AreEqual(CertifiedRouteKernel.PumpStage.ArrivalAdvance,newest.Frontier.Stage);
                };
                var attack=new PlayableCommand(1,1,"player-1",PlayableCommandKind.Attack,new[]{id},targetId:enemy).AsHuman();
                var refused=((PlayableDomain)domain).Apply(attack,out _);
                Assert.AreEqual(PlayableCommandStatus.Overflow,refused,"A changed solver frontier invalidates the staged tactical stop.");
                Assert.AreEqual(1,rendezvous);Assert.AreEqual(2,boundaries);
                Assert.Null(Queue(id));Assert.Null(Field("LastOrder"));
                Assert.AreEqual(revision,D.GetField("nextOrderRevision",F).GetValue(domain));
                nav.AfterStopPreparationForQa=null;
                Assert.AreEqual(PlayableCommandStatus.Applied,((PlayableDomain)domain).Apply(attack,out _));
                var stamp=(PlayableOrderStamp)Field("LastOrder");Assert.AreEqual(revision,stamp.Revision);Assert.AreEqual(1,stamp.Sequence);Assert.AreEqual(PlayableCommandKind.Attack,stamp.Kind);Assert.AreEqual(revision+1,(long)D.GetField("nextOrderRevision",F).GetValue(domain));
                var queue=Queue(id);Assert.NotNull(queue.Active);Assert.Null(queue.Pending);Assert.Zero(queue.Deferred.Count);Assert.AreEqual(1,queue.Active.CommandSequence);Assert.AreEqual(revision,queue.Active.ActivationRevision);Assert.AreEqual(enemy,queue.Active.VisibleTargetId);Assert.AreEqual(nav.GroupFor(id).GroupId,queue.Active.GroupId);Assert.AreEqual(2,nav.GroupOrders.Count);
                var current=nav.PinCommittedHostRoot();try{Assert.AreSame(newest,current);}finally{current.Release();}
                Assert.AreEqual(1,nav.GroupFor(neighbor).Members.Single().ContactTick);kernel.PauseAtPhysicalBoundary=null;kernel.Pump(Binding(),4);Assert.Zero(nav.PhysicalHostBudget.ActiveScopes);Assert.Zero(nav.PhysicalHostBudget.HeldBytes);
            }finally{newest?.Release();nav.AfterStopPreparationForQa=null;kernel.PauseAtPhysicalBoundary=null;kernel.Clear();nav.ReleaseCommittedHostRoot();Call("DestroyOwnedNavigation");Assert.Zero(nav.PhysicalHostBudget.PhysicalBytes);Assert.Zero(nav.PhysicalHostBudget.HeldBytes);Assert.Zero(nav.PhysicalHostBudget.ActiveScopes);}
        }
        [Test]public void VisibleOutOfRangeAttackChasesAndTargetDeathActivatesTailAfterRestore()
        {
            UseActualRoutes();
            Assert.True(((PlayableDomain)domain).TrySetUnitWrecksEnabled(false),"Isolate unit death from explicit wreck clearing.");
            int id=Spawn(-14,-26),enemy=Spawn(-2,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{id},new NavPoint(-12,-26),append:true);Step();Assert.True(nav.IsPending(id));Restore();Deliver();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Call("Damage",enemy,10000);Step();Assert.AreEqual(2,Queue(id).Pending.CommandSequence);
        }
        [Test]public void NativeAttackWithoutReplacementKeepsOriginalChaseIdentityAcrossRestore()
        {
            UseActualRoutes();
            actualHost.Service(new PlayableRouteBinding((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain),PlayableProfile.Default,nav.Admission,nav.RoutePort),4);
            int id=Spawn(-14,-26),enemy=Spawn(-2,-26,PlayableOwner.Enemy);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy));
            var original=Queue(id).Active;Assert.NotNull(original);Assert.Null(Queue(id).Pending);
            Assert.True((bool)Call("CombatMove",id,new NavPoint(-8,-26)));Deliver();
            Call("CombatStop",id);Assert.False(nav.Crowd.Units.Single(u=>u.Id==id).Moving);
            Assert.True((bool)Call("CombatMove",id,new NavPoint(-6,-26)));Deliver();
            var actor=nav.Crowd.Units.Single(u=>u.Id==id);Assert.True(actor.Moving);
            Assert.AreEqual(original.GroupId,actor.InstalledGroupId,"Ordinary attack chase must retain its active issuance rather than create an unrelated movement root.");
            Assert.AreEqual(original.ActivationRevision,actor.InstalledRevision);Assert.AreEqual(original.CommandSequence,Queue(id).Active.CommandSequence);
            Restore();Assert.AreEqual(original.GroupId,Queue(id).Active.GroupId);Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);
        }
        [TestCase(PlayableCommandKind.Move)]
        [TestCase(PlayableCommandKind.AttackMove)]
        public void InstalledMoveEndpointClosedByFoundationRetiresWithoutArrivalAfterRestore(PlayableCommandKind kind)
        {
            UseActualRoutes();
            actualHost.Service(new PlayableRouteBinding((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain),
                PlayableProfile.Default,nav.Admission,nav.RoutePort),4);
            var site=((TerritorySiteSnapshot[])Call("SiteSnapshots")).Single(s=>s.Site.Id==1);
            var pad=site.Site.Slots.Single(s=>s.Id==1).Position;
            int id=Spawn(pad.X+7,pad.Z);
            using(nav.RoutePort.AcquireCapture(()=>false))
                Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},pad,kind));
            Deliver();
            var actor=nav.Crowd.Units.Single(u=>u.Id==id);
            Assert.True(actor.Moving);
            Assert.NotNull(Queue(id).Active);
            Assert.AreEqual(pad,actor.Goal);
            var geometryBefore=((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain)).Revision;
            Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));
            using(nav.RoutePort.AcquireCapture(()=>false))Call("AdvanceFoundations");
            var geometry=(NavGeometry)D.GetProperty("Geometry",F).GetValue(domain);
            Assert.Greater(geometry.Revision,geometryBefore);
            Assert.False(geometry.IsFree(pad,actor.Radius));
            Assert.False(nav.IsPending(id));
            Assert.Null(Queue(id)?.Completion,"A closed destination cannot invent arrival.");
            Assert.Null(Queue(id)?.Active,"Geometry publication must retire the invalidated order.");
            Restore();
            Assert.Null(Queue(id)?.Completion);
            Assert.Null(Queue(id)?.Active);
        }

        [Test]public void FoundationEvacuationRetiresReplacedAttackAndRestoresExactly()
        {
            UseActualRoutes();
            actualHost.Service(new PlayableRouteBinding((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain),PlayableProfile.Default,nav.Admission,nav.RoutePort),4);
            var site=((TerritorySiteSnapshot[])Call("SiteSnapshots")).Single(s=>s.Site.Id==1);var pad=site.Site.Slots.Single(s=>s.Id==1).Position;
            int id=Spawn(pad.X,pad.Z),enemy=Spawn(pad.X+8,pad.Z,PlayableOwner.Enemy);
            using(nav.RoutePort.AcquireCapture(()=>false))Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy));
            Assert.NotNull(Queue(id).Active);
            Assert.AreEqual(PlayableCommandStatus.Applied,Call("BuildAt",1,1,PlayableBuildingKind.Factory,1,PlayableOwner.Player,null));
            using(nav.RoutePort.AcquireCapture(()=>false))Call("AdvanceFoundations");Deliver();
            Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving,"Accepted foundation evacuation must produce ordinary physical movement.");
            Assert.Null(Queue(id),"Evacuation replaced the native movement root, so the retired attack/deferred queue cannot remain active.");
            Restore();Assert.Null(Queue(id));Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void RetiredAttackChaseRequiresNewerExactReplacementOnRestore(bool forgedOrder)
        {
            UseArrivalFailureFixture();
            int id=Spawn(-14,-26),enemy=Spawn(-2,-26,PlayableOwner.Enemy);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy));
            Step();
            var chase=nav.PendingRequestFor(id);
            Assert.NotNull(chase);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(-14,-10)));
            var queue=Queue(id);
            Assert.NotNull(queue.Active);
            Assert.NotNull(queue.Pending);
            Assert.AreEqual(PlayableCommandKind.Attack,queue.Active.Kind);
            Assert.AreEqual(PlayableCommandKind.Move,queue.Pending.Kind);
            var replacement=nav.PendingRequestFor(id);
            Assert.Greater(replacement.Request,chase.Request);
            Assert.Greater(replacement.Order,chase.Order);
            if(forgedOrder){
                var active=InternalExecution(id,"Active");
                active.GetType().GetField("AttemptOrder",F).SetValue(active,replacement.Order);
                var invalid=(byte[])Call("CaptureWorldBytes",7,"queue-test");
                var restore=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic);
                var error=Assert.Throws<TargetInvocationException>(()=>restore.Invoke(null,new object[]{invalid,PlayableProfile.Default,7,"queue-test"}));
                StringAssert.Contains("Invalid active queue execution",error.InnerException.Message);
                return;
            }
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");
            Restore();
            CollectionAssert.AreEqual(bytes,(byte[])Call("CaptureWorldBytes",7,"queue-test"));
            Assert.AreEqual(replacement.Request,nav.PendingRequestFor(id).Request);
            Assert.AreEqual(queue.Active.CommandSequence,Queue(id).Active.CommandSequence);
        }

        [Test]public void FailedReplacementKeepsAttackChaseOnOriginalIdentityAcrossRestore()
        {
            UseArrivalFailureFixture();
            Assert.True(((PlayableDomain)domain).TrySetUnitWrecksEnabled(false),"Isolate unit death from explicit wreck clearing.");
            int id=Spawn(-14,-26),enemy=Spawn(-6,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{id},new NavPoint(-14,-10));MaterializeReplacementRequest(id);
            while(nav.Requests.TryDequeue(out var rejected))nav.Answers.TryEnqueue(new NavigationAnswer(rejected,Array.Empty<NavPoint>()));nav.ApplyResults();
            Assert.True((bool)D.GetMethod("TerminalProofMatches",F).Invoke(domain,new object[]{InternalExecution(id,"Pending"),nav.Crowd.Units.Single(u=>u.Id==id)}));var failed=Queue(id);Assert.NotNull(failed.Pending);Assert.AreEqual(2,failed.Pending.CommandSequence);Assert.AreEqual(1,failed.Active.CommandSequence);Assert.Null(failed.Completion);Restore();failed=Queue(id);Assert.AreEqual(2,failed.Pending.CommandSequence);Assert.AreEqual(1,failed.Active.CommandSequence);Send(new[]{id},new NavPoint(-12,-10),append:true);
            Relocate(enemy,new NavPoint(-3,-26));Step();Assert.True(nav.Requests.TryDequeue(out var chase));Assert.AreEqual(failed.Active.GroupId,chase.MemberIdentity.GroupId);Assert.AreEqual(failed.Active.ActivationRevision,chase.MemberIdentity.OrderRevision);Assert.False((bool)InternalExecution(id,"Active").GetType().GetField("Interrupted",F).GetValue(InternalExecution(id,"Active")));Assert.True(nav.Requests.TryEnqueue(chase));
            var qs=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);var pendingExecution=qs[id].GetType().GetField("Pending",F).GetValue(qs[id]);Assert.True((bool)D.GetMethod("TerminalProofMatches",F).Invoke(domain,new object[]{pendingExecution,nav.Crowd.Units.Single(u=>u.Id==id)}));
            Restore();Assert.AreEqual(2,Queue(id).Pending.CommandSequence);Assert.AreEqual(1,Queue(id).Active.CommandSequence);Assert.AreEqual(1,Queue(id).Deferred.Count);Assert.Null(Queue(id).Completion);Assert.True(nav.IsPending(id));var restoredChase=nav.PendingRequestFor(id);Assert.NotNull(restoredChase);Assert.AreEqual(chase.Request,restoredChase.Request);
            DeliverCertified();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Restore();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.True((bool)Call("TargetAlive",enemy));
            Call("Damage",enemy,10000);Step();Assert.Null(Queue(id).Active);Assert.AreEqual(2,Queue(id).Pending.CommandSequence);Assert.AreEqual(1,Queue(id).Deferred.Count);Assert.Null(Queue(id).Completion);Restore();Assert.Null(Queue(id).Active);Assert.AreEqual(2,Queue(id).Pending.CommandSequence);Assert.AreEqual(1,Queue(id).Deferred.Count);Assert.Null(Queue(id).Completion);Send(new[]{id},default,PlayableCommandKind.Stop);Assert.Null(Queue(id));
        }
        [TestCase(false)][TestCase(true)]public void FailedReplacementRejectsForgedTerminalOrChaseRequest(bool corruptChase)
        {
            UseArrivalFailureFixture();
            int id=Spawn(-14,-26),enemy=Spawn(-6,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{id},new NavPoint(-14,-10));MaterializeReplacementRequest(id);while(nav.Requests.TryDequeue(out var rejected))nav.Answers.TryEnqueue(new NavigationAnswer(rejected,Array.Empty<NavPoint>()));nav.ApplyResults();
            Relocate(enemy,new NavPoint(-3,-26));Step();Assert.True(nav.Requests.TryDequeue(out var chase));Assert.True(nav.Requests.TryEnqueue(chase));
            var queues=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);var q=queues[id];var execution=q.GetType().GetField(corruptChase?"Active":"Pending",F).GetValue(q);
            if(corruptChase)execution.GetType().GetField("AttemptRequest",F).SetValue(execution,chase.Request+1);else{var proof=execution.GetType().GetField("TerminalFailure",F).GetValue(execution);proof.GetType().GetField("Request",F).SetValue(proof,chase.Request+1);}
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-test"}));
        }
        [Test,Timeout(60000)]public void FailedAttackChaseCooldownSurvivesRestoreAndRetriesWithoutTimerOverride()
        {
            // Synthetic component fault injection, not an ordinary threaded route-failure witness.
            const double dt=1d/30;const int maximumSteps=128;
            var profile=PlayableProfile.Default;var origin=new NavPoint(-14,-26);var target=new NavPoint(-3,-26);
            string output=System.IO.Path.GetFullPath(Environment.GetEnvironmentVariable("SPACEWARS_C23_COOLDOWN_OUTPUT")??
                System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(),".local/qa/c23-failed-chase-cooldown",Guid.NewGuid().ToString("N")));
            if(System.IO.Directory.Exists(output)&&System.IO.Directory.EnumerateFileSystemEntries(output).Any())throw new InvalidOperationException("Cooldown evidence output must be empty.");
            System.IO.Directory.CreateDirectory(output);
            void Save(string name,object value)=>System.IO.File.WriteAllText(System.IO.Path.Combine(output,name),Newtonsoft.Json.JsonConvert.SerializeObject(value,Newtonsoft.Json.Formatting.Indented));
            object Read(object value,string field){Assert.NotNull(value);var info=value.GetType().GetField(field,F|BindingFlags.Public);Assert.NotNull(info,value.GetType().Name+"."+field);return info.GetValue(value);}
            object Point(NavPoint p)=>new {p.X,p.Z};
            object[] Facts(object[] values)=>values.Select(v=>v is NavLocation location?(object)new {position=Point(location.Position),surface=location.SurfaceId}:v).ToArray();
            long Bits(double value)=>BitConverter.DoubleToInt64Bits(value);
            int id=-1,enemy=-1,steps=0;string phase="preflight";Exception primary=null;var observations=new List<object>();
            double Timer(){var units=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);return (double)Read(units[id],"Repath");}
            long Requests()=>nav.CaptureState().RequestSequence;
            object[] RootIdentity()
            {
                var queue=Queue(id);Assert.NotNull(queue.Active);Assert.Null(queue.Pending);Assert.Null(queue.Completion);Assert.Zero(queue.Deferred.Count);
                Assert.AreEqual(PlayableCommandKind.Attack,queue.Active.Kind);Assert.AreEqual(1,queue.Active.CommandSequence);
                var active=InternalExecution(id,"Active");var issuance=Read(active,"Issuance");var command=(PlayableCommand)Read(issuance,"Command");
                Assert.AreEqual(enemy,command.TargetId);Assert.False((bool)Read(active,"Interrupted"));
                var group=nav.GroupFor(id);var member=group.Members.Single(m=>m.Entity==id);var body=nav.Crowd.Units.Single(u=>u.Id==id);
                Assert.AreEqual(queue.Active.GroupId,group.GroupId);Assert.AreEqual(queue.Active.ActivationRevision,member.OrderRevision);Assert.AreEqual(body.Incarnation,member.Incarnation);
                return new object[]{queue.Active.IssuanceId,queue.Active.GroupId,queue.Active.ActivationRevision,Read(issuance,"Revision"),Read(issuance,"Tick"),
                    Read(active,"Incarnation"),Read(active,"ActivationTick"),Read(active,"Assigned"),group.WorldGeneration,group.CommandSequence,group.IssuedTick,
                    group.OriginalLocation,group.MembershipRevision,member.Entity,member.Incarnation,member.MobilityRevision,member.OrderRevision,body.Incarnation,body.MobilityRevision};
            }
            object[] FailureProof()
            {
                var proof=Read(InternalExecution(id,"Active"),"TerminalFailure");Assert.NotNull(proof);
                return new[]{Read(proof,"Request"),Read(proof,"Order"),Read(proof,"GroupId"),Read(proof,"Revision"),Read(proof,"Incarnation"),Read(proof,"Tick"),Read(proof,"Location"),Read(proof,"Outcome")};
            }
            object[] AttemptProof(){var active=InternalExecution(id,"Active");return new[]{Read(active,"AttemptRequest"),Read(active,"AttemptOrder"),Read(active,"AttemptLocation"),Read(active,"RouteRequest"),Read(active,"RouteOrder")};}
            void NormalStep()
            {
                Assert.Less(steps,maximumSteps,"Frozen logical-step horizon.");Step();steps++;
                observations.Add(new {steps,timer=Timer(),timerBits=Bits(Timer()),requests=Requests(),nav.PendingCount,mailbox=nav.Requests.Count});
            }
            byte[] Checkpoint(string name)
            {
                var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+"-current-v"+PlayableWorldState.CurrentVersion+".bin"),bytes);
                using(var state=PlayableWorldState.Decode(bytes)){
                    Assert.AreEqual(PlayableWorldState.CurrentVersion,state.Version);Assert.AreEqual(7,state.Seed);Assert.AreEqual(1,state.Generation);Assert.AreEqual("queue-test",state.SourceIdentity);
                    CollectionAssert.AreEqual(WorldWire.Binding(profile),state.Binding);Assert.Zero(state.Participants.Length,"This is the established standalone component map, without an offline roster.");
                }
                return bytes;
            }
            void ColdRestore(string name)
            {
                var bytes=Checkpoint(name);long timerBits=Bits(Timer()),requests=Requests();var root=RootIdentity();var attempt=AttemptProof();
                var terminal=Read(InternalExecution(id,"Active"),"TerminalFailure");var failure=terminal==null?null:FailureProof();
                var restored=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,profile,7,"queue-test"});
                Call("DestroyOwnedNavigation");Assert.Zero(nav.PhysicalHostBudget.PhysicalBytes);Assert.Zero(nav.PhysicalHostBudget.HeldBytes);Assert.Zero(nav.PhysicalHostBudget.ActiveScopes);
                domain=restored;nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);
                Assert.AreEqual(timerBits,Bits(Timer()),"Literal serialized floating cooldown must survive cold restore.");Assert.AreEqual(requests,Requests());
                CollectionAssert.AreEqual(root,RootIdentity());CollectionAssert.AreEqual(attempt,AttemptProof());
                if(failure==null)Assert.Null(Read(InternalExecution(id,"Active"),"TerminalFailure"));else CollectionAssert.AreEqual(failure,FailureProof());
                var roundTrip=Checkpoint(name+"-restored");CollectionAssert.AreEqual(bytes,roundTrip,"Complete current component envelope must round trip without exclusions.");
            }
            try
            {
                Assert.AreEqual(.5d,profile.AttackRepathSeconds);Assert.Greater(11d,profile.TankRange);Assert.LessOrEqual(11d,profile.TankVisionRange);
                Assert.True(((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain)).IsFree(origin,PlayableUnitRules.Radius(profile,PlayableEntityKind.Tank)));
                Assert.True(((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain)).IsFree(target,PlayableUnitRules.Radius(profile,PlayableEntityKind.Tank)));
                Save("preflight.json",new {componentOnly=true,syntheticFault="typed NavigationAnswer(empty route)",dt,maximumSteps,profile.AttackRepathSeconds,profile.ProfileId,profile.Revision,profile.SourceCommit,profile.SourceManifestSha256,
                    seed=7,generation=1,source="queue-test",map="standalone default profile geometry; no offline configuration",origin=Point(origin),target=Point(target)});
                id=Spawn(origin.X,origin.Z);enemy=Spawn(target.X,target.Z,PlayableOwner.Enemy);
                Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy));
                phase="initial-natural-chase-request";Save("target-branch-entered.json",new {id,enemy});NormalStep();
                long failedSequence=Requests();
                Assert.True(nav.Requests.TryDequeue(out var failed));Assert.AreEqual(id,failed.Entity);Assert.AreEqual(profile.AttackRepathSeconds,Timer());
                var root=RootIdentity();Assert.AreEqual(Queue(id).Active.GroupId,failed.MemberIdentity.GroupId);Assert.AreEqual(Queue(id).Active.ActivationRevision,failed.MemberIdentity.OrderRevision);
                Assert.True(nav.Answers.TryEnqueue(new NavigationAnswer(failed,Array.Empty<NavPoint>())));nav.ApplyResults();
                Assert.False(nav.IsPending(id));Assert.Zero(nav.PendingCount);Assert.Zero(nav.Requests.Count);
                var terminal=FailureProof();Assert.AreEqual(failed.Request,terminal[0]);Assert.AreEqual(failed.Order,terminal[1]);Assert.AreEqual(NavigationOutcome.Unreachable,terminal[7]);
                CollectionAssert.AreEqual(root,RootIdentity());Assert.AreEqual(profile.AttackRepathSeconds,Timer());
                phase="positive-cooldown-and-restore";double expected=profile.AttackRepathSeconds;
                for(int k=0;k<3;k++){
                    expected=Math.Max(0,expected-dt);NormalStep();Assert.AreEqual(Bits(expected),Bits(Timer()));Assert.Greater(Timer(),0);
                    Assert.AreEqual(failedSequence,Requests());Assert.Zero(nav.PendingCount);Assert.Zero(nav.Requests.Count);CollectionAssert.AreEqual(terminal,FailureProof());
                }
                double capturedTimer=Timer();Save("positive-failure-facts.json",new {steps,timer=capturedTimer,timerBits=Bits(capturedTimer),requests=Requests(),root=Facts(root),failure=Facts(terminal),attempt=Facts(AttemptProof())});
                ColdRestore("positive-failure");CollectionAssert.AreEqual(root,RootIdentity());CollectionAssert.AreEqual(terminal,FailureProof());
                phase="first-naturally-eligible-retry";int firstEligibleStep=-1;
                while(expected>0){
                    expected=Math.Max(0,expected-dt);NormalStep();CollectionAssert.AreEqual(root,RootIdentity());
                    if(expected>0){Assert.AreEqual(Bits(expected),Bits(Timer()));Assert.AreEqual(failedSequence,Requests());Assert.Zero(nav.PendingCount);Assert.Zero(nav.Requests.Count);CollectionAssert.AreEqual(terminal,FailureProof());}
                    else{
                        firstEligibleStep=steps;Assert.AreEqual(Bits(profile.AttackRepathSeconds),Bits(Timer()),"The first eligible normal Step emits the retry and starts only the authored cooldown.");
                        Assert.AreEqual(failedSequence+1,Requests());Assert.AreEqual(1,nav.PendingCount);Assert.AreEqual(1,nav.Requests.Count);Assert.Null(Read(InternalExecution(id,"Active"),"TerminalFailure"));
                    }
                }
                Assert.Greater(firstEligibleStep,0);var retry=nav.PendingRequestFor(id);Assert.NotNull(retry);Assert.Greater(retry.Request,failed.Request);
                Assert.AreEqual(failedSequence+1,retry.Request);Assert.AreNotEqual(failed.Order,retry.Order);
                Assert.AreEqual(failed.MemberIdentity.GroupId,retry.MemberIdentity.GroupId);Assert.AreEqual(failed.MemberIdentity.OrderRevision,retry.MemberIdentity.OrderRevision);
                Assert.AreEqual(failed.MemberIdentity.Incarnation,retry.MemberIdentity.Incarnation);Assert.AreEqual(failed.MemberIdentity.MobilityRevision,retry.MemberIdentity.MobilityRevision);Assert.AreEqual(failed.MemberIdentity.MembershipRevision,retry.MemberIdentity.MembershipRevision);
                var retryAttempt=AttemptProof();Assert.AreEqual(retry.Request,retryAttempt[0]);Assert.AreEqual(retry.Order,retryAttempt[1]);Assert.AreEqual(retry.GoalLocation,retryAttempt[2]);
                phase="pending-duplicate-suppression";expected=profile.AttackRepathSeconds;int pendingSteps=0;
                do{
                    expected=Math.Max(0,expected-dt);NormalStep();pendingSteps++;Assert.AreEqual(Bits(expected),Bits(Timer()));
                    Assert.AreSame(retry,nav.PendingRequestFor(id));Assert.AreEqual(failedSequence+1,Requests());Assert.AreEqual(1,nav.PendingCount);Assert.AreEqual(1,nav.Requests.Count);
                    CollectionAssert.AreEqual(root,RootIdentity());CollectionAssert.AreEqual(retryAttempt,AttemptProof());Assert.Null(Read(InternalExecution(id,"Active"),"TerminalFailure"));
                }while(expected>0);
                NormalStep();pendingSteps++;Assert.Zero(Timer());Assert.AreSame(retry,nav.PendingRequestFor(id));Assert.AreEqual(failedSequence+1,Requests());Assert.AreEqual(1,nav.PendingCount);Assert.AreEqual(1,nav.Requests.Count);
                Save("pending-retry-facts.json",new {steps,firstEligibleStep,pendingSteps,timer=Timer(),requests=Requests(),root=Facts(root),attempt=Facts(retryAttempt),retry.Request,retry.Order});
                ColdRestore("pending-retry");CollectionAssert.AreEqual(root,RootIdentity());CollectionAssert.AreEqual(retryAttempt,AttemptProof());Assert.Null(Read(InternalExecution(id,"Active"),"TerminalFailure"));
                var restoredRetry=nav.PendingRequestFor(id);Assert.NotNull(restoredRetry);Assert.AreEqual(retry.Request,restoredRetry.Request);Assert.AreEqual(retry.Order,restoredRetry.Order);Assert.AreEqual(retry.GoalLocation,restoredRetry.GoalLocation);
                Assert.AreEqual(1,nav.PendingCount);Assert.AreEqual(1,nav.Requests.Count);
                Save("result.json",new {result="PASS",componentOnly=true,ordinaryQualification=false,steps,capturedTimer,firstEligibleStep,pendingSteps,failedRequest=failed.Request,retryRequest=retry.Request,root=Facts(root),attempt=Facts(retryAttempt),observations});
                TestContext.WriteLine($"C2.3 synthetic component cooldown: positive capture={capturedTimer:R}; first eligible step={firstEligibleStep}; pending steps={pendingSteps}; total={steps}; failed={failed.Request}; retry={retry.Request}; no timer override.");
            }
            catch(Exception error){primary=error;try{Save("failure.json",new {phase,steps,id,enemy,error=error.ToString(),observations});}catch(Exception preservation){TestContext.WriteLine(preservation);}throw;}
            finally{
                try{Call("DestroyOwnedNavigation");Assert.Zero(nav.PhysicalHostBudget.PhysicalBytes);Assert.Zero(nav.PhysicalHostBudget.HeldBytes);Assert.Zero(nav.PhysicalHostBudget.ActiveScopes);Save("cleanup.json",new {released=true,physical=nav.PhysicalHostBudget.PhysicalBytes,held=nav.PhysicalHostBudget.HeldBytes,scopes=nav.PhysicalHostBudget.ActiveScopes});}
                catch(Exception cleanup){if(primary==null)throw;TestContext.WriteLine("Cleanup failure after primary: "+cleanup);}
            }
        }

        [Test]public void FailedAttackChaseRestoresThenRetriesSuccessfullyWithoutStaleProof()
        {
            UseArrivalFailureFixture();
            int id=Spawn(-14,-26),enemy=Spawn(-6,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{id},new NavPoint(-14,-10));MaterializeReplacementRequest(id);while(nav.Requests.TryDequeue(out var rejected))nav.Answers.TryEnqueue(new NavigationAnswer(rejected,Array.Empty<NavPoint>()));nav.ApplyResults();
            int observedRequests=0;nav.RouteRequested+=request=>{if(request.Entity!=id)return;observedRequests++;Assert.AreEqual(Queue(id).Active.GroupId,request.MemberIdentity.GroupId);Assert.AreEqual(Queue(id).Active.ActivationRevision,request.MemberIdentity.OrderRevision);Assert.False((bool)InternalExecution(id,"Active").GetType().GetField("Interrupted",F).GetValue(InternalExecution(id,"Active")));Assert.True((bool)D.GetMethod("TerminalProofMatches",F).Invoke(domain,new object[]{InternalExecution(id,"Pending"),nav.Crowd.Units.Single(u=>u.Id==id)}));};
            Assert.True((bool)D.GetMethod("TerminalProofMatches",F).Invoke(domain,new object[]{InternalExecution(id,"Pending"),nav.Crowd.Units.Single(u=>u.Id==id)}));Relocate(enemy,new NavPoint(-3,-26));Step();Assert.True(nav.Requests.TryDequeue(out var failedChase));Assert.AreEqual(1,observedRequests,"one external notification after required Combat acceptance");Assert.AreEqual(Queue(id).Active.GroupId,failedChase.MemberIdentity.GroupId);Assert.AreEqual(Queue(id).Active.ActivationRevision,failedChase.MemberIdentity.OrderRevision);Assert.False((bool)InternalExecution(id,"Active").GetType().GetField("Interrupted",F).GetValue(InternalExecution(id,"Active")));nav.Answers.TryEnqueue(new NavigationAnswer(failedChase,Array.Empty<NavPoint>()));nav.ApplyResults();
            Assert.NotNull(InternalExecution(id,"Active").GetType().GetField("TerminalFailure",F).GetValue(InternalExecution(id,"Active")));Restore();
            var units=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);units[id].GetType().GetField("Repath",F|BindingFlags.Public).SetValue(units[id],0d);Step();Assert.True(nav.Requests.TryDequeue(out var retry));Assert.AreEqual(Queue(id).Active.GroupId,retry.MemberIdentity.GroupId);Assert.Null(InternalExecution(id,"Active").GetType().GetField("TerminalFailure",F).GetValue(InternalExecution(id,"Active")));
            Assert.True(nav.Requests.TryEnqueue(retry));Restore();var restoredRetry=nav.PendingRequestFor(id);Assert.NotNull(restoredRetry);Assert.AreEqual(retry.Request,restoredRetry.Request);DeliverCertified();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.Null(InternalExecution(id,"Active").GetType().GetField("TerminalFailure",F).GetValue(InternalExecution(id,"Active")));Restore();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.AreEqual(2,Queue(id).Pending.CommandSequence);
        }
        [Test]public void FailedAttackProofSurvivesAcceptedReplacementBeforeNextChaseAttempt()
        {
            int id=Spawn(-14,-26),enemy=Spawn(-3,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Step();
            Assert.True(nav.Requests.TryDequeue(out var failedChase));Assert.AreEqual(Queue(id).Active.GroupId,failedChase.MemberIdentity.GroupId);nav.Answers.TryEnqueue(new NavigationAnswer(failedChase,Array.Empty<NavPoint>()));nav.ApplyResults();
            var active=InternalExecution(id,"Active");Assert.NotNull(active.GetType().GetField("TerminalFailure",F).GetValue(active));Assert.AreEqual(NavigationOutcome.Unreachable,nav.Crowd.Units.Single(u=>u.Id==id).LastFailure);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(-14,-10)));Assert.NotNull(Queue(id).Pending);Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);Assert.AreNotEqual(failedChase.Request,nav.CaptureState().Requests[nav.CaptureState().PendingRequestIndices.Single()].Request);
            Assert.AreEqual(0,nav.Crowd.Units.Single(u=>u.Id==id).FailedRequest);Restore();
            Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);Assert.AreEqual(PlayableCommandKind.Move,Queue(id).Pending.Kind);Assert.Null(Queue(id).Completion);Assert.True(nav.IsPending(id));Assert.True((bool)Call("TargetAlive",enemy));
        }
        [Test]public void FailedAttackProofCannotMaskNewSameRootChaseAttemptDuringRestore()
        {
            int id=Spawn(-14,-26),enemy=Spawn(-3,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Step();Assert.True(nav.Requests.TryDequeue(out var first));nav.Answers.TryEnqueue(new NavigationAnswer(first,Array.Empty<NavPoint>()));nav.ApplyResults();
            var active=InternalExecution(id,"Active");var type=active.GetType();long oldRequest=(long)type.GetField("AttemptRequest",F).GetValue(active),oldOrder=(long)type.GetField("AttemptOrder",F).GetValue(active);var oldLocation=type.GetField("AttemptLocation",F).GetValue(active);var oldFailure=type.GetField("TerminalFailure",F).GetValue(active);Assert.NotNull(oldFailure);
            var units=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);units[id].GetType().GetField("Repath",F|BindingFlags.Public).SetValue(units[id],0d);Step();Assert.True(nav.Requests.TryDequeue(out var retry));Assert.AreNotEqual(oldRequest,retry.Request);Assert.AreEqual(first.MemberIdentity.GroupId,retry.MemberIdentity.GroupId);Assert.AreEqual(first.MemberIdentity.OrderRevision,retry.MemberIdentity.OrderRevision);Assert.True(nav.Requests.TryEnqueue(retry));
            type.GetField("AttemptRequest",F).SetValue(active,oldRequest);type.GetField("AttemptOrder",F).SetValue(active,oldOrder);type.GetField("AttemptLocation",F).SetValue(active,oldLocation);type.GetField("TerminalFailure",F).SetValue(active,oldFailure);
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-test"}));
        }
        [Test]public void FailedAttackProofCannotMaskNewerSameRootInstalledRouteDuringRestore()
        {
            int id=Spawn(-14,-26),enemy=Spawn(-3,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Step();Assert.True(nav.Requests.TryDequeue(out var failed));nav.Answers.TryEnqueue(new NavigationAnswer(failed,Array.Empty<NavPoint>()));nav.ApplyResults();
            var active=InternalExecution(id,"Active");var type=active.GetType();long oldRequest=(long)type.GetField("AttemptRequest",F).GetValue(active),oldOrder=(long)type.GetField("AttemptOrder",F).GetValue(active);var oldLocation=type.GetField("AttemptLocation",F).GetValue(active);var oldFailure=type.GetField("TerminalFailure",F).GetValue(active);Assert.NotNull(oldFailure);
            var units=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);units[id].GetType().GetField("Repath",F|BindingFlags.Public).SetValue(units[id],0d);Step();Assert.True(nav.Requests.TryDequeue(out var retry));Assert.AreEqual(failed.MemberIdentity.GroupId,retry.MemberIdentity.GroupId);Assert.AreEqual(failed.MemberIdentity.OrderRevision,retry.MemberIdentity.OrderRevision);
            nav.Answers.TryEnqueue(new NavigationAnswer(retry,new SharedFlowRouter(retry.Geometry,retry.Profile).FindPath(retry.Start,retry.Goal)));nav.ApplyResults();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.Greater(nav.Crowd.Units.Single(u=>u.Id==id).InstalledRequest,oldRequest);
            type.GetField("AttemptRequest",F).SetValue(active,oldRequest);type.GetField("AttemptOrder",F).SetValue(active,oldOrder);type.GetField("AttemptLocation",F).SetValue(active,oldLocation);type.GetField("TerminalFailure",F).SetValue(active,oldFailure);
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-test"}));
        }
        [Test]public void AttackGeometryReplanAtSameAttemptedGoalRemainsChaseAcrossRestore()
        {
            int id=Spawn(-14,-26),enemy=Spawn(-6,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{id},new NavPoint(-14,-10));while(nav.Requests.TryDequeue(out var rejected))nav.Answers.TryEnqueue(new NavigationAnswer(rejected,Array.Empty<NavPoint>()));nav.ApplyResults();Relocate(enemy,new NavPoint(-3,-26));Step();Assert.True(nav.Requests.TryDequeue(out var first));
            Assert.True(nav.Move(id,first.Goal));Assert.False((bool)InternalExecution(id,"Active").GetType().GetField("Interrupted",F).GetValue(InternalExecution(id,"Active")));
            Assert.True(nav.Requests.TryDequeue(out var replan));Assert.True(nav.Requests.TryEnqueue(replan));Restore();Assert.AreEqual(1,Queue(id).Active.CommandSequence);Assert.AreEqual(2,Queue(id).Pending.CommandSequence);Assert.Null(Queue(id).Completion);Assert.True(nav.IsPending(id));
        }
        [Test]public void FailedReplacementAndLaterFailedChaseKeepPriorInstalledAttackRoute()
        {
            UseArrivalFailureFixture();
            int id=Spawn(-14,-26),enemy=Spawn(-3,-26,PlayableOwner.Enemy);Send(new[]{id},default,PlayableCommandKind.Attack,target:enemy);Step();Assert.NotNull(nav.PendingRequestFor(id));DeliverCertified();
            var actor=nav.Crowd.Units.Single(u=>u.Id==id);Assert.True(actor.Moving);long installed=actor.InstalledRequest;Send(new[]{id},new NavPoint(-14,-10));MaterializeReplacementRequest(id);Assert.True(nav.Requests.TryDequeue(out var replacement));nav.Answers.TryEnqueue(new NavigationAnswer(replacement,Array.Empty<NavPoint>()));nav.ApplyResults();Assert.True(actor.Moving);Assert.AreEqual(installed,actor.InstalledRequest);Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);Assert.NotNull(Queue(id).Pending);
            Assert.True((bool)D.GetMethod("TerminalProofMatches",F).Invoke(domain,new object[]{InternalExecution(id,"Pending"),actor}));Assert.True((bool)Call("CombatMove",id,new NavPoint(-14,-24)));Assert.True(nav.Requests.TryDequeue(out var retry));Assert.AreEqual(Queue(id).Active.GroupId,retry.MemberIdentity.GroupId);Assert.AreEqual(Queue(id).Active.ActivationRevision,retry.MemberIdentity.OrderRevision);Assert.False((bool)InternalExecution(id,"Active").GetType().GetField("Interrupted",F).GetValue(InternalExecution(id,"Active")));nav.Answers.TryEnqueue(new NavigationAnswer(retry,Array.Empty<NavPoint>()));nav.ApplyResults();Assert.True(actor.Moving);Assert.AreEqual(installed,actor.InstalledRequest);Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);Assert.NotNull(InternalExecution(id,"Active").GetType().GetField("TerminalFailure",F).GetValue(InternalExecution(id,"Active")));
            Restore();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.AreEqual(installed,nav.Crowd.Units.Single(u=>u.Id==id).InstalledRequest);Assert.AreEqual(PlayableCommandKind.Attack,Queue(id).Active.Kind);Assert.NotNull(Queue(id).Pending);
        }
        [TestCase(PlayableCommandKind.AttackMove)] [TestCase(PlayableCommandKind.Stop)] [TestCase(PlayableCommandKind.Hold)]
        public void TargetlessSuspendedAttackMoveResumesAfterRestoreUnlessSuperseded(PlayableCommandKind next)
        {
            UseActualRoutes();int id=Spawn(-14,-14);var goal=new NavPoint(-4,-14);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},goal,PlayableCommandKind.AttackMove));Deliver();
            Call("CombatStop",id);Assert.False(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Restore();
            long requests=nav.CaptureState().RequestSequence;
            if(next!=PlayableCommandKind.AttackMove)Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},default,next));
            Step();var actor=nav.Crowd.Units.Single(u=>u.Id==id);
            Assert.AreEqual(next==PlayableCommandKind.AttackMove,actor.Moving,"No combat target remains: resume retained intent unless Stop/HOLD supersedes it");
            if(next==PlayableCommandKind.AttackMove){Assert.AreEqual(requests,nav.CaptureState().RequestSequence,"Resume the accepted route without another search/order");Assert.AreEqual(PlayableCommandKind.AttackMove,Queue(id).Active.Kind);Assert.Null(Queue(id).Completion);}
        }
        [TestCase(false)][TestCase(true)]public void CombatSuspensionKeepsEndpointUntilResumeOrExplicitStop(bool rebuild)
        {
            UseActualRoutes();int id=Spawn(-14,-14),other=Spawn(-18,-18);var goal=new NavPoint(-4,-14);
            Assert.AreEqual(PlayableCommandStatus.Applied,SendAiAttackMove(id,goal));Deliver();
            var before=Queue(id).Active;var actor=nav.Crowd.Units.Single(u=>u.Id==id);var assigned=actor.Goal;var position=actor.Position;
            Call("CombatStop",id);
            for(int tick=0;tick<5;tick++)nav.Step(1d/30);
            void AssertOwned()
            {
                using(var state=nav.CaptureOwnedState()){
                    Assert.True(state.Reservations.Any(r=>r.Entity==id&&r.Point.Equals(assigned)),"Combat suspension must retain endpoint ownership");
                    Assert.True(state.RetainedGoals.Any(r=>r.Entity==id&&r.Point.Equals(assigned)),"Geometry reissue needs the live movement goal");
                }
                Assert.AreEqual(before.CommandSequence,Queue(id).Active.CommandSequence);Assert.Null(Queue(id).Completion);
            }
            AssertOwned();Assert.False(actor.Moving);Assert.AreEqual(position,actor.Position);
            nav.CommandAdmissionDiagnosticsForQa=true;Assert.False(nav.Move(other,assigned),"Another actor cannot take the suspended order's endpoint");
            Assert.AreEqual("movement-arrival-reserved",nav.LastCommandAdmissionRefusal);
            if(rebuild){Call("RebuildGeometry");Deliver();AssertOwned();}
            Restore();actor=nav.Crowd.Units.Single(u=>u.Id==id);AssertOwned();
            Assert.True((bool)Call("CombatMove",id,assigned));
            for(int tick=0;tick<60&&actor.Position.Equals(position);tick++)nav.Step(1d/30);
            Assert.AreNotEqual(position,actor.Position,"The retained AttackMove must resume actual motion");
            nav.Stop(id,false);
            using(var state=nav.CaptureOwnedState()){
                Assert.False(state.Reservations.Any(r=>r.Entity==id),"Explicit STOP still releases endpoint ownership");
                Assert.False(state.RetainedGoals.Any(r=>r.Entity==id));
            }
        }
        [Test]public void LateSameGoalRouteKeepsCombatSuspensionThroughCurrentRestore()
        {
            UseActualRoutes();int id=Spawn(-14,-14);var goal=new NavPoint(-4,-14);
            Assert.AreEqual(PlayableCommandStatus.Applied,SendAiAttackMove(id,goal));Deliver();
            var before=Queue(id).Active;Call("CombatStop",id);
            Assert.True(nav.Move(id,goal),"Reissue the same active goal through ordinary navigation");
            Assert.True(nav.IsPending(id),"The reissued route must remain pending until delivery");
            Deliver();var actor=nav.Crowd.Units.Single(u=>u.Id==id);
            Assert.AreEqual(before.CommandSequence,Queue(id).Active.CommandSequence);
            Assert.AreEqual(before.GroupId,Queue(id).Active.GroupId);
            Assert.False(actor.Moving,"Late route installation must retain combat suspension");
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Restore();
            CollectionAssert.AreEqual(bytes,(byte[])Call("CaptureWorldBytes",7,"queue-test"));
            long requests=nav.CaptureState().RequestSequence;Step();
            Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving,"Targetless combat resumes the installed route normally");
            Assert.AreEqual(requests,nav.CaptureState().RequestSequence,"Resume must not create a new route or issuance");
        }
        [Test]public void TargetlessFailedAttackMoveDoesNotRestartConsumedOrder()
        {
            UseActualRoutes();int id=Spawn(-14,-14);Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(-4,-14),PlayableCommandKind.AttackMove));Deliver();
            var actor=nav.Crowd.Units.Single(u=>u.Id==id);actor.Moving=false;actor.Outcome=NavigationOutcome.Blocked;
            // The world tick retires CurrentOrder after terminal movement, before
            // combat. Isolate that phase from navigation's independent repair work.
            var table=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);var unit=table[id];unit.GetType().GetField("CurrentOrder").SetValue(unit,null);
            long requests=nav.CaptureState().RequestSequence;Call("AdvanceCombat",1d/30);Assert.False(actor.Moving,"Terminal failure must not be turned into a fresh attack-move by targetless combat");Assert.AreEqual(requests,nav.CaptureState().RequestSequence);
        }
        [Test]public void NonAnchorAttackMoveMemberResumesInstalledRouteAfterContactLossAndRestore()
        {
            UseActualRoutes();
            int a=Spawn(-14,-14),b=Spawn(-18,-14);var anchor=new NavPoint(-8,-14);Send(new[]{a,b},anchor,PlayableCommandKind.AttackMove);Deliver();
            object Execution(int entity){var queues=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);return queues[entity].GetType().GetField("Active",F).GetValue(queues[entity]);}
            var assignedA=(NavLocation?)Execution(a).GetType().GetField("Assigned",F).GetValue(Execution(a));int id=assignedA.HasValue&&!assignedA.Value.Position.Equals(anchor)?a:b;
            var assigned=(NavLocation?)Execution(id).GetType().GetField("Assigned",F).GetValue(Execution(id));Assert.True(assigned.HasValue);Assert.AreNotEqual(anchor,assigned.Value.Position);
            typeof(NavigationSession).GetMethod("SetFormationContact",F).Invoke(nav,new object[]{id,true,0L});Call("CombatStop",id);long requests=nav.CaptureState().RequestSequence;Assert.True((bool)Execution(id).GetType().GetField("Suspended",F).GetValue(Execution(id)));
            Assert.True((bool)Call("CombatMove",id,assigned.Value.Position));Assert.AreEqual(requests,nav.CaptureState().RequestSequence);Assert.False(nav.IsPending(id));Assert.False((bool)Execution(id).GetType().GetField("Interrupted",F).GetValue(Execution(id)));
            Restore();Assert.True(nav.Crowd.Units.Single(u=>u.Id==id).Moving);Assert.False((bool)Execution(id).GetType().GetField("Interrupted",F).GetValue(Execution(id)));Assert.Null(Queue(id).Completion);
        }
        [Test]public void SuccessfulInternalOverrideBeforeTacticalInstallationRestoresWithoutCompletion()
        {
            UseActualRoutes();
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-10,-14));Send(new[]{id},new NavPoint(-14,-18),append:true);
            Assert.True(nav.Move(id,new NavPoint(-12,-10)));Deliver();Restore();Assert.NotNull(Queue(id).Pending);Assert.Null(Queue(id).Completion);Assert.AreEqual(1,Queue(id).Deferred.Count);
            Advance();Assert.Null(Queue(id).Completion);Assert.AreEqual(1,Queue(id).Deferred.Count);
        }
        [Test] public void LocalWorldRouteRequestsIncludeItsPublicMapObstacles()
        {
            int id=Spawn(-20,-6,kind:PlayableEntityKind.Explorer);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(10,-10)));
            var request=nav.PendingRequestFor(id);
            Assert.IsNotNull(request);
            Assert.IsNotEmpty(PlayableMap.StaticObstacles(profile));
            Assert.True(PlayableMap.StaticObstacles(profile).All(publicObstacle=>
                request.Geometry.Obstacles.Any(obstacle=>obstacle.GeometryEquals(publicObstacle))));
        }

        [Test] public void ReissuedAttackMoveCombatLegRestoresWithItsInstalledRoute()
        {
            UseActualRoutes();
            int id=Spawn(-14,-26);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(-10,-26),PlayableCommandKind.AttackMove));
            Deliver();
            var combatGoal=new NavPoint(-12,-24);
            Assert.True((bool)Call("CombatMove",id,combatGoal));
            var actor=nav.Crowd.Units.Single(u=>u.Id==id);
            long firstLeg=nav.PendingRequestFor(id).Request;

            Call("RebuildGeometry");
            Deliver();
            Assert.Greater(actor.InstalledRequest,firstLeg,"The actual host must install a reissued combat route.");
            Assert.AreEqual(combatGoal,actor.Goal);
            var execution=InternalExecution(id,"Active");
            Assert.False((bool)execution.GetType().GetField("Interrupted",F).GetValue(execution));
            Assert.AreEqual(actor.InstalledRequest,execution.GetType().GetField("RouteRequest",F).GetValue(execution));
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");
            Restore();
            CollectionAssert.AreEqual(bytes,(byte[])Call("CaptureWorldBytes",7,"queue-test"));
            Assert.AreEqual(PlayableCommandKind.AttackMove,Queue(id).Active.Kind);
        }
        [TestCase(false)][TestCase(true)]public void SettledAttackMoveEvacuationClearsArrivalAndRestores(bool deliver)
        {
            UseActualRoutes();
            int id=Spawn(-12,-26);Spawn(2,-26,PlayableOwner.Enemy);Send(new[]{id},new NavPoint(-10,-26),PlayableCommandKind.AttackMove);Send(new[]{id},new NavPoint(-14,-26),append:true);Advance(180);
            Assert.AreEqual(NavigationOutcome.Arrived,nav.Crowd.Units.Single(u=>u.Id==id).Outcome);Assert.True(nav.Move(id,new NavPoint(-14,-24)));if(deliver)Deliver();
            Restore();Assert.NotNull(Queue(id).Active);Assert.Null(Queue(id).Completion);Assert.AreEqual(1,Queue(id).Deferred.Count);Advance();Assert.Null(Queue(id).Completion);Assert.AreEqual(1,Queue(id).Deferred.Count);
        }
        [TestCase(PlayableCommandKind.Move)]
        [TestCase(PlayableCommandKind.AttackMove)]
        public void ExhaustedInstalledMoveReleasesItsQueueHeadWithoutArrival(PlayableCommandKind kind)
        {
            UseActualRoutes();
            int id=Spawn(-14,-26);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(-8,-26),kind));
            Deliver();
            Assert.IsNotNull(Queue(id).Active);
            var actor=nav.Crowd.Units.Single(u=>u.Id==id);
            Assert.True(actor.Moving);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},new NavPoint(-18,-26),append:true));

            // Inject the exact terminal motor disposition for an installed
            // route, before a later geometry publication can turn it to Stopped.
            nav.Crowd.Reject(id,NavigationOutcome.Blocked);
            Step();

            Assert.IsNull(Queue(id).Active);
            Assert.IsNull(Queue(id).Completion);
            Assert.AreEqual(2,Queue(id).Pending.CommandSequence);
            Advance(180);
            Assert.AreEqual(2,Queue(id).Completion.Order.Sequence);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WreckReconciliationUsesAndRetainsTheAssignedGroupSlot(bool blocksAssignedSlot)
        {
            UseCertifiedFlatArrival();
            UseActualRoutes();
            var anchor=new NavPoint(-10,-26);
            int first=Spawn(-14,-26),second=Spawn(-18,-26);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{first,second},anchor));
            Deliver();
            var actor=nav.Crowd.Units.First(u=>(u.Id==first||u.Id==second)&&!u.Goal.Equals(anchor));
            int id=actor.Id,other=id==first?second:first;
            var assigned=actor.GoalLocation.Value;
            Assert.True(actor.Moving);
            Assert.AreNotEqual(anchor,assigned.Position);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{other},default,PlayableCommandKind.Stop));
            Relocate(other,new NavPoint(-22,-26));

            // Model a stopped motor with its original execution still active.
            // Wreck creation, reconciliation and route delivery use real authority.
            nav.Crowd.Suspend(id);
            var blocked=blocksAssignedSlot?assigned.Position:anchor;
            var clear=blocksAssignedSlot?anchor:assigned.Position;
            int wreck=Spawn(blocked.X,blocked.Z,PlayableOwner.Enemy);
            Call("Damage",wreck,int.MaxValue);
            Assert.False(nav.AuthorityGeometry.IsFree(blocked,actor.Radius));
            Assert.True(nav.AuthorityGeometry.IsFree(clear,actor.Radius));
            Step(8);

            Assert.AreEqual(blocksAssignedSlot,(bool)Call("WaitingForWreck",id));
            if(!blocksAssignedSlot)return;
            object execution=InternalExecution(id,"Active");
            Assert.AreEqual(assigned,(NavLocation?)execution.GetType().GetField("Assigned",F).GetValue(execution));
            Assert.AreEqual(1,Queue(id).Active.CommandSequence);
            Assert.IsNull(Queue(id).Completion);
            Restore();
            Assert.True((bool)Call("WaitingForWreck",id));
            Assert.AreEqual(1,Queue(id).Active.CommandSequence);

            Assert.True((bool)Call("TrySetUnitWrecksEnabled",false));
            Advance(240);
            var completion=Queue(id).Completion;
            Assert.NotNull(completion);
            Assert.AreEqual(1,completion.Order.Sequence);
            Assert.AreEqual(anchor,completion.OriginalLocation.Value.Position);
            Assert.AreEqual(assigned,completion.AssignedLocation.Value);
        }

        [TestCase(NavSolveStatus.BlockedConnector,false)]
        [TestCase(NavSolveStatus.BlockedConnector,true)]
        [TestCase(NavSolveStatus.CapacityExceeded,false)]
        public void WreckResumeRetriesWhenNavigationInputsChange(NavSolveStatus status,bool releaseHold)
        {
            UseActualRoutes();
            int id=Spawn(-14,-26,kind:PlayableEntityKind.Explorer);
            var goal=new NavPoint(-8,-26);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{id},goal));
            Deliver();
            Assert.True(nav.Crowd.TryGet(id,out var actor));
            Assert.True(actor.Moving);
            var assigned=actor.GoalLocation.Value;
            nav.Crowd.Suspend(id);
            int blocking=Spawn(assigned.Position.X,assigned.Position.Z,PlayableOwner.Enemy);
            int remote=Spawn(4,-26,PlayableOwner.Enemy);
            int held=releaseHold?Spawn(-14,-18):0;
            if(releaseHold)Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{held},default,PlayableCommandKind.Hold));
            Call("Damage",blocking,int.MaxValue);
            Call("Damage",remote,int.MaxValue);
            Step(8);
            Assert.True((bool)Call("WaitingForWreck",id));
            Assert.True((bool)Call("TryDestroyWrecks",new[]{blocking},PlayableEntityKind.Tank));

            for(int tick=0;tick<30&&!nav.IsPending(id);tick++)Step();
            var request=nav.PendingRequestFor(id);
            Assert.NotNull(request,"Opening the wrecked endpoint must arm the original fixed-slot retry.");
            Assert.AreEqual(assigned,request.GoalLocation);
            Assert.True(nav.Requests.TryDequeue(out var issued));
            Assert.AreSame(request,issued);
            Assert.True(nav.PhysicalHostBudget.TryOpenScope(NavigationPreparationKind.Admission,
                nav.Generation,nav.Admission.PublicationIdentity,out var scope));
            using(scope)
            {
                var answer=NavigationHostAnswer.CreateTerminal(request.StorageOwner,status,scope.OwnedReservation());
                try
                {
                    scope.Attach(answer);
                    scope.Commit(answer,_=>Assert.True(nav.Answers.TryEnqueue(answer.Answer)));
                }
                finally { answer.ReleaseStorage(); }
            }
            nav.ApplyResults();
            Assert.Zero(nav.PendingCount);
            Assert.AreEqual(status,nav.TechnicalFailureFor(id));
            Assert.AreEqual(request.Request,actor.FailedRequest);
            long requests=nav.Admission.PublishedThroughRequestSequence;
            var location=actor.Location;
            Step(24);
            if(status==NavSolveStatus.CapacityExceeded)
            {
                Assert.AreEqual(requests+1,nav.Admission.PublishedThroughRequestSequence,"A transient resource failure remains eligible for retry.");
                Advance(240);
                Assert.AreEqual(1,Queue(id).Completion?.Order.Sequence);
                return;
            }
            Assert.AreEqual(requests,nav.Admission.PublishedThroughRequestSequence,"A matching terminal connector must not schedule the same route again.");
            Assert.True((bool)Call("WaitingForWreck",id));
            Assert.AreEqual(location,actor.Location);
            Assert.AreEqual(1,Queue(id).Active.CommandSequence);
            Assert.IsNull(Queue(id).Completion);

            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");
            Restore();
            CollectionAssert.AreEqual(bytes,(byte[])Call("CaptureWorldBytes",7,"queue-test"));
            Step(24);
            Assert.AreEqual(requests,nav.Admission.PublishedThroughRequestSequence,"Restore must retain the terminal observation.");
            if(releaseHold)
            {
                var geometry=nav.AuthorityGeometry;
                Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{held},default,PlayableCommandKind.Stop));
                Assert.AreSame(geometry,nav.AuthorityGeometry,"The retry must observe the held footprint independently of static geometry.");
            }
            else Assert.True((bool)Call("TryDestroyWrecks",new[]{remote},PlayableEntityKind.Tank));
            Advance(240);
            Assert.AreEqual(1,Queue(id).Completion?.Order.Sequence);
            Assert.AreEqual(assigned,Queue(id).Completion?.AssignedLocation);
        }

        [Test] public void WreckAtGroupAnchorDoesNotReopenAnArrivedAttackMoveMember()
        {
            UseCertifiedFlatArrival();
            UseActualRoutes();
            int first=Spawn(-14,-26),second=Spawn(-18,-26),enemy=Spawn(2,-26,PlayableOwner.Enemy);
            var anchor=new NavPoint(-10,-26);
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{first,second},anchor,PlayableCommandKind.AttackMove));
            Advance(180);
            NavUnit Actor(int id)=>nav.Crowd.Units.Single(u=>u.Id==id);
            int settled=new[]{first,second}.First(id=>!Actor(id).Goal.Equals(anchor));
            int other=settled==first?second:first;
            var assigned=Actor(settled).Goal;
            Assert.AreEqual(NavigationOutcome.Arrived,Actor(settled).Outcome);
            Assert.IsNotNull(Queue(settled).Active,"The nearby opponent keeps the attack-move in its combat phase.");
            Assert.AreEqual(PlayableCommandStatus.Applied,Send(new[]{other},default,PlayableCommandKind.Stop));
            Relocate(other,new NavPoint(-22,-26));
            Relocate(enemy,new NavPoint(assigned.X,assigned.Z+5));
            int wreck=Spawn(anchor.X,anchor.Z,PlayableOwner.Enemy);
            Call("Damage",wreck,int.MaxValue);
            Assert.False(nav.AuthorityGeometry.IsFree(anchor,Actor(settled).Radius));
            Assert.True(nav.AuthorityGeometry.IsFree(assigned,Actor(settled).Radius));
            Step(8);
            Assert.AreEqual(NavigationOutcome.Arrived,Actor(settled).Outcome,"Wreck reconciliation must respect the completed formation slot.");
            Assert.False((bool)Call("WaitingForWreck",settled));
            Assert.IsNotNull(Queue(settled).Active);
            Relocate(enemy,new NavPoint(10,-26));
            Step();
            Assert.IsNotNull(Queue(settled).Completion,"Clearing the enemy must complete the original issuance.");
            Assert.AreEqual(assigned,Queue(settled).Completion.AssignedLocation.Value.Position);
        }
        [Test]public void SettledAttackMoveArrivalSurvivesUnrelatedGeometryRebuild()
        {
            int id=Spawn(-12,-26),enemy=Spawn(2,-26,PlayableOwner.Enemy);Send(new[]{id},new NavPoint(-10,-26),PlayableCommandKind.AttackMove);Send(new[]{id},new NavPoint(-14,-26),append:true);
            Advance(180);Assert.AreEqual(NavigationOutcome.Arrived,nav.Crowd.Units.Single(u=>u.Id==id).Outcome);
            Call("RebuildGeometry");Restore();Assert.NotNull(Queue(id).Active);Assert.AreEqual(1,Queue(id).Deferred.Count);Assert.Null(Queue(id).Completion);
            Relocate(enemy,new NavPoint(4,-26));Step();Assert.AreEqual(2,Queue(id).Pending.CommandSequence);
        }
        [TestCase(false)][TestCase(true)]public void FailedInternalOverrideDoesNotInventCompletionAndRestores(bool pending)
        {
            UseActualRoutes();
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-10,-14));if(!pending)Deliver();Assert.True(nav.Move(id,new NavPoint(-12,-10)));while(nav.Requests.TryDequeue(out var r))nav.Answers.TryEnqueue(new NavigationAnswer(r,Array.Empty<NavPoint>()));nav.ApplyResults();Restore();Assert.Null(Queue(id).Completion);Send(new[]{id},default,PlayableCommandKind.Stop);Assert.Null(Queue(id));
        }
        [Test]public void LiveLimitCannotShrinkBelowAcceptedDeferredCount()
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-10,-14));Send(new[]{id},new NavPoint(-12,-10),append:true);Send(new[]{id},new NavPoint(-14,-10),append:true);var data=PlayableProfile.Default.CopyData();data.revision=2;data.unitOrderQueueLimit=1;Assert.NotNull(Call("ValidateBalance",PlayableProfile.Create(data)));Assert.AreEqual(2,Queue(id).Deferred.Count);
        }
        [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)]public void PendingAttemptAndAssignedLocationCorruptionRejects(int mode)
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));Deliver();Send(new[]{id},new NavPoint(-14,-10));
            var queues=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);var q=queues[id];var e=q.GetType().GetField("Pending",F).GetValue(q);
            if(mode==0)e.GetType().GetField("AttemptRequest",F).SetValue(e,0L);if(mode==1)e.GetType().GetField("Assigned",F).SetValue(e,(NavLocation?)new NavLocation(new NavPoint(-10,-10),NavLocation.FlatSurface));if(mode==2)e.GetType().GetField("Failed",F).SetValue(e,true);if(mode==3)e.GetType().GetField("Assigned",F).SetValue(e,null);if(mode==4){var original=(NavLocation?)e.GetType().GetField("Assigned",F).GetValue(e);e.GetType().GetField("Assigned",F).SetValue(e,(NavLocation?)new NavLocation(original.Value.Position,"wrong-layer"));}
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-test"}));
        }
        [TestCase(false)][TestCase(true)]public void DeferredRootAndFifoPermutationCorruptionRejects(bool root)
        {
            int id=Spawn(-14,-14);Send(new[]{id},new NavPoint(-12,-14));Send(new[]{id},new NavPoint(-10,-14),append:true);Send(new[]{id},new NavPoint(-10,-12),append:true);
            var queues=(System.Collections.IDictionary)D.GetField("tacticalQueues",F).GetValue(domain);var q=queues[id];var tail=(System.Collections.IList)q.GetType().GetField("Deferred",F).GetValue(q);
            if(root)tail[0].GetType().GetField("GroupId",F).SetValue(tail[0],long.MaxValue);else{var first=tail[0];tail[0]=tail[1];tail[1]=first;}
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-test");Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-test"}));
        }
        [Test]public void RealLegacyTwoRevisionTransactionRegistrySurvivesSchemaMigration()
        {
            var root=new System.IO.DirectoryInfo(System.IO.Directory.GetCurrentDirectory());while(root!=null&&!System.IO.File.Exists(System.IO.Path.Combine(root.FullName,"unity/Tests/Fixtures/a1q-core-legacy/manifest.json")))root=root.Parent;Assert.NotNull(root);
            var bytes=System.IO.File.ReadAllBytes(System.IO.Path.Combine(root.FullName,"unity/Tests/Fixtures/a1q-core-legacy/terms-installed.world"));var before=PlayableWorldState.Decode(bytes);Assert.AreEqual(2,BitConverter.ToInt32(before.Domain,0));
            var data=PlayableProfile.Default.CopyData();data.revision=2;data.tankWeaponDamage=9;var profile=PlayableProfile.Create(data);
            var restored=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,profile,19092026,"a1q-surface-legacy"});var after=PlayableWorldState.Decode((byte[])D.GetMethod("CaptureWorldBytes",F).Invoke(restored,new object[]{19092026,"a1q-surface-legacy"}));Assert.AreEqual(2,BitConverter.ToInt32(after.Domain,0));
            var again=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{after.Encode(),profile,19092026,"a1q-surface-legacy"});CollectionAssert.AreEqual(after.Domain,PlayableWorldState.Decode((byte[])D.GetMethod("CaptureWorldBytes",F).Invoke(again,new object[]{19092026,"a1q-surface-legacy"})).Domain);
            data.unitOrderQueueLimit=63;Assert.Throws<TargetInvocationException>(()=>D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Create(data),19092026,"a1q-surface-legacy"}));
        }
    }
}
