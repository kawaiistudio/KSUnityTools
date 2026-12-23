using System;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

namespace KawaiiStudio.VRC
{
    /// <summary>
    /// Removes the missing scripts of the avatar being uploaded, on the throwaway copy the VRChat SDK builds: the SDK then saves
    /// that copy as a prefab, which Unity refuses while a script is missing. First of the build, so VRCFury, Modular Avatar and
    /// the others also get a clean copy. Never stops an upload.
    /// </summary>
    public sealed class KSMissingScriptUploadHook : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => int.MinValue + 32;

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try
            {
                if (avatarGameObject == null || !KawaiiStudioMissingScripts.CleanAtUpload) return true;
                int n = KawaiiStudioMissingScripts.RemoveUnder(avatarGameObject);
                if (n > 0)
                    Debug.Log($"[Kawaii Studio] {n} missing script(s) left out of the uploaded avatar. The scene is unchanged " +
                              "(Kawaii Studio > Universal Tools > Missing Script Remover).");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Kawaii Studio] missing scripts were not removed from the upload: " + e.Message);
            }
            return true;
        }
    }
}
