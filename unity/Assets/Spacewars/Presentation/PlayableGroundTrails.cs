using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using Spacewars.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        const int TrailTerrainCacheCapacity=4096,TrailTerrainCacheMaximum=131072;
        int trailTerrainCapacity=TrailTerrainCacheCapacity;
        // This dictionary is queried by value and evicted by its separate FIFO.
        // Explicit double equality keeps ValueType key semantics without boxing;
        // both coordinates contribute to the hash for straight trail segments.
        sealed class TrailPointComparer:IEqualityComparer<NavPoint>
        {
            internal static readonly TrailPointComparer Instance=new TrailPointComparer();
            public bool Equals(NavPoint a,NavPoint b)=>a.Equals(b);
            public int GetHashCode(NavPoint point)=>unchecked(point.X.GetHashCode()*397^point.Z.GetHashCode());
        }
        readonly Dictionary<NavPoint,GroundTrailSurfaceKind> trailTerrainKinds=new Dictionary<NavPoint,GroundTrailSurfaceKind>(TrailPointComparer.Instance);
        readonly Queue<NavPoint> trailTerrainOrder=new Queue<NavPoint>();
        readonly GroundTrailVehicleSelection trailVehicles=new GroundTrailVehicleSelection();
        // Derived geometry only. Visibility and construction pads remain live.
        const int TrailGeometrySampleLimit=8192,TrailGeometryQuadLimit=32768;
        const int TrailGeometryPoolLimit=256,TrailGeometryPooledQuadLimit=8;
        sealed class TrailGeometry
        {
            internal long Epoch;
            internal long PadRevision=-1;
            internal int ClassifiedQuads,BlockedQuads,SoftContacts;
            internal int LastLeft=-1,LastRight=-1;
            internal bool[] PadBlocked;
            internal readonly List<Vector3> Vertices=new List<Vector3>(),PadPoints=new List<Vector3>(),Centers=new List<Vector3>();
            internal readonly List<Vector4> Uv=new List<Vector4>(),Data=new List<Vector4>();
            internal readonly List<TrailContact> Contacts = new();
            internal readonly List<Color> Colors=new List<Color>();
            internal Vector2 PadMin=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            internal Vector2 PadMax=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
            internal bool FinitePadBounds=true;

            internal void Reset()
            {
                PadRevision=-1;
                ClassifiedQuads=0;
                BlockedQuads=0;
                LastLeft=LastRight=-1;
                SoftContacts=0;
                Vertices.Clear();
                PadPoints.Clear();
                Centers.Clear();
                Contacts.Clear();
                Uv.Clear();
                Data.Clear();
                Colors.Clear();
                PadMin=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
                PadMax=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
                FinitePadBounds=true;
            }

            internal void IncludePadPoint(Vector3 point)
            {
                FinitePadBounds&=FiniteTrailPoint(point);
                var xz=new Vector2(point.x,point.z);
                PadMin=Vector2.Min(PadMin,xz);
                PadMax=Vector2.Max(PadMax,xz);
            }
        }
        readonly Dictionary<PlayableGroundTrail,TrailGeometry> trailGeometry=new Dictionary<PlayableGroundTrail,TrailGeometry>();
        readonly List<PlayableGroundTrail> trailGeometryRetired=new List<PlayableGroundTrail>();
        readonly Stack<TrailGeometry> trailGeometryPool=new Stack<TrailGeometry>();
        readonly float[] trailGeometryStyle=new float[33];
        bool trailGeometryStyleValid;long trailGeometryEpoch;int trailGeometryQuads;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal bool DisableTrailTerrainReuseForQa;
        internal bool DisableTrailGeometryReuseForQa;
        internal bool UseTrailAllocationReferenceForQa;
        internal int TrailGeometryCreatedForQa,TrailCornerArraysCreatedForQa;
        internal long TrailTerrainQueriesForQa,TrailTerrainHitsForQa;
