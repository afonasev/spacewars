using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Input;
using Spacewars.Simulation;
using Spacewars.Runtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Spacewars.Input.Tests
{
    public sealed partial class OrdinaryLocalPadTests
    {
        private string RallyDiagnostics()
        {
            if(Runtime==null)return "";
            var domain=typeof(PlayableRuntime).GetField("domain",F).GetValue(Runtime);
            var nav=(NavigationSession)domain.GetType().GetProperty("Navigation",F).GetValue(domain);
            var corridor=typeof(NavigationSession).GetProperty("LastCorridorFailure",F).GetValue(nav);
            return " tick="+Runtime.Latest.Tick+" pending="+nav.PendingCount+" requests="+nav.Requests.Count+" rejected="+nav.RejectedResults+" corridor="+corridor+" admission="+string.Join(";",Runtime.NavigationBinding.Admission.Requests.Select(r=>r.Entity+":"+r.Request+":"+r.Order))+
                " worker="+string.Join(",",typeof(CertifiedRoutePublication).GetProperties().Where(p=>p.PropertyType.IsPrimitive||p.PropertyType==typeof(string)).Select(p=>p.Name+":"+p.GetValue(Get<UnityHostRouteService>(app,"routeService").CertifiedPublication)))+" scheduler="+string.Join(",",typeof(NavSchedulerCounters).GetProperties().Select(prop=>prop.Name+":"+prop.GetValue(Get<UnityHostRouteService>(app,"routeService").CertifiedCounters)))+" projection="+Get<UnityHostRouteService>(app,"routeService")?.LastProjectionFailure+" points="+string.Join(";",Runtime.Latest.Buildings.Where(b=>b.PrivateState?.PendingRally!=null).Select(b=>b.Id+":"+b.PrivateState.PendingRally+":"+b.PrivateState.HasRally));
        }
        private Vector2 RallyMapScreen(PlayableBootstrap seat,int kind,NavPoint point)
        {
            var map=Get<PlayableMapSurface>(seat,kind==2?"tacticalMap":"compactMap");var profile=Get<PlayableProfile>(seat,"profile");
            var uv=new PlayableMapTransform(profile.ArenaHalfExtent,profile.ArenaHalfExtent).Project(point);
            var panel=map.worldBound.position+new Vector2((float)uv.X*map.worldBound.width,(float)uv.Z*map.worldBound.height);
            float scale=host.GetComponent<UIDocument>().panelSettings.scale;
            return new Vector2(panel.x*scale,Screen.height-panel.y*scale);
        }
        // Rally UI now belongs only to actual producers. Prepare a real factory through
        // the ordinary command path; keep the existing route/gesture assertions intact.
        private IEnumerator BuildRallyFactory(PlayableBootstrap seat)
        {
            var view=Get<PlayableSnapshot>(seat,"view");var centre=view.Buildings.First(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            var site=view.Sites.Single(s=>s.Site.Id==centre.SiteId);var slot=site.Site.Slots.First(s=>!view.Buildings.Any(b=>b.SiteId==site.Site.Id&&b.SlotId==s.Id));
            long seq=Get<long>(seat,"sequence")+1;Put(seat,"sequence",seq);
            Assert.True(Runtime.TrySubmit(new PlayableCommand(view.Generation,seq,view.OwnerId,PlayableCommandKind.BuildAt,Array.Empty<int>(),siteId:site.Site.Id,slotId:slot.Id,buildingKind:PlayableBuildingKind.Factory,parentId:centre.Id)).Accepted);
            bool Ready()=>Get<PlayableSnapshot>(seat,"view").Buildings.Any(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Factory&&b.Phase==ConstructionPhase.Ready);
            float end=Time.realtimeSinceStartup+(float)Get<PlayableProfile>(seat,"profile").FactoryBuildSeconds+15;
            while(!Ready()&&Time.realtimeSinceStartup<end){Call(app,"OnApplicationFocus",true);Call(app,"UpdateFrame");yield return null;}
            Assert.True(Ready(),"Real producer setup must finish before rally interaction");
        }
        private NavPoint RallyTestTarget(PlayableBootstrap seat,PlayableBuildingSnapshot producer)
        {
            var view=Get<PlayableSnapshot>(seat,"view");var profile=Get<PlayableProfile>(seat,"profile");
            var site=view.Sites.Single(s=>s.Site.Id==producer.SiteId);var slot=site.Site.Slots.Single(s=>s.Id==producer.SlotId);
            // Keep the original six-metre test distance, but bind it to the authored
            // outward slot direction. Global +X points back into southern HQs.
            var target=new NavPoint(producer.Position.X+Math.Cos(slot.Heading)*6,producer.Position.Z+Math.Sin(slot.Heading)*6);
            var old=new NavPoint(producer.Position.X+6,producer.Position.Z);
            TestContext.WriteLine("rally setup: site="+site.Site.Id+" slot="+slot.Id+" heading="+slot.Heading+" factory="+producer.Position.X+","+producer.Position.Z+" oldTarget="+old.X+","+old.Z+" oldFree="+view.Geometry.IsFree(old,profile.TankCollisionRadius)+" target="+target.X+","+target.Z);
            foreach(var kind in new[]{PlayableEntityKind.Tank,PlayableEntityKind.Explorer,PlayableEntityKind.Shkval})
                Assert.IsTrue(view.Geometry.IsFree(target,PlayableUnitRules.Radius(profile,kind)),"Rally input fixture requires a free target footprint for "+kind);
            return target;
        }
        [UnityTest] public IEnumerator MouseKeepsDockedCommandsAtAnyDistanceAndKeepsUnitCircles()
        {
            yield return StartOrdinary(1,configureRoster:r=>r.Participants[0].DeviceId=0);Put(app,"battleController",false);
            var view=Get<PlayableSnapshot>(app,"view");var building=view.Buildings.First(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            Selection(app).Clear();Selection(app).Add(building.Id);Put(app,"battleRally",false);
            var camera=Get<Camera>(app,"cameraView");var world=Get<PlayableWorld>(app,"world");var screen=(Vector2)camera.WorldToScreenPoint(world.Point(building.Position));
            Set(Mouse.current.position,screen);InputSystem.Update();Call(app,"UpdateHud");yield return null;Call(app,"UpdateHud");
            Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(app,"root").Q("desktop-command-grid").resolvedStyle.display);
            Set(Mouse.current.position,new Vector2(Screen.width-2,Screen.height-2));InputSystem.Update();Call(app,"UpdateHud");
            Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>(app,"battleRing").style.display.value);Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(app,"root").Q("desktop-command-grid").resolvedStyle.display);CollectionAssert.AreEqual(new[]{building.Id},Selection(app));
            yield return Capture("mouse-distant-building",()=>{Put(app,"battleController",false);Set(Mouse.current.position,new Vector2(Screen.width-2,Screen.height-2));Call(app,"UpdateHud");});
            Set(Mouse.current.position,screen);InputSystem.Update();Call(app,"UpdateHud");Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(app,"root").Q("desktop-command-grid").resolvedStyle.display);
            var unit=view.Entities.First(e=>e.Owner==view.Owner);Selection(app).Clear();Selection(app).Add(unit.Id);Call(app,"Render");
            Assert.IsTrue(world.Actors[unit.Id].Selection.activeSelf,"GAME_SPEC 2026-10-10: ground selection rings stay visible for mouse and gamepad.");CollectionAssert.AreEqual(new[]{unit.Id},Selection(app));
            Put(app,"battleController",true);Call(app,"Render");Assert.IsTrue(world.Actors[unit.Id].Selection.activeSelf);
            Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }
        [UnityTest] public IEnumerator MixedSeatsKeepKeyboardConsoleAndGamepadWheel()
        {
            yield return StartOrdinary(2,configureRoster:r=>r.Participants[0].DeviceId=0);
            var keyboard=Seats[0];
            var pad=Seats[1];
            void SelectBase(PlayableBootstrap seat)
            {
                var view=Get<PlayableSnapshot>(seat,"view");
                var building=view.Buildings.First(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
                Selection(seat).Clear();
                Selection(seat).Add(building.Id);
                Call(seat,"UpdateHud");
            }
            SelectBase(keyboard);SelectBase(pad);
            yield return null;
            void CheckMenus()
            {
                var left=Get<VisualElement>(keyboard,"root");
                var grid=left.Q("desktop-command-grid");
                Assert.NotNull(grid);
                Inside(left.worldBound,grid.worldBound,"keyboard commands");
                Assert.AreEqual(DisplayStyle.None,Get<OrbitalBattleRing>(keyboard,"battleRing").resolvedStyle.display);
                var right=Get<VisualElement>(pad,"root");
                Assert.IsNull(right.Q("desktop-command-grid"));
                var ring=Get<OrbitalBattleRing>(pad,"battleRing");
                Assert.AreEqual(DisplayStyle.Flex,ring.resolvedStyle.display);
                Inside(right.worldBound,ring.worldBound,"controller wheel");
            }
            CheckMenus();
            yield return Capture("mixed-command-console",()=>{SelectBase(keyboard);SelectBase(pad);},captureChecks:CheckMenus);
            Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }
        [UnityTest] public IEnumerator MouseRallyUsesFieldCompactAndTacticalMapForProducerKinds()
        {
            yield return StartOrdinary(1);yield return BuildRallyFactory(app);Put(app,"battleController",false);var original=Get<PlayableSnapshot>(app,"view");var own=original.Buildings.First(b=>b.Owner==original.Owner&&b.Kind==PlayableBuildingKind.Factory);var point=RallyTestTarget(app,own);
            foreach(var kind in new[]{PlayableBuildingKind.Factory,PlayableBuildingKind.Hangar})
            foreach(int mapKind in new[]{0,1,2})
            {
                var current=Runtime.Latest;var producer=new PlayableBuildingSnapshot(own.Id,current.Owner,kind,own.Position,own.Health,1,0,0,default);
                // Presentation variants share a real authoritative factory ID; authority/routing is executed, not copied.
                var view=new PlayableSnapshot(current.ProfileId,current.ProfileRevision,current.Generation,current.Seed,current.Sequence,current.Tick,current.Status,false,current.Outcome,current.Credits,current.Geometry,current.Entities.ToArray(),new[]{producer},current.Projectiles.ToArray(),current.Metrics,null,vision:current.Vision,owner:current.Owner,ownerId:current.OwnerId);
                Put(app,"view",view);Selection(app).Clear();Selection(app).Add(own.Id);
                Call(app,"UpdateMaps");if(mapKind==2){Call(app,"ToggleMap");yield return null;yield return null;Call(app,"UpdateMaps");}
                if(mapKind==0){var camera=Get<Camera>(app,"cameraView");var screen=(Vector2)camera.WorldToScreenPoint(Get<PlayableWorld>(app,"world").Point(point));var converted=(NavPoint)Call(app,"Ground",screen);Assert.AreEqual(point.X,converted.X,.01);Assert.AreEqual(point.Z,converted.Z,.01);Call(app,"Order",screen,false,false);}
                else{var screen=RallyMapScreen(app,mapKind,point);var converted=(NavPoint)Call(app,"MapGround",mapKind,screen);Assert.AreEqual(point.X,converted.X,.01);Assert.AreEqual(point.Z,converted.Z,.01);Call(app,"MapOrder",mapKind,screen,false,false);}
                long sequence=Get<long>(app,"sequence");Assert.Greater(sequence,0);Call(app,"CloseMap");
                yield return Wait(()=>Runtime.OfflineFrame.Receipts.Any(r=>r.Receipt.Sequence==sequence&&r.Receipt.OwnerId==current.OwnerId&&r.Receipt.Status==PlayableCommandStatus.Applied),"mouse rally "+kind+" map "+mapKind);
                Call(app,"UpdateFrame");var applied=Get<PlayableSnapshot>(app,"view").Buildings.Single(b=>b.Id==own.Id);
                Assert.IsTrue(applied.PrivateState.HasRally);Assert.AreEqual(point.X,applied.Rally.X,.01);Assert.AreEqual(point.Z,applied.Rally.Z,.01);
                Assert.AreEqual(1,Get<PlayableMapSurface>(app,"compactMap").RallyFlagCount);
            }
            Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }
        [UnityTest] public IEnumerator PadFlagPlacementSurvivesMapTogglesReturnsToProducerAndCancelsSafely()
        {
            yield return StartOrdinary(2);var seat=Seats[1];var other=Seats[0];yield return BuildRallyFactory(seat);Put(seat,"battleController",true);var view=Get<PlayableSnapshot>(seat,"view");var own=view.Buildings.First(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Factory);
            Selection(seat).Clear();Selection(seat).Add(own.Id);PadCursor(seat,own.Position);Call(app,"UpdateFrame");
            Call(seat,"ExecuteBattleAction","rally",false,true);Call(app,"UpdateFrame");
            Assert.IsTrue(Get<bool>(seat,"battleRally"));var world=Get<PlayableWorld>(seat,"world");Assert.IsNotNull(world.RallyPreview);Assert.IsTrue(world.RallyPreview.gameObject.activeSelf);
            AssertFlagColor(world.RallyPreview,(Color)Call(seat,"LobbyPaint",view.Owner));
            Assert.IsNull(Get<PlayableWorld>(other,"world").RallyPreview);Assert.AreEqual(Get<Camera>(seat,"cameraView").cullingMask,1<<world.RallyPreview.gameObject.layer);
            Assert.AreEqual(DisplayStyle.None,Get<VisualElement>(seat,"battleCursorVisual").style.display.value);
            yield return Capture("pad-world-flag-preview");
            Tap(pads[1],pads[1].selectButton);Assert.IsTrue(Get<bool>(seat,"mapOpen"));Assert.AreEqual("rallyMap",Get<OfflinePadGestures>(seat,"battleGestures").Mode);
            Assert.IsTrue(Get<bool>(seat,"battleRally"));Assert.IsFalse(world.RallyPreview.gameObject.activeSelf);
            Tap(pads[1],pads[1].selectButton);Assert.IsFalse(Get<bool>(seat,"mapOpen"));Assert.AreEqual("rallyTarget",Get<OfflinePadGestures>(seat,"battleGestures").Mode);
            Tap(pads[1],pads[1].selectButton);Assert.IsTrue(Get<bool>(seat,"mapOpen"));
            var point=RallyTestTarget(seat,own);PadCursor(seat,point);Call(app,"UpdateFrame");
            Assert.AreEqual(DisplayStyle.Flex,Get<VisualElement>(seat,"battleCursorVisual").style.display.value);
            Assert.AreSame(Resources.Load<Texture2D>("OrbitalIcons/rally"),Get<VisualElement>(seat,"battleCursorVisual").style.backgroundImage.value.texture);
            Assert.IsEmpty(Get<VisualElement>(seat,"tacticalOverlay").Q("tactical-map-background").Query<Label>().ToList(),"Rally map keeps the requested hint-free layout.");
            yield return Capture("pad-tactical-flag-preview");AssertTacticalScreen(seat);Tap(pads[1],pads[1].buttonSouth);long sequence=Get<long>(seat,"sequence");
            Assert.IsFalse(Get<bool>(seat,"battleRally"));Assert.IsFalse(Get<bool>(seat,"mapOpen"));Assert.AreEqual("buildingWheel",Get<OfflinePadGestures>(seat,"battleGestures").Mode);CollectionAssert.AreEqual(new[]{own.Id},Selection(seat));
            var centered=(NavPoint)Call(seat,"Ground",Get<Camera>(seat,"cameraView").pixelRect.center);Assert.AreEqual(own.Position.X,centered.X,.05);Assert.AreEqual(own.Position.Z,centered.Z,.05);
            yield return Wait(()=>Runtime.OfflineFrame.Receipts.Any(r=>r.Receipt.Sequence==sequence&&r.Receipt.OwnerId==view.OwnerId&&r.Receipt.Status==PlayableCommandStatus.Applied),"pad map rally");Call(app,"UpdateFrame");
            var applied=Get<PlayableSnapshot>(seat,"view").Buildings.Single(b=>b.Id==own.Id);Assert.IsTrue(applied.PrivateState.HasRally);Assert.AreEqual(point.X,applied.Rally.X,.01);Assert.AreEqual(point.Z,applied.Rally.Z,.01);
            AssertFlagColor(world.RallyFlags[own.Id],(Color)Call(seat,"LobbyPaint",view.Owner));
            Assert.AreEqual(DisplayStyle.Flex,Get<OrbitalBattleRing>(seat,"battleRing").style.display.value);yield return Capture("pad-rally-confirmed-menu");
            Call(seat,"ExecuteBattleAction","rally",false,true);Call(app,"UpdateFrame");Tap(pads[1],pads[1].selectButton);Tap(pads[1],pads[1].buttonEast);Call(app,"UpdateFrame");
            Assert.IsFalse(Get<bool>(seat,"battleRally"));Assert.IsFalse(Get<bool>(seat,"mapOpen"));Assert.AreEqual(sequence,Get<long>(seat,"sequence"));
            var unchanged=Get<PlayableSnapshot>(seat,"view").Buildings.Single(b=>b.Id==own.Id);Assert.AreEqual(point.X,unchanged.Rally.X,.01);Assert.AreEqual(point.Z,unchanged.Rally.Z,.01);
            Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }
        [UnityTest]
        public IEnumerator SharedRallyUsesEachProducersAdmissionAndKeepsLocalOwnersSeparate()
        {
            yield return StartOrdinary(2, configureRoster: roster => roster.Participants[0].DeviceId = 0);
            var keyboardSeat = Seats[0];
            var padSeat = Seats[1];
            yield return BuildRallyFactory(padSeat);
            var padView = Get<PlayableSnapshot>(padSeat, "view");
            var factory = padView.Buildings.Single(b => b.Owner == padView.Owner && b.Kind == PlayableBuildingKind.Factory);
            var headquarters = padView.Buildings.Single(b => b.Owner == padView.Owner && b.Kind == PlayableBuildingKind.Headquarters);
            var site = padView.Sites.Single(s => s.Site.Id == headquarters.SiteId);
            var slot = site.Site.Slots.First(s => !padView.Buildings.Any(b => b.SiteId == site.Site.Id && b.SlotId == s.Id));
            PlayableSnapshot PadView() => Runtime.OfflineFrame.Views[padView.OwnerId];
            var profile = Get<PlayableProfile>(padSeat, "profile");
            yield return Wait(() => PadView().Credits >= profile.HangarCreditCost, "save credits for the hangar");
            long sequence = Get<long>(padSeat, "sequence") + 1;
            Put(padSeat, "sequence", sequence);
            Assert.True(Runtime.TrySubmit(new PlayableCommand(padView.Generation, sequence, padView.OwnerId,
                PlayableCommandKind.BuildAt, Array.Empty<int>(), siteId: site.Site.Id, slotId: slot.Id,
                buildingKind: PlayableBuildingKind.Hangar, parentId: headquarters.Id)).Accepted);
            PlayableCommandReceipt HangarReceipt() => Runtime.OfflineFrame.Receipts.Select(row => row.Receipt)
                .FirstOrDefault(receipt => receipt.OwnerId == padView.OwnerId && receipt.Sequence == sequence);
            yield return Wait(() => HangarReceipt() != null, "hangar construction receipt");
            Assert.AreEqual(PlayableCommandStatus.Applied, HangarReceipt().Status, HangarReceipt().Message);
            var deadline = Time.realtimeSinceStartup + (float)profile.HangarBuildSeconds + 15;
            while (!PadView().Buildings.Any(b => b.Owner == padView.Owner && b.Kind == PlayableBuildingKind.Hangar &&
                b.Phase == ConstructionPhase.Ready) && Time.realtimeSinceStartup < deadline)
            {
                Call(app, "UpdateFrame");
                yield return null;
            }
            var hangar = PadView().Buildings.SingleOrDefault(b => b.Owner == padView.Owner &&
                b.Kind == PlayableBuildingKind.Hangar && b.Phase == ConstructionPhase.Ready);
            Assert.NotNull(hangar, "Hangar must be ready before rally input. " + string.Join("; ",
                PadView().Buildings.Where(b => b.Owner == padView.Owner).Select(b => b.Kind + " " + b.Phase + " " + b.BlockedReason)));
            yield return BuildRallyFactory(keyboardSeat);
            var keyboardView = Get<PlayableSnapshot>(keyboardSeat, "view");
            var keyboardFactory = keyboardView.Buildings.Single(b => b.Owner == keyboardView.Owner && b.Kind == PlayableBuildingKind.Factory);
            PlayableBuildingSnapshot Building(int id) => PadView().Buildings.Single(b => b.Id == id);
            PlayableBuildingSnapshot KeyboardFactory() => Runtime.OfflineFrame.Views[keyboardView.OwnerId].Buildings.Single(b => b.Id == keyboardFactory.Id);
            bool At(PlayableBuildingSnapshot producer, NavPoint point) => producer.PrivateState.HasRally &&
                Math.Abs(producer.Rally.X - point.X) < .02 && Math.Abs(producer.Rally.Z - point.Z) < .02;
            bool Received(long order, PlayableCommandStatus status) => Runtime.OfflineFrame.Receipts.Any(r =>
                r.Receipt.Sequence == order && r.Receipt.OwnerId == padView.OwnerId && r.Receipt.Status == status);
            void Select(PlayableBootstrap seat, int id)
            {
                Selection(seat).Clear();
                if (id != 0) Selection(seat).Add(id);
                Call(app, "UpdateFrame");
            }
            void CheckPadHints()
            {
                var root = Get<VisualElement>(padSeat, "root");
                var hint = root.Q("rally-placement-hints");
                Assert.AreEqual(DisplayStyle.Flex, hint.style.display.value);
                Assert.IsTrue(hint.Query<Label>().ToList().Any(label => label.text == "Точка для всех"));
                foreach (var label in hint.Query<Label>().ToList())
                    Inside(root.worldBound, label.worldBound, label.text);
                if (Get<bool>(padSeat, "mapOpen"))
                {
                    Rect frame = hint[0].worldBound;
                    Assert.False(frame.Overlaps(Get<Button>(padSeat, "tacticalColorsToggle").worldBound));
                    Assert.False(frame.Overlaps(Get<Button>(padSeat, "tacticalTeamToggle").worldBound));
                }
                Assert.IsNull(Get<VisualElement>(keyboardSeat, "root").Q("rally-placement-hints"));
            }

            Select(padSeat, factory.Id);
            Call(padSeat, "ExecuteBattleAction", "rally", false, true);
            var accepted = RallyTestTarget(padSeat, factory);
            Call(padSeat, "FocusPadPoint", accepted);
            Call(app, "UpdateFrame");
            yield return null;
            CheckPadHints();
            yield return Capture("shared-rally-pad-field", captureChecks: CheckPadHints);
            Call(padSeat, "FocusPadPoint", accepted);
            Call(app, "UpdateFrame");
            long before = Get<long>(padSeat, "sequence");
            Tap(pads[1], pads[1].buttonWest);
            Assert.AreEqual(before + 2, Get<long>(padSeat, "sequence"));
            Assert.False(Get<bool>(padSeat, "battleRally"));
            yield return Wait(() => At(Building(factory.Id), accepted) && At(Building(hangar.Id), accepted), "shared field rally");
            Assert.False(KeyboardFactory().PrivateState.HasRally);

            Call(padSeat, "ExecuteBattleAction", "rally", false, true);
            Call(app, "UpdateFrame");
            Tap(pads[1], pads[1].selectButton);
            Assert.True(Get<bool>(padSeat, "mapOpen"));
            // The authored basalt shoulder blocks ground movement while
            // remaining well inside the playable airspace.
            var foundry = (FoundryMap)profile.AuthoredMap;
            var blocked = new NavPoint(45 * foundry.Scale, 0);
            Assert.False(PadView().Geometry.IsFree(blocked, profile.TankCollisionRadius));
            Assert.Less(Math.Abs(blocked.X), profile.ArenaHalfExtent - profile.HawkRadius);
            PadCursor(padSeat, blocked);
            Call(app, "UpdateFrame");
            yield return null;
            CheckPadHints();
            yield return Capture("shared-rally-pad-tactical", captureChecks: CheckPadHints);
            before = Get<long>(padSeat, "sequence");
            Tap(pads[1], pads[1].buttonWest);
            Assert.False(Get<bool>(padSeat, "mapOpen"));
            Assert.False(Get<bool>(padSeat, "battleRally"));
            Assert.AreEqual(before + 2, Get<long>(padSeat, "sequence"));
            yield return Wait(() => At(Building(hangar.Id), blocked) &&
                (Received(before + 1, PlayableCommandStatus.InvalidTarget) || Received(before + 2, PlayableCommandStatus.InvalidTarget)),
                "shared rally with one rejection");
            Assert.True(At(Building(factory.Id), accepted));
            Assert.False(KeyboardFactory().PrivateState.HasRally);
            Call(app, "UpdateFrame");
            Assert.AreEqual("", Get<string>(padSeat, "notice"));

            var padRoot = Get<VisualElement>(padSeat, "root");
            var pad = pads[1];
            Selection(padSeat).Clear();
            before = Get<long>(padSeat, "sequence");
            Tap(pad, pad.dpad.up);
            Assert.AreEqual(before, Get<long>(padSeat, "sequence"), "Field D-pad up must not set rally.");
            Tap(pad, pad.selectButton);
            Assert.True(Get<bool>(padSeat, "mapOpen"));
            PadCursor(padSeat, blocked);
            var padUnit = PadView().Entities.First(e => e.Owner == padView.Owner && e.Health > 0);
            foreach (var selectionId in new[] { 0, factory.Id, padUnit.Id })
            {
                Select(padSeat, selectionId);
                before = Get<long>(padSeat, "sequence");
                Tap(pad, pad.dpad.up);
                Assert.AreEqual(before + 2, Get<long>(padSeat, "sequence"),
                    "D-pad up must only submit one rally per producer, regardless of selection.");
                CollectionAssert.AreEquivalent(selectionId == 0 ? Array.Empty<int>() : new[] { selectionId }, Selection(padSeat));
                Assert.True(Get<bool>(padSeat, "mapOpen"));
            }
            Assert.False(KeyboardFactory().PrivateState.HasRally);
            Tap(pad, pad.rightTrigger);
            Assert.True(Get<bool>(padSeat, "splitTacticalTeamExpanded"));
            before = Get<long>(padSeat, "sequence");
            Tap(pad, pad.dpad.up);
            Assert.AreEqual(before, Get<long>(padSeat, "sequence"), "The roster owns D-pad up while it covers the map.");
            Assert.AreEqual(DisplayStyle.None, padRoot.Q<Label>("pad-tactical-rally-hint").style.display.value);
            Tap(pad, pad.rightTrigger);
            Tap(pad, pad.dpad.down);
            Assert.True(Get<bool>(padSeat, "signalWheelOpen"), "D-pad down still opens the signal wheel.");
            Tap(pad, pad.dpad.up);
            Assert.AreEqual(before, Get<long>(padSeat, "sequence"), "The open wheel owns input.");
            Tap(pad, pad.buttonEast);

            Select(keyboardSeat, keyboardFactory.Id);
            yield return null;
            var keyboardRoot = Get<VisualElement>(keyboardSeat, "root");
            var mouseHint = keyboardRoot.Q<Label>("mouse-rally-hints");
            Assert.AreEqual(DisplayStyle.Flex, mouseHint.style.display.value);
            StringAssert.Contains("Alt + ПКМ", mouseHint.text);
            Call(keyboardSeat, "ToggleMap");
            yield return null;
            Call(app, "UpdateFrame");
            yield return null;
            var keyboardPoint = RallyTestTarget(keyboardSeat, keyboardFactory);
            var input = Get<PlayableInput>(keyboardSeat, "input");
            Assert.AreEqual(DisplayStyle.Flex, mouseHint.style.display.value);
            Assert.AreSame(Get<VisualElement>(keyboardSeat, "tacticalOverlay"), mouseHint.parent);
            var screen = RallyMapScreen(keyboardSeat, 2, keyboardPoint);
            Assert.AreEqual(2, Call(keyboardSeat, "MapAt", screen), "The mouse must target the live tactical map.");
            Assert.True(Get<Camera>(keyboardSeat, "cameraView").pixelRect.Contains(screen));
            Assert.True(input.CommandInputEnabled);
            void AltClick(ushort buttons)
            {
                InputSystem.QueueStateEvent(input.AssignedKeyboard, new KeyboardState(Key.LeftAlt));
                InputSystem.QueueStateEvent(input.AssignedMouse, new MouseState { position = screen, buttons = buttons });
                InputSystem.QueueStateEvent(input.AssignedMouse, new MouseState { position = screen });
                InputSystem.QueueStateEvent(input.AssignedKeyboard, new KeyboardState());
                InputSystem.Update();
                input.Poll();
            }
            long beforeMouse = Get<long>(keyboardSeat, "sequence");
            AltClick(1);
            Assert.True(Get<bool>(keyboardSeat, "signalWheelOpen"), "Alt+LMB must open the real signal wheel with a producer selected.");
            AltClick(2);
            Assert.False(Get<bool>(keyboardSeat, "signalWheelOpen"));
            Assert.AreEqual(beforeMouse, Get<long>(keyboardSeat, "sequence"));
            Selection(keyboardSeat).Clear();
            Call(app, "UpdateFrame");
            Assert.AreEqual(DisplayStyle.Flex, mouseHint.style.display.value);
            StringAssert.DoesNotContain("выбранного", mouseHint.text);
            AltClick(2);
            Assert.AreEqual(beforeMouse + 1, Get<long>(keyboardSeat, "sequence"));
            Assert.IsEmpty(Selection(keyboardSeat));
            yield return Wait(() => At(KeyboardFactory(), keyboardPoint), "mouse shared tactical rally");
            var keyboardUnit = keyboardView.Entities.First(e => e.Owner == keyboardView.Owner && e.Health > 0);
            foreach (var selectionId in new[] { keyboardFactory.Id, keyboardUnit.Id })
            {
                Select(keyboardSeat, selectionId);
                beforeMouse = Get<long>(keyboardSeat, "sequence");
                AltClick(2);
                Assert.AreEqual(beforeMouse + 1, Get<long>(keyboardSeat, "sequence"));
                CollectionAssert.AreEqual(new[] { selectionId }, Selection(keyboardSeat));
            }
            Assert.True(At(Building(factory.Id), accepted));
            Assert.True(At(Building(hangar.Id), blocked));

            yield return Capture("shared-rally-mouse-tactical", captureChecks: () =>
                Inside(keyboardRoot.worldBound, mouseHint.worldBound, mouseHint.text));
            void CheckTacticalHint(PlayableBootstrap seat, VisualElement root, Label hint)
            {
                Assert.AreEqual(DisplayStyle.Flex, hint.style.display.value);
                Inside(root.worldBound, hint.worldBound, hint.text);
                Assert.False(hint.worldBound.Overlaps(Get<PlayableMapSurface>(seat, "tacticalMap").parent.worldBound));
                Assert.False(hint.worldBound.Overlaps(Get<VisualElement>(seat, "tacticalTeam").worldBound));
            }
            yield return Capture("tactical-shared-rally-controls", captureWidth: 1280, captureHeight: 720,
                captureChecks: () =>
                {
                    CheckTacticalHint(keyboardSeat, keyboardRoot, mouseHint);
                    CheckTacticalHint(padSeat, padRoot, padRoot.Q<Label>("pad-tactical-rally-hint"));
                });
            Select(keyboardSeat, keyboardFactory.Id);
            Call(keyboardSeat, "CloseMap");
            Call(keyboardSeat, "FocusPadPoint", keyboardFactory.Position);
            Call(app, "UpdateFrame");
            yield return null;
            yield return Capture("shared-rally-mouse-field", captureChecks: () =>
                Inside(keyboardRoot.worldBound, mouseHint.worldBound, mouseHint.text));
            Runtime.RequestStop();
            yield return Wait(() => Runtime.IsStopped, "stop");
        }

        [UnityTest]
        public IEnumerator MatchNotificationClearsTheSelectionDockAndSharedMap()
        {
            yield return StartOrdinary(2, configureRoster: roster => roster.Participants[0].DeviceId = 0);
            var seat = Seats[0];
            yield return BuildRallyFactory(seat);
            var view = Get<PlayableSnapshot>(seat, "view");
            var factory = view.Buildings.Single(b => b.Owner == view.Owner && b.Kind == PlayableBuildingKind.Factory);
            Selection(seat).Clear();
            Selection(seat).Add(factory.Id);
            Call(seat, "FocusPadPoint", factory.Position);
            Call(app, "UpdateFrame");
            yield return null;
            void ShowNotice()
            {
                var current = Get<PlayableSnapshot>(seat, "view");
                Put(seat, "view", current.WithMatchEvents(new[]
                {
                    new PlayableMatchEvent(900_001, current.Tick, current.Owner,
                        MatchEventKind.BuildingCompleted, factory.Position)
                }));
                Call(seat, "UpdateMatchNotifications");
            }
            void Check()
            {
                var notice = Get<Label>(seat, "matchNotification");
                var dock = Get<VisualElement>(seat, "armyRegion");
                var map = Get<VisualElement>(app, "sharedMapFrame");
                Assert.AreEqual("Здание готово", notice.text);
                Assert.AreEqual(DisplayStyle.Flex, notice.style.display.value);
                Assert.AreEqual(DisplayStyle.Flex, dock.style.display.value);
                Assert.False(notice.worldBound.Overlaps(dock.worldBound));
                Assert.False(notice.worldBound.Overlaps(Get<Button>(seat, "orbitalLevelButton").worldBound));
                Assert.False(notice.worldBound.Overlaps(map.worldBound));
                Inside(Get<VisualElement>(seat, "root").worldBound, notice.worldBound, notice.text);
            }
            ShowNotice();
            yield return null;
            Check();
            yield return Capture("split-building-notification", ShowNotice, captureChecks: Check);
            Runtime.RequestStop();
            yield return Wait(() => Runtime.IsStopped, "stop");
        }

        [UnityTest] public IEnumerator PadRallySendsNewTankToFlag()
        {
            yield return StartOrdinary(1);yield return BuildRallyFactory(app);var seat=Seats[0];var pad=pads[0];
            Put(seat,"battleController",true);var view=Get<PlayableSnapshot>(seat,"view");var own=view.Buildings.First(b=>b.Owner==view.Owner&&b.Kind==PlayableBuildingKind.Factory);
            Call(seat,"SetPadSelection",new[]{own.Id},false);PadCursor(seat,own.Position);Call(app,"UpdateFrame");
            void AimAtAction(Func<OfflinePadAction,bool> match)
            {
                var actions=(OfflinePadAction[])Call(seat,"OrdinaryPadActions",0);int index=Array.FindIndex(actions,a=>match(a));Assert.GreaterOrEqual(index,0);
                float angle=index*Mathf.PI*2/actions.Length;Set(pad.leftStick,new Vector2(Mathf.Sin(angle),Mathf.Cos(angle)));InputSystem.Update();Call(app,"UpdateFrame");
            }
            AimAtAction(a=>a.Sector.Id=="rally");Tap(pad,pad.buttonSouth);Assert.True(Get<bool>(seat,"battleRally"),"Actual rally petal must enter placement.");
            Set(pad.leftStick,Vector2.zero);InputSystem.Update();Tap(pad,pad.selectButton);PadCursor(seat,RallyTestTarget(seat,own));Call(app,"UpdateFrame");
            // Release the menu stick before targeting so the tactical flag stays
            // on the verified free test point during A confirmation.
            Set(pad.leftStick,Vector2.zero);InputSystem.Update();Tap(pad,pad.buttonSouth);
            Assert.False(Get<bool>(seat,"battleRally"),"A confirmation must return to the producer menu.");
            long rallySequence=Get<long>(seat,"sequence");
            yield return Wait(()=>Runtime.OfflineFrame.Receipts.Any(r=>r.Receipt.Sequence==rallySequence&&r.Receipt.OwnerId==view.OwnerId&&r.Receipt.Status==PlayableCommandStatus.Applied),"rally admission");Call(app,"UpdateFrame");
            var applied=Get<PlayableSnapshot>(seat,"view").Buildings.Single(b=>b.Id==own.Id);Assert.True(applied.PrivateState.HasRally);var flag=applied.Rally;
            var oldIds=Runtime.Latest.Entities.Select(e=>e.Id).ToHashSet();AimAtAction(a=>a.Command?.Kind==PlayableCommandKind.QueueTank);Tap(pad,pad.buttonSouth);Set(pad.leftStick,Vector2.zero);InputSystem.Update();
            float deadline=Time.realtimeSinceStartup+(float)Get<PlayableProfile>(seat,"profile").TankProductionSeconds+20;
            PlayableEntitySnapshot tank=null;
            while(Time.realtimeSinceStartup<deadline&&tank==null){Call(app,"OnApplicationFocus",true);Call(app,"UpdateFrame");tank=Get<PlayableSnapshot>(seat,"view").Entities.FirstOrDefault(e=>e.Owner==view.Owner&&e.Kind==PlayableEntityKind.Tank&&!oldIds.Contains(e.Id));yield return null;}
            Assert.NotNull(tank,"A real queued tank must leave the producer.");var first=tank.Position;int id=tank.Id;bool moved=false,arrived=false;deadline=Time.realtimeSinceStartup+20;
            while(Time.realtimeSinceStartup<deadline&&!arrived){Call(app,"OnApplicationFocus",true);Call(app,"UpdateFrame");tank=Get<PlayableSnapshot>(seat,"view").Entities.Single(e=>e.Id==id);double dx=tank.Position.X-first.X,dz=tank.Position.Z-first.Z;moved|=dx*dx+dz*dz>.25;dx=tank.Position.X-flag.X;dz=tank.Position.Z-flag.Z;arrived=moved&&dx*dx+dz*dz<2.25;yield return null;}
            TestContext.WriteLine("rally ordinary witness: tank="+id+" first="+first.X+","+first.Z+" final="+tank.Position.X+","+tank.Position.Z+" flag="+flag.X+","+flag.Z+" moved="+moved+" arrived="+arrived);
            Assert.True(moved,"Threaded host must move the produced tank.");Assert.True(arrived,"Produced tank must reach within 1.5m of the accepted flag within 20s.");yield return Capture("pad-rally-produced-tank-arrived");
            Runtime.RequestStop();yield return Wait(()=>Runtime.IsStopped,"stop");
        }
        private static void AssertFlagColor(Transform flag,Color expected)
        {
            int checkedSlots=0;
            foreach(var renderer in flag.GetComponentsInChildren<Renderer>(true))for(int slot=0;slot<renderer.sharedMaterials.Length;slot++)
            {
                if(!renderer.sharedMaterials[slot].name.EndsWith("team-primary"))continue;
                var block=new MaterialPropertyBlock();renderer.GetPropertyBlock(block,slot);Assert.IsTrue(block.GetColor("_BaseColor")==expected,"Material owner color must match the lobby color (Unity Color float comparison)");checkedSlots++;
            }
            Assert.Greater(checkedSlots,0);
        }
    }
}
