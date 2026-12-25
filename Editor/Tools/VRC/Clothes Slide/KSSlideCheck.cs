#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using KawaiiStudio.VRC.TouchFolds;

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
            if (!sk.Humanoid) { Add("This avatar has no humanoid rig: Clothes Slide needs one.", KawaiiStudioGUI.MessageKind.Error); return lines; }
            if (s.body == null || s.body.sharedMesh == null) { Add("Pick the body mesh.", KawaiiStudioGUI.MessageKind.Warning); return lines; }

            int built = 0, bones = 0, faces = 0;
            foreach (var g in s.garments)
            {
                if (g == null || g.renderer == null) continue;
                if (g.renderer == s.body) { Add($"{g.renderer.name}: this is the body itself.", KawaiiStudioGUI.MessageKind.Error); continue; }
                var sides = KSSlideGeometry.Sides(g.renderer, sk, g.limb, out string why);
                if (sides.Count == 0) { Add($"{g.renderer.name}: {why}.", KawaiiStudioGUI.MessageKind.Error); continue; }
                try
                {
                    var worn = KSSlideGeometry.Read(g.renderer, sk);
                    try
                    {
                        sides = KSSlideGeometry.Keep(worn, sides, g.limb, sk);
                        worn = KSSlideGeometry.Refine(worn, g.renderer, s.body, sides, sk, KSSlideBuilder.Longest * sk.Size);
                        faces += worn.Fine.Sum(x => x.Count);
                        foreach (var side in sides)
                        {
                            var chain = KSSlideGeometry.Build(sk, side.Limb);
                            if (chain == null) throw new InvalidOperationException("the limb could not be read from the rig");
                            var plan = KSSlideGeometry.Slide(worn, s.body, chain, side, g, sk);
                            bones += plan.Bands.Length;
                            string note = $"{g.Key} {side.Suffix}: {side.Limb}, {plan.Steps} steps, slides {plan.Distance * 100f:F0} cm.";
                            Add(plan.Warnings.Count > 0 ? note + " " + string.Join(" ", plan.Warnings) : note,
                                plan.Warnings.Count > 0 ? KawaiiStudioGUI.MessageKind.Warning : KawaiiStudioGUI.MessageKind.Success);
                        }
                    }
                    finally { worn.Dispose(); }
                    built++;
                }
                catch (Exception e) { Add($"{g.renderer.name}: {e.Message}", KawaiiStudioGUI.MessageKind.Error); }
            }
            if (built == 0) { Add("No garment can slide yet. Add a sleeve, a glove, a sock or a stocking.", KawaiiStudioGUI.MessageKind.Warning); return lines; }
            Add($"Cost on the uploaded avatar: no new mesh or material, up to {faces / 1000f:F0}k triangles, {bones} small bones and as many constraints, and one PhysBone per arm or leg.", KawaiiStudioGUI.MessageKind.Info);

            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            int bits = KSSlideBuilder.Cost(descriptor != null ? descriptor.expressionParameters : null) + (s.addMenu ? built : 0);
            Add($"Parameters: {bits} of {VRCExpressionParameters.MAX_PARAMETER_COST} bits. The slide itself costs none; each menu switch costs one.",
                bits <= VRCExpressionParameters.MAX_PARAMETER_COST ? KawaiiStudioGUI.MessageKind.Info : KawaiiStudioGUI.MessageKind.Error);
            var mark = avatar.GetComponent<AntiRip.KSAntiRipMark>();
            if (mark != null && mark.enabled_)
                Add("KS Anti-Rip is on: the two do not work together yet, so this avatar would be uploaded without the slide.", KawaiiStudioGUI.MessageKind.Warning);
            var target = UnityEditor.EditorUserBuildSettings.activeBuildTarget;
            if (target != UnityEditor.BuildTarget.StandaloneWindows64 && target != UnityEditor.BuildTarget.StandaloneWindows)
                Add("This project is set to " + target + ". The slide is only built for PC.", KawaiiStudioGUI.MessageKind.Warning);
            return lines;
        }
    }
}
#endif
