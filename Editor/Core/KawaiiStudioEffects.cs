using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio
{
    /// <summary>
    /// The living layer of the Kawaii Studio look (2026-12): a soft light that follows the cursor, a few sparkles drifting
    /// down behind the content, a breathing glow behind the banner logo and two lights travelling along the banner's lower
    /// edge. Everything is drawn from three small procedural textures, repaint-only, and can be switched off from
    /// Kawaii Studio > Settings > Animated Effects (the window then looks exactly the same, only still).
    ///
    /// A window only animates while the mouse is over it or it has focus: the tick repaints that one window, at most
    /// ~30 times a second, and nothing else. Idle editors cost nothing.
    /// </summary>
    public static class KawaiiStudioEffects
    {
        private const string PrefKey = "KawaiiStudio.UI.AnimatedEffects";
        private const string MenuPath = "Kawaii Studio/Settings/Animated Effects";

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set => EditorPrefs.SetBool(PrefKey, value);
        }

        [MenuItem(MenuPath, false, 3000)]
        private static void ToggleMenu() => Enabled = !Enabled;

        [MenuItem(MenuPath, true)]
        private static bool ToggleMenuValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }

        // ── repaint driver ───────────────────────────────────────────────────────────────────────────────────────
        private static double _nextTick;
        private static readonly HashSet<int> Animated = new HashSet<int>();

        [InitializeOnLoadMethod]
        private static void Hook()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (!Enabled || Animated.Count == 0) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextTick) return;
            EditorWindow hovered = EditorWindow.mouseOverWindow;
            EditorWindow w = hovered != null && Animated.Contains(hovered.GetInstanceID()) ? hovered : EditorWindow.focusedWindow;
            _nextTick = now + (w == hovered ? 1.0 / 30.0 : 1.0 / 15.0);
            if (w != null && Animated.Contains(w.GetInstanceID()))
                w.Repaint();
        }

        /// <summary>Called by the background painter: the window being drawn takes part in the animation.</summary>
        internal static void Register()
        {
            EditorWindow w = EditorWindow.focusedWindow;
            EditorWindow h = EditorWindow.mouseOverWindow;
            // OnGUI has no handle on its window; the one being painted is the hovered or the focused one
            if (h != null && IsOurs(h)) Animated.Add(h.GetInstanceID());
            if (w != null && IsOurs(w)) Animated.Add(w.GetInstanceID());
        }

        /// <summary>For a window that says who it is (every one that draws through KawaiiStudioSkin.Window).</summary>
        internal static void Register(EditorWindow window) => Animated.Add(window.GetInstanceID());

        private static bool IsOurs(EditorWindow w)
        {
            string ns = w.GetType().Namespace;
            return ns != null && ns.StartsWith("KawaiiStudio");
        }

        private static float Now => (float)EditorApplication.timeSinceStartup;

        // ── procedural sprites ───────────────────────────────────────────────────────────────────────────────────
        private static Texture2D _glow, _diamond, _star;

        /// <summary>Soft round light: bright core, long smooth falloff, transparent edge.</summary>
        private static Texture2D Glow
        {
            get
            {
                if (_glow != null) return _glow;
                const int n = 64;
                _glow = NewTex(n);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                        float a = Mathf.Pow(1f - r, 2f) * 0.8f + Mathf.Exp(-10f * r * r) * 0.35f;
                        _glow.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(a)));
                    }
                _glow.Apply(false, true);
                return _glow;
            }
        }

        /// <summary>A small soft-edged diamond.</summary>
        private static Texture2D Diamond
        {
            get
            {
                if (_diamond != null) return _diamond;
                const int n = 32;
                _diamond = NewTex(n);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = Mathf.Abs((x + 0.5f) / n * 2f - 1f), dy = Mathf.Abs((y + 0.5f) / n * 2f - 1f);
                        float d = dx * 1.35f + dy;                          // a little taller than wide
                        float a = Mathf.Clamp01((1f - d) * 6f) + Mathf.Clamp01(1.4f - d) * 0.15f;
                        _diamond.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(a)));
                    }
                _diamond.Apply(false, true);
                return _diamond;
            }
        }

        /// <summary>A four-point twinkle.</summary>
        private static Texture2D Star
        {
            get
            {
                if (_star != null) return _star;
                const int n = 32;
                _star = NewTex(n);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = Mathf.Abs((x + 0.5f) / n * 2f - 1f), dy = Mathf.Abs((y + 0.5f) / n * 2f - 1f);
                        float arms = Mathf.Max(Mathf.Clamp01(1f - dx * 9f) * (1f - dy), Mathf.Clamp01(1f - dy * 9f) * (1f - dx));
                        float core = Mathf.Exp(-30f * (dx * dx + dy * dy));
                        _star.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(arms * 0.9f + core)));
                    }
                _star.Apply(false, true);
                return _star;
            }
        }

        private static Texture2D NewTex(int n)
        {
            return new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
        }

        private static void Sprite(Rect r, Texture2D tex, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
            GUI.color = old;
        }

        private static Rect Centered(Vector2 c, float w, float h) => new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h);

        // ── window background: cursor light + drifting sparkles ─────────────────────────────────────────────────
        private struct Sparkle
        {
            public float x, y0, speed, size, alpha, sway, phase, spin;
            public bool diamond;
        }

        private static Sparkle[] _sparkles;
        private static Vector2 _light;
        private static float _lightAlpha, _lastLightTime;

        private static Sparkle[] Sparkles
        {
            get
            {
                if (_sparkles != null) return _sparkles;
                var rng = new System.Random(0x6B53);   // the same sky every time
                _sparkles = new Sparkle[14];
                for (int i = 0; i < _sparkles.Length; i++)
                    _sparkles[i] = new Sparkle
                    {
                        x = (float)rng.NextDouble(),
                        y0 = (float)rng.NextDouble(),
                        speed = 14f + (float)rng.NextDouble() * 20f,
                        size = 7f + (float)rng.NextDouble() * 6f,
                        alpha = 0.18f + (float)rng.NextDouble() * 0.22f,
                        sway = 3f + (float)rng.NextDouble() * 6f,
                        phase = (float)rng.NextDouble() * 6.283f,
                        spin = ((float)rng.NextDouble() - 0.5f) * 40f,
                        diamond = i % 3 == 0
                    };
                return _sparkles;
            }
        }

        /// <summary>Paints the cursor light and the sparkles over the window background. Repaint-only.</summary>
        internal static void DrawBackground(Rect full)
        {
            if (!Enabled || Event.current == null || Event.current.type != EventType.Repaint || !EditorGUIUtility.isProSkin)
                return;
            Register();
            float t = Now;

            // cursor light: eased towards the mouse, fades out when the mouse leaves
            Vector2 mouse = Event.current.mousePosition;
            bool inside = full.Contains(mouse) && EditorWindow.mouseOverWindow != null;
            float dt = Mathf.Clamp(t - _lastLightTime, 0f, 0.1f);
            _lastLightTime = t;
            _light = Vector2.Lerp(_light, mouse, Mathf.Clamp01(dt * 16f));
            _lightAlpha = Mathf.MoveTowards(_lightAlpha, inside ? 1f : 0f, dt * 4f);
            if (_lightAlpha > 0.01f)
                Sprite(Centered(_light, 320f, 320f), Glow, new Color(0.62f, 0.32f, 0.98f, 0.16f * _lightAlpha));

            // sparkles drifting down, each on its own slow sway and spin
            foreach (Sparkle s in Sparkles)
            {
                float travel = full.height + 40f;
                float y = Mathf.Repeat(s.y0 * travel + t * s.speed, travel) - 20f;
                float x = s.x * full.width + Mathf.Sin(t * 0.7f + s.phase) * s.sway;
                Color c = s.diamond ? new Color(0.80f, 0.60f, 1f, s.alpha) : new Color(1f, 0.96f, 1f, s.alpha * 0.85f);
                Matrix4x4 m = GUI.matrix;
                Vector2 p = new Vector2(full.x + x, full.y + y);
                GUIUtility.RotateAroundPivot(s.diamond ? 0f : t * s.spin, p);
                Sprite(Centered(p, s.size, s.diamond ? s.size * 1.3f : s.size), s.diamond ? Diamond : Star, c);
                GUI.matrix = m;
            }
        }

        // ── banner: breathing glow behind the logo, lights travelling along the lower edge ─────────────────────
        internal static void DrawLogoGlow(Rect logo)
        {
            if (!Enabled || Event.current == null || Event.current.type != EventType.Repaint || !EditorGUIUtility.isProSkin)
                return;
            float breath = 0.5f + 0.5f * Mathf.Sin(Now * 2.1f);
            float size = logo.width * (1.45f + 0.15f * breath);
            Sprite(Centered(logo.center, size, size), Glow, new Color(0.66f, 0.30f, 0.96f, 0.30f + 0.18f * breath));
            Sprite(Centered(logo.center, size * 0.55f, size * 0.55f), Glow, new Color(1f, 0.95f, 1f, 0.10f + 0.08f * breath));
        }

        internal static void DrawBannerEdge(Rect banner, float radius)
        {
            if (!Enabled || Event.current == null || Event.current.type != EventType.Repaint || !EditorGUIUtility.isProSkin)
                return;
            Register();
            float t = Now;
            Rect clip = new Rect(banner.x + radius, banner.y, banner.width - radius * 2f, banner.height);
            GUI.BeginClip(clip);
            Edge(clip, t, 5.4f, 340f, 44f, 0.42f, false, 0f);
            Edge(clip, t, 8.6f, 250f, 34f, 0.30f, true, 2.3f);
            GUI.EndClip();
        }

        private static void Edge(Rect clip, float t, float period, float w, float h, float alpha, bool reverse, float phase)
        {
            float u = Mathf.Repeat(t / period, 1f);
            if (reverse) u = 1f - u;
            float cx = -w * 0.5f + (clip.width + w) * u;
            float k = 0.5f + 0.5f * Mathf.Sin(t * 0.8f + phase);    // magenta <-> cyan
            Color c = Color.Lerp(new Color(0.92f, 0.32f, 0.88f), new Color(0.32f, 0.82f, 0.98f), k);
            c.a = alpha;
            Sprite(new Rect(cx - w * 0.5f, clip.height - h * 0.5f, w, h), Glow, c);
        }
    }
}