#endif
        GroundTrailSurfaceKind TrailTerrainKind(NavPoint point, MapSupport support = null)
        {
            // Only this sealed map's immutable support/material queries are audited.
            // Building pads and fog are deliberately evaluated after this memo.
            bool reuse=support==null && profile.AuthoredMap is ThreeCrossingsMap;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            reuse&=!DisableTrailTerrainReuseForQa;
#endif
            if(reuse&&trailTerrainKinds.TryGetValue(point,out var found)){
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                TrailTerrainHitsForQa++;
#endif
                return found;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            TrailTerrainQueriesForQa++;
#endif
            if(profile.AuthoredMap is DeafMirrorMap mirror){
                if(mirrorTrailPads==null)mirrorTrailPads=MirrorPads(mirror,profile);
                foreach(var pad in mirrorTrailPads)if(pad.Outer.Contains(point))return GroundTrailSurfaceKind.Hard;
            }
            var kind=OnRelayGround(point)?GroundTrailSurfaceKind.Hard:GroundTrailSurface.At(profile.AuthoredMap,point,support);
            if(kind==GroundTrailSurfaceKind.Soil&&profile.AuthoredMap is ThreeCrossingsMap crossings&&OnCrossingsMineConcrete(crossings,point))
                kind=GroundTrailSurfaceKind.Hard;
            if(reuse){if(trailTerrainKinds.Count==trailTerrainCapacity)trailTerrainKinds.Remove(trailTerrainOrder.Dequeue());trailTerrainKinds.Add(point,kind);trailTerrainOrder.Enqueue(point);}
            return kind;
        }
        AntennaCityPads.Pad[] mirrorTrailPads;
        ThreeCrossingsMaterials.MineAccess[] trailMineAccesses;
        ThreeCrossingsSurfaceProfile trailCrossingsArt;

        bool OnCrossingsMineConcrete(ThreeCrossingsMap map,NavPoint point)
        {
            EnsureTrailMineAccesses(map);
            // The concrete dominates at the midpoint of the same blend used for rendering.
            foreach(var access in trailMineAccesses)
                if(access.YardDepth(point,trailCrossingsArt,out _,out _)>=trailCrossingsArt.minePadContactWidth*.5f)
                    return map.SupportsFootprint(point,0);
            return false;
        }

        void EnsureTrailMineAccesses(ThreeCrossingsMap map)
        {
            if(trailMineAccesses!=null)return;
            trailCrossingsArt=surfaceMaterials?.Profile??ThreeCrossingsSurfaceProfile.Load();
            trailMineAccesses=surfaceMaterials?.MineAccesses??ThreeCrossingsMaterials.PlanMineAccess(trailCrossingsArt,map,profile);
        }

        readonly List<NavObstacle> trailHardAreas=new List<NavObstacle>();
        MossHighlandArtProfile trailMossArt;
        TerritorySite[] trailBasaltMines;
        BasaltCrownArtProfile trailBasaltArt;BasaltCrownDetails.SitePad[] trailBasaltPads;BasaltCrownRoads.RelayPlaza trailBasaltPlaza;bool trailAreasInitialized;
        int trailLifetimeTicks=-1;
        PlayableGroundTrail trailLast;int trailCount=-1;long trailFog=-1,trailExpiry=long.MaxValue;
        GameObject trailObject;Mesh trailMesh;Material trailMaterial;long trailSequence=-1,trailGeneration=-1;
        GroundTrailProfile trailArt;public GroundTrailProfile TrailArt=>trailArt??(trailArt=GroundTrailProfile.Load());
        readonly List<Vector3> trailVertices=new List<Vector3>();readonly List<int> trailIndices=new List<int>();
        readonly List<Vector4> trailUv=new List<Vector4>(),trailData=new List<Vector4>();readonly List<Color> trailColors=new List<Color>();
        private struct TrailPadQuery
        {
            internal Transform Node;
            internal Vector3 Center,Scale;
            internal Quaternion Rotation;
            internal Vector2 Half;
            internal bool Axis;

            internal bool SamePlacement(TrailPadQuery other)=>Node==other.Node&&
                SameShape(other);
            internal bool SameShape(TrailPadQuery other)=>
                Center.Equals(other.Center)&&Rotation.Equals(other.Rotation)&&Scale.Equals(other.Scale)&&Half.Equals(other.Half);
        }
        List<TrailPadQuery> trailPadQueries=new List<TrailPadQuery>();
        List<TrailPadQuery> previousTrailPadQueries=new List<TrailPadQuery>();
        long trailPadRevision;
        bool trailPadMemoActive;
        readonly List<TrailPadQuery> trailPadCandidates=new List<TrailPadQuery>();
        bool trailPadQueriesActive;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Exact predecessor control only; never exposed in game settings.
        public bool NativeTrailPadReferenceEvidence {get;set;}
        internal bool DisableTrailPadCandidateCullForQa;
        internal bool DisableTrailPadMemoForQa;
#endif
        public int GroundTrailQuadCount=>trailMeshLease?.Quads??0;
        public void RenderGroundTrails(PlayableSnapshot view,Camera camera=null)=>
            RenderGroundTrails(view,camera,false,null);

        internal void RenderGroundTrails(PlayableSnapshot view,Camera camera,bool share,PlayableWorld source)
        {
            if(view==null)return;
            RenderVehicleDust(view, camera);
            RenderBattleMarks(view);
            if(!NativeGraphicsSettings.GroundTrailsEnabled){HideTrailMesh();return;}
            if(camera&&camera.orthographic&&camera.orthographicSize>=ModelDetailProfile.Current.trailHideZoom){
                // Zoom can change while the simulation is paused on this same snapshot.
                // Rebuild on return so expired marks never reappear from the old mesh.
                HideTrailMesh();return;
            }
            // A full rebuild scans the live journal in order. A smaller FIFO than
            // that working set evicts the next frame's entries before reaching them.
            // Two strips, five surface probes and two usual quarter-metre pieces
            // per sample cover the moving group without changing clipping precision.
            trailTerrainCapacity=(int)Math.Max(trailTerrainCapacity,Math.Min(TrailTerrainCacheMaximum,(long)view.GroundTrails.Count*20));
            if(trailObject)trailObject.SetActive(true);
            int lifetimeTicks=(view.ActiveProfile??profile).GroundTrailLifetimeTicks;
            bool lifetimeChanged=trailLifetimeTicks!=lifetimeTicks;trailLifetimeTicks=lifetimeTicks;
            trailVehicles.Begin(view.Generation,view.Tick,lifetimeTicks);
            if(!lifetimeChanged&&trailSequence==view.Sequence&&trailGeneration==view.Generation)return;
            trailSequence=view.Sequence;
            if(trailMaterial)trailMaterial.SetFloat("_Now",view.Tick/30f);
            var last=view.GroundTrails.Count==0?null:view.GroundTrails[view.GroundTrails.Count-1];long fog=view.Vision?.FogRevision??-1;
            bool sameHistory=!lifetimeChanged&&trailGeneration==view.Generation&&trailCount==view.GroundTrails.Count
                &&ReferenceEquals(last,trailLast)&&trailFog==fog&&view.Tick<trailExpiry;
            if(sameHistory&&trailCount==0)return;
            long previousPadRevision=trailPadRevision;
            CaptureTrailPadQueries();
            if(sameHistory&&trailPadMemoActive&&previousPadRevision==trailPadRevision){
                trailPadQueriesActive=false;
                return;
            }
            trailGeneration=view.Generation;trailCount=view.GroundTrails.Count;trailLast=last;trailFog=fog;trailExpiry=view.GroundTrails.Count==0?long.MaxValue:view.GroundTrails[0].Tick+lifetimeTicks;
            if(!trailObject)
            {
                trailObject=new GameObject("Ground vehicle trails");trailObject.transform.SetParent(root,false);Layer(trailObject);
                trailFilter=trailObject.AddComponent<MeshFilter>();
                trailMaterial=new Material(Resources.Load<Shader>("GroundTrails"));trailMaterial.SetTexture("_FogMask",Fog.Texture);
                var renderer=trailObject.AddComponent<MeshRenderer>();renderer.sharedMaterial=trailMaterial;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            }
            RefreshTrailGeometryStyle();
            int vehicleDivisor=GroundTrailDensity.Divisor(view,ModelDetailProfile.Current);
            trailShareVision=null;
            // Cross-world sharing also requires proven equality of both worlds' authored surfaces.
            bool shareable=share&&view.Vision!=null&&trailPadMemoActive&&profile.AuthoredMap is ThreeCrossingsMap;
            try
            {
                if(shareable)CollectTrailSamples(view,vehicleDivisor,lifetimeTicks);
                if(shareable&&CanReuseTrailMesh(source,view))
                {
                    SetTrailMesh(source.trailMeshLease);
#if DEVELOPMENT_BUILD || UNITY_EDITOR
                    TrailMeshReusesForQa++;
#endif
                }
                else
                {
                    RebuildTrailMesh(view,vehicleDivisor,lifetimeTicks,shareable);
                }
                if(shareable)RecordShareableTrailMesh(view);
            }
            finally{trailPadCandidates.Clear();trailPadQueriesActive=false;}
            trailMaterial.SetFloat("_Extent",(float)profile.ArenaHalfExtent);trailMaterial.SetFloat("_Now",view.Tick/30f);
            trailMaterial.SetVector("_SnowTint", TrailArt.snowTint);
            trailMaterial.SetVector("_SurfaceStrength", new Vector4(TrailArt.saltStrength, TrailArt.slagStrength, TrailArt.mossStrength, 0));
            trailMaterial.SetFloat("_Lifetime",lifetimeTicks/30f);trailMaterial.SetFloat("_Fade",lifetimeTicks/30f);trailMaterial.SetFloat("_Opacity",TrailArt.opacity);trailMaterial.SetFloat("_Edge",TrailArt.edgeSoftness);trailMaterial.SetFloat("_Grain",TrailArt.grain);
        }

        void RebuildTrailMesh(PlayableSnapshot view,int vehicleDivisor,int lifetimeTicks,bool selected)
        {
            trailGeometryEpoch++;
            trailResidue.Clear();replayResidue.Clear();
            trailVisionSource = -1;
            trailVertices.Clear();trailUv.Clear();trailData.Clear();trailColors.Clear();
            IReadOnlyList<PlayableGroundTrail> samples=selected?trailPicked:view.GroundTrails;
            for(int i=0;i<samples.Count;i++)
            {
                var sample=samples[i];
                if(selected||KeepTrailSample(sample,view.Tick,vehicleDivisor,lifetimeTicks))
                {
                    BeginTransfer(sample);
                    AddTrail(sample,view);
                    EndTransfer(sample);
                }
            }
            RetireTrailPages();
            trailGeometryRetired.Clear();foreach(var row in trailGeometry)if(row.Value.Epoch!=trailGeometryEpoch)trailGeometryRetired.Add(row.Key);
            foreach(var sample in trailGeometryRetired){
                var retired=trailGeometry[sample];
                trailGeometry.Remove(sample);
                trailGeometryQuads-=retired.Centers.Count;
                ReturnTrailGeometry(retired);
            }
            trailGeometryRetired.Clear();
            // Every accepted quad has the same winding and four independent vertices.
            int indexCount=trailVertices.Count/4*6;
            for(int first=trailIndices.Count/6*4;first<trailVertices.Count;first+=4){
                trailIndices.Add(first);trailIndices.Add(first+1);trailIndices.Add(first+2);
                trailIndices.Add(first);trailIndices.Add(first+2);trailIndices.Add(first+3);
            }
            PrepareWritableTrailMesh();
            trailMesh.Clear();trailMesh.SetVertices(trailVertices);trailMesh.SetUVs(0,trailUv);trailMesh.SetUVs(1,trailData);trailMesh.SetColors(trailColors);trailMesh.SetTriangles(trailIndices,0,indexCount,0,true);
            trailMeshLease.Quads=indexCount/6;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            TrailMeshBuildsForQa++;
#endif
        }
        void AddTrail(PlayableGroundTrail s,PlayableSnapshot view)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(DisableTrailTerrainReuseForQa||DisableTrailGeometryReuseForQa){BuildStreamingTrail(s,view);return;}
#endif
            if (pagedTrails.TryGetValue(s, out var retained)) {
                retained.Epoch = trailGeometryEpoch;
                DrawTrailRange(retained.Page.Geometry, retained.First, retained.End, retained.SoftContacts, view, retained.Sight);
                return;
            }
            if (!TryPrepareTrailGeometry(s, view, out var geometry, out long potential))
            {
                if (!TryAddPagedTrail(s, view, potential)) BuildStreamingTrail(s,view);
                return;
            }
            geometry.Epoch=trailGeometryEpoch;
            DrawTrailRange(geometry, 0, geometry.Centers.Count, geometry.SoftContacts, view);
        }

        void DrawTrailRange(TrailGeometry geometry, int start, int end, int softContacts, PlayableSnapshot view, TrailSightBounds? sight = null)
        {
            // Paving can cover loose ground. It cannot turn hard or unsupported
            // contacts into a source of new material for clean running gear.
            if(start==end || softContacts==0&&!activeResidue.Left.Loaded&&!activeResidue.Right.Loaded)return;
            bool memo=trailPadMemoActive;
            List<TrailPadQuery> pads=null;
            if(!memo)pads=CandidateTrailPads(geometry);
            else if(geometry.PadRevision!=trailPadRevision || geometry.ClassifiedQuads<end){
                pads=CandidateTrailPads(geometry);
                if(geometry.PadBlocked==null||geometry.PadBlocked.Length<geometry.Centers.Count)
                    Array.Resize(ref geometry.PadBlocked,Math.Max(geometry.Centers.Count,geometry.PadBlocked?.Length*2??0));
                int firstUnclassified=geometry.PadRevision==trailPadRevision?geometry.ClassifiedQuads:0;
                if(firstUnclassified==0)geometry.BlockedQuads=0;
                for(int quad=firstUnclassified;quad<geometry.Centers.Count;quad++){
                    geometry.PadBlocked[quad]=TrailQuadTouchesPad(geometry,quad,pads);
                    if(geometry.PadBlocked[quad])geometry.BlockedQuads++;
                }
                geometry.ClassifiedQuads=geometry.Centers.Count;
                geometry.PadRevision=trailPadRevision;
            }
            var bounds = sight ?? new TrailSightBounds(geometry.PadMin, geometry.PadMax, geometry.FinitePadBounds);
            bool clearSight = view.Vision == null || bounds.Finite &&
                view.Vision.CoversBounds(bounds.Min, bounds.Max, ref trailVisionSource);
            // Soft contacts overwrite the carry state. An entirely visible sample
            // off the pads contributes its raw quads and the last deposit per side.
            if(clearSight&&memo&&geometry.BlockedQuads==0&&softContacts==end-start&&start==0&&end==geometry.Centers.Count){
                trailVertices.AddRange(geometry.Vertices);
                trailUv.AddRange(geometry.Uv);
                trailData.AddRange(geometry.Data);
                trailColors.AddRange(geometry.Colors);
                if(geometry.LastLeft>=0)activeResidue.Left=SoftDeposit(geometry,geometry.LastLeft);
                if(geometry.LastRight>=0)activeResidue.Right=SoftDeposit(geometry,geometry.LastRight);
                return;
            }
            for(int quad=start;quad<end;quad++){
                var contact=geometry.Contacts[quad];
                ref var residue=ref (contact.Right?ref activeResidue.Right:ref activeResidue.Left);
                if(!contact.Supported){
                    residue=default;
                    continue;
                }
                if(contact.Hard&&!residue.Loaded)continue;
                bool onPad=memo?geometry.PadBlocked[quad]:TrailQuadTouchesPad(geometry,quad,pads);
                bool hard=onPad || contact.Hard;
                float startStrength=1,endStrength=1;
                if(hard){
                    if(!residue.Loaded)continue;
                    float timeStrength=1-(activeTrail.Tick-residue.Tick)/(30f*TrailArt.transferSeconds);
                    startStrength=Mathf.Clamp01(Mathf.Min(timeStrength,1-(float)(contact.Start-residue.Distance)/TrailArt.transferMeters));
                    endStrength=Mathf.Clamp01(Mathf.Min(timeStrength,1-(float)(contact.End-residue.Distance)/TrailArt.transferMeters));
                    if(startStrength<=0){residue=default;continue;}
                }
                bool visible=true;int offset=quad*4;
                if(!clearSight)for(int k=0;k<4;k++){
                    var point=geometry.PadPoints[offset+k];
                    if(!view.Vision.IsVisible(new NavPoint(point.x,point.z),ref trailVisionSource)){
                        visible=false;
                        break;
                    }
                }
                if(!visible){residue=default;continue;}
                if(!hard)residue=SoftDeposit(geometry,quad);
                Color pigment=residue.Pigment;
                for(int k=0;k<4;k++){
                    int at=offset+k;
                    var vertex=geometry.Vertices[at];
                    if(onPad)vertex.y=Mathf.Max(vertex.y,TrailDeckHeight(geometry.PadPoints[at])+.012f);
                    trailVertices.Add(vertex);
                    trailUv.Add(geometry.Uv[at]);
                    var stamp=geometry.Data[at];
                    if(hard)stamp.z=(int)GroundTrailSurfaceKind.Hard;
                    trailData.Add(stamp);
                    var color=pigment;
                    color.a*=k<2?startStrength:endStrength;
                    trailColors.Add(color);
                }
            }
        }

        TrailResidue SoftDeposit(TrailGeometry geometry,int quad)
            =>new TrailResidue{Loaded=true,Distance=geometry.Contacts[quad].End,
                Tick=activeTrail.Tick,Pigment=geometry.Colors[quad*4]};

        bool TryPrepareTrailGeometry(PlayableGroundTrail sample, PlayableSnapshot view, out TrailGeometry geometry, out long potential)
        {
            potential = 0;
            if (trailGeometry.TryGetValue(sample, out geometry)) return true;
            var delta = new Vector2((float)sample.To.X - (float)sample.From.X, (float)sample.To.Z - (float)sample.From.Z);
            potential = 2L * Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / .25f));
            if (trailGeometry.Count >= TrailGeometrySampleLimit || potential > TrailGeometryQuadLimit - trailGeometryQuads)
                return false;
            geometry = RentTrailGeometry();
            BuildTrail(sample, view, geometry);
            trailGeometry.Add(sample, geometry);
            trailGeometryQuads += geometry.Centers.Count;
            return true;
        }

        private PlayableSnapshot preparedTrailView;
        private int firstNewTrail, nextTrailToPrepare;

        // A replay can publish a second of impressions at once. Tessellate their static
        // terrain in the preceding render frames. Visibility, pad clipping and mesh
        // publication still use the displayed snapshot in AddTrail.
        internal void PrepareReplayTrailGeometry(PlayableSnapshot current, PlayableSnapshot next, double position)
        {
            if (!trailGeometryStyleValid || !trailObject || !trailObject.activeSelf || next.Tick <= current.Tick) return;
            var samples = next.GroundTrails;
            if (!ReferenceEquals(preparedTrailView, next))
            {
                preparedTrailView = next;
                int low = 0, high = samples.Count;
                while (low < high)
                {
                    int middle = low + (high - low) / 2;
                    if (samples[middle].Tick <= current.Tick) low = middle + 1;
                    else high = middle;
                }
                nextTrailToPrepare = firstNewTrail = low;
            }
            double fraction = (position - PlayableRuntime.MatchSecondsAt(current.Tick)) /
                PlayableRuntime.MatchSecondsAt(next.Tick - current.Tick);
            int end = firstNewTrail + (int)Math.Ceiling((samples.Count - firstNewTrail) * Math.Clamp(fraction, 0, 1));
            while (nextTrailToPrepare < end)
                TryPrepareTrailGeometry(samples[nextTrailToPrepare++], next, out _, out _);
        }

        TrailGeometry RentTrailGeometry()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(!UseTrailAllocationReferenceForQa)
