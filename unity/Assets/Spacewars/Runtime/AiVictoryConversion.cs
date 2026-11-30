using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    internal sealed class AiVictoryBid
    {
        internal int Team, Target;
        internal PlayableRouteTargetKind Kind;
        internal long Tick;
        internal double Force, AntiAir, Fortifications, Eta;
        internal (int Id, double Force, bool Air)[] Contacts;
        // A dispatch uses only the current owner-local assessment. The team
        // board and save wire carry the numeric bid, not executable recipients.
        internal NavPoint Destination;
        internal int[] Recipients = Array.Empty<int>();
        internal bool RememberedCenter;
        internal bool KnownHeadquarters;
        internal double Resistance => Fortifications + Contacts.Sum(c=>c.Force);

        internal bool CanBeatDominationClock(PlayableAiObservation o, PlayableProfile p, AiProfile ai, AiKnowledgeState knowledge)
        {
            if (Kind != PlayableRouteTargetKind.VisibleEnemy || Force <= Resistance) return false;
            var center = o.Buildings.FirstOrDefault(b => b.Id == Target && b.Phase!=ConstructionPhase.Pending);
            if (!IsLastHostileCenter(o,knowledge,center)) return false;
            double groundDps = o.Entities.Where(u => Recipients.Contains(u.Id))
                .Sum(u => PlayableUnitRules.Weapon(p,u,DamageTarget.Building).Dps * PlayableUnitRules.CombatEndurance(p,u));
            double netDps = Math.Min(groundDps, Force / ai.Value("utility.forceHorizonSeconds")) -
                Resistance / ai.Value("utility.forceHorizonSeconds");
            if (netDps <= 0) return false;
            return Eta + (center.ExactHealth??center.Health) / netDps + ai.Value("armies.stallSeconds") < o.Domination.Value.SecondsToVictory;
        }

        internal static bool IsLastHostileCenter(PlayableAiObservation o, AiKnowledgeState knowledge, PlayableBuildingSnapshot center)
        {
            if (center == null) return false;
            var centers = o.Buildings.Where(b => b.Health > 0 && o.IsHostile(b.Owner) && TerritoryRules.Center(b.Kind)).ToArray();
            if (centers.Length != 1 || centers[0].Id != center.Id ||
                knowledge.Contacts.Any(c => c.Building && c.Id != center.Id && o.IsHostile(c.Owner) &&
                    TerritoryRules.Center((PlayableBuildingKind)c.Kind))) return false;
            // Unscouted starts and outposts can hide another surviving center.
            if (o.PublicScoutObjectives.Where(s => s.SiteId != center.SiteId &&
                s.Role is PlayablePublicScoutObjectiveRole.PossibleEnemyStart or PlayablePublicScoutObjectiveRole.ExpansionOutpost)
                .Any(s => !o.Intel.Areas.Any(a => a.Envelope.AreaId == s.SiteId && a.Full) &&
                    !knowledge.Areas.Any(a => a.AreaId == s.SiteId && a.EmptyAtLastCoverage && !a.RevisitDue))) return false;
            return true;
        }

        internal static double TankForce(PlayableProfile p, AiProfile ai) =>
            PlayableUnitRules.Weapon(p,PlayableEntityKind.Tank,DamageTarget.Ground).Dps*ai.Value("utility.forceHorizonSeconds");

        // 0 is an even or inadmissible fight, 1 is the profile's guaranteed attack.
        private static double Advantage(double force, double resistance, double antiAir,
            double hostileAir, AiProfile profile, double minimum)
        {
            if (force < minimum || antiAir < hostileAir || force <= resistance) return 0;
            double threshold = profile.Value("victoryConversion.advantageRatio");
            if (resistance == 0 || force >= resistance * threshold) return 1;
            return (force / resistance - 1) / (threshold - 1);
        }

        internal double LocalAdvantage(AiProfile profile, double minimum) =>
            Advantage(Force, Resistance, AntiAir, Contacts.Where(c => c.Air).Sum(c => c.Force), profile, minimum);

        internal static double CoalitionAdvantage(IEnumerable<AiVictoryBid> bids, AiProfile profile, double minimum)
        {
            var coalition = bids.ToArray();
            var contacts = coalition.SelectMany(b => b.Contacts).GroupBy(c => c.Id).ToArray();
            return Advantage(coalition.Sum(b => b.Force),
                coalition.Max(b => b.Fortifications) + contacts.Sum(c => c.Max(row => row.Force)),
                coalition.Sum(b => b.AntiAir),
                contacts.Sum(c => c.Where(row => row.Air).Select(row => row.Force).DefaultIfEmpty(0).Max()),
                profile, minimum);
        }

        internal static AiVictoryBid[] Assess(PlayableAiObservation o, PlayableProfile p, AiProfile ai,
            AiKnowledgeState knowledge, PlayableEntitySnapshot[] available, int pursuing, IReadOnlyDictionary<string,long> fortifications,AiRaidPreparation raidPreparation=null)
        {
            if(available.Length==0)return Array.Empty<AiVictoryBid>();
            var actors=available.ToDictionary(u=>u.Id);
            var centers=o.Buildings.Where(b=>o.IsHostile(b.Owner)&&b.Health>0&&b.Phase!=ConstructionPhase.Pending&&TerritoryRules.Center(b.Kind)).ToDictionary(b=>b.Id);
            var areas=o.Intel.Areas.ToDictionary(a=>a.Envelope.AreaId);
            var objectiveSites=o.PublicScoutObjectives.Where(g=>g.Reachable&&
                (g.Role==PlayablePublicScoutObjectiveRole.PossibleEnemyStart||g.Role==PlayablePublicScoutObjectiveRole.ExpansionOutpost))
                .Select(g=>g.SiteId).ToHashSet();
            var rememberedCenters=knowledge.Contacts.Where(c=>c.Building&&o.IsHostile(c.Owner)&&
                TerritoryRules.Center((PlayableBuildingKind)c.Kind)&&(pursuing<0||AiOpponentSelector.Team(o,c.Owner)==pursuing))
                .OrderByDescending(c=>c.LastSeenTick).ThenBy(c=>c.Id).ToArray();
            var rememberedSites=new Dictionary<int,AiKnownContact>();
            foreach(var siteId in objectiveSites)
            {
                if(!areas.TryGetValue(siteId,out var area))continue;
                var known=rememberedCenters.FirstOrDefault(c=>area.Envelope.Contains(c.Position));
                if(known!=null)rememberedSites.Add(siteId,known);
            }
            var contacts=knowledge.Contacts.Where(c=>!c.Building&&!c.Visible&&
                o.Tick-c.LastSeenTick<=AiProfile.SecondsToTicks(ai.Value("scouting.contactHalfLifeSeconds"),30)).ToArray();
            bool twoTeams=o.Participants.Select(x=>x.Team).Distinct().Count()<=2;
            int TeamFor(PlayableRouteProof r)
            {
                if(r.Kind==PlayableRouteTargetKind.VisibleEnemy&&centers.TryGetValue(r.TargetId,out var center))
                    return AiOpponentSelector.Team(o,center.Owner);
                if(r.Kind!=PlayableRouteTargetKind.PublicObjective||!objectiveSites.Contains(r.TargetId))return -1;
                // A visible anchor gets an entity Attack only after its own
                // admission. An occluded, observed center can qualify the public
                // approach. A possible start alone cannot start an episode.
                if(o.Sites.Any(s=>s.Site.Id==r.TargetId&&(s.Owner.HasValue&&!o.IsHostile(s.Owner.Value)||
                    o.Vision?.IsVisible(s.Site.Position)==true)))return -1;
                if(areas.TryGetValue(r.TargetId,out var area)&&(area.Full||
                    centers.Values.Any(b=>area.Envelope.Contains(b.Position))))return -1;
                if(rememberedSites.TryGetValue(r.TargetId,out var known))
                    return AiOpponentSelector.Team(o,known.Owner);
                bool recentlyEmpty=knowledge.Areas.Any(a=>a.AreaId==r.TargetId&&a.EmptyAtLastCoverage&&!a.RevisitDue);
                return twoTeams&&!recentlyEmpty?pursuing:-1;
            }

            var routes=o.RouteProofs.Where(r=>actors.ContainsKey(r.UnitId))
                .Select(r=>(Route:r,Team:TeamFor(r))).Where(x=>x.Team>=0);
            return routes.GroupBy(x=>(x.Team,x.Route.Kind,x.Route.TargetId,Destination:x.Route.Kind==PlayableRouteTargetKind.VisibleEnemy?x.Route.Target:x.Route.Goal)).Select(g=>
            {
                var legs=g.Select(x=>x.Route).GroupBy(r=>r.UnitId).Select(x=>x.First()).ToArray();
                PlayableOwner? opponent=g.Key.Kind==PlayableRouteTargetKind.VisibleEnemy?centers[g.Key.TargetId].Owner:
                    rememberedSites.TryGetValue(g.Key.TargetId,out var prior)?prior.Owner:(PlayableOwner?)null;
                if(raidPreparation?.OmitTankEscort(legs.Select(r=>actors[r.UnitId]),opponent)==true)
                    legs=legs.Where(r=>actors[r.UnitId].Kind!=PlayableEntityKind.Explorer).ToArray();
                var target=legs[0].Target;
                double Arrival(PlayableRouteProof r)
                {
                    var u=actors[r.UnitId];
                    var range=r.Kind==PlayableRouteTargetKind.VisibleEnemy?PlayableUnitRules.Weapon(p,u,DamageTarget.Building).Range:0;
                    double firingLead=Math.Max(0,range-AiOpponentSelector.Distance(r.Goal,r.Target));
                    return Math.Max(0,AiExpansionPlanner.RouteLength(r)-firingLead)/PlayableUnitRules.Speed(p,u);
                }
                // A fast forward unit does not bring home production or units
                // on long detours into its combat window. Count what can fight
                // together on this approach and use the very same legs to issue.
                double window=ai.Value("victoryConversion.sustainSeconds");
                var approaches=legs.Select(r=>(Unit:actors[r.UnitId],Eta:Arrival(r),Force:Math.Max(Power(actors[r.UnitId],p,ai,DamageTarget.Building),Power(actors[r.UnitId],p,ai,DamageTarget.Air)))).ToArray();
                // Squads on different flanks can converge on the same center. Their
                // certified travel times bound the gap between first and last arrival.
                var cohort=approaches.Select(anchor=>approaches.Where(a=>
                        a.Eta>=anchor.Eta&&a.Eta-anchor.Eta<=window).ToArray())
                    .Where(group=>group.Count(a=>AiRosterCatalog.Initial.LineWeight(a.Unit.Kind)>0)>=ai.Value("armies.minimumUnits"))
                    .OrderByDescending(group=>group.Sum(a=>a.Force)).ThenBy(group=>group.Max(a=>a.Eta)).FirstOrDefault();
                if(cohort==null||cohort.All(a=>a.Force<=0))return null;
                var force=cohort.Select(a=>a.Unit).ToArray();
                AiKnownContact remembered=null;
                if(g.Key.Kind==PlayableRouteTargetKind.PublicObjective&&rememberedSites.TryGetValue(g.Key.TargetId,out var knownCenter))
                    remembered=knownCenter;
                double eta = cohort.Max(a => a.Eta);
                var centerPoint = remembered?.Position ?? target;
                var targetClasses=AiDefensePlanner.TargetClasses(force);
                bool CanDefend(NavPoint position, PlayableEntityKind kind, bool upgraded, double range, double unseenSeconds)
                {
                    double reach = range + PlayableUnitRules.Speed(p, kind, upgraded) *
                        (eta + ai.Value("utility.forceHorizonSeconds") + unseenSeconds);
                    return AiOpponentSelector.Distance(position, centerPoint) <= reach;
                }
                var enemy=o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0&&AiOpponentSelector.Team(o,e.Owner)==g.Key.Team)
                    .Select(e=>(e.Id,Force:targetClasses.Where(t=>CanDefend(e.Position,e.Kind,e.Upgraded,
                            PlayableUnitRules.Weapon(p,e,t.Class,armour:t.Armour).Range,0)).Select(t=>Power(e,p,ai,t.Class,t.Armour)).DefaultIfEmpty().Max(),
                        Air:e.Kind==PlayableEntityKind.Hawk));
                var known=contacts.Where(c=>AiOpponentSelector.Team(o,c.Owner)==g.Key.Team)
                    .Select(c=>
                    {
                        var kind=(PlayableEntityKind)c.Kind;
                        double dps=targetClasses.Select(t=>PlayableUnitRules.Weapon(p,kind,t.Class,armour:t.Armour))
                            .Where(w=>CanDefend(c.Position,kind,false,w.Range,(o.Tick-c.LastSeenTick)/30d))
                            .Select(w=>w.Dps).DefaultIfEmpty().Max();
                        return (c.Id,Force:dps*ai.Value("utility.forceHorizonSeconds")*
                            PlayableUnitRules.CombatEndurance(p,kind,c.HealthAtLastSeen)*c.Confidence,
                            Air:c.Kind==(int)PlayableEntityKind.Hawk);
                    });
                var enemyContacts=enemy.Concat(known).Where(c=>c.Force>0).GroupBy(c=>c.Id).Select(c=>c.First()).OrderBy(c=>c.Id).ToArray();
                return new AiVictoryBid{Team=g.Key.Team,Target=g.Key.TargetId,Kind=g.Key.Kind,Tick=o.Tick,
                    Destination=g.Key.Destination,Recipients=force.Select(u=>u.Id).ToArray(),RememberedCenter=remembered!=null,
                    KnownHeadquarters=remembered?.Kind==(int)PlayableBuildingKind.Headquarters||
                        g.Key.Kind==PlayableRouteTargetKind.VisibleEnemy&&centers[g.Key.TargetId].Kind==PlayableBuildingKind.Headquarters,
                    Force=cohort.Sum(a=>a.Force),Eta=eta,
                    Fortifications=AiActiveStrategyPolicy.FortificationPower(o,p,ai,force,remembered?.Id??g.Key.TargetId,
                        remembered?.Position??target,knowledge,fortifications),
                    AntiAir=cohort.Sum(a=>Power(a.Unit,p,ai,DamageTarget.Air)),
                    Contacts=enemyContacts};
            }).Where(b=>b!=null).GroupBy(b=>(b.Team,b.Kind,b.Target)).Select(g=>g.OrderByDescending(b=>b.Force).ThenBy(b=>b.Eta).First())
              .OrderBy(b=>b.Team).ThenBy(b=>b.Kind).ThenBy(b=>b.Target).ToArray();
        }

        private static double Power(PlayableEntitySnapshot unit,PlayableProfile p,AiProfile ai,DamageTarget target,TargetArmour armour=TargetArmour.None)=>
            PlayableUnitRules.Weapon(p,unit,target,armour:armour).Dps*ai.Value("utility.forceHorizonSeconds")*
            PlayableUnitRules.CombatEndurance(p,unit);

        internal void Write(BinaryWriter w)
        {
            w.Write(Team);w.Write(Target);w.Write((int)Kind);w.Write(Tick);
            WorldWire.Number(w,Force);WorldWire.Number(w,Fortifications);WorldWire.Number(w,Eta);WorldWire.Number(w,AntiAir);
            WorldWire.Array(w,Contacts,c=>{w.Write(c.Id);WorldWire.Number(w,c.Force);w.Write(c.Air);});
        }
        internal static AiVictoryBid Read(BinaryReader r, long tick)
        {
            var b=new AiVictoryBid{Team=r.ReadInt32(),Target=r.ReadInt32(),Kind=WorldWire.EnumValue<PlayableRouteTargetKind>(r),
                Tick=r.ReadInt64(),Force=WorldWire.Number(r),Fortifications=WorldWire.Number(r),Eta=WorldWire.Number(r),
                AntiAir=WorldWire.Number(r),Contacts=WorldWire.Array(r,()=>(r.ReadInt32(),WorldWire.Number(r),WorldWire.Boolean(r)))};
            AiStateWire.Require(b.Team>=0&&b.Target>0&&b.Tick>=0&&b.Tick<=tick&&b.Force>0&&b.Fortifications>=0&&b.Eta>=0&&b.AntiAir>=0&&b.AntiAir<=b.Force&&
                (b.Kind==PlayableRouteTargetKind.VisibleEnemy||b.Kind==PlayableRouteTargetKind.PublicObjective)&&
                b.Contacts.All(c=>c.Id>0&&c.Force>0)&&b.Contacts.Select(c=>c.Id).SequenceEqual(b.Contacts.Select(c=>c.Id).Distinct().OrderBy(id=>id)),"victory bid");
            return b;
        }
    }

    // Owner-local facts plus a time-bounded projection from the team's board.
    internal sealed class AiVictoryEpisode
    {
        internal int Team=-1;
        internal long Since=-1, Roll=-1, Attempt=-1, Ready=-1, Departure=-1, Arrival=-1;
        internal int Target;
        internal PlayableRouteTargetKind Kind;
        internal AiVictoryBid[] Bids=Array.Empty<AiVictoryBid>();
        internal bool Pursuing=>Departure>=0;

        internal bool WaitingToDepart(AiVictoryBid bid,long tick)=>
            Ready>=0&&bid!=null&&(!Pursuing||tick<Departure);

        internal AiVictoryBid Review(PlayableAiObservation o, PlayableProfile p, AiProfile ai, AiPersonality personality,
            AiVictoryBid[] bids, AiTeamAssignment assignment, bool hasAlliedBot, bool eligible)
        {
            Bids=bids;
            double minimum=AiVictoryBid.TankForce(p,ai)*ai.Value("victoryConversion.minimumTankEquivalent");
            var shared=assignment?.Victory;
            double Score(AiVictoryBid b)
            {
                double local = b.LocalAdvantage(ai, minimum);
                if (shared == null || shared.Team != b.Team || shared.Target != b.Target ||
                    shared.Kind != b.Kind || shared.Partners == null || shared.Partners.Length == 0) return local;
                return Math.Max(local, AiVictoryBid.CoalitionAdvantage(shared.Partners.Append(b), ai, minimum));
            }
            var bid=bids.Where(b=>(Team<0||b.Team==Team)&&(Ready>=0||b.Kind==PlayableRouteTargetKind.VisibleEnemy||b.RememberedCenter)&&Score(b)>0)
                .OrderByDescending(b=>Pursuing&&b.Target==Target&&b.Kind==Kind)
                .ThenByDescending(b=>Score(b)>=1)
                .ThenByDescending(b=>shared!=null&&shared.Team==b.Team&&shared.Target==b.Target&&shared.Kind==b.Kind)
                .ThenByDescending(b=>b.KnownHeadquarters)
                .ThenByDescending(Score)
                .ThenByDescending(b=>b.Kind==PlayableRouteTargetKind.VisibleEnemy)
                .ThenByDescending(b=>b.RememberedCenter)
                .ThenByDescending(b=>b.Target==Target&&b.Kind==Kind)
                .ThenBy(b=>b.Eta).ThenBy(b=>b.Target).FirstOrDefault();
            if(!eligible||bid==null)
            {
                // Once committed, keep looking for centers during defense, recovery
                // and fog. Every new attack still needs a currently admissible bid.
                // Other opponents can qualify if the old team offers no viable lead.
                if(!Pursuing||eligible&&bids.Any(b=>b.Team!=Team&&(b.Kind==PlayableRouteTargetKind.VisibleEnemy||b.RememberedCenter)&&Score(b)>0))
                    Reset();
                if(!eligible)Bids=Array.Empty<AiVictoryBid>();
                return null;
            }
            if(Team<0){Team=bid.Team;Since=o.Tick;}
            if(o.Tick-Since<Ticks(ai,"sustainSeconds"))return null;
            if(Roll<0)
            {
                var draw=assignment?.VictoryDraws!=null&&assignment.VictoryDraws.TryGetValue(Team,out var published)
                    ?published:(Since:Since,Roll:-1L);
                string identity=hasAlliedBot?"team-"+o.Team:o.OwnerId;
                Roll=draw.Roll>=0?draw.Roll:AiRandom.Key(o.Seed,identity,ai.Hash,"victory-conversion-"+Team,draw.Since);
                Attempt=o.Tick+Ticks(ai,"accumulationSeconds");
            }
            if(Ready<0)
            {
                double advantage = Score(bid);
                double personalityWeight = ai.Value("victoryConversion.early"+personality);
                double cadence = ai.DifficultyValue(AiDifficulty.Recruit,"decisionSeconds") /
                    ai.DifficultyValue(o.Difficulty,"decisionSeconds");
                double chance = 1 - Math.Pow(1-advantage, cadence * (1+personalityWeight));
                if (o.Tick < Attempt && Roll/4294967296d >= chance) return null;
                Attempt=o.Tick;
                Ready=o.Tick;
            }
            if(Target!=bid.Target||Kind!=bid.Kind){Target=bid.Target;Kind=bid.Kind;Departure=Arrival=-1;}
            if(Departure<0)
            {
                long deadline=Ready+AiProfile.SecondsToTicks(ai.Value("team.maximumAssemblyWaitSeconds"),30);
                if(shared!=null&&shared.Target==Target&&shared.Kind==Kind&&shared.Arrival>=0)
                {
                    Arrival=shared.Arrival;
                    Departure=Math.Min(deadline,Math.Max(o.Tick,Arrival-AiProfile.SecondsToTicks(bid.Eta,30)));
                }
                else if(!hasAlliedBot||bid.LocalAdvantage(ai,minimum)>=1||o.Tick>=deadline)Departure=o.Tick;
            }
            return bid;
        }

        private static long Ticks(AiProfile ai,string key)=>AiProfile.SecondsToTicks(ai.Value("victoryConversion."+key),30);
        private void Reset()
        {Team=-1;Target=0;Kind=default;Since=Roll=Attempt=Ready=Departure=Arrival=-1;}

        internal void Write(BinaryWriter w)
        {
            w.Write(Team);w.Write(Target);w.Write((int)Kind);w.Write(Since);w.Write(Roll);w.Write(Attempt);w.Write(Ready);w.Write(Departure);w.Write(Arrival);
            WorldWire.Array(w,Bids,b=>b.Write(w));
        }
        internal void Read(BinaryReader r,long tick)
        {
            Team=r.ReadInt32();Target=r.ReadInt32();Kind=WorldWire.EnumValue<PlayableRouteTargetKind>(r);
            Since=r.ReadInt64();Roll=r.ReadInt64();Attempt=r.ReadInt64();Ready=r.ReadInt64();Departure=r.ReadInt64();Arrival=r.ReadInt64();
            Bids=WorldWire.Array(r,()=>AiVictoryBid.Read(r,tick));
            AiStateWire.Require(Team>=-1&&Since>=-1&&Since<=tick&&(Team>=0)==(Since>=0)&&Roll>=-1&&Roll<=uint.MaxValue&&
                Attempt>=-1&&(Attempt>=0)==(Roll>=0)&&(Attempt<0||Attempt>=Since)&&
                Ready>=-1&&Ready<=tick&&(Ready<0||Roll>=0&&Ready>=Attempt)&&Target>=0&&(Target>0)==(Ready>=0)&&
                Departure>=-1&&(Departure<0||Departure>=Ready&&Ready>=0)&&Arrival>=-1&&(Arrival<0||Departure>=0)&&
                Bids.Select(b=>(b.Team,b.Kind,b.Target)).Distinct().Count()==Bids.Length,"victory episode");
        }
    }
}
