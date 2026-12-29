using UnityEngine;
using UnityEditor;

namespace KawaiiStudio.Shaders.Editor
{
    public class KS_ScreenLineGUI : ShaderGUI
    {
        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            using (KawaiiStudioSkin.Panel())
            {
                KawaiiStudioInspector.Banner("SCREEN LINE");
                base.OnGUI(materialEditor, properties);
                KawaiiStudioInspector.Footer("This shader is made for AKCESSIVE <3");
            }
        }
    }
}
