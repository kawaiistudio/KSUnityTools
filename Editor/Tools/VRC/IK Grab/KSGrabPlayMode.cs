#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using KawaiiStudio.VRC.ClothesSlide;
using static KawaiiStudio.VRC.IKGrab.KSGrabText;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>
    /// Press Play and the avatar can be taken, as after an upload: the same code builds it, on the avatar Play mode runs, which is thrown
    /// away when it stops. The mouse is a friend's hand in the Game view.
    /// </summary>
    [InitializeOnLoad]
    internal static class KSGrabPlayMode
    {
        internal const string Folder = KSGrabBuilder.Folder + "/Play";

        static KSGrabPlayMode()
        {
            KSIKGrab.Playing = Begin;
            EditorApplication.playModeStateChanged -= Changed;
            EditorApplication.playModeStateChanged += Changed;
        }

        private static void Changed(PlayModeStateChange now)
        {
            if (now == PlayModeStateChange.EnteredEditMode && AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }

        internal static void Begin(KSIKGrab s)
        {
            var descriptor = s.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (descriptor == null || !s.enabledOnUpload || !s.inPlayMode || !s.Any) return;
            var avatar = descriptor.gameObject;
            bool on = avatar.activeSelf;
            try
            {
                EditorUtility.DisplayProgressBar("IK Grab", Say("Building the handles..."), 0.4f);
                // its PhysBones and constraints start once they are complete
                avatar.SetActive(false);
                string noted = JsonUtility.ToJson(s);
                KSGrabAuto.Strip(avatar);
                var before = Fx(descriptor);
                var report = KSGrabUploadHook.Run(avatar, noted, Folder);
                foreach (string w in report.Warnings) Debug.LogWarning("[KS IK Grab] " + w);
                if (report.Handles.Count == 0) return;
                var play = avatar.AddComponent<KSGrabPlay>();
                play.Fx = Fx(descriptor);
                play.Before = descriptor.baseAnimationLayers.Concat(descriptor.specialAnimationLayers).Select(l => l.animatorController).Append(before).Where(c => c != null).ToArray();
                play.Elsewhere = () => Emulated(avatar);
                play.Pose = KSGrabBuilder.Pose;
                bool limbs = report.Handles.Any(h => h.Part.Kind != KSGrabPlan.Kind.Torso), torso = report.Handles.Any(h => h.Part.Kind == KSGrabPlan.Kind.Torso);
                play.Switches = KSGrabBuilder.Switches(limbs, torso).Select(x => x.parameter).ToArray();
                play.Labels = KSGrabBuilder.Switches(limbs, torso).Select(x => x.name).ToArray();
                foreach (var h in report.Handles) play.Places.Add(new KSGrabPlay.Place { Label = Say(h.Part.Title), Bone = h.Bone, On = h.On, Offset = h.Offset });
                play.Texts = new[] { "Take a purple ball with the left mouse button and pull, as a friend would.", "Right mouse button: turn. Wheel: closer. Middle: move.",
                    "Gesture Manager plays this avatar: the switches are in its menu.", "Another controller plays on this avatar.", "Use IK Grab" }.Select(x => Say(x)).ToArray();
                // Clothes Slide already plays this avatar: it goes on, with the controller that has both
                var slide = avatar.GetComponent<KSSlidePlay>();
                if (slide != null) { slide.Before = slide.Before.Append(slide.Fx).ToArray(); slide.Fx = play.Fx; }
            }
            catch (Exception e) { Debug.LogError("[KS IK Grab] " + Say("The handles could not be built for Play mode.") + "\n" + e); }
            finally { avatar.SetActive(on); EditorUtility.ClearProgressBar(); }
        }

        private static RuntimeAnimatorController Fx(VRCAvatarDescriptor d) =>
            (d.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]).FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController;

        // Gesture Manager and Av3Emulator play the avatar better than this
        private static FieldInfo _controlled;
        private static bool _searched;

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
