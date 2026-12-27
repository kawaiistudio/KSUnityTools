#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;
using static KawaiiStudio.VRC.IKGrab.KSGrabText;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>First in the upload: notes the settings and takes the prefab off the copy, before the SDK strips the component and leaves an empty object.</summary>
    internal sealed class KSGrabStash : IVRCSDKPreprocessAvatarCallback
    {
        private static readonly Dictionary<int, string> Notes = new Dictionary<int, string>();
        public int callbackOrder => int.MinValue + 50;

        public bool OnPreprocessAvatar(GameObject avatar)
        {
            if (avatar == null) return true;
            Notes.Remove(avatar.GetInstanceID());
            var s = KSGrabAuto.Of(avatar);
            if (s != null && s.enabledOnUpload && s.Any) Notes[avatar.GetInstanceID()] = JsonUtility.ToJson(s);
            KSGrabAuto.Strip(avatar);
            return true;
        }

        internal static string Take(GameObject avatar)
        {
            if (!Notes.TryGetValue(avatar.GetInstanceID(), out var n)) return null;
            Notes.Remove(avatar.GetInstanceID());
            return n;
        }
    }

    /// <summary>Just after Clothes Slide, at the end of the upload: the bones are where they will be, and the handles are built on them.</summary>
    internal sealed class KSGrabUploadHook : IVRCSDKPreprocessAvatarCallback, IVRCSDKPostprocessAvatarCallback
    {
        internal const string BuildFolder = KSGrabBuilder.Folder + "/Upload";
        public int callbackOrder => int.MaxValue - 4094;

        public bool OnPreprocessAvatar(GameObject avatar)
        {
            string noted = avatar != null ? KSGrabStash.Take(avatar) : null;
            if (noted == null) return true;
            if (!TouchFolds.KSScenePanel.OnPC)
            {
                Debug.Log("[KS IK Grab] This version is for phones or Quest: it is uploaded without IK Grab.");
                return true;
            }
            try
            {
                var report = Run(avatar, noted, BuildFolder);
                Debug.Log($"[KS IK Grab] {string.Join(", ", report.Handles.Select(h => h.Part.Title).Distinct())}: {report.Handles.Count} PhysBones, {report.Constraints} constraints" + (report.Menu ? $", {report.ParameterBits} parameter bits in all." : "."));
                foreach (string w in report.Warnings) Debug.LogWarning("[KS IK Grab] " + w);
            }
            catch (Exception e)
            {
                Debug.LogError("[KS IK Grab] It could not be built, so this upload was stopped. Turn IK Grab off on the avatar to upload without it.\n" + e);
                return false;
            }
            return true;
        }

        internal static KSGrabReport Run(GameObject avatar, string noted, string folder)
        {
            var holder = new GameObject("KS Grab settings") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var settings = holder.AddComponent<KSIKGrab>();
                JsonUtility.FromJsonOverwrite(noted, settings);
                if (folder == BuildFolder) Clean();
                KawaiiStudioPaths.EnsureFolder(folder);
                string path = null;
                var report = KSGrabBuilder.Apply(avatar, settings, o =>
                {
                    // the SDK saves the copy as a prefab: what is not in a file would be lost there
                    if (path == null) { path = AssetDatabase.GenerateUniqueAssetPath(folder + "/IK Grab.asset"); AssetDatabase.CreateAsset(o, path); }
                    else AssetDatabase.AddObjectToAsset(o, path);
                }, folder);
                AssetDatabase.SaveAssets();
                return report;
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); }
        }

        private static void Clean() { if (AssetDatabase.IsValidFolder(BuildFolder)) AssetDatabase.DeleteAsset(BuildFolder); }
        public void OnPostprocessAvatar() { if (!Application.isPlaying) Clean(); }
    }
}
#endif
