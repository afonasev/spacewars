using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Presentation;
namespace Spacewars.Tests.EditMode
{
    public sealed class TacticalQueueMarkerTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly Type D=typeof(PlayableRuntime).Assembly.GetType("Spacewars.Runtime.PlayableDomain",true);
        object domain;NavigationSession nav;long seq;
        object Call(string n,params object[] a)=>D.GetMethod(n,F).Invoke(domain,a);
        [SetUp]public void Setup(){domain=Activator.CreateInstance(D,F,null,new object[]{PlayableProfile.Default,1L,false},null);nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);}
        int Spawn(double x,double z,PlayableOwner owner=PlayableOwner.Player)=>(int)Call("SpawnUnit",new NavPoint(x,z),owner,PlayableEntityKind.Tank);
        void Send(int[] ids,NavPoint point,PlayableCommandKind kind=PlayableCommandKind.Move,bool append=false,int target=0)=>Assert.AreEqual(PlayableCommandStatus.Applied,Call("Apply",new PlayableCommand(1,++seq,"player-1",kind,ids,point,targetId:target,mode:append?PlayableOrderMode.Append:PlayableOrderMode.Replace),null));
        void Deliver()
        {
            // Current arrival-owned orders need host preparation before ordinary route delivery.
            // Drain preparation without adding simulation time or relaxing marker assertions.
            using(var host=new UnityHostRouteService())
            {
                var binding=new PlayableRouteBinding((NavGeometry)D.GetProperty("Geometry",F).GetValue(domain),PlayableProfile.Default,nav.Admission,nav.RoutePort);
                for(int pump=0;pump<20000&&nav.PendingCount>0;pump++){host.Service(binding,4);nav.ApplyResults();}
                Assert.Zero(nav.PendingCount,"marker fixture route preparation: "+host.LastProjectionFailure);
            }
            Call("Step",1d/30);
        }
        PlayableSnapshot View(PlayableOwner owner=PlayableOwner.Player,bool paused=false)=>(PlayableSnapshot)Call("PlayerSnapshot",seq,RuntimeStatus.Running,paused,new PlayableRuntimeMetrics(0,0,0,0,0),null,7,owner);
        PlayableCommandReceipt Apply(PlayableCommand command){var args=new object[]{command,null};var status=(PlayableCommandStatus)D.GetMethod("Apply",F).Invoke(domain,args);return new PlayableCommandReceipt(command.Sequence,(long)D.GetProperty("Tick",F).GetValue(domain),status,(string)args[1],0,command.PlayerId);}
        [Test] public void MarkerProjectsWaterAndPreservesBothFloorsOfABridge()
        {
            var map = new NereidaMap(new NereidaProfileData());
            var water = new NavPoint(68, 68);
            Assert.False(map.TryLocate(water, 0, out _));
            Assert.AreEqual(map.OverheadSurfaceHeight(water),
                PlayableWorld.PresentationHeight(map, new NavLocation(water, NavLocation.FlatSurface)));
            var crossing = map.Point(0, 0, 42);
            Assert.AreEqual(map.MiddleHeight, PlayableWorld.PresentationHeight(map, new NavLocation(crossing, "bridge/0")));
            Assert.AreEqual(0f, PlayableWorld.PresentationHeight(map, new NavLocation(crossing, "ice")));
        }

        [Test]public void LocalInputPulsePrecedesAuthorityAndCannotTrackHiddenTargets()
        {
            int id=Spawn(-14,-14),hidden=Spawn(26,26,PlayableOwner.Enemy);
            var model=new PlayableOrderMarkers(new EnvironmentArtProfile());var view=View();
            var goal=new NavPoint(-8,-14);
            var move=new PlayableCommand(1,0,"player-1",PlayableCommandKind.Move,new[]{id},goal);
            var pulse=model.InputPulse(view,move,10);
            Assert.AreEqual(goal,pulse.Locations(view).Single().Position);
            Assert.Greater(pulse.Ends,10);
            Assert.Zero(model.Visible(view,new[]{id},10).Count,"Local feedback is not an Applied Vector.");
            var attack=new PlayableCommand(1,0,"player-1",PlayableCommandKind.Attack,new[]{id},goal,targetId:hidden);
            Assert.IsEmpty(model.InputPulse(view,attack,10).Locations(view));
            var hold=new PlayableCommand(1,0,"player-1",PlayableCommandKind.Hold,new[]{id});
            Assert.AreEqual(view.Entities.Single(u=>u.Id==id).Position,model.InputPulse(view,hold,10).Locations(view).Single().Position);
        }

        [Test]
        public void RepeatFilterKeepsTheAcceptedPointAndAllowsNewOrdersAfterHold()
        {
            int tank = Spawn(-14, -14);
            int peer = Spawn(-18, -14);
            var type = typeof(PlayableOrderMarkers).Assembly.GetType("Spacewars.Presentation.PlayerOrderRepeatFilter", true);
            object filter = Activator.CreateInstance(type);
            object Evaluate(string method, params object[] args) => type.GetMethod(method).Invoke(filter, args);
            PlayableCommand Move(double x, int[] ids = null) =>
                new PlayableCommand(1, 1, "player-1", PlayableCommandKind.Move, ids ?? new[] { tank }, new NavPoint(x, -14));
            bool Repeat(PlayableCommand command, string surface = "deck") =>
                (bool)Evaluate("IsRepeat", View(), command, 0, surface);

            var accepted = Move(-8);
            Evaluate("Enqueued", accepted, 0, "deck");
            Assert.True(Repeat(Move(-7.25)));
            Assert.False(Repeat(Move(-7), "deck"), "one metre admits a new order");
            Assert.False(Repeat(Move(-8), "lower"), "identical coordinates on another surface");
            Assert.False(Repeat(Move(-7.1, new[] { tank, peer })), "changed selection");
            Assert.False(Repeat(Move(-6.75)), "the discarded click did not move the reference point");

            Evaluate("Submitted", accepted, accepted);
            Evaluate("ProjectionFinished", accepted);
            Assert.True(Repeat(Move(-8)), "awaiting the authority receipt");
            seq = 1;
            Evaluate("Observe", View(), new[] { Apply(accepted) });
            seq++;
            Assert.True(Repeat(Move(-8)), "the authority still exposes the pending order");
            Send(new[] { tank }, default, PlayableCommandKind.Hold);
            Assert.False(Repeat(Move(-8)), "completed cancellation allows the same destination");
        }

        [Test]
        public void ShiftRepeatFollowsTheQueueTailAndObjectIdentity()
        {
            int tank = Spawn(-14, -14);
            int enemy = Spawn(-12, -14, PlayableOwner.Enemy);
            int other = Spawn(-10, -14, PlayableOwner.Enemy);
            var type = typeof(PlayableOrderMarkers).Assembly.GetType("Spacewars.Presentation.PlayerOrderRepeatFilter", true);
            var filter = Activator.CreateInstance(type);
            object Invoke(string method, params object[] args) => type.GetMethod(method).Invoke(filter, args);
            PlayableCommand Attack(int target, NavPoint point, PlayableOrderMode mode = PlayableOrderMode.Append) =>
                new PlayableCommand(1, ++seq, "player-1", PlayableCommandKind.Attack, new[] { tank }, point, targetId: target, mode: mode);
            bool Repeat(PlayableCommand click) => (bool)Invoke("IsRepeat", View(), click, 0, "ground");

            Send(new[] { tank }, new NavPoint(-8, -14));
            var accepted = Attack(enemy, new NavPoint(-12, -14));
            Invoke("Enqueued", accepted, 0, "ground");
            Invoke("Submitted", accepted, accepted);
            Invoke("ProjectionFinished", accepted);
            var receipt = Apply(accepted);
            Assert.AreEqual(PlayableCommandStatus.Applied, receipt.Status);
            Invoke("Observe", View(), new[] { receipt });
            var moved = Attack(enemy, new NavPoint(-8, -10));
            Assert.AreEqual(accepted.Sequence, QueueOf(tank).Deferred.Last().CommandSequence);
            Assert.True(Repeat(moved), "a click on the same moving enemy repeats the tail order");
            Assert.False(Repeat(Attack(other, moved.Target)));
            Assert.False(Repeat(Attack(enemy, moved.Target, PlayableOrderMode.Replace)));
            Send(new[] { tank }, new NavPoint(-7, -14), append: true);
            Assert.False(Repeat(moved), "an earlier queued order is no longer the tail");
        }

        [Test]
        public void ActiveAttackDropsHiddenTargetAndRoutesToLastVisiblePoint()
        {
            int attacker = Spawn(-14, -14);
            int target = Spawn(-10, -10, PlayableOwner.Enemy);
            Send(new[] { attacker }, default, PlayableCommandKind.Attack, target: target);
            var routeGoal = new NavPoint(-11, -14);
            Assert.True(nav.Crowd.SetRoute(attacker, routeGoal, new[] { routeGoal }));
            var tank = nav.Crowd.Units.Single(u => u.Id == attacker);
            var enemy = nav.Crowd.Units.Single(u => u.Id == target);
            var before = tank.Position;
            var hidden = new NavPoint(26, 26);
            typeof(NavUnit).GetProperty("Position").SetValue(enemy, hidden);
            typeof(NavUnit).GetProperty("Location").SetValue(enemy, new NavLocation(hidden, NavLocation.FlatSurface));
            Call("RefreshVision");
            Assert.False(View().Entities.Any(u => u.Id == target));

            Call("Step", 1d / 30);
            Assert.AreEqual(before, tank.Position);
            Assert.False(tank.Moving);
            Assert.IsNull(View().Entities.Single(u => u.Id == attacker).CurrentOrder);
            Assert.IsNull(QueueOf(attacker).Active);
            var continuation = QueueOf(attacker).Pending;
            Assert.AreEqual(PlayableCommandKind.AttackMove, continuation.Kind);
            Assert.AreEqual(new NavPoint(-10, -10), continuation.Anchor.Value.Position);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void QueuedAttackWaitsForTheFrameContainingItsIssuance(bool receiptOneTickAhead)
        {
            int tank = Spawn(-14, -14);
            var ids = new[] { tank };
            Send(ids, new NavPoint(-8, -14));
            var model = new PlayableOrderMarkers(new EnvironmentArtProfile());
            var append = new PlayableCommand(1, ++seq, "player-1", PlayableCommandKind.AttackMove,
                ids, new NavPoint(-4, -10), mode: PlayableOrderMode.Append);

            // The presentation worker can deliver several pre-command frames while the
            // authority delivers its receipt independently of the visible frame.
            var before = View();
            if (receiptOneTickAhead) Deliver();
            seq++;
            var inFlight = View();
            model.Submitted(before, append);
            var receipt = Apply(append);
            Assert.AreEqual(PlayableCommandStatus.Applied, receipt.Status);
            Assert.AreEqual(receipt.AppliedTick, inFlight.Tick);
            Assert.Greater(inFlight.Sequence, before.Sequence);
            Assert.AreEqual(before.Tick + (receiptOneTickAhead ? 1 : 0), receipt.AppliedTick);
            model.Observe(before, new[] { receipt }, 0);
            model.Observe(inFlight, Array.Empty<PlayableCommandReceipt>(), .05);
            Assert.IsEmpty(model.Visible(inFlight, ids, .05));

            seq++;
            var after = View();
            model.Observe(after, Array.Empty<PlayableCommandReceipt>(), .1);
            var markers = model.Visible(after, ids, .1);
            Assert.AreEqual(2, markers.Count);
            var flash = markers.Single(marker => marker.ConfirmationElapsed >= 0);
            Assert.AreEqual(append.Sequence, flash.CommandSequence);
            Assert.AreEqual(QueueMarkerPhase.Deferred, flash.Phase);
            Assert.AreEqual(0, flash.ConfirmationElapsed, "the first confirmed frame starts the animation");
            Assert.That(model.Visible(after, ids, .2).Last().ConfirmationElapsed, Is.EqualTo(.1).Within(.00001));
            Assert.IsEmpty(model.Visible(after, ids, 1.11));
        }

        [Test]
        public void SupersededReceiptCannotClearANewerConfirmation()
        {
            var ids = new[] { Spawn(-14, -14) };
            var model = new PlayableOrderMarkers(new EnvironmentArtProfile());
            var first = new PlayableCommand(1, ++seq, "player-1", PlayableCommandKind.Move, ids, new NavPoint(-8, -14));
            model.Submitted(View(), first);
            var firstReceipt = Apply(first);
            var next = new PlayableCommand(1, ++seq, "player-1", PlayableCommandKind.AttackMove, ids, new NavPoint(-5, -12));
            model.Submitted(View(), next);
            var nextReceipt = Apply(next);

            var view = View();
            model.Observe(view, new[] { firstReceipt, nextReceipt }, .1);
            Assert.AreEqual(next.Sequence, model.Visible(view, ids, .1).Single().CommandSequence);
            Deliver();
            seq++;
            view = View();
            model.Observe(view, Array.Empty<PlayableCommandReceipt>(), .2);
            var marker = model.Visible(view, ids, .2).Single();
            Assert.AreEqual(next.Sequence, marker.CommandSequence);
            Assert.That(marker.ConfirmationElapsed, Is.EqualTo(.1).Within(.00001));
        }

        [Test]public void AppendShowsOnlyRealEdgesAcrossDivergentRecipientsUntilItsDeadline()
        {
            int a=Spawn(-14,-14), b=Spawn(-18,-14);
            var first=new NavPoint(-8,-14); var second=new NavPoint(-12,-16);
            Send(new[]{a},first); Send(new[]{b},second);
            var ids=new[]{a,b};
            var model=new PlayableOrderMarkers();
            var append=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.AttackMove,ids,
                new NavPoint(-4,-10),mode:PlayableOrderMode.Append);
            model.Submitted(View(),append);
            Assert.IsEmpty(model.Visible(View(),ids,10));
            var receipt=Apply(append);
            model.Observe(View(),new[]{receipt},10);
            var nodes=model.Visible(View(),ids,10.8);
            Assert.AreEqual(3,nodes.Count);
            var tail=nodes.Single(m=>m.ConfirmationElapsed>=0);
            CollectionAssert.AreEquivalent(new[]{first,second},tail.Incoming.Select(p=>p.Position));
            Assert.IsTrue(nodes.All(m=>Math.Abs(m.ChainElapsed-.8)<.00001));
            Assert.AreEqual(1,nodes[0].Incoming.Count);
            Assert.AreEqual(1,nodes[1].Incoming.Count);
            Assert.AreNotEqual(first,nodes[1].Incoming[0].Position);
            var subset=model.Visible(View(),new[]{a},10.8);
            Assert.AreEqual(2,subset.Count);
            Assert.AreEqual(first,subset.Last().Incoming.Single().Position);
            Assert.IsEmpty(model.Visible(View(),ids,11.01));
        }

        [Test]public void VectorTimingRequiresAppliedIssuanceAndDoesNotRenewOrReplayOnSelection()
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14);var model=new PlayableOrderMarkers();
            var command=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Move,new[]{a,b},new NavPoint(-8,-14));
            model.Submitted(View(),command);Assert.Zero(model.Visible(View(),new[]{a,b},10).Count);
            var receipt=Apply(command);model.Observe(View(),new[]{receipt},10);
            var marker=model.Visible(View(),Array.Empty<int>(),10.2).Single();Assert.That(marker.ConfirmationElapsed,Is.EqualTo(.2).Within(.0001));
            model.Observe(View(),Array.Empty<PlayableCommandReceipt>(),10.4);
            Assert.That(model.Visible(View(),Array.Empty<int>(),10.5).Single().ConfirmationElapsed,Is.EqualTo(.5).Within(.0001));
            model.Selected(View(),new[]{a,b},10.6);Assert.True(model.Visible(View(),new[]{a,b},10.7).All(m=>m.ConfirmationElapsed<0));
        }
        [Test]public void VectorDirectAttackTracksLiveTargetAndNeverCachesHiddenPosition()
        {
            int a=Spawn(-14,-14),enemy=Spawn(-10,-10,PlayableOwner.Enemy);var model=new PlayableOrderMarkers();
            var command=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Attack,new[]{a},targetId:enemy);
            model.Submitted(View(),command);var receipt=Apply(command);model.Observe(View(),new[]{receipt},10);
            Assert.True(model.Visible(View(),Array.Empty<int>(),10.1).Single().Attack);
            var target=nav.Crowd.Units.Single(u=>u.Id==enemy);var point=new NavPoint(-9,-10);
            typeof(NavUnit).GetProperty("Position").SetValue(target,point);typeof(NavUnit).GetProperty("Location").SetValue(target,new NavLocation(point,NavLocation.FlatSurface));
            Assert.AreEqual(point,model.Visible(View(),Array.Empty<int>(),10.2).Single().Location.Value.Position);
            point=new NavPoint(26,26);typeof(NavUnit).GetProperty("Position").SetValue(target,point);typeof(NavUnit).GetProperty("Location").SetValue(target,new NavLocation(point,NavLocation.FlatSurface));
            Assert.Zero(model.Visible(View(),Array.Empty<int>(),10.3).Count);
        }
        [Test]public void VectorNearbyRepeatedClickReplacesPreviousGroupFlash()
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14);var model=new PlayableOrderMarkers();
            foreach(int id in new[]{a,b})
            {
                var command=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Move,new[]{id},new NavPoint(-8,-14));
                model.Submitted(View(),command);var receipt=Apply(command);model.Observe(View(),new[]{receipt},10+seq*.1);
            }
            var shown=model.Visible(View(),Array.Empty<int>(),10.3);Assert.AreEqual(1,shown.Count);Assert.AreEqual(seq,shown[0].CommandSequence);
        }
        [Test]public void VectorRejectedReceiptAndStopDoNotLeaveConfirmation()
        {
            int a=Spawn(-14,-14);var model=new PlayableOrderMarkers();
            var invalid=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Move,new[]{a},new NavPoint(10000,10000));
            model.Submitted(View(),invalid);var receipt=Apply(invalid);Assert.AreNotEqual(PlayableCommandStatus.Applied,receipt.Status);
            model.Observe(View(),new[]{receipt},10);Assert.Zero(model.Visible(View(),Array.Empty<int>(),10.1).Count);
            var move=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Move,new[]{a},new NavPoint(-8,-14));model.Submitted(View(),move);var moved=Apply(move);model.Observe(View(),new[]{moved},11);
            Assert.AreEqual(1,model.Visible(View(),Array.Empty<int>(),11.1).Count);
            var stop=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Stop,new[]{a});model.Submitted(View(),stop);var stopped=Apply(stop);model.Observe(View(),new[]{stopped},11.2);
            Assert.Zero(model.Visible(View(),Array.Empty<int>(),11.3).Count);
        }
        [Test]public void ExplicitSelectionExpiresEvenWhileSelectedAndPollingOrTargetMotionCannotRenew()
        {
            int a=Spawn(-14,-14),enemy=Spawn(-10,-10,PlayableOwner.Enemy);Send(new[]{a},default,PlayableCommandKind.Attack,target:enemy);Send(new[]{a},new NavPoint(-12,-14),append:true);
            var model=new PlayableOrderMarkers();model.Selected(View(),new[]{a},10);Assert.AreEqual(1,model.Visible(View(),new[]{a},10.5).Count);
            var target=nav.Crowd.Units.Single(n=>n.Id==enemy);var point=new NavPoint(-9,-10);typeof(NavUnit).GetProperty("Position").SetValue(target,point);typeof(NavUnit).GetProperty("Location").SetValue(target,new NavLocation(point,NavLocation.FlatSurface));
            Assert.AreEqual(point,model.Visible(View(),new[]{a},10.9).Single().Location.Value.Position);Assert.Zero(model.Visible(View(),new[]{a},11.01).Count,"still selected; no polling renewal");
            model.Selected(View(),new[]{a},12);Assert.AreEqual(1,model.Visible(View(),new[]{a},12.1).Count);Assert.Zero(model.Visible(View(),new[]{a},13.01).Count);Assert.NotNull(QueueOf(a).Active);
        }
        PlayableUnitQueueSnapshot QueueOf(int id)=>(PlayableUnitQueueSnapshot)Call("TacticalQueueProjection",id,PlayableOwner.Player);
        [Test]public void ActualAcceptedPendingFlashesAfterDeselectionButAdmissionAndIgnoredAppendDoNot()
        {
            int a=Spawn(-14,-14);Send(new[]{a},new NavPoint(-12,-14));Deliver();var model=new PlayableOrderMarkers();model.Selected(View(),new[]{a},0);
            var command=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Move,new[]{a},new NavPoint(-8,-14));model.Submitted(View(),command);Assert.AreEqual(1,model.Visible(View(),new[]{a},.1).Count,"transport admission alone cannot make recent");var receipt=Apply(command);model.Observe(View(),new[]{receipt},.2);
            var shown=model.Visible(View(),new[]{a},.3);Assert.AreEqual(1,shown.Count);Assert.AreEqual(QueueMarkerPhase.Pending,shown[0].Phase,"issuance window shows only the newly accepted pending, never claims it is active");
            Assert.AreEqual(1,model.Visible(View(),Array.Empty<int>(),.4).Count);Assert.Zero(model.Visible(View(),new[]{a},1.21).Count);model.Selected(View(),new[]{a},1.3);Assert.AreEqual(QueueMarkerPhase.Active,model.Visible(View(),new[]{a},1.4).Single().Phase,"selection shows actual old active while replacement remains pending");
            for(int k=0;k<64;k++)Send(new[]{a},new NavPoint(-10,-14),append:true);
            var overflow=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Move,new[]{a},new NavPoint(-10,-14),mode:PlayableOrderMode.Append);model.Submitted(View(),overflow);receipt=Apply(overflow);model.Observe(View(),new[]{receipt},2);Assert.Zero(model.Visible(View(),Array.Empty<int>(),2.1).Count);Assert.AreEqual(1,model.Visible(View(),new[]{a},2.1).Count,"ignored overflow cannot cancel the prior selection exposure");Assert.Zero(model.Visible(View(),new[]{a},2.31).Count,"ignored overflow cannot renew it");Assert.AreEqual(64,QueueOf(a).Deferred.Count);
            var follow=new PlayableCommand(1,++seq,"player-1",PlayableCommandKind.Follow,new[]{a},targetId:a,mode:PlayableOrderMode.Append);model.Submitted(View(),follow);receipt=Apply(follow);model.Observe(View(),new[]{receipt},3);Assert.Zero(model.Visible(View(),new[]{a},3.1).Count);
        }
        [Test]public void SelectionWindowIsFogOwnerAndRestoreSafeWithoutPauseRenewal()
        {
            int a=Spawn(-14,-14),enemy=Spawn(-10,-10,PlayableOwner.Enemy);Send(new[]{a},default,PlayableCommandKind.Attack,target:enemy);var model=new PlayableOrderMarkers();model.Selected(View(),new[]{a},0);Assert.AreEqual(1,model.Visible(View(paused:true),new[]{a},.2).Count);
            var position=new NavPoint(26,26);var target=nav.Crowd.Units.Single(n=>n.Id==enemy);typeof(NavUnit).GetProperty("Position").SetValue(target,position);typeof(NavUnit).GetProperty("Location").SetValue(target,new NavLocation(position,NavLocation.FlatSurface));Assert.Zero(model.Visible(View(paused:true),new[]{a},.3).Count);Assert.Zero(model.Visible(View(PlayableOwner.Enemy),new[]{a},.4).Count);
            model.Selected(View(),new[]{a},.5);Assert.Zero(model.Visible(View(paused:true),new[]{a},1.51).Count);
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-marker-test");domain=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-marker-test"});nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);Assert.Zero(model.Visible(View(),new[]{a},2).Count);
        }
        [Test]public void TargetDeathAndRecipientSubsetClearRemoveExposureWithoutAnewEvent()
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14),enemy=Spawn(-10,-10,PlayableOwner.Enemy);Send(new[]{a,b},default,PlayableCommandKind.Attack,target:enemy);var model=new PlayableOrderMarkers();model.Selected(View(),new[]{a,b},0);Assert.AreEqual(1,model.Visible(View(),new[]{a,b},.1).Count);
            Send(new[]{a},default,PlayableCommandKind.Hold);Assert.AreEqual(1,model.Visible(View(),new[]{a,b},.2).Count);Assert.Zero(model.Visible(View(),new[]{a},.2).Count);
            var units=(System.Collections.IDictionary)D.GetField("units",F).GetValue(domain);units[enemy].GetType().GetField("Health").SetValue(units[enemy],0);Assert.Zero(model.Visible(View(),new[]{a,b},.3).Count);Assert.Zero(model.Visible(View(),new[]{a,b},1.1).Count);
        }
        [Test]public void SharedSequenceDeduplicatesExactOwnSelectionAndTracksPendingReplacement()
        {
            int a=Spawn(-14,-14),b=Spawn(-18,-14),enemy=Spawn(-10,-10,PlayableOwner.Enemy);
            Send(new[]{a,b},new NavPoint(-12,-14));Deliver();Send(new[]{a,b},new NavPoint(-10,-14),PlayableCommandKind.AttackMove,true);Send(new[]{a,b},default,PlayableCommandKind.Attack,true,enemy);
            var markers=PlayableQueueMarkers.ForSelection(View(),new[]{a,b,enemy});Assert.AreEqual(3,markers.Count);CollectionAssert.AreEqual(new[]{1,2,3},markers.Select(m=>m.Number));Assert.AreEqual(QueueMarkerPhase.Active,markers[0].Phase);Assert.False(markers[0].Attack);Assert.True(markers[1].Attack);Assert.NotNull(markers[2].Location);
            Assert.Zero(PlayableQueueMarkers.ForSelection(View(),Array.Empty<int>()).Count);Assert.Zero(PlayableQueueMarkers.ForSelection(View(PlayableOwner.Enemy),new[]{a,b}).Count);
            Send(new[]{a},new NavPoint(-8,-14));var subset=PlayableQueueMarkers.ForSelection(View(),new[]{a});Assert.AreEqual(2,subset.Count);Assert.AreEqual(QueueMarkerPhase.Active,subset[0].Phase);Assert.AreEqual(QueueMarkerPhase.Pending,subset[1].Phase);
            var remaining=PlayableQueueMarkers.ForSelection(View(),new[]{b});Assert.AreEqual(3,remaining.Count);Assert.AreEqual(markers[2].IssuanceId,remaining[2].IssuanceId);
            Send(new[]{a},default,PlayableCommandKind.Hold);Assert.Zero(PlayableQueueMarkers.ForSelection(View(),new[]{a}).Count);Assert.AreEqual(3,PlayableQueueMarkers.ForSelection(View(),new[]{b}).Count);
        }
        [Test]public void HiddenLivingTargetHasNoPositionAndRestorePauseAndReselectionUseCurrentObservation()
        {
            int a=Spawn(-14,-14),enemy=Spawn(-10,-10,PlayableOwner.Enemy);Send(new[]{a},new NavPoint(-12,-14));Deliver();Send(new[]{a},default,PlayableCommandKind.Attack,true,enemy);
            var visible=PlayableQueueMarkers.ForSelection(View(),new[]{a});Assert.NotNull(visible.Last().Location);
            var hiddenPosition=new NavPoint(26,26);var targetActor=nav.Crowd.Units.Single(n=>n.Id==enemy);typeof(NavUnit).GetProperty("Position").SetValue(targetActor,hiddenPosition);typeof(NavUnit).GetProperty("Location").SetValue(targetActor,new NavLocation(hiddenPosition,NavLocation.FlatSurface));
            var hidden=PlayableQueueMarkers.ForSelection(View(),new[]{a});Assert.AreEqual(2,hidden.Count);Assert.Null(hidden.Last().Location);Assert.AreEqual(visible.Last().IssuanceId,hidden.Last().IssuanceId);
            var bytes=(byte[])Call("CaptureWorldBytes",7,"queue-marker-test");domain=D.GetMethod("RestoreWorldBytes",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{bytes,PlayableProfile.Default,7,"queue-marker-test"});nav=(NavigationSession)D.GetProperty("Navigation",F).GetValue(domain);
            var restored=PlayableQueueMarkers.ForSelection(View(paused:true),new[]{a});Assert.AreEqual(hidden.Last().IssuanceId,restored.Last().IssuanceId);Assert.Null(restored.Last().Location);Assert.Zero(PlayableQueueMarkers.ForSelection(View(),new[]{enemy}).Count);
            Send(new[]{a},default,PlayableCommandKind.Stop);Assert.Zero(PlayableQueueMarkers.ForSelection(View(),new[]{a}).Count);
        }
    }
}
