#if UNITY_2022_1_OR_NEWER
using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>What Skin Touch, Clothes Folds and Clothes Slide share: the panel next to the avatar in the Scene view, and the way from one to the other.</summary>
    internal static class KSScenePanel
    {
        internal static readonly string[] Tools = { "Skin Touch", "Clothes Folds", "Clothes Slide" };

        /// <summary>One window takes the place of the other, with the same avatar, like the tabs of a single one.</summary>
        internal static T Take<T>(EditorWindow from, string title) where T : EditorWindow
        {
            var w = EditorWindow.GetWindow<T>(title, true, from.GetType());
            if (w != from) from.Close();
            return w;
        }

        /// <summary>The avatar is found by itself: one only chooses when the scene has several, or drops one that is not in it yet.</summary>
        internal static void Pick(VRCAvatarDescriptor now, Action<VRCAvatarDescriptor> set, Action<GameObject> drop) => KawaiiStudioGUI.DrawSection(T("AVATAR"), () =>
        {
            var picked = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(T("Avatar"), now, typeof(VRCAvatarDescriptor), true);
            if (picked != now) { set(picked); GUIUtility.ExitGUI(); }
            if (now != null) return;
            var all = UnityEngine.Object.FindObjectsOfType<VRCAvatarDescriptor>();
            if (all.Length > 1)
            {
                EditorGUILayout.LabelField(T("There are several avatars in the scene. Which one?"), KawaiiStudioGUI.InfoLabelStyle);
                for (int i = 0; i < all.Length && i < 12; i++) if (KawaiiStudioGUI.SecondaryButton(all[i].name)) { set(all[i]); GUIUtility.ExitGUI(); }
                return;
            }
            GUILayout.Space(4);
            var rect = GUILayoutUtility.GetRect(10f, 54f, GUILayout.ExpandWidth(true));
            GUI.Box(rect, GUIContent.none, KawaiiStudioGUI.BoxStyle);
            _drop ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
            _drop.normal.textColor = _drop.hover.textColor = KawaiiStudioGUI.TextColor;
            GUI.Label(rect, T("cs_drop"), _drop);
            var e = Event.current;
            if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !rect.Contains(e.mousePosition)) return;
            GameObject dropped = null;
            foreach (var o in DragAndDrop.objectReferences) if (dropped == null) dropped = o as GameObject;
            DragAndDrop.visualMode = dropped != null ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (e.type == EventType.DragPerform && dropped != null) { DragAndDrop.AcceptDrag(); EditorApplication.delayCall += () => drop(dropped); }
            e.Use();
        });

        /// <summary>The avatar of what was dropped. One from the project is put in the scene first. Null when it is not an avatar.</summary>
        internal static VRCAvatarDescriptor Dropped(GameObject dropped, EditorWindow window)
        {
            var found = dropped.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (found == null) found = dropped.GetComponentInChildren<VRCAvatarDescriptor>(true);
            if (found == null) { window.ShowNotification(new GUIContent(T("cs_drop_no"))); return null; }
            if (EditorUtility.IsPersistent(found))
            {
                var made = (GameObject)PrefabUtility.InstantiatePrefab(found.transform.root.gameObject);
                Undo.RegisterCreatedObjectUndo(made, "Avatar");
                found = made.GetComponentInChildren<VRCAvatarDescriptor>(true);
            }
            return found;
        }

        internal static bool OnPC => EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64 || EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows;

        private const int Wide = 310;
        private static GUIStyle _box, _text, _tag, _drop;

        internal static GUIStyle Text => _text ?? (_text = new GUIStyle(EditorStyles.label) { wordWrap = true, normal = { textColor = new Color(0.93f, 0.9f, 1f) } });

        /// <summary>The dark violet of the windows with its rounded rim, over the scene: the same with Unity's light theme.</summary>
        internal static Texture2D Dark() => KawaiiStudioGUI.GetRoundedTexture(new Color(0.063f, 0.039f, 0.125f, 0.95f), new Color(0.2f, 0.129f, 0.361f, 1f), Round, 1);
        private const int Round = 8;

        /// <summary>At the bottom left, away from Unity's own tools; it stays there when the view changes size.</summary>
        internal static void Draw(SceneView view, int id, ref Rect at, string title, Action content)
        {
            if (_box == null || _box.normal.background == null) _box = new GUIStyle(GUI.skin.window) { border = new RectOffset(Round, Round, Round, Round), padding = new RectOffset(12, 12, 24, 10), fontStyle = FontStyle.Bold };
            KawaiiStudioGUI.OwnPictures(_box);
            foreach (var state in new[] { _box.normal, _box.onNormal }) { state.background = Dark(); state.textColor = new Color(0.85f, 0.7f, 1f); }
            Handles.BeginGUI();
            float tall = Mathf.Max(at.height, 60f), bottom = view.cameraViewport.height;
            at = GUILayout.Window(id, new Rect(12f, bottom - tall - 12f, Wide, 10f), _ => { using (KawaiiStudioSkin.Controls()) content(); }, title, _box, GUILayout.Width(Wide));
            Handles.EndGUI();
        }

        /// <summary>A few words on a dark ground at a place of the Scene view, kept inside it.</summary>
        internal static void Tag(Vector2 at, string words)
        {
            if (_tag == null || _tag.normal.background == null)
            {
                _tag = new GUIStyle(EditorStyles.helpBox) { fontSize = 11, border = new RectOffset(Round, Round, Round, Round), normal = { textColor = Color.white, background = Dark() }, padding = new RectOffset(8, 8, 5, 5), wordWrap = false };
                KawaiiStudioGUI.OwnPictures(_tag);
            }
            Handles.BeginGUI();
            var room = _tag.CalcSize(new GUIContent(words));
            if (Camera.current != null) at.x = Mathf.Max(4f, Mathf.Min(at.x, Camera.current.pixelWidth / EditorGUIUtility.pixelsPerPoint - room.x - 4f));
            GUI.Label(new Rect(at, room), words, _tag);
            Handles.EndGUI();
        }

        internal static float Slider(string label, float value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, Text, GUILayout.Width(130f));
            value = GUILayout.HorizontalSlider(value, 0f, 1f);
            GUILayout.EndHorizontal();
            return value;
        }

        /// <summary>One button of a row where the one that is on is lit. True when it is clicked and was not on.</summary>
        internal static bool Choice(string label, bool now) => GUILayout.Toggle(now, label, EditorStyles.miniButton) != now && !now;

        /// <summary>A row of them. The one that was clicked, or -1.</summary>
        internal static int Choices(string[] labels, int now)
        {
            int clicked = -1;
            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < labels.Length; i++) if (Choice(T(labels[i]), i == now)) clicked = i;
            EditorGUILayout.EndHorizontal();
            return clicked;
        }

        /// <summary>The Scene view comes in front, and looks at the avatar when it was looking somewhere else.</summary>
        internal static void Show(Transform avatar, float size)
        {
            var view = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView : EditorWindow.GetWindow<SceneView>();
            view.Focus();
            var body = new Bounds(avatar.position + avatar.up * 0.8f * size, Vector3.one * 1.7f * size);
            var cam = view.camera;
            if (cam != null)
            {
                Vector3 low = cam.WorldToViewportPoint(body.center - Vector3.up * body.extents.y), high = cam.WorldToViewportPoint(body.center + Vector3.up * body.extents.y), middle = cam.WorldToViewportPoint(body.center);
                bool seen = low.z > 0f && high.z > 0f && middle.x > 0.1f && middle.x < 0.9f && middle.y > -0.5f && middle.y < 1.5f && Mathf.Abs(high.y - low.y) > 0.35f;
                if (seen) return;
            }
            view.LookAt(body.center, Quaternion.LookRotation(-avatar.forward, Vector3.up), body.extents.y * 1.2f);
        }
    }
}
#endif
