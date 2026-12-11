using System;
using System.IO;
using System.Linq;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Spacewars.Editor
{
    // Review stage: production assets and ordinary base slot layout in release-profile metres.
    public static class ExperimentalPrinterReview
    {
        const int Fps=24, Width=1280, Height=720;
        static readonly string Output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../.local/experimental-print"));
        static readonly Color Team=new Color(.085f,.48f,.64f);
        public static void Capture()
        {
            Directory.CreateDirectory(Output);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var baseline=PlayableProfile.Create(JsonUtility.FromJson<PlayableProfileData>(Resources.Load<TextAsset>("PlayableProfile").text));
            var lab=NativeBalanceStore.ForApplication(baseline,Path.Combine(Output,"lab.json"));
            lab.ResetRelease();
            var profile=lab.Active;
            var stage=new GameObject("Factory review");
            var world=new PlayableWorld(stage.transform,profile,staged:true);
            var camera=new GameObject("Base camera").AddComponent<Camera>();
            camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.20f,.23f,.25f);
            camera.orthographic=true;
            camera.nearClipPlane=.1f;
            camera.farClipPlane=90;
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.70f,.75f,.80f);
            var key=new GameObject("Daylight").AddComponent<Light>();
            key.type=LightType.Directional; key.intensity=2.2f; key.color=new Color(1,.94f,.84f);
            key.transform.rotation=Quaternion.Euler(49,135,0);
            key.shadows=LightShadows.Soft; key.shadowStrength=.6f;
            RenderSettings.sun=key;
            var soil=GameObject.CreatePrimitive(PrimitiveType.Plane);
            soil.transform.position=Vector3.down*.075f;
            soil.transform.localScale=Vector3.one*6;
            var floor=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            floor.SetTexture("_BaseMap",Resources.Load<Texture2D>("MossHighlandArt/DrySoil"));
            floor.SetTextureScale("_BaseMap",Vector2.one*16);
            floor.color=new Color(.65f,.68f,.63f);floor.SetFloat("_Smoothness",.09f);
            soil.GetComponent<Renderer>().sharedMaterial=floor;
            var site=new TerritorySite(1,PlayableBuildingKind.Headquarters,default,profile,Math.PI*.5);
            Vector3 Slot(int index) => new Vector3((float)site.Slots[index].Position.X,0,(float)site.Slots[index].Position.Z);
            var output=new System.Text.StringBuilder();
            output.AppendLine("Release profile "+lab.ActiveIdentity);
            var apronMaterial = new Material(Resources.Load<Shader>("ConstructionApron"));
            apronMaterial.SetTexture("_ConcreteTex",Resources.Load<Texture2D>("Environment/NaturalFrontier/Concrete"));
            var art=EnvironmentArtProfile.Load();
            void Foundation(Vector3 position,Vector2 size,PlayableBuildingKind kind)
            {
                var pad=new GameObject("Base apron");pad.transform.SetParent(stage.transform,false);
                pad.transform.position=position+Vector3.down*(art.apronHeight+.008f);
                pad.AddComponent<MeshFilter>().sharedMesh=ConstructionApronMesh.Build(size*.5f+Vector2.one*art.apronMargin,art,kind:kind);
                pad.AddComponent<MeshRenderer>().sharedMaterial=apronMaterial;
            }
            void Building(int id,PlayableBuildingKind kind,Vector3 position,bool upgraded=false)
            {
                var actor=world.Building(id,kind.ToString(),true,upgraded);
                actor.Root.position=position;
                actor.Hull.localRotation=Quaternion.Euler(0,12,0);
                actor.Health.parent.gameObject.SetActive(false);
                actor.Selection.SetActive(false);
                PlayableWorld.PaintOwner(actor,Team);
                var b=BoundsOf(actor.Hull);
                Foundation(position,new Vector2(b.size.x,b.size.z),kind);
                output.AppendLine(kind+" model "+b.size.ToString("F3")+" at "+position.ToString("F2"));
            }
            Building(1,PlayableBuildingKind.Headquarters,Vector3.zero);
            Building(2,PlayableBuildingKind.Factory,Slot(1));
            Building(3,PlayableBuildingKind.Hangar,Slot(site.Slots.Count-1));
            Building(4,PlayableBuildingKind.ScientificCenter,Slot(2),true);
            if(site.Slots.Count>4) Building(5,PlayableBuildingKind.Refinery,Slot(3));
            var printer=ExperimentalPrinterPresentation.Create(stage.transform,Team);
            printer.transform.position=Slot(0);
            Foundation(Slot(0),new Vector2(4.14f,3.79f),PlayableBuildingKind.Factory);
            for(int tier=0;tier<3;tier++){
                printer.Detail.SetDetail(tier);
                var meshes=printer.GetComponentsInChildren<MeshFilter>();
                output.AppendLine($"Factory LOD {tier} meshes {meshes.Length} triangles {meshes.Sum(m=>m.sharedMesh.triangles.Length/3)} local dimensions {BoundsOf(printer.transform).size:F3}");
            }
            printer.Detail.SetDetail(0);
            var target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){antiAliasing=2};
            var pixels=new Texture2D(Width,Height,TextureFormat.RGB24,false);
            camera.targetTexture=target;
            void View(Vector3 focus, Vector3 offset,float zoom)
            {
                camera.orthographicSize=zoom;camera.transform.position=focus+offset;camera.transform.LookAt(focus);
            }
            void Shot(string file,bool png)
            {
                camera.Render();var previous=RenderTexture.active;RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,Width,Height),0,0);pixels.Apply();RenderTexture.active=previous;
                File.WriteAllBytes(Path.Combine(Output,file),png?pixels.EncodeToPNG():pixels.EncodeToJPG(90));
            }
            bool movie=Environment.GetEnvironmentVariable("SPACEWARS_PRINT_FILM")=="1";
            try {
                for(int i=0;i<2;i++){
                    var kind=i==0?PlayableEntityKind.Cerberus:PlayableEntityKind.Leviathan;
                    var actor=world.Tank(11+i,true,kind);
                    actor.Health.parent.gameObject.SetActive(false);
                    PlayableWorld.PaintOwner(actor,Team);
                    var hull=actor.Hull;
                    var stationary = new PlayableEntitySnapshot(11+i,PlayableOwner.Player,kind,default,1,false,0,0,0);
                    var close=BoundsOf(hull);
                    if(close.size.x>3.5f||close.size.z>2.65f) throw new InvalidOperationException(kind+" exceeds the print bed: "+close);
                    output.AppendLine(kind+" actual unit "+close.size.ToString("F3"));
                    printer.LoadUnit(hull,kind);
                    string prefix=kind.ToString();
                    string frames=Path.Combine(Output,prefix);
                    if(movie)Directory.CreateDirectory(frames);
                    const int count=Fps*19;
                    for(int f=0;f<count;f++){
                        bool sample=f==0||f==Fps*7||f==Fps*12||f==Fps*16||f==count-1;
                        if(!movie&&!sample)continue;
                        float t=(float)f/Fps;
                        if(t<=13.5f) printer.Print(Mathf.InverseLerp(.4f,13.5f,t));
                        else printer.Release(Mathf.InverseLerp(13.5f,18.55f,t));
                        if(actor.Cerberus && t>=13.5f) actor.Cerberus.Display(stationary,0,Team);
                        float release=Mathf.InverseLerp(15.7f,18.5f,t);
                        Vector3 focus=printer.transform.position+new Vector3(0,.60f+.46f*release*i,.15f+1.00f*release);
                        View(focus,new Vector3(-3.1f,5.15f,7.8f),2.02f+.46f*release);
                        if(movie) Shot(prefix+"/"+f.ToString("D4")+".jpg",false);
                        if(sample) Shot(prefix+"-"+f+".png",true);
                        if(i==1 && f==Fps*12){
                            View(new Vector3(0,.37f,.55f),new Vector3(-2,9.0f,12.4f),(float)profile.SlotRingRadius*.84f+1.85f);
                            Shot("base.png",true);
                            for(int tier=0;tier<3;tier++){
                                printer.Detail.SetDetail(tier);
                                View(printer.transform.position+Vector3.up*.63f,new Vector3(-3,4.6f,7.2f),1.9f);
                                Shot("lod-"+tier+".png",true);
                            }
                            printer.Detail.SetDetail(0);
                        }
                    }
                    hull.gameObject.SetActive(false);
                }
                // Scale witness only, standing height 2 m above the printing bed.
                var gauge=GameObject.CreatePrimitive(PrimitiveType.Cube);
                gauge.transform.SetParent(printer.transform,false);
                gauge.transform.localScale=new Vector3(1.48f,2f,1.15f);
                gauge.transform.localPosition=new Vector3(0,1.195f,0);
                printer.PositionTool(new Vector3(0,2.23f,0));
                var closeTier=printer.transform.GetChild(0);
                var nozzle=closeTier.GetComponentsInChildren<Transform>().Single(n=>n.name=="Nozzle");
                var top=gauge.GetComponent<Renderer>().bounds.max.y;
                float clearance=nozzle.position.y-top;
                if(Mathf.Abs(clearance-.035f)>.002f) throw new InvalidOperationException("Tall gauge clearance "+clearance);
                printer.PositionTool(new Vector3(0,2.23f,-1.47f));
                if(nozzle.position.z>=gauge.GetComponent<Renderer>().bounds.min.z)
                    throw new InvalidOperationException("Gantry parking bay overlaps gauge");
                output.AppendLine("Height witness: 2 m above bed, nozzle clearance "+clearance.ToString("F3")+" m; portal parked behind witness.");
                Object.DestroyImmediate(gauge);
                File.WriteAllText(Path.Combine(Output,"measurements.txt"),output.ToString());
            } finally {
                camera.targetTexture=null;RenderTexture.active=null;target.Release();
                Object.DestroyImmediate(pixels);Object.DestroyImmediate(target);
                Object.DestroyImmediate(stage);
                Object.DestroyImmediate(floor);Object.DestroyImmediate(apronMaterial);
            }
        }
        static Bounds BoundsOf(Transform root)
        {
            var renderers=root.GetComponentsInChildren<Renderer>().Where(r=>r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToArray();
            if(renderers.Length==0) throw new InvalidOperationException("Empty model "+root.name);
            var b=renderers[0].bounds;
            foreach(var r in renderers.Skip(1))b.Encapsulate(r.bounds);
            return b;
        }
    }
}
