using System.Linq;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed class LeviathanPresentation : MonoBehaviour
    {
        private Transform[][] guns,slides,flashes;
        private LeviathanFireControl warning;
        private readonly Renderer[] muzzleJets = new Renderer[2];
        private MaterialPropertyBlock flashPaint;
        private Material jetMaterial;
        private readonly long[] lastShot={-100,-100};
        public static GameObject Create(Transform parent)
        {
            var root=new GameObject("Leviathan");
            root.transform.SetParent(parent,false);
            var rig=root.AddComponent<LeviathanPresentation>();
            var tiers=new[]{"close","normal","far"}.Select(key=>
                Instantiate(Resources.Load<GameObject>("StyleA/Leviathan/"+key),root.transform,false)).ToArray();
            foreach(var tier in tiers)IglaPresentation.BindFleetMaterials(tier);
            Transform[][] Nodes(string prefix)=>new[]{"Left","Right"}.Select(side=>
                tiers.Select(t=>t.GetComponentsInChildren<Transform>(true).Single(n=>n.name==prefix+side)).ToArray()).ToArray();
            rig.guns=Nodes("gun");rig.slides=Nodes("recoil");rig.flashes=Nodes("flash");
            foreach(var flash in rig.flashes.SelectMany(parts=>parts))flash.gameObject.SetActive(false);
            root.AddComponent<ModelDetailLod>().ConfigureGroups(tiers,new Bounds(new Vector3(0,.52f,.08f),new Vector3(3.14f,1.08f,2.3f)));
            var sight=new GameObject("Leviathan fire control");
            sight.transform.SetParent(root.transform,false);
            rig.warning=sight.AddComponent<LeviathanFireControl>();
            rig.warning.Initialize();
            rig.flashPaint=new MaterialPropertyBlock();
            rig.jetMaterial=new Material(Resources.Load<Shader>("TankMuzzle"));
            for(int side=0;side<2;side++)
            {
                var jet=GameObject.CreatePrimitive(PrimitiveType.Quad);
                jet.name="Barrel discharge"; jet.transform.SetParent(root.transform,false);
                var collider=jet.GetComponent<Collider>(); collider.enabled=false;
                if(Application.isPlaying)Destroy(collider);else DestroyImmediate(collider);
                var renderer=jet.GetComponent<Renderer>();renderer.sharedMaterial=rig.jetMaterial;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
                rig.muzzleJets[side]=renderer;renderer.enabled=false;
            }
            return root;
        }

        private void OnDestroy(){if(Application.isPlaying)Destroy(jetMaterial);else DestroyImmediate(jetMaterial);}

        public Vector3 MuzzlePosition(int side)
        {
            for(int tier=0;tier<guns[side].Length;tier++)
                if(guns[side][tier].gameObject.activeInHierarchy)return flashes[side][tier].position;
            return flashes[side][0].position;
        }

        public void Display(PlayableEntitySnapshot unit,PlayableSnapshot view,PlayableProfile profile)
        {
            var sweep=unit.Sweep;
            Vector3 Surface(NavPoint point)=>new Vector3((float)point.X,(float)(profile.AuthoredMap?.SupportAt(point)?.HeightAt(point)??0)+.045f,(float)point.Z);
            warning.Draw(sweep,view.Tick,profile);
            foreach(var sound in view.Sounds)
                if(sound.Weapon==PlayableEntityKind.Leviathan&&sound.Kind==PlayableSoundKind.Shot&&sound.UnitId==unit.Id&&sound.ShotSide>=0&&sound.ShotSide<2)
                    lastShot[sound.ShotSide]=System.Math.Max(lastShot[sound.ShotSide],sound.Tick);
            for(int side=0;side<2;side++)
            {
                Vector3 target=default;
                if(sweep.HasValue)
                {
                    target=Surface(sweep.Value.Aim(profile.LeviathanWidth,side,sweep.Value.Phase));
                }
                for(int tier=0;tier<guns[side].Length;tier++)
                {
                    var gun=guns[side][tier];
                    if(sweep.HasValue)gun.localRotation=Quaternion.Inverse(gun.parent.rotation)*Quaternion.LookRotation(target-gun.position,Vector3.up);
                    else if(view.Tick-lastShot[side]>4)gun.localRotation=Quaternion.RotateTowards(gun.localRotation,Quaternion.identity,Time.deltaTime*150);
                    float age=Mathf.Max(0,(view.Tick-lastShot[side])/30f);
                    if(gun.gameObject.activeInHierarchy)
                    {
                        var jet=muzzleJets[side];jet.enabled=age<.17f;
                        if(jet.enabled)
                        {
                            jet.transform.SetPositionAndRotation(flashes[side][tier].position,gun.rotation);
                            jet.transform.localScale=Vector3.one*(.44f-.10f*age/.17f);
                            flashPaint.SetFloat("_Phase",age/.17f);jet.SetPropertyBlock(flashPaint);
                        }
                    }
                    flashes[side][tier].gameObject.SetActive(age<.067f);
                    slides[side][tier].localPosition=Vector3.back*(.13f*Mathf.Max(0,1-age/.18f));
                }
            }
        }
    }
}