#endif
            if(trailGeometryPool.Count>0)return trailGeometryPool.Pop();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            TrailGeometryCreatedForQa++;
#endif
            return new TrailGeometry();
        }
        void ReturnTrailGeometry(TrailGeometry geometry)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(UseTrailAllocationReferenceForQa)return;
#endif
            // Keep only small buffers and cap how many survive an expiry burst.
            if(trailGeometryPool.Count>=TrailGeometryPoolLimit||geometry.Vertices.Capacity>TrailGeometryPooledQuadLimit*4)return;
            geometry.Reset();
            trailGeometryPool.Push(geometry);
        }
        bool TrailQuadTouchesPad(TrailGeometry geometry,int quad,List<TrailPadQuery> pads)
        {
            if(TrailPadAt(geometry.Centers[quad],pads))return true;
            int offset=quad*4;
            for(int vertex=0;vertex<4;vertex++)
                if(TrailPadAt(geometry.PadPoints[offset+vertex],pads))return true;
            return false;
        }
        List<TrailPadQuery> CandidateTrailPads(TrailGeometry geometry)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(DisableTrailPadCandidateCullForQa)return trailPadQueries;
#endif
            if(!trailPadQueriesActive||!geometry.FinitePadBounds)return trailPadQueries;
            trailPadCandidates.Clear();
            foreach(var pad in trailPadQueries){
                // The closest point on the sample bounds uses the same broad-phase
                // arithmetic as each individual point. General transforms stay exact.
                if(pad.Axis){
                    float x=Mathf.Clamp(pad.Center.x,geometry.PadMin.x,geometry.PadMax.x);
                    float z=Mathf.Clamp(pad.Center.z,geometry.PadMin.y,geometry.PadMax.y);
                    if(Mathf.Abs(x-pad.Center.x)>2*pad.Half.x+1||Mathf.Abs(z-pad.Center.z)>2*pad.Half.y+1)continue;
                }
                trailPadCandidates.Add(pad);
            }
            return trailPadCandidates;
        }
        bool TrailPadAt(Vector3 point,List<TrailPadQuery> pads)
        {
            // Cached trail quads use the same captured, conservative broad
            // phase as uncached construction. Nearby/general-transform cases
            // still execute Unity's original exact inverse-transform predicate.
            if(trailPadQueriesActive){
                pads??=trailPadQueries;
                if(pads.Count==0)return false;
                bool finite=FiniteTrailPoint(point);
                foreach(var pad in pads){
                    if(pad.Axis&&finite&&(Mathf.Abs(point.x-pad.Center.x)>2*pad.Half.x+1||Mathf.Abs(point.z-pad.Center.z)>2*pad.Half.y+1))continue;
                    var local=pad.Node.InverseTransformPoint(point);if(Mathf.Abs(local.x)<=pad.Half.x&&Mathf.Abs(local.z)<=pad.Half.y)return true;
                }
                return false;
            }
            foreach(var pad in territoryPads.Values)if(pad.Root){var local=pad.Root.transform.InverseTransformPoint(point);if(Mathf.Abs(local.x)<=pad.Half.x&&Mathf.Abs(local.z)<=pad.Half.y)return true;}
            return false;
        }
        void RefreshTrailGeometryStyle()
        {
            var art=TrailArt;
            Span<float> values=stackalloc float[]{(float)(profile.TankModelRadius*profile.TankModelScale/1.585),(float)(profile.ExplorerModelRadius*profile.ExplorerModelScale/1.0773),(float)(profile.ShkvalModelRadius*profile.ShkvalModelScale/2.05),art.tankGauge,art.tankWidth,art.tankPitch,art.tankRearContact,art.tankFrontContact,art.explorerGauge,art.explorerWidth,art.explorerPitch,art.explorerRearContact,art.explorerFrontContact,art.shkvalGauge,art.shkvalWidth,art.shkvalPitch,art.shkvalRearContact,art.shkvalFrontContact,art.grassStrength,(float)PlayableUnitRules.CerberusModelScale(profile),(float)PlayableUnitRules.IglaModelScale,art.cerberusGauge,art.cerberusWidth,art.cerberusPitch,art.cerberusRearContact,art.cerberusFrontContact,art.iglaGauge,art.iglaWidth,art.iglaPitch,art.iglaRearContact,art.iglaFrontContact,art.transferSeconds,art.transferMeters};
            bool changed=!trailGeometryStyleValid;for(int i=0;i<values.Length;i++){changed|=!values[i].Equals(trailGeometryStyle[i]);trailGeometryStyle[i]=values[i];}
            if(changed){trailGeometry.Clear();ClearTrailPages();trailGeometryQuads=0;trailGeometryStyleValid=true;}
        }
        struct TrailContact
        {
            internal bool Right,Supported,Hard;
            internal double Start,End;
        }
        struct TrailResidue
        {
            internal bool Loaded;
            internal Color Pigment;
            internal double Distance;
            internal long Tick;
        }
        struct TrailAxles
        {
            internal TrailResidue Left,Right;
            internal NavPoint End;
            internal long Tick;
            internal double EndDistance;
        }
        readonly Dictionary<PlayableGroundTrail,TrailAxles> trailResidue=new(GroundTrailJournal.BySource);
        // Replay rows have no source tag. Only join consecutive visible rows at the
        // exact endpoint, with matching chassis and cumulative odometer.
        readonly Dictionary<(PlayableEntityKind,NavPoint),TrailAxles> replayResidue=new();
        readonly TrailGeometry streamingGeometry=new();
        TrailAxles activeResidue;
        PlayableGroundTrail activeTrail;
        bool activeTrailHasSource, hadLiveResidue;

        void BeginTransfer(PlayableGroundTrail sample)
        {
            activeTrail=sample;
            activeTrailHasSource=GroundTrailJournal.HasSource(sample);
            hadLiveResidue=false;
            if(activeTrailHasSource)hadLiveResidue=trailResidue.TryGetValue(sample,out activeResidue);
            else replayResidue.Remove((sample.Kind,sample.From),out activeResidue);
            // Encoded replay endpoints are rounded to millimetres and distance to float.
            double precision=activeTrailHasSource?.00001:.002+Math.Abs(sample.Distance)*1.2e-7;
            if(!activeResidue.End.Equals(sample.From) || sample.Tick<activeResidue.Tick ||
                sample.Tick-activeResidue.Tick>30*TrailArt.transferSeconds ||
                Math.Abs(activeResidue.EndDistance-sample.Distance)>precision)activeResidue=default;
        }

        void EndTransfer(PlayableGroundTrail sample)
        {
            if(!activeResidue.Left.Loaded&&!activeResidue.Right.Loaded){
                if(hadLiveResidue)trailResidue.Remove(sample);
                return;
            }
            activeResidue.End=sample.To;
            activeResidue.Tick=sample.Tick;
            double dx=sample.To.X-sample.From.X,dz=sample.To.Z-sample.From.Z;
            activeResidue.EndDistance=sample.Distance+Math.Sqrt(dx*dx+dz*dz);
            if(activeTrailHasSource)trailResidue[sample]=activeResidue;
            else replayResidue[(sample.Kind,sample.To)]=activeResidue;
        }

        float TrailDeckHeight(Vector3 point)
        {
            float height=point.y;
            foreach(var pad in territoryPads.Values){
                if(!pad.Root || !pad.Surface || !pad.Surface.sharedMesh)continue;
                var local=pad.Root.transform.InverseTransformPoint(point);
                if(Mathf.Abs(local.x)<=pad.Half.x && Mathf.Abs(local.z)<=pad.Half.y)
                    height=Mathf.Max(height,pad.Surface.transform.TransformPoint(
                        new Vector3(local.x,pad.Surface.sharedMesh.bounds.max.y,local.z)).y);
            }
            return height;
        }

        bool SupportsDeposit(NavPoint p)
        {
            var map=profile.AuthoredMap;
            if(map==null || map.SupportAt(p)==null)return false;
            foreach(var solid in map.Solids)if(solid.Contains(p))return false;
            if(map is FoundryMap foundry)
                foreach(var lava in foundry.Lava)if(lava.Contains(p))return false;
            if(map is MossHighlandMap moss)
                foreach(var river in moss.BorderRivers)if(river.Contains(p))return false;
            return true;
        }

        void BuildStreamingTrail(PlayableGroundTrail sample,PlayableSnapshot view)
        {
            streamingGeometry.Reset();
            BuildTrail(sample,view,streamingGeometry);
            DrawTrailRange(streamingGeometry,0,streamingGeometry.Centers.Count,streamingGeometry.SoftContacts,view);
        }

        void BuildTrail(PlayableGroundTrail s,PlayableSnapshot view,TrailGeometry geometry)
        {
            if(profile.AuthoredMap==null || profile.AuthoredMap is ProvingGroundMap ||
               profile.AuthoredMap is NullDockMap || profile.AuthoredMap is AntennaCityMap)return;
            var vertices=geometry.Vertices;var uv=geometry.Uv;var data=geometry.Data;var colors=geometry.Colors;
            bool tank=s.Kind==PlayableEntityKind.Tank,scout=s.Kind==PlayableEntityKind.Explorer,cerberus=s.Kind==PlayableEntityKind.Cerberus,igla=s.Kind==PlayableEntityKind.Igla;
            float scale=(float)(cerberus?PlayableUnitRules.CerberusModelScale(profile):igla?PlayableUnitRules.IglaModelScale:tank?profile.TankModelRadius*profile.TankModelScale/1.585:scout?profile.ExplorerModelRadius*profile.ExplorerModelScale/1.0773:profile.ShkvalModelRadius*profile.ShkvalModelScale/2.05);
            float gauge=(cerberus?TrailArt.cerberusGauge:igla?TrailArt.iglaGauge:tank?TrailArt.tankGauge:scout?TrailArt.explorerGauge:TrailArt.shkvalGauge)*scale;
            float width=(cerberus?TrailArt.cerberusWidth:igla?TrailArt.iglaWidth:tank?TrailArt.tankWidth:scout?TrailArt.explorerWidth:TrailArt.shkvalWidth)*scale;
            float pitch=(cerberus?TrailArt.cerberusPitch:igla?TrailArt.iglaPitch:tank?TrailArt.tankPitch:scout?TrailArt.explorerPitch:TrailArt.shkvalPitch)*scale;
            var from=new Vector2((float)s.From.X,(float)s.From.Z);var to=new Vector2((float)s.To.X,(float)s.To.Z);var delta=to-from;float length=delta.magnitude;
            if(length<.00001f)return;
            var forward=new Vector2((float)Math.Cos(s.Heading),(float)Math.Sin(s.Heading));
            var side=new Vector2(-forward.y,forward.x);
            float rear=(cerberus?TrailArt.cerberusRearContact:igla?TrailArt.iglaRearContact:tank?TrailArt.tankRearContact:scout?TrailArt.explorerRearContact:TrailArt.shkvalRearContact)*scale;
            float front=(cerberus?TrailArt.cerberusFrontContact:igla?TrailArt.iglaFrontContact:tank?TrailArt.tankFrontContact:scout?TrailArt.explorerFrontContact:TrailArt.shkvalFrontContact)*scale;
            // Expose impressions at the trailing contact edge, not under the chassis centre.
            var contact=forward*(Vector2.Dot(delta,forward)>=0?-rear:front);from+=contact;to+=contact;
            // Quarter-metre tessellation is a geometric clipping precision, not an art value.
            int steps=Mathf.Max(1,Mathf.CeilToInt(length/.25f));
            Span<Vector2> corners=stackalloc Vector2[4];
            for(int strip=-1;strip<=1;strip+=2)for(int j=0;j<steps;j++)
            {
                float a=(float)j/steps,b=(float)(j+1)/steps;
                Vector2 ca=Vector2.Lerp(from,to,a)+side*gauge*strip,cb=Vector2.Lerp(from,to,b)+side*gauge*strip;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if(UseTrailAllocationReferenceForQa){
                    corners=new Vector2[4];
                    TrailCornerArraysCreatedForQa++;
                }
#endif
                corners[0]=ca-side*width*.5f;
                corners[1]=ca+side*width*.5f;
                corners[2]=cb+side*width*.5f;
                corners[3]=cb-side*width*.5f;
                var centerPoint=new NavPoint(ca.x,ca.y);
                var kind=FixedTrailSurface(centerPoint);
                bool supported=kind!=GroundTrailSurfaceKind.Hard || SupportsDeposit(centerPoint);
                foreach(var corner in corners){
                    var point=new NavPoint(corner.x,corner.y);
                    var surface=FixedTrailSurface(point);
                    if(surface==GroundTrailSurfaceKind.Hard){
                        kind=surface;
                        if(!SupportsDeposit(point)){supported=false;break;}
                    }
                }
                if(strip>0)geometry.LastRight=geometry.Contacts.Count;
                else geometry.LastLeft=geometry.Contacts.Count;
                bool hard=kind==GroundTrailSurfaceKind.Hard;
                if(supported&&!hard)geometry.SoftContacts++;
                geometry.Contacts.Add(new TrailContact{Right=strip>0,Supported=supported,Hard=hard,
                    Start=s.Distance+length*a,End=s.Distance+length*b});
                Color color=kind==GroundTrailSurfaceKind.Snow?new Color(.41f,.51f,.64f,.7f):kind==GroundTrailSurfaceKind.Grass?new Color(.10f,.13f,.055f,TrailArt.grassStrength):kind==GroundTrailSurfaceKind.Soil?new Color(.16f,.12f,.085f,1):kind==GroundTrailSurfaceKind.Salt?new Color(.34f,.32f,.27f,.8f):new Color(.29f,.23f,.15f,.9f);

                for(int k=0;k<4;k++)
                {
                    var p=corners[k];var n=new NavPoint(p.x,p.y);float h=supported?(float)(profile.AuthoredMap?.SurfaceHeight(n)??0):0;
                    if(supported && profile.AuthoredMap is NereidaMap && kind==GroundTrailSurfaceKind.Snow)h+=.025f;
                    if(supported && kind==GroundTrailSurfaceKind.Hard){
                        if(OnRelayGround(n))h+=.065f;
                        else if(profile.AuthoredMap is ThermalRiftMap){
                            foreach(var yard in trailHardAreas)if(yard.Contains(n)){h+=ConstructionApronMesh.YardSlab;break;}
                        }
                        else if(profile.AuthoredMap is DeafMirrorMap moon && mirrorTrailPads!=null){
                            h=Mathf.Max(h,MirrorBridgeTop(moon,n));
                            foreach(var pad in mirrorTrailPads)
                                if(pad.Outer.Contains(n)){h=Mathf.Max(h,(float)pad.Height+ConstructionApronMesh.YardSlab);break;}
                        }
                    }
                    // Millimetre lift avoids coplanar depth conflict without floating tracks.
                    vertices.Add(new Vector3(p.x,h+.012f,p.y));
                    uv.Add(new Vector4(k==0||k==3?0:1,((float)s.Distance+length*(k<2?a:b))/pitch,0,0));
                    data.Add(new Vector4(s.Tick/30f,tank||cerberus||igla?0:scout?1:2,(int)kind,0));colors.Add(color);
                    var point=new Vector3(p.x,h,p.y);
                    geometry.PadPoints.Add(point);
                    geometry.IncludePadPoint(point);
                }
                {
                    var center=supported?Point(centerPoint):new Vector3(ca.x,0,ca.y);
                    geometry.Centers.Add(center);
                    geometry.IncludePadPoint(center);
                    if(geometry==streamingGeometry && geometry.Centers.Count>=TrailEntriesPerPage){
                        DrawTrailRange(geometry,0,geometry.Centers.Count,geometry.SoftContacts,view);
                        geometry.Reset();
                    }
                }
            }
        }
        private GroundTrailSurfaceKind FixedTrailSurface(NavPoint p, MapSupport support = null)
        {
            if(!double.IsFinite(p.X)||!double.IsFinite(p.Z))return GroundTrailSurfaceKind.Hard;
            if(!trailAreasInitialized){trailAreasInitialized=true;
                if(profile.AuthoredMap is ThermalRiftMap rift)
                    foreach(var site in rift.PavedSites(profile))
                        if(site.Kind!=PlayableBuildingKind.RelayTower)trailHardAreas.Add(RiftYardFootprint(site,profile));
                if(profile.AuthoredMap is NereidaMap shelf)
                    foreach(var site in shelf.Sites(profile))
                        if(TerritoryRules.Center(site.Kind)||site.Kind==PlayableBuildingKind.Mine)
                            trailHardAreas.Add(NereidaPreview.YardFootprint(site,profile));
                if(profile.AuthoredMap is WhiteMeridianMap meridian)
                    foreach(var site in meridian.Sites(profile)){
                        if(!TerritoryRules.Center(site.Kind))continue;
                        MeridianFoundationSize(site,MeridianArt,out float x,out float z);
                        var corners=MeridianContour(x,z,MeridianArt.foundationCorner,0);
                        trailHardAreas.Add(new NavObstacle(new NavPolygon(Array.ConvertAll(corners,
                            q=>new NavPoint(site.Position.X+q.x,site.Position.Z+q.y)))));
                    }
                if(profile.AuthoredMap is FoundryMap foundry){var art=FoundrySurfaceProfile.Load();foreach(var site in foundry.Sites(profile))if(site.Kind!=PlayableBuildingKind.Mine)trailHardAreas.Add(FoundryTerrainMesh.SitePad(site,profile,art));}
                if(profile.AuthoredMap is MossHighlandMap moss){trailMossArt=MossHighlandArtProfile.Load();foreach(var site in moss.Sites(profile))if(TerritoryRules.Center(site.Kind))trailHardAreas.Add(MossApronBounds(site,profile,trailMossArt));}
                if(profile.AuthoredMap is CrimsonGroveMap grove)
                {
                    var art=CrimsonGroveArtProfile.Load();
                    foreach(var site in grove.Sites(profile))
                        if(TerritoryRules.Center(site.Kind))trailHardAreas.Add(CrimsonGroveSurfaces.Pad(site,profile,art));
                }
                if(profile.AuthoredMap is BasaltCrownMap basalt){
                    trailBasaltMines=BasaltCrownDetails.Mines(basalt,profile);
                    trailBasaltArt=BasaltCrownArtProfile.Load();
                    trailBasaltPads=BasaltCrownDetails.SitePads(basalt,profile,trailBasaltArt);
                    trailBasaltPlaza=BasaltCrownRoads.Plaza(basalt,profile);
                }
            }
            foreach(var area in trailHardAreas)if(area.Contains(p))return GroundTrailSurfaceKind.Hard;
            if(trailBasaltPads!=null){
                if(BasaltCrownRoads.SignedDistance((float)p.X,(float)p.Z,trailBasaltArt,trailBasaltPlaza)<=0)return GroundTrailSurfaceKind.Hard;
                foreach(var mine in trailBasaltMines){
                    double x=Math.Abs(p.X-mine.Position.X),z=Math.Abs(p.Z-mine.Position.Z);
                    if(Math.Max(Math.Max(x,z),(x+z)*.70710678)<=trailBasaltArt.mineApronRadius-trailBasaltArt.mineApronFeather*.5f)
                        return GroundTrailSurfaceKind.Hard;
                }
                foreach(var pad in trailBasaltPads)if(BasaltCrownDetails.PadDistance(p,pad)<=0)return GroundTrailSurfaceKind.Hard;
            }
            var kind=TrailTerrainKind(p,support);
            if((trailBasaltPads!=null || profile.AuthoredMap is MossHighlandMap) && OnRelayGround(p))return GroundTrailSurfaceKind.Hard;
            if(profile.AuthoredMap is MossHighlandMap && mossPaintMask && mossAccentMask && SupportsDeposit(p))
                return MossContact(p,trailMossArt);
            if(trailBasaltPads!=null && basaltPaintMask && basaltAccentMask && SupportsDeposit(p)){
                float u=(float)(p.X/(2*profile.AuthoredMap.HalfExtent)+.5),v=(float)(p.Z/(2*profile.AuthoredMap.HalfExtent)+.5);
                var a=basaltPaintMask.GetPixelBilinear(u,v);
                var b=basaltAccentMask.GetPixelBilinear(u,v);
                kind=a.a+b.b>a.r+a.g+a.b+b.r+b.g?GroundTrailSurfaceKind.Sand:GroundTrailSurfaceKind.Hard;
            }
            if(kind==GroundTrailSurfaceKind.Hard)return kind;
            if(profile.AuthoredMap is CrimsonGroveMap groveMap&&
                (!groveSurfaceMask||CrimsonGroveSurfaces.HardGround(groveSurfaceMask,groveMap,p)))return GroundTrailSurfaceKind.Hard;
            return kind;
        }
        public GroundTrailSurfaceKind TrailSurface(NavPoint p) => TrailSurface(p, null);
        GroundTrailSurfaceKind TrailSurface(NavPoint p, MapSupport support)
        {
            var kind=FixedTrailSurface(p,support);
            if(kind==GroundTrailSurfaceKind.Hard||territoryPads.Count==0)return kind;
            return TrailPadAt(Point(p),null)?GroundTrailSurfaceKind.Hard:kind;
        }
        static bool FiniteTrailPoint(Vector3 p)=>!float.IsNaN(p.x)&&!float.IsInfinity(p.x)&&!float.IsNaN(p.y)&&!float.IsInfinity(p.y)&&!float.IsNaN(p.z)&&!float.IsInfinity(p.z)&&Mathf.Abs(p.x)<=1048576&&Mathf.Abs(p.z)<=1048576;
        void CaptureTrailPadQueries()
        {
            bool previouslyMemoized=trailPadMemoActive;
            trailPadQueriesActive=false;
            trailPadMemoActive=false;
            (trailPadQueries,previousTrailPadQueries)=(previousTrailPadQueries,trailPadQueries);
            trailPadQueries.Clear();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if(NativeTrailPadReferenceEvidence){previousTrailPadQueries.Clear();return;}
#endif
            // Only exact identity ancestors qualify. General TRS/shear and every
            // other orientation keep Unity's native inverse-transform predicate.
            bool identity=true;
            for(var node=root;node;node=node.parent)if(!node.localPosition.Equals(Vector3.zero)||!node.localRotation.Equals(Quaternion.identity)||!node.localScale.Equals(Vector3.one)){identity=false;break;}
            bool memoizable=identity;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            memoizable&=!DisableTrailPadMemoForQa&&!DisableTrailPadCandidateCullForQa;
#endif
            foreach(var pad in territoryPads.Values)if(pad.Root){
                var node=pad.Root.transform;var center=node.localPosition;var rotation=node.localRotation;var scale=node.localScale;
                bool direct=node.parent==root;
                memoizable&=direct&&FiniteTrailPoint(center)&&FiniteTrailPoint(scale);
                bool yaw=rotation.x==0&&rotation.z==0&&(rotation.y==0&&Mathf.Abs(rotation.w)==1||Mathf.Abs(rotation.y)==1&&rotation.w==0);
                // Bounds certify normal arithmetic for the native axis rotation;
                // they are numerical guards, not gameplay or art limits.
                bool axis=identity&&direct&&scale.Equals(Vector3.one)&&yaw&&FiniteTrailPoint(center)&&pad.Half.x>=1f/1024&&pad.Half.x<=1024&&pad.Half.y>=1f/1024&&pad.Half.y<=1024;
                trailPadQueries.Add(new TrailPadQuery{Node=node,Center=center,Rotation=rotation,Scale=scale,Half=pad.Half,Axis=axis});
            }
            trailPadQueriesActive=true;
            trailPadMemoActive=memoizable;
            if(memoizable){
                // Direct children of identity ancestors are fully described by
                // captured local TRS and apron size. Any change invalidates all
                // derived masks. Fog remains live even on a cache hit.
                bool unchanged=previouslyMemoized&&trailPadQueries.Count==previousTrailPadQueries.Count;
                for(int i=0;unchanged&&i<trailPadQueries.Count;i++)
                    unchanged=trailPadQueries[i].SamePlacement(previousTrailPadQueries[i]);
                if(!unchanged)trailPadRevision++;
            }
            previousTrailPadQueries.Clear();
        }
        // A staged world can already have impressions when its prepared surface masks
        // and relay paving arrive. Keep the vehicle density history across preparation.
        void InvalidateTrailTerrain()
        {
            trailAreasInitialized=false;trailHardAreas.Clear();trailBasaltPads=null;mirrorTrailPads=null;
            trailMineAccesses=null;trailCrossingsArt=null;
            trailTerrainKinds.Clear();trailTerrainOrder.Clear();trailTerrainCapacity=TrailTerrainCacheCapacity;
            preparedTrailView=null;
            trailGeometry.Clear();ClearTrailPages();trailGeometryQuads=0;trailGeometryStyleValid=false;
            trailSequence=-1;trailCount=-1;trailShareVision=null;
        }
        void ClearGroundTrails()
        {
            InvalidateTrailTerrain();
            ClearTrailMeshLeases();
            trailResidue.Clear();replayResidue.Clear();activeTrail=null;activeResidue=default;
            trailVehicles.Clear();trailGeometryPool.Clear();trailGeometryRetired.Clear();if(trailObject)ReleaseWorldObject(trailObject);if(trailMaterial)ReleaseWorldObject(trailMaterial);trailObject=null;trailMaterial=null;trailSequence=-1;trailGeneration=-1;trailCount=-1;trailLast=null;trailVertices.Clear();trailPadQueries.Clear();previousTrailPadQueries.Clear();trailPadCandidates.Clear();trailPadQueriesActive=trailPadMemoActive=false;}
    }
}
