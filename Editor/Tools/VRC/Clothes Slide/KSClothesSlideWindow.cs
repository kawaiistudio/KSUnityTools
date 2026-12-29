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
        private int _meshes;                                    // how many the avatar had at the last scan

        [MenuItem("Kawaii Studio/VRC/Clothes Slide", false, 24)]
        public static void Open()
        {
            var w = GetWindow<KSClothesSlideWindow>("Clothes Slide");
            w.minSize = new Vector2(470, 600);
            w.Repaint();
        }

        /// <summary>From the tabs of another window: this one takes its place, on the same avatar.</summary>
        internal static void Take(EditorWindow from, VRCAvatarDescriptor avatar)
        {
            KSScenePanel.Take<KSClothesSlideWindow>(from, "Clothes Slide");
            Open();
            if (avatar != null) GetWindow<KSClothesSlideWindow>().SetAvatar(avatar);
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
            SceneView.duringSceneGui += OnScene;
            Undo.undoRedoPerformed += Changed;
            EditorApplication.playModeStateChanged += OnPlay;
            EditorApplication.hierarchyChanged += OnHierarchy;
            AssemblyReloadEvents.beforeAssemblyReload += StopAll;
            wantsMouseMove = true;
            if (_avatar == null) FromSelection();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnScene;
            Undo.undoRedoPerformed -= Changed;
            EditorApplication.playModeStateChanged -= OnPlay;
            EditorApplication.hierarchyChanged -= OnHierarchy;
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
        // clothes that come or go: the list follows by itself
        private void OnHierarchy()
        {
            if (_scan == null || _avatar == null || _avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length == _meshes) return;
            _scan.Dispose(); _scan = null;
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
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            KawaiiStudioGUI.DrawBanner(T("cs_title"), T("cs_subtitle"), KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            int tab = KawaiiStudioGUI.Tabs(2, KSScenePanel.Tools);
            if (tab != 2) EditorApplication.delayCall += () => { if (this != null) KSTouchFoldsWindow.Take(this, tab, _avatar); };
            if (Application.isPlaying) { DrawPlaying(); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }

            KSScenePanel.Pick(_avatar, SetAvatar, dropped => { if (this != null) Drop(dropped); });

            var saved = _avatar != null ? _avatar.GetComponent<KSSlideSaved>() : null;
            if (saved != null) { DrawReady(saved); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }
            var settings = _avatar != null ? KSSlideAuto.Of(_avatar.gameObject) : null;
            if (_avatar != null && (settings == null || !settings.enabledOnUpload)) DrawStart();
            else if (_avatar != null)
            {
                DrawSimple(settings);
                DrawReadyNow(settings);
                _adjust = EditorGUILayout.Foldout(_adjust, T("Advanced settings"), true);
                if (_adjust)
                {
                    if (_preview != null) DrawPreview();
                    Edit(settings, DrawMenu); Edit(settings, DrawGarments); Edit(settings, DrawBody); DrawAnim(settings);
                    DrawUpload(settings);
                }
            }
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndScrollView();
        }

        private void Edit(KSClothesSlide s, Action<KSClothesSlide> draw)
        {
            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(s, "Clothes Slide");
            draw(s);
            if (EditorGUI.EndChangeCheck()) Dirty(s);
        }

        private void DrawStart()
        {
            KawaiiStudioGUI.DrawSection(T("cs_what"), () =>
            {
                EditorGUILayout.LabelField(T("cs_what_1"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("cs_what_2"), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("cs_what_3"), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(6);
                if (KawaiiStudioGUI.ActionButton(T("Turn it on and try it"), KawaiiStudioGUI.AccentColor))
                    EditorApplication.delayCall += () => { if (this != null && _avatar != null && !EditorApplication.isPlayingOrWillChangePlaymode) TryIt(SetUp()); };
            });
        }

        // ------------------------------------------------------------------ drop, scan, choose

        /// <summary>An avatar from the project or the scene: a prefab is put in the scene first, then it is scanned.</summary>
        internal void Drop(GameObject dropped)
        {
            var found = KSScenePanel.Dropped(dropped, this);
            if (found == null) return;
            SetAvatar(found);
            Selection.activeGameObject = found.gameObject;
            if (KSSlideAuto.Of(found.gameObject) == null && found.GetComponent<KSSlideSaved>() == null) SetUp();
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
            Repaint();
        }

        private KSClothesSlide SetUp()
        {
            var s = KSSlideAuto.Put(_avatar.gameObject);
            s.enabledOnUpload = true;
            Scan(s);
            Dirty(s);
            return s;
        }

        private static bool Any(KSClothesSlide s) => s.garments.Any(g => g != null && g.renderer != null);

        private void TryIt(KSClothesSlide s)
        {
            if (s == null || !Any(s)) { Repaint(); return; }
            StartPreview(s);
            if (_preview != null) KSScenePanel.Show(_preview.Copy.transform, _preview.Skeleton.Size);
        }

        private void Scan(KSClothesSlide s, bool drawing = false)
        {
            _scan?.Dispose();
            _scan = null;
            try { if (!drawing) EditorUtility.DisplayProgressBar("Clothes Slide", T("cs_scanning"), 0.5f); _scan = new KSSlideScan(KSSlideAuto.Avatar(s), s.body); _meshes = KSSlideAuto.Avatar(s).GetComponentsInChildren<SkinnedMeshRenderer>(true).Length; }
            finally { if (!drawing) EditorUtility.ClearProgressBar(); }
            SceneView.RepaintAll();
        }

        private string Title(KSSlideScan.Part p) => T("cs_" + p.Kind.ToString().ToLowerInvariant() + (p.Left ? "_l" : "_r"));

        private bool HasScan(KSClothesSlide s)
        {
            if (_scan != null && _scan.Parts.All(p => p.Renderer != null)) return true;
            if (Event.current.type != EventType.Layout) return false;
            Scan(s, true);
            return true;
        }

        /// <summary>What everybody needs: what can be pulled, and trying it.</summary>
        private void DrawSimple(KSClothesSlide s)
        {
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode, scanned = !playing && HasScan(s);
            KawaiiStudioGUI.DrawSection(T("cs_title"), KawaiiStudioGUI.AccentCyan, () =>
            {
                if (playing) { KawaiiStudioGUI.Banner(T("cs_leave_play")); return; }
                Edit(s, x =>
                {
                    x.enabledOnUpload = KawaiiStudioGUI.DrawToggle(T("cs_on"), x.enabledOnUpload);
                    GUILayout.Space(6);
                    if (scanned) DrawFound(x);
                    if (x.body == null) { KawaiiStudioGUI.Banner(T("The body was not found. Choose it here."), KawaiiStudioGUI.MessageKind.Warning); BodyField(x); }
                });
                if (!s.enabledOnUpload) StopPreview();
                GUILayout.Space(6);
                if (_error != null) KawaiiStudioGUI.Banner(_error, KawaiiStudioGUI.MessageKind.Error);
                if (_preview != null)
                {
                    EditorGUILayout.LabelField(T("Drag a purple ball to pull the garment."), KawaiiStudioGUI.InfoLabelStyle);
                    foreach (string w in _preview.Report.Warnings) KawaiiStudioGUI.Banner(w, KawaiiStudioGUI.MessageKind.Warning);
                    if (KawaiiStudioGUI.SecondaryButton(T("Stop the preview"))) StopPreview();
                    return;
                }
                using (new EditorGUI.DisabledScope(!Any(s)))
                    if (KawaiiStudioGUI.ActionButton(T("Pull the garments with the mouse"), KawaiiStudioGUI.AccentCyan)) EditorApplication.delayCall += () => { if (this != null && s != null) TryIt(s); };
                EditorGUILayout.LabelField(T("It happens in the Scene view, on a temporary copy: nothing in your avatar changes."), KawaiiStudioGUI.InfoLabelStyle);
            });
        }

        private void DrawFound(KSClothesSlide s)
        {
            if (_scan.Parts.Count == 0) { KawaiiStudioGUI.Banner(T("cs_found_none"), KawaiiStudioGUI.MessageKind.Warning); return; }
            EditorGUILayout.LabelField(T("cs_found_hint"), KawaiiStudioGUI.InfoLabelStyle);
            KSSlideScan.Part over = null;
            foreach (var p in _scan.Parts)
            {
                var row = EditorGUILayout.BeginHorizontal();
                var swatch = GUILayoutUtility.GetRect(14f, 18f, GUILayout.Width(14f));
                bool on = KSSlideScan.IsOn(s, p);
                EditorGUI.DrawRect(new Rect(swatch.x, swatch.y + 3f, 12f, 12f), on ? p.Color : KawaiiStudioGUI.Fade(p.Color, 0.35f));
                // the name of the mesh only when two garments are called the same
                bool alone = _scan.Parts.Count(x => x.Kind == p.Kind && x.Left == p.Left) < 2;
                bool now = EditorGUILayout.ToggleLeft(Title(p) + (alone ? "" : "  ·  " + p.Renderer.name) + (p.Worn ? "" : "  (" + T("cs_off_outfit") + ")"), on);
                if (now != on) _scan.Set(s, p, now);
                EditorGUILayout.EndHorizontal();
                if (row.Contains(Event.current.mousePosition)) over = p;
            }
            // under the mouse here, it lights up on the avatar, even when it is switched off
            if (Event.current.type == EventType.MouseMove && over != _scan.Hovered) { _scan.Hovered = over; _scan.Focus = over?.Renderer; SceneView.RepaintAll(); }
        }

        private void DrawReadyNow(KSClothesSlide s)
        {
            if (!s.enabledOnUpload || !Any(s)) return;
            var mark = _avatar.GetComponent<AntiRip.KSAntiRipMark>();
            if (!KSScenePanel.OnPC) KawaiiStudioGUI.Banner(T("cs_pc_only"));
            else if (mark != null && mark.enabled_) KawaiiStudioGUI.Banner(T("KS Anti-Rip is on for this avatar. The two do not work together yet: it is uploaded protected, without Clothes Slide."), KawaiiStudioGUI.MessageKind.Warning);
            else KawaiiStudioGUI.Banner(T("Ready. Upload your avatar as usual: nothing else to do."), KawaiiStudioGUI.MessageKind.Success);
        }

        private void BodyField(KSClothesSlide s)
        {
            var body = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(new GUIContent(T("cs_body_mesh"), T("cs_body_tip")), s.body, typeof(SkinnedMeshRenderer), true);
            if (body == s.body) return;
            if (body == null || body.transform.IsChildOf(KSSlideAuto.Avatar(s).transform)) s.body = body; else ShowNotification(new GUIContent(T("cs_not_on_avatar")));
        }

        // ------------------------------------------------------------------ the .anim files

        private void DrawAnim(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_anim"), KawaiiStudioGUI.AccentPink, () =>
            {
                EditorGUILayout.LabelField(T("cs_anim_hint"), KawaiiStudioGUI.InfoLabelStyle);
                if (EditorApplication.isPlayingOrWillChangePlaymode) { KawaiiStudioGUI.Banner(T("cs_leave_play")); return; }
                using (new EditorGUI.DisabledScope(!Any(s)))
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
                BodyField(s);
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

        // ------------------------------------------------------------------ try it

        // the same with VRChat's own physics
        private void PlayIt(KSClothesSlide s)
        {
            if (!s.inPlayMode) { s.inPlayMode = true; KSSlideAuto.Save(s); }
            StopPreview();
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            EditorApplication.EnterPlaymode();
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

        private void DrawPreview() => KawaiiStudioGUI.DrawSection(T("TRY IT"), KawaiiStudioGUI.AccentCyan, () =>
        {
            // each arm and each leg by itself: the same as its ball in the Scene view
            foreach (var side in _preview.Sides)
            {
                EditorGUI.BeginChangeCheck();
                float to = EditorGUILayout.Slider(_preview.Name(side), side.Shown, 0f, 1f);
                if (EditorGUI.EndChangeCheck()) { StopPulling(); _preview.SetSlide(side, to); }
            }
            _body = EditorGUILayout.Foldout(_body, T("Bend each joint"), true);
            if (!_body) return;
            EditorGUI.BeginChangeCheck();
            _hips = EditorGUILayout.Slider(T("Hips"), _hips, 0f, 1f);
            _knees = EditorGUILayout.Slider(T("Knees"), _knees, 0f, 1f);
            _arms = EditorGUILayout.Slider(T("Arms down"), _arms, 0f, 1f);
            _elbows = EditorGUILayout.Slider(T("Elbows"), _elbows, 0f, 1f);
            if (EditorGUI.EndChangeCheck()) _preview.Pose(_hips, _knees, _elbows, _arms);
        });

        private void PullAll() { StopPulling(); _preview.SetSlide(_slide); }

        private void StartOrStopPulling()
        {
            if (_pulling) { StopPulling(); return; }
            _pulling = true;
            _since = EditorApplication.timeSinceStartup;
            EditorApplication.update += Pull;
        }

        private void PoseButtons()
        {
            EditorGUILayout.BeginHorizontal();
            void To(string name, float hips, float knees, float elbows, float arms)
            {
                if (!KSScenePanel.Choice(T(name), _hips == hips && _knees == knees && _elbows == elbows && _arms == arms)) return;
                _hips = hips; _knees = knees; _elbows = elbows; _arms = arms;
                _preview.Pose(_hips, _knees, _elbows, _arms);
                Repaint();
            }
            To("Stand", 0f, 0f, 0f, 0.8f);
            To("Sit", 0.85f, 0.85f, 0.4f, 0.7f);
            To("Walk", 0.4f, 0.3f, 0.2f, 0.75f);
            EditorGUILayout.EndHorizontal();
        }

        private Rect _panel;

        private void Panel(SceneView view) => KSScenePanel.Draw(view, "KSSlidePanel".GetHashCode(), ref _panel, "Clothes Slide", () =>
        {
            GUILayout.Label(T("Drag a purple ball to pull the garment."), KSScenePanel.Text);
            EditorGUI.BeginChangeCheck();
            _slide = KSScenePanel.Slider(T("cs_pull"), _slide);
            if (EditorGUI.EndChangeCheck()) { PullAll(); Repaint(); }
            PoseButtons();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(T(_pulling ? "cs_pull_stop" : "cs_pull_play"))) { StartOrStopPulling(); Repaint(); }
            if (GUILayout.Button(T("Stop the preview"))) EditorApplication.delayCall += () => { StopPreview(); if (this != null) Repaint(); };
            GUILayout.EndHorizontal();
        });

        // the name it has in the list; with that of the garment when two have the same
        private string Called(KSSlideReport.Item item, KSSlideReport.Side side)
        {
            var part = _scan?.Parts.FirstOrDefault(p => p.Renderer != null && p.Renderer.name == item.Renderer.name && p.Limb == side.Plan.Chain.Limb);
            if (part == null) return KSSlideBuilder.MenuName(side, true);
            var settings = _avatar != null ? KSSlideAuto.Of(_avatar.gameObject) : null;
            bool alone = settings != null && _scan.Parts.Count(p => p.Kind == part.Kind && p.Left == part.Left && KSSlideScan.IsOn(settings, p)) < 2;
            return alone ? Title(part) : Title(part) + "  ·  " + side.Label;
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
                Edit(s, x => x.inPlayMode = KawaiiStudioGUI.DrawToggle(T("cs_test_on"), x.inPlayMode));
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !Any(s) || !_avatar.gameObject.activeInHierarchy))
                    if (KawaiiStudioGUI.SecondaryButton(T("cs_test_start"))) PlayIt(s);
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
                _preview = new KSSlidePreview(_avatar.gameObject, s) { Called = Called };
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
            if (_preview != null)
            {
                if (_preview.Copy == null) return;
                if (_preview.OnScene()) { StopPulling(); Repaint(); view.Repaint(); }
                Panel(view);
                return;
            }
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
