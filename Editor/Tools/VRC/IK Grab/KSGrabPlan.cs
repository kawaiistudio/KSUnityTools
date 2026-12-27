#if UNITY_2022_1_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Constraint.Components;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>What can be taken on an avatar, read from its humanoid rig. It only looks: the window, the check and the upload use the same.</summary>
    internal sealed class KSGrabPlan
    {
        internal enum Kind { Head, Arm, Leg, Torso }

        internal sealed class Part
        {
            public Kind Kind;
            public string Key;                  // in the names of the bones, the layers and the parameters
            public string Title;                // in the window: an English sentence, translated where it is shown
            public Transform[] Bones;           // the ones that will turn, from the body to the end. The torso: the hips, which will move
            public Vector3 End;                 // where a hand takes it: in the hand, in the foot, in the middle of the head. The torso: the higher handle
            public readonly List<(Transform bone, int of)> Clothes = new List<(Transform, int)>();       // sleeves that hang on the shoulder and only follow the arm by their physics: each with the bone of the limb it lies on
            public string Why;                  // why it cannot be taken on this avatar; null when it can
        }

        internal readonly List<Part> Parts = new List<Part>();
        internal KSTouchBuilder.Skeleton Skeleton;
        internal Transform Belly;               // the bone the higher handle of the torso goes with
        internal string Why;                    // nothing can be taken at all

        internal static bool Wanted(KSIKGrab s, Kind kind) => kind == Kind.Head ? s.head : kind == Kind.Arm ? s.arms : kind == Kind.Leg ? s.legs : s.torso;

        internal static void Want(KSIKGrab s, Kind kind, bool on)
        {
            if (kind == Kind.Head) s.head = on; else if (kind == Kind.Arm) s.arms = on; else if (kind == Kind.Leg) s.legs = on; else s.torso = on;
        }

        internal static KSGrabPlan Read(GameObject avatar)
        {
            var plan = new KSGrabPlan();
            var sk = plan.Skeleton = KSTouchBuilder.ReadSkeleton(avatar);
            if (!sk.Humanoid) { plan.Why = KSGrabText.Say("This avatar has no humanoid rig: IK Grab needs one."); return plan; }
            var animator = avatar.GetComponent<Animator>();
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            var up = avatar.transform.up;
            float size = sk.Size;

            var neck = B(HumanBodyBones.Neck);
            // a rig may have no neck: the head then turns by itself
            plan.Parts.Add(new Part { Kind = Kind.Head, Key = "Head", Title = "Head", Bones = neck != null && sk.Head.IsChildOf(neck) ? new[] { neck, sk.Head } : new[] { sk.Head }, End = sk.Head.position + up * 0.1f * size });
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "Left" : "Right";
                var hand = sk.Hand[i];
                var finger = B(i == 0 ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal) ?? B(i == 0 ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                var points = (finger != null ? finger.position - hand.position : hand.position - sk.ArmLower[i].position).normalized;
                plan.Parts.Add(new Part { Kind = Kind.Arm, Key = side + "Arm", Title = side + " arm", Bones = new[] { sk.ArmUpper[i], sk.ArmLower[i] }, End = hand.position + points * 0.04f * size });
            }
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "Left" : "Right";
                var foot = sk.Foot[i];
                var toes = B(i == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                bool there = toes != null && (toes.position - foot.position).magnitude > 0.03f * size;
                plan.Parts.Add(new Part { Kind = Kind.Leg, Key = side + "Leg", Title = side + " leg", Bones = new[] { sk.LegUpper[i], sk.LegLower[i] }, End = there ? Vector3.Lerp(foot.position, toes.position, 0.5f) : foot.position + avatar.transform.forward * 0.05f * size });
            }
            // the higher handle of the torso, in the belly: near the hips the strands of a coat or a skirt are taken instead
            var top = neck != null ? neck : sk.Head;
            var trunk = top.position - sk.Hips.position;
            plan.Belly = sk.Hips;
            foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                if (B(b) != null && Vector3.Dot(B(b).position - sk.Hips.position, trunk) <= 0.4f * trunk.sqrMagnitude) plan.Belly = B(b);
            plan.Parts.Add(new Part { Kind = Kind.Torso, Key = "Torso", Title = "Torso", Bones = new[] { sk.Hips }, End = sk.Hips.position + trunk * 0.4f });

            // what already moves these bones: another grab system, or a constraint of the avatar
            var held = new Dictionary<Transform, Component>();
            foreach (var c in avatar.GetComponentsInChildren<VRCConstraintBase>(true)) if (!(c is VRCScaleConstraint)) held[c.TargetTransform != null ? c.TargetTransform : c.transform] = c;
            foreach (var c in avatar.GetComponentsInChildren<IConstraint>(true)) if (!(c is ScaleConstraint)) held[((Component)c).transform] = (Component)c;
            foreach (var part in plan.Parts)
            {
                var bone = part.Bones.FirstOrDefault(held.ContainsKey);
                if (bone != null) part.Why = KSGrabText.Say("the bone \"{0}\" already follows something else ({1})", bone.name, held[bone].GetType().Name);
                for (int i = 1; i < part.Bones.Length && part.Why == null; i++)
                    if (!part.Bones[i].IsChildOf(part.Bones[i - 1])) part.Why = KSGrabText.Say("its bones are not one under the other");
            }
            plan.FindClothes(avatar, held);
            return plan;
        }

        /// <summary>
        /// Some sleeves are not under the arm: their bones hang on the shoulder, in the same places as those of the arm, and a PhysBone with colliders pushes them along.
        /// PhysBones are worked out before the arm goes where a friend holds it, so these sleeves would stay behind: as long as the limb is held, they are turned with it.
        /// Only bones that lie in the limb itself count, which a skirt, a coat or hair never do.
        /// </summary>
        private void FindClothes(GameObject avatar, Dictionary<Transform, Component> held)
        {
            var roots = avatar.GetComponentsInChildren<VRCPhysBoneBase>(true).Select(p => p.GetRootTransform()).Where(t => t != null && t.IsChildOf(avatar.transform)).Distinct().ToList();
            foreach (var part in Parts.Where(p => p.Why == null && (p.Kind == Kind.Arm || p.Kind == Kind.Leg)))
                for (int i = 0; i < part.Bones.Length; i++)
                {
                    var joint = part.Bones[i].position;
                    var way = (i + 1 < part.Bones.Length ? part.Bones[i + 1].position : part.End) - joint;
                    float length = way.magnitude, near = 0.12f * length;
                    way = way.normalized;
                    bool Along(Transform t) { var v = t.position - joint; float far = Vector3.Dot(v, way); return far > 0.35f * length && far < 1.3f * length && (v - way * far).magnitude < near; }
                    foreach (var root in roots)
                    {
                        if (root.IsChildOf(part.Bones[0])) continue;
                        foreach (var t in root.GetComponentsInChildren<Transform>(true))
                        {
                            if ((t.position - joint).magnitude > near || held.ContainsKey(t) || part.Bones[0].IsChildOf(t) || t.IsChildOf(part.Bones[0])) continue;
                            if (part.Clothes.Any(c => c.of == i && t.IsChildOf(c.bone))) break;
                            // the second bone of a sleeve is known by the first one; alone, it has to run along the limb
                            if (!part.Clothes.Any(c => c.of == i - 1 && t.IsChildOf(c.bone)) && !t.GetComponentsInChildren<Transform>(true).Any(Along)) continue;
                            part.Clothes.Add((t, i));
                            break;
                        }
                    }
                }
        }
    }
}
#endif
