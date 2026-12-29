using System;
using System.Collections.Generic;
using System.Linq;
using KawaiiStudio.BoneExtractor;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio
{
    /// <summary>
    /// Mesh Bone Extractor (window): takes hair, a piece of clothing or a prop out of an avatar as an object of its own, with only
    /// the bones it really uses, its PhysBones, colliders and constraints. The original is never changed.
    ///
    /// Created by WiLLi, developer at Kawaii Studio. The work is done by MeshBoneExtractorEngine.
    /// </summary>
    public class KawaiiStudioMeshBoneExtractorWindow : EditorWindow
    {
        private const string TITLE = "Mesh Bone Extractor";
        private const string GizmoKey = "KawaiiStudio.BoneExtractor.Gizmo";
        private const int FilterFrom = 9;      // a search field is only worth its place in a long list

        [SerializeField] private GameObject _source;
        [SerializeField] private ExtractionOptions _options = new ExtractionOptions();
        [SerializeField] private bool _showBones, _showSettings;

        private readonly List<DiscoveredRendererItem> _found = new List<DiscoveredRendererItem>();
        private Transform _root;
        private ExtractionAnalysis _analysis;
        private ExtractionResult _result;
        private Vector2 _scroll, _listScroll, _treeScroll;
        private string _filter = "";
        private bool _stale;
        private Action _deferred;

        private static string T(string key) => KawaiiStudioLocalization.T(key);
        private static string TF(string key, params object[] args) => string.Format(T(key), args);

        private static bool Gizmo
        {
            get => EditorPrefs.GetBool(GizmoKey, true);
            set => EditorPrefs.SetBool(GizmoKey, value);
        }

        [MenuItem("Kawaii Studio/Universal Tools/Mesh Bone Extractor")]
        public static void ShowWindow()
        {
            var w = GetWindow<KawaiiStudioMeshBoneExtractorWindow>(TITLE);
            w.minSize = new Vector2(560, 560);
            w.Show();
        }

        [MenuItem("GameObject/Kawaii Studio/Extract Mesh and Bones", false, 1)]
        private static void ShowFromHierarchy(MenuCommand command)
        {
            // Unity calls this once per selected object: the window reads the whole selection by itself
            if (command.context != null && command.context != Selection.activeGameObject) return;
            ShowWindow();
            GetWindow<KawaiiStudioMeshBoneExtractorWindow>(TITLE).UseSelection();
        }

        [MenuItem("GameObject/Kawaii Studio/Extract Mesh and Bones", true)]
        private static bool ShowFromHierarchyValidate() => Selection.activeGameObject != null;

        private void OnEnable()
        {
            titleContent = new GUIContent(TITLE);
            KawaiiStudioLocalization.Reload();
            SceneView.duringSceneGui += DrawInScene;
            Undo.undoRedoPerformed += MarkStale;
            if (_source != null) Assign(_source);
            else if (Selection.activeGameObject != null) UseSelection();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= DrawInScene;
            Undo.undoRedoPerformed -= MarkStale;
            MeshBoneExtractorEngine.ClearCache();
            SceneView.RepaintAll();
        }

        private void OnHierarchyChange() => MarkStale();
        private void OnFocus() => MarkStale();

        private void MarkStale()
        {
            _stale = true;
            Repaint();
        }

        // ── what is chosen ───────────────────────────────────────────────────────────────────────────────────────

        private void UseSelection()
        {
            GameObject[] picked = Selection.gameObjects;
            if (picked == null || picked.Length == 0) return;
            if (picked.Length == 1) { Assign(picked[0]); return; }

            Transform common = MeshBoneExtractorEngine.FindSourceRoot(picked);
            Assign(common != null ? common.gameObject : picked[0]);
            foreach (DiscoveredRendererItem item in _found)
                item.selected = item.renderer != null && picked.Any(p => p != null && item.renderer.transform.IsChildOf(p.transform));
            Analyze();
        }

        private void Assign(GameObject go)
        {
            _source = go;
            _options.customRootBone = null;
            _result = null;
            _filter = "";
            _found.Clear();
            _root = go != null ? MeshBoneExtractorEngine.FindSourceRoot(new List<GameObject> { go }) : null;
            if (go != null) _found.AddRange(MeshBoneExtractorEngine.DiscoverRenderers(go));
            Analyze();
        }

        /// <summary>The scene changed under the window: read it again and keep what was ticked.</summary>
        private void ReadAgain()
        {
            _stale = false;
            if (_source == null)
            {
                if (_found.Count > 0) Assign(null);
                return;
            }
            var off = new HashSet<Renderer>(_found.Where(f => !f.selected && f.renderer != null).Select(f => f.renderer));
            _found.Clear();
            _found.AddRange(MeshBoneExtractorEngine.DiscoverRenderers(_source));
            foreach (DiscoveredRendererItem item in _found) item.selected = !off.Contains(item.renderer);
            Analyze();
        }

        private List<Renderer> Chosen() => _found.Where(f => f.selected && f.renderer != null).Select(f => f.renderer).ToList();

        private void Analyze()
        {
            List<Renderer> chosen = Chosen();
            _analysis = chosen.Count > 0 ? MeshBoneExtractorEngine.Analyze(chosen, _options, _root) : null;
            SceneView.RepaintAll();
        }

        private void Extract(bool prefab)
        {
            _options.saveAsPrefab = prefab;
            _result = MeshBoneExtractorEngine.Extract(Chosen(), _options, _root);
            _stale = true;
        }

        /// <summary>Changes that add or remove controls wait for the end of the event, or Unity loses count of them.</summary>
        private void Later(Action action) => _deferred = action;

        // ── window ───────────────────────────────────────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            if (_stale && Event.current.type == EventType.Layout) ReadAgain();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.BeginVertical(new GUIStyle { padding = new RectOffset(12, 12, 12, 12) });

            KawaiiStudioGUI.DrawBanner("MESH BONE EXTRACTOR", T("Take one piece out of an avatar") + "  ·  by WiLLi",
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(10);

            KawaiiStudioGUI.DrawSection("1 · " + T("What to extract"), KawaiiStudioGUI.AccentCyan, DrawSource);
            if (_analysis != null)
            {
                KawaiiStudioGUI.DrawSection("2 · " + T("What comes along"), KawaiiStudioGUI.AccentGreen, DrawAnalysis);
                KawaiiStudioGUI.DrawSection("3 · " + T("Settings"), KawaiiStudioGUI.AccentPurple, DrawSettings);
                DrawActions();
            }
            if (_result != null) KawaiiStudioGUI.DrawSection(T("Result"), KawaiiStudioGUI.AccentPink, DrawResult);

            GUILayout.Space(8);
            GUILayout.Label(T("Created by WiLLi, developer at Kawaii Studio"), Centered());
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

        private static GUIStyle Centered()
        {
            return new GUIStyle(KawaiiStudioGUI.InfoLabelStyle) { alignment = TextAnchor.MiddleCenter, normal = { textColor = KawaiiStudioGUI.AccentSoft } };
        }

        private void DrawSource()
        {
            EditorGUILayout.BeginHorizontal();
            var go = (GameObject)EditorGUILayout.ObjectField(T("Object or prefab"), _source, typeof(GameObject), true);
            if (go != _source) Later(() => Assign(go));
            using (new EditorGUI.DisabledScope(Selection.activeGameObject == null))
                if (GUILayout.Button(T("Use the selection"), GUILayout.Width(130f))) Later(UseSelection);
            EditorGUILayout.EndHorizontal();

            if (_source == null)
            {
                KawaiiStudioGUI.Banner(T("Choose the hair, the clothing or the whole avatar, then tick the pieces to take out. The original is never changed."));
                return;
            }
            if (_found.Count == 0)
            {
                KawaiiStudioGUI.Banner(T("There is no mesh in this object."), KawaiiStudioGUI.MessageKind.Warning);
                return;
            }

            GUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(TF("{0} of {1} meshes", _found.Count(f => f.selected), _found.Count), KawaiiStudioGUI.InfoLabelStyle);
            GUILayout.FlexibleSpace();
            if (_found.Count >= FilterFrom) _filter = EditorGUILayout.TextField(_filter, EditorStyles.toolbarSearchField, GUILayout.Width(180f));
            if (_found.Count > 1)
            {
                if (GUILayout.Button(T("All"), EditorStyles.miniButton, GUILayout.Width(60f))) Later(() => TickAll(true));
                if (GUILayout.Button(T("None"), EditorStyles.miniButton, GUILayout.Width(60f))) Later(() => TickAll(false));
            }
            EditorGUILayout.EndHorizontal();

            string search = _found.Count >= FilterFrom ? _filter.Trim() : "";
            List<DiscoveredRendererItem> shown = _found.Where(f => f.renderer != null &&
                (search.Length == 0 || f.gameObject.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            _listScroll = EditorGUILayout.BeginScrollView(_listScroll, GUILayout.Height(Mathf.Min(170f, 22f * shown.Count + 6f)));
            foreach (DiscoveredRendererItem item in shown)
            {
                EditorGUILayout.BeginHorizontal();
                bool on = KawaiiStudioGUI.DrawToggle(item.gameObject.name, item.selected);
                if (on != item.selected)
                {
                    DiscoveredRendererItem changed = item;
                    Later(() => { changed.selected = on; Analyze(); });
                }
                GUILayout.Label(item.isSkinned ? TF("{0} of {1} bones used", item.weightedBoneCount, item.totalBoneSlots) : T("no bones"), KawaiiStudioGUI.InfoLabelStyle, GUILayout.ExpandWidth(false));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        private void TickAll(bool on)
        {
            foreach (DiscoveredRendererItem item in _found) item.selected = on;
            Analyze();
        }

        private void DrawAnalysis()
        {
            if (!_analysis.isValid)
            {
                KawaiiStudioGUI.Banner(_analysis.errorMessage, KawaiiStudioGUI.MessageKind.Warning);
                return;
            }

            EditorGUILayout.BeginHorizontal();
            KawaiiStudioGUI.StatTile(_analysis.originalArmatureBoneCount + " → " + _analysis.extractedBoneCount, T("Bones"), KawaiiStudioGUI.AccentCyan);
            KawaiiStudioGUI.StatTile(_analysis.detectedPhysBoneCount.ToString(), "PhysBones", KawaiiStudioGUI.AccentPink);
            KawaiiStudioGUI.StatTile(_analysis.detectedColliderCount.ToString(), T("Colliders"), KawaiiStudioGUI.AccentOrange);
            KawaiiStudioGUI.StatTile(_analysis.detectedConstraintCount.ToString(), T("Constraints"), KawaiiStudioGUI.AccentGreen);
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);

            foreach (string warning in _analysis.warnings) KawaiiStudioGUI.Banner(warning, KawaiiStudioGUI.MessageKind.Warning);

            if (_analysis.somethingLeftBehind || _options.takeWhatTheyNeed)
            {
                Option(T("Also take what they need from the rest of the avatar"), ref _options.takeWhatTheyNeed);
                GUILayout.Label(T("The colliders and the bones they follow come along, with the parent bones that link them."), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(4);
            }

            EditorGUILayout.BeginHorizontal();
            var bone = (Transform)EditorGUILayout.ObjectField(T("First bone to keep"), _options.customRootBone != null ? _options.customRootBone : _analysis.cutRootBone, typeof(Transform), true);
            if (bone != (_options.customRootBone != null ? _options.customRootBone : _analysis.cutRootBone))
                Later(() => { _options.customRootBone = bone; Analyze(); });
            using (new EditorGUI.DisabledScope(_options.customRootBone == null))
                if (GUILayout.Button(T("Automatic"), GUILayout.Width(100f))) Later(() => { _options.customRootBone = null; Analyze(); });
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(4);
            bool gizmo = KawaiiStudioGUI.DrawToggle(T("Show the kept bones in the Scene view"), Gizmo);
            if (gizmo != Gizmo) { Gizmo = gizmo; SceneView.RepaintAll(); }

            bool open = EditorGUILayout.Foldout(_showBones, TF("Kept bones ({0})", _analysis.boneTree.Count), true);
            if (open != _showBones) Later(() => _showBones = open);
            if (!_showBones || _analysis.boneTree.Count == 0) return;

            KawaiiStudioGUI.BeginWell();
            _treeScroll = EditorGUILayout.BeginScrollView(_treeScroll, GUILayout.Height(Mathf.Min(190f, _analysis.boneTree.Count * 19f + 6f)));
            var line = new GUIStyle(KawaiiStudioGUI.InfoLabelStyle) { wordWrap = false };
            foreach (BonePreviewNode node in _analysis.boneTree)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(Mathf.Min(node.depth, 12) * 12f);
                if (GUILayout.Button(node.name, node.isRootBone ? KawaiiStudioGUI.LabelStyle : line, GUILayout.ExpandWidth(false)) && node.sourceBone != null)
                    EditorGUIUtility.PingObject(node.sourceBone);
                GUILayout.FlexibleSpace();
                string use = node.weightedVertexCount > 0 ? TF("moves {0} vertices", node.weightedVertexCount.ToString("N0")) : node.isTipOrSupportBone ? T("link or tip") : "";
                GUILayout.Label(node.hasPhysBone ? (use.Length > 0 ? use + "  ·  PhysBone" : "PhysBone") : use, line, GUILayout.ExpandWidth(false));
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            KawaiiStudioGUI.EndWell();
        }

        private void DrawSettings()
        {
            _options.outputName = EditorGUILayout.TextField(new GUIContent(T("Name"), T("Leave it empty to use the name of the mesh.")), _options.outputName);
            EditorGUILayout.BeginHorizontal();
            _options.outputFolder = EditorGUILayout.TextField(T("Folder"), _options.outputFolder);
            if (GUILayout.Button(T("Choose"), GUILayout.Width(100f))) Later(ChooseFolder);
            EditorGUILayout.EndHorizontal();

            if (Chosen().Count > 1)
                Choice(T("Several meshes"), (int)_options.multiObjectMode, v => _options.multiObjectMode = (MultiObjectMode)v,
                    T("One object that shares its bones"), T("One object for each mesh"));

            GUILayout.Space(4);
            bool open = EditorGUILayout.Foldout(_showSettings, T("More settings"), true);
            if (open != _showSettings) Later(() => _showSettings = open);
            if (!_showSettings) return;

            Choice(T("Bones to keep"), (int)_options.skeletonMode, v => _options.skeletonMode = (SkeletonRootMode)v,
                T("Only the ones it needs"), T("Every parent up to the armature"));
            Choice(T("Pivot"), (int)_options.pivotMode, v => _options.pivotMode = (PivotPlacementMode)v,
                T("On the first bone"), T("Same as the original"));
            GUILayout.Space(4);
            Option(T("Put the bones under an Armature object"), ref _options.wrapInArmature);
            Option(T("Keep the end bones (_end, _tip)"), ref _options.keepTerminalTipBones);
            Option(T("Copy the PhysBones and Dynamic Bones"), ref _options.copyPhysBones);
            Option(T("Copy the constraints"), ref _options.copyInternalConstraints);
            Option(T("Clean the bone list of the mesh (shape keys are kept)"), ref _options.pruneUnusedMeshBones);
            Option(T("Hide the original in the scene"), ref _options.hideOriginalInScene);
            Option(T("Select the new object"), ref _options.selectExtractedObject);
            GUILayout.Space(4);
            float threshold = EditorGUILayout.Slider(new GUIContent(T("Smallest weight"), T("A bone that never pulls a vertex more than this is not kept.")), _options.weightThreshold, 0f, 0.05f);
            if (!Mathf.Approximately(threshold, _options.weightThreshold)) Later(() => { _options.weightThreshold = threshold; Analyze(); });
        }

        private void Option(string label, ref bool value)
        {
            bool now = KawaiiStudioGUI.DrawToggle(label, value);
            if (now == value) return;
            value = now;
            Later(Analyze);
        }

        private void Choice(string label, int value, Action<int> set, params string[] names)
        {
            int now = EditorGUILayout.Popup(label, value, names);
            if (now != value) Later(() => { set(now); Analyze(); });
        }

        private void ChooseFolder()
        {
            string start = AssetDatabase.IsValidFolder(_options.outputFolder) ? _options.outputFolder : "Assets";
            string picked = EditorUtility.OpenFolderPanel(T("Choose a folder of this project"), start, "");
            if (string.IsNullOrEmpty(picked)) return;
            string assets = Application.dataPath;
            if (picked.Replace('\\', '/').StartsWith(assets + "/", StringComparison.OrdinalIgnoreCase)) _options.outputFolder = "Assets" + picked.Substring(assets.Length).Replace('\\', '/');
            else EditorUtility.DisplayDialog(TITLE, T("Choose a folder inside the Assets folder of this project."), "OK");
        }

        private void DrawActions()
        {
            GUILayout.Space(6);
            using (new EditorGUI.DisabledScope(!_analysis.isValid))
            {
                EditorGUILayout.BeginHorizontal();
                if (KawaiiStudioGUI.PrimaryButton(T("EXTRACT TO THE SCENE"), GUILayout.Height(36f))) Later(() => Extract(false));
                if (KawaiiStudioGUI.SecondaryButton(T("EXTRACT AND SAVE A PREFAB"), GUILayout.Height(36f))) Later(() => Extract(true));
                EditorGUILayout.EndHorizontal();
            }
            GUILayout.Space(6);
        }

        private void DrawResult()
        {
            KawaiiStudioGUI.Banner(_result.message, _result.success ? KawaiiStudioGUI.MessageKind.Success : KawaiiStudioGUI.MessageKind.Error);
            foreach (string warning in _result.warnings) KawaiiStudioGUI.Banner(warning, KawaiiStudioGUI.MessageKind.Warning);
            if (!_result.success) return;

            KawaiiStudioGUI.KeyValueRow(T("Bones"), _result.totalBonesExtracted.ToString());
            KawaiiStudioGUI.KeyValueRow("PhysBones", _result.totalPhysBonesCopied.ToString());
            KawaiiStudioGUI.KeyValueRow(T("Colliders"), _result.totalCollidersCopied.ToString());
            KawaiiStudioGUI.KeyValueRow(T("Constraints"), _result.totalConstraintsCopied.ToString());
            GUILayout.Space(4);

            EditorGUILayout.BeginHorizontal();
            GameObject[] made = _result.createdSceneObjects.Where(o => o != null).ToArray();
            if (made.Length > 0 && KawaiiStudioGUI.SecondaryButton(T("Select in the scene"), GUILayout.Height(26f)))
            {
                Selection.objects = made;
                EditorGUIUtility.PingObject(made[0]);
            }
            string file = _result.createdPrefabPaths.Concat(_result.createdAssetPaths).FirstOrDefault();
            if (!string.IsNullOrEmpty(file) && KawaiiStudioGUI.SecondaryButton(T("Show the file"), GUILayout.Height(26f)))
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(file));
            EditorGUILayout.EndHorizontal();
        }

        // ── Scene view ───────────────────────────────────────────────────────────────────────────────────────────

        private void DrawInScene(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || !Gizmo || _analysis == null || !_analysis.isValid) return;
            if (_source == null || EditorUtility.IsPersistent(_source)) return;

            Color line = KawaiiStudioGUI.AccentCyan, joint = KawaiiStudioGUI.AccentColor, first = KawaiiStudioGUI.AccentPink;
            foreach (Transform bone in _analysis.keptBones)
            {
                if (bone == null) continue;
                bool isFirst = bone == _analysis.cutRootBone;
                float size = HandleUtility.GetHandleSize(bone.position);
                if (bone.parent != null && _analysis.keptBones.Contains(bone.parent))
                {
                    Handles.color = line;
                    Handles.DrawLine(bone.parent.position, bone.position);
                }
                Handles.color = isFirst ? first : joint;
                Handles.SphereHandleCap(0, bone.position, Quaternion.identity, size * (isFirst ? 0.09f : 0.05f), EventType.Repaint);
                if (isFirst) Handles.Label(bone.position + Vector3.up * size * 0.12f, bone.name, EditorStyles.whiteBoldLabel);
            }
        }
    }
}
