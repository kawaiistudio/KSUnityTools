#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using KawaiiStudio.VRC.TouchFolds;
using static KawaiiStudio.VRC.ClothesSlide.KSSlideText;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// Press Play and the avatar has its slide, as after an upload: the same code builds it, on the avatar Play mode runs, which is
    /// thrown away when it stops. Garments are grabbed with the mouse in the Game view, by VRChat's own PhysBones, or moved with sliders.
    /// </summary>
    [InitializeOnLoad]
    internal static class KSSlidePlayMode
    {
        internal const string Folder = KSSlideBuilder.Folder + "/Play";

        static KSSlidePlayMode()
        {
            KSClothesSlide.Playing = Begin;
            EditorApplication.playModeStateChanged -= Changed;
            EditorApplication.playModeStateChanged += Changed;
        }

        private static void Changed(PlayModeStateChange now)
        {
            if (now == PlayModeStateChange.EnteredEditMode && AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }

        internal static void Begin(KSClothesSlide s)
        {
            var descriptor = s.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (descriptor == null || !s.enabledOnUpload || !s.inPlayMode) return;
            var avatar = descriptor.gameObject;
            bool on = avatar.activeSelf;
            try
            {
                KSSlideAuto.Configure(s);
                if (!s.garments.Any(g => g != null && g.renderer != null)) return;
                var noted = KSSlideStash.Note(avatar, s);
                if (noted.Protected) { Debug.LogWarning("[KS Clothes Slide] " + Say("KS Anti-Rip is on: the two do not work together yet, so this avatar would be uploaded without the slide.")); return; }
                EditorUtility.DisplayProgressBar("Clothes Slide", Say("Building the slide..."), 0.4f);
                // its PhysBones and constraints start once they are complete
                avatar.SetActive(false);
                var folds = KSSlideFolds.Surfaces(avatar);
                KSSlideAuto.Strip(avatar);
                if (folds.Count > 0)
                {
                    // Skin Touch is not built here: a whole avatar takes minutes
                    try { KSTouchUploadHook.Run(avatar, KSTouchStash.With(null, folds), Folder); }
                    catch (Exception e) { Debug.LogWarning("[KS Clothes Slide] " + e.Message); }
                }
                var before = Fx(descriptor);
                var report = KSSlideUploadHook.Run(avatar, noted, Folder);
                foreach (string w in report.Warnings) Debug.LogWarning("[KS Clothes Slide] " + w);
                if (report.Items.Count == 0) return;
                var play = avatar.AddComponent<KSSlidePlay>();
                play.Fx = Fx(descriptor);
                play.Before = descriptor.baseAnimationLayers.Concat(descriptor.specialAnimationLayers).Select(l => l.animatorController).Append(before).Where(c => c != null).ToArray();
                play.Elsewhere = () => Emulated(avatar);
                play.ReadThere = name => ReadThere(avatar, name);
                play.WriteThere = (name, value) => WriteThere(avatar, name, value);
                play.All = KSSlideBuilder.All; play.Reset = KSSlideBuilder.Reset; play.HasMenu = noted.Json.Contains("\"addMenu\":true");
                foreach (var side in report.Items.SelectMany(x => x.Sides))
                    play.Rows.Add(new KSSlidePlay.Row { Label = KSSlideBuilder.MenuName(side, report.Items.SelectMany(x => x.Sides).Count(x => x.Garment == side.Garment) > 1), Value = side.Value, At = side.At, On = side.Switch, Bone = side.Handle, Ball = side.Handle.transform.GetChild(0) });
                play.Texts = new[] { "Grab a purple ball with the left mouse button and pull.", "Right mouse button: turn. Wheel: closer. Middle: move.", "RESET", "Everything on/off", "Arms down", "Elbows",
                    "Gesture Manager plays this avatar: the sliders are in its menu.", "Another controller plays on this avatar.", "Use Clothes Slide" }.Select(x => Say(x)).ToArray();
            }
            catch (Exception e) { Debug.LogError("[KS Clothes Slide] " + Say("The slide could not be built for Play mode.") + "\n" + e); }
            finally { avatar.SetActive(on); EditorUtility.ClearProgressBar(); }
        }

        private static RuntimeAnimatorController Fx(VRCAvatarDescriptor d) =>
            (d.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]).FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;

        // ------------------------------------------------------------------ Gesture Manager and Av3Emulator play the avatar better than this

        private static FieldInfo _controlled;
        private static bool _searched;

        // Gesture Manager's own parameters: a slider of the panel is the same as the one in its menu
        private static (object module, object parameter) There(GameObject avatar, string name)
        {
            var module = (_controlled?.GetValue(null) as IDictionary)?[avatar];
            var all = module?.GetType().GetField("Params", BindingFlags.Public | BindingFlags.Instance)?.GetValue(module) as IDictionary;
            return (module, all?[name]);
        }

        private static float? ReadThere(GameObject avatar, string name)
        {
            var (_, p) = There(avatar, name);
            return p?.GetType().GetMethod("FloatValue", Type.EmptyTypes)?.Invoke(p, null) as float?;
        }

        private static void WriteThere(GameObject avatar, string name, float value)
        {
            var (module, p) = There(avatar, name);
            var set = p?.GetType().GetMethods().FirstOrDefault(m => m.Name == "Set" && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == typeof(float));
            set?.Invoke(p, new[] { module, value, null });
        }

        private static bool Emulated(GameObject avatar)
        {
            if (!_searched)
            {
                _searched = true;
                _controlled = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("BlackStartX.GestureManager.GestureManager")).FirstOrDefault(t => t != null)?.GetField("ControlledAvatars", BindingFlags.Public | BindingFlags.Static);
            }
            return (_controlled?.GetValue(null) as IDictionary)?.Contains(avatar) == true || avatar.GetComponent("LyumaAv3Runtime") != null;
        }
    }
}
#endif
