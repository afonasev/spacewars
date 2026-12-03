using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        sealed class UnitWreck
        {public ModelDetailLod Detail;public GameObject Model,Smoke,Hit;public PlayableWreckSnapshot State;public Transform[] Debris;public Vector3[] Velocities;public Color? DebrisPaint;}
        readonly Dictionary<int,UnitWreck> unitWrecks=new Dictionary<int,UnitWreck>();
        readonly WebProjectileVisuals wreckFlashVisuals=new WebProjectileVisuals();
        readonly WreckSmokeVisuals wreckSmokeVisuals=new WreckSmokeVisuals();
        Color? wreckKeyColor;
        Color WreckKeyColor{get{if(!wreckKeyColor.HasValue){var light=IndustrialLightingProfile.Load(profile.AuthoredMap?.Id);wreckKeyColor=Color.HSVToRGB(light.sunHue,light.sunSaturation,1);}return wreckKeyColor.Value;}}
        long wreckGeneration=long.MinValue,wreckTick=-1;
        public UnitWreckProfile WreckProfile{get;}=UnitWreckProfile.Load();
        public int UnitWreckCount=>unitWrecks.Values.Count(w=>w.State.HasGround&&w.State.DestroyedTick<0);
        public int AirDestructionCount=>unitWrecks.Values.Count(w=>PlayableUnitRules.Aircraft(w.State.Kind)&&!w.State.HasGround&&wreckTick<w.State.RevealTick+(long)Math.Ceiling(profile.HawkDebrisSeconds*30));
        // Keep approved prefab/LOD resources resident before combat begins. Previously
        // the first death synchronously loaded a mesh catalogue on the render thread.
        readonly Dictionary<string,UnityEngine.Object> wreckResources=new Dictionary<string,UnityEngine.Object>();
        System.Collections.IEnumerator PrepareWreckResources()
        {
            var budget=new LoadingFrameBudget();
            foreach(string kind in new[]{"Skat","Igla"})for(int variant=1;variant<=3;variant++)foreach(string tier in new[]{"close","normal","far"}){
                string key="StyleA/"+kind+"/wreck-"+variant+"-"+tier;
                var asset=Resources.Load<GameObject>(key);if(!asset)throw new InvalidOperationException("Missing wreck "+key);
                wreckResources[key]=asset;
                if(budget.Expired){yield return null;budget.Restart();}
            }
            foreach(string kind in new[]{"tank","explorer","shkval","hawk"})foreach(bool upgraded in new[]{false,true})
                for(int variant=1;variant<=(kind=="hawk"?4:3);variant++){
                    string key=kind+(upgraded?"-upgraded-":"-")+variant;
                    foreach(string prefix in new[]{"Wrecks/","ModelDetail/Wrecks/"}){
                        // Drain tooling and staged loading use the same resource path.
                        var asset=Resources.Load<UnityEngine.Object>(prefix+key);
                        if(asset)wreckResources[prefix+key]=asset;
                        if(budget.Expired){yield return null;budget.Restart();}
                    }
                    if(wreckResources.TryGetValue("Wrecks/"+key,out var prefab)&&prefab is GameObject model)
                        wreckDetailBindings[key]=DescribeWreckDetail(model,key);
                    if(budget.Expired){yield return null;budget.Restart();}
                }
        }
        public void RenderUnitWrecks(PlayableSnapshot view)
        {
            if(view==null)return;
            // Device preference affects presentation only; authority and obstacles stay live.
            if(!NativeGraphicsSettings.UnitWrecksEnabled){
                foreach(var w in unitWrecks.Values){if(w.Model)w.Model.SetActive(false);if(w.Smoke)w.Smoke.SetActive(false);if(w.Hit)w.Hit.SetActive(false);}
                if(unitWrecks.Count>0)ClearUnitWrecks();
                RenderVehicleBursts(view, false);return;
            }
            if(wreckGeneration!=view.Generation||view.Tick<wreckTick){ClearUnitWrecks();wreckGeneration=view.Generation;}
            RenderVehicleBursts(view, true);
            wreckTick=view.Tick;var current=new HashSet<int>(view.Wrecks.Select(w=>w.Id));
            foreach(var id in unitWrecks.Keys.Where(id=>!current.Contains(id)).ToArray()){ReleaseWreck(unitWrecks[id]);unitWrecks.Remove(id);}
            foreach(var state in view.Wrecks){
                if(unitWrecks.TryGetValue(state.Id,out var previous)&&previous.State.HasGround!=state.HasGround){ReleaseWreck(previous);unitWrecks.Remove(state.Id);}
                if(!unitWrecks.TryGetValue(state.Id,out var w)){
                    w=new UnitWreck{State=state};unitWrecks.Add(state.Id,w);
                    if(state.HasGround){
                        bool derived=state.Kind==PlayableEntityKind.Skat||state.Kind==PlayableEntityKind.Igla;
                        string kind=state.Kind==PlayableEntityKind.Hawk?"hawk":state.Kind==PlayableEntityKind.Explorer?"explorer":state.Kind==PlayableEntityKind.Shkval?"shkval":"tank";
                        if(state.Kind==PlayableEntityKind.Breacher)w.Model=BreacherPresentation.Create(ModelPrefab(BreacherPresentation.Asset),root);
                        else if(state.Kind==PlayableEntityKind.Leviathan)w.Model=LeviathanPresentation.Create(root);
                        else if(derived)w.Model=NewVehicleWrecks.Create(root,state.Kind,state.Variant);
                        else if(state.Kind==PlayableEntityKind.Cerberus)w.Model=CerberusPresentation.Create(root,true);
                        else{
                            var prefab=Resources.Load<GameObject>("Wrecks/"+kind+(state.Upgraded?"-upgraded-":"-")+state.Variant);
                            if(!prefab)throw new InvalidOperationException("Missing approved wreck for "+kind);
                            w.Model=UnityEngine.Object.Instantiate(prefab,root,false);
                        }
                        w.Model.name="Unit wreck "+state.Id;Layer(w.Model);
                        w.Detail=state.Kind==PlayableEntityKind.Breacher||state.Kind==PlayableEntityKind.Leviathan||derived||state.Kind==PlayableEntityKind.Cerberus?w.Model.GetComponent<ModelDetailLod>():BindWreckDetail(w.Model,kind+(state.Upgraded?"-upgraded-":"-")+state.Variant);
                        double scale=state.Kind==PlayableEntityKind.Breacher?BreacherPresentation.Scale:state.Kind==PlayableEntityKind.Leviathan?1:state.Kind==PlayableEntityKind.Skat?PlayableUnitRules.SkatModelScale:state.Kind==PlayableEntityKind.Igla?PlayableUnitRules.IglaModelScale:state.Kind==PlayableEntityKind.Cerberus?PlayableUnitRules.CerberusModelScale(profile):state.Kind==PlayableEntityKind.Hawk?profile.HawkModelScale:state.Kind==PlayableEntityKind.Shkval?profile.ShkvalModelRadius*profile.ShkvalModelScale/2.05:state.Kind==PlayableEntityKind.Explorer?profile.ExplorerModelRadius*profile.ExplorerModelScale/1.0773:profile.TankModelRadius*profile.TankModelScale/1.585;
                        w.Model.transform.localScale=Vector3.one*(float)scale;
                        foreach(var renderer in w.Model.GetComponentsInChildren<Renderer>())
                            if(renderer is MeshRenderer or SkinnedMeshRenderer)MaterialFinish?.ApplyWreck(renderer,WreckKeyColor);
                    }
                    if(PlayableUnitRules.Aircraft(state.Kind)&&!state.HasGround){
                        w.Model=new GameObject("Air destruction "+state.Id);w.Model.transform.SetParent(root,false);Layer(w.Model);
                        int count=(int)profile.HawkDebrisCount;w.Debris=new Transform[count];w.Velocities=new Vector3[count];
                        for(int i=0;i<count;i++){double angle=state.Heading+i*2*Math.PI/count;var fragment=Part("Air fragment",w.Model.transform,Vector3.zero,Vector3.one*(float)(state.Radius/count),Dark).transform;var collider=fragment.GetComponent<Collider>();if(collider)collider.enabled=false;w.Debris[i]=fragment;w.Velocities[i]=new Vector3((float)Math.Cos(angle),1,(float)Math.Sin(angle))*(float)profile.HawkDebrisSpeed;}
                    }
                    w.Smoke=wreckSmokeVisuals.Create(root,state.Id);Layer(w.Smoke);
                }
                w.State=state;bool visible=view.Vision==null||view.Vision.IsVisible(state.PositionAt(view.Tick));
                bool landed=view.Tick>=state.RevealTick;
                var (ground, slope)=WreckGroundPose(state,landed);
                long effectTick=state.HasGround?state.DeathTick:state.RevealTick;double age=(view.Tick-effectTick)/30d;
                double fall=PlayableUnitRules.Aircraft(state.Kind)&&state.HasGround?Math.Max(0,Math.Min(1,(double)(view.Tick-state.DeathTick)/Math.Max(1,state.LandTick-state.DeathTick))):PlayableUnitRules.Aircraft(state.Kind)?0:1;
                var at=ground+Vector3.up*(float)((state.DeathHeight-ground.y)*(1-fall*fall));
                if(w.Debris!=null){
                    var color=OwnerPaint?.Invoke(state.Owner)??(state.Owner==PlayableOwner.Player?Ally:Enemy);
                    if(w.DebrisPaint!=color)
                    {
                        w.DebrisPaint=color;
                        var block=new MaterialPropertyBlock();
                        block.SetColor("_BaseColor",color);
                        for(int i=0;i<w.Debris.Length;i+=2)w.Debris[i].GetComponent<Renderer>().SetPropertyBlock(block);
                    }
                    w.Model.SetActive(visible&&!ShowingIntactHull(state.Id)&&age>=0&&age<profile.HawkDebrisSeconds);
                    for(int i=0;i<w.Debris.Length;i++){var fragment=w.Debris[i];var pos=at+w.Velocities[i]*(float)age+Vector3.down*(float)(profile.HawkDebrisGravity*age*age/2);double floor=WreckDebrisFloor(new NavPoint(pos.x,pos.z));fragment.gameObject.SetActive(pos.y>floor+profile.HawkMissileRadius);fragment.position=pos;fragment.rotation=Quaternion.Euler((float)(age*profile.HawkRotorSpeed),(float)(i*360d/w.Debris.Length+age*profile.HawkRotorSpeed),0);}
                }
                else if(w.Model){
                    double sink=view.Tick<state.SinkTick?0:Math.Min(1,(double)(view.Tick-state.SinkTick)/Math.Max(1,state.ExpireTick-state.SinkTick));
                    // The flying wing is thinner than the shared burial range. Keep
                    // half its authored vertical envelope visible above the support.
                    double burial=state.Kind==PlayableEntityKind.Skat?Math.Min(state.Burial,w.Detail.ReferenceBounds.extents.y*w.Model.transform.localScale.y):state.Burial;
                    var heading=Quaternion.Euler(0,90-(float)state.Heading*Mathf.Rad2Deg,0);
                    var tilt=Quaternion.identity;
                    bool falling=PlayableUnitRules.Aircraft(state.Kind)&&view.Tick<state.LandTick;
                    if(state.IsAirborneKind && state.HasGround){
                        AirWreckPose(state,view.Tick,(float)fall,(float)state.DeathHeight-ground.y,heading,out var offset,out tilt);
                        at+=offset;
                    }
                    w.Model.transform.position=at-Vector3.up*(float)(burial*fall+profile.WreckSinkDepth*sink);
                    w.Model.transform.rotation=Quaternion.FromToRotation(Vector3.up,new Vector3(-(float)slope.X,1,-(float)slope.Z).normalized)*
                        OrientUnitModel(state.Kind,heading*tilt);
                    w.Model.SetActive(visible&&state.DestroyedTick<0&&view.Tick<state.ExpireTick&&!ShowingIntactHull(state.Id)&&(landed||falling));
                }
                // Ground death smoke starts at death; falling aircraft emit on contact.
                long smokeStart=PlayableUnitRules.Aircraft(state.Kind)&&state.HasGround?state.LandTick:state.HasGround?state.DeathTick:state.RevealTick;
                double smokeAge=(view.Tick-smokeStart)/30d;
                w.Smoke.SetActive(visible&&state.DestroyedTick<0&&smokeAge>=0&&smokeAge<profile.UnitDeathSmokeSeconds);
                w.Smoke.transform.position=state.HasGround?ground:at;
                wreckSmokeVisuals.Update(w.Smoke,(float)(smokeAge/profile.UnitDeathSmokeSeconds),(float)profile.WreckSmokeSize,(float)(profile.WreckSmokeRise*profile.UnitDeathSmokeSeconds),(float)profile.WreckSmokeOpacity);
                if(state.DestroyedTick>=0){
                    if(!w.Hit){w.Hit=wreckFlashVisuals.DirectImpact(root,state.Id,state.ImpactKind==PlayableEntityKind.Tank);Layer(w.Hit);w.Smoke.SetActive(false);}
                    double hitAge=(view.Tick-state.DestroyedTick)/30d;
                    w.Hit.transform.position=ground+Vector3.up*(float)(state.Radius/2);w.Hit.SetActive(visible&&hitAge<profile.DirectImpactSeconds);
                    wreckFlashVisuals.UpdateDirectImpact(w.Hit,(float)(hitAge/profile.DirectImpactSeconds),(float)profile.DirectImpactRadius,(float)profile.DirectImpactSparkLength,(float)profile.DirectImpactSparkWidth,(float)profile.DirectImpactGlow,0);
                    w.Smoke.SetActive(visible&&hitAge<profile.WreckHitSmokeSeconds);w.Smoke.transform.position=ground;
                    wreckSmokeVisuals.Update(w.Smoke,(float)(hitAge/profile.WreckHitSmokeSeconds),(float)profile.WreckSmokeSize,(float)(profile.WreckSmokeRise*profile.WreckHitSmokeSeconds),(float)profile.WreckSmokeOpacity);
                }
            }
        }
        (Vector3 Ground, NavPoint Slope) WreckGroundPose(PlayableWreckSnapshot state, bool landed)
        {
            var point = state.Position;
            if (!state.HasGround)
                return (new Vector3((float)point.X, (float)state.DeathHeight, (float)point.Z), default);

            var terrain = profile.AuthoredMap;
            if (!(terrain is ILayeredPlayableTerrain layered))
                return (Point(point), landed ? terrain?.SurfaceGradient(point) ?? default : default);

            var layers = layered.LayeredNavigation.Surfaces;
            MapSupport support = null;
            if (state.PhysicalLayer >= 0 && state.PhysicalLayer < layers.Count)
            {
                var surfaceId = layers[state.PhysicalLayer].Id;
                support = layered.Supports.FirstOrDefault(piece => piece.SurfaceId == surfaceId && piece.Contains(point));
            }
            if (support == null && layered.TryLocate(point, 0, out var location))
                support = layered.Supports.FirstOrDefault(piece => piece.SurfaceId == location.SurfaceId && piece.Contains(point));

            // Without a resolved layer, use the recorded height instead of selecting another floor.
            double height = support?.HeightAt(point) ?? state.DeathHeight;
            return (new Vector3((float)point.X, (float)height, (float)point.Z),
                landed ? support?.Gradient ?? default : default);
        }

        double WreckDebrisFloor(NavPoint point)
        {
            var terrain = profile.AuthoredMap;
            if (terrain is NereidaMap nereida) return nereida.OverheadSurfaceHeight(point);
            if (!(terrain is ILayeredPlayableTerrain layered)) return terrain?.SurfaceHeight(point) ?? 0;

            double floor = double.NegativeInfinity;
            foreach (var support in layered.Supports)
                if (support.Contains(point)) floor = Math.Max(floor, support.HeightAt(point));
            return double.IsNegativeInfinity(floor) ? 0 : floor;
        }

        void AirWreckPose(PlayableWreckSnapshot state, long tick, float t, float clearance, Quaternion heading,
            out Vector3 offset, out Quaternion tilt)
        {
            float side = (state.Id & 1) == 0 ? 1f : -1f;
            if (state.Kind == PlayableEntityKind.Hawk)
            {
                offset = Vector3.zero;
                tilt = Quaternion.identity;
                if (t <= 0 || t >= 1) return;
                float envelope = Mathf.Sin(Mathf.PI * t);
                float radius = Mathf.Min((float)state.Radius, Mathf.Max(0f, clearance));
                float phase = 2f * Mathf.PI * t;
                offset = heading * new Vector3(side * Mathf.Sin(phase), 0f, Mathf.Cos(phase))
                    * (WreckProfile.hawkSpiralRadii * radius * envelope);
                tilt = Quaternion.Euler(0f, side * 360f * t, side * WreckProfile.hawkBankDegrees * envelope);
                return;
            }

            var point = state.PositionAt(tick);
            offset = new Vector3((float)(point.X-state.Position.X), 0, (float)(point.Z-state.Position.Z));
            var travel = new Vector3((float)(state.Position.X-state.DeathPosition.X), 0,
                (float)(state.Position.Z-state.DeathPosition.Z));
            float glide = Mathf.Clamp01(travel.magnitude / (float)state.Radius);
            float turn = Vector3.SignedAngle(heading * Vector3.forward, travel, Vector3.up) * glide;
            float progress = Mathf.SmoothStep(0, 1, t);
            float settle = 1 - Mathf.SmoothStep(0, 1, (tick-state.LandTick) / (float)WreckProfile.skatSettleTicks);
            float bank = Mathf.Lerp(WreckProfile.skatHoverBankDegrees, WreckProfile.skatBankDegrees, glide)
                * progress * settle;
            float pitch = WreckProfile.skatDiveDegrees * glide * t * t * settle;
            tilt = Quaternion.Euler(pitch, turn * progress, side * bank);
            // The wingtip touches first. Lower the centre as the wing comes to rest.
            offset.y = (float)PlayableUnitRules.SkatModelScale * Mathf.Sin(bank * Mathf.Deg2Rad) * t * t;
        }
        void ReleaseWreck(UnitWreck w){ReleaseWorldObject(w.Model);ReleaseWorldObject(w.Smoke);ReleaseWorldObject(w.Hit);}
        void ClearUnitWrecks(){ClearVehicleBursts();foreach(var w in unitWrecks.Values)ReleaseWreck(w);unitWrecks.Clear();wreckSmokeVisuals.Dispose();wreckGeneration=long.MinValue;wreckTick=-1;}
    }
}
