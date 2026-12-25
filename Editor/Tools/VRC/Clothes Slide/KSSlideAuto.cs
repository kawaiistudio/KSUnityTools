#if UNITY_2022_1_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// The prefab does its own set-up: put anywhere in an avatar, it finds the body and the garments that can slide, and does it again
    /// for clothes that are added later. What was switched off by hand stays off.
    /// </summary>
    [InitializeOnLoad]
    internal static class KSSlideAuto
    {
        internal const string PrefabGuid = "bc977dc63cec438d8482b8e215218900";
        private static bool _queued;

        static KSSlideAuto()
        {
            EditorApplication.hierarchyChanged -= Later;
            EditorApplication.hierarchyChanged += Later;
        }

        /// <summary>The settings of an avatar: on the prefab in it, or on the avatar itself.</summary>
        internal static KSClothesSlide Of(GameObject avatar) => avatar == null ? null : avatar.GetComponentInChildren<KSClothesSlide>(true);

        internal static GameObject Avatar(KSClothesSlide s)
        {
            var descriptor = s != null ? s.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (descriptor != null) return descriptor.gameObject;
            var animator = s != null ? s.GetComponentInParent<Animator>(true) : null;
            return animator != null ? animator.gameObject : s != null ? s.gameObject : null;
        }

        /// <summary>Puts the prefab in an avatar, set up. An avatar that has one keeps it. With <paramref name="move"/>, settings that
        /// an older version left on the avatar itself go to the prefab.</summary>
        internal static KSClothesSlide Put(GameObject avatar, bool move = false)
        {
            var s = Of(avatar);
            if (s != null && (!move || s.gameObject != avatar)) return s;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(PrefabGuid));
            GameObject made;
            if (prefab != null && prefab.GetComponent<KSClothesSlide>() != null) made = (GameObject)PrefabUtility.InstantiatePrefab(prefab, avatar.transform);
            else { made = new GameObject("Clothes Slide"); made.transform.SetParent(avatar.transform, false); made.AddComponent<KSClothesSlide>(); }
            Undo.RegisterCreatedObjectUndo(made, "Clothes Slide");
            s = made.GetComponent<KSClothesSlide>();
            Configure(s);
            return s;
        }

        [MenuItem("GameObject/Kawaii Studio/Clothes Slide", false, 20)]
        private static void Add(MenuCommand command)
        {
            var on = command.context as GameObject ?? Selection.activeGameObject;
            var avatar = on != null ? on.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (avatar != null) Selection.activeObject = Put(avatar.gameObject, true).gameObject;
        }

        [MenuItem("GameObject/Kawaii Studio/Clothes Slide", true)]
        private static bool CanAdd() => Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) != null;

        private static void Later()
        {
            if (_queued || EditorApplication.isPlayingOrWillChangePlaymode) return;
            _queued = true;
            EditorApplication.delayCall += Look;
        }

        internal static void Look()
        {
            _queued = false;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var s in Object.FindObjectsOfType<KSClothesSlide>(true))
                if (!EditorUtility.IsPersistent(s) && (s.gameObject.hideFlags & HideFlags.DontSaveInEditor) == 0) Configure(s);
        }

        /// <summary>Looks at the meshes of the avatar that were not looked at yet, and adds what slides. Whether something changed.</summary>
        internal static bool Configure(KSClothesSlide s)
        {
            if (s == null || s.GetComponentInParent<VRCAvatarDescriptor>(true) == null) return false;
            var avatar = Avatar(s);
            bool fresh = s.looked.Count == 0 && s.garments.Count == 0 && s.body == null;
            if (fresh)
            {
                // dropped on an avatar that was set up by an older version: the settings move to the prefab
                var before = avatar.GetComponentsInChildren<KSClothesSlide>(true).FirstOrDefault(x => x != s && (x.garments.Count > 0 || x.body != null));
                if (before != null)
                {
                    s.enabledOnUpload = before.enabledOnUpload; s.inPlayMode = before.inPlayMode; s.addMenu = before.addMenu; s.body = before.body;
                    s.garments = before.garments.ToList(); s.looked = before.looked.ToList();
                    Undo.DestroyObjectImmediate(before);
                    Save(s);
                }
            }
            var now = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.sharedMesh != null).ToList();
            // set up by hand, before this list existed: everything that is there was seen
            if (s.looked.Count == 0 && s.garments.Count > 0) { s.looked = now; Save(s); return false; }
            var had = new HashSet<SkinnedMeshRenderer>(s.looked);
            var added = new HashSet<SkinnedMeshRenderer>(now.Where(r => !had.Contains(r)));
            if (added.Count == 0) return false;
            try
            {
                EditorUtility.DisplayProgressBar("Clothes Slide", KawaiiStudioLocalization.T("cs_scanning"), 0.5f);
                if (s.body == null) s.body = KSSlideGuess.Body(avatar);
                using (var scan = new KSSlideScan(avatar, s.body))
                    foreach (var part in scan.Parts)
                        if (part.Suggested && added.Contains(part.Renderer)) scan.Set(s, part, true);
            }
            finally { EditorUtility.ClearProgressBar(); }
            s.looked = now;
            Save(s);
            return true;
        }

        internal static void Save(KSClothesSlide s)
        {
            EditorUtility.SetDirty(s);
            if (PrefabUtility.IsPartOfPrefabInstance(s)) PrefabUtility.RecordPrefabInstancePropertyModifications(s);
        }

        /// <summary>Takes the settings off a copy that is being built, with the empty object of the prefab.</summary>
        internal static void Strip(GameObject avatar)
        {
            foreach (var s in avatar.GetComponentsInChildren<KSClothesSlide>(true))
            {
                var on = s.gameObject;
                Object.DestroyImmediate(s);
                if (on != avatar && on.transform.childCount == 0 && on.GetComponents<Component>().Length == 1) Object.DestroyImmediate(on);
            }
        }
    }
}
#endif
