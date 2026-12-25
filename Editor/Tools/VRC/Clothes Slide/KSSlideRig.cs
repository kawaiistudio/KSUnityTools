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

        private static readonly ConditionalWeakTable<KSTouchBuilder.Skeleton, KSSlideRig> Known = new ConditionalWeakTable<KSTouchBuilder.Skeleton, KSSlideRig>();
        internal static KSSlideRig Of(KSTouchBuilder.Skeleton sk) => Known.GetValue(sk, x => new KSSlideRig(x));

        private KSSlideRig(KSTouchBuilder.Skeleton sk)
        {
            Regions = new Dictionary<Transform, (Region, int)>(sk.Regions);
            if (!sk.Humanoid) return;
            var animator = sk.Root.GetComponent<Animator>();
            var sleeves = new HashSet<Transform>();
            for (int i = 0; i < 2; i++)
            {
                var shoulder = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
                if (shoulder == null) shoulder = sk.ArmUpper[i].parent;                 // a rig without shoulders
                if (shoulder == null) continue;
                Vector3 start = sk.At(sk.ArmUpper[i]), elbow = sk.At(sk.ArmLower[i]), wrist = sk.At(sk.Hand[i]), root = sk.At(shoulder);
                float upper = (elbow - start).magnitude, lower = (wrist - elbow).magnitude;
                if (upper < 0.004f || lower < 0.004f) continue;
                // the parents come first
                foreach (var t in shoulder.GetComponentsInChildren<Transform>(true))
                {
                    if (t == shoulder || sleeves.Contains(t) || !sk.Regions.TryGetValue(t, out var r) || (r.region != Region.Chest && r.region != Region.Torso)) continue;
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
    }
}
#endif
