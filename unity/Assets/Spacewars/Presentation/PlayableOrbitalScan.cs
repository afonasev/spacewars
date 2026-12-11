using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Pool;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        internal static readonly Color InvalidOrbitalPreview = new Color(1,.3f,.15f);
        private int scanTargetAbility=1;
        private double TargetPreviewRadius=>NuclearTargeting||MatrixTargeting?ScanData.orbitalNuclearRadius:RepairNanobotsTargeting?ScanData.orbitalNanobotsRadius:scanTargetAbility==OrbitalAbilities.Stasis?ScanData.orbitalStasisRadius:scanTargetAbility==OrbitalAbilities.SystemFailure?ScanData.orbitalSystemFailureRadius:scanTargetAbility==2?ScanData.orbitalMineBlastRadius:ScanData.orbitalScanRadius;
        private bool BoostTargeting=>scanTargetAbility==OrbitalAbilities.AcceleratedProduction;
        private bool scanTargeting,scanTargetPad,scanReleased,scanPendingTab;
        private long scanPendingSequence=-1,scanAppliedTick=-1,scanGeneration=-1;
        private NavPoint scanPendingPoint;
        private VisualElement scanLayer;
        private readonly Dictionary<(double,double),Vector2> scanProjectionCache=new Dictionary<(double,double),Vector2>();
        private PlayableProfile scanProfile;private PlayableProfileData scanData;
        private PlayableProfileData ScanData{get{if(!ReferenceEquals(scanProfile,profile)){scanProfile=profile;scanData=profile.CopyData();}return scanData;}}
        private void BeginScanTarget(bool pad)=>BeginOrbitalTarget(pad,1);
        private void BeginOrbitalTarget(bool pad,int ability)
        {
            if(ReinforcementTargeting&&ability!=OrbitalAbilities.Reinforcement)CancelScanTarget();
            confirmedMatrixCenter=null;
            abilityTargetFailure=null;abilityCompletionUntil=0;scanTargetAbility=ability;scanTargetPad=pad;scanTargeting=true;scanReleased=false;scanGeneration=generation;
            if(orbitalOpen)CloseOrbital();input.ClearMode();battleGestures.Cancel();battleRing.style.display=DisplayStyle.None;root.Focus();
            notice=""; // The persistent targeting header owns ability instructions.
        }
        private void BeginMineTarget(bool pad)=>BeginOrbitalTarget(pad,2);
        private bool CancelScanTarget()
        {
            if(!scanTargeting)return false;
            ReturnReinforcementPayment();
            ClearScanTarget();
            return true;
        }
        private void ClearScanTarget()
        {
            abilityTargetFailure=null;abilityCompletionUntil=0;scanTargeting=false;scanPendingSequence=-1;scanAppliedTick=-1;notice="";
            confirmedMatrixCenter=null;
            if(abilityTargetReason!=null)abilityTargetReason.style.display=DisplayStyle.None;
            compactMap?.SetScanPreview(null,0);tacticalMap?.SetScanPreview(null,0);
            world?.HideReinforcementPreviewModels();
            compactMap?.SetReinforcementPreview(null,default,0,false);tacticalMap?.SetReinforcementPreview(null,default,0,false);
        }
        private bool ScanPointer(Vector2 at,bool left,bool down,bool alt)
        {
            if(!scanTargeting||orbitalOpen)return false;
            if(scanTargetPad)return true;
            if(down){if(!left)CancelScanTarget();else if(MapAt(at)!=3&&(MapAt(at)>0||!OverUi(at)))ConfirmOrbitalTarget(MapAt(at)>0?MapGround(MapAt(at),at):Ground(at),MapAt(at)==2,MapAt(at)==0?Pick(at,false):0);}
            return true;
        }
        private int HackTargetAt(NavPoint point)
        {
            double Distance(NavPoint p)=>(p.X-point.X)*(p.X-point.X)+(p.Z-point.Z)*(p.Z-point.Z);
            return view.Entities.Where(e=>e.Health>0&&view.Vision.IsVisible(e.Position)&&Distance(e.Position)<=Math.Pow(PlayableUnitRules.Radius(profile,e.Kind),2)).Select(e=>new{e.Id,e.Position})
                .Concat(view.Buildings.Where(b=>b.Health>0&&b.Kind==PlayableBuildingKind.Mine&&view.Vision.IsVisible(b.Position)&&Distance(b.Position)<=Math.Pow(TerritoryRules.Radius(profile,b.Kind),2)).Select(b=>new{b.Id,b.Position}))
                .OrderBy(e=>Distance(e.Position)).ThenBy(e=>e.Id).Select(e=>e.Id).FirstOrDefault();
        }
        private void ConfirmScan(NavPoint point,bool tab)=>ConfirmOrbitalTarget(point,tab,0);
        private void ConfirmOrbitalTarget(NavPoint point,bool tab,int entityId)
        {
            if(!scanTargeting||scanPendingSequence>=0||confirmedMatrixCenter.HasValue||!CanOrbital)return;
            if(entityId==0)
            {
                if(scanTargetAbility==OrbitalAbilities.ControlHack)entityId=HackTargetAt(point);
                if(BoostTargeting)entityId=BoostTargetAt(point);
            }
            AbilityTargetFeedback(point,entityId,out bool allowed,out _);
            if(!allowed)return;
            abilityTargetFailure=null;
            var intent=new PlayableCommand(generation,0,LocalOwnerId,PlayableCommandKind.UseOrbital,scanTargetAbility==OrbitalAbilities.ControlHack||BoostTargeting||scanTargetAbility==OrbitalAbilities.Stasis&&StasisHawk(entityId)!=null?new[]{entityId}:null,target:point,targetId:scanTargetAbility);
            if((scanTargetAbility==2||ReinforcementTargeting||RepairNanobotsTargeting||MatrixTargeting||NuclearTargeting||scanTargetAbility==OrbitalAbilities.Stasis&&StasisHawk(entityId)==null) &&
                TryRepairTarget(point,out var repairLocation))
            {
                intent=intent.WithResolvedLocation(repairLocation);
                if(MatrixTargeting)confirmedMatrixCenter=repairLocation;
            }
            QueueHumanIntent(intent,(sent,result)=>{
            if(!result.Accepted){confirmedMatrixCenter=null;abilityTargetFailure=notice=Friendly(result.Status);return;}
            scanPendingSequence=sent.Sequence;scanPendingPoint=point;scanPendingTab=tab;noticeSequence=sent.Sequence;});
        }
        private void ObserveScanReceipts(IEnumerable<PlayableCommandReceipt> receipts)
        {
            ObserveReinforcementReceipts(receipts);
            ObserveOrbitalReplacementReceipts(receipts);
            if(scanPendingSequence<0)return;
            var receipt=receipts.FirstOrDefault(r=>r.Sequence==scanPendingSequence&&r.OwnerId==LocalOwnerId);if(receipt==null)return;
            if(receipt.Status!=PlayableCommandStatus.Applied){
                confirmedMatrixCenter=null;
                scanPendingSequence=-1;
                notice=scanTargetAbility==2
                    ? view.Vision.IsVisible(scanPendingPoint)&&MineTooCloseToVisibleEnemy(scanPendingPoint)?MineTooCloseMessage:"Здесь нельзя установить мину"
                    : ReinforcementTargeting&&receipt.Status==PlayableCommandStatus.InvalidTarget?"Здесь нельзя разместить всю волну"
                    : scanTargetAbility==OrbitalAbilities.SystemFailure&&receipt.Status==PlayableCommandStatus.InvalidTarget
                        ? view.Vision.IsVisible(scanPendingPoint)?"В области нет подходящих вражеских зданий":"Сбой систем — только в текущем обзоре"
                        : Friendly(receipt.Status);
                if(abilityPreviousPoint.HasValue&&abilityPreviousPoint.Value.Equals(scanPendingPoint))abilityTargetFailure=notice;
                return;
            }
            scanAppliedTick=receipt.AppliedTick;CompleteScanReceipt();
        }
        private void CompleteScanReceipt()
        {
            // Receipt draining can race a snapshot read. Do not close TAB onto the
            // older fog projection; wait until this owner's applied state arrives.
            if(scanAppliedTick<0||view==null||view.Tick<scanAppliedTick||!view.Orbital.Abilities.Any(a=>a.Id==scanTargetAbility&&a.Remaining>0))return;
            scanPendingSequence=scanAppliedTick=-1;
            confirmedMatrixCenter=null;
            if(scanPendingTab){CloseMap();if(scanTargetAbility!=OrbitalAbilities.ControlHack)FocusScanPoint(scanPendingPoint);}
            abilityCompletionUntil=Time.unscaledTimeAsDouble+ScanData.orbitalUiPulseSeconds;abilityTargetFailure=null;scanTargeting=false;notice="";compactMap?.SetScanPreview(null,0);tacticalMap?.SetScanPreview(null,0);
        }
        private void FocusScanPoint(NavPoint point)
        {
            var destination=world.Point(point);var ray=cameraView.ScreenPointToRay(SeatScreenCenter);
            if(new Plane(Vector3.up,destination).Raycast(ray,out float distance)){
                var hit=ray.GetPoint(distance);cameraView.transform.position+=new Vector3(destination.x-hit.x,0,destination.z-hit.z);
            }
            padCursorGround=point;battleCursor=SeatScreenCenter;
        }
        private bool PollScanTargetPad(Gamepad pad)
        {
            if(!scanTargeting||!scanTargetPad)return false;
            if(!scanReleased){if(!pad.buttonSouth.isPressed&&!pad.buttonEast.isPressed&&!pad.leftTrigger.isPressed)scanReleased=true;return true;}
            if(pad.startButton.wasPressedThisFrame){if(!ReinforcementTargeting)CancelScanTarget();(localCoordinator??this).PauseFrom(this,true);}
            else if(pad.buttonEast.wasPressedThisFrame)CancelScanTarget();
            else if(pad.selectButton.wasPressedThisFrame)ToggleMap();
            else if(!TacticalRosterOnly&&pad.buttonSouth.wasPressedThisFrame)ConfirmOrbitalTarget(padCursorGround,mapOpen,mapOpen?0:OrdinaryPadHit());
            return true;
        }
        private void UpdateScanPresentation()
        {
            if(root==null||view==null)return;
            if(scanGeneration!=generation){reinforcementCancelling=false;CancelScanTarget();}
            else if(!CanOrbital&&!ReinforcementTargeting)CancelScanTarget();
            RestoreReinforcementTargeting();
            CompleteScanReceipt();
            UpdateAbilityTargetingHud();
            if(scanLayer==null){scanLayer=new VisualElement{name="orbital-scan-world",pickingMode=PickingMode.Ignore};AbsoluteFill(scanLayer);scanLayer.style.overflow=Overflow.Hidden;scanLayer.generateVisualContent+=DrawScanWorld;root.Insert(0,scanLayer);}
            NavPoint? preview=ScanPreviewPoint();UpdateRepairSigns();UpdateNuclearPresentation();UpdateMatrixModels();bool paint=view.Orbital.MatrixPulses.Count>0||view.Orbital.MatrixUnits.Count>0||view.Orbital.NuclearStrikes.Count>0||view.Orbital.RepairRims.Count>0||repairSigns.Count>0||view.ScanTriangles.Count>0||view.ScanLines.Count>0||preview.HasValue||scanTargeting&&(scanTargetAbility==OrbitalAbilities.ControlHack||BoostTargeting);
            bool show=paint&&!mapOpen&&!inLobby&&!preparing&&!MenuOwnsInput&&!ResultsVisible;
            scanLayer.style.display=show?DisplayStyle.Flex:DisplayStyle.None;if(show)scanLayer.MarkDirtyRepaint();if(!paint)scanProjectionCache.Clear();
            SetOrbitalMapPreview(compactMap,preview);
            SetOrbitalMapPreview(tacticalMap,preview);
            bool reinforcement=ReinforcementTargeting&&preview.HasValue;
            bool valid=false;
            var points=reinforcement?ReinforcementPreview(preview.Value,out valid):null;
            var kind=view.Orbital.ReinforcementQuote.Kind;
            bool showModels=reinforcement&&show&&!orbitalOpen&&CanOrbital;
            world?.SetReinforcementPreviewModels(showModels?points:null,kind,
                showModels&&RadialActionPresentation.Upgraded(kind,view.OwnerResearch,profile),valid,cameraView,reinforcement && TryRepairTarget(preview.Value,out var center)?center.SurfaceId:null);
            double footprint=reinforcement?PlayableUnitRules.Radius(profile,kind):0;
            compactMap?.SetReinforcementPreview(points,kind,footprint,valid);
            tacticalMap?.SetReinforcementPreview(points,kind,footprint,valid);
        }
        private void SetOrbitalMapPreview(PlayableMapSurface map,NavPoint? point,bool showProximityBlockers=true)
        {
            if(map==null)return;
            bool blocked=point.HasValue&&!abilityTargetValid;
            int? count=point.HasValue&&!blocked&&scanTargetAbility==OrbitalAbilities.Stasis
                ? StasisPreviewTargets(point.Value,StasisHawk(abilityHoveredTarget)?.Id??0).Length : (int?)null;
            bool objectTarget=scanTargetAbility==OrbitalAbilities.ControlHack||BoostTargeting;
            var center=point;
            double radius=TargetPreviewRadius;
            if(blocked)center=InvalidPreviewCenter(point.Value,out radius,out _);
            map.SetNuclearPreview(NuclearTargeting&&point.HasValue);
            var blockers=blocked&&showProximityBlockers?proximityBlockers.Select(unit=>unit.Position).ToArray():null;
            (double Clearance, double Footprint, float Width)? mine = scanTargetAbility==2&&point.HasValue
                ? (profile.MineEnemyClearanceRadius, ScanData.orbitalMineModelRadius, (float)ScanData.orbitalMinePreviewWidth)
                : null;
            map.SetScanPreview(!blocked&&(ReinforcementTargeting||objectTarget)?null:center,radius,blocked,count,blockers,mine);
            var matrixTargets=point.HasValue && MatrixTargeting && !blocked && TryRepairTarget(point.Value,out var matrixCenter)
                ? MatrixPreview(matrixCenter).Select(unit=>unit.Position).ToArray() : Array.Empty<NavPoint>();
            var publicPulses=map==sharedLocalMap&&sharedMapHasOpposingTeams?Array.Empty<MatrixPulseView>():view.Orbital.MatrixPulses;
            map.SetMatrixOverlay(matrixTargets,publicPulses,ScanData.orbitalNuclearRadius);
        }
        private PlayableEntitySnapshot StasisHawk(int id) =>
            id == 0 ? null : view.Entities.FirstOrDefault(unit => unit.Id == id && PlayableUnitRules.Aircraft(unit.Kind));

        private int[] StasisPreviewTargets(NavPoint point,int hawkId = 0)
        {
            NavLocation? ground = hawkId == 0 && TryRepairTarget(point,out var location) ? location : (NavLocation?)null;
            return OrbitalStasis.SelectVisible(point,profile,ScanData,view.Vision,view.Entities,hawkId,ground);
        }
        private void DrawStasisTargets(MeshGenerationContext context,NavPoint center,PlayableEntitySnapshot hawk)
        {
            var painter=context.painter2D;
            painter.strokeColor=OrbitalTheme.Cyan;
            painter.lineWidth=(float)ScanData.orbitalMinePreviewWidth;
            foreach(int id in StasisPreviewTargets(center,hawk?.Id??0))
            {
                if(!world.Actors.TryGetValue(id,out var actor))continue;
                var unit=view.Entities.First(u=>u.Id==id);
                float radius=(float)PlayableUnitRules.Radius(profile,unit.Kind)*1.2f;
                painter.BeginPath();
                for(int i=0;i<=32;i++)
                {
                    float angle=i*Mathf.PI/16;
                    var at=cameraView.WorldToViewportPoint(actor.Root.position+new Vector3(radius*Mathf.Cos(angle),.08f,radius*Mathf.Sin(angle)));
                    var pixel=new Vector2(at.x*root.contentRect.width,(1-at.y)*root.contentRect.height);
                    if(i==0)painter.MoveTo(pixel);else painter.LineTo(pixel);
                }
                painter.Stroke();
            }
        }
        private void DrawStasisAirRing(Painter2D painter,PlayableEntitySnapshot hawk)
        {
            painter.strokeColor=abilityTargetValid?OrbitalTheme.Cyan:InvalidOrbitalPreview;
            painter.lineWidth=(float)ScanData.orbitalMinePreviewWidth;
            float height=(float)(hawk.Altitude + PlayableUnitRules.AircraftBodyHeight(profile,hawk.Kind)/2);
            painter.BeginPath();
            for(int i=0;i<64;i++)
            {
                float angle=i*Mathf.PI/32;
                var pixel=RepairPixel(new Vector3((float)hawk.Position.X+Mathf.Cos(angle)*(float)TargetPreviewRadius,
                    height,(float)hawk.Position.Z+Mathf.Sin(angle)*(float)TargetPreviewRadius));
                if(i==0)painter.MoveTo(pixel);else painter.LineTo(pixel);
            }
            painter.ClosePath();
            painter.Stroke();
        }

        private NavPoint? ScanPreviewPoint() => scanTargeting ? confirmedMatrixCenter?.Position ?? abilityPreviewPoint : null;

        private NavPoint InvalidPreviewCenter(NavPoint point,out double radius,out PlayableEntitySnapshot air)
        {
            radius=TargetPreviewRadius;
            air=scanTargetAbility==OrbitalAbilities.Stasis?StasisHawk(abilityHoveredTarget):null;
            if(air!=null)return air.Position;
            if(ReinforcementTargeting)
            {
                var quote=view.Orbital.ReinforcementQuote;
                double footprint=PlayableUnitRules.Radius(profile,quote.Kind);
                var formation=OrbitalReinforcement.Layout(point,quote,footprint,_=>true,out _);
                radius=footprint+(formation.Length==0?0:Math.Sqrt(SquaredDistance(point,formation[0])));
            }
            if(scanTargetAbility!=OrbitalAbilities.ControlHack&&!BoostTargeting)return point;
            var unit=view.Entities.FirstOrDefault(e=>e.Id==abilityHoveredTarget&&view.Vision.IsVisible(e.Position));
            var building=view.Buildings.FirstOrDefault(b=>b.Id==abilityHoveredTarget&&view.Vision.IsVisible(b.Position));
            radius=unit!=null?PlayableUnitRules.Radius(profile,unit.Kind):building!=null?
                TerritoryRules.Radius(profile,building.Kind):PlayableUnitRules.Radius(profile,PlayableEntityKind.Tank);
            if(unit!=null&&PlayableUnitRules.Aircraft(unit.Kind))air=unit;
            return unit?.Position??building?.Position??point;
        }

        private void DrawScanWorld(MeshGenerationContext context)
        {
            if(view==null||world==null||cameraView==null)return;
            Vector2 Project(NavPoint point){var v=cameraView.WorldToViewportPoint(world.Point(point));return new Vector2(v.x*root.contentRect.width,(1-v.y)*root.contentRect.height);}
            var painter=context.painter2D;
            DrawHackTarget(context);
            DrawScanFaces(context,view.ScanTriangles,Project,scanProjectionCache);
            DrawScanLines(painter,view.ScanLines,Project,(float)ScanData.orbitalScanLineWidth);
            DrawRepairEffects(painter);
            DrawNuclearStrikes(context);
            DrawMatrixEffects(painter);
            var preview=ScanPreviewPoint();
            if(preview.HasValue&&scanTargetAbility==2)
            {
                var surface=TryRepairTarget(preview.Value,out var mineCenter)?mineCenter.SurfaceId:null;
                Vector2 ProjectMine(NavPoint point)=>RepairPixel(world.SurfacePoint(point,surface));
                DrawMinePlacementPreview(painter,ProjectMine,preview.Value,TargetPreviewRadius,
                    profile.MineEnemyClearanceRadius,ScanData.orbitalMineModelRadius,(float)ScanData.orbitalMinePreviewWidth,
                    !abilityTargetValid);
                foreach(var unit in proximityBlockers)
                    DrawOrbitalWorldTarget(painter,world.EntityPoint(unit),(float)PlayableUnitRules.Radius(profile,unit.Kind),InvalidOrbitalPreview);
                return;
            }
            if(preview.HasValue&&!abilityTargetValid)
            {
                var target=InvalidPreviewCenter(preview.Value,out double radius,out var air);
                var center=OrbitalPreviewWorldAnchor(target,air);
                NuclearTargetArtwork.Draw(context,angle=>RepairPixel(center+new Vector3(Mathf.Cos(angle)*(float)radius,0,Mathf.Sin(angle)*(float)radius)),
                    RepairPixel(center),false,false);
                return;
            }
            if(ReinforcementTargeting||scanTargetAbility==OrbitalAbilities.ControlHack||BoostTargeting)return;
            if(preview.HasValue&&MatrixTargeting)
            {
                if(confirmedMatrixCenter.HasValue && view.Orbital.MatrixPulses.Any(pulse=>pulse.Center.Equals(confirmedMatrixCenter.Value)))return;
                DrawMatrixPreview(painter,preview.Value);
                return;
            }
            if(preview.HasValue&&NuclearTargeting)
            {
                var origin=TryRepairTarget(preview.Value,out var nuclearCenter)?NuclearGround(nuclearCenter):world.Point(preview.Value);
                NuclearTargetArtwork.Draw(context,angle=>RepairPixel(origin+new Vector3(Mathf.Cos(angle)*(float)TargetPreviewRadius,0,Mathf.Sin(angle)*(float)TargetPreviewRadius)),RepairPixel(origin),true,false);
                return;
            }
            if(preview.HasValue&&RepairNanobotsTargeting)
            {
                DrawRepairPreview(painter,preview.Value);
                return;
            }
            if(preview.HasValue&&scanTargetAbility==OrbitalAbilities.Stasis)
            {
                var hawk=StasisHawk(abilityHoveredTarget);
                DrawStasisTargets(context,preview.Value,hawk);
                if(hawk!=null)
                {
                    DrawStasisAirRing(painter,hawk);
                    return;
                }
            }
            if(preview.HasValue&&scanTargetAbility==OrbitalAbilities.SystemFailure)DrawSystemFailureTargets(context,Project,preview.Value);
            NavLocation? rimSurface = preview.HasValue && scanTargetAbility==OrbitalAbilities.Stasis
                && TryRepairTarget(preview.Value,out var rim) ? rim : (NavLocation?)null;
            Vector2 ProjectRim(NavPoint at) => rimSurface.HasValue ? RepairPixel(world.SurfacePoint(at,rimSurface.Value.SurfaceId)) : Project(at);
            if(preview.HasValue)for(int i=0;i<128;i++){
                NavPoint At(int step)=>new NavPoint(preview.Value.X+Math.Cos(step*Math.PI/64)*TargetPreviewRadius,preview.Value.Z+Math.Sin(step*Math.PI/64)*TargetPreviewRadius);
                if(scanTargetAbility==OrbitalAbilities.SystemFailure||scanTargetAbility==OrbitalAbilities.Stasis){
                    painter.strokeColor=(scanTargetAbility==OrbitalAbilities.SystemFailure?view.Vision.IsVisible(preview.Value):abilityTargetValid)?OrbitalTheme.Cyan:InvalidOrbitalPreview;painter.lineWidth=(float)ScanData.orbitalMinePreviewWidth;painter.BeginPath();painter.MoveTo(ProjectRim(At(i)));painter.LineTo(ProjectRim(At(i+1)));painter.Stroke();
                }else DrawScanLine(painter,Project(At(i)),Project(At(i+1)),1,(float)ScanData.orbitalScanLineWidth);
            }
        }
        internal static void DrawMinePlacementPreview(Painter2D painter,Func<NavPoint,Vector2> project,
            NavPoint center,double blastRadius,double clearanceRadius,double mineRadius,float width,bool blocked)
        {
            const int steps=96;
            const int dashPeriod=6;
            const int dashLength=4;
            Vector2 PointAt(double radius,double angle) =>
                project(new NavPoint(center.X+radius*Math.Cos(angle),center.Z+radius*Math.Sin(angle)));
            void Ring(double radius,Color color,float stroke,bool dashed)
            {
                painter.strokeColor=color;painter.lineWidth=stroke;painter.BeginPath();
                for(int i=0;i<steps;i++)
                {
                    if(dashed&&i%dashPeriod>=dashLength)continue;
                    if(i==0||dashed&&i%dashPeriod==0)painter.MoveTo(PointAt(radius,i*Math.PI*2/steps));
                    painter.LineTo(PointAt(radius,(i+1)*Math.PI*2/steps));
                }
                if(!dashed)painter.ClosePath();
                painter.Stroke();
            }
            var blastColor=blocked?InvalidOrbitalPreview:OrbitalTheme.Cyan;
            var clearanceColor=new Color(.74f,.85f,.91f,.38f);
            Ring(clearanceRadius,clearanceColor,width*.6f,true);
            Ring(blastRadius,blastColor,width,false);

            var anchor=project(center);
            var art=RadialCardProfile.Load();
            // Give the silhouette a readable size where there is room inside the blast ring.
            float blastPixels=Mathf.Min(Vector2.Distance(anchor,PointAt(blastRadius,0)),
                Vector2.Distance(anchor,PointAt(blastRadius,Math.PI/2)));
            float size=Mathf.Min(blastPixels*.5f,Mathf.Max(art.labelGap*2,Vector2.Distance(anchor,PointAt(mineRadius,0))));
            Vector2 Corner(int i)=>anchor+size*new Vector2(Mathf.Cos(i*Mathf.PI/3),Mathf.Sin(i*Mathf.PI/3));
            painter.fillColor=new Color(blastColor.r,blastColor.g,blastColor.b,.28f);
            painter.strokeColor=blastColor;painter.lineWidth=art.opticalEdgeInset;
            painter.BeginPath();painter.MoveTo(Corner(0));
            for(int i=1;i<6;i++)painter.LineTo(Corner(i));
            painter.ClosePath();painter.Fill();painter.Stroke();
            // A short recessed mark echoes the plate on the placed mine's model.
            painter.BeginPath();painter.MoveTo(anchor-Vector2.right*size*.35f);
            painter.LineTo(anchor+Vector2.right*size*.35f);painter.Stroke();
        }
        internal sealed class ScanFaceMesh
        {
            private const int ChunkFaces = 16000;
            private static readonly ConditionalWeakTable<IReadOnlyList<OrbitalScanTriangle>, ScanFaceMesh> Cache = new();
            internal readonly (NavPoint Point, Color32 Tint)[] Vertices;
            internal readonly ushort[] Indices;
            internal readonly ScanFaceMesh Next;

            internal static ScanFaceMesh For(IReadOnlyList<OrbitalScanTriangle> faces) =>
                Cache.GetValue(faces, static source => Build(source));

            private static ScanFaceMesh Build(IReadOnlyList<OrbitalScanTriangle> faces)
            {
                ScanFaceMesh next = null;
                for (int end = faces.Count; end > 0;)
                {
                    int first = (end - 1) / ChunkFaces * ChunkFaces;
                    next = new ScanFaceMesh(faces, first, end - first, next);
                    end = first;
                }
                return next;
            }

            private ScanFaceMesh(IReadOnlyList<OrbitalScanTriangle> faces, int first, int count, ScanFaceMesh next)
            {
                Next = next;
                Indices = new ushort[count * 3];
                using var vertexLease = ListPool<(NavPoint, Color32)>.Get(out var vertices);
                // Scalar keys avoid NavPoint's boxed ValueType hashing in this hot loop.
                using var lookupLease = DictionaryPool<(double, double, double, double), ushort>.Get(out var lookup);
                ushort Index(NavPoint point, double opacity, double highlight)
                {
                    var key = (point.X, point.Z, opacity, highlight);
                    if (lookup.TryGetValue(key, out ushort index)) return index;
                    index = (ushort)vertices.Count;
                    var color = Color.Lerp(OrbitalTheme.Cyan, Color.white, (float)highlight);
                    color.a = Mathf.Clamp01((float)opacity);
                    vertices.Add((point, color));
                    lookup.Add(key, index);
                    return index;
                }
                for (int i = 0; i < count; i++)
                {
                    var face = faces[first + i];
                    int slot = i * 3;
                    Indices[slot] = Index(face.A, face.Opacity, face.Highlight);
                    Indices[slot + 1] = Index(face.B, face.OpacityB, face.HighlightB);
                    Indices[slot + 2] = Index(face.C, face.OpacityC, face.HighlightC);
                }
                Vertices = vertices.ToArray();
            }
        }

        internal static void DrawScanFaces(MeshGenerationContext context,IReadOnlyList<OrbitalScanTriangle> faces,Func<NavPoint,Vector2> project,Dictionary<(double,double),Vector2> projections=null)
        {
            projections?.Clear();
            if (faces.Count == 0) return;

            Vector2 Project(NavPoint point)
            {
                if (projections == null) return project(point);
                var key = (point.X, point.Z);
                if (projections.TryGetValue(key, out var projected)) return projected;
                projected = project(point);
                projections.Add(key, projected);
                return projected;
            }

            // Share the indexed, clipped light field across every surface. Winding
            // is evaluated after projection because the world mesh follows terrain.
            for (var batch = ScanFaceMesh.For(faces); batch != null; batch = batch.Next)
            {
                var mesh = context.Allocate(batch.Vertices.Length, batch.Indices.Length);
                var points = ArrayPool<Vector2>.Shared.Rent(batch.Vertices.Length);
                try
                {
                    for (int i = 0; i < batch.Vertices.Length; i++)
                    {
                        var vertex = batch.Vertices[i];
                        var point = points[i] = Project(vertex.Point);
                        mesh.SetNextVertex(new Vertex { position = new Vector3(point.x, point.y, Vertex.nearZ), tint = vertex.Tint });
                    }
                    for (int i = 0; i < batch.Indices.Length; i += 3)
                    {
                        ushort ai = batch.Indices[i], bi = batch.Indices[i + 1], ci = batch.Indices[i + 2];
                        var a = points[ai]; var b = points[bi]; var c = points[ci];
                        bool clockwise = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x) >= 0;
                        mesh.SetNextIndex(ai);
                        mesh.SetNextIndex(clockwise ? bi : ci);
                        mesh.SetNextIndex(clockwise ? ci : bi);
                    }
                }
                finally { ArrayPool<Vector2>.Shared.Return(points); }
            }
        }

        internal static void DrawScanLines(Painter2D painter,IReadOnlyList<OrbitalScanLine> lines,Func<NavPoint,Vector2> project,float width)
        {
            if (lines.Count == 0) return;
            painter.lineWidth = width;
            var color = OrbitalTheme.Cyan;
            color.a = (float)lines[0].Opacity;
            painter.strokeColor = color;
            painter.BeginPath();
            foreach (var line in lines)
            {
                if (color.a != (float)line.Opacity)
                {
                    painter.Stroke();
                    color.a = (float)line.Opacity;
                    painter.strokeColor = color;
                    painter.BeginPath();
                }
                painter.MoveTo(project(line.From));
                painter.LineTo(project(line.To));
            }
            painter.Stroke();
        }

        internal static void DrawScanLine(Painter2D painter,Vector2 from,Vector2 to,float opacity,float width,Color? tint=null)
        {var color=tint??OrbitalTheme.Cyan;color.a=opacity;painter.strokeColor=color;painter.lineWidth=width;painter.BeginPath();painter.MoveTo(from);painter.LineTo(to);painter.Stroke();}
    }
}
