#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// Everything on the avatar that can slide, all its outfits included: one part per arm or leg, painted over the avatar in
    /// the Scene view, where a click chooses it.
    /// </summary>
    internal sealed class KSSlideScan : IDisposable
    {
        internal enum Kind { Sleeve, Glove, Stocking, Sock }

        internal sealed class Part
        {
            public SkinnedMeshRenderer Renderer;
            public KSClothesSlide.Limb Limb;
            public int Piece = -1;                  // see KSClothesSlide.Garment.piece
            public Kind Kind;
            public bool Suggested;                  // chosen by itself on a new avatar
            public Color Color;
            public Mesh Shape;                      // its faces, in the avatar's space
            public Vector3 Centre;
            internal Vector3[] Points; internal int[] Faces;        // the same, kept for the clicks
            public bool Left => Limb == KSClothesSlide.Limb.LeftArm || Limb == KSClothesSlide.Limb.LeftLeg;
            public bool Worn => Renderer != null && Renderer.enabled && Renderer.gameObject.activeInHierarchy;
        }

        internal readonly List<Part> Parts = new List<Part>();
        internal Part Hovered;
        internal Renderer Focus;                // "See": an outfit that is off, shown over the avatar
        private readonly Transform _avatar;
        private static Material _paint;

        internal KSSlideScan(GameObject avatar, SkinnedMeshRenderer body)
        {
            _avatar = avatar.transform;
            var sk = KSTouchBuilder.ReadSkeleton(avatar);
            if (!sk.Humanoid) return;
            var toLocal = _avatar.worldToLocalMatrix * sk.ToAvatar.inverse;
            int hue = 0;
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r == null || r == body || r.sharedMesh == null || KSSlideGuess.IsNever(r.name) || Stripped(r.transform)) continue;
                try
                {
                    var sides = KSSlideGeometry.Sides(r, sk, KSClothesSlide.Limb.Auto, out _);
                    using (var w = KSSlideGeometry.Read(r, sk))
                    {
                        var tubes = sides.Where(x => KSSlideGeometry.Build(sk, x.Limb) is KSSlideGeometry.Chain c && KSSlideGeometry.IsTube(w, c, x, sk)).ToList();
                        bool likely = !KSSlideGuess.IsStiff(r.name);
                        if (tubes.Count > 0)
                        {
                            var color = Color.HSVToRGB(hue++ * 0.381f % 1f, 0.75f, 1f);
                            foreach (var side in tubes) Add(r, side, -1, likely, color, w, sk, toLocal);
                        }
                        else
                        {
                            // one mesh for the whole outfit: the pieces of it that are on an arm or a leg only
                            var pieces = KSSlidePieces.Find(r, sk);
                            // the left and the right one of a pair have the same colour
                            for (int side = 0; side < 2; side++)
                                for (int arm = 0; arm < 2; arm++)
                                {
                                    var here = pieces.Where(x => x.Limb == (arm == 1 ? side == 0 ? KSClothesSlide.Limb.LeftArm : KSClothesSlide.Limb.RightArm : side == 0 ? KSClothesSlide.Limb.LeftLeg : KSClothesSlide.Limb.RightLeg)).ToList();
                                    for (int i = 0; i < here.Count; i++)
                                        Add(r, new KSSlideGeometry.Side { Limb = here[i].Limb, Mine = here[i].Mine }, here[i].First, likely, Color.HSVToRGB((hue + arm + i * 2) * 0.381f % 1f, 0.75f, 1f), w, sk, toLocal);
                                }
                            if (pieces.Count > 0) hue += pieces.Count + 1;
                        }
                    }
                }
                catch (InvalidOperationException) { }           // no skin: it is not worn on a limb
            }
        }

        private static bool Stripped(Transform t) { for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true; return false; }

        private void Add(SkinnedMeshRenderer r, KSSlideGeometry.Side side, int piece, bool likely, Color color, KSSlideGeometry.Worn w, KSTouchBuilder.Skeleton sk, Matrix4x4 toLocal)
        {
            var part = new Part { Renderer = r, Limb = side.Limb, Piece = piece, Suggested = likely, Color = color };
            var chain = KSSlideGeometry.Build(sk, side.Limb);
            var map = new Dictionary<int, int>();
            var faces = new List<int>(); var points = new List<Vector3>(); var normals = new List<Vector3>();
            float hand = 0f, all = 0f, top = float.MaxValue;
            for (int f = 0; f + 2 < w.Triangles.Length; f += 3)
            {
                if (!side.Mine[w.Triangles[f]] || !side.Mine[w.Triangles[f + 1]] || !side.Mine[w.Triangles[f + 2]]) continue;
                for (int c = 0; c < 3; c++)
                {
                    int v = w.Triangles[f + c];
                    if (!map.TryGetValue(v, out int at))
                    {
                        map[v] = at = points.Count;
                        // a hair above the fabric
                        points.Add(toLocal.MultiplyPoint3x4(w.Rest[v] + w.RestNormals[v] * 0.0015f * sk.Size));
                        normals.Add(toLocal.MultiplyVector(w.RestNormals[v]));
                        chain.Locate(w.Rest[v], out float s, out _, out _);
                        top = Mathf.Min(top, s);
                        for (int j = 0; j < w.Counts[v]; j++)
                        {
                            var x = w.All[w.Start[v] + j];
                            all += x.weight;
                            if (x.boneIndex < w.Bones.Count && w.Bones[x.boneIndex] != null && KSSlideRig.Of(sk).Regions.TryGetValue(w.Bones[x.boneIndex], out var g) && g.region == KSTouchBuilder.Region.Hand) hand += x.weight;
                        }
                    }
                    faces.Add(at);
                }
            }
            if (points.Count == 0) return;
            bool arm = side.Limb == KSClothesSlide.Limb.LeftArm || side.Limb == KSClothesSlide.Limb.RightArm;
            part.Kind = arm ? hand > all * 0.15f ? Kind.Glove : Kind.Sleeve : top < chain.S[1] - 0.05f * sk.Size ? Kind.Stocking : Kind.Sock;
            part.Shape = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            part.Shape.SetVertices(points); part.Shape.SetNormals(normals); part.Shape.SetTriangles(faces, 0);
            part.Centre = part.Shape.bounds.center;
            Parts.Add(part);
        }

        // ------------------------------------------------------------------ what is chosen

        private static KSClothesSlide.Garment Of(KSClothesSlide s, Part p) =>
            s.garments.FirstOrDefault(g => g != null && g.renderer == p.Renderer && g.piece == p.Piece && (p.Piece >= 0 || g.limb == KSClothesSlide.Limb.Auto || g.limb == p.Limb));

        internal static bool IsOn(KSClothesSlide s, Part p) => Of(s, p) != null;

        /// <summary>Chooses a part or not. The two sides of one mesh are one garment, with one switch in the menu.</summary>
        internal void Set(KSClothesSlide s, Part p, bool on)
        {
            var mine = Of(s, p);
            if (mine != null == on) return;
            var others = p.Piece >= 0 ? new List<Part>() : Parts.Where(x => x != p && x.Renderer == p.Renderer && x.Piece == p.Piece).ToList();
            if (on)
            {
                var pair = others.Count == 1 ? Of(s, others[0]) : null;
                if (pair != null) { pair.limb = KSClothesSlide.Limb.Auto; return; }
                s.garments.Add(new KSClothesSlide.Garment
                {
                    renderer = p.Renderer, piece = p.Piece, limb = p.Piece >= 0 || others.Count > 0 ? p.Limb : KSClothesSlide.Limb.Auto,
                    name = p.Renderer.name.Replace('_', ' ').Trim() + (p.Piece >= 0 ? " " + p.Kind.ToString().ToLowerInvariant() + (p.Left ? " L" : " R") : ""), fabric = KSSlideGuess.Fabric(p.Renderer)
                });
            }
            else if (mine.limb == KSClothesSlide.Limb.Auto && others.Count == 1) mine.limb = others[0].Limb;
            else s.garments.Remove(mine);
        }

        // ------------------------------------------------------------------ on the avatar

        /// <summary>What is worn. An outfit that is off would only be in the way: it shows when it is pointed at in the list.</summary>
        internal bool Shows(Part p) => p.Shape != null && p.Renderer != null && (p.Worn || p == Hovered || p.Renderer == Focus || !Parts.Any(x => x.Worn));

        /// <summary>Paints the parts: the chosen ones strongly, the other ones faintly.</summary>
        internal void Paint(Func<Part, bool> on)
        {
            if (_avatar == null) return;
            if (_paint == null)
            {
                _paint = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                _paint.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _paint.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _paint.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Back);
                _paint.SetInt("_ZWrite", 0);
                _paint.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
            }
            foreach (var p in Parts)
            {
                if (!Shows(p)) continue;
                float strength = on(p) ? 0.62f : 0.2f;
                if (p == Hovered) strength = Mathf.Min(1f, strength + 0.25f);
                _paint.SetColor("_Color", new Color(p.Color.r, p.Color.g, p.Color.b, strength));
                _paint.SetPass(0);
                Graphics.DrawMeshNow(p.Shape, _avatar.localToWorldMatrix);
            }
        }

        /// <summary>The part under the mouse.</summary>
        internal Part Under(Ray world)
        {
            if (_avatar == null) return null;
            var m = _avatar.worldToLocalMatrix;
            var ray = new Ray(m.MultiplyPoint3x4(world.origin), m.MultiplyVector(world.direction));
            Part best = null; float near = float.MaxValue;
            foreach (var p in Parts)
            {
                if (!Shows(p) || !p.Shape.bounds.IntersectRay(ray)) continue;
                if (p.Points == null) { p.Points = p.Shape.vertices; p.Faces = p.Shape.triangles; }
                var v = p.Points; var t = p.Faces;
                for (int f = 0; f + 2 < t.Length; f += 3) if (Hit(ray, v[t[f]], v[t[f + 1]], v[t[f + 2]], out float d) && d < near) { near = d; best = p; }
            }
            return best;
        }

        private static bool Hit(Ray ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0f;
            Vector3 ab = b - a, ac = c - a, p = Vector3.Cross(ray.direction, ac);
            float det = Vector3.Dot(ab, p);
            if (Mathf.Abs(det) < 1e-12f) return false;
            var s = ray.origin - a;
            float u = Vector3.Dot(s, p) / det;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, ab);
            float v = Vector3.Dot(ray.direction, q) / det;
            if (v < 0f || u + v > 1f) return false;
            distance = Vector3.Dot(ac, q) / det;
            return distance > 0f;
        }

        internal Vector3 At(Part p) => _avatar.TransformPoint(p.Centre);
        internal Bounds Box(Part p) => new Bounds(At(p), _avatar.TransformVector(p.Shape.bounds.size * 1.4f));

        public void Dispose()
        {
            foreach (var p in Parts) if (p.Shape != null) UnityEngine.Object.DestroyImmediate(p.Shape);
            Parts.Clear();
        }
    }
}
#endif
