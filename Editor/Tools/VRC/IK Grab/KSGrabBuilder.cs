#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;
using static KawaiiStudio.VRC.IKGrab.KSGrabText;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>What was built.</summary>
    internal sealed class KSGrabReport
    {
        /// <summary>One place a hand can take: the PhysBone, which of its bones, and where it is in the scene.</summary>
        internal sealed class Handle
        {
            public KSGrabPlan.Part Part;
            public VRCPhysBone Bone;
            public Transform On;
            public Vector3 Offset;
        }

        internal readonly List<Handle> Handles = new List<Handle>();
        internal readonly List<string> Warnings = new List<string>();
        internal int Constraints, ParameterBits;
        internal bool Menu;
    }

    /// <summary>
    /// Puts IK Grab on an avatar: the throwaway copy the VRChat SDK uploads, or the one Play mode runs.
    ///
    /// A limb has a second set of bones next to the true ones, with a PhysBone that other players can take. As long as nobody does,
    /// these bones turn with the true ones, wherever the wearer moves. Taken, it is the other way round: the true bones turn with
    /// them. Only rotations are copied, so a limb never gets longer, and the hand and the foot stay as they are at the end of it.
    ///
    /// The torso has two handles, one in the hips and one in the belly. Each is a bone that goes up and comes back to where it
    /// started, so that it can be pulled any way. Taken, the hips go where the handle goes, and the whole body hangs on the hips.
    ///
    /// The FX layers read the PhysBones' own "is grabbed" and "is posed", which VRChat gives to everyone in the room. The avatar in
    /// the scene, its controller, its menu and its parameters are only read.
    /// </summary>
    internal static class KSGrabBuilder
    {
        internal const string Folder = "Assets/Kawaii Studio/Generated/IK Grab";
        internal const string Mark = "KS Grab ", Grab = "KS_Grab", Pose = "KS_GrabPose", Torso = "KS_GrabTorso";
        private const string Hips = "KS_Grab_Hips", Belly = "KS_Grab_Belly";
        // metres, for someone 1.6 m tall
        private const float LimbRadius = 0.025f, HipsRadius = 0.025f, BellyRadius = 0.1f, Loop = 0.5f;

        internal static KSGrabReport Apply(GameObject avatar, KSIKGrab s, Action<UnityEngine.Object> keep, string folder)
        {
            var report = new KSGrabReport();
            var plan = KSGrabPlan.Read(avatar);
            if (plan.Why != null) { report.Warnings.Add(plan.Why); return report; }
            var parts = new List<KSGrabPlan.Part>();
            foreach (var part in plan.Parts.Where(p => KSGrabPlan.Wanted(s, p.Kind)))
                if (part.Why == null) parts.Add(part); else report.Warnings.Add(Say("{0}: left as it is, {1}.", Say(part.Title), part.Why));
            if (parts.Count == 0) return report;

            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null) { report.Warnings.Add(Say("No avatar descriptor: nothing would drive the handles.")); return report; }
            var files = KSGrabFiles.Open(descriptor, folder, keep, out string why);
            if (files == null) { report.Warnings.Add(why); return report; }

            float size = plan.Skeleton.Size;
            var limbs = parts.Where(p => p.Kind != KSGrabPlan.Kind.Torso).ToList();
            files.Bool(Grab, true); files.Bool(Pose, false); files.Bool(Torso, true);
            foreach (var part in limbs) Limb(avatar, part, s, size, files, report);
            if (limbs.Count > 0) Switch(files, report.Handles.Select(h => h.Bone).ToList());
            var trunk = parts.FirstOrDefault(p => p.Kind == KSGrabPlan.Kind.Torso);
            if (trunk != null) Trunk(avatar, plan, trunk, s, size, files, report);

            var switches = Switches(limbs.Count > 0, trunk != null);
            report.Menu = KSGrabFiles.Room(descriptor, switches.Count);
            if (report.Menu) report.ParameterBits = files.Switches(switches, report.Warnings);
            else report.Warnings.Add(Say("No parameter room for the {0} switches: IK Grab works, without its GRAB button in the menu.", switches.Count));
            UnityEditor.EditorUtility.SetDirty(files.Fx);
            return report;
        }

        /// <summary>What the GRAB button of the avatar's menu opens: the parameter, how it is the first time the avatar is worn, and the name, which is also its picture's.
        /// "Grab" is for everything; the torso has its own only when something else can be taken too.</summary>
        internal static List<(string parameter, bool worth, string name)> Switches(bool limbs, bool torso)
        {
            var all = new List<(string, bool, string)> { (Grab, true, "Grab") };
            if (limbs) all.Add((Pose, false, "Pose"));
            if (limbs && torso) all.Add((Torso, true, "Torso"));
            return all;
        }

        // ------------------------------------------------------------------ the limbs

        private static void Limb(GameObject avatar, KSGrabPlan.Part part, KSIKGrab s, float size, KSGrabFiles files, KSGrabReport report)
        {
            var bones = part.Bones;
            var second = new Transform[bones.Length];
            for (int i = 0; i < bones.Length; i++) second[i] = Beside(bones[i], i == 0 ? bones[0].parent : second[i - 1], part.Key + " " + (i + 1));
            var end = second[second.Length - 1];
            LeaveOut(avatar, second[0]);

            var p = Handle(second[0], "KS_Grab_" + part.Key);
            p.radius = LimbRadius * size * s.reach / Scale(second[0]);
            p.endpointPosition = end.InverseTransformPoint(part.End);
            p.grabMovement = 0.5f;
            p.allowPosing = VRCPhysBoneBase.AdvancedBool.Other;
            p.poseFilter.allowSelf = false;
            p.poseFilter.allowOthers = false;

            var follow = second.Select((t, i) => Turn(t, bones[i], true)).ToList();
            var lead = bones.Select((t, i) => Turn(t, second[i], false)).ToList();
            // sleeves that are beside the arm: while it is held, they go with a mark under the bone they lie on
            var clothes = new List<VRCParentConstraint>();
            foreach (var (cloth, of) in part.Clothes)
            {
                var mark = new GameObject(Mark + part.Key + " Clothes " + (clothes.Count + 1)).transform;
                mark.SetParent(bones[of], false);
                mark.SetPositionAndRotation(cloth.position, cloth.rotation);
                LeaveOut(avatar, mark);
                var c = cloth.gameObject.AddComponent<VRCParentConstraint>();
                Set(c, mark, false);
                clothes.Add(c);
            }
            report.Constraints += follow.Count + lead.Count + clothes.Count;
            report.Handles.Add(new KSGrabReport.Handle { Part = part, Bone = p, On = end, Offset = p.endpointPosition });

            string held = p.parameter + "_IsGrabbed", left = p.parameter + "_IsPosed";
            files.Bool(held, false); files.Bool(left, false);
            var layer = files.Layer(Mark + part.Key);
            IEnumerable<(Component, string, float)> Values(bool on) => lead.Cast<Component>().Concat(clothes).Select(c => (c, "m_Enabled", on ? 1f : 0f)).Concat(follow.Select(c => ((Component)c, "m_Enabled", on ? 0f : 1f)));
            var free = files.State(layer, "Free", Values(false));
            var taken = files.State(layer, "Taken", Values(true));
            files.Goes(layer, taken, (held, true), (Grab, true));
            files.Goes(layer, taken, (left, true), (Pose, true), (Grab, true));
            files.Goes(layer, free, (Grab, false));
            files.Goes(layer, free, (held, false), (left, false));
            files.Goes(layer, free, (held, false), (Pose, false));
        }

        /// <summary>The switches of the limbs. Turning "Pose" off lets go of what was left in the air: the PhysBones stop a moment, which is what empties them.</summary>
        private static void Switch(KSGrabFiles files, List<VRCPhysBone> bones)
        {
            var layer = files.Layer(Mark + "Switch");
            IEnumerable<(Component, string, float)> Values(bool on, bool pose) =>
                bones.SelectMany(b => new (Component, string, float)[] { (b, "m_Enabled", on ? 1f : 0f), (b, "poseFilter.allowOthers", pose ? 1f : 0f) });
            var grab = files.State(layer, "Grab", Values(true, false));
            var pose = files.State(layer, "Grab and pose", Values(true, true));
            var drop = files.State(layer, "Let go", Values(false, false));
            var off = files.State(layer, "Off", Values(false, false));
            layer.defaultState = grab;
            files.Goes(layer, off, (Grab, false));
            files.Goes(off, grab, 0f, (Grab, true));
            files.Goes(grab, pose, 0f, (Pose, true));
            files.Goes(pose, drop, 0f, (Pose, false));
            files.Goes(drop, grab, 0.2f);
        }

        // ------------------------------------------------------------------ the torso

        private static void Trunk(GameObject avatar, KSGrabPlan plan, KSGrabPlan.Part part, KSIKGrab s, float size, KSGrabFiles files, KSGrabReport report)
        {
            var hips = part.Bones[0];
            var up = hips.parent;
            var added = new List<Transform>();
            Transform New(string name, Transform under, Vector3 at)
            {
                var t = new GameObject(Mark + name).transform;
                t.SetParent(under, false);
                t.position = at;
                if (under == up || under == plan.Belly) added.Add(t);
                return t;
            }

            var away = avatar.transform.up * Loop * size;
            (VRCPhysBone bone, Transform end, List<Behaviour> follow) Ring(string name, Transform place, float radius, string parameter)
            {
                var first = New(name + " 1", up, place.position);
                var far = New(name + " 2", first, place.position + away);
                var end = New(name + " 3", far, place.position);
                var p = Handle(first, parameter);
                p.radius = radius * size * s.reach / Scale(first);
                p.radiusCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.89f, 0f), new Keyframe(0.9f, 1f), new Keyframe(1f, 1f));       // only its end can be taken
                p.endpointPosition = end.InverseTransformPoint(end.position + avatar.transform.up * 0.002f * size);
                p.grabMovement = 1f;
                p.maxStretch = 5f;
                p.allowPosing = VRCPhysBoneBase.AdvancedBool.False;
                p.grabFilter.allowSelf = s.ownHands;
                report.Handles.Add(new KSGrabReport.Handle { Part = part, Bone = p, On = end });
                return (p, end, new List<Behaviour> { Go(first, place, true), Go(end, place, true) });
            }

            var low = Ring("Hips", hips, HipsRadius, Hips);
            var belly = New("Belly", plan.Belly, part.End);
            var high = Ring("Belly", belly, BellyRadius, Belly);
            // where the hips are while the belly is held: it goes with that handle, from where the hips were when it was taken
            var carrier = New("Carrier", up, part.End);
            Go(carrier, high.end, true);
            var below = New("Below", carrier, hips.position);
            high.follow.Add(Go(below, hips, true));
            var carried = Go(hips, low.end, false);
            carried.Sources.Add(new VRCConstraintSource(below, 0f, Vector3.zero, Vector3.zero));
            report.Constraints += 7;
            foreach (var t in added) LeaveOut(avatar, t);

            files.Bool(Hips + "_IsGrabbed", false); files.Bool(Belly + "_IsGrabbed", false);
            var layer = files.Layer(Mark + "Torso");
            IEnumerable<(Component, string, float)> Values(bool hip, bool bel) =>
                low.follow.Select(c => ((Component)c, "m_Enabled", hip ? 0f : 1f)).Concat(high.follow.Select(c => ((Component)c, "m_Enabled", bel ? 0f : 1f)))
                    .Append((carried, "m_Enabled", hip || bel ? 1f : 0f)).Append((carried, "Sources.source0.Weight", bel ? 0f : 1f)).Append((carried, "Sources.source1.Weight", bel ? 1f : 0f));
            var free = files.State(layer, "Free", Values(false, false));
            var byHips = files.State(layer, "Taken by the hips", Values(true, false));
            var byBelly = files.State(layer, "Taken by the belly", Values(false, true));
            files.Goes(layer, byHips, (Hips + "_IsGrabbed", true), (Belly + "_IsGrabbed", false));
            files.Goes(layer, byBelly, (Belly + "_IsGrabbed", true));
            files.Goes(layer, free, (Hips + "_IsGrabbed", false), (Belly + "_IsGrabbed", false));

            var turn = files.Layer(Mark + "Torso Switch");
            IEnumerable<(Component, string, float)> Bones(bool on) => new[] { low.bone, high.bone }.Select(b => ((Component)b, "m_Enabled", on ? 1f : 0f));
            var yes = files.State(turn, "On", Bones(true));
            var no = files.State(turn, "Off", Bones(false));
            turn.defaultState = yes;
            files.Goes(turn, yes, (Torso, true), (Grab, true));
            files.Goes(turn, no, (Torso, false));
            files.Goes(turn, no, (Grab, false));
        }

        // ------------------------------------------------------------------ the pieces

        /// <summary>A bone in the same place as a true one, turned and sized the same.</summary>
        private static Transform Beside(Transform bone, Transform under, string name)
        {
            var t = new GameObject(Mark + name).transform;
            t.SetParent(under, false);
            t.SetPositionAndRotation(bone.position, bone.rotation);
            Vector3 mine = t.lossyScale, his = bone.lossyScale;
            t.localScale = new Vector3(his.x / Safe(mine.x), his.y / Safe(mine.y), his.z / Safe(mine.z));
            return t;
        }

        /// <summary>A PhysBone that other players can take, that nothing else moves: no gravity, no spring, no collision, and it stays with the avatar.</summary>
        private static VRCPhysBone Handle(Transform root, string parameter)
        {
            var p = root.gameObject.AddComponent<VRCPhysBone>();
            p.rootTransform = root;
            p.multiChildType = VRCPhysBoneBase.MultiChildType.First;
            p.integrationType = VRCPhysBoneBase.IntegrationType.Advanced;
            p.pull = 1f; p.spring = 0f; p.stiffness = 0f; p.gravity = 0f; p.immobile = 1f;
            p.allowCollision = VRCPhysBoneBase.AdvancedBool.False;
            p.allowGrabbing = VRCPhysBoneBase.AdvancedBool.Other;
            p.grabFilter.allowSelf = false;
            p.grabFilter.allowOthers = true;
            p.isAnimated = true;
            p.resetWhenDisabled = true;
            p.parameter = parameter;
            return p;
        }

        private static VRCRotationConstraint Turn(Transform who, Transform with, bool on) { var c = who.gameObject.AddComponent<VRCRotationConstraint>(); Set(c, with, on); return c; }
        private static VRCPositionConstraint Go(Transform who, Transform with, bool on) { var c = who.gameObject.AddComponent<VRCPositionConstraint>(); Set(c, with, on); return c; }

        private static void Set(VRCConstraintBase c, Transform with, bool on)
        {
            c.Sources.Add(new VRCConstraintSource(with, 1f, Vector3.zero, Vector3.zero));
            c.Locked = true;
            c.IsActive = true;
            c.enabled = on;
        }

        /// <summary>A PhysBone of the avatar that starts higher up takes everything under it: hair or a skirt set up from the hips must not swing the new bones.</summary>
        private static void LeaveOut(GameObject avatar, Transform added)
        {
            foreach (var p in avatar.GetComponentsInChildren<VRCPhysBoneBase>(true))
            {
                var root = p.rootTransform != null ? p.rootTransform : p.transform;
                if (root == added || !added.IsChildOf(root)) continue;
                bool already = false;
                for (var t = added; t != null && t != root; t = t.parent) already |= p.ignoreTransforms.Contains(t);
                if (!already) p.ignoreTransforms.Add(added);
            }
        }

        // the radius of a PhysBone is counted in the size of its own bone: rigs from Blender are often a hundred times larger, or smaller
        private static float Scale(Transform t) { var l = t.lossyScale; return Safe(Mathf.Max(Mathf.Abs(l.x), Mathf.Abs(l.y), Mathf.Abs(l.z))); }
        private static float Safe(float v) => Mathf.Abs(v) < 1e-6f ? 1f : v;
    }
}
#endif
