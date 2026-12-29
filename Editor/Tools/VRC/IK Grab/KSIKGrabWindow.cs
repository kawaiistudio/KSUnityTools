#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.IKGrab.KSGrabText;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>Kawaii Studio &gt; VRC &gt; IK Grab: one button, and friends can take the avatar by the head, the hands, the feet or the torso.</summary>
    public sealed class KSIKGrabWindow : EditorWindow
    {
        private Vector2 _scroll;
        private VRCAvatarDescriptor _avatar;
        private KSGrabPlan _plan;
        private bool _more;
        private KSGrabPlan.Part _over;
        [SerializeField] private string _which = "";            // the avatar, across Play mode

        [MenuItem("Kawaii Studio/VRC/IK Grab", false, 25)]
        public static void Open()
        {
            var w = GetWindow<KSIKGrabWindow>("IK Grab");
            w.minSize = new Vector2(470, 600);
            w.Repaint();
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
            SceneView.duringSceneGui += OnScene;
            Undo.undoRedoPerformed += Changed;
            EditorApplication.hierarchyChanged += Changed;
            EditorApplication.playModeStateChanged += OnPlay;
            wantsMouseMove = true;
            if (_avatar == null) FromSelection();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnScene;
            Undo.undoRedoPerformed -= Changed;
            EditorApplication.hierarchyChanged -= Changed;
            EditorApplication.playModeStateChanged -= OnPlay;
            SceneView.RepaintAll();
        }

        private void Changed() { _plan = null; Repaint(); }

        private void OnPlay(PlayModeStateChange s)
        {
            _plan = null;
            if (s == PlayModeStateChange.EnteredEditMode && _avatar == null && GlobalObjectId.TryParse(_which, out var id)) SetAvatar(GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as VRCAvatarDescriptor);
            Repaint();
        }

        private void OnSelectionChange() { if (FromSelection()) Repaint(); }

        private bool FromSelection()
        {
            var found = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (found == null && _avatar == null) { var all = FindObjectsOfType<VRCAvatarDescriptor>(); if (all.Length == 1) found = all[0]; }
            if (found == null || found == _avatar || EditorUtility.IsPersistent(found)) return false;
            SetAvatar(found);
            return true;
        }

        internal void SetAvatar(VRCAvatarDescriptor avatar)
        {
            _avatar = avatar;
            if (avatar != null && !Application.isPlaying) _which = GlobalObjectId.GetGlobalObjectIdSlow(avatar).ToString();
            Changed();
            SceneView.RepaintAll();
        }

        private KSGrabPlan Plan => _plan ?? (_plan = KSGrabPlan.Read(_avatar.gameObject));

        // ------------------------------------------------------------------ the window

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            KawaiiStudioGUI.DrawBanner("IK GRAB", Say("Friends can grab and pose you"), KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            if (Application.isPlaying) DrawPlaying();
            else
            {
                KSScenePanel.Pick(_avatar, SetAvatar, dropped => { if (this != null) Drop(dropped); });
                if (_avatar != null)
                {
                    var s = KSGrabAuto.Of(_avatar.gameObject);
                    if (Plan.Why != null) KawaiiStudioGUI.Banner(Plan.Why, KawaiiStudioGUI.MessageKind.Warning);
                    else if (s == null || !s.enabledOnUpload) DrawStart();
                    else
                    {
                        Edit(s, DrawParts);
                        DrawMenu();
                        DrawReady(s);
                        _more = EditorGUILayout.Foldout(_more, Say("Advanced settings"), true);
                        if (_more) { Edit(s, DrawDetails); DrawRemove(s); }
                    }
                }
            }
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndScrollView();
        }

        private void Drop(GameObject dropped)
        {
            var found = KSScenePanel.Dropped(dropped, this);
            if (found == null) return;
            SetAvatar(found);
            Selection.activeGameObject = found.gameObject;
        }

        private void Edit(KSIKGrab s, Action<KSIKGrab> draw)
        {
            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(s, "IK Grab");
            draw(s);
            if (!EditorGUI.EndChangeCheck()) return;
            KSGrabAuto.Save(s);
            SceneView.RepaintAll();
        }

        private void DrawStart() => KawaiiStudioGUI.DrawSection(Say("WHAT IT DOES"), () =>
        {
            foreach (string line in new[] { "In VRChat, a friend closes a hand on your head, your hand or your foot, and moves it.", "Taken by the belly or the hips, your whole body goes with the hand.",
                                            "With \"Pose\" on, they can leave a limb in the air where they put it." }) EditorGUILayout.LabelField(Say(line), KawaiiStudioGUI.InfoLabelStyle);
            GUILayout.Space(6);
            if (KawaiiStudioGUI.ActionButton(Say("Turn it on"), KawaiiStudioGUI.AccentColor)) EditorApplication.delayCall += () => { if (this != null && _avatar != null && !EditorApplication.isPlayingOrWillChangePlaymode) TurnOn(); };
            EditorGUILayout.LabelField(Say("Everything is found by itself. Nothing in your avatar changes: it is added when you upload."), KawaiiStudioGUI.InfoLabelStyle);
        });

        internal KSIKGrab TurnOn()
        {
            var s = KSGrabAuto.Put(_avatar.gameObject);
            Undo.RecordObject(s, "IK Grab");
            s.enabledOnUpload = true;
            KSGrabAuto.Save(s);
            Changed();
            KSScenePanel.Show(_avatar.transform, Plan.Skeleton.Size);
            return s;
        }

        // ------------------------------------------------------------------ what can be taken

        private static readonly (KSGrabPlan.Kind kind, string name)[] Kinds =
            { (KSGrabPlan.Kind.Head, "Head"), (KSGrabPlan.Kind.Arm, "Arms"), (KSGrabPlan.Kind.Leg, "Legs"), (KSGrabPlan.Kind.Torso, "Torso: the whole body") };

        private void DrawParts(KSIKGrab s) => KawaiiStudioGUI.DrawSection(Say("WHAT FRIENDS CAN TAKE"), KawaiiStudioGUI.AccentCyan, () =>
        {
            EditorGUILayout.BeginHorizontal();
            var figure = GUILayoutUtility.GetRect(170f, 230f, GUILayout.Width(170f));
            Figure(figure, s);
            EditorGUILayout.BeginVertical();
            GUILayout.Space(26);
            foreach (var (kind, name) in Kinds)
            {
                var parts = Plan.Parts.Where(p => p.Kind == kind).ToList();
                using (new EditorGUI.DisabledScope(parts.All(p => p.Why != null)))
                    KSGrabPlan.Want(s, kind, KawaiiStudioGUI.DrawToggle(Say(name), KSGrabPlan.Wanted(s, kind)));
                GUILayout.Space(6);
            }
            EditorGUILayout.LabelField(Say("Click a part here or in the Scene view."), KawaiiStudioGUI.InfoLabelStyle);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            foreach (var part in Plan.Parts.Where(p => p.Why != null && KSGrabPlan.Wanted(s, p.Kind)))
                KawaiiStudioGUI.Banner(Say("{0}: left as it is, {1}.", Say(part.Title), part.Why), KawaiiStudioGUI.MessageKind.Warning);
        });

        private Color Tint(KSIKGrab s, KSGrabPlan.Part part) => part.Why != null ? KawaiiStudioGUI.WarningColor : KSGrabPlan.Wanted(s, part.Kind) ? KawaiiStudioGUI.AccentPink : Color.Lerp(new Color(0.11f, 0.06f, 0.17f), KawaiiStudioGUI.MutedTextColor, 0.5f);

        /// <summary>A small person, seen from the front: what is lit can be taken.</summary>
        private void Figure(Rect at, KSIKGrab s)
        {
            var e = Event.current;
            Vector2 P(float x, float y) => new Vector2(at.x + at.width * 0.5f + x, at.y + y);
            var arms = new[] { (P(31f, 74f), P(47f, 106f), P(57f, 137f)), (P(-31f, 74f), P(-47f, 106f), P(-57f, 137f)) };       // the left arm of someone who faces us is on the right
            var legs = new[] { (P(12f, 142f), P(16f, 176f), P(18f, 212f)), (P(-12f, 142f), P(-16f, 176f), P(-18f, 212f)) };
            KSGrabPlan.Part Part(string key) => Plan.Parts.First(p => p.Key == key);
            KSGrabPlan.Part Under(Vector2 m)
            {
                if ((m - P(0f, 32f)).magnitude < 23f) return Part("Head");
                for (int i = 0; i < 2; i++)
                {
                    string side = i == 0 ? "Left" : "Right";
                    if (HandleUtility.DistancePointToLineSegment(m, arms[i].Item1, arms[i].Item2) < 11f || HandleUtility.DistancePointToLineSegment(m, arms[i].Item2, arms[i].Item3) < 13f) return Part(side + "Arm");
                    if (HandleUtility.DistancePointToLineSegment(m, legs[i].Item1, legs[i].Item2) < 12f || HandleUtility.DistancePointToLineSegment(m, legs[i].Item2, legs[i].Item3) < 13f) return Part(side + "Leg");
                }
                return Mathf.Abs(m.x - P(0f, 0f).x) < 27f && m.y > at.y + 60f && m.y < at.y + 136f ? Part("Torso") : null;
            }
            var over = at.Contains(e.mousePosition) ? Under(e.mousePosition) : null;
            if (e.type == EventType.MouseMove && over?.Kind != _over?.Kind) { _over = over; Repaint(); SceneView.RepaintAll(); }
            if (e.type == EventType.MouseDown && e.button == 0 && over != null && over.Why == null) { KSGrabPlan.Want(s, over.Kind, !KSGrabPlan.Wanted(s, over.Kind)); GUI.changed = true; e.Use(); }
            if (e.type != EventType.Repaint) return;

            Color C(string key) { var part = Part(key); var c = Tint(s, part); return _over != null && _over.Kind == part.Kind ? KawaiiStudioGUI.Lighten(c, 0.35f) : c; }
            void Bone(Vector2 a, Vector2 b, float ra, float rb)
            {
                var side = Vector2.Perpendicular((b - a).normalized);
                Handles.DrawAAConvexPolygon(a + side * ra, b + side * rb, b - side * rb, a - side * ra);
                Handles.DrawSolidDisc(a, Vector3.forward, ra);
                Handles.DrawSolidDisc(b, Vector3.forward, rb);
            }
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "Left" : "Right";
                var (hip, knee, foot) = legs[i];
                var (shoulder, elbow, hand) = arms[i];
                Handles.color = C(side + "Leg");
                Bone(hip, knee, 9.5f, 7f);
                Bone(knee, foot, 7f, 5.5f);
                Bone(foot, foot + new Vector2(i == 0 ? 5f : -5f, 3f), 6f, 6f);
                Handles.color = C(side + "Arm");
                Bone(shoulder, elbow, 7.5f, 5.5f);
                Bone(elbow, hand, 5.5f, 4.5f);
                Handles.DrawSolidDisc(hand + (hand - elbow).normalized * 4f, Vector3.forward, 8f);
            }
            Handles.color = C("Torso");
            Bone(P(0f, 58f), P(0f, 66f), 6f, 6f);
            Bone(P(-13f, 73f), P(13f, 73f), 10f, 10f);
            Handles.DrawAAConvexPolygon(P(-23f, 73f), P(23f, 73f), P(16f, 104f), P(-16f, 104f));
            Handles.DrawAAConvexPolygon(P(-16f, 103f), P(16f, 103f), P(21f, 128f), P(-21f, 128f));
            Bone(P(-12f, 128f), P(12f, 128f), 9f, 9f);
            Handles.color = C("Head");
            Handles.DrawSolidDisc(P(0f, 32f), Vector3.forward, 20f);
            Handles.color = Color.white;
        }

        private static readonly (string icon, string says)[] Buttons =
            { ("Grab", "Grab: friends can take you, or not."), ("Pose", "Pose: what they move stays where they leave it. Off, everything goes back."), ("Torso", "Torso: they can take your belly or your hips too.") };

        /// <summary>The button the avatar gets, with its pictures. It is there to be seen: the switches are in VRChat, not here.</summary>
        private void DrawMenu() => KawaiiStudioGUI.DrawSection(Say("IN YOUR AVATAR'S MENU"), KawaiiStudioGUI.AccentPink, () =>
        {
            void Picture(string name, float size)
            {
                var at = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
                var t = KSGrabFiles.Icon(name);
                if (t != null && Event.current.type == EventType.Repaint) GUI.DrawTexture(at, t, ScaleMode.ScaleToFit, true);
            }
            var parts = Plan.Parts.Where(p => p.Why == null && KSGrabPlan.Wanted(KSGrabAuto.Of(_avatar.gameObject), p.Kind)).ToList();
            var names = Switches(parts).Select(x => x.name).ToList();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(104f));
            GUILayout.Space(4);
            Picture(KSGrabFiles.Logo, 96f);
            EditorGUILayout.EndVertical();
            EditorGUILayout.BeginVertical();
            foreach (var (icon, says) in Buttons)
            {
                if (!names.Contains(icon)) continue;
                EditorGUILayout.BeginHorizontal();
                Picture(icon, 32f);
                GUILayout.Space(4);
                EditorGUILayout.LabelField(Say(says), KawaiiStudioGUI.InfoLabelStyle, GUILayout.MinHeight(32f));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField(Say("This button is added to your avatar. You turn everything on or off with it, in VRChat."), KawaiiStudioGUI.InfoLabelStyle);
        });

        // ------------------------------------------------------------------ ready

        internal static List<(string text, KawaiiStudioGUI.MessageKind kind)> Check(VRCAvatarDescriptor avatar, KSIKGrab s, KSGrabPlan plan)
        {
            var lines = new List<(string, KawaiiStudioGUI.MessageKind)>();
            var parts = plan.Parts.Where(p => p.Why == null && KSGrabPlan.Wanted(s, p.Kind)).ToList();
            if (parts.Count == 0)
            {
                bool other = plan.Parts.Any(p => p.Why != null && KSGrabPlan.Wanted(s, p.Kind));
                lines.Add((Say(other ? "Nothing can be taken: this avatar probably has another grab system already." : "Choose at least one part."), KawaiiStudioGUI.MessageKind.Warning));
                return lines;
            }
            if (!KSScenePanel.OnPC) { lines.Add((Say("This project is set to Android. IK Grab is only built for PC."), KawaiiStudioGUI.MessageKind.Info)); return lines; }
            var fx = avatar.baseAnimationLayers == null ? default : avatar.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            if (avatar.baseAnimationLayers == null || avatar.baseAnimationLayers.All(l => l.type != VRCAvatarDescriptor.AnimLayerType.FX)) { lines.Add((Say("This avatar has no FX playable layer: open its descriptor once, then try again."), KawaiiStudioGUI.MessageKind.Error)); return lines; }
            if (!fx.isDefault && fx.animatorController is AnimatorOverrideController) { lines.Add((Say("The avatar's FX is an override controller, which cannot take more layers."), KawaiiStudioGUI.MessageKind.Error)); return lines; }
            int more = Switches(parts).Count, bits = KSGrabFiles.Cost(avatar.expressionParameters) + more;
            if (bits > VRCExpressionParameters.MAX_PARAMETER_COST) lines.Add((Say("No parameter room for the {0} switches: IK Grab works, without its GRAB button in the menu.", more), KawaiiStudioGUI.MessageKind.Warning));
            lines.Add((Say("Ready. Upload your avatar as usual: nothing else to do."), KawaiiStudioGUI.MessageKind.Success));
            return lines;
        }

        private static List<(string parameter, bool worth, string name)> Switches(List<KSGrabPlan.Part> parts) => KSGrabBuilder.Switches(parts.Any(p => p.Kind != KSGrabPlan.Kind.Torso), parts.Any(p => p.Kind == KSGrabPlan.Kind.Torso));

        private void DrawReady(KSIKGrab s)
        {
            var lines = Check(_avatar, s, Plan);
            foreach (var (text, kind) in lines) KawaiiStudioGUI.Banner(text, kind);
            if (lines.All(l => l.kind != KawaiiStudioGUI.MessageKind.Success)) return;
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !_avatar.gameObject.activeInHierarchy))
                if (KawaiiStudioGUI.ActionButton(Say("Try it with the mouse"), KawaiiStudioGUI.AccentCyan)) EditorApplication.delayCall += () => { if (this != null && s != null) Try(s); };
            EditorGUILayout.LabelField(Say("It starts Play mode, with VRChat's own physics: the mouse is a friend's hand."), KawaiiStudioGUI.InfoLabelStyle);
        }

        private static void Try(KSIKGrab s)
        {
            if (!s.inPlayMode) { s.inPlayMode = true; KSGrabAuto.Save(s); }
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            EditorApplication.EnterPlaymode();
        }

        private void DrawPlaying() => KawaiiStudioGUI.DrawSection(Say("TRY IT"), KawaiiStudioGUI.AccentCyan, () =>
        {
            bool runs = FindObjectOfType<KSGrabPlay>() != null;
            KawaiiStudioGUI.Banner(Say(runs ? "Take a purple ball in the Game view and pull, as a friend would." : "No avatar with IK Grab is playing."), runs ? KawaiiStudioGUI.MessageKind.Success : KawaiiStudioGUI.MessageKind.Info);
            if (KawaiiStudioGUI.SecondaryButton(Say("Stop"))) EditorApplication.ExitPlaymode();
        });

        private void DrawDetails(KSIKGrab s) => KawaiiStudioGUI.DrawSection(Say("DETAILS"), () =>
        {
            s.reach = EditorGUILayout.Slider(new GUIContent(Say("Reach"), Say("How close a hand must be. Larger is easier to take, and hair or clothes near it are harder to take.")), s.reach, 0.5f, 3f);
            if (s.torso) s.ownHands = KawaiiStudioGUI.DrawToggle(Say("My own hands can take my torso too"), s.ownHands);
            s.inPlayMode = KawaiiStudioGUI.DrawToggle(Say("Also in Play mode"), s.inPlayMode);
            var parts = Plan.Parts.Where(p => p.Why == null && KSGrabPlan.Wanted(s, p.Kind)).ToList();
            int limbs = parts.Count(p => p.Kind != KSGrabPlan.Kind.Torso), torso = parts.Count - limbs, bones = limbs + torso * 2;
            int constraints = parts.Sum(p => p.Kind == KSGrabPlan.Kind.Torso ? 7 : p.Bones.Length * 2 + p.Clothes.Count);
            EditorGUILayout.LabelField(Say("On the uploaded avatar: {0} PhysBones, {1} constraints and {2} of the {3} parameter bits.", bones, constraints, parts.Count > 0 ? Switches(parts).Count : 0, VRCExpressionParameters.MAX_PARAMETER_COST), KawaiiStudioGUI.InfoLabelStyle);
        });

        private void DrawRemove(KSIKGrab s)
        {
            if (!KawaiiStudioGUI.DangerButton(Say("Remove IK Grab from this avatar"))) return;
            Undo.DestroyObjectImmediate(KSGrabAuto.Alone(s, _avatar.gameObject) ? (UnityEngine.Object)s.gameObject : s);
            Changed();
            GUIUtility.ExitGUI();
        }

        // ------------------------------------------------------------------ the Scene view

        /// <summary>Where a hand can take the avatar: a ball at each place, lit when it is on. A click turns it on or off.</summary>
        private void OnScene(SceneView view)
        {
            if (_avatar == null || Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode || !_avatar.gameObject.activeInHierarchy) return;
            var s = KSGrabAuto.Of(_avatar.gameObject);
            if (s == null || !s.enabledOnUpload || Plan.Why != null) return;
            var e = Event.current;
            KSGrabPlan.Part over = null;
            foreach (var part in Plan.Parts)
            {
                if (part.Bones[0] == null) { _plan = null; return; }
                int id = GUIUtility.GetControlID("KS IK Grab".GetHashCode(), FocusType.Passive);
                var at = part.End;
                float size = Mathf.Max((part.Kind == KSGrabPlan.Kind.Torso ? 0.055f : 0.035f) * Plan.Skeleton.Size, HandleUtility.GetHandleSize(at) * 0.05f);
                if (e.type == EventType.Layout || e.type == EventType.MouseMove) HandleUtility.AddControl(id, HandleUtility.DistanceToCircle(at, size));
                bool near = HandleUtility.nearestControl == id;
                if (near) over = part;
                if (e.type == EventType.MouseDown && near && e.button == 0 && !e.alt && part.Why == null)
                {
                    Undo.RecordObject(s, "IK Grab");
                    KSGrabPlan.Want(s, part.Kind, !KSGrabPlan.Wanted(s, part.Kind));
                    KSGrabAuto.Save(s);
                    Repaint();
                    e.Use();
                }
                if (e.type != EventType.Repaint) continue;
                bool lit = near || (_over != null && _over.Kind == part.Kind);
                var c = Tint(s, part);
                Handles.color = new Color(c.r, c.g, c.b, lit ? 0.95f : 0.7f);
                Handles.SphereHandleCap(0, at, Quaternion.identity, size * (lit ? 2.3f : 2f), EventType.Repaint);
            }
            if (e.type == EventType.MouseMove) view.Repaint();
            if (e.type == EventType.Repaint && over != null)
                KSScenePanel.Tag(HandleUtility.WorldToGUIPoint(over.End) + new Vector2(18f, 12f), Say(over.Title) + (over.Why != null ? ": " + over.Why : KSGrabPlan.Wanted(s, over.Kind) ? "  ✓" : ""));
        }
    }
}
#endif
