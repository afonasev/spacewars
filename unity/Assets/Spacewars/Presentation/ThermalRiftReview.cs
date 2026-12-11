#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class CrossingStartYardEvidence
    {
        IEnumerator ReviewWestVent(ThermalRiftMap map)
        {
            var camera=Get<Camera>("cameraView");
            var world=Get<PlayableWorld>("world");
            var p=Get<PlayableProfile>("profile");
            log.WriteLine($"WEST profile={Get<NativeBalanceStore>("balanceStore").ActiveIdentity} zoom={camera.orthographicSize} nativeZoom={p.CameraOrthoSize} prepared={world.PreparationCacheHit}");
            var home=View.Buildings.Single(b=>b.Owner==View.Owner && b.Kind==PlayableBuildingKind.Headquarters);
            var site=View.Sites.Single(s=>s.Site.Id==home.SiteId).Site;
            void Order(PlayableCommandKind kind,int[] ids,NavPoint goal=default)
            {
                var c=new PlayableCommand(runtime.Generation,runtime.HumanSequenceWatermark+1,"player-1",kind,ids,goal,
                    siteId:home.SiteId,slotId:site.Slots[0].Id,parentId:home.Id,buildingKind:PlayableBuildingKind.Factory).AsHuman();
                Require(runtime.TrySubmit(c).Accepted,"submitted "+kind);
            }
            Order(PlayableCommandKind.BuildAt,Array.Empty<int>());
            yield return Wait(()=>View.Buildings.Any(b=>b.Owner==View.Owner && b.Kind==PlayableBuildingKind.Factory &&
                b.Phase==ConstructionPhase.Ready),90,"factory ready");
            int factory=View.Buildings.Single(b=>b.Owner==View.Owner && b.Kind==PlayableBuildingKind.Factory).Id;
            int[] Scouts()=>View.Entities.Where(e=>e.Owner==View.Owner && e.Kind==PlayableEntityKind.Explorer).Select(e=>e.Id).ToArray();
            for(int count=2;count<=3;count++)
            {
                yield return Wait(()=>View.Credits>=PlayableUnitRules.Cost(p,PlayableEntityKind.Explorer),90,"scout funds");
                Order(PlayableCommandKind.QueueExplorer,new[]{factory});
                yield return Wait(()=>Scouts().Length>=count,90,"scout produced");
            }
            var squad=Scouts();
            bool slate=Environment.GetCommandLineArgs().Contains("-westSlateReview");
            var staging=new NavPoint(slate?-15:-37,17);
            var outpostAnchor=Vector3.zero;
            if(slate)
            {
                var fort=map.Sites(p).Single(s=>s.Kind==PlayableBuildingKind.Outpost && s.Position.X<0 && s.Position.Z>0);
                outpostAnchor=new Vector3((float)fort.Position.X,(float)map.SurfaceHeight(fort.Position),(float)fort.Position.Z);
                Order(PlayableCommandKind.Move,squad,fort.Position);
                yield return Wait(()=>View.Sites.Any(s=>s.Site.Id==fort.Id && s.Claimant==View.Owner &&
                    s.Progress>=1 && !s.Contested),90,"west outpost claimed");
                yield return Wait(()=>View.Credits>=TerritoryRules.Cost(p,PlayableBuildingKind.Outpost),90,"outpost funds");
                var build=new PlayableCommand(runtime.Generation,runtime.HumanSequenceWatermark+1,"player-1",
                    PlayableCommandKind.BuildAt,Array.Empty<int>(),default,siteId:fort.Id,buildingKind:PlayableBuildingKind.Outpost).AsHuman();
                Require(runtime.TrySubmit(build).Accepted,"submitted west outpost");
                yield return Wait(()=>View.Buildings.Any(b=>b.SiteId==fort.Id && b.Owner==View.Owner &&
                    b.Kind==PlayableBuildingKind.Outpost && b.Phase==ConstructionPhase.Ready),90,"west outpost ready");
            }
            Order(PlayableCommandKind.Move,squad,staging);
            yield return Wait(()=>View.Entities.Count(e=>squad.Contains(e.Id) && Distance(e.Position,staging)<6)==squad.Length,150,"squad at west exit");
            var focus=new Vector3(-26,(float)map.SurfaceHeight(new NavPoint(-26,17)),15);
            void PanTo(Vector3 point,float anchorX=.5f)
            {
                var ray=camera.ViewportPointToRay(new Vector3(anchorX,.5f));
                Require(new Plane(Vector3.up,point).Raycast(ray,out float distance),"camera intersects map");
                camera.transform.position+=point-ray.GetPoint(distance);
            }
            if(slate)
            {
                camera.orthographicSize=Mathf.Clamp(22.7f,(float)p.CameraMinZoom,(float)p.CameraMaxZoom);
                PanTo(outpostAnchor,.405f);
                log.WriteLine($"SLATE zoom={camera.orthographicSize} position={camera.transform.position}");
            }
            else PanTo(focus);
            yield return new WaitForEndOfFrame();
            Order(PlayableCommandKind.Move,squad,new NavPoint(slate?-38:-10,17));
            var start=Time.realtimeSinceStartupAsDouble;
            int frame=0; double closest=double.PositiveInfinity;
            bool crossed=false;
            while(Time.realtimeSinceStartupAsDouble-start<50)
            {
                yield return new WaitForEndOfFrame();
                var units=View.Entities.Where(e=>squad.Contains(e.Id)).ToArray();
                Require(units.Length==squad.Length,"squad still alive");
                string name=$"move-{frame:D4}";
                var shot=ScreenCapture.CaptureScreenshotAsTexture();
                try
                {
                    var bytes=shot.EncodeToJPG(90);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+".jpg"),bytes);
                    double score=Math.Abs(units.Average(e=>e.Position.X)+(slate?22:24.25));
                    if(score<closest)
                    {
                        closest=score;
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,slate?"west-slate.png":"beside-vent.png"),shot.EncodeToPNG());
                    }
                }
                finally{Destroy(shot);}
                log.WriteLine($"MOVE {name} {Time.realtimeSinceStartupAsDouble-start:F3} tick={View.Tick} x="+
                    string.Join(",",units.Select(e=>e.Position.X.ToString("F1"))));
                frame++;
                if(units.All(e=>slate?e.Position.X<-32:e.Position.X>-18)){crossed=true;break;}
                yield return new WaitForSecondsRealtime(.095f);
            }
            Require(crossed && closest<3,"three scouts traversed the vent section");
            log.WriteLine($"PASS west exit with {squad.Length} moving scouts, {frame} frames");
            if(!Environment.GetCommandLineArgs().Contains("-graphiteReview"))yield break;
            IEnumerator ScoutTo(double x,double z)
            {
                var goal=new NavPoint(x,z);
                Order(PlayableCommandKind.Move,squad,goal);
                yield return Wait(()=>View.Entities.Any(e=>squad.Contains(e.Id) && Distance(e.Position,goal)<5),110,"scouted "+goal);
            }
            IEnumerator CaptureSite(string name,float x,float z)
            {
                PanTo(new Vector3(x,1.3f,z));
                for(int i=0;i<6;i++)yield return null;
                yield return new WaitForEndOfFrame();
                var shot=ScreenCapture.CaptureScreenshotAsTexture();
                try{System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+".png"),shot.EncodeToPNG());}
                finally{Destroy(shot);}
                log.WriteLine($"FRAME {name} tick={View.Tick} zoom={camera.orthographicSize} nativeZoom={p.CameraOrthoSize}");
            }
            IEnumerator Spot(int unitIndex,double x,double z)
            {
                var goal=new NavPoint(x,z);
                int id=squad[unitIndex];
                Order(PlayableCommandKind.Move,new[]{id},goal);
                yield return Wait(()=>View.Entities.Any(e=>e.Id==id && Distance(e.Position,goal)<2.7),75,"spotter at "+x+","+z);
            }
            yield return ScoutTo(-40,12);
            yield return ScoutTo(-42,-39);
            yield return ScoutTo(-32,-76);
            yield return Spot(0,-42,-92);
            yield return Spot(1,-52,-81);
            yield return CaptureSite("west-turbine",-43,-81);
            yield return ScoutTo(-8,-72);
            yield return Spot(0,-3,-67);
            yield return Spot(1,-16,-68);
            yield return CaptureSite("heat-exchanger",-7,-61);
            yield return ScoutTo(32,-76);
            yield return Spot(0,42,-92);
            yield return Spot(1,52,-81);
            yield return CaptureSite("east-turbine",42,-81);
        }

        IEnumerator ReviewThermalRift(VisualElement lobby)
        {
            var choice=lobby.Q<DropdownField>("lobby-map-choice");
            Require(choice.choices.Contains(ThermalRiftMap.DisplayName),"Thermal Rift in lobby");
            choice.value=ThermalRiftMap.DisplayName;
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");
            setup.HasExplicitSeed=true;
            setup.ExplicitSeed=7;
            bool duel=Environment.GetCommandLineArgs().Contains("-thermalDuel");
            var args=Environment.GetCommandLineArgs();
            int yardArg=Array.IndexOf(args,"-thermalYardRoster");
            bool yardReview=yardArg>=0;
            if(yardReview)
            {
                string roster=args[yardArg+1];
                switch(roster)
                {
                    case "1x1": setup.Participants.RemoveRange(1,2);break;
                    case "1x2": setup.Participants.RemoveAt(1);break;
                    case "2x1": setup.Participants.RemoveAt(3);break;
                    case "2x2": break;
                    default: throw new ArgumentException("Unknown yard roster "+roster);
                }
            }
            if(duel || yardReview)
            {
                if(duel && !yardReview)setup.Participants.RemoveRange(1,2);
                Call("RebuildRoster");
                Call("RefreshLobbyPreview");
                Call("RefreshLobbyValidation");
            }
            Set("battleHudUnattended",true);
            yield return Wait(()=>!Get<GameObject>("startupLoadingHost") && choice.worldBound.width>0,30,"lobby preview visible");
            yield return null;
            yield return new WaitForEndOfFrame();
            var lobbyFrame=ScreenCapture.CaptureScreenshotAsTexture();
            try { System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,"lobby-sites.png"),lobbyFrame.EncodeToPNG()); }
            finally { Destroy(lobbyFrame); }
            double launchTime=Time.realtimeSinceStartupAsDouble;
            Call("LaunchLobbyMatch");
            yield return Wait(()=>!Get<bool>("preparing")&&!Get<bool>("inLobby"),120,"match launched from lobby");
            double readySeconds=Time.realtimeSinceStartupAsDouble-launchTime;
            runtime=Get<PlayableRuntime>("runtime");
            yield return Wait(()=>runtime.Latest.Tick>=5,20,"live simulation");
            var profile=Get<PlayableProfile>("profile");
            Require(profile.AuthoredMap is ThermalRiftMap,"selected terrain");
            var map=(ThermalRiftMap)profile.AuthoredMap;
            var home=View.Buildings.Single(b=>b.Owner==View.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            Require(View.Participants.Count==setup.Participants.Count,"participant count");
            if(args.Contains("-westVentReview"))
            {
                yield return ReviewWestVent(map);
                yield break;
            }
            if(yardReview)
            {
                var world=Get<PlayableWorld>("world");
                var starts=View.Participants.Select(p=>runtime.ParticipantView(p.Id)).Select(v=>
                    v.Buildings.Single(b=>b.Owner==v.Owner && b.Kind==PlayableBuildingKind.Headquarters).Position).ToArray();
                var preview=(ThermalRiftMap)Get<PlayableProfile>("lobbyPreviewProfile").AuthoredMap;
                Require(preview.RearYards==map.RearYards,"lobby and battlefield agree");
                Require(world.PreparationCacheHit && Get<PlayableTacticalMapTerrain>("tacticalTerrain").PreparationCacheHit,
                    "packaged battlefield and tactical map");
                foreach(int bank in new[]{-1,1})
                {
                    bool rear=starts.Any(p=>Math.Sign(p.X)==bank && p.Z==83);
                    var surface=rear ? GroundTrailSurfaceKind.Hard : GroundTrailSurfaceKind.Snow;
                    Require(map.HasRearYard(bank)==rear && world.TrailSurface(new NavPoint(bank*65,83))==surface
                        && world.TrailSurface(new NavPoint(bank*80,73))==surface,"rear yard and road "+bank);
                    Require(world.TrailSurface(new NavPoint(bank*65,62))==GroundTrailSurfaceKind.Hard
                        && world.TrailSurface(new NavPoint(bank*80,57))==GroundTrailSurfaceKind.Hard
                        && world.TrailSurface(new NavPoint(bank*45,85))==GroundTrailSurfaceKind.Hard,"front road and mine "+bank);
                }
                log.WriteLine($"YARDS {map.RearYards} profile={Get<NativeBalanceStore>("balanceStore").ActiveIdentity} menuToReady={readySeconds:F3}s");
                reveal=true;
                yield return Shot("plateaus",new Vector3(0,5,62),81);
                if(map.RearYards==ThermalRearYards.None)
                {
                    reveal=false;
                    Call("ReturnToLobby");
                    yield return Wait(()=>Get<bool>("inLobby"),30,"return to duel lobby");
                    launchTime=Time.realtimeSinceStartupAsDouble;
                    Call("LaunchLobbyMatch");
                    yield return Wait(()=>!Get<bool>("preparing")&&!Get<bool>("inLobby"),120,"repeat duel ready");
                    Require(Get<PlayableWorld>("world").PreparationCacheHit && Get<PlayableTacticalMapTerrain>("tacticalTerrain").PreparationCacheHit,
                        "repeat duel loads prepared terrain");
                    log.WriteLine($"REPEAT menuToReady={Time.realtimeSinceStartupAsDouble-launchTime:F3}s");
                }
                yield break;
            }
            var publicSites=View.PublicSites.Where(s=>s.Kind!=PlayableBuildingKind.Headquarters).ToArray();
            var authoredSites=map.Sites(profile).Where(s=>s.Kind!=PlayableBuildingKind.Headquarters).ToArray();
            Require(publicSites.Length==authoredSites.Length && authoredSites.All(authored=>
                publicSites.Any(s=>s.Id==authored.Id && s.Kind==authored.Kind && Distance(s.Position,authored.Position)<.001)),
                "all authored objectives in match");
            foreach(var site in publicSites)
                log.WriteLine($"SITE {site.Id} {site.Kind} {site.Position.X} {site.Position.Z}");
            foreach(var team in View.Participants.GroupBy(p=>p.Team))
            {
                var banks=team.Select(p=>runtime.ParticipantView(p.Id)).Select(v=>
                    Math.Sign(v.Buildings.Single(b=>b.Owner==v.Owner&&b.Kind==PlayableBuildingKind.Headquarters).Position.X));
                Require(banks.Distinct().Count()==1,"allies start on one bank");
            }
            log.WriteLine("Map="+map.Id+" profile="+Get<NativeBalanceStore>("balanceStore").ActiveIdentity+
                " seed=7 seats="+View.Participants.Count+" cache="+Get<PlayableWorld>("world").PreparationCacheHit);
            if(!duel)
            {
                reveal=true;
                yield return Shot("overview",new Vector3(0,2,0),96);
                yield return Shot("station",new Vector3(-35,1,-79),23);
            }
            var scout=View.Entities.First(e=>e.Owner==View.Owner&&e.Kind==PlayableEntityKind.Explorer);
            int side=Math.Sign(home.Position.X);
            var groundTarget=new NavPoint(-side*40,13);
            void Send(PlayableCommandKind kind,int[] ids,NavPoint target=default,int siteId=0,int slotId=0,int parentId=0)
            {
                var command=new PlayableCommand(runtime.Generation,runtime.HumanSequenceWatermark+1,"player-1",kind,ids,target,
                    siteId:siteId,slotId:slotId,parentId:parentId,buildingKind:PlayableBuildingKind.Hangar).AsHuman();
                Require(runtime.TrySubmit(command).Accepted,"command submitted "+kind);
            }
            if(duel)
            {
                var flankMine=publicSites.Single(s=>s.Kind==PlayableBuildingKind.Mine && s.Position.X*side>0 &&
                    s.Position.Z>0 && s.Position.Z<ThermalRiftMap.ValleyEdge);
                Send(PlayableCommandKind.Move,new[]{scout.Id},flankMine.Position);
                yield return Wait(()=>View.Sites.Any(s=>s.Site.Id==flankMine.Id && s.Claimant==View.Owner &&
                    s.Progress>=.99),100,"scout captured its flank mine");
                var crossing=new NavPoint(0,14);
                Send(PlayableCommandKind.Move,new[]{scout.Id},crossing);
                yield return Wait(()=>View.Entities.Any(e=>e.Id==scout.Id && Distance(e.Position,crossing)<1.5 &&
                    map.SupportAt(e.Position)?.Id=="pass"),100,"scout reached the broad relay hollow");
            }
            Send(PlayableCommandKind.Move,new[]{scout.Id},groundTarget);
            yield return Wait(()=>View.Entities.Any(e=>e.Id==scout.Id&&Distance(e.Position,scout.Position)>.3),35,"first ground motion");
            if(!duel)
            {
                var homeSite=View.Sites.Single(s=>s.Site.Id==home.SiteId).Site;
                Send(PlayableCommandKind.BuildAt,Array.Empty<int>(),siteId:home.SiteId,slotId:homeSite.Slots[0].Id,parentId:home.Id);
                yield return Wait(()=>View.Buildings.Any(b=>b.Owner==View.Owner&&b.Kind==PlayableBuildingKind.Hangar&&b.Phase==ConstructionPhase.Ready),90,"hangar built");
                var hangar=View.Buildings.First(b=>b.Owner==View.Owner&&b.Kind==PlayableBuildingKind.Hangar);
                Send(PlayableCommandKind.QueueHawk,new[]{hangar.Id});
                yield return Wait(()=>View.Entities.Any(e=>e.Owner==View.Owner&&e.Kind==PlayableEntityKind.Hawk),90,"hawk produced");
                var aircraft=View.Entities.First(e=>e.Owner==View.Owner&&e.Kind==PlayableEntityKind.Hawk);
                var airTarget=new NavPoint(-side*48,aircraft.Position.Z);
                Send(PlayableCommandKind.Move,new[]{aircraft.Id},airTarget);
                yield return Wait(()=>View.Entities.Any(e=>e.Id==aircraft.Id&&map.SupportAt(e.Position)==null),60,"hawk over unsupported air gap");
                yield return Wait(()=>View.Entities.Any(e=>e.Id==aircraft.Id&&Math.Sign(e.Position.X)==-side&&map.SupportAt(e.Position)!=null),60,"hawk on opposing plateau");
            }
            yield return Wait(()=>View.Entities.Any(e=>e.Id==scout.Id&&Distance(e.Position,groundTarget)<1.5),110,"scout reached opposite side of southern terrace");
            if(duel)
            {
                var northOfHall=new NavPoint(0,-53);
                var southOfHall=new NavPoint(0,-71);
                Send(PlayableCommandKind.Move,new[]{scout.Id},northOfHall);
                yield return Wait(()=>View.Entities.Any(e=>e.Id==scout.Id && Distance(e.Position,northOfHall)<1.5),
                    100,"scout reached the mine side of the heat exchanger");
                Send(PlayableCommandKind.Move,new[]{scout.Id},southOfHall);
                yield return Wait(()=>View.Entities.Any(e=>e.Id==scout.Id && Distance(e.Position,southOfHall)<1.5),
                    100,"scout rounded the heat exchanger to reach the lower relay side");
                reveal=true;
                yield return Shot("south-hall",new Vector3(0,1,-62),29);
                yield return Shot("both-entrances",new Vector3(0,1,-72),39);
                yield return Shot("base-ramp",new Vector3(side*64,5,46),24);
                yield return Shot("whole-descent",new Vector3(side*64,4,42),39);
                yield return Shot("relay-hollow",new Vector3(0,0,17),30);
                yield return Shot("ridge-overview",new Vector3(0,1,0),113);
                yield return Shot("south-ridge",new Vector3(0,2,-89),39);
                yield return Shot("east-ridge",new Vector3(86,3,7),38);
            }
            Require(string.IsNullOrEmpty(runtime.Latest.Failure),"runtime steady");
        }
    }
}
#endif
