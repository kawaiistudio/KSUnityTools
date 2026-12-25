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
        private float _hips, _knees, _elbows, _arms, _bow;
        private bool _showDetails;
        private float _press = 0.8f;
        private List<KSPatch> _checked;
        private List<string> _checkedWarnings;
        private string _error;

        [SerializeField] private int _tab;
        private bool _otherMeshes, _notWorn;

        [MenuItem("Kawaii Studio/VRC/Skin Touch", false, 22)]
        public static void OpenSkin() => Open(0);

        [MenuItem("Kawaii Studio/VRC/Clothes Folds", false, 23)]
        public static void OpenFolds() => Open(1);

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
            if (found == null && _avatar == null)
            {
                var all = FindObjectsOfType<VRCAvatarDescriptor>();
                if (all.Length == 1) found = all[0];
            }
            if (found == null || found == _avatar || EditorUtility.IsPersistent(found)) return false;
            SetAvatar(found);
            return true;
        }

        private void SetAvatar(VRCAvatarDescriptor avatar) { StopPreview(); _avatar = avatar; _checked = null; _error = null; }

        // ------------------------------------------------------------------ the window

        private void OnGUI()
        {
            KawaiiStudioGUI.DrawWindowBackground(position);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            KawaiiStudioGUI.DrawBanner(_tab == 0 ? "SKIN TOUCH" : "CLOTHES FOLDS",
                _tab == 0 ? T("Press the skin and it gives way, on the shader you already use") : T("Clothes that crease where the body bends, on the shader you already use"),
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);

            _tab = KawaiiStudioGUI.Tabs(_tab, new[] { "Skin Touch", "Clothes Folds" });
            KawaiiStudioGUI.DrawSection(T("AVATAR"), () =>
            {
                var picked = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(T("Avatar"), _avatar, typeof(VRCAvatarDescriptor), true);
                if (picked != _avatar) SetAvatar(picked);
#if !KS_HAS_MATERIAL_CONTACTS
                KawaiiStudioGUI.Banner(T("This project's VRChat SDK is too old: the effects use Material Contacts, which came with SDK 3.10.6. Update \"VRChat SDK - Avatars\" in the Creator Companion. Until then you can only set things up and preview them."), KawaiiStudioGUI.MessageKind.Warning);
#endif
            });

            var settings = _avatar != null ? _avatar.GetComponent<KSTouchFolds>() : null;
            if (_avatar == null)
                KawaiiStudioGUI.Banner(T("Pick an avatar in the scene to start."));
            else if (settings == null) DrawStart();
            else
            {
                EditorGUI.BeginChangeCheck();
                Undo.RecordObject(settings, "Touch & Folds");
                if (_tab == 0) { DrawBody(settings); DrawTouch(settings); }
                else { DrawClothes(settings); DrawFolds(settings); }
                if (EditorGUI.EndChangeCheck()) Dirty(settings);
                DrawPreview(settings);
                DrawUpload(settings);
            }
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndScrollView();
        }

        private void DrawStart()
        {
            KawaiiStudioGUI.DrawSection(T("WHAT IT DOES"), () =>
            {
                EditorGUILayout.LabelField(T("Skin Touch: the skin goes in where a hand presses it, comes back when it leaves, and lights up softly."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("Clothes Folds: clothes crease at the knees, hips, waist, elbows and shoulders when they bend."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("Both go into the shader each material already has: Poiyomi (locked or not), lilToon, Standard, and the others."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUILayout.LabelField(T("Nothing in your avatar changes: they are added to the copy VRChat uploads. PC only."), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(6);
                if (KawaiiStudioGUI.PrimaryButton(T("Set up this avatar")))
                {
                    var s = Undo.AddComponent<KSTouchFolds>(_avatar.gameObject);
                    Fill(s, true);
                    Dirty(s);
                }
            });
        }

        private void DrawBody(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("BODY"), () =>
            {
                s.skin = KawaiiStudioGUI.DrawToggle(T("Skin Touch on this avatar"), s.skin);
                GUILayout.Space(4);
                var body = (Renderer)EditorGUILayout.ObjectField(new GUIContent(T("Body"), T("The mesh with the skin")), s.body, typeof(Renderer), true);
                if (body != s.body)
                {
                    if (body == null || body.transform.IsChildOf(s.transform)) SetBody(s, body);
                    else ShowNotification(new GUIContent(T("This mesh is not on the avatar")));
                }
                if (s.body == null) { KawaiiStudioGUI.Banner(T("Pick the mesh of the body."), KawaiiStudioGUI.MessageKind.Warning); return; }
                Header(false);
                foreach (var x in s.surfaces) if (x.renderer == s.body) Row(x, false);
                int others = s.surfaces.Count(x => x.renderer != null && x.renderer != s.body && x.touch);
                _otherMeshes = EditorGUILayout.Foldout(_otherMeshes, TF("Other meshes that can be pressed too{0}", (others > 0 ? "   " + TF("({0} on)", others) : "")));
                if (_otherMeshes) foreach (var x in s.surfaces) if (x.renderer != null && x.renderer != s.body) Row(x, false);
                Below(s);
            });
        }

        private void DrawClothes(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("CLOTHES"), () =>
            {
                s.clothes = KawaiiStudioGUI.DrawToggle(T("Clothes Folds on this avatar"), s.clothes);
                GUILayout.Space(4);
                Header(true);
                foreach (var x in s.surfaces) if (x.renderer != null && (x.folds || x.renderer != s.body)) Row(x, true);
                if (s.surfaces.Any(x => x.renderer != null && !x.folds && x.renderer == s.body))
                {
                    _notWorn = EditorGUILayout.Foldout(_notWorn, T("On the body's own mesh"));
                    if (_notWorn) foreach (var x in s.surfaces) if (x.renderer == s.body && x.renderer != null && !x.folds) Row(x, true);
                }
                Below(s);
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

        private static void Below(KSTouchFolds s)
        {
            GUILayout.Space(4);
            if (KawaiiStudioGUI.SecondaryButton(T("Look for new materials"))) Fill(s, false);
            EditorGUILayout.LabelField(T("Mask (optional): white where the effect shows, black where it does not. It uses the mesh's first UVs."), KawaiiStudioGUI.InfoLabelStyle);
        }

        private static void DrawTouch(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("HOW THE SKIN ANSWERS"), () =>
            {
                void Preset(string name, float depth, float width, float elasticity, float bulge)
                {
                    if (!GUILayout.Button(name, EditorStyles.miniButton)) return;
                    s.depth = depth; s.softness = width; s.elasticity = elasticity; s.bulge = bulge;
                    GUI.changed = true;
                }
                EditorGUILayout.BeginHorizontal();
                Preset(T("Firm"), 0.6f, 2.4f, 0.8f, 0.04f);
                Preset(T("Natural"), 1.2f, 3f, 0.4f, 0.12f);
                Preset(T("Soft"), 2f, 3.6f, 0.2f, 0.2f);
                Preset(T("Stretchy"), 2.4f, 4.5f, 1f, 0f);
                EditorGUILayout.EndHorizontal();
                s.depth = EditorGUILayout.Slider(new GUIContent(T("Depth (cm)"), T("How far a finger can press in")), s.depth, 0f, 5f);
                s.softness = EditorGUILayout.Slider(new GUIContent(T("Width (cm)"), T("How wide the hollow is around the finger")), s.softness, 0.5f, 10f);
                s.elasticity = EditorGUILayout.Slider(new GUIContent(T("Elasticity"), T("0: only what is under the finger goes in. 1: the skin around is stretched and pulled along")), s.elasticity, 0f, 1f);
                s.bulge = EditorGUILayout.Slider(new GUIContent(T("Rise around it"), T("The flesh pushed aside comes up next to the finger")), s.bulge, 0f, 0.6f);
            });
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

        private void DrawPreview(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("PREVIEW"), KawaiiStudioGUI.AccentCyan, () =>
            {
                if (_error != null) KawaiiStudioGUI.Banner(_error, KawaiiStudioGUI.MessageKind.Error);
                if (EditorApplication.isPlayingOrWillChangePlaymode) { KawaiiStudioGUI.Banner(T("Leave Play mode to use the preview.")); return; }
                if (_preview == null)
                {
                    EditorGUILayout.LabelField(T("A temporary copy takes the avatar's place in the Scene view. The first time, the shaders take a moment to compile."), KawaiiStudioGUI.InfoLabelStyle);
                    if (KawaiiStudioGUI.PrimaryButton(T("Start the preview"))) StartPreview(s);
                    return;
                }
                EditorGUILayout.LabelField(T("Move the mouse over the avatar in the Scene view to touch it."), KawaiiStudioGUI.InfoLabelStyle);
                EditorGUI.BeginChangeCheck();
                _hips = EditorGUILayout.Slider(T("Hips"), _hips, 0f, 1f);
                _knees = EditorGUILayout.Slider(T("Knees"), _knees, 0f, 1f);
                _arms = EditorGUILayout.Slider(T("Arms down"), _arms, 0f, 1f);
                _elbows = EditorGUILayout.Slider(T("Elbows"), _elbows, 0f, 1f);
                _bow = EditorGUILayout.Slider(T("Waist"), _bow, 0f, 1f);
                bool posed = EditorGUI.EndChangeCheck();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(T("Stand"), EditorStyles.miniButtonLeft)) { _hips = _knees = _elbows = _bow = 0f; _arms = 0.8f; posed = true; }
                if (GUILayout.Button(T("Sit"), EditorStyles.miniButtonMid)) { _hips = _knees = 0.85f; _elbows = 0.5f; _bow = 0.15f; _arms = 0.8f; posed = true; }
                if (GUILayout.Button(T("Crouch"), EditorStyles.miniButtonRight)) { _hips = _knees = 1f; _elbows = 0.8f; _bow = 0.6f; _arms = 0.7f; posed = true; }
                EditorGUILayout.EndHorizontal();
                _press = EditorGUILayout.Slider(T("How hard you press"), _press, 0f, 1f);
                bool folds = KawaiiStudioGUI.DrawToggle(T("Show the folds (switch it to compare)"), _preview.ShowFolds);
                bool touch = KawaiiStudioGUI.DrawToggle(T("Show the pressed skin (switch it to compare)"), _preview.ShowTouch);
                if (posed) { _preview.Pose(_hips, _knees, _elbows, _arms, _bow); _preview.PoseChanged(); }
                if (posed || folds != _preview.ShowFolds || touch != _preview.ShowTouch)
                {
                    _preview.ShowFolds = folds; _preview.ShowTouch = touch;
                    _preview.Send();
                    SceneView.RepaintAll();
                }
                if (KawaiiStudioGUI.SecondaryButton(T("Stop the preview"))) StopPreview();
            });
        }

        private void DrawUpload(KSTouchFolds s)
        {
            KawaiiStudioGUI.DrawSection(T("UPLOAD"), KawaiiStudioGUI.AccentGreen, () =>
            {
                var target = EditorUserBuildSettings.activeBuildTarget;
                if (target != BuildTarget.StandaloneWindows64 && target != BuildTarget.StandaloneWindows)
                    KawaiiStudioGUI.Banner(TF("This project is set to {0}. Phones and Quest only take VRChat's own shaders, so that version is uploaded without the effects.", target));
                var report = _preview != null ? _preview.Report : null;
                int had = _avatar.GetComponentsInChildren<VRCContactReceiver>(true).Count(c => !c.localOnly) + _avatar.GetComponentsInChildren<VRCContactSender>(true).Count(c => !c.localOnly);
                if (report != null && report.Contacts > 0)
                {
                    int total = had + report.Contacts;
                    string rank = total <= 8 ? "Excellent" : total <= 16 ? "Good" : total <= 24 ? "Medium" : total <= 32 ? "Poor" : "Very Poor";
                    KawaiiStudioGUI.Banner(TF("{0} contacts are added; with the avatar's own {1}, that is {2}: \"{3}\" for contacts in VRChat's PC ranking. Fewer zones to touch means fewer contacts.", report.Contacts, had, total, rank), total <= 32 ? KawaiiStudioGUI.MessageKind.Info : KawaiiStudioGUI.MessageKind.Warning);
                }
                EditorGUILayout.LabelField(T("Nothing to press: upload your avatar as usual, and the effects are added to the uploaded copy. Players who do not show your shaders see the avatar as it was."), KawaiiStudioGUI.InfoLabelStyle);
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
            if (s != null) StartPreview(s);
        }

        private void StartPreview(KSTouchFolds s)
        {
            _error = null;
            try
            {
                EditorUtility.DisplayProgressBar("Touch & Folds", T("Adding the effects to the shaders of the copy..."), 0.4f);
                _preview = new KSTouchPreview(_avatar.gameObject, s, true);
                _shape = Shape(s);
                _checked = _preview.Report.Shaders;
                _checkedWarnings = _preview.Report.Warnings;
                _preview.Pose(_hips, _knees, _elbows, _arms, _bow);
                _preview.Send();
            }
            catch (Exception e) { _error = TF("The preview could not start: {0}", e.Message); Debug.LogException(e); StopPreview(); }
            finally { EditorUtility.ClearProgressBar(); }
            SceneView.RepaintAll();
            Repaint();
        }

        private void StopPreview()
        {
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
                EditorUtility.DisplayProgressBar("Touch & Folds", T("Trying each shader..."), 0.4f);
                using (var p = new KSTouchPreview(_avatar.gameObject, s, false)) { _checked = p.Report.Shaders; _checkedWarnings = p.Report.Warnings; }
            }
            catch (Exception e) { _error = TF("The check failed: {0}", e.Message); Debug.LogException(e); }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private void OnScene(SceneView view)
        {
            if (_preview == null || _preview.Copy == null || _avatar == null || _avatar.GetComponent<KSTouchFolds>() == null) return;
            var e = Event.current;
            if (e.type == EventType.MouseMove || (e.type == EventType.MouseDrag && e.button == 0 && !e.alt))
            {
                _preview.Fingers.Clear();
                if (_preview.Raycast(HandleUtility.GUIPointToWorldRay(e.mousePosition), out var point, out var normal))
                    _preview.Fingers.Add(_preview.Press(point, normal, _press, _avatar.GetComponent<KSTouchFolds>()));
                _preview.Send();
                view.Repaint();
            }
            else if (e.type == EventType.Repaint) _preview.Send();
        }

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
}
#endif
