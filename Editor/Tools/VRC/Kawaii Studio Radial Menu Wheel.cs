using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using ControlType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType;

namespace KawaiiStudio.RadialMenu
{
    /// <summary>One slice of the wheel, ready to draw.</summary>
    public sealed class RadialSlice
    {
        public string label = "";      // TextMeshPro tags included
        public Texture2D icon;
        public ControlType type;
        public bool on;                // the toggle is on (at the start, or right now during a test)
        public float amount;           // dial of a radial, 0 to 1
        public string note;            // small text under the label
        public bool warning;           // the note is a problem
        internal Vector2 offset;       // a label placed by hand (<voffset>, <pos>), in wheel radii
        internal string text;          // the label as Unity's editor can draw it
    }

    public enum RadialHit { None, Hub, Back, QuickActions, Slice, Add }

    /// <summary>
    /// The radial menu as VRChat shows it: Back on top, Quick Actions next on the first page, then the buttons clockwise.
    ///
    /// Created by WiLLi, developer at Kawaii Studio.
    /// </summary>
    public sealed class RadialMenuWheel
    {
        private const float Inner = 0.345f;      // hub radius, in wheel radii
        private const float TextEm = 0.0347f;    // one TextMeshPro em, in wheel radii

        private static readonly Color Base = Hex(0x1B0F38), Rim = Hex(0x5238AE), Divider = Hex(0x3D2B85), HubFill = Hex(0x130B1F);
        private static readonly Color HoverIn = Hex(0x42247F), HoverOut = Hex(0x8F52EA), PickedIn = Hex(0x381F75), PickedOut = Hex(0x7540CC);
        private static readonly Color OnIn = Hex(0x1D3A66), OnOut = Hex(0x2F7FA8), WarnFill = Hex(0x3F1525), Ink = Hex(0xEBE1FF);
        // the wheel is dark in both editor themes, like the one in the game: its colours do not follow the theme
        private static readonly Color Mint = Hex(0x5CEBB3), Cyan = Hex(0x52D1FA), Orange = Hex(0xFF9E3D), Accent = Hex(0xA84DF5), Soft = Hex(0xC79BFB), Muted = Hex(0xA894C8);
        private static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        private readonly float[] _hover = new float[12];
        private double _last;
        private static GUIStyle _label, _shadow, _note, _hubTitle, _dial;

        private Vector2 _centre;
        private float _radius;
        private int _count, _first;
        private bool _add;

        public Vector2 Centre => _centre;
        public float Radius => _radius;
        public float HubRadius => _radius * Inner;

        public void Place(Rect area, int slices, bool firstPage, bool canAdd)
        {
            _centre = area.center;
            _radius = Mathf.Clamp(Mathf.Min(area.width, area.height) * 0.5f - 12f, 120f, 280f);
            _first = firstPage ? 2 : 1;
            _add = canAdd;
            _count = _first + slices + (canAdd ? 1 : 0);
        }

