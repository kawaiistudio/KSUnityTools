using UnityEngine;
using UnityEditor;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.Shaders.Editor
{
    public class KSHairRealisticGUI : ShaderGUI
    {
        

        // Foldout states
        private static bool showMain = true;
        private static bool showLighting = true;
        private static bool showStrands = true;
        private static bool showBlood = true;
        private static bool showEffects = true;
        private static bool showEmission = true;
        private static bool showTransparency = true;
        private static bool showAdvanced = false;

        // Colors
        private static Color kPink => KawaiiStudioGUI.AccentPink;
        private static Color kGold => KawaiiStudioGUI.AccentOrange;
        private static Color kPurple => KawaiiStudioGUI.AccentPurple;
        private static Color kBlue => KawaiiStudioGUI.AccentBlue;
        private static Color kRed => KawaiiStudioGUI.ErrorColor;
        private static Color kGreen => KawaiiStudioGUI.AccentGreen;
        

        // Properties
        MaterialProperty _MainTex;
        MaterialProperty _Color;
        MaterialProperty _Cutoff;
        MaterialProperty _AlphaSharp;
        
        MaterialProperty _BumpMap;
        MaterialProperty _BumpScale;
        MaterialProperty _OcclusionMap;
        MaterialProperty _OcclusionScale;

        // Lighting
        MaterialProperty _Metallic;
        MaterialProperty _Smoothness;
        MaterialProperty _AnisotropyA;
        MaterialProperty _TangentA;
        MaterialProperty _GlossA;
        MaterialProperty _TangentB;
        MaterialProperty _GlossB;
        MaterialProperty _TangentShiftTex;
        
        // Specular
        MaterialProperty _SpecularColor;
        MaterialProperty _SpecularColorB;
        MaterialProperty _SpecularStrengthA;
        MaterialProperty _SpecularStrengthB;

        // Strands
        MaterialProperty _UseStrands;
        MaterialProperty _StrandColor;
        MaterialProperty _StrandStrength;
        MaterialProperty _StrandTiling;
        MaterialProperty _StrandWidth;
        MaterialProperty _StrandSoftness;
        MaterialProperty _StrandNoise;

        // Blood
        MaterialProperty _UseBlood;
        MaterialProperty _BloodIsWater;
        MaterialProperty _BloodColor;
        MaterialProperty _BloodStrength;
        MaterialProperty _BloodScale;
        MaterialProperty _BloodThickness;
        MaterialProperty _BloodSmoothness;
        MaterialProperty _BloodFlow;

        // Rim / Backlight
        MaterialProperty _RimColor;
        MaterialProperty _RimStrength;
        MaterialProperty _RimPower;
        MaterialProperty _BacklightColor;
        MaterialProperty _BacklightStrength;
        MaterialProperty _BacklightPower;

        // Emission / Bloom
        MaterialProperty _UseEmission;
        MaterialProperty _EmissionMask;
        MaterialProperty _UseEmissionMask;
        MaterialProperty _EmissionMaskSource;
        MaterialProperty _EmissionMaskInvert;
        MaterialProperty _EmissionMaskStrength;
        MaterialProperty _EmissionMaskPower;
        MaterialProperty _EmissionColor;
        MaterialProperty _EmissionStrength;
        MaterialProperty _EmissionBloomBoost;
        MaterialProperty _EmissionClamp;

        // Transparency
        MaterialProperty _UseTipTransparency;
        MaterialProperty _TransparencyInvert;
        MaterialProperty _TransparencyRoot;
        MaterialProperty _TransparencyCurve;
        MaterialProperty _TipTransparency;
        MaterialProperty _UseTransparencyMask;
        MaterialProperty _TransparencyMask;

        // System
        MaterialProperty _Culling;

        private static MaterialProperty TryFind(string name, MaterialProperty[] props)
        {
            return FindProperty(name, props, false);
        }

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            using (KawaiiStudioSkin.Panel()) DrawPanel(materialEditor, properties);
        }

        private void DrawPanel(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            ShaderHeadings.Translate(materialEditor, properties);
            FindProperties(properties);
            
            // Draw banner header
            KawaiiStudioInspector.Banner("HAIR REALISTIC");
            
            EditorGUILayout.Space(10);

            // ---------------- MAIN ----------------
            DrawSection(T("MAIN SETTINGS"), ref showMain, kPink, () => {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    materialEditor.TexturePropertySingleLine(new GUIContent(T("Main Texture"), T("Albedo (RGB) Alpha (A)")), _MainTex, _Color);
                    materialEditor.TexturePropertySingleLine(new GUIContent(T("Normal Map")), _BumpMap, _BumpScale);
                    materialEditor.TexturePropertySingleLine(new GUIContent(T("Occlusion")), _OcclusionMap, _OcclusionScale);
                    
                    GUILayout.Space(5);
                    DrawProperty(materialEditor, properties, "_Cutoff", T("Alpha Cutoff"));
                    DrawProperty(materialEditor, properties, "_ClampCutoff", T("Transparency Threshold"));
                    DrawProperty(materialEditor, properties, "_AlphaSharp", T("Alpha Sharpness"));
                    DrawProperty(materialEditor, properties, "_Culling", T("Culling Mode"));
                }
            });

            // ---------------- LIGHTING ----------------
            DrawSection(T("LIGHTING & ANISOTROPY"), ref showLighting, kGold, () => {
                DrawProperty(materialEditor, properties, "_Metallic", T("Metallic"));
                DrawProperty(materialEditor, properties, "_Smoothness", T("Smoothness (Reflectivity)"));
                
                GUILayout.Space(5);
                GUILayout.Label(T("Anisotropy (Angel Ring)"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_AnisotropyA", T("Anisotropy"));
                
                EditorGUILayout.LabelField(T("Primary Highlight"), EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                DrawProperty(materialEditor, properties, "_SpecularColor", T("Color A"));
                DrawProperty(materialEditor, properties, "_SpecularStrengthA", T("Strength A"));
                DrawProperty(materialEditor, properties, "_TangentA", T("Position A"));
                DrawProperty(materialEditor, properties, "_GlossA", T("Gloss/Width A"));
                EditorGUI.indentLevel--;

                GUILayout.Space(5);
                EditorGUILayout.LabelField(T("Secondary Highlight"), EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                DrawProperty(materialEditor, properties, "_SpecularColorB", T("Color B"));
                DrawProperty(materialEditor, properties, "_SpecularStrengthB", T("Strength B"));
                DrawProperty(materialEditor, properties, "_TangentB", T("Position B"));
                DrawProperty(materialEditor, properties, "_GlossB", T("Gloss/Width B"));
                materialEditor.TexturePropertySingleLine(new GUIContent(T("Shift Texture (Noise)")), _TangentShiftTex);
                EditorGUI.indentLevel--;
            });

            // ---------------- STRANDS ----------------
            DrawSection(T("HAIR STRANDS"), ref showStrands, kPurple, () => {
                DrawProperty(materialEditor, properties, "_UseStrands", T("Enable Strands"));
                
                if (_UseStrands.floatValue > 0.5f)
                {
                    EditorGUI.indentLevel++;
                    DrawProperty(materialEditor, properties, "_StrandColor", T("Strand Color"));
                    DrawProperty(materialEditor, properties, "_StrandStrength", T("Strength"));
                    DrawProperty(materialEditor, properties, "_StrandTiling", T("Density (Tiling)"));
                    DrawProperty(materialEditor, properties, "_StrandWidth", T("Thickness"));
                    DrawProperty(materialEditor, properties, "_StrandSoftness", T("Softness"));
                    DrawProperty(materialEditor, properties, "_StrandNoise", T("Variation Noise"));
                    EditorGUI.indentLevel--;
                }
            });

            // ---------------- BLOOD / LIQUID ----------------
            DrawSection(T("BLOOD & LIQUID"), ref showBlood, kRed, () => {
                DrawProperty(materialEditor, properties, "_UseBlood", T("Enable Liquid Layer"));

                if (_UseBlood != null && _UseBlood.floatValue > 0.5f)
                {
                    EditorGUI.indentLevel++;
                    // Optional: may not exist in the shader, so don't force it
                    if (_BloodIsWater != null)
                        DrawProperty(materialEditor, properties, "_BloodIsWater", T("Is Water (Clear)"));
                    DrawProperty(materialEditor, properties, "_BloodColor", T("Liquid Color"));
                    DrawProperty(materialEditor, properties, "_BloodStrength", T("Coverage"));
                    DrawProperty(materialEditor, properties, "_BloodScale", T("Scale"));
                    DrawProperty(materialEditor, properties, "_BloodThickness", T("Thickness (Bump)"));
                    DrawProperty(materialEditor, properties, "_BloodSmoothness", T("Smoothness"));
                    DrawProperty(materialEditor, properties, "_BloodFlow", T("Flow Speed"));
                    EditorGUI.indentLevel--;
                }
            });

            // ---------------- ADVANCED EFFECTS ----------------
            DrawSection(T("CINEMATIC EFFECTS"), ref showEffects, kBlue, () => {
                GUILayout.Label(T("Rim Light"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_RimColor", T("Rim Color"));
                DrawProperty(materialEditor, properties, "_RimStrength", T("Intensity"));
                DrawProperty(materialEditor, properties, "_RimPower", T("Sharpness"));

                GUILayout.Space(5);
                GUILayout.Label(T("Backlight (Translucency)"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_BacklightColor", T("Color"));
                DrawProperty(materialEditor, properties, "_BacklightStrength", T("Intensity"));
                DrawProperty(materialEditor, properties, "_BacklightPower", T("Sharpness"));
            });

            // ---------------- EMISSION / BLOOM ----------------
            DrawSection(T("EMISSION / BLOOM"), ref showEmission, kGold, () => {
                DrawProperty(materialEditor, properties, "_UseEmission", T("Enable Emission"));

                if (_UseEmission != null && _UseEmission.floatValue > 0.5f)
                {
                    EditorGUI.indentLevel++;

                    DrawProperty(materialEditor, properties, "_UseEmissionMask", T("Use Emission Mask"));
                    if (_UseEmissionMask == null || _UseEmissionMask.floatValue > 0.5f)
                    {
                        EditorGUI.indentLevel++;
                        DrawProperty(materialEditor, properties, "_EmissionMaskSource", T("Mask Source"));
                        DrawProperty(materialEditor, properties, "_EmissionMaskInvert", T("Invert Mask"));
                        DrawProperty(materialEditor, properties, "_EmissionMaskStrength", T("Mask Strength"));
                        DrawProperty(materialEditor, properties, "_EmissionMaskPower", T("Mask Power"));

                        // Only really needed when source=EmissionMask, but harmless to show
                        if (_EmissionMask != null)
                            materialEditor.TexturePropertySingleLine(new GUIContent(T("Emission Mask (R)")), _EmissionMask);
                        EditorGUI.indentLevel--;
                    }

                    DrawProperty(materialEditor, properties, "_EmissionColor", T("Emission Color (HDR)"));
                    DrawProperty(materialEditor, properties, "_EmissionStrength", T("Emission Strength"));
                    DrawProperty(materialEditor, properties, "_EmissionBloomBoost", T("Bloom Boost (HDR)"));
                    DrawProperty(materialEditor, properties, "_EmissionClamp", T("Emission Clamp (0 = Off)"));
                    EditorGUI.indentLevel--;
                }
            });

            // ---------------- TIP TRANSPARENCY ----------------
            DrawSection(T("TIP TRANSPARENCY"), ref showTransparency, kGreen, () => {
                DrawProperty(materialEditor, properties, "_UseTipTransparency", T("Enable Transparency"));
                
                if (_UseTipTransparency.floatValue > 0.5f)
                {
                    EditorGUI.indentLevel++;
                    DrawProperty(materialEditor, properties, "_TipTransparency", T("Transparency Amount"));
                    DrawProperty(materialEditor, properties, "_TransparencyRoot", T("Start Height (UV.y)"));
                    DrawProperty(materialEditor, properties, "_TransparencyCurve", T("Fade Curve"));
                    DrawProperty(materialEditor, properties, "_TransparencyInvert", T("Invert Direction"));
                    
                    GUILayout.Space(5);
                    DrawProperty(materialEditor, properties, "_UseTransparencyMask", T("Use Mask Texture"));
                    if (_UseTransparencyMask.floatValue > 0.5f)
                    {
                        materialEditor.TexturePropertySingleLine(new GUIContent(T("Mask (R)")), _TransparencyMask);
                    }
                    EditorGUI.indentLevel--;
                }
            });
            
            // ---------------- ADVANCED ----------------
            // Shader-feature toggles that were declared in the shader but never shown here:
            // metalness vs specular-colour mode, energy conservation, the tangent-shift
            // texture, and the specular / reflection kill switches.
            DrawSection(T("ADVANCED"), ref showAdvanced, KawaiiStudioGUI.AccentCyan, () => {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    DrawProperty(materialEditor, properties, "_UseSpecColor", T("Use Specular Color"));
                    DrawProperty(materialEditor, properties, "_UseEnergyConserv", T("Use Energy Conservation"));
                    DrawProperty(materialEditor, properties, "_UseTangentTexture", T("Use Tangent Shift Texture"));
                    GUILayout.Space(5);
                    DrawProperty(materialEditor, properties, "_SpecularHighlights", T("Specular Highlights"));
                    DrawProperty(materialEditor, properties, "_GlossyReflections", T("Glossy Reflections"));
                }
            });

            KawaiiStudioInspector.Footer();
        }

        // ---------------- HELPER FUNCTIONS ----------------

        private static void DrawSection(string title, ref bool foldout, Color accentColor, System.Action drawContent)
        {
            KawaiiStudioInspector.Section(title, ref foldout, accentColor, drawContent);
        }
        
        private void DrawProperty(MaterialEditor editor, MaterialProperty[] props, string name, string label)
        {
            MaterialProperty prop = FindProperty(name, props, false);
            if (prop != null)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(10);
                editor.ShaderProperty(prop, new GUIContent(label));
                EditorGUILayout.EndHorizontal();
            }
        }

        
        
        
        
        

        void FindProperties(MaterialProperty[] props)
        {
            // Use TryFind everywhere so the GUI never breaks if a property is removed/renamed in the shader.
            _MainTex = TryFind("_MainTex", props);
            _Color = TryFind("_Color", props);
            _Cutoff = TryFind("_Cutoff", props);
            _AlphaSharp = TryFind("_AlphaSharp", props);
            _BumpMap = TryFind("_BumpMap", props);
            _BumpScale = TryFind("_BumpScale", props);
            _OcclusionMap = TryFind("_OcclusionMap", props);
            _OcclusionScale = TryFind("_OcclusionScale", props);

            _Metallic = TryFind("_Metallic", props);
            _Smoothness = TryFind("_Smoothness", props);
            _AnisotropyA = TryFind("_AnisotropyA", props);
            _TangentA = TryFind("_TangentA", props);
            _GlossA = TryFind("_GlossA", props);
            _TangentB = TryFind("_TangentB", props);
            _GlossB = TryFind("_GlossB", props);
            _TangentShiftTex = TryFind("_TangentShiftTex", props);

            _SpecularColor = TryFind("_SpecularColor", props);
            _SpecularColorB = TryFind("_SpecularColorB", props);
            _SpecularStrengthA = TryFind("_SpecularStrengthA", props);
            _SpecularStrengthB = TryFind("_SpecularStrengthB", props);

            _UseStrands = TryFind("_UseStrands", props);
            _StrandColor = TryFind("_StrandColor", props);
            _StrandStrength = TryFind("_StrandStrength", props);
            _StrandTiling = TryFind("_StrandTiling", props);
            _StrandWidth = TryFind("_StrandWidth", props);
            _StrandSoftness = TryFind("_StrandSoftness", props);
            _StrandNoise = TryFind("_StrandNoise", props);

            _UseBlood = TryFind("_UseBlood", props);
            _BloodIsWater = TryFind("_BloodIsWater", props); // optional
            _BloodColor = TryFind("_BloodColor", props);
            _BloodStrength = TryFind("_BloodStrength", props);
            _BloodScale = TryFind("_BloodScale", props);
            _BloodThickness = TryFind("_BloodThickness", props);
            _BloodSmoothness = TryFind("_BloodSmoothness", props);
            _BloodFlow = TryFind("_BloodFlow", props);

            _RimColor = TryFind("_RimColor", props);
            _RimStrength = TryFind("_RimStrength", props);
            _RimPower = TryFind("_RimPower", props);
            _BacklightColor = TryFind("_BacklightColor", props);
            _BacklightStrength = TryFind("_BacklightStrength", props);
            _BacklightPower = TryFind("_BacklightPower", props);

            _UseEmission = TryFind("_UseEmission", props);
            _EmissionMask = TryFind("_EmissionMask", props);
            _UseEmissionMask = TryFind("_UseEmissionMask", props);
            _EmissionMaskSource = TryFind("_EmissionMaskSource", props);
            _EmissionMaskInvert = TryFind("_EmissionMaskInvert", props);
            _EmissionMaskStrength = TryFind("_EmissionMaskStrength", props);
            _EmissionMaskPower = TryFind("_EmissionMaskPower", props);
            _EmissionColor = TryFind("_EmissionColor", props);
            _EmissionStrength = TryFind("_EmissionStrength", props);
            _EmissionBloomBoost = TryFind("_EmissionBloomBoost", props);
            _EmissionClamp = TryFind("_EmissionClamp", props);

            _UseTipTransparency = TryFind("_UseTipTransparency", props);
            _TransparencyInvert = TryFind("_TransparencyInvert", props);
            _TransparencyRoot = TryFind("_TransparencyRoot", props);
            _TransparencyCurve = TryFind("_TransparencyCurve", props);
            _TipTransparency = TryFind("_TipTransparency", props);
            _UseTransparencyMask = TryFind("_UseTransparencyMask", props);
            _TransparencyMask = TryFind("_TransparencyMask", props);

            _Culling = TryFind("_Culling", props);
        }
    }
}
