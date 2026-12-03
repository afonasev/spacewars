using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private sealed class MatrixPulse
        {
            internal PlayableOwner Owner;
            internal NavLocation Center;
            internal double Start, Due;
            internal bool LostVision, Fired;
        }

        private sealed class MatrixShield
        {
            internal double Until, LastHit = -100;
            // Keep overlapping hits on different sides independent during their short visible life.
            internal readonly List<(double Time,double Bearing,double Elevation)> Contacts = new();
            internal void Contact(double time,double heading,BallisticPoint toward)
            {
                double horizontal=Math.Sqrt(toward.X*toward.X+toward.Z*toward.Z);
                if(horizontal+Math.Abs(toward.Y)<1e-8)return;
                double bearing=Angle(Math.Atan2(toward.Z,toward.X)-heading);
                double elevation=Math.Atan2(toward.Y,horizontal);
                Contacts.RemoveAll(hit=>time-hit.Time>=MatrixImpactView.Duration ||
                    Math.Abs(Angle(hit.Bearing-bearing))<.2 && Math.Abs(hit.Elevation-elevation)<.2);
                if(Contacts.Count==4)Contacts.RemoveAt(0);
                Contacts.Add((time,bearing,elevation));
            }
            internal MatrixUnitView View(int id,double time,double heading)
            {
                var hits=Contacts.Where(hit=>time-hit.Time<MatrixImpactView.Duration).Select(hit=>{
                    double yaw=hit.Bearing+heading,flat=Math.Cos(hit.Elevation);
                    return new MatrixImpactView(new BallisticPoint(flat*Math.Cos(yaw),Math.Sin(hit.Elevation),
                        flat*Math.Sin(yaw)),time-hit.Time);
                }).ToArray();
                return new MatrixUnitView(id,Until-time,time-LastHit,hits);
            }
        }

        private readonly List<MatrixPulse> matrixPulses = new List<MatrixPulse>();
        private readonly Dictionary<int,MatrixShield> matrixShields = new Dictionary<int,MatrixShield>();
        private const double MatrixFlashSeconds = .25;

        private PlayableCommandStatus UseProtectiveMatrix(PlayableOwner owner, PlayableCommand command)
        {
            var state = Orbital(owner);
            if (eliminated.Contains(owner) || !state.CanUse(OrbitalAbilities.ProtectiveMatrix))
                return PlayableCommandStatus.Rejected;
            RefreshVision();
            if (!OrbitalRepairNanobots.TryLocate(profile,command.Target,command.TargetLocation,out var center) ||
                !Vision(owner).IsVisible(center.Position)) return PlayableCommandStatus.InvalidTarget;
            state.Use(OrbitalAbilities.ProtectiveMatrix,OrbitalData);
            matrixPulses.Add(new MatrixPulse {Owner=owner,Center=center,Start=elapsed,Due=elapsed+OrbitalData.orbitalMatrixDelay});
            foreach (var recipient in Owners)
                MatchEvent(MatchEventKind.MatrixActivated,recipient,default,((Tick<<8)|(byte)owner)+1);
            return PlayableCommandStatus.Applied;
        }

        private double MatrixDamage(int id,double amount) =>
            matrixShields.TryGetValue(id,out var shield) && shield.Until>elapsed+1e-9 ?
                amount*(1-OrbitalData.orbitalMatrixAbsorption/100) : amount;

        private void AdvanceMatrix()
        {
            if(matrixShields.Count>0)
                foreach(int id in matrixShields.Where(pair=>pair.Value.Until<=elapsed+1e-9 || !units.ContainsKey(pair.Key)).Select(pair=>pair.Key).ToArray())
                    matrixShields.Remove(id);
            if(matrixPulses.Count==0)return;
            foreach(var pulse in matrixPulses)
            {
                if(pulse.Fired)continue;
                pulse.LostVision |= !Vision(pulse.Owner).IsVisible(pulse.Center.Position);
                if(elapsed+1e-9<pulse.Due)continue;
                pulse.Fired=true;
                if(pulse.LostVision)continue;
                foreach(var unit in units.Values)
                {
                    if(unit.Health<=0 || Hostile(pulse.Owner,unit.Owner) || !TryActor(unit.Id,out var actor) ||
                        !InsideRepairField(unit,actor,pulse.Center,OrbitalData.orbitalNuclearRadius))continue;
                    matrixShields[unit.Id]=new MatrixShield{Until=elapsed+OrbitalData.orbitalMatrixSeconds};
                }
            }
            matrixPulses.RemoveAll(pulse=>pulse.Fired && elapsed>=pulse.Due+MatrixFlashSeconds);
        }

        private MatrixPulseView[] VisibleMatrixPulses(PlayableVision vision) => matrixPulses.Count==0 ?
            Array.Empty<MatrixPulseView>() : matrixPulses.Where(pulse=>vision.IsVisible(pulse.Center.Position))
                .Select(pulse=>new MatrixPulseView(pulse.Center,pulse.Fired ? (elapsed-pulse.Due)/MatrixFlashSeconds :
                    (elapsed-pulse.Start)/(pulse.Due-pulse.Start),pulse.Fired)).ToArray();

        private MatrixUnitView[] VisibleMatrixUnits(PlayableVision vision) => matrixShields.Count==0 ?
            Array.Empty<MatrixUnitView>() : matrixShields.Where(pair=>TryActor(pair.Key,out var actor) && vision.IsVisible(actor.Position))
                .OrderBy(pair=>pair.Key).Select(pair=>pair.Value.View(pair.Key,elapsed,TryActor(pair.Key,out var body)?body.Heading:0)).ToArray();

        private void WriteMatrix(BinaryWriter writer,bool contacts)
        {
            foreach(var strike in nuclearStrikes)writer.Write((byte)strike.MatrixDecisions);
            writer.Write(matrixPulses.Count);
            foreach(var pulse in matrixPulses)
            {
                writer.Write((int)pulse.Owner);
                WorldWire.Number(writer,pulse.Center.Position.X);
                WorldWire.Number(writer,pulse.Center.Position.Z);
                WorldWire.String(writer,pulse.Center.SurfaceId);
                WorldWire.Number(writer,pulse.Start);
                WorldWire.Number(writer,pulse.Due);
                writer.Write(pulse.LostVision);
                writer.Write(pulse.Fired);
            }
            var shields=matrixShields.Where(pair=>units.ContainsKey(pair.Key)).OrderBy(pair=>pair.Key).ToArray();
            writer.Write(shields.Length);
            foreach(var pair in shields)
            {
                writer.Write(pair.Key);
                WorldWire.Number(writer,pair.Value.Until);
                WorldWire.Number(writer,pair.Value.LastHit);
                if(contacts)
                {
                    writer.Write((byte)pair.Value.Contacts.Count);
                    foreach(var hit in pair.Value.Contacts)
                    {
                        WorldWire.Number(writer,hit.Time);
                        WorldWire.Number(writer,hit.Bearing);
                        WorldWire.Number(writer,hit.Elevation);
                    }
                }
            }
            foreach(var pair in orbital.OrderBy(item=>(int)item.Key))WorldWire.Number(writer,pair.Value.MatrixRecovery);
        }

        private void ReadMatrix(BinaryReader reader,bool contacts)
        {
            foreach(var strike in nuclearStrikes)strike.MatrixDecisions=reader.ReadByte();
            int count=reader.ReadInt32();
            if(count<0||count>10000)throw new ArgumentException("Invalid matrix pulse count.");
            for(int i=0;i<count;i++)
            {
                var owner=WorldWire.EnumValue<PlayableOwner>(reader);
                var point=new NavPoint(WorldWire.Number(reader),WorldWire.Number(reader));
                var center=new NavLocation(point,WorldWire.String(reader));
                var pulse=new MatrixPulse{Owner=owner,Center=center,Start=WorldWire.Number(reader),Due=WorldWire.Number(reader),
                    LostVision=WorldWire.Boolean(reader),Fired=WorldWire.Boolean(reader)};
                if(!HasOwner(owner)||pulse.Due<=pulse.Start||!OrbitalRepairNanobots.TryLocate(profile,point,center,out _))
                    throw new ArgumentException("Invalid matrix pulse.");
                matrixPulses.Add(pulse);
            }
            int shields=reader.ReadInt32();
            if(shields<0||shields>units.Count)throw new ArgumentException("Invalid shield count.");
            for(int i=0;i<shields;i++)
            {
                int id=reader.ReadInt32();
                var shield=new MatrixShield{Until=WorldWire.Number(reader),LastHit=WorldWire.Number(reader)};
                if(!units.ContainsKey(id)||shield.Until<=elapsed||matrixShields.ContainsKey(id))throw new ArgumentException("Invalid shield.");
                if(contacts)
                {
                    int hitCount=reader.ReadByte();
                    if(hitCount>4)throw new ArgumentException("Invalid matrix contact count.");
                    for(int j=0;j<hitCount;j++)
                    {
                        double time=WorldWire.Number(reader),bearing=WorldWire.Number(reader),elevation=WorldWire.Number(reader);
                        if(time>elapsed || time<0 || Math.Abs(bearing)>Math.PI+1e-8 || Math.Abs(elevation)>Math.PI/2+1e-8)
                            throw new ArgumentException("Invalid matrix contact.");
                        shield.Contacts.Add((time,bearing,elevation));
                    }
                }
                matrixShields.Add(id,shield);
            }
            foreach(var pair in orbital.OrderBy(item=>(int)item.Key))pair.Value.RestoreMatrixRecovery(WorldWire.Number(reader));
        }
    }
}
