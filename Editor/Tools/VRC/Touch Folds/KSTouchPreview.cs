#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Dynamics.Contact.Components;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// A temporary copy of the avatar with the effects on, bent by sliders and touched with the mouse. It feeds the shaders
    /// the very values VRChat's contacts do, so what shows here is what shows in game. It is never saved.
    /// </summary>
    internal sealed class KSTouchPreview : IDisposable
    {
        internal struct Finger { public Vector3 Position, Axis; public float Radius; public bool Palm; }

        /// <summary>What is under the mouse: a place on the avatar, the material there, and whether it gives way.</summary>
        internal struct Hit { public Vector3 Point, Normal; public Renderer Renderer; public int Slot; public bool Soft, Zone; }

        internal GameObject Copy;
        internal KSTouchBuilder.Skeleton Skeleton;
        internal KSTouchReport Report;
        /// <summary>The finger of the mouse, when it is on the skin.</summary>
        internal Finger? Mouse;
        /// <summary>The Contact Senders of the scene that press the skin too, as they do in game; and those that would not, being on the avatar itself.</summary>
        internal int Senders, OwnSenders;
        internal bool ShowTouch = true, ShowFolds = true;

        private readonly GameObject _original;
        private readonly bool _hidden;
        private readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();
        private readonly List<(Transform t, Quaternion rest)> _pose = new List<(Transform, Quaternion)>();
        private readonly List<(string name, Transform anchor, float radius)> _zones = new List<(string, Transform, float)>();
        private ClothesSlide.KSSlideRig.Carrier _carrier;      // sleeves with bones of their own go with the arm
        private Transform[] _lower, _upper;
        private Transform _hips, _chest;
        private sealed class Solid { public Vector3[] Points; public int[][] Faces; }
        private readonly Dictionary<Renderer, Solid> _solids = new Dictionary<Renderer, Solid>();
        private readonly List<Finger> _fingers = new List<Finger>();
        private VRCContactSender[] _around = new VRCContactSender[0];
        private double _lookedAt = -1;
        private readonly Dictionary<Renderer, Renderer> _source = new Dictionary<Renderer, Renderer>();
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
            var there = avatar.GetComponentsInChildren<Renderer>(true); var here = Copy.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < there.Length && there.Length == here.Length; i++) _source[here[i]] = there[i];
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
            {
                // where the contact stands in game, and it follows the bone from there
                var at = KSTouchBuilder.Anchor(bone, Copy.transform, "KS Preview");
                at.position = Skeleton.ToAvatar.inverse.MultiplyPoint3x4(centre);
                _zones.Add((name, at, radius));
            }
            if (Skeleton.Humanoid)
            {
                Transform A(Transform b) => KSTouchBuilder.Anchor(b, Copy.transform, "KS Preview");
                _hips = A(Skeleton.Hips); _chest = A(Skeleton.Chest);
                _lower = Skeleton.LegUpper.Concat(Skeleton.LegLower).Select(A).ToArray();
                _upper = Skeleton.ArmUpper.Concat(Skeleton.ArmLower).Select(A).ToArray();
                foreach (var t in Copy.GetComponentsInChildren<Transform>(true)) _pose.Add((t, t.localRotation));
                _carrier = new ClothesSlide.KSSlideRig.Carrier(Skeleton);
            }
            Copy.SetActive(true);                                  // an avatar that is off in the scene can be tried too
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
            _fingers.Clear();
            if (Mouse.HasValue) _fingers.Add(Mouse.Value);
            Look();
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
                        foreach (var f in _fingers)
                        {
                            if (n == 8 || (f.Position - centre).magnitude > z.radius + f.Radius) continue;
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

        /// <summary>The Contact Senders somebody puts in the scene to try it: a hand or a finger, anywhere but on this avatar.</summary>
        private void Look()
        {
            if (EditorApplication.timeSinceStartup - _lookedAt > 0.5)
            {
                _lookedAt = EditorApplication.timeSinceStartup;
                _around = UnityEngine.Object.FindObjectsOfType<VRCContactSender>().Where(x => !x.transform.IsChildOf(Copy.transform)).ToArray();
            }
            Senders = OwnSenders = 0;
            foreach (var x in _around)
            {
                if (x == null || !x.isActiveAndEnabled) continue;
                bool finger = x.collisionTags.Contains(KSTouchBuilder.FingerTag);
                if (!finger && !x.collisionTags.Contains(KSTouchBuilder.TouchTag)) continue;
                if (_original != null && x.transform.IsChildOf(_original.transform))
                {
                    // an avatar has senders of its own; one that is seen or selected is there to try it
                    if (x.TryGetComponent<MeshRenderer>(out _) || Selection.activeTransform == x.transform) OwnSenders++;
                    continue;
                }
                Senders++;
                var t = x.rootTransform != null ? x.rootTransform : x.transform;
                var scale = t.lossyScale;
                float radius = x.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                // The size of a contact does not reach the shader, which counts on a finger. What presses here is the ball one sees:
                // a finger goes where it touches the skin, as deep as the ball is in it.
                if (!Nearest(t.TransformPoint(x.position), radius, out var point, out var normal, out float deep)) continue;
                _fingers.Add(new Finger { Position = point + normal * (FingerRadius - Mathf.Clamp(deep, 0f, FingerDeep)), Axis = normal, Radius = FingerRadius });
            }
        }

        /// <summary>The closest skin that gives way, no further than so much, and how far beyond it that reaches in.</summary>
        private bool Nearest(Vector3 from, float reach, out Vector3 point, out Vector3 normal, out float deep)
        {
            point = normal = default; deep = 0f;
            float best = float.MaxValue;
            foreach (var r in _renderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r.bounds.SqrDistance(from) > reach * reach) continue;
                var solid = Shape(r);
                if (solid == null) continue;
                var toWorld = r is SkinnedMeshRenderer ? Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one) : r.transform.localToWorldMatrix;
                var p = toWorld.inverse.MultiplyPoint3x4(from);
                float unit = Mathf.Max(toWorld.lossyScale.x, 1e-6f), near = (reach + 0.05f * Size) / unit;
                near *= near;
                var v = solid.Points;
                for (int slot = 0; slot < solid.Faces.Length; slot++)
                {
                    if (!Part(r, slot)) continue;
                    var f = solid.Faces[slot];
                    for (int i = 0; i < f.Length; i += 3)
                    {
                        var a = v[f[i]];
                        if ((a - p).sqrMagnitude > near) continue;
                        var ab = v[f[i + 1]] - a; var ac = v[f[i + 2]] - a;
                        var on = a + Closest(p - a, ab, ac);
                        var w = toWorld.MultiplyPoint3x4(on);
                        float far = (w - from).sqrMagnitude;
                        if (far >= best) continue;
                        best = far; point = w; normal = toWorld.inverse.transpose.MultiplyVector(Vector3.Cross(ab, ac));
                    }
                }
            }
            if (best == float.MaxValue) return false;
            normal = KSTouchShape.Unit(normal);
            float away = Mathf.Sqrt(best);
            bool inside = Vector3.Dot(from - point, normal) < 0f;
            if (!inside && away > 1e-4f) normal = (from - point) / away;                         // smoother than the faces are
            deep = inside ? reach + away : reach - away;
            return deep > 0f && !(inside && away > 0.05f * Size);
        }

        /// <summary>The point of a triangle, one corner at the origin, that is closest to p.</summary>
        private static Vector3 Closest(Vector3 p, Vector3 ab, Vector3 ac)
        {
            float d1 = Vector3.Dot(ab, p), d2 = Vector3.Dot(ac, p);
            if (d1 <= 0f && d2 <= 0f) return Vector3.zero;
            var bp = p - ab;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return ab;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return ab * (d1 / (d1 - d3));
            var cp = p - ac;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return ac;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return ab + (ac - ab) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
            float n = va + vb + vc;
            return Mathf.Abs(n) < 1e-20f ? Vector3.zero : ab * (vb / n) + ac * (vc / n);
        }

        // The finger of the shader: how thick it is, and how far in its tip goes (any further, and a hand would be crossed). The contact
        // of a finger is at its tip.
        private const float FingerRadius = 0.0085f, FingerDeep = 0.022f;

        /// <summary>A finger that points at the skin there: 0 just touches it, 1 is as far in as the skin can follow.</summary>
        internal Finger Press(Vector3 point, Vector3 normal, float press, KSTouchFolds settings)
        {
            float into = Mathf.Clamp(settings.depth * 0.03f * _measured.Size, 0.012f, FingerDeep);
            return new Finger { Position = point + normal * (FingerRadius - Mathf.Clamp01(press) * into), Axis = normal, Radius = FingerRadius };
        }

        internal float Size => _measured.Size;

        /// <summary>The avatar in the scene has the same mesh as the copy.</summary>
        internal Renderer Original(Renderer copy) => copy != null && _source.TryGetValue(copy, out var r) ? r : null;

        /// <summary>Where a ray meets the avatar as it stands now: the first thing one sees there, skin or not.</summary>
        internal bool Raycast(Ray ray, out Hit hit)
        {
            hit = default;
            float best = float.MaxValue;
            foreach (var r in _source.Keys)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.bounds.IntersectRay(ray, out float enter) || enter > best) continue;
                var solid = Shape(r);
                if (solid == null) continue;
                var toLocal = r is SkinnedMeshRenderer ? Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one).inverse : r.transform.worldToLocalMatrix;
                var o = toLocal.MultiplyPoint3x4(ray.origin);
                var dir = toLocal.MultiplyVector(ray.direction);
                var v = solid.Points;
                Material[] mats = null;
                for (int slot = 0; slot < solid.Faces.Length; slot++)
                {
                    var t = solid.Faces[slot];
                    if (t.Length == 0) continue;
                    mats = mats ?? r.sharedMaterials;
                    bool soft = Part(r, slot);
                    var mat = slot < mats.Length ? mats[slot] : null;
                    // one looks through a veil, a halo or a blush
                    if (!soft && (mat == null || mat.renderQueue > 2500)) continue;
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
                        hit = new Hit { Point = ray.origin + ray.direction * dist, Normal = KSTouchShape.Unit(toLocal.transpose.MultiplyVector(Vector3.Cross(ab, ac))), Renderer = r, Slot = slot, Soft = soft };
                    }
                }
            }
            if (best == float.MaxValue) return false;
            foreach (var z in _zones) hit.Zone |= (hit.Point - z.anchor.position).magnitude < z.radius;
            return true;
        }

        private bool Part(Renderer r, int slot)
        {
            foreach (var part in _parts) if (part.Renderer == r && part.Slot == slot) return part.Surface.touch;
            return false;
        }

        internal void PoseChanged() => _solids.Clear();
        /// <summary>Something was added to the scene, or taken away.</summary>
        internal void SceneChanged() => _lookedAt = -1;

        private Solid Shape(Renderer r)
        {
            if (_solids.TryGetValue(r, out var solid)) return solid;
            var smr = r as SkinnedMeshRenderer;
            var mesh = smr != null ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null || !(r is SkinnedMeshRenderer || r is MeshRenderer)) return _solids[r] = null;
            var baked = mesh;
            if (smr != null) { baked = new Mesh { hideFlags = HideFlags.HideAndDontSave }; smr.BakeMesh(baked); }      // in the renderer's place, its scale applied
            solid = new Solid { Points = baked.vertices, Faces = Enumerable.Range(0, mesh.subMeshCount).Select(i => KSTouchBuilder.Faces(mesh, i)).ToArray() };
            if (smr != null) UnityEngine.Object.DestroyImmediate(baked);
            return _solids[r] = solid;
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
