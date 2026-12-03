using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private readonly List<Unit> iglaShooters = new List<Unit>();
        private BallisticPoint IglaAimPoint(int target, NavPoint point)
        {
            double height = buildings.TryGetValue(target, out var b)
                ? Math.Min(1, PlayableUnitRules.AirBuildingHeight(profile, b.Kind) * .5)
                : units.TryGetValue(target,out var unit) ? PlayableUnitRules.Radius(profile,unit.Kind)*.90 : DirectFireHeight;
            return new BallisticPoint(point.X, GroundHeight(point) + height, point.Z);
        }

        private bool IglaPiercing(Unit unit)=>profile.TypedCombat&&unit.Kind==PlayableEntityKind.Igla&&
            HasResearch(unit.Owner,PlayableResearchKind.IglaPiercing);
        private BallisticPoint IglaOrigin(NavPoint origin)=>
            new BallisticPoint(origin.X,GroundHeight(origin)+1.037*PlayableUnitRules.IglaModelScale,origin.Z);

        private bool IglaClear(Unit unit,NavUnit actor,int target,NavPoint point)=>
            IglaBeamClear(unit,actor.Position,target,point);

        private bool IglaBeamClear(Unit unit, NavPoint origin, int target, NavPoint point)
        {
            bool hostile = units.TryGetValue(target, out var other)
                ? !PlayableUnitRules.Aircraft(other.Kind) && Hostile(unit.Owner, other.Owner)
                : buildings.TryGetValue(target, out var building) && Hostile(unit.Owner, building.Owner);
            if (!hostile) return false;
            var from=IglaOrigin(origin);
            return PlayableBallistics.SupportLineClear(from, IglaAimPoint(target, point), 0, SolidObstacles(), profile.BallisticWallHeight, profile.AuthoredMap);
        }

        private void AimIgla(Unit unit, NavUnit actor, double desired, double dt, bool rotateHull)
        {
            double limit = profile.IglaHalfAngle * Math.PI / 180;
            if (rotateHull && Math.Abs(Angle(desired - actor.Heading)) > limit)
                actor.Heading = Turn(actor.Heading, desired, profile.IglaHullTurn * dt);
            double offset = Math.Clamp(Angle(Turn(unit.Turret, desired, 6 * dt) - actor.Heading), -limit, limit);
            unit.Turret = Angle(actor.Heading + offset);
        }

        private bool TryPiercingIglaShot(Unit unit,NavUnit actor,BallisticPoint aim,out BallisticPoint end)
        {
            var from=IglaOrigin(actor.Position);
            double distance=Distance(from.Ground,aim.Ground);
            if(distance<=1e-9){end=aim;return TryOrdinaryIglaHit(unit);}
            var toward=HawkRocketFlight.Sub(aim,from);
            var limit=HawkRocketFlight.Add(from,HawkRocketFlight.Scale(toward,profile.IglaRange/distance));
            var solids=SolidObstacles();
            bool Clear(double fraction)=>PlayableBallistics.SupportLineClear(from,LerpAir(from,limit,fraction),
                0,solids,profile.BallisticWallHeight,profile.AuthoredMap);
            double stop=1;
            if(!Clear(stop))
            {
                double low=0,high=1;
                for(int i=0;i<40;i++)
                {
                    double middle=(low+high)/2;
                    if(Clear(middle))low=middle;
                    else high=middle;
                }
                stop=low;
            }

            var hits=new List<(int Id,double Fraction)>();
            foreach(var target in units.Values)
            {
                if(!Hostile(unit.Owner,target.Owner)||target.Air!=null||!TryActor(target.Id,out var body)||
                    Distance(actor.Position,body.Position)>profile.IglaRange)continue;
                double radius=PlayableUnitRules.Radius(profile,target.Kind);
                var center=new BallisticPoint(body.Position.X,GroundHeight(body)+radius,body.Position.Z);
                if(HawkRocketFlight.Contact(from,limit,center,center,radius,out var fraction)&&fraction<=stop)
                    hits.Add((target.Id,fraction));
            }
            var beam=new BuildingCombatSegment(from,limit,0);
            foreach(var building in buildings.Values)
            {
                if(!Hostile(unit.Owner,building.Owner)||building.Phase==ConstructionPhase.Pending||
                    Distance(actor.Position,building.Position)>profile.IglaRange)continue;
                if(BuildingSegment(building,beam,out var fraction)&&fraction<=stop)
                    hits.Add((building.Id,fraction));
            }
            // Preserve the original lock on a building whose aiming point is inside its open frame.
            if(!hits.Any(hit=>hit.Id==unit.Target))
                hits.Add((unit.Target,distance/profile.IglaRange));
            var ordered=hits.OrderBy(hit=>hit.Fraction).ThenBy(hit=>hit.Id).Take(2).ToArray();
            end=LerpAir(from,limit,ordered.Length==2?ordered[1].Fraction:stop);
            var first=ArmourOf(ordered[0].Id);
            TargetArmour? second=ordered.Length==2?ArmourOf(ordered[1].Id):(TargetArmour?)null;
            var damage=PlayableUnitRules.Weapon(profile,unit.Kind,DamageTarget.Ground,
                weaponLevel:ArmySystemsLevel(unit.Owner,true),armour:first,piercedArmour:second);
            var wrecksPrepared=new Dictionary<int,PlayableWreckSnapshot>();
            var removedBuildings=new List<Building>();
            double Amount(int index)=>index==0?damage.Hit:damage.SecondaryHit;
            for(int i=0;i<ordered.Length;i++)
            {
                int id=ordered[i].Id;
                double amount=Amount(i);
                if(amount<=0)continue;
                if(units.TryGetValue(id,out var victim)&&!Frozen(victim)&&victim.Health<=MatrixDamage(id,amount)&&TryActor(id,out var body))
                    wrecksPrepared.Add(id,CreateUnitWreck(victim,body));
                if(buildings.TryGetValue(id,out var structure)&&
                    structure.Health<=amount*(structure.Ready?1:profile.ConstructionDamageMultiplier))
                    removedBuildings.Add(structure);
            }
            if((wrecksPrepared.Count>0||removedBuildings.Count>0)&&
                !TryRebuildGeometry(additionalWrecks:wrecksPrepared.Values,removals:removedBuildings,
                    removedActors:wrecksPrepared.Keys.ToArray()))return false;

            var incoming=new NavPoint(toward.X,toward.Z);
            for(int i=0;i<ordered.Length;i++)
                TryDamagePrepared(ordered[i].Id,Amount(i),unit.Id,unit.Owner,null,default,null,wrecksPrepared,incoming);
            if(wrecksPrepared.Count>0){ReconcileWreckRoutes();RetryWreckWaits();}
            return true;
        }

        private bool TryOrdinaryIglaHit(Unit unit)
        {
            if(!TryActor(unit.Id,out var actor)||!Target(unit.Target,out var point,out _))return false;
            var weapon=PlayableUnitRules.Weapon(profile,unit.Kind,DamageTarget.Ground,
                weaponLevel:ArmySystemsLevel(unit.Owner,true),armour:ArmourOf(unit.Target));
            return TryDamageWithOwner(unit.Target,weapon.Hit,unit.Id,unit.Owner,
                incoming:new NavPoint(point.X-actor.Position.X,point.Z-actor.Position.Z));
        }

        // Apply after enumeration: lethal damage can remove a unit from the roster.
        private void ApplyIglaShots()
        {
            foreach (var unit in iglaShooters)
            {
                if (!units.ContainsKey(unit.Id) || !TryActor(unit.Id, out var actor) ||
                    !Target(unit.Target, out var point, out _) || Distance(actor.Position,point)>profile.IglaRange || !IglaClear(unit, actor, unit.Target, point)) continue;
                var end = IglaAimPoint(unit.Target, point);
                bool applied=IglaPiercing(unit)?TryPiercingIglaShot(unit,actor,end,out end):TryOrdinaryIglaHit(unit);
                if(!applied)continue;
                unit.IglaBeamEnd = end;
                unit.Reload = profile.IglaReload;
                RememberDefaultShot(unit);
                Sound(PlayableSoundKind.Shot, actor.Position, unit.Kind, unit.Owner, unitId:unit.Id);
            }
            iglaShooters.Clear();
        }

        private BallisticPoint? IglaBeam(Unit unit, PlayableOwner? observer)
        {
            if (unit.Kind != PlayableEntityKind.Igla || unit.Reload <= 0 || unit.Reload < profile.IglaReload - PlayableUnitRules.IglaBeamVisibleSeconds ||
                !unit.IglaBeamEnd.HasValue) return null;
            var end = unit.IglaBeamEnd.Value;
            if (observer.HasValue && !Vision(observer.Value).IsVisible(end.Ground)) return null;
            return end;
        }
    }
}
