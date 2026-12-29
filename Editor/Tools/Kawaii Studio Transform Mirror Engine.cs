// ─────────────────────────────────────────────────────────────────────────
//  Transform Mirror (engine)
//  Created by WiLLi, developer at Kawaii Studio.
//
//  Copies the pose of one side of an avatar to the other side, and makes the
//  mirrored copy of an object. The mirror maths, the rest pose compensation and
//  the left / right names (English, Japanese, Russian) are WiLLi's. The Kawaii
//  Studio integration pairs children by name, never removes an object that the
//  tool did not make, and keeps the prefab link of a copy.
// ─────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio.Mirror
{
    public enum MirrorPlane
    {
        X_LeftRight = 0,
        Y_TopBottom = 1,
        Z_FrontBack = 2
    }

    public enum RotationMirrorMethod
    {
        AutoRestPoseDelta = 0,
        PlaneReflectNegateLocalX = 1,
        PlaneReflectNegateLocalY = 2,
        PlaneReflectNegateLocalZ = 3,
        SimpleLocalFlip = 4
    }

    public enum CloneGeometryMode
    {
        PureRotationPositiveScale = 0,
        GeometryMirrorNegateScaleX = 1,
        GeometryMirrorNegateScaleY = 2,
        GeometryMirrorNegateScaleZ = 3
    }

    public struct RestPoseSnapshot
    {
        public Quaternion rotationInRoot;
        public Vector3 positionInRoot;
    }

    [Serializable]
    public class MirrorPoseOptions
    {
        public Transform symmetryRoot;
        public MirrorPlane plane = MirrorPlane.X_LeftRight;
        public RotationMirrorMethod rotationMethod = RotationMirrorMethod.AutoRestPoseDelta;
        public bool mirrorPosition = true;
        public bool mirrorRotation = true;
        public bool mirrorScale = true;
        public bool includeChildrenChain = false;
    }

    [Serializable]
    public class MirrorCloneOptions
    {
        public Transform symmetryRoot;
        public MirrorPlane plane = MirrorPlane.X_LeftRight;
        public Transform targetParent;
        public CloneGeometryMode geometryMode = CloneGeometryMode.PureRotationPositiveScale;
        public bool useRestPoseParentCompensation = true;
        public bool replaceExistingByName = true;
        public bool preservePrefabConnection = true;
        public string fallbackSuffix = " (Mirror)";
    }

    public class MirrorResult
    {
        public bool success;
        public int mirroredCount;
        public string methodUsed;
        public string message;
        public GameObject createdClone;
        /// <summary>Children without a counterpart on the other side: they were left alone.</summary>
        public List<string> unpaired = new List<string>();
    }

    public static class TransformMirrorEngine
    {
        private static string T(string english, params object[] values)
        {
            string text = KawaiiStudioLocalization.T(english);
            return values.Length == 0 ? text : string.Format(text, values);
        }

        public static Vector3 ReflectVector(Vector3 v, MirrorPlane plane)
        {
            switch (plane)
            {
                case MirrorPlane.X_LeftRight: return new Vector3(-v.x, v.y, v.z);
                case MirrorPlane.Y_TopBottom: return new Vector3(v.x, -v.y, v.z);
                case MirrorPlane.Z_FrontBack: return new Vector3(v.x, v.y, -v.z);
                default: return new Vector3(-v.x, v.y, v.z);
            }
        }

        public static Quaternion ReflectRotationDelta(Quaternion q, MirrorPlane plane)
        {
            Quaternion res;
            switch (plane)
            {
                case MirrorPlane.X_LeftRight:
                    res = new Quaternion(q.x, -q.y, -q.z, q.w);
                    break;
                case MirrorPlane.Y_TopBottom:
                    res = new Quaternion(-q.x, q.y, -q.z, q.w);
                    break;
                case MirrorPlane.Z_FrontBack:
                    res = new Quaternion(-q.x, -q.y, q.z, q.w);
                    break;
                default:
                    res = new Quaternion(q.x, -q.y, -q.z, q.w);
                    break;
            }
            return NormalizeQuaternion(res);
        }

        public static Quaternion NormalizeQuaternion(Quaternion q)
        {
            float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (magSq < 1e-8f)
                return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(magSq);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }

        public static Vector3 ReflectWorldPosition(Vector3 worldPos, Transform symRoot, MirrorPlane plane)
        {
            if (symRoot == null)
                return ReflectVector(worldPos, plane);

            Vector3 local = symRoot.InverseTransformPoint(worldPos);
            Vector3 reflected = ReflectVector(local, plane);
            return symRoot.TransformPoint(reflected);
        }

        public static Vector3 ReflectWorldDirection(Vector3 worldDir, Transform symRoot, MirrorPlane plane)
        {
            if (symRoot == null)
                return ReflectVector(worldDir, plane);

            Vector3 local = symRoot.InverseTransformDirection(worldDir);
            Vector3 reflected = ReflectVector(local, plane);
            return symRoot.TransformDirection(reflected);
        }

        public static Quaternion ComputePlaneReflectedWorldRotation(
            Quaternion srcWorldRot,
            Transform symRoot,
            MirrorPlane plane,
            RotationMirrorMethod negateAxisMethod)
        {
            Vector3 f = srcWorldRot * Vector3.forward;
            Vector3 u = srcWorldRot * Vector3.up;

            Vector3 rf = ReflectWorldDirection(f, symRoot, plane);
            Vector3 ru = ReflectWorldDirection(u, symRoot, plane);

            if (rf.sqrMagnitude < 1e-8f) rf = Vector3.forward;
            if (ru.sqrMagnitude < 1e-8f) ru = Vector3.up;
            rf.Normalize();
            ru.Normalize();

            switch (negateAxisMethod)
            {
                case RotationMirrorMethod.PlaneReflectNegateLocalY:
                    return Quaternion.LookRotation(rf, -ru);
                case RotationMirrorMethod.PlaneReflectNegateLocalZ:
                    return Quaternion.LookRotation(-rf, ru);
                default:
                    return Quaternion.LookRotation(rf, ru);
            }
        }

        public static bool HasRestPoseInfo(
            Transform src,
            Transform dst,
            Transform symRoot,
            Dictionary<int, RestPoseSnapshot> snapshots)
        {
            Quaternion rSrc, rDst;
            return TryGetRestRotationsInRoot(src, dst, symRoot, snapshots, out rSrc, out rDst);
        }

        public static bool TryGetRestRotationsInRoot(
            Transform src,
            Transform dst,
            Transform symRoot,
            Dictionary<int, RestPoseSnapshot> snapshots,
            out Quaternion restSrcInRoot,
            out Quaternion restDstInRoot)
        {
            restSrcInRoot = Quaternion.identity;
            restDstInRoot = Quaternion.identity;

            if (src == null || dst == null)
                return false;

            if (snapshots != null &&
                snapshots.TryGetValue(src.GetInstanceID(), out RestPoseSnapshot snapSrc) &&
                snapshots.TryGetValue(dst.GetInstanceID(), out RestPoseSnapshot snapDst))
            {
                restSrcInRoot = NormalizeQuaternion(snapSrc.rotationInRoot);
                restDstInRoot = NormalizeQuaternion(snapDst.rotationInRoot);
                return true;
            }

            Transform origSrc = GetCorrespondingTransform(src);
            Transform origDst = GetCorrespondingTransform(dst);
            if (origSrc != null && origDst != null)
            {
                Transform origRoot = symRoot != null ? GetCorrespondingTransform(symRoot) : null;
                Quaternion rootRot = origRoot != null ? origRoot.rotation : Quaternion.identity;
                Quaternion invRoot = Quaternion.Inverse(rootRot);
                restSrcInRoot = NormalizeQuaternion(invRoot * origSrc.rotation);
                restDstInRoot = NormalizeQuaternion(invRoot * origDst.rotation);
                return true;
            }

            return false;
        }

        public static Transform GetCorrespondingTransform(Transform t)
        {
            if (t == null)
                return null;

            Transform orig = PrefabUtility.GetCorrespondingObjectFromOriginalSource(t);
            if (orig != null)
                return orig;

            return PrefabUtility.GetCorrespondingObjectFromSource(t);
        }

        public static int CaptureRestPoseHierarchy(
            Transform srcRoot,
            Transform dstRoot,
            Transform symRoot,
            bool includeChildrenChain,
            Dictionary<int, RestPoseSnapshot> snapshots)
        {
            if (snapshots == null || srcRoot == null || dstRoot == null)
                return 0;

            Quaternion rootRot = symRoot != null ? symRoot.rotation : Quaternion.identity;
            Quaternion invRoot = Quaternion.Inverse(rootRot);

            List<KeyValuePair<Transform, Transform>> pairs = CollectPairedHierarchy(srcRoot, dstRoot, symRoot, MirrorPlane.X_LeftRight, includeChildrenChain);
            int count = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                Transform a = pairs[i].Key;
                Transform b = pairs[i].Value;
                if (a != null)
                {
                    snapshots[a.GetInstanceID()] = new RestPoseSnapshot
                    {
                        rotationInRoot = NormalizeQuaternion(invRoot * a.rotation),
                        positionInRoot = symRoot != null ? symRoot.InverseTransformPoint(a.position) : a.position
                    };
                    count++;
                }
                if (b != null)
                {
                    snapshots[b.GetInstanceID()] = new RestPoseSnapshot
                    {
                        rotationInRoot = NormalizeQuaternion(invRoot * b.rotation),
                        positionInRoot = symRoot != null ? symRoot.InverseTransformPoint(b.position) : b.position
                    };
                    count++;
                }
            }
            return count;
        }

        public static MirrorResult MirrorHierarchyPose(
            Transform srcRoot,
            Transform dstRoot,
            MirrorPoseOptions opts,
            Dictionary<int, RestPoseSnapshot> snapshots,
            bool recordUndo = true)
        {
            MirrorResult result = new MirrorResult();
            if (srcRoot == null || dstRoot == null || opts == null)
            {
                result.message = T("Choose a source and a target.");
                return result;
            }
            if (srcRoot == dstRoot)
            {
                result.message = T("The source and the target are the same object.");
                return result;
            }

            List<KeyValuePair<Transform, Transform>> pairs = CollectPairedHierarchy(
                srcRoot,
                dstRoot,
                opts.symmetryRoot,
                opts.plane,
                opts.includeChildrenChain,
                result.unpaired);

            if (pairs.Count == 0)
            {
                result.message = T("No matching object was found.");
                return result;
            }

            if (recordUndo)
            {
                UnityEngine.Object[] targets = new UnityEngine.Object[pairs.Count];
                for (int i = 0; i < pairs.Count; i++)
                    targets[i] = pairs[i].Value;
                Undo.RecordObjects(targets, "Mirror Pose");
            }

            string lastMethod = string.Empty;
            int count = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                string method;
                if (ApplySingleTransformPose(pairs[i].Key, pairs[i].Value, opts, snapshots, out method))
                {
                    count++;
                    if (string.IsNullOrEmpty(lastMethod))
                        lastMethod = method;
                }
            }

            result.success = count > 0;
            result.mirroredCount = count;
            result.methodUsed = lastMethod;
            result.message = T("{0} object(s) mirrored.", count);
            return result;
        }

        private static bool ApplySingleTransformPose(
            Transform src,
            Transform dst,
            MirrorPoseOptions opts,
            Dictionary<int, RestPoseSnapshot> snapshots,
            out string methodUsed)
        {
            methodUsed = string.Empty;
            if (src == null || dst == null || opts == null)
                return false;

            if (opts.mirrorPosition)
            {
                if (opts.rotationMethod == RotationMirrorMethod.SimpleLocalFlip && src.parent == dst.parent)
                    dst.localPosition = ReflectVector(src.localPosition, opts.plane);
                else
                    dst.position = ReflectWorldPosition(src.position, opts.symmetryRoot, opts.plane);
            }

            if (opts.mirrorRotation)
            {
                if (opts.rotationMethod == RotationMirrorMethod.AutoRestPoseDelta)
                {
                    Quaternion restSrcInRoot;
                    Quaternion restDstInRoot;
                    if (TryGetRestRotationsInRoot(src, dst, opts.symmetryRoot, snapshots, out restSrcInRoot, out restDstInRoot))
                    {
                        Quaternion rootRot = opts.symmetryRoot != null ? opts.symmetryRoot.rotation : Quaternion.identity;
                        Quaternion curSrcInRoot = NormalizeQuaternion(Quaternion.Inverse(rootRot) * src.rotation);
                        Quaternion deltaL = NormalizeQuaternion(curSrcInRoot * Quaternion.Inverse(restSrcInRoot));
                        Quaternion deltaR = ReflectRotationDelta(deltaL, opts.plane);
                        dst.rotation = NormalizeQuaternion(rootRot * (deltaR * restDstInRoot));
                        methodUsed = "RestPose Delta";
                    }
                    else
                    {
                        dst.rotation = ComputePlaneReflectedWorldRotation(
                            src.rotation, opts.symmetryRoot, opts.plane, RotationMirrorMethod.PlaneReflectNegateLocalX);
                        methodUsed = "Plane Reflect (Negate X)";
                    }
                }
                else if (opts.rotationMethod == RotationMirrorMethod.SimpleLocalFlip)
                {
                    dst.localRotation = ReflectRotationDelta(src.localRotation, opts.plane);
                    methodUsed = "Local Axis Flip";
                }
                else
                {
                    dst.rotation = ComputePlaneReflectedWorldRotation(src.rotation, opts.symmetryRoot, opts.plane, opts.rotationMethod);
                    methodUsed = opts.rotationMethod.ToString();
                }
            }
            else
            {
                methodUsed = "Position/Scale Only";
            }

            if (opts.mirrorScale)
            {
                dst.localScale = src.localScale;
            }

            EditorUtility.SetDirty(dst);
            return true;
        }

        public static List<KeyValuePair<Transform, Transform>> CollectPairedHierarchy(
            Transform srcRoot,
            Transform dstRoot,
            Transform symRoot,
            MirrorPlane plane,
            bool includeChildrenChain,
            List<string> unpaired = null)
        {
            List<KeyValuePair<Transform, Transform>> result = new List<KeyValuePair<Transform, Transform>>();
            if (srcRoot == null || dstRoot == null)
                return result;

            result.Add(new KeyValuePair<Transform, Transform>(srcRoot, dstRoot));
            if (!includeChildrenChain)
                return result;

            Queue<KeyValuePair<Transform, Transform>> queue = new Queue<KeyValuePair<Transform, Transform>>();
            queue.Enqueue(new KeyValuePair<Transform, Transform>(srcRoot, dstRoot));

            while (queue.Count > 0)
            {
                KeyValuePair<Transform, Transform> cur = queue.Dequeue();
                Transform sParent = cur.Key;
                Transform dParent = cur.Value;

                foreach (KeyValuePair<Transform, Transform> pair in PairChildren(sParent, dParent, unpaired))
                {
                    result.Add(pair);
                    queue.Enqueue(pair);
                }
            }

            return result;
        }

        private static string WithoutDigits(string name)
        {
            return Regex.Replace(name, @"\d+", "#").ToLowerInvariant();
        }

        /// <summary>
        /// Pairs the children of two parents: by mirrored name, then by identical name, then by order among names that only differ
        /// by a number. When no name says anything, by order if both sides have as many children. One object more on a side
        /// (a ring, a bracelet) no longer shifts all the others.
        /// </summary>
        private static List<KeyValuePair<Transform, Transform>> PairChildren(Transform sParent, Transform dParent, List<string> unpaired)
        {
            List<Transform> left = sParent.Cast<Transform>().ToList(), right = dParent.Cast<Transform>().ToList();
            Dictionary<Transform, Transform> pairs = new Dictionary<Transform, Transform>();
            Action<Transform, Transform> pair = (s, d) => { pairs[s] = d; right.Remove(d); };

            foreach (Transform s in left)
            {
                bool sided;
                string name = GenerateMirroredName(s.name, out sided);
                Transform d = sided ? right.FirstOrDefault(c => string.Equals(c.name, name, StringComparison.OrdinalIgnoreCase)) : null;
                if (d != null) pair(s, d);
            }
            foreach (Transform s in left.Where(s => !pairs.ContainsKey(s)).ToList())
            {
                Transform d = right.FirstOrDefault(c => string.Equals(c.name, s.name, StringComparison.OrdinalIgnoreCase));
                if (d != null) pair(s, d);
            }

            // a name with a side that has no opposite stays alone; the others may be numbered bones
            List<Transform> freeLeft = left.Where(s => !pairs.ContainsKey(s) && !HasSide(s.name)).ToList();
            List<Transform> freeRight = right.Where(d => !HasSide(d.name)).ToList();
            if (pairs.Count == 0 && freeLeft.Count == left.Count && freeLeft.Count == freeRight.Count && freeRight.Count == dParent.childCount)
            {
                for (int i = 0; i < freeLeft.Count; i++) pair(freeLeft[i], freeRight[i]);
            }
            else
            {
                foreach (IGrouping<string, Transform> group in freeLeft.GroupBy(s => WithoutDigits(s.name)).ToList())
                {
                    List<Transform> same = freeRight.Where(d => WithoutDigits(d.name) == group.Key).ToList();
                    List<Transform> mine = group.ToList();
                    if (same.Count != mine.Count) continue;
                    for (int i = 0; i < mine.Count; i++) pair(mine[i], same[i]);
                }
            }

            if (unpaired != null)
                unpaired.AddRange(left.Where(s => !pairs.ContainsKey(s)).Select(s => s.name));
            return left.Where(s => pairs.ContainsKey(s)).Select(s => new KeyValuePair<Transform, Transform>(s, pairs[s])).ToList();
        }

        private static bool HasSide(string name)
        {
            bool sided;
            GenerateMirroredName(name, out sided);
            return sided;
        }

        /// <summary>Changes when the source moves, or one of its children when they are mirrored too.</summary>
        public static int PoseStamp(Transform src, bool includeChildren)
        {
            if (src == null) return 0;
            int stamp = 17;
            foreach (Transform t in includeChildren ? src.GetComponentsInChildren<Transform>(true) : new[] { src })
                stamp = unchecked(((stamp * 31 + t.localPosition.GetHashCode()) * 31 + t.localRotation.GetHashCode()) * 31 + t.localScale.GetHashCode());
            return unchecked((stamp * 31 + src.position.GetHashCode()) * 31 + src.rotation.GetHashCode());
        }

        // ---------------------------------------------------------------- mirrored copy

        private static bool MovesByItself(Component c)
        {
            if (c == null) return false;
            string n = c.GetType().Name;
            return c is SkinnedMeshRenderer || c is UnityEngine.Animations.IConstraint || c is ParticleSystem || c is Cloth
                || n == "VRCPhysBone" || n == "DynamicBone" || n.StartsWith("VRC", StringComparison.Ordinal) && n.EndsWith("Constraint", StringComparison.Ordinal);
        }

        /// <summary>A rigid object can be truly mirrored (negative scale). Bones, PhysBones and constraints cannot take one: turn the copy instead.</summary>
        public static CloneGeometryMode SuggestGeometryMode(Transform src)
        {
            return src != null && src.GetComponentsInChildren<Component>(true).Any(MovesByItself)
                ? CloneGeometryMode.PureRotationPositiveScale
                : CloneGeometryMode.GeometryMirrorNegateScaleX;
        }

        /// <summary>True when the object holds a mesh moved by bones that are not in it: a copy would stay on the original's bones.</summary>
        public static bool HasBonesOutside(Transform src)
        {
            return src != null && src.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(s => s.bones.Any(b => b != null && !b.IsChildOf(src)));
        }

        private const string ClonesKey = "KawaiiStudio.TransformMirror.Copies";

        private static string Mark(Transform original, GameObject copy)
        {
            return "," + original.GetInstanceID() + ">" + copy.GetInstanceID() + ",";
        }

        private static bool IsCopyOf(Transform original, GameObject o)
        {
            return SessionState.GetString(ClonesKey, string.Empty).Contains(Mark(original, o));
        }

        private static void Remember(Transform original, GameObject copy)
        {
            SessionState.SetString(ClonesKey, SessionState.GetString(ClonesKey, string.Empty) + Mark(original, copy));
        }

        /// <summary>The same as Ctrl+D: the copy keeps its prefab links and the changes made on them.</summary>
        private static GameObject Duplicate(GameObject original)
        {
            // a change made by a script may not be written down as an override yet: without this the copy would lose it
            foreach (Component c in original.GetComponentsInChildren<Component>(true))
                if (c != null && PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);

            UnityEngine.Object[] selection = Selection.objects;
            try
            {
                Selection.objects = new UnityEngine.Object[] { original };
                Unsupported.DuplicateGameObjectsUsingPasteboard();
                GameObject copy = Selection.activeGameObject;
                return copy != null && copy != original ? copy : null;
            }
            finally
            {
                Selection.objects = selection;
            }
        }

        public static MirrorResult CreateMirroredClone(Transform src, MirrorCloneOptions opts)
        {
            MirrorResult result = new MirrorResult();
            if (src == null || opts == null)
            {
                result.message = T("Choose a source.");
                return result;
            }

            Transform targetParent = opts.targetParent;
            bool swapped;
            string mirroredName = GenerateMirroredName(src.name, out swapped);
            string cloneName = swapped ? mirroredName : (src.name + (opts.fallbackSuffix ?? " (Mirror)"));

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Create Mirrored Copy");
            if (opts.replaceExistingByName)
                RemovePreviousCopy(targetParent, src);
            bool nameTaken = Siblings(targetParent, src).Any(o => string.Equals(o.name, cloneName, StringComparison.OrdinalIgnoreCase));
            string wantedName = cloneName;

            GameObject cloneObj = opts.preservePrefabConnection ? Duplicate(src.gameObject) : null;
            if (cloneObj != null)
            {
                if (cloneObj.transform.parent != targetParent)
                    Undo.SetTransformParent(cloneObj.transform, targetParent, "Create Mirrored Copy");
                Undo.RegisterFullObjectHierarchyUndo(cloneObj, "Create Mirrored Copy");
            }
            else
            {
                cloneObj = UnityEngine.Object.Instantiate(src.gameObject, targetParent);
                Undo.RegisterCreatedObjectUndo(cloneObj, "Create Mirrored Copy");
            }
            for (int i = 1; nameTaken; i++)
            {
                cloneName = wantedName + " (" + i + ")";
                nameTaken = Siblings(targetParent, cloneObj.transform).Any(o => string.Equals(o.name, cloneName, StringComparison.OrdinalIgnoreCase));
            }
            cloneObj.name = cloneName;

            RotationMirrorMethod rotMethod;
            switch (opts.geometryMode)
            {
                case CloneGeometryMode.GeometryMirrorNegateScaleY:
                    rotMethod = RotationMirrorMethod.PlaneReflectNegateLocalY;
                    break;
                case CloneGeometryMode.GeometryMirrorNegateScaleZ:
                    rotMethod = RotationMirrorMethod.PlaneReflectNegateLocalZ;
                    break;
                default:
                    rotMethod = RotationMirrorMethod.PlaneReflectNegateLocalX;
                    break;
            }

            Vector3 targetWorldPos;
            Quaternion targetWorldRot;
            string methodLabel;

            bool usedRestComp = false;
            if (opts.useRestPoseParentCompensation && src.parent != null && targetParent != null && src.parent != targetParent)
            {
                Transform origSrcParent = GetCorrespondingTransform(src.parent);
                Transform origDstParent = GetCorrespondingTransform(targetParent);
                Transform origSymRoot = opts.symmetryRoot != null ? GetCorrespondingTransform(opts.symmetryRoot) : null;

                if (origSrcParent != null && origDstParent != null)
                {
                    Vector3 pLocalInSrcParent = src.parent.InverseTransformPoint(src.position);
                    Quaternion rLocalInSrcParent = Quaternion.Inverse(src.parent.rotation) * src.rotation;

                    Vector3 pRestWorld = origSrcParent.TransformPoint(pLocalInSrcParent);
                    Quaternion rRestWorld = origSrcParent.rotation * rLocalInSrcParent;

                    Vector3 pRestReflected = ReflectWorldPosition(pRestWorld, origSymRoot, opts.plane);
                    Quaternion rRestReflected = ComputePlaneReflectedWorldRotation(rRestWorld, origSymRoot, opts.plane, rotMethod);

                    Vector3 pLocalInDstParent = origDstParent.InverseTransformPoint(pRestReflected);
                    Quaternion rLocalInDstParent = Quaternion.Inverse(origDstParent.rotation) * rRestReflected;

                    targetWorldPos = targetParent.TransformPoint(pLocalInDstParent);
                    targetWorldRot = NormalizeQuaternion(targetParent.rotation * rLocalInDstParent);
                    usedRestComp = true;
                }
                else
                {
                    targetWorldPos = ReflectWorldPosition(src.position, opts.symmetryRoot, opts.plane);
                    targetWorldRot = ComputePlaneReflectedWorldRotation(src.rotation, opts.symmetryRoot, opts.plane, rotMethod);
                }
            }
            else
            {
                targetWorldPos = ReflectWorldPosition(src.position, opts.symmetryRoot, opts.plane);
                targetWorldRot = ComputePlaneReflectedWorldRotation(src.rotation, opts.symmetryRoot, opts.plane, rotMethod);
            }

            cloneObj.transform.position = targetWorldPos;
            cloneObj.transform.rotation = targetWorldRot;

            Vector3 sc = src.localScale;
            if (src.parent != null && targetParent != null && src.parent != targetParent)
            {
                Vector3 srcPScale = src.parent.lossyScale;
                Vector3 dstPScale = targetParent.lossyScale;
                if (Mathf.Abs(dstPScale.x) > 1e-5f) sc.x *= srcPScale.x / dstPScale.x;
                if (Mathf.Abs(dstPScale.y) > 1e-5f) sc.y *= srcPScale.y / dstPScale.y;
                if (Mathf.Abs(dstPScale.z) > 1e-5f) sc.z *= srcPScale.z / dstPScale.z;
            }

            if (opts.geometryMode == CloneGeometryMode.GeometryMirrorNegateScaleX) sc.x = -sc.x;
            else if (opts.geometryMode == CloneGeometryMode.GeometryMirrorNegateScaleY) sc.y = -sc.y;
            else if (opts.geometryMode == CloneGeometryMode.GeometryMirrorNegateScaleZ) sc.z = -sc.z;

            cloneObj.transform.localScale = sc;

            if (targetParent == null && src.parent == null)
                cloneObj.transform.SetSiblingIndex(src.GetSiblingIndex() + 1);

            methodLabel = opts.geometryMode == CloneGeometryMode.PureRotationPositiveScale
                ? (usedRestComp ? "Pure Rotation + RestPose Parent Comp" : "Pure Rotation (Positive Scale)")
                : ($"{opts.geometryMode} + {(usedRestComp ? "RestPose Parent Comp" : "Plane Reflect")}");

            EditorUtility.SetDirty(cloneObj);
            Remember(src, cloneObj);
            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = cloneObj;
            EditorGUIUtility.PingObject(cloneObj);

            result.success = true;
            result.mirroredCount = 1;
            result.methodUsed = methodLabel;
            result.createdClone = cloneObj;
            result.message = T("'{0}' created.", cloneName) + (cloneName != wantedName ? " " + T("'{0}' was already there and was not made by this tool: it was kept.", wantedName) : string.Empty);
            return result;
        }

        private static List<GameObject> Siblings(Transform parent, Transform exclude)
        {
            if (parent != null)
                return parent.Cast<Transform>().Where(t => t != exclude).Select(t => t.gameObject).ToList();
            UnityEngine.SceneManagement.Scene scene = exclude.gameObject.scene;
            return scene.IsValid() ? scene.GetRootGameObjects().Where(o => o.transform != exclude).ToList() : new List<GameObject>();
        }

        /// <summary>Removes the copy an earlier click made of this object. An object of the avatar that happens to have its name is not touched.</summary>
        private static void RemovePreviousCopy(Transform parent, Transform original)
        {
            foreach (GameObject o in Siblings(parent, original))
                if (IsCopyOf(original, o)) Undo.DestroyObjectImmediate(o);
        }

        public static Transform FindAvatarOrSymmetryRoot(Transform src, Transform dst = null)
        {
            if (src == null)
                return null;

            Transform animRoot = FindNearestAnimatorTransform(src);
            if (dst != null)
            {
                if (animRoot != null && dst.IsChildOf(animRoot))
                    return animRoot;

                Transform lca = FindLowestCommonAncestor(src, dst);
                if (lca != null && lca != src && lca != dst)
                    return lca;
            }

            if (animRoot != null)
                return animRoot;

            Transform topRoot = src.root;
            return (topRoot != null && topRoot != src) ? topRoot : null;
        }

        private static Transform FindNearestAnimatorTransform(Transform t)
        {
            Transform cur = t;
            while (cur != null)
            {
                if (cur.GetComponent<Animator>() != null)
                    return cur;
                cur = cur.parent;
            }
            return null;
        }

        private static Transform FindLowestCommonAncestor(Transform a, Transform b)
        {
            if (a == null || b == null)
                return null;

            HashSet<Transform> ancestorsA = new HashSet<Transform>();
            Transform cur = a;
            while (cur != null)
            {
                ancestorsA.Add(cur);
                cur = cur.parent;
            }

            cur = b;
            while (cur != null)
            {
                if (ancestorsA.Contains(cur))
                    return cur;
                cur = cur.parent;
            }

            return null;
        }

        public static Transform FindOppositeTransform(Transform src, Transform searchRoot, MirrorPlane plane)
        {
            if (src == null)
                return null;

            Transform root = searchRoot != null ? searchRoot : src.root;
            if (root == null)
                return null;

            bool swapped;
            string mirroredName = GenerateMirroredName(src.name, out swapped);
            Transform[] all = root.GetComponentsInChildren<Transform>(true);

            if (swapped)
            {
                Transform bestByName = null;
                int bestScore = int.MaxValue;
                int srcDepth = GetDepth(src);

                for (int i = 0; i < all.Length; i++)
                {
                    Transform cand = all[i];
                    if (cand == src || cand.IsChildOf(src))
                        continue;

                    if (string.Equals(cand.name, mirroredName, StringComparison.OrdinalIgnoreCase))
                    {
                        int score = Math.Abs(GetDepth(cand) - srcDepth);
                        if (cand.parent == src.parent)
                            score -= 10;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestByName = cand;
                        }
                    }
                }
                if (bestByName != null)
                    return bestByName;
            }

            // Spatial symmetry fallback among transforms with similar hierarchy depth
            Vector3 targetPos = ReflectWorldPosition(src.position, root, plane);
            if (Vector3.Distance(src.position, targetPos) < 0.005f)
                return null; // On the center plane itself

            int depth = GetDepth(src);
            Transform bestSpatial = null;
            float bestDist = 0.08f;

            for (int i = 0; i < all.Length; i++)
            {
                Transform cand = all[i];
                if (cand == src || cand.IsChildOf(src) || src.IsChildOf(cand))
                    continue;
                if (Math.Abs(GetDepth(cand) - depth) > 1)
                    continue;

                float d = Vector3.Distance(cand.position, targetPos);
                if (d < bestDist && d < Vector3.Distance(cand.position, src.position))
                {
                    bestDist = d;
                    bestSpatial = cand;
                }
            }

            return bestSpatial;
        }

        public static Transform FindSuggestedTargetParentForClone(Transform src, Transform symRoot, MirrorPlane plane)
        {
            if (src == null || src.parent == null)
                return null;

            bool swapped;
            GenerateMirroredName(src.parent.name, out swapped);
            if (swapped)
            {
                Transform oppositeParent = FindOppositeTransform(src.parent, symRoot != null ? symRoot : src.root, plane);
                if (oppositeParent != null)
                    return oppositeParent;
            }

            return src.parent;
        }

        private static int GetDepth(Transform t)
        {
            int d = 0;
            Transform cur = t;
            while (cur != null)
            {
                d++;
                cur = cur.parent;
            }
            return d;
        }

        public static string GenerateMirroredName(string name, out bool swappedSide)
        {
            swappedSide = false;
            if (string.IsNullOrEmpty(name))
                return name;

            string current = name;

            // 1. Japanese Left / Right (\u5DE6 / \u53F3)
            if (current.IndexOf('\u5DE6') >= 0 || current.IndexOf('\u53F3') >= 0)
            {
                string swapped = SwapPair(current, "\u5DE6", "\u53F3");
                if (swapped != current) { swappedSide = true; return swapped; }
            }

            // 2. Russian Left / Right
            string[][] ruPairs =
            {
                new[] { "\u041B\u0435\u0432\u043E\u0435", "\u041F\u0440\u0430\u0432\u043E\u0435" },
                new[] { "\u043B\u0435\u0432\u043E\u0435", "\u043F\u0440\u0430\u0432\u043E\u0435" },
                new[] { "\u041B\u0435\u0432\u044B\u0439", "\u041F\u0440\u0430\u0432\u044B\u0439" },
                new[] { "\u043B\u0435\u0432\u044B\u0439", "\u043F\u0440\u0430\u0432\u044B\u0439" },
                new[] { "\u041B\u0435\u0432\u0430\u044F", "\u041F\u0440\u0430\u0432\u0430\u044F" },
                new[] { "\u043B\u0435\u0432\u0430\u044F", "\u043F\u0440\u0430\u0432\u0430\u044F" },
                new[] { "\u041B\u0435\u0432", "\u041F\u0440\u0430\u0432" },
                new[] { "\u043B\u0435\u0432", "\u043F\u0440\u0430\u0432" }
            };
            for (int i = 0; i < ruPairs.Length; i++)
            {
                string swapped = SwapPair(current, ruPairs[i][0], ruPairs[i][1]);
                if (swapped != current) { swappedSide = true; return swapped; }
            }

            // 3. Explicit English words Left / Right (safe case variants)
            bool wordChanged = false;
            string wordSwapped = Regex.Replace(current, @"(Left|RIGHT|LEFT|Right|(?<![a-zA-Z])left(?![a-zA-Z])|(?<![a-zA-Z])right(?![a-zA-Z]))", m =>
            {
                wordChanged = true;
                switch (m.Value)
                {
                    case "Left": return "Right";
                    case "Right": return "Left";
                    case "LEFT": return "RIGHT";
                    case "RIGHT": return "LEFT";
                    case "left": return "right";
                    case "right": return "left";
                    default: return m.Value;
                }
            });
            if (wordChanged)
            {
                swappedSide = true;
                return wordSwapped;
            }

            // 4. Delimited single-letter L / R tokens (e.g. Ear_L, .l, L_Ear, Bip01 L Hand, Arm_R_01)
            bool tokenChanged = false;
            string tokenSwapped = Regex.Replace(current, @"(?<![A-Za-z0-9])([LlRr])(?![A-Za-z0-9])", m =>
            {
                char ch = m.Value[0];
                // Require explicit separator when lowercase l/r appears (so stray 'a l' in prose isn't accidentally flipped)
                if (ch == 'l' || ch == 'r')
                {
                    int idx = m.Index;
                    bool hasPrevSep = idx > 0 && (current[idx - 1] == '_' || current[idx - 1] == '.' || current[idx - 1] == '-');
                    bool hasNextSep = idx + 1 < current.Length && (current[idx + 1] == '_' || current[idx + 1] == '.' || current[idx + 1] == '-');
                    if (!hasPrevSep && !hasNextSep)
                        return m.Value;
                }

                tokenChanged = true;
                switch (ch)
                {
                    case 'L': return "R";
                    case 'R': return "L";
                    case 'l': return "r";
                    case 'r': return "l";
                    default: return m.Value;
                }
            });

            if (tokenChanged)
            {
                swappedSide = true;
                return tokenSwapped;
            }

            return current;
        }

        private static string SwapPair(string input, string a, string b)
        {
            if (string.IsNullOrEmpty(input))
                return input;

            string token = "\uE001\uE002SWAP\uE003";
            if (!input.Contains(a) && !input.Contains(b))
                return input;

            return input.Replace(a, token).Replace(b, a).Replace(token, b);
        }
    }
}
