#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>First guesses for Clothes Slide: which mesh is the body, which meshes are garments that can slide along a limb.</summary>
    internal static class KSSlideGuess
    {
        // tubes around a limb that do not slide: hard, or part of a shoe
        private static readonly string[] Stiff = { "shoe", "shoes", "boot", "boots", "sandal", "sandals", "heel", "heels", "sneaker", "sneakers", "belt", "belts", "chain", "armor", "armour", "bracelet",
            "watch", "ring", "nail", "nails", "cast", "bandage", "wrap", "tattoo", "body", "skin", "fur" };
        private static readonly string[] Skin = { "body", "skin", "face", "head", "kemono" };
        private static readonly string[] Never = { "eye", "hair", "lash", "brow", "tooth", "tongue", "ear", "horn", "tail", "wing", "particle" };

        private static List<string> Words(string name) =>
            System.Text.RegularExpressions.Regex.Split(name.ToLowerInvariant(), @"[^a-z]+").Where(w => w.Length > 1).ToList();

        internal static SkinnedMeshRenderer Body(GameObject avatar)
        {
            var sk = KSTouchBuilder.ReadSkeleton(avatar);
            SkinnedMeshRenderer best = null; float top = 0f;
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                var words = Words(r.name);
                float score = KSTouchShape.Coverage(r, sk) * 6f + (words.Contains("body") ? 3f : words.Any(w => Skin.Contains(w)) ? 1.5f : 0f) + r.sharedMesh.vertexCount / 50000f;
                if (words.Any(w => Never.Contains(w))) score *= 0.3f;
                if (score > top) { top = score; best = r; }
            }
            return best;
        }

        internal static void Garments(KSClothesSlide s)
        {
            var have = new HashSet<SkinnedMeshRenderer>(s.garments.Where(g => g != null && g.renderer != null).Select(g => g.renderer));
            var sk = KSTouchBuilder.ReadSkeleton(s.gameObject);
            foreach (var r in s.gameObject.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r == null || r == s.body || r.sharedMesh == null || have.Contains(r)) continue;
                var words = Words(r.name);
                if (words.Any(w => Never.Contains(w))) continue;
                if (words.Any(w => Stiff.Contains(w))) continue;
                var sides = KSSlideGeometry.Sides(r, sk, KSClothesSlide.Limb.Auto, out _);
                if (sides.Count == 0) continue;
                try
                {
                    using (var worn = KSSlideGeometry.Read(r, sk))
                        if (!sides.Any(side => KSSlideGeometry.Build(sk, side.Limb) is KSSlideGeometry.Chain chain && KSSlideGeometry.IsTube(worn, chain, side, sk))) continue;
                }
                catch (InvalidOperationException) { continue; }
                s.garments.Add(new KSClothesSlide.Garment { renderer = r, limb = KSClothesSlide.Limb.Auto, name = Clean(r.name),
                    fabric = KSTouchFoldsWindow.FabricOf(new[] { r.name }.Concat(r.sharedMaterials.Where(m => m != null).Select(m => m.name)).ToArray()) });
                have.Add(r);
            }
        }

        private static string Clean(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in name) if (c < 128 && char.IsLetterOrDigit(c)) sb.Append(c);
            var r = sb.ToString();
            return r.Length > 0 ? r.Substring(0, Mathf.Min(r.Length, 16)) : "Garment";
        }
    }
}
#endif
