using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio
{
    /// <summary>
    /// Gives Unity's own controls (buttons, fields, lists, checkboxes, help boxes, sliders) the Kawaii Studio colours while one of
    /// our windows draws itself, and puts Unity's back right after. No tool has to restyle a control by hand:
    ///
    ///     private void OnGUI() { using (KawaiiStudioSkin.Window(this)) DrawWindow(); }     // background + controls
    ///     using (KawaiiStudioSkin.Page(this, "TITLE")) { ... }                              // the same with a title bar and margins
    ///     using (KawaiiStudioSkin.Panel()) { ... }                                          // a violet panel, for inspectors
    ///
    /// Dark editor skin only: the light one keeps Unity's controls. Unity's styles are shared by the whole editor, so the scope
    /// must always be closed: a "using" does it even when a button leaves the window through ExitGUI.
    /// </summary>
    public static class KawaiiStudioSkin
    {
        public struct Scope : IDisposable
        {
            private bool _open;
            private IDisposable _layout;   // Unity's own layout scope: it knows what to do when a button leaves through ExitGUI
            internal static Scope Open(Func<IDisposable> layout = null)
            {
                Enter();
                var scope = new Scope { _open = true };
                try { if (layout != null) scope._layout = layout(); }
                catch { Leave(); throw; }
                return scope;
            }
            public void Dispose()
            {
                if (!_open) return;
                _open = false;
                try { if (_layout != null) _layout.Dispose(); }
                finally { Leave(); }
            }
        }

        /// <summary>The whole look of a window: the violet background, then our colours on every control until the scope closes.</summary>
        public static Scope Window(EditorWindow window)
        {
            KawaiiStudioGUI.Initialize();
            KawaiiStudioEffects.Register(window);
            KawaiiStudioGUI.DrawWindowBackground(window.position);
            return Scope.Open();
        }

        /// <summary>Only the controls: for a window that draws its own background (Kawaii Studio Link, which stands alone, finds this by name).</summary>
        public static IDisposable Controls()
        {
            KawaiiStudioGUI.Initialize();
            return Scope.Open();
        }

        /// <summary>The look of a small window that has no banner: background, title bar, margins, controls.</summary>
        public static Scope Page(EditorWindow window, string title)
        {
            KawaiiStudioGUI.Initialize();
            KawaiiStudioEffects.Register(window);
            KawaiiStudioGUI.DrawWindowBackground(window.position);
            return Scope.Open(() =>
            {
                var page = new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(12, 12, 10, 12) });
                TitleBar(title);
                return page;
            });
        }

        /// <summary>A violet panel with our controls, for an inspector: the rest of the Inspector window stays Unity's.</summary>
        public static Scope Panel(string title = null)
        {
            KawaiiStudioGUI.Initialize();
            return Scope.Open(() =>
            {
                var panel = new EditorGUILayout.VerticalScope(PanelStyle);
                if (!string.IsNullOrEmpty(title)) TitleBar(title);
                return panel;
            });
        }

        private static GUIStyle _panelStyle;
        private static GUIStyle PanelStyle
        {
            get
            {
                if (_panelStyle == null || _panelStyle.normal.background == null || _panelPro != EditorGUIUtility.isProSkin)
                {
                    _panelPro = EditorGUIUtility.isProSkin;
                    _panelStyle = new GUIStyle
                    {
                        padding = new RectOffset(12, 10, 10, 12), margin = new RectOffset(0, 0, 4, 4), border = new RectOffset(10, 10, 10, 10),
                        normal = { background = KawaiiStudioGUI.GetRoundedTexture(_panelPro ? KawaiiStudioGUI.BaseBackground : KawaiiStudioGUI.BoxBackground, KawaiiStudioGUI.BorderColor, 8, 1) }
                    };
                }
                return _panelStyle;
            }
        }
        private static bool _panelPro;

        private static void TitleBar(string title)
        {
            Rect r = GUILayoutUtility.GetRect(0f, 28f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, KawaiiStudioGUI.GetHorizontalGradient(KawaiiStudioGUI.Fade(KawaiiStudioGUI.AccentColor, 0.38f), KawaiiStudioGUI.Fade(KawaiiStudioGUI.AccentColor, 0.04f)),
                    ScaleMode.StretchToFill, true, 0f, Color.white, 0f, KawaiiStudioGUI.RadiusSm);
                EditorGUI.DrawRect(new Rect(r.x, r.y + 4f, 3f, r.height - 8f), KawaiiStudioGUI.AccentColor);
                Texture2D logo = KawaiiStudioBranding.Logo;
                float x = r.x + 12f;
                if (logo != null) { GUI.DrawTexture(new Rect(x, r.y + 5f, 18f, 18f), logo, ScaleMode.ScaleToFit); x += 26f; }
                GUI.Label(new Rect(x, r.y + 5f, r.xMax - x, 18f), title, KawaiiStudioGUI.H3);
            }
            GUILayout.Space(KawaiiStudioGUI.Space2);
        }

        // ── what is swapped ──────────────────────────────────────────────────────────────────────────────────────

        private sealed class Look
        {
            public Texture2D Background;   // null = leave the image
            public Color Text;
        }

        private sealed class Swap
        {
            public GUIStyleState State;
            public Texture2D OldBackground; public Texture2D[] OldScaled; public Color OldText;
            public Look New;
        }

        private sealed class ShapeSwap { public GUIStyle Style; public RectOffset OldBorder, NewBorder, OldOverflow, NewOverflow; }

        private static readonly Texture2D[] None = new Texture2D[0];
        private static readonly List<Swap> Swaps = new List<Swap>();
        private static readonly List<ShapeSwap> Shapes = new List<ShapeSwap>();
        private static readonly HashSet<GUIStyle> Seen = new HashSet<GUIStyle>();
        private static GUISkin _builtFor;
        private static int _depth;
        private static bool _applied;

        [InitializeOnLoadMethod]
        private static void Hook()
        {
            // Unity keeps its styles through a script reload: never leave ours in them
            AssemblyReloadEvents.beforeAssemblyReload += Restore;
        }

        private static void Enter()
        {
            if (_depth++ > 0) return;
            if (!EditorGUIUtility.isProSkin || Event.current == null || GUI.skin == null) return;
            if (_builtFor != GUI.skin || Swaps.Count == 0 || Swaps[0].New.Background == null) Build();
            foreach (Swap s in Swaps)
            {
                if (s.New.Background != null) { s.State.background = s.New.Background; s.State.scaledBackgrounds = None; }
                s.State.textColor = s.New.Text;
            }
            foreach (ShapeSwap b in Shapes) { b.Style.border = b.NewBorder; b.Style.overflow = b.NewOverflow; }
            _applied = true;
        }

        private static void Leave()
        {
            if (--_depth > 0) return;
            _depth = 0;
            Restore();
        }

        private static void Restore()
        {
            if (!_applied) return;
            _applied = false;
            foreach (Swap s in Swaps)
            {
                if (s.New.Background != null) { s.State.background = s.OldBackground; s.State.scaledBackgrounds = s.OldScaled; }
                s.State.textColor = s.OldText;
            }
            foreach (ShapeSwap b in Shapes) { b.Style.border = b.OldBorder; b.Style.overflow = b.OldOverflow; }
        }

        // ── building the violet versions, once ───────────────────────────────────────────────────────────────────

        private const int R = 6;

        private static Texture2D Box(Color fill, Color rim) { return KawaiiStudioGUI.GetRoundedTexture(fill, rim, R, 1); }

        private static void Build()
        {
            Swaps.Clear();
            Shapes.Clear();
            Seen.Clear();
            _builtFor = GUI.skin;

            Color text = KawaiiStudioGUI.TextColor, soft = KawaiiStudioGUI.SubTextColor, accent = KawaiiStudioGUI.AccentColor;
            Color field = KawaiiStudioGUI.FieldBackground, rim = KawaiiStudioGUI.BorderColor, strong = KawaiiStudioGUI.BorderStrong;
            Color button = Color.Lerp(field, accent, 0.22f);

            // buttons: a dark tint of violet with a violet rim, brighter under the cursor, filled when pressed or on
            Look idle = new Look { Background = Box(button, strong), Text = text };
            Look hover = new Look { Background = Box(KawaiiStudioGUI.Lighten(button, 0.09f), accent), Text = Color.white };
            Look down = new Look { Background = Box(Color.Lerp(field, accent, 0.60f), accent), Text = Color.white };
            foreach (GUIStyle s in new[] { GUI.skin.button, EditorStyles.miniButton, EditorStyles.miniButtonLeft, EditorStyles.miniButtonMid,
                                           EditorStyles.miniButtonRight, EditorStyles.toolbarButton,
                                           GUI.skin.FindStyle("buttonleft"), GUI.skin.FindStyle("buttonmid"), GUI.skin.FindStyle("buttonright") })   // the parts of a GUILayout.Toolbar
                Add(s, idle, hover, down, down);

            // lists look like buttons but keep their arrow, which sits in the image: a rim that shows it is drawn by hand
            Look list = new Look { Background = Popup(button, strong, soft), Text = text };
            Look listHover = new Look { Background = Popup(KawaiiStudioGUI.Lighten(button, 0.09f), accent, Color.white), Text = Color.white };
            foreach (GUIStyle s in new[] { EditorStyles.popup, EditorStyles.toolbarPopup, EditorStyles.toolbarDropDown, EditorStyles.layerMaskField })
                Add(s, list, listHover, listHover, listHover, new RectOffset(R, 18, R, R));

            // fields: a dark well, violet rim, brighter while typing
            Look well = new Look { Background = Box(field, rim), Text = text };
            Look wellHover = new Look { Background = Box(field, strong), Text = text };
            Look wellFocus = new Look { Background = Box(field, accent), Text = Color.white };
            foreach (GUIStyle s in new[] { EditorStyles.textField, EditorStyles.textArea, EditorStyles.numberField, GUI.skin.textField, GUI.skin.textArea,
                                           EditorStyles.objectField })
                Add(s, well, wellHover, wellFocus, wellFocus);

            // panels and messages
            Look panel = new Look { Background = Box(new Color(field.r, field.g, field.b, 0.75f), rim), Text = soft };
            foreach (GUIStyle s in new[] { EditorStyles.helpBox, GUI.skin.box, GUI.skin.FindStyle("GroupBox"), GUI.skin.FindStyle("FrameBox") })
                Add(s, panel, panel, panel, panel);
            foreach (string name in new[] { "RL Background", "RL Header", "RL Empty Header", "RL Footer" }) Add(GUI.skin.FindStyle(name), panel, panel, panel, panel);
            Look bar = new Look { Background = Box(KawaiiStudioGUI.BoxBackground, rim), Text = soft };
            Add(EditorStyles.toolbar, bar, bar, bar, bar);

            // titles that open and close: Unity's one keeps its arrow in the image, the boxed one draws it on top
            Color title = Color.Lerp(field, accent, 0.30f), titleHover = Color.Lerp(field, accent, 0.42f);
            Look shut = new Look { Background = Title(title, soft, false), Text = text }, shutHover = new Look { Background = Title(titleHover, Color.white, false), Text = Color.white };
            Look open = new Look { Background = Title(title, soft, true), Text = text };
            Add(EditorStyles.foldoutHeader, shut, shutHover, shutHover, open, new RectOffset(16, 5, 14, 3));
            Look boxed = new Look { Background = KawaiiStudioGUI.GetRoundedTexture(title, Color.clear, 4, 0), Text = text };
            Add(GUI.skin.FindStyle("ShurikenModuleTitle"), boxed, boxed, boxed, boxed);

            // search fields: the same well, with the glass in the part that does not stretch
            Look search = new Look { Background = Search(field, rim, soft), Text = text }, searchFocus = new Look { Background = Search(field, accent, text), Text = Color.white };
            Add(EditorStyles.toolbarSearchField, search, search, searchFocus, searchFocus, new RectOffset(16, 7, 0, 0));

            // picture slots (textures of a material)
            foreach (string name in new[] { "ObjectFieldThumb", "ObjectFieldMiniThumb" }) Add(GUI.skin.FindStyle(name), well, wellHover, wellFocus, wellFocus);

            // progress
            Add(GUI.skin.FindStyle("ProgressBarBack"), well, well, well, well);
            Look filled = new Look { Background = Box(KawaiiStudioGUI.Darken(accent, 0.25f), accent), Text = Color.white };
            Add(GUI.skin.FindStyle("ProgressBarBar"), filled, filled, filled, filled);

            // checkboxes and sliders
            Check(EditorStyles.toggle, field, strong, accent);
            Check(GUI.skin.toggle, field, strong, accent);
            Look knob = new Look { Background = Dot(accent), Text = text }, knobHover = new Look { Background = Dot(KawaiiStudioGUI.AccentSoft), Text = text };
            Add(GUI.skin.horizontalSliderThumb, knob, knobHover, knobHover, knobHover, new RectOffset(0, 0, 0, 0), new RectOffset(1, 1, 1, 1));
            Look line = new Look { Background = Flat(strong), Text = text };
            Add(GUI.skin.horizontalSlider, line, line, line, line, new RectOffset(1, 1, 1, 1), new RectOffset(0, 0, -8, 8));   // 2 px high, moved to the middle of the row

            // the small round button of an object field: it stays at the top of a tall field, round
            Look pick = new Look { Background = Picker(button, soft), Text = text }, pickHover = new Look { Background = Picker(KawaiiStudioGUI.Lighten(button, 0.12f), Color.white), Text = text };
            Add(GUI.skin.FindStyle("ObjectFieldButton"), pick, pickHover, pickHover, pickHover, new RectOffset(0, 0, 15, 0));

            // scroll bars: a thin violet pill on a quiet track
            Color grip = KawaiiStudioGUI.Fade(accent, 0.65f), quiet = new Color(field.r, field.g, field.b, 0.55f);
            Look track = new Look { Background = Flat(quiet), Text = text };
            Look tall = new Look { Background = Pill(true, grip), Text = text }, tallHover = new Look { Background = Pill(true, accent), Text = text };
            Look wide = new Look { Background = Pill(false, grip), Text = text }, wideHover = new Look { Background = Pill(false, accent), Text = text };
            Add(GUI.skin.verticalScrollbar, track, track, track, track, new RectOffset(1, 1, 1, 1), GUI.skin.verticalScrollbar.overflow);
            Add(GUI.skin.horizontalScrollbar, track, track, track, track, new RectOffset(1, 1, 1, 1), GUI.skin.horizontalScrollbar.overflow);
            Add(GUI.skin.verticalScrollbarThumb, tall, tallHover, tallHover, tallHover, new RectOffset(0, 0, 7, 7));
            Add(GUI.skin.horizontalScrollbarThumb, wide, wideHover, wideHover, wideHover, new RectOffset(7, 7, 0, 0));

            // words
            foreach (GUIStyle s in new[] { EditorStyles.label, EditorStyles.miniLabel, EditorStyles.wordWrappedLabel, EditorStyles.wordWrappedMiniLabel, GUI.skin.label,
                                           EditorStyles.foldout })
                Words(s, soft);
            foreach (GUIStyle s in new[] { EditorStyles.boldLabel, EditorStyles.largeLabel, EditorStyles.whiteLabel, EditorStyles.miniBoldLabel })
                Words(s, text);
            Words(EditorStyles.centeredGreyMiniLabel, KawaiiStudioGUI.MutedTextColor);
            Words(EditorStyles.linkLabel, KawaiiStudioGUI.AccentSoft);
        }

        private static void Add(GUIStyle s, Look normal, Look hover, Look active, Look on, RectOffset border = null, RectOffset overflow = null)
        {
            if (s == null || !Seen.Add(s)) return;   // the same style can answer to two names
            Remember(s.normal, normal); Remember(s.hover, hover); Remember(s.active, active); Remember(s.focused, active == on ? hover : active);
            Remember(s.onNormal, on); Remember(s.onHover, on); Remember(s.onActive, on); Remember(s.onFocused, on);
            Shape(s, border ?? new RectOffset(R, R, R, R), overflow ?? new RectOffset(0, 0, 0, 0));
        }

        private static void Shape(GUIStyle s, RectOffset border, RectOffset overflow)
        {
            // copies: what a style returns is a live view of itself, not the values it had
            Shapes.Add(new ShapeSwap { Style = s, OldBorder = Copy(s.border), NewBorder = Copy(border), OldOverflow = Copy(s.overflow), NewOverflow = Copy(overflow) });
        }

        private static RectOffset Copy(RectOffset r) { return new RectOffset(r.left, r.right, r.top, r.bottom); }

        private static void Words(GUIStyle s, Color color)
        {
            if (s == null || !Seen.Add(s)) return;
            Look plain = new Look { Text = color }, lit = new Look { Text = KawaiiStudioGUI.AccentSoft };
            Remember(s.normal, plain); Remember(s.hover, plain); Remember(s.active, plain); Remember(s.focused, lit);
            Remember(s.onNormal, plain); Remember(s.onHover, plain); Remember(s.onActive, plain); Remember(s.onFocused, lit);
        }

        private static void Check(GUIStyle s, Color field, Color rim, Color accent)
        {
            if (s == null || !Seen.Add(s)) return;
            Color soft = KawaiiStudioGUI.SubTextColor, text = KawaiiStudioGUI.TextColor;
            Look off = new Look { Background = CheckBox(field, rim, false), Text = soft }, offHover = new Look { Background = CheckBox(field, accent, false), Text = text };
            Look on = new Look { Background = CheckBox(accent, accent, true), Text = text };
            Remember(s.normal, off); Remember(s.hover, offHover); Remember(s.active, offHover); Remember(s.focused, offHover);
            Remember(s.onNormal, on); Remember(s.onHover, on); Remember(s.onActive, on); Remember(s.onFocused, on);
            Shape(s, new RectOffset(15, 0, 15, 0), new RectOffset(0, 0, -2, 0));
        }

        private static void Remember(GUIStyleState state, Look look)
        {
            Swaps.Add(new Swap { State = state, OldBackground = state.background, OldScaled = state.scaledBackgrounds, OldText = state.textColor, New = look });
        }

        // ── small images ─────────────────────────────────────────────────────────────────────────────────────────

        private static Texture2D Paint(string key, int w, int h, Func<float, float, Color> pixel)
        {
            return KawaiiStudioGUI.Cached("skin|" + key, () =>
            {
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) t.SetPixel(x, y, pixel(x + 0.5f, h - y - 0.5f));
                t.Apply(false, true);
                return t;
            });
        }

        private static float RoundedDistance(float x, float y, float w, float h, float r)
        {
            float dx = Mathf.Abs(x - w * 0.5f) - (w * 0.5f - r), dy = Mathf.Abs(y - h * 0.5f) - (h * 0.5f - r);
            return new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            float t = Mathf.Clamp01(Vector2.Dot(p - a, b - a) / (b - a).sqrMagnitude);
            return (p - Vector2.Lerp(a, b, t)).magnitude;
        }

        private static Color Over(Color top, Color under)
        {
            float a = top.a + under.a * (1f - top.a);
            return a < 0.001f ? Color.clear : new Color((top.r * top.a + under.r * under.a * (1f - top.a)) / a, (top.g * top.a + under.g * under.a * (1f - top.a)) / a,
                (top.b * top.a + under.b * under.a * (1f - top.a)) / a, a);
        }

        private static Color Rounded(float x, float y, float w, float h, float r, Color fill, Color rim)
        {
            float d = RoundedDistance(x, y, w, h, r);
            fill.a *= Mathf.Clamp01(0.5f - d);
            rim.a *= Mathf.Clamp01(0.5f - d) * Mathf.Clamp01(1.5f + d);
            return Over(rim, fill);
        }

        /// <summary>A rounded box with a small arrow on its right, the arrow outside the part that stretches.</summary>
        private static Texture2D Popup(Color fill, Color rim, Color arrow)
        {
            const int W = 48, H = 18;
            return Paint("list" + fill + rim, W, H, (x, y) =>
            {
                Vector2 p = new Vector2(x, y), tip = new Vector2(W - 9f, 11f);
                float d = Mathf.Min(SegmentDistance(p, new Vector2(W - 12f, 8f), tip), SegmentDistance(p, tip, new Vector2(W - 6f, 8f)));
                Color a = arrow; a.a *= Mathf.Clamp01(1.2f - d);
                return Over(a, Rounded(x, y, W, H, R, fill, rim));
            });
        }

        /// <summary>A title bar with its arrow, turned down when open; the arrow stays in the corner that does not stretch.</summary>
        private static Texture2D Title(Color fill, Color arrow, bool open)
        {
            return Paint("title" + fill + arrow + open, 40, 18, (x, y) =>
            {
                Vector2 p = new Vector2(x, y), a = open ? new Vector2(4.5f, 7f) : new Vector2(6f, 5.5f), tip = open ? new Vector2(8f, 10.5f) : new Vector2(9.5f, 9f), b = open ? new Vector2(11.5f, 7f) : new Vector2(6f, 12.5f);
                Color c = arrow; c.a *= Mathf.Clamp01(1.2f - Mathf.Min(SegmentDistance(p, a, tip), SegmentDistance(p, tip, b)));
                return Over(c, Rounded(x, y, 40f, 18f, 4f, fill, Color.clear));
            });
        }

        private static Texture2D Search(Color fill, Color rim, Color glass)
        {
            return Paint("search" + fill + rim, 40, 14, (x, y) =>
            {
                Vector2 p = new Vector2(x, y);
                float ring = Mathf.Abs((p - new Vector2(7.5f, 6f)).magnitude - 2.7f), handle = SegmentDistance(p, new Vector2(9.6f, 8.1f), new Vector2(11.6f, 10.1f));
                Color c = glass; c.a *= Mathf.Clamp01(1.1f - Mathf.Min(ring, handle));
                return Over(c, Rounded(x, y, 40f, 14f, 5f, fill, rim));
            });
        }

        private static Texture2D CheckBox(Color fill, Color rim, bool on)
        {
            return Paint("check" + fill + rim + on, 16, 16, (x, y) =>
            {
                if (x > 14f || y > 14f) return Color.clear;
                Color c = Rounded(x, y, 14f, 14f, 4f, fill, rim);
                if (!on) return c;
                Vector2 p = new Vector2(x, y), low = new Vector2(6f, 9.8f);
                float d = Mathf.Min(SegmentDistance(p, new Vector2(3.6f, 7.2f), low), SegmentDistance(p, low, new Vector2(10.4f, 4.4f)));
                return Over(new Color(1f, 1f, 1f, Mathf.Clamp01(1.3f - d)), c);
            });
        }

        private static Texture2D Flat(Color color) { return Paint("flat" + color, 4, 4, (x, y) => color); }

        private static Texture2D Pill(bool tall, Color color)
        {
            return tall ? Paint("pill" + color, 12, 20, (x, y) => Rounded(x - 3f, y - 1f, 6f, 18f, 3f, color, Color.clear))
                        : Paint("pillw" + color, 20, 12, (x, y) => Rounded(x - 1f, y - 3f, 18f, 6f, 3f, color, Color.clear));
        }

        private static Texture2D Picker(Color fill, Color ring)
        {
            return Paint("pick" + fill + ring, 18, 17, (x, y) =>
            {
                float d = new Vector2(x - 9f, y - 8f).magnitude;
                Color c = ring; c.a *= Mathf.Max(Mathf.Clamp01(1.1f - Mathf.Abs(d - 4.5f)), Mathf.Clamp01(1.9f - d));
                return Over(c, fill);
            });
        }

        private static Texture2D Dot(Color color)
        {
            return Paint("dot" + color, 12, 12, (x, y) => Rounded(x, y, 12f, 12f, 6f, color, Color.white));
        }
    }
}
