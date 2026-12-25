#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>Kawaii Studio &gt; VRC &gt; Clothes Slide: pick the garments that can be pulled along the body, see them slide, and upload.</summary>
    public sealed class KSClothesSlideWindow : EditorWindow
    {
        private Vector2 _scroll;
        private VRCAvatarDescriptor _avatar;
        private KSSlidePreview _preview;
        private float _slide, _hips, _knees, _elbows, _arms = 0.8f;
        private string _error;
        private List<KSSlideCheck.Line> _checked;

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
            AssemblyReloadEvents.beforeAssemblyReload += StopPreview;
            if (_avatar == null) FromSelection();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnScene;
            Undo.undoRedoPerformed -= Changed;
            EditorApplication.playModeStateChanged -= OnPlay;
            AssemblyReloadEvents.beforeAssemblyReload -= StopPreview;
            StopPreview();
        }

        private void OnPlay(PlayModeStateChange s) => StopPreview();
        private void OnSelectionChange() { if (_preview == null && FromSelection()) Repaint(); }

        private bool FromSelection()
        {
            var found = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
            if (found == null && _avatar == null) { var all = FindObjectsOfType<VRCAvatarDescriptor>(); if (all.Length == 1) found = all[0]; }
            if (found == null || found == _avatar || EditorUtility.IsPersistent(found)) return false;
            SetAvatar(found);
            return true;
        }

        private void SetAvatar(VRCAvatarDescriptor a) { StopPreview(); _avatar = a; _checked = null; _error = null; }

        private string T(string key) => KawaiiStudioLocalization.T(key);

        // ------------------------------------------------------------------ window

        private void OnGUI()
        {
            KawaiiStudioGUI.DrawWindowBackground(position);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            KawaiiStudioGUI.DrawBanner(T("cs_title"), T("cs_subtitle"), KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);

            KawaiiStudioGUI.DrawSection(T("cs_avatar"), () =>
            {
                var picked = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(T("cs_avatar"), _avatar, typeof(VRCAvatarDescriptor), true);
                if (picked != _avatar) SetAvatar(picked);
            });

            var settings = _avatar != null ? _avatar.GetComponent<KSClothesSlide>() : null;
            if (_avatar == null) { KawaiiStudioGUI.Banner(T("cs_pick_avatar")); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }
            if (settings == null) { DrawStart(); KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView(); return; }

            EditorGUI.BeginChangeCheck();
            Undo.RecordObject(settings, "Clothes Slide");
            DrawBody(settings);
            DrawGarments(settings);
            DrawMenu(settings);
            if (EditorGUI.EndChangeCheck()) Dirty(settings);
            DrawPreview(settings);
            DrawUpload(settings);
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
                if (KawaiiStudioGUI.PrimaryButton(T("cs_setup")))
                {
                    var s = Undo.AddComponent<KSClothesSlide>(_avatar.gameObject);
                    s.body = KSSlideGuess.Body(_avatar.gameObject);
                    KSSlideGuess.Garments(s);
                    Dirty(s);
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
            });
        }

        private void DrawPreview(KSClothesSlide s)
        {
            KawaiiStudioGUI.DrawSection(T("cs_preview"), KawaiiStudioGUI.AccentCyan, () =>
            {
                if (_error != null) KawaiiStudioGUI.Banner(_error, KawaiiStudioGUI.MessageKind.Error);
                if (EditorApplication.isPlayingOrWillChangePlaymode) { KawaiiStudioGUI.Banner(T("cs_leave_play")); return; }
                if (_preview == null)
                {
                    EditorGUILayout.LabelField(T("cs_preview_hint"), KawaiiStudioGUI.InfoLabelStyle);
                    if (KawaiiStudioGUI.PrimaryButton(T("cs_start_preview"))) StartPreview(s);
                    return;
                }
                EditorGUI.BeginChangeCheck();
                _slide = EditorGUILayout.Slider(T("cs_pull"), _slide, 0f, 1f);
                if (EditorGUI.EndChangeCheck()) _preview.SetSlide(_slide);
                GUILayout.Space(4);
                EditorGUI.BeginChangeCheck();
                _hips = EditorGUILayout.Slider("Hips", _hips, 0f, 1f);
                _knees = EditorGUILayout.Slider("Knees", _knees, 0f, 1f);
                _arms = EditorGUILayout.Slider("Arms down", _arms, 0f, 1f);
                _elbows = EditorGUILayout.Slider("Elbows", _elbows, 0f, 1f);
                bool posed = EditorGUI.EndChangeCheck();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Stand", EditorStyles.miniButtonLeft)) { _hips = _knees = _elbows = 0f; _arms = 0.8f; posed = true; }
                if (GUILayout.Button("Sit", EditorStyles.miniButtonMid)) { _hips = _knees = 0.85f; _elbows = 0.4f; _arms = 0.7f; posed = true; }
                if (GUILayout.Button("Walk", EditorStyles.miniButtonRight)) { _hips = 0.4f; _knees = 0.3f; _elbows = 0.2f; _arms = 0.75f; posed = true; }
                EditorGUILayout.EndHorizontal();
                if (posed) { _preview.Pose(_hips, _knees, _elbows, _arms); _preview.SetSlide(_slide); }
                foreach (string b in _preview.Report.Built) KawaiiStudioGUI.Banner(b, KawaiiStudioGUI.MessageKind.Success);
                foreach (string w in _preview.Report.Warnings) KawaiiStudioGUI.Banner(w, KawaiiStudioGUI.MessageKind.Warning);
                if (KawaiiStudioGUI.SecondaryButton(T("cs_stop_preview"))) StopPreview();
            });
        }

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
                    Undo.DestroyObjectImmediate(s);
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
            var s = _avatar.GetComponent<KSClothesSlide>();
            StopPreview();
            if (s != null) StartPreview(s);
        }

        private void StartPreview(KSClothesSlide s)
        {
            _error = null;
            try
            {
                EditorUtility.DisplayProgressBar("Clothes Slide", "Building the slide...", 0.4f);
                _preview = new KSSlidePreview(_avatar.gameObject, s);
                _preview.Pose(_hips, _knees, _elbows, _arms);
                _preview.SetSlide(_slide);
            }
            catch (Exception e) { _error = "The preview could not start: " + e.Message; Debug.LogException(e); StopPreview(); }
            finally { EditorUtility.ClearProgressBar(); }
            SceneView.RepaintAll();
            Repaint();
        }

        private void StopPreview() { if (_preview == null) return; _preview.Dispose(); _preview = null; SceneView.RepaintAll(); }

        private void Check(KSClothesSlide s)
        {
            _error = null;
            try { _checked = KSSlideCheck.Run(_avatar.gameObject, s); }
            catch (Exception e) { _error = "The check failed: " + e.Message; Debug.LogException(e); }
        }

        private void OnScene(SceneView view)
        {
            if (_preview == null || _preview.Copy == null) return;
            _preview.OnScene();
        }
    }
}
#endif
