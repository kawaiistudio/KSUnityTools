#if UNITY_2022_1_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>The garments that slide, as Clothes Folds sees them: they crease by default, set up in its window or not.</summary>
    internal static class KSSlideFolds
    {
        internal static List<KSTouchFolds.Surface> Surfaces(GameObject avatar)
        {
            var list = new List<KSTouchFolds.Surface>();
            var c = avatar.GetComponent<KSClothesSlide>();
            var mark = avatar.GetComponent<AntiRip.KSAntiRipMark>();
            if (c == null || !c.enabledOnUpload || (mark != null && mark.enabled_)) return list;
            foreach (var g in c.garments)
            {
                if (g == null || !g.folds || g.renderer == null || g.renderer == c.body || g.renderer.sharedMesh == null) continue;
                var mats = g.renderer.sharedMaterials;
                var only = g.piece >= 0 ? Slots(g, avatar) : null;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != null && (only == null || only.Contains(i)) && !list.Any(x => x.renderer == g.renderer && x.slot == i) && !KSTouchFoldsWindow.IsHardName(mats[i].name))
                        list.Add(new KSTouchFolds.Surface { renderer = g.renderer, slot = i, material = mats[i], touch = false, folds = true, fabric = g.fabric == KSTouchFolds.Fabric.Custom ? KSTouchFolds.Fabric.Cotton : g.fabric });
            }
            return list;
        }

        // the sub-meshes one piece of an outfit has faces in
        private static HashSet<int> Slots(KSClothesSlide.Garment g, GameObject avatar)
        {
            var slots = new HashSet<int>();
            var side = KSSlideGeometry.Sides(g.renderer, KSTouchBuilder.ReadSkeleton(avatar), g.limb, g.piece, out _).FirstOrDefault();
            if (side == null) return slots;
            var mesh = KSTouchBuilder.Readable(g.renderer.sharedMesh);
            for (int i = 0; i < mesh.subMeshCount; i++) if (KSTouchBuilder.Faces(mesh, i).Any(v => side.Mine[v])) slots.Add(i);
            Object.DestroyImmediate(mesh);
            return slots;
        }
    }
}
#endif
