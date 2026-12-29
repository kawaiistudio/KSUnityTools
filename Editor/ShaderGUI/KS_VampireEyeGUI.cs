using UnityEngine;
using UnityEditor;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.Shaders.Editor
{
    public class KS_VampireEyeGUI : ShaderGUI
    {
        

    
        // Foldout states
        private static bool showMainSettings = true;
        private static bool showPupilSettings = true;
        private static bool showShapeSettings = true;
        private static bool showSparkleSettings = false;
        private static bool showHueSettings = false;
        private static bool showRingSettings = false;
        private static bool showVignetteSettings = false;
        private static bool showParallaxSettings = false;
        
        // Colors
        
        // Section Colors
        private static Color colMain => KawaiiStudioGUI.AccentPink;
        private static Color colPupil => KawaiiStudioGUI.AccentOrange;
        private static Color colShape => KawaiiStudioGUI.AccentPurple;
        private static Color colSparkle => KawaiiStudioGUI.AccentCyan;
        private static Color colHue => KawaiiStudioGUI.AccentGreen;
        private static Color colRing => KawaiiStudioGUI.AccentOrange;
        private static Color colVignette => KawaiiStudioGUI.AccentPurple;
        private static Color colParallax => KawaiiStudioGUI.AccentBlue;

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            using (KawaiiStudioSkin.Panel()) DrawPanel(materialEditor, properties);
        }

        private void DrawPanel(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            ShaderHeadings.Translate(materialEditor, properties);
            // Draw banner header
            KawaiiStudioInspector.Banner("VAMPIRE EYE");
            
            EditorGUILayout.Space(10);
            
            // Draw sections
            DrawSection(T("MAIN SETTINGS"), ref showMainSettings, colMain, () => {
                DrawProperty(materialEditor, properties, "_MainColor", T("Eye Color"));
                // DrawProperty(materialEditor, properties, "_MainTex", "Texture (Optional)"); // Removed as requested
                DrawProperty(materialEditor, properties, "_SnakePupil", T("Snake Pupil Blend"));
                DrawProperty(materialEditor, properties, "_PupilSize", T("Pupil Size"));
                DrawProperty(materialEditor, properties, "_PupilThickness", T("Pupil Thickness"));
            });

            DrawSection(T("PUPIL SMOKE & FILL"), ref showPupilSettings, colPupil, () => {
                EditorGUILayout.LabelField(T("Global Smoke"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_SmokeSpeed", T("Global Smoke Speed"));
                DrawProperty(materialEditor, properties, "_SmokeFrequency", T("Global Smoke Freq"));
                
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField(T("Pupil Smoke"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilSmokeColor", T("Smoke Color"));
                DrawProperty(materialEditor, properties, "_PupilSmokeSize", T("Smoke Size"));
                DrawProperty(materialEditor, properties, "_PupilSmokeSpeed", T("Smoke Speed"));
                
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField(T("Solid Fill"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilSolidColor", T("Solid Color"));
                DrawProperty(materialEditor, properties, "_PupilSolidOpacity", T("Solid Opacity"));
            });
            
            DrawSection(T("PUPIL SHAPE"), ref showShapeSettings, colShape, () => {
                DrawProperty(materialEditor, properties, "_PupilShape", T("Shape Selection"));
                DrawProperty(materialEditor, properties, "_PupilShapeLerp", T("Shape Influence"));
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField(T("Shape Visibility"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilShapeSize", T("Shape Size"));
                DrawProperty(materialEditor, properties, "_PupilShapeSharpness", T("Shape Sharpness"));
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField(T("Glow (seen from afar)"), EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilGlowColor", T("Glow Color"));
                DrawProperty(materialEditor, properties, "_PupilGlowIntensity", T("Glow Intensity"));
                EditorGUILayout.Space(5);
                DrawProperty(materialEditor, properties, "_PupilParallax", T("Pupil Depth (Parallax)"));
                DrawProperty(materialEditor, properties, "_PupilVerticalOffset", T("Vertical Offset"));
                DrawProperty(materialEditor, properties, "_PupilAspectRatio", T("Aspect Ratio"));
            });

            DrawSection(T("SPARKLES"), ref showSparkleSettings, colSparkle, () => {
                DrawProperty(materialEditor, properties, "_SparkleColor", T("Glow Color"));
                DrawProperty(materialEditor, properties, "_SparkleHueShift", T("Glow Hueshift"));
                DrawProperty(materialEditor, properties, "_SparkleBrightness", T("Brightness"));
                EditorGUILayout.Space(5);
                DrawProperty(materialEditor, properties, "_SparkleSize", T("Size"));
                DrawProperty(materialEditor, properties, "_SparkleCount", T("Particle Number"));
                DrawProperty(materialEditor, properties, "_SparkleSpeed", T("Speed"));
                DrawProperty(materialEditor, properties, "_SparkleTwinkle", T("Twinkle Speed"));
                EditorGUILayout.Space(5);
                DrawProperty(materialEditor, properties, "_SparkleFOV", T("FOV (Spread)"));
                DrawProperty(materialEditor, properties, "_SparkleSeed", T("Seed"));
            });

            DrawSection(T("HUE ANIMATION"), ref showHueSettings, colHue, () => {
                DrawProperty(materialEditor, properties, "_MainHueShift", T("Hue Offset"));
                DrawProperty(materialEditor, properties, "_MainHueSpeed", T("Hue Speed"));
            });
            
            DrawSection(T("RINGS"), ref showRingSettings, colRing, () => {
                DrawProperty(materialEditor, properties, "_LimbusMode", T("Use Limbus/Border Mode"));
                DrawProperty(materialEditor, properties, "_RingCount", T("Layer Count"));
                DrawProperty(materialEditor, properties, "_RingThickness", T("Thickness"));
                DrawProperty(materialEditor, properties, "_RingSize", "Radius/Size");
            });

            DrawSection(T("VIGNETTE"), ref showVignetteSettings, colVignette, () => {
                DrawProperty(materialEditor, properties, "_SurfaceVignette", T("Surface Vignette"));
                DrawProperty(materialEditor, properties, "_ParallaxVignette", T("Parallax Vignette"));
            });
            
            DrawSection(T("PARALLAX"), ref showParallaxSettings, colParallax, () => {
                DrawProperty(materialEditor, properties, "_MainParallax", T("Parallax Strength"));
                DrawProperty(materialEditor, properties, "_ParallaxCenter", T("Parallax Center (X, Y)"));
                DrawProperty(materialEditor, properties, "_ParallaxMirror", T("Mirror for Right Eye"));
                DrawProperty(materialEditor, properties, "_DistanceBasedParallaxScaling", T("Distance Scaling"));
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

