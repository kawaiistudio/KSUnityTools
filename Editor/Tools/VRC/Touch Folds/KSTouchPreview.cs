#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// A temporary copy of the avatar with the effects on, bent by sliders and touched with the mouse. It feeds the shaders
    /// the very values VRChat's contacts do, so what shows here is what shows in game. It is never saved.
    /// </summary>
    internal sealed class KSTouchPreview : IDisposable
    {
        internal struct Finger { public Vector3 Position, Axis; public bool Palm; }

        internal GameObject Copy;
        internal KSTouchBuilder.Skeleton Skeleton;
        internal KSTouchReport Report;
        internal readonly List<Finger> Fingers = new List<Finger>();
        internal bool ShowTouch = true, ShowFolds = true;

        private readonly GameObject _original;
        private readonly bool _hidden;
        private readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();
        private readonly List<(Transform t, Quaternion rest)> _pose = new List<(Transform, Quaternion)>();
        private readonly List<(string name, Transform anchor, Vector3 centre, float radius)> _zones = new List<(string, Transform, Vector3, float)>();
        private ClothesSlide.KSSlideRig.Carrier _carrier;      // sleeves with bones of their own go with the arm
        private Transform[] _lower, _upper;
        private Transform _hips, _chest;
        private readonly Dictionary<Renderer, Mesh> _colliders = new Dictionary<Renderer, Mesh>();
        private readonly List<Renderer> _renderers;
        private readonly List<KSTouchBuilder.Part> _parts;
        private readonly KSTouchBuilder.Skeleton _measured;
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

        internal KSTouchPreview(GameObject avatar, KSTouchFolds settings, bool hideOriginal)
        {
            _original = avatar;
            Copy = UnityEngine.Object.Instantiate(avatar, avatar.transform.parent);
            Copy.name = avatar.name + " (Touch & Folds preview)";
            Copy.transform.SetPositionAndRotation(avatar.transform.position, avatar.transform.rotation);
            foreach (var t in Copy.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
            var inCopy = Copy.GetComponent<KSTouchFolds>();
            var noted = KSTouchStash.Note(inCopy);
            var parts = KSTouchStash.Find(Copy, noted, new List<string>());
            // only what is drawn is needed: no script of the avatar runs on the copy
            foreach (var b in Copy.GetComponentsInChildren<MonoBehaviour>(true).Reverse()) if (b != null) UnityEngine.Object.DestroyImmediate(b);
            Report = KSTouchBuilder.Apply(Copy, settings, parts, o => { o.hideFlags = HideFlags.DontSave; _made.Add(o); }, noted.Protected);
            _renderers = parts.Select(p => p.Renderer).Where(r => r != null).Distinct().ToList();
            foreach (var smr in _renderers.OfType<SkinnedMeshRenderer>()) { smr.updateWhenOffscreen = true; smr.forceMatrixRecalculationPerRender = true; }

            _measured = Report.Skeleton;
            _parts = parts.Where(p => p.Renderer != null && p.Slot < p.Renderer.sharedMaterials.Length && _made.Contains(p.Renderer.sharedMaterials[p.Slot])).ToList();
            Skeleton = KSTouchBuilder.ReadSkeleton(Copy);
            foreach (var (name, bone, centre, radius) in KSTouchBuilder.Zones(Skeleton, settings))
                _zones.Add((name, KSTouchBuilder.Anchor(bone, Copy.transform, "KS Preview"), centre, radius));
            if (Skeleton.Humanoid)
            {
                Transform A(Transform b) => KSTouchBuilder.Anchor(b, Copy.transform, "KS Preview");
                _hips = A(Skeleton.Hips); _chest = A(Skeleton.Chest);
                _lower = Skeleton.LegUpper.Concat(Skeleton.LegLower).Select(A).ToArray();
                _upper = Skeleton.ArmUpper.Concat(Skeleton.ArmLower).Select(A).ToArray();
                foreach (var t in Copy.GetComponentsInChildren<Transform>(true)) _pose.Add((t, t.localRotation));
                _carrier = new ClothesSlide.KSSlideRig.Carrier(Skeleton);
            }
            if (hideOriginal) { SceneVisibilityManager.instance.Hide(avatar, true); _hidden = true; }
        }

        /// <summary>New values on the materials there already are.</summary>
        internal void Refresh(KSTouchFolds settings)
        {
            foreach (var part in _parts)
            {
                if (part.Renderer == null) continue;
                var source = settings.surfaces.FirstOrDefault(x => x.slot == part.Surface.slot && x.material == part.Surface.material && x.fabric == part.Surface.fabric)?.Only(settings.skin, settings.clothes) ?? part.Surface;
                KSTouchBuilder.SetValues(part.Renderer.sharedMaterials[part.Slot], settings, source, _measured);
            }
        }

        /// <summary>Each value 0..1 except where it says so; the pose starts from the one the avatar has in the scene.</summary>
        internal void Pose(float hips, float knees, float elbows, float armsDown, float bow, float side = 0f)
        {
            if (!Skeleton.Humanoid) return;
            foreach (var (t, rest) in _pose) if (t != null) t.localRotation = rest;
            var root = Copy.transform;
            void Bend(Transform bone, Vector3 axis, float angle) => bone.rotation = Quaternion.AngleAxis(angle, root.TransformDirection(axis)) * bone.rotation;
            var spine = Copy.GetComponent<Animator>()?.GetBoneTransform(HumanBodyBones.Spine) ?? Skeleton.Chest;
            Bend(spine, Vector3.right, bow * 60f);
            Bend(spine, Vector3.forward, side * 30f);
            for (int i = 0; i < 2; i++)
            {
                float s = i == 0 ? 1f : -1f;                         // the left side is at -X when the avatar looks at +Z
                Bend(Skeleton.LegUpper[i], Vector3.right, -hips * 100f);
                Bend(Skeleton.LegLower[i], Vector3.right, knees * 125f);
                var arm = Skeleton.Joints[i].Axis;
                float up = Mathf.Asin(Mathf.Clamp(-arm.y, -1f, 1f)) * Mathf.Rad2Deg;             // already down by this much
                Bend(Skeleton.ArmUpper[i], Vector3.forward, s * armsDown * Mathf.Max(0f, 78f - up));
                // the elbow folds forwards, whichever way the arm hangs
                var fore = (Skeleton.Hand[i].position - Skeleton.ArmLower[i].position).normalized;
                var hinge = Vector3.Cross(fore, root.forward);
                if (hinge.sqrMagnitude > 1e-4f) Skeleton.ArmLower[i].rotation = Quaternion.AngleAxis(elbows * 125f, hinge.normalized) * Skeleton.ArmLower[i].rotation;
            }
            _carrier.Apply();
        }

        private static float Int(int i) => BitConverter.ToSingle(BitConverter.GetBytes(i), 0);

        /// <summary>Writes what the contacts would write this frame.</summary>
        internal void Send()
        {
            if (Copy == null) return;
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                foreach (var z in _zones)
                {
                    var m = new Matrix4x4[9];
                    var d = new Vector4[9];
                    int n = 0;
                    var centre = z.anchor.position;
                    if (ShowTouch)
                        foreach (var f in Fingers)
                        {
                            if (n == 8 || (f.Position - centre).magnitude > z.radius * 2.5f + 0.1f) continue;
                            m[n] = Matrix4x4.TRS(f.Position, Quaternion.FromToRotation(Vector3.up, f.Axis), Vector3.one);
                            d[n++] = new Vector4(Int(2), Int(f.Palm ? 1 : 2), 0f, 0f);
                        }
                    m[8] = z.anchor.localToWorldMatrix;
                    d[8] = new Vector4(Int(1), Int(n), 0f, 0f);
                    _block.SetMatrixArray("_VRChatContact_Transforms_" + z.name, m);
                    _block.SetVectorArray("_VRChatContact_Data_" + z.name, d);
                }
                if (_hips != null)
                {
                    Bones("KSFoldLower", _hips, _lower);
                    Bones("KSFoldUpper", _chest, _upper);
                }
                r.SetPropertyBlock(_block);
            }
        }

        private void Bones(string name, Transform root, Transform[] bones) => WriteBones(_block, name, root, bones, ShowFolds);

        /// <summary>Writes in a block what the contacts of the folds write in game.</summary>
        internal static void WriteBones(MaterialPropertyBlock _block, string name, Transform root, Transform[] bones, bool ShowFolds)
        {
            var m = new Matrix4x4[9];
            var d = new Vector4[9];
            for (int i = 0; i < 4; i++) { m[i] = bones[i].localToWorldMatrix; d[i] = new Vector4(Int(1), Int(1 << i), 0f, 0f); }
            m[8] = root.localToWorldMatrix;
            d[8] = new Vector4(Int(1), Int(ShowFolds ? 4 : 0), 0f, 0f);
            _block.SetMatrixArray("_VRChatContact_Transforms_" + name, m);
            _block.SetVectorArray("_VRChatContact_Data_" + name, d);
        }

        /// <summary>A finger that points at the skin there: 0 just touches it, 1 is as far in as the skin can follow.</summary>
        internal Finger Press(Vector3 point, Vector3 normal, float press, KSTouchFolds settings)
        {
            float into = Mathf.Clamp(settings.depth * 0.03f * _measured.Size, 0.012f, 0.031f);      // no further than its middle, or a hand would be crossed
            return new Finger { Position = point + normal * (0.009f + 0.022f - Mathf.Clamp01(press) * into), Axis = normal };
        }

        /// <summary>Where a ray meets the avatar as it stands now.</summary>
        internal bool Raycast(Ray ray, out Vector3 point, out Vector3 normal)
        {
            point = normal = Vector3.zero;
            float best = float.MaxValue;
            foreach (var r in _renderers)
            {
                if (r == null || !r.bounds.IntersectRay(ray, out float enter) || enter > best) continue;
                var mesh = Baked(r);
                if (mesh == null) continue;
                var toLocal = r is SkinnedMeshRenderer ? Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one).inverse : r.transform.worldToLocalMatrix;
                var o = toLocal.MultiplyPoint3x4(ray.origin);
                var dir = toLocal.MultiplyVector(ray.direction);
                var v = mesh.vertices;
                var t = KSTouchBuilder.Faces(mesh);
                for (int i = 0; i < t.Length; i += 3)
                {
                    var a = v[t[i]]; var ab = v[t[i + 1]] - a; var ac = v[t[i + 2]] - a;
                    var p = Vector3.Cross(dir, ac);
                    float det = Vector3.Dot(ab, p);
                    if (det < 1e-12f) continue;                                                // facing away
                    var s = o - a;
                    float u = Vector3.Dot(s, p) / det;
                    if (u < 0f || u > 1f) continue;
                    var q = Vector3.Cross(s, ab);
                    float w = Vector3.Dot(dir, q) / det;
                    if (w < 0f || u + w > 1f) continue;
                    float dist = Vector3.Dot(ac, q) / det;
                    if (dist <= 0f || dist >= best) continue;
                    best = dist;
                    point = ray.origin + ray.direction * dist;
                    normal = KSTouchShape.Unit(toLocal.transpose.MultiplyVector(Vector3.Cross(ab, ac)));
                }
            }
            return best < float.MaxValue;
        }

        internal void PoseChanged() { foreach (var m in _colliders.Values) UnityEngine.Object.DestroyImmediate(m); _colliders.Clear(); }

        private Mesh Baked(Renderer r)
        {
            if (!(r is SkinnedMeshRenderer smr)) return r.GetComponent<MeshFilter>()?.sharedMesh;
            if (_colliders.TryGetValue(r, out var mesh) && mesh != null) return mesh;
            mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            smr.BakeMesh(mesh);                                                                // in the renderer's place, its scale applied
            return _colliders[r] = mesh;
        }

        public void Dispose()
        {
            PoseChanged();
            if (Copy != null) UnityEngine.Object.DestroyImmediate(Copy);
            foreach (var o in _made) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            if (_hidden && _original != null) SceneVisibilityManager.instance.Show(_original, true);
        }
    }
}
#endif
