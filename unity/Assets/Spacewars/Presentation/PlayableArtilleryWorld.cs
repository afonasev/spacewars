using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private readonly Dictionary<int,GameObject> impactMarkers=new Dictionary<int,GameObject>(),impactEffects=new Dictionary<int,GameObject>();
        private readonly HashSet<int> cruiserBlasts=new HashSet<int>();
        // Bridge the launch from the displayed weapon pose to the simulation flight.
        private const int DirectLaunchBlendTicks=3;
        private readonly Dictionary<int,(Vector3 Offset,long ObservedTick)> directLaunchOffsets=
            new Dictionary<int,(Vector3 Offset,long ObservedTick)>();
        private MaterialPropertyBlock markerProperties;
        private static readonly int MarkerColor=Shader.PropertyToID("_BaseColor");
        private static readonly int ContactProgress=Shader.PropertyToID("_ContactProgress");
        private Material artilleryTransparent;
        private ShkvalArtProfile shkvalArt;
        private ShkvalArtProfile ShkvalArt=>shkvalArt??(shkvalArt=ShkvalArtProfile.Load());
        private readonly WebProjectileVisuals projectileVisuals=new WebProjectileVisuals();
        private HawkVisualProfile hawkVisual;
        private Material TransparentArtillery
        {
            get
            {
                if(artilleryTransparent)return artilleryTransparent;
                artilleryTransparent=new Material(Shader.Find("Universal Render Pipeline/Lit"));
                artilleryTransparent.SetFloat("_Surface",1);artilleryTransparent.SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha);artilleryTransparent.SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);artilleryTransparent.SetFloat("_ZWrite",0);artilleryTransparent.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");artilleryTransparent.renderQueue=3000;return artilleryTransparent;
            }
        }
        private Color ShotColor(PlayableOwner owner,float alpha=1)=>owner==LocalOwner?new Color(.19f,.72f,.77f,alpha):new Color(.93f,.34f,.23f,alpha);
        private GameObject EffectPart(string name,Transform parent,Vector3 position,Vector3 scale,Color color,PrimitiveType shape,bool transparent=false)
        {
            var g=world.Part(name,parent,position,scale,color,shape);
            if(transparent)g.GetComponent<Renderer>().sharedMaterial=TransparentArtillery;
            var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);g.GetComponent<Renderer>().SetPropertyBlock(block);return g;
        }
        private void ClearArtilleryEffects()
        {
            cruiserBlasts.Clear();ClearDirectContacts();directLaunchOffsets.Clear();observedShkvalLaunches.Clear();shkvalLaunchFrames.Clear();
            foreach(var g in impactMarkers.Values)Destroy(g);impactMarkers.Clear();foreach(var g in impactEffects.Values)Destroy(g);impactEffects.Clear();
        }
        private void ApplyDirectLaunch(PlayableProjectileSnapshot shot,Transform shell,bool created)
        {
            long launchTick=shot.DirectLaunchTick.Value;
            long age=view.Tick-launchTick;
            if(age>=DirectLaunchBlendTicks){directLaunchOffsets.Remove(shot.Id);return;}
            // A newly visible shot already in flight must not jump back to its source.
            if(created&&age>=0&&age<=1&&world.Actors.TryGetValue(shot.OwnerId,out var source)&&source.Root.gameObject.activeInHierarchy)
            {
                var start=world.DirectMuzzle(source,shot.Kind,shot.DirectBarrel);
                if(shot.Kind==PlayableEntityKind.Explorer)start+=shell.right*shell.localScale.x/2;
                directLaunchOffsets[shot.Id]=(start-shell.position,view.Tick);
            }
            if(directLaunchOffsets.TryGetValue(shot.Id,out var launch))
            {
                float progress=(float)(view.Tick-launch.ObservedTick)/(launchTick+DirectLaunchBlendTicks-launch.ObservedTick);
                shell.position+=launch.Offset*(1-Mathf.Clamp01(progress));
            }
        }
        private void RenderProjectiles()
        {
            var live=new HashSet<int>();var markerIds=new HashSet<int>();
            UpdateShkvalLaunchPresentation();
            foreach(var p in view.Projectiles)
            {
                // Ground offset and wafer thickness avoid depth fighting; they do not size the danger area.
                if(p.Marker!=null)
                {
                    markerIds.Add(p.Id);
                    if(!impactMarkers.TryGetValue(p.Id,out var marker)){marker=projectileVisuals.ImpactBrackets(transform);world.Layer(marker);impactMarkers.Add(p.Id,marker);}
                    var tint=MatchPaint(p.Faction);
                    tint.a=(float)p.Marker.Opacity;
                    markerProperties??=new MaterialPropertyBlock();
                    markerProperties.SetColor(MarkerColor,tint);
                    markerProperties.SetFloat(ContactProgress,(float)p.Marker.ContactProgress);
                    marker.GetComponent<Renderer>().SetPropertyBlock(markerProperties);
                    marker.transform.position=world.Point(p.Marker.Position)+Vector3.up*.015f;
                    var slope=profile.AuthoredMap?.SurfaceGradient(p.Marker.Position)??default(NavPoint);
                    marker.transform.rotation=Quaternion.FromToRotation(Vector3.up,new Vector3(-(float)slope.X,1,-(float)slope.Z).normalized);
                    marker.transform.localScale=Vector3.one*(float)p.Marker.Radius;
                }
                if(!p.Visible)continue;live.Add(p.Id);
                bool created=!shells.TryGetValue(p.Id,out var shell);
                if(created)
                {
                    if((p.Kind==PlayableEntityKind.Hawk||p.Rocket))
                    {shell=projectileVisuals.HawkRocket(transform,(float)profile.HawkMissileRadius,(float)profile.HawkMissileLength,ShotColor(p.Faction));}
                    else if(p.Kind==PlayableEntityKind.Shkval)
                    {
                        shell=CreateShkvalFlight(p);
                    }
                    else if(p.Kind==PlayableEntityKind.Leviathan)shell=projectileVisuals.CruiserRound(transform);
                    else if(p.Kind==PlayableEntityKind.Tank&&profile.TankProjectileType=="kinetic-shell")shell=projectileVisuals.Tank(transform,world.HybridTanks);
                    else if(p.Kind==PlayableEntityKind.Explorer)shell=projectileVisuals.Tracer(transform,(float)profile.ExplorerTracerLength,(float)profile.ExplorerTracerThickness);
                    else shell=world.Part("Energy orb",transform,Vector3.zero,Vector3.one*.36f,new Color(.498f,.965f,1),PrimitiveType.Sphere);
                    world.Layer(shell);shells[p.Id]=shell;
                }
                shell.transform.position=new Vector3((float)p.Position.X,(float)p.Height,(float)p.Position.Z);
                shell.transform.rotation=Quaternion.Euler(0,-(float)p.Heading*Mathf.Rad2Deg,0)*Quaternion.Euler(0,0,(float)p.Pitch*Mathf.Rad2Deg);
                if(p.Kind==PlayableEntityKind.Explorer&&!p.Rocket)
                {
                    float width=PlayableWorld.VisibleEffectWidth(cameraView,(float)profile.ExplorerTracerThickness);
                    shell.transform.localScale=new Vector3((float)profile.ExplorerTracerLength,width,width);
                }
                if(p.DirectLaunchTick.HasValue)ApplyDirectLaunch(p,shell.transform,created);
                if((p.Kind==PlayableEntityKind.Hawk||p.Rocket))shell.transform.localScale=Vector3.one*(float)profile.HawkMissileVisualScale;
                if((p.Kind==PlayableEntityKind.Hawk||p.Rocket))
                {hawkVisual=hawkVisual??HawkVisualProfile.Load();projectileVisuals.Exhaust(shell,(float)profile.HawkMissileLength*hawkVisual.exhaustLength,(float)profile.HawkMissileRadius*hawkVisual.exhaustWidth,(float)profile.WeaponMuzzleCoreRatio,hawkVisual.exhaustOpacity);}
                if(p.Kind==PlayableEntityKind.Shkval)
                {
                    ApplyShkvalMuzzlePose(p,shell.transform);
                    float pulse=1+ShkvalArt.flamePulse*Mathf.Sin((float)p.Age*ShkvalArt.flameFrequency*Mathf.PI*2);
                    float boost=pulse*(1+(float)(profile.ShkvalExhaustStartBoost-1)*Mathf.Clamp01(1-(float)(p.Age/profile.ShkvalExhaustStartupSec)));
                    projectileVisuals.Exhaust(shell,(float)profile.ShkvalExhaustLength*boost,(float)profile.ShkvalExhaustRadius*boost,(float)profile.WeaponMuzzleCoreRatio,(float)profile.ShkvalExhaustOpacity);
                    UpdateShkvalExhaustClip(p,shell);
                }
            }
            foreach(var id in shells.Keys.Where(id=>!live.Contains(id)).ToArray()){Destroy(shells[id]);shells.Remove(id);directLaunchOffsets.Remove(id);observedShkvalLaunches.Remove(id);shkvalLaunchFrames.Remove(id);}
            foreach(var id in impactMarkers.Keys.Where(id=>!markerIds.Contains(id)).ToArray()){Destroy(impactMarkers[id]);impactMarkers.Remove(id);}
            var effects=new HashSet<int>();foreach(var p in view.Impacts)
            {
                effects.Add(p.Id);if(!impactEffects.TryGetValue(p.Id,out var effect)){bool cruiser=view.Sounds.Any(s=>s.Kind==PlayableSoundKind.Impact&&s.Weapon==PlayableEntityKind.Leviathan&&s.Tick==p.Tick&&s.Position.Equals(p.Point.Ground));
                    if(cruiser)cruiserBlasts.Add(p.Id);
                    effect=cruiser?projectileVisuals.CruiserImpact(transform,p.Id):projectileVisuals.ImpactFlash(transform);world.Layer(effect);impactEffects.Add(p.Id,effect);}
                effect.transform.position=new Vector3((float)p.Point.X,(float)p.Point.Y,(float)p.Point.Z);
                float age=Mathf.Clamp01((float)((view.Tick-p.Tick)/30d/profile.ImpactEffectSec));
                if(cruiserBlasts.Contains(p.Id))
                {
                    float radius=Mathf.Clamp((float)p.Radius,.55f,1.6f);
                    projectileVisuals.UpdateCruiserImpact(effect,age,radius);
                    continue;
                }
                effect.transform.localScale=Vector3.one*(float)profile.ImpactEffectRadius*2*Mathf.Max(Mathf.Epsilon,age);
                WebProjectileVisuals.Opacity(effect,1-age);
            }
            foreach(var id in impactEffects.Keys.Where(id=>!effects.Contains(id)).ToArray()){Destroy(impactEffects[id]);impactEffects.Remove(id);cruiserBlasts.Remove(id);}
        }
    }
}
