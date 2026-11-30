using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    public readonly struct DominationFarewell
    {
        public bool Duel { get; }
        public bool WinnerOwnsAllRelays { get; }
        public bool PreviouslyLed { get; }
        public bool RetakingWinnerRelay { get; }
        public bool HasHeadquartersAndArmy { get; }

        internal DominationFarewell(bool duel,bool winnerOwnsAllRelays,bool previouslyLed,
            bool retakingWinnerRelay,bool hasHeadquartersAndArmy)
        {
            Duel=duel;
            WinnerOwnsAllRelays=winnerOwnsAllRelays;
            PreviouslyLed=previouslyLed;
            RetakingWinnerRelay=retakingWinnerRelay;
            HasHeadquartersAndArmy=hasHeadquartersAndArmy;
        }
    }

    public readonly struct AiDefeat
    {
        public long Tick { get; }
        public int Slot { get; }
        public int LivingPopulation { get; }
        public int Opponents { get; }
        public bool LostHeadquarters { get; }

        public DominationFarewell? Domination { get; }

        internal AiDefeat(long tick,int slot,int livingPopulation,int opponents,bool lostHeadquarters,
            DominationFarewell? domination=null)
        {
            Tick=tick;
            Slot=slot;
            LivingPopulation=livingPopulation;
            Opponents=opponents;
            LostHeadquarters=lostHeadquarters;
            Domination=domination;
        }
    }

    internal sealed partial class PlayableDomain
    {
        private readonly OfflineMatchConfiguration offline;
        private readonly Dictionary<PlayableOwner,double> ownerCredits=new Dictionary<PlayableOwner,double>();
        private readonly Dictionary<PlayableOwner,long> offlineSequences=new Dictionary<PlayableOwner,long>();
        private readonly HashSet<PlayableOwner> eliminated=new HashSet<PlayableOwner>();
        private IReadOnlyList<AiDefeat> aiDefeats=Array.Empty<AiDefeat>();
        private readonly Dictionary<PlayableOwner,PlayableBuildingKind> lastRemovedCenter=
            new Dictionary<PlayableOwner,PlayableBuildingKind>();
        internal IReadOnlyList<AiDefeat> AiDefeats=>Volatile.Read(ref aiDefeats);
        internal int? WinnerTeam{get;private set;}
        private IEnumerable<PlayableOwner> Owners=>offline==null?new[]{PlayableOwner.Player,PlayableOwner.Enemy}:Enumerable.Range(0,offline.Roster.Count).Select(i=>(PlayableOwner)i);
        private void ResynchronizeTankMobility(PlayableOwner owner)
        {
            foreach(var unit in units.Values.Where(unit=>unit.Owner==owner&&unit.Kind==PlayableEntityKind.Tank))
                navigation.Crowd.SetSpeed(unit.Id,PlayableUnitRules.Speed(profile,unit.Kind,UnitChassis(unit)));
        }
        internal IEnumerable<string> OwnerIds=>Owners.Select(OwnerName);
        private bool HasOwner(PlayableOwner owner)=>Owners.Contains(owner);
        private bool TryOwner(string id,out PlayableOwner owner){owner=PlayableOwner.Player;if(offline==null){if(id==PlayerId)return true;owner=PlayableOwner.Enemy;return id=="enemy-1";}for(int i=0;i<offline.Roster.Count;i++)if(offline.Roster[i].Id==id){owner=(PlayableOwner)i;return true;}return false;}
        internal bool Authorizes(string id)=>TryOwner(id,out var owner)&&!eliminated.Contains(owner);
        internal PlayableOwner OwnerFor(string id){if(!TryOwner(id,out var owner))throw new ArgumentException("Not a gameplay owner.");return owner;}
        private string OwnerName(PlayableOwner owner)=>offline==null?(owner==PlayableOwner.Player?PlayerId:"enemy-1"):offline.Roster[(int)owner].Id;
        private int TeamOf(PlayableOwner owner)=>offline==null?(int)owner:offline.Roster[(int)owner].Team;
        private bool Hostile(PlayableOwner a,PlayableOwner b)=>TeamOf(a)!=TeamOf(b);
        private int HomeSite(PlayableOwner owner)=>offline==null?(owner==PlayableOwner.Player?1:2):offline.Starts[offline.Assignments[(int)owner]].SiteId;
        private PlayablePublicScoutObjective[] StartObjectives(PlayableOwner owner)
        {
            if(offline==null)return TerritoryRules.PublicScoutObjectives(profile,owner);
            var home=offline.Starts[offline.Assignments[(int)owner]];
            var alliedSites=Owners.Where(other=>!Hostile(owner,other)).Select(HomeSite).ToHashSet();
            IEnumerable<OfflineStart> candidates=offline.Starts.Where(start=>!alliedSites.Contains(start.SiteId));
            if(offline.Profile.AuthoredMap is ThreeCrossingsMap&&offline.SourceIdentity=="native-crossings-lobby-v1")
            {
                // The bank and duel diagonal follow from our own start and the public roster.
                // The opponent's chosen seat is never read here.
                bool duel=offline.Roster.Count==2;
                candidates=candidates.Where(start=>OfflineStartAssignment.CrossingsAllowsPair(
                    home.Position,start.Position,sameTeam:false,duel:duel));
            }
            return candidates.Select(start=>new PlayablePublicScoutObjective(start.SiteId,
                TerritoryRules.PublicStartScoutApproach(profile,start,home.Position),
                PlayablePublicScoutObjectiveRole.PossibleEnemyStart,true)).ToArray();
        }
        // Public geometry carries no live occupancy. Expansion requires a separate visible site record.
        // Derived public geography only. Sites/starts are fixed for a domain; live
        // claimant/vision/research never enter this cache. A replacement profile
        // invalidates it, and a restored domain reconstructs it cold.
        private PlayableProfile publicGeographyProfile;
        private readonly Dictionary<PlayableOwner,PlayablePublicScoutObjective[]> publicObjectivesByOwner=new Dictionary<PlayableOwner,PlayablePublicScoutObjective[]>();
        private void RefreshPublicGeographyProfile()
        {
            if(ReferenceEquals(publicGeographyProfile,profile))return;
            publicObjectivesByOwner.Clear();publicIntelEnvelopes=null;publicGeographyProfile=profile;
        }
        private PlayablePublicScoutObjective[] PublicObjectives(PlayableOwner owner)
        {
            if(offline?.CampaignOpening==true)return Array.Empty<PlayablePublicScoutObjective>();
            RefreshPublicGeographyProfile();
            if(!publicObjectivesByOwner.TryGetValue(owner,out var value)){
                value=BuildPublicObjectives(owner);publicObjectivesByOwner.Add(owner,value);
            }
            // Private consumers only read this array; public snapshots clone it.
            return value;
        }
        private PlayablePublicScoutObjective[] BuildPublicObjectives(PlayableOwner owner)
        {
            var home=sites[HomeSite(owner)].Site.Position;
            double explorerRadius=PlayableUnitRules.Radius(profile,PlayableEntityKind.Explorer);
            return StartObjectives(owner).Concat(sites.Values.Select(state=>state.Site)
                .Where(site=>site.Kind is PlayableBuildingKind.Mine or PlayableBuildingKind.Outpost or PlayableBuildingKind.RelayTower)
                .OrderBy(site=>site.Id).Select(site=>
                {
                    // Place the public approach on the home-facing edge. The same point is
                    // used whether the ground hides a finished center or a vacant site.
                    double bearing=Math.Atan2(home.Z-site.Position.Z,home.X-site.Position.X);
                    double offset=TerritoryRules.CaptureRadius(profile,site.Kind)-explorerRadius;
                    var target=new NavPoint(site.Position.X+Math.Cos(bearing)*offset,site.Position.Z+Math.Sin(bearing)*offset);
                    var role=site.Kind==PlayableBuildingKind.RelayTower?PlayablePublicScoutObjectiveRole.Relay:
                        site.Kind==PlayableBuildingKind.Outpost?PlayablePublicScoutObjectiveRole.ExpansionOutpost:PlayablePublicScoutObjectiveRole.ExpansionIncome;
                    return new PlayablePublicScoutObjective(site.Id,target,role,true);
                })).ToArray();
        }
        private NavObstacle[] StaticObstacles()=>RelayObstacles().Concat(OrdinaryStaticObstacles()).ToArray();
        private NavObstacle[] OrdinaryStaticObstacles()=>offline==null?PlayableMap.StaticObstacles(profile):offline.CampaignOpening&&!campaignGate?offline.Obstacles.Concat(new[]{CampaignReconOpening.Gate}).ToArray():offline.Obstacles.ToArray();
        private IReadOnlyList<NavObstacle> SolidObstacles()=>profile.AuthoredMap?.Solids??offline?.Obstacles??PlayableMap.StaticObstacles(profile);
        internal PlayableDomain(PlayableProfile profile,long generation,OfflineMatchConfiguration configuration):this(profile,generation,false,false,null,configuration){}
        internal IReadOnlyList<string> EliminatedOwners=>eliminated.OrderBy(x=>(int)x).Select(x=>offline==null?(x==PlayableOwner.Player?PlayerId:"enemy-1"):offline.Roster[(int)x].Id).ToArray();
        private void MaterializeOffline()
        {
            foreach(var owner in Owners.Where(_=>!offline.CampaignOpening)){var start=offline.Starts[offline.Assignments[(int)owner]];AddBuilding(owner,PlayableBuildingKind.Headquarters,start.Position,true);var b=buildings[sites[start.SiteId].CenterId];b.Heading=TerritoryRules.BuildingHeading;}
            foreach(var entity in offline.ScenarioBuildings.OrderBy(b=>b.SlotId==0?0:1)){
                int index=Enumerable.Range(0,offline.Roster.Count).Where(i=>offline.Roster[i].LogicalPlayer==entity.LogicalPlayer).DefaultIfEmpty(-1).First();if(index<0)continue;
                var owner=(PlayableOwner)index;var state=sites[entity.SiteId];int id=nextId++;int parent=entity.SlotId==0?0:state.CenterId;if(entity.SlotId!=0&&(parent==0||buildings[parent].Owner!=owner))throw new ArgumentException("Scenario parent binding mismatch.");
                var b=new Building{TermsRevision=profile.Revision,Id=id,Owner=owner,Kind=entity.Kind,SiteId=entity.SiteId,SlotId=entity.SlotId,ParentId=parent,Position=entity.Position,Heading=TerritoryRules.BuildingHeading,PaidCost=TerritoryRules.Cost(profile,entity.Kind),Health=BuildingMaximumHealth(owner,entity.Kind),Build=TerritoryRules.Duration(profile,entity.Kind),Ready=true,Phase=ConstructionPhase.Ready};buildings.Add(id,b);RecordBuildingCount(owner,entity.Kind);if(entity.SlotId==0){state.CenterId=id;state.Locked=owner;state.Claimant=owner;state.Progress=1;}
            }
            RebuildGeometry();
            foreach(var owner in Owners.Where(_=>!offline.CampaignOpening&&offline.ProvingGround==null)){var start=offline.Starts[offline.Assignments[(int)owner]];int id=SpawnUnit(start.ExplorerAnchor,owner,PlayableEntityKind.Explorer);TryActor(id,out var n);n.Heading=start.Heading+Math.PI;units[id].Turret=n.Heading;}
            InitializeProvingGroundResearch();
            for(int scenarioIndex=0;scenarioIndex<offline.ScenarioUnits.Count;scenarioIndex++){if(CampaignDeferred(scenarioIndex))continue;var e=offline.ScenarioUnits[scenarioIndex];int index=Enumerable.Range(0,offline.Roster.Count).Where(i=>offline.Roster[i].LogicalPlayer==e.LogicalPlayer).DefaultIfEmpty(-1).First();if(index<0)continue;int id=SpawnUnit(e.Position,(PlayableOwner)index,e.Kind);TryActor(id,out var n);n.Heading=e.Heading;units[id].Turret=e.Heading;units[id].ScenarioIndex=scenarioIndex;units[id].AuthoredUpgrade=offline.ProvingGround==null?(bool?)e.Upgraded:null;if(e.Kind==PlayableEntityKind.Tank)navigation.Crowd.SetSpeed(id,PlayableUnitRules.Speed(profile,e.Kind,UnitUpgraded(units[id])));}
            RefreshVision();
        }
        private void CheckOfflineOutcome()
        {
            if(offline.ProvingGround!=null)return;
            if(offline.CampaignOpening){AdvanceCampaignOpening();return;}
            foreach(var owner in Owners.Where(x=>!eliminated.Contains(x)).ToArray())
                if(!buildings.Values.Any(b=>b.Owner==owner&&TerritoryRules.Center(b.Kind)&&b.Phase!=ConstructionPhase.Pending))
                    EliminateOwner(owner,false);
            UpdateSurvivingTeams();
        }

        internal bool Surrender(string ownerId)=>RemoveHumanOwners(new[]{ownerId},false);
        internal bool RemoveLanDevice(string[] owners)=>RemoveHumanOwners(owners,true);
        private bool RemoveHumanOwners(string[] ownerIds,bool disconnected)
        {
            if(Outcome!=PlayableMatchOutcome.Playing||offline==null||offline.CampaignOpening||offline.ProvingGround!=null)
                return true;
            var owners=new HashSet<PlayableOwner>();
            foreach(var id in ownerIds)
                if(TryOwner(id,out var owner)&&!eliminated.Contains(owner)&&offline.Roster[(int)owner].Control==OfflineControl.Human)
                    owners.Add(owner);
            if(owners.Count==0)return true;

            var ownedBuildings=buildings.Values.Where(building=>owners.Contains(building.Owner)).ToArray();
            if(ownedBuildings.Any(building=>building.Phase!=ConstructionPhase.Pending)&&
                !TryRebuildGeometry(removals:ownedBuildings))return false;
            foreach(var building in ownedBuildings)RemoveBuilding(building,false);
            foreach(var owner in owners.OrderBy(owner=>owner))EliminateOwner(owner,true,disconnected);
            UpdateSurvivingTeams();
            if(Outcome!=PlayableMatchOutcome.Playing)FreezeResult();
            return true;
        }

        private void PublishAiDefeat(AiDefeat defeat)=>
            Volatile.Write(ref aiDefeats,Array.AsReadOnly(aiDefeats.Append(defeat).ToArray()));

        private void EliminateOwner(PlayableOwner owner,bool surrendered,bool disconnected=false)
        {
            eliminated.Add(owner);RecordPlayerExit(owner,surrendered,disconnected);
            if(offline.Roster[(int)owner].Control==OfflineControl.Ai)
            {
                int living=units.Values.Where(u=>u.Owner==owner).Sum(u=>PlayableUnitRules.Population(profile,u.Kind));
                int opponents=offline.Roster.Count(p=>p.Team!=TeamOf(owner));
                bool lostHeadquarters=lastRemovedCenter.TryGetValue(owner,out var center)&&center==PlayableBuildingKind.Headquarters;
                var defeat=new AiDefeat(Tick,(int)owner,living,opponents,lostHeadquarters);
                PublishAiDefeat(defeat);
            }
            foreach(var u in units.Values.Where(u=>u.Owner==owner)){tacticalQueues.Remove(u.Id);InvalidateSpatialCompletion(u.Id);InterruptBurst(u);u.Target=0;u.ExplicitTarget=false;u.HasAttackMove=false;u.CurrentOrder=null;navigation.Stop(u.Id,true);}
            foreach(var b in buildings.Values.Where(b=>b.Owner==owner).ToArray()){b.Repair=null;b.Orders.Clear();b.RepeatTank=false;if(b.Phase==ConstructionPhase.Pending)RemoveBuilding(b,false);}
            research.Remove(owner);ResynchronizeTankMobility(owner);foreach(var key in centerDamage.Keys.ToArray())if(centerDamage[key].Owner==owner||!units.ContainsKey(centerDamage[key].AttackerId))centerDamage.Remove(key);
            foreach(var site in sites.Values)if(site.Claimant==owner){site.Claimant=null;site.Progress=0;if(site.Locked==owner)site.Locked=null;}
        }

        private void UpdateSurvivingTeams()
        {
            var teams=Owners.Where(x=>!eliminated.Contains(x)).Select(TeamOf).Distinct().ToArray();
            if(DominationEnabled){NeutralizeEliminatedTeams(teams);UpdateDominationLead();}
            if(teams.Length==1&&offline.Roster.Select(x=>x.Team).Distinct().Count()>1){WinnerTeam=teams[0];Outcome=PlayableMatchOutcome.TeamWon;}
        }
    }
    // Explicit compatibility boundary: historical two-owner diagnostic genesis,
    // defenders and caller-controlled AI activation are confined to this adapter.
    internal static class TwoOwnerDiagnosticAdapter
    {
        internal static PlayableDomain Create(PlayableProfile p,long generation,bool patrol)=>new PlayableDomain(p,generation,patrol);
    }
    public sealed class OfflineParticipantAuthority
    {
        private readonly PlayableDomain domain;public OfflineMatchConfiguration Configuration{get;} public long Tick=>domain.Tick;
        public int? WinnerTeam=>domain.WinnerTeam;public IReadOnlyList<string> EliminatedOwners=>domain.EliminatedOwners;
        public NavigationSession Navigation=>domain.Navigation;
        // Trusted routing only: player perspective geometry is deliberately filtered by fog.
        public PlayableRouteBinding NavigationBinding=>new PlayableRouteBinding(domain.Geometry,domain.RoutingProfile,domain.Navigation.Admission);
        public MatchResult Result=>domain.Result;
        public void FinishManually()=>domain.FinishManually();
        public void RecordHumanAction(string id)=>domain.RecordHumanAction(id);
        public OfflineParticipantAuthority(OfflineMatchConfiguration config,long generation){Configuration=config??throw new ArgumentNullException(nameof(config));domain=new PlayableDomain(config.Profile,generation,config);domain.BindMatchSeed(config.Seed);}
        private OfflineParticipantAuthority(OfflineMatchConfiguration config,PlayableDomain restored){Configuration=config;domain=restored;}
        public PlayableCommandReceipt Apply(PlayableCommand command){var status=domain.Apply(command,out var message);return new PlayableCommandReceipt(command?.Sequence??0,Tick,status,message,0,command?.PlayerId);}
        public void Step(double seconds){if(seconds<=0||double.IsNaN(seconds)||double.IsInfinity(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));domain.Step(seconds);}
        public PlayableSnapshot View(string id)=>domain.PlayerSnapshot(Tick,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,Configuration.Seed,domain.OwnerFor(id));
        public PlayableSpectatorFrame SpectatorView(string id)
        {if(!Configuration.Spectators.Contains(id))throw new ArgumentException("Not a registered spectator.");return domain.SpectatorSnapshot(Tick,RuntimeStatus.Running,false,new PlayableRuntimeMetrics(0,0,0,0,0),null,Configuration.Seed);}
        public byte[] CaptureBytes()=>domain.CaptureWorldBytes(Configuration.Seed,Configuration.SourceIdentity);
        public static OfflineParticipantAuthority Restore(byte[] bytes,OfflineMatchConfiguration config)=>new OfflineParticipantAuthority(config,PlayableDomain.RestoreConfiguredWorldBytes(bytes,config.Profile,config.Seed,config.SourceIdentity,config));
        internal PlayableDomain Domain=>domain;
    }
}
