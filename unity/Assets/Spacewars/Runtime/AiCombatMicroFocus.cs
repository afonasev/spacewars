using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Runtime
{
    internal sealed partial class AiCombatMicroPolicy
    {
        internal Func<long, bool> AssaultingCenter;

        static bool ReachableShot(PlayableAiObservation o,PlayableProfile p,PlayableEntitySnapshot u,PlayableEntitySnapshot enemy)
        {
            if(enemy==null||!o.IsHostile(enemy.Owner)||enemy.Health<=0||o.Vision?.IsVisible(enemy.Position)!=true)return false;
            var weapon=PlayableUnitRules.Weapon(p,u,PlayableUnitRules.TargetFor(enemy.Kind),armour:PlayableUnitRules.Armour(enemy.Kind));
            return weapon.Dps>0&&Distance(u.Position,enemy.Position)<=weapon.Range&&AiCombatMicroSafety.FireClear(o,p,u,enemy);
        }
        private static double Pulse(PlayableProfile p,PlayableEntitySnapshot u,PlayableEntitySnapshot enemy)
        {
            var weapon=PlayableUnitRules.Weapon(p,u,PlayableUnitRules.TargetFor(enemy.Kind),armour:PlayableUnitRules.Armour(enemy.Kind));
            return u.Kind==PlayableEntityKind.Hawk||u.RocketLauncher?weapon.Volley:weapon.Hit;
        }
        bool FocusCertificate(PlayableAiObservation o,PlayableEntitySnapshot u)=>certificates.TryGetValue(u.Id,out var c)&&c.Kind==PlayableCommandKind.Attack&&Matches(c,o,u);
        internal bool IsAppliedFocus(PlayableOrderStamp stamp,int target)=>
            stamp?.Origin==PlayableOrderOrigin.Ai&&stamp.Kind==PlayableCommandKind.Attack&&
            certificates.TryGetValue(stamp.UnitId,out var certificate)&&certificate.Kind==PlayableCommandKind.Attack&&
            certificate.Target==target&&certificate.Generation==stamp.Generation&&certificate.Sequence==stamp.Sequence&&
            certificate.ActionId==stamp.ActionId&&certificate.ActionId==stamp.JobId&&certificate.Tick==stamp.Tick&&certificate.Source==stamp.Source;
        static PlayableEntitySnapshot[] Assigned(PlayableAiObservation o,PlayableProfile p,AiArmyState army,PlayableEntitySnapshot[] own,PlayableEntitySnapshot enemy)=>own.Where(u=>army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)&&
            (u.TargetId==enemy.Id||u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&u.CurrentOrder.TargetId==enemy.Id)&&ReachableShot(o,p,u,enemy)).ToArray();
        static bool SupportedShot(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiDifficulty d,AiArmyState army,PlayableEntitySnapshot[] own,PlayableEntitySnapshot u,PlayableEntitySnapshot enemy)=>ReachableShot(o,p,u,enemy)&&
            (u.Kind!=PlayableEntityKind.Hawk||own.Any(a=>a.Id!=u.Id&&army.Members.Contains(a.Id)&&PlayableUnitRules.HealthRatio(p,a)>=V(ai,d,"returnCoreHealth")&&Distance(a.Position,u.Position)<=V(ai,d,"supportRadius"))&&
             !AiCombatMicroSafety.Towers(o).Any(t=>AiCombatMicroSafety.Covers(o,p,t,u,u.Position)));
        bool FocusMayReplaceOrder(PlayableAiObservation o,PlayableProfile p,PlayableEntitySnapshot unit,long army)
        {
            if(unit.CurrentOrder?.Kind!=PlayableTacticalOrderKind.Follow)return true;
            // Only a completed return issued by this micro policy may yield to
            // local focus. A unit still returning keeps its Follow.
            if(Reserves(unit.Id)||!certificates.TryGetValue(unit.Id,out var certificate)||
                certificate.Army!=army||certificate.Kind!=PlayableCommandKind.Follow||!Matches(certificate,o,unit))return false;
            var leader=o.Entities.FirstOrDefault(e=>e.Id==certificate.Target&&e.Owner==o.Owner&&e.Health>0);
            return leader!=null&&ReturnJoined(p,unit,leader);
        }
        bool FocusCurrent(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiDifficulty difficulty,AiArmyRegistry registry,AiCombatMicroPlan plan,PlayableAiAction action)
        {
            var army=registry.Capture().Armies.FirstOrDefault(a=>a.Id==plan.Army&&a.OwnerId==o.OwnerId&&a.Major&&a.Phase!=AiArmyPhase.Disbanded&&a.Phase!=AiArmyPhase.Retreating&&a.Phase!=AiArmyPhase.Recovering);
            if(army==null||AssaultingCenter?.Invoke(army.Id)==true)return false;
            var enemy=o.Entities.FirstOrDefault(u=>u.Id==action.TargetId);var own=o.Entities.Where(u=>u.Owner==o.Owner&&Eligible(u)).ToArray();
            var selected=own.Where(u=>action.EntityIds.Contains(u.Id)).OrderBy(u=>u.Id).ToArray();
            if(selected.Length!=action.EntityIds.Count||selected.Any(u=>!FocusMayReplaceOrder(o,p,u,army.Id)||u.Queue?.Pending!=null||u.Queue!=null&&u.Queue.Deferred.Count!=0||!SupportedShot(o,p,ai,difficulty,army,own,u,enemy)))return false;
            // Other assignments may have changed during the reaction window.
            // Selected recipients replace their old assignment; count them once.
            var assigned=Assigned(o,p,army,own,enemy).Where(u=>!action.EntityIds.Contains(u.Id)).ToArray();int count=assigned.Length;double damage=assigned.Sum(u=>Pulse(p,u,enemy));
            foreach(var unit in selected){if(count>=V(ai,difficulty,"focusGroupSize")||count>0&&damage+Pulse(p,unit,enemy)>Health(enemy)*V(ai,difficulty,"overkillRatio"))return false;count++;damage+=Pulse(p,unit,enemy);}
            return true;
        }
        AiCombatMicroPlan Chase(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiDifficulty d,AiArmyRegistry armies,PlayableEntitySnapshot[] own)
        {
            foreach(var army in armies.Capture().Armies.Where(a=>a.Major&&AssaultingCenter?.Invoke(a.Id)!=true&&a.Phase!=AiArmyPhase.Disbanded).OrderBy(a=>a.Id))
            {
                var ordered=own.Where(u=>army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)&&u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack&&!Reserves(u.Id)).ToArray();
                foreach(var task in ordered.GroupBy(u=>u.CurrentOrder.TargetId).OrderBy(g=>g.Key))
                {
                    var target=o.Entities.FirstOrDefault(e=>e.Id==task.Key&&o.IsHostile(e.Owner)&&e.Health>0);
                    var watching=task.Where(u=>FocusCertificate(o,u)&&!ReachableShot(o,p,u,target)).ToArray();
                    if(watching.Length==0&&V(ai,d,"chaseEnabled")>0&&target?.Moving==true)
                    {
                        // Ordinary strategic AttackMove/Follow and building goals are
                        // untouched. A retreating unit only loses pursuers that have a
                        // real local alternative; nearby friends alone do not justify chase.
                        watching=task.Where(u=>!ReachableShot(o,p,u,target)&&Attention(o,u.Id,ai,d)&&
                            o.Entities.Any(e=>e.Id!=task.Key&&SupportedShot(o,p,ai,d,army,own,u,e))).ToArray();
                    }
                    if(watching.Length==0)continue;
                    foreach(var alternative in o.Entities.Where(e=>e.Id!=task.Key&&watching.All(u=>SupportedShot(o,p,ai,d,army,own,u,e))).OrderBy(e=>Health(e)).ThenBy(e=>e.Id))
                    {
                        var assigned=Assigned(o,p,army,own,alternative);int count=assigned.Length;double damage=assigned.Sum(u=>Pulse(p,u,alternative));
                        if(count>=V(ai,d,"focusGroupSize")||damage>=Health(alternative)*V(ai,d,"overkillRatio"))continue;
                        var selected=new List<PlayableEntitySnapshot>();
                        foreach(var u in watching.OrderBy(u=>u.Id))
                        {
                            if(count>=(int)V(ai,d,"focusGroupSize"))break;
                            if(count>0&&damage+Pulse(p,u,alternative)>Health(alternative)*V(ai,d,"overkillRatio"))continue;
                            selected.Add(u);count++;damage+=Pulse(p,u,alternative);
                        }
                        if(selected.Count>0)return new AiCombatMicroPlan{Action=Action(o,PlayableCommandKind.Attack,selected.Select(u=>u.Id),alternative.Position,alternative.Id),Phase=AiCombatMicroPhase.Focus,Army=army.Id};
                    }
                    // All members stop the SAME pursuit task. This is one useful
                    // owner action, rather than one Stop for each member/map front.
                    return new AiCombatMicroPlan{Action=Action(o,PlayableCommandKind.Stop,watching.Select(u=>u.Id),watching[0].Position),Phase=AiCombatMicroPhase.Regroup,Army=army.Id};
                }
            }
            return null;
        }
        AiCombatMicroPlan Focus(PlayableAiObservation o,PlayableProfile p,AiProfile ai,AiDifficulty d,AiArmyRegistry armies,PlayableEntitySnapshot[] own)
        {
            AiCombatMicroPlan best=null;
            double bestHealth=double.PositiveInfinity;
            foreach(var army in armies.Capture().Armies.Where(a=>a.Major&&AssaultingCenter?.Invoke(a.Id)!=true&&a.Phase!=AiArmyPhase.Disbanded&&a.Phase!=AiArmyPhase.Retreating&&a.Phase!=AiArmyPhase.Recovering).OrderBy(a=>a.Id))
            {
                var shooters=own.Where(u=>u.Kind!=PlayableEntityKind.Igla&&army.Members.Contains(u.Id)&&!army.Reinforcements.Contains(u.Id)&&
                    (!clients.TryGetValue(u.Id,out var client)||client.Phase==AiCombatMicroPhase.Return&&JoinedReturn(u.Id,client))&&u.Queue?.Pending==null&&
                    (u.Queue==null||u.Queue.Deferred.Count==0)&&FocusMayReplaceOrder(o,p,u,army.Id)&&Attention(o,u.Id,ai,d)&&
                    (u.Kind==PlayableEntityKind.Hawk?V(ai,d,"airFocusEnabled"):V(ai,d,"focusEnabled"))>0).ToArray();
                var enemies=o.Entities.Where(e=>o.IsHostile(e.Owner)&&e.Health>0&&o.Vision?.IsVisible(e.Position)==true).OrderBy(e=>Health(e)).ThenBy(e=>e.Id).ToArray();
                foreach(var enemy in enemies)
                {
                    // Current fire/explicit assignments, including earlier micro
                    // subsets, consume the same target's overkill/group allowance.
                    var assigned=Assigned(o,p,army,own,enemy);
                    int count=assigned.Length;double damage=assigned.Sum(u=>Pulse(p,u,enemy));
                    if(count>=V(ai,d,"focusGroupSize")||damage>=Health(enemy)*V(ai,d,"overkillRatio"))continue;
                    var available=shooters.Where(u=>!assigned.Any(a=>a.Id==u.Id)&&SupportedShot(o,p,ai,d,army,own,u,enemy))
                        .OrderByDescending(u=>u.Kind==PlayableEntityKind.Hawk).ThenBy(u=>Distance(u.Position,enemy.Position)).ThenBy(u=>u.Id).ToArray();
                    var chosen=new List<PlayableEntitySnapshot>();
                    foreach(var u in available)
                    {
                        if(count>=(int)V(ai,d,"focusGroupSize"))break;
                        if(count>0&&damage+Pulse(p,u,enemy)>Health(enemy)*V(ai,d,"overkillRatio"))continue;
                        chosen.Add(u);count++;damage+=Pulse(p,u,enemy);
                    }
                    if(chosen.Count==0)continue;
                    if(chosen.Count==1&&damage>=Health(enemy))
                        return new AiCombatMicroPlan{Action=Action(o,PlayableCommandKind.Attack,chosen.Select(u=>u.Id),enemy.Position,enemy.Id),Phase=AiCombatMicroPhase.Focus,Army=army.Id};
                    int bestCount=best?.Action.EntityIds.Count??0;
                    if(chosen.Count<bestCount||chosen.Count==bestCount&&Health(enemy)>=bestHealth)continue;
                    best=new AiCombatMicroPlan{Action=Action(o,PlayableCommandKind.Attack,chosen.Select(u=>u.Id),enemy.Position,enemy.Id),Phase=AiCombatMicroPhase.Focus,Army=army.Id};
                    bestHealth=Health(enemy);
                    if(chosen.Count>=V(ai,d,"focusGroupSize"))break;
                }
            }
            return best;
        }
    }
}
