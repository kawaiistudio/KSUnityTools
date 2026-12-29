using System;
using UnityEngine;
using VRC.SDKBase;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>
    /// "Friends can take this avatar by the head, the hands, the feet or the torso, and pose it." It is on the IK Grab prefab: put in
    /// an avatar, it needs nothing else, the body is read from the humanoid rig. Nothing of the avatar is changed. The handles are
    /// built when it is uploaded, on the throwaway copy VRChat makes, and in Play mode; this component is stripped from both
    /// (<see cref="IEditorOnly"/>).
    /// </summary>
    [AddComponentMenu("Kawaii Studio/IK Grab")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-8900)]              // after Clothes Slide: this goes on top of what it built
    public sealed class KSIKGrab : MonoBehaviour, IEditorOnly
    {
        [Tooltip("IK Grab. Off: the avatar is uploaded without it, and the settings are kept.")]
        public bool enabledOnUpload = true;

        [Header("What friends can take")]
        public bool head = true;
        public bool arms = true;
        public bool legs = true;
        [Tooltip("Taken by the hips or the belly, the whole body goes with the hand.")]
        public bool torso = true;

        [Header("Details")]
        [Tooltip("How close a hand must be. Larger is easier to take, and hair or clothes near it are harder to take.")]
        [Range(0.5f, 3f)] public float reach = 1f;
        [Tooltip("Your own hands can take your torso too, and carry you.")]
        public bool ownHands = false;
        [Tooltip("The handles are also built when you press Play: take the avatar with the mouse in the Game view.")]
        public bool inPlayMode = true;

        public bool Any => head || arms || legs || torso;

#if UNITY_EDITOR
        /// <summary>Play mode has started with this avatar: the editor builds the handles on it.</summary>
        public static Action<KSIKGrab> Playing;
        private void Start() { if (Application.isPlaying) Playing?.Invoke(this); }
#endif
    }
}