        /// <summary>What is under the mouse. <paramref name="slice"/> is the button's index for a slice.</summary>
        public RadialHit At(Vector2 mouse, out int slice)
        {
            slice = -1;
            Vector2 d = mouse - _centre;
            float distance = d.magnitude;
            if (distance <= _radius * Inner) return RadialHit.Hub;
            if (distance > _radius + 10f) return RadialHit.None;
            int at = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg + 90f + Step * 0.5f, 360f) / Step), 0, _count - 1);
            if (at == 0) return RadialHit.Back;
            if (at < _first) return RadialHit.QuickActions;
            if (_add && at == _count - 1) return RadialHit.Add;
            slice = at - _first;
            return RadialHit.Slice;
        }

        private float Step => 360f / _count;
        private Vector2 Around(int at, float radius)
        {
            float a = (-90f + at * Step) * Mathf.Deg2Rad;
            return _centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
        }

        /// <summary>True while a colour is still fading: the window should paint again.</summary>
        public bool Fading { get; private set; }

        public void Draw(IList<RadialSlice> slices, int picked, RadialHit hit, int hovered, string title, string count, bool firstPage, bool dropping, bool testing)
        {
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            int over = hit == RadialHit.Back ? 0 : hit == RadialHit.QuickActions ? 1 : hit == RadialHit.Add ? _count - 1 : hit == RadialHit.Slice ? hovered + _first : -1;
            float dt = Mathf.Clamp((float)(EditorApplication.timeSinceStartup - _last), 0f, 0.1f);
            _last = EditorApplication.timeSinceStartup;
            Fading = false;
            for (int i = 0; i < _hover.Length; i++)
            {
                float to = i == over ? 1f : 0f;
                _hover[i] = Mathf.MoveTowards(_hover[i], to, dt * 9f);
                Fading |= !Mathf.Approximately(_hover[i], to);
            }

            Color before = Handles.color;
            Handles.color = new Color(0.02f, 0.01f, 0.05f, 0.55f);
            Handles.DrawSolidDisc(_centre, Vector3.forward, _radius + 7f);
            Handles.color = Base;
            Handles.DrawSolidDisc(_centre, Vector3.forward, _radius + 1f);
            for (int at = 0; at < _count; at++)
            {
                bool isAdd = _add && at == _count - 1;
                RadialSlice s = at >= _first && !isAdd ? slices[at - _first] : null;
                bool isPicked = s != null && at - _first == picked;
                Color fill = s != null && s.warning ? WarnFill : Base;
                Color inner = fill, outer = fill;
                if (s != null && testing && s.on) { inner = OnIn; outer = OnOut; }
                if (isPicked) { inner = PickedIn; outer = PickedOut; }
                float h = isAdd && dropping ? Mathf.Max(0.6f, _hover[at]) : _hover[at];
                if (h > 0f) { inner = Color.Lerp(inner, HoverIn, h); outer = Color.Lerp(outer, HoverOut, h); }
                if (inner != Base || outer != Base) Wedge(at, inner, outer);
            }
            Handles.color = Divider;
            for (int at = 0; at < _count; at++)
            {
                float a = (-90f + (at - 0.5f) * Step) * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Handles.DrawAAPolyLine(1.3f, _centre + dir * _radius * Inner, _centre + dir * _radius);
            }
            Ring(_centre, _radius + 1.4f, 2.2f, dropping ? Cyan : testing ? Color.Lerp(Rim, Cyan, 0.5f) : Rim);
            for (int i = 0; i < slices.Count; i++)
                if (i == picked || slices[i].warning) Arc(_centre, _radius + 1.4f, -90f + (i + _first - 0.5f) * Step + 1f, -90f + (i + _first + 0.5f) * Step - 1f, 3f, slices[i].warning ? Orange : Soft);
            Hub(over, testing);

            bool titleTaken = false;
            Content(0, firstPage ? KawaiiMenuIcon.Home : KawaiiMenuIcon.Back, Loc("mc_back", "Back"));
            if (_first == 2) Content(1, KawaiiMenuIcon.Gear, Loc("mc_quick_actions", "Quick Actions"));
            for (int i = 0; i < slices.Count; i++) titleTaken |= Content(i + _first, slices[i], testing);
            if (_add) Content(_count - 1, KawaiiMenuIcon.Plus, KawaiiStudioLocalization.T("Add"));

            float w = _radius * Inner * 1.6f;
            if (!titleTaken)
            {
                GUI.Label(new Rect(_centre.x - w * 0.5f, _centre.y - 17f, w, 18f), title, _hubTitle);
                Text(new Rect(_centre.x - w * 0.5f, _centre.y + 1f, w, 16f), count, _note, Cyan);
            }
            Handles.color = before;
        }

        private static string Loc(string key, string english)
        {
            string value = KawaiiStudioLocalization.T(key);
            return value == key ? english : value;
        }

        // ── shapes ───────────────────────────────────────────────────────────────────────────────────────────────

        // the darkest band last: filled fans from the rim inwards, then the hub on top, leave no seam between two quads
        private void Wedge(int at, Color inner, Color outer)
        {
            const int bands = 26;
            float from = (-90f + (at - 0.5f) * Step) * Mathf.Deg2Rad;
            var start = new Vector3(Mathf.Cos(from), Mathf.Sin(from), 0f);
            for (int b = bands - 1; b >= 0; b--)
            {
                Handles.color = Color.Lerp(inner, outer, b / (float)(bands - 1));
                Handles.DrawSolidArc(_centre, Vector3.forward, start, Step, Mathf.Lerp(_radius * Inner, _radius, (b + 1f) / bands));
            }
        }

        private void Hub(int over, bool testing)
        {
            float r = _radius * Inner;
            Handles.color = HubFill;
            Handles.DrawSolidDisc(_centre, Vector3.forward, r);
            // the three rings of VRChat's cursor, leaning towards the slice under the mouse
            Vector2 c = over >= 0 ? Around(over, r * 0.36f * _hover[over]) : _centre;
            Color tint = testing ? Cyan : Accent;
            Ring(c, r * 0.56f, 1.6f, KawaiiStudioGUI.Fade(tint, 0.26f));
            Ring(c, r * 0.36f, 1.6f, KawaiiStudioGUI.Fade(tint, 0.34f));
            Ring(c, r * 0.17f, 1.6f, KawaiiStudioGUI.Fade(tint, 0.44f));
            Ring(_centre, r, 1.6f, testing ? Color.Lerp(Rim, Cyan, 0.4f) : Rim);
        }

        private static void Ring(Vector2 c, float radius, float width, Color color) => Arc(c, radius, 0f, 360f, width, color);

        private static void Arc(Vector2 c, float radius, float from, float to, float width, Color color)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(to - from) / 4f), 6, 90);
            var points = new Vector3[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float a = Mathf.Lerp(from, to, i / (float)n) * Mathf.Deg2Rad;
                points[i] = new Vector3(c.x + Mathf.Cos(a) * radius, c.y + Mathf.Sin(a) * radius, 0f);
            }
            Handles.color = color;
            Handles.DrawAAPolyLine(width, points);
        }

        // ── what is inside a slice ───────────────────────────────────────────────────────────────────────────────

        private enum KawaiiMenuIcon { Back, Home, Gear, Plus, Folder, Toggle, Button, Radial, Axes, Warning }

        private float IconSize => Mathf.Clamp(_radius * (1f - Inner) * (_count >= 9 ? 0.44f : 0.52f), 34f, 66f);
        private float LabelWidth => _count >= 9 ? _radius * 0.42f : _count >= 7 ? _radius * 0.50f : _radius * 0.58f;

        private void Content(int at, KawaiiMenuIcon icon, string label)
        {
            Vector2 c = Around(at, _radius * (1f + Inner) * 0.5f);
            float size = IconSize * (1f + 0.07f * _hover[at]);
            Icon(icon, c + new Vector2(0f, -9f), size * 0.40f, Color.Lerp(Ink, Color.white, _hover[at]), 0f);
            Text(new Rect(c.x - 60f, c.y + size * 0.5f - 7f, 120f, 16f), label, _label, Color.white);
        }

        /// <summary>Draws a button. True when its label sits in the middle of the wheel, where the page name would go.</summary>
        private bool Content(int at, RadialSlice s, bool testing)
        {
            if (s.text == null) Prepare(s);
            Vector2 c = Around(at, _radius * (1f + Inner) * 0.5f);
            float size = IconSize * (1f + 0.07f * _hover[at]), width = LabelWidth;
            bool placed = s.offset.sqrMagnitude > 0.001f;
            float height = placed || s.text.Length == 0 ? 0f : Mathf.Clamp(_label.CalcHeight(new GUIContent(s.text), width), 15f, 44f);
            c.y -= height > 19f ? 13f : height > 0f ? 8f : 0f;

            if (s.icon != null) GUI.DrawTexture(new Rect(c.x - size * 0.5f, c.y - size * 0.5f, size, size), s.icon, ScaleMode.ScaleToFit);
            else Icon(s.warning ? KawaiiMenuIcon.Warning : IconOf(s.type), c, size * 0.36f, s.warning ? Orange : s.on ? Mint : Ink, s.amount);
            Badge(c + new Vector2(size * 0.36f, size * 0.30f), Mathf.Clamp(size * 0.19f, 8f, 11.5f), s);
            if (testing && s.type == ControlType.RadialPuppet) Text(new Rect(c.x - 30f, c.y - 9f, 60f, 18f), Mathf.RoundToInt(s.amount * 100f) + "%", _hubTitle, Color.white);

            if (placed)
            {
                Vector2 to = c + new Vector2(s.offset.x, -s.offset.y) * _radius;
                float w = _radius * Inner * 1.7f;
                Text(new Rect(to.x - w * 0.5f, to.y - 24f, w, 48f), s.text, _label, Color.white);
                return (to - _centre).magnitude < _radius * Inner;
            }
            var under = new Rect(c.x - width * 0.5f, c.y + size * 0.5f + 1f, width, height + 1f);
            if (height > 0f) Text(under, s.text, _label, Color.white);
            if (!string.IsNullOrEmpty(s.note)) Text(new Rect(c.x - 60f, under.yMax - 2f, 120f, 13f), s.note, _note, s.warning ? Orange : Muted);
            return false;
        }

        private static KawaiiMenuIcon IconOf(ControlType type)
        {
            switch (type)
            {
                case ControlType.SubMenu: return KawaiiMenuIcon.Folder;
                case ControlType.Toggle: return KawaiiMenuIcon.Toggle;
                case ControlType.Button: return KawaiiMenuIcon.Button;
                case ControlType.RadialPuppet: return KawaiiMenuIcon.Radial;
                default: return KawaiiMenuIcon.Axes;
            }
        }

        // the small round mark VRChat puts on the corner of a button to tell its kind
        private static void Badge(Vector2 c, float r, RadialSlice s)
        {
            Handles.color = Hex(0x2A2636);
            Handles.DrawSolidDisc(c, Vector3.forward, r);
            Ring(c, r, 1.2f, s.on ? Mint : KawaiiStudioGUI.Fade(Ink, 0.45f));
            Handles.color = Color.white;
            float g = r * 0.5f;
            switch (s.type)
            {
                case ControlType.SubMenu:
                    for (int row = -1; row <= 1; row++) Handles.DrawAAPolyLine(1.7f, new Vector3(c.x - g, c.y + row * g * 0.8f), new Vector3(c.x + g, c.y + row * g * 0.8f));
                    break;
                case ControlType.Toggle:
                    var play = new[] { new Vector3(c.x - g * 0.6f, c.y - g), new Vector3(c.x + g, c.y), new Vector3(c.x - g * 0.6f, c.y + g), new Vector3(c.x - g * 0.6f, c.y - g) };
                    if (s.on) Handles.DrawAAConvexPolygon(play[0], play[1], play[2]); else Handles.DrawAAPolyLine(1.6f, play);
                    break;
                case ControlType.Button:
                    Handles.DrawSolidDisc(c, Vector3.forward, r * 0.36f);
                    break;
                case ControlType.RadialPuppet:
                    Arc(c, g, -60f, 220f, 1.8f, Color.white);
                    break;
                default:
                    Handles.DrawAAPolyLine(1.6f, new Vector3(c.x - g, c.y), new Vector3(c.x + g, c.y));
                    Handles.DrawAAPolyLine(1.6f, new Vector3(c.x, c.y - g), new Vector3(c.x, c.y + g));
                    break;
            }
        }

        private static void Icon(KawaiiMenuIcon icon, Vector2 c, float s, Color color, float amount)
        {
            Handles.color = color;
            Func<float, float, Vector3> p = (x, y) => new Vector3(c.x + x * s, c.y + y * s, 0f);
            switch (icon)
            {
                case KawaiiMenuIcon.Home:
                    Handles.DrawAAConvexPolygon(p(0f, -1.1f), p(1.15f, 0f), p(-1.15f, 0f));
                    Handles.DrawAAConvexPolygon(p(-0.8f, -0.06f), p(0.8f, -0.06f), p(0.8f, 1f), p(-0.8f, 1f));
                    Handles.color = Base;
                    Handles.DrawAAConvexPolygon(p(-0.24f, 0.36f), p(0.24f, 0.36f), p(0.24f, 1f), p(-0.24f, 1f));
                    break;
                case KawaiiMenuIcon.Back:
                    Arc(c + new Vector2(0.05f, 0.24f) * s, s * 0.62f, -95f, 75f, Mathf.Max(3f, s * 0.26f), color);
                    Handles.DrawAAConvexPolygon(p(-0.85f, -0.38f), p(0.05f, -0.92f), p(0.05f, 0.16f));
                    break;
                case KawaiiMenuIcon.Gear:
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 45f * Mathf.Deg2Rad;
                        Func<float, float, Vector3> tooth = (r, off) => p(Mathf.Cos(a + off) * r, Mathf.Sin(a + off) * r);
                        Handles.DrawAAConvexPolygon(tooth(0.7f, -0.26f), tooth(1.06f, -0.17f), tooth(1.06f, 0.17f), tooth(0.7f, 0.26f));
                    }
                    Handles.DrawSolidDisc(c, Vector3.forward, s * 0.8f);
                    Handles.color = Base;
                    Handles.DrawSolidDisc(c, Vector3.forward, s * 0.36f);
                    break;
                case KawaiiMenuIcon.Plus:
                    Handles.DrawAAPolyLine(3.4f, p(-0.75f, 0f), p(0.75f, 0f));
                    Handles.DrawAAPolyLine(3.4f, p(0f, -0.75f), p(0f, 0.75f));
                    break;
                case KawaiiMenuIcon.Folder:
                    Handles.DrawAAPolyLine(2.4f, p(-1f, -0.66f), p(-0.25f, -0.66f), p(-0.02f, -0.36f), p(1f, -0.36f), p(1f, 0.74f), p(-1f, 0.74f), p(-1f, -0.66f));
                    break;
                case KawaiiMenuIcon.Toggle:
                    Arc(c + new Vector2(-0.45f * s, 0f), s * 0.5f, 90f, 270f, 2.3f, color);
                    Arc(c + new Vector2(0.45f * s, 0f), s * 0.5f, -90f, 90f, 2.3f, color);
                    Handles.DrawAAPolyLine(2.3f, p(-0.45f, -0.5f), p(0.45f, -0.5f));
                    Handles.DrawAAPolyLine(2.3f, p(-0.45f, 0.5f), p(0.45f, 0.5f));
                    Handles.DrawSolidDisc(p(color == Mint ? 0.45f : -0.45f, 0f), Vector3.forward, s * 0.3f);
                    break;
                case KawaiiMenuIcon.Button:
                    Ring(c, s * 0.9f, 2.3f, color);
                    Handles.DrawSolidDisc(c, Vector3.forward, s * 0.46f);
                    break;
                case KawaiiMenuIcon.Radial:
                    Ring(c, s * 0.9f, 2.4f, KawaiiStudioGUI.Fade(color, 0.32f));
                    if (amount > 0.005f) Arc(c, s * 0.9f, -90f, -90f + 360f * Mathf.Clamp01(amount), 3.4f, Cyan);
                    break;
                case KawaiiMenuIcon.Axes:
                    Handles.DrawAAPolyLine(2.3f, p(-1f, 0f), p(1f, 0f));
                    Handles.DrawAAPolyLine(2.3f, p(0f, -1f), p(0f, 1f));
                    Ring(c, s * 0.42f, 2f, color);
                    break;
                default:
                    Handles.DrawAAPolyLine(2.4f, p(0f, -0.95f), p(1f, 0.8f), p(-1f, 0.8f), p(0f, -0.95f));
                    Handles.DrawAAPolyLine(2.6f, p(0f, -0.35f), p(0f, 0.25f));
                    Handles.DrawSolidDisc(p(0f, 0.52f), Vector3.forward, 1.8f);
                    break;
            }
        }

        // ── puppets, during a test ───────────────────────────────────────────────────────────────────────────────

        public void DrawDial(string label, float amount)
        {
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            Handles.color = Base;
            Handles.DrawSolidDisc(_centre, Vector3.forward, _radius + 1f);
            Handles.color = PickedOut;
            if (amount > 0.002f) Handles.DrawSolidArc(_centre, Vector3.forward, Vector3.down, Mathf.Clamp01(amount) * 360f, _radius);
            Ring(_centre, _radius + 1.4f, 2.4f, Cyan);
            Hub(-1, true);
            HubText(label, Mathf.RoundToInt(Mathf.Clamp01(amount) * 100f) + "%");
        }

        public void DrawStick(Vector2 stick, IList<string> axes)
        {
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            Handles.color = Base;
            Handles.DrawSolidDisc(_centre, Vector3.forward, _radius + 1f);
            Ring(_centre, _radius + 1.4f, 2.4f, Cyan);
            Handles.color = Divider;
            Handles.DrawAAPolyLine(1.4f, _centre + Vector2.left * _radius, _centre + Vector2.right * _radius);
            Handles.DrawAAPolyLine(1.4f, _centre + Vector2.up * _radius, _centre + Vector2.down * _radius);
            var sides = new[] { Vector2.down, Vector2.right, Vector2.up, Vector2.left };   // up, right, down, left on screen
            for (int i = 0; i < 4 && i < axes.Count; i++)
            {
                Vector2 at = _centre + sides[i] * _radius * 0.80f;
                Text(new Rect(at.x - 60f, at.y - 16f, 120f, 32f), KawaiiMenuRichText.ToImgui(axes[i], 11), _label, Color.white);
            }
            Vector2 knob = _centre + new Vector2(stick.x, -stick.y) * _radius * 0.62f;
            Handles.color = PickedOut;
            Handles.DrawSolidDisc(knob, Vector3.forward, 20f);
            Ring(knob, 20f, 2f, Cyan);
        }

        private void HubText(string label, string value)
        {
            float w = HubRadius * 1.7f;
            Text(new Rect(_centre.x - w * 0.5f, _centre.y - 24f, w, 24f), value, _dial, Color.white);
            Text(new Rect(_centre.x - w * 0.5f, _centre.y + 1f, w, 32f), KawaiiMenuRichText.ToImgui(label, 11), _label, Color.white);
        }

        // ── text ─────────────────────────────────────────────────────────────────────────────────────────────────

        private static readonly Regex Placed = new Regex(@"<(voffset|pos|space|indent)=\s*[""']?(-?[\d.]+)\s*(em|%|px)?[""']?\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A label moved by hand is a title written across the wheel, not a button that lacks its parameter.</summary>
        public static bool IsTitle(string label) => !string.IsNullOrEmpty(label) && Placed.IsMatch(label);

        /// <summary>
        /// GoGo Loco and others write their title in the middle of the wheel by pushing a label up with TextMeshPro tags: those
        /// tags mean nothing to Unity's editor, so the move is worked out here.
        /// </summary>
        private static void Prepare(RadialSlice s)
        {
            s.text = KawaiiMenuRichText.ToImgui(s.label ?? "", 11);
            s.offset = Vector2.zero;
            foreach (Match m in Placed.Matches(s.label ?? ""))
            {
                if (!float.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float n)) continue;
                string unit = m.Groups[3].Value.ToLowerInvariant();
                float amount = unit == "em" ? n * TextEm : unit == "%" ? 0f : n / 360f;
                if (m.Groups[1].Value.Equals("voffset", StringComparison.OrdinalIgnoreCase)) s.offset.y = amount; else s.offset.x += amount;
            }
        }

        private static void Text(Rect r, string text, GUIStyle style, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (style == _label)
            {
                _shadow.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
                GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), KawaiiMenuRichText.StripTags(text), _shadow);
            }
            Color before = GUI.contentColor;
            GUI.contentColor = color;
            GUI.Label(r, text, style);
            GUI.contentColor = before;
        }

        private static void Styles()
        {
            if (_label != null) return;
            _label = new GUIStyle { fontSize = 11, alignment = TextAnchor.UpperCenter, wordWrap = true, richText = true, clipping = TextClipping.Overflow, normal = { textColor = Color.white } };
            _shadow = new GUIStyle(_label) { richText = false };
            _note = new GUIStyle(_label) { fontSize = 9, fontStyle = FontStyle.Bold, wordWrap = false };
            _hubTitle = new GUIStyle(_label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false, richText = false, clipping = TextClipping.Clip };
            _dial = new GUIStyle(_label) { fontSize = 19, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
        }
    }
}
