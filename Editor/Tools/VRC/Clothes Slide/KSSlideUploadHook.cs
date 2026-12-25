#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// First in the upload: notes the Clothes Slide settings before the SDK strips the component and before other tools move
    /// things around. The renderers are kept by their path under the avatar.
    /// </summary>
    internal sealed class KSSlideStash : IVRCSDKPreprocessAvatarCallback
    {
        internal sealed class Noted { public string Json; public bool Protected; }
        private static readonly Dictionary<int, Noted> Notes = new Dictionary<int, Noted>();
        public int callbackOrder => int.MinValue + 49;

        public bool OnPreprocessAvatar(GameObject avatar)
        {
            if (avatar == null) return true;
            Notes.Remove(avatar.GetInstanceID());
            var c = avatar.GetComponent<KSClothesSlide>();
            if (c != null && c.enabledOnUpload && c.garments.Any(g => g != null && g.renderer != null))
                Notes[avatar.GetInstanceID()] = Note(avatar, c);
            return true;
        }

        internal static Noted Note(GameObject avatar, KSClothesSlide c)
        {
            var mark = avatar.GetComponent<AntiRip.KSAntiRipMark>();
            var noted = new Noted { Protected = mark != null && mark.enabled_ };
            var saved = new Saved { addMenu = c.addMenu, body = c.body != null ? KSSlideBuilder.Path(c.body.transform, avatar.transform) : null };
            foreach (var g in c.garments)
            {
                if (g == null || g.renderer == null) continue;
                string path = KSSlideBuilder.Path(g.renderer.transform, avatar.transform);
                saved.garments.Add(new SavedGarment { renderer = path, piece = g.piece, limb = (int)g.limb, steps = g.steps, distance = g.distance, bunching = g.bunching, gap = g.gap, staysInPlace = g.staysInPlace, others = g.others, folds = g.folds, fabric = (int)g.fabric, name = g.name });
            }
            noted.Json = JsonUtility.ToJson(saved);
            return noted;
        }

        internal static Noted Take(GameObject avatar)
        {
            if (!Notes.TryGetValue(avatar.GetInstanceID(), out var n)) return null;
            Notes.Remove(avatar.GetInstanceID());
            return n;
        }

        [Serializable] private sealed class Saved { public bool addMenu; public string body; public List<SavedGarment> garments = new List<SavedGarment>(); }
        [Serializable] private sealed class SavedGarment { public string renderer; public int limb, steps, piece = -1; public float distance, bunching, gap; public bool staysInPlace, others, folds; public int fabric; public string name; }

        internal static KSClothesSlide Rebuild(GameObject avatar, string json, List<string> lost)
        {
            var saved = JsonUtility.FromJson<Saved>(json);
            var holder = new GameObject("KS Slide settings") { hideFlags = HideFlags.HideAndDontSave };
            var c = holder.AddComponent<KSClothesSlide>();
            c.addMenu = saved.addMenu;
            c.body = Find(avatar, saved.body);
            foreach (var g in saved.garments)
            {
                var r = Find(avatar, g.renderer);
                if (r == null) { lost.Add(g.renderer); continue; }
                c.garments.Add(new KSClothesSlide.Garment { renderer = r, piece = g.piece, limb = (KSClothesSlide.Limb)g.limb, steps = g.steps, distance = g.distance, bunching = g.bunching, gap = g.gap, staysInPlace = g.staysInPlace, others = g.others, folds = g.folds, fabric = (TouchFolds.KSTouchFolds.Fabric)g.fabric, name = g.name });
            }
            return c;
        }

        private static SkinnedMeshRenderer Find(GameObject avatar, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var t = avatar.transform.Find(path);
            return t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
        }
    }

    /// <summary>Just after Touch &amp; Folds, at the end of the upload: the avatar is finished, and the slide is built on it.</summary>
    internal sealed class KSSlideUploadHook : IVRCSDKPreprocessAvatarCallback, IVRCSDKPostprocessAvatarCallback
    {
        internal const string BuildFolder = KSSlideBuilder.Folder + "/Upload";
        public int callbackOrder => int.MaxValue - 4095;

        public bool OnPreprocessAvatar(GameObject avatar)
        {
            if (avatar == null) return true;
            var noted = KSSlideStash.Take(avatar);
            var left = avatar.GetComponent<KSClothesSlide>();
            if (left != null) UnityEngine.Object.DestroyImmediate(left);
            if (noted == null) return true;
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 && EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows)
            {
                Debug.Log("[KS Clothes Slide] This version is for phones or Quest: it is uploaded without the slide.");
                return true;
            }
            // Anti-Rip closes the meshes that are on the renderers: the other step meshes would not match their material
            if (noted.Protected)
            {
                Debug.LogWarning("[KS Clothes Slide] KS Anti-Rip is on for this avatar, and the two do not work together yet: it is uploaded protected, without the slide.");
                return true;
            }
            try
            {
                var report = Run(avatar, noted);
                Debug.Log($"[KS Clothes Slide] {report.Items.Count} garment(s), {report.Bands} guide bone(s).\n" + string.Join("\n", report.Built));
                foreach (string w in report.Warnings) Debug.LogWarning("[KS Clothes Slide] " + w);
            }
            catch (Exception e)
            {
                Debug.LogError("[KS Clothes Slide] The slide could not be built, so this upload was stopped. Turn Clothes Slide off on the avatar to upload without it.\n" + e);
                return false;
            }
            return true;
        }

        internal static KSSlideReport Run(GameObject avatar, KSSlideStash.Noted noted)
        {
            var lost = new List<string>();
            var settings = KSSlideStash.Rebuild(avatar, noted.Json, lost);
            try
            {
                Clean();
                KawaiiStudioPaths.EnsureFolder(BuildFolder);
                string path = null;
                var report = KSSlideBuilder.Apply(avatar, settings, o =>
                {
                    // the SDK saves the copy as a prefab: what is not in a file would be lost there
                    if (o == null) return;
                    if (path == null) { path = AssetDatabase.GenerateUniqueAssetPath(BuildFolder + "/Clothes Slide.asset"); AssetDatabase.CreateAsset(o, path); }
                    else AssetDatabase.AddObjectToAsset(o, path);
                }, BuildFolder);
                AssetDatabase.SaveAssets();
                foreach (string l in lost) report.Warnings.Add(Say("\"{0}\" is not on the avatar any more when it is uploaded (another tool moved or merged it): it does not slide.", l));
                return report;
            }
            finally { UnityEngine.Object.DestroyImmediate(settings.gameObject); }
        }

        private static void Clean() { if (AssetDatabase.IsValidFolder(BuildFolder)) AssetDatabase.DeleteAsset(BuildFolder); }
        public void OnPostprocessAvatar() { if (!Application.isPlaying) Clean(); }
    }
}
#endif
