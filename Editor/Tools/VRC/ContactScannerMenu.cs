using UnityEngine;
using UnityEditor;
using VRC.SDK3.Dynamics.Contact.Components;
using System.Collections.Generic;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    public class ContactScannerWindow : EditorWindow
    {
        private const string VERSION = KawaiiStudioVersion.Current;
        private Vector2 scrollPosition;
        private List<VRCContactReceiver> foundReceivers = new List<VRCContactReceiver>();
        private GameObject lastScannedObject;

        [MenuItem("Kawaii Studio/Contact Scanner Window")]
        public static void ShowWindow()
        {
            var window = GetWindow<ContactScannerWindow>("Contact Scanner");
            window.minSize = new Vector2(450, 500);
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
        }

        private void OnGUI()
        {
            KawaiiStudioGUI.DrawWindowBackground(position);

            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);

            KawaiiStudioGUI.DrawBanner(
                "CONTACT SCANNER",
                T("VRChat Contact Receiver Finder"),
                VERSION,
                KawaiiStudioBranding.Logo,
                KawaiiStudioBranding.Banner
            );

            GUILayout.Space(10);

            KawaiiStudioGUI.DrawSection(T("HOW TO USE"), () =>
            {
                EditorGUILayout.LabelField(T("1. Select your avatar/prefab in the Hierarchy"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("2. Click the Scan button below"), KawaiiStudioGUI.InfoLabelStyle);
            });

            KawaiiStudioGUI.DrawSection(T("SCAN"), () =>
            {
                GUI.backgroundColor = KawaiiStudioGUI.AccentColor;
                if (GUILayout.Button("🔍 " + T("SCAN SELECTED OBJECT"), KawaiiStudioGUI.ButtonStyle))
                {
                    Scan();
                }
                GUI.backgroundColor = Color.white;

                if (lastScannedObject != null)
                {
                    GUILayout.Space(5);
                    EditorGUILayout.LabelField(TF("Results for: {0}", lastScannedObject.name), KawaiiStudioGUI.LabelStyle);
                }
            });

            KawaiiStudioGUI.DrawSection(TF("RESULTS ({0})", foundReceivers.Count), () =>
            {
                if (foundReceivers.Count > 0)
                {
                    foreach (VRCContactReceiver receiver in foundReceivers)
                    {
                        if (receiver == null) continue;

                        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

                        string tagInfo = receiver.collisionTags.Count > 0 ? receiver.collisionTags[0] : T("No Tag");

                        if (GUILayout.Button(TF("{0} (Tag: {1})", receiver.gameObject.name, tagInfo), EditorStyles.label))
                        {
                            Selection.activeGameObject = receiver.gameObject;
                            EditorGUIUtility.PingObject(receiver.gameObject);
                        }

                        if (GUILayout.Button(T("Focus"), GUILayout.MinWidth(50), GUILayout.ExpandWidth(false)))
                        {
                            Selection.activeGameObject = receiver.gameObject;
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

        void Scan()
        {
            GameObject selected = Selection.activeGameObject;

            if (selected == null)
            {
                EditorUtility.DisplayDialog(T("Warning"), T("Please select an object in the hierarchy."), "OK");
                return;
            }

            lastScannedObject = selected;
            VRCContactReceiver[] results = selected.GetComponentsInChildren<VRCContactReceiver>(true);
            foundReceivers = new List<VRCContactReceiver>(results);
            foundReceivers.Sort((a, b) => string.Compare(a.gameObject.name, b.gameObject.name));
        }
    }
}