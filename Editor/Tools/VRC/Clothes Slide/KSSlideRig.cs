#if UNITY_2022_1_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using VRC.SDK3.Dynamics.PhysBone.Components;
using KawaiiStudio.VRC.TouchFolds;
using Region = KawaiiStudio.VRC.TouchFolds.KSTouchBuilder.Region;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// The bones clothes bring with them. A sleeve often has its own arm bones, hung from the shoulder next to the real arm, and
    /// a wide cuff has bones that swing. Here each bone gets the limb it really is on.
    /// </summary>
    internal sealed class KSSlideRig
    {
        /// <summary>As in the skeleton, with the sleeve bones that hang from a shoulder given to their arm.</summary>
        internal readonly Dictionary<Transform, (Region region, int side)> Regions;
        /// <summary>The clothes' own bones on a forearm, a hand or a shin: what they carry keeps them, and so keeps swinging.</summary>
        internal readonly HashSet<Transform> Own = new HashSet<Transform>();
        /// <summary>
        /// The clothes' bones that are not under the limb they go with, parents first. In game something carries them there: the
        /// avatar maker's PhysBones for a sleeve hung from the shoulder, Modular Avatar or VRCFury for an outfit that is still to be
        /// joined. Outside Play mode nothing does.
        /// </summary>
        internal readonly List<(Transform bone, Transform limb)> Followers = new List<(Transform, Transform)>();

        private static readonly ConditionalWeakTable<KSTouchBuilder.Skeleton, KSSlideRig> Known = new ConditionalWeakTable<KSTouchBuilder.Skeleton, KSSlideRig>();
        internal static KSSlideRig Of(KSTouchBuilder.Skeleton sk) => Known.GetValue(sk, x => new KSSlideRig(x));

        private KSSlideRig(KSTouchBuilder.Skeleton sk)
        {
            Regions = new Dictionary<Transform, (Region, int)>(sk.Regions);
            if (!sk.Humanoid) return;
            var guests = Guests(sk);
            var animator = sk.Root.GetComponent<Animator>();
            var sleeves = new HashSet<Transform>();
            for (int i = 0; i < 2; i++)
            {
                var shoulder = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
                if (shoulder == null) shoulder = sk.ArmUpper[i].parent;                 // a rig without shoulders
                if (shoulder == null) continue;
                Vector3 start = sk.At(sk.ArmUpper[i]), elbow = sk.At(sk.ArmLower[i]), wrist = sk.At(sk.Hand[i]);
                float upper = (elbow - start).magnitude, lower = (wrist - elbow).magnitude;
                if (upper < 0.004f || lower < 0.004f) continue;
                // the parents come first
                foreach (var from in guests.Where(x => x.Value == shoulder).Select(x => x.Key).Prepend(shoulder).ToList())
                foreach (var t in from.GetComponentsInChildren<Transform>(true))
                {
                    var root = sk.At(from);
                    if (t == from || sleeves.Contains(t) || !Regions.TryGetValue(t, out var r) || (r.region != Region.Chest && r.region != Region.Torso)) continue;
                    var p = sk.At(t);
                    float a = Mathf.Clamp(Vector3.Dot(p - start, elbow - start) / upper, 0f, upper), b = Mathf.Clamp(Vector3.Dot(p - elbow, wrist - elbow) / lower, 0f, lower);
                    float onUpper = (p - Vector3.Lerp(start, elbow, a / upper)).magnitude, onLower = (p - Vector3.Lerp(elbow, wrist, b / lower)).magnitude;
                    bool child = sleeves.Contains(t.parent);
                    // a rig without shoulders has both arms under the chest
                    if (child && Regions[t.parent].side != i) continue;
                    // it starts where the arm does, not where the shoulder does, and close to it
                    if (!child && ((p - start).magnitude > (p - root).magnitude && a <= 0f || Mathf.Min(onUpper, onLower) > 0.06f * sk.Size)) continue;
                    var region = onUpper <= onLower ? Region.ArmUpper : b < lower ? Region.ArmLower : Region.Hand;
                    if (child && Regions[t.parent].region > region) region = Regions[t.parent].region;
                    Regions[t] = (region, i);
                    sleeves.Add(t);
                }
            }
            foreach (var t in sk.Root.GetComponentsInChildren<Transform>(true))
            {
                if (guests.TryGetValue(t, out var same)) { Followers.Add((t, same)); continue; }
                if (!sleeves.Contains(t)) continue;
                var (region, side) = Regions[t];
                if (sleeves.Contains(t.parent) && (Regions[t.parent].region == Region.ArmUpper) == (region == Region.ArmUpper)) continue;
                Followers.Add((t, region == Region.ArmUpper ? sk.ArmUpper[side] : sk.ArmLower[side]));
            }
            bool Far(Transform t) => Regions.TryGetValue(t, out var r) && (r.region == Region.ArmLower || r.region == Region.Hand || r.region == Region.LegLower);
            foreach (var t in sleeves) if (Far(t)) Own.Add(t);
            var body = new HashSet<Transform>(new[] { sk.Hips, sk.Chest, sk.Head }.Concat(sk.ArmUpper).Concat(sk.ArmLower).Concat(sk.Hand).Concat(sk.LegUpper).Concat(sk.LegLower).Concat(sk.Foot));
            foreach (var bone in sk.Root.GetComponentsInChildren<VRCPhysBone>(true))
            {
                var root = bone.rootTransform != null ? bone.rootTransform : bone.transform;
                if (!Far(root)) continue;
                var swings = root.GetComponentsInChildren<Transform>(true);
                if (swings.Any(body.Contains)) continue;
                foreach (var t in swings) if (bone.ignoreTransforms == null || !bone.ignoreTransforms.Any(x => x != null && t.IsChildOf(x))) Own.Add(t);
            }
        }

        /// <summary>Puts them there while a preview bends the avatar. Made before it is bent, used after each new pose.</summary>
        internal sealed class Carrier
        {
            private readonly List<(Transform bone, Transform limb, Vector3 at, Quaternion turn)> _all = new List<(Transform, Transform, Vector3, Quaternion)>();

            internal Carrier(KSTouchBuilder.Skeleton sk)
            {
                if (!sk.Humanoid) return;
                foreach (var (bone, limb) in Of(sk).Followers)
                    _all.Add((bone, limb, limb.InverseTransformPoint(bone.position), Quaternion.Inverse(limb.rotation) * bone.rotation));
            }

            internal void Apply()
            {
                foreach (var x in _all) if (x.bone != null && x.limb != null) x.bone.SetPositionAndRotation(x.limb.TransformPoint(x.at), x.limb.rotation * x.turn);
            }
        }

        /// <summary>
        /// The bones of an outfit that Modular Avatar or VRCFury joins to the avatar's at upload: until then it has a whole
        /// skeleton of its own. Each bone is given the limb of the avatar's bone it stands on, by its name first, then by its place.
        /// </summary>
        private Dictionary<Transform, Transform> Guests(KSTouchBuilder.Skeleton sk)
        {
            var map = new Dictionary<Transform, Transform>();
            var guests = new HashSet<Transform>();
            foreach (var r in sk.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in r.bones)
                    for (var t = b; t != null && t != sk.Root && sk.Regions.TryGetValue(t, out var x) && x.region == Region.None && guests.Add(t); t = t.parent) { }
            if (guests.Count == 0) return map;
            string Plain(string name) => new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            var own = sk.Regions.Where(x => x.Value.region != Region.None && x.Key.IsChildOf(sk.Hips)).Select(x => (bone: x.Key, name: Plain(x.Key.name), at: sk.At(x.Key))).ToList();
            var joints = sk.ArmUpper.Concat(sk.ArmLower).Concat(sk.Hand).Concat(sk.LegUpper).Concat(sk.LegLower).Concat(sk.Foot).Append(sk.Hips).Append(sk.Chest).ToList();
            // the parents come first
            foreach (var t in sk.Root.GetComponentsInChildren<Transform>(true))
            {
                if (!guests.Contains(t)) continue;
                string name = Plain(t.name);
                var at = sk.At(t);
                Transform above = null;
                for (var p = t.parent; p != null && p != sk.Root && above == null; p = p.parent) map.TryGetValue(p, out above);
                bool Fits(Transform bone) => above == null || (bone != above && bone.IsChildOf(above));
                var same = own.Where(x => x.name.Length >= 3 && (x.name == name || name.Contains(x.name)) && (x.at - at).magnitude < 0.06f * sk.Size && Fits(x.bone))
                              .OrderByDescending(x => x.name.Length).ThenBy(x => (x.at - at).sqrMagnitude).Select(x => x.bone).FirstOrDefault();
                if (same == null) same = joints.Where(x => (sk.At(x) - at).magnitude < 0.012f * sk.Size && Fits(x)).OrderBy(x => (sk.At(x) - at).sqrMagnitude).FirstOrDefault();
                if (same != null) map[t] = same;
                // what the outfit adds follows the bone it hangs from
                var on = same ?? above;
                if (on != null) Regions[t] = sk.Regions[on];
            }
            return map;
        }
    }
}
#endif
