using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private readonly Dictionary<int,PlayableWreckSnapshot> wrecks=new Dictionary<int,PlayableWreckSnapshot>();
        private bool unitWrecksEnabled=true;
        internal bool UnitWrecksEnabled=>unitWrecksEnabled;
        private bool WrecksActive=>unitWrecksEnabled&&!BenchmarkWithoutWrecks;
        internal bool TrySetUnitWrecksEnabled(bool enabled)
        {
            if(unitWrecksEnabled==enabled)return true;
            if(!enabled){wrecks.Clear();fallingMarkVelocity.Clear();}
            unitWrecksEnabled=enabled;
            return true;
        }
        private static long WreckTicks(double seconds)=>(long)Math.Ceiling(Math.Round(seconds,6)*30d);
        private static double WreckChoice(int id,long tick,int salt)
        {unchecked{uint x=(uint)id*747796405u+(uint)tick*2891336453u+(uint)salt;x=((x>>((int)(x>>28)+4))^x)*277803737u;x=(x>>22)^x;return x/4294967296d;}}
        private bool WreckLandingFree(NavPoint p,double radius,int ignore,out int layer)
        {
            layer=-1;
            if(!navigation.Crowd.Locate(p,radius,out var support))return false;
            layer=navigation.Crowd.PhysicalLayer(support);
            if(!Geometry.IsFree(p,radius))return false;
            foreach(var u in units.Values)if(u.Id!=ignore&&u.Air==null&&TryActor(u.Id,out var actor)&&Distance(p,actor.Position)<=radius+actor.Radius)return false;
            return !wrecks.Values.Any(w=>w.Id!=ignore&&w.HasGround&&w.DestroyedTick<0&&Tick<w.ExpireTick&&Distance(p,w.Position)<=radius+w.Radius);
        }
        private NavPoint SkatTouchdown(NavPoint origin, NavPoint velocity, double altitude, ref long land)
        {
            if (velocity.Equals(default(NavPoint))) return origin;
            long duration = land - Tick;
            NavPoint At(long step) => new NavPoint(origin.X + velocity.X * (step / 30d),
                origin.Z + velocity.Z * (step / 30d));
            var end = At(duration);
            if (profile.AuthoredMap == null) return end;
            // Check the descending flight at simulation ticks so a raised shelf intercepts it before the far endpoint.
            double drop = Math.Max(0, altitude - GroundHeight(end));
            for (long step = 1; step < duration; step++)
            {
                var point = At(step);
                double t = (double)step / duration;
                if (GroundHeight(point) < altitude - drop * t * t) continue;
                land = Tick + step;
                return point;
            }
            return end;
        }
        private PlayableWreckSnapshot CreateUnitWreck(Unit u,NavUnit actor)
        {
            // A transient death fact still carries the normal kill sound/position and
            // atomic live-actor removal. No landing query, wreck choice or lifecycle.
            if(!WrecksActive)return new PlayableWreckSnapshot(u.Id,u.Owner,u.Kind,actor.Position,actor.Heading,actor.Radius,u.Air?.Height??GroundHeight(actor),0,1,Tick,-1,Tick,Tick,Tick+1);
            bool air=u.Air!=null;double radius=PlayableUnitRules.Radius(profile,u.Kind);
            double chance=u.Kind==PlayableEntityKind.Skat?profile.SkatWreckChancePercent:profile.HawkWreckChancePercent;
            long land=air?Tick+WreckTicks(profile.HawkWreckFallSeconds):Tick;
            var impact=actor.Position;
            int layer=navigation.Crowd.PhysicalLayer(actor.Location);
            if(air){
                bool leavesWreck=WreckChoice(u.Id,Tick,71^matchSeed)*100<chance;
                if(leavesWreck && u.Kind==PlayableEntityKind.Skat)
                    impact=SkatTouchdown(actor.Position,u.Velocity,u.Air.Height,ref land);
                if(!leavesWreck || !WreckLandingFree(impact,radius,u.Id,out var impactLayer)){
                    land=-1;
                    impact=actor.Position;
                } else layer=impactLayer;
            }
            long reveal=air?Math.Max(Tick,land):Tick+WreckTicks(profile.ImpactEffectSec);
            long sink=reveal+WreckTicks(profile.UnitWreckLifetimeSeconds),expire=sink+WreckTicks(profile.WreckSinkSeconds);
            if(land<0)expire=Tick+Math.Max(WreckTicks(profile.UnitDeathSmokeSeconds),WreckTicks(profile.HawkDebrisSeconds));
            double burial=profile.WreckBurialMin+(profile.WreckBurialMax-profile.WreckBurialMin)*WreckChoice(u.Id,Tick,149^matchSeed);
            int variant=1+(int)(WreckChoice(u.Id,Tick,283^matchSeed)*(u.Kind==PlayableEntityKind.Hawk?4:3));
            return new PlayableWreckSnapshot(u.Id,u.Owner,u.Kind,impact,actor.Heading,radius,u.Air?.Height??GroundHeight(actor),burial,variant,Tick,land,reveal,sink,expire,upgraded:u.Kind==PlayableEntityKind.Hawk?HawkSalvo(u.Owner):UnitUpgraded(u),invulnerableUntilTick:reveal+WreckTicks(profile.WreckSpawnProtectionSeconds),physicalLayer:layer,deathPosition:actor.Position);
        }
        private PlayableWreckSnapshot[] WreckSnapshots(PlayableOwner? owner=null)=>wrecks.Values.Where(w=>!owner.HasValue||Vision(owner.Value).IsVisible(w.PositionAt(Tick))).OrderBy(w=>w.Id).ToArray();
        private PlayableTargetSpatialIndex wreckContacts;
        private void CrushContactedWrecks()
        {
            if(wrecks.Count==0)return;
            var index=wreckContacts??=new PlayableTargetSpatialIndex();
            index.Clear();
            double largestWreck=0;
            foreach(var wreck in wrecks.Values)
                if(wreck.Blocks(Tick))
                {
                    index.Add(wreck.Id,wreck.Position,false);
                    largestWreck=Math.Max(largestWreck,wreck.Radius);
                }
            if(largestWreck==0)return;
            foreach(var unit in units.Values)
            {
                if(unit.Air!=null||!TryActor(unit.Id,out var actor)||actor.Position.Equals(unit.PreviousPosition))continue;
                double travel=Distance(unit.PreviousPosition,actor.Position);
                index.Query(actor.Position,travel+actor.Radius+largestWreck,index.Candidates);
                if(index.Candidates.Count==0)continue;
                int layer=navigation.Crowd.PhysicalLayer(actor.Location);
                foreach(var candidate in index.Candidates)
                {
                    var wreck=wrecks[candidate.Id];
                    if(wreck.DestroyedTick>=0)continue;
                    double reach=actor.Radius+wreck.Radius;
                    bool contact=unit.PreviousGroundLayer==layer
                        ? wreck.PhysicalLayer==layer&&SegmentDistance(wreck.Position,unit.PreviousPosition,actor.Position)<=reach
                        : (wreck.PhysicalLayer==layer&&Distance(wreck.Position,actor.Position)<=reach)||
                          (wreck.PhysicalLayer==unit.PreviousGroundLayer&&Distance(wreck.Position,unit.PreviousPosition)<=reach);
                    if(contact)wrecks[wreck.Id]=wreck.Destroy(Tick,unit.Kind);
                }
            }
        }

        private readonly List<int> retiredWrecks=new List<int>();
        private readonly List<PlayableWreckSnapshot> dueWreckLandings=new List<PlayableWreckSnapshot>();
        private void AdvanceWrecks()
        {
            if(wrecks.Count==0)return;
            foreach(var wreck in wrecks.Values)
            {
                long end=wreck.DestroyedTick>=0
                    ? wreck.DestroyedTick+Math.Max(WreckTicks(profile.WreckHitSmokeSeconds),WreckTicks(profile.DirectImpactSeconds))
                    : wreck.ExpireTick;
                if(Tick>=end)retiredWrecks.Add(wreck.Id);
                else if(wreck.IsAirborneKind&&wreck.HasGround&&Tick>=wreck.LandTick&&fallingMarkVelocity.ContainsKey(wreck.Id))
                    dueWreckLandings.Add(wreck);
            }
            foreach(int id in retiredWrecks)
            {
                wrecks.Remove(id);
                fallingMarkVelocity.Remove(id);
            }
            retiredWrecks.Clear();
            foreach(var landing in dueWreckLandings)
            {
                var velocity=fallingMarkVelocity[landing.Id];
                fallingMarkVelocity.Remove(landing.Id);
                if(!WreckLandingFree(landing.Position,landing.Radius,landing.Id,out _))
                {
                    wrecks[landing.Id]=landing.WithoutLanding(Tick+Math.Max(WreckTicks(profile.UnitDeathSmokeSeconds),
                        WreckTicks(profile.HawkDebrisSeconds)),GroundHeight(landing.Position)+landing.Radius);
                    continue;
                }
                bool glancing=velocity.X*velocity.X+velocity.Z*velocity.Z>.25;
                double heading=glancing?Math.Atan2(velocity.Z,velocity.X):landing.Heading;
                var kind=landing.Kind==PlayableEntityKind.Skat?BattleMarkKind.Drone:
                    glancing?BattleMarkKind.Helicopter:BattleMarkKind.HelicopterDrop;
                double size=landing.Radius*(kind==BattleMarkKind.Helicopter?3.2:1.6);
                var center=glancing?Offset(landing.Position,heading,-size*.52):landing.Position;
                MarkGround(kind,center,size,heading);
            }
            dueWreckLandings.Clear();
        }
        private void WriteWrecks(BinaryWriter writer)
        {
            bool hasFlightOrigin=wrecks.Values.Any(w=>!w.DeathPosition.Equals(w.Position));
            writer.Write(hasFlightOrigin?0x57524B36:0x57524B35);writer.Write(unitWrecksEnabled);WorldWire.Array(writer,wrecks.Values.OrderBy(w=>w.Id).ToArray(),w=>{
                writer.Write(w.Id);writer.Write((int)w.Owner);writer.Write((int)w.Kind);WorldWire.Write(writer,w.Position);
                WorldWire.Number(writer,w.Heading);WorldWire.Number(writer,w.Radius);WorldWire.Number(writer,w.DeathHeight);WorldWire.Number(writer,w.Burial);writer.Write(w.Variant);
                writer.Write(w.DeathTick);writer.Write(w.LandTick);writer.Write(w.RevealTick);writer.Write(w.SinkTick);writer.Write(w.ExpireTick);writer.Write(w.DestroyedTick);writer.Write((int)w.ImpactKind);writer.Write(w.Upgraded);writer.Write(w.InvulnerableUntilTick);writer.Write(w.PhysicalLayer);
                if(hasFlightOrigin && w.Kind==PlayableEntityKind.Skat)WorldWire.Write(writer,w.DeathPosition);
            });
        }
        private void ReadWrecks(BinaryReader r)
        {
            int wreckVersion=r.ReadInt32();if(wreckVersion!=0x57524B31&&wreckVersion!=0x57524B32&&wreckVersion!=0x57524B33&&wreckVersion!=0x57524B34&&wreckVersion!=0x57524B35&&wreckVersion!=0x57524B36)throw new ArgumentException("Invalid wreck section.");
            unitWrecksEnabled=wreckVersion>=0x57524B35?WorldWire.Boolean(r):true;
            foreach(var w in WorldWire.Array(r,()=>{
                int id=r.ReadInt32();var owner=WorldWire.EnumValue<PlayableOwner>(r);var kind=WorldWire.EnumValue<PlayableEntityKind>(r);var point=WorldWire.ReadPoint(r);
                double heading=WorldWire.Number(r),radius=WorldWire.Number(r),height=WorldWire.Number(r),burial=WorldWire.Number(r);int variant=r.ReadInt32();
                long death=r.ReadInt64(),land=r.ReadInt64(),reveal=r.ReadInt64(),sink=r.ReadInt64(),expire=r.ReadInt64(),destroyed=r.ReadInt64();var impact=WorldWire.EnumValue<PlayableEntityKind>(r);bool upgraded=wreckVersion>=0x57524B32&&r.ReadBoolean();
                long protectedUntil=wreckVersion>=0x57524B33?r.ReadInt64():reveal+WreckTicks(profile.WreckSpawnProtectionSeconds);int physicalLayer=wreckVersion>=0x57524B34?r.ReadInt32():-1;
                var origin=wreckVersion>=0x57524B36 && kind==PlayableEntityKind.Skat?WorldWire.ReadPoint(r):point;
                if(id<1||id>=nextId||units.ContainsKey(id)||!HasOwner(owner)||death<0||death>Tick||land< -1||land>=0&&land<death||reveal<death||sink<reveal||expire<=death||radius<=0||burial<0||variant<1||variant>(kind==PlayableEntityKind.Hawk?4:3)||destroyed< -1||destroyed>Tick||protectedUntil<reveal||physicalLayer< -1||physicalLayer>=((profile.AuthoredMap as ILayeredPlayableTerrain)?.LayeredNavigation.Surfaces.Count??0))throw new ArgumentException("Invalid wreck state.");
                return WorldWire.Record(r,()=>new PlayableWreckSnapshot(id,owner,kind,point,heading,radius,height,burial,variant,death,land,reveal,sink,expire,destroyed,impact,upgraded,protectedUntil,physicalLayer,origin));
            }))if(!unitWrecksEnabled)throw new ArgumentException("Disabled wreck rule contains wreck state.");else if(wrecks.ContainsKey(w.Id))throw new ArgumentException("Duplicate wreck.");else wrecks.Add(w.Id,w);
        }
    }
}
