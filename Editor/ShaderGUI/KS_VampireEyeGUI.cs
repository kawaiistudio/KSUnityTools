using UnityEngine;
using UnityEditor;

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
            // Draw banner header
            KawaiiStudioInspector.Banner("VAMPIRE EYE");
            
            EditorGUILayout.Space(10);
            
            // Draw sections
            DrawSection("MAIN SETTINGS", ref showMainSettings, colMain, () => {
                DrawProperty(materialEditor, properties, "_MainColor", "Eye Color");
                // DrawProperty(materialEditor, properties, "_MainTex", "Texture (Optional)"); // Removed as requested
                DrawProperty(materialEditor, properties, "_SnakePupil", "Snake Pupil Blend");
                DrawProperty(materialEditor, properties, "_PupilSize", "Pupil Size");
                DrawProperty(materialEditor, properties, "_PupilThickness", "Pupil Thickness");
            });

            DrawSection("PUPIL SMOKE & FILL", ref showPupilSettings, colPupil, () => {
                EditorGUILayout.LabelField("Global Smoke", EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_SmokeSpeed", "Global Smoke Speed");
                DrawProperty(materialEditor, properties, "_SmokeFrequency", "Global Smoke Freq");
                
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField("Pupil Smoke", EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilSmokeColor", "Smoke Color");
                DrawProperty(materialEditor, properties, "_PupilSmokeSize", "Smoke Size");
                DrawProperty(materialEditor, properties, "_PupilSmokeSpeed", "Smoke Speed");
                
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField("Solid Fill", EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilSolidColor", "Solid Color");
                DrawProperty(materialEditor, properties, "_PupilSolidOpacity", "Solid Opacity");
            });
            
            DrawSection("PUPIL SHAPE", ref showShapeSettings, colShape, () => {
                DrawProperty(materialEditor, properties, "_PupilShape", "Shape Selection");
                DrawProperty(materialEditor, properties, "_PupilShapeLerp", "Shape Influence");
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField("Shape Visibility", EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilShapeSize", "Shape Size");
                DrawProperty(materialEditor, properties, "_PupilShapeSharpness", "Shape Sharpness");
                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField("Glow (Visible de loin)", EditorStyles.boldLabel);
                DrawProperty(materialEditor, properties, "_PupilGlowColor", "Glow Color");
                DrawProperty(materialEditor, properties, "_PupilGlowIntensity", "Glow Intensity");
                EditorGUILayout.Space(5);
                DrawProperty(materialEditor, properties, "_PupilParallax", "Pupil Depth (Parallax)");
                DrawProperty(materialEditor, properties, "_PupilVerticalOffset", "Vertical Offset");
                DrawProperty(materialEditor, properties, "_PupilAspectRatio", "Aspect Ratio");
            });

            DrawSection("SPARKLES", ref showSparkleSettings, colSparkle, () => {
                DrawProperty(materialEditor, properties, "_SparkleColor", "Glow Color");
                DrawProperty(materialEditor, properties, "_SparkleHueShift", "Glow Hueshift");
                DrawProperty(materialEditor, properties, "_SparkleBrightness", "Brightness");
                EditorGUILayout.Space(5);
                DrawProperty(materialEditor, properties, "_SparkleSize", "Size");
                DrawProperty(materialEditor, properties, "_SparkleCount", "Particle Number");
                DrawProperty(materialEditor, properties, "_SparkleSpeed", "Speed");
                DrawProperty(materialEditor, properties, "_SparkleTwinkle", "Twinkle Speed");
                EditorGUILayout.Space(5);
                DrawProperty(materialEditor, properties, "_SparkleFOV", "FOV (Spread)");
                DrawProperty(materialEditor, properties, "_SparkleSeed", "Seed");
            });

            DrawSection("HUE ANIMATION", ref showHueSettings, colHue, () => {
                DrawProperty(materialEditor, properties, "_MainHueShift", "Hue Offset");
                DrawProperty(materialEditor, properties, "_MainHueSpeed", "Hue Speed");
            });
            
            DrawSection("RINGS", ref showRingSettings, colRing, () => {
                DrawProperty(materialEditor, properties, "_LimbusMode", "Use Limbus/Border Mode");
                DrawProperty(materialEditor, properties, "_RingCount", "Layer Count");
                DrawProperty(materialEditor, properties, "_RingThickness", "Thickness");
                DrawProperty(materialEditor, properties, "_RingSize", "Radius/Size");
            });

            DrawSection("VIGNETTE", ref showVignetteSettings, colVignette, () => {
                DrawProperty(materialEditor, properties, "_SurfaceVignette", "Surface Vignette");
                DrawProperty(materialEditor, properties, "_ParallaxVignette", "Parallax Vignette");
            });
            
            DrawSection("PARALLAX", ref showParallaxSettings, colParallax, () => {
                DrawProperty(materialEditor, properties, "_MainParallax", "Parallax Strength");
                DrawProperty(materialEditor, properties, "_ParallaxCenter", "Parallax Center (X, Y)");
                DrawProperty(materialEditor, properties, "_ParallaxMirror", "Mirror for Right Eye");
                DrawProperty(materialEditor, properties, "_DistanceBasedParallaxScaling", "Distance Scaling");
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

