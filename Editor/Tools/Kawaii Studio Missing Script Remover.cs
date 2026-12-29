using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio
{
    /// <summary>
    /// "Missing (Mono Script)" components: found and removed, in the open scenes and in the project's prefabs.
    ///
    /// A missing script stops a VRChat upload: the SDK saves the avatar as a prefab first, and Unity refuses to save a prefab
    /// that holds one. So the avatar being uploaded is cleaned by itself, on the throwaway copy the SDK builds
    /// (KSMissingScriptUploadHook, in the VRChat assembly): the scene and the prefabs are not touched. The window is for the
    /// project itself, on request only: a script is also "missing" while its package is not installed yet, and what the
    /// component held is lost once it is removed.
    ///
    /// Every scene and prefab file is copied to Backups~ before it is changed, and a scene is left unsaved. Undo alone is not
    /// enough: Unity brings the component back without what it held (measured on 2022.3.22f1).
    /// </summary>
    public static class KawaiiStudioMissingScripts
    {
        private const string UploadPref = "KawaiiStudio.MissingScripts.CleanAtUpload";
        private const string BackupFolder = "Missing Script Remover";

        /// <summary>One object that holds missing scripts.</summary>
        public sealed class Found
        {
            public string File;          // the scene or prefab, "Assets/..." ("" for a scene never saved)
            public string ObjectPath;    // root/child/...
            public int Count;
            public bool InPrefab;
            public GameObject Target;    // the scene object, or the prefab asset
        }

        public sealed class Result
        {
            public int Removed;
            public readonly List<string> Files = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public string BackupPath = "";      // where the files were copied before being changed ("" = nothing changed)
        }

        /// <summary>Clean the uploaded copy of an avatar by itself (on unless the user turned it off).</summary>
        public static bool CleanAtUpload
        {
            get => EditorPrefs.GetBool(UploadPref, true);
            set => EditorPrefs.SetBool(UploadPref, value);
        }

        // ------------------------------------------------------------------ scan (read-only)

        public static int CountUnder(GameObject root) =>
            root == null ? 0 : Objects(root).Sum(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount);

        public static List<Found> Scan()
        {
            var found = new List<Found>();
            foreach (Scene scene in OpenScenes())
                foreach (GameObject root in scene.GetRootGameObjects())
                    AddFound(found, root, scene.path, false);
            foreach (string path in PrefabPaths())
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset != null) AddFound(found, asset, path, true);
            }
            return found;
        }

        private static void AddFound(List<Found> found, GameObject root, string file, bool prefab)
        {
            foreach (GameObject go in Objects(root))
            {
                int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (n > 0) found.Add(new Found { File = file, ObjectPath = PathOf(go.transform), Count = n, InPrefab = prefab, Target = prefab ? root : go });
            }
        }

        // ------------------------------------------------------------------ remove

        /// <summary>Removes every missing script under <paramref name="root"/>, without Undo: for a build copy.</summary>
        public static int RemoveUnder(GameObject root) =>
            root == null ? 0 : Objects(root).ToList().Sum(GameObjectUtility.RemoveMonoBehavioursWithMissingScript);

        /// <summary>The prefabs first (what a scene shows of them follows), then the objects of the open scenes.</summary>
        public static Result RemoveAll()
        {
            var r = new Result();
            string backup = KawaiiStudioPaths.Backups + "/" + BackupFolder + "/" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            CleanPrefabs(r, backup);
            CleanScenes(r, backup);
            return r;
        }

        private static void CleanPrefabs(Result r, string backup)
        {
            var failed = new HashSet<string>();
            // a prefab that holds another one can only be saved once the inner one is clean: repeat until nothing moves
            for (int pass = 0; pass < 16; pass++)
            {
                bool moved = false;
                foreach (string path in PrefabPaths())
                {
                    if (failed.Contains(path) || CountUnder(AssetDatabase.LoadAssetAtPath<GameObject>(path)) == 0) continue;
                    GameObject content = null;
                    try
                    {
                        content = PrefabUtility.LoadPrefabContents(path);
                        int n = 0;
                        foreach (GameObject go in Objects(content).ToList())
                        {
                            var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
                            if (source != null && GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(source) > 0) continue;   // the inner prefab's own
                            n += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);
                        }
                        if (n == 0 || CountUnder(content) > 0) continue;       // an inner prefab is not clean yet: next pass
                        Backup(path, backup);
                        r.BackupPath = backup;
                        PrefabUtility.SaveAsPrefabAsset(content, path, out bool saved);
                        if (!saved) throw new IOException(T("Unity could not save it"));
                        r.Removed += n;
                        if (!r.Files.Contains(path)) r.Files.Add(path);
                        moved = true;
                    }
                    catch (Exception e)
                    {
                        failed.Add(path);
                        r.Errors.Add(path + ": " + e.Message);
                    }
                    finally
                    {
                        if (content != null) PrefabUtility.UnloadPrefabContents(content);
                    }
                }
                if (!moved) break;
            }
        }

        private static void CleanScenes(Result r, string backup)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Remove missing scripts");
            int group = Undo.GetCurrentGroup();
            foreach (Scene scene in OpenScenes())
            {
                if (scene.GetRootGameObjects().All(root => CountUnder(root) == 0)) continue;
                if (scene.path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    try { Backup(scene.path, backup); r.BackupPath = backup; }
                    catch (Exception e) { r.Errors.Add(TF("{0}: not copied to Backups~, so not changed ({1})", scene.path, e.Message)); continue; }
                }
                int n = 0;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (CountUnder(root) == 0) continue;
                    // the whole hierarchy: with RegisterCompleteObjectUndo on the object alone, Undo brings nothing back
                    // (measured on 2022.3.22f1: a missing script has no object the undo system can follow)
                    Undo.RegisterFullObjectHierarchyUndo(root, "Remove missing scripts");
                    n += RemoveUnder(root);
                }
                if (n == 0) continue;
                r.Removed += n;
                r.Files.Add(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            Undo.CollapseUndoOperations(group);
        }

        private static void Backup(string assetPath, string backup)
        {
            string from = KawaiiStudioPaths.ToAbsolute(assetPath);
            string to = Path.Combine(KawaiiStudioPaths.ToAbsolute(backup), assetPath.Substring("Assets/".Length));
            if (File.Exists(to)) return;                       // written twice in one run: the first copy is the original
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to);
        }

        // ------------------------------------------------------------------ helpers

        private static IEnumerable<GameObject> Objects(GameObject root) =>
            root.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject);

        private static IEnumerable<Scene> OpenScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (s.isLoaded) yield return s;
            }
        }

        private static List<string> PrefabPaths() =>
            AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)).Distinct().ToList();

        private static string PathOf(Transform t)
        {
            string p = t.name;
            for (Transform up = t.parent; up != null; up = up.parent) p = up.name + "/" + p;
            return p;
        }
    }

    public class KawaiiStudioMissingScriptRemoverWindow : EditorWindow
    {
        private const string TITLE = "Missing Script Remover";
        private const int MaxRows = 200;

        private List<KawaiiStudioMissingScripts.Found> _found;
        private Vector2 _scroll;
        private string _status = "";
        private KawaiiStudioGUI.MessageKind _statusKind = KawaiiStudioGUI.MessageKind.Info;

        [MenuItem("Kawaii Studio/Universal Tools/Missing Script Remover")]
        public static void ShowWindow()
        {
            var w = GetWindow<KawaiiStudioMissingScriptRemoverWindow>(TITLE);
            w.minSize = new Vector2(560, 480);
            w.Show();
        }

        private void OnEnable()
        {
            KawaiiStudioGUI.Initialize();
            _found = null;          // scanned on request: a big project has thousands of prefabs
        }

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            KawaiiStudioGUI.Initialize();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.BeginVertical(new GUIStyle { padding = new RectOffset(12, 12, 12, 12) });

            KawaiiStudioGUI.DrawBanner("MISSING SCRIPT REMOVER", T("Missing scripts stop an avatar upload"),
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(10);

            KawaiiStudioGUI.DrawSection(T("AUTOMATIC, AT UPLOAD"), () =>
            {
                bool on = KawaiiStudioMissingScripts.CleanAtUpload;
                bool now = KawaiiStudioGUI.DrawToggle(T("Remove missing scripts from the uploaded avatar"), on);
                if (now != on) KawaiiStudioMissingScripts.CleanAtUpload = now;
                EditorGUILayout.LabelField(T("Only the copy VRChat uploads is cleaned. Your scene and prefabs do not change."), KawaiiStudioGUI.InfoLabelStyle);
            });

            KawaiiStudioGUI.DrawSection(T("THIS PROJECT"), DrawProject);

            if (!string.IsNullOrEmpty(_status)) KawaiiStudioGUI.Banner(_status, _statusKind);
            GUILayout.Space(16);
            KawaiiStudioGUI.DrawFooter();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        private void DrawProject()
        {
            EditorGUILayout.HelpBox(T("A script is also missing while its package is not installed (VRCFury, Modular Avatar, Dynamic Bone...). Install the package first: once removed, what the component held only comes back from the copy in Backups~."), MessageType.Warning);
            GUILayout.Space(4);
            if (KawaiiStudioGUI.SecondaryButton(_found == null ? T("SCAN THE OPEN SCENES AND PREFABS") : T("SCAN AGAIN"), GUILayout.Height(26)))
            {
                _found = KawaiiStudioMissingScripts.Scan();
                _status = "";
            }
            if (_found == null) return;
            if (_found.Count == 0)
            {
                EditorGUILayout.LabelField(T("No missing script."), KawaiiStudioGUI.InfoLabelStyle);
                return;
            }

            GUILayout.Space(4);
            foreach (var f in _found.Take(MaxRows))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(f.ObjectPath, KawaiiStudioGUI.LabelStyle, GUILayout.MinWidth(200)) && f.Target != null)
                        EditorGUIUtility.PingObject(f.Target);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label(TF(f.InPrefab ? "prefab {0}" : "scene {0}", Path.GetFileNameWithoutExtension(f.File)), KawaiiStudioGUI.InfoLabelStyle, GUILayout.MaxWidth(200));
                    GUILayout.Label(f.Count.ToString(), KawaiiStudioGUI.InfoLabelStyle, GUILayout.Width(30));
                }
            }
            if (_found.Count > MaxRows) EditorGUILayout.LabelField(TF("and {0} more objects", _found.Count - MaxRows), KawaiiStudioGUI.InfoLabelStyle);

            GUILayout.Space(6);
            int total = _found.Sum(f => f.Count);
            if (!KawaiiStudioGUI.PrimaryButton(total == 1 ? T("REMOVE 1 MISSING SCRIPT") : TF("REMOVE {0} MISSING SCRIPTS", total), GUILayout.Height(30))) return;
            if (!EditorUtility.DisplayDialog(TITLE,
                    TF("Remove the missing scripts of {0} object(s)?\n\nThe scene and prefab files are copied to Backups~ first.", _found.Count),
                    T("Remove"), T("Cancel"))) return;

            var r = KawaiiStudioMissingScripts.RemoveAll();
            _found = KawaiiStudioMissingScripts.Scan();
            _status = TF("{0} missing script(s) removed from {1} file(s).{2}{3}", r.Removed, r.Files.Count, (r.BackupPath.Length > 0 ? " " + TF("Copies: {0}", r.BackupPath) : ""), (r.Errors.Count > 0 ? "\n" + TF("{0} file(s) not changed, see the Console.", r.Errors.Count) : ""));
            _statusKind = r.Errors.Count > 0 ? KawaiiStudioGUI.MessageKind.Warning : KawaiiStudioGUI.MessageKind.Success;
            Debug.Log("[Missing Script Remover] " + _status + "\n" + string.Join("\n", r.Files.Concat(r.Errors)));
        }
    }
}
