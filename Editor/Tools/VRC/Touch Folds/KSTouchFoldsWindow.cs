#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>Kawaii Studio > VRC > Skin Touch and Clothes Folds: which skin answers to touch, which clothes fold, how it looks, and a live preview.</summary>
    public sealed class KSTouchFoldsWindow : EditorWindow
    {
        private Vector2 _scroll;
        private VRCAvatarDescriptor _avatar;
        private KSTouchPreview _preview;
        private float _hips, _knees, _elbows, _arms = 0.8f, _bow;       // standing, the arms down
        private bool _showDetails;
        private float _press = 0.6f;
        [SerializeField] private bool _more, _joints;
        private List<KSPatch> _checked;
        private List<string> _checkedWarnings;
        private string _error;

        [SerializeField] private int _tab;
        private bool _otherMeshes, _notWorn;

        [MenuItem("Kawaii Studio/VRC/Skin Touch", false, 22)]
        public static void OpenSkin() => Open(0);

        [MenuItem("Kawaii Studio/VRC/Clothes Folds", false, 23)]
        public static void OpenFolds() => Open(1);

        /// <summary>From the tabs of another window: this one takes its place, on the same avatar.</summary>
        internal static void Take(EditorWindow from, int tab, VRCAvatarDescriptor avatar)
        {
            KSScenePanel.Take<KSTouchFoldsWindow>(from, "Touch & Folds");
            Open(tab);
            if (avatar != null) GetWindow<KSTouchFoldsWindow>().SetAvatar(avatar);
        }

        private static void Open(int tab)
        {
            var w = GetWindow<KSTouchFoldsWindow>("Touch & Folds");
            w.minSize = new Vector2(470, 560);
            w._tab = tab;
            w.Repaint();
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
            SceneView.duringSceneGui += OnScene;
            Undo.undoRedoPerformed += Changed;
            EditorApplication.hierarchyChanged += OnHierarchy;
            EditorApplication.playModeStateChanged += OnPlay;
            AssemblyReloadEvents.beforeAssemblyReload += StopPreview;
            if (_avatar == null) FromSelection();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnScene;
            Undo.undoRedoPerformed -= Changed;
            EditorApplication.hierarchyChanged -= OnHierarchy;
            EditorApplication.playModeStateChanged -= OnPlay;
            AssemblyReloadEvents.beforeAssemblyReload -= StopPreview;
            StopPreview();
        }

        // "Leave Play mode and try it": the preview starts once the editor is back
        private const string AfterPlay = "KS Touch & Folds: try it after Play mode";

        private void OnPlay(PlayModeStateChange s)
        {
            StopPreview();
            if (s != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(AfterPlay, false)) return;
            SessionState.EraseBool(AfterPlay);
            EditorApplication.delayCall += () => { if (this != null && (_avatar != null || FromSelection())) TurnOn(); };
        }

        private void OnHierarchy()
        {
            TakeNew();
            if (_preview == null) return;
            _preview.SceneChanged();
            SceneView.RepaintAll();
        }

        private void OnSelectionChange() { if (_preview == null && FromSelection()) Repaint(); }

        private bool FromSelection()
        {
            var found = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (found == null && _avatar == null)
            {
                var all = FindObjectsOfType<VRCAvatarDescriptor>();
                if (all.Length == 1) found = all[0];
            }
            if (found == null || found == _avatar || EditorUtility.IsPersistent(found)) return false;
            SetAvatar(found);
            return true;
        }

        private void SetAvatar(VRCAvatarDescriptor avatar) { StopPreview(); _avatar = avatar; _checked = null; _error = null; TakeNew(); }

        private void Drop(GameObject dropped)
        {
            if (this == null) return;
            var found = KSScenePanel.Dropped(dropped, this);
            if (found == null) return;
            SetAvatar(found);
            Selection.activeGameObject = found.gameObject;
            Repaint();
        }

        // clothes put on later are taken by themselves; the upload looks for them too
        private void TakeNew()
        {
            var s = _avatar != null && !EditorApplication.isPlayingOrWillChangePlaymode ? _avatar.GetComponent<KSTouchFolds>() : null;
            if (s == null || !HasNew(s)) return;
            Undo.RecordObject(s, "Touch & Folds");
            AddNew(s);
            Dirty(s);
        }

        // ------------------------------------------------------------------ the window

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            KawaiiStudioGUI.DrawBanner(_tab == 0 ? "SKIN TOUCH" : "CLOTHES FOLDS",
                _tab == 0 ? T("Press the skin and it gives way, on the shader you already use") : T("Clothes that crease where the body bends, on the shader you already use"),
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);

            int tab = KawaiiStudioGUI.Tabs(_tab, KSScenePanel.Tools);
            if (tab == 2) EditorApplication.delayCall += () => { if (this != null) ClothesSlide.KSClothesSlideWindow.Take(this, _avatar); };
            else _tab = tab;
            KSScenePanel.Pick(_avatar, SetAvatar, Drop);
#if !KS_HAS_MATERIAL_CONTACTS
            KawaiiStudioGUI.Banner(T("This project's VRChat SDK is too old: the effects use Material Contacts, which came with SDK 3.10.6. Update \"VRChat SDK - Avatars\" in the Creator Companion. Until then you can only set things up and preview them."), KawaiiStudioGUI.MessageKind.Warning);
#endif
            var settings = _avatar != null ? _avatar.GetComponent<KSTouchFolds>() : null;
            if (_avatar != null && !IsOn(settings)) DrawStart();
            else if (_avatar != null)
            {
                DrawSimple(settings);
                if (IsOn(settings)) DrawReady(settings);
                _more = EditorGUILayout.Foldout(_more, T("Advanced settings"), true);
                if (_more) DrawAdvanced(settings);
            }
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndScrollView();
        }

        private bool IsOn(KSTouchFolds s) => s != null && (_tab == 0 ? s.skin : s.clothes);

        private void DrawStart()
        {
            KawaiiStudioGUI.DrawSection(T("WHAT IT DOES"), () =>
            {
                EditorGUILayout.LabelField(_tab == 0 ? T("The skin goes in where a hand presses it, and comes back when it leaves.") : T("Your clothes crease at the knees, hips, waist, elbows and shoulders when they bend."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("The body, the clothes and the shaders are found by themselves: Poiyomi, lilToon, Standard and the others."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("Nothing changes in your avatar: it is added to the copy VRChat uploads. PC only."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("The first time takes a few minutes: Unity prepares the shaders of your avatar once."), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(6);
                if (EditorApplication.isPlayingOrWillChangePlaymode) { LeavePlay(); return; }
                if (KawaiiStudioGUI.ActionButton(T("Turn it on and try it"), KawaiiStudioGUI.AccentColor)) EditorApplication.delayCall += () => { if (this != null && _avatar != null) TurnOn(); };
            });
        }

        /// <summary>The one button: everything is found, and it can be tried at once.</summary>
        private void TurnOn()
        {
            StopPreview();
            var s = _avatar.GetComponent<KSTouchFolds>();
            if (s == null)
            {
                s = Undo.AddComponent<KSTouchFolds>(_avatar.gameObject);
                Fill(s, true);
                s.skin = s.clothes = false;
            }
            Undo.RecordObject(s, "Touch & Folds");
            if (HasNew(s)) AddNew(s);
            if (_tab == 0) s.skin = true; else s.clothes = true;
            Dirty(s);
            if (_tab != 0 || s.body != null) StartPreview(s);
        }

        private void LeavePlay()
        {
            EditorGUILayout.LabelField(T("You can try it right here, without Play mode."), KawaiiStudioGUI.InfoLabelStyle);
            if (KawaiiStudioGUI.ActionButton(T("Leave Play mode and try it"), KawaiiStudioGUI.AccentCyan)) { SessionState.SetBool(AfterPlay, true); EditorApplication.isPlaying = false; }
        }

        // ------------------------------------------------------------------ what everybody needs

        private void DrawSimple(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(_tab == 0 ? "SKIN TOUCH" : "CLOTHES FOLDS", KawaiiStudioGUI.AccentCyan, () =>
            {
                EditorGUI.BeginChangeCheck();
                Undo.RecordObject(s, "Touch & Folds");
                if (_tab == 0) s.skin = KawaiiStudioGUI.DrawToggle(T("Skin Touch on this avatar"), s.skin);
                else s.clothes = KawaiiStudioGUI.DrawToggle(T("Clothes Folds on this avatar"), s.clothes);
                GUILayout.Space(6);
                EditorGUILayout.LabelField(_tab == 0 ? T("How soft is the skin?") : T("How strong are the folds?"), KawaiiStudioGUI.LabelStyle);
                if (_tab == 0) FeelButtons(s, 3); else StrengthButtons(s);
                if (_tab == 0 && s.body == null)
                {
                    KawaiiStudioGUI.Banner(T("The body was not found. Choose it here."), KawaiiStudioGUI.MessageKind.Warning);
                    BodyField(s);
                }
                if (EditorGUI.EndChangeCheck()) { if (!IsOn(s)) StopPreview(); Dirty(s); }
                GUILayout.Space(6);
                if (_error != null) KawaiiStudioGUI.Banner(_error, KawaiiStudioGUI.MessageKind.Error);
                if (EditorApplication.isPlayingOrWillChangePlaymode) { LeavePlay(); return; }
                if (_preview == null)
                {
                    if (KawaiiStudioGUI.ActionButton(_tab == 0 ? T("Press the skin with the mouse") : T("See the folds on a pose"), KawaiiStudioGUI.AccentCyan)) EditorApplication.delayCall += () => { if (this != null && s != null) StartPreview(s); };
                    EditorGUILayout.LabelField(T("It happens in the Scene view, on a temporary copy: nothing in your avatar changes. The first time takes longer, while the shaders are made."), KawaiiStudioGUI.InfoLabelStyle);
                    return;
                }
                EditorGUILayout.LabelField(_tab == 0 ? T("Move the mouse over the skin in the Scene view. Hold the left button to press harder.") : T("Choose a pose: the clothes crease where the body bends."), KawaiiStudioGUI.InfoLabelStyle);
                if (_tab == 1) PoseButtons();
                if (KawaiiStudioGUI.SecondaryButton(T("Stop the preview"))) StopPreview();
            });
        }

        private void DrawReady(KSTouchFolds s)
        {
            if (!KSScenePanel.OnPC)
            {
                KawaiiStudioGUI.Banner(TF("This project is set to {0}. Phones and Quest only take VRChat's own shaders, so that version is uploaded without the effects.", EditorUserBuildSettings.activeBuildTarget));
                return;
            }
            bool some = s.surfaces.Any(x => x != null && x.renderer != null && (_tab == 0 ? x.touch : x.folds));
            if (!some) { if (_tab == 1) KawaiiStudioGUI.Banner(T("No clothes were found. Tick them in the advanced settings."), KawaiiStudioGUI.MessageKind.Warning); return; }
            int cannot = _checked != null ? _checked.Count(p => p.Patched == null) : 0;
            if (cannot > 0) KawaiiStudioGUI.Banner(TF("{0} shader(s) cannot do it and stay as they are: see the advanced settings.", cannot), KawaiiStudioGUI.MessageKind.Warning);
            KawaiiStudioGUI.Banner(T("Ready. Upload your avatar as usual: nothing else to do."), KawaiiStudioGUI.MessageKind.Success);
        }

        // ------------------------------------------------------------------ the rest

        private void DrawAdvanced(KSTouchFolds s)
        {
            if (_preview != null) DrawPreview();
            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(s, "Touch & Folds");
            if (_tab == 0) { DrawFeel(s); DrawBody(s); DrawTouch(s); }
            else { DrawFolds(s); DrawClothes(s); }
            if (EditorGUI.EndChangeCheck()) Dirty(s);
            DrawUpload(s);
        }

        private void BodyField(KSTouchFolds s)
        {
            var body = (Renderer)EditorGUILayout.ObjectField(new GUIContent(T("Body"), T("The mesh with the skin")), s.body, typeof(Renderer), true);
            if (body == s.body) return;
            if (body == null || body.transform.IsChildOf(s.transform)) SetBody(s, body);
            else ShowNotification(new GUIContent(T("This mesh is not on the avatar")));
        }

        private void DrawBody(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("BODY"), () =>
            {
                BodyField(s);
                if (s.body == null) return;
                Header(false);
                foreach (var x in s.surfaces) if (x.renderer == s.body) Row(x, false);
                int others = s.surfaces.Count(x => x.renderer != null && x.renderer != s.body && x.touch);
                _otherMeshes = EditorGUILayout.Foldout(_otherMeshes, TF("Other meshes that can be pressed too{0}", (others > 0 ? "   " + TF("({0} on)", others) : "")));
                if (_otherMeshes) foreach (var x in s.surfaces) if (x.renderer != null && x.renderer != s.body) Row(x, false);
                Below();
            });
        }

        private void DrawClothes(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("CLOTHES"), () =>
            {
                Header(true);
                foreach (var x in s.surfaces) if (x.renderer != null && x.folds) Row(x, true);
                _notWorn = EditorGUILayout.Foldout(_notWorn, T("Everything else on the avatar"), true);
                if (_notWorn) foreach (var x in s.surfaces) if (x.renderer != null && !x.folds) Row(x, true);
                Below();
            });
        }

        private static void Header(bool folds)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(T("Material"), EditorStyles.miniBoldLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label(T("On"), EditorStyles.miniBoldLabel, GUILayout.Width(30));
            if (folds) GUILayout.Label(T("Fabric"), EditorStyles.miniBoldLabel, GUILayout.Width(104));
            GUILayout.Label(T("Mask"), EditorStyles.miniBoldLabel, GUILayout.Width(80));
            EditorGUILayout.EndHorizontal();
        }

        private static void Row(KSTouchFolds.Surface x, bool folds)
        {
            EditorGUILayout.BeginHorizontal();
            string label = (x.material != null ? x.material.name : T("(no material)")) + "   " + x.renderer.name;
            if (GUILayout.Button(new GUIContent(label, TF("{0}, slot {1}{2}", x.renderer.name, (x.slot + 1), (x.material != null ? "\n" + x.material.shader.name : ""))), EditorStyles.label, GUILayout.MinWidth(80)))
                EditorGUIUtility.PingObject(x.renderer);
            GUILayout.FlexibleSpace();
            if (folds)
            {
                x.folds = EditorGUILayout.Toggle(x.folds, GUILayout.Width(30));
                using (new EditorGUI.DisabledScope(!x.folds)) x.fabric = (KSTouchFolds.Fabric)EditorGUILayout.Popup((int)x.fabric, Array.ConvertAll(Enum.GetNames(typeof(KSTouchFolds.Fabric)), T), GUILayout.Width(104));
            }
            else x.touch = EditorGUILayout.Toggle(x.touch, GUILayout.Width(30));
            x.mask = (Texture2D)EditorGUILayout.ObjectField(x.mask, typeof(Texture2D), false, GUILayout.Width(80), GUILayout.Height(16));
            EditorGUILayout.EndHorizontal();
            if (!folds || !x.folds || x.fabric != KSTouchFolds.Fabric.Custom) return;
            EditorGUI.indentLevel++;
            x.custom.strength = EditorGUILayout.Slider(T("Strength"), x.custom.strength, 0f, 2f);
            x.custom.density = EditorGUILayout.Slider(T("How many folds"), x.custom.density, 0.5f, 10f);
            x.custom.width = EditorGUILayout.Slider(T("Width"), x.custom.width, 0.15f, 1f);
            x.custom.spread = EditorGUILayout.Slider(T("How far"), x.custom.spread, 0.3f, 3f);
            x.custom.broken = EditorGUILayout.Slider(T("Irregular"), x.custom.broken, 0f, 1f);
            x.custom.shade = EditorGUILayout.Slider(T("Shadow in the hollows"), x.custom.shade, 0f, 1f);
            EditorGUI.indentLevel--;
        }

        private static void Below()
        {
            GUILayout.Space(4);
            EditorGUILayout.LabelField(T("Mask (optional): white where the effect shows, black where it does not. It uses the mesh's first UVs."), KawaiiStudioGUI.InfoLabelStyle);
        }

        private static readonly (string name, float depth, float width, float elasticity, float bulge)[] Feels =
        {
            ("Firm", 0.6f, 2.4f, 0.8f, 0.04f), ("Natural", 1.2f, 3f, 0.4f, 0.12f), ("Soft", 2f, 3.6f, 0.2f, 0.2f), ("Stretchy", 2.4f, 4.5f, 1f, 0f)
        };

        // which one the skin has now is the one that is lit
        private static bool FeelButtons(KSTouchFolds s, int count)
        {
            int now = Array.FindIndex(Feels, f => Mathf.Approximately(s.depth, f.depth) && Mathf.Approximately(s.softness, f.width) && Mathf.Approximately(s.elasticity, f.elasticity) && Mathf.Approximately(s.bulge, f.bulge));
            int to = KSScenePanel.Choices(Feels.Take(count).Select(f => f.name).ToArray(), now);
            if (to < 0) return false;
            Undo.RecordObject(s, "Touch & Folds");
            s.depth = Feels[to].depth; s.softness = Feels[to].width; s.elasticity = Feels[to].elasticity; s.bulge = Feels[to].bulge;
            GUI.changed = true;
            return true;
        }

        private static readonly string[] Strengths = { "Subtle", "Normal", "Strong" };
        private static readonly float[] StrengthOf = { 0.6f, 1f, 1.5f };

        private static bool StrengthButtons(KSTouchFolds s)
        {
            int to = KSScenePanel.Choices(Strengths, Array.FindIndex(StrengthOf, x => Mathf.Approximately(s.foldStrength, x)));
            if (to < 0) return false;
            Undo.RecordObject(s, "Touch & Folds");
            s.foldStrength = StrengthOf[to];
            GUI.changed = true;
            return true;
        }

        private static void DrawFeel(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("HOW THE SKIN ANSWERS"), () =>
            {
                FeelButtons(s, Feels.Length);
                s.depth = EditorGUILayout.Slider(new GUIContent(T("Depth (cm)"), T("How far a finger can press in")), s.depth, 0f, 5f);
                s.softness = EditorGUILayout.Slider(new GUIContent(T("Width (cm)"), T("How wide the hollow is around the finger")), s.softness, 0.5f, 10f);
                s.elasticity = EditorGUILayout.Slider(new GUIContent(T("Elasticity"), T("0: only what is under the finger goes in. 1: the skin around is stretched and pulled along")), s.elasticity, 0f, 1f);
                s.bulge = EditorGUILayout.Slider(new GUIContent(T("Rise around it"), T("The flesh pushed aside comes up next to the finger")), s.bulge, 0f, 0.6f);
            });
        }

        private void DrawTouch(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("LIGHT AND COLOUR"), KawaiiStudioGUI.AccentCyan, () =>
            {
                s.glow = EditorGUILayout.ColorField(new GUIContent(T("Light colour")), s.glow, true, false, true);
                s.glowStrength = EditorGUILayout.Slider(T("Light strength"), s.glowStrength, 0f, 4f);
                s.glowSize = EditorGUILayout.Slider(T("Light size"), s.glowSize, 0.2f, 3f);
                s.tint = EditorGUILayout.ColorField(new GUIContent(T("Tint"), T("The colour the pressed skin goes towards")), s.tint, true, false, false);
                s.tintStrength = EditorGUILayout.Slider(T("Tint strength"), s.tintStrength, 0f, 1f);
            });
            KawaiiStudioGUI.DrawSection(T("WHO AND WHERE"), KawaiiStudioGUI.AccentPink, () =>
            {
                s.others = KawaiiStudioGUI.DrawToggle(T("Other players can press it"), s.others);
                s.self = KawaiiStudioGUI.DrawToggle(T("Your own hands too"), s.self);
                s.hands = EditorGUILayout.Slider(new GUIContent(T("Softness of the hands"), T("A hand is mostly bones. 0: it never gives way, 1: it is as soft as the rest")), s.hands, 0f, 1f);
                GUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                s.head = GUILayout.Toggle(s.head, T("Head"), EditorStyles.miniButtonLeft);
                s.torso = GUILayout.Toggle(s.torso, T("Torso"), EditorStyles.miniButtonMid);
                s.arms = GUILayout.Toggle(s.arms, T("Arms"), EditorStyles.miniButtonMid);
                s.legs = GUILayout.Toggle(s.legs, T("Legs"), EditorStyles.miniButtonRight);
                EditorGUILayout.EndHorizontal();
            });
        }

        private static void DrawFolds(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("FOLDS"), () =>
            {
                s.foldStrength = EditorGUILayout.Slider(T("Strength"), s.foldStrength, 0f, 2f);
                EditorGUILayout.LabelField(T("Each fabric folds its own way; \"Custom\" opens every setting. The folds follow the pose for everyone who sees you: no animation, no parameter."), KawaiiStudioGUI.InfoLabelStyle);
            });
        }

        private void DrawPreview()
        {
            KawaiiStudioGUI.DrawSection(T("TRY IT"), KawaiiStudioGUI.AccentCyan, () =>
            {
                if (_tab == 0) { PoseButtons(); _press = EditorGUILayout.Slider(T("How hard you press"), _press, 0f, 1f); }
                _joints = EditorGUILayout.Foldout(_joints, T("Bend each joint"), true);
                if (_joints)
                {
                    EditorGUI.BeginChangeCheck();
                    _hips = EditorGUILayout.Slider(T("Hips"), _hips, 0f, 1f);
                    _knees = EditorGUILayout.Slider(T("Knees"), _knees, 0f, 1f);
                    _arms = EditorGUILayout.Slider(T("Arms down"), _arms, 0f, 1f);
                    _elbows = EditorGUILayout.Slider(T("Elbows"), _elbows, 0f, 1f);
                    _bow = EditorGUILayout.Slider(T("Waist"), _bow, 0f, 1f);
                    if (EditorGUI.EndChangeCheck()) Pose();
                }
                Compare();
            });
        }

        private void PoseButtons()
        {
            EditorGUILayout.BeginHorizontal();
            void To(string name, float hips, float knees, float elbows, float arms, float bow)
            {
                bool now = _hips == hips && _knees == knees && _elbows == elbows && _arms == arms && _bow == bow;
                if (!KSScenePanel.Choice(T(name), now)) return;
                _hips = hips; _knees = knees; _elbows = elbows; _arms = arms; _bow = bow;
                Pose();
            }
            To("Stand", 0f, 0f, 0f, 0.8f, 0f);
            To("Sit", 0.85f, 0.85f, 0.5f, 0.8f, 0.15f);
            To("Crouch", 1f, 1f, 0.8f, 0.7f, 0.6f);
            EditorGUILayout.EndHorizontal();
        }

        private void Pose()
        {
            _preview.Pose(_hips, _knees, _elbows, _arms, _bow);
            _preview.PoseChanged();
            _preview.Mouse = null; _on = false; _in = 0f;
            Redraw();
        }

        private void Compare()
        {
            bool on = _tab == 0 ? _preview.ShowTouch : _preview.ShowFolds, now = GUILayout.Toggle(on, _tab == 0 ? T("Show the pressed skin (switch it to compare)") : T("Show the folds (switch it to compare)"));
            if (now == on) return;
            if (_tab == 0) _preview.ShowTouch = now; else _preview.ShowFolds = now;
            Redraw();
        }

        private void Redraw() { _preview.Send(); SceneView.RepaintAll(); Repaint(); }

        private void DrawUpload(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("UPLOAD"), KawaiiStudioGUI.AccentGreen, () =>
            {
                var report = _preview != null ? _preview.Report : null;
                int had = _avatar.GetComponentsInChildren<VRCContactReceiver>(true).Count(c => !c.localOnly) + _avatar.GetComponentsInChildren<VRCContactSender>(true).Count(c => !c.localOnly);
                if (report != null && report.Contacts > 0)
                {
                    int total = had + report.Contacts;
                    string rank = total <= 8 ? "Excellent" : total <= 16 ? "Good" : total <= 24 ? "Medium" : total <= 32 ? "Poor" : "Very Poor";
                    KawaiiStudioGUI.Banner(TF("{0} contacts are added; with the avatar's own {1}, that is {2}: \"{3}\" for contacts in VRChat's PC ranking. Fewer zones to touch means fewer contacts.", report.Contacts, had, total, rank), total <= 32 ? KawaiiStudioGUI.MessageKind.Info : KawaiiStudioGUI.MessageKind.Warning);
                }
                EditorGUILayout.LabelField(T("Players who do not show your shaders see the avatar as it was."), KawaiiStudioGUI.InfoLabelStyle);
                if (KawaiiStudioGUI.SecondaryButton(T("Check my shaders"))) Check(s);
                if (_checked != null)
                {
                    foreach (var p in _checked)
                    {
                        string name = p.Original.name;
                        if (p.Patched == null) KawaiiStudioGUI.Banner(TF("{0}: left as it is. {1}", name, T(p.Problem)), KawaiiStudioGUI.MessageKind.Error);
                        else if (p.Level == KSPatchLevel.Full) KawaiiStudioGUI.Banner(TF("{0}: touch and folds.", name), KawaiiStudioGUI.MessageKind.Success);
                        else KawaiiStudioGUI.Banner(TF("{0}: touch, but no folds in part of it (it has a geometry or tessellation stage).", name), KawaiiStudioGUI.MessageKind.Warning);
                    }
                    foreach (string w in _checkedWarnings) KawaiiStudioGUI.Banner(w, KawaiiStudioGUI.MessageKind.Warning);
                    _showDetails = EditorGUILayout.Foldout(_showDetails, T("Details, pass by pass"));
                    if (_showDetails) foreach (var p in _checked) EditorGUILayout.LabelField(p.Original.name + "\n   " + string.Join("\n   ", p.Passes), KawaiiStudioGUI.InfoLabelStyle);
                }
                GUILayout.Space(4);
                if (KawaiiStudioGUI.DangerButton(T("Remove Skin Touch and Clothes Folds from this avatar")))
                {
                    StopPreview();
                    _checked = null;
                    Undo.DestroyObjectImmediate(s);
                    GUIUtility.ExitGUI();
                }
            });
        }

        // ------------------------------------------------------------------ what the buttons do

        private void Dirty(KSTouchFolds s)
        {
            EditorUtility.SetDirty(s);
            if (PrefabUtility.IsPartOfPrefabInstance(s)) PrefabUtility.RecordPrefabInstancePropertyModifications(s);
            Changed();
        }

        // a slider moves many times a second: the preview's materials follow at once, and it is only made again when the list changes
        private void Changed()
        {
            _checked = null;
            if (_preview == null || _avatar == null) return;
            var s = _avatar.GetComponent<KSTouchFolds>();
            if (s == null) { StopPreview(); return; }
            string shape = Shape(s);
            if (shape == _shape) { _preview.Refresh(s); SceneView.RepaintAll(); return; }
            EditorApplication.delayCall -= Restart;
            EditorApplication.delayCall += Restart;
        }

        private string _shape;
        private static string Shape(KSTouchFolds s) => s.skin + "|" + s.clothes + "|" + s.head + s.torso + s.arms + s.legs + s.hands.ToString("F2") + string.Join(";", s.surfaces.Select(x =>
            (x.renderer != null ? x.renderer.GetInstanceID() : 0) + "," + x.slot + "," + x.touch + "," + x.folds + "," + x.fabric + "," + (x.mask != null ? x.mask.GetInstanceID() : 0)));

        private void Restart()
        {
            if (this == null || _preview == null || _avatar == null) return;
            // a slider is still held: once is enough, when it is let go
            if (GUIUtility.hotControl != 0) { EditorApplication.delayCall += Restart; return; }
            var s = _avatar.GetComponent<KSTouchFolds>();
            StopPreview();
            if (s != null) StartPreview(s, true);
        }

        private void StartPreview(KSTouchFolds s, bool again = false)
        {
            StopPreview();
            _error = null;
            // folds only show on a body that bends
            if (_tab == 1 && !again && _hips + _knees + _elbows + _bow == 0f) { _hips = _knees = 0.85f; _elbows = 0.5f; _bow = 0.15f; _arms = 0.8f; }
            try
            {
                Wait(T("Adding the effects to the shaders of the copy..."));
                _preview = new KSTouchPreview(_avatar.gameObject, s, true);
                _shape = Shape(s);
                _checked = _preview.Report.Shaders;
                _checkedWarnings = _preview.Report.Warnings;
                _preview.Pose(_hips, _knees, _elbows, _arms, _bow);
                _preview.Send();
            }
            catch (Exception e) { _error = TF("The preview could not start: {0}", e.Message); Debug.LogException(e); StopPreview(); }
            finally { KSShaderPatcher.Progress = null; EditorUtility.ClearProgressBar(); }
            if (_preview != null && !again) KSScenePanel.Show(_preview.Copy.transform, _preview.Size);
            SceneView.RepaintAll();
            Repaint();
        }

        // a big shader takes minutes the first time: one sees which it is and that it moves on
        private static void Wait(string what)
        {
            EditorUtility.DisplayProgressBar("Touch & Folds", what, 0f);
            KSShaderPatcher.Progress = (shader, far) => EditorUtility.DisplayProgressBar("Touch & Folds",
                TF("Making shader {0} of {1}, only this once: {2}", KSShaderPatcher.Index + 1, Mathf.Max(KSShaderPatcher.Count, KSShaderPatcher.Index + 1), shader.name), far);
        }

        private void StopPreview()
        {
            Rest();
            _on = _held = false; _in = 0f;
            if (_preview == null) return;
            _preview.Dispose();
            _preview = null;
            SceneView.RepaintAll();
        }

        private void Check(KSTouchFolds s)
        {
            _error = null;
            try
            {
                Wait(T("Trying each shader..."));
                using (var p = new KSTouchPreview(_avatar.gameObject, s, false)) { _checked = p.Report.Shaders; _checkedWarnings = p.Report.Warnings; }
            }
            catch (Exception e) { _error = TF("The check failed: {0}", e.Message); Debug.LogException(e); }
            finally { KSShaderPatcher.Progress = null; EditorUtility.ClearProgressBar(); }
        }

        // ------------------------------------------------------------------ in the Scene view

        private KSTouchPreview.Hit _hit;
        private bool _on, _held;                                // the mouse is on the avatar; its left button is down
        private float _in;                                      // how far in the finger is now
        private double _eased;
        private bool _easing;
        private Vector2 _mouse;
        private Rect _panel;
        private static readonly int Hand = "KSTouchHand".GetHashCode();

        private bool Presses => _on && _hit.Soft && _hit.Zone;

        private void OnScene(SceneView view)
        {
            var s = _avatar != null ? _avatar.GetComponent<KSTouchFolds>() : null;
            if (_preview == null || _preview.Copy == null || s == null) return;
            var e = Event.current;
            int id = GUIUtility.GetControlID(Hand, FocusType.Passive);
            bool free = !e.alt && !_panel.Contains(e.mousePosition) && (GUIUtility.hotControl == 0 || GUIUtility.hotControl == id);
            switch (e.type)
            {
                // a click presses the skin; the handles of what is selected still work, like those of a sphere one moves
                case EventType.Layout:
                    _preview.Send();                                                           // before the camera draws
                    if (_tab == 0 && (_on || _held)) HandleUtility.AddDefaultControl(id);
                    break;
                case EventType.MouseMove: Point(e.mousePosition, free); break;
                case EventType.MouseLeaveWindow: Point(e.mousePosition, false); break;
                case EventType.MouseDown when _tab == 0 && free && e.button == 0 && HandleUtility.nearestControl == id:
                    // a sphere somebody put there to press the skin is selected, as anywhere else
                    var own = HandleUtility.PickGameObject(e.mousePosition, false);
                    if (own != null && own.GetComponentInParent<VRCContactSender>() is VRCContactSender hand && hand != null && !hand.transform.IsChildOf(s.transform)) { Selection.activeGameObject = own; e.Use(); break; }
                    Point(e.mousePosition, true);
                    if (_on && !_hit.Soft) Offer(s);
                    else { GUIUtility.hotControl = id; _held = true; Move(); }
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id: Point(e.mousePosition, true); e.Use(); break;
                case EventType.MouseUp when GUIUtility.hotControl == id: GUIUtility.hotControl = 0; _held = false; Move(); e.Use(); break;
                case EventType.Repaint: if (_tab == 0) Mark(); break;
            }
            Panel(view, s);
        }

        private void Point(Vector2 mouse, bool inside)
        {
            var before = _hit; bool was = _on;
            _mouse = mouse;
            _on = inside && _tab == 0 && _preview.Raycast(HandleUtility.GUIPointToWorldRay(mouse), out _hit);
            if (!_on) _hit = before;                                                           // it comes out where it was
            if (_on || was) Move();
        }

        // the finger goes in and comes out softly, as a hand does
        private void Move()
        {
            if (!_easing)
            {
                _easing = true;
                _eased = EditorApplication.timeSinceStartup;
                EditorApplication.update += Ease;
            }
            Put();
        }

        private void Ease()
        {
            if (_preview == null) { Rest(); return; }
            double now = EditorApplication.timeSinceStartup;
            float goal = !Presses ? 0f : _held ? 1f : _press;
            _in = Mathf.MoveTowards(_in, goal, Mathf.Min((float)(now - _eased), 0.05f) * 5f);
            _eased = now;
            if (_in == goal) Rest();
            Put();
        }

        private void Rest() { EditorApplication.update -= Ease; _easing = false; }

        private void Put()
        {
            var s = _avatar != null ? _avatar.GetComponent<KSTouchFolds>() : null;
            if (s == null) return;
            _preview.Mouse = _hit.Soft && _hit.Zone && (Presses || _in > 0f) ? _preview.Press(_hit.Point, _hit.Normal, _in, s) : (KSTouchPreview.Finger?)null;
            _preview.Send();
            SceneView.RepaintAll();
        }

        /// <summary>The fingertip on the skin, or why nothing happens there.</summary>
        private void Mark()
        {
            if (!_on) return;
            var before = Handles.color; var test = Handles.zTest;
            Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
            float size = 0.011f * _preview.Size * (1f + 0.35f * _in);
            // only a thin ring on the skin that goes in: what one looks at is the hollow
            var colour = Presses ? KawaiiStudioGUI.AccentPink : new Color(0.45f, 0.45f, 0.52f);
            if (!Presses)
            {
                Handles.color = new Color(colour.r, colour.g, colour.b, 0.25f);
                Handles.DrawSolidDisc(_hit.Point, _hit.Normal, size);
            }
            Handles.color = new Color(colour.r, colour.g, colour.b, Presses ? 0.75f - 0.35f * _in : 1f);
            Handles.DrawWireDisc(_hit.Point, _hit.Normal, size, Presses ? 1.5f : 2.5f);
            Handles.color = before; Handles.zTest = test;
            if (Presses) return;
            string what = _hit.Soft ? T("This part of the body is switched off in the advanced settings") : TF("{0} does not give way. Click to change that.", Named(_hit));
            KSScenePanel.Tag(_mouse + new Vector2(18f, 14f), what);
        }


        private static string Named(KSTouchPreview.Hit hit)
        {
            var mats = hit.Renderer.sharedMaterials;
            return hit.Slot < mats.Length && mats[hit.Slot] != null ? mats[hit.Slot].name : hit.Renderer.name;
        }

        /// <summary>What is under the mouse can be made to give way from there, without looking for it in the list.</summary>
        private void Offer(KSTouchFolds s)
        {
            var mesh = _preview.Original(_hit.Renderer); int slot = _hit.Slot;
            var surface = s.surfaces.FirstOrDefault(x => x != null && x.renderer == mesh && x.slot == slot);
            if (surface == null && HasNew(s)) { Undo.RecordObject(s, "Touch & Folds"); AddNew(s); surface = s.surfaces.FirstOrDefault(x => x.renderer == mesh && x.slot == slot); }
            var menu = new GenericMenu();
            // in a menu a slash opens a sub-menu
            string name = Named(_hit).Replace('/', '\u2215');
            if (surface != null) menu.AddItem(new GUIContent(TF("Make {0} give way too", name)), false, () =>
            {
                Undo.RecordObject(s, "Touch & Folds");
                surface.touch = true;
                Dirty(s);
            });
            if (mesh != null) menu.AddItem(new GUIContent(TF("Show {0} in the Hierarchy", mesh.name.Replace('/', '\u2215'))), false, () => EditorGUIUtility.PingObject(mesh));
            menu.ShowAsContext();
        }

        /// <summary>Everything one needs while trying it, next to the avatar.</summary>
        private void Panel(SceneView view, KSTouchFolds s) => KSScenePanel.Draw(view, Hand, ref _panel, KSScenePanel.Tools[_tab], () =>
        {
            // Unity draws what it still compiles in plain cyan
            if (ShaderUtil.anythingCompiling)
            {
                GUILayout.Label(T("Unity is still preparing the avatar: what is cyan is not ready yet."), KSScenePanel.Text);
                HandleUtility.Repaint();
            }
            else GUILayout.Label(_tab == 0 ? T("Move the mouse over the skin. Hold the left button to press harder.") : T("Choose a pose: the clothes crease where the body bends."), KSScenePanel.Text);
            if (_tab == 0 ? FeelButtons(s, 3) : StrengthButtons(s)) Dirty(s);
            PoseButtons();
            if (_tab == 0 && _preview.Senders > 0) GUILayout.Label(TF("Contact senders of the scene that press it too: {0}", _preview.Senders), KSScenePanel.Text);
            if (_tab == 0 && _preview.OwnSenders > 0) GUILayout.Label(T("A contact sender on the avatar itself does not press it, as in game. Put it outside the avatar to try it."), KSScenePanel.Text);
            if (GUILayout.Button(T("Stop the preview"))) EditorApplication.delayCall += () => { StopPreview(); if (this != null) Repaint(); };
        });

        // ------------------------------------------------------------------ first guess

        private static readonly string[] Skin = { "body", "skin", "face", "head", "kemono", "chest", "arm", "leg", "hand" };
        private static readonly (string word, KSTouchFolds.Fabric fabric)[] Cloth =
        {
            ("latex", KSTouchFolds.Fabric.Latex), ("rubber", KSTouchFolds.Fabric.Latex), ("vinyl", KSTouchFolds.Fabric.Latex), ("leather", KSTouchFolds.Fabric.Leather),
            ("boot", KSTouchFolds.Fabric.Leather), ("belt", KSTouchFolds.Fabric.Leather), ("jacket", KSTouchFolds.Fabric.Leather),
            ("tight", KSTouchFolds.Fabric.Tights), ("legging", KSTouchFolds.Fabric.Tights), ("stocking", KSTouchFolds.Fabric.Tights), ("sock", KSTouchFolds.Fabric.Tights),
            ("pantyhose", KSTouchFolds.Fabric.Tights), ("suit", KSTouchFolds.Fabric.Tights), ("swim", KSTouchFolds.Fabric.Tights),
            ("cloth", KSTouchFolds.Fabric.Cotton), ("pant", KSTouchFolds.Fabric.Cotton), ("jean", KSTouchFolds.Fabric.Cotton), ("trouser", KSTouchFolds.Fabric.Cotton),
            ("short", KSTouchFolds.Fabric.Cotton), ("shirt", KSTouchFolds.Fabric.Cotton), ("hoodie", KSTouchFolds.Fabric.Cotton), ("sweater", KSTouchFolds.Fabric.Cotton),
            ("sleeve", KSTouchFolds.Fabric.Cotton), ("skirt", KSTouchFolds.Fabric.Cotton), ("dress", KSTouchFolds.Fabric.Cotton), ("coat", KSTouchFolds.Fabric.Cotton),
            ("outfit", KSTouchFolds.Fabric.Cotton), ("top", KSTouchFolds.Fabric.Cotton), ("costume", KSTouchFolds.Fabric.Cotton), ("glove", KSTouchFolds.Fabric.Cotton)
        };
        private static readonly string[] Never = { "eye", "hair", "lash", "brow", "teeth", "tooth", "tongue", "mouth", "ear", "horn", "tail", "wing", "glass", "particle", "shadow", "outline", "nail", "claw" };
        // what is hard neither folds nor gives way, on whatever it is sewn
        private static readonly string[] Hard = { "metal", "gold", "silver", "steel", "iron", "chrome", "brass", "copper", "gem", "jewel", "diamond", "crystal", "pearl", "bead", "stone",
            "chain", "buckle", "zipper", "zip", "button", "stud", "spike", "ring", "earring", "necklace", "bracelet", "pendant", "brooch", "bell", "armor", "armour" };

        internal static void Fill(KSTouchFolds s, bool guess)
        {
            var have = new HashSet<(Renderer, int)>(s.surfaces.Where(x => x != null && x.renderer != null).Select(x => (x.renderer, x.slot)));
            s.surfaces.RemoveAll(x => x == null || x.renderer == null || x.slot >= x.renderer.sharedMaterials.Length);
            foreach (var r in s.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !have.Add((r, i))) continue;
                    var x = new KSTouchFolds.Surface { renderer = r, slot = i, material = mats[i], touch = false, folds = false };
                    if (guess && r is SkinnedMeshRenderer) Guess(x, mats[i].name.ToLowerInvariant(), r.name.ToLowerInvariant());
                    s.surfaces.Add(x);
                }
            }
            foreach (var x in s.surfaces) x.material = x.renderer.sharedMaterials[x.slot];
            if (!guess) return;
            SetBody(s, GuessBody(s));
            // the face is often a mesh of its own
            foreach (var x in s.surfaces)
                if (x.renderer is SkinnedMeshRenderer && x.renderer != s.body && !x.folds && x.material != null && IsMoreSkin(Words(x.material.name)) && !IsNever(Words(x.renderer.name))) x.touch = true;
        }

        /// <summary>Whether the avatar has a mesh or a material that the list does not.</summary>
        internal static bool HasNew(KSTouchFolds s)
        {
            var have = new HashSet<(Renderer, int)>(s.surfaces.Where(x => x != null && x.renderer != null).Select(x => (x.renderer, x.slot)));
            foreach (var r in s.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) if (mats[i] != null && !have.Contains((r, i))) return true;
            }
            return false;
        }

        /// <summary>What came on the avatar since the last time gets the same first guess. What was in the list keeps its choices.</summary>
        internal static void AddNew(KSTouchFolds s)
        {
            if (s.surfaces.Count == 0) { Fill(s, true); return; }
            var had = new HashSet<KSTouchFolds.Surface>(s.surfaces);
            Fill(s, false);
            foreach (var x in s.surfaces)
            {
                if (had.Contains(x) || !(x.renderer is SkinnedMeshRenderer)) continue;
                Guess(x, x.material.name.ToLowerInvariant(), x.renderer.name.ToLowerInvariant());
                var words = Words(x.material.name);
                if (!x.folds) x.touch = x.renderer == s.body ? IsSkin(words) && !IsNever(words) : IsMoreSkin(words) && !IsNever(Words(x.renderer.name));
            }
        }

        private static List<string> Words(string name) =>
            System.Text.RegularExpressions.Regex.Split(name.ToLowerInvariant(), @"[^a-z]+").Where(w => w.Length > 1).ToList();
        private static bool IsSkin(List<string> words) => words.Any(w => Skin.Any(k => w == k || (k.Length > 3 && w.Contains(k))));
        private static bool IsNever(List<string> words) => IsHard(words) || words.Any(w => Never.Any(n => w == n || w == n + "s" || w.StartsWith(n + "s") || (n.Length > 3 && w.Contains(n))));
        internal static bool IsHardName(string name) => IsHard(Words(name));
        private static bool IsHard(List<string> words) => words.Any(w => Hard.Any(n => w == n || w == n + "s" || (n.Length > 4 && w.Contains(n))));
        // the skin of another mesh than the body: its own name must say so
        private static bool IsMoreSkin(List<string> words) => !IsNever(words) && words.Any(w => w == "head" || new[] { "skin", "face", "body" }.Any(k => w.StartsWith(k) || w.EndsWith(k)));

        /// <summary>The mesh of the body, and its skin materials on: those with a skin's name, or all but the eyes, hair and
        /// clothes when none has one.</summary>
        internal static void SetBody(KSTouchFolds s, Renderer body)
        {
            foreach (var x in s.surfaces) if (x.renderer == s.body || x.renderer == body) x.touch = false;
            s.body = body;
            var own = s.surfaces.Where(x => body != null && x.renderer == body && x.material != null).ToList();
            var free = own.Where(x => !x.folds && !IsNever(Words(x.material.name))).ToList();
            var skin = free.Where(x => IsSkin(Words(x.material.name))).ToList();
            var on = skin.Count > 0 ? skin : free.Count > 0 ? free : own;
            foreach (var x in on) x.touch = true;
            // stockings drawn on the skin's own faces, tattoos, wet skin: they must go in with it, or they float above
            var rest = own.Where(x => !x.touch && !IsNever(Words(x.material.name))).ToList();
            if (rest.Count > 0 && body is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                foreach (int slot in KSTouchShape.On(smr.sharedMesh, on.Select(x => x.slot).ToList(), rest.Select(x => x.slot).ToList()))
                    rest.First(x => x.slot == slot).touch = true;
        }

        internal static Renderer GuessBody(KSTouchFolds s)
        {
            var skeleton = KSTouchBuilder.ReadSkeleton(s.gameObject);
            Renderer best = null;
            float top = 0f;
            foreach (var g in s.surfaces.Where(x => x.renderer is SkinnedMeshRenderer smr && smr.sharedMesh != null).GroupBy(x => x.renderer))
            {
                var words = Words(g.Key.name);
                float score = 1f + (words.Contains("body") ? 6f : IsSkin(words) ? 3f : 0f) + g.Count(x => x.material != null && IsSkin(Words(x.material.name)) && !IsNever(Words(x.material.name))) * 2f;
                // a mesh called Body is often only the face: the one that has the arms, the legs and the chest is the body
                if (!g.All(x => x.folds)) score += 8f * KSTouchShape.Coverage((SkinnedMeshRenderer)g.Key, skeleton);
                if (IsNever(words)) score *= 0.2f;
                if (g.All(x => x.folds)) score *= 0.2f;
                if (s.gameObject.activeInHierarchy && !(g.Key.enabled && g.Key.gameObject.activeInHierarchy)) score *= 0.5f;
                score += Mathf.Min(((SkinnedMeshRenderer)g.Key).sharedMesh.vertexCount / 100000f, 0.9f);
                if (score > top) { top = score; best = g.Key; }
            }
            return best;
        }

        /// <summary>The fabric a name says, or cotton.</summary>
        internal static KSTouchFolds.Fabric FabricOf(params string[] names)
        {
            foreach (string name in names)
            {
                var words = Words(name);
                var cloth = Cloth.FirstOrDefault(c => words.Any(w => c.word.Length > 3 ? w.Contains(c.word) : w == c.word || w == c.word + "s"));
                if (cloth.word != null) return cloth.fabric;
            }
            return KSTouchFolds.Fabric.Cotton;
        }

        private static void Guess(KSTouchFolds.Surface x, string material, string mesh)
        {
            // the material's own name first, then the mesh's
            foreach (string name in new[] { material, mesh })
            {
                var words = Words(name);
                if (IsNever(words)) return;
                var cloth = Cloth.FirstOrDefault(c => words.Any(w => c.word.Length > 3 ? w.Contains(c.word) : w == c.word || w == c.word + "s"));
                if (cloth.word != null) { x.folds = true; x.fabric = cloth.fabric; return; }
                if (IsSkin(words)) return;
            }
        }
    }

    /// <summary>On the avatar in the Inspector: the two switches, and the way to the window.</summary>
    [CustomEditor(typeof(KSTouchFolds))]
    internal sealed class KSTouchFoldsInspector : Editor
    {
        private bool _all;

        public override void OnInspectorGUI()
        {
            using (KawaiiStudioSkin.Panel("SKIN TOUCH  ·  CLOTHES FOLDS")) DrawPanel();
        }

        private void DrawPanel()
        {
            var s = (KSTouchFolds)target;
            EditorGUI.BeginChangeCheck();
            bool skin = EditorGUILayout.ToggleLeft(T("Skin Touch on this avatar"), s.skin), clothes = EditorGUILayout.ToggleLeft(T("Clothes Folds on this avatar"), s.clothes);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(s, "Touch & Folds");
                s.skin = skin; s.clothes = clothes;
                EditorUtility.SetDirty(s);
                if (PrefabUtility.IsPartOfPrefabInstance(s)) PrefabUtility.RecordPrefabInstancePropertyModifications(s);
            }
            GUILayout.Space(4);
            if (GUILayout.Button(T("Open") + "  Skin Touch  ·  Clothes Folds", GUILayout.Height(26f)))
            {
                Selection.activeGameObject = s.gameObject;
                if (s.skin || !s.clothes) KSTouchFoldsWindow.OpenSkin(); else KSTouchFoldsWindow.OpenFolds();
            }
            _all = EditorGUILayout.Foldout(_all, T("Advanced settings"), true);
            if (_all) DrawDefaultInspector();
        }
    }
}
#endif
