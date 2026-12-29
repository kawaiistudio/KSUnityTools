using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// "The slide of this avatar is in files of its own." On the ready copy that Clothes Slide makes with its .anim files: the
    /// meshes, the PhysBones, the controller and the menu are on it for good. It says which files, for the window, and which
    /// fabric is which, for Clothes Folds. It does nothing by itself and is stripped at upload (<see cref="IEditorOnly"/>).
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class KSSlideSaved : MonoBehaviour, IEditorOnly
    {
        [Serializable]
        public sealed class Garment
        {
            public SkinnedMeshRenderer renderer;
            [Tooltip("How many vertices the garment had: they come first in its new mesh.")]
            public int worn;
        }

        public List<Garment> garments = new List<Garment>();
        [Tooltip("From worn to all the way down, one second each.")]
        public List<AnimationClip> clips = new List<AnimationClip>();
        [Tooltip("The folder of the files.")]
        public string folder = "";
    }
}
