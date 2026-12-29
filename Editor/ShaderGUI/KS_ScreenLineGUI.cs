using UnityEngine;
using UnityEditor;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.Shaders.Editor
{
    public class KS_ScreenLineGUI : ShaderGUI
    {
        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            using (KawaiiStudioSkin.Panel())
            {
                KawaiiStudioInspector.Banner("SCREEN LINE");
                ShaderHeadings.Translate(materialEditor, properties);
                // the same list as Unity's own panel, with the names in the tool's language
                materialEditor.SetDefaultGUIWidths();
                foreach (var prop in properties)
                    if ((prop.flags & (MaterialProperty.PropFlags.HideInInspector | MaterialProperty.PropFlags.PerRendererData)) == 0)
                        materialEditor.ShaderProperty(prop, T(prop.displayName));
                EditorGUILayout.Space();
                materialEditor.RenderQueueField();
                materialEditor.EnableInstancingField();
                materialEditor.DoubleSidedGIField();
                KawaiiStudioInspector.Footer("This shader is made for AKCESSIVE <3");
            }
        }
    }
}
