using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    // One static water-detail batch per shelf. A fragment and its wake share a
    // phase and local metre coordinates, including after prepared-scene restore.
    internal sealed class NereidaDriftIce
    {
        private readonly NereidaMap map;
        private readonly System.Random random;
        private readonly Vector2[] pierCenters;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector4> surface = new List<Vector4>();
        private readonly List<Vector2> sizeAndTone = new List<Vector2>();
        private readonly List<int> ripples = new List<int>(), shards = new List<int>();
        private readonly List<(Vector2 center, float radius)> placed = new List<(Vector2,float)>();

        internal NereidaDriftIce(NereidaMap map, MapSupport shelf, Vector2[] pierCenters)
        {
            this.map = map;
            this.pierCenters = pierCenters;
            random = new System.Random((int)(shelf.Bounds.MinX*173 + shelf.Bounds.MinZ*307)+1721);
        }

        private float Range(float low, float high) => Mathf.Lerp(low,high,(float)random.NextDouble());

        internal void Scatter(Vector2 notch, Vector2 along, Vector2 inland, float halfWidth, bool nearBridge)
        {
            if (!nearBridge && random.NextDouble() < .32) return;
            int count = nearBridge ? random.Next(3,7) : random.Next(1,5);
            for (int i=0; i<count; ++i)
            {
                float radius = i==0 ? Range(.40f,.77f) : Range(.15f,.46f);
                var center = notch + along*(Range(-1,1)*Mathf.Min(halfWidth,2.7f))
                    - inland*Range(radius+.35f,nearBridge ? 3.8f : 3.3f);
                // The circumscribed disc includes the shader's lateral excursion.
                float clearance = radius+.14f;
                var point = new NavPoint(center.x,center.y);
                bool clear = true;
                foreach (var support in map.VisibleSupports)
                    if (!support.IsBridge && support.Bounds.Footprint.DistanceSquared(point) <= clearance*clearance)
                    { clear = false; break; }
                if (!clear) continue;
                float pierClearance = NereidaBridgePiers.FootClearance*(float)map.Scale+clearance;
                foreach (var pier in pierCenters)
                    if ((center-pier).sqrMagnitude < pierClearance*pierClearance)
                    { clear = false; break; }
                if (!clear) continue;
                foreach (var other in placed)
                    if (Vector2.Distance(center,other.center) < clearance+other.radius)
                    { clear = false; break; }
                if (!clear) continue;
                placed.Add((center,clearance));
                Fragment(center,along,radius);
            }
        }

        private void Fragment(Vector2 center, Vector2 coastAxis, float radius)
        {
            float angle = Mathf.Atan2(coastAxis.y,coastAxis.x)+Range(-1.32f,1.32f);
            var axis = new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
            var cross = new Vector2(-axis.y,axis.x);
            float phase = Range(0,6.28f), aspect = Range(.32f,.78f), tone = Range(0,1);
            bool splinter = radius < .42f && tone < .66f;
            if (splinter) aspect *= .63f;
            float freeboard = .055f+radius*Range(.11f,.22f);
            var shape = new[] {
                new Vector2(-.96f,Range(-.21f,.19f)), new Vector2(Range(-.66f,-.21f),-.83f),
                new Vector2(splinter ? -.04f : Range(.25f,.76f),Range(-.75f,-.41f)), new Vector2(.95f,Range(-.09f,.23f)),
                new Vector2(splinter ? -.22f : Range(.08f,.50f),Range(.80f,.99f)), new Vector2(Range(-.74f,-.42f),Range(.40f,.71f))
            };

            int Vertex(Vector2 local,float height,float role)
            {
                var world = center+axis*local.x+cross*local.y;
                int index = vertices.Count;
                vertices.Add(new Vector3(world.x,(float)-map.WaterDepth+height,world.y));
                surface.Add(new Vector4(local.x,local.y,role,phase));
                sizeAndTone.Add(new Vector2(radius,tone));
                return index;
            }
            float reach = .65f+radius*2.7f;
            int patch = Vertex(new Vector2(-reach,-reach),.012f,-1);
            Vertex(new Vector2(reach,-reach),.012f,-1);
            Vertex(new Vector2(reach,reach),.012f,-1);
            Vertex(new Vector2(-reach,reach),.012f,-1);
            ripples.AddRange(new[]{patch,patch+2,patch+1,patch,patch+3,patch+2});

            int lid = Vertex(Vector2.zero,freeboard,1);
            int count = shape.Length;
            for (int j=0; j<count; ++j)
            {
                var p = Vector2.Scale(shape[j],new Vector2(radius,radius*aspect));
                float crest = freeboard*Range(.68f,1.02f);
                Vertex(p*Range(.75f,.89f),crest,1);
                Vertex(p,crest*Range(.24f,.46f),0);
                Vertex(p*.91f,-.055f,0);
            }
            for (int j=0; j<count; ++j)
            {
                int a=lid+1+j*3, b=lid+1+(j+1)%count*3;
                shards.AddRange(new[]{lid,b,a, a+1,a,b, a+1,b,b+1, a+2,a+1,b+1, a+2,b+1,b+2});
            }
        }

        internal Mesh Finish()
        {
            if (placed.Count==0) return null;
            var mesh = new Mesh { name="Nereida floating ice and capillary wakes" };
            mesh.SetVertices(vertices); mesh.SetUVs(0,surface); mesh.SetUVs(1,sizeAndTone);
            // Transparent water glints must be drawn before the opaque-looking ice lids.
            ripples.AddRange(shards);
            mesh.SetTriangles(ripples,0); mesh.RecalculateNormals();
            var bounds=mesh.bounds; bounds.Expand(new Vector3(.3f,.16f,.3f)); mesh.bounds=bounds;
            return mesh;
        }
    }
}
