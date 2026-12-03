using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        // Chronological pages bound mesh updates to changed portions of a match.
        // Explicit triangle order preserves the layering of coincident impacts.
        const int MarksPerPage = 64;
        sealed class MarkPage
        {
            internal Mesh Mesh;
            internal GameObject Node;
            internal readonly List<Vector3> Vertices = new List<Vector3>();
            internal readonly List<Vector4> UV = new List<Vector4>();
            internal readonly List<int> Triangles = new List<int>();
            internal readonly int[] Start = new int[MarksPerPage], Count = new int[MarksPerPage];
            internal readonly BattleMark?[] Stored = new BattleMark?[MarksPerPage];
            internal readonly List<BattleMark> Drawn = new List<BattleMark>();
            internal readonly List<BattleMark> Next = new List<BattleMark>();
        }
        readonly SortedDictionary<int, MarkPage> markPages = new SortedDictionary<int, MarkPage>();
        readonly List<int> markTriangles = new List<int>();
        Material markMaterial;
        BattleMarkView lastMarkView;
        int previousMarkMode = -1;

        void RenderBattleMarks(PlayableSnapshot view)
        {
            int mode = NativeGraphicsSettings.BattleMarksMode;
            if (markMaterial) markMaterial.SetFloat("_MatchTime", view.Tick / 30f);
            var history = view.BattleMarks;
            if (ReferenceEquals(history, lastMarkView) && previousMarkMode == mode) return;
            lastMarkView = history; previousMarkMode = mode;
            foreach (var page in markPages.Values) page.Next.Clear();
            if (mode != 0)
                for (int i = 0; i < history.Count; ++i)
                {
                    if (!history.Included(i, mode)) continue;
                    var mark = history[i];
                    int key = mark.Seed / MarksPerPage;
                    if (!markPages.TryGetValue(key, out var page))
                        markPages.Add(key, page = new MarkPage());
                    page.Next.Add(mark);
                }

            foreach (var entry in markPages)
            {
                var page = entry.Value;
                if (page.Next.Count == 0)
                {
                    if (page.Node && page.Node.activeSelf) page.Node.SetActive(false);
                    continue;
                }
                if (!page.Node)
                {
                    if (!markMaterial)
                    {
                        markMaterial = new Material(Resources.Load<Shader>("BattleMarks"));
                        markMaterial.SetTexture("_MarkAtlas", Resources.Load<Texture2D>("BattleMarkAtlas"));
                        markMaterial.SetTexture("_FogMask", Fog.Texture);
                        markMaterial.SetFloat("_Extent", (float)profile.ArenaHalfExtent);
                        markMaterial.SetFloat("_MatchTime", view.Tick / 30f);
                    }
                    page.Node = new GameObject("Battle marks");
                    page.Node.transform.SetParent(root, false);
                    Layer(page.Node);
                    page.Mesh = new Mesh { name = "Battle marks" };
                    page.Mesh.MarkDynamic();
                    page.Node.AddComponent<MeshFilter>().sharedMesh = page.Mesh;
                    var renderer = page.Node.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = markMaterial;
                    renderer.sortingOrder = entry.Key;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                if (!page.Node.activeSelf) page.Node.SetActive(true);
                if (SameMarks(page)) continue;
                // Geometry is immutable. Fog, a settings change and a new impact in this
                // page normally change only the index buffer or append new vertices.
                bool topologyChanged = false;
                foreach (var mark in page.Next)
                {
                    int slot = mark.Seed % MarksPerPage;
                    if (page.Stored[slot] is BattleMark previous && !SameMark(previous,mark))
                    {
                        page.Vertices.Clear(); page.UV.Clear(); page.Triangles.Clear();
                        Array.Clear(page.Stored,0,MarksPerPage); topologyChanged = true; break;
                    }
                }
                markTriangles.Clear();
                foreach (var mark in page.Next)
                {
                    int slot = mark.Seed % MarksPerPage;
                    if (!page.Stored[slot].HasValue)
                    {
                        page.Start[slot] = page.Triangles.Count;
                        AddMarkGeometry(page,mark);
                        page.Count[slot] = page.Triangles.Count-page.Start[slot];
                        page.Stored[slot] = mark; topologyChanged = true;
                    }
                    int end = page.Start[slot]+page.Count[slot];
                    for (int j=page.Start[slot]; j<end; ++j) markTriangles.Add(page.Triangles[j]);
                }
                if (topologyChanged)
                {
                    page.Mesh.Clear();
                    page.Mesh.SetVertices(page.Vertices); page.Mesh.SetUVs(0,page.UV);
                }
                page.Mesh.SetTriangles(markTriangles,0);
                page.Drawn.Clear(); page.Drawn.AddRange(page.Next);
            }
        }

        static bool SameMarks(MarkPage page)
        {
            if (page.Drawn.Count != page.Next.Count) return false;
            for (int i = 0; i < page.Drawn.Count; ++i)
                if (!SameMark(page.Drawn[i], page.Next[i])) return false;
            return true;
        }

        static bool SameMark(BattleMark a,BattleMark b) =>
            a.Seed == b.Seed && a.Tick == b.Tick && a.X == b.X && a.Z == b.Z &&
            a.Height == b.Height && a.Kind == b.Kind && a.Size == b.Size && a.Heading == b.Heading;

        MapSupport MarkSupport(BattleMark mark)
        {
            var map = profile.AuthoredMap;
            if (map == null) return null;
            var top = map.SupportAt(mark.Point);
            if (top == null || top.HeightAt(mark.Point) <= mark.Height + .15) return top;
            MapSupport below = null;
            foreach (var candidate in map.Supports)
                if (candidate.Contains(mark.Point) && candidate.HeightAt(mark.Point) <= mark.Height + .15 &&
                    (below == null || candidate.HeightAt(mark.Point) > below.HeightAt(mark.Point))) below = candidate;
            return below;
        }

        void AddMarkGeometry(MarkPage page,BattleMark mark)
        {
            var map = profile.AuthoredMap;
            var support = MarkSupport(mark);
            if (map != null && support == null) return;
            bool hard = support?.IsBridge == true || TrailSurface(mark.Point) == GroundTrailSurfaceKind.Hard;
            float halfWidth = mark.Size;
            switch (mark.Kind)
            {
                case BattleMarkKind.Helicopter: halfWidth *= .29f; break;
                case BattleMarkKind.Flame: halfWidth *= .39f; break;
                case BattleMarkKind.Kinetic: halfWidth *= .52f; break;
                case BattleMarkKind.Drone: case BattleMarkKind.Vehicle: halfWidth *= .66f; break;
                case BattleMarkKind.Building: halfWidth *= .83f; break;
            }
            float dx = Mathf.Cos(mark.Heading), dz = Mathf.Sin(mark.Heading);
            int steps = Mathf.Clamp(Mathf.CeilToInt(mark.Size*2), 2, 8);
            if (map == null)
                steps = 1;
            else if (map is IBoundedSupportTerrain && map.Supports.Count == 1 &&
                support.Bounds.Polygon == null && support.Gradient.Equals(default(NavPoint)))
            {
                // A mark entirely within one flat rectangle needs no height sampling
                // between its corners. Keep the grid when the footprint reaches a seam.
                double extentX = Math.Abs(dx) * mark.Size + Math.Abs(dz) * halfWidth;
                double extentZ = Math.Abs(dz) * mark.Size + Math.Abs(dx) * halfWidth;
                var bounds = support.Bounds;
                if (mark.X - extentX >= bounds.MinX && mark.X + extentX <= bounds.MaxX &&
                    mark.Z - extentZ >= bounds.MinZ && mark.Z + extentZ <= bounds.MaxZ)
                    steps = 1;
            }

            // Atlas cells follow BattleMarkKind. The last row varies common impacts.
            uint variation = (uint)mark.Seed * 2654435761u;
            int cell = (int)mark.Kind;
            switch (mark.Kind)
            {
                case BattleMarkKind.Shell: if ((variation & 0x80000000u) != 0) cell = 12; break;
                case BattleMarkKind.Splash: if ((variation & 0x80000000u) != 0) cell = 13; break;
                case BattleMarkKind.Vehicle:
                    int variant = (int)((variation >> 16) % 3);
                    if (variant != 0) cell = 13 + variant;
                    break;
            }
            float mirror = (variation & 0x40000000u) == 0 ? 1f : -1f;
            float column = cell % 4, row = 3 - cell / 4;
            int side = steps + 1;
            for (int z = 0; z <= steps; ++z)
                for (int x = 0; x <= steps; ++x)
                {
                    float u = 2f*x/steps - 1f, v = 2f*z/steps - 1f;
                    var pos = new NavPoint(mark.X + dx*u*mark.Size - dz*v*halfWidth,
                        mark.Z + dz*u*mark.Size + dx*v*halfWidth);
                    var p = Point(pos);
                    if (support != null && support.Contains(pos) && map.SupportAt(pos) != support)
                        p.y = (float)support.HeightAt(pos);
                    p.y += .019f;
                    page.Vertices.Add(p);
                    page.UV.Add(new Vector4((column + (u+1f)*.5f)*.25f, (row + (v*mirror+1f)*.5f)*.25f, hard ? 1f : 0f, mark.Tick/30f));
                    if (x==0 || z==0) continue;
                    int d=page.Vertices.Count-1, a=d-side-1;
                    if (support != null)
                    {
                        var center = (page.Vertices[a]+p)*.5f;
                        var point = new NavPoint(center.x,center.z);
                        if (!support.Contains(point))
                        {
                            var adjacent = map.SupportAt(point);
                            if (adjacent == null || Math.Abs(adjacent.HeightAt(point)-support.HeightAt(point))>.12) continue;
                        }
                    }
                    page.Triangles.Add(a); page.Triangles.Add(d-1); page.Triangles.Add(d);
                    page.Triangles.Add(a); page.Triangles.Add(d); page.Triangles.Add(d-side);
                }
        }

        void ClearBattleMarks()
        {
            foreach (var page in markPages.Values)
            {
                if (page.Node) ReleaseWorldObject(page.Node);
                if (page.Mesh) ReleaseWorldObject(page.Mesh);
            }
            if (markMaterial) ReleaseWorldObject(markMaterial);
            markMaterial=null; markPages.Clear(); lastMarkView=null; previousMarkMode=-1;
        }
    }
}
