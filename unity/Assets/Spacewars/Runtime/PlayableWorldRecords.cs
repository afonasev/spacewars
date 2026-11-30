using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

using Spacewars.Simulation;
using static Spacewars.Runtime.WorldWire;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private static void WriteOrderStamp(BinaryWriter w,PlayableOrderStamp o){w.Write(o!=null);if(o==null)return;w.Write(PlayableOrderStamp.Version);w.Write(o.UnitId);w.Write((int)o.Owner);w.Write(o.Generation);w.Write(o.Revision);w.Write(o.Sequence);w.Write(o.Tick);w.Write((int)o.Origin);w.Write((int)o.Kind);String(w,o.Source);w.Write(o.JobId);w.Write(o.ActionId);}
        private static PlayableOrderStamp ReadOrderStamp(BinaryReader r){if(!Boolean(r))return null;if(r.ReadInt32()!=PlayableOrderStamp.Version)throw new ArgumentException("Unsupported order stamp.");return Record(r,()=>new PlayableOrderStamp(r.ReadInt32(),EnumValue<PlayableOwner>(r),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),EnumValue<PlayableOrderOrigin>(r),EnumValue<PlayableCommandKind>(r),String(r),r.ReadInt64(),r.ReadInt64()));}
        private static void WriteRecord(BinaryWriter w,Unit v) {w.Write(v!=null);
            if(v==null)return;
            w.Write((int)v.Kind);w.Write(v.ScenarioIndex);w.Write(v.AuthoredUpgrade.HasValue);if(v.AuthoredUpgrade.HasValue)w.Write(v.AuthoredUpgrade.Value);
            w.Write(v.BurstRemaining);
            w.Write(v.BurstTarget);
            if(v.Kind==PlayableEntityKind.Igla){w.Write(v.IglaBeamEnd.HasValue);if(v.IglaBeamEnd.HasValue)WorldWire.Write(w,v.IglaBeamEnd.Value);}
            if(v.Kind==PlayableEntityKind.Leviathan){WorldWire.Write(w,v.SweepCenter);Number(w,v.SweepHeading);}
            w.Write(v.BurstSequence);
            w.Write(v.BurstSize);
            Number(w,v.BurstSpread);
            Number(w,v.BurstDelay);Number(w,v.HawkBurstReload);
            w.Write(v.WreckWaiting);w.Write(v.ExplicitTarget);
            WorldWire.Write(w,v.PreviousPosition);
            WorldWire.Write(w,v.Velocity);
            w.Write(v.Id);
            w.Write(v.Health);
            w.Write(v.Target);
            w.Write((int)v.Owner);
            Number(w,v.Turret);
            Number(w,v.Reload);
            Number(w,v.StoppedSeconds);
            Number(w,v.Repath);
            WorldWire.Write(w,v.AttackMove);
            w.Write(v.HasAttackMove);
            w.Write(v.PatrolStarted);
            WorldWire.Write(w,v.CurrentOrder);WriteOrderStamp(w,v.LastOrder);WriteAir(w,v.Air);
            if(v.Kind==PlayableEntityKind.Cerberus){v.FlameLeft.Write(w);v.FlameRight.Write(w);w.Write(v.FlameSync);}
            if(v.Kind==PlayableEntityKind.Skat){w.Write(v.DroneRepair.Target);w.Write(v.DroneRepair.BeamTarget);w.Write(v.DroneRepair.Detour);w.Write(v.DroneRepair.Returning);WorldWire.Write(w,v.DroneRepair.Anchor);}
            }
        private static Unit ReadUnit(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new Unit());
            v.Kind=EnumValue<PlayableEntityKind>(r);v.ScenarioIndex=r.ReadInt32();v.AuthoredUpgrade=Boolean(r)?(bool?)Boolean(r):null;
            v.BurstRemaining=r.ReadInt32();
            v.BurstTarget=r.ReadInt32();
            if(v.Kind==PlayableEntityKind.Igla&&Boolean(r))v.IglaBeamEnd=ReadBallisticPoint(r);
            if(v.Kind==PlayableEntityKind.Leviathan){v.SweepCenter=ReadPoint(r);v.SweepHeading=Number(r);}
            v.BurstSequence=r.ReadInt32();
            v.BurstSize=r.ReadInt32();
            v.BurstSpread=Number(r);
            v.BurstDelay=Number(r);v.HawkBurstReload=Number(r);
            v.WreckWaiting=Boolean(r);v.ExplicitTarget=Boolean(r);
            v.PreviousPosition=ReadPoint(r);
            v.Velocity=ReadPoint(r);
            v.Id=r.ReadInt32();
            v.Health=Number(r);
            v.Target=r.ReadInt32();
            v.Owner=EnumValue<PlayableOwner>(r);
            v.Turret=Number(r);
            v.Reload=Number(r);
            v.StoppedSeconds=Number(r);
            v.Repath=Number(r);
            v.AttackMove=ReadPoint(r);
            v.HasAttackMove=Boolean(r);
            v.PatrolStarted=Boolean(r);
            v.CurrentOrder=ReadPlayableTacticalOrderSnapshot(r);v.LastOrder=ReadOrderStamp(r);v.Air=ReadAir(r);
            if (v.Air?.LanSection is LanAirSection section && (v.LastOrder?.Revision != section.Revision ||
                v.LastOrder.Origin != PlayableOrderOrigin.Human || !AirFormationOrder(v) ||
                section.Last != section.End.Equals(v.CurrentOrder.Destination)))
                throw new ArgumentException("Invalid air route order binding.");
            if(v.Kind==PlayableEntityKind.Cerberus){v.FlameLeft=FlameArm.Read(r);v.FlameRight=FlameArm.Read(r);v.FlameSync=Boolean(r);}
            if(v.Kind==PlayableEntityKind.Skat)v.DroneRepair=new DroneRepairState{Target=r.ReadInt32(),BeamTarget=r.ReadInt32(),Detour=Boolean(r),Returning=Boolean(r),Anchor=ReadPoint(r)};
            return v;
            }
        private static void WriteRecord(BinaryWriter w,Building v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Gauss!=null);if(v.Gauss!=null){var g=v.Gauss;WorldWire.Write(w,g.Start);WorldWire.Write(w,g.End);Number(w,g.VisibleSeconds);Array(w,g.Targets,x=>w.Write(x));Array(w,g.Damage,x=>Number(w,x));w.Write(g.Next);}
            w.Write(v.Healing!=null);if(v.Healing!=null){w.Write(v.Healing.Target);Number(w,v.Healing.Heading);Number(w,v.Healing.Pitch);w.Write(v.Healing.Initialized);}
            w.Write(v.Weapon!=null);if(v.Weapon!=null){var s=v.Weapon;w.Write(s.Target);w.Write(s.Remaining);w.Write(s.BurstSequence);w.Write(s.ShotSequence);Number(w,s.Heading);Number(w,s.Pitch);Number(w,s.Reload);Number(w,s.Delay);w.Write(s.Turning);w.Write(s.BurstSize);Number(w,s.BurstSpread);}
            w.Write(v.TermsRevision);
            WriteRecord(w,v.Upgrade);WriteRecord(w,v.ProducerUpgrade);
            w.Write(v.LastDamageTime.HasValue);
            if(v.LastDamageTime.HasValue)Number(w,v.LastDamageTime.Value);
            WriteRecord(w,v.Sale);
            WriteRecord(w,v.Repair);
            w.Write(v.Id);
            w.Write(v.SiteId);
            w.Write(v.SlotId);
            w.Write(v.ParentId);
            w.Write(v.PaidCost);
            Number(w,v.Health);
            Number(w,v.Heading);
            Number(w,v.RetryAt);
            w.Write((int)v.Phase);
            String(w,v.BlockedReason);
            Array(w,v.Evacuated.ToArray(),x=>{w.Write(x);
            });
            w.Write((int)v.Owner);
            w.Write((int)v.Kind);
            WorldWire.Write(w,v.Position);
            WorldWire.Write(w,v.Rally);
            w.Write(v.HasRally);
            Number(w,v.Build);
            w.Write(v.Ready);
            Array(w,v.Orders.ToArray(),x=>{WriteRecord(w,x);
            });
            w.Write(v.RepeatTank);
            w.Write((int)v.RepeatKind);w.Write(v.LaunchPhase);w.Write(v.LaunchedId);Number(w,v.LaunchTime);
            }
        private static Building ReadBuilding(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new Building());
            if(Boolean(r))v.Gauss=new GaussShotState{Start=ReadBallisticPoint(r),End=ReadBallisticPoint(r),VisibleSeconds=Number(r),Targets=Array(r,()=>r.ReadInt32()),Damage=Array(r,()=>Number(r)),Next=r.ReadInt32()};
            if(Boolean(r))v.Healing=new RepairTowerState{Target=r.ReadInt32(),Heading=Number(r),Pitch=Number(r),Initialized=Boolean(r)};
            if(Boolean(r))v.Weapon=new SentryTurretState{Target=r.ReadInt32(),Remaining=r.ReadInt32(),BurstSequence=r.ReadInt32(),ShotSequence=r.ReadInt32(),Heading=Number(r),Pitch=Number(r),Reload=Number(r),Delay=Number(r),Turning=Boolean(r),BurstSize=r.ReadInt32(),BurstSpread=Number(r)};
            v.TermsRevision=r.ReadInt32();
            v.Upgrade=ReadRefineryUpgrade(r);v.ProducerUpgrade=ReadRefineryUpgrade(r);
            v.LastDamageTime=Boolean(r)?(double?)Number(r):null;
            v.Sale=ReadSaleState(r);
            v.Repair=ReadRepairState(r);
            v.Id=r.ReadInt32();
            v.SiteId=r.ReadInt32();
            v.SlotId=r.ReadInt32();
            v.ParentId=r.ReadInt32();
            v.PaidCost=r.ReadInt32();
            v.Health=Number(r);
            v.Heading=Number(r);
            v.RetryAt=Number(r);
            v.Phase=EnumValue<ConstructionPhase>(r);
            v.BlockedReason=String(r);
            foreach(int id in Array(r,()=>r.ReadInt32()))if(!v.Evacuated.Add(id))throw new ArgumentException("Duplicate evacuated ID.");
            v.Owner=EnumValue<PlayableOwner>(r);
            v.Kind=EnumValue<PlayableBuildingKind>(r);
            v.Position=ReadPoint(r);
            v.Rally=ReadPoint(r);
            v.HasRally=Boolean(r);
            v.Build=Number(r);
            v.Ready=Boolean(r);
            v.Orders.AddRange(Array(r,()=>ReadProductionOrder(r)));
            v.RepeatTank=Boolean(r);
            v.RepeatKind=EnumValue<PlayableEntityKind>(r);v.LaunchPhase=r.ReadInt32();v.LaunchedId=r.ReadInt32();v.LaunchTime=Number(r);
            // Finish an already staged pre-rule release along its saved corridor; all other fronts normalize immediately.
            if(v.Kind!=PlayableBuildingKind.Factory||v.LaunchPhase==FactoryReleaseRules.Closed)v.Heading=TerritoryRules.BuildingHeading;
            return v;
            }
        private static void WriteRecord(BinaryWriter w,Projectile v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.TermsRevision);
            WriteRecord(w,v.Rocket);
            w.Write(v.Id);
            w.Write(v.Owner);
            w.Write(v.Target);
            WorldWire.Write(w,v.Position);
            w.Write((int)v.Kind);
            w.Write(v.Damage);
            Number(w,v.Speed);
            Number(w,v.Radius);
            Number(w,v.Remaining);
            Number(w,v.DirectionX);
            Number(w,v.DirectionZ);
            Number(w,v.Height);
            Number(w,v.VerticalSlope);
            w.Write((int)v.Faction);w.Write(v.Spatial);Number(w,v.DirectionY);w.Write(v.Hawk!=null);if(v.Hawk!=null){w.Write(v.Hawk.Target);WorldWire.Write(w,v.Hawk.Position);WorldWire.Write(w,v.Hawk.Direction);Number(w,v.Hawk.Speed);Number(w,v.Hawk.TurnSpeed);Number(w,v.Hawk.RemainingLife);}
            }
        private static Projectile ReadProjectile(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new Projectile());v.TermsRevision=r.ReadInt32();
            v.Rocket=ReadRocket(r);
            v.Id=r.ReadInt32();
            v.Owner=r.ReadInt32();
            v.Target=r.ReadInt32();
            v.Position=ReadPoint(r);
            v.Kind=EnumValue<PlayableEntityKind>(r);
            v.Damage=Number(r);if(v.Rocket!=null)v.Rocket.DirectDamage=v.Damage;
            v.Speed=Number(r);
            v.Radius=Number(r);
            v.Remaining=Number(r);
            v.DirectionX=Number(r);
            v.DirectionZ=Number(r);
            v.Height=Number(r);
            v.VerticalSlope=Number(r);
            v.Faction=EnumValue<PlayableOwner>(r);v.Spatial=Boolean(r);v.DirectionY=Number(r);if(Boolean(r))v.Hawk=HawkRocketFlight.Restore(r.ReadInt32(),ReadBallisticPoint(r),ReadBallisticPoint(r),Number(r),Number(r),Number(r));
            return v;
            }
        private const int ProjectileWarheadsMarker=0x57484431;

        private void WriteProjectileWarheads(BinaryWriter writer)
        {
            var missiles=projectiles.Where(shot=>shot.Warheads).ToArray();
            if(missiles.Length==0)return;
            writer.Write(ProjectileWarheadsMarker);
            writer.Write(missiles.Length);
            foreach(var shot in missiles)writer.Write(shot.Id);
        }

        private void ReadProjectileWarheads(BinaryReader reader)
        {
            if(reader.BaseStream.Length-reader.BaseStream.Position<sizeof(int))return;
            long start=reader.BaseStream.Position;
            if(reader.ReadInt32()!=ProjectileWarheadsMarker){reader.BaseStream.Position=start;return;}
            int count=reader.ReadInt32();
            if(count<=0||count>projectiles.Count)throw new ArgumentException("Invalid warhead count.");
            var shots=projectiles.ToDictionary(shot=>shot.Id);
            for(int i=0;i<count;i++)
            {
                if(!shots.TryGetValue(reader.ReadInt32(),out var shot)||shot.Kind!=PlayableEntityKind.Hawk||
                    shot.Hawk==null||shot.Warheads||!Terms(shot.TermsRevision).TypedCombat)
                    throw new ArgumentException("Invalid warhead projectile.");
                shot.Warheads=true;
            }
        }

        private const int DirectProjectileLaunchMarker=0x444C5431;

        private void WriteDirectProjectileLaunches(BinaryWriter writer)
        {
            int count=projectiles.Count(projectile=>projectile.DirectLaunchTick.HasValue);
            if(count==0)return;
            writer.Write(DirectProjectileLaunchMarker);
            writer.Write(count);
            foreach(var projectile in projectiles)
            {
                if(!projectile.DirectLaunchTick.HasValue)continue;
                writer.Write(projectile.Id);
                writer.Write(projectile.DirectLaunchTick.Value);
                writer.Write(projectile.DirectBarrel);
            }
        }

        private void ReadDirectProjectileLaunches(BinaryReader reader)
        {
            long start=reader.BaseStream.Position;
            if(start==reader.BaseStream.Length)return;
            if(reader.ReadInt32()!=DirectProjectileLaunchMarker)
            {
                reader.BaseStream.Position=start;
                return;
            }

            int count=reader.ReadInt32();
            if(count<=0||count>projectiles.Count)throw new ArgumentException("Invalid direct projectile launch count.");
            int projectileIndex=0;
            for(int i=0;i<count;i++)
            {
                int id=reader.ReadInt32();
                long tick=reader.ReadInt64();
                int barrel=reader.ReadInt32();
                // The writer lists launches in the same order as the projectile records.
                while(projectileIndex<projectiles.Count&&projectiles[projectileIndex]?.Id!=id)projectileIndex++;
                if(projectileIndex==projectiles.Count||projectiles[projectileIndex].Rocket!=null||tick<0||tick>Tick||barrel<0||barrel>1)
                    throw new ArgumentException("Invalid direct projectile launch binding.");
                var projectile=projectiles[projectileIndex++];
                projectile.DirectLaunchTick=tick;
                projectile.DirectBarrel=barrel;
            }
        }

        private static void WriteRecord(BinaryWriter w,ProductionOrder v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.TermsRevision);
            w.Write(v.Id);
            w.Write((int)v.Kind);
            w.Write(v.PaidCost);
            w.Write(v.PopulationCost);
            Number(w,v.Duration);
            Number(w,v.Remaining);
            w.Write(v.Active);w.Write(v.IsUpgrade);Number(w,v.SpeedMultiplier);w.Write(v.SpeedRevision);
            }
        private static ProductionOrder ReadProductionOrder(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new ProductionOrder());v.TermsRevision=r.ReadInt32();
            v.Id=r.ReadInt64();
            v.Kind=EnumValue<PlayableEntityKind>(r);
            v.PaidCost=r.ReadInt32();
            v.PopulationCost=r.ReadInt32();
            v.Duration=Number(r);
            v.Remaining=Number(r);
            v.Active=Boolean(r);v.IsUpgrade=Boolean(r);v.SpeedMultiplier=Number(r);v.SpeedRevision=r.ReadInt32();
            return v;
            }
        private static void WriteRecord(BinaryWriter w,ResearchOrder v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.Id);
            w.Write((int)v.Kind);
            w.Write(v.CenterId);
            Number(w,v.PaidCost);
            Number(w,v.Elapsed);
            Number(w,v.Duration);
            w.Write(v.Active);
            w.Write(v.Complete);
            }
        private static ResearchOrder ReadResearchOrder(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new ResearchOrder());
            v.Id=r.ReadInt64();
            v.Kind=EnumValue<PlayableResearchKind>(r);
            v.CenterId=r.ReadInt32();
            v.PaidCost=Number(r);
            v.Elapsed=Number(r);
            v.Duration=Number(r);
            v.Active=Boolean(r);
            v.Complete=Boolean(r);
            return v;
            }
        private static void WriteRecord(BinaryWriter w,RefineryUpgrade v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.TermsRevision);
            Number(w,v.PaidCost);
            Number(w,v.Duration);
            Number(w,v.Elapsed);
            w.Write(v.Complete);
            }
        private static RefineryUpgrade ReadRefineryUpgrade(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new RefineryUpgrade());v.TermsRevision=r.ReadInt32();
            v.PaidCost=Number(r);
            v.Duration=Number(r);
            v.Elapsed=Number(r);
            v.Complete=Boolean(r);
            return v;
            }
        private static void WriteRecord(BinaryWriter w,SaleState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.TermsRevision);
            Number(w,v.Elapsed);
            Number(w,v.Duration);
            }
        private static SaleState ReadSaleState(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new SaleState());v.TermsRevision=r.ReadInt32();
            v.Elapsed=Number(r);
            v.Duration=Number(r);
            return v;
            }
        private static void WriteRecord(BinaryWriter w,RepairState v) {w.Write(v!=null);
            if(v==null)return;
            w.Write(v.TermsRevision);
            String(w,v.AllocationReceipt);Number(w,v.MissingHealth);
            Number(w,v.TotalCost);
            Number(w,v.Duration);
            Number(w,v.PaidSeconds);
            Number(w,v.SettlementElapsed);
            w.Write(v.Waiting);
            }
        private static RepairState ReadRepairState(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new RepairState());v.TermsRevision=r.ReadInt32();
            v.AllocationReceipt=String(r);v.MissingHealth=Number(r);
            v.TotalCost=Number(r);
            v.Duration=Number(r);
            v.PaidSeconds=Number(r);
            v.SettlementElapsed=Number(r);
            v.Waiting=Boolean(r);
            return v;
            }
        private static void WriteRecord(BinaryWriter w,Rocket v) {w.Write(v!=null);
            if(v==null)return;
            WorldWire.Write(w,v.Flight);
            WorldWire.Write(w,v.Predicted);
            Number(w,v.Elapsed);
            Number(w,v.Radius);
            Number(w,v.BlastRadius);
            Number(w,v.MarkerStartRadius);
            Number(w,v.MarkerOpacity);
            Number(w,v.BuildingHeight);
            w.Write(v.BuildingTarget);
            }
        private static Rocket ReadRocket(BinaryReader r) {if(!Boolean(r))return null;
            var v=Record(r,()=>new Rocket());
            v.Flight=ReadFlight(r);
            v.Predicted=ReadBallisticContact(r);
            v.Elapsed=Number(r);
            v.Radius=Number(r);
            v.BlastRadius=Number(r);
            v.MarkerStartRadius=Number(r);
            v.MarkerOpacity=Number(r);
            v.BuildingHeight=Number(r);
            v.BuildingTarget=Boolean(r);
            return v;
            }
    }
}
