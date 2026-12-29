#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>What the shape of a mesh says: how thick it is, which pieces are lashes and eyes, which faces lie on others.</summary>
    internal static class KSTouchShape
    {
        /// <summary>Beyond this much flesh (metres, someone 1.6 m tall) a part is simply thick.</summary>
        internal const float Range = 0.08f;

        /// <summary>Vector3.normalized gives nothing at all under 1e-5, and the cross product of a small face is far less.</summary>
        internal static Vector3 Unit(Vector3 v)
        {
            float l = Mathf.Max(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
            return l > 0f && !float.IsInfinity(l) ? (v / l).normalized : Vector3.zero;
        }

        // ------------------------------------------------------------------ places

        /// <summary>One number for all the vertices that stand at the same place: a mesh is cut along its UV seams.</summary>
        private static int[] Weld(Vector3[] p, float step, out int count)
        {
            var seen = new Dictionary<(int, int, int), int>(p.Length);
            var id = new int[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                var key = Cell(p[i], step);
                if (!seen.TryGetValue(key, out id[i])) seen[key] = id[i] = seen.Count;
            }
            count = seen.Count;
            return id;
        }

        private static (int, int, int) Cell(Vector3 p, float size) =>
            (Mathf.RoundToInt(p.x / size), Mathf.RoundToInt(p.y / size), Mathf.RoundToInt(p.z / size));

        private sealed class Grid
        {
            private readonly Dictionary<(int, int, int), List<int>> _cells = new Dictionary<(int, int, int), List<int>>();
            private readonly float _size;
            public Grid(float size) { _size = size; }
            public void Add(Vector3 p, int i)
            {
                var key = Cell(p, _size);
                if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new List<int>();
                list.Add(i);
            }
            /// <summary>Everything in the cell of a point and the 26 around it.</summary>
            public IEnumerable<int> Near(Vector3 p)
            {
                var (x, y, z) = Cell(p, _size);
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) for (int k = -1; k <= 1; k++)
                    if (_cells.TryGetValue((x + i, y + j, z + k), out var list)) foreach (int n in list) yield return n;
            }
        }

        // ------------------------------------------------------------------ thickness

        /// <summary>How far the other side of the body is behind each vertex, 0..1 of <see cref="Range"/>; 1 where there is a lot,
        /// or where nothing was found.</summary>
        internal static float[] Thickness(KSTouchBuilder.Skin skin, Mesh mesh, float size)
        {
            var triangles = KSTouchBuilder.Faces(mesh);
            var id = Weld(skin.Rest, 1e-5f, out int count);
            var p = new Vector3[count];
            var n = new Vector3[count];
            for (int i = 0; i < id.Length; i++) { p[id[i]] = skin.Rest[i]; n[id[i]] += skin.Normals[i]; }
            float cell = 0.01f * size, range = Range * size, least = 0.002f * size;

            // the faces by the places they go through
            var faces = new Dictionary<(int, int, int), List<int>>();
            for (int f = 0; f + 2 < triangles.Length; f += 3)
            {
                Vector3 a = p[id[triangles[f]]], b = p[id[triangles[f + 1]]], c = p[id[triangles[f + 2]]];
                var from = Cell(Vector3.Min(a, Vector3.Min(b, c)), cell);
                var to = Cell(Vector3.Max(a, Vector3.Max(b, c)), cell);
                if ((to.Item1 - from.Item1 + 1L) * (to.Item2 - from.Item2 + 1L) * (to.Item3 - from.Item3 + 1L) > 4096) continue;      // bigger than any part of a body
                for (int x = from.Item1; x <= to.Item1; x++) for (int y = from.Item2; y <= to.Item2; y++) for (int z = from.Item3; z <= to.Item3; z++)
                {
                    if (!faces.TryGetValue((x, y, z), out var list)) faces[(x, y, z)] = list = new List<int>();
                    list.Add(f);
                }
            }

            // straight in from each vertex, to the first face that looks the other way
            var t = new float[count];
            for (int i = 0; i < count; i++)
            {
                float best = range;
                var into = -Unit(n[i]);
                if (into != Vector3.zero)
                {
                    var last = (int.MinValue, 0, 0);
                    for (float deep = 0f; deep < best + cell; deep += cell * 0.4f)
                    {
                        var at = Cell(p[i] + into * deep, cell);
                        if (at.Equals(last) || !faces.TryGetValue(at, out var list)) continue;
                        last = at;
                        foreach (int f in list)
                        {
                            var a = p[id[triangles[f]]]; var ab = p[id[triangles[f + 1]]] - a; var ac = p[id[triangles[f + 2]]] - a;
                            var face = Unit(Vector3.Cross(ab, ac)) * Turn(skin, triangles, f);
                            float facing = Vector3.Dot(face, into);
                            if (facing < 0.2f) continue;
                            float far = Vector3.Dot(a - p[i], face) / facing;
                            if (far < least || far >= best) continue;
                            var q = p[i] + into * far - a;
                            float uu = Vector3.Dot(ab, ab), uv = Vector3.Dot(ab, ac), vv = Vector3.Dot(ac, ac), qu = Vector3.Dot(q, ab), qv = Vector3.Dot(q, ac);
                            float den = uu * vv - uv * uv;
                            float s = (vv * qu - uv * qv) / den, r = (uu * qv - uv * qu) / den;
                            if (s < -0.01f || r < -0.01f || s + r > 1.01f) continue;
                            best = far;
                        }
                    }
                }
                t[i] = best / range;
            }
            // made even, so that no point of a part gives way less than the ones around it
            var links = Links(id, triangles, count);
            for (int pass = 0; pass < 4; pass++) t = Around(t, links, (own, near) => (own + near.Average()) * 0.5f);
            return id.Select(i => Mathf.Clamp01(t[i])).ToArray();
        }

        /// <summary>1, or -1 on a part that was mirrored: there the corners of a face go round the other way.</summary>
        private static float Turn(KSTouchBuilder.Skin skin, int[] triangles, int f)
        {
            int a = triangles[f], b = triangles[f + 1], c = triangles[f + 2];
            var face = Vector3.Cross(skin.Rest[b] - skin.Rest[a], skin.Rest[c] - skin.Rest[a]);
            return Vector3.Dot(face, skin.Normals[a] + skin.Normals[b] + skin.Normals[c]) < 0f ? -1f : 1f;
        }

        private static List<int>[] Links(int[] id, int[] triangles, int count)
        {
            var links = new List<int>[count];
            void Add(int a, int b)
            {
                if (a == b) return;
                var list = links[a] ?? (links[a] = new List<int>(6));
                if (!list.Contains(b)) list.Add(b);
            }
            for (int i = 0; i + 2 < triangles.Length; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = id[triangles[i + k]], b = id[triangles[i + (k + 1) % 3]];
                    Add(a, b); Add(b, a);
                }
            return links;
        }

        private static float[] Around(float[] v, List<int>[] links, Func<float, IEnumerable<float>, float> mix)
        {
            var result = new float[v.Length];
            for (int i = 0; i < v.Length; i++) result[i] = links[i] == null ? v[i] : mix(v[i], links[i].Select(j => v[j]));
            return result;
        }

        // ------------------------------------------------------------------ lashes and eyes

        /// <summary>The vertices of the lashes, the brows and the eyes: small separate pieces around the eye bones, and the hollow behind an iris. They go in with the skin,
        /// but the light of a touched skin is not for them.</summary>
        internal static bool[] EyeDetails(KSTouchBuilder.Skin skin, Mesh mesh, KSTouchBuilder.Skeleton sk)
        {
            var result = new bool[skin.Rest.Length];
            if (!sk.Humanoid || sk.Eye[0] == null || sk.Eye[1] == null) return result;
            Vector3 left = sk.At(sk.Eye[0]), right = sk.At(sk.Eye[1]);
            float apart = Mathf.Abs(left.x - right.x);
            if (apart < 0.01f * sk.Size) return result;
            var id = Weld(skin.Rest, 1e-5f, out int count);
            var parent = Enumerable.Range(0, count).ToArray();
            int Top(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            var triangles = KSTouchBuilder.Faces(mesh);
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = Top(id[triangles[i]]);
                parent[Top(id[triangles[i + 1]])] = a;
                parent[Top(id[triangles[i + 2]])] = a;
            }
            var pieces = new Dictionary<int, Bounds>();
            for (int i = 0; i < id.Length; i++)
            {
                int a = Top(id[i]);
                if (pieces.TryGetValue(a, out var b)) { b.Encapsulate(skin.Rest[i]); pieces[a] = b; }
                else pieces[a] = new Bounds(skin.Rest[i], Vector3.zero);
            }
            var eyes = new HashSet<int>(pieces.Where(x =>
            {
                var c = x.Value.center;
                var s = x.Value.size;
                return Mathf.Max(s.x, s.y, s.z) < apart * 1.3f && c.z > Mathf.Min(left.z, right.z) - apart * 0.3f &&
                       new[] { left, right }.Any(e => Mathf.Abs(c.x - e.x) < apart * 0.6f && c.y > e.y - apart * 0.7f && c.y < e.y + apart);
            }).Select(x => x.Key));
            // the white is often no piece of its own but a hollow of the face, behind the iris and a little wider
            var irises = new List<Bounds>();
            foreach (var e in new[] { left, right })
            {
                var round = eyes.Select(x => pieces[x]).Where(b => Mathf.Abs(b.center.x - e.x) < apart * 0.2f && Mathf.Abs(b.center.y - e.y) < apart * 0.2f &&
                    b.size.y > apart * 0.25f && b.size.y < apart * 0.8f && b.size.x > b.size.y * 0.6f && b.size.x < b.size.y * 1.6f).ToList();
                if (round.Count > 0) irises.Add(round.OrderByDescending(b => b.max.z).First());
            }
            bool Hollow(Vector3 p) => irises.Any(b =>
            {
                float x = (p.x - b.center.x) / (b.extents.x * 1.55f), y = (p.y - b.center.y) / (b.extents.y * 1.1f);
                return x * x + y * y < 1f && p.z < b.max.z - 0.004f * sk.Size && p.z > b.min.z - 0.04f * sk.Size;
            });
            for (int i = 0; i < id.Length; i++)
                result[i] = skin.Weights[i].region[(int)KSTouchBuilder.Region.Head * 2] > 0.5f && (eyes.Contains(Top(id[i])) || Hollow(skin.Rest[i]));
            return result;
        }

        // ------------------------------------------------------------------ layers

        /// <summary>How much of the vertices <paramref name="over"/> lies right on the faces of <paramref name="under"/>.</summary>
        private static float Lying(Vector3[] p, Vector3[] n, int[] under, int[] over, float size)
        {
            float cell = 0.012f * size;
            var grid = new Grid(cell);
            foreach (int i in under.Distinct()) grid.Add(p[i], i);
            int all = 0, on = 0;
            foreach (int i in over.Distinct())
            {
                all++;
                foreach (int j in grid.Near(p[i]))
                {
                    var d = p[i] - p[j];
                    float up = Vector3.Dot(d, n[j]);
                    if (d.sqrMagnitude > cell * cell || up < -0.002f * size || up > 0.004f * size || Vector3.Dot(n[i], n[j]) < 0.5f) continue;
                    on++;
                    break;
                }
            }
            return all == 0 ? 0f : on / (float)all;
        }

        /// <summary>Which of the slots <paramref name="others"/> are drawn on the faces of <paramref name="skin"/>.</summary>
        internal static List<int> On(Mesh source, List<int> skin, List<int> others)
        {
            var mesh = KSTouchBuilder.Readable(source);
            try
            {
                var p = mesh.vertices;
                var n = mesh.normals;
                if (n.Length != p.Length) return new List<int>();
                var size = mesh.bounds.size;
                int[] Of(int slot) => mesh.GetIndices(Mathf.Min(slot, mesh.subMeshCount - 1));
                var under = skin.SelectMany(Of).ToArray();
                return others.Where(slot => Lying(p, n, under, Of(slot), Mathf.Max(size.x, size.y, size.z) / 1.6f) > 0.7f).ToList();
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        /// <summary>For each part drawn over another one on the same faces, how many there are under it.</summary>
        internal static Dictionary<KSTouchBuilder.Part, int> Layers(KSTouchBuilder.Skin skin, Mesh mesh, List<KSTouchBuilder.Part> parts, float size)
        {
            var result = new Dictionary<KSTouchBuilder.Part, int>();
            if (parts.Count < 2) return result;
            int Queue(KSTouchBuilder.Part x) => x.Renderer.sharedMaterials[x.Slot].renderQueue;
            int[] Of(KSTouchBuilder.Part x) => mesh.GetIndices(Mathf.Min(x.Slot, mesh.subMeshCount - 1));
            var order = parts.OrderBy(Queue).ThenBy(x => x.Slot).ToList();
            for (int i = 1; i < order.Count; i++)
            {
                int level = 0;
                for (int j = 0; j < i; j++)
                {
                    result.TryGetValue(order[j], out int below);
                    if (below + 1 > level && Lying(skin.Rest, skin.Normals, Of(order[j]), Of(order[i]), size) > 0.5f) level = below + 1;
                }
                if (level > 0) result[order[i]] = level;
            }
            return result;
        }

        // ------------------------------------------------------------------ which mesh is the body

        /// <summary>How much of a body a mesh has, 0..1: its middle, and each part of the arms and legs.</summary>
        internal static float Coverage(SkinnedMeshRenderer renderer, KSTouchBuilder.Skeleton sk)
        {
            if (!sk.Humanoid || renderer.sharedMesh == null) return 0f;
            var mesh = renderer.sharedMesh;
            bool own = !mesh.isReadable;
            if (own) mesh = KSTouchBuilder.Readable(mesh);
            try
            {
                var bones = renderer.bones;
                var of = bones.Select(b => b != null && sk.Regions.TryGetValue(b, out var r) ? r : (KSTouchBuilder.Region.None, 0)).ToArray();
                var found = new Dictionary<(KSTouchBuilder.Region, int), int>();
                foreach (var w in mesh.boneWeights)
                {
                    if (w.weight0 < 0.5f || w.boneIndex0 >= of.Length) continue;
                    found.TryGetValue(of[w.boneIndex0], out int c);
                    found[of[w.boneIndex0]] = c + 1;
                }
                bool Has(KSTouchBuilder.Region r, int side = 0) => found.TryGetValue((r, side), out int c) && c >= 12;
                float sum = Has(KSTouchBuilder.Region.Torso) || Has(KSTouchBuilder.Region.Chest) || Has(KSTouchBuilder.Region.Hips) ? 1f : 0f;
                foreach (var r in new[] { KSTouchBuilder.Region.ArmUpper, KSTouchBuilder.Region.ArmLower, KSTouchBuilder.Region.Hand, KSTouchBuilder.Region.LegUpper, KSTouchBuilder.Region.LegLower })
                    for (int side = 0; side < 2; side++) if (Has(r, side)) sum += 1f;
                return sum / 11f;
            }
            finally { if (own) UnityEngine.Object.DestroyImmediate(mesh); }
        }
    }
}
#endif
