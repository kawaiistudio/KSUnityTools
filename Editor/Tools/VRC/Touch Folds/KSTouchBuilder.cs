#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Dynamics.Contact.Components;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>What was done to an avatar, for the window, the console and the tests.</summary>
    internal sealed class KSTouchReport
    {
        public readonly List<KSPatch> Shaders = new List<KSPatch>();
        public readonly List<string> Warnings = new List<string>();
        public int Contacts, Surfaces;
        public KSTouchBuilder.Skeleton Skeleton;
        public bool Folds;
        public readonly List<UnityEngine.Object> Made = new List<UnityEngine.Object>();
    }

    /// <summary>
    /// Puts Touch and Folds in an avatar: the throwaway copy the VRChat SDK uploads, or the copy the preview shows. The
    /// avatar in your scene, its meshes, its materials and its shaders are only read.
    /// </summary>
    internal static class KSTouchBuilder
    {
        // ------------------------------------------------------------------ the skeleton

        internal enum Region { None, Torso, Hips, Chest, Head, ArmUpper, ArmLower, Hand, LegUpper, LegLower }

        internal sealed class Joint
        {
            public Vector3 Pivot;                    // avatar space, rest pose
            public Vector3 Axis = Vector3.down;      // towards the end of the limb that bends
            public float Radius = 0.05f, Length = 0.3f;
            public bool Valid;
        }

        internal sealed class Skeleton
        {
            public Transform Root;
            public Matrix4x4 ToAvatar;                // world -> avatar space, metres: the root's scale stays in the numbers
            public Transform Hips, Chest, Head;
            public readonly Transform[] ArmUpper = new Transform[2], ArmLower = new Transform[2], Hand = new Transform[2];
            public readonly Transform[] LegUpper = new Transform[2], LegLower = new Transform[2], Foot = new Transform[2], Eye = new Transform[2];
            public readonly Joint[] Joints = Enumerable.Range(0, 9).Select(_ => new Joint()).ToArray();
            public readonly Dictionary<Transform, (Region region, int side)> Regions = new Dictionary<Transform, (Region, int)>();
            public bool Humanoid;
            public float Height = 1.5f;

            /// <summary>1 for someone 1.6 m tall: what the lengths given for a body are multiplied by.</summary>
            public float Size => Mathf.Clamp(Height / 1.6f, 0.1f, 3f);
            public Vector3 At(Transform t) => ToAvatar.MultiplyPoint3x4(t.position);
        }

        internal static Skeleton ReadSkeleton(GameObject avatar)
        {
            var s = new Skeleton { Root = avatar.transform };
            s.ToAvatar = Matrix4x4.TRS(avatar.transform.position, avatar.transform.rotation, Vector3.one).inverse;
            var animator = avatar.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.isHuman) return s;
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            s.Hips = B(HumanBodyBones.Hips);
            s.Chest = B(HumanBodyBones.UpperChest) ?? B(HumanBodyBones.Chest) ?? B(HumanBodyBones.Spine);
            s.Head = B(HumanBodyBones.Head);
            for (int i = 0; i < 2; i++)
            {
                s.ArmUpper[i] = B(i == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                s.ArmLower[i] = B(i == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                s.Hand[i] = B(i == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                s.LegUpper[i] = B(i == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                s.LegLower[i] = B(i == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                s.Foot[i] = B(i == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                s.Eye[i] = B(i == 0 ? HumanBodyBones.LeftEye : HumanBodyBones.RightEye);
            }
            s.Humanoid = s.Hips != null && s.Chest != null && s.Head != null &&
                         s.ArmUpper.Concat(s.ArmLower).Concat(s.Hand).Concat(s.LegUpper).Concat(s.LegLower).Concat(s.Foot).All(t => t != null);
            if (!s.Humanoid) return s;
            s.Height = Mathf.Max(0.05f, s.At(s.Head).y - Mathf.Min(s.At(s.Foot[0]).y, s.At(s.Foot[1]).y)) * 1.12f;

            // every bone belongs to the nearest of these above it: twist bones, extra bones and accessories follow their limb
            var marks = new Dictionary<Transform, (Region, int)>
            {
                [s.Hips] = (Region.Hips, 0), [s.Head] = (Region.Head, 0)
            };
            foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
                if (B(b) != null) marks[B(b)] = (b == HumanBodyBones.Spine ? Region.Torso : Region.Chest, 0);
            for (int i = 0; i < 2; i++)
            {
                marks[s.ArmUpper[i]] = (Region.ArmUpper, i); marks[s.ArmLower[i]] = (Region.ArmLower, i); marks[s.Hand[i]] = (Region.Hand, i);
                marks[s.LegUpper[i]] = (Region.LegUpper, i); marks[s.LegLower[i]] = (Region.LegLower, i);
            }
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
            {
                var region = (Region.None, 0);
                for (var p = t; p != null && p != avatar.transform; p = p.parent) if (marks.TryGetValue(p, out var r)) { region = r; break; }
                s.Regions[t] = region;
            }

            void Set(int j, Transform pivot, Vector3 end)
            {
                var joint = s.Joints[j];
                joint.Pivot = s.At(pivot);
                var d = end - joint.Pivot;
                joint.Length = Mathf.Max(d.magnitude, 0.01f);
                joint.Axis = d / joint.Length;
                joint.Radius = joint.Length * 0.18f;
                joint.Valid = true;
            }
            for (int i = 0; i < 2; i++)
            {
                Set(0 + i, s.ArmUpper[i], s.At(s.ArmLower[i]));
                Set(2 + i, s.ArmLower[i], s.At(s.Hand[i]));
                Set(4 + i, s.LegUpper[i], s.At(s.LegLower[i]));
                Set(6 + i, s.LegLower[i], s.At(s.Foot[i]));
            }
            var spine = B(HumanBodyBones.Spine) ?? s.Chest;
            Set(8, spine, s.At(s.Chest) + Vector3.up * 0.01f);
            // the waist: between the hips and the chest, whatever the bones in between are
            s.Joints[8].Pivot = Vector3.Lerp(s.At(s.Hips), s.At(s.Chest), 0.45f);
            s.Joints[8].Axis = (s.At(s.Chest) - s.At(s.Hips)).normalized;
            s.Joints[8].Length = (s.At(s.Chest) - s.At(s.Hips)).magnitude;
            s.Joints[8].Radius = s.Height * 0.075f;
            return s;
        }

        // ------------------------------------------------------------------ the meshes

        internal sealed class Part
        {
            public KSTouchFolds.Surface Surface;
            public Renderer Renderer;
            public int Slot;
        }

        internal sealed class Skin
        {
            public Mesh Source;
            public Vector3[] Rest, Normals;
            public (float hand, float forearm, float[] region)[] Weights;       // region: index by (int)Region * 2 + side
        }

        /// <summary>The channels written in each mesh made here, for the tools that rework it afterwards in the same upload.</summary>
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, KSChannels> Baked = new System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, KSChannels>();

        private static Mesh MeshOf(Renderer r) =>
            r is SkinnedMeshRenderer s ? s.sharedMesh : r.TryGetComponent(out MeshFilter f) ? f.sharedMesh : null;

        internal static Mesh Readable(Mesh mesh)
        {
            var copy = UnityEngine.Object.Instantiate(mesh);
            copy.name = mesh.name;
            MeshUtility.SetMeshCompression(copy, ModelImporterMeshCompression.Off);      // it would round the numbers added below
            if (copy.isReadable) return copy;
            var so = new SerializedObject(copy);
            so.FindProperty("m_IsReadable").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            return copy;
        }

        /// <summary>The faces of a mesh. Unity logs an error when it is asked for those of lines or points (a glitter effect), so they are left out.</summary>
        internal static int[] Faces(Mesh mesh)
        {
            for (int i = 0; i < mesh.subMeshCount; i++)
                if (!HasFaces(mesh, i)) return Enumerable.Range(0, mesh.subMeshCount).SelectMany(x => Faces(mesh, x)).ToArray();
            return mesh.triangles;
        }

        internal static int[] Faces(Mesh mesh, int slot) => HasFaces(mesh, slot) ? mesh.GetTriangles(slot) : new int[0];
        private static bool HasFaces(Mesh mesh, int slot) => mesh.GetTopology(slot) == MeshTopology.Triangles || mesh.GetTopology(slot) == MeshTopology.Quads;

        internal static Skin ReadSkin(Renderer renderer, Mesh mesh, Skeleton sk)
        {
            var v = mesh.vertices;
            var skin = new Skin { Source = mesh, Rest = new Vector3[v.Length], Normals = new Vector3[v.Length], Weights = new (float, float, float[])[v.Length] };
            var normals = mesh.normals;
            if (normals.Length != v.Length) normals = new Vector3[v.Length];
            int regions = Enum.GetValues(typeof(Region)).Length * 2;
            var smr = renderer as SkinnedMeshRenderer;
            var bones = smr != null ? smr.bones : new Transform[0];
            var binds = mesh.bindposes;
            if (smr == null || bones.Length == 0 || binds.Length == 0 || mesh.boneWeights.Length == 0)
            {
                var m = sk.ToAvatar * renderer.transform.localToWorldMatrix;
                sk.Regions.TryGetValue(renderer.transform, out var at);
                for (int i = 0; i < v.Length; i++)
                {
                    skin.Rest[i] = m.MultiplyPoint3x4(v[i]);
                    skin.Normals[i] = KSTouchShape.Unit(m.MultiplyVector(normals[i]));
                    var region = new float[regions];
                    region[(int)at.region * 2 + at.side] = 1f;
                    skin.Weights[i] = (0f, 0f, region);
                }
                return skin;
            }
            var mats = new Matrix4x4[bones.Length];
            var of = new int[bones.Length];
            for (int b = 0; b < bones.Length; b++)
            {
                mats[b] = bones[b] != null && b < binds.Length ? sk.ToAvatar * bones[b].localToWorldMatrix * binds[b] : sk.ToAvatar * renderer.transform.localToWorldMatrix;
                of[b] = bones[b] != null && sk.Regions.TryGetValue(bones[b], out var r) ? (int)r.region * 2 + r.side : 0;
            }
            var counts = mesh.GetBonesPerVertex();
            var all = mesh.GetAllBoneWeights();
            for (int i = 0, k = 0; i < v.Length; i++)
            {
                var p = Vector3.zero;
                var turned = Vector3.zero;
                float total = 0f;
                var region = new float[regions];
                for (int n = 0; n < counts[i]; n++, k++)
                {
                    var w = all[k];
                    if (w.boneIndex >= mats.Length) continue;
                    p += mats[w.boneIndex].MultiplyPoint3x4(v[i]) * w.weight;
                    turned += mats[w.boneIndex].MultiplyVector(normals[i]) * w.weight;
                    region[of[w.boneIndex]] += w.weight;
                    total += w.weight;
                }
                skin.Normals[i] = KSTouchShape.Unit(turned);
                skin.Rest[i] = total > 0.001f ? p / total : (sk.ToAvatar * renderer.transform.localToWorldMatrix).MultiplyPoint3x4(v[i]);
                skin.Weights[i] = (region[(int)Region.Hand * 2] + region[(int)Region.Hand * 2 + 1], region[(int)Region.ArmLower * 2] + region[(int)Region.ArmLower * 2 + 1], region);
            }
            return skin;
        }

        private static float W(float[] w, Region r, int side) => w[(int)r * 2 + side];
        private static float W(float[] w, Region r) => w[(int)r * 2] + w[(int)r * 2 + 1];
        private static float Smooth(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3f - 2f * x); }
        private static float Pack(float a, float b) => Mathf.Floor(Mathf.Clamp01(a) * 255f) + Mathf.Clamp01(b) * 0.99f;

        private static float Pack2k(float a, float b) => Mathf.Floor(Mathf.Clamp01(a) * 1023f) + Mathf.Clamp01(b) * 0.99f;

        // how thick the limb is where it bends: measured on the body and its clothes, never guessed from the bones alone
        internal static void MeasureJoints(Skeleton sk, IEnumerable<Skin> skins)
        {
            if (!sk.Humanoid) return;
            var list = skins.ToList();
            for (int j = 0; j < 9; j++)
            {
                var joint = sk.Joints[j];
                var found = new List<float>();
                foreach (var skin in list)
                    for (int i = 0; i < skin.Rest.Length; i++)
                    {
                        if (Belong(j, skin.Weights[i].region) < 0.5f) continue;
                        var r = skin.Rest[i] - joint.Pivot;
                        float s = Vector3.Dot(r, joint.Axis);
                        if (Mathf.Abs(s) > joint.Length * 0.22f) continue;
                        float d = (r - joint.Axis * s).magnitude;
                        if (d < joint.Length * (j == 8 ? 2f : 0.8f)) found.Add(d);
                    }
                if (found.Count < 12) continue;
                found.Sort();
                joint.Radius = Mathf.Clamp(found[(int)(found.Count * 0.6f)], joint.Length * 0.05f, joint.Length * (j == 8 ? 1.2f : 0.45f));
            }
        }

        private static float Belong(int joint, float[] w)
        {
            int side = joint & 1;
            switch (joint >> 1)
            {
                case 0: return W(w, Region.ArmUpper, side) + W(w, Region.Chest) + W(w, Region.Torso);
                case 1: return W(w, Region.ArmUpper, side) + W(w, Region.ArmLower, side);
                case 2: return W(w, Region.LegUpper, side) + W(w, Region.Hips) + W(w, Region.Torso);
                case 3: return W(w, Region.LegUpper, side) + W(w, Region.LegLower, side);
                default: return W(w, Region.Hips) + W(w, Region.Torso) + W(w, Region.Chest);
            }
        }

        /// <summary>How much this point gives way: not at all where the settings say no, and hardly on a hand, which is mostly bones.</summary>
        private static float Softness(float[] w, float hand, KSTouchFolds s)
        {
            float off = 0f;
            if (!s.torso) off += W(w, Region.Torso) + W(w, Region.Hips) + W(w, Region.Chest);
            if (!s.head) off += W(w, Region.Head);
            if (!s.arms) off += W(w, Region.ArmUpper) + W(w, Region.ArmLower) + W(w, Region.Hand);
            if (!s.legs) off += W(w, Region.LegUpper) + W(w, Region.LegLower);
            return Mathf.Clamp01(1f - off) * Mathf.Lerp(1f, s.hands, Mathf.Clamp01(hand));
        }

        /// <summary>The 8 numbers of every vertex, written in the channels the mesh had left empty.</summary>
        /// <remarks>On a protected avatar they say nothing about where the vertex is: the shader finds that from the pose.</remarks>
        internal static void Bake(Mesh copy, Skin skin, Skeleton sk, KSChannels channels, float[] touchMask, bool[] folds, float[] thick, bool[] detail, bool isProtected, KSTouchFolds s)
        {
            var data = new Dictionary<int, Vector4[]>();
            foreach (int c in channels.Used) data[c] = new Vector4[skin.Rest.Length];
            var d = new float[8];
            for (int i = 0; i < skin.Rest.Length; i++)
            {
                var p = skin.Rest[i];
                var w = skin.Weights[i].region;
                int side = p.x > 0f ? 1 : 0;
                float self = 1f;
                if (sk.Humanoid && skin.Weights[i].hand + skin.Weights[i].forearm > 0.01f)
                {
                    int arm = W(w, Region.Hand, 1) + W(w, Region.ArmLower, 1) > W(w, Region.Hand, 0) + W(w, Region.ArmLower, 0) ? 1 : 0;
                    float up = Vector3.Dot(sk.At(sk.Hand[arm]) - p, sk.Joints[2 + arm].Axis);          // how far above the wrist
                    self = Mathf.Min(1f - skin.Weights[i].hand, Smooth(0.015f, 0.08f, up / sk.Height));
                }
                // no distance here, it would help to find the shape back: near its own hands, a protected arm does not answer them
                if (isProtected) self = 1f - Mathf.Clamp01(skin.Weights[i].hand + skin.Weights[i].forearm);
                float J(int j) => folds[i] && sk.Joints[j].Valid ? Mathf.Clamp01(Belong(j, w)) * touchMask[i] : 0f;
                d[0] = p.x; d[1] = p.y; d[2] = p.z; d[7] = 0f;
                if (isProtected)
                {
                    float torso = W(w, Region.Torso) * 0.5f;
                    d[0] = Pack2k(W(w, Region.Hips) + W(w, Region.None) + torso, W(w, Region.Chest) + W(w, Region.Head) + torso);
                    d[1] = Pack2k(W(w, Region.ArmUpper), W(w, Region.ArmLower) + W(w, Region.Hand));
                    d[2] = Pack2k(W(w, Region.LegUpper), W(w, Region.LegLower));
                    d[7] = 1f + side;
                }
                d[3] = Pack(touchMask[i] * (sk.Humanoid ? Softness(w, skin.Weights[i].hand, s) : 1f), self);
                d[4] = Pack(J(0 + side), J(2 + side));
                d[5] = Pack(J(4 + side), J(6 + side));
                // near the hands a protected mesh says no more than the bones already do
                d[6] = Pack(J(8), isProtected ? Mathf.Lerp(1f, 0.28f, skin.Weights[i].hand) : thick[i]);
                if (detail[i]) d[7] += 0.25f;
                for (int k = 0; k < 8; k++) data[channels.Channel[k]][i][channels.Component[k]] = d[k];
            }
            foreach (var kv in data) copy.SetUVs(kv.Key, kv.Value);
        }

        // ------------------------------------------------------------------ everything

        internal const string TouchTag = "Hand", FingerTag = "Finger";

        private sealed class Zone { public string Name; public Transform Bone; public Vector3 Centre; public float Radius; }

        /// <summary>
        /// Applies the settings to <paramref name="avatar"/>, whose surfaces are <paramref name="parts"/>. <paramref name="keep"/>
        /// is called for each new mesh and material, to save it.
        /// </summary>
        internal static KSTouchReport Apply(GameObject avatar, KSTouchFolds settings, List<Part> parts, Action<UnityEngine.Object> keep, bool isProtected = false)
        {
            var report = new KSTouchReport();
            var sk = report.Skeleton = ReadSkeleton(avatar);
            if (!sk.Humanoid) report.Warnings.Add(T("This avatar has no humanoid rig: it can be touched, but its clothes do not fold."));
            parts = parts.Where(p => p.Renderer != null && MeshOf(p.Renderer) != null && p.Slot < p.Renderer.sharedMaterials.Length &&
                                     p.Renderer.sharedMaterials[p.Slot] != null && (p.Surface.touch || (p.Surface.folds && sk.Humanoid))).ToList();

            // 1. the shaders, one patched copy for each shader and each set of free channels
            KSShaderPatcher.ClearCache();
            var groups = parts.GroupBy(p => p.Renderer).ToList();
            var keywords = parts.Select(p => p.Renderer.sharedMaterials[p.Slot]).GroupBy(m => m.shader)
                .ToDictionary(g => g.Key, g => g.Select(m => m.shaderKeywords).ToList());
            var inputs = new Dictionary<Shader, Dictionary<int, string>>();
            var patches = new Dictionary<(Shader, string), KSPatch>();
            var skins = new Dictionary<Renderer, (Skin skin, Mesh copy, KSChannels channels)>();
            var done = new List<(Part part, KSPatch patch)>();
            foreach (var g in groups)
            {
                var mesh = MeshOf(g.Key);
                var maps = new List<Dictionary<int, string>>();
                foreach (var shader in g.Select(p => p.Renderer.sharedMaterials[p.Slot].shader).Distinct())
                {
                    if (!inputs.TryGetValue(shader, out var map))
                    {
                        try { map = KSShaderPatcher.Inputs(shader, keywords[shader]); }
                        catch (Exception) { map = new Dictionary<int, string>(); }        // Patch says why
                        inputs[shader] = map;
                    }
                    maps.Add(map);
                }
                var channels = KSChannels.Pick(mesh, maps, isProtected);
                if (channels == null) { report.Warnings.Add(TF("{0}: its mesh has no free UV channel, so it is left as it is.", g.Key.name)); continue; }
                bool any = false;
                foreach (var part in g)
                {
                    var shader = part.Renderer.sharedMaterials[part.Slot].shader;
                    if (!patches.TryGetValue((shader, channels.Key), out var patch))
                    {
                        KSShaderPatcher.Index = patches.Count; KSShaderPatcher.Count = keywords.Count;
                        patch = patches[(shader, channels.Key)] = KSShaderPatcher.Patch(shader, keywords[shader], channels);
                        report.Shaders.Add(patch);
                        string cost = isProtected && patch.Patched != null ? KSSeventh.Cost(shader) : null;
                        if (cost != null) report.Warnings.Add($"{shader.name}: {cost}.");
                    }
                    if (patch.Patched == null) { report.Warnings.Add(TF("{0} ({1}): left as it is, {2}.", g.Key.name, shader.name, T(patch.Problem))); continue; }
                    done.Add((part, patch));
                    any = true;
                }
                if (!any) continue;
                var copy = Readable(mesh);
                skins[g.Key] = (ReadSkin(g.Key, copy, sk), copy, channels);
            }
            if (done.Count == 0) return report;
            MeasureJoints(sk, skins.Values.Select(s => s.skin));

            // 2. the meshes
            var layers = new Dictionary<Part, int>();
            foreach (var kv in skins)
            {
                var (skin, copy, channels) = kv.Value;
                var mask = new float[skin.Rest.Length];
                var folds = new bool[skin.Rest.Length];
                var uv = copy.uv;
                foreach (var (part, _) in done.Where(x => x.part.Renderer == kv.Key))
                {
                    var pixels = part.Surface.mask != null && uv.Length == mask.Length ? ReadMask(part.Surface.mask) : null;
                    foreach (int i in copy.GetIndices(Mathf.Min(part.Slot, copy.subMeshCount - 1)))
                    {
                        mask[i] = pixels == null ? 1f : pixels.GetPixelBilinear(uv[i].x, uv[i].y).r;
                        folds[i] |= part.Surface.folds && sk.Humanoid;
                    }
                    if (pixels != null) UnityEngine.Object.DestroyImmediate(pixels);
                }
                bool touched = done.Any(x => x.part.Renderer == kv.Key && x.part.Surface.touch);
                var thick = touched && !isProtected ? KSTouchShape.Thickness(skin, copy, sk.Size) : Enumerable.Repeat(1f, mask.Length).ToArray();
                var detail = touched ? KSTouchShape.EyeDetails(skin, copy, sk) : new bool[mask.Length];
                foreach (var l in KSTouchShape.Layers(skin, copy, done.Where(x => x.part.Renderer == kv.Key && x.part.Surface.touch).Select(x => x.part).ToList(), sk.Size)) layers[l.Key] = l.Value;
                Bake(copy, skin, sk, channels, mask, folds, thick, detail, isProtected, settings);
                keep(copy);
                Baked.Remove(copy);
                Baked.Add(copy, channels);
                report.Made.Add(copy);
                if (kv.Key is SkinnedMeshRenderer smr) smr.sharedMesh = copy; else kv.Key.GetComponent<MeshFilter>().sharedMesh = copy;
            }

            // 3. the materials
            var made = new Dictionary<(Material, KSPatch, string), Material>();
            foreach (var g in done.GroupBy(d => d.part.Renderer))
            {
                var mats = g.Key.sharedMaterials;
                foreach (var (part, patch) in g)
                {
                    var source = mats[part.Slot];
                    var surface = part.Surface;
                    layers.TryGetValue(part, out int layer);
                    string look = surface.touch + "|" + layer + "|" + (surface.folds ? JsonUtility.ToJson(surface.Look) : "");
                    if (!made.TryGetValue((source, patch, look), out var m))      // the same material on two meshes stays one
                    {
                        m = made[(source, patch, look)] = NewMaterial(source, patch.Patched);
                        SetValues(m, settings, surface, sk);
                        m.SetFloat("_KSTF_Lift", layer * 0.03f);
                        keep(m);
                        report.Made.Add(m);
                    }
                    mats[part.Slot] = m;
                    report.Surfaces++;
                    report.Folds |= part.Surface.folds && sk.Humanoid;
                }
                g.Key.sharedMaterials = mats;
            }

            // 4. the contacts
#if KS_HAS_MATERIAL_CONTACTS
            AddContacts(avatar, settings, sk, done.Select(d => d.part).ToList(), skins.ToDictionary(k => k.Key, k => k.Value.skin), report);
#else
            report.Warnings.Add(T("This project's VRChat SDK is older than 3.10.6: nothing moves until it is updated."));
#endif
            return report;
        }

        private static Texture2D ReadMask(Texture2D source)
        {
            var rt = RenderTexture.GetTemporary(512, 512, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var before = RenderTexture.active;
            Graphics.Blit(source, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(512, 512, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave };
            t.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
            t.Apply();
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            return t;
        }

        internal static Material NewMaterial(Material original, Shader patched)
        {
            var m = new Material(original) { name = original.name };
            int queue = new SerializedObject(original).FindProperty("m_CustomRenderQueue").intValue;
            var words = original.shaderKeywords;
            m.shader = patched;
            m.shaderKeywords = words;
            m.renderQueue = queue;
            m.enableInstancing = original.enableInstancing;
            m.globalIlluminationFlags = original.globalIlluminationFlags;
            // passes switched off on the original (outlines, shadows...) stay off
            foreach (string mode in new[] { "Always", "ForwardBase", "ForwardAdd", "ShadowCaster", "Vertex", "VertexLM", "Meta" })
                m.SetShaderPassEnabled(mode, original.GetShaderPassEnabled(mode));
            // VRChat reads this when someone does not see your shaders
            string fallback = original.GetTag("VRCFallback", false, "");
            if (fallback.Length > 0) m.SetOverrideTag("VRCFallback", fallback);
            return m;
        }

        private static UnityEngine.Rendering.BlendMode Blend(Material m, string name) =>
            m.HasProperty(name) ? (UnityEngine.Rendering.BlendMode)Mathf.RoundToInt(m.GetFloat(name)) : UnityEngine.Rendering.BlendMode.Zero;

        /// <summary>How big the avatar's own hands are for a contact: its descriptor says it, as VRChat reads it.</summary>
        private static void OwnHands(Skeleton sk, out Vector4 palm, out Vector4 finger)
        {
            float size = sk.Size;
            palm = new Vector4(0.0175f, 0.0175f, 0.0085f, 0f) * size;
            finger = new Vector4(0f, 1f, 0f, 0.04f * size);
            var d = sk.Root != null ? sk.Root.GetComponent<global::VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>() : null;
            if (d == null) return;
            float Scale(Transform t) { var l = t.lossyScale; return Mathf.Max(Mathf.Abs(l.x), Mathf.Abs(l.y), Mathf.Abs(l.z)); }
            var hand = d.collider_handR.transform != null ? d.collider_handR : d.collider_handL;
            if (hand.transform != null && hand.radius > 0f)
            {
                float s = Scale(hand.transform), r = hand.radius * s;
                palm.x = r; palm.y = Mathf.Max(hand.height * s * 0.5f - r, 0f);
            }
            var some = new[] { d.collider_fingerIndexR, d.collider_fingerMiddleR, d.collider_fingerRingR, d.collider_fingerIndexL, d.collider_fingerMiddleL, d.collider_fingerRingL }.Where(f => f.transform != null && f.radius > 0f).ToList();
            if (some.Count == 0) return;
            palm.z = some.Average(f => f.radius * Scale(f.transform));
            // from the bone before the last one to the tip, along the last bone
            var along = Vector3.zero;
            foreach (var f in some) along += f.transform.localPosition.normalized;
            along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.up;
            finger = new Vector4(along.x, along.y, along.z, some.Average(f => Mathf.Max(f.height, f.transform.localPosition.magnitude) * Scale(f.transform)));
        }

        internal static void SetValues(Material m, KSTouchFolds s, KSTouchFolds.Surface surface, Skeleton sk)
        {
            float size = sk.Size;
            m.SetFloat("_KSTF_Touch", surface.touch ? 1f : 0f);
            m.SetFloat("_KSTF_Depth", s.depth * 0.01f * size);
            m.SetFloat("_KSTF_Radius", s.softness * 0.01f * size);
            m.SetFloat("_KSTF_Bulge", s.bulge);
            m.SetFloat("_KSTF_Elastic", s.elasticity);
            // the hands of somebody else: what VRChat gives an avatar of an adult's size
            m.SetFloat("_KSTF_Finger", 0.0085f);
            m.SetFloat("_KSTF_Palm", 0.0175f);
            OwnHands(sk, out var palm, out var finger);
            m.SetVector("_KSTF_Own", palm);
            m.SetVector("_KSTF_OwnFinger", finger);
            m.SetFloat("_KSTF_RestScale", 1f);
            m.SetFloat("_KSTF_Thick", KSTouchShape.Range * size);
            m.SetFloat("_KSTF_Premul", Blend(m, "_SrcBlend") == UnityEngine.Rendering.BlendMode.One && Blend(m, "_DstBlend") == UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha ? 1f : 0f);
            m.SetVector("_KSTF_Glow", s.glow.linear * s.glowStrength);
            var tint = s.tint; tint.a = s.tintStrength;
            m.SetColor("_KSTF_Tint", tint);
            m.SetFloat("_KSTF_GlowSize", s.glowSize);
            var look = surface.Look;
            m.SetFloat("_KSTF_Fold", surface.folds && sk.Humanoid ? look.strength * s.foldStrength : 0f);
            m.SetFloat("_KSTF_FoldDensity", look.density);
            m.SetFloat("_KSTF_FoldWidth", look.width);
            m.SetFloat("_KSTF_FoldSpread", look.spread);
            m.SetFloat("_KSTF_FoldBreak", look.broken);
            m.SetFloat("_KSTF_FoldShade", look.shade);
            if (sk.Humanoid) { m.SetVector("_KSTF_PH", sk.At(sk.Hips)); m.SetVector("_KSTF_PC", sk.At(sk.Chest)); }
            for (int j = 0; j < 9; j++)
            {
                var joint = sk.Joints[j];
                m.SetVector("_KSTF_P" + j, new Vector4(joint.Pivot.x, joint.Pivot.y, joint.Pivot.z, Mathf.Max(joint.Radius, 1e-3f)));
                m.SetVector("_KSTF_A" + j, joint.Axis);
            }
        }

        // ------------------------------------------------------------------ contacts

        internal static readonly string[] LowerTags = { "KSFoldLegUL", "KSFoldLegUR", "KSFoldLegLL", "KSFoldLegLR" };
        internal static readonly string[] UpperTags = { "KSFoldArmUL", "KSFoldArmUR", "KSFoldArmLL", "KSFoldArmLR" };

        /// <summary>A child of a bone that stands like the avatar in its rest pose, one metre being one metre.</summary>
        internal static Transform Anchor(Transform bone, Transform root, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(bone, false);
            t.rotation = root.rotation;
            var l = t.lossyScale;
            t.localScale = new Vector3(1f / Safe(l.x), 1f / Safe(l.y), 1f / Safe(l.z));
            return t;
        }

        private static float Safe(float v) => Mathf.Abs(v) < 1e-6f ? 1f : v;

        internal static List<(string name, Transform bone, Vector3 centre, float radius)> Zones(Skeleton sk, KSTouchFolds s)
        {
            var zones = new List<(string, Transform, Vector3, float)>();
            if (!sk.Humanoid)
            {
                zones.Add(("KSTouchTorso", sk.Root, new Vector3(0f, sk.Height * 0.5f, 0f), Mathf.Min(sk.Height, 2.9f)));
                return zones;
            }
            void Limb(string name, Transform middle, Vector3 a, Vector3 b, Vector3 c, float margin)
            {
                var m = sk.At(middle);
                zones.Add((name, middle, m, Mathf.Max((a - m).magnitude, (c - m).magnitude) + margin));
            }
            float h = sk.Height;
            if (s.torso)
            {
                var a = sk.At(sk.Hips); var b = sk.At(sk.Chest);
                zones.Add(("KSTouchTorso", sk.Chest, Vector3.Lerp(a, b, 0.6f), (b - a).magnitude * 0.6f + h * 0.17f));
            }
            if (s.head) zones.Add(("KSTouchHead", sk.Head, sk.At(sk.Head) + Vector3.up * h * 0.06f, h * 0.17f));
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "L" : "R";
                if (s.arms) Limb("KSTouchArm" + side, sk.ArmLower[i], sk.At(sk.ArmUpper[i]), default, sk.At(sk.Hand[i]), h * 0.09f);
                if (s.legs) Limb("KSTouchLeg" + side, sk.LegLower[i], sk.At(sk.LegUpper[i]), default, sk.At(sk.Foot[i]), h * 0.09f);
            }
            return zones;
        }

#if KS_HAS_MATERIAL_CONTACTS
        private static void AddContacts(GameObject avatar, KSTouchFolds s, Skeleton sk, List<Part> parts, Dictionary<Renderer, Skin> skins, KSTouchReport report)
        {
            var touched = parts.Where(p => p.Surface.touch).Select(p => p.Renderer).Distinct().ToList();
            var folded = parts.Where(p => p.Surface.folds && sk.Humanoid).Select(p => p.Renderer).Distinct().ToList();

            bool shows = s.depth > 0f || s.glowStrength > 0f || s.tintStrength > 0f;
            // Her own hands have contacts of their own, one each: the shader knows a hand by them, and they take no room from
            // the hands of others (a contact only tells the 8 nearest).
            if (shows && s.self && sk.Humanoid)
                for (int side = 0; side < 2; side++)
                {
                    var chest = sk.At(sk.Chest); var shoulder = sk.At(sk.ArmUpper[side]); var elbow = sk.At(sk.ArmLower[side]); var hand = sk.At(sk.Hand[side]);
                    float reach = (shoulder - chest).magnitude + (elbow - shoulder).magnitude + (hand - elbow).magnitude + sk.Height * 0.12f;
                    for (int i = 0; i < touched.Count; i += VRCContactReceiver.SHADER_MAX_UPDATED_RENDERERS)
                    {
                        var c = Receiver(Anchor(sk.Chest, sk.Root, "KS Touch"), side == 0 ? "KSTouchOwnL" : "KSTouchOwnR", touched.Skip(i).Take(VRCContactReceiver.SHADER_MAX_UPDATED_RENDERERS));
                        c.radius = Mathf.Min(reach, 2.9f);
                        c.collisionTags = side == 0 ? new List<string> { "HandL", "FingerL" } : new List<string> { "HandR", "FingerR" };
                        c.allowOthers = false;
                        c.allowSelf = true;
                        report.Contacts++;
                    }
                }
            if (shows && (s.others || !sk.Humanoid))
                foreach (var (name, bone, centre, radius) in Zones(sk, s))
                {
                    // a mesh that has nothing there does not need the contact: each one can only serve four meshes
                    var near = touched.Where(r => Near(skins[r], centre, radius * 0.85f)).ToList();
                    for (int i = 0; i < near.Count; i += VRCContactReceiver.SHADER_MAX_UPDATED_RENDERERS)
                    {
                        var c = Receiver(Anchor(bone, sk.Root, "KS Touch"), name, near.Skip(i).Take(VRCContactReceiver.SHADER_MAX_UPDATED_RENDERERS));
                        c.transform.position = sk.ToAvatar.inverse.MultiplyPoint3x4(centre);
                        c.radius = Mathf.Min(radius, 2.9f);
                        c.collisionTags = new List<string> { TouchTag, FingerTag };
                        c.allowOthers = s.others;
                        c.allowSelf = s.self && !sk.Humanoid;
                        report.Contacts++;
                    }
                }

            if (folded.Count == 0) return;
            void Bones(string name, Transform root, float reach, string[] tags, Transform[] upper, Transform[] lower)
            {
                for (int i = 0; i < folded.Count; i += VRCContactReceiver.SHADER_MAX_UPDATED_RENDERERS)
                {
                    var c = Receiver(Anchor(root, sk.Root, "KS Folds"), name, folded.Skip(i).Take(VRCContactReceiver.SHADER_MAX_UPDATED_RENDERERS));
                    c.radius = Mathf.Min(reach, 2.9f);
                    c.collisionTags = tags.ToList();
                    c.allowOthers = false;
                    c.allowSelf = true;
                    report.Contacts++;
                }
                for (int i = 0; i < 4; i++)
                {
                    var t = Anchor(i < 2 ? upper[i] : lower[i - 2], sk.Root, "KS Fold Bone");
                    var c = t.gameObject.AddComponent<VRCContactSender>();
                    c.shapeType = global::VRC.Dynamics.ContactBase.ShapeType.Sphere;
                    c.radius = 0.02f;
                    c.collisionTags = new List<string> { tags[i] };
                    report.Contacts++;
                }
            }
            float leg = sk.Joints[4].Length, arm = sk.Joints[0].Length;
            Bones("KSFoldLower", sk.Hips, (leg + sk.Height * 0.1f) * 1.4f, LowerTags, sk.LegUpper, sk.LegLower);
            Bones("KSFoldUpper", sk.Chest, (arm + sk.Height * 0.15f) * 1.4f, UpperTags, sk.ArmUpper, sk.ArmLower);
        }

        private static bool Near(Skin skin, Vector3 centre, float radius)
        {
            float r2 = radius * radius;
            int found = 0;
            foreach (var p in skin.Rest) if ((p - centre).sqrMagnitude < r2 && ++found >= 3) return true;
            return false;
        }

        private static VRCContactReceiver Receiver(Transform at, string name, IEnumerable<Renderer> renderers)
        {
            var c = at.gameObject.AddComponent<VRCContactReceiver>();
            c.shapeType = global::VRC.Dynamics.ContactBase.ShapeType.Sphere;
            c.receiverType = global::VRC.Dynamics.ContactReceiver.ReceiverType.Constant;
            c.parameter = "";
            c.localOnly = false;
            c.writeToMaterials = true;
            c.writeToMaterialsContactTags = true;
            c.separateShaderParameter = name;
            c.shaderTargetRenderers = renderers.ToArray();
            return c;
        }
#endif
    }
}
#endif
