#if UNITY_2022_1_OR_NEWER
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using static KawaiiStudio.VRC.IKGrab.KSGrabText;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>The prefab in the Inspector: what can be taken, and the way to the window.</summary>
    [CustomEditor(typeof(KSIKGrab))]
    internal sealed class KSIKGrabInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            using (KawaiiStudioSkin.Panel("IK GRAB")) DrawPanel();
        }

        private void DrawPanel()
        {
            var s = (KSIKGrab)target;
            var avatar = s.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (avatar == null)
            {
                EditorGUILayout.HelpBox(Say("Put this prefab in your avatar, anywhere. That is all: everything else is found by itself."), EditorUtility.IsPersistent(s) ? MessageType.Info : MessageType.Warning);
                if (EditorUtility.IsPersistent(s)) return;
                foreach (var a in FindObjectsOfType<VRCAvatarDescriptor>())
                    if (GUILayout.Button(Say("Put it in {0}", a.name)))
                    {
                        Undo.SetTransformParent(s.transform, a.transform, "IK Grab");
                        s.transform.localPosition = Vector3.zero;
                        GUIUtility.ExitGUI();
                    }
                return;
            }
            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(s, "IK Grab");
            s.enabledOnUpload = EditorGUILayout.ToggleLeft(Say("IK Grab on this avatar"), s.enabledOnUpload);
            using (new EditorGUI.DisabledScope(!s.enabledOnUpload))
            {
                s.head = EditorGUILayout.ToggleLeft(Say("Head"), s.head);
                s.arms = EditorGUILayout.ToggleLeft(Say("Arms"), s.arms);
                s.legs = EditorGUILayout.ToggleLeft(Say("Legs"), s.legs);
                s.torso = EditorGUILayout.ToggleLeft(Say("Torso: the whole body"), s.torso);
            }
            if (EditorGUI.EndChangeCheck()) { KSGrabAuto.Save(s); SceneView.RepaintAll(); }
            GUILayout.Space(4);
            if (s.enabledOnUpload && Event.current.type != EventType.Used)
            {
                var plan = _plan ?? (_plan = KSGrabPlan.Read(avatar.gameObject));
                if (plan.Why != null) EditorGUILayout.HelpBox(plan.Why, MessageType.Warning);
                else foreach (var (text, kind) in KSIKGrabWindow.Check(avatar, s, plan)) EditorGUILayout.HelpBox(text, kind == KawaiiStudioGUI.MessageKind.Warning || kind == KawaiiStudioGUI.MessageKind.Error ? MessageType.Warning : MessageType.Info);
            }
            if (GUILayout.Button(Say("Open the IK Grab window"), GUILayout.Height(26f))) { Selection.activeGameObject = avatar.gameObject; KSIKGrabWindow.Open(); EditorWindow.GetWindow<KSIKGrabWindow>().SetAvatar(avatar); }
        }

        private KSGrabPlan _plan;
        private void OnEnable() { _plan = null; EditorApplication.hierarchyChanged += Again; }
        private void OnDisable() { EditorApplication.hierarchyChanged -= Again; }
        private void Again() => _plan = null;
    }
}
#endif
