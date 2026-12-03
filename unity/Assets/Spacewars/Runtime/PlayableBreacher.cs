using System;
using System.Collections.Generic;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private readonly List<(Unit attacker,int victim,bool ram)> breacherHits = new();

        private double BreacherContactRange(Unit unit,int target)
        {
            double radius=TryActor(target,out var actor)?actor.Radius:
                buildings.TryGetValue(target,out var building)?BuildingRadius(building.Kind):0;
            return PlayableUnitRules.Radius(profile,unit.Kind)+radius+profile.BreacherReach;
        }

        private void AdvanceBreacher(Unit unit,NavUnit body,double dt)
        {
            unit.Reload=Math.Max(0,unit.Reload-dt);
            unit.Repath=Math.Max(0,unit.Repath-dt);
            bool walkingOrder=unit.CurrentOrder?.Kind==PlayableTacticalOrderKind.Move||IsFollowing(unit);
            if(walkingOrder||!DefaultEnemyAlive(unit.Target)||AirTarget(unit.Target)||!VisibleTarget(unit.Owner,unit.Target))
            {
                if(unit.ExplicitTarget)RetireLostTargetOrder(unit);
                unit.Target=0;
            }
            if(unit.Target==0&&!walkingOrder)
                unit.Target=NearestDefenseTargetWithAir(body.Position,unit.Owner,profile.BreacherChargeDistance+
                    PlayableUnitRules.Radius(profile,unit.Kind)+profile.BreacherReach,false);
            if(unit.Target==0||!Target(unit.Target,out var target,out _))
            {
                SetBreacherSpeed(unit,body,profile.BreacherSpeed);
                ContinueAttackMove(unit,body);
                return;
            }
            double distance=Distance(body.Position,target);
            double reach=BreacherContactRange(unit,unit.Target);
            if(distance>reach||!GroundTargetFireClear(unit,body.Position,target,unit.Target))
            {
                bool charge=!body.Held&&distance<=reach+profile.BreacherChargeDistance&&unit.Reload<=0;
                SetBreacherSpeed(unit,body,charge?profile.BreacherChargeSpeed:profile.BreacherSpeed);
                if(!body.Held&&unit.Repath<=0&&!navigation.IsPending(unit.Id)&&
                    TryAttackApproach(unit.Id,body.Position,target,out var stance)&&(!body.Moving||Distance(body.Goal,stance)>profile.Navigation.ArrivalTolerance))
                    CombatMove(unit.Id,stance);
                if(unit.Repath<=0)unit.Repath=profile.AttackRepathSeconds;
                return;
            }
            if(body.Moving||navigation.IsPending(unit.Id))CombatStop(unit.Id);
            double facing=Math.Atan2(target.Z-body.Position.Z,target.X-body.Position.X);
            body.Heading=Turn(body.Heading,facing,PlayableUnitRules.Turn(profile,unit.Kind)*dt);
            unit.Turret=body.Heading;
            if(unit.Reload<=0&&Math.Abs(Angle(facing-body.Heading))<=profile.TankAimToleranceRadians)
                breacherHits.Add((unit,unit.Target,body.Speed>profile.BreacherSpeed));
        }

        private void SetBreacherSpeed(Unit unit,NavUnit body,double speed)
        {
            if(body.Speed!=speed)navigation.Crowd.SetSpeed(unit.Id,speed);
        }

        private void ApplyBreacherHits()
        {
            foreach(var hit in breacherHits)
            {
                if(!units.ContainsKey(hit.attacker.Id)||!DefaultEnemyAlive(hit.victim))continue;
                double amount=hit.ram?profile.BreacherRamDamage:profile.BreacherDamage;
                if(!TryDamagePrepared(hit.victim,amount,hit.attacker.Id,hit.attacker.Owner,null,default,null,null))continue;
                RememberDefaultShot(hit.attacker);
                // The low two bits select the contact clip. The serial changes even for repeated rams.
                int serial=(hit.attacker.BurstSequence>>2)+1;
                hit.attacker.BurstSequence=(serial<<2)+(hit.ram?0:1+(serial-1)%3);
                hit.attacker.Reload=profile.BreacherReload;
                if(TryActor(hit.attacker.Id,out var body))SetBreacherSpeed(hit.attacker,body,profile.BreacherSpeed);
            }
            breacherHits.Clear();
        }
    }
}
