using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using static KawaiiStudio.KawaiiStudioLocalization;

namespace KawaiiStudio.Shaders.Editor
{
    /// <summary>
    /// The bold headings a shader puts above its properties ([Header(...)]) are drawn by Unity, in
    /// English. This gives them the tool's language, for the Kawaii Studio panels that call it only.
    /// They live in Unity's private classes: where those differ, the headings stay in English.
    /// </summary>
    internal static class ShaderHeadings
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Dictionary<object, string> English = new Dictionary<object, string>();
        private static readonly MethodInfo HandlerOf;
        private static readonly FieldInfo Decorators, Heading;

        static ShaderHeadings()
        {
            Type handler = typeof(MaterialEditor).Assembly.GetType("UnityEditor.MaterialPropertyHandler");
            HandlerOf = handler?.GetMethod("GetHandler", Any, null, new[] { typeof(Shader), typeof(string) }, null);
            Decorators = handler?.GetField("m_DecoratorDrawers", Any);
            Heading = typeof(MaterialEditor).Assembly.GetType("UnityEditor.MaterialHeaderDecorator")?.GetField("header", Any);
        }

        public static void Translate(MaterialEditor editor, MaterialProperty[] properties)
        {
            if (HandlerOf == null || Decorators == null || Heading == null || Heading.FieldType != typeof(string)) return;
            Shader shader = editor.target is Material material ? material.shader : null;
            if (shader == null) return;
            foreach (var property in properties)
            {
                object handler = HandlerOf.Invoke(null, new object[] { shader, property.name });
                if (handler == null || !(Decorators.GetValue(handler) is List<MaterialPropertyDrawer> list)) continue;
                foreach (var drawer in list)
                {
                    if (drawer == null || drawer.GetType() != Heading.DeclaringType) continue;
                    if (!English.TryGetValue(drawer, out string text)) English[drawer] = text = (string)Heading.GetValue(drawer);
                    Heading.SetValue(drawer, T(text));
                }
            }
        }
    }

    /// <summary>
    /// The Kawaii Studio material inspector for the shaders that have no hand-written one
    /// (KSScreenShader, VR Stereo Display, KSVideoDecoder, screen overlay). Same look as the
    /// hand-written inspectors (BloodKiller, Vampire Eye, Hair): branded banner, coloured
    /// collapsible sections, community footer -- but the sections come from the shader itself:
    /// every [Header(...)] attribute in its Properties block opens one, properties before the
    /// first header land in "Settings", [HideInInspector] ones stay hidden, and the property
    /// drawers declared in the shader ([Enum], [Toggle], [NoScaleOffset]...) still apply.
    ///
    /// Per-shader knowledge lives in <see cref="Profiles"/>: title, accent, a hint line, and the
    /// two special cases -- the Video Decoder's 64 atlas slots (shown only when used, the Video
    /// Animator fills them) and the Stereo Display's mode float, drawn as a popup.
    /// </summary>
    public class KawaiiStudioShaderGUI : ShaderGUI
    {

        private sealed class Profile
        {
            public string Title;
            public string Subtitle = "by Kawaii Studio";
            public Color Accent;
            public string Hint;                                   // one line under the banner, or null
            public Dictionary<string, string[]> Popups;           // float property -> option names (index = value)
            public string AtlasPrefix;                            // "_MainTex": _MainTex, _MainTex1.. are atlas slots
        }

        private static readonly Dictionary<string, Profile> Profiles = new Dictionary<string, Profile>
        {
            {
                "Kawaii Studio/KSScreenShader", new Profile
                {
                    Title = "KS SCREEN SHADER", Accent = new Color(0.37f, 0.82f, 0.93f),
                    Hint = "Screen-space video overlay. The Video Animator writes the video's size into \"Video Width / Height\" " +
                           "so the picture keeps its aspect ratio; the VR and PC blocks place it on screen for each platform.",
                }
            },
            {
                "Kawaii Studio/VR Stereo Display Debug", new Profile
                {
                    Title = "VR STEREO DISPLAY", Accent = new Color(0.36f, 0.55f, 0.94f),
                    Hint = "Debug view of a stereo pair: one texture per eye, shown side by side, one eye only, or as an anaglyph.",
                    Popups = new Dictionary<string, string[]> { { "_DisplayMode", new[] { "Side by side", "Left eye only", "Right eye only", "Anaglyph" } } },
                }
            },
            {
                "Kawaii Studio/KSVideoDecoder", new Profile
                {
                    Title = "KS VIDEO DECODER", Accent = new Color(0.91f, 0.36f, 0.63f),
                    Hint = "Plays a video baked into texture atlases. Generated by the Video Animator (Kawaii Studio > Video Animator), " +
                           "which fills the atlas slots, the frame rate and the atlas size; \"Time\" is driven by the animation clip.",
                    AtlasPrefix = "_MainTex",
                }
            },
            {
                "rireal/screen overlay", new Profile
                {
                    Title = "SCREEN OVERLAY", Subtitle = "rireal · shipped with Kawaii Studio", Accent = new Color(0.96f, 0.66f, 0.23f),
                    Hint = "Draws its texture over everything up to \"Visible Distance\". Used by the Video Animator's overlay screens.",
                }
            },
        };

        private static readonly Profile Fallback = new Profile { Title = "KAWAII STUDIO SHADER", Accent = new Color(0.66f, 0.33f, 0.97f) };

        private static readonly Dictionary<string, bool> Foldouts = new Dictionary<string, bool>();

        private sealed class Section
        {
            public string Title;
            public List<MaterialProperty> Props = new List<MaterialProperty>();
        }

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            using (KawaiiStudioSkin.Panel()) DrawPanel(materialEditor, properties);
        }

        private void DrawPanel(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            ShaderHeadings.Translate(materialEditor, properties);
            var material = materialEditor.target as Material;
            Shader shader = material != null ? material.shader : null;
            Profile profile = shader != null && Profiles.TryGetValue(shader.name, out var p) ? p : Fallback;

            KawaiiStudioInspector.Banner(profile.Title, profile.Subtitle);
            if (!string.IsNullOrEmpty(profile.Hint))
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.HelpBox(T(profile.Hint), MessageType.None);
            }
            EditorGUILayout.Space(8);

            List<MaterialProperty> atlas;
            var sections = BuildSections(shader, properties, profile, out atlas);
            string key = shader != null ? shader.name : "?";
            int index = 0;
            foreach (var section in sections)
            {
                Color accent = index == 0 ? profile.Accent : Color.Lerp(profile.Accent, Color.white, 0.12f * (index % 4));
                DrawSection(key + "/" + section.Title, T(section.Title), accent, () =>
                {
                    foreach (var prop in section.Props) DrawProperty(materialEditor, prop, profile);
                });
                index++;
            }
            if (atlas != null && atlas.Count > 0) DrawAtlas(key, materialEditor, atlas, profile);

            EditorGUILayout.Space(10);
            DrawSection(key + "/__render", T("RENDERING"), KawaiiStudioGUI.AccentPurple, () =>
            {
                materialEditor.RenderQueueField();
                materialEditor.EnableInstancingField();
                materialEditor.DoubleSidedGIField();
            }, defaultOpen: false);

            KawaiiStudioInspector.Footer();
        }

        // ------------------------------------------------------------------ sections from the shader

        private static List<Section> BuildSections(Shader shader, MaterialProperty[] properties, Profile profile, out List<MaterialProperty> atlas)
        {
            var sections = new List<Section>();
            atlas = profile.AtlasPrefix != null ? new List<MaterialProperty>() : null;
            var current = new Section { Title = "SETTINGS" };
            sections.Add(current);

            for (int i = 0; i < properties.Length; i++)
            {
                MaterialProperty prop = properties[i];
                if ((prop.flags & MaterialProperty.PropFlags.HideInInspector) != 0) continue;

                // a [Header(X)] on this property opens a new section
                string header = HeaderOf(shader, prop.name);
                if (header != null)
                {
                    if (current.Props.Count == 0) current.Title = header;    // "SETTINGS" was never used: rename it
                    else { current = new Section { Title = header }; sections.Add(current); }
                }

                if (atlas != null && IsAtlasSlot(prop, profile.AtlasPrefix)) { atlas.Add(prop); continue; }
                current.Props.Add(prop);
            }
            sections.RemoveAll(s => s.Props.Count == 0);
            return sections;
        }

        private static readonly Dictionary<string, Dictionary<string, string>> HeaderCache = new Dictionary<string, Dictionary<string, string>>();

        /// <summary>The text of the [Header(...)] attribute declared on a property, or null.</summary>
        private static string HeaderOf(Shader shader, string propertyName)
        {
            if (shader == null) return null;
            if (!HeaderCache.TryGetValue(shader.name, out var map))
            {
                map = new Dictionary<string, string>();
                int n = shader.GetPropertyCount();
                for (int i = 0; i < n; i++)
                {
                    foreach (string attr in shader.GetPropertyAttributes(i))
                    {
                        // "Header(MAIN SETTINGS)" -> "MAIN SETTINGS"
                        if (attr.StartsWith("Header(", StringComparison.Ordinal) && attr.EndsWith(")", StringComparison.Ordinal))
                        {
                            map[shader.GetPropertyName(i)] = attr.Substring(7, attr.Length - 8).Trim().ToUpperInvariant();
                            break;
                        }
                    }
                }
                HeaderCache[shader.name] = map;
            }
            return map.TryGetValue(propertyName, out var h) ? h : null;
        }

        private static bool IsAtlasSlot(MaterialProperty prop, string prefix)
        {
            if (prop.type != MaterialProperty.PropType.Texture || !prop.name.StartsWith(prefix, StringComparison.Ordinal)) return false;
            string rest = prop.name.Substring(prefix.Length);
            return rest.Length == 0 || int.TryParse(rest, out _);
        }

        // ------------------------------------------------------------------ drawing

        private static void DrawProperty(MaterialEditor editor, MaterialProperty prop, Profile profile)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(10);
            if (profile.Popups != null && profile.Popups.TryGetValue(prop.name, out string[] options) && prop.type == MaterialProperty.PropType.Float)
            {
                EditorGUI.showMixedValue = prop.hasMixedValue;
                EditorGUI.BeginChangeCheck();
                int value = EditorGUILayout.Popup(T(prop.displayName), Mathf.Clamp(Mathf.RoundToInt(prop.floatValue), 0, options.Length - 1), Array.ConvertAll(options, T));
                if (EditorGUI.EndChangeCheck()) prop.floatValue = value;
                EditorGUI.showMixedValue = false;
            }
            else
            {
                editor.ShaderProperty(prop, T(prop.displayName));
            }
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawAtlas(string key, MaterialEditor editor, List<MaterialProperty> atlas, Profile profile)
        {
            int used = 0;
            foreach (var p in atlas) if (p.textureValue != null) used++;
            DrawSection(key + "/__atlas", TF("ATLAS TEXTURES  ({0} of {1} used)", used, atlas.Count), profile.Accent, () =>
            {
                EditorGUILayout.LabelField(T("Filled by the Video Animator. Empty slots after the last used one are hidden."), EditorStyles.miniLabel);
                // every used slot, then the first empty one (to add by hand)
                bool shownEmpty = false;
                foreach (var p in atlas)
                {
                    bool empty = p.textureValue == null;
                    if (empty && shownEmpty) continue;
                    if (empty) shownEmpty = true;
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Space(10);
                    editor.TexturePropertySingleLine(new GUIContent(p.displayName), p);
                    EditorGUILayout.EndHorizontal();
                }
            }, defaultOpen: used > 0);
        }

        private static void DrawSection(string key, string title, Color accent, Action content, bool defaultOpen = true)
        {
            if (!Foldouts.TryGetValue(key, out bool open)) open = defaultOpen;
            bool was = open;
            KawaiiStudioInspector.Section(title, ref open, accent, content);
            if (open != was) Foldouts[key] = open;
        }

    }
}
