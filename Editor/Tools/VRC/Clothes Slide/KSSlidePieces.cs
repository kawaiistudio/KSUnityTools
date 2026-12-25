#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// The separate pieces of cloth in one mesh. Many outfits are a single mesh, with the sleeves and the stockings next to the
    /// dress but not sewn to it: each of them can slide on its own arm or leg, and the rest stays as it is.
    /// </summary>
    internal static class KSSlidePieces
    {
        internal sealed class Piece
        {
            public int First;                       // its first vertex: how the settings name it
            public KSClothesSlide.Limb Limb;
            public bool[] Mine;                     // its vertices, with what is sewn on it
        }

        /// <summary>Which piece each vertex is in: faces that share a corner are together, seams of the texture included.</summary>
        internal static int[] Islands(Vector3[] vertices, int[] triangles)
        {
            var to = Enumerable.Range(0, vertices.Length).ToArray();
            int Root(int i) { while (to[i] != i) i = to[i] = to[to[i]]; return i; }
            void Join(int a, int b) { a = Root(a); b = Root(b); if (a < b) to[b] = a; else if (b < a) to[a] = b; }      // the first vertex leads
            var at = new Dictionary<Vector3, int>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++) if (at.TryGetValue(vertices[i], out int same)) Join(same, i); else at[vertices[i]] = i;
            for (int f = 0; f + 2 < triangles.Length; f += 3) { Join(triangles[f], triangles[f + 1]); Join(triangles[f], triangles[f + 2]); }
            for (int i = 0; i < to.Length; i++) to[i] = Root(i);
            return to;
        }

        /// <summary>The pieces of a mesh that are a tube round an arm or a leg. Nothing that reaches the hips or the chest.</summary>
        internal static List<Piece> Find(SkinnedMeshRenderer garment, KSTouchBuilder.Skeleton sk)
        {
            var found = new List<Piece>();
            if (!sk.Humanoid || garment == null || garment.sharedMesh == null) return found;
            KSSlideGeometry.Worn w;
            try { w = KSSlideGeometry.Read(garment, sk); }
            catch (InvalidOperationException) { return found; }
            using (w)
            {
                float size = sk.Size;
                var of = Islands(w.Mesh.vertices, w.Triangles);
                var used = new bool[w.N];
                foreach (int v in w.Triangles) used[v] = true;
                var weight = KSSlideGeometry.LimbWeights(w.Mesh, garment.bones, sk);
                var sums = new Dictionary<int, float[]>();
                var members = new Dictionary<int, List<int>>();
                for (int v = 0; v < w.N; v++)
                {
                    if (!used[v]) continue;
                    if (!sums.TryGetValue(of[v], out var s)) { sums[of[v]] = s = new float[5]; members[of[v]] = new List<int>(); }
                    for (int k = 0; k < 5; k++) s[k] += weight[v, k];
                    members[of[v]].Add(v);
                }
                for (int limb = 0; limb < 4; limb++)
                {
                    var name = limb == 0 ? KSClothesSlide.Limb.LeftLeg : limb == 1 ? KSClothesSlide.Limb.RightLeg : limb == 2 ? KSClothesSlide.Limb.LeftArm : KSClothesSlide.Limb.RightArm;
                    var chain = KSSlideGeometry.Build(sk, name);
                    if (chain == null) continue;
                    var here = sums.Where(x => x.Value.Sum() > 0f && x.Value[limb] >= x.Value.Sum() * 0.75f).Select(x => x.Key).OrderByDescending(x => members[x].Count).ToList();
                    var tubes = new List<(int id, Piece piece, Near near)>();
                    foreach (int id in here)
                    {
                        if (members[id].Count < 24) continue;
                        var mine = new bool[w.N];
                        foreach (int v in members[id]) mine[v] = true;
                        if (!KSSlideGeometry.IsTube(w, chain, new KSSlideGeometry.Side { Limb = name, Mine = mine }, sk)) continue;
                        // the lining of a sleeve is a tube too: it goes with it
                        if (tubes.Any(t => t.near.Median(members[id].Select(v => w.Rest[v]).ToList()) < 0.012f * size)) continue;
                        tubes.Add((id, new Piece { First = id, Limb = name, Mine = mine }, new Near(members[id].Select(v => w.Rest[v]), 0.03f * size)));
                    }
                    if (tubes.Count == 0) continue;
                    // frills, bows and gems go with the fabric they are on
                    foreach (int id in here)
                    {
                        if (tubes.Any(t => t.id == id)) continue;
                        var points = members[id].Select(v => w.Rest[v]).ToList();
                        var best = tubes.Select(t => (t.piece, d: t.near.Median(points))).OrderBy(x => x.d).First();
                        if (best.d < 0.035f * size) foreach (int v in members[id]) best.piece.Mine[v] = true;
                    }
                    found.AddRange(tubes.Select(t => t.piece));
                }
            }
            return found;
        }

        /// <summary>How far points are from a cloud of others.</summary>
        private sealed class Near
        {
            private readonly Dictionary<(int, int, int), List<Vector3>> _cells = new Dictionary<(int, int, int), List<Vector3>>();
            private readonly float _cell;
            internal Near(IEnumerable<Vector3> points, float cell)
            {
                _cell = cell;
                foreach (var p in points) { var k = Key(p); if (!_cells.TryGetValue(k, out var l)) _cells[k] = l = new List<Vector3>(); l.Add(p); }
            }
            private (int, int, int) Key(Vector3 p) => (Mathf.FloorToInt(p.x / _cell), Mathf.FloorToInt(p.y / _cell), Mathf.FloorToInt(p.z / _cell));
            private float At(Vector3 p)
            {
                var (x, y, z) = Key(p);
                float best = float.MaxValue;
                for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++) for (int k = -2; k <= 2; k++)
                    if (_cells.TryGetValue((x + i, y + j, z + k), out var l)) foreach (var q in l) best = Mathf.Min(best, (q - p).sqrMagnitude);
                return best == float.MaxValue ? best : Mathf.Sqrt(best);
            }
            internal float Median(List<Vector3> points)
            {
                int step = Mathf.Max(1, points.Count / 64);
                var d = new List<float>();
                for (int i = 0; i < points.Count; i += step) d.Add(At(points[i]));
                d.Sort();
                return d[d.Count / 2];
            }
        }
    }
}
#endif
