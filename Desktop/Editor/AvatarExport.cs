using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using static KawaiiStudio.Desktop.DeskText;

namespace KawaiiStudio.Desktop
{
    /// <summary>An avatar of the open project becomes one file (.ksavatar) with its own shaders. Works on a copy: the scene, the
    /// prefab and the project stay as they are. Tools that build an avatar at upload (VRCFury, Modular Avatar and others) run on
    /// the copy the way they do for VRChat; tools that lock an avatar for upload do not.</summary>
    public static class AvatarExport
    {
        const string TempFolder = "Assets/_KawaiiDeskExport";
        static readonly string[] Locks = { "crypt", "protec", "obfus", "antirip", "anti-rip", "shellprotector", "scrambl" };

        // ------------------------------------------------------------------------------------------ which one
        /// <summary>The avatar this object belongs to: the highest humanoid Animator above it, or the only one below it.</summary>
        public static GameObject AvatarOf(GameObject go)
        {
            if (go == null) return null; GameObject best = null; for (var t = go.transform; t != null; t = t.parent) { var a = t.GetComponent<Animator>(); if (a != null && (a.isHuman || Descriptor(t.gameObject) != null)) best = t.gameObject; } if (best != null) return best;
            var below = go.GetComponentsInChildren<Animator>(true).Where(a => a.isHuman).ToArray(); return below.Length == 1 ? below[0].gameObject : null;
        }
        static Component Descriptor(GameObject go) => go.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "VRCAvatarDescriptor");
        /// <summary>The first avatar of the open scenes that can be exported.</summary>
        public static GameObject InScene()
        {
            var all = new List<Animator>(); for (int i = 0; i < SceneManager.sceneCount; i++) { var s = SceneManager.GetSceneAt(i); if (s.isLoaded) foreach (var r in s.GetRootGameObjects()) all.AddRange(r.GetComponentsInChildren<Animator>(false)); }
            var human = all.Where(a => a.isHuman).ToArray(); var a1 = human.FirstOrDefault(a => Descriptor(a.gameObject) != null) ?? human.FirstOrDefault(); return a1 != null ? AvatarOf(a1.gameObject) : null;
        }

