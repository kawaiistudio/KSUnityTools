#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// The shapes a sleeve or a stocking goes through as it is pushed towards the wrist or the ankle: each vertex moves along
    /// the bones, keeps its place around the limb, stays outside the skin measured there, and takes the body's skinning where
    /// it lands. What covers the hand or the foot stays where it is. Nothing is drawn by hand.
    /// </summary>
    internal static class KSSlideGeometry
    {
        // ------------------------------------------------------------------ the chain

        /// <summary>The bones of one arm or leg, as a line through their joints, from the shoulder or the hip to the tip.</summary>
        internal sealed class Chain
        {
            public KSClothesSlide.Limb Limb;
            public int Side;                              // 0 left, 1 right
            public Vector3[] Points;                      // avatar space, rest pose; the last one is the tip
            public Transform[] Bones;                     // one per segment: Points[i] -> Points[i + 1]
            public float[] S;                             // length along the line at each point
            public Vector3[] U, N, B;                     // per segment: along, and two sideways directions carried along the line
            public HashSet<Transform> Region = new HashSet<Transform>();      // every bone of the limb, twist bones included
            public float Length => S[S.Length - 1];
            public float End => S[Mathf.Min(2, S.Length - 1)];                // the wrist or the ankle: nothing goes further

            /// <summary>Where <paramref name="p"/> stands along the line and around it.</summary>
            public void Locate(Vector3 p, out float s, out float radius, out float angle)
            {
                int best = 0; float bestT = 0f, bestD = float.MaxValue;
                for (int i = 0; i < Bones.Length; i++)
                {
                    var a = Points[i]; var ab = Points[i + 1] - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-9f));
                    float d = (p - (a + ab * t)).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = i; bestT = t; }
                }
                var q = Points[best] + (Points[best + 1] - Points[best]) * bestT;
                s = S[best] + (S[best + 1] - S[best]) * bestT;
                var r = p - q;
                radius = r.magnitude;
                angle = Mathf.Atan2(Vector3.Dot(r, B[best]), Vector3.Dot(r, N[best]));
            }

            public int Segment(float s)
            {
                for (int i = 0; i < Bones.Length; i++) if (s < S[i + 1]) return i;
                return Bones.Length - 1;
            }

            /// <summary>The point of the line at <paramref name="s"/>, turned by <paramref name="angle"/> at <paramref name="radius"/>.</summary>
            public Vector3 At(float s, float angle, float radius)
            {
                int i = Segment(s);
                return Points[i] + U[i] * (s - S[i]) + (N[i] * Mathf.Cos(angle) + B[i] * Mathf.Sin(angle)) * radius;
            }
        }

        internal static Chain Build(KSTouchBuilder.Skeleton sk, KSClothesSlide.Limb limb)
        {
            if (!sk.Humanoid || limb == KSClothesSlide.Limb.Auto) return null;
            var animator = sk.Root.GetComponent<Animator>();
            Transform Bone(HumanBodyBones b) => animator != null ? animator.GetBoneTransform(b) : null;
            var c = new Chain { Limb = limb };
            Transform[] bones;
            Vector3 tip;
            var regions = new List<KSTouchBuilder.Region>();
            int i;
            if (limb == KSClothesSlide.Limb.LeftLeg || limb == KSClothesSlide.Limb.RightLeg)
            {
                i = limb == KSClothesSlide.Limb.LeftLeg ? 0 : 1;
                bones = new[] { sk.LegUpper[i], sk.LegLower[i], sk.Foot[i] };
                var ankle = sk.At(sk.Foot[i]);
                float shin = (ankle - sk.At(sk.LegLower[i])).magnitude;
                var toes = Bone(i == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                tip = toes != null ? sk.At(toes) + (sk.At(toes) - ankle).normalized * shin * 0.12f
                                   : ankle + Vector3.forward * shin * 0.42f + Vector3.down * Mathf.Max(0f, ankle.y - 0.02f);
                regions.AddRange(new[] { KSTouchBuilder.Region.LegUpper, KSTouchBuilder.Region.LegLower });
            }
            else
            {
                i = limb == KSClothesSlide.Limb.LeftArm ? 0 : 1;
                bones = new[] { sk.ArmUpper[i], sk.ArmLower[i], sk.Hand[i] };
                var wrist = sk.At(sk.Hand[i]);
                float fore = (wrist - sk.At(sk.ArmLower[i])).magnitude;
                var middle = Bone(i == 0 ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal) ??
                             Bone(i == 0 ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                tip = middle != null ? sk.At(middle) + (sk.At(middle) - wrist).normalized * fore * 0.1f
                                     : wrist + (wrist - sk.At(sk.ArmLower[i])).normalized * fore * 0.7f;
                regions.AddRange(new[] { KSTouchBuilder.Region.ArmUpper, KSTouchBuilder.Region.ArmLower, KSTouchBuilder.Region.Hand });
            }
            c.Side = i;
            c.Bones = bones;
            c.Points = bones.Select(sk.At).Concat(new[] { tip }).ToArray();
            for (int k = 0; k < 3; k++) if ((c.Points[k + 1] - c.Points[k]).magnitude < 0.004f) return null;
            c.S = new float[4]; c.U = new Vector3[3]; c.N = new Vector3[3]; c.B = new Vector3[3];
            for (int k = 0; k < 3; k++)
            {
                var d = c.Points[k + 1] - c.Points[k];
                c.S[k + 1] = c.S[k] + d.magnitude;
                c.U[k] = d.normalized;
            }
            // a sideways direction that is the same all along: carried from one segment to the next by the turn between them
            var first = Vector3.forward - c.U[0] * Vector3.Dot(Vector3.forward, c.U[0]);
            if (first.sqrMagnitude < 1e-4f) first = Vector3.right - c.U[0] * Vector3.Dot(Vector3.right, c.U[0]);
            c.N[0] = first.normalized;
            for (int k = 1; k < 3; k++) c.N[k] = (Quaternion.FromToRotation(c.U[k - 1], c.U[k]) * c.N[k - 1]).normalized;
            for (int k = 0; k < 3; k++) c.B[k] = Vector3.Cross(c.U[k], c.N[k]).normalized;
            foreach (var kv in KSSlideRig.Of(sk).Regions) if (regions.Contains(kv.Value.region) && kv.Value.side == c.Side) c.Region.Add(kv.Key);
            foreach (var b in c.Bones) c.Region.Add(b);
            return c;
        }

        // ------------------------------------------------------------------ which limb, or both

        /// <summary>One arm or leg of a garment. A mesh with the pair of them has two sides.</summary>
        internal sealed class Side
        {
            public KSClothesSlide.Limb Limb;
            public bool[] Mine;             // the vertices of this side's faces
            /// <summary>From here down the limb the fabric is a wide cuff that keeps its shape. MaxValue: there is none.</summary>
            public float Cuff = float.MaxValue;
            public Flesh Flesh; public Profile Profile;        // the body under it, read once
            public string Suffix = "";
        }

        /// <summary>
        /// The sides a garment slides along, from where its skin weights go. Nothing for a mesh that also covers the hips or
        /// the chest, or arms and legs at once: this tool is for sleeves, gloves, socks and stockings.
        /// </summary>
        internal static List<Side> Sides(SkinnedMeshRenderer garment, KSTouchBuilder.Skeleton sk, KSClothesSlide.Limb chosen, out string why) => Sides(garment, sk, chosen, -1, out why);

        /// <summary>The same, for one piece of the mesh only when <paramref name="piece"/> names one.</summary>
        internal static List<Side> Sides(SkinnedMeshRenderer garment, KSTouchBuilder.Skeleton sk, KSClothesSlide.Limb chosen, int piece, out string why)
        {
            why = null;
            var sides = new List<Side>();
            if (piece >= 0)
            {
                var part = KSSlidePieces.Find(garment, sk).FirstOrDefault(x => x.First == piece);
                if (part == null) { why = Say("this piece of it is not there any more, scan the avatar again"); return sides; }
                sides.Add(new Side { Limb = part.Limb, Mine = part.Mine });
                return sides;
            }
            if (!sk.Humanoid) { why = Say("the avatar has no humanoid rig"); return sides; }
            if (garment == null || garment.sharedMesh == null) { why = Say("it has no mesh"); return sides; }
            var mesh = KSTouchBuilder.Readable(garment.sharedMesh);
            try
            {
                var weight = LimbWeights(mesh, garment.bones, sk);
                if (weight == null) { why = Say("it is not skinned to bones"); return sides; }
                var sum = new float[5];
                for (int v = 0; v < mesh.vertexCount; v++) for (int k = 0; k < 5; k++) sum[k] += weight[v, k];
                float trunk = sum[4], total = sum.Sum();
                if (total <= 0f) { why = Say("its skin weights are on no bone of the body"); return sides; }
                float legs = sum[0] + sum[1], arms = sum[2] + sum[3];
                if (trunk > total * 0.25f) { why = Say("it covers the hips or the chest: Clothes Slide is only for sleeves, gloves, socks and stockings"); return sides; }
                if (legs > total * 0.2f && arms > total * 0.2f) { why = Say("it covers arms and legs at once: split it into separate meshes"); return sides; }
                bool isLeg = legs >= arms;
                if (chosen != KSClothesSlide.Limb.Auto) isLeg = chosen == KSClothesSlide.Limb.LeftLeg || chosen == KSClothesSlide.Limb.RightLeg;
                int first = isLeg ? 0 : 2;
                float left = sum[first], right = sum[first + 1];
                if (left + right <= 0f) { why = Say("it is not on the chosen limb"); return sides; }
                // one side may be much shorter than the other: a stocking and a sock
                bool pair = Mathf.Min(left, right) > (left + right) * 0.05f;

                var rest = mesh.vertices;
                if (pair)
                {
                    // tights, trousers, a bolero: both sides in one piece of cloth, which would tear in the middle
                    var of1 = KSSlidePieces.Islands(rest, KSTouchBuilder.Faces(mesh));
                    var both = new Dictionary<int, Vector2>();
                    for (int v = 0; v < rest.Length; v++) { both.TryGetValue(of1[v], out var b); both[of1[v]] = b + new Vector2(weight[v, first], weight[v, first + 1]); }
                    if (both.Values.Any(b => b.x + b.y > (left + right) * 0.2f && Mathf.Min(b.x, b.y) > (b.x + b.y) * 0.1f))
                    { why = Say("it goes round the hips or the chest in one piece: Clothes Slide is only for sleeves, gloves, socks and stockings"); return sides; }
                }
                var of = new int[rest.Length];
                for (int v = 0; v < rest.Length; v++)
                    of[v] = weight[v, first] == weight[v, first + 1] ? (rest[v].x <= 0f ? 0 : 1) : weight[v, first] > weight[v, first + 1] ? 0 : 1;

                var wanted = new List<int>();
                if (chosen != KSClothesSlide.Limb.Auto) wanted.Add(chosen == KSClothesSlide.Limb.LeftLeg || chosen == KSClothesSlide.Limb.LeftArm ? 0 : 1);
                else if (pair) { wanted.Add(0); wanted.Add(1); }
                else wanted.Add(left >= right ? 0 : 1);
                var triangles = KSTouchBuilder.Faces(mesh);
                foreach (int s in wanted)
                {
                    var mine = new bool[rest.Length];
                    for (int f = 0; f + 2 < triangles.Length; f += 3)
                    {
                        int votes = (of[triangles[f]] == s ? 1 : 0) + (of[triangles[f + 1]] == s ? 1 : 0) + (of[triangles[f + 2]] == s ? 1 : 0);
                        if (votes < 2) continue;
                        mine[triangles[f]] = mine[triangles[f + 1]] = mine[triangles[f + 2]] = true;
                    }
                    var limb = isLeg ? (s == 0 ? KSClothesSlide.Limb.LeftLeg : KSClothesSlide.Limb.RightLeg) : (s == 0 ? KSClothesSlide.Limb.LeftArm : KSClothesSlide.Limb.RightArm);
                    sides.Add(new Side { Limb = limb, Suffix = wanted.Count > 1 ? (s == 0 ? "L" : "R") : "", Mine = mine });
                }
                return sides;
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        /// <summary>Per vertex, how much of it is on the left leg, the right leg, the left arm, the right arm and the rest of the body.</summary>
        internal static float[,] LimbWeights(Mesh mesh, Transform[] bones, KSTouchBuilder.Skeleton sk)
        {
            var regions = KSSlideRig.Of(sk).Regions;
            var counts = mesh.GetBonesPerVertex();
            var all = mesh.GetAllBoneWeights();
            if (counts.Length != mesh.vertexCount) return null;
            var weight = new float[mesh.vertexCount, 5];
            for (int v = 0, k = 0; v < counts.Length; v++)
                for (int j = 0; j < counts[v]; j++, k++)
                {
                    var w = all[k];
                    if (w.boneIndex >= bones.Length || bones[w.boneIndex] == null || !regions.TryGetValue(bones[w.boneIndex], out var r)) continue;
                    int limb = 4;
                    switch (r.region)
                    {
                        case KSTouchBuilder.Region.LegUpper: case KSTouchBuilder.Region.LegLower: limb = r.side; break;
                        case KSTouchBuilder.Region.ArmUpper: case KSTouchBuilder.Region.ArmLower: case KSTouchBuilder.Region.Hand: limb = 2 + r.side; break;
                    }
                    weight[v, limb] += w.weight;
                }
            return weight;
        }

        // ------------------------------------------------------------------ the body

        /// <summary>How far the skin is from the line of the limb, all along it and all around it.</summary>
        internal sealed class Profile
        {
            public const int Sectors = 16;
            public float Step, Start;                       // bins along the line: Start + i * Step
            public float[,] R;                              // [bin, sector], metres
            public int Bins;

            public float At(float s, float angle)
            {
                float fb = Mathf.Clamp((s - Start) / Step, 0f, Bins - 1.001f);
                int b0 = (int)fb; float tb = fb - b0;
                float fa = (angle / (2f * Mathf.PI) + 1f) % 1f * Sectors;
                int a0 = (int)fa % Sectors, a1 = (a0 + 1) % Sectors; float ta = fa - (int)fa;
                return Mathf.Lerp(Mathf.Lerp(R[b0, a0], R[b0, a1], ta), Mathf.Lerp(R[b0 + 1, a0], R[b0 + 1, a1], ta), tb);
            }
        }

        internal static Profile Measure(Chain chain, Vector3[] rest, float[] belongs, float size)
        {
            var p = new Profile { Step = Mathf.Max(0.012f * size, chain.Length / 60f), Start = -0.05f * size };
            p.Bins = Mathf.Max(2, Mathf.CeilToInt((chain.Length + 0.1f * size - p.Start) / p.Step) + 1);
            var found = new List<float>[p.Bins, Profile.Sectors];
            for (int i = 0; i < rest.Length; i++)
            {
                if (belongs[i] < 0.5f) continue;
                chain.Locate(rest[i], out float s, out float r, out float a);
                int b = Mathf.Clamp(Mathf.RoundToInt((s - p.Start) / p.Step), 0, p.Bins - 1);
                int sec = Mathf.FloorToInt((a / (2f * Mathf.PI) + 1f) % 1f * Profile.Sectors) % Profile.Sectors;
                (found[b, sec] ?? (found[b, sec] = new List<float>())).Add(r);
            }
            p.R = new float[p.Bins, Profile.Sectors];
            for (int b = 0; b < p.Bins; b++)
                for (int sec = 0; sec < Profile.Sectors; sec++)
                {
                    var list = found[b, sec];
                    if (list == null) continue;
                    list.Sort();
                    p.R[b, sec] = list[(int)((list.Count - 1) * 0.8f)];            // the skin, not a crease in it
                }
            // where nothing was measured: around first (a hole in one direction), then along the line
            for (int b = 0; b < p.Bins; b++)
                for (int pass = 0; pass < 3; pass++)
                    for (int sec = 0; sec < Profile.Sectors; sec++)
                        if (p.R[b, sec] <= 0f)
                        {
                            float l = p.R[b, (sec + Profile.Sectors - 1) % Profile.Sectors], r = p.R[b, (sec + 1) % Profile.Sectors];
                            if (l > 0f || r > 0f) p.R[b, sec] = l > 0f && r > 0f ? (l + r) * 0.5f : Mathf.Max(l, r);
                        }
            for (int sec = 0; sec < Profile.Sectors; sec++)
            {
                float last = 0f;
                for (int b = 0; b < p.Bins; b++) { if (p.R[b, sec] > 0f) last = p.R[b, sec]; else p.R[b, sec] = last; }
                last = 0f;
                for (int b = p.Bins - 1; b >= 0; b--) { if (p.R[b, sec] > 0f) last = p.R[b, sec]; else p.R[b, sec] = last; }
            }
            var copy = (float[,])p.R.Clone();
            for (int b = 1; b < p.Bins - 1; b++)
                for (int sec = 0; sec < Profile.Sectors; sec++)
                    p.R[b, sec] = Mathf.Max(copy[b, sec], (copy[b - 1, sec] + 2f * copy[b, sec] + copy[b + 1, sec]) * 0.25f);
            return p;
        }

        // ------------------------------------------------------------------ the garment as worn

        /// <summary>The garment's mesh, read once for all its sides.</summary>
        internal sealed class Worn : IDisposable
        {
            public Mesh Source;                         // the garment's mesh
            public Mesh Mesh;                           // a readable copy of it
            public int N;                               // with the points added for the copy that slides
            public int First;                           // how many the garment has: they come first
            public List<(int a, int b)> Between = new List<(int, int)>();       // the two points each added one is between
            public List<(int parent, int a, int b, int c)>[] Fine;    // per sub-mesh: the faces of the copy that slides, and which face each is part of
            public byte[] Counts; public int[] Start; public BoneWeight1[] All;
            public List<Transform> Bones; public List<Matrix4x4> Binds;
            public Matrix4x4 MeshToWorld;
            public int Main;                            // the bone that carries the most
            public Matrix4x4[] Own;                     // per vertex: mesh space -> avatar space, as it is skinned now
            public Vector3[] Shaped, Rest, BaseNormals, RestNormals;
            public float[] ShapeWeights;                // the garment's own blend shapes, as set in the scene
            public float[] Keep;                        // per vertex: how much of it is on bones of its own that already are far down the limb
            public int[] Triangles;
            public void Dispose() { if (Mesh != null) UnityEngine.Object.DestroyImmediate(Mesh); }
        }

        internal static Worn Read(SkinnedMeshRenderer garment, KSTouchBuilder.Skeleton sk) => Read(garment, KSTouchBuilder.Readable(garment.sharedMesh), sk);

        private static Worn Read(SkinnedMeshRenderer garment, Mesh readable, KSTouchBuilder.Skeleton sk)
        {
            var w = new Worn { Source = garment.sharedMesh, Mesh = readable, First = readable.vertexCount };
            var mesh = w.Mesh;
            int n = w.N = mesh.vertexCount;
            w.Counts = mesh.GetBonesPerVertex().ToArray();
            w.All = mesh.GetAllBoneWeights().ToArray();
            w.Bones = garment.bones.ToList();
            w.Binds = mesh.bindposes.ToList();
            if (w.Binds.Count == 0 || w.Counts.Length != n) { w.Dispose(); throw new InvalidOperationException(Say("the mesh is not skinned to bones")); }
            while (w.Binds.Count < w.Bones.Count) w.Binds.Add(Matrix4x4.identity);
            var carried = new float[Mathf.Max(w.Bones.Count, 1)];
            foreach (var x in w.All) if (x.boneIndex < carried.Length) carried[x.boneIndex] += x.weight;
            w.Main = Array.IndexOf(carried, carried.Max());
            w.MeshToWorld = w.Main < w.Bones.Count && w.Bones[w.Main] != null ? w.Bones[w.Main].localToWorldMatrix * w.Binds[w.Main] : garment.transform.localToWorldMatrix;
            var pose = new Matrix4x4[w.Bones.Count];
            for (int b = 0; b < pose.Length; b++) pose[b] = w.Bones[b] != null ? sk.ToAvatar * w.Bones[b].localToWorldMatrix * w.Binds[b] : sk.ToAvatar * w.MeshToWorld;

            // the garment's own blend shapes, as they are set
            w.Shaped = Shaped(mesh, garment, out w.ShapeWeights);
            w.BaseNormals = mesh.normals.Length == n ? mesh.normals : new Vector3[n];
            var kept = KSSlideRig.Of(sk).Own;
            var keeps = w.Bones.Select(b => b != null && kept.Contains(b)).ToArray();
            w.Keep = new float[n];
            w.Start = new int[n]; w.Own = new Matrix4x4[n]; w.Rest = new Vector3[n]; w.RestNormals = new Vector3[n];
            for (int i = 0, k = 0; i < n; i++)
            {
                w.Start[i] = k;
                var m = Matrix4x4.zero; float total = 0f;
                for (int j = 0; j < w.Counts[i]; j++, k++)
                {
                    var x = w.All[k];
                    if (x.boneIndex >= pose.Length) continue;
                    Accumulate(ref m, pose[x.boneIndex], x.weight);
                    total += x.weight;
                    if (keeps[x.boneIndex]) w.Keep[i] += x.weight;
                }
                w.Keep[i] = total < 0.001f ? 0f : w.Keep[i] / total;
                if (total < 0.001f) m = sk.ToAvatar * w.MeshToWorld;
                else for (int c = 0; c < 16; c++) m[c] /= total;
                w.Own[i] = m;
                w.Rest[i] = m.MultiplyPoint3x4(w.Shaped[i]);
                w.RestNormals[i] = KSTouchShape.Unit(m.MultiplyVector(w.BaseNormals[i]));
            }
            w.Triangles = KSTouchBuilder.Faces(mesh);
            return w;
        }

        /// <summary>
        /// The same garment with enough points in the parts that slide to draw soft folds: edges longer than
        /// <paramref name="longest"/> are cut in two, again and again. The points it had come first and its own faces do not change.
        /// </summary>
        internal static Worn Refine(Worn w, SkinnedMeshRenderer garment, SkinnedMeshRenderer body, List<Side> sides, KSTouchBuilder.Skeleton sk, float longest)
        {
            const int MostFaces = 48000;
            var mesh = w.Mesh;
            var rest = w.Rest.ToList();
            var parents = new List<(int a, int b)>();
            var middle = new Dictionary<(int, int), int>();
            var slides = new bool[w.N];
            var direct = new bool[w.N].ToList();
            foreach (var side in sides)
                if (Build(sk, side.Limb) is Chain chain)
                {
                    FindCuff(w, body, chain, side, sk);
                    for (int i = 0; i < w.N; i++) if (side.Mine[i] && w.Keep[i] > 0.999f && side.Cuff < float.MaxValue) { chain.Locate(w.Rest[i], out float at, out _, out _); direct[i] = at >= side.Cuff; }
                }
            foreach (var side in sides) for (int i = 0; i < w.N; i++) slides[i] |= side.Mine[i];
            int Middle(int a, int b)
            {
                var key = a < b ? (a, b) : (b, a);
                if (middle.TryGetValue(key, out int m)) return m;
                middle[key] = m = rest.Count;
                rest.Add((rest[a] + rest[b]) * 0.5f);
                parents.Add(key);
                direct.Add(false);
                return m;
            }
            var fine = new List<(int parent, int a, int b, int c)>[mesh.subMeshCount];
            int faces = 0;
            for (int sm = 0; sm < fine.Length; sm++)
            {
                var t = KSTouchBuilder.Faces(mesh, sm);
                fine[sm] = new List<(int, int, int, int)>(t.Length);
                for (int f = 0; f + 2 < t.Length; f += 3) fine[sm].Add((f / 3, t[f], t[f + 1], t[f + 2]));
                faces += t.Length / 3;
            }
            for (int round = 0; round < 6 && faces < MostFaces; round++)
            {
                bool any = false;
                bool Long(int a, int b) => !(direct[a] && direct[b]) && (rest[a] - rest[b]).sqrMagnitude > longest * longest;
                for (int sm = 0; sm < fine.Length; sm++)
                {
                    var next = new List<(int, int, int, int)>(fine[sm].Count * 2);
                    foreach (var (parent, a, b, c) in fine[sm])
                    {
                        var own = (parent, a, b, c);
                        if (!Moves(a) || !Moves(b) || !Moves(c)) { next.Add(own); continue; }
                        int ab = Long(a, b) ? Middle(a, b) : -1, bc = Long(b, c) ? Middle(b, c) : -1, ca = Long(c, a) ? Middle(c, a) : -1;
                        int cuts = (ab >= 0 ? 1 : 0) + (bc >= 0 ? 1 : 0) + (ca >= 0 ? 1 : 0);
                        if (cuts == 0) { next.Add(own); continue; }
                        any = true;
                        if (cuts == 3) { next.Add((parent, a, ab, ca)); next.Add((parent, ab, b, bc)); next.Add((parent, ca, bc, c)); next.Add((parent, ab, bc, ca)); continue; }
                        // turned so that the first edge is cut and, with two cuts, the second one too
                        int x = a, y = b, z = c, xy = ab, yz = bc, zx = ca;
                        while (!(xy >= 0 && (cuts == 1 || yz >= 0))) { (x, y, z) = (y, z, x); (xy, yz, zx) = (yz, zx, xy); }
                        if (cuts == 1) { next.Add((parent, x, xy, z)); next.Add((parent, xy, y, z)); }
                        else { next.Add((parent, xy, y, yz)); next.Add((parent, x, xy, yz)); next.Add((parent, x, yz, z)); }
                    }
                    fine[sm] = next;
                }
                faces = fine.Sum(x => x.Count);
                if (!any) break;
            }
            bool Moves(int v) { while (v >= w.N) v = parents[v - w.N].a; return slides[v]; }

            int n = w.N, total = rest.Count;
            Worn result;
            if (total == n) result = w;
            else
            {
                // every number of a point between two others is the middle of theirs
                T[] More<T>(T[] of, Func<T, T, T> mix) { var r = new T[total]; Array.Copy(of, r, n); for (int i = n; i < total; i++) { var (a, b) = parents[i - n]; r[i] = mix(r[a], r[b]); } return r; }
                Vector3 Mix3(Vector3 a, Vector3 b) => (a + b) * 0.5f;
                var big = new Mesh { name = mesh.name, indexFormat = total > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : mesh.indexFormat, vertices = More(mesh.vertices, Mix3) };
                if (mesh.normals.Length == n) big.normals = More(mesh.normals, (a, b) => { var m = KSTouchShape.Unit(a + b); return m == Vector3.zero ? a : m; });
                if (mesh.tangents.Length == n) big.tangents = More(mesh.tangents, (a, b) => { var m = KSTouchShape.Unit((Vector3)a + (Vector3)b); return m == Vector3.zero ? a : new Vector4(m.x, m.y, m.z, a.w); });
                if (mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)) big.colors32 = More(mesh.colors32, (a, b) => Color32.Lerp(a, b, 0.5f));
                var uv = new List<Vector4>();
                for (int c = 0; c < 8; c++)
                {
                    mesh.GetUVs(c, uv);
                    if (uv.Count != n) continue;
                    int size = mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0 + c);
                    var all = More(uv.ToArray(), (a, b) => (a + b) * 0.5f);
                    if (size <= 2) big.SetUVs(c, all.Select(x => (Vector2)x).ToList()); else if (size == 3) big.SetUVs(c, all.Select(x => (Vector3)x).ToList()); else big.SetUVs(c, all);
                }
                var skin = new (int[] idx, float[] w)[total];
                var sum = new Dictionary<int, float>();
                for (int i = 0; i < n; i++) skin[i] = (Enumerable.Range(0, w.Counts[i]).Select(j => w.All[w.Start[i] + j].boneIndex).ToArray(), Enumerable.Range(0, w.Counts[i]).Select(j => w.All[w.Start[i] + j].weight).ToArray());
                for (int i = n; i < total; i++)
                {
                    sum.Clear();
                    foreach (int from in new[] { parents[i - n].a, parents[i - n].b }) for (int j = 0; j < skin[from].idx.Length; j++) Put(sum, skin[from].idx[j], skin[from].w[j] * 0.5f);
                    skin[i] = sum.Count > 0 ? Top4(sum) : (new[] { w.Main }, new[] { 1f });
                }
                using (var a = new NativeArray<byte>(skin.Select(x => (byte)x.idx.Length).ToArray(), Allocator.Temp))
                using (var b = new NativeArray<BoneWeight1>(skin.SelectMany(x => x.idx.Select((bone, j) => new BoneWeight1 { boneIndex = bone, weight = x.w[j] })).ToArray(), Allocator.Temp))
                    big.SetBoneWeights(a, b);
                big.bindposes = mesh.bindposes;
                big.subMeshCount = mesh.subMeshCount;
                for (int sm = 0; sm < mesh.subMeshCount; sm++) big.SetTriangles(KSTouchBuilder.Faces(mesh, sm), sm, false);
                Vector3[] dv = new Vector3[n], dn = new Vector3[n], dt = new Vector3[n];
                for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                    for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                    {
                        mesh.GetBlendShapeFrameVertices(shape, frame, dv, dn, dt);
                        big.AddBlendShapeFrame(mesh.GetBlendShapeName(shape), mesh.GetBlendShapeFrameWeight(shape, frame), More(dv, Mix3), More(dn, Mix3), More(dt, Mix3));
                    }
                big.bounds = mesh.bounds;
                foreach (var side in sides) side.Mine = More(side.Mine, (a, b) => a && b);
                result = Read(garment, big, sk);
                result.First = n;
                w.Dispose();
            }
            result.Fine = fine;
            result.Between = parents;
            result.Triangles = fine.SelectMany(x => x).SelectMany(x => new[] { x.a, x.b, x.c }).ToArray();
            return result;
        }

        /// <summary>The vertices of a mesh with its blend shapes as they are set on the renderer.</summary>
        private static Vector3[] Shaped(Mesh readable, SkinnedMeshRenderer renderer, out float[] weights)
        {
            var v = readable.vertices;
            weights = new float[readable.blendShapeCount];
            var delta = new Vector3[v.Length];
            for (int s = 0; s < readable.blendShapeCount; s++)
            {
                float value = weights[s] = renderer.GetBlendShapeWeight(s);
                if (Mathf.Abs(value) < 0.01f) continue;
                int frame = readable.GetBlendShapeFrameCount(s) - 1;
                readable.GetBlendShapeFrameVertices(s, frame, delta, null, null);
                float f = value / Mathf.Max(readable.GetBlendShapeFrameWeight(s, frame), 1e-3f);
                for (int i = 0; i < v.Length; i++) v[i] += delta[i] * f;
            }
            return v;
        }

        /// <summary>Whether this side is a tube of fabric around the limb, long enough to be pushed down: a sleeve, a glove, a
        /// sock or a stocking, whatever its name. A bracelet, a belt or a shoe is not.</summary>
        internal static bool IsTube(Worn w, Chain chain, Side side, KSTouchBuilder.Skeleton sk)
        {
            float size = sk.Size, end = chain.End;
            var s = new List<float>(); var a = new List<float>();
            for (int i = 0; i < w.N; i++)
            {
                if (!side.Mine[i]) continue;
                chain.Locate(w.Rest[i], out float at, out float radius, out float angle);
                if (at > end || radius > 0.2f * size) continue;
                s.Add(at); a.Add(angle);
            }
            if (s.Count < 24) return false;
            var sorted = s.OrderBy(x => x).ToArray();
            float top = sorted[(int)(sorted.Length * 0.02f)], low = sorted[(int)(sorted.Length * 0.98f)];
            if (low - top < 0.12f * size) return false;
            int slices = Mathf.Max(2, Mathf.FloorToInt((low - top) / (0.05f * size)));
            var seen = new bool[slices, 8];
            for (int i = 0; i < s.Count; i++)
            {
                if (s[i] < top || s[i] > low) continue;
                seen[Mathf.Min((int)((s[i] - top) / (low - top) * slices), slices - 1), Mathf.FloorToInt((a[i] / (2f * Mathf.PI) + 1f) % 1f * 8f) % 8] = true;
            }
            int full = Enumerable.Range(0, slices).Count(k => Enumerable.Range(0, 8).Count(x => seen[k, x]) >= 6);
            return full >= slices * 0.7f;
        }

        /// <summary>The sides worth sliding when the limb was not chosen by hand: the ones that are tubes, or all of them when none is.</summary>
        internal static List<Side> Keep(Worn w, List<Side> sides, KSClothesSlide.Limb chosen, KSTouchBuilder.Skeleton sk)
        {
            if (chosen != KSClothesSlide.Limb.Auto || sides.Count < 2) return sides;
            var tubes = sides.Where(x => Build(sk, x.Limb) is Chain c && IsTube(w, c, x, sk)).ToList();
            return tubes.Count > 0 ? tubes : sides;
        }

        // ------------------------------------------------------------------ one side of the slide

        /// <summary>A small bone that stands for a slice of the garment: it follows the thigh, then the shin, as its slice
        /// moves down. <see cref="Weights"/>[step][source], sources being the trunk, then the three bones of the limb.</summary>
        internal sealed class Band
        {
            public Vector3 Rest;                        // avatar space, on the line of the limb
            public float[][] Weights;
        }

        internal sealed class Plan
        {
            public Side Side;
            public Chain Chain;
            public float Top, Bottom, Distance;          // along the limb as worn, and how far the handle is pulled
            public int Steps;
            public Vector3[][] Positions;               // [step 1..K][vertex], avatar space; [0] is the rest
            public Vector3[][] Normals;
            public float[] S;                           // per vertex: where it is along the limb as worn
            public float[] Moved;                       // per vertex: whether it ever moves, 0..1
            public float[] Share;                       // per vertex: how much the bands take over from its own weights
            public bool[] Direct;                       // per vertex: on its own bones and never folded, the slide only moves it: nothing to swap
            public float Pivot;                         // where the garment's own bones start
            public float[] Slice;                       // per vertex: where it is among the bands (j + how far to j + 1)
            public Band[] Bands;
            public float Joint;                         // how thick the limb is at the knee or the elbow
            public Transform[] Sources;                 // trunk, upper, lower, end
            /// <summary>Where the ball a hand grabs is at each step, as worn and on: its place, the way it is pulled, and how much it is
            /// already carried by the lower bone of the limb.</summary>
            public Vector3[] HandlePath, HandleAlong;
            public float[] HandleLower;
            /// <summary>The same for the edge of the garment, on the axis of the limb: what feels the wearer's own hands goes along it.</summary>
            public Vector3[] TouchPath, TouchAlong;
            public float[] TouchLower;
            public float Reach;                         // from the axis to the outside of the fabric, near its edge
            public readonly List<string> Warnings = new List<string>();
            /// <summary>The body's shapes that take skin away under this garment, and from what part of the slide on that skin shows.</summary>
            public readonly List<(string shape, float from)> Bare = new List<(string, float)>();
        }

        internal sealed class Flesh
        {
            public Vector3[] Rest, Normals;
            public float[] Belongs, S;
            public Vector4[] Group;                      // trunk, upper, lower, end
            public readonly Dictionary<string, List<float>> Hidden = new Dictionary<string, List<float>>();      // blend shape -> where along the limb it takes the skin away
        }

        private static Flesh ReadBody(SkinnedMeshRenderer body, KSTouchBuilder.Skeleton sk, Chain chain)
        {
            var mesh = KSTouchBuilder.Readable(body.sharedMesh);
            try
            {
                var bones = body.bones;
                var binds = mesh.bindposes;
                var pose = new Matrix4x4[bones.Length];
                var of = new int[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                {
                    pose[b] = bones[b] != null && b < binds.Length ? sk.ToAvatar * bones[b].localToWorldMatrix * binds[b] : sk.ToAvatar * body.transform.localToWorldMatrix;
                    for (var t = bones[b]; t != null && t != sk.Root; t = t.parent)
                    {
                        if (t == chain.Bones[2]) { of[b] = 3; break; }
                        if (t == chain.Bones[1]) { of[b] = 2; break; }
                        if (t == chain.Bones[0]) { of[b] = 1; break; }
                    }
                }
                var plain = mesh.vertices;
                var v = Shaped(mesh, body, out var set);
                float size = sk.Size;
                var counts = mesh.GetBonesPerVertex();
                var all = mesh.GetAllBoneWeights();
                var bodyNormals = mesh.normals.Length == v.Length ? mesh.normals : new Vector3[v.Length];
                var flesh = new Flesh { Rest = new Vector3[v.Length], Normals = new Vector3[v.Length], Belongs = new float[v.Length], S = new float[v.Length], Group = new Vector4[v.Length] };
                for (int i = 0, k = 0; i < v.Length; i++)
                {
                    var p = Vector3.zero; float total = 0f, on = 0f;
                    var group = Vector4.zero;
                    var turned = Vector3.zero;
                    for (int j = 0; j < counts[i]; j++, k++)
                    {
                        var w = all[k];
                        if (w.boneIndex >= pose.Length) continue;
                        p += pose[w.boneIndex].MultiplyPoint3x4(v[i]) * w.weight;
                        total += w.weight;
                        turned += pose[w.boneIndex].MultiplyVector(bodyNormals[i]) * w.weight;
                        group[of[w.boneIndex]] += w.weight;
                        if (bones[w.boneIndex] != null && chain.Region.Contains(bones[w.boneIndex])) on += w.weight;
                    }
                    flesh.Rest[i] = total > 0.001f ? p / total : (sk.ToAvatar * body.transform.localToWorldMatrix).MultiplyPoint3x4(v[i]);
                    // skin that a shape takes away under the clothes ("Elbow_OFF") still gives the garment its place
                    if ((v[i] - plain[i]).sqrMagnitude > 1e-12f && total > 0.001f)
                    {
                        var q = Vector3.zero;
                        for (int j = 0, x = k - counts[i]; j < counts[i]; j++, x++) if (all[x].boneIndex < pose.Length) q += pose[all[x].boneIndex].MultiplyPoint3x4(plain[i]) * all[x].weight;
                        q /= total;
                        if ((q - flesh.Rest[i]).magnitude > 0.012f * size) flesh.Rest[i] = q;
                    }
                    flesh.Normals[i] = KSTouchShape.Unit(turned);
                    flesh.Belongs[i] = total > 0.001f ? on / total : 0f;
                    flesh.Group[i] = total > 0.001f ? group / total : new Vector4(1f, 0f, 0f, 0f);
                    chain.Locate(flesh.Rest[i], out flesh.S[i], out _, out _);
                }
                var delta = new Vector3[v.Length];
                for (int shape = 0; shape < set.Length; shape++)
                {
                    if (set[shape] < 50f) continue;
                    mesh.GetBlendShapeFrameVertices(shape, mesh.GetBlendShapeFrameCount(shape) - 1, delta, null, null);
                    var where = new List<float>();
                    for (int i = 0; i < v.Length; i++)
                        if (flesh.Belongs[i] > 0.5f && pose[0].MultiplyVector(delta[i]).magnitude > 0.012f * size) where.Add(flesh.S[i]);
                    if (where.Count >= 6) flesh.Hidden[mesh.GetBlendShapeName(shape)] = where;
                }
                return flesh;
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        /// <summary>Points by the cube of space they are in.</summary>
        private sealed class Grid
        {
            private readonly Dictionary<(int, int, int), List<int>> _cells = new Dictionary<(int, int, int), List<int>>();
            private readonly float _size;
            public Grid(float size) { _size = size; }
            private (int, int, int) Cell(Vector3 p) => (Mathf.FloorToInt(p.x / _size), Mathf.FloorToInt(p.y / _size), Mathf.FloorToInt(p.z / _size));
            public void Add(Vector3 p, int i) { var key = Cell(p); if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new List<int>(); list.Add(i); }
            public int Nearest(Vector3[] points, Vector3 p)
            {
                var (x, y, z) = Cell(p);
                int best = -1; float far = float.MaxValue;
                for (int r = 1; r <= 3 && best < 0; r++)
                    for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++) for (int k = -r; k <= r; k++)
                        if (_cells.TryGetValue((x + i, y + j, z + k), out var list))
                            foreach (int c in list) { float d = (points[c] - p).sqrMagnitude; if (d < far) { far = d; best = c; } }
                return best;
            }
        }

        /// <summary>For each direction round the limb, how far down the fabric goes before the part that is on the hand or the
        /// foot. Nothing for a garment that ends above it.</summary>
        private static float[] Holds(float[] s, float[] angle, bool[] mine, float end, float top, float size)
        {
            const int N = Profile.Sectors;
            if (!Enumerable.Range(0, s.Length).Any(i => mine[i] && s[i] > end + 0.01f * size)) return null;
            var most = Enumerable.Repeat(top, N).ToArray();
            for (int i = 0; i < s.Length; i++)
            {
                if (!mine[i] || s[i] >= end - 1e-5f) continue;
                int sec = Mathf.FloorToInt((angle[i] / (2f * Mathf.PI) + 1f) % 1f * N) % N;
                most[sec] = Mathf.Max(most[sec], s[i]);
            }
            for (int k = 0; k < N; k++) if (most[k] < end - 0.12f * size) most[k] = end;          // a direction with hardly any vertex says nothing
            var low = Enumerable.Range(0, N).Select(k => Mathf.Min(most[k], most[(k + 1) % N], most[(k + N - 1) % N])).ToArray();
            return Enumerable.Range(0, N).Select(k => (low[k] * 2f + low[(k + 1) % N] + low[(k + N - 1) % N]) * 0.25f).ToArray();
        }

        /// <summary>A value given for each direction, at any angle.</summary>
        private static float Around(float[] v, float angle)
        {
            float f = ((angle / (2f * Mathf.PI) + 1f) % 1f * v.Length - 0.5f + v.Length) % v.Length;
            int a = (int)f % v.Length;
            return Mathf.Lerp(v[a], v[(a + 1) % v.Length], f - (int)f);
        }

        /// <summary>For each point, the first one that stands at the same place: a mesh is cut along its seams, and the two sides of
        /// a seam are never quite equal.</summary>
        private static int[] Weld(Vector3[] p)
        {
            const float Cell = 1e-4f, Apart = 3e-5f;
            var same = new int[p.Length];
            var seen = new Dictionary<(int, int, int), List<int>>(p.Length);
            for (int i = 0; i < p.Length; i++)
            {
                int x = Mathf.FloorToInt(p[i].x / Cell), y = Mathf.FloorToInt(p[i].y / Cell), z = Mathf.FloorToInt(p[i].z / Cell);
                same[i] = -1;
                for (int a = -1; a <= 1 && same[i] < 0; a++) for (int b = -1; b <= 1 && same[i] < 0; b++) for (int c = -1; c <= 1 && same[i] < 0; c++)
                    if (seen.TryGetValue((x + a, y + b, z + c), out var near)) foreach (int j in near) if ((p[j] - p[i]).sqrMagnitude < Apart * Apart) { same[i] = j; break; }
                if (same[i] >= 0) continue;
                same[i] = i;
                if (!seen.TryGetValue((x, y, z), out var list)) seen[(x, y, z)] = list = new List<int>(1);
                list.Add(i);
            }
            return same;
        }

        /// <summary>The neighbours of each vertex along the faces; <paramref name="same"/> gives the first of the vertices that stand at one place.</summary>
        private static List<int>[] Links(Worn w, bool[] mine, out int[] same)
        {
            same = Weld(w.Rest);
            var links = new List<int>[w.N];
            for (int f = 0; f + 2 < w.Triangles.Length; f += 3)
                for (int c = 0; c < 3; c++)
                {
                    int a = same[w.Triangles[f + c]], b = same[w.Triangles[f + (c + 1) % 3]];
                    if (a == b || !mine[a]) continue;
                    if (links[a] == null) links[a] = new List<int>(6);
                    if (links[b] == null) links[b] = new List<int>(6);
                    if (!links[a].Contains(b)) links[a].Add(b);
                    if (!links[b].Contains(a)) links[b].Add(a);
                }
            return links;
        }

        /// <summary>For the small pieces sewn on the fabric (chains, gems, bows), how high they start along the limb; for the
        /// fabric itself, MaxValue. Nothing when the garment is one piece.</summary>
        private static float[] Hangs(Worn w, bool[] mine, float[] s, List<int>[] links, int[] same, float length)
        {
            var piece = Enumerable.Repeat(-1, w.N).ToArray();
            var from = new List<float>(); var to = new List<float>();
            var stack = new Stack<int>();
            for (int i = 0; i < w.N; i++)
            {
                if (!mine[i] || same[i] != i || piece[i] >= 0 || links[i] == null) continue;
                int id = from.Count; from.Add(float.MaxValue); to.Add(float.MinValue);
                stack.Push(i); piece[i] = id;
                while (stack.Count > 0)
                {
                    int v = stack.Pop();
                    from[id] = Mathf.Min(from[id], s[v]); to[id] = Mathf.Max(to[id], s[v]);
                    foreach (int x in links[v]) if (piece[x] < 0) { piece[x] = id; stack.Push(x); }
                }
            }
            if (from.Count < 2) return null;
            var r = Enumerable.Repeat(float.MaxValue, w.N).ToArray();
            for (int i = 0; i < w.N; i++) { int id = mine[i] ? piece[same[i]] : -1; if (id >= 0 && to[id] - from[id] < length * 0.3f) r[i] = from[id]; }
            return r;
        }

        /// <summary>From where down to its end the fabric hangs round the limb without gripping it: the wide cuff of a sleeve. Nothing
        /// holds it, so it is pushed along instead of bunching. MaxValue for a garment that fits the limb down to its end.</summary>
        private static float Loose(float[] s, float[] above, bool[] mine, float[] hangs, float top, float bottom, float size)
        {
            float step = 0.02f * size;
            int bins = Mathf.CeilToInt((bottom - top) / step);
            if (bins < 4) return float.MaxValue;
            var found = Enumerable.Range(0, bins).Select(_ => new List<float>()).ToArray();
            for (int i = 0; i < s.Length; i++)
                if (mine[i] && s[i] >= top && s[i] < bottom && (hangs == null || hangs[i] == float.MaxValue)) found[Mathf.Min((int)((s[i] - top) / step), bins - 1)].Add(above[i]);
            int from = bins;
            for (int b = bins - 1; b >= 0; b--)
            {
                if (found[b].Count < 4) continue;                       // long faces: no point there says nothing
                found[b].Sort();
                if (found[b][found[b].Count / 2] < 0.022f * size) break;
                from = b;
            }
            if (bottom - (top + from * step) < 0.05f * size) return float.MaxValue;
            // wide fabric gathers too, under the hand: its lower part is what goes along untouched
            return Mathf.Max(top + from * step, top + 0.08f * size, bottom - (bottom - top) * 0.4f);
        }

        /// <summary>Reads the body under one side of a garment, and where its wide cuff starts.</summary>
        private static void FindCuff(Worn w, SkinnedMeshRenderer body, Chain chain, Side side, KSTouchBuilder.Skeleton sk)
        {
            float size = sk.Size; int n = w.N;
            side.Flesh = ReadBody(body, sk, chain);
            side.Profile = Measure(chain, side.Flesh.Rest, side.Flesh.Belongs, size);
            var s = new float[n]; var above = new float[n];
            for (int i = 0; i < n; i++) { chain.Locate(w.Rest[i], out s[i], out float r, out float a); above[i] = r - side.Profile.At(s[i], a); }
            var sorted = Enumerable.Range(0, n).Where(i => side.Mine[i]).Select(i => s[i]).OrderBy(x => x).ToArray();
            if (sorted.Length < 3) return;
            Ends(sorted, out float top, out float bottom);
            var links = Links(w, side.Mine, out var same);
            side.Cuff = Loose(s, above, side.Mine, Hangs(w, side.Mine, s, links, same, Mathf.Max(Mathf.Min(bottom, chain.End) - top, 0.02f * size)), top, bottom, size);
        }

        private static void Ends(float[] sorted, out float top, out float bottom)
        {
            top = sorted[(int)(sorted.Length * 0.02f)]; bottom = sorted[Mathf.Min(sorted.Length - 1, (int)(sorted.Length * 0.98f))];
        }

        private static float[] Even(float[] v, List<int>[] links, int[] same)
        {
            var r = new float[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                if (same[i] != i || links[i] == null) { r[i] = v[i]; continue; }
                float sum = 0f;
                foreach (int j in links[i]) sum += v[j];
                r[i] = v[i] * 0.55f + sum / links[i].Count * 0.45f;
            }
            for (int i = 0; i < v.Length; i++) r[i] = r[same[i]];
            return r;
        }

        /// <summary>
        /// The limb is not round everywhere: what is in the skin comes out of it, straight away from the nearest skin. Looked at
        /// on the corners and in the middle of every face, at each step and half way to the next one, where a straight line
        /// from one to the other would cut through a knee.
        /// </summary>
        private static void Out(Plan plan, Worn w, bool[] mine, float[][] moves, Flesh flesh, Grid grid, float gap, float size, int[] same)
        {
            int K = plan.Steps, n = w.N;
            var faces = new List<(int a, int b, int c)>();
            for (int f = 0; f + 2 < w.Triangles.Length; f += 3)
            {
                int a = w.Triangles[f], b = w.Triangles[f + 1], c = w.Triangles[f + 2];
                if (plan.Moved[a] > 0f || plan.Moved[b] > 0f || plan.Moved[c] > 0f) faces.Add((a, b, c));
            }
            Vector3 Need(Vector3 p)
            {
                int near = grid.Nearest(flesh.Rest, p);
                if (near < 0 || flesh.Normals[near] == Vector3.zero) return Vector3.zero;
                var from = p - flesh.Rest[near];
                float deep = Vector3.Dot(from, flesh.Normals[near]);
                return deep < gap && from.magnitude < 0.06f * size ? flesh.Normals[near] * (gap - deep) : Vector3.zero;
            }
            // looking for the skin takes nearly all the time: every core looks, then the answers are read in order
            Vector3[] here = new Vector3[n], half = new Vector3[n], onFace = new Vector3[faces.Count], halfFace = new Vector3[faces.Count];
            for (int pass = 0; pass < 2; pass++)
            {
                var push = new Vector3[K + 1][];
                for (int k = 0; k <= K; k++) push[k] = new Vector3[n];
                void Add(int k, int v, Vector3 by) { if (k > 0 && moves[k][v] > 0f && by.sqrMagnitude > push[k][same[v]].sqrMagnitude) push[k][same[v]] = by; }
                for (int k = 1; k <= K; k++)
                {
                    var p = plan.Positions[k];
                    var q = k < K ? plan.Positions[k + 1] : null;
                    var move = moves[k];
                    Parallel.For(0, n, i =>
                    {
                        if (move[i] <= 0f || same[i] != i) return;
                        here[i] = Need(p[i]);
                        if (q != null) half[i] = Need((p[i] + q[i]) * 0.5f);
                    });
                    Parallel.For(0, faces.Count, f =>
                    {
                        var (a, b, c) = faces[f];
                        onFace[f] = Need((p[a] + p[b] + p[c]) / 3f);
                        if (q != null) halfFace[f] = Need((p[a] + p[b] + p[c] + q[a] + q[b] + q[c]) / 6f);
                    });
                    for (int i = 0; i < n; i++)
                    {
                        if (moves[k][i] <= 0f || same[i] != i) continue;
                        var by = here[i];
                        if (by != Vector3.zero) Add(k, i, by);
                        if (q == null) continue;
                        by = half[i];
                        if (by != Vector3.zero) { Add(k, i, by); Add(k + 1, i, by); }
                    }
                    for (int f = 0; f < faces.Count; f++)
                    {
                        var (a, b, c) = faces[f];
                        var by = onFace[f];
                        if (by != Vector3.zero) { Add(k, a, by); Add(k, b, by); Add(k, c, by); }
                        if (q == null) continue;
                        by = halfFace[f];
                        if (by != Vector3.zero) { Add(k, a, by); Add(k, b, by); Add(k, c, by); Add(k + 1, a, by); Add(k + 1, b, by); Add(k + 1, c, by); }
                    }
                }
                for (int k = 1; k <= K; k++) for (int i = 0; i < n; i++) plan.Positions[k][i] += push[k][same[i]] * moves[k][i];
            }
        }

        internal static Plan Slide(Worn w, SkinnedMeshRenderer body, Chain chain, Side side, KSClothesSlide.Garment g, KSTouchBuilder.Skeleton sk)
        {
            float size = sk.Size;
            int n = w.N;
            var mine = side.Mine;
            var plan = new Plan { Side = side, Chain = chain };
            if (side.Flesh == null) FindCuff(w, body, chain, side, sk);
            var flesh = side.Flesh; var profile = side.Profile;

            var S = plan.S = new float[n]; var Rad = new float[n]; var Ang = new float[n];
            for (int i = 0; i < n; i++) chain.Locate(w.Rest[i], out S[i], out Rad[i], out Ang[i]);
            var sorted = Enumerable.Range(0, n).Where(i => mine[i]).Select(i => S[i]).OrderBy(x => x).ToArray();
            if (sorted.Length < 3) throw new InvalidOperationException(Say("no face of the mesh is on this limb"));
            Ends(sorted, out float top, out float bottom);
            // the fabric gathers at the wrist or the ankle: what is on the hand or the foot stays there
            float end = chain.End;
            var links = Links(w, mine, out var same);
            var hangs = Hangs(w, mine, S, links, same, Mathf.Max(Mathf.Min(bottom, end) - top, 0.02f * size));
            var rise = new float[n];
            for (int i = 0; i < n; i++) if (mine[i]) rise[i] = Rad[i] - profile.At(S[i], Ang[i]);
            float loose = side.Cuff;
            bool free = loose < float.MaxValue;
            // the foot starts higher in front of the leg than at the heel: the fabric holds on where it starts, all round
            var holds = free ? null : Holds(S, Ang, mine, end, top, size);
            float EndAt(float angle) => holds == null ? end : Around(holds, angle);
            float low = free ? loose : Mathf.Min(bottom, end);
            float length = Mathf.Max(low - top, 0.02f * size);
            // folds are as big as the limb is thick, or as the sleeve is wide
            float thick = Enumerable.Range(0, 8).Average(k => Enumerable.Range(0, 16).Average(a => profile.At(Mathf.Lerp(top, low, (k + 0.5f) / 8f), a * Mathf.PI / 8f)));
            if (free)
            {
                var wide = Enumerable.Range(0, n).Where(i => mine[i] && S[i] > top && S[i] < low && (hangs == null || hangs[i] == float.MaxValue)).Select(i => rise[i]).OrderBy(x => x).ToArray();
                if (wide.Length > 0) thick += Mathf.Max(wide[wide.Length / 2], 0f);
            }
            float scale = Mathf.Clamp(thick / KSSlideCloth.Radius, 0.2f, 3f);
            var cloth = KSSlideCloth.For(g.fabric);
            // it can be pulled until the bunch stands on the wrist or the ankle; a loose cuff, until it is a little over half way down the hand
            float whole = (holds == null ? end : Mathf.Lerp(holds.Min(), end, 0.35f)) - top, room = 0f;
            if (free) whole = Mathf.Min(whole, length + Mathf.Max(end + (chain.Length - end) * 0.55f - bottom, 0f));
            for (int i = 0; i < 40; i++) { float next = whole * (i + 1) / 41f; if (next + Mathf.Max(new KSSlidePull(cloth, scale, next).Length, 0.03f * size) > whole) break; room = next; }
            float distance = room * Mathf.Clamp(g.distance, 0.2f, 1f);
            plan.Top = top; plan.Bottom = bottom; plan.Distance = distance;
            plan.Joint = Enumerable.Range(0, 16).Average(k => profile.At(chain.S[1], k * Mathf.PI / 8f));
            if (room < 0.03f * size) plan.Warnings.Add(Say("it sits at the wrist or the ankle already, there is almost nowhere to slide."));

            foreach (var kv in flesh.Hidden)
            {
                var under = kv.Value.Where(x => x > top).OrderBy(x => x).ToArray();
                if (under.Length < 6 || under[5] > top + distance) continue;
                // just before the edge of the garment gets there: what is still covered stays as the avatar's maker wanted it
                plan.Bare.Add((kv.Key, Mathf.Clamp((under[0] - 0.02f * size - top) / Mathf.Max(distance, 1e-4f), 0.02f, 0.98f)));
            }

            int K = plan.Steps = Mathf.Clamp(g.steps, 3, 12);
            float gapMin = g.gap * 0.001f * size;
            var pulls = Enumerable.Range(0, K + 1).Select(k => new KSSlidePull(cloth, scale, distance * k / K)).ToArray();
            // the fabric turns with the limb: never the same folds on the left and on the right
            float around = chain.Side * 2.4f + (int)chain.Limb * 0.9f;
            float To(float s, int k)
            {
                if (s < top || (s >= low && !free)) return s < top ? s + distance * k / K : s;
                float sum = 0f;
                for (int a = 0; a < 8; a++) sum += pulls[k].At(s - top, low - top, a * Mathf.PI / 4f, free).x;
                return top + sum / 8f;
            }

            plan.Positions = new Vector3[K + 1][];
            plan.Normals = new Vector3[K + 1][];
            plan.Positions[0] = w.Rest; plan.Normals[0] = w.RestNormals;
            var grid = new Grid(0.02f * size);
            for (int i = 0; i < flesh.Rest.Length; i++) if (flesh.Belongs[i] > 0.3f || (flesh.Rest[i] - chain.Points[2]).magnitude < 0.15f * size) grid.Add(flesh.Rest[i], i);
            plan.Moved = new float[n];
            // a wide cuff keeps its own shape, and so does a frill that stands off the sleeve: 1 where it is only carried along
            var asIs = new float[n];
            // the elastic at the top and what is sewn on it: carried as they are too, but they widen with the arm, all together
            var elastic = new float[n];
            float ring = cloth.Hem * scale;
            if (free)
            {
                var stands = new Dictionary<float, List<float>>();
                if (hangs != null) for (int i = 0; i < n; i++) if (hangs[i] < float.MaxValue) { if (!stands.TryGetValue(hangs[i], out var list)) stands[hangs[i]] = list = new List<float>(); list.Add(rise[i]); }
                var off = new HashSet<float>(stands.Where(x => x.Value.Count >= 40 && x.Value.OrderBy(y => y).ElementAt(x.Value.Count / 2) > 0.022f * size).Select(x => x.Key));
                for (int i = 0; i < n; i++)
                {
                    if (!mine[i]) continue;
                    bool piece = hangs != null && hangs[i] < float.MaxValue;
                    float x = Mathf.Clamp01(((piece ? hangs[i] : S[i]) - low) / (0.03f * size) + 1f);
                    asIs[i] = piece && off.Contains(hangs[i]) ? 1f : x * x * (3f - 2f * x);
                    if (piece ? hangs[i] >= top + ring : asIs[i] > 0f) continue;
                    float edge = piece ? 1f : Mathf.Clamp01(1f - (S[i] - top - ring) / (0.02f * size));
                    elastic[i] = edge * edge * (3f - 2f * edge);
                    asIs[i] = Mathf.Max(asIs[i], elastic[i]);
                }
            }
            var moves = new float[K + 1][];
            // how far the fabric is from the skin, without the odd point that stands out: it would travel as a spike
            var calm = new float[n];
            for (int i = 0; i < n; i++) if (mine[i] || (hangs != null && hangs[i] < float.MaxValue)) calm[i] = Rad[i] - profile.At(S[i], Ang[i]);
            var plain = calm;
            for (int pass = 0; pass < 4; pass++) calm = Even(calm, links, same);
            if (hangs != null) for (int i = 0; i < n; i++) if (hangs[i] < float.MaxValue) calm[i] = plain[i];
            // a point added on the border of what stays has to stay too, or a crack opens there
            var stays = new bool[n];
            for (int i = 0; i < n; i++)
            {
                stays[i] = !mine[i] || (!free && S[i] >= Mathf.Min(EndAt(Ang[i]), low));
                if (i >= w.First) { var (a, b) = w.Between[i - w.First]; stays[i] |= stays[a] && stays[b]; }
            }
            for (int k = 1; k <= K; k++)
            {
                var pos = plan.Positions[k] = (Vector3[])w.Rest.Clone();
                var moved = moves[k] = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float here = Mathf.Min(EndAt(Ang[i]), low);
                    if (stays[i]) continue;
                    // what stands above the edge (a scallop, a bow) goes with it
                    float over = Mathf.Min(S[i] - top, 0f);
                    var v = pulls[k].At(S[i] - top - over, here - top, Ang[i] + around, free);
                    if (hangs != null && hangs[i] < float.MaxValue)
                    {
                        // a chain, a bow, a gem: it hangs from its own highest point, as it is, over the folds
                        float from = Mathf.Max(hangs[i] - top, 0f), at = pulls[k].At(from, low - top, 0f, free).x - from + S[i] - top - over;
                        float most = 0f;
                        for (int x = -2; x <= 2; x++) most = Mathf.Max(most, pulls[k].Out(at + x * 0.006f * size, here - top, Ang[i] + around, free));
                        v = new Vector2(at, most);
                    }
                    float s = top + v.x + over;
                    float m = moved[i] = Mathf.Clamp01((Mathf.Abs(s - S[i]) + v.y) / (0.02f * size));
                    plan.Moved[i] = Mathf.Max(plan.Moved[i], m);
                    if (m <= 0f) continue;
                    float above = Mathf.Lerp(Rad[i] - profile.At(S[i], Ang[i]), calm[i], m);
                    float radius = profile.At(s, Ang[i]) + Mathf.Lerp(above, Mathf.Max(above, gapMin), m) + v.y * g.bunching;
                    var left = w.Rest[i] - chain.At(S[i], Ang[i], Rad[i]);        // what the line and the angle do not say, near a joint
                    pos[i] = chain.At(s, Ang[i], Mathf.Max(radius, 0f)) + left * (1f - m);
                    if (asIs[i] <= 0f) continue;
                    var carried = w.Rest[i] + chain.At(s, 0f, 0f) - chain.At(S[i], 0f, 0f);
                    if (elastic[i] > 0f)
                    {
                        float wider = profile.At(top + ring * 0.5f + distance * k / K, Ang[i]) - profile.At(top + ring * 0.5f, Ang[i]);
                        carried += (chain.At(s, Ang[i], 1f) - chain.At(s, 0f, 0f)) * wider * elastic[i];
                    }
                    pos[i] = Vector3.Lerp(pos[i], carried, asIs[i]);
                }
            }
            // fabric packed tight: its rows stay in order, one under the other
            void Relax(float by)
            {
                for (int k = 1; k <= K; k++)
                {
                    var p = plan.Positions[k];
                    var r = (Vector3[])p.Clone();
                    for (int i = 0; i < n; i++)
                    {
                        if (moves[k][i] <= 0f || same[i] != i || links[i] == null || (hangs != null && hangs[i] < float.MaxValue)) continue;
                        // the edge of the garment keeps its line
                        if (S[i] - top < 0.012f * size) continue;
                        var sum = Vector3.zero;
                        foreach (int j in links[i]) sum += p[j];
                        r[i] = Vector3.Lerp(p[i], sum / links[i].Count, by * moves[k][i] * (1f - asIs[i]));
                    }
                    for (int i = 0; i < n; i++) p[i] = moves[k][i] > 0f ? r[same[i]] : p[i];
                }
            }
            // the two sides of a seam go to the same place
            for (int k = 1; k <= K; k++)
                for (int i = 0; i < n; i++)
                    if (same[i] != i) { moves[k][i] = moves[k][same[i]]; plan.Positions[k][i] = plan.Positions[k][same[i]]; }
            for (int i = 0; i < n; i++) if (same[i] != i) plan.Moved[i] = plan.Moved[same[i]];
            // what already has bones of its own down there keeps them
            plan.Share = new float[n];
            plan.Direct = new bool[n];
            for (int i = 0; i < n; i++)
            {
                plan.Share[i] = w.Keep[i] > 0.999f ? 0f : plan.Moved[i] * (1f - w.Keep[i]);
                plan.Direct[i] = free && mine[i] && w.Keep[i] > 0.999f && S[i] >= low;
            }
            plan.Pivot = float.MaxValue;
            for (int i = 0; i < n; i++) if (mine[i] && w.Keep[i] > 0.5f) plan.Pivot = Mathf.Min(plan.Pivot, S[i]);
            Relax(0.5f); Relax(0.5f);
            Out(plan, w, mine, moves, flesh, grid, gapMin, size, same);
            Relax(0.25f);
            for (int k = 1; k <= K; k++)
            {
                var smooth = Smooth(plan.Positions[k], w.Triangles);
                // rows of fabric packed tight share their light: an outline would show between them otherwise
                var even = (Vector3[])smooth.Clone();
                for (int i = 0; i < n; i++)
                {
                    if (moves[k][i] <= 0f || same[i] != i || links[i] == null) continue;
                    var sum = smooth[i] * 2f;
                    foreach (int j in links[i]) sum += smooth[j];
                    sum = KSTouchShape.Unit(sum);
                    if (sum != Vector3.zero) even[i] = sum;
                }
                var normals = plan.Normals[k] = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    var at = KSTouchShape.Unit(Vector3.Lerp(w.RestNormals[i], even[same[i]], moves[k][i] * (1f - asIs[i])));
                    normals[i] = at == Vector3.zero ? w.RestNormals[i] : at;
                }
            }

            // the bands: slices of the garment from its upper edge to the wrist or ankle
            float last = end;
            if (w.Keep.Any(x => x > 0f)) { last = top; for (int i = 0; i < n; i++) if (plan.Share[i] > 0f) last = Mathf.Max(last, S[i]); last = Mathf.Min(last, end); }
            int J = Mathf.Clamp(Mathf.CeilToInt((last - top) / (0.035f * size)) + 1, 3, 16);
            float spacing = Mathf.Max(last - top, 0.02f * size) / (J - 1);
            plan.Slice = new float[n];
            for (int i = 0; i < n; i++) plan.Slice[i] = Mathf.Clamp((S[i] - top) / spacing, 0f, J - 1);
            plan.Sources = new[] { chain.Bones[0].parent, chain.Bones[0], chain.Bones[1], chain.Bones[2] };
            plan.Bands = new Band[J];
            for (int j = 0; j < J; j++)
            {
                float centre = top + j * spacing;
                var band = plan.Bands[j] = new Band { Rest = chain.At(centre, 0f, 0f), Weights = new float[K + 1][] };
                for (int k = 0; k <= K; k++)
                {
                    float s = k == 0 ? centre : To(centre, k);
                    var sum = Vector4.zero; int count = 0;
                    for (float half = spacing * 0.6f; half < spacing * 2.5f && count < 8; half *= 1.6f)
                    {
                        sum = Vector4.zero; count = 0;
                        for (int i = 0; i < flesh.Rest.Length; i++)
                            if (flesh.Belongs[i] > 0.3f && Mathf.Abs(flesh.S[i] - s) < half) { sum += flesh.Group[i]; count++; }
                    }
                    if (count == 0) sum[1 + chain.Segment(s)] = 1f;
                    float total = sum.x + sum.y + sum.z + sum.w;
                    band.Weights[k] = new[] { sum.x / total, sum.y / total, sum.z / total, sum.w / total };
                }
            }

            // the handle: at the upper edge, on the outer side of the limb, pointing along it; it goes down with the garment
            int seg = chain.Segment(top);
            var outward = Outward(chain, sk, top);
            float angle = Mathf.Atan2(Vector3.Dot(outward, chain.B[seg]), Vector3.Dot(outward, chain.N[seg]));
            plan.HandlePath = new Vector3[K + 1];
            plan.HandleAlong = new Vector3[K + 1];
            plan.HandleLower = new float[K + 1];
            float bend = Mathf.Max(plan.Joint, 0.04f * size) * 0.5f;
            for (int k = 0; k <= K; k++)
            {
                float s = Mathf.Min(top + 0.05f * size + plan.Distance * k / K, chain.Length);
                plan.HandlePath[k] = chain.At(s, angle, profile.At(Mathf.Min(s, end), angle) + gapMin + 0.01f * size);
                plan.HandleLower[k] = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(chain.S[1] - bend, chain.S[1] + bend, s));
                plan.HandleAlong[k] = Vector3.Slerp(chain.U[0], chain.U[1], plan.HandleLower[k]).normalized;
            }
            plan.TouchPath = new Vector3[K + 1];
            plan.TouchAlong = new Vector3[K + 1];
            plan.TouchLower = new float[K + 1];
            for (int k = 0; k <= K; k++)
            {
                float s = Mathf.Min(top + plan.Distance * k / K, chain.Length);
                plan.TouchPath[k] = chain.At(s, 0f, 0f);
                plan.TouchLower[k] = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(chain.S[1] - bend, chain.S[1] + bend, s));
                plan.TouchAlong[k] = Vector3.Slerp(chain.U[0], chain.U[1], plan.TouchLower[k]).normalized;
            }
            var near = Enumerable.Range(0, Mathf.Min(w.First, n)).Where(i => mine[i] && S[i] < top + 0.1f * size).Select(i => Rad[i]).OrderBy(x => x).ToArray();
            plan.Reach = Mathf.Clamp(near.Length > 0 ? near[(int)(near.Length * 0.8f)] : 0.05f * size, 0.03f * size, 0.12f * size);
            return plan;
        }

        // ------------------------------------------------------------------ the sliding mesh

        /// <summary>Where the fabric that is not shown is folded: on the axis of the limb, and at the knee or the elbow towards
        /// the side that never folds, for a bent joint pinches the other one.</summary>
        internal static Vector3 Inside(Plan plan, float s)
        {
            var chain = plan.Chain;
            bool leg = chain.Limb == KSClothesSlide.Limb.LeftLeg || chain.Limb == KSClothesSlide.Limb.RightLeg;
            float near = Mathf.Clamp01(1f - Mathf.Abs(s - chain.S[1]) / (plan.Joint * 2.5f));
            return chain.At(s, 0f, 0f) + (leg ? Vector3.forward : Vector3.back) * plan.Joint * 0.45f * near * near * (3f - 2f * near);
        }

        /// <summary>The same for one vertex. On bones that swing, it is folded where they turn: nothing of it comes out of the limb.</summary>
        private static Vector3 Inside(Plan plan, int v, Worn w) => Inside(plan, w.Keep[v] > 0f ? Mathf.Lerp(plan.S[v], Mathf.Min(plan.S[v], plan.Pivot), w.Keep[v]) : plan.S[v]);

        /// <summary>The name of the blend shape of a side at a step.</summary>
        internal static string Shape(Plan plan, int step) => "KS_Slide_" + plan.Side.Suffix + step;
        /// <summary>The shape that swaps the fabric as worn for the fabric that slides.</summary>
        internal static string Swap(Plan plan) => "KS_Slid_" + plan.Side.Suffix;

        /// <summary>
        /// The garment's mesh, its vertices first and unchanged, then a second copy of the parts that move. That copy is folded
        /// on the axis of the limb, inside the body, until the shape <see cref="Swap"/> brings it out and folds the worn part in
        /// its place. It is skinned to the bands and has one blend shape per step. One mesh for one renderer: the avatar's own
        /// toggles, colours and effects act on both. <paramref name="bands"/>[side][j] are the band transforms, at rest.
        /// </summary>
        internal static Mesh Compose(Worn w, IList<Plan> plans, IList<Transform[]> bands, KSTouchBuilder.Skeleton sk, out Transform[] bones)
        {
            int n = w.First;
            var allBones = w.Bones.ToList();
            var binds = w.Binds.ToList();
            var first = new int[plans.Count];
            for (int p = 0; p < plans.Count; p++)
            {
                first[p] = allBones.Count;
                foreach (var t in bands[p]) { allBones.Add(t); binds.Add(t.worldToLocalMatrix * w.MeshToWorld); }
            }
            bones = allBones.ToArray();
            var pose = new Matrix4x4[bones.Length];
            for (int b = 0; b < bones.Length; b++) pose[b] = bones[b] != null ? sk.ToAvatar * bones[b].localToWorldMatrix * binds[b] : sk.ToAvatar * w.MeshToWorld;

            // which faces move, and with which side
            int Mover(int v) { for (int p = 0; p < plans.Count; p++) if (plans[p].Side.Mine[v] && plans[p].Moved[v] > 0f) return p; return -1; }
            var mover = new int[w.N];
            for (int i = 0; i < w.N; i++) mover[i] = Mover(i);
            var source = Enumerable.Range(0, n).ToList();         // new vertex -> the garment's vertex it comes from
            var side = Enumerable.Repeat(-1, n).ToList();         // new vertex -> the side it slides with, -1 for the ones as worn
            var copies = plans.Select(_ => new Dictionary<int, int>()).ToArray();
            var folds = new int[n];                               // the worn vertices that go in when their side slides: side + 1
            var still = new Dictionary<int, int>();
            var parts = new List<List<int>>();
            var mesh0 = w.Mesh;
            int Copy(Dictionary<int, int> map, int v, int of)
            {
                if (map.TryGetValue(v, out int at)) return at;
                map[v] = at = source.Count; source.Add(v); side.Add(of);
                return at;
            }
            // a face moves when any of the points it was cut into does
            var faceMover = new int[mesh0.subMeshCount][];
            for (int sm = 0; sm < mesh0.subMeshCount; sm++)
            {
                var t = KSTouchBuilder.Faces(mesh0, sm);
                var of = faceMover[sm] = Enumerable.Repeat(-1, t.Length / 3).ToArray();
                foreach (var x in w.Fine[sm]) of[x.parent] = Mathf.Max(of[x.parent], mover[x.a], mover[x.b], mover[x.c]);
                // all of it on bones that stay the right ones: the face as worn slides by itself, there is nothing to swap
                for (int f = 0; f < of.Length; f++) if (of[f] >= 0) { var free = plans[of[f]].Direct; if (free[t[f * 3]] && free[t[f * 3 + 1]] && free[t[f * 3 + 2]]) of[f] = -1; }
                for (int f = 0; f < of.Length; f++) if (of[f] >= 0) for (int c = 0; c < 3; c++) folds[t[f * 3 + c]] = of[f] + 1;
            }
            for (int sm = 0; sm < mesh0.subMeshCount; sm++)
            {
                var t = KSTouchBuilder.Faces(mesh0, sm);
                var of = faceMover[sm];
                var all = new List<int>(t.Length * 2);
                // a face that stays needs its own corner where its neighbour goes in
                for (int f = 0; f < of.Length; f++) for (int c = 0; c < 3; c++) { int v = t[f * 3 + c]; all.Add(of[f] < 0 && folds[v] > 0 ? Copy(still, v, -1) : v); }
                foreach (var x in w.Fine[sm])
                {
                    int p = of[x.parent];
                    if (p < 0) continue;
                    all.Add(Copy(copies[p], x.a, p)); all.Add(Copy(copies[p], x.b, p)); all.Add(Copy(copies[p], x.c, p));
                }
                parts.Add(all);
            }
            int total = source.Count;

            // skinning
            var per = new byte[total];
            var list = new List<BoneWeight1>(total * 4);
            var inverse = new Matrix4x4[total];                   // avatar space -> mesh space, for the ones that slide
            var sum = new Dictionary<int, float>();
            for (int v = 0; v < total; v++)
            {
                int i = source[v], p = side[v];
                if (p < 0 || plans[p].Share[i] <= 0f)
                {
                    per[v] = w.Counts[i];
                    for (int j = 0; j < w.Counts[i]; j++) list.Add(w.All[w.Start[i] + j]);
                    inverse[v] = w.Own[i].inverse;
                    continue;
                }
                sum.Clear();
                float share = plans[p].Share[i], own = 0f;
                for (int j = 0; j < w.Counts[i]; j++) own += w.All[w.Start[i] + j].weight;
                if (share < 1f && own > 0f)
                    for (int j = 0; j < w.Counts[i]; j++) { var x = w.All[w.Start[i] + j]; if (x.boneIndex < w.Bones.Count) Put(sum, x.boneIndex, x.weight / own * (1f - share)); }
                int j0 = Mathf.Min((int)plans[p].Slice[i], plans[p].Bands.Length - 2);
                float to = plans[p].Slice[i] - j0;
                Put(sum, first[p] + j0, share * (1f - to));
                Put(sum, first[p] + j0 + 1, share * to);
                var top = Top4(sum);
                per[v] = (byte)top.idx.Length;
                var m = Matrix4x4.zero;
                for (int j = 0; j < top.idx.Length; j++)
                {
                    list.Add(new BoneWeight1 { boneIndex = top.idx[j], weight = top.w[j] });
                    Accumulate(ref m, pose[top.idx[j]], top.w[j]);
                }
                inverse[v] = m.inverse;
            }

            // places: worn, and folded on the axis of the limb
            var vertices = new Vector3[total]; var normals = new Vector3[total];
            var baseVertices = mesh0.vertices;
            var swaps = plans.Select(_ => new Vector3[total]).ToArray();
            var home = new Vector3[total];                         // mesh space, where a sliding vertex is at the start of the slide
            for (int v = 0; v < total; v++)
            {
                int i = source[v], p = side[v];
                vertices[v] = baseVertices[i]; normals[v] = w.BaseNormals[i];
                if (p >= 0)
                {
                    var axis = inverse[v].MultiplyPoint3x4(Inside(plans[p], i, w));
                    home[v] = inverse[v].MultiplyPoint3x4(w.Rest[i]);
                    vertices[v] = axis - (w.Shaped[i] - baseVertices[i]);          // the garment's own shapes add to it
                    normals[v] = KSTouchShape.Unit(inverse[v].MultiplyVector(w.RestNormals[i]));
                    swaps[p][v] = home[v] - axis;
                }
                else if (v < n && folds[i] > 0)
                {
                    var plan = plans[folds[i] - 1];
                    swaps[folds[i] - 1][v] = inverse[v].MultiplyPoint3x4(Inside(plan, i, w)) - w.Shaped[i];
                }
            }

            var mesh = new Mesh { name = mesh0.name, indexFormat = total > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : mesh0.indexFormat };
            mesh.vertices = vertices;
            if (mesh0.normals.Length == w.N) mesh.normals = normals;
            if (mesh0.tangents.Length == w.N) { var t = mesh0.tangents; mesh.tangents = source.Select(i => t[i]).ToArray(); }
            if (mesh0.colors32.Length == w.N && mesh0.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)) { var c = mesh0.colors32; mesh.colors32 = source.Select(i => c[i]).ToArray(); }
            var uv = new List<Vector4>();
            for (int c = 0; c < 8; c++)
            {
                mesh0.GetUVs(c, uv);
                if (uv.Count != w.N) continue;
                int size = mesh0.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0 + c);
                var moved = source.Select(i => uv[i]).ToList();
                if (size <= 2) mesh.SetUVs(c, moved.Select(x => new Vector2(x.x, x.y)).ToList());
                else if (size == 3) mesh.SetUVs(c, moved.Select(x => new Vector3(x.x, x.y, x.z)).ToList());
                else mesh.SetUVs(c, moved);
            }
            mesh.subMeshCount = parts.Count;
            for (int sm = 0; sm < parts.Count; sm++) mesh.SetTriangles(parts[sm], sm, false);
            using (var a = new NativeArray<byte>(per, Allocator.Temp))
            using (var b = new NativeArray<BoneWeight1>(list.ToArray(), Allocator.Temp))
                mesh.SetBoneWeights(a, b);
            mesh.bindposes = binds.ToArray();

            // the garment's own shapes, on both copies and at the same places in the list
            Vector3[] dv = new Vector3[w.N], dn = new Vector3[w.N], dt = new Vector3[w.N];
            for (int shape = 0; shape < mesh0.blendShapeCount; shape++)
                for (int frame = 0; frame < mesh0.GetBlendShapeFrameCount(shape); frame++)
                {
                    mesh0.GetBlendShapeFrameVertices(shape, frame, dv, dn, dt);
                    mesh.AddBlendShapeFrame(mesh0.GetBlendShapeName(shape), mesh0.GetBlendShapeFrameWeight(shape, frame),
                        source.Select(i => dv[i]).ToArray(), source.Select(i => dn[i]).ToArray(), source.Select(i => dt[i]).ToArray());
                }
            for (int p = 0; p < plans.Count; p++)
            {
                mesh.AddBlendShapeFrame(Swap(plans[p]), 100f, swaps[p], null, null);
                for (int k = 1; k <= plans[p].Steps; k++)
                {
                    var delta = new Vector3[total]; var turned = new Vector3[total];
                    for (int v = 0; v < total; v++)
                    {
                        int i = source[v];
                        if (side[v] < 0 && mover[i] == p && plans[p].Direct[i] && (v >= n || folds[i] == 0))
                        {
                            delta[v] = inverse[v].MultiplyPoint3x4(plans[p].Positions[k][i]) - w.Shaped[i];
                            turned[v] = KSTouchShape.Unit(inverse[v].MultiplyVector(plans[p].Normals[k][i])) - normals[v];
                        }
                        if (side[v] != p || plans[p].Moved[i] <= 0f) continue;
                        delta[v] = inverse[v].MultiplyPoint3x4(plans[p].Positions[k][source[v]]) - home[v];
                        turned[v] = KSTouchShape.Unit(inverse[v].MultiplyVector(plans[p].Normals[k][source[v]])) - normals[v];
                    }
                    mesh.AddBlendShapeFrame(Shape(plans[p], k), 100f, delta, turned, null);
                }
            }
            mesh.bounds = mesh0.bounds;
            // Touch & Folds wrote where each vertex is as worn, and how it answers: the copy that slides is not touched and does not
            // fold with a joint it has left; its own folds are in its shape
            if (KSTouchBuilder.Baked.TryGetValue(w.Source, out var channels)) Quiet(mesh, channels, v => v >= n && side[v] >= 0);
            return mesh;
        }

        private static void Quiet(Mesh mesh, KSChannels channels, Func<int, bool> which)
        {
            var uv = new List<Vector4>();
            for (int slot = 3; slot < 8; slot++)
            {
                mesh.GetUVs(channels.Channel[slot], uv);
                if (uv.Count != mesh.vertexCount) continue;
                for (int v = 0; v < uv.Count; v++)
                {
                    if (!which(v)) continue;
                    var x = uv[v];
                    x[channels.Component[slot]] = 0f;
                    uv[v] = x;
                }
                mesh.SetUVs(channels.Channel[slot], uv);
            }
        }

        /// <summary>The same for a saved mesh that Touch &amp; Folds has just written: of the vertices after the garment's own
        /// <paramref name="worn"/> ones, those that a swap brings out are the copy that slides.</summary>
        internal static void Quiet(Mesh mesh, int worn)
        {
            if (!KSTouchBuilder.Baked.TryGetValue(mesh, out var channels)) return;
            var slides = new bool[mesh.vertexCount];
            var delta = new Vector3[mesh.vertexCount];
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                if (!mesh.GetBlendShapeName(s).StartsWith("KS_Slid_", StringComparison.Ordinal)) continue;
                mesh.GetBlendShapeFrameVertices(s, 0, delta, null, null);
                for (int v = worn; v < slides.Length; v++) slides[v] |= delta[v] != Vector3.zero;
            }
            Quiet(mesh, channels, v => slides[v]);
        }

        private static Vector3 Outward(Chain chain, KSTouchBuilder.Skeleton sk, float s)
        {
            int seg = chain.Segment(s);
            var q = chain.At(s, 0f, 0f);
            var away = q - Vector3.Lerp(sk.At(sk.Hips), sk.At(sk.Chest), 0.5f);
            away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = chain.Side == 0 ? Vector3.left : Vector3.right;
            away -= chain.U[seg] * Vector3.Dot(away, chain.U[seg]);
            return away.sqrMagnitude > 1e-6f ? away.normalized : chain.N[seg];
        }

        private static void Accumulate(ref Matrix4x4 sum, Matrix4x4 m, float w)
        {
            for (int i = 0; i < 16; i++) sum[i] += m[i] * w;
        }

        private static void Put(Dictionary<int, float> sum, int bone, float w)
        {
            if (w <= 0f) return;
            sum.TryGetValue(bone, out float v);
            sum[bone] = v + w;
        }

        /// <summary>Smooth normals of a shape, the same at a seam on both sides of it.</summary>
        internal static Vector3[] Smooth(Vector3[] p, int[] triangles)
        {
            var id = new int[p.Length];
            var seen = new Dictionary<(int, int, int), int>(p.Length);
            for (int i = 0; i < p.Length; i++)
            {
                var key = (Mathf.RoundToInt(p[i].x * 20000f), Mathf.RoundToInt(p[i].y * 20000f), Mathf.RoundToInt(p[i].z * 20000f));
                if (!seen.TryGetValue(key, out id[i])) seen[key] = id[i] = seen.Count;
            }
            var sum = new Vector3[seen.Count];
            for (int f = 0; f + 2 < triangles.Length; f += 3)
            {
                int a = triangles[f], b = triangles[f + 1], c = triangles[f + 2];
                var face = Vector3.Cross(p[b] - p[a], p[c] - p[a]);          // its length is twice the area: big faces weigh more
                sum[id[a]] += face; sum[id[b]] += face; sum[id[c]] += face;
            }
            var result = new Vector3[p.Length];
            for (int i = 0; i < p.Length; i++) result[i] = KSTouchShape.Unit(sum[id[i]]);
            return result;
        }

        private static (int[] idx, float[] w) Top4(Dictionary<int, float> sum)
        {
            var top = sum.OrderByDescending(kv => kv.Value).Take(4).ToArray();
            float t = top.Sum(kv => kv.Value);
            return (top.Select(kv => kv.Key).ToArray(), top.Select(kv => kv.Value / Mathf.Max(t, 1e-6f)).ToArray());
        }

        // ------------------------------------------------------------------ what shows at each point of the slide

        /// <summary>From here on the sliding copy is drawn instead of the worn one.</summary>
        internal const float Begin = 0.01f;

        /// <summary>The blend shape weight (0..100) of step <paramref name="step"/> at <paramref name="t"/> (0..1) of a slide in
        /// <paramref name="steps"/> steps: two neighbours share it. The animation the upload builds says exactly this.</summary>
        internal static float Weight(float t, int steps, int step) => 100f * Mathf.Max(0f, 1f - Mathf.Abs(Mathf.Clamp01(t) * steps - step));
    }
}
#endif
