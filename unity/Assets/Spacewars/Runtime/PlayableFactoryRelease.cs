using System;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private readonly System.Collections.Generic.Dictionary<(int Factory,PlayableEntityKind Kind),
            (bool Clear,NavPoint Exit,double Length)> movementRollouts = new();
        private bool observingMovementRollouts;

        private void StepGroundNavigation(double dt)
        {
            observingMovementRollouts=true;
            try { navigation.Step(dt); }
            finally
            {
                observingMovementRollouts=false;
                movementRollouts.Clear();
            }
        }

        private bool TryGroundProductionRollout(Building factory,PlayableEntityKind kind,double radius,
            out NavPoint exit,out double length)
        {
            if(!observingMovementRollouts)
                return TryFactoryRollout(factory,kind,radius,out exit,out length);

            // The navigation step runs before economy changes the building,
            // order or rollout. Only reuse the immutable geometry result.
            // Apron occupancy, parking and movement are still queried per unit.
            var key=(factory.Id,kind);
            if(!movementRollouts.TryGetValue(key,out var rollout))
            {
                bool clear=TryFactoryRollout(factory,kind,radius,out exit,out length);
                rollout=(clear,exit,length);
                movementRollouts.Add(key,rollout);
            }
            exit=rollout.Exit;
            length=rollout.Length;
            return rollout.Clear;
        }

        private NavPoint? GroundProductionEscape(NavUnit actor)
        {
            if(!units.TryGetValue(actor.Id,out var unit)||Materializing(unit)||Frozen(unit))return null;
            bool availableForParking=!actor.Moving&&!actor.Held&&unit.CurrentOrder==null&&unit.Target==0;
            foreach(var b in buildings.Values)
            {
                if(b.Kind!=PlayableBuildingKind.Factory||!b.Ready||b.Sale!=null)continue;
                var order=b.Orders.Count>0?b.Orders[0]:null;
                bool releaseReady=order!=null&&order.Active&&!order.IsUpgrade&&order.Remaining<=0&&
                    b.LaunchPhase!=FactoryReleaseRules.Closing;
                // Continue spacing the idle apron after release, including a
                // single unit whose factory has no next order.
                bool friendlyIdle=availableForParking&&actor.Team==TeamOf(b.Owner);
                if(!releaseReady&&(!friendlyIdle||b.LaunchedId==0||actor.Outcome==NavigationOutcome.Arrived))continue;
                var kind=releaseReady?order.Kind:units.TryGetValue(b.LaunchedId,out var last)?last.Kind:PlayableEntityKind.Tank;
                double apron=profile.DefaultRallyDistance;
                if(!releaseReady&&Distance(actor.Position,b.Position)>2*apron+FactoryReleaseRules.ExitDistance(profile,kind))continue;
                double unitRadius=PlayableUnitRules.Radius(profile,kind);
                if(!TryGroundProductionRollout(b,kind,unitRadius,out var exit,out double length))continue;
                double radius=actor.Radius+unitRadius+profile.FactoryAssemblyGap;
                bool inCorridor=SegmentDistance(actor.Position,b.Position,exit)<radius;
                if(!inCorridor)
                {
                    if(!friendlyIdle)continue;
                    double x=actor.Position.X-exit.X,z=actor.Position.Z-exit.Z;
                    double along=x*Math.Cos(b.Heading)+z*Math.Sin(b.Heading);
                    double reach=releaseReady?apron:2*apron;
                    if(along<-length||x*x+z*z>reach*reach)continue;
                    if(!releaseReady&&b.LaunchedId!=actor.Id&&!NeedsFactorySpacing(actor))continue;
                }
                // During quiet parking, let ordered traffic use the narrow apron
                // first. Imminent production can still clear an occupied gate.
                if(!releaseReady&&FactoryApronHasTraffic(exit,apron))continue;
                var parking=FactoryClearanceTarget(b,actor,exit,length,radius,friendlyIdle,allowChain:releaseReady);
                if(parking.HasValue)
                {
                    var delta=new NavPoint(parking.Value.X-actor.Position.X,parking.Value.Z-actor.Position.Z);
                    if(!inCorridor&&delta.X*delta.X+delta.Z*delta.Z<=profile.Navigation.ArrivalTolerance*profile.Navigation.ArrivalTolerance)continue;
                    return delta;
                }
                // An ordered unit can still use its route around a tight passage.
                if(!releaseReady||!inCorridor||actor.Moving)continue;
                var away=new NavPoint(actor.Position.X-b.Position.X,actor.Position.Z-b.Position.Z);
                return away.Equals(default(NavPoint))?new NavPoint(Math.Cos(b.Heading),Math.Sin(b.Heading)):away;
            }
            return null;
        }
        private bool NeedsFactorySpacing(NavUnit actor)
        {
            foreach(var peer in navigation.Crowd.Units)
            {
                if(peer.Id==actor.Id)continue;
                double gap=actor.Radius+peer.Radius+profile.FactoryAssemblyGap;
                if(Distance(actor.Position,peer.Position)<gap-1e-8)return true;
            }
            return false;
        }
        private bool FactoryApronHasTraffic(NavPoint exit,double radius)
        {
            foreach(var peer in navigation.Crowd.Units)
                if(peer.Moving&&Distance(peer.Position,exit)<=radius)return true;
            return false;
        }
        private NavPoint? FactoryClearanceTarget(Building b,NavUnit actor,NavPoint exit,double length,double corridorRadius,bool compact,bool allowChain)
        {
            // Derive parking from today's occupancy so it never replaces orders
            // or adds transient destinations that have to survive a save.
            double largest=Math.Max(profile.TankCollisionRadius,Math.Max(profile.ExplorerCollisionRadius,profile.ShkvalCollisionRadius));
            double tolerance=profile.Navigation.ArrivalTolerance;
            double spacing=Math.Max(2*Math.Max(largest,actor.Radius)+profile.FactoryAssemblyGap+2*tolerance,
                corridorRadius+tolerance);
            double forwardX=Math.Cos(b.Heading),forwardZ=Math.Sin(b.Heading);
            int extent=(int)Math.Ceiling(Math.Sqrt(navigation.Crowd.Units.Count+1));
            int rearRows=compact?Math.Min(extent,(int)Math.Floor(length/spacing)):0;
            NavPoint? best=null;double bestCost=double.PositiveInfinity;
            int preferredSide=(actor.Id&1)==0?1:-1;
            for(int row=-rearRows;row<=extent;row++)for(int column=0;column<=extent;column++)for(int side=0;side<(column==0?1:2);side++)
            {
                if(row<=0&&column==0)continue;
                int signedColumn=column*(side==0?preferredSide:-preferredSide);
                var target=new NavPoint(exit.X+forwardX*row*spacing-forwardZ*signedColumn*spacing,
                    exit.Z+forwardZ*row*spacing+forwardX*signedColumn*spacing);
                // Prefer a compact apron and park off the centerline when an
                // equally close side cell is open. Forward cells still let a
                // unit reach free space beyond a narrow exit.
                double compactness=compact?spacing*spacing*(row*row+column*column+(column==0?1:0)):0;
                Consider(target,compactness);
            }

            // In a dense apron a free gap can lie between the lattice cells.
            // Sample space around the idle unit before leaving it in the crowd.
            if(!best.HasValue&&!allowChain)
            {
                int directions=profile.Navigation.CrowdHeadingIntervals;
                for(int sample=0;sample<directions;sample++)
                {
                    double angle=b.Heading+sample*2*Math.PI/directions;
                    var target=new NavPoint(actor.Position.X+Math.Cos(angle)*spacing/2,
                        actor.Position.Z+Math.Sin(angle)*spacing/2);
                    double distance=Distance(target,exit);
                    Consider(target,distance*distance);
                }
            }
            return best;

            void Consider(NavPoint target,double compactness)
            {
                double x=target.X-actor.Position.X,z=target.Z-actor.Position.Z;
                double cost=x*x+z*z+compactness;
                if(cost>=bestCost||!Geometry.SegmentFree(actor.Position,target,actor.Radius)||
                    compact&&(SegmentDistance(target,b.Position,exit)<corridorRadius+tolerance||
                        !navigation.Crowd.Traverse(actor.Location,target,actor.Radius,out _)))return;
                foreach(var peer in navigation.Crowd.Units)
                {
                    if(peer.Id==actor.Id)continue;
                    double gap=actor.Radius+peer.Radius+profile.FactoryAssemblyGap+tolerance;
                    double px=peer.Position.X-target.X,pz=peer.Position.Z-target.Z;
                    if(px*px+pz*pz<gap*gap||!allowChain&&
                        SegmentDistance(peer.Position,actor.Position,target)<actor.Radius+peer.Radius-1e-8)return;
                }
                best=target;bestCost=cost;
            }
        }
        private bool TryFactoryRollout(Building b,PlayableEntityKind kind,double radius,out NavPoint exit,out double length)
        {
            double preferred=FactoryReleaseRules.ExitDistance(profile,kind);
            length=preferred;
            exit=FactoryReleaseRules.Exit(profile,b.Position,b.Heading,kind);
            // Active releases from older saves can still face their original
            // radial heading. Finish them using their original rollout.
            if(b.Heading!=TerritoryRules.BuildingHeading)
                return Geometry.IsFree(exit,radius)&&navigation.Crowd.Locate(exit,radius,out _);

            // The façade faces south. Check the swept strip from the point
            // where the entire hull clears both the gate and the foundation.
            const double contactTolerance=1e-6;
            double clear=Math.Max(FactoryReleaseRules.GateClearanceDistance(profile,kind),
                BuildingRadius(b.Kind)+radius+contactTolerance);
            var first=new NavPoint(b.Position.X,b.Position.Z-clear);
            if(!Geometry.IsFree(first,radius)||!navigation.Crowd.Locate(first,radius,out var location))return false;
            if(preferred>=clear&&Geometry.SegmentFree(first,exit,radius)&&navigation.Crowd.Traverse(location,exit,radius,out _))
                return true;

            // Stop as soon as the hull is clear when the apron is too short.
            // Never rewind an already visible rollout if an obstacle appears.
            if(b.LaunchPhase==FactoryReleaseRules.Driving&&b.LaunchTime>clear/profile.FactoryRolloutSpeed)return false;
            exit=first;
            length=clear;
            return true;
        }

        private bool FactoryCorridorFree(Building b,PlayableEntityKind kind,out NavPoint exit,out double length)
            =>FactoryCorridorFree(b,kind,out exit,out length,out _,measureObstruction:false);

        private bool FactoryCorridorFree(Building b,PlayableEntityKind kind,out NavPoint exit,out double length,
            out double obstruction,bool measureObstruction)
        {
            obstruction=double.PositiveInfinity;
            double radius=PlayableUnitRules.Radius(profile,kind);
            if(!TryFactoryRollout(b,kind,radius,out exit,out length))return false;
            double dx=Math.Cos(b.Heading),dz=Math.Sin(b.Heading);
            // The factory footprint owns the inside of the bay. Observe all current
            // ground occupants along the outward corridor. Normal movement clears
            // production pressure before this readiness check; never spawn overlaps.
            double overlap=0;
            foreach(var actor in navigation.Crowd.Units)
            {
                double x=actor.Position.X-b.Position.X,z=actor.Position.Z-b.Position.Z;
                double along=Math.Max(0,Math.Min(length,x*dx+z*dz));
                double sx=x-along*dx,sz=z-along*dz,r=actor.Radius+radius+profile.FactoryAssemblyGap;
                double distanceSquared=sx*sx+sz*sz;
                if(distanceSquared>=r*r)continue;
                if(!measureObstruction)return false;
                overlap=Math.Max(overlap,r-Math.Sqrt(distanceSquared));
            }
            if(overlap>0){obstruction=overlap;return false;}
            if(!navigation.Crowd.CanPlace(exit,radius))return false;
            obstruction=0;
            return true;
        }
        private void AdvanceFactoryRelease(Building b,double dt)
        {
            if(b.LaunchPhase==FactoryReleaseRules.Closing)
            {
                b.LaunchTime+=dt;
                if(b.LaunchTime>=profile.FactoryGateSeconds){b.LaunchPhase=0;b.LaunchTime=0;b.Heading=TerritoryRules.BuildingHeading;}
                return;
            }
            if(b.Orders.Count==0){b.LaunchPhase=FactoryReleaseRules.Closing;b.LaunchTime=0;return;}
            var order=b.Orders[0];
            if(b.LaunchPhase==0)
            {
                if(!FactoryCorridorFree(b,order.Kind,out _,out _))return;
                b.LaunchPhase=FactoryReleaseRules.Opening;b.LaunchTime=0;
            }
            if(b.LaunchPhase==FactoryReleaseRules.Opening)
            {
                b.LaunchTime+=dt;
                if(b.LaunchTime>=profile.FactoryGateSeconds){b.LaunchPhase=FactoryReleaseRules.Driving;b.LaunchTime=0;}
                return;
            }
            if(!FactoryCorridorFree(b,order.Kind,out var exit,out var length))return;
            double duration=length/profile.FactoryRolloutSpeed;
            b.LaunchTime=Math.Min(duration,b.LaunchTime+dt);
            if(b.LaunchTime<duration)return;
            int id;
            try{id=SpawnUnit(exit,b.Owner,order.Kind);}catch(NavigationRetentionBudget.CapacityRefused){return;}
            catch(NavigationCommandRefused refused)when(refused.Reason==NavigationCommandRefused.Cause.ReadsetChanged){return;}
            navigation.Crowd.TryGet(id,out var actor);actor.Heading=b.Heading;units[id].Turret=b.Heading;
            // Single owner-thread boundary: the same new Unit now participates in
            // commands, target selection, direct/AoE damage and weapons.
            CompleteProducedAt(id,b.HasRally?(NavPoint?)b.Rally:null,b.Owner,order.Kind,RallySurface(b));
            Sound(PlayableSoundKind.ProductionComplete,b.Position,order.Kind,b.Owner,true,notificationPoint:exit);
            b.Orders.RemoveAt(0);b.LaunchedId=id;b.LaunchPhase=FactoryReleaseRules.Closing;b.LaunchTime=0;
        }
        private PlayableEntityKind? FactoryStagedKind(Building b)=>b.Kind==PlayableBuildingKind.Factory&&b.LaunchPhase>0&&b.LaunchPhase<FactoryReleaseRules.Closing&&b.Orders.Count>0?(PlayableEntityKind?)b.Orders[0].Kind:null;
        private bool FactoryStagedUpgraded(Building b)=>FactoryStagedKind(b) is PlayableEntityKind kind&&UnitUpgraded(new Unit{Kind=kind,Owner=b.Owner});
    }
}
