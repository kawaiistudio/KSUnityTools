using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// "This avatar's sleeves and stockings can be pushed along the arm or the leg." It is on the Clothes Slide prefab: put in an
    /// avatar, the prefab looks for the garments by itself. Nothing of the avatar is changed. The slide is built when it is
    /// uploaded, on the throwaway copy VRChat makes, and in Play mode; this component is stripped from both (<see cref="IEditorOnly"/>).
    /// </summary>
    [AddComponentMenu("Kawaii Studio/Clothes Slide")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-9000)]
    public sealed class KSClothesSlide : MonoBehaviour, IEditorOnly
    {
        /// <summary>The limb a garment is pushed along. The tool only does arms and legs, and the garment always stays on.</summary>
        public enum Limb { Auto, LeftLeg, RightLeg, LeftArm, RightArm }

        /// <summary>One garment that slides: a sleeve, a glove, a sock, a stocking, or a mesh with the pair of them.</summary>
        [Serializable]
        public sealed class Garment
        {
            [Tooltip("The garment's mesh.")]
            public SkinnedMeshRenderer renderer;
            [Tooltip("Auto: found from the garment's own skin weights.")]
            public Limb limb = Limb.Auto;
            [Tooltip("One piece of the mesh, by its first vertex, when the outfit is a single mesh. -1: all of it.")]
            public int piece = -1;
            [Tooltip("How many shapes the slide goes through. More follows the body better and costs more memory.")]
            [Range(3, 12)] public int steps = 8;
            [Tooltip("How far it goes, as a share of the way to the wrist or the ankle. 1: all the way.")]
            [Range(0.2f, 1f)] public float distance = 1f;
            [Tooltip("How far the folds stand out. 1: as in the fabric they were simulated with.")]
            [Range(0f, 2f)] public float bunching = 1f;
            [Tooltip("The least room kept between the fabric and the skin as it slides, in millimetres.")]
            [Range(0f, 20f)] public float gap = 3f;
            [Tooltip("It stays where the hand leaves it, and VRChat remembers it. Off: it goes back when the hand lets go.")]
            public bool staysInPlace = true;
            [Tooltip("Other players can pull it too.")]
            public bool others = true;
            [Tooltip("Clothes Folds on this garment as it is worn: it creases at the knee and the elbow when they bend.")]
            public bool folds = true;
            [Tooltip("What it bunches like: tights and latex are thin, cotton is soft, leather is thick.")]
            public TouchFolds.KSTouchFolds.Fabric fabric = TouchFolds.KSTouchFolds.Fabric.Cotton;
            [Tooltip("Shown in the menu and used in the parameter names. Letters and digits only.")]
            public string name = "";

            public string Key => string.IsNullOrEmpty(name) ? (renderer != null ? renderer.name : "Garment") : name;
        }

        [Tooltip("Clothes Slide. Off: the avatar is uploaded without it, and the settings are kept.")]
        public bool enabledOnUpload = true;

        [Tooltip("The mesh of the body: the garments slide along it and take its skinning as they move.")]
        public SkinnedMeshRenderer body;
        public List<Garment> garments = new List<Garment>();

        [Header("Menu")]
        [Tooltip("A sub-menu is added to the avatar's expression menu: RESET, everything on or off, and a slider and a switch for each garment.")]
        public bool addMenu = true;

        [Header("Play mode")]
        [Tooltip("The slide is also built when you press Play: grab the garments with the mouse in the Game view.")]
        public bool inPlayMode = true;

        /// <summary>The meshes that were already looked at: clothes added to the avatar later are new ones.</summary>
        [HideInInspector] public List<SkinnedMeshRenderer> looked = new List<SkinnedMeshRenderer>();

#if UNITY_EDITOR
        /// <summary>Play mode has started with this avatar: the editor builds the slide on it.</summary>
        public static Action<KSClothesSlide> Playing;
        private void Start() { if (Application.isPlaying) Playing?.Invoke(this); }
#endif
    }
}
