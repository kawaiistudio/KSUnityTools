// ─────────────────────────────────────────────────────────────────────────
//  Mesh Bone Extractor (engine)
//  Created by WiLLi, developer at Kawaii Studio.
//
//  Turns one mesh of an avatar (hair, tail, clothes, a prop) into an object of
//  its own that keeps only the bones it needs. The skeleton reduction, the mesh
//  pruning and the bounds are WiLLi's. The Kawaii Studio integration follows
//  what moves the piece: PhysBones that start above it, their colliders and
//  VRChat constraints, wherever they sit. Anything left behind is named.
// ─────────────────────────────────────────────────────────────────────────
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;

namespace KawaiiStudio.BoneExtractor
{
    public enum SkeletonRootMode
    {
        MinimalCommonRoot = 0,
        FullArmatureChain = 1
    }

    public enum PivotPlacementMode
    {
        AtExtractedRootBone = 0,
        MatchSourceRoot = 1
    }

    public enum MultiObjectMode
    {
        CombineIntoOne = 0,
        ExtractSeparately = 1
    }

    [Serializable]
    public class ExtractionOptions
    {
        public SkeletonRootMode skeletonMode = SkeletonRootMode.MinimalCommonRoot;
        public PivotPlacementMode pivotMode = PivotPlacementMode.AtExtractedRootBone;
        public MultiObjectMode multiObjectMode = MultiObjectMode.CombineIntoOne;
        public bool wrapInArmature = true;
        public bool keepTerminalTipBones = true;
        public bool copyPhysBones = true;
        public bool copyInternalConstraints = true;
        /// <summary>Also take the bones that colliders and constraints work from, when they are elsewhere on the avatar.</summary>
        public bool takeWhatTheyNeed = false;
        public bool pruneUnusedMeshBones = true;
        public bool hideOriginalInScene = false;
        public bool selectExtractedObject = true;
        public bool saveAsPrefab = false;
        public float weightThreshold = 0.001f;
        public Transform customRootBone = null;
        public string outputName = "";
        public string outputFolder = DefaultFolder;

        public const string DefaultFolder = "Assets/Kawaii Studio/Extracted";
    }

    public class DiscoveredRendererItem
    {
        public GameObject gameObject;
        public Renderer renderer;
        public bool isSkinned;
        public string relativePath;
        public int totalBoneSlots;
        public int weightedBoneCount;
        public bool selected;
    }

    public class BonePreviewNode
    {
        public Transform sourceBone;
        public string name;
        public int depth;
        public int weightedVertexCount;
        public float maxWeight;
        public bool isTipOrSupportBone;
        public bool isRootBone;
        public bool hasPhysBone;
    }

    public class MatchedPhysBoneInfo
    {
        public Component component;
        public string typeName;
        public Transform ownerTransform;
        public Transform effectiveRoot;
        public List<Transform> keptChildren = new List<Transform>();
        public List<Component> colliders = new List<Component>();
    }

    /// <summary>A Unity or VRChat constraint that moves one of the extracted objects.</summary>
    public class MatchedConstraintInfo
    {
        public Component component;
        public Transform ownerTransform;
        /// <summary>The object it moves: its own, or the VRChat "Target Transform".</summary>
        public Transform target;
    }

    public class ExtractionAnalysis
    {
        public bool isValid;
        public string errorMessage;

        public int selectedRendererCount;
        public int skinnedCount;
        public int staticMeshCount;
        public int totalOriginalBoneSlots;
        public int originalArmatureBoneCount;
        public int extractedBoneCount;
        public int removedBoneCount;
        public int detectedPhysBoneCount;
        public int detectedColliderCount;
        public int detectedConstraintCount;
        public bool hasUnreadableMesh;
        public bool willPruneAnyMesh;

        public Transform sourceRoot;
        public Transform armatureRoot;
        public Transform cutRootBone;

        public List<BonePreviewNode> boneTree = new List<BonePreviewNode>();
        public HashSet<Transform> keptBones = new HashSet<Transform>();
        public HashSet<Transform> weightedBones = new HashSet<Transform>();
        public Dictionary<Transform, int> boneVertexCounts = new Dictionary<Transform, int>();
        public Dictionary<Transform, float> boneMaxWeights = new Dictionary<Transform, float>();
        public List<MatchedPhysBoneInfo> matchedPhysBones = new List<MatchedPhysBoneInfo>();
        public List<MatchedConstraintInfo> matchedConstraints = new List<MatchedConstraintInfo>();
        /// <summary>True when "take what they need" would bring something more.</summary>
        public bool somethingLeftBehind;
        public List<string> warnings = new List<string>();
    }

    public class ExtractionResult
    {
        public bool success;
        public string message;
        public List<GameObject> createdSceneObjects = new List<GameObject>();
        public List<string> createdAssetPaths = new List<string>();
        public List<string> createdPrefabPaths = new List<string>();
        public int totalBonesExtracted;
        public int totalPhysBonesCopied;
        public int totalCollidersCopied;
        public int totalConstraintsCopied;
        public int totalPrunedMeshes;
        public List<string> warnings = new List<string>();
    }

    public static class MeshBoneExtractorEngine
    {
        private static string T(string english, params object[] values)
        {
            string text = KawaiiStudioLocalization.T(english);
            return values.Length == 0 ? text : string.Format(text, values);
        }

        private struct RendererWeightScan
        {
            public SkinnedMeshRenderer smr;
            public Mesh mesh;
            public bool unreadable;
            public HashSet<Transform> usedBones;
            public Dictionary<Transform, int> vertexCounts;
            public Dictionary<Transform, float> maxWeights;
        }

        private struct WeightedEntry
        {
            public int boneIndex;
            public float weight;
        }

        public static Transform FindSourceRoot(IList<GameObject> selectedObjects)
        {
            if (selectedObjects == null || selectedObjects.Count == 0)
                return null;

            List<Transform> anchors = new List<Transform>();
            for (int i = 0; i < selectedObjects.Count; i++)
            {
                GameObject go = selectedObjects[i];
                if (go == null) continue;
                anchors.Add(go.transform);

                SkinnedMeshRenderer[] smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int s = 0; s < smrs.Length; s++)
                {
                    SkinnedMeshRenderer smr = smrs[s];
                    if (smr == null) continue;
                    if (smr.rootBone != null) anchors.Add(smr.rootBone);
                    Transform[] bones = smr.bones;
                    if (bones != null)
                    {
                        for (int b = 0; b < bones.Length; b++)
                        {
                            if (bones[b] != null) anchors.Add(bones[b]);
                        }
                    }
                }
            }

            if (anchors.Count == 0)
                return null;

            Transform lca = anchors[0];
            for (int i = 1; i < anchors.Count; i++)
            {
                Transform next = ComputeLowestCommonAncestor(lca, anchors[i], null);
                if (next != null) lca = next;
            }

            Transform topRoot = lca.root;
            Transform walk = lca;
            while (walk != null)
            {
                if (PrefabUtility.IsAnyPrefabInstanceRoot(walk.gameObject) || walk.GetComponent<Animator>() != null)
                    return walk;
                walk = walk.parent;
            }

            return lca != null ? lca : topRoot;
        }

        public static List<DiscoveredRendererItem> DiscoverRenderers(GameObject rootOrSingle, bool selectAllByDefault = true)
        {
            List<DiscoveredRendererItem> results = new List<DiscoveredRendererItem>();
            if (rootOrSingle == null)
                return results;

            Renderer[] renderers = rootOrSingle.GetComponentsInChildren<Renderer>(true);
            Transform rootT = rootOrSingle.transform;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                MeshRenderer mr = r as MeshRenderer;
                if (smr == null && mr == null) continue;

                if (mr != null)
                {
                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                }
                else if (smr.sharedMesh == null)
                {
                    continue;
                }

                DiscoveredRendererItem item = new DiscoveredRendererItem
                {
                    gameObject = r.gameObject,
                    renderer = r,
                    isSkinned = smr != null,
                    relativePath = GetRelativePath(rootT, r.transform),
                    selected = selectAllByDefault
                };

                if (smr != null)
                {
                    Transform[] bones = smr.bones;
                    item.totalBoneSlots = bones != null ? bones.Length : 0;
                    RendererWeightScan scan = ScanSkinnedMeshWeights(smr, 0.001f);
                    item.weightedBoneCount = scan.usedBones.Count;
                }

                results.Add(item);
            }