        // ------------------------------------------------------------------------------------------ is it fine
        /// <summary>Things that make an export impossible, in words a creator can act on.</summary>
        public static List<string> Problems(GameObject go)
        {
            var l = new List<string>(); if (go == null) { l.Add(T("Choose your avatar: click it in the scene, or drag its prefab here.")); return l; }
            if (EditorApplication.isPlayingOrWillChangePlaymode) l.Add(T("Leave Play mode first."));
            if (!Application.unityVersion.StartsWith("2022.3.")) l.Add(F("This project uses Unity {0}. The desktop player reads avatars made with Unity 2022.3 (the version VRChat uses).", Application.unityVersion));
            if (GraphicsSettings.currentRenderPipeline != null) l.Add(F("This project uses {0}. The desktop player draws with Unity's Built-in pipeline: open the avatar in a Built-in project, like a VRChat one.", GraphicsSettings.currentRenderPipeline.GetType().Name.Replace("RenderPipelineAsset", "")));
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64)) l.Add(T("Unity's Windows build support is not installed. Add it in Unity Hub (Installs, Add modules)."));
            else if (!PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64) && !PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64).Contains(GraphicsDeviceType.Direct3D11)) l.Add(T("Direct3D11 is switched off in Project Settings, Player, Graphics APIs for Windows. Add it to the list."));
            if (EditorUtility.scriptCompilationFailed) l.Add(T("There are script errors in this project (see the Console). Unity cannot build until they are gone."));
            var a = go.GetComponent<Animator>(); if (a == null) l.Add(F("\"{0}\" has no Animator. Choose the top object of the avatar.", go.name));
            else if (a.avatar == null) l.Add(F("The Animator of \"{0}\" has no Avatar. Select the model file, open the Rig tab, set Animation Type to Humanoid and press Apply.", go.name));
            else if (!a.avatar.isHuman || !a.avatar.isValid) l.Add(T("The model is not set up as a human. Select the model file, open the Rig tab, set Animation Type to Humanoid and press Apply."));
            if (go.GetComponentsInChildren<Renderer>(true).Length == 0) l.Add(T("There is nothing to see on this avatar: no mesh was found.")); return l;
        }
        public enum About { Shaders, Meshes, Weight, Colours, Platform }
        public struct Remark { public About What; public string Text; public Remark(About what, string text) { What = what; Text = text; } }
        /// <summary>Things that will work, but not look as expected.</summary>
        public static List<Remark> Remarks(GameObject go)
        {
            var l = new List<Remark>(); if (go == null) return l; var bad = new HashSet<string>(); long tris = 0, tex = 0; var seen = new HashSet<Texture>(); bool empty = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (EditorOnly(r.transform)) continue; var mesh = r is SkinnedMeshRenderer k ? k.sharedMesh : (r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null); if (mesh != null) for (int i = 0; i < mesh.subMeshCount; i++) tris += mesh.GetIndexCount(i) / 3; else if (r is SkinnedMeshRenderer) empty = true;
                foreach (var m in r.sharedMaterials) { if (m == null) continue; if (m.shader == null || m.shader.name.Contains("InternalErrorShader") || m.shader.name.StartsWith("Universal Render Pipeline") || m.shader.name.StartsWith("HDRP") || ShaderUtil.ShaderHasError(m.shader)) bad.Add(m.name); foreach (int id in m.GetTexturePropertyNameIDs()) { var t = m.GetTexture(id); if (t != null && seen.Add(t)) tex += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t); } }
            }
            var target = EditorUserBuildSettings.activeBuildTarget; if (target == BuildTarget.Android || target == BuildTarget.iOS) l.Add(new Remark(About.Platform, F("This project is set to {0}: its tools build the light version of an avatar. For the full one, switch to Windows in File, Build Settings.", target)));
            if (bad.Count > 0) l.Add(new Remark(About.Shaders, F("The shader of these materials is missing or does not work here, they would be pink: {0}. Install the shader (lilToon, Poiyomi...) in this project first.", List(bad, 8)))); if (empty) l.Add(new Remark(About.Meshes, T("Some meshes are missing.")));
            if (tris > 400000) l.Add(new Remark(About.Weight, F("This avatar has {0} 000 triangles. It works, but it asks a lot from a small computer.", tris / 1000))); if (tex > 700L << 20) l.Add(new Remark(About.Weight, F("Its textures take {0} MB of graphics memory. Smaller textures load faster.", tex >> 20)));
            if (PlayerSettings.colorSpace == ColorSpace.Gamma) l.Add(new Remark(About.Colours, T("This project works in Gamma colour space. The player uses Linear: colours may look different."))); return l;
        }
        static bool EditorOnly(Transform t) { for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true; return false; }

        // ------------------------------------------------------------------------------------------ the export
        public static bool Export(GameObject avatar, string file, List<string> notes, out string error)
        {
            var wrong = Problems(avatar); if (wrong.Count > 0) { error = string.Join("\n", wrong); return false; } error = null; GameObject copy = null; List<object> tools = null; var home = new Scene(); var clean = Clean(); string made = Path.Combine("Temp", "KawaiiDeskExport"), inside = Guid.NewGuid().ToString("N") + ".ksavatar"; // its own name each time: Unity opens no two bundles of the same inner name, and the player swaps one avatar for the next
            try
            {
                Show(T("Copying the avatar"), 0.05f); copy = UnityEngine.Object.Instantiate(avatar); copy.name = avatar.name; copy.SetActive(true); copy.transform.SetParent(null); home = copy.scene; copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); DeskCheck.Apply(avatar, copy, notes); foreach (var mark in Marks(copy)) UnityEngine.Object.DestroyImmediate(mark);   // not locked here: the tools that hold back for a lock need not
                Show(T("Building its parts"), 0.15f); tools = Tools(avatar, notes); if (!Run(tools, copy, out error)) return false; if (copy == null) { error = T("A tool of this project removed the copy of the avatar while building it."); return false; }
                Show(T("Cleaning up"), 0.35f); Strip(copy, notes); var an = copy.GetComponent<Animator>(); if (an == null || !an.isHuman) { error = T("After its tools ran, the avatar has no human skeleton any more. Look at the Console for messages of those tools."); return false; }
                if (AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.DeleteAsset(TempFolder); AssetDatabase.CreateFolder("Assets", TempFolder.Substring(7)); string safe = FileName(Path.GetFileNameWithoutExtension(file)), prefab = TempFolder + "/" + safe + ".prefab"; Keep(copy, notes);
                PrefabUtility.SaveAsPrefabAsset(copy, prefab, out bool ok); if (!ok) { error = T("Unity could not save a copy of the avatar. Look at the Console."); return false; }
                Show(T("Packing meshes, textures and shaders (the first time takes a few minutes)"), 0.45f); if (Directory.Exists(made)) Directory.Delete(made, true); Directory.CreateDirectory(made);
                var set = BuildPipeline.BuildAssetBundles(made, new[] { new AssetBundleBuild { assetBundleName = inside, assetNames = new[] { prefab } } }, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                string built = Path.Combine(made, inside); if (set == null || !File.Exists(built)) { error = T("Unity could not pack the avatar. The red messages in the Console say why (often a script of the project that does not compile for Windows)."); return false; }
                Show(T("Checking the file"), 0.93f); if (!Check(built, notes, out error)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))); string half = file + ".new"; try { File.Copy(built, half, true); } catch { Forget(half); throw; } Swap(half, file); notes.Add(F("Size: {0} MB.", (new FileInfo(file).Length / 1048576f).ToString("0.0"))); return true;
            }
            catch (Exception e) { Debug.LogException(e); error = F("The export stopped: {0}", e.Message); return false; }
            finally
            {
                EditorUtility.ClearProgressBar(); if (tools != null) After(tools); if (copy != null) UnityEngine.Object.DestroyImmediate(copy); if (AssetDatabase.IsValidFolder(TempFolder)) AssetDatabase.DeleteAsset(TempFolder); try { if (Directory.Exists(made)) Directory.Delete(made, true); } catch (Exception) { }
                if (clean.Contains(home)) Settle(home);
            }
        }
        /// <summary>The half-written file takes the place of the old one, or goes.</summary>
        internal static void Swap(string half, string file) { try { if (File.Exists(file)) File.Delete(file); File.Move(half, file); } catch { if (File.Exists(file)) Forget(half); throw; } }
        internal static void Forget(string file) { try { File.Delete(file); } catch (Exception) { } }
        static List<Scene> Clean() { var l = new List<Scene>(); for (int i = 0; i < SceneManager.sceneCount; i++) { var s = SceneManager.GetSceneAt(i); if (s.isLoaded && !s.isDirty) l.Add(s); } return l; }
        /// <summary>The copy stood in the open scene, and a tool may have marked that scene as changed. The copy is gone and nothing else was touched: a scene that had nothing to save still has nothing to save.</summary>
        static void Settle(Scene s)
        {
            if (!s.isLoaded || !s.isDirty) return; try { var m = typeof(UnityEditor.SceneManagement.EditorSceneManager).GetMethod("ClearSceneDirtiness", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Scene) }, null); if (m != null) m.Invoke(null, new object[] { s }); } catch (Exception e) { Debug.LogWarning("[Kawaii Studio] the scene may ask to be saved: " + e.Message); }
        }
        static Component[] Marks(GameObject avatar) { return avatar.GetComponentsInChildren<Component>(true).Where(c => c != null && c.GetType().Name == "KSAntiRipMark").ToArray(); }
        static void Show(string what, float at) { if (!Application.isBatchMode) EditorUtility.DisplayProgressBar("Kawaii Studio", what, at); }
        public static string FileName(string s) { foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, ' '); s = s.Replace("(Clone)", "").Trim(' ', '.'); return s.Length == 0 ? "Avatar" : s.Length > 60 ? s.Substring(0, 60).Trim() : s; }

        // ------------------------------------------------------------------------------------------ the project's own building tools
        static Type Find(string name) { foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { var t = a.GetType(name, false); if (t != null) return t; } return null; }
        static IEnumerable<Type> ToolTypes(Type type) { return TypeCache.GetTypesDerivedFrom(type).Where(t => !t.IsAbstract && !t.IsInterface && !t.ContainsGenericParameters && t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null); }
        static bool Locks_(Type t) { string id = (t.FullName + " " + t.Assembly.GetName().Name).ToLowerInvariant(); return Locks.Any(id.Contains); }
        /// <summary>A tool by the name people know; null = a part of VRChat's own.</summary>
        static string NameOf(Type t)
        {
            string a = t.Assembly.GetName().Name, l = a.ToLowerInvariant(); if (l.StartsWith("vrc.") || l.StartsWith("vrcsdk") || l.StartsWith("vrccore")) return null;
            return l.Contains("vrcfury") ? "VRCFury" : l.Contains("modular-avatar") || l.Contains("modular_avatar") ? "Modular Avatar" : l.Contains("ndmf") ? "NDMF" : l.Contains("poi") || l.Contains("thry") ? "Poiyomi" : l.Contains("liltoon") ? "lilToon" : l.Contains("kawaiistudio") ? "KS Anti-Rip" : l.StartsWith("assembly-csharp") ? T("scripts of this project") : a;
        }
        static bool Ours(Type t) { return t.Assembly.GetName().Name.ToLowerInvariant().Contains("kawaiistudio"); }
        /// <summary>The project's tools: those that will run on this avatar, and those that lock and will not. KS Anti-Rip is told only for an avatar that uses it.</summary>
        public static void ToolNames(GameObject avatar, List<string> run, List<string> skip)
        {
            var type = Find("VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback"); if (type == null) return; bool marked = Marks(avatar).Length > 0;
            foreach (var t in ToolTypes(type)) { string n = NameOf(t); if (n == null) continue; var to = Locks_(t) ? Ours(t) && !marked ? null : skip : Ours(t) ? null : run; if (to != null && !to.Contains(n)) to.Add(n); }
        }
        static int Order(Type type, object o) { try { return (int)type.GetInterfaces().Concat(new[] { type }).Select(i => i.GetProperty("callbackOrder")).First(p => p != null).GetValue(o); } catch { return 0; } }
        static List<object> Tools(GameObject avatar, List<string> notes)
        {
            var l = new List<object>(); var type = Find("VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback"); if (type == null) return l; bool marked = Marks(avatar).Length > 0;
            foreach (var t in ToolTypes(type))
            {
                if (t.Namespace == "KawaiiStudio.VRC.IKGrab") continue; // friends' hands: there are none on a desktop
                if (Locks_(t)) { if (Ours(t) && !marked) continue; string say = Capital(F("{0} did not run: this file is for your own desktop, so it is not locked. Do not share it if you lock your uploads.", NameOf(t) ?? t.Name)); if (!notes.Contains(say)) notes.Add(say); continue; }
                try { l.Add(Activator.CreateInstance(t, true)); } catch (Exception e) { Debug.LogException(e); }
            }
            return l.OrderBy(o => Order(type, o)).ToList();
        }
        static bool Run(List<object> tools, GameObject copy, out string error)
        {
            error = null; var m = Find("VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPreprocessAvatarCallback")?.GetMethod("OnPreprocessAvatar"); if (m == null) return true;
            foreach (var t in tools)
            {
                bool ok; try { ok = (bool)m.Invoke(t, new object[] { copy }); } catch (TargetInvocationException e) { Debug.LogException(e.InnerException ?? e); ok = false; }
                if (!ok) { error = F("{0} could not build this avatar. It would stop an upload to VRChat too: look at the Console for its message.", t.GetType().Assembly.GetName().Name + " (" + t.GetType().Name + ")"); return false; } if (copy == null) return true;
            }
            return true;
        }
        /// <summary>What the tools clean up after an upload. Some do it in a class of its own (NDMF), so all of them are asked, like VRChat's SDK does.</summary>
        static void After(List<object> tools)
        {
            var type = Find("VRC.SDKBase.Editor.BuildPipeline.IVRCSDKPostprocessAvatarCallback"); var m = type?.GetMethod("OnPostprocessAvatar"); if (m == null) return; var all = tools.Where(type.IsInstanceOfType).ToList();
            foreach (var t in ToolTypes(type)) if (!Locks_(t) && all.All(o => o.GetType() != t)) try { all.Add(Activator.CreateInstance(t, true)); } catch (Exception e) { Debug.LogException(e); }
            foreach (var t in all.OrderBy(o => Order(type, o))) try { m.Invoke(t, null); } catch (Exception e) { Debug.LogException(e); }
        }

        /// <summary>Nothing of the editor and no program goes into the file: only what Unity and the avatar parts of VRChat know.</summary>
        static void Strip(GameObject copy, List<string> notes)
        {
            foreach (var t in copy.GetComponentsInChildren<Transform>(true)) if (t != null && t != copy.transform && t.CompareTag("EditorOnly")) UnityEngine.Object.DestroyImmediate(t.gameObject);
            int lost = 0; foreach (var t in copy.GetComponentsInChildren<Transform>(true)) lost += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject); if (lost > 0) notes.Add(F("Components with a missing script, left out: {0}.", lost));
            var gone = new HashSet<string>(); for (int pass = 0; pass < 3; pass++) foreach (var c in copy.GetComponentsInChildren<MonoBehaviour>(true)) { if (c == null) continue; string a = c.GetType().Assembly.GetName().Name, n = c.GetType().Name; if (a.StartsWith("VRC") || a.StartsWith("UnityEngine") || a.StartsWith("Unity.") || n.StartsWith("DynamicBone")) continue; UnityEngine.Object.DestroyImmediate(c); if (c == null) gone.Add(n); }
            if (gone.Count > 0) notes.Add(F("Scripts are never part of the file. Left out: {0}.", List(gone, 10))); foreach (var c in copy.GetComponentsInChildren<Camera>(true)) c.enabled = false;
        }
        /// <summary>Meshes, materials and pictures that live only in the scene or in memory (made by a tool) would be lost in a prefab: copies
        /// of them become files next to it, and the avatar's copy uses those.</summary>
        static void Keep(GameObject copy, List<string> notes)
        {
            var done = new Dictionary<UnityEngine.Object, UnityEngine.Object>(); int n = 0;
            UnityEngine.Object Saved(UnityEngine.Object o)
            {
                if (done.TryGetValue(o, out var c)) return c; if (!(o is Mesh || o is Material || o is Texture2D || o is AnimationClip || o is Avatar || o is ScriptableObject)) return done[o] = o; string name = o.name;
                try { c = UnityEngine.Object.Instantiate(o); c.name = name; c.hideFlags = HideFlags.None; done[o] = c; if (!(c is Mesh || c is Texture2D || c is Avatar)) Follow(c); AssetDatabase.CreateAsset(c, TempFolder + "/part" + n++ + (c is Material ? ".mat" : c is AnimationClip ? ".anim" : ".asset")); return c; } catch (Exception e) { Debug.LogException(e); notes.Add(F("\"{0}\" exists only in memory and could not be kept.", name)); return done[o] = null; }
            }
            void Follow(UnityEngine.Object of)
            {
                var so = new SerializedObject(of); var p = so.GetIterator(); bool any = false; while (p.Next(true)) { if (p.propertyType != SerializedPropertyType.ObjectReference) continue; var o = p.objectReferenceValue; if (o == null || o is Component || o is GameObject || EditorUtility.IsPersistent(o)) continue; var c = Saved(o); if (c != o) { p.objectReferenceValue = c; any = true; } }
                if (any) so.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var c in copy.GetComponentsInChildren<Component>(true)) if (c != null && !(c is Transform)) Follow(c);
        }
        static bool Check(string file, List<string> notes, out string error)
        {
            error = null; AssetBundle b = null; try
            {
                b = AssetBundle.LoadFromFile(Path.GetFullPath(file)); var go = b != null ? b.LoadAllAssets<GameObject>().FirstOrDefault() : null; if (go == null) { error = T("The packed file could not be opened again. Try once more; if it stays, restart Unity."); return false; }
                var a = go.GetComponent<Animator>(); if (a == null || a.avatar == null || !a.avatar.isHuman) { error = T("The human skeleton was lost while packing. Reimport the model (right click, Reimport) and try again."); return false; }
                var pink = new HashSet<string>(); int n = 0; foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { n++; foreach (var m in r.sharedMaterials) if (m != null && (m.shader == null || !m.shader.isSupported)) pink.Add(m.name); } if (pink.Count > 0) notes.Add(F("These materials will be drawn with a plain shader: {0}.", List(pink, 8))); notes.Add(F("Meshes and effects packed: {0}.", n)); return true;
            }
            finally { if (b != null) b.Unload(true); }
        }
    }
}
