using System;
using System.Collections.Generic;
using System.Linq;
using KawaiiStudio.Mirror;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio
{
    /// <summary>
    /// Transform Mirror (window): copies the pose of one side of an avatar to the other side, once or live, and places the mirrored
    /// copy of an earring, a glove or a prop on the other side.
    ///
    /// Created by WiLLi, developer at Kawaii Studio. The work is done by TransformMirrorEngine.
    /// </summary>
    public class KawaiiStudioTransformMirrorWindow : EditorWindow
    {
        private const string TITLE = "Transform Mirror";
        private const string GizmoKey = "KawaiiStudio.TransformMirror.Gizmo";

        [SerializeField] private int _tab;                       // 0 = pose, 1 = mirrored copy
        [SerializeField] private Transform _center;
        [SerializeField] private MirrorPlane _plane = MirrorPlane.X_LeftRight;
        [SerializeField] private Transform _from, _to;
        [SerializeField] private MirrorPoseOptions _pose = new MirrorPoseOptions();
        [SerializeField] private Transform _original;
        [SerializeField] private MirrorCloneOptions _copy = new MirrorCloneOptions();

        private readonly Dictionary<int, RestPoseSnapshot> _rest = new Dictionary<int, RestPoseSnapshot>();
        private MirrorResult _result;
        private Vector2 _scroll;
        private bool _live;
        private int _lastStamp;
        private Action _deferred;

        private static string T(string key) => KawaiiStudioLocalization.T(key);
        private static string TF(string key, params object[] args) => string.Format(T(key), args);

        private static bool Gizmo
        {
            get => EditorPrefs.GetBool(GizmoKey, true);
            set => EditorPrefs.SetBool(GizmoKey, value);
        }

        [MenuItem("Kawaii Studio/Universal Tools/Transform Mirror")]
        public static void ShowWindow()
        {
            var w = GetWindow<KawaiiStudioTransformMirrorWindow>(TITLE);
            w.minSize = new Vector2(540, 560);
            w.Show();
        }

        [MenuItem("GameObject/Kawaii Studio/Mirror to the Other Side", false, 2)]
        private static void ShowFromHierarchy(MenuCommand command)
        {
            if (command.context != null && command.context != Selection.activeGameObject) return;
            ShowWindow();
            var w = GetWindow<KawaiiStudioTransformMirrorWindow>(TITLE);
            Transform picked = Selection.activeTransform;
            w._result = null;
            // an object with a counterpart is posed, any other one is copied to the other side
            w.TakeFrom(picked);
            w._tab = w._to != null ? 0 : 1;
            w.TakeOriginal(picked);
        }

        [MenuItem("GameObject/Kawaii Studio/Mirror to the Other Side", true)]
        private static bool ShowFromHierarchyValidate() => Selection.activeTransform != null;

        private void OnEnable()
        {
            titleContent = new GUIContent(TITLE);
            KawaiiStudioLocalization.Reload();
            SceneView.duringSceneGui += DrawInScene;
            EditorApplication.update += FollowLive;
            if (_from == null && _original == null && Selection.activeTransform != null)
            {
                TakeFrom(Selection.activeTransform);
                TakeOriginal(Selection.activeTransform);
            }
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= DrawInScene;
            EditorApplication.update -= FollowLive;
            SceneView.RepaintAll();
        }

        private void OnSelectionChange() => Repaint();

        // ── what is chosen ───────────────────────────────────────────────────────────────────────────────────────

        private static bool InScene(Transform t) => t != null && !EditorUtility.IsPersistent(t);

        private void TakeFrom(Transform t)
        {
            _from = InScene(t) ? t : null;
            _to = null;
            _live = false;
            if (_from == null) return;
            _center = TransformMirrorEngine.FindAvatarOrSymmetryRoot(_from);
            FindOther();
        }

        private void FindOther()
        {
            if (_from == null) return;
            Transform other = TransformMirrorEngine.FindOppositeTransform(_from, _center != null ? _center : _from.root, _plane);
            if (other == null) return;
            _to = other;
            _center = TransformMirrorEngine.FindAvatarOrSymmetryRoot(_from, _to);
        }

        private void TakeOriginal(Transform t)
        {
            _original = InScene(t) ? t : null;
            if (_original == null) return;
            _center = TransformMirrorEngine.FindAvatarOrSymmetryRoot(_original);
            _copy.targetParent = TransformMirrorEngine.FindSuggestedTargetParentForClone(_original, _center, _plane);
            _copy.geometryMode = TransformMirrorEngine.SuggestGeometryMode(_original);
        }

        private bool PoseReady => _from != null && _to != null && !_from.IsChildOf(_to) && !_to.IsChildOf(_from);

        private void MirrorPose()
        {
            _pose.symmetryRoot = _center;
            _pose.plane = _plane;
            _result = TransformMirrorEngine.MirrorHierarchyPose(_from, _to, _pose, _rest, true);
            SceneView.RepaintAll();
        }

        /// <summary>Live mirror: only works when something of the source, or a setting, really changed.</summary>
        private void FollowLive()
        {
            if (!_live) return;
            if (_tab != 0 || !PoseReady) { _live = false; Repaint(); return; }
            int choices = ((int)_plane * 5 + (int)_pose.rotationMethod) * 16 + (_pose.mirrorPosition ? 1 : 0) + (_pose.mirrorRotation ? 2 : 0) + (_pose.mirrorScale ? 4 : 0) + (_pose.includeChildrenChain ? 8 : 0);
            int stamp = unchecked(TransformMirrorEngine.PoseStamp(_from, _pose.includeChildrenChain) * 31 + choices);
            if (stamp == _lastStamp) return;
            _lastStamp = stamp;
            Undo.SetCurrentGroupName("Live mirror");
            MirrorPose();
        }

        private void MakeCopy()
        {
            _copy.symmetryRoot = _center;
            _copy.plane = _plane;
            _result = TransformMirrorEngine.CreateMirroredClone(_original, _copy);
            SceneView.RepaintAll();
        }

        private void Later(Action action) => _deferred = action;

        // ── window ───────────────────────────────────────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.BeginVertical(new GUIStyle { padding = new RectOffset(12, 12, 12, 12) });

            KawaiiStudioGUI.DrawBanner("TRANSFORM MIRROR", T("Copy a pose or an object to the other side") + "  ·  by WiLLi",
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(10);

            int tab = KawaiiStudioGUI.Tabs(_tab, new[] { T("Mirror a pose"), T("Mirrored copy of an object") });
            if (tab != _tab) Later(() => { _tab = tab; _live = false; _result = null; SceneView.RepaintAll(); });
            GUILayout.Space(6);

            if (_tab == 0) DrawPoseTab(); else DrawCopyTab();
            if (_result != null && !(_live && _result.success)) KawaiiStudioGUI.DrawSection(T("Result"), KawaiiStudioGUI.AccentPink, DrawResult);

            GUILayout.Space(8);
            GUILayout.Label(T("Created by WiLLi, developer at Kawaii Studio"),
                new GUIStyle(KawaiiStudioGUI.InfoLabelStyle) { alignment = TextAnchor.MiddleCenter, normal = { textColor = KawaiiStudioGUI.AccentSoft } });
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();

            if (_deferred != null && Event.current.type != EventType.Layout)
            {
                Action run = _deferred;
                _deferred = null;
                run();
                Repaint();
            }
        }

        private void DrawPoseTab()
        {
            KawaiiStudioGUI.DrawSection("1 · " + T("The two sides"), KawaiiStudioGUI.AccentCyan, () =>
            {
                ObjectRow(T("Copy from"), _from, TakeFrom);
                EditorGUILayout.BeginHorizontal();
                var to = (Transform)EditorGUILayout.ObjectField(T("To"), _to, typeof(Transform), true);
                if (to != _to) Later(() => { _to = InScene(to) ? to : null; _live = false; SceneView.RepaintAll(); });
                using (new EditorGUI.DisabledScope(_from == null))
                    if (GUILayout.Button(T("Find it"), GUILayout.Width(62f))) Later(FindOther);
                if (GUILayout.Button(T("Swap"), GUILayout.Width(64f)))
                    Later(() => { Transform t = _from; _from = _to; _to = t; _live = false; SceneView.RepaintAll(); });
                EditorGUILayout.EndHorizontal();

                if (_from == null)
                    KawaiiStudioGUI.Banner(T("Choose the bone or the object that already has the right pose, for example the left hand. The other side is found by itself."));
                else if (_to == null)
                    KawaiiStudioGUI.Banner(T("No counterpart was found: choose it yourself, or use the other tab to make a mirrored copy."), KawaiiStudioGUI.MessageKind.Warning);
                else if (!PoseReady)
                    KawaiiStudioGUI.Banner(T("One of the two contains the other: choose two separate sides."), KawaiiStudioGUI.MessageKind.Warning);
                else
                {
                    bool known = TransformMirrorEngine.HasRestPoseInfo(_from, _to, _center, _rest);
                    GUILayout.Label(known ? T("Rest pose known: the rotation is exact even if the two bones do not point the same way.")
                        : T("Rest pose unknown: the pose is reflected as it is. If the bones do not point the same way, remember the rest pose first."), KawaiiStudioGUI.InfoLabelStyle);
                }
            });

            KawaiiStudioGUI.DrawSection("2 · " + T("What to mirror"), KawaiiStudioGUI.AccentPurple, () =>
            {
                EditorGUILayout.BeginHorizontal();
                _pose.mirrorPosition = KawaiiStudioGUI.DrawToggle(T("Position"), _pose.mirrorPosition);
                _pose.mirrorRotation = KawaiiStudioGUI.DrawToggle(T("Rotation"), _pose.mirrorRotation);
                _pose.mirrorScale = KawaiiStudioGUI.DrawToggle(T("Scale"), _pose.mirrorScale);
                EditorGUILayout.EndHorizontal();
                _pose.includeChildrenChain = KawaiiStudioGUI.DrawToggle(T("The children too (all the fingers of a hand)"), _pose.includeChildrenChain);
                _pose.rotationMethod = (RotationMirrorMethod)EditorGUILayout.Popup(T("Rotation"), (int)_pose.rotationMethod, new[]
                {
                    T("Automatic (best for bones)"), T("Reflection, X axis turned around"), T("Reflection, Y axis turned around"),
                    T("Reflection, Z axis turned around"), T("Simple flip (both sides have the same axes)")
                });
                DrawAxis();
            });

            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!PoseReady))
            {
                if (KawaiiStudioGUI.PrimaryButton(T("MIRROR THE POSE"), GUILayout.Height(36f))) Later(MirrorPose);
                if (KawaiiStudioGUI.ActionButton(_live ? T("LIVE MIRROR: ON") : T("LIVE MIRROR: OFF"), _live ? KawaiiStudioGUI.AccentPink : KawaiiStudioGUI.Darken(KawaiiStudioGUI.AccentColor, 0.6f), GUILayout.Height(36f), GUILayout.MinWidth(170f), GUILayout.ExpandWidth(false)))
                    Later(() => { _live = !_live; _lastStamp = 0; _result = null; });
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!PoseReady))
                if (GUILayout.Button(new GUIContent(T("Remember the rest pose"), T("Press it before you move anything, when the avatar is not linked to its model any more.")), GUILayout.Height(24f)))
                    Later(RememberRest);
            if (_rest.Count > 0 && GUILayout.Button(T("Forget it"), GUILayout.Height(24f), GUILayout.Width(100f))) Later(_rest.Clear);
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);
        }

        private void RememberRest()
        {
            int n = TransformMirrorEngine.CaptureRestPoseHierarchy(_from, _to, _center, _pose.includeChildrenChain, _rest);
            _result = new MirrorResult { success = n > 0, mirroredCount = n, message = TF("Rest pose remembered for {0} object(s).", n) };
        }

        private void DrawCopyTab()
        {
            KawaiiStudioGUI.DrawSection("1 · " + T("The object to copy"), KawaiiStudioGUI.AccentCyan, () =>
            {
                ObjectRow(T("Object"), _original, TakeOriginal);
                if (_original == null)
                {
                    KawaiiStudioGUI.Banner(T("Choose an object already placed on one side of the avatar: an earring, a glove, a weapon."));
                    return;
                }
                EditorGUILayout.BeginHorizontal();
                var parent = (Transform)EditorGUILayout.ObjectField(T("Put it under"), _copy.targetParent, typeof(Transform), true);
                if (parent != _copy.targetParent) Later(() => _copy.targetParent = InScene(parent) ? parent : null);
                if (GUILayout.Button(T("Find it"), GUILayout.Width(62f)))
                    Later(() => _copy.targetParent = TransformMirrorEngine.FindSuggestedTargetParentForClone(_original, _center, _plane));
                if (GUILayout.Button(T("Same"), GUILayout.MinWidth(64f), GUILayout.ExpandWidth(false))) Later(() => _copy.targetParent = _original.parent);
                EditorGUILayout.EndHorizontal();

                if (TransformMirrorEngine.HasBonesOutside(_original))
                    KawaiiStudioGUI.Banner(T("This mesh follows bones placed elsewhere, so its copy would not move to the other side. Take it out with the Mesh Bone Extractor first, then mirror the extracted object."), KawaiiStudioGUI.MessageKind.Warning);
            });
            if (_original == null) return;

            KawaiiStudioGUI.DrawSection("2 · " + T("Settings"), KawaiiStudioGUI.AccentPurple, () =>
            {
                _copy.geometryMode = (CloneGeometryMode)EditorGUILayout.Popup(T("Kind of copy"), (int)_copy.geometryMode, new[]
                {
                    T("Turned copy (safe for PhysBones)"), T("True mirror"), T("True mirror, flipped on Y"), T("True mirror, flipped on Z")
                });
                GUILayout.Label(_copy.geometryMode == CloneGeometryMode.PureRotationPositiveScale
                    ? T("The copy keeps its shape and only turns: right for PhysBones, constraints and symmetric objects.")
                    : T("The shape itself is mirrored, with a negative scale: right for a rigid object whose two sides differ."), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(4);
                _copy.useRestPoseParentCompensation = KawaiiStudioGUI.DrawToggle(T("Correct the pose of the parent bones"), _copy.useRestPoseParentCompensation);
                _copy.replaceExistingByName = KawaiiStudioGUI.DrawToggle(T("Replace the copy made before"), _copy.replaceExistingByName);

                string name = TransformMirrorEngine.GenerateMirroredName(_original.name, out bool swapped);
                if (!swapped)
                {
                    _copy.fallbackSuffix = EditorGUILayout.TextField(new GUIContent(T("Added to the name"), T("Used when the name says neither left nor right.")), _copy.fallbackSuffix);
                    name = _original.name + _copy.fallbackSuffix;
                }
                KawaiiStudioGUI.KeyValueRow(T("Name of the copy"), name);
                DrawAxis();
            });

            GUILayout.Space(6);
            if (KawaiiStudioGUI.PrimaryButton(T("CREATE THE MIRRORED COPY"), GUILayout.Height(36f))) Later(MakeCopy);
            GUILayout.Space(6);
        }

        private void ObjectRow(string label, Transform value, Action<Transform> take)
        {
            EditorGUILayout.BeginHorizontal();
            var now = (Transform)EditorGUILayout.ObjectField(label, value, typeof(Transform), true);
            if (now != value) Later(() => Take(now, take));
            using (new EditorGUI.DisabledScope(Selection.activeTransform == null))
                if (GUILayout.Button(T("Use the selection"), GUILayout.Width(130f))) Later(() => Take(Selection.activeTransform, take));
            EditorGUILayout.EndHorizontal();
        }

        private void Take(Transform t, Action<Transform> take)
        {
            _result = null;
            take(t);
            if (t != null && !InScene(t)) _result = new MirrorResult { success = false, message = T("This is a file of the project: place the object in the scene first.") };
            SceneView.RepaintAll();
        }

        private void DrawAxis()
        {
            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            var center = (Transform)EditorGUILayout.ObjectField(new GUIContent(T("Middle"), T("The avatar: its own middle is the mirror. Empty = the middle of the world.")), _center, typeof(Transform), true);
            if (center != _center) Later(() => { _center = InScene(center) ? center : null; SceneView.RepaintAll(); });
            Transform source = _tab == 0 ? _from : _original;
            using (new EditorGUI.DisabledScope(source == null))
                if (GUILayout.Button(T("Find it"), GUILayout.Width(62f)))
                    Later(() => { _center = TransformMirrorEngine.FindAvatarOrSymmetryRoot(source, _tab == 0 ? _to : null); SceneView.RepaintAll(); });
            if (GUILayout.Button(T("World"), GUILayout.Width(64f))) Later(() => { _center = null; SceneView.RepaintAll(); });
            EditorGUILayout.EndHorizontal();

            var plane = (MirrorPlane)EditorGUILayout.Popup(T("Mirror"), (int)_plane, new[] { T("Left and right (X)"), T("Top and bottom (Y)"), T("Front and back (Z)") });
            if (plane != _plane) Later(() => { _plane = plane; SceneView.RepaintAll(); });

            bool gizmo = KawaiiStudioGUI.DrawToggle(T("Show the mirror in the Scene view"), Gizmo);
            if (gizmo != Gizmo) { Gizmo = gizmo; SceneView.RepaintAll(); }
        }

        private void DrawResult()
        {
            KawaiiStudioGUI.Banner(_result.message, _result.success ? KawaiiStudioGUI.MessageKind.Success : KawaiiStudioGUI.MessageKind.Error);
            if (_result.unpaired.Count > 0)
            {
                string names = string.Join(", ", _result.unpaired.Take(8)) + (_result.unpaired.Count > 8 ? "…" : "");
                KawaiiStudioGUI.Banner(TF("Left alone, no counterpart: {0}.", names), KawaiiStudioGUI.MessageKind.Warning);
            }
            GameObject made = _result.createdClone != null ? _result.createdClone : _tab == 0 && _result.success && _to != null ? _to.gameObject : null;
            if (made != null && KawaiiStudioGUI.SecondaryButton(T("Select in the scene"), GUILayout.Height(26f)))
            {
                Selection.activeGameObject = made;
                EditorGUIUtility.PingObject(made);
            }
        }

        // ── Scene view ───────────────────────────────────────────────────────────────────────────────────────────

        private void DrawInScene(SceneView view)
        {
            Transform source = _tab == 0 ? _from : _original;
            if (Event.current.type != EventType.Repaint || !Gizmo || source == null) return;

            Vector3 origin = _center != null ? _center.position : Vector3.zero;
            Quaternion turn = _center != null ? _center.rotation : Quaternion.identity;
            Vector3 normal = turn * (_plane == MirrorPlane.X_LeftRight ? Vector3.right : _plane == MirrorPlane.Y_TopBottom ? Vector3.up : Vector3.forward);
            Vector3 u = turn * (_plane == MirrorPlane.Y_TopBottom ? Vector3.right : Vector3.up);
            Vector3 v = Vector3.Cross(normal, u);

            Vector3 middle = origin + Vector3.ProjectOnPlane(source.position - origin, normal);
            float size = HandleUtility.GetHandleSize(middle);
            u *= size * 1.6f;
            v *= size * 1.6f;
            Handles.DrawSolidRectangleWithOutline(new[] { middle - u - v, middle + u - v, middle + u + v, middle - u + v },
                KawaiiStudioGUI.Fade(KawaiiStudioGUI.AccentColor, 0.12f), KawaiiStudioGUI.Fade(KawaiiStudioGUI.AccentPink, 0.85f));

            Vector3 other = _tab == 0 && _to != null ? _to.position : TransformMirrorEngine.ReflectWorldPosition(source.position, _center, _plane);
            Handles.color = KawaiiStudioGUI.AccentSoft;
            Handles.DrawDottedLine(source.position, other, 4f);
            Handles.SphereHandleCap(0, source.position, Quaternion.identity, size * 0.08f, EventType.Repaint);
            Handles.color = KawaiiStudioGUI.AccentCyan;
            Handles.SphereHandleCap(0, other, Quaternion.identity, size * 0.08f, EventType.Repaint);
        }
    }
}
