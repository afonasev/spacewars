using System;
using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal static class NereidaCoast
    {
        // Resolution of the baked coast mask. Its margins include open water on every side.
        private const int Size = 512;
        internal const float DistanceRange = 12f;

        public static Texture2D Build(NereidaMap map, out Vector4 projection)
        {
            float extent = (float)map.HalfExtent + DistanceRange;
            float cell = 2 * extent / Size;
            var land = new bool[Size * Size];
            var cuts = new List<double>();
            foreach (var support in map.VisibleSupports)
            {
                if (support.IsBridge) continue;
                var polygon = support.Bounds.Footprint.Vertices;
                for (int row = 0; row < Size; row++)
                {
                    double z = (row + .5) * cell - extent;
                    if (z < support.Bounds.MinZ || z >= support.Bounds.MaxZ) continue;
                    cuts.Clear();
                    for (int i = 0; i < polygon.Count; i++)
                    {
                        var a = polygon[i];
                        var b = polygon[(i + 1) % polygon.Count];
                        if ((a.Z > z) == (b.Z > z)) continue;
                        cuts.Add(a.X + (b.X-a.X) * (z-a.Z) / (b.Z-a.Z));
                    }
                    cuts.Sort();
                    for (int i = 0; i + 1 < cuts.Count; i += 2)
                    {
                        int start = (int)Math.Ceiling((cuts[i]+extent)/cell-.5);
                        int end = (int)Math.Ceiling((cuts[i+1]+extent)/cell-.5);
                        for (int col = start; col < end; col++) land[row*Size+col] = true;
                    }
                }
            }

            var distance = new float[land.Length];
            Array.Fill(distance, DistanceRange);
            for (int y = 1; y < Size-1; y++)
                for (int x = 1; x < Size-1; x++)
                {
                    int i = y*Size+x;
                    if (land[i]!=land[i-1] || land[i]!=land[i+1] ||
                        land[i]!=land[i-Size] || land[i]!=land[i+Size]) distance[i] = cell*.5f;
                }
            // Two chamfer passes measure from the union boundary, without seams between supports.
            float diagonal = cell*Mathf.Sqrt(2);
            for (int pass = 0; pass < 2; pass++)
            {
                int step = pass == 0 ? 1 : -1;
                for (int j = 1; j < Size-1; j++)
                    for (int k = 1; k < Size-1; k++)
                    {
                        int y = step > 0 ? j : Size-1-j, x = step > 0 ? k : Size-1-k;
                        int i = y*Size+x, prior = i-step*Size;
                        distance[i] = Mathf.Min(distance[i], Mathf.Min(cell+Mathf.Min(distance[i-step],distance[prior]),
                            diagonal+Mathf.Min(distance[prior-step],distance[prior+step])));
                    }
            }
            var pixels = new byte[distance.Length];
            for (int i = 0; i < pixels.Length; i++) pixels[i]=(byte)Mathf.RoundToInt(distance[i]*255/DistanceRange);
            var texture = new Texture2D(Size, Size, TextureFormat.R8, false, true) {
                name="Nereida shoreline distance", filterMode=FilterMode.Bilinear, wrapMode=TextureWrapMode.Clamp
            };
            texture.LoadRawTextureData(pixels);
            texture.Apply(false);
            projection = new Vector4(.5f/extent, DistanceRange, (float)map.WaterDepth, (float)(1/map.Scale));
            return texture;
        }
    }
}
