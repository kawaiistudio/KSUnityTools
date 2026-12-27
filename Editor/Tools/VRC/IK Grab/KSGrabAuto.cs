#if UNITY_2022_1_OR_NEWER
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>The prefab in an avatar: finding it, putting it there, and taking it off a copy that is being built.</summary>
    internal static class KSGrabAuto
    {
        internal const string PrefabGuid = "4d1f6a0e2b7c4b0f9a35c86e17d2f094";

        internal static KSIKGrab Of(GameObject avatar) => avatar == null ? null : avatar.GetComponentInChildren<KSIKGrab>(true);

        /// <summary>Puts the prefab in an avatar. An avatar that has one keeps it.</summary>
        internal static KSIKGrab Put(GameObject avatar)
        {
            var s = Of(avatar);
            if (s != null) return s;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(PrefabGuid));
            GameObject made;
            if (prefab != null && prefab.GetComponent<KSIKGrab>() != null) made = (GameObject)PrefabUtility.InstantiatePrefab(prefab, avatar.transform);
            else { made = new GameObject("IK Grab"); made.transform.SetParent(avatar.transform, false); made.AddComponent<KSIKGrab>(); }
            Undo.RegisterCreatedObjectUndo(made, "IK Grab");
            return made.GetComponent<KSIKGrab>();
        }

        [MenuItem("GameObject/Kawaii Studio/IK Grab", false, 21)]
        private static void Add(MenuCommand command)
        {
            var on = command.context as GameObject ?? Selection.activeGameObject;
            var avatar = on != null ? on.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (avatar != null) Selection.activeObject = Put(avatar.gameObject).gameObject;
        }

        [MenuItem("GameObject/Kawaii Studio/IK Grab", true)]
        private static bool CanAdd() => Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) != null;

        internal static void Save(KSIKGrab s)
        {
            EditorUtility.SetDirty(s);
            if (PrefabUtility.IsPartOfPrefabInstance(s)) PrefabUtility.RecordPrefabInstancePropertyModifications(s);
        }

        /// <summary>The prefab goes with its settings, unless something else was put on it.</summary>
        internal static bool Alone(KSIKGrab s, GameObject avatar) => s.gameObject != avatar && s.transform.childCount == 0 && s.GetComponents<Component>().Length == 2;

        internal static void Strip(GameObject avatar)
        {
            foreach (var s in avatar.GetComponentsInChildren<KSIKGrab>(true)) Object.DestroyImmediate(Alone(s, avatar) ? (Object)s.gameObject : s);
        }
    }
}
#endif
