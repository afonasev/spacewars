using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private sealed class Rocket
        {
            public BallisticFlight Flight;public BallisticContact Predicted;
            public ShkvalLaunchSnapshot Launch;
            public bool BuildingTarget; // Observation established at launch; retained through target loss/destruction.
            public double DirectDamage;
            public bool UsesBlastUpgrade; // Absent on already-launched pre-upgrade-radius snapshots.
            public double Elapsed,Radius,BlastRadius,MarkerStartRadius,MarkerOpacity,BuildingHeight;
        }
        private void WriteShkvalBlastTerms(BinaryWriter w)
        {
            w.Write(0x53425231);w.Write(termProfiles.Count);
            foreach(var pair in termProfiles.OrderBy(x=>x.Key)){w.Write(pair.Key);WorldWire.Number(w,pair.Value.ShkvalBaseBlastRadiusMultiplier);}
            var rockets=projectiles.Where(p=>p.Rocket!=null).ToArray();w.Write(rockets.Length);
            foreach(var p in rockets){w.Write(p.Id);w.Write(p.Rocket.UsesBlastUpgrade);}
        }
        private void ReadShkvalBlastTerms(BinaryReader r)
        {
            // Older in-flight rockets retain the full stored radius, never receive the reduction retroactively.
            if(r.BaseStream.Position==r.BaseStream.Length)return;
            if(r.ReadInt32()!=0x53425231||r.ReadInt32()!=termProfiles.Count)throw new ArgumentException("Invalid Shkval blast terms.");
            var seen=new HashSet<int>();
            for(int i=0;i<termProfiles.Count;i++){
                int revision=r.ReadInt32();double multiplier=WorldWire.Number(r);
                if(!seen.Add(revision)||!termProfiles.TryGetValue(revision,out var term))throw new ArgumentException("Invalid Shkval blast revision.");
                var data=term.CopyData();data.shkvalBaseBlastRadiusMultiplier=multiplier;var bound=PlayableProfile.Create(data,profile.AuthoredMap,term.DisplayName);
                if(revision==profile.Revision&&multiplier!=profile.ShkvalBaseBlastRadiusMultiplier)throw new ArgumentException("Shkval blast binding mismatch.");
                termProfiles[revision]=revision==profile.Revision?profile:bound;
            }
            int count=r.ReadInt32();if(count!=projectiles.Count(p=>p.Rocket!=null))throw new ArgumentException("Invalid Shkval blast count.");seen.Clear();
            for(int i=0;i<count;i++){
                int id=r.ReadInt32();bool enabled=WorldWire.Boolean(r);var p=projectiles.SingleOrDefault(x=>x.Id==id);
                if(!seen.Add(id)||p?.Rocket==null)throw new ArgumentException("Invalid Shkval blast binding.");p.Rocket.UsesBlastUpgrade=enabled;
            }
        }
        private void WriteShkvalDamage(BinaryWriter w)
        {
            w.Write(0x53484431);w.Write(termProfiles.Count);
            foreach(var pair in termProfiles.OrderBy(x=>x.Key)){w.Write(pair.Key);w.Write(pair.Value.ShkvalDirectHitDamage);}
            var rockets=projectiles.Where(p=>p.Rocket!=null).ToArray();w.Write(rockets.Length);
            foreach(var p in rockets){w.Write(p.Id);WorldWire.Number(w,p.Rocket.DirectDamage);}
        }
        private void ReadShkvalDamage(BinaryReader r)
        {
            if(r.BaseStream.Position==r.BaseStream.Length)return;
            if(r.ReadInt32()!=0x53484431||r.ReadInt32()!=termProfiles.Count)throw new ArgumentException("Invalid Shkval damage terms.");
            var seen=new HashSet<int>();
            for(int i=0;i<termProfiles.Count;i++){
                int revision=r.ReadInt32(),damage=r.ReadInt32();
                if(!seen.Add(revision)||!termProfiles.TryGetValue(revision,out var term))throw new ArgumentException("Invalid Shkval damage revision.");
                var data=term.CopyData();data.shkvalDirectHitDamage=damage;var bound=PlayableProfile.Create(data,profile.AuthoredMap,term.DisplayName);
                if(revision==profile.Revision&&damage!=profile.ShkvalDirectHitDamage)throw new ArgumentException("Shkval damage binding mismatch.");
                termProfiles[revision]=revision==profile.Revision?profile:bound;
            }
            int count=r.ReadInt32();if(count!=projectiles.Count(p=>p.Rocket!=null))throw new ArgumentException("Invalid Shkval damage count.");seen.Clear();
            for(int i=0;i<count;i++){
                int id=r.ReadInt32();double damage=WorldWire.Number(r);var p=projectiles.SingleOrDefault(x=>x.Id==id);
                if(!seen.Add(id)||p?.Rocket==null||damage<0)throw new ArgumentException("Invalid Shkval direct damage.");p.Rocket.DirectDamage=damage;
            }
        }
        private void WriteShkvalLaunches(BinaryWriter w)
        {
            var rows=projectiles.Where(p=>p.Rocket?.Launch!=null).ToArray();
            var magazines=units.Values.Where(u=>u.ShkvalCells!=null).OrderBy(u=>u.Id).ToArray();
            var launchers=units.Values.Where(u=>u.Kind==PlayableEntityKind.Shkval).OrderBy(u=>u.Id).ToArray();
            // Always emit this extension before the default-combat extension, including matches without artillery.
            w.Write(0x53484B34);w.Write(rows.Length);
            foreach(var p in rows){var l=p.Rocket.Launch;w.Write(p.Id);w.Write(l.Barrel);WorldWire.Write(w,l.Ground);WorldWire.Number(w,l.Hull);WorldWire.Number(w,l.Turret);w.Write(l.Upgraded);WorldWire.Number(w,l.Pitch);}
            w.Write(0x53484B32);w.Write(magazines.Length);
            foreach(var u in magazines){w.Write(u.Id);foreach(double cell in u.ShkvalCells)WorldWire.Number(w,cell);}
            w.Write(0x53484B33);w.Write(launchers.Length);foreach(var u in launchers){w.Write(u.Id);WorldWire.Number(w,u.ShkvalPitch);}
        }
        private void ReadShkvalLaunches(BinaryReader r)
        {
            if(r.BaseStream.Position==r.BaseStream.Length)return;
            if(r.ReadInt32()!=0x53484B34)throw new ArgumentException("Invalid Shkval launch extension.");
            int count=r.ReadInt32();if(count<0||count>projectiles.Count)throw new ArgumentException("Invalid Shkval launch count.");
            for(int i=0;i<count;i++){
                int id=r.ReadInt32(),barrel=r.ReadInt32();var ground=WorldWire.ReadBallisticPoint(r);double hull=WorldWire.Number(r),turret=WorldWire.Number(r);bool upgraded=WorldWire.Boolean(r);double pitch=WorldWire.Number(r);
                var p=projectiles.SingleOrDefault(x=>x.Id==id);
                if(p?.Rocket==null||p.Rocket.Launch!=null||barrel<0||barrel>=4||pitch<=-Math.PI/2||pitch>=Math.PI/2)throw new ArgumentException("Invalid Shkval launch binding.");
                var terms=Terms(p.TermsRevision);
                var frame=ShkvalLaunchGeometry.At(ground,hull,turret,pitch,upgraded,barrel,terms.ShkvalModelRadius*terms.ShkvalModelScale/2.05,terms.ShkvalProjectileLength,profile.AuthoredMap?.SurfaceGradient(ground.Ground)??default(NavPoint));
                if(!frame.Center.Equals(p.Rocket.Flight.Start))throw new ArgumentException("Invalid physical Shkval launch origin.");
                p.Rocket.Launch=new ShkvalLaunchSnapshot(barrel,ground,hull,turret,upgraded,p.Rocket.Flight.Tangent(0),p.Rocket.Flight.Duration,p.Rocket.Flight.Start.Y,pitch,p.Rocket.Flight.Start);
            }
            if(r.ReadInt32()!=0x53484B32)throw new ArgumentException("Invalid Shkval magazine extension.");
            count=r.ReadInt32();if(count<0||count>units.Count)throw new ArgumentException("Invalid Shkval magazine count.");
            for(int i=0;i<count;i++){
                int id=r.ReadInt32();if(!units.TryGetValue(id,out var u)||u.Kind!=PlayableEntityKind.Shkval||u.ShkvalCells!=null)throw new ArgumentException("Invalid Shkval magazine binding.");
                u.ShkvalCells=new double[4];
                for(int cell=0;cell<4;cell++){double value=WorldWire.Number(r);if(value<0)throw new ArgumentException("Invalid Shkval cell timer.");u.ShkvalCells[cell]=value;}
            }
            if(r.ReadInt32()!=0x53484B33)throw new ArgumentException("Invalid Shkval elevation extension.");
            count=r.ReadInt32();if(count!=units.Values.Count(u=>u.Kind==PlayableEntityKind.Shkval))throw new ArgumentException("Invalid Shkval elevation count.");
            var seen=new HashSet<int>();for(int i=0;i<count;i++){int id=r.ReadInt32();double pitch=WorldWire.Number(r);if(!seen.Add(id)||!units.TryGetValue(id,out var u)||u.Kind!=PlayableEntityKind.Shkval||pitch<=-Math.PI/2||pitch>=Math.PI/2)throw new ArgumentException("Invalid Shkval elevation binding.");u.ShkvalPitch=pitch;}
        }
        private readonly List<PlayableImpactSnapshot> impacts=new List<PlayableImpactSnapshot>();
        private BallisticBody[] BallisticBodies(PlayableOwner? observer=null,double buildingHeight=0)
        {
            var result=new List<BallisticBody>();
            foreach(var u in units.Values)if(TryActor(u.Id,out var n)&&(observer==null||u.Owner==observer||Vision(observer.Value).IsVisible(n.Position)))
                result.Add(new BallisticBody(u.Id,u.Owner,n.Position,u.Velocity,PlayableUnitRules.Radius(profile,u.Kind),u.Air!=null?HawkBodyHeight:2*PlayableUnitRules.Radius(profile,u.Kind),u.Health,false,u.Air?.Height??GroundHeight(n)));
            foreach(var b in buildings.Values)if(b.Phase!=ConstructionPhase.Pending&&(observer==null||b.Owner==observer||Vision(observer.Value).IsVisible(b.Position)))
                result.Add(new BallisticBody(b.Id,b.Owner,b.Position,default(NavPoint),BuildingRadius(b.Kind),buildingHeight>0?buildingHeight:profile.ShkvalBuildingCollisionHeight,b.Health,true,GroundHeight(b.Position),BuildingCombat(b)));
            return result.ToArray();
        }
        private int ArtilleryTarget(Unit gun,NavPoint from)
        {
            double range=PlayableUnitRules.Range(profile,gun.Kind,UnitUpgraded(gun));
            return NearestSpatialTarget(from,gun.Owner,range,unitsFirst:false);
        }

        private BallisticPoint ArtilleryAimPoint(int targetId,NavPoint position)
        {
            double height=GroundHeight(position);
            if(units.TryGetValue(targetId,out var unit))
                height+=PlayableUnitRules.Radius(profile,unit.Kind); // Half the ground unit's ballistic body height.
            return new BallisticPoint(position.X,height,position.Z);
        }
        private bool ShkvalApproachClear(Unit unit,NavPoint from,NavPoint target,int targetId)
        {
            if(AirTarget(targetId)||!TryActor(unit.Id,out var hull))return false;
            var ground=new BallisticPoint(from.X,GroundHeight(from),from.Z);
            var slope=profile.AuthoredMap?.SurfaceGradient(from)??default(NavPoint);
            double scale=profile.ShkvalModelRadius*profile.ShkvalModelScale/2.05;
            int barrel=unit.BurstSequence%4;
            bool upgraded=UnitUpgraded(unit);
            var aim=ArtilleryAimPoint(targetId,target);
            ShkvalLaunchGeometry.Aim(ground,hull.Heading,upgraded,barrel,scale,
                profile.ShkvalProjectileLength,slope,aim,profile.ShkvalArcHeight,out double yaw,out double pitch);
            var start=ShkvalLaunchGeometry.At(ground,hull.Heading,yaw,pitch,upgraded,barrel,scale,
                profile.ShkvalProjectileLength,slope).Center;
            var flight=new BallisticFlight(start,aim,profile.ShkvalArcHeight,profile.ShkvalProjectileSpeed);
            var bodies=BallisticBodies(unit.Owner).Where(body=>body.Id==targetId||body.Building).ToArray();
            var hit=PlayableBallistics.FirstContact(flight,profile.ShkvalProjectileRadius,SolidObstacles(),
                profile.BallisticWallHeight,bodies,unit.Id,terrain:TerrainHeight);
            return hit.HasValue&&(hit.Value.BodyId==targetId||hit.Value.Progress>=1);
        }

        private void AdvanceShkval(Unit u,NavUnit self,double dt,int respondingAttacker)
        {
            bool defaultCombat=u.DefaultCombat!=null;
            if(u.ShkvalCells!=null)for(int cell=0;cell<4;cell++)u.ShkvalCells[cell]=Math.Max(0,u.ShkvalCells[cell]-dt);
            u.Reload=Math.Max(0,u.Reload-dt);u.Repath=Math.Max(0,u.Repath-dt);
            bool moved=Math.Abs(u.Velocity.X)>1e-5||Math.Abs(u.Velocity.Z)>1e-5;
            u.StoppedSeconds=moved?0:u.StoppedSeconds+dt;
            if(RetireLostTargetOrder(u)){ReturnWeaponToRest(u,self,dt);return;}
            if(u.Target!=0&&!VisibleTarget(u.Owner,u.Target)){if(u.ExplicitTarget&&u.CurrentOrder?.Kind==PlayableTacticalOrderKind.Attack)u.CurrentOrder=null;u.Target=0;u.ExplicitTarget=false;}
            if(IsFollowing(u)&&!FollowCanFire(u)){ClearFollowBurst(u);u.Target=0;ReturnWeaponToRest(u,self,dt);return;}
            // Ordinary movement keeps its spatial order. Attack-move stops for a useful visible shot.
            if(!defaultCombat&&!u.ExplicitTarget)
            {
                u.Target=respondingAttacker!=0?respondingAttacker:(!self.Moving&&!navigation.IsPending(u.Id))||u.HasAttackMove?ArtilleryTarget(u,self.Position):0;
            }
            if(!Target(u.Target,out var target,out _)){ContinueAttackMove(u,self);ReturnWeaponToRest(u,self,dt);return;}
            double distance=Distance(self.Position,target);
            if(distance>PlayableUnitRules.Range(profile,u.Kind,UnitUpgraded(u))||
                profile.TypedCombat&&u.ExplicitTarget&&(self.Moving||u.Reload<=0)&&!ShkvalApproachClear(u,self.Position,target,u.Target))
            {
                if(u.HasAttackMove&&!u.ExplicitTarget){u.Target=0;ContinueAttackMove(u,self);}
                else if(u.ExplicitTarget&&u.Repath<=0&&!self.Moving&&!navigation.IsPending(u.Id))
                {if(TryAttackApproach(u.Id,self.Position,target,out var approach))CombatMove(u.Id,approach);u.Repath=profile.AttackRepathSeconds;}
                ReturnWeaponToRest(u,self,dt);return;
            }
            if(!self.Held&&(self.Moving||navigation.IsPending(u.Id)))CombatStop(u.Id);
            var ground=new BallisticPoint(self.Position.X,GroundHeight(self.Position),self.Position.Z);
            var slope=profile.AuthoredMap?.SurfaceGradient(self.Position)??default(NavPoint);
            double scale=profile.ShkvalModelRadius*profile.ShkvalModelScale/2.05;
            int barrel=u.BurstSequence%4;
            var aimPoint=ArtilleryAimPoint(u.Target,target);
            ShkvalLaunchGeometry.Aim(ground,self.Heading,UnitUpgraded(u),barrel,scale,profile.ShkvalProjectileLength,slope,aimPoint,profile.ShkvalArcHeight,out double desired,out double pitch);
            u.Turret=Turn(u.Turret,desired,profile.ShkvalTurretTurnSpeed*dt);
            u.ShkvalPitch=Turn(u.ShkvalPitch,pitch,profile.ShkvalTurretTurnSpeed*dt);
            // Numerical pose equality prevents even a small release snap; turn speed remains profiled.
            if(moved||u.StoppedSeconds<profile.ShkvalStopForMs/1000||u.Reload>0||Math.Abs(Angle(desired-u.Turret))>1e-8||Math.Abs(pitch-u.ShkvalPitch)>1e-8)return;
            var start=ShkvalLaunchGeometry.At(ground,self.Heading,u.Turret,u.ShkvalPitch,UnitUpgraded(u),barrel,scale,profile.ShkvalProjectileLength,slope).Center;
            var flight=new BallisticFlight(start,aimPoint,profile.ShkvalArcHeight,profile.ShkvalProjectileSpeed);
            // Launch prediction is observation-bound. Physical contacts below use full current state.
            var prediction=PlayableBallistics.FirstContact(flight,profile.ShkvalProjectileRadius,SolidObstacles(),profile.BallisticWallHeight,BallisticBodies(u.Owner).Where(b=>!profile.TypedCombat||!AirTarget(b.Id)).ToArray(),u.Id,terrain:TerrainHeight,canContact:other=>Hostile(other,u.Owner)).Value;
            // The ground ring marks the locked center on a direct shot and the obstruction on an intercepted shot.
            // The real explosion still uses the first physical contact during flight.
            var markerPoint=prediction.BodyId==u.Target&&units.ContainsKey(u.Target)?aimPoint:prediction.Point;
            prediction=new BallisticContact(prediction.Progress,markerPoint,prediction.BuildingId);
            // Four bores and two reserve rockets are approved visual invariants, never ammo gates.
            // Feed cadence follows the existing firing interval: one empty interval, one feed interval.
            double interval=PlayableUnitRules.ShkvalFireInterval(profile,UnitUpgraded(u));
            if(u.ShkvalCells==null)u.ShkvalCells=new double[4];
            int fired=u.BurstSequence%4;u.ShkvalCells[fired]=2*interval;
            // Also handles explicit rapid-fire fixtures: begin the oldest empty cell immediately.
            for(int offset=1;offset<4;offset++){int cell=(fired+offset)%4;if(u.ShkvalCells[cell]>0){u.ShkvalCells[cell]=Math.Min(u.ShkvalCells[cell],interval);break;}}
            projectiles.Add(new Projectile{TermsRevision=profile.Revision,Id=nextProjectile++,Owner=u.Id,Target=u.Target,Faction=u.Owner,Kind=PlayableEntityKind.Shkval,Position=start.Ground,Damage=CapturedWeaponDamage(u.Owner,profile.ShkvalDamage),
                Rocket=new Rocket{UsesBlastUpgrade=true,DirectDamage=CapturedWeaponDamage(u.Owner,profile.ShkvalDirectHitDamage),Launch=new ShkvalLaunchSnapshot(u.BurstSequence++%4,new BallisticPoint(self.Position.X,GroundHeight(self.Position),self.Position.Z),self.Heading,u.Turret,UnitUpgraded(u),flight.Tangent(0),flight.Duration,flight.Start.Y,u.ShkvalPitch,flight.Start),Flight=flight,Predicted=prediction,BuildingTarget=buildings.ContainsKey(u.Target),Radius=profile.ShkvalProjectileRadius,BlastRadius=PlayableUnitRules.ShkvalBlastRadius(profile,UnitUpgraded(u)),MarkerStartRadius=profile.ShkvalMarkerStartRadius,MarkerOpacity=profile.ShkvalMarkerOpacity,BuildingHeight=profile.ShkvalBuildingCollisionHeight}});
            RememberDefaultShot(u);Sound(PlayableSoundKind.Shot,self.Position,u.Kind,u.Owner,unitId:u.Id);
            u.Reload=interval;
        }
        private void RescaleShkvalGuidanceTimers(PlayableOwner owner,bool enabled)
        {
            double multiplier=profile.ShkvalGuidanceFireIntervalMultiplier;
            if(multiplier==1)return;
            double scale=enabled?multiplier:1/multiplier;
            foreach(var unit in units.Values)
            {
                if(unit.Owner!=owner||unit.Kind!=PlayableEntityKind.Shkval||unit.AuthoredUpgrade.HasValue)continue;
                unit.Reload*=scale;
                if(unit.ShkvalCells!=null)
                    for(int i=0;i<unit.ShkvalCells.Length;i++)unit.ShkvalCells[i]*=scale;
            }
        }
        private bool AdvanceRocket(Projectile p,double dt)
        {
            SalvoTrace.Record(SalvoPhase.Flight);
            var r=p.Rocket;double previousElapsed=r.Elapsed;var previousPosition=p.Position;double from=r.Elapsed/r.Flight.Duration;r.Elapsed=Math.Min(r.Flight.Duration,r.Elapsed+dt);double to=r.Elapsed/r.Flight.Duration;
            var bodies=BallisticBodies(null,r.BuildingHeight);
            if(Terms(p.TermsRevision).TypedCombat)bodies=bodies.Where(b=>!AirTarget(b.Id)).ToArray();
            var solids=SolidObstacles();
            var hit=PlayableBallistics.FirstContact(r.Flight,r.Radius,solids,profile.BallisticWallHeight,bodies,p.Owner,from,to,TerrainHeight,other=>Hostile(other,p.Faction));
            p.Position=r.Flight.Point(to).Ground;
            SalvoTrace.Record(SalvoPhase.Contact,hit.HasValue?1:0);
            if(hit==null)return false;
            if(ResolveShellBlast(p,hit.Value.Point,hit.Value.BodyId,hit.Value.BuildingId!=0,r.BlastRadius,r.DirectDamage,r.Flight.Point(from),bodies,solids))return true;
            r.Elapsed=previousElapsed;p.Position=previousPosition;return false;
        }

        private bool ResolveShellBlast(Projectile p,BallisticPoint point,int directId,bool buildingHit,double radius,double directDamage,
            BallisticPoint segmentStart,BallisticBody[] bodies,System.Collections.Generic.IReadOnlyList<NavObstacle> solids)
        {
            // Snapshot every hit before mutations so a destroyed cover still shields this explosion.
            var victims=bodies.Where(b=>b.Id==directId||PlayableBallistics.BlastHits(point,radius,b,solids,profile.BallisticWallHeight,bodies,TerrainHeight)).ToArray();
            double DamageFor(int id)=>ProjectileDamage(p,id,id==directId?directDamage:p.Damage,splash:id!=directId);
            var observers=Owners.ToArray();
            int visibleMask=0;foreach(PlayableOwner owner in observers)if(Vision(owner).IsVisible(point.Ground))visibleMask|=1<<(int)owner;
            var wreckVictims=wrecks.Values.Where(w=>w.Damageable(Tick)&&PlayableBallistics.BlastHits(point,radius,new BallisticBody(w.Id,w.Owner,w.Position,default(NavPoint),w.Radius,2*w.Radius,1,false,GroundHeight(w.Position)),solids,profile.BallisticWallHeight,bodies,TerrainHeight)).Select(w=>w.Id).ToArray();
            // One prospective publication covers every lethal hit and removed
            // wreck. Refusal precedes all impact facts, so the entire rocket can retry.
            var prospective=new System.Collections.Generic.Dictionary<int,PlayableWreckSnapshot>();
            var removals=new System.Collections.Generic.List<Building>();
            foreach(var victim in victims){
                int id=victim.Id;
                if(units.TryGetValue(id,out var unit)&&!Frozen(unit)&&unit.Health<=MatrixDamage(id,DamageFor(id))&&TryActor(id,out var actor))prospective.Add(id,CreateUnitWreck(unit,actor));
                if(buildings.TryGetValue(id,out var building)&&building.Phase!=ConstructionPhase.Pending&&
                    building.Health-DamageFor(id)*(building.Ready?1:profile.ConstructionDamageMultiplier)<=0)removals.Add(building);
            }
            var removedActors=prospective.Values.Where(w=>w.Kind!=PlayableEntityKind.Hawk).Select(w=>w.Id).ToArray();
            bool geometryChange=wreckVictims.Length>0||removals.Count>0||prospective.Values.Any(w=>w.Blocks(Tick));
            SalvoTrace.Record(SalvoPhase.Victims,geometryChange?1:0);
            if(geometryChange&&!TryRebuildGeometry(removedWrecks:wreckVictims,removals:removals,additionalWrecks:prospective.Values,removedActors:removedActors.Length>0?removedActors:null)){
                SalvoTrace.Record(SalvoPhase.Refused);
                return false;
            }
            SalvoTrace.Record(SalvoPhase.Published,prospective.Count);
            foreach(int id in wreckVictims)wrecks[id]=wrecks[id].Destroy(Tick,p.Kind);
            MarkMinesForAreaDamage(point,radius);
            MarkGround(directId != 0 || buildingHit ? BattleMarkKind.Splash : BattleMarkKind.Shell,
                point.Ground, radius * (directId != 0 || buildingHit ? .70 : .49),
                Math.Atan2(point.Z-segmentStart.Z,point.X-segmentStart.X), point.Y, visibleMask);
            impacts.Add(new PlayableImpactSnapshot(p.Id,p.Faction,point,radius,Tick,visibleMask));

            var incoming=new NavPoint(point.X-segmentStart.X,point.Z-segmentStart.Z);
            int damagedUnits=0;
            var visibleDamageCounts=new int[observers.Length];
            foreach(var victim in victims)
            {
                int id=victim.Id;
                units.TryGetValue(id,out var unit);
                double healthBefore=unit?.Health??0;
                TryDamagePrepared(id,DamageFor(id),p.Owner,p.Faction,null,default(NavPoint),null,prospective,incoming,matrixOrigin:id==directId?null:(BallisticPoint?)point);
                if(healthBefore<=0||unit.Health>=healthBefore)continue;
                damagedUnits++;
                foreach(PlayableOwner observer in observers)
                    if(unit.Owner==observer||Vision(observer).IsVisible(victim.Position))visibleDamageCounts[(int)observer]++;
            }
            if(p.Kind==PlayableEntityKind.Leviathan)Sound(PlayableSoundKind.Impact,point.Ground,p.Kind,altitude:point.Y);
            else ShkvalImpactSound(point.Ground,visibleMask,buildingHit,damagedUnits,visibleDamageCounts);
            SalvoTrace.Record(SalvoPhase.Damage);
            if(geometryChange){ReconcileWreckRoutes();RetryWreckWaits();}
            SalvoTrace.Record(SalvoPhase.Routes);
            return true;
        }
    }
}
