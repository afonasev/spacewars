using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    // Presentation only. The caller supplies authoritative print progress and release progress.
    public sealed class ExperimentalPrinterPresentation : MonoBehaviour
    {
        const string Assets = "ExperimentalPrinter/";
        const float Deck = .195f, ParkPosition = -1.47f;
        [Serializable] sealed class SectionPath
        {
            public int layers, rows;
            public float[] minimum, size, sweeps;
        }
        sealed class Portal
        {
            public Transform travel, mast, bridge, tool, quill, nozzle;
            public Portal(GameObject model)
            {
                var nodes = model.GetComponentsInChildren<Transform>().Where(t => !t.GetComponent<MeshFilter>()).ToLookup(t => t.name);
                travel = nodes["Travel"].Single(); mast = nodes["Mast"].Single(); bridge = nodes["Bridge"].Single();
                tool = nodes["Tool"].Single(); quill = nodes["Quill"].Single(); nozzle = nodes["Nozzle"].Single();
            }
            public void Move(Vector3 tip)
            {
                // Both telescoping sleeves remain engaged while the quill reaches the low layers.
                float rise = Mathf.Max(tip.y - 1.10f, Mathf.Clamp(tip.y - .68f,-.45f,.86f));
                travel.localPosition = Vector3.forward * tip.z;
                mast.localPosition = Vector3.up * (rise * .5f);
                bridge.localPosition = Vector3.up * rise;
                tool.localPosition = Vector3.right * tip.x;
                quill.localPosition = Vector3.up * 1.35f;
                quill.localScale = new Vector3(1, Mathf.Max(.025f,1.35f + rise - tip.y - .14f),1);
                nozzle.localPosition = Vector3.up * (tip.y - rise);
            }
        }
        readonly List<Material> temporary = new List<Material>();
        readonly List<(Renderer renderer, Material[] original, Material[] print)> skins = new List<(Renderer,Material[],Material[])>();
        bool printing, airUnit;
        Portal[] portals;
        Transform unit;
        Transform[] caps;
        SectionPath path;
        Vector3 size, minimum, rest;
        public ModelDetailLod Detail { get; private set; }

        public static ExperimentalPrinterPresentation Create(Transform parent, Color owner)
        {
            var root = new GameObject("Experimental prototype factory");
            root.transform.SetParent(parent,false);
            var view = root.AddComponent<ExperimentalPrinterPresentation>();
            var levels = new[]{"close","normal","far"}.Select(name =>
                Instantiate(Resources.Load<GameObject>(Assets+name),root.transform,false)).ToArray();
            var roles = new Dictionary<string,Material>();
            foreach (var renderer in levels.SelectMany(l => l.GetComponentsInChildren<MeshRenderer>()))
            {
                var slots=renderer.sharedMaterials;
                for (int i=0;i<slots.Length;i++)
                {
                    string role=slots[i].name;
                    if (role=="deck") role="neutral-metal";
                    if (!roles.TryGetValue(role,out var replacement))
                        roles[role]=replacement=Resources.Load<Material>("StyleA/factory-armored-"+role);
                    if (replacement) slots[i]=replacement;
                    if (role=="team-primary")
                    {
                        var block=new MaterialPropertyBlock();
                        block.SetColor("_BaseColor",owner);
                        renderer.SetPropertyBlock(block,i);
                    }
                }
                renderer.sharedMaterials=slots;
            }
            view.portals = levels.Select(model => new Portal(model)).ToArray();
            view.Detail = root.AddComponent<ModelDetailLod>();
            view.Detail.ConfigureGroups(levels,new Bounds(new Vector3(0,1.55f,.13f),new Vector3(4.14f,3.1f,3.80f)));
            view.Park();
            return view;
        }

        public void Park()
        {
            PositionTool(new Vector3(0,.52f,ParkPosition));
        }

        public void PositionTool(Vector3 tip)
        {
            foreach(var portal in portals) portal.Move(tip);
        }

        // Staged unit has its ordinary game scale and its unrotated factory pose (+Z exit).
        public void LoadUnit(Transform model, PlayableEntityKind kind)
        {
            if (kind!=PlayableEntityKind.Cerberus && kind!=PlayableEntityKind.Leviathan)
                throw new ArgumentOutOfRangeException(nameof(kind));
            ClearUnit();
            unit = model;
            airUnit=kind==PlayableEntityKind.Leviathan;
            model.SetParent(transform,false);
            model.localRotation = Quaternion.identity;
            string key = Assets+kind;
            path = JsonUtility.FromJson<SectionPath>(Resources.Load<TextAsset>(key+"Path").text);
            Vector3 Vec(float[] a) => new Vector3(a[0],a[1],a[2]);
            size = Vector3.Scale(Vec(path.size),model.localScale);
            Vector3 origin = Vector3.Scale(Vec(path.minimum),model.localScale);
            minimum = new Vector3(-size.x*.5f, Deck,-size.z*.5f);
            rest = minimum-origin;
            unit.localPosition = rest;
            var shader = Resources.Load<Shader>(Assets+"Deposition");
            var converted = new Dictionary<Material,Material>();
            foreach (var r in unit.GetComponentsInChildren<Renderer>(true).Where(r => r is MeshRenderer || r is SkinnedMeshRenderer))
            {
                var old = r.sharedMaterials;
                var printable = old.Select(original => {
                    if (converted.TryGetValue(original,out var existing)) return existing;
                    var m = new Material(shader);
                    if (original.HasProperty("_BaseColor")) m.SetColor("_BaseColor",original.GetColor("_BaseColor"));
                    if (original.HasProperty("_BaseMap")) m.SetTexture("_BaseMap",original.GetTexture("_BaseMap"));
                    temporary.Add(m); converted.Add(original,m);
                    return m;
                }).ToArray();
                r.sharedMaterials=printable;
                skins.Add((r,old,printable));
            }
            printing=true;
            var sections = Resources.Load<Texture2D>(key+"Sections");
            caps = new Transform[2];
            for (int i=0;i<caps.Length;i++)
            {
                var cap = GameObject.CreatePrimitive(PrimitiveType.Quad);
                cap.name = "Fresh horizontal section";
                cap.GetComponent<Collider>().enabled=false;
                cap.transform.SetParent(transform,false);
                cap.transform.localRotation = Quaternion.Euler(90,0,0);
                cap.transform.localScale = new Vector3(size.x,size.z,1);
                var m = new Material(shader);
                m.SetFloat("_Cap",-i); m.SetTexture("_Slices",sections);
                cap.GetComponent<Renderer>().sharedMaterial = m;
                temporary.Add(m); caps[i]=cap.transform;
            }
            foreach (var m in temporary) { m.SetVector("_BoxSize",size); m.SetVector("_BoxMin",minimum); }
        }

        public void Print(float progress)
        {
            if (!printing) {
                foreach(var skin in skins) skin.renderer.sharedMaterials=skin.print;
                unit.localPosition=rest;
                unit.localRotation=Quaternion.identity;
                printing=true;
            }
            progress=Mathf.Clamp01(progress);
            unit.gameObject.SetActive(progress>0);
            float step=Mathf.Min(progress*path.layers*path.rows,path.layers*path.rows-.0001f);
            int pass=(int)step, layer=pass/path.rows, row=pass%path.rows;
            bool backward=(layer&1)!=0;
            int band=backward?path.rows-1-row:row;
            int index=2*(layer*path.rows+band);
            float t=step-pass;
            float x=Mathf.Lerp(path.sweeps[index],path.sweeps[index+1],(pass&1)==0?t:1-t);
            float z=(band+(backward?1-t:t))/path.rows;
            float y=Deck+size.y*(layer+1)/path.layers;
            Vector3 tip=new Vector3(minimum.x+x*size.x,y+.02f,minimum.z+z*size.z);
            PositionTool(tip);
            for(int i=0;i<caps.Length;i++)
            {
                caps[i].gameObject.SetActive(progress>0 && progress<1 && layer>=i);
                caps[i].localPosition=new Vector3(0,y-size.y*i/path.layers,0);
            }
            foreach (var m in temporary)
            {
                m.SetMatrix("_ToBed",transform.worldToLocalMatrix);
                m.SetVector("_Print",new Vector4(layer,path.layers,band,path.rows));
                m.SetVector("_Head",new Vector4(x,(pass&1)==0?1:-1,tip.x,tip.z));
            }
        }

        public void Release(float progress,bool stayOverPad=false)
        {
            var airborne=airUnit;
            var p=Mathf.Clamp01(progress);
            if (printing) foreach(var skin in skins) skin.renderer.sharedMaterials=skin.original;
            printing=false;
            foreach(var cap in caps) cap.gameObject.SetActive(false);
            unit.gameObject.SetActive(true);
            // Lift clear first, then move the entire portal aft before the unit moves.
            int last=path.sweeps.Length-2;
            if (((path.layers-1)&1)!=0) last-=2*(path.rows-1);
            float endX=path.sweeps[last+((path.layers*path.rows-1)%2==0?1:0)];
            float endZ=(path.layers&1)==0 ? minimum.z : minimum.z+size.z;
            float lift=Mathf.SmoothStep(0,1,Mathf.Clamp01(p/.16f));
            float park=Mathf.SmoothStep(0,1,Mathf.Clamp01((p-.16f)/.26f));
            Vector3 tip=new Vector3(Mathf.Lerp(minimum.x+size.x*endX,0,park),
                Deck+size.y+.02f+.20f*lift,Mathf.Lerp(endZ,ParkPosition,park));
            tip.y=Mathf.Lerp(tip.y,.52f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.50f,1,p)));
            PositionTool(tip);
            float move=Mathf.Clamp01((p-.43f)/.57f);
            float forward=airborne ? (stayOverPad?0:Mathf.SmoothStep(0,2.6f,Mathf.Clamp01((move-.48f)/.52f))) :
                Mathf.SmoothStep(0,3.4f,move);
            float contact=size.z*.37f;
            float DeckDrop(float distance) => -Deck*Mathf.InverseLerp(1.32f,2.02f,distance);
            float front=DeckDrop(forward+contact), back=DeckDrop(forward-contact);
            if(!airborne) unit.localRotation=Quaternion.Euler(Mathf.Atan2(back-front,2*contact)*Mathf.Rad2Deg,0,0);
            float elevation=airborne ? Mathf.SmoothStep(0,1.75f,Mathf.Clamp01(move/.73f)) :
                (front+back)*.5f;
            unit.localPosition=rest+new Vector3(0,elevation,forward);
        }

        static void Discard(UnityEngine.Object target)
        {
            if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
        }
        void ClearUnit()
        {
            foreach(var skin in skins) if(skin.renderer) skin.renderer.sharedMaterials=skin.original;
            skins.Clear();
            if(caps!=null) foreach(var cap in caps) if(cap) Discard(cap.gameObject);
            foreach(var m in temporary) if(m) Discard(m);
            temporary.Clear();
        }
        public void ClearDisplay()
        {
            ClearUnit();
            unit=null;
            Park();
        }

        public void PaintOwner(Color owner)
        {
            foreach(var renderer in GetComponentsInChildren<Renderer>(true))
            {
                var materials=renderer.sharedMaterials;
                for(int slot=0;slot<materials.Length;slot++)
                {
                    if(!materials[slot]||!materials[slot].name.EndsWith("team-primary"))continue;
                    var block=new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block,slot);
                    block.SetColor("_BaseColor",owner);
                    renderer.SetPropertyBlock(block,slot);
                }
            }
        }

        void OnDestroy() => ClearUnit();
    }
}
