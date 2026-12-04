using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    // Geometry and fissure coordinates share the same break points. All three
    // rings stay inside the authored ice footprint, including at the waterline.
    internal static class NereidaShelfMesh
    {
        private struct Rim
        {
            public Vector3 top, lip, basePoint;
            public bool split;
        }

        public static Mesh Build(NereidaMap map, MapSupport shelf, float bottom, NereidaDriftIce driftIce)
        {
            var polygon = shelf.Bounds.Footprint;
            var outline = polygon.Vertices;
            var cap = new List<NavPoint>();
            var rim = new List<Rim>();
            var vertices = new List<Vector3>();
            var finish = new List<Vector4>();
            var indices = new List<int>();
            var random = new System.Random((int)(shelf.Bounds.MinX * 813 + shelf.Bounds.MinZ * 527));
            float top = (float)shelf.Height;
            float Range(float low, float high) => Mathf.Lerp(low, high, (float)random.NextDouble());
            Vector3 At(Vector2 p, float y) => new Vector3(p.x, y, p.y);
            Vector2 Point(int i) => new Vector2((float)outline[i].X, (float)outline[i].Z);
            NavPoint Nav(Vector2 p) => new NavPoint(p.x, p.y);
            void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector4 ua = default, Vector4 ub = default, Vector4 uc = default)
            {
                if (a == b || b == c || c == a) return;
                int start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c);
                finish.Add(ua); finish.Add(ub); finish.Add(uc);
                indices.Add(start); indices.Add(start+1); indices.Add(start+2);
            }
            void Plain(Vector2 p, bool breakEdge = false)
            {
                cap.Add(Nav(p));
                rim.Add(new Rim { top = At(p,top), lip = At(p,breakEdge ? top : top-.85f), basePoint = At(p,bottom) });
            }
            bool WaterOutside(Vector2 p)
            {
                var point = Nav(p);
                foreach (var s in map.VisibleSupports)
                    if (s != shelf && (!s.IsBridge || s.Height == shelf.Height) && s.Contains(point)) return false;
                return true;
            }

            for (int i=0; i<outline.Count; ++i)
            {
                var a = Point(i);
                var b = Point((i+1)%outline.Count);
                var along = (b-a).normalized;
                var inland = new Vector2(-along.y,along.x);
                float length = Vector2.Distance(a,b);
                Plain(a);
                bool nearBridge = false;
                foreach (var s in map.VisibleSupports)
                    if (s.IsBridge && s.Bounds.Footprint.DistanceSquared(Nav((a+b)*.5f)) < 14*14) nearBridge = true;
                int count = Mathf.Max(1, Mathf.FloorToInt(length/(nearBridge ? 6.5f : 10f)));
                float spacing = length/count;
                for (int j=0; j<count; ++j)
                {
                    var center = a+along*((j+Range(.40f,.60f))*spacing);
                    // Stay clear of adjacent corners and thin peninsulas. Pockets
                    // on opposite sides cannot intersect, even on a concave arm.
                    float clearance = float.MaxValue;
                    for (int k=0; k<outline.Count; ++k)
                    {
                        if (k==i) continue;
                        var u = Point(k);
                        var edge = Point((k+1)%outline.Count)-u;
                        var nearest = u+edge*Mathf.Clamp01(Vector2.Dot(center-u,edge)/edge.sqrMagnitude);
                        clearance = Mathf.Min(clearance,Vector2.Distance(center,nearest));
                    }
                    float radius = clearance*.46f;
                    float halfWidth = Mathf.Min(spacing*Range(.23f,.38f),radius*.92f);
                    float depth = Mathf.Min(Range(3.2f,6.8f),radius*.91f);
                    var left = center-along*halfWidth;
                    var right = center+along*halfWidth;
                    if (depth < 1.15f || !WaterOutside(left-inland*.15f) ||
                        !WaterOutside(center-inland*.15f) || !WaterOutside(right-inland*.15f)) continue;

                    var toe = center+along*(Range(-.32f,.32f)*halfWidth);
                    var root = toe+inland*Mathf.Min(1.6f,depth*Range(.25f,.40f));
                    var tip = center+inland*depth+along*(Range(-.35f,.35f)*halfWidth);
                    var leftBend = Vector2.Lerp(left,tip,.48f);
                    var rightBend = Vector2.Lerp(right,tip,.48f);
                    var bend = Vector2.Lerp(leftBend,rightBend,Range(.30f,.70f));
                    float width = Range(.12f,.25f);
                    driftIce.Scatter(toe,along,inland,halfWidth,nearBridge);
                    Plain(left,true);
                    cap.Add(Nav(tip));
                    rim.Add(new Rim { top = At(root,top), lip = At(Vector2.Lerp(toe,root,.15f),top-Range(.5f,1.3f)),
                        basePoint = At(Vector2.Lerp(toe,root,Range(.32f,.78f)),bottom), split = true });
                    Plain(right,true);

                    // Fill the cap up to the broken lip with two tapered strips.
                    // x = transverse metres, y = aperture, z = finish, w = progress.
                    float forkSide = Vector2.Dot(toe-center,along) > 0 ? 1 : -1;
                    Vector4 Mark(float cross, float opening, float t) => new Vector4(cross,opening,2,t*forkSide);
                    var start = At(root,top); var turn = At(bend,top); var end = At(tip,top);
                    var s0 = Mark(0,width,0); var s1 = Mark(0,width*.62f,.48f); var s2 = Mark(0,0,1);
                    void Strip(Vector2 foot, Vector2 elbow, int sign)
                    {
                        var f = At(foot,top); var e = At(elbow,top);
                        var u = Mark(sign*Vector2.Distance(foot,root),width,0);
                        var v = Mark(sign*Vector2.Distance(elbow,bend),width*.62f,.48f);
                        if (sign<0) {
                            Triangle(f,e,start,u,v,s0); Triangle(start,e,turn,s0,v,s1); Triangle(e,end,turn,v,s2,s1);
                        } else {
                            Triangle(start,e,f,s0,v,u); Triangle(start,turn,e,s0,s1,v); Triangle(turn,end,e,s1,s2,v);
                        }
                    }
                    Strip(left,leftBend,-1); Strip(right,rightBend,1);
                }
            }

            if (cap.Count==outline.Count) return TerrainMesh.Prism(shelf.Bounds,bottom,top);
            void Cap(NavPolygon shape, float y, bool up)
            {
                var ids=shape.Triangles;
                Vector3 Vertex(int index) { var p=shape.Vertices[index]; return new Vector3((float)p.X,y,(float)p.Z); }
                for (int i=0; i<ids.Count; i+=3)
                    Triangle(Vertex(ids[i]),Vertex(ids[i+(up ? 2 : 1)]),Vertex(ids[i+(up ? 1 : 2)]));
            }
            Cap(new NavPolygon(cap),top,true);
            Cap(polygon,bottom,false);
            for (int i=0; i<rim.Count; ++i)
            {
                var a = rim[i]; var b = rim[(i+1)%rim.Count];
                if (a.split || b.split)
                {
                    Vector4 Face(Rim point, float level) => new Vector4(point.split ? 1 : 0,0,1,level);
                    var at = Face(a,1); var bt = Face(b,1);
                    var al = Face(a,0); var bl = Face(b,0);
                    var ab = Face(a,-2); var bb = Face(b,-2);
                    Triangle(a.lip,a.top,b.top,al,at,bt); Triangle(a.lip,b.top,b.lip,al,bt,bl);
                    Triangle(a.basePoint,a.lip,b.lip,ab,al,bl); Triangle(a.basePoint,b.lip,b.basePoint,ab,bl,bb);
                }
                else
                {
                    Triangle(a.lip,a.top,b.top); Triangle(a.lip,b.top,b.lip);
                    Triangle(a.basePoint,a.lip,b.lip); Triangle(a.basePoint,b.lip,b.basePoint);
                }
            }
            var mesh = new Mesh { name = "Fractured ice shelf" };
            mesh.SetVertices(vertices); mesh.SetUVs(0,finish); mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
