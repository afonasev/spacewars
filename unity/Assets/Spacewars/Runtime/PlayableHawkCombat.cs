using System;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        // Authored model extent from design/hawk/model-manifest.json; not a balance knob.
        private double HawkBodyHeight=>PlayableUnitRules.HawkBodyHeight(profile);
        private bool AirTarget(int id)=>units.TryGetValue(id,out var u)&&u.Air!=null;
        private double TargetHeight(int id,NavPoint point)=>units.TryGetValue(id,out var u)&&u.Air!=null?u.Air.Height+PlayableUnitRules.AircraftBodyHeight(profile,u.Kind)/2:TargetGroundHeight(id,point)+DirectFireHeight;
        private double ExplorerPitch(Unit u)
        {
            if(u.Kind!=PlayableEntityKind.Explorer||!TryActor(u.Id,out var self)||!Target(u.Target,out var target,out _))return 0;
            double mount=ExplorerRocketEquipped(u)?ExplorerRocketGeometry.PivotHeight*ExplorerRocketGeometry.Scale(profile):DirectFireHeight;
            return Math.Atan2(TargetHeight(u.Target,target)-GroundHeight(self.Position)-mount,Distance(self.Position,target));
        }
        private int HawkTarget(Unit u)
        {
            var air=u.Air;var position=air.Actor.Position;
            int best=0;double distance=profile.HawkRange;
            foreach(var other in units.Values)
            {
                if(!Hostile(u.Owner,other.Owner)||!VisibleTarget(u.Owner,other.Id)||!TryActor(other.Id,out var n))continue;
                double d=Distance(position,n.Position);
                if(d<=distance&&(best==0||d<distance||other.Id<best)&&HawkLineClear(u,position,air.Height,other.Id))
                {best=other.Id;distance=d;}
            }
            foreach(var other in buildings.Values)
            {
                if(other.Phase==ConstructionPhase.Pending||!Hostile(u.Owner,other.Owner)||!VisibleTarget(u.Owner,other.Id))continue;
                double d=Distance(position,other.Position);
                if((d<distance||(best==0&&d<=distance))&&HawkLineClear(u,position,air.Height,other.Id))
                {best=other.Id;distance=d;}
            }
            return best;
        }
        private double ProjectileTravel(double weaponRange) =>
            weaponRange * (1 + profile.ProjectileExtraRangePercent / 100);

        private BallisticPoint HawkMuzzle(NavPoint position, double altitude, double heading, double pitch, double roll, int side) =>
            HawkWeaponGeometry.Muzzle(position, altitude, heading, pitch, roll, profile.HawkModelScale, side);

        private double HawkTravel(NavPoint position, double altitude, BallisticPoint muzzle)
        {
            var origin = new BallisticPoint(position.X, altitude + HawkBodyHeight / 2, position.Z);
            return ProjectileTravel(profile.HawkRange) - HawkRocketFlight.Length(HawkRocketFlight.Sub(muzzle, origin));
        }

        private bool HawkLineClear(Unit u, NavPoint from, double altitude, int target)
        {
            if (!Target(target, out var point, out _)) return false;
            var air = u.Air;
            double heading = air.Actor.Heading;
            double desired = point.Equals(from) ? heading : Math.Atan2(point.Z - from.Z, point.X - from.X);
            bool atFiringPose = from.Equals(air.Actor.Position) && altitude == air.Height &&
                Math.Abs(Angle(desired - heading)) <= profile.HawkAimTolerance;
            int side = u.BurstRemaining > 0 ? 1 : 0;
            var muzzle = HawkMuzzle(from, altitude, atFiringPose ? heading : desired,
                atFiringPose ? air.Pitch : 0, atFiringPose ? air.Roll : 0, side);
            return SpatialFireClear(u, muzzle, target, profile.HawkMissileRadius, HawkTravel(from, altitude, muzzle));
        }

        private bool ExplorerSpatialFireClear(Unit u, NavPoint from, int target)
        {
            if (ExplorerRocketEquipped(u))
            {
                if (!Target(target, out var point, out _)) return false;
                var end = new BallisticPoint(point.X, TargetHeight(target, point), point.Z);
                double desired = Math.Atan2(point.Z - from.Z, point.X - from.X);
                bool aligned = TryActor(u.Id, out var actor) && from.Equals(actor.Position) &&
                    (from.Equals(point) || Math.Abs(Angle(desired - u.Turret)) <= profile.ExplorerAimToleranceRad);
                var muzzle = ExplorerRocketMuzzle(u, from, end, aligned ? u.Turret : desired,
                    u.BurstRemaining == 0 ? 0 : 1, out double offset);
                return SpatialFireClear(u, muzzle, target, profile.HawkMissileRadius,
                    ProjectileTravel(ExplorerRocketRange(AirTarget(target))) - offset);
            }
            var origin = new BallisticPoint(from.X, GroundHeight(from) + DirectFireHeight, from.Z);
            return SpatialFireClear(u, origin, target, 0, ProjectileTravel(profile.ExplorerRange));
        }

        private bool SpatialFireClear(Unit u, BallisticPoint from, int target, double radius, double travel)
        {
            if (travel <= 0 || !Target(target, out var point, out _)) return false;
            var end = new BallisticPoint(point.X, TargetHeight(target, point), point.Z);
            double length = HawkRocketFlight.Length(HawkRocketFlight.Sub(end, from));
            bool reachesAimPoint = length <= travel;
            if (!reachesAimPoint) end = LerpAir(from, end, travel / length);

            int hit = 0;
            double first = double.PositiveInfinity;
            FindAirBodyContact(from, end, radius, u.Id, u.Owner, false, 0, u.Owner, ref hit, ref first);
            // A target can be hit at the edge of its body even when its aim point is beyond the flight budget.
            if (hit != target && (hit != 0 || !reachesAimPoint)) return false;

            double terrain = AirTerrainContactFraction(from, end, radius, first);
            return hit == target ? first < terrain : double.IsPositiveInfinity(terrain);
        }

        private bool HawkApproach(Unit u, int target, out NavPoint goal, Predicate<NavPoint> permit = null)
        {
            goal = default;
            if (!Target(target, out var point, out _)) return false;
            double best = double.PositiveInfinity;
            foreach (double range in SpatialApproachRanges(profile.HawkRange))
            {
                double boundary=profile.TypedCombat&&u.ExplicitTarget&&range==profile.HawkRange?range-1e-6:0;
                foreach (var candidate in PlayableUnitRules.AttackApproachCandidates(profile, u.Air.Actor.Position, point, range,boundary))
                {
                    double cost = Distance(u.Air.Actor.Position, candidate);
                    if (permit?.Invoke(candidate) == false || cost >= best || !AirInside(candidate) ||
                        !HawkLineClear(u, candidate, ClearHeight(candidate), target)) continue;
                    best = cost;
                    goal = candidate;
                }
                if (!double.IsPositiveInfinity(best)) return true;
            }
            return false;
        }

        private static System.Collections.Generic.IEnumerable<double> SpatialApproachRanges(double range)
        {
            yield return range;
            yield return range / 2;
        }
        private void AdvanceHawkCombat(Unit u,double dt,int respondingAttacker)
        {
            var air=u.Air;var self=air.Actor;bool defaultCombat=u.DefaultCombat!=null;
            u.Reload=Math.Max(0,u.Reload-dt);u.BurstDelay=Math.Max(0,u.BurstDelay-dt);u.Repath=Math.Max(0,u.Repath-dt);
            bool translating=Math.Abs(u.Velocity.X)>1e-5||Math.Abs(u.Velocity.Z)>1e-5;
            bool horizontal=translating||self.Moving&&!air.Departing||air.Yielding;
            bool turning=Math.Abs(air.YawVelocity)>profile.HawkPreparationYawSpeed;
            u.StoppedSeconds=translating?0:u.StoppedSeconds+dt;
            bool Valid(int id)=>VisibleTarget(u.Owner,id)&&Target(id,out var p,out _)&&Distance(self.Position,p)<=profile.HawkRange&&HawkLineClear(u,self.Position,air.Height,id);
            if(u.BurstRemaining>0&&(horizontal||turning||!Valid(u.BurstTarget)))InterruptBurst(u);
            if(RetireLostTargetOrder(u))return;
            if(u.Target!=0&&!VisibleTarget(u.Owner,u.Target))
            {if(u.BurstRemaining>0)InterruptBurst(u);u.Target=0;u.ExplicitTarget=false;if(u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack)u.CurrentOrder=null;}
            if(!defaultCombat&&!u.ExplicitTarget&&(!self.Moving||air.Departing||u.HasAttackMove)&&u.BurstRemaining==0)
                u.Target=respondingAttacker!=0?respondingAttacker:HawkTarget(u);
            if(!Target(u.Target,out var target,out _))
            {
                ContinueAttackMove(u,self);
                return;
            }
            double distance=Distance(self.Position,target);bool clear=distance<=profile.HawkRange&&HawkLineClear(u,self.Position,air.Height,u.Target);
            if(!clear)
            {
                if(u.HasAttackMove&&!u.ExplicitTarget){u.Target=0;ContinueAttackMove(u,self);}
                else if(u.ExplicitTarget&&!self.Held&&u.Repath<=0&&!air.Departing&&HawkApproach(u,u.Target,out var approach))
                {self.Goal=approach;self.Moving=true;self.Outcome=NavigationOutcome.Moving;air.Short=false;u.Repath=profile.AttackRepathSeconds;}
                return;
            }
            if(!self.Held&&!air.Departing&&(u.ExplicitTarget||u.HasAttackMove||defaultCombat)&&self.Moving)
            {self.Moving=false;self.Goal=self.Position;air.Short=false;return;}
            if(horizontal||turning||u.StoppedSeconds<HawkPreparation(u))return;
            double desired=distance<1e-9?self.Heading:Math.Atan2(target.Z-self.Position.Z,target.X-self.Position.X);
            u.Turret=self.Heading;
            if(Math.Abs(Angle(desired-self.Heading))>profile.HawkAimTolerance)return;
            if(u.BurstRemaining>0)
            {
                if(u.BurstDelay>1e-9)return;
                if(!Valid(u.BurstTarget)){InterruptBurst(u);return;}
                if(LaunchHawk(u,u.BurstTarget,1))u.Reload=u.HawkBurstReload;
                InterruptBurst(u);
            }
            else
            {
                if(u.Reload>1e-9||!LaunchHawk(u,u.Target,0))return;
                u.HawkBurstReload=PlayableUnitRules.HawkSalvoPause(profile);
                u.Reload=u.HawkBurstReload;
                u.BurstRemaining=1;u.BurstSize=2;u.BurstTarget=u.Target;u.BurstDelay=HawkSalvoDelay(u);u.BurstSequence++;
            }
        }
        private bool LaunchHawk(Unit u,int target,int side)
        {
            if(!Target(target,out var goal,out _))return false;
            var n=u.Air.Actor;
            var start=HawkMuzzle(n.Position,u.Air.Height,n.Heading,u.Air.Pitch,u.Air.Roll,side);
            var end=new BallisticPoint(goal.X,TargetHeight(target,goal),goal.Z);var direction=HawkRocketFlight.Sub(end,start);var normalized=HawkRocketFlight.Normal(direction);
            double lifetime = HawkTravel(n.Position, u.Air.Height, start) / profile.HawkMissileSpeed;
            if(lifetime<=0)return false;
            projectiles.Add(new Projectile{TermsRevision=profile.Revision,Id=nextProjectile++,Owner=u.Id,Target=target,Faction=u.Owner,Kind=PlayableEntityKind.Hawk,Warheads=Warheads(u),Damage=CapturedWeaponDamage(u.Owner,profile.HawkDamage),Radius=profile.HawkMissileRadius,Speed=profile.HawkMissileSpeed,Position=start.Ground,Height=start.Y,Spatial=true,DirectionX=normalized.X,DirectionY=normalized.Y,DirectionZ=normalized.Z,
                Hawk=new HawkRocketFlight(target,start,direction,profile.HawkMissileSpeed,0,lifetime)});
            RememberDefaultShot(u);Sound(PlayableSoundKind.Shot,n.Position,u.Kind,u.Owner,unitId:u.Id,altitude:u.Air.Height,shotSide:side);
            return true;
        }
        private void FireAirTracer(Unit u,NavPoint from,NavPoint target)
        {
            double height=GroundHeight(from)+DirectFireHeight;var start=new BallisticPoint(from.X,height,from.Z);var end=new BallisticPoint(target.X,TargetHeight(u.Target,target),target.Z);
            var velocity=units.TryGetValue(u.Target,out var victim)?victim.Velocity:default;double flight=HawkRocketFlight.Length(HawkRocketFlight.Sub(end,start))/profile.ExplorerProjectileSpeed;
            end=new BallisticPoint(end.X+velocity.X*flight,end.Y,end.Z+velocity.Z*flight);
            var direction=HawkRocketFlight.Normal(HawkRocketFlight.Sub(end,start));
            uint hash=unchecked((uint)(u.Id*73856093)^((uint)u.BurstSequence*19349663u)^((uint)(u.BurstSize-u.BurstRemaining)*83492791u));hash^=hash>>16;hash*=0x7feb352du;hash^=hash>>15;
            double spread=(hash/(double)uint.MaxValue*2-1)*u.BurstSpread*Math.PI/180;
            // Rotate spread in a stable perpendicular plane, including exactly vertical fire.
            var axis=Math.Abs(direction.Y)<.9?new BallisticPoint(0,1,0):new BallisticPoint(1,0,0);
            var tangent=HawkRocketFlight.Normal(HawkRocketFlight.Sub(axis,HawkRocketFlight.Scale(direction,HawkRocketFlight.Dot(axis,direction))));
            direction=HawkRocketFlight.Add(HawkRocketFlight.Scale(direction,Math.Cos(spread)),HawkRocketFlight.Scale(tangent,Math.Sin(spread)));
            double offset=profile.ExplorerMuzzleOffset;start=HawkRocketFlight.Add(start,HawkRocketFlight.Scale(direction,offset));
            projectiles.Add(new Projectile{TermsRevision=profile.Revision,Id=nextProjectile++,Owner=u.Id,Target=u.Target,Faction=u.Owner,Kind=u.Kind,DirectLaunchTick=Tick,DirectBarrel=(u.BurstSize-u.BurstRemaining)%2,
                Damage=CapturedWeaponDamage(u.Owner,profile.ExplorerDamage),Radius=0,Speed=profile.ExplorerProjectileSpeed,Position=start.Ground,Height=start.Y,Spatial=true,DirectionX=direction.X,DirectionY=direction.Y,DirectionZ=direction.Z,
                Remaining=Math.Max(0,ProjectileTravel(profile.ExplorerRange)-offset)});
            RememberDefaultShot(u);Sound(PlayableSoundKind.Shot,from,u.Kind,u.Owner,unitId:u.Id);
        }
        private bool AdvanceAirProjectile(Projectile p,double dt)
        {
            var from=new BallisticPoint(p.Position.X,p.Height,p.Position.Z);var before=p.Hawk;BallisticPoint to;double move=0;
            BallisticPoint oldDirection=default;double oldLife=0;
            if(before!=null)
            {
                oldDirection=before.Direction;oldLife=before.RemainingLife;
                BallisticPoint? target=before.TurnSpeed>0&&VisibleTarget(p.Faction,p.Target)&&Target(p.Target,out var point,out _)?new BallisticPoint(point.X,TargetHeight(p.Target,point),point.Z):(BallisticPoint?)null;
                var velocity=default(BallisticPoint);
                if(target.HasValue&&p.Kind==PlayableEntityKind.Hawk&&units.TryGetValue(p.Target,out var victim))
                {
                    double vertical=dt>0&&victim.Air!=null?(victim.Air.Height-victim.Air.PreviousHeight)/dt:0;
                    velocity=new BallisticPoint(victim.Velocity.X,vertical,victim.Velocity.Z);
                }
                before.Advance(dt,target,velocity,turnOnlyWhileReceding:p.Kind==PlayableEntityKind.Hawk);to=before.Position;
            }
            else{move=Math.Min(p.Speed*dt,p.Remaining);to=new BallisticPoint(from.X+p.DirectionX*move,from.Y+p.DirectionY*move,from.Z+p.DirectionZ*move);}
            if(p.Kind==PlayableEntityKind.Leviathan)return AdvanceCruiserShell(p,from,to,move);
            if(AirContact(from,to,p.Radius,p.Owner,null,true,out int hit,out var contact,out _,p.Target,p.Faction))
            {
                units.TryGetValue(hit,out var unit);
                double healthBefore=unit?.Health??0;
                bool hostile=unit!=null?Hostile(unit.Owner,p.Faction):
                    buildings.TryGetValue(hit,out var building)&&Hostile(building.Owner,p.Faction);
                if((hostile||wrecks.ContainsKey(hit))&&!TryDamageWithOwner(hit,ProjectileDamage(p,hit,p.Damage),p.Owner,p.Faction,incoming:new NavPoint(to.X-from.X,to.Z-from.Z)))
                {if(before!=null)p.Hawk=HawkRocketFlight.Restore(p.Target,from,oldDirection,before.Speed,before.TurnSpeed,oldLife);return false;}
                if (hit == 0 && p.Hawk != null) MarkGround(BattleMarkKind.Rocket, contact.Ground, .42,
                    Math.Atan2(to.Z-from.Z,to.X-from.X), contact.Y);
                bool damagedUnit=unit!=null&&unit.Health<healthBefore;
                var fact=new PlayableDirectContact(p.Id,hit,from,contact,rocket:p.Hawk!=null,damagedUnit:damagedUnit);
                PublishSound(new PlayableSoundEvent(++nextSoundEvent,Tick,PlayableSoundKind.Impact,contact.Ground,p.Kind,buildings.ContainsKey(hit),contact:fact),null);return true;
            }
            p.Position=to.Ground;p.Height=to.Y;
            if(before!=null){p.DirectionX=before.Direction.X;p.DirectionY=before.Direction.Y;p.DirectionZ=before.Direction.Z;return before.RemainingLife<=0;}
            p.Remaining-=move;return p.Remaining<=0;
        }
        // Earliest contact wins: a wall behind a unit cannot consume its hit. Motion is
        // relative to the same authority step, never a renderer collider or target teleport.
        private bool AirContact(BallisticPoint from,BallisticPoint to,double radius,int source,PlayableOwner? observer,bool moving,out int hit,out BallisticPoint point,out double fraction,int explicitWreck=0,PlayableOwner? firingOwner=null,bool groundOnly=false)
        {
            hit=0;point=to;
            fraction=AirTerrainContactFraction(from,to,radius);
            FindAirBodyContact(from,to,radius,source,observer,moving,explicitWreck,firingOwner,ref hit,ref fraction,groundOnly);
            if(double.IsPositiveInfinity(fraction))return false;
            point=LerpAir(from,to,fraction);
            if(buildings.TryGetValue(hit,out var contactedBuilding))point=BuildingCombat(contactedBuilding).Closest(point);
            return true;
        }

        private double AirTerrainContactFraction(BallisticPoint from,BallisticPoint to,double radius,double? compareFraction=null)
        {
            var solids=SolidObstacles();
            bool Clear(BallisticPoint end)=>PlayableBallistics.SupportLineClear(from,end,radius,solids,profile.BallisticWallHeight,profile.AuthoredMap);
            if(Clear(to))return double.PositiveInfinity;

            double low=0,high=1;
            // Flight needs the exact 40-step fraction. For aim, every possible
            // remaining result compares the same once the bracket excludes the body.
            for(int i=0;i<40;i++)
            {
                if(compareFraction is double body&&(body<low||body>=high))break;
                double mid=(low+high)/2;
                if(Clear(LerpAir(from,to,mid)))low=mid;else high=mid;
            }
            return high;
        }

        private void FindAirBodyContact(BallisticPoint from,BallisticPoint to,double radius,int source,
            PlayableOwner? observer,bool moving,int explicitWreck,PlayableOwner? firingOwner,ref int hit,ref double fraction,bool groundOnly=false)
        {
            foreach(var u in units.Values)
            {
                if((groundOnly&&u.Air!=null)||u.Id==source||firingOwner.HasValue&&!Hostile(u.Owner,firingOwner.Value)||!TryActor(u.Id,out var n)||observer.HasValue&&u.Owner!=observer&&!Vision(observer.Value).IsVisible(n.Position))continue;
                double bodyHeight=u.Air!=null?PlayableUnitRules.AircraftBodyHeight(profile,u.Kind):2*PlayableUnitRules.Radius(profile,u.Kind);
                double y=u.Air?.Height??GroundHeight(n),oldY=moving?(u.Air?.PreviousHeight??GroundHeight(u.PreviousPosition)):y;
                var previous=moving?u.PreviousPosition:n.Position;double r=PlayableUnitRules.Radius(profile,u.Kind)+radius,vertical=bodyHeight/2+radius,scale=r/vertical;
                var a=new BallisticPoint(from.X,from.Y*scale,from.Z);var b=new BallisticPoint(to.X,to.Y*scale,to.Z);
                var c=new BallisticPoint(previous.X,(oldY+bodyHeight/2)*scale,previous.Z);var d=new BallisticPoint(n.Position.X,(y+bodyHeight/2)*scale,n.Position.Z);
                if(HawkRocketFlight.Contact(a,b,c,d,r,out double t)&&t<fraction){fraction=t;hit=u.Id;}
            }
            var segment=new BuildingCombatSegment(from,to,radius);
            foreach(var b in buildings.Values)
            {
                if(b.Id==source||b.Phase==ConstructionPhase.Pending||firingOwner.HasValue&&!Hostile(b.Owner,firingOwner.Value)||observer.HasValue&&b.Owner!=observer&&!Vision(observer.Value).IsVisible(b.Position))continue;
                BuildingSegment(b,segment,out double t);
                if(t<fraction){fraction=t;hit=b.Id;}
            }
            if(wrecks.TryGetValue(explicitWreck,out var wreck)&&wreck.Blocks(Tick)){double t=AirCylinderContact(from,to,wreck.Position,wreck.Radius+radius,GroundHeight(wreck.Position),GroundHeight(wreck.Position)+Math.Max(DirectFireHeight*2,wreck.Radius*2));if(t<fraction){fraction=t;hit=wreck.Id;}}
        }
        private static BallisticPoint LerpAir(BallisticPoint a,BallisticPoint b,double t)=>new BallisticPoint(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t,a.Z+(b.Z-a.Z)*t);
        private static double AirCylinderContact(BallisticPoint a,BallisticPoint b,NavPoint center,double radius,double bottom,double top)
        {
            double dx=b.X-a.X,dz=b.Z-a.Z,x=a.X-center.X,z=a.Z-center.Z,aa=dx*dx+dz*dz,bb=2*(x*dx+z*dz),cc=x*x+z*z-radius*radius,enter=0,exit=1;
            if(aa<1e-18){if(cc>0)return double.PositiveInfinity;}
            else{double discriminant=bb*bb-4*aa*cc;if(discriminant<0)return double.PositiveInfinity;enter=Math.Max(0,(-bb-Math.Sqrt(discriminant))/(2*aa));exit=Math.Min(1,(-bb+Math.Sqrt(discriminant))/(2*aa));}
            double dy=b.Y-a.Y;if(Math.Abs(dy)<1e-18){if(a.Y<bottom||a.Y>top)return double.PositiveInfinity;}
            else{double t1=(bottom-a.Y)/dy,t2=(top-a.Y)/dy;enter=Math.Max(enter,Math.Min(t1,t2));exit=Math.Min(exit,Math.Max(t1,t2));}
            return enter<=exit?enter:double.PositiveInfinity;
        }
    }
}
