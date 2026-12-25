#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>Kawaii Studio &gt; VRC &gt; Clothes Slide: drop an avatar, see what can slide painted on it, choose, and upload.</summary>
    public sealed class KSClothesSlideWindow : EditorWindow
    {
        private Vector2 _scroll;
        private VRCAvatarDescriptor _avatar;
        private KSSlidePreview _preview;
        private float _slide, _hips, _knees, _elbows, _arms = 0.8f;
        private string _error;
        private List<KSSlideCheck.Line> _checked;
        private KSSlideScan _scan;
        private bool _adjust, _body, _pulling;
        private double _since;
        [SerializeField] private string _which = "";            // the avatar, across Play mode
        private float _played;
        private KSSlidePlayer _player;
        private GUIStyle _drop;

        [MenuItem("Kawaii Studio/VRC/Clothes Slide", false, 24)]
        public static void Open()
        {
            var w = GetWindow<KSClothesSlideWindow>("Clothes Slide");
            w.minSize = new Vector2(470, 600);
            w.Repaint();
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
            SceneView.duringSceneGui += OnScene;
            Undo.undoRedoPerformed += Changed;
            EditorApplication.playModeStateChanged += OnPlay;
            AssemblyReloadEvents.beforeAssemblyReload += StopAll;
            wantsMouseMove = true;
            if (_avatar == null) FromSelection();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnScene;
            Undo.undoRedoPerformed -= Changed;
            EditorApplication.playModeStateChanged -= OnPlay;
            AssemblyReloadEvents.beforeAssemblyReload -= StopAll;
            StopAll();
        }

        private void StopAll() { StopPreview(); StopPlaying(); _scan?.Dispose(); _scan = null; }
        private void StopPlaying() { _player?.Dispose(); _player = null; _played = 0f; }
        private void OnPlay(PlayModeStateChange s)
        {
            StopAll();
            if (s != PlayModeStateChange.EnteredEditMode || _avatar != null || !GlobalObjectId.TryParse(_which, out var id)) return;
            var back = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as VRCAvatarDescriptor;
            if (back != null) SetAvatar(back);
            Repaint();
        }
        private void OnSelectionChange() { if (_preview == null && FromSelection()) Repaint(); }

        private bool FromSelection()
        {
            var found = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (found == null && _avatar == null) { var all = FindObjectsOfType<VRCAvatarDescriptor>(); if (all.Length == 1) found = all[0]; }
            if (found == null || found == _avatar || EditorUtility.IsPersistent(found)) return false;
            SetAvatar(found);
            return true;
        }

        internal void SetAvatar(VRCAvatarDescriptor a) { StopAll(); _avatar = a; _checked = null; _error = null; if (a != null && !Application.isPlaying) _which = GlobalObjectId.GetGlobalObjectIdSlow(a).ToString(); }

        private string T(string key) => KawaiiStudioLocalization.T(key);

        // ------------------------------------------------------------------ window

        private void OnGUI()
        {
            KawaiiStudioGUI.DrawWindowBackground(position);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            KawaiiStudioGUI.DrawBanner(T("cs_title"), T("cs_subtitle"), KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            if (Application.isPlaying) { DrawPlaying(); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }

            KawaiiStudioGUI.DrawSection(T("cs_avatar"), () =>
            {
                DrawDrop();
                var picked = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(T("cs_avatar"), _avatar, typeof(VRCAvatarDescriptor), true);
                if (picked != _avatar) SetAvatar(picked);
            });

            var saved = _avatar != null ? _avatar.GetComponent<KSSlideSaved>() : null;
            if (saved != null) { DrawReady(saved); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }
            var settings = _avatar != null ? KSSlideAuto.Of(_avatar.gameObject) : null;
            if (_avatar == null) { KawaiiStudioGUI.Banner(T("cs_pick_avatar")); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }
            if (settings == null) { DrawStart(); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }

            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(settings, "Clothes Slide");
            DrawFound(settings);
            bool changed = GUI.changed;             // opening it is not a change
            _adjust = EditorGUILayout.Foldout(_adjust, T("cs_adjust"), true);
            GUI.changed = changed;
            if (_adjust) { DrawBody(settings); DrawGarments(settings); }
            DrawMenu(settings);
            if (EditorGUI.EndChangeCheck()) Dirty(settings);
            DrawTest(settings);
            DrawPreview(settings);
            DrawUpload(settings);
            if (_adjust) DrawAnim(settings);
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndScrollView();
        }

        private void DrawStart()
        {
            KawaiiStudioGUI.DrawSection(T("cs_what"), () =>
            {
                EditorGUILayout.LabelField(T("cs_what_1"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("cs_what_2"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("cs_what_3"), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(6);
                if (KawaiiStudioGUI.PrimaryButton(T("cs_setup"))) SetUp();
            });
        }

        // ------------------------------------------------------------------ drop, scan, choose

        private void DrawDrop()
        {
            var rect = GUILayoutUtility.GetRect(10f, 54f, GUILayout.ExpandWidth(true));
            GUI.Box(rect, GUIContent.none, KawaiiStudioGUI.BoxStyle);
            _drop ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
            _drop.normal.textColor = _drop.hover.textColor = KawaiiStudioGUI.TextColor;
            GUI.Label(rect, T("cs_drop"), _drop);
            GUILayout.Space(4);
            var e = Event.current;
            if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !rect.Contains(e.mousePosition)) return;
            var dropped = DragAndDrop.objectReferences.OfType<GameObject>().FirstOrDefault();
            DragAndDrop.visualMode = dropped != null ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            if (e.type == EventType.DragPerform && dropped != null) { DragAndDrop.AcceptDrag(); EditorApplication.delayCall += () => { if (this != null) Drop(dropped); }; }
            e.Use();
        }

        /// <summary>An avatar from the project or the scene: a prefab is put in the scene first, then it is scanned.</summary>
        internal void Drop(GameObject dropped)
        {
            var found = dropped.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (found == null) found = dropped.GetComponentInChildren<VRCAvatarDescriptor>(true);
            if (found == null) { ShowNotification(new GUIContent(T("cs_drop_no"))); return; }
            if (EditorUtility.IsPersistent(found))
            {
                var made = (GameObject)PrefabUtility.InstantiatePrefab(found.transform.root.gameObject);
                Undo.RegisterCreatedObjectUndo(made, "Avatar");
                found = made.GetComponentInChildren<VRCAvatarDescriptor>(true);
            }
            SetAvatar(found);
            Selection.activeGameObject = found.gameObject;
            if (KSSlideAuto.Of(found.gameObject) == null && found.GetComponent<KSSlideSaved>() == null) SetUp();
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
            Repaint();
        }

        private void SetUp()
        {
            var s = KSSlideAuto.Put(_avatar.gameObject);
            Scan(s);
            Dirty(s);
        }

        private void Scan(KSClothesSlide s, bool drawing = false)
        {
            _scan?.Dispose();
            _scan = null;
            try { if (!drawing) EditorUtility.DisplayProgressBar("Clothes Slide", T("cs_scanning"), 0.5f); _scan = new KSSlideScan(KSSlideAuto.Avatar(s), s.body); }
            finally { if (!drawing) EditorUtility.ClearProgressBar(); }
            SceneView.RepaintAll();
        }

        private string Title(KSSlideScan.Part p) => T("cs_" + p.Kind.ToString().ToLowerInvariant() + (p.Left ? "_l" : "_r"));

        private void DrawFound(KSClothesSlide s)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { KawaiiStudioGUI.Banner(T("cs_leave_play")); return; }
            if (_scan == null || _scan.Parts.Any(p => p.Renderer == null)) { if (Event.current.type != EventType.Layout) return; Scan(s, true); }
            KawaiiStudioGUI.DrawSection(T("cs_found"), KawaiiStudioGUI.AccentPink, () =>
            {
                if (_scan.Parts.Count == 0) KawaiiStudioGUI.Banner(T("cs_found_none"), KawaiiStudioGUI.MessageKind.Warning);
                else EditorGUILayout.LabelField(T("cs_found_hint"), KawaiiStudioGUI.InfoLabelStyle);
                KSSlideScan.Part over = null;
                foreach (var p in _scan.Parts)
                {
                    var row = EditorGUILayout.BeginHorizontal();
                    var swatch = GUILayoutUtility.GetRect(14f, 18f, GUILayout.Width(14f));
                    bool on = KSSlideScan.IsOn(s, p);
                    EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 3f, 12f, 12f), on ? p.Color : KawaiiStudioGUI.Fade(p.Color, 0.35f));
                    bool now = EditorGUILayout.ToggleLeft(Title(p) + "  ·  " + p.Renderer.name + (p.Worn ? "" : "  (" + T("cs_off_outfit") + ")"), on);
                    if (now != on) _scan.Set(s, p, now);
                    if (GUILayout.Button(T("cs_see"), EditorStyles.miniButton, GUILayout.Width(56f)))
                    {
                        _scan.Focus = p.Renderer;
                        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(_scan.Box(p), false);
                        SceneView.RepaintAll();
                    }
                    EditorGUILayout.EndHorizontal();
                    if (row.Contains(Event.current.mousePosition)) over = p;
                }
                if (Event.current.type == EventType.MouseMove && over != _scan.Hovered) { _scan.Hovered = over; SceneView.RepaintAll(); }
                GUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                if (KawaiiStudioGUI.SecondaryButton(T("cs_all"))) { foreach (var p in _scan.Parts) _scan.Set(s, p, true); GUI.changed = true; }
                if (KawaiiStudioGUI.SecondaryButton(T("cs_none"))) { foreach (var p in _scan.Parts) _scan.Set(s, p, false); GUI.changed = true; }
                if (KawaiiStudioGUI.SecondaryButton(T("cs_scan"))) EditorApplication.delayCall += () => { if (this != null && s != null) { Scan(s); Repaint(); } };
                EditorGUILayout.EndHorizontal();
            });
        }

        // ------------------------------------------------------------------ the .anim files

        private void DrawAnim(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_anim"), KawaiiStudioGUI.AccentPink, () =>
            {
                EditorGUILayout.LabelField(T("cs_anim_hint"), KawaiiStudioGUI.InfoLabelStyle);
                if (EditorApplication.isPlayingOrWillChangePlaymode) { KawaiiStudioGUI.Banner(T("cs_leave_play")); return; }
                using (new EditorGUI.DisabledScope(!s.garments.Any(g => g != null && g.renderer != null)))
                    if (KawaiiStudioGUI.PrimaryButton(T("cs_anim_make"))) EditorApplication.delayCall += () => { if (this != null && s != null) Create(s); };
            });
        }

        internal KSSlideSaver.Result Create(KSClothesSlide s)
        {
            StopPreview(); _error = null;
            try
            {
                EditorUtility.DisplayProgressBar("Clothes Slide", T("cs_anim_make"), 0.5f);
                var made = KSSlideSaver.Save(KSSlideAuto.Avatar(s), s);
                foreach (string w in made.Report.Warnings) Debug.LogWarning("[KS Clothes Slide] " + w);
                SetAvatar(made.Copy.GetComponent<VRCAvatarDescriptor>());
                Selection.activeGameObject = made.Copy;
                return made;
            }
            catch (Exception e) { _error = Say("The .anim files could not be made: {0}", e.Message); Debug.LogException(e); return null; }
            finally { EditorUtility.ClearProgressBar(); Repaint(); }
        }

        internal void Play(KSSlideSaved saved, float t)
        {
            if (t <= 0f) { StopPlaying(); SceneView.RepaintAll(); return; }
            _played = t;
            if (_player == null || _player.Copy == null) { _player?.Dispose(); _player = new KSSlidePlayer(saved); }
            _player.Show(t);
        }

        /// <summary>The copy that has its files: what they are, the slide as they play it, and nothing left to do but upload.</summary>
        private void DrawReady(KSSlideSaved saved)
        {
            KawaiiStudioGUI.DrawSection(T("cs_ready"), KawaiiStudioGUI.AccentGreen, () =>
            {
                EditorGUILayout.LabelField(T("cs_ready_hint"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("cs_how"), KawaiiStudioGUI.InfoLabelStyle);
                var mark = _avatar.GetComponent<AntiRip.KSAntiRipMark>();
                if (mark != null && mark.enabled_) KawaiiStudioGUI.Banner(T("cs_antirip"), KawaiiStudioGUI.MessageKind.Warning);
                GUILayout.Space(4);
                using (new EditorGUI.DisabledScope(true)) foreach (var clip in saved.clips) EditorGUILayout.ObjectField(clip, typeof(AnimationClip), false);
                if (!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    EditorGUI.BeginChangeCheck();
                    _played = EditorGUILayout.Slider(T("cs_ready_play"), _played, 0f, 1f);
                    if (EditorGUI.EndChangeCheck()) Play(saved, _played);
                }
                if (KawaiiStudioGUI.SecondaryButton(T("cs_ready_folder")))
                {
                    var file = saved.clips.FirstOrDefault(c => c != null) as UnityEngine.Object ?? AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(saved.folder);
                    if (file != null) { EditorUtility.FocusProjectWindow(); EditorGUIUtility.PingObject(file); }
                }
            });
        }

        private void DrawBody(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_body"), () =>
            {
                s.enabledOnUpload = KawaiiStudioGUI.DrawToggle(T("cs_on"), s.enabledOnUpload);
                GUILayout.Space(4);
                var body = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent(T("cs_body_mesh"), T("cs_body_tip")), s.body, typeof(SkinnedMeshRenderer), true);
                if (body != s.body) { if (body == null || body.transform.IsChildOf(s.transform)) s.body = body; else ShowNotification(new GUIContent(T("cs_not_on_avatar"))); }
                if (s.body == null) KawaiiStudioGUI.Banner(T("cs_body_pick"), KawaiiStudioGUI.MessageKind.Warning);
            });
        }

        private void DrawGarments(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_garments"), () =>
            {
                int remove = -1;
                for (int i = 0; i < s.garments.Count; i++)
                {
                    var g = s.garments[i];
                    if (g == null) { remove = i; continue; }
                    GUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.BeginHorizontal();
                    g.renderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(g.renderer, typeof(SkinnedMeshRenderer), true);
                    if (GUILayout.Button("✕", GUILayout.Width(24))) remove = i;
                    EditorGUILayout.EndHorizontal();
                    if (g.renderer != null)
                    {
                        g.limb = (KSClothesSlide.Limb)EditorGUILayout.EnumPopup(T("cs_limb"), g.limb);
                        g.steps = EditorGUILayout.IntSlider(T("cs_steps"), g.steps, 3, 12);
                        g.distance = EditorGUILayout.Slider(T("cs_distance"), g.distance, 0.2f, 1f);
                        g.bunching = EditorGUILayout.Slider(T("cs_bunching"), g.bunching, 0f, 2f);
                        g.gap = EditorGUILayout.Slider(T("cs_gap"), g.gap, 0f, 20f);
                        g.staysInPlace = KawaiiStudioGUI.DrawToggle(T("cs_stays"), g.staysInPlace);
                        g.others = KawaiiStudioGUI.DrawToggle(T("cs_others"), g.others);
                        g.folds = KawaiiStudioGUI.DrawToggle(T("cs_folds"), g.folds);
                        using (new EditorGUI.DisabledScope(!g.folds)) g.fabric = (KSTouchFolds.Fabric)EditorGUILayout.EnumPopup(T("cs_fabric"), g.fabric);
                        g.name = EditorGUILayout.TextField(T("cs_name"), g.name);
                    }
                    GUILayout.EndVertical();
                }
                if (remove >= 0) { s.garments.RemoveAt(remove); GUI.changed = true; }
                GUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                if (KawaiiStudioGUI.SecondaryButton(T("cs_add"))) { s.garments.Add(new KSClothesSlide.Garment()); GUI.changed = true; }
                if (KawaiiStudioGUI.SecondaryButton(T("cs_find"))) { KSSlideGuess.Garments(s); GUI.changed = true; }
                EditorGUILayout.EndHorizontal();
            });
        }

        private void DrawMenu(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_menu"), KawaiiStudioGUI.AccentPink, () =>
            {
                s.addMenu = KawaiiStudioGUI.DrawToggle(T("cs_addmenu"), s.addMenu);
                EditorGUILayout.LabelField(T("cs_menu_hint"), KawaiiStudioGUI.InfoLabelStyle);
            });
        }

        // ------------------------------------------------------------------ the test in Play mode

        private void DrawTest(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_test"), KawaiiStudioGUI.AccentCyan, () =>
            {
                EditorGUILayout.LabelField(T("cs_test_hint"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUI.BeginChangeCheck();
                s.inPlayMode = KawaiiStudioGUI.DrawToggle(T("cs_test_on"), s.inPlayMode);
                if (EditorGUI.EndChangeCheck()) KSSlideAuto.Save(s);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !_avatar.gameObject.activeInHierarchy))
                    if (KawaiiStudioGUI.PrimaryButton(T("cs_test_start")))
                    {
                        if (!s.inPlayMode) { s.inPlayMode = true; KSSlideAuto.Save(s); }
                        StopPreview();
                        EditorApplication.ExecuteMenuItem("Window/General/Game");
                        EditorApplication.EnterPlaymode();
                    }
            });
        }

        private void DrawPlaying()
        {
            KawaiiStudioGUI.DrawSection(T("cs_test"), KawaiiStudioGUI.AccentCyan, () =>
            {
                bool runs = FindObjectOfType<KSSlidePlay>() != null;
                KawaiiStudioGUI.Banner(T(runs ? "cs_test_now" : "cs_test_none"), runs ? KawaiiStudioGUI.MessageKind.Success : KawaiiStudioGUI.MessageKind.Info);
                if (KawaiiStudioGUI.SecondaryButton(T("cs_test_stop"))) EditorApplication.ExitPlaymode();
            });
        }

        private void DrawPreview(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_preview"), KawaiiStudioGUI.AccentCyan, () =>
            {
                if (_error != null) KawaiiStudioGUI.Banner(_error, KawaiiStudioGUI.MessageKind.Error);
                if (_preview == null)
                {
                    EditorGUILayout.LabelField(T("cs_preview_hint"), KawaiiStudioGUI.InfoLabelStyle);
                    if (KawaiiStudioGUI.PrimaryButton(T("cs_start_preview"))) StartPreview(s);
                    return;
                }
                EditorGUI.BeginChangeCheck();
                _slide = EditorGUILayout.Slider(T("cs_pull"), _slide, 0f, 1f);
                if (EditorGUI.EndChangeCheck()) { StopPulling(); _preview.SetSlide(_slide); }
                // each arm and each leg by itself: the same as its ball in the Scene view
                foreach (var side in _preview.Sides)
                {
                    EditorGUI.BeginChangeCheck();
                    float to = EditorGUILayout.Slider("    " + KSSlideBuilder.MenuName(side, true), side.Shown, 0f, 1f);
                    if (EditorGUI.EndChangeCheck()) { StopPulling(); _preview.SetSlide(side, to); }
                }
                if (KawaiiStudioGUI.SecondaryButton(T(_pulling ? "cs_pull_stop" : "cs_pull_play"))) { if (_pulling) StopPulling(); else { _pulling = true; _since = EditorApplication.timeSinceStartup; EditorApplication.update += Pull; } }
                GUILayout.Space(4);
                _body = EditorGUILayout.Foldout(_body, T("cs_pose"), true);
                if (!_body) { DrawBuilt(); return; }
                EditorGUI.BeginChangeCheck();
                _hips = EditorGUILayout.Slider(T("Hips"), _hips, 0f, 1f);
                _knees = EditorGUILayout.Slider(T("Knees"), _knees, 0f, 1f);
                _arms = EditorGUILayout.Slider(T("Arms down"), _arms, 0f, 1f);
                _elbows = EditorGUILayout.Slider(T("Elbows"), _elbows, 0f, 1f);
                bool posed = EditorGUI.EndChangeCheck();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(T("Stand"), EditorStyles.miniButtonLeft)) { _hips = _knees = _elbows = 0f; _arms = 0.8f; posed = true; }
                if (GUILayout.Button(T("Sit"), EditorStyles.miniButtonMid)) { _hips = _knees = 0.85f; _elbows = 0.4f; _arms = 0.7f; posed = true; }
                if (GUILayout.Button(T("Walk"), EditorStyles.miniButtonRight)) { _hips = 0.4f; _knees = 0.3f; _elbows = 0.2f; _arms = 0.75f; posed = true; }
                EditorGUILayout.EndHorizontal();
                if (posed) _preview.Pose(_hips, _knees, _elbows, _arms);
                DrawBuilt();
            });
        }

        private void DrawBuilt()
        {
            foreach (var side in _preview.Sides) KawaiiStudioGUI.Banner($"{KSSlideBuilder.MenuName(side, true)}: {side.Plan.Distance * 100f:F0} cm", KawaiiStudioGUI.MessageKind.Success);
            foreach (string w in _preview.Report.Warnings) KawaiiStudioGUI.Banner(w, KawaiiStudioGUI.MessageKind.Warning);
            if (KawaiiStudioGUI.SecondaryButton(T("cs_stop_preview"))) StopPreview();
        }

        // a hand that pulls it down, leaves it there a moment and pushes it back
        private void Pull()
        {
            if (_preview == null || _preview.Copy == null) { StopPulling(); return; }
            float t = (float)((EditorApplication.timeSinceStartup - _since) % 5.0);
            _slide = Mathf.SmoothStep(0f, 1f, t < 2f ? t / 2f : t < 2.7f ? 1f : t < 4.4f ? 1f - (t - 2.7f) / 1.7f : 0f);
            _preview.SetSlide(_slide);
            Repaint();
        }

        private void StopPulling() { if (!_pulling) return; _pulling = false; EditorApplication.update -= Pull; }

        private void DrawUpload(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_upload"), KawaiiStudioGUI.AccentGreen, () =>
            {
                var target = EditorUserBuildSettings.activeBuildTarget;
                if (target != BuildTarget.StandaloneWindows64 && target != BuildTarget.StandaloneWindows)
                    KawaiiStudioGUI.Banner(T("cs_pc_only"));
                EditorGUILayout.LabelField(T("cs_upload_hint"), KawaiiStudioGUI.InfoLabelStyle);
                if (KawaiiStudioGUI.SecondaryButton(T("cs_check"))) Check(s);
                if (_checked != null)
                    foreach (var l in _checked) KawaiiStudioGUI.Banner(l.Text, l.Kind);
                GUILayout.Space(4);
                if (KawaiiStudioGUI.DangerButton(T("cs_remove")))
                {
                    StopPreview(); _checked = null;
                    // the prefab goes with its settings, unless something else was put on it
                    bool alone = s.gameObject != _avatar.gameObject && s.transform.childCount == 0 && s.GetComponents<Component>().Length == 2;
                    Undo.DestroyObjectImmediate(alone ? (UnityEngine.Object)s.gameObject : s);
                    GUIUtility.ExitGUI();
                }
            });
        }

        // ------------------------------------------------------------------ actions

        private void Dirty(KSClothesSlide s)
        {
            EditorUtility.SetDirty(s);
            if (PrefabUtility.IsPartOfPrefabInstance(s)) PrefabUtility.RecordPrefabInstancePropertyModifications(s);
            Changed();
        }

        private void Changed() { _checked = null; if (_preview != null) Restart(); }

        private void Restart()
        {
            if (this == null || _preview == null || _avatar == null) return;
            if (GUIUtility.hotControl != 0) { EditorApplication.delayCall += Restart; return; }
            var s = KSSlideAuto.Of(_avatar.gameObject);
            StopPreview();
            if (s != null) StartPreview(s);
        }

        private void StartPreview(KSClothesSlide s)
        {
            _error = null;
            try
            {
                EditorUtility.DisplayProgressBar("Clothes Slide", T("Building the slide..."), 0.4f);
                _preview = new KSSlidePreview(_avatar.gameObject, s);
                _preview.Pose(_hips, _knees, _elbows, _arms);
                _preview.SetSlide(_slide);
            }
            catch (Exception e) { _error = Say("The preview could not start: {0}", e.Message); Debug.LogException(e); StopPreview(); }
            finally { EditorUtility.ClearProgressBar(); }
            SceneView.RepaintAll();
            Repaint();
        }

        private void StopPreview() { StopPulling(); if (_preview == null) return; _preview.Dispose(); _preview = null; SceneView.RepaintAll(); }

        private void Check(KSClothesSlide s)
        {
            _error = null;
            try { _checked = KSSlideCheck.Run(_avatar.gameObject, s); }
            catch (Exception e) { _error = Say("The check failed: {0}", e.Message); Debug.LogException(e); }
        }

        private void OnScene(SceneView view)
        {
            if (_preview != null) { if (_preview.Copy != null && _preview.OnScene()) { StopPulling(); Repaint(); view.Repaint(); } return; }
            var s = _avatar != null && _scan != null && !EditorApplication.isPlayingOrWillChangePlaymode ? KSSlideAuto.Of(_avatar.gameObject) : null;
            if (s == null || !_avatar.gameObject.activeInHierarchy) return;
            var e = Event.current;
            if (e.type == EventType.Repaint) _scan.Paint(p => KSSlideScan.IsOn(s, p));
            if (e.type == EventType.MouseMove || (e.type == EventType.MouseDown && e.button == 0 && !e.alt))
            {
                var under = _scan.Under(HandleUtility.GUIPointToWorldRay(e.mousePosition));
                if (under != _scan.Hovered) { _scan.Hovered = under; view.Repaint(); Repaint(); }
                if (e.type == EventType.MouseDown && under != null)
                {
                    Undo.RecordObject(s, "Clothes Slide");
                    _scan.Set(s, under, !KSSlideScan.IsOn(s, under));
                    Dirty(s);
                    Repaint();
                    e.Use();
                }
            }
            if (_scan.Hovered != null)
                Handles.Label(_scan.At(_scan.Hovered), (KSSlideScan.IsOn(s, _scan.Hovered) ? "✔ " : "") + Title(_scan.Hovered) + "\n" + _scan.Hovered.Renderer.name, KawaiiStudioGUI.PillStyle);
        }
    }
}
#endif
