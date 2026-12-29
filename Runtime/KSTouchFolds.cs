using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// "This avatar's skin answers to touch, and its clothes fold." The settings of Skin Touch and Clothes Folds, added to the
    /// avatar by their window (Kawaii Studio > VRC). It does nothing by itself: at upload, the tool works on the
    /// throwaway copy VRChat makes, and this component is stripped from it (<see cref="IEditorOnly"/>).
    /// </summary>
    [AddComponentMenu("Kawaii Studio/Touch & Folds")]
    [DisallowMultipleComponent]
    public sealed class KSTouchFolds : MonoBehaviour, IEditorOnly
    {
        public enum Fabric { Cotton, Tights, Latex, Leather, Custom }

        [Serializable]
        public sealed class FoldLook
        {
            [Range(0f, 2f)] public float strength = 1f;
            [Tooltip("How many folds, one next to the other, around a joint.")]
            [Range(0.5f, 10f)] public float density = 2.3f;
            [Tooltip("How wide each fold is, compared with the space between two of them.")]
            [Range(0.15f, 1f)] public float width = 0.5f;
            [Tooltip("How far from the joint the folds go, in limb widths.")]
            [Range(0.3f, 3f)] public float spread = 1.2f;
            [Tooltip("0: long even lines. 1: short broken ones.")]
            [Range(0f, 1f)] public float broken = 0.6f;
            [Tooltip("How much the hollows darken.")]
            [Range(0f, 1f)] public float shade = 0.35f;

            public static FoldLook For(Fabric fabric)
            {
                switch (fabric)
                {
                    case Fabric.Tights: return new FoldLook { strength = 0.8f, density = 4.2f, width = 0.42f, spread = 0.9f, broken = 0.5f, shade = 0.3f };
                    case Fabric.Latex: return new FoldLook { strength = 1.3f, density = 3.2f, width = 0.32f, spread = 1f, broken = 0.4f, shade = 0.2f };
                    case Fabric.Leather: return new FoldLook { strength = 1.3f, density = 1.6f, width = 0.6f, spread = 1.3f, broken = 0.7f, shade = 0.45f };
                    default: return new FoldLook { strength = 1.1f, density = 2.3f, width = 0.5f, spread = 1.3f, broken = 0.75f, shade = 0.35f };
                }
            }
        }

        /// <summary>One material slot of one mesh.</summary>
        [Serializable]
        public sealed class Surface
        {
            public Renderer renderer;
            public int slot;
            public Material material;
            public bool touch = true;
            public bool folds;
            public Fabric fabric = Fabric.Cotton;
            public FoldLook custom = new FoldLook();
            [Tooltip("Optional. White: the effects show. Black: they do not. It uses the mesh's first UVs.")]
            public Texture2D mask;

            public FoldLook Look => fabric == Fabric.Custom ? custom : FoldLook.For(fabric);

            /// <summary>The same place, with only the parts of the tool that are on.</summary>
            public Surface Only(bool skin, bool clothes) =>
                new Surface { renderer = renderer, slot = slot, material = material, touch = touch && skin, folds = folds && clothes, fabric = fabric, custom = custom, mask = mask };
        }

        [Tooltip("Skin Touch. Off: the avatar is uploaded without it, and the settings are kept.")]
        public bool skin = true;
        [Tooltip("Clothes Folds. Off: the avatar is uploaded without them, and the settings are kept.")]
        public bool clothes = true;

        [Tooltip("The mesh of the skin.")]
        public Renderer body;
        public List<Surface> surfaces = new List<Surface>();

        [Header("Skin Touch")]
        [Tooltip("How deep a finger can go, in centimetres.")]
        [Range(0f, 5f)] public float depth = 1.2f;
        [Tooltip("How wide the dent is around the finger, in centimetres.")]
        [Range(0.5f, 10f)] public float softness = 3f;
        [Tooltip("0: soft, only what is under the finger goes in. 1: stretched like a sheet, the skin around is pulled along.")]
        [Range(0f, 1f)] public float elasticity = 0.4f;
        [Tooltip("How much the surface rises around the dent.")]
        [Range(0f, 0.6f)] public float bulge = 0.12f;
        [ColorUsage(false, true)] public Color glow = new Color(0.05f, 0.75f, 1f);
        [Range(0f, 4f)] public float glowStrength = 0.6f;
        [Range(0.2f, 3f)] public float glowSize = 1f;
        [Tooltip("The colour the touched skin goes towards: a warm pink for skin, white for none.")]
        [ColorUsage(false)] public Color tint = Color.white;
        [Range(0f, 1f)] public float tintStrength;
        public bool others = true;
        [Tooltip("Your own hands too. They never dent themselves.")]
        public bool self = true;
        [Tooltip("How soft the hands themselves are, compared with the rest of the skin: they are mostly bones.")]
        [Range(0f, 1f)] public float hands = 0.1f;

        [Header("Where it can be touched")]
        public bool torso = true;
        public bool head = true;
        public bool arms = true;
        public bool legs = true;

        [Header("Clothes Folds")]
        [Range(0f, 2f)] public float foldStrength = 1f;
    }
}
