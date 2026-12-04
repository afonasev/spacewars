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
        IEnumerator ReviewThermalRift(VisualElement lobby)
        {
            var choice=lobby.Q<DropdownField>("lobby-map-choice");
            Require(choice.choices.Contains(ThermalRiftMap.DisplayName),"Thermal Rift in lobby");
            choice.value=ThermalRiftMap.DisplayName;
            var setup=Get<NativeLobbyConfiguration>("lobbySetup");
            setup.HasExplicitSeed=true;
            setup.ExplicitSeed=7;
            bool duel=Environment.GetCommandLineArgs().Contains("-thermalDuel");
            if(duel)
            {
                setup.Participants.RemoveRange(1,2);
                Call("RebuildRoster");
                Call("RefreshLobbyValidation");
            }
            Set("battleHudUnattended",true);
            yield return Wait(()=>!Get<GameObject>("startupLoadingHost") && choice.worldBound.width>0,30,"lobby preview visible");
            yield return null;
            yield return new WaitForEndOfFrame();
            var lobbyFrame=ScreenCapture.CaptureScreenshotAsTexture();
            try { System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,"lobby-sites.png"),lobbyFrame.EncodeToPNG()); }
            finally { Destroy(lobbyFrame); }
            Call("LaunchLobbyMatch");
            yield return Wait(()=>!Get<bool>("preparing")&&!Get<bool>("inLobby"),120,"match launched from lobby");
            runtime=Get<PlayableRuntime>("runtime");
            yield return Wait(()=>runtime.Latest.Tick>=5,20,"live simulation");
            var profile=Get<PlayableProfile>("profile");
            Require(profile.AuthoredMap is ThermalRiftMap,"selected terrain");
            var map=(ThermalRiftMap)profile.AuthoredMap;
            var home=View.Buildings.Single(b=>b.Owner==View.Owner&&b.Kind==PlayableBuildingKind.Headquarters);
            Require(View.Participants.Count==(duel?2:4),"participant count");
            var publicSites=View.PublicSites.Where(s=>s.Kind!=PlayableBuildingKind.Headquarters).ToArray();
            var authoredSites=map.Sites(profile).Where(s=>s.Kind!=PlayableBuildingKind.Headquarters).ToArray();
            Require(publicSites.Length==authoredSites.Length && authoredSites.All(authored=>
                publicSites.Any(s=>s.Id==authored.Id && s.Kind==authored.Kind && Distance(s.Position,authored.Position)<.001)),
                "all nine objectives in match");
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
