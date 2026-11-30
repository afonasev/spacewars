using System;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private LeviathanSweep? SweepPose(Unit u,PlayableOwner? observer)
        {
            if(u.Kind!=PlayableEntityKind.Leviathan||u.BurstRemaining==0||
                observer.HasValue&&observer.Value!=u.Owner&&!Vision(observer.Value).IsVisible(u.SweepCenter))return null;
            int next=LeviathanSweep.Pairs-u.BurstRemaining;
            double phase=next==0?0:next-Math.Min(1,u.BurstDelay/profile.LeviathanInterval);
            return new LeviathanSweep(u.SweepCenter,u.SweepHeading,phase);
        }

        private int CruiserTarget(Unit u)
        {
            var origin=u.Air.Actor.Position;
            var bodies=BallisticBodies(u.Owner).Where(b=>!AirTarget(b.Id)).ToArray();
            int best=0,bestHits=-1;bool bestSafe=false;double bestDistance=double.PositiveInfinity;
            foreach(var candidate in bodies)
            {
                if(!Hostile(u.Owner,candidate.Owner)||!VisibleTarget(u.Owner,candidate.Id))continue;
                double distance=Distance(origin,candidate.Position);
                if(distance>profile.LeviathanRange)continue;
                var heading=Math.Atan2(candidate.Position.Z-origin.Z,candidate.Position.X-origin.X);
                int hits=0;bool safe=true;
                // Test the actual impact points. A friendly in front of the strip can intercept the shot.
                var sweep=new LeviathanSweep(candidate.Position,heading,0);
                var contacts=new System.Collections.Generic.List<BallisticPoint>(8);
                for(int side=0;side<2;side++)
                for(int pair=0;pair<LeviathanSweep.Pairs;pair++)
                {
                    var mount=sweep.Offset(origin,LeviathanSweep.MountForward,(side==0?1:-1)*LeviathanSweep.MountSide);
                    var aim=sweep.Aim(profile.LeviathanWidth,side,pair);
                    var endpoint=new BallisticPoint(aim.X,GroundHeight(aim)+.03,aim.Z);
                    AirContact(new BallisticPoint(mount.X,u.Air.Height+LeviathanSweep.MountHeight,mount.Z),endpoint,.035,u.Id,u.Owner,false,
                        out int first,out var impact,out _,groundOnly:true);
                    if(first!=0&&bodies.Any(body=>body.Id==first&&!Hostile(u.Owner,body.Owner)))safe=false;
                    contacts.Add(impact);
                }
                foreach(var body in bodies)
                {
                    if(!contacts.Any(at=>Distance(body.Position,at.Ground)<=profile.LeviathanBlast+body.Radius&&
                        at.Y+profile.LeviathanBlast>=body.BaseHeight&&at.Y-profile.LeviathanBlast<=body.BaseHeight+body.Height))continue;
                    if(Hostile(u.Owner,body.Owner))hits++;else safe=false;
                }
                if(best!=0&&(bestSafe&&!safe||bestSafe==safe&&(hits<bestHits||hits==bestHits&&distance>=bestDistance)))continue;
                best=candidate.Id;bestSafe=safe;bestHits=hits;bestDistance=distance;
            }
            return best;
        }

        private void AdvanceLeviathan(Unit u,double dt)
        {
            var actor=u.Air.Actor;
            u.Reload=Math.Max(0,u.Reload-dt);
            if(u.BurstRemaining>0)
            {
                if(actor.Moving||u.Air.Yielding){InterruptBurst(u);return;}
                u.BurstDelay-=dt;
                if(u.BurstDelay>1e-8)return;
                int pair=LeviathanSweep.Pairs-u.BurstRemaining;
                for(int side=0;side<2;side++)LaunchCruiserShell(u,pair,side);
                u.BurstRemaining--;
                u.BurstDelay=profile.LeviathanInterval;
                if(u.BurstRemaining==0)u.Reload=profile.LeviathanReload;
                return;
            }
            if(u.Air.Departing||u.Air.Yielding)return;
            if(u.ExplicitTarget&&(AirTarget(u.Target)||!VisibleTarget(u.Owner,u.Target)||!Target(u.Target,out _,out _)))
            {u.Target=0;u.ExplicitTarget=false;u.CurrentOrder=null;}
            if(!u.ExplicitTarget)
            {
                if(actor.Moving&&!u.HasAttackMove)return;
                u.Repath=Math.Max(0,u.Repath-dt);
                if(u.Repath<=0||u.Target!=0&&!VisibleTarget(u.Owner,u.Target))
                {
                    u.Target=CruiserTarget(u);
                    u.Repath=profile.AttackRepathSeconds;
                }
            }
            if(!Target(u.Target,out var target,out _)){ContinueAttackMove(u,actor);return;}
            double distance=Distance(actor.Position,target);
            if(distance>profile.LeviathanRange)
            {
                if(u.ExplicitTarget&&!actor.Held)
                {
                    double stop=(profile.TypedCombat?profile.LeviathanRange-1e-6:profile.LeviathanRange*profile.AttackApproachRangeRatio)/distance;
                    actor.Goal=new NavPoint(target.X+(actor.Position.X-target.X)*stop,target.Z+(actor.Position.Z-target.Z)*stop);
                    actor.Moving=true;actor.Outcome=NavigationOutcome.Moving;u.Air.Short=false;
                }
                return;
            }
            if(actor.Moving){actor.Moving=false;actor.Goal=actor.Position;u.Air.Short=false;return;}
            double heading=Math.Atan2(target.Z-actor.Position.Z,target.X-actor.Position.X);
            if(u.Reload>1e-8||Distance(default,u.Velocity)>.02||Math.Abs(Angle(heading-actor.Heading))>profile.HawkAimTolerance)return;
            u.SweepCenter=target;u.SweepHeading=actor.Heading;u.BurstSize=u.BurstRemaining=LeviathanSweep.Pairs;u.BurstDelay=profile.LeviathanPreparation;
        }

        private void LaunchCruiserShell(Unit u,int pair,int side)
        {
            var sweep=new LeviathanSweep(u.SweepCenter,u.SweepHeading,pair);
            var aim=sweep.Aim(profile.LeviathanWidth,side,pair);
            var mount=sweep.Offset(u.Air.Actor.Position,LeviathanSweep.MountForward,(side==0?1:-1)*LeviathanSweep.MountSide);
            var pivot=new BallisticPoint(mount.X,u.Air.Height+LeviathanSweep.MountHeight,mount.Z);
            var end=new BallisticPoint(aim.X,GroundHeight(aim)+.03,aim.Z);
            var offset=HawkRocketFlight.Sub(end,pivot);
            var direction=HawkRocketFlight.Normal(offset);
            var start=HawkRocketFlight.Add(pivot,HawkRocketFlight.Scale(direction,LeviathanSweep.BarrelLength));
            projectiles.Add(new Projectile{Id=nextProjectile++,Owner=u.Id,Faction=u.Owner,Kind=u.Kind,TermsRevision=profile.Revision,
                Position=start.Ground,Height=start.Y,Spatial=true,DirectionX=direction.X,DirectionY=direction.Y,DirectionZ=direction.Z,
                Remaining=Math.Max(.01,HawkRocketFlight.Length(offset)-LeviathanSweep.BarrelLength),Speed=profile.LeviathanShellSpeed,
                Damage=CapturedWeaponDamage(u.Owner,profile.LeviathanDamage),Radius=.035,DirectBarrel=side,DirectLaunchTick=Tick});
            Sound(PlayableSoundKind.Shot,start.Ground,u.Kind,u.Owner,unitId:u.Id,altitude:start.Y,shotSide:side);
        }
        private bool AdvanceCruiserShell(Projectile shell,BallisticPoint from,BallisticPoint to,double step)
        {
            bool hit=AirContact(from,to,shell.Radius,shell.Owner,null,true,out var body,out var point,out _,groundOnly:true);
            if(hit||step>=shell.Remaining)
                return ResolveShellBlast(shell,point,body,buildings.ContainsKey(body),Terms(shell.TermsRevision).LeviathanBlast,shell.Damage,from,BallisticBodies().Where(b=>!AirTarget(b.Id)).ToArray(),SolidObstacles());
            shell.Position=to.Ground;shell.Height=to.Y;shell.Remaining-=step;return false;
        }
    }
}
