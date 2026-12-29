using System;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio
{
    /// <summary>
    /// The Kawaii Studio look inside Unity's Inspector: the shader panels draw their banner, their folding sections and their
    /// community links here, so that all of them follow the windows. Put it inside "using (KawaiiStudioSkin.Panel())".
    /// </summary>
    public static class KawaiiStudioInspector
    {
        public static void Banner(string title, string subtitle = "by Kawaii Studio")
        {
            KawaiiStudioGUI.DrawBanner(title, KawaiiStudioLocalization.T(subtitle), KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(KawaiiStudioGUI.Space2);
        }

        /// <summary>A section that opens and closes with a click on its header.</summary>
        public static void Section(string title, ref bool open, Color accent, Action content)
        {
            GUILayout.Space(3f);
            Rect header = GUILayoutUtility.GetRect(0f, 28f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                bool lit = header.Contains(Event.current.mousePosition);
                KawaiiStudioGUI.DrawRounded(header, KawaiiStudioGUI.Fade(accent, open ? 0.22f : lit ? 0.16f : 0.10f), Color.clear, KawaiiStudioGUI.RadiusSm, 0);
                EditorGUI.DrawRect(new Rect(header.x, header.y + 3f, 4f, header.height - 6f), accent);
                EditorStyles.foldout.Draw(new Rect(header.x + 12f, header.y + 6f, 14f, 16f), GUIContent.none, false, false, open, false);
                GUI.Label(new Rect(header.x + 30f, header.y + 5f, header.width - 38f, 18f), title, KawaiiStudioGUI.H3);
            }
            EditorGUIUtility.AddCursorRect(header, MouseCursor.Link);
            if (GUI.Button(header, GUIContent.none, GUIStyle.none)) open = !open;
            if (!open) return;

            Rect body = EditorGUILayout.BeginVertical();
            EditorGUI.DrawRect(new Rect(body.x + 1f, body.y, 2f, body.height), KawaiiStudioGUI.Fade(accent, 0.35f));
            GUILayout.Space(5f);
            EditorGUI.indentLevel++;
            content();
            EditorGUI.indentLevel--;
            GUILayout.Space(5f);
            EditorGUILayout.EndVertical();
        }

        /// <summary>The community links under a shader panel, with an optional line of thanks.</summary>
        public static void Footer(string note = null)
        {
            GUILayout.Space(KawaiiStudioGUI.Space4);
            KawaiiStudioGUI.Separator();
            GUILayout.Space(KawaiiStudioGUI.Space2);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            Link("Discord", "https://discord.gg/xAeJrSAgqG");
            Link("Telegram", "https://t.me/kawaiistudio");
            Link("VRChat", "https://vrchat.com/home/group/grp_7bf987ee-2f4a-4eae-b9b5-c060b97250ab");
            Link("GitHub", "https://github.com/kawaiistudio/KSUnityTools");
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(KawaiiStudioGUI.Space1);
            var small = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { normal = { textColor = KawaiiStudioGUI.MutedTextColor } };
            if (!string.IsNullOrEmpty(note)) GUILayout.Label(KawaiiStudioLocalization.T(note), small);
            GUILayout.Label(KawaiiStudioLocalization.T("Powered by Kawaii Studio"), small);
        }

        private static void Link(string name, string url)
        {
            if (GUILayout.Button(name, KawaiiStudioGUI.LinkButtonStyle, GUILayout.ExpandWidth(false))) Application.OpenURL(url);
            EditorGUIUtility.AddCursorRect(GUILayoutUtility.GetLastRect(), MouseCursor.Link);
        }
    }
}
