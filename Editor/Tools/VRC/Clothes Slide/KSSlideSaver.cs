#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// "Create the .anim files": what the upload builds, kept in the project instead. It makes a ready copy of the avatar with
    /// one .anim per arm or leg, the handles to grab, the controller and the menu, all in a folder of their own. The avatar it
    /// comes from is not changed, and neither is any of its files.
    /// </summary>
    internal static class KSSlideSaver
    {
        internal const string Folder = "Assets/Kawaii Studio/Clothes Slide";

        internal sealed class Result { public GameObject Copy; public string Folder; public List<AnimationClip> Clips; public KSSlideReport Report; }

        internal static Result Save(GameObject avatar, KSClothesSlide settings)
        {
            var mark = avatar.GetComponent<AntiRip.KSAntiRipMark>();
            if (mark != null && mark.enabled_) throw new InvalidOperationException(Say("KS Anti-Rip is on for this avatar, and the two do not work together yet."));
            KawaiiStudioPaths.EnsureFolder(Folder);
            // a new folder each time: .anim files that were edited are never written over
            string folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(Folder, Safe(avatar.name)));
            GameObject copy = null;
            KSClothesSlide inCopy = null;
            bool done = false;
            try
            {
                copy = UnityEngine.Object.Instantiate(avatar, avatar.transform.parent);
                copy.name = avatar.name + " (Clothes Slide)";
                copy.transform.SetPositionAndRotation(avatar.transform.position, avatar.transform.rotation);
                copy.SetActive(true);
                var c = copy.GetComponent<KSClothesSlide>();
                var lost = new List<string>();
                inCopy = KSSlideStash.Rebuild(copy, KSSlideStash.Note(copy, c).Json, lost);
                var folds = KSSlideFolds.Surfaces(copy);
                var had = inCopy.garments.Select(g => g.renderer).Distinct().ToDictionary(r => r, r => r.sharedMesh.vertexCount);
                UnityEngine.Object.DestroyImmediate(c);

                var report = KSSlideBuilder.Apply(copy, inCopy, o => AssetDatabase.CreateAsset(o, Free(folder, o.name, ".asset")), folder);
                if (report.Items.Count == 0) throw new InvalidOperationException(Say("no garment can slide. {0}", string.Join(" ", report.Warnings)));

                var saved = copy.AddComponent<KSSlideSaved>();
                saved.folder = folder;
                saved.clips = Clips(copy, folder);
                foreach (var item in report.Items) saved.garments.Add(new KSSlideSaved.Garment { renderer = item.Renderer, worn = had[item.Renderer] });
                Creases(copy, folds);

                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAssetAndConnect(copy, Free(folder, copy.name, ".prefab"), InteractionMode.AutomatedAction);
                Undo.RegisterCreatedObjectUndo(copy, "Clothes Slide .anim");
                Undo.RecordObject(avatar, "Clothes Slide .anim");
                avatar.SetActive(false);
                done = true;
                return new Result { Copy = copy, Folder = folder, Clips = saved.clips, Report = report };
            }
            finally
            {
                if (inCopy != null) UnityEngine.Object.DestroyImmediate(inCopy.gameObject);
                if (!done) { if (copy != null) UnityEngine.Object.DestroyImmediate(copy); AssetDatabase.DeleteAsset(folder); }
            }
        }

        /// <summary>The clips of the new layers, out of the controller's file: .anim files anyone can open, edit or use elsewhere.</summary>
        private static List<AnimationClip> Clips(GameObject copy, string folder)
        {
            var slides = new List<AnimationClip>();
            var fx = (AnimatorController)copy.GetComponent<VRCAvatarDescriptor>().baseAnimationLayers.First(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;
            foreach (var layer in fx.layers.Where(l => l.name.StartsWith("KS Slide ", StringComparison.Ordinal)))
                foreach (var state in layer.stateMachine.states)
                {
                    if (!(state.state.motion is AnimationClip clip) || AssetDatabase.GetAssetPath(clip) != AssetDatabase.GetAssetPath(fx)) continue;
                    bool skin = layer.name.StartsWith("KS Slide Skin ", StringComparison.Ordinal);
                    string name = layer.name.Substring("KS Slide ".Length) + (skin ? state.state.name == "bare" ? " shown" : " covered" : state.state.name == "slide" ? " slide" : " switched off");
                    AssetDatabase.RemoveObjectFromAsset(clip);
                    clip.hideFlags = HideFlags.None;
                    AssetDatabase.CreateAsset(clip, Free(folder, name, ".anim"));
                    state.state.motion = clip;
                    EditorUtility.SetDirty(state.state);
                    if (!skin && state.state.name == "slide") slides.Add(clip);
                }
            EditorUtility.SetDirty(fx);
            return slides;
        }

        /// <summary>Clothes Folds is added at each upload: on the copy, these garments are in its own list.</summary>
        private static void Creases(GameObject copy, List<KSTouchFolds.Surface> folds)
        {
            if (folds.Count == 0) return;
            var c = copy.GetComponent<KSTouchFolds>();
            if (c == null) { c = copy.AddComponent<KSTouchFolds>(); c.skin = false; c.clothes = true; }
            else if (!c.clothes) { foreach (var s in c.surfaces) if (s != null) s.folds = false; c.clothes = true; }
            foreach (var f in folds)
            {
                var mine = c.surfaces.FirstOrDefault(s => s != null && s.renderer == f.renderer && s.slot == f.slot);
                if (mine == null) c.surfaces.Add(f);
                else if (!mine.folds) { mine.folds = true; mine.fabric = f.fabric; }
            }
        }

        private static string Free(string folder, string name, string extension) => AssetDatabase.GenerateUniqueAssetPath(folder + "/" + Safe(name) + extension);

        private static string Safe(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var clean = new string(name.Select(c => bad.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray()).Trim(' ', '.');
            return clean.Length > 0 ? clean : "Avatar";
        }
    }
}
#endif
