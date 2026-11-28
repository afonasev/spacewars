using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    public enum BotRemarkKind { Attack, Retake, Defended, Loss, Help, TowerLoss }

    public sealed class BotRemark
    {
        public readonly int Speaker;
        public readonly long Tick;
        public readonly BotRemarkKind Kind;
        internal BotRemark(PlayableOwner owner, long tick, BotRemarkKind kind)
        { Speaker = (int)owner; Tick = tick; Kind = kind; }
    }

    public sealed partial class PlayableRuntime
    {
        public BotRemark TakePublicRemark() => domain.TakePublicRemark();
    }

    internal sealed partial class PlayableDomain
    {
        // Single-use mailbox. A stalled display can never accumulate delayed dialogue.
        private BotRemark pendingRemark;
        internal BotRemark TakePublicRemark() => Interlocked.Exchange(ref pendingRemark, null);
        private readonly Random remarkRandom = new Random();
        private PlayableProfile remarkProfile;
        private PlayableProfileData remarkSettings;
        private PlayableProfileData RemarkSettings
        {
            get
            {
                if (!ReferenceEquals(profile, remarkProfile))
                { remarkSettings = profile.CopyData(); remarkProfile = profile; }
                return remarkSettings;
            }
        }

        internal bool EligibleRemark(PlayableOwner speaker, PlayableOwner recipient)
        {
            if (offline == null || speaker == recipient || eliminated.Contains(speaker) || eliminated.Contains(recipient)
                || offline.Roster[(int)speaker].Control != OfflineControl.Ai) return false;
            bool human = false;
            for (int i = 0; i < offline.Roster.Count; i++)
                if (offline.Roster[i].Control == OfflineControl.Human && !eliminated.Contains((PlayableOwner)i)) { human = true; break; }
            return offline.Roster[(int)recipient].Control == (human ? OfflineControl.Human : OfflineControl.Ai);
        }

        private void OfferRemark(PlayableOwner speaker, BotRemarkKind kind)
        {
            if (remarkRandom.NextDouble()*100 < RemarkSettings.banterChance)
                Interlocked.Exchange(ref pendingRemark,new BotRemark(speaker,Tick,kind));
        }

        private sealed class Encounter
        {
            internal NavPoint Point;
            internal long LastHit;
            internal int Population;
            internal readonly Dictionary<int,PlayableOwner> Fighters = new();
            internal readonly HashSet<PlayableOwner> Sides = new();
            internal readonly HashSet<PlayableOwner> Defenders = new();
        }
        private readonly List<Encounter> encounters = new();

        private void ObserveRemarkShot(int id, PlayableOwner owner, int target)
        {
            if (offline==null) return;
            if (units.TryGetValue(target,out var unit) && TryActor(target,out var actor))
                ObserveRemarkHit(target,unit.Owner,actor.Position,id,owner);
            else if (buildings.TryGetValue(target,out var building))
                ObserveRemarkHit(target,building.Owner,building.Position,id,owner);
        }

        internal void ObserveRemarkHit(int targetId, PlayableOwner defender, NavPoint point, int attackerId, PlayableOwner? attacker)
        {
            if (offline == null || !attacker.HasValue || !Hostile(attacker.Value,defender)) return;
            Encounter fight = null;
            foreach (var active in encounters)
                if (Distance(active.Point,point) <= profile.TankRange) { fight = active; break; }
            if (fight == null)
            {
                fight = new Encounter { Point=point, Population=units.Count };
                encounters.Add(fight);
                fight.Defenders.Add(defender);
            }
            fight.LastHit = Tick;
            fight.Sides.Add(attacker.Value);
            fight.Sides.Add(defender);
            if (units.ContainsKey(attackerId)) fight.Fighters[attackerId] = attacker.Value;
            if (units.ContainsKey(targetId)) fight.Fighters[targetId] = defender;
        }

        internal static bool LargeBattle(int participants,int population,PlayableProfileData settings) =>
            participants >= settings.banterBattleMinimum && participants*100 >= population*settings.banterBattlePercent;

        internal void FinishQuietEncounters(long currentTick)
        {
            for (int i = encounters.Count-1; i >= 0; i--)
            {
                var fight = encounters[i];
                if (currentTick-fight.LastHit < profile.CombatResponseQuietSeconds*30) continue;
                encounters.RemoveAt(i);
                int? holdingTeam = null;
                bool contested = false;
                foreach (var fighter in fight.Fighters)
                {
                    if (!units.TryGetValue(fighter.Key,out var unit) || !TryActor(unit.Id,out var actor)
                        || Distance(actor.Position,fight.Point)>profile.TankRange) continue;
                    int team = TeamOf(unit.Owner);
                    if (holdingTeam.HasValue && holdingTeam != team) { contested = true; break; }
                    holdingTeam = team;
                }
                if (!holdingTeam.HasValue || contested) continue;
                bool large = LargeBattle(fight.Fighters.Count,fight.Population,RemarkSettings);
                var choices = new List<(PlayableOwner,BotRemarkKind)>();
                foreach (var speaker in fight.Sides)
                    foreach (var recipient in fight.Sides)
                    {
                        if (!EligibleRemark(speaker,recipient)) continue;
                        bool won = TeamOf(speaker)==holdingTeam;
                        if (Hostile(speaker,recipient) && won==(TeamOf(recipient)==holdingTeam)) continue;
                        if (!Hostile(speaker,recipient))
                        {
                            if (won && fight.Defenders.Contains(speaker)) choices.Add((speaker,BotRemarkKind.Help));
                        }
                        else if (won && (large || fight.Defenders.Contains(speaker))) choices.Add((speaker,BotRemarkKind.Defended));
                        else if (!won && large && TeamOf(recipient)==holdingTeam) choices.Add((speaker,BotRemarkKind.Loss));
                    }
                if (choices.Count != 0) { var choice=choices[remarkRandom.Next(choices.Count)]; OfferRemark(choice.Item1,choice.Item2); }
            }
        }

        private readonly Dictionary<int,PlayableOwner> relayCapturers = new();
        private readonly Dictionary<int,PlayableOwner> previousRelayOwner = new();
        private void RelayBanterLost(SiteState site,PlayableOwner owner) => previousRelayOwner[site.Site.Id]=owner;
        private void RelayBanterCaptured(SiteState site,PlayableOwner owner)
        {
            if (!previousRelayOwner.TryGetValue(site.Site.Id,out var former) || !Hostile(owner,former)) return;
            if (EligibleRemark(former,owner)) OfferRemark(former,BotRemarkKind.TowerLoss);
            else if (EligibleRemark(owner,former)) OfferRemark(owner,BotRemarkKind.Defended);
        }

        private readonly Dictionary<PlayableOwner,(long Army,long Started,bool Done,bool Early)> assaults = new();
        internal void ObserveRemarkAssault(PlayableSnapshot snapshot, PlayableAiOwnerCheckpoint ai)
        {
            var mission=ai?.ArmyMission;
            if (offline==null || mission==null || mission.TargetKind==PlayableRouteTargetKind.FriendlyAnchor ||
                mission.Phase is not (AiArmyPhase.Advancing or AiArmyPhase.Engaging)) return;
            var speaker=snapshot.Owner;
            bool same=assaults.TryGetValue(speaker,out var operation) && operation.Army==mission.ArmyId && operation.Started==mission.StartedTick;
            if (same && operation.Done) return;
            PlayableOwner? target=null;
            if (mission.TargetKind is PlayableRouteTargetKind.VisibleEnemy or PlayableRouteTargetKind.EnemyApproach)
            {
                if (units.TryGetValue(mission.TargetId,out var targetUnit)) target=targetUnit.Owner;
                else if (buildings.TryGetValue(mission.TargetId,out var building)) target=building.Owner;
            }
            bool retake=false;
            if (mission.TargetKind==PlayableRouteTargetKind.PublicObjective && sites.TryGetValue(mission.TargetId,out var site))
            {
                target=site.CenterId!=0 && buildings.TryGetValue(site.CenterId,out var center)?center.Owner:RelayOwnerPaint(site);
                retake=previousRelayOwner.TryGetValue(site.Site.Id,out var former) && former==speaker;
            }
            if (!target.HasValue || !Hostile(speaker,target.Value) || !EligibleRemark(speaker,target.Value)) return;
            var army=ai.Armies?.Armies?.FirstOrDefault(a=>a.Id==mission.ArmyId);
            if (army==null) return;
            bool issued=false, seen=false;
            foreach(var id in army.Members)
            {
                if (!units.TryGetValue(id,out var member) || member.Owner!=speaker || !TryActor(id,out var actor)) continue;
                var stamp=member.LastOrder;
                if (stamp?.Origin!=PlayableOrderOrigin.Ai || stamp.Tick<mission.StartedTick ||
                    member.CurrentOrder?.CommandSequence!=stamp.Sequence || stamp.Kind is not
                        (PlayableCommandKind.Attack or PlayableCommandKind.AttackMove or PlayableCommandKind.Move)) continue;
                var order=member.CurrentOrder;
                if (order.Kind==PlayableTacticalOrderKind.Attack ? order.TargetId!=mission.TargetId :
                    !order.Destination.Equals(mission.Target)) continue;
                issued=true;
                if (AirVisible(target.Value,actor.Position)) { seen=true; break; }
            }
            if (!issued) return;
            bool early=same?operation.Early:remarkRandom.NextDouble()*100<RemarkSettings.banterEarly;
            assaults[speaker]=(mission.ArmyId,mission.StartedTick,early||seen,early);
            if (early||seen) OfferRemark(speaker,retake?BotRemarkKind.Retake:BotRemarkKind.Attack);
        }
    }
}
