#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// First in the upload: notes the settings and which material is where. The SDK strips the component early, and
    /// VRCFury, Modular Avatar and the optimizers may move, merge or copy what it points at before the hook below runs.
    /// </summary>
    internal sealed class KSTouchStash : IVRCSDKPreprocessAvatarCallback
    {
        internal sealed class Noted
        {
            public string Json;
            public bool Protected;
            /// <summary>The garments whose slide is saved on this avatar, and how many vertices they had without it.</summary>
            public List<(SkinnedMeshRenderer renderer, int worn)> Slid = new List<(SkinnedMeshRenderer, int)>();
            public List<(Renderer renderer, int slot, Material material, KSTouchFolds.Surface surface)> Surfaces = new List<(Renderer, int, Material, KSTouchFolds.Surface)>();
        }

        private static readonly Dictionary<int, Noted> Notes = new Dictionary<int, Noted>();
        public int callbackOrder => int.MinValue + 48;

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (avatarGameObject == null) return true;
            Notes.Remove(avatarGameObject.GetInstanceID());
            ClothesSlide.KSSlideAuto.Configure(ClothesSlide.KSSlideAuto.Of(avatarGameObject));
            var c = avatarGameObject.GetComponent<KSTouchFolds>();
            if (c != null && KSTouchFoldsWindow.HasNew(c)) KSTouchFoldsWindow.AddNew(c);        // clothes put on since the window was open
            var note = c != null && (c.skin || c.clothes) ? Note(c) : null;
            var sliding = ClothesSlide.KSSlideFolds.Surfaces(avatarGameObject);
            if (sliding.Count > 0) note = With(note, sliding);
            var saved = avatarGameObject.GetComponent<ClothesSlide.KSSlideSaved>();
            if (note != null && saved != null) note.Slid.AddRange(saved.garments.Where(g => g != null && g.renderer != null).Select(g => (g.renderer, g.worn)));
            if (note != null) Notes[avatarGameObject.GetInstanceID()] = note;
            return true;
        }

        /// <summary>The folds of the garments that slide, added to what the avatar asks for itself, or alone. A material that
        /// already folds keeps its own look.</summary>
        internal static Noted With(Noted note, List<KSTouchFolds.Surface> more)
        {
            if (note == null)
            {
                var holder = new GameObject("KS Folds settings") { hideFlags = HideFlags.HideAndDontSave };
                var c = holder.AddComponent<KSTouchFolds>();
                c.skin = false;
                note = new Noted { Json = JsonUtility.ToJson(c) };
                UnityEngine.Object.DestroyImmediate(holder);
            }
            foreach (var x in more)
            {
                var material = x.renderer.sharedMaterials[x.slot];
                int at = note.Surfaces.FindIndex(y => y.renderer == x.renderer && y.slot == x.slot);
                if (at < 0) note.Surfaces.Add((x.renderer, x.slot, material, x));
                else if (!note.Surfaces[at].surface.folds)
                    note.Surfaces[at] = (x.renderer, x.slot, material, new KSTouchFolds.Surface { renderer = x.renderer, slot = x.slot, material = material, touch = note.Surfaces[at].surface.touch, folds = true, fabric = x.fabric, custom = x.custom, mask = note.Surfaces[at].surface.mask });
            }
            return note;
        }

        internal static Noted Note(KSTouchFolds c)
        {
            var mark = c.GetComponent<AntiRip.KSAntiRipMark>();
            var n = new Noted { Json = JsonUtility.ToJson(c), Protected = mark != null && mark.enabled_ };
            foreach (var s in c.surfaces)
            {
                if (s == null || s.renderer == null) continue;
                var on = s.Only(c.skin, c.clothes);
                if (!on.touch && !on.folds) continue;
                var mats = s.renderer.sharedMaterials;
                if (s.slot < 0 || s.slot >= mats.Length || mats[s.slot] == null) continue;
                n.Surfaces.Add((s.renderer, s.slot, mats[s.slot], on));
            }
            return n;
        }

        internal static Noted Take(GameObject avatar)
        {
            if (!Notes.TryGetValue(avatar.GetInstanceID(), out var n)) return null;
            Notes.Remove(avatar.GetInstanceID());
            return n;
        }

        /// <summary>Where the chosen materials are now: same slot, else the same material anywhere, else a copy of it by name.</summary>
        internal static List<KSTouchBuilder.Part> Find(GameObject avatar, Noted noted, List<string> lost)
        {
            var parts = new List<KSTouchBuilder.Part>();
            var taken = new HashSet<(Renderer, int)>();
            var renderers = avatar.GetComponentsInChildren<Renderer>(true).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).ToList();
            void Add(Renderer r, int slot, KSTouchFolds.Surface s) { if (taken.Add((r, slot))) parts.Add(new KSTouchBuilder.Part { Renderer = r, Slot = slot, Surface = s }); }

            foreach (var n in noted.Surfaces)
            {
                bool found = false;
                if (n.renderer != null && n.renderer.transform.IsChildOf(avatar.transform))
                {
                    var mats = n.renderer.sharedMaterials;
                    if (n.slot < mats.Length && mats[n.slot] != null && Same(mats[n.slot], n.material)) { Add(n.renderer, n.slot, n.surface); found = true; }
                }
                if (found) continue;
                foreach (var r in renderers)
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) if (mats[i] != null && Same(mats[i], n.material)) { Add(r, i, n.surface); found = true; }
                }
                if (!found) lost.Add(n.material != null ? n.material.name : "a material");
            }
            return parts;
        }

        // the build tools name their copies after the original: "Skin", "Skin (Clone)", "Skin (VRCF 3)", "Skin_optimized"
        private static bool Same(Material now, Material then)
        {
            if (now == then) return true;
            if (then == null) return false;
            return now.name == then.name || (then.name.Length >= 3 && now.name.StartsWith(then.name, StringComparison.Ordinal) &&
                   !char.IsLetterOrDigit(now.name[then.name.Length]));
        }
    }

    /// <summary>
    /// Last but one: the avatar is finished (meshes merged, Poiyomi locked), and KS Anti-Rip, which closes the meshes and
    /// their shaders, comes right after.
    /// </summary>
    internal sealed class KSTouchUploadHook : IVRCSDKPreprocessAvatarCallback, IVRCSDKPostprocessAvatarCallback
    {
        internal const string BuildFolder = KSShaderPatcher.Folder + "/Upload";
        public int callbackOrder => int.MaxValue - 4096;

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (avatarGameObject == null) return true;
            var noted = KSTouchStash.Take(avatarGameObject);
            var left = avatarGameObject.GetComponent<KSTouchFolds>();
            if (left != null) UnityEngine.Object.DestroyImmediate(left);
            if (noted == null || noted.Surfaces.Count == 0) return true;
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 && EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows)
            {
                Debug.Log("[KS Touch & Folds] Phones and Quest only take VRChat's own shaders: this version is uploaded without the effects.");
                return true;
            }
            try
            {
                var report = Run(avatarGameObject, noted);
                Debug.Log(Summary(report));
                foreach (string w in report.Warnings) Debug.LogWarning("[KS Touch & Folds] " + w);
            }
            catch (Exception e)
            {
                // half of the effects would be a broken avatar: better no upload than that one
                Debug.LogError("[KS Touch & Folds] The effects could not be added, so this upload was stopped. Turn Touch & Folds off on the avatar to upload without them.\n" + e);
                return false;
            }
            return true;
        }

        internal static KSTouchReport Run(GameObject avatar, KSTouchStash.Noted noted, string folder = BuildFolder)
        {
            var holder = new GameObject("KS Touch settings") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var settings = holder.AddComponent<KSTouchFolds>();
                JsonUtility.FromJsonOverwrite(noted.Json, settings);
                var lost = new List<string>();
                var parts = KSTouchStash.Find(avatar, noted, lost);
                if (folder == BuildFolder) Clean();
                KawaiiStudioPaths.EnsureFolder(folder);
                string path = null;
                // KS Anti-Rip fetches its protection right after this step: here already, so the report can say what it will close
                if (noted.Protected) AntiRip.KSAntiRipModuleLoader.Ensure(out _);
                var report = KSTouchBuilder.Apply(avatar, settings, parts, o =>
                {
                    // the SDK saves the copy as a prefab: what is not in a file would be lost there
                    if (path == null) { path = AssetDatabase.GenerateUniqueAssetPath(folder + "/Touch & Folds.asset"); AssetDatabase.CreateAsset(o, path); }
                    else AssetDatabase.AddObjectToAsset(o, path);
                }, noted.Protected);
                foreach (var (slid, worn) in noted.Slid)
                    if (slid != null && slid.sharedMesh != null) { ClothesSlide.KSSlideGeometry.Quiet(slid.sharedMesh, worn); EditorUtility.SetDirty(slid.sharedMesh); }
                if (path != null) AssetDatabase.SaveAssets();
                foreach (string l in lost.Distinct()) report.Warnings.Add($"\"{l}\" is not on the avatar any more when it is uploaded: it has no effect.");
                return report;
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); }
        }

        internal static string Summary(KSTouchReport r) =>
            $"[KS Touch & Folds] {r.Surfaces} material(s), {r.Shaders.Count(s => s.Patched != null)} shader(s), {r.Contacts} contact(s).\n" +
            string.Join("\n", r.Shaders.Select(s => (s.Patched != null ? "OK  " : "--  ") + s.Original.name + (s.Problem.Length > 0 ? ": " + s.Problem : "") + "\n      " + string.Join("\n      ", s.Passes)));

        private static void Clean() { if (AssetDatabase.IsValidFolder(BuildFolder)) AssetDatabase.DeleteAsset(BuildFolder); }

        public void OnPostprocessAvatar() { if (!Application.isPlaying) Clean(); }
    }
}
#endif
