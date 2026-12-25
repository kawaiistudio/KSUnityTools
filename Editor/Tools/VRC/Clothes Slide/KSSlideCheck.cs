#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>The "Check" button: tries each garment and reports, without changing anything.</summary>
    internal static class KSSlideCheck
    {
        internal struct Line { public string Text; public KawaiiStudioGUI.MessageKind Kind; }

        internal static List<Line> Run(GameObject avatar, KSClothesSlide s)
        {
            var lines = new List<Line>();
            void Add(string t, KawaiiStudioGUI.MessageKind k) => lines.Add(new Line { Text = t, Kind = k });
            var sk = KSTouchBuilder.ReadSkeleton(avatar);
            if (!sk.Humanoid) { Add(Say("This avatar has no humanoid rig: Clothes Slide needs one."), KawaiiStudioGUI.MessageKind.Error); return lines; }
            if (s.body == null || s.body.sharedMesh == null) { Add(Say("Pick the body mesh."), KawaiiStudioGUI.MessageKind.Warning); return lines; }

            int built = 0, bones = 0, faces = 0, limbs = 0;
            foreach (var same in s.garments.Where(g => g != null && g.renderer != null).GroupBy(g => g.renderer))
            {
                var renderer = same.Key;
                if (renderer == s.body) { Add(Say("{0}: this is the body itself.", renderer.name), KawaiiStudioGUI.MessageKind.Error); continue; }
                var chosen = KSSlideBuilder.Chosen(same, sk, (g, why) => Add($"{renderer.name}: {why}.", KawaiiStudioGUI.MessageKind.Error));
                if (chosen.Count == 0) continue;
                try
                {
                    var worn = KSSlideGeometry.Read(renderer, sk);
                    try
                    {
                        worn = KSSlideGeometry.Refine(worn, renderer, s.body, chosen.Select(x => x.side).ToList(), sk, KSSlideBuilder.Longest * sk.Size);
                        faces += worn.Fine.Sum(x => x.Count);
                        foreach (var (g, side) in chosen)
                        {
                            var chain = KSSlideGeometry.Build(sk, side.Limb);
                            if (chain == null) throw new InvalidOperationException(Say("the limb could not be read from the rig"));
                            var plan = KSSlideGeometry.Slide(worn, s.body, chain, side, g, sk);
                            bones += plan.Bands.Length;
                            limbs++;
                            string note = Say("{0} {1}: {2} steps, slides {3:F0} cm.", g.Key, side.Suffix, plan.Steps, plan.Distance * 100f);
                            Add(plan.Warnings.Count > 0 ? note + " " + string.Join(" ", plan.Warnings) : note,
                                plan.Warnings.Count > 0 ? KawaiiStudioGUI.MessageKind.Warning : KawaiiStudioGUI.MessageKind.Success);
                        }
                    }
                    finally { worn.Dispose(); }
                    built += chosen.Select(x => x.g).Distinct().Count();
                }
                catch (Exception e) { Add($"{renderer.name}: {e.Message}", KawaiiStudioGUI.MessageKind.Error); }
            }
            if (built == 0) { Add(Say("No garment can slide yet. Add a sleeve, a glove, a sock or a stocking."), KawaiiStudioGUI.MessageKind.Warning); return lines; }
            Add(Say("Cost on the uploaded avatar: no new mesh or material, up to {0:F0}k triangles, {1} small bones and as many constraints, and one PhysBone per arm or leg.", faces / 1000f, bones), KawaiiStudioGUI.MessageKind.Info);

            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            int bits = KSSlideBuilder.Cost(descriptor != null ? descriptor.expressionParameters : null) + (s.addMenu ? built + 1 + limbs * 8 : 0);
            Add(Say("Parameters: {0} of {1} bits. With the menu, each slider costs 8 and each switch 1.", bits, VRCExpressionParameters.MAX_PARAMETER_COST),
                bits <= VRCExpressionParameters.MAX_PARAMETER_COST ? KawaiiStudioGUI.MessageKind.Info : KawaiiStudioGUI.MessageKind.Warning);
            var mark = avatar.GetComponent<AntiRip.KSAntiRipMark>();
            if (mark != null && mark.enabled_)
                Add(Say("KS Anti-Rip is on: the two do not work together yet, so this avatar would be uploaded without the slide."), KawaiiStudioGUI.MessageKind.Warning);
            var target = UnityEditor.EditorUserBuildSettings.activeBuildTarget;
            if (target != UnityEditor.BuildTarget.StandaloneWindows64 && target != UnityEditor.BuildTarget.StandaloneWindows)
                Add(Say("This project is set to {0}. The slide is only built for PC.", target), KawaiiStudioGUI.MessageKind.Warning);
            return lines;
        }
    }
}
#endif
