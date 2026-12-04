using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal static class NereidaBridgePiers
    {
        // Four piles in the two water channels of each bridge. Their feet and
        // motion clearance for the floating fragments use the same positions.
        internal const float FootClearance = 1.94f;

        private const float AxisOffset = 26.6f, InnerBay = 32.2f, OuterBay = 52.4f;

        public static Vector4 WaterLayout(NereidaMap map)
            => new Vector4(AxisOffset,InnerBay,OuterBay,1)*(float)map.Scale;

        public static Vector2[] Positions(NereidaMap map)
        {
            var points = new Vector2[16];
            int i = 0;
            for (int q=0; q<4; q++)
                foreach (float x in new[] {-AxisOffset,AxisOffset})
                    foreach (float z in new[] {InnerBay,OuterBay})
                    {
                        var p = map.Point(q,x,z);
                        points[i++] = new Vector2((float)p.X,(float)p.Z);
                    }
            return points;
        }

        public static void Build(Transform parent, NereidaMap map, Vector2[] centers, Material material,
            List<UnityEngine.Object> owned)
        {
            float height = (float)(map.MiddleHeight-map.DeckThickness+map.WaterDepth);
            var tiers = new[] { MeshFor(height,12,0), MeshFor(height,8,1), MeshFor(height,6,2) };
            owned.AddRange(tiers);
            for (int i=0; i<centers.Length; i++)
            {
                var obj = new GameObject("Bridge water pier/"+(i/4)+"/"+(i%4));
                obj.transform.SetParent(parent,false);
                obj.transform.localPosition = new Vector3(centers[i].x,(float)-map.WaterDepth,centers[i].y);
                obj.transform.localRotation = Quaternion.Euler(0,-90*(i/4)+180*(i%2),0);
                obj.transform.localScale = new Vector3((float)map.Scale,1,(float)map.Scale);
                obj.AddComponent<MeshFilter>().sharedMesh = tiers[0];
                var renderer = obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                var lod = obj.AddComponent<ModelDetailLod>();
                lod.Configure(new Renderer[]{renderer},new[]{tiers[0]},new[]{tiers[1]},new[]{tiers[2]},tiers[0].bounds);
                obj.AddComponent<ModelDetailCameraBinding>().Bind(lod);
            }
        }

        // Cast bearing head, shaft and frozen foot in one draw. The upper and
        // lower ends are hidden inside the deck and below the water plane.
        private static Mesh MeshFor(float h,int sides,int tier)
        {
            var vertices = new List<Vector3>();
            var finish = new List<Vector4>();
            var indices = new List<int>();
            var rings = new List<(float y,float radius,float ice,float irregular)>();
            rings.Add((-.55f,.94f,.16f,0));
            if (tier<2) rings.Add((.12f,1.15f,.81f,.17f));
            rings.Add((.44f,1.09f,1,.29f));
            if (tier==0) rings.Add((.69f,.90f,.86f,.42f));
            rings.Add((.99f,.71f,.24f,.62f));
            rings.Add((1.36f,.69f,0,.43f));
            if (tier<2) rings.Add((h-1.42f,.69f,0,0));
            rings.Add((h-.69f,1.04f,0,0));
            if (tier==0) rings.Add((h-.54f,1.12f,0,0));
            rings.Add((h+.015f,1.12f,0,0));

            Vector3 Point(int row,int side)
            {
                var ring=rings[row];
                float a=side*2*Mathf.PI/sides;
                float c=Mathf.Cos(a), s=Mathf.Sin(a);
                float ledge=.5f*Mathf.Sin(3*a+.6f)+.28f*Mathf.Sin(5*a-.8f)+.22f*c;
                float r=ring.radius*(1+.11f*ring.irregular*ledge);
                float x=Mathf.Sign(c)*Mathf.Pow(Mathf.Abs(c),.66f);
                float z=Mathf.Sign(s)*Mathf.Pow(Mathf.Abs(s),.66f);
                return new Vector3(x*r,ring.y+ring.irregular*ledge,z*r*1.36f);
            }
            for (int row=0;row<rings.Count-1;row++)
                for (int side=0;side<sides;side++)
                {
                    int start=vertices.Count;
                    void Corner(int r,int j)
                    {
                        var p=Point(r,j%sides);
                        vertices.Add(p);
                        finish.Add(new Vector4((float)j/sides,p.y,rings[r].ice,h));
                    }
                    Corner(row,side); Corner(row+1,side); Corner(row+1,side+1); Corner(row,side+1);
                    indices.AddRange(new[]{start,start+1,start+2,start,start+2,start+3});
                }
            var mesh=new Mesh{name="Nereida bridge pier LOD "+tier};
            mesh.SetVertices(vertices); mesh.SetUVs(0,finish); mesh.SetTriangles(indices,0); mesh.RecalculateNormals();
            FinalProceduralMesh.IndexOwned(mesh);
            return mesh;
        }
    }
}
