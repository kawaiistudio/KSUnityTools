using UnityEngine;
using UnityEditor;
using static KawaiiStudio.KawaiiStudioLocalization;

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
        ShaderHeadings.Translate(materialEditor, properties);
        // Draw banner header
        KawaiiStudioInspector.Banner("BLOOD KILLER");
        
        EditorGUILayout.Space(10);
        
        // Draw sections with custom styling
        DrawSection(T("BLOOD APPEARANCE"), ref showBloodAppearance, bloodRed, () => {
            DrawProperty(materialEditor, properties, "_BloodColor", T("Main Blood Color"));
            DrawProperty(materialEditor, properties, "_DeepBloodColor", T("Deep/Shadow Color"));
        });
        
        DrawSection(T("EMISSION & GLOW"), ref showEmission, KawaiiStudioGUI.AccentOrange, () => {
            DrawProperty(materialEditor, properties, "_EmissionPower", T("Glow Intensity"));
            DrawProperty(materialEditor, properties, "_EmissionThreshold", T("Glow Threshold"));
        });
        
        DrawSection(T("ROTATION & FLOW"), ref showRotationFlow, KawaiiStudioGUI.AccentBlue, () => {
            DrawProperty(materialEditor, properties, "_RotationSpeed", T("Rotation Speed"));
            DrawProperty(materialEditor, properties, "_FlowSpeed", T("Flow Speed"));
            DrawProperty(materialEditor, properties, "_FlowScale", T("Flow Scale"));
            DrawProperty(materialEditor, properties, "_Viscosity", T("Viscosity"));
        });
        
        DrawSection(T("PHYSICAL MOVEMENT"), ref showPhysicalMovement, KawaiiStudioGUI.AccentCyan, () => {
            DrawProperty(materialEditor, properties, "_WobbleAmount", T("Wobble Amount"));
            DrawProperty(materialEditor, properties, "_WobbleSpeed", T("Wobble Speed"));
            DrawProperty(materialEditor, properties, "_WobbleScale", T("Wobble Scale"));
        });
        
        DrawSection(T("DISTORTION"), ref showDistortion, KawaiiStudioGUI.AccentPurple, () => {
            DrawProperty(materialEditor, properties, "_Distortion", T("Distortion Strength"));
            DrawProperty(materialEditor, properties, "_DistortionDetail", T("Distortion Detail"));
            DrawProperty(materialEditor, properties, "_ChromaticAberr", T("Chromatic Aberration"));
        });
        
        DrawSection(T("DOPPELGANGER NOISE"), ref showDoppelganger, KawaiiStudioGUI.AccentPink, () => {
            DrawProperty(materialEditor, properties, "_DoppelPower", T("Noise Power"));
            DrawProperty(materialEditor, properties, "_DoppelScale", T("Noise Scale"));
            DrawProperty(materialEditor, properties, "_DoppelSpeed", T("Noise Speed"));
        });
        
        DrawSection(T("MICRO WAVES"), ref showMicroWaves, KawaiiStudioGUI.AccentCyan, () => {
            DrawProperty(materialEditor, properties, "_MicroWaveScale", T("Wave Scale"));
            DrawProperty(materialEditor, properties, "_MicroWaveSpeed", T("Wave Speed"));
            DrawProperty(materialEditor, properties, "_MicroWaveStrength", T("Wave Strength"));
            DrawProperty(materialEditor, properties, "_MicroDistortion", T("Wave Distortion"));
        });
        
        DrawSection(T("SURFACE FINISH"), ref showSurfaceFinish, KawaiiStudioGUI.AccentOrange, () => {
            DrawProperty(materialEditor, properties, "_Transparency", T("Transparency"));
            DrawProperty(materialEditor, properties, "_Shininess", T("Shininess"));
        });
        
        DrawSection(T("EDGE OPACITY"), ref showEdgeOpacity, KawaiiStudioGUI.AccentPink, () => {
            DrawProperty(materialEditor, properties, "_EdgeOpacity", T("Edge Opacity"));
            DrawProperty(materialEditor, properties, "_EdgePower", T("Edge Sharpness"));
        });
        
        DrawSection(T("RENDERING QUALITY"), ref showRenderingQuality, KawaiiStudioGUI.AccentPurple, () => {
            DrawProperty(materialEditor, properties, "_EnableDetail", T("Enable Details"));
            DrawProperty(materialEditor, properties, "_DetailDistance", T("Detail Distance"));
            DrawProperty(materialEditor, properties, "_DetailComplexity", T("Detail Complexity"));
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
