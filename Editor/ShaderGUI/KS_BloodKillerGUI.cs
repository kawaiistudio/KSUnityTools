using UnityEngine;
using UnityEditor;

namespace KawaiiStudio.Shaders.Editor
{
    public class KS_BloodKillerGUI : ShaderGUI
    {
        

    
    // Foldout states
    private static bool showBloodAppearance = true;
    private static bool showEmission = true;
    private static bool showRotationFlow = true;
    private static bool showPhysicalMovement = true;
    private static bool showDistortion = true;
    private static bool showDoppelganger = true;
    private static bool showMicroWaves = true;
    private static bool showSurfaceFinish = true;
    private static bool showEdgeOpacity = true;
    private static bool showRenderingQuality = false;
    
    // Colors
    private static Color bloodRed => KawaiiStudioGUI.ErrorColor;

    public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
    {
        using (KawaiiStudioSkin.Panel()) DrawPanel(materialEditor, properties);
    }

    private void DrawPanel(MaterialEditor materialEditor, MaterialProperty[] properties)
    {
        // Draw banner header
        KawaiiStudioInspector.Banner("BLOOD KILLER");
        
        EditorGUILayout.Space(10);
        
        // Draw sections with custom styling
        DrawSection("BLOOD APPEARANCE", ref showBloodAppearance, bloodRed, () => {
            DrawProperty(materialEditor, properties, "_BloodColor", "Main Blood Color");
            DrawProperty(materialEditor, properties, "_DeepBloodColor", "Deep/Shadow Color");
        });
        
        DrawSection("EMISSION & GLOW", ref showEmission, KawaiiStudioGUI.AccentOrange, () => {
            DrawProperty(materialEditor, properties, "_EmissionPower", "Glow Intensity");
            DrawProperty(materialEditor, properties, "_EmissionThreshold", "Glow Threshold");
        });
        
        DrawSection("ROTATION & FLOW", ref showRotationFlow, KawaiiStudioGUI.AccentBlue, () => {
            DrawProperty(materialEditor, properties, "_RotationSpeed", "Rotation Speed");
            DrawProperty(materialEditor, properties, "_FlowSpeed", "Flow Speed");
            DrawProperty(materialEditor, properties, "_FlowScale", "Flow Scale");
            DrawProperty(materialEditor, properties, "_Viscosity", "Viscosity");
        });
        
        DrawSection("PHYSICAL MOVEMENT", ref showPhysicalMovement, KawaiiStudioGUI.AccentCyan, () => {
            DrawProperty(materialEditor, properties, "_WobbleAmount", "Wobble Amount");
            DrawProperty(materialEditor, properties, "_WobbleSpeed", "Wobble Speed");
            DrawProperty(materialEditor, properties, "_WobbleScale", "Wobble Scale");
        });
        
        DrawSection("DISTORTION", ref showDistortion, KawaiiStudioGUI.AccentPurple, () => {
            DrawProperty(materialEditor, properties, "_Distortion", "Distortion Strength");
            DrawProperty(materialEditor, properties, "_DistortionDetail", "Distortion Detail");
            DrawProperty(materialEditor, properties, "_ChromaticAberr", "Chromatic Aberration");
        });
        
        DrawSection("DOPPELGANGER NOISE", ref showDoppelganger, KawaiiStudioGUI.AccentPink, () => {
            DrawProperty(materialEditor, properties, "_DoppelPower", "Noise Power");
            DrawProperty(materialEditor, properties, "_DoppelScale", "Noise Scale");
            DrawProperty(materialEditor, properties, "_DoppelSpeed", "Noise Speed");
        });
        
        DrawSection("MICRO WAVES", ref showMicroWaves, KawaiiStudioGUI.AccentCyan, () => {
            DrawProperty(materialEditor, properties, "_MicroWaveScale", "Wave Scale");
            DrawProperty(materialEditor, properties, "_MicroWaveSpeed", "Wave Speed");
            DrawProperty(materialEditor, properties, "_MicroWaveStrength", "Wave Strength");
            DrawProperty(materialEditor, properties, "_MicroDistortion", "Wave Distortion");
        });
        
        DrawSection("SURFACE FINISH", ref showSurfaceFinish, KawaiiStudioGUI.AccentOrange, () => {
            DrawProperty(materialEditor, properties, "_Transparency", "Transparency");
            DrawProperty(materialEditor, properties, "_Shininess", "Shininess");
        });
        
        DrawSection("EDGE OPACITY", ref showEdgeOpacity, KawaiiStudioGUI.AccentPink, () => {
            DrawProperty(materialEditor, properties, "_EdgeOpacity", "Edge Opacity");
            DrawProperty(materialEditor, properties, "_EdgePower", "Edge Sharpness");
        });
        
        DrawSection("RENDERING QUALITY", ref showRenderingQuality, KawaiiStudioGUI.AccentPurple, () => {
            DrawProperty(materialEditor, properties, "_EnableDetail", "Enable Details");
            DrawProperty(materialEditor, properties, "_DetailDistance", "Detail Distance");
            DrawProperty(materialEditor, properties, "_DetailComplexity", "Detail Complexity");
        });
        
        KawaiiStudioInspector.Footer();
    }
    
    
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
    
    
    
    
    
    }
}
