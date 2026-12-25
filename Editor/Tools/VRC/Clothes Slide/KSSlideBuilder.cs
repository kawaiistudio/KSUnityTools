#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using PB = global::VRC.Dynamics.VRCPhysBoneBase;
using ConstraintSource = global::VRC.Dynamics.VRCConstraintSource;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    internal sealed class KSSlideReport
    {
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Built = new List<string>();
        public readonly List<Item> Items = new List<Item>();
        public readonly List<Bare> Skin = new List<Bare>();
        public int Bands, ParameterBits;

        /// <summary>A shape of the body that takes away the skin under the clothes. It lets go while the skin shows.</summary>
        internal sealed class Bare
        {
            public SkinnedMeshRenderer Body;
            public string Shape;
            public float Worn;
            public readonly List<(Item item, Side side, float from)> When = new List<(Item, Side, float)>();
        }

        internal sealed class Item
        {
            public string Key;
            public SkinnedMeshRenderer Renderer;
            public bool Folds;                  // its materials are Clothes Folds copies
            public readonly List<Side> Sides = new List<Side>();
        }

        internal sealed class Side
        {
            public string Key, Parameter;
            public string Garment, Label;       // the menu switch it goes with, and its name there: a pair has one
            public string Switch => "KS_SlideOn_" + Garment;
            public KSSlideGeometry.Plan Plan;
            public VRCPhysBone Handle;
            public Transform[] Bands;
            public Transform[][] Anchors;       // per band, the places on the bones it follows
            public int[][] Used;                // per band, which of the plan's sources each anchor is
            public float Shown;                 // where the preview has it, 0..1
            public readonly List<Bare> Skin = new List<Bare>();
        }
    }

    /// <summary>
    /// Puts Clothes Slide on an avatar: the throwaway copy the VRChat SDK uploads. Each garment keeps its renderer and, as long
    /// as nobody pulls it, its exact look. A second copy of its fabric waits in the same mesh and takes over while it is
    /// pulled: blend shapes made by <see cref="KSSlideGeometry"/> carry it down, small bones follow the thigh then the shin. An
    /// FX layer reads the grabbed handle. The avatar in the scene, its controller, its menu and its parameters are only read.
    /// </summary>
    internal static class KSSlideBuilder
    {
        internal const string Folder = "Assets/Kawaii Studio/Generated/Clothes Slide";
        /// <summary>The longest edge of the fabric that slides, metres, for someone 1.6 m tall: enough points to draw soft folds.</summary>
        internal const float Longest = 0.0135f;

        internal static KSSlideReport Apply(GameObject avatar, KSClothesSlide s, Action<UnityEngine.Object> keep, string buildFolder)
        {
            var report = new KSSlideReport();
            var sk = KSTouchBuilder.ReadSkeleton(avatar);
            if (!sk.Humanoid) { report.Warnings.Add(Say("This avatar has no humanoid rig: Clothes Slide needs one.")); return report; }
            var body = s.body;
            if (body == null || body.sharedMesh == null) { report.Warnings.Add(Say("No body mesh: nothing to slide along.")); return report; }

            var usedKeys = new HashSet<string>();
            // an outfit in one mesh can have several garments: they are built together
            foreach (var same in s.garments.Where(g => g != null && g.renderer != null && g.renderer != body && g.renderer.transform.IsChildOf(avatar.transform)).GroupBy(g => g.renderer).ToList())
            {
                var chosen = Chosen(same, sk, (g, why) => report.Warnings.Add(Say("{0}: left as it is, {1}.", g.renderer.name, why)));
                if (chosen.Count == 0) continue;
                var keys = chosen.Select(x => x.g).Distinct().ToDictionary(g => g, g => Unique(g.Key, usedKeys));
                try { Build(avatar, body, same.Key, chosen, keys, sk, keep, report); }
                catch (Exception e) { report.Warnings.Add($"{same.Key.name}: {e.Message}"); Debug.LogException(e); }
            }
            if (report.Items.Count == 0) return report;

            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            var fx = Fx(descriptor, buildFolder, report);
            if (fx != null) Animate(avatar, descriptor, fx, s.addMenu, keep, report);
            return report;
        }

        /// <summary>What slides on one mesh: the sides of each garment that names it, none of them twice.</summary>
        internal static List<(KSClothesSlide.Garment g, KSSlideGeometry.Side side)> Chosen(IEnumerable<KSClothesSlide.Garment> same, KSTouchBuilder.Skeleton sk, Action<KSClothesSlide.Garment, string> refused)
        {
            var all = new List<(KSClothesSlide.Garment g, KSSlideGeometry.Side side)>();
            foreach (var g in same)
            {
                var sides = KSSlideGeometry.Sides(g.renderer, sk, g.limb, g.piece, out string why);
                if (sides.Count == 0) { refused(g, why); continue; }
                if (sides.Count > 1) using (var worn = KSSlideGeometry.Read(g.renderer, sk)) sides = KSSlideGeometry.Keep(worn, sides, g.limb, sk);
                foreach (var side in sides)
                {
                    if (all.Any(x => x.side.Limb == side.Limb && Enumerable.Range(0, side.Mine.Length).Any(v => side.Mine[v] && x.side.Mine[v]))) { refused(g, "it is in the list twice"); continue; }
                    all.Add((g, side));
                }
            }
            return all;
        }

        private static void Build(GameObject avatar, SkinnedMeshRenderer body, SkinnedMeshRenderer renderer, List<(KSClothesSlide.Garment g, KSSlideGeometry.Side side)> chosen,
                                  Dictionary<KSClothesSlide.Garment, string> keys, KSTouchBuilder.Skeleton sk, Action<UnityEngine.Object> keep, KSSlideReport report)
        {
            var worn = KSSlideGeometry.Read(renderer, sk);
            try
            {
                worn = KSSlideGeometry.Refine(worn, renderer, body, chosen.Select(x => x.side).ToList(), sk, Longest * sk.Size);
                var plans = new List<KSSlideGeometry.Plan>();
                var of = new Dictionary<KSSlideGeometry.Plan, (KSClothesSlide.Garment g, string key)>();
                var names = new HashSet<string>();
                foreach (var (g, side) in chosen)
                {
                    var chain = KSSlideGeometry.Build(sk, side.Limb);
                    if (chain == null) { report.Warnings.Add(Say("{0}: the arm or the leg could not be read from the rig.", renderer.name)); continue; }
                    var plan = KSSlideGeometry.Slide(worn, body, chain, side, g, sk);
                    of[plan] = (g, keys[g] + side.Suffix);
                    // the shapes of two garments in one mesh have names of their own
                    string name = side.Suffix; int no = 2;
                    while (!names.Add(side.Suffix)) side.Suffix = name + "_" + no++ + "_";
                    plans.Add(plan);
                }
                if (plans.Count == 0) return;

                var item = new KSSlideReport.Item { Key = keys[of[plans[0]].g], Renderer = renderer };
                var toWorld = sk.ToAvatar.inverse;
                foreach (var plan in plans)
                {
                    var side = new KSSlideReport.Side { Key = of[plan].key, Garment = keys[of[plan].g], Label = of[plan].g.Key, Plan = plan };
                    side.Parameter = "KS_H_" + side.Key;
                    Bands(avatar, side, toWorld);
                    item.Sides.Add(side);
                    report.Bands += plan.Bands.Length;
                    foreach (var (shape, from) in plan.Bare)
                    {
                        var bare = report.Skin.FirstOrDefault(x => x.Shape == shape);
                        if (bare == null) report.Skin.Add(bare = new KSSlideReport.Bare { Body = body, Shape = shape, Worn = body.GetBlendShapeWeight(body.sharedMesh.GetBlendShapeIndex(shape)) });
                        bare.When.Add((item, side, from));
                        side.Skin.Add(bare);
                    }
                    foreach (string w in plan.Warnings) report.Warnings.Add($"{renderer.name}: {w}");
                }

                var mesh = KSSlideGeometry.Compose(worn, plans, item.Sides.Select(x => x.Bands).ToList(), sk, out var bones);
                keep(mesh);
                item.Folds = KSTouchBuilder.Baked.TryGetValue(renderer.sharedMesh, out _);
                item.Renderer.sharedMesh = mesh;
                item.Renderer.bones = bones;

                foreach (var side in item.Sides)
                {
                    side.Handle = Handle(avatar, item.Renderer.transform, side.Plan, of[side.Plan].g, side.Key, sk);
                    side.Handle.parameter = side.Parameter;
                    report.Built.Add($"{side.Key}: {side.Plan.Chain.Limb}, {side.Plan.Steps} steps, {side.Plan.Distance * 100f:F0} cm");
                }
                report.Items.Add(item);
            }
            finally { worn.Dispose(); }
        }

        // ------------------------------------------------------------------ bones, renderer and handle

        /// <summary>The small bones of one side. Each follows places marked on the trunk, the two bones of the limb and its end:
        /// no offset to compute, whatever the rig's scales and rotations are.</summary>
        private static void Bands(GameObject avatar, KSSlideReport.Side side, Matrix4x4 toWorld)
        {
            var plan = side.Plan;
            int J = plan.Bands.Length;
            side.Bands = new Transform[J];
            side.Anchors = new Transform[J][];
            side.Used = new int[J][];
            for (int j = 0; j < J; j++)
            {
                var data = plan.Bands[j];
                var at = toWorld.MultiplyPoint3x4(data.Rest);
                var band = KSTouchBuilder.Anchor(avatar.transform, avatar.transform, $"KS Slide Band {side.Key} {j}");
                band.position = at;
                var used = Enumerable.Range(0, 4).Where(x => plan.Sources[x] != null && data.Weights.Any(w => w[x] > 0.005f)).ToArray();
                if (used.Length == 0) used = new[] { 1 };
                var constraint = band.gameObject.AddComponent<VRCParentConstraint>();
                var anchors = new Transform[used.Length];
                for (int a = 0; a < used.Length; a++)
                {
                    anchors[a] = KSTouchBuilder.Anchor(plan.Sources[used[a]], avatar.transform, $"KS Slide Mark {side.Key} {j}");
                    anchors[a].position = at;
                    constraint.Sources.Add(new ConstraintSource(anchors[a], data.Weights[0][used[a]], Vector3.zero, Vector3.zero));
                }
                constraint.IsActive = true;
                constraint.Locked = true;
                side.Bands[j] = band; side.Anchors[j] = anchors; side.Used[j] = used;
            }
        }

        /// <summary>Where the bands of a side stand at <paramref name="t"/> of the slide: what VRChat's constraints do in game,
        /// for the preview and the tests.</summary>
        internal static void Solve(KSSlideReport.Side side, float t)
        {
            var plan = side.Plan;
            float x = Mathf.Clamp01(t) * plan.Steps;
            int k = Mathf.Min((int)x, plan.Steps - 1);
            float f = x - k;
            for (int j = 0; j < side.Bands.Length; j++)
            {
                var w = plan.Bands[j].Weights;
                Place(side.Bands[j], side.Anchors[j], side.Used[j].Select(source => Mathf.Lerp(w[k][source], w[k + 1][source], f)).ToArray());
            }
        }

        /// <summary>A guide bone between what it follows, by weight.</summary>
        internal static void Place(Transform band, IReadOnlyList<Transform> anchors, IReadOnlyList<float> weights)
        {
            var position = Vector3.zero;
            var turn = Vector4.zero;
            var first = anchors[0].rotation;
            float total = 0f;
            for (int a = 0; a < anchors.Count; a++)
            {
                var q = anchors[a].rotation;
                float sign = Quaternion.Dot(q, first) < 0f ? -weights[a] : weights[a];
                position += anchors[a].position * weights[a];
                turn += new Vector4(q.x, q.y, q.z, q.w) * sign;
                total += weights[a];
            }
            if (total <= 0f) return;
            turn.Normalize();
            band.SetPositionAndRotation(position / total, new Quaternion(turn.x, turn.y, turn.z, turn.w));
        }

        /// <summary>One side at <paramref name="t"/> (0..1) of the slide: what the animator and the constraints do in game.</summary>
        internal static void Show(KSSlideReport.Item item, KSSlideReport.Side side, float t)
        {
            var r = item.Renderer;
            int swap = r.sharedMesh.GetBlendShapeIndex(KSSlideGeometry.Swap(side.Plan));
            r.SetBlendShapeWeight(swap, t >= KSSlideGeometry.Begin ? 100f : 0f);
            for (int k = 1; k <= side.Plan.Steps; k++) r.SetBlendShapeWeight(swap + k, KSSlideGeometry.Weight(t, side.Plan.Steps, k));
            Solve(side, t);
            side.Shown = t;
            // the skin a garment has uncovered is there
            foreach (var bare in side.Skin)
                bare.Body.SetBlendShapeWeight(bare.Body.sharedMesh.GetBlendShapeIndex(bare.Shape), bare.When.Any(x => x.side.Shown > x.from) ? 0f : bare.Worn);
        }

        /// <summary>What the hand grabs. It lives under the garment, so a garment that is switched off cannot be grabbed, and it
        /// follows a mark on the limb.</summary>
        private static VRCPhysBone Handle(GameObject avatar, Transform garment, KSSlideGeometry.Plan plan, KSClothesSlide.Garment g, string key, KSTouchBuilder.Skeleton sk)
        {
            var toWorld = sk.ToAvatar.inverse;
            float size = sk.Size;
            var mark = KSTouchBuilder.Anchor(plan.HandleBone, avatar.transform, "KS Slide Handle Mark " + key);
            mark.position = toWorld.MultiplyPoint3x4(plan.HandleRest);
            var carrier = KSTouchBuilder.Anchor(garment, avatar.transform, "KS Slide Handle Root " + key);
            carrier.position = mark.position;
            var follow = carrier.gameObject.AddComponent<VRCParentConstraint>();
            follow.Sources.Add(new ConstraintSource(mark, 1f, Vector3.zero, Vector3.zero));
            follow.IsActive = true;
            follow.Locked = true;
            var root = new GameObject("KS Slide Handle " + key).transform;
            root.SetParent(carrier, false);
            float length = 0.05f * size;
            var tip = new GameObject("Tip").transform;
            tip.SetParent(root, false);
            tip.position = toWorld.MultiplyPoint3x4(plan.HandleRest + plan.HandleAlong * length);

            var pb = root.gameObject.AddComponent<VRCPhysBone>();
            pb.rootTransform = root;
            pb.integrationType = PB.IntegrationType.Simplified;
            pb.pull = 0.8f; pb.spring = 0f; pb.stiffness = 0.2f; pb.gravity = 0f;
            pb.immobileType = PB.ImmobileType.World; pb.immobile = 1f;
            pb.limitType = PB.LimitType.None;
            pb.radius = 0.04f * size;
            pb.allowCollision = PB.AdvancedBool.False;
            // the filters below only count with "Other": with "True" everyone may
            pb.allowGrabbing = g.others ? PB.AdvancedBool.True : PB.AdvancedBool.Other;
            pb.allowPosing = !g.staysInPlace ? PB.AdvancedBool.False : pb.allowGrabbing;
            // from the component's own: a filter made empty lets no kind of content in, the wearer's hands included
            var who = pb.grabFilter;
            who.allowSelf = true;
            who.allowOthers = g.others;
            pb.grabFilter = pb.poseFilter = who;
            pb.grabMovement = 1f;
            pb.snapToHand = false;
            // stretch reaches 1 when the hand has gone the whole way along the limb
            pb.maxStretch = Mathf.Clamp(plan.Distance / length, 0.5f, 60f);
            pb.maxSquish = 0f;
            pb.isAnimated = false;
            pb.resetWhenDisabled = true;
            return pb;
        }

        // ------------------------------------------------------------------ the FX controller

        /// <summary>A copy of the avatar's FX controller in the build folder: the one in the project is never written.</summary>
        private static AnimatorController Fx(VRCAvatarDescriptor descriptor, string folder, KSSlideReport report)
        {
            if (descriptor == null) { report.Warnings.Add(Say("No avatar descriptor: the slide meshes are built, but nothing drives them.")); return null; }
            var layers = descriptor.baseAnimationLayers;
            int index = layers == null ? -1 : Array.FindIndex(layers, l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            if (index < 0) { report.Warnings.Add(Say("This avatar has no FX playable layer: open its descriptor once, then try again.")); return null; }
            var mine = !layers[index].isDefault ? layers[index].animatorController : null;
            if (mine != null && !(mine is AnimatorController)) { report.Warnings.Add(Say("The avatar's FX is an override controller, which cannot take more layers: nothing drives the slide.")); return null; }

            KawaiiStudioPaths.EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/Clothes Slide FX.controller");
            AnimatorController fx;
            string source = mine != null ? AssetDatabase.GetAssetPath(mine) : "";
            if (source.Length > 0 && AssetDatabase.IsMainAsset(mine) && AssetDatabase.CopyAsset(source, path))
                fx = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            else if (mine != null)
            {
                fx = (AnimatorController)UnityEngine.Object.Instantiate(mine);
                fx.name = mine.name;
                AssetDatabase.CreateAsset(fx, path);
            }
            else
            {
                fx = AnimatorController.CreateAnimatorControllerAtPath(path);
                fx.AddLayer("Base Layer");
            }
            layers[index].animatorController = fx;
            layers[index].isDefault = false;
            layers[index].isEnabled = true;
            descriptor.customizeAnimationLayers = true;
            descriptor.baseAnimationLayers = layers;
            EditorUtility.SetDirty(descriptor);
            return fx;
        }

        private static void Animate(GameObject avatar, VRCAvatarDescriptor descriptor, AnimatorController fx, bool addMenu, Action<UnityEngine.Object> keep, KSSlideReport report)
        {
            bool writeDefaults = WriteDefaults(fx);
            var parameters = addMenu ? CopyParameters(descriptor, keep) : null;
            var menu = addMenu ? SubMenu("Clothes Slide", keep) : null;
            var page = menu;
            var garments = report.Items.SelectMany(item => item.Sides.GroupBy(side => side.Garment).Select(pair => (item, pair))).ToList();
            int left = garments.Count;
            foreach (var (item, pair) in garments)
            {
                string on = null;
                if (menu != null)
                {
                    on = pair.First().Switch;
                    AddBool(fx, on, true);
                    AddExprBool(parameters, on);
                    // eight to a page: the last place of a full page leads to the next one
                    if (page.controls.Count == VRCExpressionsMenu.MAX_CONTROLS - 1 && left > 1)
                    {
                        var next = SubMenu("Clothes Slide more", keep);
                        page.controls.Add(new VRCExpressionsMenu.Control { name = "More", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = next });
                        page = next;
                    }
                    page.controls.Add(new VRCExpressionsMenu.Control { name = pair.First().Label, type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = new VRCExpressionsMenu.Control.Parameter { name = on } });
                    left--;
                }
                foreach (var side in pair)
                {
                    AddFloat(fx, side.Parameter + "_Stretch");
                    SideLayer(avatar, fx, item, side, on, writeDefaults);
                }
            }
            foreach (var bare in report.Skin) SkinLayer(avatar, fx, bare, menu != null, writeDefaults);
            if (menu != null) AttachMenu(descriptor, menu, keep, report);
            if (parameters != null)
            {
                EditorUtility.SetDirty(parameters);
                report.ParameterBits = Cost(parameters);
                if (report.ParameterBits > VRCExpressionParameters.MAX_PARAMETER_COST)
                    report.Warnings.Add(Say("The expression parameters now cost {0} of {1} bits: turn the menu of Clothes Slide off.", report.ParameterBits, VRCExpressionParameters.MAX_PARAMETER_COST));
            }
            EditorUtility.SetDirty(fx);
        }

        private static AnimationCurve Line(IEnumerable<(float t, float v)> keys)
        {
            var curve = new AnimationCurve();
            foreach (var (t, v) in keys) curve.AddKey(new Keyframe(t, v));
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            }
            return curve;
        }

        /// <summary>One second of slide, read by the handle's stretch: the step shapes and what each band follows. With
        /// <paramref name="still"/>, everything as worn whatever the handle says.</summary>
        private static AnimationClip SlideClip(string name, GameObject avatar, KSSlideReport.Item item, KSSlideReport.Side side, bool still)
        {
            var clip = new AnimationClip { name = name, frameRate = 60f };
            var plan = side.Plan;
            int K = plan.Steps;
            string renderer = Path(item.Renderer.transform, avatar.transform);
            var times = Enumerable.Range(0, K + 1).Select(k => k / (float)K).ToArray();
            // the switch between the worn fabric and the one that slides, all at once
            var swap = Line(new[] { (0f, 0f), (KSSlideGeometry.Begin - 1e-4f, 0f), (KSSlideGeometry.Begin, still ? 0f : 100f), (1f, still ? 0f : 100f) });
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(renderer, typeof(SkinnedMeshRenderer), "blendShape." + KSSlideGeometry.Swap(plan)), swap);
            for (int step = 1; step <= K; step++)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(renderer, typeof(SkinnedMeshRenderer), "blendShape." + KSSlideGeometry.Shape(plan, step)),
                    Line(times.Select((t, k) => (t, !still && k == step ? 100f : 0f))));
            for (int j = 0; j < side.Bands.Length; j++)
            {
                string path = Path(side.Bands[j], avatar.transform);
                for (int a = 0; a < side.Anchors[j].Length; a++)
                {
                    int source = side.Used[j][a];
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(VRCParentConstraint), $"Sources.source{a}.Weight"),
                        Line(times.Select((t, k) => (t, plan.Bands[j].Weights[still ? 0 : k][source]))));
                }
            }
            return clip;
        }

        /// <summary>The layer of one side: its handle's stretch is the time of the slide.</summary>
        private static void SideLayer(GameObject avatar, AnimatorController c, KSSlideReport.Item item, KSSlideReport.Side side, string onParam, bool writeDefaults)
        {
            string name = "KS Slide " + side.Key;
            string handle = Path(side.Handle.transform, avatar.transform);
            var machine = Own(c, new AnimatorStateMachine { name = name });
            AnimationClip Clip(bool on)
            {
                var clip = SlideClip(name + (on ? "" : " off"), avatar, item, side, !on);
                if (onParam != null)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(handle, typeof(GameObject), "m_IsActive"), Line(new[] { (0f, on ? 1f : 0f), (1f, on ? 1f : 0f) }));
                return Own(c, clip);
            }
            var slide = State(c, machine, "slide", Clip(true), 1, writeDefaults);
            slide.timeParameterActive = true;
            slide.timeParameter = side.Parameter + "_Stretch";
            machine.defaultState = slide;
            if (onParam != null)
            {
                var off = State(c, machine, "off", Clip(false), 2, writeDefaults);
                Go(c, slide, off, (AnimatorConditionMode.IfNot, 0f, onParam));
                Go(c, off, slide, (AnimatorConditionMode.If, 0f, onParam));
            }
            c.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = machine, defaultWeight = 1f });
        }

        /// <summary>The layer of one body shape: off while a garment is past the skin it hides. The rest of the time, whatever the avatar's
        /// own layers say of it, or its value in the scene when none does.</summary>
        private static void SkinLayer(GameObject avatar, AnimatorController c, KSSlideReport.Bare bare, bool menu, bool writeDefaults)
        {
            var binding = EditorCurveBinding.FloatCurve(Path(bare.Body.transform, avatar.transform), typeof(SkinnedMeshRenderer), "blendShape." + bare.Shape);
            bool driven = c.animationClips.Any(x => x != null && AnimationUtility.GetCurveBindings(x).Any(y => y.path == binding.path && y.propertyName == binding.propertyName));
            string name = "KS Slide Skin " + bare.Shape;
            var machine = Own(c, new AnimatorStateMachine { name = name });
            AnimationClip Clip(string what, float? value)
            {
                var clip = new AnimationClip { name = name + what, frameRate = 60f };
                if (value.HasValue) AnimationUtility.SetEditorCurve(clip, binding, Line(new[] { (0f, value.Value), (1f / 60f, value.Value) }));
                return Own(c, clip);
            }
            var covered = State(c, machine, "covered", Clip("", driven ? (float?)null : bare.Worn), 1, writeDefaults && !driven);
            var bareState = State(c, machine, "bare", Clip(" bare", 0f), 2, writeDefaults && !driven);
            machine.defaultState = covered;
            var back = new List<List<(AnimatorConditionMode, float, string)>> { new List<(AnimatorConditionMode, float, string)>() };
            foreach (var (_, side, from) in bare.When)
            {
                string stretch = side.Parameter + "_Stretch", on = menu ? side.Switch : null;
                var past = (AnimatorConditionMode.Greater, from, stretch);
                if (on != null) Go(c, covered, bareState, past, (AnimatorConditionMode.If, 0f, on)); else Go(c, covered, bareState, past);
                // back when none of them is past it any more
                var options = new List<(AnimatorConditionMode, float, string)> { (AnimatorConditionMode.Less, from, stretch) };
                if (on != null) options.Add((AnimatorConditionMode.IfNot, 0f, on));
                back = back.SelectMany(x => options.Select(y => x.Contains(y) ? x : x.Append(y).ToList())).ToList();
            }
            foreach (var way in back) Go(c, bareState, covered, way.ToArray());
            c.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = machine, defaultWeight = 1f });
        }

        private static AnimatorState State(AnimatorController c, AnimatorStateMachine machine, string name, AnimationClip motion, int row, bool writeDefaults)
        {
            var state = machine.AddState(name, new Vector3(280f, 80f * row, 0f));
            Own(c, state);
            state.motion = motion;
            state.writeDefaultValues = writeDefaults;
            return state;
        }

        private static void Go(AnimatorController c, AnimatorState from, AnimatorState to, params (AnimatorConditionMode mode, float value, string parameter)[] conditions)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false; t.duration = 0f;
            foreach (var x in conditions) t.AddCondition(x.mode, x.value, x.parameter);
            Own(c, t);
        }

        /// <summary>Attach a sub-object (state machine, state, clip) to the controller's own file.</summary>
        private static T Own<T>(AnimatorController c, T o) where T : UnityEngine.Object
        {
            o.hideFlags |= HideFlags.HideInHierarchy;
            if (!AssetDatabase.Contains(o)) AssetDatabase.AddObjectToAsset(o, c);
            return o;
        }

        /// <summary>The way most states of the avatar already write: a mix of the two breaks poses.</summary>
        private static bool WriteDefaults(AnimatorController c)
        {
            int on = 0, off = 0;
            void Walk(AnimatorStateMachine m)
            {
                if (m == null) return;
                foreach (var st in m.states) { if (st.state == null) continue; if (st.state.writeDefaultValues) on++; else off++; }
                foreach (var sub in m.stateMachines) Walk(sub.stateMachine);
            }
            foreach (var l in c.layers) Walk(l.stateMachine);
            return on >= off;
        }

        private static void AddFloat(AnimatorController c, string name)
        {
            if (c.parameters.Any(p => p.name == name)) return;
            c.AddParameter(name, AnimatorControllerParameterType.Float);
        }

        private static void AddBool(AnimatorController c, string name, bool def)
        {
            if (c.parameters.Any(p => p.name == name)) return;
            c.AddParameter(new AnimatorControllerParameter { name = name, type = AnimatorControllerParameterType.Bool, defaultBool = def });
        }

        // ------------------------------------------------------------------ menu and parameters

        private static VRCExpressionsMenu SubMenu(string name, Action<UnityEngine.Object> keep)
        {
            var m = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            m.name = name;
            keep(m);
            return m;
        }

        private static void AttachMenu(VRCAvatarDescriptor descriptor, VRCExpressionsMenu sub, Action<UnityEngine.Object> keep, KSSlideReport report)
        {
            var root = descriptor.expressionsMenu;
            VRCExpressionsMenu copy;
            if (root == null) { copy = ScriptableObject.CreateInstance<VRCExpressionsMenu>(); copy.name = "Menu"; }
            else
            {
                copy = UnityEngine.Object.Instantiate(root);
                copy.name = root.name;
                copy.controls = new List<VRCExpressionsMenu.Control>(root.controls);
            }
            keep(copy);
            var mine = new VRCExpressionsMenu.Control { name = "Clothes Slide", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = sub };
            if (copy.controls.Count >= VRCExpressionsMenu.MAX_CONTROLS)
            {
                var last = copy.controls[VRCExpressionsMenu.MAX_CONTROLS - 1];
                if (copy.controls.Count == VRCExpressionsMenu.MAX_CONTROLS && last.type == VRCExpressionsMenu.Control.ControlType.SubMenu && last.subMenu != null && last.subMenu.controls.Count < VRCExpressionsMenu.MAX_CONTROLS)
                {
                    // the first page is full and its last button already leads to another page, with room: this one goes there
                    var page = UnityEngine.Object.Instantiate(last.subMenu);
                    page.name = last.subMenu.name;
                    page.controls = new List<VRCExpressionsMenu.Control>(last.subMenu.controls) { mine };
                    keep(page);
                    copy.controls[VRCExpressionsMenu.MAX_CONTROLS - 1] = new VRCExpressionsMenu.Control { name = last.name, icon = last.icon, type = last.type, parameter = last.parameter, value = last.value, style = last.style, subMenu = page, subParameters = last.subParameters, labels = last.labels };
                    report.Warnings.Add(Say("The avatar's first menu page is full: \"Clothes Slide\" is in \"{0}\".", last.name));
                }
                else
                {
                    // the first page is full: its last button moves to a second page, next to this one
                    var more = SubMenu("More", keep);
                    int first = VRCExpressionsMenu.MAX_CONTROLS - 1;
                    more.controls.AddRange(copy.controls.Skip(first));
                    copy.controls.RemoveRange(first, copy.controls.Count - first);
                    more.controls.Add(mine);
                    copy.controls.Add(new VRCExpressionsMenu.Control { name = "More", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = more });
                    report.Warnings.Add(Say("The avatar's first menu page is full: on the uploaded avatar, \"{0}\" and \"Clothes Slide\" are together in \"More\".", more.controls[0].name));
                }
            }
            else copy.controls.Add(mine);
            descriptor.expressionsMenu = copy;
            descriptor.customExpressions = true;
            EditorUtility.SetDirty(descriptor);
        }

        private static VRCExpressionParameters CopyParameters(VRCAvatarDescriptor descriptor, Action<UnityEngine.Object> keep)
        {
            VRCExpressionParameters copy;
            if (descriptor.expressionParameters != null)
            {
                copy = UnityEngine.Object.Instantiate(descriptor.expressionParameters);
                copy.name = descriptor.expressionParameters.name;
            }
            else
            {
                copy = ScriptableObject.CreateInstance<VRCExpressionParameters>();
                copy.name = "Parameters";
                copy.parameters = new VRCExpressionParameters.Parameter[0];
            }
            keep(copy);
            descriptor.expressionParameters = copy;
            descriptor.customExpressions = true;
            return copy;
        }

        private static void AddExprBool(VRCExpressionParameters prms, string name)
        {
            var list = (prms.parameters ?? new VRCExpressionParameters.Parameter[0]).ToList();
            if (list.Any(p => p.name == name)) return;
            list.Add(new VRCExpressionParameters.Parameter { name = name, valueType = VRCExpressionParameters.ValueType.Bool, saved = true, networkSynced = true, defaultValue = 1f });
            prms.parameters = list.ToArray();
        }

        internal static int Cost(VRCExpressionParameters p)
        {
            int c = 0;
#pragma warning disable 618      // the replacement is not in the older SDKs this tool still compiles with
            if (p != null && p.parameters != null) foreach (var x in p.parameters) if (x.networkSynced) c += VRCExpressionParameters.TypeCost(x.valueType);
#pragma warning restore 618
            return c;
        }

        // ------------------------------------------------------------------ helpers

        private static string Unique(string key, HashSet<string> used)
        {
            var clean = new string(key.Where(c => c < 128 && char.IsLetterOrDigit(c)).ToArray());
            if (clean.Length == 0) clean = "Garment";
            if (clean.Length > 32) clean = clean.Substring(0, 32);
            string name = clean; int n = 2;
            while (!used.Add(name)) name = clean + n++;
            return name;
        }

        internal static string Path(Transform t, Transform root)
        {
            if (t == root) return "";
            var parts = new List<string>();
            for (var p = t; p != null && p != root; p = p.parent) parts.Add(p.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
#endif
