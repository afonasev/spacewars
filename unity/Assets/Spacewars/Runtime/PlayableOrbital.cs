using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        private PlayableProfile orbitalProfile;private PlayableProfileData orbitalData;
        private PlayableProfileData OrbitalData{get{if(!ReferenceEquals(orbitalProfile,profile)){orbitalProfile=profile;orbitalData=profile.CopyData();}return orbitalData;}}
        private readonly Dictionary<PlayableOwner,OrbitalEscalationState> orbital=new Dictionary<PlayableOwner,OrbitalEscalationState>();
        private OrbitalEscalationState Orbital(PlayableOwner owner)
        {if(!orbital.TryGetValue(owner,out var value))orbital.Add(owner,value=new OrbitalEscalationState(offline?.ProvingGround!=null,profile.UsesCompactOrbitalProgression));return value;}
        private void CreditOrbital(PlayableOwner? owner,PlayableOwner victim,double amount)
        {if(owner.HasValue&&HasOwner(owner.Value)&&Hostile(owner.Value,victim)&&amount>0)Orbital(owner.Value).Damage(amount,OrbitalData);}
        private sealed class Scan
        {
            internal PlayableOwner Owner;internal NavPoint Point;internal double Radius,Remaining,Duration;
            // Derived immutable draw data only; never serialized or gameplay authority.
            internal PlayableProfile DrawProfile;internal double DrawRemaining=-1;
            internal ScanPhase Phase;internal NavPoint[] Rim;
        }
        private struct ScanViewCache
        {internal TeamVisionSnapshot Vision;internal PlayableProfile Profile;internal OrbitalDrawView View;}
        private readonly Dictionary<int,ScanViewCache> scanViews=new Dictionary<int,ScanViewCache>();
        private readonly List<Scan> scans=new List<Scan>();
        private readonly ScanWorkspace scanWorkspace = new ScanWorkspace();

        // The workspace holds no reference to simulation. Concurrent reads of different
        // phases may borrow separate buffers; at most one spare remains per match.
        private sealed class ScanWorkspace
        {
            private List<OrbitalScanTriangle> spare;
            internal OrbitalScanTriangle[] Build(ScanPhase phase)
            {
                var faces = System.Threading.Interlocked.Exchange(ref spare, null) ?? new List<OrbitalScanTriangle>(96*12*2+2*8*96*2);
                try { return BuildScanFaces(phase, faces); }
                finally
                {
                    faces.Clear();
                    System.Threading.Interlocked.CompareExchange(ref spare, faces, null);
                }
            }
        }

        private sealed class ScanPhase
        {
            internal readonly NavPoint Point;
            internal readonly double Radius, Remaining, Duration, Envelope, RimOpacity, SweepSeconds, SectorDegrees, CoreDegrees, TrailOpacity, WaveOpacity, WaveSeconds, Opacity;
            internal readonly NavPoint[] Rim;
            internal readonly Lazy<OrbitalScanTriangle[]> Faces;

            internal ScanPhase(Scan source, PlayableProfileData data, double envelope, ScanWorkspace scratch)
            {
                Point=source.Point; Radius=source.Radius; Remaining=source.Remaining; Duration=source.Duration;
                Envelope=envelope; RimOpacity=data.orbitalScanOpacity*data.orbitalScanRimOpacity*envelope;
                Opacity=data.orbitalScanOpacity; SweepSeconds=data.orbitalScanSweepSeconds;
                SectorDegrees=data.orbitalScanSectorDegrees; CoreDegrees=data.orbitalScanCoreDegrees;
                TrailOpacity=data.orbitalScanTrailOpacity; WaveOpacity=data.orbitalScanWaveOpacity; WaveSeconds=data.orbitalScanWaveSeconds;
                if(source.Rim==null)
                {
                    source.Rim=new NavPoint[129];
                    for(int i=0;i<source.Rim.Length;i++)
                        source.Rim[i]=new NavPoint(Point.X+Math.Cos(i*Math.PI/64)*Radius,Point.Z+Math.Sin(i*Math.PI/64)*Radius);
                }
                Rim=source.Rim;
                Faces=new Lazy<OrbitalScanTriangle[]>(()=>scratch.Build(this));
            }
        }

        private readonly struct VisibleScan
        {
            internal readonly ScanPhase Phase;
            internal readonly VisionSource[] Sources;
            internal readonly bool Whole;
            internal VisibleScan(ScanPhase phase, VisionSource[] sources, bool whole)
            { Phase=phase; Sources=sources; Whole=whole; }
        }

        private OrbitalScanSnapshot[] TeamOrbitalScans(PlayableOwner owner)=>scans.Where(s=>s.Remaining>0&&TeamOf(s.Owner)==TeamOf(owner)).Select(s=>new OrbitalScanSnapshot(s.Owner,s.Point,s.Radius)).ToArray();
        private void AdvanceOrbital(double dt)
        {AdvanceUnitImmobility(dt);foreach(int id in systemFailures.Where(p=>p.Value<=elapsed||!buildings.ContainsKey(p.Key)).Select(p=>p.Key).ToArray())systemFailures.Remove(id);if(scans.Count>0)scanViews.Clear();foreach(var scan in scans)scan.Remaining=Math.Max(0,scan.Remaining-dt);if(scans.RemoveAll(s=>s.Remaining<=1e-9)>0)visionInputProfile=null;if(orbital.Count==0)return;var data=OrbitalData;foreach(var state in orbital.Values)state.Advance(dt,data);}
        private OrbitalEscalationSnapshot OrbitalView(PlayableOwner owner)
        {
            var state = offline?.ProvingGround != null ? Orbital(owner) :
                orbital.TryGetValue(owner,out var saved) ? saved : new OrbitalEscalationState(compact:profile.UsesCompactOrbitalProgression);
            var vision = Vision(owner);
            return state.Snapshot(OrbitalData,ReinforcementQuote(owner),VisibleRepairRims(vision),VisibleRepairedUnits(vision),ProjectNuclearStrikes(owner,vision),VisibleMatrixPulses(vision),VisibleMatrixUnits(vision));
        }
        private PlayableCommandStatus ChooseOrbital(PlayableOwner owner,int id)=>!eliminated.Contains(owner)&&Orbital(owner).Choose(id)?PlayableCommandStatus.Applied:PlayableCommandStatus.Rejected;
        private PlayableCommandStatus ReplaceOrbital(PlayableOwner owner,PlayableCommand command)
        {
            bool human=offline==null?owner==PlayableOwner.Player:offline.Roster[(int)owner].Control==OfflineControl.Human;
            if(!human||eliminated.Contains(owner)||command.Origin==PlayableOrderOrigin.Ai||command.EntityIds.Count!=0||
                !Orbital(owner).Replace(command.SlotId,command.ParentId,command.TargetId,OrbitalData))
                return PlayableCommandStatus.Rejected;

            if(command.ParentId==OrbitalAbilities.Reinforcement) CancelReinforcement(owner);
            return PlayableCommandStatus.Applied;
        }

        private PlayableCommandStatus UseOrbital(PlayableOwner owner,int id,NavPoint target) => UseOrbitalAt(owner,id,target,null);
        private PlayableCommandStatus UseOrbitalAt(PlayableOwner owner,int id,NavPoint target,NavLocation? location)
        {
            if(id==OrbitalAbilities.ControlHack||id==OrbitalAbilities.AcceleratedProduction)return PlayableCommandStatus.InvalidTarget;
            if((id==1||id==2||id==OrbitalAbilities.SystemFailure)&&(double.IsNaN(target.X)||double.IsNaN(target.Z)||double.IsInfinity(target.X)||double.IsInfinity(target.Z)||Math.Abs(target.X)>profile.ArenaHalfExtent||Math.Abs(target.Z)>profile.ArenaHalfExtent))return PlayableCommandStatus.InvalidTarget;
            if(id==2 && !location.HasValue && profile.AuthoredMap is ILayeredPlayableTerrain && profile.AuthoredMap.TryLocate(target,0,out var resolved))
                location=resolved;
            if(id==2&&!ValidMinePlacement(owner,target,location))return PlayableCommandStatus.InvalidTarget;
            if(id==OrbitalAbilities.SystemFailure){RefreshVision();if(!Vision(owner).IsVisible(target))return PlayableCommandStatus.InvalidTarget;}
            var disabledTargets=id==OrbitalAbilities.SystemFailure?SystemFailureTargets(owner,target):null;
            if(disabledTargets!=null&&disabledTargets.Length==0)return PlayableCommandStatus.InvalidTarget;
            if(eliminated.Contains(owner)||!Orbital(owner).Use(id,OrbitalData))return PlayableCommandStatus.Rejected;
            if(id==1){scanViews.Clear();scans.Add(new Scan{Owner=owner,Point=target,Radius=OrbitalData.orbitalScanRadius,Remaining=OrbitalData.orbitalScanSeconds,Duration=OrbitalData.orbitalScanSeconds});visionInputProfile=null;RefreshVision();}
            if(id==2){if(location.HasValue)PlaceMineAt(owner,target,location);else PlaceMine(owner,target);}
            if(disabledTargets!=null){foreach(int targetId in disabledTargets){boosts.Remove(targetId);systemFailures[targetId]=Math.Max(systemFailures.TryGetValue(targetId,out var until)?until:0,elapsed+OrbitalData.orbitalSystemFailureSeconds);}Sound(PlayableSoundKind.OrbitalSystemsDisabled,target,PlayableEntityKind.Tank,owner);}
            if(id==1||id==2)Sound(id==1?PlayableSoundKind.OrbitalScanApplied:PlayableSoundKind.OrbitalMineInstalled,target,PlayableEntityKind.Tank,owner);
            return PlayableCommandStatus.Applied;
        }
        private double ScanEnvelope(Scan scan)
        {
            double t=Math.Min((scan.Duration-scan.Remaining)/OrbitalData.orbitalScanFadeSeconds,scan.Remaining/OrbitalData.orbitalScanFadeSeconds);
            t=Math.Max(0,Math.Min(1,t));return t*t*(3-2*t);
        }
        private OrbitalScanLine[] ScanLines(TeamVisionSnapshot vision)=>CaptureScanView(vision).Read().Lines;
        private OrbitalScanTriangle[] ScanTriangles(TeamVisionSnapshot vision)=>CaptureScanView(vision).Read().Faces;
        private OrbitalDrawView CaptureScanView(TeamVisionSnapshot vision)
        {
            if(scans.Count==0)return OrbitalDrawView.Empty;
            if(scanViews.TryGetValue(vision.Team,out var cached)&&ReferenceEquals(cached.Vision,vision)&&ReferenceEquals(cached.Profile,profile))return cached.View;
            List<VisibleScan> visible=null;
            foreach(var scan in scans)
            {
                List<VisionSource> candidates=null;bool whole=false;
                for(int i=0;i<vision.Sources.Count;i++)
                {
                    var source=vision.Sources[i];double x=source.Position.X-scan.Point.X,z=source.Position.Z-scan.Point.Z,distance=x*x+z*z;
                    double reach=scan.Radius+Math.Sqrt(source.Radius*source.Radius+1e-9);
                    if(distance>reach*reach)continue;
                    (candidates??=new List<VisionSource>()).Add(source);
                    double margin=source.Radius-scan.Radius;
                    if(margin>=0&&distance<=margin*margin)whole=true;
                }
                if(candidates==null)continue;
                if(scan.Phase==null||scan.DrawRemaining!=scan.Remaining||!ReferenceEquals(scan.DrawProfile,profile))
                {
                    scan.Phase=new ScanPhase(scan,OrbitalData,ScanEnvelope(scan),scanWorkspace);
                    scan.DrawRemaining=scan.Remaining;scan.DrawProfile=profile;
                }
                (visible??=new List<VisibleScan>()).Add(new VisibleScan(scan.Phase,candidates.ToArray(),whole));
            }
            var view=visible==null?OrbitalDrawView.Empty:MakeScanView(visible.ToArray(),scans.Count==1);
            scanViews[vision.Team]=new ScanViewCache{Vision=vision,Profile=profile,View=view};
            return view;
        }

        // Deliberately static: a consumer can outlive the match, its sight and its profile.
        private static OrbitalDrawView MakeScanView(VisibleScan[] visible,bool single)
            =>OrbitalDrawView.Capture(()=>RenderScanView(visible,single));

        private static OrbitalDrawView.Buffers RenderScanView(VisibleScan[] visible,bool single)
        {
            var lines=new List<OrbitalScanLine>();
            List<OrbitalScanTriangle> faces=null;
            OrbitalScanTriangle[] directFaces=null;
            foreach(var item in visible)
            {
                var phase=item.Phase;
                var source=phase.Faces.Value;
                if(item.Whole&&single)directFaces=source;
                else
                {
                    faces??=new List<OrbitalScanTriangle>();
                    if(item.Whole)faces.AddRange(source);
                    else foreach(var f in source)if(OrbitalScanVisibility.Covered(f.A,f.B,f.C,item.Sources))faces.Add(f);
                }
                for(int i=0;i<128;i++)if(i%16>0&&i%16<15)
                    lines.AddRange(OrbitalScanVisibility.Clip(phase.Rim[i],phase.Rim[i+1],phase.RimOpacity,item.Sources));
            }
            return new OrbitalDrawView.Buffers(lines.ToArray(),directFaces??faces.ToArray());
        }

        private readonly struct ScanVertex
        {
            internal readonly NavPoint Point;
            internal readonly double Opacity, Highlight;

            internal ScanVertex(NavPoint center, NavPoint direction, double radius, double opacity, double highlight)
            {
                Point = new NavPoint(center.X + direction.X * radius, center.Z + direction.Z * radius);
                Opacity = opacity;
                Highlight = highlight;
            }
        }

        private static OrbitalScanTriangle[] BuildScanFaces(ScanPhase scan, List<OrbitalScanTriangle> faces)
        {
            double envelope = scan.Envelope * scan.Opacity;
            if (envelope <= 0) return Array.Empty<OrbitalScanTriangle>();

            const int sectors = 96, beamBands = 12, waveBands = 8;

            void Face(ScanVertex a, ScanVertex b, ScanVertex c)
            {
                if (Math.Max(a.Opacity, Math.Max(b.Opacity, c.Opacity)) > 1e-5)
                    faces.Add(new OrbitalScanTriangle(a.Point, b.Point, c.Point, a.Opacity, a.Highlight,
                        b.Opacity, b.Highlight, c.Opacity, c.Highlight));
            }
            void Quad(ScanVertex a, ScanVertex b, ScanVertex c, ScanVertex d, double inner, double outer)
            {
                if (inner < 0 || outer > scan.Radius || inner >= outer) return;
                if (inner > 0) Face(a, b, c);
                Face(b, d, c);
            }

            double age = scan.Duration - scan.Remaining;
            double head = age / scan.SweepSeconds * Math.PI * 2;
            double span = scan.SectorDegrees * Math.PI / 180;
            double core = scan.CoreDegrees * Math.PI / 180;
            Span<double> radii = stackalloc double[beamBands + 1];
            Span<double> edge = stackalloc double[beamBands + 1];
            for (int j = 0; j <= beamBands; j++)
            {
                radii[j] = scan.Radius * j / beamBands;
                edge[j] = Math.Sqrt(Math.Max(0, Math.Sin(Math.PI * radii[j] / scan.Radius)));
            }

            // Adjacent sectors and bands share vertices. Keep the two columns needed to
            // emit the original triangle order, with one light evaluation per vertex.
            Span<ScanVertex> last = stackalloc ScanVertex[beamBands + 1];
            Span<ScanVertex> next = stackalloc ScanVertex[beamBands + 1];
            for (int i = 0; i <= sectors; i++)
            {
                double angle = head - span + (span + core * 3) * i / sectors;
                var direction = new NavPoint(Math.Cos(angle), Math.Sin(angle));
                double delta = angle - head;
                double bright = Math.Exp(-delta * delta / (2 * core * core));
                double tail = delta < 0 ? scan.TrailOpacity * Math.Pow(Math.Max(0, 1 + delta / span), 2) : 0;
                for (int j = 0; j <= beamBands; j++)
                    next[j] = new ScanVertex(scan.Point, direction, radii[j], envelope * (bright + tail) * edge[j], bright);
                if (i > 0)
                    for (int j = 0; j < beamBands; j++)
                        Quad(last[j], next[j], last[j + 1], next[j + 1], radii[j], radii[j + 1]);
                var swap = last;
                last = next;
                next = swap;
            }

            // Wave brightness depends only on the ring. Adjacent bands share that ring.
            Span<NavPoint> directions = stackalloc NavPoint[sectors + 1];
            for (int i = 0; i <= sectors; i++)
            {
                double angle = i * Math.PI / 48;
                directions[i] = new NavPoint(Math.Cos(angle), Math.Sin(angle));
            }
            Span<ScanVertex> innerRing = stackalloc ScanVertex[sectors + 1];
            Span<ScanVertex> outerRing = stackalloc ScanVertex[sectors + 1];
            for (int wave = 0; wave < 2; wave++)
            {
                double phase = (age / scan.WaveSeconds + wave / 2d) % 1;
                double radius = phase * scan.Radius, inner = 0;
                for (int band = 0; band <= waveBands; band++)
                {
                    double outer = radius + (band - 4) / 4d * scan.Radius / 16;
                    double x = (outer - radius) * 16 / scan.Radius;
                    double opacity = envelope * scan.WaveOpacity * Math.Exp(-x * x * 5) * Math.Sin(Math.PI * phase);
                    for (int i = 0; i <= sectors; i++)
                        outerRing[i] = new ScanVertex(scan.Point, directions[i], outer, opacity, 0);
                    if (band > 0)
                        for (int i = 0; i < sectors; i++)
                            Quad(innerRing[i], innerRing[i + 1], outerRing[i], outerRing[i + 1], inner, outer);
                    var swap = innerRing;
                    innerRing = outerRing;
                    outerRing = swap;
                    inner = outer;
                }
            }
            return faces.ToArray();
        }
        private void WriteOrbital(BinaryWriter w)
        {
            bool reinforcement=HasReinforcementState;
            var frozen=immobilityUntil>elapsed?units.Values.Where(Frozen).OrderBy(u=>u.Id).ToArray():Array.Empty<Unit>();
            bool stasis=frozen.Length!=0||orbital.Values.Any(state=>state.ProvingGroundStasisRecovery>0);
            bool nanobots=repairFields.Count>0||orbital.Values.Any(state=>state.ProvingGroundRepairRecovery>0);
            bool boost=boosts.Count>0||boostWear.Count>0||orbital.Values.Any(state=>state.ProvingGroundProductionRecovery>0);
            bool matrix=nuclearStrikes.Any(strike=>strike.MatrixDecisions!=0)||matrixPulses.Count>0||matrixShields.Count>0||orbital.Values.Any(state=>state.MatrixRecovery>0);
            bool nuclear=matrix||nuclearStrikes.Count>0||nuclearEvacuations.Keys.Any(id=>units.ContainsKey(id))||orbital.Values.Any(state=>state.ProvingGroundNuclearRecovery>0);
            bool contacts=matrixShields.Any(pair=>units.ContainsKey(pair.Key) && pair.Value.Contacts.Count>0);
            w.Write(contacts?0x4f52423b:matrix?0x4f52423a:nuclear?0x4f524239:boost?0x4f524238:nanobots?0x4f524237:stasis?0x4f524236:reinforcement?0x4f524235:0x4f524234);w.Write(orbital.Count);
            foreach(var pair in orbital.OrderBy(x=>(int)x.Key)){
                w.Write((int)pair.Key);w.Write(pair.Value.Level);WorldWire.Number(w,pair.Value.Progress);WorldWire.Number(w,pair.Value.CommonRemaining);
                for(int i=0;i<OrbitalEscalationState.StoredChoiceCount;i++){w.Write(pair.Value.Choice(i));WorldWire.Number(w,pair.Value.Recovery(i));}
            }
            w.Write(scans.Count);foreach(var scan in scans){w.Write((int)scan.Owner);WorldWire.Number(w,scan.Point.X);WorldWire.Number(w,scan.Point.Z);WorldWire.Number(w,scan.Radius);WorldWire.Number(w,scan.Remaining);WorldWire.Number(w,scan.Duration);}
            var disabled=systemFailures.Where(p=>buildings.ContainsKey(p.Key)&&p.Value>elapsed).OrderBy(p=>p.Key).ToArray();w.Write(disabled.Length);foreach(var pair in disabled){w.Write(pair.Key);WorldWire.Number(w,pair.Value);}
            if(stasis||nanobots||boost||nuclear)w.Write(reinforcement);
            if(reinforcement)WriteReinforcement(w);
            if(stasis||nanobots||boost||nuclear)WriteStasis(w,frozen);
            if(boost||nuclear)w.Write(nanobots);
            if(nanobots)WriteRepairNanobots(w);
            if(nuclear)w.Write(boost);
            if(boost)WriteBoosts(w);
            if(nuclear)WriteNuclearStrikes(w);
            if(matrix)WriteMatrix(w,contacts);
        }
        private void ReadOrbital(BinaryReader r)
        {
            int format=r.ReadInt32();if(format!=0x4f524233&&format!=0x4f524234&&format!=0x4f524235&&format!=0x4f524236&&format!=0x4f524237&&format!=0x4f524238&&format!=0x4f524239&&format!=0x4f52423a&&format!=0x4f52423b)throw new ArgumentException("Missing orbital state.");
            int count=r.ReadInt32();if(count<0||count>Owners.Count())throw new ArgumentException("Invalid orbital owner count.");
            for(int j=0;j<count;j++){
                var owner=WorldWire.EnumValue<PlayableOwner>(r);if(!HasOwner(owner)||orbital.ContainsKey(owner))throw new ArgumentException("Invalid orbital owner.");
                int level=r.ReadInt32();double progress=WorldWire.Number(r),common=WorldWire.Number(r);var ids=new int[OrbitalEscalationState.StoredChoiceCount];var times=new double[OrbitalEscalationState.StoredChoiceCount];
                for(int i=0;i<OrbitalEscalationState.StoredChoiceCount;i++){ids[i]=r.ReadInt32();times[i]=WorldWire.Number(r);}
                orbital.Add(owner,OrbitalEscalationState.Restore(level,progress,common,ids,times,OrbitalData,offline?.ProvingGround!=null));
            }
            int scanCount=r.ReadInt32();if(scanCount<0||scanCount>10000)throw new ArgumentException("Invalid scan count.");
            for(int i=0;i<scanCount;i++){
                var scan=new Scan{Owner=WorldWire.EnumValue<PlayableOwner>(r),Point=new NavPoint(WorldWire.Number(r),WorldWire.Number(r)),Radius=WorldWire.Number(r),Remaining=WorldWire.Number(r),Duration=WorldWire.Number(r)};
                if(!HasOwner(scan.Owner)||Math.Abs(scan.Point.X)>profile.ArenaHalfExtent||Math.Abs(scan.Point.Z)>profile.ArenaHalfExtent||scan.Radius<=0||scan.Remaining<=0||scan.Remaining>scan.Duration)throw new ArgumentException("Invalid scan state.");scans.Add(scan);
            }
            if(format>=0x4f524234){int disabled=r.ReadInt32();if(disabled<0||disabled>buildings.Count)throw new ArgumentException("Invalid system failure count.");for(int i=0;i<disabled;i++){int id=r.ReadInt32();double until=WorldWire.Number(r);if(!buildings.ContainsKey(id)||until<=elapsed||systemFailures.ContainsKey(id))throw new ArgumentException("Invalid system failure state.");systemFailures.Add(id,until);}}
            if(format==0x4f524235||format>=0x4f524236&&WorldWire.Boolean(r))ReadReinforcement(r);
            if(format>=0x4f524236)ReadStasis(r);
            if(format==0x4f524237||format>=0x4f524238&&WorldWire.Boolean(r))ReadRepairNanobots(r);
            if(format==0x4f524238||format>=0x4f524239&&WorldWire.Boolean(r))ReadBoosts(r);
            if(format>=0x4f524239)ReadNuclearStrikes(r);
            if(format>=0x4f52423a)ReadMatrix(r,format==0x4f52423b);
            visionInputProfile=null;
        }
    }
}