            return results;
        }

        public static ExtractionAnalysis Analyze(
            IList<Renderer> selectedRenderers,
            ExtractionOptions options,
            Transform explicitSourceRoot = null)
        {
            ExtractionAnalysis analysis = new ExtractionAnalysis();
            if (options == null)
                options = new ExtractionOptions();

            List<Renderer> validRenderers = CollectValidRenderers(selectedRenderers);
            if (validRenderers.Count == 0)
            {
                analysis.isValid = false;
                analysis.errorMessage = T("Select at least one mesh.");
                return analysis;
            }

            analysis.selectedRendererCount = validRenderers.Count;
            List<GameObject> goList = new List<GameObject>(validRenderers.Count);
            for (int i = 0; i < validRenderers.Count; i++)
                goList.Add(validRenderers[i].gameObject);

            Transform sourceRoot = explicitSourceRoot != null ? explicitSourceRoot : FindSourceRoot(goList);
            if (sourceRoot == null)
                sourceRoot = validRenderers[0].transform.root;
            analysis.sourceRoot = sourceRoot;

            HashSet<Transform> anchorBones = new HashSet<Transform>();
            HashSet<Transform> allReferencedSkinnedBones = new HashSet<Transform>();
            float threshold = Mathf.Clamp(options.weightThreshold, 0f, 0.25f);

            for (int i = 0; i < validRenderers.Count; i++)
            {
                Renderer r = validRenderers[i];
                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                if (smr != null)
                {
                    analysis.skinnedCount++;
                    Transform[] bones = smr.bones;
                    if (bones != null)
                    {
                        analysis.totalOriginalBoneSlots += bones.Length;
                        for (int b = 0; b < bones.Length; b++)
                        {
                            if (bones[b] != null)
                                allReferencedSkinnedBones.Add(bones[b]);
                        }
                    }

                    RendererWeightScan scan = ScanSkinnedMeshWeights(smr, threshold);
                    if (scan.unreadable)
                    {
                        analysis.hasUnreadableMesh = true;
                        analysis.warnings.Add(T("The weights of '{0}' cannot be read: all its bones are kept.", smr.sharedMesh.name));
                    }

                    foreach (Transform ub in scan.usedBones)
                    {
                        if (ub == null) continue;
                        analysis.weightedBones.Add(ub);

                        int vc = 0;
                        scan.vertexCounts.TryGetValue(ub, out vc);
                        int existingVc = 0;
                        analysis.boneVertexCounts.TryGetValue(ub, out existingVc);
                        analysis.boneVertexCounts[ub] = existingVc + vc;

                        float mw = 0f;
                        scan.maxWeights.TryGetValue(ub, out mw);
                        float existingMw = 0f;
                        analysis.boneMaxWeights.TryGetValue(ub, out existingMw);
                        if (mw > existingMw)
                            analysis.boneMaxWeights[ub] = mw;
                    }
                }
                else
                {
                    analysis.staticMeshCount++;
                    Transform p = r.transform.parent;
                    if (p != null && p != sourceRoot && IsDescendantOrSelf(p, sourceRoot))
                    {
                        if (IsUnderArmatureOrSkeleton(p, sourceRoot))
                            anchorBones.Add(p);
                    }
                }
            }

            Transform armatureRoot = DetectArmatureRoot(sourceRoot, analysis.weightedBones, anchorBones, allReferencedSkinnedBones);
            analysis.armatureRoot = armatureRoot;

            Transform[] sourceAllTransforms = sourceRoot.GetComponentsInChildren<Transform>(true);
            HashSet<Transform> sourceTransformSet = new HashSet<Transform>(sourceAllTransforms);
            if (armatureRoot != null)
            {
                Transform[] armBones = armatureRoot.GetComponentsInChildren<Transform>(true);
                analysis.originalArmatureBoneCount = Mathf.Max(0, armBones.Length - (armatureRoot != sourceRoot ? 1 : 0));
            }
            else
            {
                analysis.originalArmatureBoneCount = Mathf.Max(allReferencedSkinnedBones.Count, sourceAllTransforms.Length - 1);
            }

            List<Transform> seedBones = new List<Transform>();
            foreach (Transform t in analysis.weightedBones)
            {
                if (t != null && sourceTransformSet.Contains(t))
                    seedBones.Add(t);
            }
            foreach (Transform t in anchorBones)
            {
                if (t != null && sourceTransformSet.Contains(t) && !seedBones.Contains(t))
                    seedBones.Add(t);
            }

            Transform cutRootBone = null;
            if (options.customRootBone != null && sourceTransformSet.Contains(options.customRootBone))
            {
                cutRootBone = options.customRootBone;
                int outsideCount = 0;
                for (int i = 0; i < seedBones.Count; i++)
                {
                    if (!IsDescendantOrSelf(seedBones[i], cutRootBone))
                        outsideCount++;
                }
                if (outsideCount > 0)
                {
                    analysis.warnings.Add(T("{0} bone(s) are outside '{1}': what they moved will follow '{1}' instead.", outsideCount, cutRootBone.name));
                }
            }
            else if (options.skeletonMode == SkeletonRootMode.FullArmatureChain && armatureRoot != null)
            {
                cutRootBone = DetermineTopChainBoneUnderArmature(armatureRoot, seedBones);
            }
            else if (seedBones.Count > 0)
            {
                cutRootBone = seedBones[0];
                for (int i = 1; i < seedBones.Count; i++)
                {
                    Transform candidate = ComputeLowestCommonAncestor(cutRootBone, seedBones[i], sourceRoot);
                    if (candidate != null)
                        cutRootBone = candidate;
                }

                if (cutRootBone == armatureRoot || cutRootBone == sourceRoot)
                {
                    cutRootBone = null; // Multi-branch at armature/source level: keep disconnected subtrees cleanly
                }
            }

            if (options.customRootBone != null && !sourceTransformSet.Contains(options.customRootBone))
            {
                analysis.warnings.Add(T("The chosen root bone '{0}' is not part of '{1}': it was ignored.", options.customRootBone.name, sourceRoot.name));
            }

            analysis.cutRootBone = cutRootBone;

            // Build minimal parent chains from seeds up to cutRootBone (or armature/source stop)
            HashSet<Transform> keptBones = analysis.keptBones;
            if (cutRootBone != null && cutRootBone != sourceRoot && cutRootBone != armatureRoot)
                keptBones.Add(cutRootBone);

            Transform chainStop = cutRootBone != null ? cutRootBone : (armatureRoot != null ? armatureRoot : sourceRoot);

            for (int i = 0; i < seedBones.Count; i++)
            {
                Transform seed = seedBones[i];
                if (cutRootBone != null && !IsDescendantOrSelf(seed, cutRootBone))
                    continue;

                Transform walk = seed;
                while (walk != null && sourceTransformSet.Contains(walk))
                {
                    if (walk == sourceRoot || (armatureRoot != null && walk == armatureRoot && walk != cutRootBone))
                        break;

                    keptBones.Add(walk);
                    if (walk == chainStop)
                        break;
                    walk = walk.parent;
                }
            }

            // PhysBone / DynamicBone detection & expansion
            HashSet<Transform> physBoneRootSet = new HashSet<Transform>();
            if (options.copyPhysBones)
            {
                DetectAndExpandPhysBones(sourceRoot, armatureRoot, ref cutRootBone, keptBones, physBoneRootSet, options, analysis);
                analysis.cutRootBone = cutRootBone;
            }
            else
            {
                DetectPhysBonesForTaggingOnly(sourceRoot, physBoneRootSet);
            }

            // Optional terminal tip bone retention
            HashSet<Transform> tipBonesAdded = new HashSet<Transform>();
            if (options.keepTerminalTipBones && keptBones.Count > 0)
            {
                HashSet<Transform> selectedRendererSet = new HashSet<Transform>(validRenderers.Select(r => r.transform));
                HashSet<Transform> excludedWeightedBones = CollectExcludedRendererWeightedBones(sourceRoot, validRenderers, threshold);

                List<Transform> currentKept = new List<Transform>(keptBones);
                for (int i = 0; i < currentKept.Count; i++)
                {
                    Transform bone = currentKept[i];
                    if (bone == null) continue;

                    if (bone == cutRootBone && (IsCommonTrunkBoneName(bone.name) || HasExcludedSiblingBranches(bone, keptBones)))
                        continue;

                    int cc = bone.childCount;
                    for (int c = 0; c < cc; c++)
                    {
                        Transform child = bone.GetChild(c);
                        if (child == null || keptBones.Contains(child)) continue;
                        if (selectedRendererSet.Contains(child)) continue;
                        if (child.GetComponentInChildren<Renderer>(true) != null) continue;
                        if (excludedWeightedBones.Contains(child)) continue;

                        if (child.childCount == 0 || LooksLikeTipBoneName(child.name))
                        {
                            keptBones.Add(child);
                            tipBonesAdded.Add(child);
                        }
                    }
                }
            }

            // What moves the piece from elsewhere: constraints, and the colliders its PhysBones bump into
            HashSet<Transform> own = new HashSet<Transform>(keptBones);
            own.UnionWith(validRenderers.Select(r => r.transform));
            if (options.copyInternalConstraints)
                MatchConstraints(sourceRoot, armatureRoot, ref cutRootBone, own, options, analysis);

            int colliderCount = MatchColliders(sourceRoot, armatureRoot, ref cutRootBone, own, options, analysis);
            analysis.cutRootBone = cutRootBone;
            NameOtherComponents(own, options, analysis);

            analysis.detectedPhysBoneCount = analysis.matchedPhysBones.Count;
            analysis.detectedColliderCount = colliderCount;
            analysis.detectedConstraintCount = analysis.matchedConstraints.Count;
            analysis.extractedBoneCount = keptBones.Count;
            analysis.removedBoneCount = Mathf.Max(0, analysis.originalArmatureBoneCount - keptBones.Count);

            if (options.pruneUnusedMeshBones && !analysis.hasUnreadableMesh)
            {
                for (int i = 0; i < validRenderers.Count; i++)
                {
                    SkinnedMeshRenderer smr = validRenderers[i] as SkinnedMeshRenderer;
                    if (smr == null || smr.sharedMesh == null) continue;
                    int origSlots = smr.bones != null ? smr.bones.Length : 0;
                    int activeInKept = 0;
                    if (smr.bones != null)
                    {
                        for (int b = 0; b < smr.bones.Length; b++)
                        {
                            Transform bt = smr.bones[b];
                            if (bt != null && keptBones.Contains(bt) && analysis.weightedBones.Contains(bt))
                                activeInKept++;
                        }
                    }
                    if (origSlots > Mathf.Max(1, activeInKept))
                    {
                        analysis.willPruneAnyMesh = true;
                        break;
                    }
                }
            }

            // Build DFS tree for preview & gizmo drawing
            BuildBonePreviewTree(sourceRoot, cutRootBone, keptBones, tipBonesAdded, physBoneRootSet, analysis);

            analysis.isValid = keptBones.Count > 0 || analysis.staticMeshCount > 0;
            if (!analysis.isValid)
                analysis.errorMessage = T("Nothing to extract was found.");

            return analysis;
        }

        public static ExtractionResult Extract(
            IList<Renderer> selectedRenderers,
            ExtractionOptions options,
            Transform explicitSourceRoot = null)
        {
            ExtractionResult result = new ExtractionResult();
            if (options == null)
                options = new ExtractionOptions();

            List<Renderer> validRenderers = CollectValidRenderers(selectedRenderers);
            if (validRenderers.Count == 0)
            {
                result.success = false;
                result.message = T("Select at least one mesh.");
                return result;
            }

            bool isPrefabAsset = EditorUtility.IsPersistent(validRenderers[0].gameObject);
            if (isPrefabAsset)
            {
                return ExtractFromPrefabAsset(validRenderers, options, explicitSourceRoot);
            }

            return ExtractLoadedHierarchy(validRenderers, options, explicitSourceRoot);
        }

        private static ExtractionResult ExtractFromPrefabAsset(
            List<Renderer> persistentRenderers,
            ExtractionOptions options,
            Transform explicitSourceRoot)
        {
            ExtractionResult result = new ExtractionResult();
            string assetPath = AssetDatabase.GetAssetPath(persistentRenderers[0].gameObject);
            if (string.IsNullOrEmpty(assetPath))
            {
                result.success = false;
                result.message = T("The file of this prefab was not found.");
                return result;
            }

            GameObject assetRoot = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (assetRoot == null)
            {
                result.success = false;
                result.message = T("The prefab '{0}' could not be opened.", assetPath);
                return result;
            }

            List<int[]> places = new List<int[]>(persistentRenderers.Count);
            for (int i = 0; i < persistentRenderers.Count; i++)
                places.Add(PlaceOf(assetRoot.transform, persistentRenderers[i].transform));
            int[] customRootPlace = options.customRootBone != null ? PlaceOf(assetRoot.transform, options.customRootBone) : null;
            int[] explicitRootPlace = explicitSourceRoot != null ? PlaceOf(assetRoot.transform, explicitSourceRoot) : null;

            bool isPrefabFile = assetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase); // LoadPrefabContents refuses a model file
            GameObject tempContents = null;
            try
            {
                tempContents = isPrefabFile ? PrefabUtility.LoadPrefabContents(assetPath) : UnityEngine.Object.Instantiate(assetRoot);
                if (tempContents == null)
                {
                    result.success = false;
                    result.message = T("The prefab '{0}' could not be opened.", assetPath);
                    return result;
                }
                tempContents.name = assetRoot.name;

                List<Renderer> tempRenderers = new List<Renderer>(places.Count);
                for (int i = 0; i < places.Count; i++)
                {
                    Transform found = AtPlace(tempContents.transform, places[i]);
                    Renderer r = found != null ? found.GetComponent<Renderer>() : null;
                    if (r != null) tempRenderers.Add(r);
                }

                ExtractionOptions localOptions = CloneOptions(options);
                localOptions.hideOriginalInScene = false;
                localOptions.customRootBone = AtPlace(tempContents.transform, customRootPlace);
                Transform tempExplicitRoot = AtPlace(tempContents.transform, explicitRootPlace);

                result = ExtractLoadedHierarchy(tempRenderers, localOptions, tempExplicitRoot != null ? tempExplicitRoot : tempContents.transform);
            }
            finally
            {
                if (tempContents != null)
                {
                    if (isPrefabFile) PrefabUtility.UnloadPrefabContents(tempContents);
                    else UnityEngine.Object.DestroyImmediate(tempContents);
                }
            }

            return result;
        }

        /// <summary>The child numbers that lead from a root to an object. Null when it is not below that root.</summary>
        private static int[] PlaceOf(Transform root, Transform target)
        {
            List<int> steps = new List<int>();
            for (; target != null && target != root; target = target.parent) steps.Insert(0, target.GetSiblingIndex());
            return target == root ? steps.ToArray() : null;
        }

        private static Transform AtPlace(Transform root, int[] place)
        {
            if (place == null) return null;
            foreach (int i in place)
            {
                if (i >= root.childCount) return null;
                root = root.GetChild(i);
            }
            return root;
        }

        private static ExtractionResult ExtractLoadedHierarchy(
            List<Renderer> validRenderers,
            ExtractionOptions options,
            Transform explicitSourceRoot)
        {
            ExtractionResult result = new ExtractionResult();

            if (options.multiObjectMode == MultiObjectMode.ExtractSeparately && validRenderers.Count > 1)
            {
                int undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Extract Mesh and Bones");

                for (int i = 0; i < validRenderers.Count; i++)
                {
                    ExtractionOptions singleOpts = CloneOptions(options);
                    singleOpts.multiObjectMode = MultiObjectMode.CombineIntoOne;
                    singleOpts.selectExtractedObject = false;
                    if (!string.IsNullOrEmpty(options.outputName))
                        singleOpts.outputName = options.outputName + "_" + validRenderers[i].gameObject.name;

                    List<Renderer> singleList = new List<Renderer> { validRenderers[i] };
                    ExtractionResult sub = ExtractSingleGroup(singleList, singleOpts, explicitSourceRoot);
                    if (!sub.success)
                    {
                        result.warnings.Add(sub.message);
                        continue;
                    }

                    result.createdSceneObjects.AddRange(sub.createdSceneObjects);
                    result.createdAssetPaths.AddRange(sub.createdAssetPaths);
                    result.createdPrefabPaths.AddRange(sub.createdPrefabPaths);
                    result.totalBonesExtracted += sub.totalBonesExtracted;
                    result.totalPhysBonesCopied += sub.totalPhysBonesCopied;
                    result.totalCollidersCopied += sub.totalCollidersCopied;
                    result.totalConstraintsCopied += sub.totalConstraintsCopied;
                    result.totalPrunedMeshes += sub.totalPrunedMeshes;
                    result.warnings.AddRange(sub.warnings);
                }

                Undo.CollapseUndoOperations(undoGroup);
                if (result.createdSceneObjects.Count > 0)
                {
                    result.success = true;
                    result.message = T("{0} objects extracted.", result.createdSceneObjects.Count);
                    if (options.selectExtractedObject)
                        Selection.objects = result.createdSceneObjects.ToArray();
                }
                else
                {
                    result.success = false;
                    result.message = result.warnings.Count > 0 ? result.warnings[0] : T("Nothing to extract was found.");
                }
                return result;
            }

            return ExtractSingleGroup(validRenderers, options, explicitSourceRoot);
        }

        private static ExtractionResult ExtractSingleGroup(
            List<Renderer> validRenderers,
            ExtractionOptions options,
            Transform explicitSourceRoot)
        {
            ExtractionResult result = new ExtractionResult();
            ExtractionAnalysis analysis = Analyze(validRenderers, options, explicitSourceRoot);
            result.warnings.AddRange(analysis.warnings);

            if (!analysis.isValid)
            {
                result.success = false;
                result.message = analysis.errorMessage;
                return result;
            }

            bool needsAssetFolder = options.saveAsPrefab || (options.pruneUnusedMeshBones && !analysis.hasUnreadableMesh && analysis.willPruneAnyMesh);
            string normalizedFolder = options.outputFolder;
            if (needsAssetFolder)
                normalizedFolder = EnsureAssetFolderExists(options.outputFolder);

            string baseName = ResolveOutputName(validRenderers, analysis, options);
            GameObject extractedRoot = new GameObject(baseName);
            Undo.RegisterCreatedObjectUndo(extractedRoot, "Extract Mesh and Bones");

            Transform srcRoot = analysis.sourceRoot;
            Transform cutRoot = analysis.cutRootBone;
            if (options.pivotMode == PivotPlacementMode.AtExtractedRootBone && cutRoot != null)
            {
                extractedRoot.transform.position = cutRoot.position;
                extractedRoot.transform.rotation = srcRoot != null ? srcRoot.rotation : Quaternion.identity;
                extractedRoot.transform.localScale = Vector3.one;
            }
            else if (srcRoot != null)
            {
                extractedRoot.transform.position = srcRoot.position;
                extractedRoot.transform.rotation = srcRoot.rotation;
                extractedRoot.transform.localScale = Vector3.one;
            }

            Transform boneParentRoot = extractedRoot.transform;
            if (options.wrapInArmature && analysis.keptBones.Count > 0)
            {
                GameObject armGo = new GameObject("Armature");
                armGo.transform.SetParent(extractedRoot.transform, false);
                armGo.transform.localPosition = Vector3.zero;
                armGo.transform.localRotation = Quaternion.identity;
                armGo.transform.localScale = Vector3.one;
                boneParentRoot = armGo.transform;
            }

            // Identify top kept bones (bones whose parent is not in keptBones)
            Dictionary<Transform, Transform> boneMap = new Dictionary<Transform, Transform>();
            List<Transform> orderedKept = GetHierarchyOrderedBones(analysis.keptBones);

            for (int i = 0; i < orderedKept.Count; i++)
            {
                Transform origBone = orderedKept[i];
                if (origBone == null) continue;

                GameObject clonedBoneGo = new GameObject(origBone.name);
                CopyObjectState(origBone.gameObject, clonedBoneGo);
                Transform newBoneT = clonedBoneGo.transform;
                boneMap[origBone] = newBoneT;

                if (origBone.parent != null && boneMap.ContainsKey(origBone.parent))
                {
                    newBoneT.SetParent(boneMap[origBone.parent], false);
                    newBoneT.localPosition = origBone.localPosition;
                    newBoneT.localRotation = origBone.localRotation;
                    newBoneT.localScale = origBone.localScale;
                }
                else
                {
                    newBoneT.SetParent(boneParentRoot, false);
                    SetWorldTRS(newBoneT, origBone.position, origBone.rotation, ExtractSignedLossyScale(origBone));
                }
            }

            Transform fallbackNewRootBone = DetermineFallbackNewRootBone(analysis, boneMap, extractedRoot.transform);
            Dictionary<Transform, Transform> meshObjMap = new Dictionary<Transform, Transform>();

            // Clone all selected Renderers
            for (int i = 0; i < validRenderers.Count; i++)
            {
                Renderer origR = validRenderers[i];
                Transform origT = origR.transform;
                Transform targetMeshT;
                bool reuseBoneGo = boneMap.TryGetValue(origT, out targetMeshT);

                if (!reuseBoneGo)
                {
                    string desiredName = MakeUniqueChildName(extractedRoot.transform, origR.gameObject.name);
                    GameObject meshGo = new GameObject(desiredName);
                    CopyObjectState(origR.gameObject, meshGo);
                    targetMeshT = meshGo.transform;

                    if (origT.parent != null && boneMap.ContainsKey(origT.parent))
                    {
                        targetMeshT.SetParent(boneMap[origT.parent], false);
                        targetMeshT.localPosition = origT.localPosition;
                        targetMeshT.localRotation = origT.localRotation;
                        targetMeshT.localScale = origT.localScale;
                    }
                    else
                    {
                        targetMeshT.SetParent(extractedRoot.transform, false);
                        SetWorldTRS(targetMeshT, origT.position, origT.rotation, ExtractSignedLossyScale(origT));
                    }
                }

                meshObjMap[origT] = targetMeshT;

                SkinnedMeshRenderer origSmr = origR as SkinnedMeshRenderer;
                if (origSmr != null)
                {
                    CloneSkinnedRenderer(
                        origSmr,
                        targetMeshT,
                        boneMap,
                        fallbackNewRootBone,
                        options,
                        normalizedFolder,
                        baseName,
                        analysis,
                        result);
                }
                else
                {
                    MeshRenderer origMr = origR as MeshRenderer;
                    if (origMr != null)
                        CloneStaticMeshRenderer(origMr, targetMeshT, boneMap);
                }
            }

            // Copy PhysBones / DynamicBones + Colliders on kept bones
            if (options.copyPhysBones && analysis.matchedPhysBones.Count > 0)
            {
                CopyMatchedPhysBonesAndColliders(analysis.matchedPhysBones, boneMap, meshObjMap, result);
            }

            if (options.copyInternalConstraints)
            {
                CopyMatchedConstraints(analysis.matchedConstraints, boneMap, meshObjMap, result);
            }

            if (options.saveAsPrefab)
            {
                if (string.IsNullOrEmpty(normalizedFolder))
                    normalizedFolder = EnsureAssetFolderExists(options.outputFolder);

                string prefabPath = AssetDatabase.GenerateUniqueAssetPath(normalizedFolder + "/" + SanitizeFileName(baseName) + ".prefab");
                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAssetAndConnect(extractedRoot, prefabPath, InteractionMode.UserAction);
                if (savedPrefab != null)
                {
                    result.createdPrefabPaths.Add(prefabPath);
                }
                else
                {
                    result.warnings.Add(T("The prefab could not be saved: {0}", prefabPath));
                }
            }

            if (options.hideOriginalInScene)
            {
                for (int i = 0; i < validRenderers.Count; i++)
                {
                    if (validRenderers[i] != null && !EditorUtility.IsPersistent(validRenderers[i].gameObject))
                    {
                        Undo.RecordObject(validRenderers[i].gameObject, "Hide Original Object");
                        validRenderers[i].gameObject.SetActive(false);
                    }
                }
            }

            if (options.selectExtractedObject)
            {
                Selection.activeGameObject = extractedRoot;
                EditorGUIUtility.PingObject(extractedRoot);
            }

            result.createdSceneObjects.Add(extractedRoot);
            result.totalBonesExtracted = boneMap.Count;
            result.success = true;
            result.message = T("'{0}' extracted with {1} bones.", extractedRoot.name, boneMap.Count);
            return result;
        }

        private static void CopyObjectState(GameObject from, GameObject to)
        {
            to.layer = from.layer;
            to.tag = from.tag;
            to.SetActive(from.activeSelf);
        }

        private static void CloneSkinnedRenderer(
            SkinnedMeshRenderer origSmr,
            Transform targetTransform,
            Dictionary<Transform, Transform> boneMap,
            Transform fallbackRootBone,
            ExtractionOptions options,
            string normalizedFolder,
            string baseName,
            ExtractionAnalysis analysis,
            ExtractionResult result)
        {
            SkinnedMeshRenderer newSmr = targetTransform.gameObject.AddComponent<SkinnedMeshRenderer>();
            Mesh origMesh = origSmr.sharedMesh;
            Transform[] origBones = origSmr.bones ?? new Transform[0];

            Transform newRootBone = fallbackRootBone;
            if (origSmr.rootBone != null && boneMap.ContainsKey(origSmr.rootBone))
                newRootBone = boneMap[origSmr.rootBone];
            else if (analysis.cutRootBone != null && boneMap.ContainsKey(analysis.cutRootBone))
                newRootBone = boneMap[analysis.cutRootBone];

            bool canPrune = options.pruneUnusedMeshBones
                && origMesh != null
                && !analysis.hasUnreadableMesh
                && origMesh.vertexCount > 0
                && origBones.Length > 0;

            bool prunedSuccessfully = false;
            if (canPrune)
            {
                prunedSuccessfully = TryCreatePrunedSkinnedMesh(
                    origSmr,
                    origMesh,
                    origBones,
                    boneMap,
                    newRootBone,
                    options.weightThreshold,
                    normalizedFolder,
                    baseName,
                    out Mesh prunedMesh,
                    out Transform[] prunedBones,
                    out string savedMeshPath);

                if (prunedSuccessfully && prunedMesh != null)
                {
                    newSmr.sharedMesh = prunedMesh;
                    newSmr.bones = prunedBones;
                    result.createdAssetPaths.Add(savedMeshPath);
                    result.totalPrunedMeshes++;
                }
            }

            if (!prunedSuccessfully)
            {
                newSmr.sharedMesh = origMesh;
                Transform[] remappedBones = new Transform[origBones.Length];
                for (int b = 0; b < origBones.Length; b++)
                {
                    Transform ob = origBones[b];
                    if (ob != null && boneMap.TryGetValue(ob, out Transform nb))
                        remappedBones[b] = nb;
                    else
                        remappedBones[b] = newRootBone;
                }
                newSmr.bones = remappedBones;
            }

            newSmr.enabled = origSmr.enabled;
            newSmr.rootBone = newRootBone;
            newSmr.sharedMaterials = origSmr.sharedMaterials;
            newSmr.shadowCastingMode = origSmr.shadowCastingMode;
            newSmr.receiveShadows = origSmr.receiveShadows;
            newSmr.lightProbeUsage = origSmr.lightProbeUsage;
            newSmr.reflectionProbeUsage = origSmr.reflectionProbeUsage;
            newSmr.updateWhenOffscreen = origSmr.updateWhenOffscreen;
            newSmr.skinnedMotionVectors = origSmr.skinnedMotionVectors;
            newSmr.quality = origSmr.quality;
            newSmr.allowOcclusionWhenDynamic = origSmr.allowOcclusionWhenDynamic;
            newSmr.renderingLayerMask = origSmr.renderingLayerMask;
            newSmr.sortingLayerID = origSmr.sortingLayerID;
            newSmr.sortingOrder = origSmr.sortingOrder;

            if (origSmr.probeAnchor != null && boneMap.TryGetValue(origSmr.probeAnchor, out Transform mappedAnchor))
                newSmr.probeAnchor = mappedAnchor;
            else
                newSmr.probeAnchor = null;

            if (origMesh != null)
            {
                int bsCount = origMesh.blendShapeCount;
                for (int bs = 0; bs < bsCount; bs++)
                {
                    newSmr.SetBlendShapeWeight(bs, origSmr.GetBlendShapeWeight(bs));
                }
            }

            newSmr.localBounds = ComputeSafeLocalBoundsForNewRoot(origSmr, newSmr, newRootBone);
        }

        private static bool TryCreatePrunedSkinnedMesh(
            SkinnedMeshRenderer origSmr,
            Mesh origMesh,
            Transform[] origBones,
            Dictionary<Transform, Transform> boneMap,
            Transform fallbackNewRootBone,
            float weightThreshold,
            string normalizedFolder,
            string baseName,
            out Mesh outMesh,
            out Transform[] outBones,
            out string outAssetPath)
        {
            outMesh = null;
            outBones = null;
            outAssetPath = null;

            int vertCount = origMesh.vertexCount;
            if (vertCount <= 0)
                return false;

            // Gather per-vertex raw weights
            List<WeightedEntry>[] vertexWeights = ReadPerVertexWeights(origMesh);
            if (vertexWeights == null || vertexWeights.Length != vertCount)
                return false;

            // Mark old bone slots referenced by vertex weights >= threshold
            bool[] slotHasSignificantWeight = new bool[origBones.Length];
            for (int v = 0; v < vertCount; v++)
            {
                List<WeightedEntry> list = vertexWeights[v];
                if (list == null || list.Count == 0) continue;

                bool anyAbove = false;
                int maxIdx = -1;
                float maxW = -1f;
                for (int j = 0; j < list.Count; j++)
                {
                    WeightedEntry we = list[j];
                    if (we.boneIndex < 0 || we.boneIndex >= origBones.Length) continue;
                    if (we.weight >= weightThreshold)
                    {
                        slotHasSignificantWeight[we.boneIndex] = true;
                        anyAbove = true;
                    }
                    if (we.weight > maxW)
                    {
                        maxW = we.weight;
                        maxIdx = we.boneIndex;
                    }
                }
                if (!anyAbove && maxIdx >= 0)
                    slotHasSignificantWeight[maxIdx] = true;
            }

            // Build kept compact bone list
            int[] oldSlotToNewSlot = new int[origBones.Length];
            for (int i = 0; i < oldSlotToNewSlot.Length; i++) oldSlotToNewSlot[i] = -1;

            List<Transform> newBoneList = new List<Transform>();
            List<Matrix4x4> newBindposes = new List<Matrix4x4>();
            Matrix4x4[] origBindposes = origMesh.bindposes;

            bool needsFallbackSlot = false;
            for (int i = 0; i < origBones.Length; i++)
            {
                if (!slotHasSignificantWeight[i])
                    continue;

                Transform origB = origBones[i];
                if (origB != null && boneMap.TryGetValue(origB, out Transform newB))
                {
                    oldSlotToNewSlot[i] = newBoneList.Count;
                    newBoneList.Add(newB);

                    Matrix4x4 bp = (origBindposes != null && i < origBindposes.Length) ? origBindposes[i] : Matrix4x4.identity;
                    if (MaxMatrixAbsDiff(newB.localToWorldMatrix, origB.localToWorldMatrix) >= 1e-4f)
                    {
                        bp = newB.worldToLocalMatrix * origB.localToWorldMatrix * bp;
                    }
                    newBindposes.Add(bp);
                }
                else
                {
                    needsFallbackSlot = true;
                }
            }

            // Skip cloning mesh only if zero slots were dropped and zero slots needed fallback
            if (!needsFallbackSlot && newBoneList.Count == origBones.Length)
                return false;

            int fallbackSlot = -1;
            if (needsFallbackSlot || newBoneList.Count == 0)
            {
                for (int i = 0; i < newBoneList.Count; i++)
                {
                    if (newBoneList[i] == fallbackNewRootBone)
                    {
                        fallbackSlot = i;
                        break;
                    }
                }
                if (fallbackSlot < 0)
                {
                    fallbackSlot = newBoneList.Count;
                    newBoneList.Add(fallbackNewRootBone);
                    newBindposes.Add(fallbackNewRootBone.worldToLocalMatrix * origSmr.transform.localToWorldMatrix);
                }

                for (int i = 0; i < origBones.Length; i++)
                {
                    if (slotHasSignificantWeight[i] && oldSlotToNewSlot[i] < 0)
                        oldSlotToNewSlot[i] = fallbackSlot;
                }
            }

            if (fallbackSlot < 0 && newBoneList.Count > 0)
                fallbackSlot = 0;

            // Rebuild normalized + merged + descending-sorted weights
            byte[] bonesPerVertexArr = new byte[vertCount];
            List<BoneWeight1> flatWeights = new List<BoneWeight1>(vertCount * 2);
            List<WeightedEntry> merged = new List<WeightedEntry>(8);

            for (int v = 0; v < vertCount; v++)
            {
                merged.Clear();
                List<WeightedEntry> srcList = vertexWeights[v];

                if (srcList != null)
                {
                    float bestRawW = -1f;
                    int bestRawSlot = fallbackSlot;
                    for (int j = 0; j < srcList.Count; j++)
                    {
                        int oldIdx = srcList[j].boneIndex;
                        float w = srcList[j].weight;
                        if (oldIdx < 0 || oldIdx >= origBones.Length) continue;
                        int newIdx = oldSlotToNewSlot[oldIdx];
                        if (newIdx < 0) newIdx = fallbackSlot;

                        if (w > bestRawW)
                        {
                            bestRawW = w;
                            bestRawSlot = newIdx;
                        }

                        if (w < weightThreshold) continue;

                        bool foundExisting = false;
                        for (int m = 0; m < merged.Count; m++)
                        {
                            if (merged[m].boneIndex == newIdx)
                            {
                                WeightedEntry tmp = merged[m];
                                tmp.weight += w;
                                merged[m] = tmp;
                                foundExisting = true;
                                break;
                            }
                        }
                        if (!foundExisting)
                        {
                            merged.Add(new WeightedEntry { boneIndex = newIdx, weight = w });
                        }
                    }

                    if (merged.Count == 0)
                    {
                        merged.Add(new WeightedEntry { boneIndex = bestRawSlot >= 0 ? bestRawSlot : fallbackSlot, weight = 1f });
                    }
                }
                else
                {
                    merged.Add(new WeightedEntry { boneIndex = fallbackSlot, weight = 1f });
                }

                merged.Sort((a, b) => b.weight.CompareTo(a.weight));
                if (merged.Count > 255)
                    merged.RemoveRange(255, merged.Count - 255);

                float sum = 0f;
                for (int m = 0; m < merged.Count; m++) sum += merged[m].weight;

                if (sum <= 1e-8f)
                {
                    merged.Clear();
                    merged.Add(new WeightedEntry { boneIndex = fallbackSlot, weight = 1f });
                    sum = 1f;
                }

                bonesPerVertexArr[v] = (byte)merged.Count;
                for (int m = 0; m < merged.Count; m++)
                {
                    flatWeights.Add(new BoneWeight1
                    {
                        boneIndex = merged[m].boneIndex,
                        weight = merged[m].weight / sum
                    });
                }
            }

            Mesh clonedMesh = UnityEngine.Object.Instantiate(origMesh);
            clonedMesh.name = SanitizeFileName(origMesh.name) + "_Extracted";

            NativeArray<byte> naBonesPerVertex = default(NativeArray<byte>);
            NativeArray<BoneWeight1> naAllWeights = default(NativeArray<BoneWeight1>);
            try
            {
                naBonesPerVertex = new NativeArray<byte>(bonesPerVertexArr, Allocator.Temp);
                naAllWeights = new NativeArray<BoneWeight1>(flatWeights.ToArray(), Allocator.Temp);
                clonedMesh.SetBoneWeights(naBonesPerVertex, naAllWeights);
                clonedMesh.bindposes = newBindposes.ToArray();
                clonedMesh.RecalculateBounds();
            }
            finally
            {
                if (naBonesPerVertex.IsCreated) naBonesPerVertex.Dispose();
                if (naAllWeights.IsCreated) naAllWeights.Dispose();
            }

            string folder = EnsureAssetFolderExists(normalizedFolder);
            string meshFileName = SanitizeFileName(baseName + "_" + origMesh.name) + "_Mesh.asset";
            string assetPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + meshFileName);
            AssetDatabase.CreateAsset(clonedMesh, assetPath);

            outMesh = clonedMesh;
            outBones = newBoneList.ToArray();
            outAssetPath = assetPath;
            return true;
        }

        private static void CloneStaticMeshRenderer(
            MeshRenderer origMr,
            Transform targetTransform,
            Dictionary<Transform, Transform> boneMap)
        {
            MeshFilter origMf = origMr.GetComponent<MeshFilter>();
            if (origMf != null && origMf.sharedMesh != null)
            {
                MeshFilter newMf = targetTransform.gameObject.GetComponent<MeshFilter>();
                if (newMf == null) newMf = targetTransform.gameObject.AddComponent<MeshFilter>();
                newMf.sharedMesh = origMf.sharedMesh;
            }

            MeshRenderer newMr = targetTransform.gameObject.GetComponent<MeshRenderer>();
            if (newMr == null) newMr = targetTransform.gameObject.AddComponent<MeshRenderer>();
            newMr.enabled = origMr.enabled;
            newMr.sharedMaterials = origMr.sharedMaterials;
            newMr.shadowCastingMode = origMr.shadowCastingMode;
            newMr.receiveShadows = origMr.receiveShadows;
            newMr.lightProbeUsage = origMr.lightProbeUsage;
            newMr.reflectionProbeUsage = origMr.reflectionProbeUsage;
            newMr.allowOcclusionWhenDynamic = origMr.allowOcclusionWhenDynamic;
            newMr.renderingLayerMask = origMr.renderingLayerMask;
            newMr.sortingLayerID = origMr.sortingLayerID;
            newMr.sortingOrder = origMr.sortingOrder;

            if (origMr.probeAnchor != null && boneMap.TryGetValue(origMr.probeAnchor, out Transform mappedAnchor))
                newMr.probeAnchor = mappedAnchor;
            else
                newMr.probeAnchor = null;
        }

        private static Bounds ComputeSafeLocalBoundsForNewRoot(
            SkinnedMeshRenderer origSmr,
            SkinnedMeshRenderer newSmr,
            Transform newRootBone)
        {
            Bounds fallbackWorld = origSmr.bounds;
            Mesh mesh = newSmr.sharedMesh;
            Transform[] bones = newSmr.bones;

            if (mesh != null && mesh.isReadable && mesh.vertexCount > 0 && bones != null && bones.Length > 0)
            {
                Vector3[] verts = mesh.vertices;
                Matrix4x4[] bindposes = mesh.bindposes;
                List<WeightedEntry>[] weights = ReadPerVertexWeights(mesh);

                if (verts != null && bindposes != null && weights != null && weights.Length == verts.Length)
                {
                    Matrix4x4[] skinMats = new Matrix4x4[bones.Length];
                    Matrix4x4 invRoot = newRootBone.worldToLocalMatrix;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        Transform bt = bones[b] != null ? bones[b] : newRootBone;
                        Matrix4x4 bp = b < bindposes.Length ? bindposes[b] : Matrix4x4.identity;
                        skinMats[b] = invRoot * bt.localToWorldMatrix * bp;
                    }

                    Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                    Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                    int validCount = 0;

                    for (int v = 0; v < verts.Length; v++)
                    {
                        List<WeightedEntry> wl = weights[v];
                        Vector3 p = verts[v];
                        Vector3 transformed = Vector3.zero;
                        float totalW = 0f;

                        if (wl != null && wl.Count > 0)
                        {
                            for (int j = 0; j < wl.Count; j++)
                            {
                                int bi = wl[j].boneIndex;
                                float bw = wl[j].weight;
                                if (bi >= 0 && bi < skinMats.Length && bw > 0f)
                                {
                                    transformed += skinMats[bi].MultiplyPoint3x4(p) * bw;
                                    totalW += bw;
                                }
                            }
                        }

                        if (totalW > 1e-5f)
                        {
                            if (Mathf.Abs(totalW - 1f) > 1e-3f)
                                transformed /= totalW;
                            min = Vector3.Min(min, transformed);
                            max = Vector3.Max(max, transformed);
                            validCount++;
                        }
                    }

                    if (validCount > 0)
                    {
                        Vector3 center = (min + max) * 0.5f;
                        Vector3 size = max - min;
                        Vector3 pad = new Vector3(
                            Mathf.Max(size.x * 0.05f, 0.02f),
                            Mathf.Max(size.y * 0.05f, 0.02f),
                            Mathf.Max(size.z * 0.05f, 0.02f));
                        return new Bounds(center, size + pad);
                    }
                }
            }

            // Fallback: transform the 8 world bounds corners into newRootBone local space
            Vector3 c = fallbackWorld.center;
            Vector3 e = fallbackWorld.extents;
            Vector3 lMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 lMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

            for (int dx = -1; dx <= 1; dx += 2)
            {
                for (int dy = -1; dy <= 1; dy += 2)
                {
                    for (int dz = -1; dz <= 1; dz += 2)
                    {
                        Vector3 worldCorner = c + new Vector3(e.x * dx, e.y * dy, e.z * dz);
                        Vector3 localCorner = newRootBone.InverseTransformPoint(worldCorner);
                        lMin = Vector3.Min(lMin, localCorner);
                        lMax = Vector3.Max(lMax, localCorner);
                    }
                }
            }

            Vector3 fbCenter = (lMin + lMax) * 0.5f;
            Vector3 fbSize = lMax - lMin;
            Vector3 fbPad = new Vector3(
                Mathf.Max(fbSize.x * 0.05f, 0.02f),
                Mathf.Max(fbSize.y * 0.05f, 0.02f),
                Mathf.Max(fbSize.z * 0.05f, 0.02f));
            return new Bounds(fbCenter, fbSize + fbPad);
        }

        private class CachedScan
        {
            public Mesh mesh;
            public int dirtyCount;
            public float threshold;
            public Transform[] bones;
            public RendererWeightScan scan;
        }

        private static readonly Dictionary<int, CachedScan> ScanCache = new Dictionary<int, CachedScan>();

        /// <summary>Forgets the weights read so far (the window does it when it closes).</summary>
        public static void ClearCache()
        {
            ScanCache.Clear();
        }

        private static RendererWeightScan ScanSkinnedMeshWeights(SkinnedMeshRenderer smr, float threshold)
        {
            if (smr == null || smr.sharedMesh == null)
                return ReadSkinnedMeshWeights(smr, threshold);

            Transform[] bones = smr.bones;
            int dirtyCount = EditorUtility.GetDirtyCount(smr.sharedMesh);
            CachedScan cached;
            if (ScanCache.TryGetValue(smr.GetInstanceID(), out cached) && cached.mesh == smr.sharedMesh && cached.dirtyCount == dirtyCount
                && cached.threshold == threshold && cached.bones.SequenceEqual(bones))
                return cached.scan;

            RendererWeightScan scan = ReadSkinnedMeshWeights(smr, threshold);
            ScanCache[smr.GetInstanceID()] = new CachedScan { mesh = smr.sharedMesh, dirtyCount = dirtyCount, threshold = threshold, bones = bones, scan = scan };
            return scan;
        }

        private static RendererWeightScan ReadSkinnedMeshWeights(SkinnedMeshRenderer smr, float threshold)
        {
            RendererWeightScan scan = new RendererWeightScan
            {
                smr = smr,
                mesh = smr != null ? smr.sharedMesh : null,
                unreadable = false,
                usedBones = new HashSet<Transform>(),
                vertexCounts = new Dictionary<Transform, int>(),
                maxWeights = new Dictionary<Transform, float>()
            };

            if (smr == null)
                return scan;

            Transform[] bones = smr.bones;
            if (bones == null || bones.Length == 0)
                return scan;

            Mesh mesh = scan.mesh;
            if (mesh == null)
                return scan;

            int vertCount = mesh.vertexCount;
            if (vertCount == 0)
                return scan;

            List<WeightedEntry>[] weights = ReadPerVertexWeights(mesh);
            if (weights == null || weights.Length == 0)
            {
                scan.unreadable = true;
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b] != null)
                        scan.usedBones.Add(bones[b]);
                }
                return scan;
            }

            HashSet<Transform> perVertexSeen = new HashSet<Transform>();
            for (int v = 0; v < weights.Length; v++)
            {
                List<WeightedEntry> wl = weights[v];
                if (wl == null || wl.Count == 0) continue;

                perVertexSeen.Clear();
                bool anyAbove = false;
                int maxIdx = -1;
                float maxW = -1f;

                for (int j = 0; j < wl.Count; j++)
                {
                    WeightedEntry we = wl[j];
                    if (we.boneIndex < 0 || we.boneIndex >= bones.Length) continue;
                    Transform bt = bones[we.boneIndex];
                    if (bt == null) continue;

                    if (we.weight > maxW)
                    {
                        maxW = we.weight;
                        maxIdx = we.boneIndex;
                    }

                    if (we.weight >= threshold)
                    {
                        anyAbove = true;
                        scan.usedBones.Add(bt);
                        perVertexSeen.Add(bt);

                        float existingMax = 0f;
                        scan.maxWeights.TryGetValue(bt, out existingMax);
                        if (we.weight > existingMax)
                            scan.maxWeights[bt] = we.weight;
                    }
                }

                if (!anyAbove && maxIdx >= 0 && bones[maxIdx] != null)
                {
                    Transform bt = bones[maxIdx];
                    scan.usedBones.Add(bt);
                    perVertexSeen.Add(bt);
                    float existingMax = 0f;
                    scan.maxWeights.TryGetValue(bt, out existingMax);
                    if (maxW > existingMax)
                        scan.maxWeights[bt] = maxW;
                }

                foreach (Transform seen in perVertexSeen)
                {
                    int cnt = 0;
                    scan.vertexCounts.TryGetValue(seen, out cnt);
                    scan.vertexCounts[seen] = cnt + 1;
                }
            }

            return scan;
        }

        private static List<WeightedEntry>[] ReadPerVertexWeights(Mesh mesh)
        {
            if (mesh == null)
                return null;

            int vertCount = mesh.vertexCount;
            if (vertCount <= 0)
                return null;

            // NOTE: GetBonesPerVertex() and GetAllBoneWeights() return read-only NativeArray views owned by Mesh.
            // NEVER call Dispose() on them!
            NativeArray<byte> bonesPerVertex = mesh.GetBonesPerVertex();
            NativeArray<BoneWeight1> allWeights = mesh.GetAllBoneWeights();

            if (bonesPerVertex.IsCreated && bonesPerVertex.Length == vertCount && allWeights.IsCreated && allWeights.Length > 0)
            {
                List<WeightedEntry>[] result = new List<WeightedEntry>[vertCount];
                int offset = 0;
                for (int v = 0; v < vertCount; v++)
                {
                    int count = bonesPerVertex[v];
                    List<WeightedEntry> list = new List<WeightedEntry>(count);
                    for (int k = 0; k < count && offset < allWeights.Length; k++)
                    {
                        BoneWeight1 bw = allWeights[offset++];
                        if (bw.weight > 0f)
                            list.Add(new WeightedEntry { boneIndex = bw.boneIndex, weight = bw.weight });
                    }
                    result[v] = list;
                }
                return result;
            }

            BoneWeight[] legacy = mesh.boneWeights;
            if (legacy != null && legacy.Length == vertCount)
            {
                List<WeightedEntry>[] result = new List<WeightedEntry>[vertCount];
                for (int v = 0; v < vertCount; v++)
                {
                    BoneWeight bw = legacy[v];
                    List<WeightedEntry> list = new List<WeightedEntry>(4);
                    if (bw.weight0 > 0f) list.Add(new WeightedEntry { boneIndex = bw.boneIndex0, weight = bw.weight0 });
                    if (bw.weight1 > 0f) list.Add(new WeightedEntry { boneIndex = bw.boneIndex1, weight = bw.weight1 });
                    if (bw.weight2 > 0f) list.Add(new WeightedEntry { boneIndex = bw.boneIndex2, weight = bw.weight2 });
                    if (bw.weight3 > 0f) list.Add(new WeightedEntry { boneIndex = bw.boneIndex3, weight = bw.weight3 });
                    result[v] = list;
                }
                return result;
            }

            return null;
        }

        private static bool IsPhysBone(Component c, out bool vrc)
        {
            string name = c != null ? c.GetType().Name : null;
            vrc = name == "VRCPhysBone";
            return vrc || name == "DynamicBone";
        }

        private static void DetectAndExpandPhysBones(
            Transform sourceRoot,
            Transform armatureRoot,
            ref Transform cutRootBone,
            HashSet<Transform> keptBones,
            HashSet<Transform> physBoneRootSet,
            ExtractionOptions options,
            ExtractionAnalysis analysis)
        {
            if (sourceRoot == null)
                return;

            List<Component> waiting = new List<Component>();
            foreach (Component c in sourceRoot.root.GetComponentsInChildren<Component>(true))
            {
                bool vrc;
                if (IsPhysBone(c, out vrc)) waiting.Add(c);
            }

            // a PhysBone that brings bones along can bring another PhysBone with them: go round until nothing changes
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int i = waiting.Count - 1; i >= 0; i--)
                {
                    if (!TryKeepPhysBone(waiting[i], sourceRoot, armatureRoot, ref cutRootBone, keptBones, physBoneRootSet, options, analysis))
                        continue;
                    waiting.RemoveAt(i);
                    changed = true;
                }
            }
            analysis.matchedPhysBones.Reverse();
        }

        private static bool TryKeepPhysBone(
            Component comp,
            Transform sourceRoot,
            Transform armatureRoot,
            ref Transform cutRootBone,
            HashSet<Transform> keptBones,
            HashSet<Transform> physBoneRootSet,
            ExtractionOptions options,
            ExtractionAnalysis analysis)
        {
            bool vrc;
            IsPhysBone(comp, out vrc);
            SerializedObject so = new SerializedObject(comp);
            Transform rootProp = GetTransformProperty(so, vrc ? "rootTransform" : "m_Root");
            Transform effectiveRoot = rootProp != null ? rootProp : comp.transform;
            HashSet<Transform> ignoreSet = new HashSet<Transform>(GetTransformListProperty(so, vrc ? "ignoreTransforms" : "m_Exclusions"));

            MatchedPhysBoneInfo info = new MatchedPhysBoneInfo
            {
                component = comp,
                typeName = comp.GetType().Name,
                ownerTransform = comp.transform,
                effectiveRoot = effectiveRoot
            };

            if (!keptBones.Contains(effectiveRoot))
            {
                // It starts above the piece. It still moves it if a kept branch hangs below, not excluded on the way.
                HashSet<Transform> path = new HashSet<Transform>();
                List<Transform> branches = new List<Transform>();
                foreach (Transform top in keptBones)
                {
                    if (top == null || (top.parent != null && keptBones.Contains(top.parent))) continue;
                    List<Transform> up = new List<Transform>();
                    Transform walk = top;
                    while (walk != null && walk != effectiveRoot && !ignoreSet.Contains(walk))
                    {
                        if (walk != top) up.Add(walk);
                        walk = walk.parent;
                    }
                    if (walk != effectiveRoot) continue;
                    branches.Add(top);
                    path.UnionWith(up);
                }
                if (branches.Count == 0)
                    return false;

                bool rootFixedByUser = options.customRootBone != null && !options.takeWhatTheyNeed;
                if (effectiveRoot == sourceRoot || effectiveRoot == armatureRoot || !IsDescendantOrSelf(effectiveRoot, sourceRoot) || rootFixedByUser)
                {
                    analysis.warnings.Add(T("The PhysBone '{0}' stays on the original: it starts at '{1}', above the extracted bones.", comp.name, effectiveRoot.name));
                    return true;
                }

                path.Add(effectiveRoot);
                keptBones.UnionWith(path);
                if (cutRootBone != null && IsDescendantOrSelf(cutRootBone, effectiveRoot))
                    cutRootBone = effectiveRoot;
                foreach (Transform branch in branches)
                    CollectPhysBoneSubtree(branch, ignoreSet, keptBones, info.keptChildren);
                foreach (Transform bone in path)
                    KeepChildCount(so, vrc, bone, ignoreSet, keptBones);
            }
            else if (effectiveRoot == cutRootBone)
            {
                // Effective root equals cutRootBone (possibly shared trunk bone like Head): only the branches that belong to the piece
                List<Transform> branches = new List<Transform>();
                for (int c = 0; c < effectiveRoot.childCount; c++)
                {
                    Transform ch = effectiveRoot.GetChild(c);
                    if (keptBones.Contains(ch) && !ignoreSet.Contains(ch)) branches.Add(ch);
                }
                if (branches.Count == 0)
                    return false;
                foreach (Transform branch in branches)
                    CollectPhysBoneSubtree(branch, ignoreSet, keptBones, info.keptChildren);
                KeepChildCount(so, vrc, effectiveRoot, ignoreSet, keptBones);
            }
            else
            {
                CollectPhysBoneSubtree(effectiveRoot, ignoreSet, keptBones, info.keptChildren);
            }

            physBoneRootSet.Add(effectiveRoot);
            info.colliders.AddRange(GetComponentListProperty(so, vrc ? "colliders" : "m_Colliders"));
            analysis.matchedPhysBones.Add(info);
            return true;
        }

        /// <summary>
        /// A VRChat PhysBone treats a bone with several children differently (Multi Child Type). When only one branch of such
        /// a bone comes along, its neighbours are kept as bare bones so that the chain moves as it did.
        /// </summary>
        private static void KeepChildCount(SerializedObject physBone, bool vrc, Transform bone, HashSet<Transform> ignoreSet, HashSet<Transform> keptBones)
        {
            SerializedProperty multi = vrc ? physBone.FindProperty("multiChildType") : null;
            if (multi == null) return;

            List<Transform> missing = new List<Transform>();
            int kept = 0;
            for (int c = 0; c < bone.childCount; c++)
            {
                Transform ch = bone.GetChild(c);
                if (ignoreSet.Contains(ch)) continue;
                if (keptBones.Contains(ch)) kept++; else missing.Add(ch);
            }
            // 0 = Ignore: "several children" is all that counts. First and Average look at where each of them is.
            int need = multi.intValue == 0 ? Mathf.Clamp(2 - kept, 0, missing.Count) : missing.Count;
            for (int i = 0; i < need; i++) keptBones.Add(missing[i]);
        }

        // ---------------------------------------------------------------- constraints, colliders, and what stays behind

        private static bool IsVrcConstraint(Component c)
        {
            for (Type t = c.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                if (t.Name == "VRCConstraintBase") return true;
            return false;
        }

        private static readonly HashSet<string> OwnLinks = new HashSet<string>
            { "m_GameObject", "m_Script", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "m_PrefabInternal", "m_PrefabParentObject" };

        private static Transform TransformOf(UnityEngine.Object o)
        {
            GameObject go = o as GameObject;
            if (go != null) return go.transform;
            Component c = o as Component;
            return c != null ? c.transform : null;
        }

        /// <summary>Goes through every link from a component to an object of the scene (never to a file).</summary>
        private static void EachSceneLink(SerializedObject so, Action<SerializedProperty, Transform> visit)
        {
            // a VRChat constraint keeps 16 fixed source slots: those past its length are leftovers, not sources
            SerializedProperty length = so.FindProperty("Sources.totalLength");
            SerializedProperty p = so.GetIterator();
            while (p.Next(true))
            {
                if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue == null) continue;
                if (OwnLinks.Contains(p.name) || EditorUtility.IsPersistent(p.objectReferenceValue)) continue;
                Transform t = TransformOf(p.objectReferenceValue);
                if (t == null) continue;
                if (length != null && IsUnusedSlot(p.propertyPath, length.intValue)) t = null;
                visit(p, t);
            }
        }

        private static bool IsUnusedSlot(string path, int length)
        {
            const string Slot = "Sources.source";
            if (!path.StartsWith(Slot, StringComparison.Ordinal)) return false;
            int end = path.IndexOf('.', Slot.Length), index;
            return end > 0 && int.TryParse(path.Substring(Slot.Length, end - Slot.Length), out index) && index >= length;
        }

        private static void MatchConstraints(
            Transform sourceRoot, Transform armatureRoot, ref Transform cutRootBone,
            HashSet<Transform> own, ExtractionOptions options, ExtractionAnalysis analysis)
        {
            foreach (Component c in sourceRoot.root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                bool vrc = IsVrcConstraint(c);
                IConstraint unity = c as IConstraint;
                if (!vrc && unity == null) continue;

                SerializedObject so = new SerializedObject(c);
                Transform target = vrc ? GetTransformProperty(so, "TargetTransform") : null;
                if (target == null) target = c.transform;
                if (!own.Contains(target)) continue;

                List<Transform> followed = new List<Transform>();
                EachSceneLink(so, (p, t) => { if (t != null && t != target && !followed.Contains(t)) followed.Add(t); });
                if (followed.Count == 0) continue; // no source: it does nothing

                List<Transform> outside = followed.Where(t => !own.Contains(t) && !analysis.keptBones.Contains(t)).ToList();
                if (outside.Count > 0)
                {
                    analysis.somethingLeftBehind = true;
                    if (options.takeWhatTheyNeed)
                        foreach (Transform t in outside) KeepSupportBone(t, sourceRoot, armatureRoot, ref cutRootBone, analysis.keptBones);
                    if (outside.Any(t => !analysis.keptBones.Contains(t)))
                    {
                        analysis.warnings.Add(T("The {0} of '{1}' stays on the original: it follows {2}.", c.GetType().Name, target.name, Names(outside)));
                        continue;
                    }
                }
                analysis.matchedConstraints.Add(new MatchedConstraintInfo { component = c, ownerTransform = c.transform, target = target });
            }
        }

        /// <summary>Where a collider works from: its root transform when it has one, else its own object.</summary>
        private static Transform ColliderRoot(Component collider)
        {
            Transform root = GetTransformProperty(new SerializedObject(collider), "rootTransform");
            return root != null ? root : collider.transform;
        }

        private static int MatchColliders(
            Transform sourceRoot, Transform armatureRoot, ref Transform cutRootBone,
            HashSet<Transform> own, ExtractionOptions options, ExtractionAnalysis analysis)
        {
            HashSet<Component> taken = new HashSet<Component>();
            foreach (MatchedPhysBoneInfo pb in analysis.matchedPhysBones)
            {
                List<Transform> left = new List<Transform>();
                foreach (Component c in pb.colliders)
                {
                    Transform root = ColliderRoot(c);
                    if (!own.Contains(root) && !analysis.keptBones.Contains(root))
                    {
                        analysis.somethingLeftBehind = true;
                        if (options.takeWhatTheyNeed) KeepSupportBone(root, sourceRoot, armatureRoot, ref cutRootBone, analysis.keptBones);
                    }
                    if (own.Contains(root) || analysis.keptBones.Contains(root)) taken.Add(c);
                    else left.Add(root);
                }
                if (left.Count > 0)
                    analysis.warnings.Add(T("{0} collider(s) of the PhysBone '{1}' stay on the original: {2}.", left.Count, pb.component.name, Names(left)));
            }
            return taken.Count;
        }

        /// <summary>Adds a bone from elsewhere, linked to the piece through their common parent so that both keep moving together.</summary>
        private static void KeepSupportBone(Transform bone, Transform sourceRoot, Transform armatureRoot, ref Transform cutRootBone, HashSet<Transform> keptBones)
        {
            if (bone == null || bone == sourceRoot || bone == armatureRoot || keptBones.Contains(bone)) return;
            if (keptBones.Count == 0 || !IsDescendantOrSelf(bone, sourceRoot)) { keptBones.Add(bone); return; }

            List<Transform> path = new List<Transform>();
            Transform walk = bone;
            while (walk != null && walk != sourceRoot && walk != armatureRoot && !keptBones.Contains(walk)) { path.Add(walk); walk = walk.parent; }
            if (walk != null && keptBones.Contains(walk)) { keptBones.UnionWith(path); return; }

            Transform shared = cutRootBone != null ? ComputeLowestCommonAncestor(cutRootBone, bone, sourceRoot) : null;
            bool real = shared != null && shared != sourceRoot && shared != armatureRoot;
            foreach (Transform t in path)
            {
                keptBones.Add(t);
                if (t == shared) break;
            }
            if (cutRootBone == null) return;
            for (walk = cutRootBone; walk != null && walk != sourceRoot && walk != armatureRoot; walk = walk.parent)
            {
                keptBones.Add(walk);
                if (walk == shared) break;
            }
            cutRootBone = real ? shared : null;
        }

        private static readonly HashSet<string> Handled = new HashSet<string>
            { "Transform", "RectTransform", "SkinnedMeshRenderer", "MeshRenderer", "MeshFilter", "Animator", "PipelineManager", "VRCAvatarDescriptor" };

        /// <summary>Contacts, particles, sounds, cloth... are not part of what this tool copies: say so instead of dropping them.</summary>
        private static void NameOtherComponents(HashSet<Transform> own, ExtractionOptions options, ExtractionAnalysis analysis)
        {
            SortedDictionary<string, int> others = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (Transform t in own)
            {
                if (t == null) continue;
                foreach (Component c in t.GetComponents<Component>())
                {
                    bool vrc;
                    if (c == null || Handled.Contains(c.GetType().Name) || IsPhysBone(c, out vrc) || c is IConstraint || IsVrcConstraint(c)) continue;
                    string name = c.GetType().Name;
                    if (name == "VRCPhysBoneCollider" || name == "DynamicBoneCollider" || name == "DynamicBonePlaneCollider") continue;
                    int n;
                    others.TryGetValue(name, out n);
                    others[name] = n + 1;
                }
            }
            if (others.Count > 0)
                analysis.warnings.Add(T("Not copied, still on the original: {0}.", string.Join(", ", others.Select(o => o.Value > 1 ? o.Value + " x " + o.Key : o.Key).ToArray())));
        }

        private static string Names(List<Transform> list)
        {
            string[] names = list.Where(t => t != null).Select(t => t.name).Distinct().ToArray();
            return names.Length <= 6 ? string.Join(", ", names) : string.Join(", ", names.Take(6).ToArray()) + " +" + (names.Length - 6);
        }

        private static void DetectPhysBonesForTaggingOnly(Transform sourceRoot, HashSet<Transform> physBoneRootSet)
        {
            if (sourceRoot == null) return;
            Component[] allComps = sourceRoot.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < allComps.Length; i++)
            {
                Component comp = allComps[i];
                if (comp == null) continue;
                string typeName = comp.GetType().Name;
                if (typeName != "VRCPhysBone" && typeName != "DynamicBone") continue;
                SerializedObject so = new SerializedObject(comp);
                Transform rootProp = GetTransformProperty(so, typeName == "VRCPhysBone" ? "rootTransform" : "m_Root");
                Transform effectiveRoot = rootProp != null ? rootProp : comp.transform;
                if (effectiveRoot != null)
                    physBoneRootSet.Add(effectiveRoot);
            }
        }

        private static void CollectPhysBoneSubtree(
            Transform current,
            HashSet<Transform> ignoreSet,
            HashSet<Transform> keptBones,
            List<Transform> outCollected)
        {
            if (current == null || ignoreSet.Contains(current))
                return;

            keptBones.Add(current);
            outCollected.Add(current);

            int cc = current.childCount;
            for (int i = 0; i < cc; i++)
            {
                CollectPhysBoneSubtree(current.GetChild(i), ignoreSet, keptBones, outCollected);
            }
        }

        /// <summary>The object that stands for an original one in the extracted hierarchy, or null.</summary>
        private static Transform Mapped(Transform original, Dictionary<Transform, Transform> boneMap, Dictionary<Transform, Transform> meshObjMap)
        {
            Transform t;
            if (original == null) return null;
            if (boneMap.TryGetValue(original, out t)) return t;
            return meshObjMap.TryGetValue(original, out t) ? t : null;
        }

        private static Component CopyTo(Component original, GameObject target)
        {
            Component copy = target.AddComponent(original.GetType());
            if (copy != null) EditorUtility.CopySerialized(original, copy);
            return copy;
        }

        /// <summary>Turns every link of a copied component to the matching extracted object. A link that has none is emptied: nothing may point back at the original.</summary>
        private static void Relink(SerializedObject so, Dictionary<Transform, Transform> boneMap, Dictionary<Transform, Transform> meshObjMap)
        {
            EachSceneLink(so, (p, t) =>
            {
                Transform to = Mapped(t, boneMap, meshObjMap);
                UnityEngine.Object value = p.objectReferenceValue;
                if (to == null) p.objectReferenceValue = null;
                else if (value is GameObject) p.objectReferenceValue = to.gameObject;
                else if (value is Transform) p.objectReferenceValue = to;
                else p.objectReferenceValue = to.GetComponent(value.GetType());
            });
        }

        private static void CopyMatchedPhysBonesAndColliders(
            List<MatchedPhysBoneInfo> matchedPhysBones,
            Dictionary<Transform, Transform> boneMap,
            Dictionary<Transform, Transform> meshObjMap,
            ExtractionResult result)
        {
            Dictionary<Component, Component> colliderMap = new Dictionary<Component, Component>();

            // the colliders whose place came along, on their own object or, when that one stays, on the bone they work from
            foreach (MatchedPhysBoneInfo info in matchedPhysBones)
            {
                foreach (Component original in info.colliders)
                {
                    if (original == null || colliderMap.ContainsKey(original)) continue;
                    Transform root = ColliderRoot(original);
                    Transform newRoot = Mapped(root, boneMap, meshObjMap);
                    if (newRoot == null) continue;
                    Transform owner = Mapped(original.transform, boneMap, meshObjMap) ?? newRoot;
                    Component copy = CopyTo(original, owner.gameObject);
                    if (copy == null) continue;

                    SerializedObject so = new SerializedObject(copy);
                    Relink(so, boneMap, meshObjMap);
                    SerializedProperty rootProp = so.FindProperty("rootTransform");
                    if (rootProp != null) rootProp.objectReferenceValue = owner == newRoot ? null : newRoot;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    colliderMap[original] = copy;
                    result.totalCollidersCopied++;
                }
            }

            foreach (MatchedPhysBoneInfo info in matchedPhysBones)
            {
                Transform newRoot = Mapped(info.effectiveRoot, boneMap, meshObjMap);
                if (info.component == null || newRoot == null) continue;
                Transform owner = Mapped(info.ownerTransform, boneMap, meshObjMap) ?? newRoot;
                Component copy = CopyTo(info.component, owner.gameObject);
                if (copy == null) continue;

                bool vrc = info.typeName == "VRCPhysBone";
                SerializedObject so = new SerializedObject(copy);
                ReplaceList(so.FindProperty(vrc ? "colliders" : "m_Colliders"), o =>
                {
                    Component c = o as Component, mapped;
                    return c != null && colliderMap.TryGetValue(c, out mapped) ? mapped : null;
                });
                ReplaceList(so.FindProperty(vrc ? "ignoreTransforms" : "m_Exclusions"), o => Mapped(o as Transform, boneMap, meshObjMap));
                RelinkOutside(so, owner.root, boneMap, meshObjMap);
                SerializedProperty rootProp = so.FindProperty(vrc ? "rootTransform" : "m_Root");
                if (rootProp != null) rootProp.objectReferenceValue = newRoot;
                so.ApplyModifiedPropertiesWithoutUndo();
                result.totalPhysBonesCopied++;
            }
        }

        /// <summary>Same as Relink, for a component whose lists already point at the copies.</summary>
        private static void RelinkOutside(SerializedObject so, Transform extractedRoot, Dictionary<Transform, Transform> boneMap, Dictionary<Transform, Transform> meshObjMap)
        {
            EachSceneLink(so, (p, t) =>
            {
                if (t != null && IsDescendantOrSelf(t, extractedRoot)) return;
                p.objectReferenceValue = p.objectReferenceValue is Transform ? Mapped(t, boneMap, meshObjMap) : null;
            });
        }

        private static void ReplaceList(SerializedProperty list, Func<UnityEngine.Object, UnityEngine.Object> map)
        {
            if (list == null || !list.isArray) return;
            List<UnityEngine.Object> kept = new List<UnityEngine.Object>();
            for (int i = 0; i < list.arraySize; i++)
            {
                UnityEngine.Object o = map(list.GetArrayElementAtIndex(i).objectReferenceValue);
                if (o != null) kept.Add(o);
            }
            list.arraySize = kept.Count;
            for (int i = 0; i < kept.Count; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = kept[i];
        }

        private static void CopyMatchedConstraints(
            List<MatchedConstraintInfo> constraints,
            Dictionary<Transform, Transform> boneMap,
            Dictionary<Transform, Transform> meshObjMap,
            ExtractionResult result)
        {
            foreach (MatchedConstraintInfo info in constraints)
            {
                Transform target = Mapped(info.target, boneMap, meshObjMap);
                if (info.component == null || target == null) continue;
                Transform owner = Mapped(info.ownerTransform, boneMap, meshObjMap) ?? target;
                Component copy = CopyTo(info.component, owner.gameObject);
                if (copy == null) continue;

                SerializedObject so = new SerializedObject(copy);
                Relink(so, boneMap, meshObjMap);
                SerializedProperty targetProp = so.FindProperty("TargetTransform");
                if (targetProp != null && targetProp.propertyType == SerializedPropertyType.ObjectReference)
                    targetProp.objectReferenceValue = owner == target ? null : target;
                MoveRestPose(so, info.target, target);
                so.ApplyModifiedPropertiesWithoutUndo();
                result.totalConstraintsCopied++;
            }
        }

        /// <summary>"At rest" values are relative to the parent. When the parent is not the same any more, they are converted.</summary>
        private static void MoveRestPose(SerializedObject so, Transform original, Transform copy)
        {
            Matrix4x4 from = original.parent != null ? original.parent.localToWorldMatrix : Matrix4x4.identity;
            Matrix4x4 to = copy.parent != null ? copy.parent.localToWorldMatrix : Matrix4x4.identity;
            if (MaxMatrixAbsDiff(from, to) < 1e-5f) return;

            SerializedProperty p = so.FindProperty("m_TranslationAtRest") ?? so.FindProperty("PositionAtRest");
            if (p != null && p.propertyType == SerializedPropertyType.Vector3)
                p.vector3Value = to.inverse.MultiplyPoint3x4(from.MultiplyPoint3x4(p.vector3Value));

            p = so.FindProperty("m_RotationAtRest") ?? so.FindProperty("RotationAtRest");
            if (p != null && p.propertyType == SerializedPropertyType.Vector3)
            {
                Quaternion parentFrom = original.parent != null ? original.parent.rotation : Quaternion.identity;
                Quaternion parentTo = copy.parent != null ? copy.parent.rotation : Quaternion.identity;
                p.vector3Value = (Quaternion.Inverse(parentTo) * parentFrom * Quaternion.Euler(p.vector3Value)).eulerAngles;
            }

            p = so.FindProperty("m_ScaleAtRest") ?? so.FindProperty("ScaleAtRest");
            if (p != null && p.propertyType == SerializedPropertyType.Vector3 && original.localScale == p.vector3Value)
                p.vector3Value = copy.localScale;
        }

        private static HashSet<Transform> CollectExcludedRendererWeightedBones(
            Transform sourceRoot,
            List<Renderer> includedRenderers,
            float threshold)
        {
            HashSet<Transform> excluded = new HashSet<Transform>();
            if (sourceRoot == null) return excluded;

            HashSet<Renderer> includedSet = new HashSet<Renderer>(includedRenderers);
            SkinnedMeshRenderer[] allSmrs = sourceRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < allSmrs.Length; i++)
            {
                SkinnedMeshRenderer smr = allSmrs[i];
                if (smr == null || includedSet.Contains(smr)) continue;

                RendererWeightScan scan = ScanSkinnedMeshWeights(smr, threshold);
                foreach (Transform bt in scan.usedBones)
                {
                    if (bt != null) excluded.Add(bt);
                }
            }
            return excluded;
        }

        private static Transform DetectArmatureRoot(
            Transform sourceRoot,
            HashSet<Transform> weightedBones,
            HashSet<Transform> anchorBones,
            HashSet<Transform> allReferencedSkinnedBones)
        {
            if (sourceRoot == null)
                return null;

            // Direct or shallow child named "Armature" or "Skeleton"
            Transform[] all = sourceRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t == sourceRoot) continue;
                string n = t.name;
                if (string.Equals(n, "Armature", StringComparison.OrdinalIgnoreCase))
                    return t;
            }

            // Otherwise check common parent of all weighted / referenced bones inside sourceRoot
            List<Transform> refs = new List<Transform>();
            foreach (Transform t in weightedBones) if (t != null) refs.Add(t);
            if (refs.Count == 0) foreach (Transform t in allReferencedSkinnedBones) if (t != null) refs.Add(t);
            if (refs.Count == 0) foreach (Transform t in anchorBones) if (t != null) refs.Add(t);

            if (refs.Count == 0)
                return null;

            Transform first = refs[0];
            Transform topChild = first;
            while (topChild != null && topChild.parent != null && topChild.parent != sourceRoot)
                topChild = topChild.parent;

            return (topChild != null && topChild.parent == sourceRoot) ? topChild : null;
        }

        private static Transform DetermineTopChainBoneUnderArmature(Transform armatureRoot, List<Transform> seedBones)
        {
            if (armatureRoot == null)
                return null;

            HashSet<Transform> directChildren = new HashSet<Transform>();
            for (int i = 0; i < seedBones.Count; i++)
            {
                Transform walk = seedBones[i];
                while (walk != null && walk.parent != armatureRoot)
                    walk = walk.parent;
                if (walk != null && walk.parent == armatureRoot)
                    directChildren.Add(walk);
            }

            if (directChildren.Count == 1)
                return directChildren.First();

            return armatureRoot;
        }

        private static bool IsUnderArmatureOrSkeleton(Transform node, Transform sourceRoot)
        {
            Transform walk = node;
            while (walk != null && walk != sourceRoot)
            {
                string n = walk.name.ToLowerInvariant();
                if (n.Contains("armature") || n.Contains("hips") || n.Contains("spine") ||
                    n.Contains("chest") || n.Contains("head") || n.Contains("bone") ||
                    n.Contains("skeleton") || n.Contains("pelvis") || n.Contains("tail") ||
                    n.Contains("hand") || n.Contains("shoulder") || n.Contains("leg") || n.Contains("foot"))
                    return true;
                walk = walk.parent;
            }
            return false;
        }

        private static bool IsCommonTrunkBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant().Replace(" ", "").Replace("_", "");
            return n == "hips" || n == "pelvis" || n == "spine" || n == "chest" ||
                   n == "upperchest" || n == "neck" || n == "head" || n == "armature" || n == "root";
        }

        private static bool HasExcludedSiblingBranches(Transform bone, HashSet<Transform> keptBones)
        {
            int cc = bone.childCount;
            for (int i = 0; i < cc; i++)
            {
                Transform ch = bone.GetChild(i);
                if (ch != null && !keptBones.Contains(ch))
                    return true;
            }
            return false;
        }

        private static bool LooksLikeTipBoneName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            return n.EndsWith("_end") || n.EndsWith(".end") || n.EndsWith("end") ||
                   n.EndsWith("_tip") || n.EndsWith(".tip") || n.EndsWith("_leaf") ||
                   n.Contains("physbone_end");
        }

        private static void BuildBonePreviewTree(
            Transform sourceRoot,
            Transform cutRootBone,
            HashSet<Transform> keptBones,
            HashSet<Transform> tipBonesAdded,
            HashSet<Transform> physBoneRootSet,
            ExtractionAnalysis analysis)
        {
            analysis.boneTree.Clear();
            if (keptBones.Count == 0)
                return;

            List<Transform> topBones = new List<Transform>();
            foreach (Transform b in keptBones)
            {
                if (b != null && (b.parent == null || !keptBones.Contains(b.parent)))
                    topBones.Add(b);
            }

            topBones.Sort((a, b) => a.GetSiblingIndex().CompareTo(b.GetSiblingIndex()));
            for (int i = 0; i < topBones.Count; i++)
            {
                AppendPreviewNodeRecursive(topBones[i], 0, cutRootBone, keptBones, tipBonesAdded, physBoneRootSet, analysis);
            }
        }

        private static void AppendPreviewNodeRecursive(
            Transform current,
            int depth,
            Transform cutRootBone,
            HashSet<Transform> keptBones,
            HashSet<Transform> tipBonesAdded,
            HashSet<Transform> physBoneRootSet,
            ExtractionAnalysis analysis)
        {
            if (current == null || !keptBones.Contains(current))
                return;

            int vc = 0;
            analysis.boneVertexCounts.TryGetValue(current, out vc);
            float mw = 0f;
            analysis.boneMaxWeights.TryGetValue(current, out mw);

            analysis.boneTree.Add(new BonePreviewNode
            {
                sourceBone = current,
                name = current.name,
                depth = depth,
                weightedVertexCount = vc,
                maxWeight = mw,
                isTipOrSupportBone = tipBonesAdded.Contains(current) || vc == 0,
                isRootBone = current == cutRootBone || depth == 0,
                hasPhysBone = physBoneRootSet.Contains(current)
            });

            int cc = current.childCount;
            for (int i = 0; i < cc; i++)
            {
                Transform child = current.GetChild(i);
                if (child != null && keptBones.Contains(child))
                    AppendPreviewNodeRecursive(child, depth + 1, cutRootBone, keptBones, tipBonesAdded, physBoneRootSet, analysis);
            }
        }

        private static List<Transform> GetHierarchyOrderedBones(HashSet<Transform> keptBones)
        {
            List<Transform> ordered = new List<Transform>(keptBones.Count);
            List<Transform> roots = new List<Transform>();
            foreach (Transform b in keptBones)
            {
                if (b != null && (b.parent == null || !keptBones.Contains(b.parent)))
                    roots.Add(b);
            }
            roots.Sort((a, b) => a.GetSiblingIndex().CompareTo(b.GetSiblingIndex()));

            for (int i = 0; i < roots.Count; i++)
                TraverseOrdered(roots[i], keptBones, ordered);
            return ordered;
        }

        private static void TraverseOrdered(Transform cur, HashSet<Transform> keptBones, List<Transform> ordered)
        {
            if (cur == null || !keptBones.Contains(cur)) return;
            ordered.Add(cur);
            int cc = cur.childCount;
            for (int i = 0; i < cc; i++)
                TraverseOrdered(cur.GetChild(i), keptBones, ordered);
        }

        private static Transform DetermineFallbackNewRootBone(
            ExtractionAnalysis analysis,
            Dictionary<Transform, Transform> boneMap,
            Transform extractedRootTransform)
        {
            if (analysis.cutRootBone != null && boneMap.TryGetValue(analysis.cutRootBone, out Transform mappedCut))
                return mappedCut;

            if (analysis.boneTree.Count > 0 && analysis.boneTree[0].sourceBone != null && boneMap.TryGetValue(analysis.boneTree[0].sourceBone, out Transform firstMapped))
                return firstMapped;

            return extractedRootTransform;
        }

        private static string ResolveOutputName(
            List<Renderer> validRenderers,
            ExtractionAnalysis analysis,
            ExtractionOptions options)
        {
            if (!string.IsNullOrWhiteSpace(options.outputName))
                return options.outputName.Trim();

            if (validRenderers.Count == 1)
                return validRenderers[0].gameObject.name + "_Standalone";

            if (analysis.cutRootBone != null)
                return analysis.cutRootBone.name + "_Standalone";

            if (analysis.sourceRoot != null)
                return analysis.sourceRoot.name + "_Extracted";

            return "Extracted_Standalone";
        }

        private static List<Renderer> CollectValidRenderers(IList<Renderer> input)
        {
            List<Renderer> valid = new List<Renderer>();
            if (input == null) return valid;

            HashSet<Renderer> seen = new HashSet<Renderer>();
            for (int i = 0; i < input.Count; i++)
            {
                Renderer r = input[i];
                if (r == null || seen.Contains(r)) continue;

                SkinnedMeshRenderer smr = r as SkinnedMeshRenderer;
                MeshRenderer mr = r as MeshRenderer;
                if (smr != null && smr.sharedMesh != null)
                {
                    seen.Add(r);
                    valid.Add(r);
                }
                else if (mr != null)
                {
                    MeshFilter mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        seen.Add(r);
                        valid.Add(r);
                    }
                }
            }
            return valid;
        }

        private static ExtractionOptions CloneOptions(ExtractionOptions src)
        {
            return new ExtractionOptions
            {
                skeletonMode = src.skeletonMode,
                pivotMode = src.pivotMode,
                multiObjectMode = src.multiObjectMode,
                wrapInArmature = src.wrapInArmature,
                keepTerminalTipBones = src.keepTerminalTipBones,
                copyPhysBones = src.copyPhysBones,
                copyInternalConstraints = src.copyInternalConstraints,
                takeWhatTheyNeed = src.takeWhatTheyNeed,
                pruneUnusedMeshBones = src.pruneUnusedMeshBones,
                hideOriginalInScene = src.hideOriginalInScene,
                selectExtractedObject = src.selectExtractedObject,
                saveAsPrefab = src.saveAsPrefab,
                weightThreshold = src.weightThreshold,
                customRootBone = src.customRootBone,
                outputName = src.outputName,
                outputFolder = src.outputFolder
            };
        }

        public static Transform ComputeLowestCommonAncestor(Transform a, Transform b, Transform stopAt)
        {
            if (a == null) return b;
            if (b == null) return a;
            if (a == b) return a;

            HashSet<Transform> ancestorsA = new HashSet<Transform>();
            Transform wa = a;
            while (wa != null)
            {
                ancestorsA.Add(wa);
                if (stopAt != null && wa == stopAt) break;
                wa = wa.parent;
            }

            Transform wb = b;
            while (wb != null)
            {
                if (ancestorsA.Contains(wb))
                    return wb;
                if (stopAt != null && wb == stopAt) break;
                wb = wb.parent;
            }

            return stopAt;
        }

        public static bool IsDescendantOrSelf(Transform node, Transform root)
        {
            if (node == null || root == null) return false;
            Transform walk = node;
            while (walk != null)
            {
                if (walk == root) return true;
                walk = walk.parent;
            }
            return false;
        }

        public static Vector3 ExtractSignedLossyScale(Transform t)
        {
            if (t == null) return Vector3.one;
            Matrix4x4 m = t.localToWorldMatrix;
            float sx = new Vector3(m.m00, m.m10, m.m20).magnitude;
            float sy = new Vector3(m.m01, m.m11, m.m21).magnitude;
            float sz = new Vector3(m.m02, m.m12, m.m22).magnitude;

            Vector3 ls = t.lossyScale;
            if (ls.x < 0f) sx = -sx;
            if (ls.y < 0f) sy = -sy;
            if (ls.z < 0f) sz = -sz;

            return new Vector3(sx, sy, sz);
        }

        private static void SetWorldTRS(Transform target, Vector3 worldPos, Quaternion worldRot, Vector3 worldLossyScale)
        {
            target.position = worldPos;
            target.rotation = worldRot;

            Vector3 parentScale = target.parent != null ? ExtractSignedLossyScale(target.parent) : Vector3.one;
            target.localScale = new Vector3(
                Mathf.Abs(parentScale.x) > 1e-6f ? worldLossyScale.x / parentScale.x : worldLossyScale.x,
                Mathf.Abs(parentScale.y) > 1e-6f ? worldLossyScale.y / parentScale.y : worldLossyScale.y,
                Mathf.Abs(parentScale.z) > 1e-6f ? worldLossyScale.z / parentScale.z : worldLossyScale.z);
        }

        private static float MaxMatrixAbsDiff(Matrix4x4 a, Matrix4x4 b)
        {
            float maxDiff = 0f;
            for (int i = 0; i < 16; i++)
            {
                float d = Mathf.Abs(a[i] - b[i]);
                if (d > maxDiff) maxDiff = d;
            }
            return maxDiff;
        }

        public static string EnsureAssetFolderExists(string folderPath)
        {
            string normalized = string.IsNullOrWhiteSpace(folderPath)
                ? ExtractionOptions.DefaultFolder
                : folderPath.Replace('\\', '/').Trim().TrimEnd('/');

            if (normalized != "Assets" && !normalized.StartsWith("Assets/", StringComparison.Ordinal))
                normalized = ExtractionOptions.DefaultFolder;

            if (AssetDatabase.IsValidFolder(normalized))
                return normalized;

            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
            return current;
        }

        public static string SanitizeFileName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "Extracted";

            char[] invalid = Path.GetInvalidFileNameChars();
            char[] chars = raw.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == '/' || chars[i] == '\\')
                    chars[i] = '_';
            }
            string cleaned = new string(chars).Trim();
            return string.IsNullOrEmpty(cleaned) ? "Extracted" : cleaned;
        }

        private static string MakeUniqueChildName(Transform parent, string desiredName)
        {
            if (parent == null) return desiredName;
            string candidate = desiredName;
            int idx = 1;
            while (parent.Find(candidate) != null)
            {
                candidate = desiredName + "_" + idx;
                idx++;
            }
            return candidate;
        }

        public static string GetRelativePath(Transform root, Transform target)
        {
            if (root == null || target == null) return string.Empty;
            if (root == target) return string.Empty;

            Stack<string> stack = new Stack<string>();
            Transform walk = target;
            while (walk != null && walk != root)
            {
                stack.Push(walk.name);
                walk = walk.parent;
            }

            if (walk != root)
                return target.name;

            return string.Join("/", stack.ToArray());
        }

        private static Transform GetTransformProperty(SerializedObject so, string propName)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null && prop.propertyType == SerializedPropertyType.ObjectReference)
                return prop.objectReferenceValue as Transform;
            return null;
        }

        private static List<Transform> GetTransformListProperty(SerializedObject so, string propName)
        {
            List<Transform> list = new List<Transform>();
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null && prop.isArray)
            {
                for (int i = 0; i < prop.arraySize; i++)
                {
                    Transform t = prop.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                    if (t != null) list.Add(t);
                }
            }
            return list;
        }

        private static List<Component> GetComponentListProperty(SerializedObject so, string propName)
        {
            List<Component> list = new List<Component>();
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null && prop.isArray)
            {
                for (int i = 0; i < prop.arraySize; i++)
                {
                    Component c = prop.GetArrayElementAtIndex(i).objectReferenceValue as Component;
                    if (c != null) list.Add(c);
                }
            }
            return list;
        }
    }
}
