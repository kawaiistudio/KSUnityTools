#if UNITY_2022_1_OR_NEWER
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>The prefab in the Inspector: what it found, and the two things to do with it.</summary>
    [CustomEditor(typeof(KSClothesSlide))]
    internal sealed class KSClothesSlideInspector : Editor
    {
        private bool _all;
        private static string T(string key) => KawaiiStudioLocalization.T(key);

        public override void OnInspectorGUI()
        {
            using (KawaiiStudioSkin.Panel("CLOTHES SLIDE")) DrawPanel();
        }

        private void DrawPanel()
        {
            var s = (KSClothesSlide)target;
            var avatar = s.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (avatar == null)
            {
                EditorGUILayout.HelpBox(T("cs_put_in"), EditorUtility.IsPersistent(s) ? MessageType.Info : MessageType.Warning);
                if (EditorUtility.IsPersistent(s)) return;
                foreach (var a in FindObjectsOfType<VRCAvatarDescriptor>())
                    if (GUILayout.Button(KSSlideText.Say("Put it in {0}", a.name)))
                    {
                        Undo.SetTransformParent(s.transform, a.transform, "Clothes Slide");
                        s.transform.localPosition = Vector3.zero;
                        GUIUtility.ExitGUI();
                    }
                return;
            }
            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(s, "Clothes Slide");
            s.enabledOnUpload = EditorGUILayout.ToggleLeft(T("cs_on"), s.enabledOnUpload);
            s.inPlayMode = EditorGUILayout.ToggleLeft(T("cs_test_on"), s.inPlayMode);
            s.addMenu = EditorGUILayout.ToggleLeft(T("cs_addmenu"), s.addMenu);
            if (EditorGUI.EndChangeCheck()) KSSlideAuto.Save(s);
            GUILayout.Space(4);
            string names = string.Join("\n", s.garments.Where(g => g != null && g.renderer != null).Select(g => "• " + g.Key));
            EditorGUILayout.HelpBox(names.Length > 0 ? T("cs_found") + "\n" + names : T("cs_found_none"), names.Length > 0 ? MessageType.None : MessageType.Warning);
            if (GUILayout.Button(T("cs_open"), GUILayout.Height(26f))) { Selection.activeGameObject = avatar.gameObject; KSClothesSlideWindow.Open(); GetWindow().SetAvatar(avatar); }
            GUILayout.Label(T("cs_test_hint"), EditorStyles.wordWrappedMiniLabel);
            _all = EditorGUILayout.Foldout(_all, T("cs_adjust"), true);
            if (_all) DrawDefaultInspector();
        }

        private static KSClothesSlideWindow GetWindow() => EditorWindow.GetWindow<KSClothesSlideWindow>();
    }
}
#endif
