using UnityEngine;
using UnityEditor;
using VRC.Dynamics;
using VRC.SDK3.Dynamics.Contact.Components;
using System.Collections.Generic;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    public class ContactScannerWindow : EditorWindow
    {
        private const string VERSION = KawaiiStudioVersion.Current;
        private Vector2 scrollPosition;
        private List<ContactBase> found = new List<ContactBase>();
        private GameObject target;

        [MenuItem("Kawaii Studio/VRC/Contact Scanner", false, 53)]
        public static void ShowWindow()
        {
            var window = GetWindow<ContactScannerWindow>("Contact Scanner");
            window.minSize = new Vector2(450, 500);
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
            if (target == null) target = KawaiiStudioUtil.SceneAvatar();
            Scan();
        }

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);

            KawaiiStudioGUI.DrawBanner(
                "CONTACT SCANNER",
                T("VRChat Contact Receiver Finder"),
                VERSION,
                KawaiiStudioBranding.Logo,
                KawaiiStudioBranding.Banner
            );

            GUILayout.Space(10);

            KawaiiStudioGUI.DrawSection(T("AVATAR"), () =>
            {
                var picked = (GameObject)EditorGUILayout.ObjectField(T("Avatar"), target, typeof(GameObject), true);
                if (picked != target) { target = picked; Scan(); }
                if (KawaiiStudioGUI.SecondaryButton(T("Scan again"))) Scan();
            });

            KawaiiStudioGUI.DrawSection(TF("RESULTS ({0})", found.Count), () =>
            {
                if (found.Count > 0)
                {
                    foreach (var contact in found)
                    {
                        if (contact == null) continue;

                        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

                        string tagInfo = contact.collisionTags.Count > 0 ? string.Join(", ", contact.collisionTags) : T("No Tag");

                        if (GUILayout.Button((contact is VRCContactReceiver ? "Receiver  ·  " : "Sender  ·  ") + TF("{0} (Tag: {1})", contact.gameObject.name, tagInfo), EditorStyles.label))
                        {
                            Selection.activeGameObject = contact.gameObject;
                            EditorGUIUtility.PingObject(contact.gameObject);
                        }

                        if (GUILayout.Button(T("Focus"), GUILayout.MinWidth(50), GUILayout.ExpandWidth(false)))
                        {
                            Selection.activeGameObject = contact.gameObject;
                            SceneView.FrameLastActiveSceneView();
                        }

                        EditorGUILayout.EndHorizontal();
                    }
                }
                else
                {
                    EditorGUILayout.LabelField(T("No contacts found or scan not started."), KawaiiStudioGUI.InfoLabelStyle);
                }
            });

            KawaiiStudioGUI.DrawFooter();

            EditorGUILayout.EndScrollView();
        }

        private void Scan()
        {
            found = target == null ? new List<ContactBase>() : new List<ContactBase>(target.GetComponentsInChildren<ContactBase>(true));
            // receivers first, each kind by name
            found.Sort((a, b) => a is VRCContactReceiver != b is VRCContactReceiver ? (a is VRCContactReceiver ? -1 : 1) : string.Compare(a.gameObject.name, b.gameObject.name));
        }
    }
}