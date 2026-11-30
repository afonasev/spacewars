using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    // Ground projection in the locked firing plane. Distances along X span the strip.
    internal sealed class LeviathanFireControl : MonoBehaviour
    {
        readonly List<Vector3> vertices = new List<Vector3>(256);
        readonly List<Vector2> uv = new List<Vector2>(256);
        readonly List<Color> colors = new List<Color>(256);
        readonly List<int> triangles = new List<int>(384);
        Mesh mesh;
        Material material;
        MeshRenderer display;
        LeviathanSweep aim;
        PlayableProfile profile;
        long lastTick = -1, lockTick;

        internal void Initialize()
        {
            mesh = new Mesh { name = "Leviathan targeting optics" };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(Resources.Load<Shader>("GaussEnergy"));
            display = gameObject.AddComponent<MeshRenderer>();
            display.sharedMaterial = material;
            display.shadowCastingMode = ShadowCastingMode.Off;
            display.receiveShadows = false;
            display.enabled = false;
        }

        internal void Draw(LeviathanSweep? sweep, long tick, PlayableProfile balance)
        {
            if (!sweep.HasValue) { display.enabled = false; lastTick = -1; return; }
            if (lastTick < 0 || tick < lastTick) lockTick = tick;
            if (tick == lastTick) return;
            lastTick = tick;
            profile = balance;
            aim = sweep.Value;
            vertices.Clear(); uv.Clear(); colors.Clear(); triangles.Clear();
            float half = (float)profile.LeviathanWidth * .5f;
            float charge = Mathf.Clamp01((tick-lockTick)/(float)(30*profile.LeviathanPreparation));
            float pulse = .5f+.5f*Mathf.Sin((tick-lockTick)*.32f);
            var amber = new Color(1,.33f,.055f,.65f+.26f*charge);
            var hot = new Color(1,.86f,.42f,.78f+.22f*pulse);
            // Paired range gates, broken baseline and four open impact sights.
            for (int side=-1; side<=1; side+=2)
            {
                float end = side*(half+.32f+.28f*(1-charge));
                for (int edge=-1; edge<=1; edge+=2)
                {
                    float z=edge*.32f;
                    Stroke(end-side*.26f,z,end,z,.10f,amber);
                    Stroke(end,z,end,z-edge*.19f,.10f,amber);
                }
                float cursor = side*half*(1-2*(float)aim.Phase/3);
                Stroke(cursor-side*.26f,.26f,cursor,.06f,.125f,hot);
                Stroke(cursor,-.06f,cursor-side*.26f,-.26f,.125f,hot);
            }
            for (int i=0;i<4;i++)
            {
                float x=Mathf.Lerp(-half,half,i/3f);
                float r=.18f;
                Stroke(x-r,0,x,r,.08f,hot); Stroke(x,r,x+r,0,.08f,hot);
                Stroke(x+r,0,x,-r,.08f,hot); Stroke(x,-r,x-r,0,.08f,hot);
                if(i==3)break;
                float spacing=2*half/3;
                for(int dash=0;dash<3;dash++)
                {
                    float begin=x+spacing*(.2f+dash*.24f);
                    Stroke(begin,0,begin+spacing*.125f,0,.075f,amber);
                }
            }
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0); mesh.RecalculateBounds(); display.enabled=true;
        }

        void Stroke(float x,float z,float endX,float endZ,float width,Color tint)
        {
            var normal=new Vector2(z-endZ,endX-x).normalized*width*.5f;
            int n=vertices.Count;
            Corner(x+normal.x,z+normal.y,0,0,tint); Corner(x-normal.x,z-normal.y,0,1,tint);
            Corner(endX+normal.x,endZ+normal.y,1,0,tint); Corner(endX-normal.x,endZ-normal.y,1,1,tint);
            triangles.Add(n); triangles.Add(n+1); triangles.Add(n+2);
            triangles.Add(n+2); triangles.Add(n+1); triangles.Add(n+3);
        }

        void Corner(float x,float z,float u,float v,Color tint)
        {
            var p=aim.Offset(aim.Center,z,x);
            float height=(float)(profile.AuthoredMap?.SupportAt(p)?.HeightAt(p)??0);
            vertices.Add(transform.InverseTransformPoint(new Vector3((float)p.X,height+.066f,(float)p.Z)));
            uv.Add(new Vector2(u,v)); colors.Add(tint);
        }

        void OnDestroy() { if(Application.isPlaying){Destroy(mesh);Destroy(material);}else{DestroyImmediate(mesh);DestroyImmediate(material);} }
    }
}
