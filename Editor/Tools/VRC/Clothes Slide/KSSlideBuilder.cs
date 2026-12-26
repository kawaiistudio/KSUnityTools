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
using VRC.SDK3.Dynamics.Contact.Components;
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

        /// <summary>One of the wearer's own hands on one side of a garment: whether it is on the fabric, and how far it is from two
        /// points of the limb, before and after the edge, now and when it closed.</summary>
        internal sealed class Grip
        {
            public string Name, Tag, Gesture, On, Before, After, FromBefore, FromAfter;
            public float Hand;                  // how thick the hand is for a contact, metres
        }

        internal sealed class Side
        {
            public string Key, Parameter;       // Parameter: what the handle's PhysBone writes
            public string Garment, Label;       // the menu switch it goes with, and its name there: a pair has one
            public string Switch => "KS_SlideOn_" + Garment;
            /// <summary>Where the garment was left, 0..1: the slider of the menu, saved by VRChat.</summary>
            public string Value => "KS_Slide_" + Key;
            /// <summary>Where the garment is now: with the hand while it is held, else where it was left.</summary>
            public string At => "KS_SlideAt_" + Key;
            public bool Stays;                  // it is left where the hand lets go
            public KSSlideGeometry.Plan Plan;
            public VRCPhysBone Handle;
            public Transform HandleRoot, HandlePlace;               // carried by the limb, then moved along it by the slide
            public Transform[] HandleMarks;
            public Transform TouchRoot, TouchPlace;                 // the edge of the garment as it is now: what feels the hands is there
            public readonly List<Grip> Grips = new List<Grip>();
            public Transform[] Bands;
            public Transform[][] Anchors;       // per band, the places on the bones it follows
            public int[][] Used;                // per band, which of the plan's sources each anchor is
            public float Shown;                 // where the preview has it, 0..1
            public float Size;                  // how tall the avatar is, next to someone of 1.6 m
            public readonly List<Bare> Skin = new List<Bare>();
        }
    }

    /// <summary>
    /// Puts Clothes Slide on an avatar: the throwaway copy the VRChat SDK uploads. Each garment keeps its renderer and, as long
    /// as nobody pulls it, its exact look. A second copy of its fabric waits in the same mesh and takes over while it is
    /// pulled: blend shapes made by <see cref="KSSlideGeometry"/> carry it down, small bones follow the thigh then the shin. An
    /// FX layer reads the grabbed handle, and what the hand left is a saved parameter, which the menu can also set. The avatar in
    /// the scene, its controller, its menu and its parameters are only read.
    /// </summary>
    internal static class KSSlideBuilder
    {
        internal const string Folder = "Assets/Kawaii Studio/Generated/Clothes Slide";
        internal const string All = "KS_SlideOn", Reset = "KS_SlideReset";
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
                    var side = new KSSlideReport.Side { Key = of[plan].key, Garment = keys[of[plan].g], Label = of[plan].g.Key, Stays = of[plan].g.staysInPlace, Plan = plan };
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
                    side.Handle = Handle(avatar, item.Renderer.transform, side, of[side.Plan].g, sk);
                    side.Handle.parameter = side.Parameter;
                    Touch(avatar, item.Renderer.transform, side, sk);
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
            PlaceHandle(side, t);
            side.Shown = t;
            // the skin a garment has uncovered is there
            foreach (var bare in side.Skin)
                bare.Body.SetBlendShapeWeight(bare.Body.sharedMesh.GetBlendShapeIndex(bare.Shape), bare.When.Any(x => x.side.Shown > x.from) ? 0f : bare.Worn);
        }

        /// <summary>How much longer than the slide the handle's bone is: a hand can push it all the way back and it still has a length.</summary>
        private const float Room = 1.25f;

        /// <summary>
        /// What the hand grabs. It lives under the garment, so a garment that is switched off cannot be grabbed, and it is carried by
        /// the limb. It goes down with the garment, so the ball is where the fabric was left. Its bone starts the whole slide behind
        /// the ball: pulled, it stretches; pushed back, it squishes; both in the same measure as the slide.
        /// </summary>
        private static VRCPhysBone Handle(GameObject avatar, Transform garment, KSSlideReport.Side side, KSClothesSlide.Garment g, KSTouchBuilder.Skeleton sk)
        {
            var plan = side.Plan;
            string key = side.Key;
            float size = sk.Size;
            var start = sk.ToAvatar.inverse.MultiplyPoint3x4(plan.HandlePath[0]);
            var carrier = side.HandleRoot = KSTouchBuilder.Anchor(garment, avatar.transform, "KS Slide Handle Root " + key);
            carrier.position = start;
            var follow = carrier.gameObject.AddComponent<VRCParentConstraint>();
            side.HandleMarks = new[] { plan.Sources[1], plan.Sources[2] }.Select(bone => KSTouchBuilder.Anchor(bone, avatar.transform, "KS Slide Handle Mark " + key)).ToArray();
            for (int i = 0; i < 2; i++)
            {
                side.HandleMarks[i].position = start;
                follow.Sources.Add(new ConstraintSource(side.HandleMarks[i], i == 0 ? 1f - plan.HandleLower[0] : plan.HandleLower[0], Vector3.zero, Vector3.zero));
            }
            follow.IsActive = true;
            follow.Locked = true;
            var place = side.HandlePlace = new GameObject("KS Slide Handle Place " + key).transform;
            place.SetParent(carrier, false);
            place.localRotation = Turn(plan, 0);
            float length = plan.Distance * Room;
            var root = new GameObject("KS Slide Handle " + key).transform;
            root.SetParent(place, false);
            root.localPosition = Vector3.back * length;
            var tip = new GameObject("Tip").transform;
            tip.SetParent(root, false);
            tip.localPosition = Vector3.forward * length;

            var pb = root.gameObject.AddComponent<VRCPhysBone>();
            pb.rootTransform = root;
            pb.integrationType = PB.IntegrationType.Simplified;
            pb.pull = 0.8f; pb.spring = 0f; pb.stiffness = 0.2f; pb.gravity = 0f;
            pb.immobileType = PB.ImmobileType.World; pb.immobile = 1f;
            pb.limitType = PB.LimitType.None;
            // only the ball at its end is felt, not the whole bone
            // the ball is felt from the other side of the limb too, by a hand that cannot see it: the nearest thing is still taken first
            pb.radius = 0.075f * size;
            pb.radiusCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 0f), new Keyframe(0.98f, 0f, 0f, 50f), new Keyframe(1f, 1f, 50f, 0f));
            pb.allowCollision = PB.AdvancedBool.False;
            // the filters below only count with "Other": with "True" everyone may
            pb.allowGrabbing = g.others ? PB.AdvancedBool.True : PB.AdvancedBool.Other;
            // where it is left is a parameter: the bone itself always comes back to the ball's place
            pb.allowPosing = PB.AdvancedBool.False;
            // from the component's own: a filter made empty lets no kind of content in, the wearer's hands included
            var who = pb.grabFilter;
            who.allowSelf = true;
            who.allowOthers = g.others;
            pb.grabFilter = who;
            pb.grabMovement = 1f;
            pb.snapToHand = false;
            // each reaches 1 when the hand has gone the whole way along the limb
            pb.maxStretch = pb.maxSquish = 1f / Room;
            pb.isAnimated = false;
            pb.resetWhenDisabled = true;
            return pb;
        }

        private static Quaternion Turn(KSSlideGeometry.Plan plan, int k) => Turn(plan.HandleAlong[k]);
        private static Quaternion Turn(Vector3 along) => Quaternion.LookRotation(along, Mathf.Abs(along.z) < 0.8f ? Vector3.forward : Vector3.up);

        /// <summary>How far before and after the edge the two points are that a hand is measured from, and how far they feel it,
        /// for someone 1.6 m tall.</summary>
        private const float Apart = 0.1f, Feels = 0.36f;

        /// <summary>
        /// What the wearer's own hands take the garment with: contacts. The ball of the PhysBone is one small place that nobody sees
        /// in VR, and the hair or the frills next to it can be taken instead. Here a hand anywhere on the fabric, near its edge, takes
        /// it by closing. An arm is only taken by the other hand; a leg by both. Other players still pull the ball: an avatar is not
        /// told when their hand closes, only a PhysBone knows.
        /// </summary>
        private static void Touch(GameObject avatar, Transform garment, KSSlideReport.Side side, KSTouchBuilder.Skeleton sk)
        {
            var plan = side.Plan;
            float size = sk.Size;
            var root = side.TouchRoot = KSTouchBuilder.Anchor(garment, avatar.transform, "KS Slide Touch Root " + side.Key);
            root.position = side.HandleMarks[0].position;
            var follow = root.gameObject.AddComponent<VRCParentConstraint>();
            for (int i = 0; i < 2; i++) follow.Sources.Add(new ConstraintSource(side.HandleMarks[i], i == 0 ? 1f - plan.TouchLower[0] : plan.TouchLower[0], Vector3.zero, Vector3.zero));
            follow.IsActive = true;
            follow.Locked = true;
            var place = side.TouchPlace = new GameObject("KS Slide Touch " + side.Key).transform;
            place.SetParent(root, false);
            place.localPosition = plan.TouchPath[0] - plan.HandlePath[0];
            place.localRotation = Turn(plan.TouchAlong[0]);

            bool leg = plan.Chain.Limb == KSClothesSlide.Limb.LeftLeg || plan.Chain.Limb == KSClothesSlide.Limb.RightLeg;
            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            for (int hand = 0; hand < 2; hand++)
            {
                if (!leg && hand == plan.Chain.Side) continue;
                string letter = hand == 0 ? "L" : "R", key = side.Key + "_Hand" + letter;
                var grip = new KSSlideReport.Grip { Name = hand == 0 ? "left hand" : "right hand", Tag = "Hand" + letter, Gesture = hand == 0 ? "GestureLeft" : "GestureRight", On = "KS_T_" + key,
                    Before = "KS_T1_" + key, After = "KS_T2_" + key, FromBefore = "KS_F1_" + key, FromAfter = "KS_F2_" + key, Hand = 0.02f * size };
                if (descriptor != null)
                {
                    var shape = hand == 0 ? descriptor.collider_handL : descriptor.collider_handR;
                    if (shape.transform != null && shape.radius > 0f) grip.Hand = Mathf.Clamp(shape.radius * Mathf.Abs(shape.transform.lossyScale.x), 0.005f * size, 0.06f * size);
                }
                VRCContactReceiver Feel(string parameter, global::VRC.Dynamics.ContactReceiver.ReceiverType type)
                {
                    var c = place.gameObject.AddComponent<VRCContactReceiver>();
                    c.rootTransform = place;
                    c.receiverType = type;
                    c.parameter = parameter;
                    c.collisionTags = new List<string> { grip.Tag };
                    c.allowSelf = true;
                    c.allowOthers = false;
                    c.localOnly = false;
                    return c;
                }
                // the hand is on the fabric: from a little above the edge to a hand's width below it
                var on = Feel(grip.On, global::VRC.Dynamics.ContactReceiver.ReceiverType.Constant);
                on.shapeType = global::VRC.Dynamics.ContactBase.ShapeType.Capsule;
                on.radius = plan.Reach + 0.03f * size;
                on.height = 0.14f * size + on.radius;
                on.position = new Vector3(0f, 0f, 0.025f * size);
                on.rotation = Quaternion.Euler(90f, 0f, 0f);
                foreach (float where in new[] { -Apart, Apart })
                {
                    var far = Feel(where < 0f ? grip.Before : grip.After, global::VRC.Dynamics.ContactReceiver.ReceiverType.Proximity);
                    far.shapeType = global::VRC.Dynamics.ContactBase.ShapeType.Sphere;
                    far.radius = Feels * size;
                    far.position = new Vector3(0f, 0f, where * size);
                }
                side.Grips.Add(grip);
            }
            side.Size = size;
        }

        /// <summary>Where the ball of a side is at <paramref name="t"/> of the slide, in the scene.</summary>
        internal static Vector3 Ball(KSSlideReport.Side side, float t)
        {
            float shown = side.Shown;
            PlaceHandle(side, t);
            var at = side.HandlePlace.position;
            PlaceHandle(side, shown);
            return at;
        }

        /// <summary>The ball of a side at <paramref name="t"/> of the slide, outside the game.</summary>
        private static void PlaceHandle(KSSlideReport.Side side, float t)
        {
            if (side.HandlePlace == null) return;
            var plan = side.Plan;
            float x = Mathf.Clamp01(t) * plan.Steps;
            int k = Mathf.Min((int)x, plan.Steps - 1);
            float lower = Mathf.Lerp(plan.HandleLower[k], plan.HandleLower[k + 1], x - k);
            Place(side.HandleRoot, side.HandleMarks, new[] { 1f - lower, lower });
            side.HandlePlace.localPosition = Vector3.Lerp(plan.HandlePath[k], plan.HandlePath[k + 1], x - k) - plan.HandlePath[0];
            side.HandlePlace.localRotation = Quaternion.Slerp(Turn(plan, k), Turn(plan, k + 1), x - k);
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
            var garments = report.Items.SelectMany(item => item.Sides.GroupBy(side => side.Garment).Select(pair => (item, pair))).ToList();
            var sides = garments.SelectMany(x => x.pair).ToList();
            var synced = new HashSet<string>();
            var controls = new List<VRCExpressionsMenu.Control>();
            VRCExpressionsMenu.Control.Parameter Named(string name) => new VRCExpressionsMenu.Control.Parameter { name = name };
            if (menu != null)
            {
                AddBool(fx, All, true);
                AddExpr(parameters, All, VRCExpressionParameters.ValueType.Bool, 1f, true, true);
                foreach (var (_, pair) in garments) AddExpr(parameters, pair.First().Switch, VRCExpressionParameters.ValueType.Bool, 1f, true, true);
                // where each side was left, as many as there is room for: the other ones are kept too, but other players do not get them
                foreach (var side in sides)
                {
                    bool room = Cost(parameters) + 8 <= VRCExpressionParameters.MAX_PARAMETER_COST - (sides.Count == synced.Count + 1 ? 0 : 1);
                    if (AddExpr(parameters, side.Value, VRCExpressionParameters.ValueType.Float, 0f, true, room)) synced.Add(side.Value);
                }
                AddExpr(parameters, Reset, VRCExpressionParameters.ValueType.Bool, 0f, false, synced.Count < sides.Count);
                if (synced.Count < sides.Count)
                    report.Warnings.Add(Say("Not enough parameter room for {0} of the {1} sliders: they work and are saved, but the other players do not see what the slider does, only what a hand pulls.", sides.Count - synced.Count, sides.Count));
                controls.Add(new VRCExpressionsMenu.Control { name = "RESET", type = VRCExpressionsMenu.Control.ControlType.Button, parameter = Named(Reset) });
                controls.Add(new VRCExpressionsMenu.Control { name = "Everything on/off", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = Named(All) });
            }
            foreach (var (item, pair) in garments)
            {
                foreach (var side in pair)
                {
                    HoldLayer(avatar, fx, side, menu != null && synced.Contains(side.Value), writeDefaults);
                    SideLayer(avatar, fx, item, side, menu != null ? new[] { side.Switch, All } : new string[0], writeDefaults);
                    if (menu != null)
                        controls.Add(new VRCExpressionsMenu.Control { name = MenuName(side, pair.Count() > 1), type = VRCExpressionsMenu.Control.ControlType.RadialPuppet, parameter = Named(""), subParameters = new[] { Named(side.Value) } });
                }
                if (menu != null) controls.Add(new VRCExpressionsMenu.Control { name = pair.First().Label + " on/off", type = VRCExpressionsMenu.Control.ControlType.Toggle, parameter = Named(pair.First().Switch) });
            }
            foreach (var bare in report.Skin) SkinLayer(avatar, fx, bare, menu != null, writeDefaults);
            if (menu != null)
            {
                ResetLayer(fx, sides.Select(x => x.Value).ToList(), synced.Count == sides.Count, writeDefaults);
                Pages(menu, controls, keep);
                AttachMenu(descriptor, menu, keep, report);
            }
            if (parameters != null)
            {
                EditorUtility.SetDirty(parameters);
                report.ParameterBits = Cost(parameters);
                if (report.ParameterBits > VRCExpressionParameters.MAX_PARAMETER_COST)
                    report.Warnings.Add(Say("The expression parameters now cost {0} of {1} bits: turn the menu of Clothes Slide off.", report.ParameterBits, VRCExpressionParameters.MAX_PARAMETER_COST));
            }
            EditorUtility.SetDirty(fx);
        }

        // the menu is read in VRChat, by everyone who wears the avatar: always in English, whatever the language of the tool
        internal static string MenuName(KSSlideReport.Side side, bool pair) => !pair ? side.Label : side.Label + (side.Plan.Chain.Side == 0 ? " left" : " right");

        /// <summary>Eight to a page: the last place of a full page leads to the next one.</summary>
        private static void Pages(VRCExpressionsMenu page, List<VRCExpressionsMenu.Control> controls, Action<UnityEngine.Object> keep)
        {
            for (int i = 0; i < controls.Count; i++)
            {
                if (page.controls.Count == VRCExpressionsMenu.MAX_CONTROLS - 1 && controls.Count - i > 1)
                {
                    var next = SubMenu("Clothes Slide more", keep);
                    page.controls.Add(new VRCExpressionsMenu.Control { name = "More", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = next });
                    EditorUtility.SetDirty(page);
                    page = next;
                }
                page.controls.Add(controls[i]);
            }
            EditorUtility.SetDirty(page);
        }

        /// <summary>
        /// Where the garment of one side is: <see cref="KSSlideReport.Side.At"/>. At rest it is where it was left, and the ball is there.
        /// Held, it is moved from there by what the handle stretches (pulled) or squishes (pushed back). Let go, the place stays on
        /// screen while the wearer's own avatar writes it to the saved parameter, and long enough for the others to receive it.
        /// Every state writes that parameter and nothing else, and the ball has a layer of its own: they can write defaults like the rest
        /// of the avatar. They must: with a single state that does not, Unity no longer puts back what the avatar's other layers have
        /// stopped writing, and an avatar that was hidden by an animation stays hidden.
        /// </summary>
        private static void HoldLayer(GameObject avatar, AnimatorController c, KSSlideReport.Side side, bool synced, bool writeDefaults)
        {
            string held = side.Parameter + "_IsGrabbed", stretch = side.Parameter + "_Stretch", squish = side.Parameter + "_Squish", name = "KS Hold " + side.Key;
            AddFloat(c, stretch); AddFloat(c, squish); AddFloat(c, side.Value); AddFloat(c, side.At);
            AddBool(c, held, false); AddBool(c, "IsLocal", false);
            var machine = Own(c, new AnimatorStateMachine { name = name });
            var plan = side.Plan;
            int K = plan.Steps;
            var times = Enumerable.Range(0, K + 1).Select(k => k / (float)K).ToArray();
            var at = EditorCurveBinding.FloatCurve("", typeof(Animator), side.At);

            var rest = new AnimationClip { name = name, frameRate = 60f };
            AnimationUtility.SetEditorCurve(rest, at, Line(new[] { (0f, 0f), (1f, 1f) }));
            var ball = new AnimationClip { name = name + " ball", frameRate = 60f };
            string place = Path(side.HandlePlace, avatar.transform), root = Path(side.HandleRoot, avatar.transform);
            var turns = times.Select((t, k) => Turn(plan, k)).ToArray();
            for (int k = 1; k <= K; k++) if (Quaternion.Dot(turns[k - 1], turns[k]) < 0f) turns[k] = new Quaternion(-turns[k].x, -turns[k].y, -turns[k].z, -turns[k].w);
            for (int axis = 0; axis < 4; axis++)
            {
                int a = axis;
                if (a < 3) AnimationUtility.SetEditorCurve(ball, EditorCurveBinding.FloatCurve(place, typeof(Transform), "m_LocalPosition." + "xyz"[a]), Line(times.Select((t, k) => (t, plan.HandlePath[k][a] - plan.HandlePath[0][a]))));
                AnimationUtility.SetEditorCurve(ball, EditorCurveBinding.FloatCurve(place, typeof(Transform), "m_LocalRotation." + "xyzw"[a]), Line(times.Select((t, k) => (t, turns[k][a]))));
            }
            for (int i = 0; i < 2; i++)
            {
                int which = i;
                AnimationUtility.SetEditorCurve(ball, EditorCurveBinding.FloatCurve(root, typeof(VRCParentConstraint), $"Sources.source{i}.Weight"),
                    Line(times.Select((t, k) => (t, which == 0 ? 1f - plan.HandleLower[k] : plan.HandleLower[k]))));
            }

            AnimationClip Fixed(string what, float value)
            {
                var clip = new AnimationClip { name = name + " " + what, frameRate = 60f };
                AnimationUtility.SetEditorCurve(clip, at, Line(new[] { (0f, value), (1f, value) }));
                return Own(c, clip);
            }
            // left + stretch - squish, as three trees in one another: each only blends between two values
            var values = new[] { -1f, 0f, 1f, 2f }.ToDictionary(v => v, v => Fixed("at " + v, v));
            BlendTree Two(string by, Motion zero, Motion one)
            {
                var tree = Own(c, new BlendTree { name = name + " " + by, blendType = BlendTreeType.Simple1D, blendParameter = by, useAutomaticThresholds = false });
                tree.AddChild(zero, 0f); tree.AddChild(one, 1f);
                return tree;
            }
            Motion Moved(float left) => Two(stretch, Two(squish, values[left], values[left - 1f]), Two(squish, values[left + 1f], values[left]));

            var free = State(c, machine, "left there", Own(c, rest), 1, writeDefaults);
            free.timeParameterActive = true;
            free.timeParameter = side.Value;
            var hand = State(c, machine, "held", null, 2, writeDefaults);
            hand.motion = Two(side.Value, Moved(0f), Moved(1f));
            // a parameter that no state writes goes back to its default: here it writes what it was, between worn and all the way
            var let = State(c, machine, "let go", Two(side.At, values[0f], values[1f]), 3, writeDefaults);
            machine.defaultState = free;
            var taken = Hands(c, side, machine, free, hand, let, held, name, values[0f], values[1f], Own(c, rest), writeDefaults);
            Go(c, free, hand, (AnimatorConditionMode.If, 0f, held));
            Go(c, hand, let, (AnimatorConditionMode.IfNot, 0f, held));
            Go(c, let, hand, (AnimatorConditionMode.If, 0f, held));
            foreach (var (grip, take) in taken) foreach (var closed in Closed(c, grip)) Go(c, let, take, closed.Append(Is(c, grip.On)).ToArray());
            if (side.Stays)
            {
                // In the game a driver cannot copy a parameter that an animation writes: it reads 0. The conditions of a transition do
                // see it, so there is one state for each place, a few millimetres apart, that sets its own number.
                int places = Mathf.Clamp(Mathf.CeilToInt(plan.Distance / 0.004f), 25, 125);
                for (int i = 0; i <= places; i++)
                {
                    var save = State(c, machine, "saved " + i, let.motion, 4 + i, writeDefaults);
                    var write = save.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                    write.localOnly = synced;
                    write.parameters.Add(new global::VRC.SDKBase.VRC_AvatarParameterDriver.Parameter { type = global::VRC.SDKBase.VRC_AvatarParameterDriver.ChangeType.Set, name = side.Value, value = i / (float)places });
                    // the transitions are tried in this order: the first that is not above it is the nearest
                    Go(c, let, save, i < places ? (AnimatorConditionMode.Less, (i + 0.5f) / places, side.At) : (AnimatorConditionMode.Greater, (i - 0.6f) / places, side.At));
                    Go(c, save, hand, (AnimatorConditionMode.If, 0f, held));
                    foreach (var (grip, take) in taken) foreach (var closed in Closed(c, grip)) Go(c, save, take, closed.Append(Is(c, grip.On)).ToArray());
                    After(c, save, free, 0.1f, 0.1f, synced ? Is(c, "IsLocal") : ((AnimatorConditionMode, float, string)?)null);
                    if (synced) After(c, save, free, 1f, 0.1f, null);
                }
            }
            else After(c, let, free, 0.02f, 0.25f, null);
            c.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = machine, defaultWeight = 1f });

            // the ball waits where the garment was left: it does not move while a hand pulls it
            string waits = "KS Hold Ball " + side.Key;
            var balls = Own(c, new AnimatorStateMachine { name = waits });
            var there = State(c, balls, "left there", Own(c, ball), 1, writeDefaults);
            there.timeParameterActive = true;
            there.timeParameter = side.Value;
            balls.defaultState = there;
            c.AddLayer(new AnimatorControllerLayer { name = waits, stateMachine = balls, defaultWeight = 1f });
        }

        /// <summary>
        /// The wearer's own hands. One that touches the fabric open, then closes, takes it: from there on the garment follows it along the
        /// limb, and stays when it opens or goes away. How far it goes is read from its distance to two points of the limb, one before
        /// and one after the edge: the difference of their squares is how far along it is, whatever side of the limb it is on. The two
        /// points go with the edge, so a bent knee or elbow does not matter: at each frame the garment makes up a part of what is left.
        /// </summary>
        private static List<(KSSlideReport.Grip grip, AnimatorState take)> Hands(AnimatorController c, KSSlideReport.Side side, AnimatorStateMachine machine, AnimatorState free, AnimatorState hand, AnimatorState let, string held,
                                                                              string name, Motion worn, Motion whole, Motion rest, bool writeDefaults)
        {
            const string one = "KS_SlideOne";
            const float follows = 0.22f;        // of what is left, at each frame
            var taken = new List<(KSSlideReport.Grip, AnimatorState)>();
            if (side.Grips.Count == 0) return taken;
            if (c.parameters.All(p => p.name != one)) c.AddParameter(new AnimatorControllerParameter { name = one, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            var at = EditorCurveBinding.FloatCurve("", typeof(Animator), side.At);
            float apart = Apart * side.Size, feels = Feels * side.Size;
            BlendTree Tree(string what, BlendTreeType type, string by)
            {
                var tree = Own(c, new BlendTree { name = name + " " + what, blendType = type, useAutomaticThresholds = false });
                if (by != null) tree.blendParameter = by;
                return tree;
            }
            Motion Here()
            {
                var tree = Tree("here", BlendTreeType.Simple1D, side.At);
                tree.AddChild(worn, 0f); tree.AddChild(whole, 1f);
                return tree;
            }
            int row = 200;
            foreach (var grip in side.Grips)
            {
                AddBool(c, grip.On, false);
                foreach (string p in new[] { grip.Before, grip.After, grip.FromBefore, grip.FromAfter }) AddFloat(c, p);
                if (c.parameters.All(p => p.name != grip.Gesture)) c.AddParameter(grip.Gesture, AnimatorControllerParameterType.Int);

                // the square of a distance, from what the contact says of it: 1 on the point, 0 as far as it feels
                const int steps = 12;
                var squares = new Dictionary<float, AnimationClip[]>();
                foreach (float sign in new[] { 1f, -1f })
                    squares[sign] = Enumerable.Range(0, steps + 1).Select(i =>
                    {
                        float d = (1f - i / (float)steps) * feels + grip.Hand;
                        float value = sign * follows * d * d / (4f * apart * side.Plan.Distance);
                        var clip = new AnimationClip { name = $"{name} {grip.Name} {(sign > 0f ? "+" : "-")}{i}", frameRate = 60f };
                        AnimationUtility.SetEditorCurve(clip, at, Line(new[] { (0f, value), (1f, value) }));
                        return Own(c, clip);
                    }).ToArray();
                Motion Square(string by, float sign)
                {
                    var tree = Tree(by, BlendTreeType.Simple1D, by);
                    for (int i = 0; i <= steps; i++) tree.AddChild(squares[sign][i], i / (float)steps);
                    return tree;
                }
                var sum = Tree("with the " + grip.Name, BlendTreeType.Direct, null);
                foreach (var part in new[] { Here(), Square(grip.Before, 1f), Square(grip.After, -1f), Square(grip.FromBefore, -1f), Square(grip.FromAfter, 1f) }) sum.AddChild(part);
                var children = sum.children;
                for (int i = 0; i < children.Length; i++) children[i].directBlendParameter = one;
                sum.children = children;

                var near = State(c, machine, grip.Name + " on it", rest, row++, writeDefaults);
                near.timeParameterActive = true;
                near.timeParameter = side.Value;
                var take = State(c, machine, grip.Name + " closes", Here(), row++, writeDefaults);
                var note = take.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                note.localOnly = false;
                foreach (var (from, to) in new[] { (grip.Before, grip.FromBefore), (grip.After, grip.FromAfter) })
                    note.parameters.Add(new global::VRC.SDKBase.VRC_AvatarParameterDriver.Parameter { type = global::VRC.SDKBase.VRC_AvatarParameterDriver.ChangeType.Copy, source = from, name = to });
                var pull = State(c, machine, "in the " + grip.Name, sum, row++, writeDefaults);

                // a hand that comes closed has not taken it
                foreach (var open in Opened(c, grip)) Go(c, free, near, open.Append(Is(c, grip.On)).ToArray());
                Go(c, near, hand, (AnimatorConditionMode.If, 0f, held));
                foreach (var closed in Closed(c, grip)) Go(c, near, take, closed.Append(Is(c, grip.On)).ToArray());
                Go(c, near, free, (AnimatorConditionMode.IfNot, 0f, grip.On));
                After(c, take, pull, 0.05f, 0f, null);
                foreach (var open in Opened(c, grip)) { Go(c, take, let, open); Go(c, pull, let, open); }
                foreach (string p in new[] { grip.Before, grip.After }) Go(c, pull, let, (AnimatorConditionMode.Less, 0.01f, p));
                taken.Add((grip, take));
            }
            return taken;
        }

        // the gestures with the fingers round something: fist, pointing, gun, thumb up. The other ones are an open hand.
        private static IEnumerable<(AnimatorConditionMode, float, string)[]> Closed(AnimatorController c, KSSlideReport.Grip grip)
        {
            bool number = c.parameters.First(p => p.name == grip.Gesture).type == AnimatorControllerParameterType.Float;
            foreach (int g in new[] { 1, 3, 6, 7 })
                yield return number ? new[] { (AnimatorConditionMode.Greater, g - 0.5f, grip.Gesture), (AnimatorConditionMode.Less, g + 0.5f, grip.Gesture) } : new[] { (AnimatorConditionMode.Equals, (float)g, grip.Gesture) };
        }

        private static IEnumerable<(AnimatorConditionMode, float, string)[]> Opened(AnimatorController c, KSSlideReport.Grip grip)
        {
            if (c.parameters.First(p => p.name == grip.Gesture).type != AnimatorControllerParameterType.Float)
            {
                yield return new[] { 1, 3, 6, 7 }.Select(g => (AnimatorConditionMode.NotEqual, (float)g, grip.Gesture)).ToArray();
                yield break;
            }
            foreach (var (from, to) in new[] { (-1f, 0.5f), (1.5f, 2.5f), (3.5f, 5.5f) }) yield return new[] { (AnimatorConditionMode.Greater, from, grip.Gesture), (AnimatorConditionMode.Less, to, grip.Gesture) };
        }

        /// <summary>"RESET" in the menu: everything back as worn.</summary>
        private static void ResetLayer(AnimatorController c, List<string> values, bool synced, bool writeDefaults)
        {
            const string name = "KS Hold Reset";
            AddBool(c, Reset, false);
            var machine = Own(c, new AnimatorStateMachine { name = name });
            AnimationClip Empty() { var clip = new AnimationClip { name = name, frameRate = 60f }; AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("KS Slide Nothing", typeof(GameObject), "m_IsActive"), Line(new[] { (0f, 1f), (1f / 60f, 1f) })); return Own(c, clip); }
            var wait = State(c, machine, "wait", Empty(), 1, writeDefaults);
            var worn = State(c, machine, "as worn", Empty(), 2, writeDefaults);
            machine.defaultState = wait;
            var write = worn.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            write.localOnly = synced;
            foreach (string value in values) write.parameters.Add(new global::VRC.SDKBase.VRC_AvatarParameterDriver.Parameter { type = global::VRC.SDKBase.VRC_AvatarParameterDriver.ChangeType.Set, name = value, value = 0f });
            Go(c, wait, worn, (AnimatorConditionMode.If, 0f, Reset));
            Go(c, worn, wait, (AnimatorConditionMode.IfNot, 0f, Reset));
            c.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = machine, defaultWeight = 1f });
        }

        // another tool may have made it a number
        private static (AnimatorConditionMode, float, string) Is(AnimatorController c, string name) =>
            c.parameters.First(p => p.name == name).type == AnimatorControllerParameterType.Bool ? (AnimatorConditionMode.If, 0f, name) : (AnimatorConditionMode.Greater, c.parameters.First(p => p.name == name).type == AnimatorControllerParameterType.Int ? 0f : 0.5f, name);

        private static void After(AnimatorController c, AnimatorState from, AnimatorState to, float seconds, float blend, (AnimatorConditionMode mode, float value, string parameter)? condition)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = true; t.exitTime = seconds; t.hasFixedDuration = true; t.duration = blend;
            if (condition.HasValue) t.AddCondition(condition.Value.mode, condition.Value.value, condition.Value.parameter);
            Own(c, t);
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

        /// <summary>One second of slide, from worn to all the way: the step shapes and what each band follows. With
        /// <paramref name="still"/>, everything as worn wherever it was left.</summary>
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
            if (side.TouchPlace != null)
            {
                string place = Path(side.TouchPlace, avatar.transform), root = Path(side.TouchRoot, avatar.transform);
                var turns = times.Select((t, k) => Turn(plan.TouchAlong[still ? 0 : k])).ToArray();
                for (int k = 1; k <= K; k++) if (Quaternion.Dot(turns[k - 1], turns[k]) < 0f) turns[k] = new Quaternion(-turns[k].x, -turns[k].y, -turns[k].z, -turns[k].w);
                for (int axis = 0; axis < 4; axis++)
                {
                    int a = axis;
                    if (a < 3) AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(place, typeof(Transform), "m_LocalPosition." + "xyz"[a]), Line(times.Select((t, k) => (t, plan.TouchPath[still ? 0 : k][a] - plan.HandlePath[0][a]))));
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(place, typeof(Transform), "m_LocalRotation." + "xyzw"[a]), Line(times.Select((t, k) => (t, turns[k][a]))));
                }
                for (int i = 0; i < 2; i++)
                {
                    int which = i;
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(root, typeof(VRCParentConstraint), $"Sources.source{i}.Weight"),
                        Line(times.Select((t, k) => (t, which == 0 ? 1f - plan.TouchLower[still ? 0 : k] : plan.TouchLower[still ? 0 : k]))));
                }
            }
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

        /// <summary>The layer of one side: where the garment is is the time of the slide. Each switch must be on.</summary>
        private static void SideLayer(GameObject avatar, AnimatorController c, KSSlideReport.Item item, KSSlideReport.Side side, string[] switches, bool writeDefaults)
        {
            string name = "KS Slide " + side.Key;
            string handle = Path(side.Handle.transform, avatar.transform);
            var machine = Own(c, new AnimatorStateMachine { name = name });
            AnimationClip Clip(bool on)
            {
                var clip = SlideClip(name + (on ? "" : " off"), avatar, item, side, !on);
                if (switches.Length > 0)
                    foreach (string what in new[] { handle, side.TouchPlace != null ? Path(side.TouchPlace, avatar.transform) : null })
                        if (what != null) AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(what, typeof(GameObject), "m_IsActive"), Line(new[] { (0f, on ? 1f : 0f), (1f, on ? 1f : 0f) }));
                return Own(c, clip);
            }
            var slide = State(c, machine, "slide", Clip(true), 1, writeDefaults);
            slide.timeParameterActive = true;
            slide.timeParameter = side.At;
            machine.defaultState = slide;
            if (switches.Length > 0)
            {
                foreach (string on in switches) AddBool(c, on, true);
                var off = State(c, machine, "off", Clip(false), 2, writeDefaults);
                foreach (string on in switches) Go(c, slide, off, (AnimatorConditionMode.IfNot, 0f, on));
                Go(c, off, slide, switches.Select(on => (AnimatorConditionMode.If, 0f, on)).ToArray());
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
            // the avatar's own layers say it: an empty clip lets their value through
            var covered = State(c, machine, "covered", Clip("", driven ? (float?)null : bare.Worn), 1, writeDefaults);
            var bareState = State(c, machine, "bare", Clip(" bare", 0f), 2, writeDefaults);
            machine.defaultState = covered;
            var back = new List<List<(AnimatorConditionMode, float, string)>> { new List<(AnimatorConditionMode, float, string)>() };
            foreach (var (_, side, from) in bare.When)
            {
                var switches = menu ? new[] { side.Switch, All } : new string[0];
                Go(c, covered, bareState, switches.Select(on => (AnimatorConditionMode.If, 0f, on)).Prepend((AnimatorConditionMode.Greater, from, side.At)).ToArray());
                // back when none of them is past it any more
                var options = switches.Select(on => (AnimatorConditionMode.IfNot, 0f, on)).Prepend((AnimatorConditionMode.Less, from, side.At)).ToList();
                back = back.SelectMany(x => options.Select(y => x.Contains(y) ? x : x.Append(y).ToList())).ToList();
            }
            foreach (var way in back) Go(c, bareState, covered, way.ToArray());
            c.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = machine, defaultWeight = 1f });
        }

        private static AnimatorState State(AnimatorController c, AnimatorStateMachine machine, string name, Motion motion, int row, bool writeDefaults)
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

        /// <summary>Whether the other players get it, once it is there.</summary>
        private static bool AddExpr(VRCExpressionParameters prms, string name, VRCExpressionParameters.ValueType type, float worth, bool saved, bool synced)
        {
            var list = (prms.parameters ?? new VRCExpressionParameters.Parameter[0]).ToList();
            var had = list.FirstOrDefault(p => p.name == name);
            if (had != null) return had.networkSynced;
            list.Add(new VRCExpressionParameters.Parameter { name = name, valueType = type, saved = saved, networkSynced = synced, defaultValue = worth });
            prms.parameters = list.ToArray();
            return synced;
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
