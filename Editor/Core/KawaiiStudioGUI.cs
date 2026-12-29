using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio
{
    /// <summary>
    /// The Kawaii Studio design system.
    ///
    /// Every window in the toolset draws through this class so they share one
    /// identity: one spacing scale, one type ramp, one accent, one set of
    /// containers and controls.
    ///
    /// Everything is theme-aware. Unity ships a dark and a light editor skin, and
    /// a UI that only reads well in one of them is a bug, so all colours resolve
    /// through EditorGUIUtility.isProSkin and every cached style and texture is
    /// rebuilt when the user switches skin.
    ///
    /// All textures are generated procedurally and flagged HideAndDontSave, so the
    /// look costs nothing on disk and leaks nothing across assembly reloads.
    /// </summary>
    public static class KawaiiStudioGUI
    {
        // ─────────────────────────────────────────────────────────────────
        //  SPACING SCALE — one 4pt grid instead of scattered magic numbers
        // ─────────────────────────────────────────────────────────────────
        public const float Space1 = 4f;
        public const float Space2 = 8f;
        public const float Space3 = 12f;
        public const float Space4 = 16f;
        public const float Space5 = 24f;
        public const float Space6 = 32f;

        public const int RadiusSm = 4;
        public const int RadiusMd = 8;
        public const int RadiusLg = 12;

        public const float ButtonHeight = 32f;
        public const float BannerHeight = 140f;

        private static bool Pro => EditorGUIUtility.isProSkin;

        private static Color Hex(int rgb, float a = 1f)
        {
            return new Color(
                ((rgb >> 16) & 0xFF) / 255f,
                ((rgb >> 8) & 0xFF) / 255f,
                (rgb & 0xFF) / 255f,
                a);
        }

        // ─────────────────────────────────────────────────────────────────
        //  COLOUR TOKENS
        //  These used to be `static readonly` fields. They are properties now
        //  so they can follow the editor skin; read access is unchanged for
        //  every existing caller.
        // ─────────────────────────────────────────────────────────────────
        public static Color BaseBackground => Pro ? Hex(0x140A22) : Hex(0xF2F0F6);
        public static Color BaseBackgroundTop => Pro ? Hex(0x1C0D2E) : Hex(0xFAF8FD);
        public static Color BaseBackgroundBottom => Pro ? Hex(0x08050D) : Hex(0xE9E6F0);

        /// <summary>Raised container surface (cards, sections).</summary>
        public static Color BoxBackground => Pro ? Hex(0x1E1132) : Hex(0xFFFFFF);

        /// <summary>Recessed surface (inputs, logs, wells).</summary>
        public static Color FieldBackground => Pro ? Hex(0x120A1F) : Hex(0xF4F2F8);

        public static Color BorderColor => Pro ? Hex(0x7533B8, 0.45f) : new Color(0f, 0f, 0f, 0.11f);
        public static Color BorderStrong => Pro ? Hex(0x8A45D6, 0.70f) : new Color(0f, 0f, 0f, 0.18f);

        // Light skin needs darker, more saturated values to hold contrast on white.
        public static Color AccentColor => Pro ? Hex(0xA84DF5) : Hex(0x7C3AED);
        public static Color AccentSoft => Pro ? Hex(0xC79BFB) : Hex(0x9061F9);
        public static Color SuccessColor => Pro ? Hex(0x5CEBB3) : Hex(0x059669);
        public static Color WarningColor => Pro ? Hex(0xFF9E3D) : Hex(0xB45309);
        public static Color ErrorColor => Pro ? Hex(0xE03D5C) : Hex(0xDC2626);

        public static Color TextColor => Pro ? Hex(0xF4EEFF) : Hex(0x1E1A26);
        public static Color SubTextColor => Pro ? Hex(0xD6BFF5) : Hex(0x6B6478);
        public static Color MutedTextColor => Pro ? Hex(0xA894C8) : Hex(0x938C9F);

        /// <summary>Readable foreground on top of the accent colour.</summary>
        public static Color OnAccent => Color.white;

        // ── Vivid per-section accents ─────────────────────────────────────
        // The signature "colour-coded section" look: each section can carry its own
        // accent (header tint + rail + button), so a window reads as a set of distinct,
        // labelled panels rather than one flat purple wall. Tuned vivid for the dark skin
        // and pulled a little darker on the light skin so they hold contrast on white.
        public static Color AccentPink   => Pro ? Hex(0xEB52E0) : Hex(0xC93A80);
        public static Color AccentCyan   => Pro ? Hex(0x52D1FA) : Hex(0x1C93B8);
        public static Color AccentGreen  => Pro ? Hex(0x5CEBB3) : Hex(0x0E9E52);
        public static Color AccentOrange => Pro ? Hex(0xFF9E3D) : Hex(0xC9720C);
        public static Color AccentBlue   => Pro ? Hex(0x5B8DEF) : Hex(0x2C5FD0);
        public static Color AccentPurple => AccentColor;

        /// <summary>Rotation of accents for auto-colouring successive sections.</summary>
        public static Color[] AccentPalette => new[]
            { AccentPurple, AccentCyan, AccentPink, AccentGreen, AccentOrange, AccentBlue };

        /// <summary>Pick a stable accent from the rotation (e.g. by section index).</summary>
        public static Color AccentAt(int index)
        {
            var p = AccentPalette;
            return p[((index % p.Length) + p.Length) % p.Length];
        }

        public static Color Lighten(Color c, float amount) => Color.Lerp(c, Color.white, Mathf.Clamp01(amount));
        public static Color Darken(Color c, float amount) => Color.Lerp(c, Color.black, Mathf.Clamp01(amount));
        public static Color Fade(Color c, float alpha) => new Color(c.r, c.g, c.b, alpha);

        // ─────────────────────────────────────────────────────────────────
        //  STYLE CACHE
        // ─────────────────────────────────────────────────────────────────
        private static bool _stylesBuilt;
        private static bool _builtForPro;

        private static GUIStyle _section, _title, _subTitle, _button, _linkButton;
        private static GUIStyle _label, _infoLabel, _box, _h1, _h2, _h3, _body, _mono, _pill;

        private static bool NeedsRebuild =>
            !_stylesBuilt || _builtForPro != Pro || _section == null || _section.normal.background == null;

        public static GUIStyle SectionStyle { get { Initialize(); return _section; } }
        public static GUIStyle TitleStyle { get { Initialize(); return _title; } }
        public static GUIStyle SubTitleStyle { get { Initialize(); return _subTitle; } }
        public static GUIStyle ButtonStyle { get { Initialize(); return _button; } }
        public static GUIStyle LinkButtonStyle { get { Initialize(); return _linkButton; } }
        public static GUIStyle LabelStyle { get { Initialize(); return _label; } }
        public static GUIStyle InfoLabelStyle { get { Initialize(); return _infoLabel; } }
        public static GUIStyle BoxStyle { get { Initialize(); return _box; } }

        public static GUIStyle H1 { get { Initialize(); return _h1; } }
        public static GUIStyle H2 { get { Initialize(); return _h2; } }
        public static GUIStyle H3 { get { Initialize(); return _h3; } }
        public static GUIStyle Body { get { Initialize(); return _body; } }
        public static GUIStyle Mono { get { Initialize(); return _mono; } }
        public static GUIStyle PillStyle { get { Initialize(); return _pill; } }

        /// <summary>
        /// Builds the style cache. Safe to call every frame; it rebuilds only on
        /// first use, after a skin change, or when Unity has destroyed the
        /// generated textures behind our back.
        /// </summary>
        public static void Initialize()
        {
            if (!NeedsRebuild) return;

            // GUI.skin is only valid inside a GUI context. Bail quietly and retry
            // on the next OnGUI pass rather than throwing.
            if (Event.current == null || GUI.skin == null) return;

            // Skin flipped: every cached texture is now the wrong palette.
            if (_builtForPro != Pro)
            {
                TextureCache.Clear();
                TintedButtons.Clear();
            }

            _section = new GUIStyle
            {
                padding = new RectOffset((int)Space4, (int)Space4, (int)Space4, (int)Space4),
                margin = new RectOffset(0, 0, (int)Space2, (int)Space2),
                border = new RectOffset(RadiusLg, RadiusLg, RadiusLg, RadiusLg)
            };
            _section.normal.background = GetRoundedTexture(BoxBackground, BorderColor, RadiusLg, 1);

            _box = new GUIStyle
            {
                padding = new RectOffset((int)Space3, (int)Space3, (int)Space3, (int)Space3),
                margin = new RectOffset(0, 0, (int)Space1, (int)Space1),
                border = new RectOffset(RadiusMd, RadiusMd, RadiusMd, RadiusMd)
            };
            _box.normal.background = GetRoundedTexture(FieldBackground, BorderColor, RadiusMd, 1);

            _h1 = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 19,
                normal = { textColor = TextColor },
                margin = new RectOffset(0, 0, (int)Space1, (int)Space2)
            };

            _h2 = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13,
                normal = { textColor = TextColor },
                margin = new RectOffset(0, 0, (int)Space1, (int)Space1)
            };

            _h3 = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 10,
                normal = { textColor = SubTextColor },
                margin = new RectOffset(0, 0, (int)Space1, (int)Space1)
            };

            _body = new GUIStyle(EditorStyles.label)
            {
                fontSize = 12,
                wordWrap = true,
                richText = true,
                normal = { textColor = TextColor }
            };

            _mono = new GUIStyle(EditorStyles.miniLabel)
            {
                fontSize = 10,
                wordWrap = false,
                normal = { textColor = SubTextColor }
            };

            _title = _h1;

            _subTitle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 11,
                normal = { textColor = SubTextColor },
                wordWrap = true
            };

            _label = new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = AccentColor },
                fontStyle = FontStyle.Bold
            };

            _infoLabel = new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = SubTextColor },
                fontSize = 11,
                wordWrap = true
            };

            _button = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                fixedHeight = ButtonHeight,
                padding = new RectOffset((int)Space4, (int)Space4, 0, 0),
                margin = new RectOffset(0, 0, (int)Space1, (int)Space1),
                border = new RectOffset(RadiusMd, RadiusMd, RadiusMd, RadiusMd),
                alignment = TextAnchor.MiddleCenter
            };
            OwnImages(_button);
            _button.clipping = TextClipping.Overflow;          // a word too long for a narrow button uses its margins
            _button.overflow = new RectOffset(-2, -2, 0, 0);   // two buttons side by side do not touch
            _button.normal.background = GetRoundedTexture(AccentColor, Color.clear, RadiusMd, 0);
            _button.normal.textColor = OnAccent;
            _button.hover.background = GetRoundedTexture(Lighten(AccentColor, 0.10f), Color.clear, RadiusMd, 0);
            _button.hover.textColor = OnAccent;
            _button.active.background = GetRoundedTexture(Darken(AccentColor, 0.12f), Color.clear, RadiusMd, 0);
            _button.active.textColor = OnAccent;
            _button.focused.background = _button.normal.background;
            _button.focused.textColor = OnAccent;

            _linkButton = new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = AccentColor },
                hover = { textColor = AccentSoft },
                fontSize = 11,
                fontStyle = FontStyle.Bold
            };

            _pill = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                fontSize = 9,
                padding = new RectOffset((int)Space2, (int)Space2, 1, 1)
            };

            _builtForPro = Pro;
            _stylesBuilt = true;
        }

        // ─────────────────────────────────────────────────────────────────
        //  WINDOW CHROME
        // ─────────────────────────────────────────────────────────────────

        /// <summary>Paints the window background gradient. Repaint-only.</summary>
        public static void DrawWindowBackground(Rect position)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            Rect full = new Rect(0, 0, position.width, position.height);

            // One cached 1x64 gradient stretched over the window, replacing the 28
            // EditorGUI.DrawRect calls this issued on every single repaint.
            GUI.DrawTexture(full, GetVerticalGradient(BaseBackgroundTop, BaseBackgroundBottom), ScaleMode.StretchToFill);

            // Faint accent hairline along the top edge for depth.
            EditorGUI.DrawRect(new Rect(full.x, full.y, full.width, 1f), Fade(AccentColor, 0.35f));

            // the living layer: cursor light and drifting sparkles (Kawaii Studio > Settings > Animated Effects)
            KawaiiStudioEffects.DrawBackground(full);
        }

        /// <summary>
        /// Product banner: logo, title, subtitle and a version pill.
        /// bannerBg is optional; without it a generated accent gradient is used,
        /// which is what ships now (the 13 MB banner PNG is no longer bundled).
        /// </summary>
        public static void DrawBanner(string title, string subtitle, string version, Texture2D logo = null, Texture2D bannerBg = null)
            => DrawBanner(title, subtitle, version, logo, bannerBg, BannerHeight);

        /// <summary>The same banner, lower: for a window whose own work needs the height.</summary>
        public static void DrawBanner(string title, string subtitle, string version, Texture2D logo, Texture2D bannerBg, float height)
        {
            Initialize();
            GUILayout.Space(Space2);

            Rect banner = GUILayoutUtility.GetRect(0, height, GUILayout.ExpandWidth(true));
            banner.x += Space2;
            banner.width -= Space2 * 2f;

            if (Event.current != null && Event.current.type == EventType.Repaint)
            {
                // Rounded card underneath, so the corners stay soft even behind the art.
                DrawRounded(banner, BoxBackground, BorderColor, RadiusLg, 1);

                if (bannerBg != null)
                {
                    // Show the artwork itself, filling the header. Instead of the old flat
                    // 55% black veil (which dimmed the art into a muddy sliver), lay a
                    // horizontal gradient over it: near-opaque on the leading edge so the
                    // logo/title/subtitle stay crisp, fading to clear on the trailing edge
                    // so the art reads at full strength on the right.
                    Rect inner = new Rect(banner.x + 1f, banner.y + 1f, banner.width - 2f, banner.height - 2f);
                    GUI.DrawTexture(inner, bannerBg, ScaleMode.ScaleAndCrop);

                    Color shade = Pro ? new Color(0.05f, 0.04f, 0.07f) : new Color(0.10f, 0.09f, 0.13f);
                    GUI.DrawTexture(inner, GetHorizontalGradient(Fade(shade, 0.92f), Fade(shade, 0f)),
                        ScaleMode.StretchToFill, true);
                    if (Pro)
                    {
                        // the living layer on the artwork too: a hairline and the travelling lights on the lower edge
                        EditorGUI.DrawRect(new Rect(inner.x, inner.yMax - 1f, inner.width, 1f), Hex(0xA84DF5, 0.55f));
                        KawaiiStudioEffects.DrawBannerEdge(inner, 0f);
                    }
                }
                else
                {
                    Rect inner = new Rect(banner.x + 1f, banner.y + 1f, banner.width - 2f, banner.height - 2f);
                    if (Pro)
                    {
                        // a purple -> near-black band, drawn with the card's own rounded corners
                        GUI.DrawTexture(inner, GetBannerBand(), ScaleMode.StretchToFill, true, 0f, Color.white, 0f, RadiusLg - 1f);
                        EditorGUI.DrawRect(new Rect(inner.x + RadiusLg, inner.yMax - 1f, inner.width - RadiusLg * 2f, 1f), Hex(0xA84DF5, 0.55f));
                        KawaiiStudioEffects.DrawBannerEdge(inner, RadiusLg);
                    }
                    else
                        GUI.DrawTexture(inner,
                            GetHorizontalGradient(Fade(AccentColor, 0.16f), Fade(AccentColor, 0f)),
                            ScaleMode.StretchToFill, true);
                }

                // Accent rail down the leading edge.
                EditorGUI.DrawRect(new Rect(banner.x, banner.y + RadiusLg, Pro ? 4f : 3f, banner.height - RadiusLg * 2f), AccentColor);
            }

            float logoSize = Mathf.Min(76f, height - 20f);
            float textX = banner.x + Space5;

            if (logo != null)
            {
                Rect logoRect = new Rect(banner.x + Space5, banner.y + (height - logoSize) * 0.5f, logoSize, logoSize);
                KawaiiStudioEffects.DrawLogoGlow(logoRect);
                GUI.DrawTexture(logoRect, logo, ScaleMode.ScaleToFit);
                textX = logoRect.xMax + Space4;
            }

            float textW = Mathf.Max(40f, banner.xMax - textX - Space4);

            // Vertically centre the title + subtitle block within the taller banner.
            // a subtitle that needs two lines, as some languages do, gets them
            float subH = string.IsNullOrEmpty(subtitle) ? 0f : Mathf.Clamp(SubTitleStyle.CalcHeight(new GUIContent(subtitle), textW), 20f, 36f);
            float blockH = 30f + (subH > 0f ? subH + 4f : 0f);
            float blockY = banner.y + (height - blockH) * 0.5f;
            // the artwork is dark in both themes: light words on it, even with Unity's light theme
            bool onArt = bannerBg != null && !Pro;
            GUIStyle titleStyle = onArt ? new GUIStyle(H1) { normal = { textColor = Color.white } } : H1;
            GUIStyle subtitleStyle = onArt ? new GUIStyle(SubTitleStyle) { normal = { textColor = new Color(1f, 1f, 1f, 0.80f) } } : SubTitleStyle;
            BannerText(new Rect(textX, blockY, textW, 30f), title ?? string.Empty, titleStyle, bannerBg != null);
            if (!string.IsNullOrEmpty(subtitle))
                BannerText(new Rect(textX, blockY + 30f, textW, subH), subtitle, subtitleStyle, bannerBg != null);

            if (!string.IsNullOrEmpty(version))
            {
                var content = new GUIContent("v" + version);
                Vector2 size = PillStyle.CalcSize(content);
                Rect pill = new Rect(banner.xMax - size.x - Space4, banner.y + Space3, size.x + Space2, 18f);
                DrawPill(pill, content.text, AccentColor);
            }

            GUILayout.Space(Space3);
        }

        /// <summary>
        /// A titled container. The workhorse layout primitive; tools call it ~21 times,
        /// so both existing signatures are preserved. The header is a tinted, accent-railed
        /// bar (the colour-coded look) rather than a bare label.
        /// </summary>
        public static void DrawSection(string title, Action content, Texture2D icon = null)
            => DrawSectionCore(title, AccentColor, icon, content);

        /// <summary>Section with its own accent colour, for the colour-coded panel look.</summary>
        public static void DrawSection(string title, Color accent, Action content)
            => DrawSectionCore(title, accent, null, content);

        private static void DrawSectionCore(string title, Color accent, Texture2D icon, Action content)
        {
            Initialize();
            Rect panel = EditorGUILayout.BeginVertical(Pro ? SectionPanelStyle : SectionStyle);
            if (Pro && Event.current != null && Event.current.type == EventType.Repaint && panel.height > 2f)
            {
                // a translucent violet panel lit from the top, with a hairline rim (rounded)
                GUI.DrawTexture(panel, GetVerticalGradient(Hex(0x2A1648, 0.86f), Hex(0x120B20, 0.92f)), ScaleMode.StretchToFill, true, 0f, Color.white, 0f, RadiusLg);
                GUI.DrawTexture(panel, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, BorderColor, 1f, RadiusLg);
            }

            if (!string.IsNullOrEmpty(title))
            {
                Rect header = GUILayoutUtility.GetRect(0, 26f, GUILayout.ExpandWidth(true));
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    // Tinted header fill + a solid accent rail down the leading edge.
                    DrawRounded(header, Fade(accent, Pro ? 0.20f : 0.13f), Color.clear, RadiusSm, 0);
                    EditorGUI.DrawRect(new Rect(header.x, header.y + 3f, 4f, header.height - 6f), accent);
                }

                float textX = header.x + Space3 + 4f;
                if (icon != null)
                {
                    GUI.DrawTexture(new Rect(header.x + Space3 + 4f, header.y + 6f, 14f, 14f), icon, ScaleMode.ScaleToFit);
                    textX += 18f;
                }

                GUI.Label(new Rect(textX, header.y + 4f, header.width - (textX - header.x) - Space2, 18f),
                    title, SectionHeaderStyle);

                GUILayout.Space(Space3);
            }

            content?.Invoke();

            EditorGUILayout.EndVertical();
            GUILayout.Space(Space1);
        }

        private static GUIStyle _sectionPanel;
        /// <summary>The section's padding and margins without a background: the panel is painted by DrawSectionCore.</summary>
        private static GUIStyle SectionPanelStyle
        {
            get
            {
                if (_sectionPanel == null || _sectionPanel.padding.left != SectionStyle.padding.left)
                {
                    _sectionPanel = new GUIStyle(SectionStyle);
                    _sectionPanel.normal.background = null;
                }
                return _sectionPanel;
            }
        }

        /// <summary>The banner's band: purple on the leading edge, near black on the trailing one.</summary>
        private static Texture2D GetBannerBand()
        {
            return Cached("band|v1", () =>
            {
                const int w = 128;
                var t = new Texture2D(w, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                Color c0 = Hex(0x611A9E, 0.95f), c1 = Hex(0x240A3D, 0.95f), c2 = Hex(0x0D0814, 0.95f);
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    t.SetPixel(x, 0, u < 0.42f ? Color.Lerp(c0, c1, u / 0.42f) : Color.Lerp(c1, c2, (u - 0.42f) / 0.58f));
                }
                t.Apply(false, false);
                return t;
            });
        }

        private static GUIStyle _sectionHeader;
        private static GUIStyle SectionHeaderStyle
        {
            get
            {
                Initialize();
                if (_sectionHeader == null)
                    _sectionHeader = new GUIStyle(EditorStyles.boldLabel)
                    {
                        fontSize = 12,
                        normal = { textColor = Pro ? Hex(0xEBD6FF) : TextColor }
                    };
                _sectionHeader.normal.textColor = Pro ? Hex(0xEBD6FF) : TextColor;
                return _sectionHeader;
            }
        }

        /// <summary>Labelled checkbox; the label is clickable too.</summary>
        public static bool DrawToggle(string label, bool value)
        {
            Initialize();
            EditorGUILayout.BeginHorizontal();

            bool newValue = EditorGUILayout.Toggle(value, GUILayout.Width(16f));
            GUILayout.Space(Space1);

            var style = new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = value ? TextColor : SubTextColor },
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft
            };

            Rect labelRect = GUILayoutUtility.GetRect(new GUIContent(label), style, GUILayout.Height(18f));
            GUI.Label(labelRect, label, style);
            EditorGUIUtility.AddCursorRect(labelRect, MouseCursor.Link);
            if (Event.current != null && Event.current.type == EventType.MouseDown &&
                labelRect.Contains(Event.current.mousePosition))
            {
                newValue = !value;
                Event.current.Use();
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            return newValue;
        }

        public static void DrawFooter()
        {
            Initialize();
            GUILayout.FlexibleSpace();
            GUILayout.Space(Space4);

            Separator();

            GUILayout.Space(Space2);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();

            DrawSocialLink("Discord", "https://discord.gg/xAeJrSAgqG");
            GUILayout.Label("·", new GUIStyle(EditorStyles.label) { normal = { textColor = MutedTextColor } });
            DrawSocialLink("GitHub", "https://github.com/kawaiistudio/KSUnityTools");

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(Space1);
            GUILayout.Label(KawaiiStudioLocalization.T("Powered by Kawaii Studio"),
                new GUIStyle(EditorStyles.centeredGreyMiniLabel) { normal = { textColor = MutedTextColor } });
            GUILayout.Space(Space2);
        }

        private static void DrawSocialLink(string name, string url)
        {
            if (GUILayout.Button(name, LinkButtonStyle, GUILayout.ExpandWidth(false)))
                Application.OpenURL(url);
            EditorGUIUtility.AddCursorRect(GUILayoutUtility.GetLastRect(), MouseCursor.Link);
        }

        // ─────────────────────────────────────────────────────────────────
        //  CONTROLS
        // ─────────────────────────────────────────────────────────────────

        /// <summary>Filled accent button. One main action per view.</summary>
        public static bool PrimaryButton(string label, params GUILayoutOption[] options)
        {
            Initialize();
            return GUILayout.Button(label, ButtonStyle, options);
        }

        /// <summary>Outlined button for secondary actions.</summary>
        public static bool SecondaryButton(string label, params GUILayoutOption[] options)
        {
            Initialize();
            return GUILayout.Button(label, TintedButton(FieldBackground, TextColor, BorderStrong), options);
        }

        /// <summary>Destructive action; reserve for things the user cannot undo.</summary>
        public static bool DangerButton(string label, params GUILayoutOption[] options)
        {
            Initialize();
            return GUILayout.Button(label, TintedButton(ErrorColor, Color.white, Color.clear), options);
        }

        /// <summary>
        /// Big filled action button in an arbitrary accent — the primary "do the thing"
        /// control (scan, convert, generate). Defaults to a 40px tall button; pass layout
        /// options to override. Carries the same hover/active feedback as the other buttons.
        /// </summary>
        public static bool ActionButton(string label, Color accent, params GUILayoutOption[] options)
        {
            Initialize();
            if (options == null || options.Length == 0)
                options = new[] { GUILayout.Height(40f) };
            return GUILayout.Button(label, TintedButton(accent, OnAccent, Color.clear), options);
        }

        /// <summary>
        /// Full-width verdict/status panel: a bold title over an optional subtitle on a
        /// solid accent field. For scan results and pass/fail outcomes (the big green
        /// "SAFE" / red "NOT SAFE" style).
        /// </summary>
        public static void StatusBanner(string title, string subtitle, Color accent)
        {
            Initialize();
            bool hasSub = !string.IsNullOrEmpty(subtitle);
            // white cannot be read on the light green of a good result
            Color ink = 0.299f * accent.r + 0.587f * accent.g + 0.114f * accent.b > 0.62f ? new Color(0.063f, 0.039f, 0.125f) : Color.white;

            Rect r = EditorGUILayout.BeginVertical();
            if (Event.current != null && Event.current.type == EventType.Repaint)
                DrawRounded(r, accent, Fade(Lighten(accent, 0.25f), 0.55f), RadiusMd, 2);

            GUILayout.Space(hasSub ? 10f : 9f);
            GUILayout.Label(title,
                new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 17,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = ink }
                }, GUILayout.Height(26f));

            if (hasSub)
                GUILayout.Label(subtitle,
                    new GUIStyle(EditorStyles.label)
                    {
                        fontSize = 11,
                        alignment = TextAnchor.MiddleCenter,
                        wordWrap = true,
                        padding = new RectOffset(10, 10, 0, 0),
                        normal = { textColor = Fade(ink, 0.9f) }
                    });
            GUILayout.Space(hasSub ? 8f : 9f);
            EditorGUILayout.EndVertical();

            GUILayout.Space(Space2);
        }

        private static readonly Dictionary<string, GUIStyle> TintedButtons = new Dictionary<string, GUIStyle>();

        /// <summary>
        /// For a style made from one of Unity's own: on a screen scaled to 125 % and more Unity draws the large pictures that
        /// style came with, grey ones, in place of the background it was given.
        /// </summary>
        public static void OwnPictures(GUIStyle style)
        {
            foreach (var state in new[] { style.normal, style.hover, style.active, style.focused, style.onNormal, style.onHover, style.onActive, style.onFocused })
                state.scaledBackgrounds = new Texture2D[0];
        }

        private static GUIStyle TintedButton(Color fill, Color text, Color border)
        {
            string key = $"{Key(fill)}|{Key(text)}|{Key(border)}|{(Pro ? 1 : 0)}";
            if (TintedButtons.TryGetValue(key, out GUIStyle cached) &&
                cached != null && cached.normal.background != null)
                return cached;

            if (Pro && text == OnAccent && fill.a > 0.9f && border.a <= 0f)
            {
                // the Kawaii Studio app's own buttons: a dark tint of the colour, a coloured rim, a light coloured label
                text = Lighten(fill, 0.35f);
                border = Fade(fill, 0.85f);
                fill = Color.Lerp(Hex(0x120A1F), fill, 0.22f);
            }
            int bt = border.a > 0f ? 1 : 0;
            var style = new GUIStyle(ButtonStyle);
            style.normal.background = GetRoundedTexture(fill, border, RadiusMd, bt);
            style.normal.textColor = text;
            style.hover.background = GetRoundedTexture(Lighten(fill, 0.08f), border, RadiusMd, bt);
            style.hover.textColor = text;
            style.active.background = GetRoundedTexture(Darken(fill, 0.10f), border, RadiusMd, bt);
            style.active.textColor = text;
            style.focused.background = style.normal.background;
            style.focused.textColor = text;

            TintedButtons[key] = style;
            return style;
        }

        public static void Separator()
        {
            Rect r = GUILayoutUtility.GetRect(0, 1f, GUILayout.ExpandWidth(true));
            if (Event.current != null && Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(r, BorderColor);
        }

        /// <summary>Small rounded label drawn into an explicit rect.</summary>
        public static void DrawPill(Rect rect, string text, Color color)
        {
            Initialize();
            if (Event.current != null && Event.current.type == EventType.Repaint)
                DrawRounded(rect, Fade(color, 0.20f), Fade(color, 0.55f), 6, 1);

            GUI.Label(rect, text, new GUIStyle(PillStyle) { normal = { textColor = color } });
        }

        /// <summary>Inline pill inside a layout flow.</summary>
        public static void Badge(string text, Color color)
        {
            Initialize();
            Vector2 size = PillStyle.CalcSize(new GUIContent(text));
            Rect r = GUILayoutUtility.GetRect(size.x + Space2, 16f, GUILayout.Width(size.x + Space2));
            DrawPill(r, text, color);
        }

        public enum MessageKind { Info, Success, Warning, Error }

        public static Color ColorFor(MessageKind kind)
        {
            switch (kind)
            {
                case MessageKind.Success: return SuccessColor;
                case MessageKind.Warning: return WarningColor;
                case MessageKind.Error: return ErrorColor;
                default: return AccentColor;
            }
        }

        private static string GlyphFor(MessageKind kind)
        {
            switch (kind)
            {
                case MessageKind.Success: return "✓";
                case MessageKind.Warning: return "!";
                case MessageKind.Error: return "✕";
                default: return "i";
            }
        }

        /// <summary>Words over the artwork: a dark outline keeps them readable without dimming the picture.</summary>
        private static void BannerText(Rect rect, string text, GUIStyle style, bool outline)
        {
            if (outline && Event.current != null && Event.current.type == EventType.Repaint)
            {
                var dark = new GUIStyle(style) { normal = { textColor = new Color(0.04f, 0.02f, 0.07f, 0.55f) } };
                for (int x = -2; x <= 2; x++)
                    for (int y = -2; y <= 2; y++)
                        if ((x != 0 || y != 0) && Mathf.Abs(x) + Mathf.Abs(y) < 4) dark.Draw(new Rect(rect.x + x, rect.y + y, rect.width, rect.height), text, false, false, false, false);
            }
            GUI.Label(rect, text, style);
        }

        private static readonly GUIStyle BannerPadding = new GUIStyle { padding = new RectOffset(0, 0, 4, 4) };   // the words do not touch the rim

        /// <summary>
        /// Inline status banner. Prefer this over EditorUtility.DisplayDialog for
        /// validation: it does not steal focus and stays visible while the user
        /// fixes the problem.
        /// </summary>
        public static void Banner(string message, MessageKind kind = MessageKind.Info)
        {
            Initialize();
            Color c = ColorFor(kind);

            Rect r = EditorGUILayout.BeginVertical(BannerPadding);
            if (Event.current != null && Event.current.type == EventType.Repaint)
            {
                DrawRounded(r, Fade(c, Pro ? 0.12f : 0.10f), Fade(c, 0.40f), RadiusMd, 1);
                EditorGUI.DrawRect(new Rect(r.x + 1f, r.y + RadiusSm, 3f, Mathf.Max(0f, r.height - RadiusSm * 2f)), c);
            }

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(Space4);
            GUILayout.Label(GlyphFor(kind), new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = c },
                fontStyle = FontStyle.Bold,
                fixedWidth = 14f
            });
            GUILayout.Label(message, new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = TextColor },
                fontSize = 11,
                wordWrap = true
            });
            GUILayout.FlexibleSpace();
            GUILayout.Space(Space2);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
            GUILayout.Space(Space2);
        }

        /// <summary>Big number over a caption, for scan results and totals.</summary>
        public static void StatTile(string value, string caption, Color accent, float width = 0f)
        {
            Initialize();
            GUILayoutOption[] opts = width > 0f
                ? new[] { GUILayout.Width(width) }
                : new[] { GUILayout.ExpandWidth(true) };

            Rect r = EditorGUILayout.BeginVertical(opts);
            if (Event.current != null && Event.current.type == EventType.Repaint)
                DrawRounded(r, FieldBackground, BorderColor, RadiusMd, 1);

            GUILayout.Space(Space2);
            GUILayout.Label(value, new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 16,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = accent }
            });
            GUILayout.Label(caption, new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = SubTextColor }
            });
            GUILayout.Space(Space2);

            EditorGUILayout.EndVertical();
        }

        /// <summary>Slim progress track; t is 0..1.</summary>
        public static void ProgressBar(float t, string label = null, Color? color = null)
        {
            Initialize();
            Color c = color ?? AccentColor;
            t = Mathf.Clamp01(t);

            Rect r = GUILayoutUtility.GetRect(0, 6f, GUILayout.ExpandWidth(true));
            if (Event.current != null && Event.current.type == EventType.Repaint)
            {
                DrawRounded(r, FieldBackground, BorderColor, 3, 1);
                if (t > 0f)
                {
                    Rect fill = new Rect(r.x, r.y, Mathf.Max(6f, r.width * t), r.height);
                    DrawRounded(fill, c, Color.clear, 3, 0);
                }
            }

            if (!string.IsNullOrEmpty(label))
            {
                GUILayout.Space(Space1);
                GUILayout.Label(label, new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = SubTextColor } });
            }
        }

        /// <summary>Centred placeholder for "nothing here yet" states.</summary>
        public static void EmptyState(string title, string hint, string actionLabel = null, Action action = null)
        {
            Initialize();
            GUILayout.Space(Space5);

            GUILayout.Label(title, new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = SubTextColor }
            });

            if (!string.IsNullOrEmpty(hint))
            {
                GUILayout.Label(hint, new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                    normal = { textColor = MutedTextColor }
                });
            }

            if (!string.IsNullOrEmpty(actionLabel) && action != null)
            {
                GUILayout.Space(Space3);
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (SecondaryButton(actionLabel, GUILayout.Width(200f))) action.Invoke();
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }

            GUILayout.Space(Space5);
        }

        /// <summary>Label left, value right, on one baseline.</summary>
        public static void KeyValueRow(string key, string value, Color? valueColor = null)
        {
            Initialize();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(key, new GUIStyle(EditorStyles.label) { normal = { textColor = SubTextColor }, fontSize = 11 });
            GUILayout.FlexibleSpace();
            GUILayout.Label(value, new GUIStyle(EditorStyles.label)
            {
                normal = { textColor = valueColor ?? TextColor },
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight
            });
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>Segmented control; returns the selected index.</summary>
        public static int Tabs(int selected, string[] labels)
        {
            Initialize();
            if (labels == null || labels.Length == 0) return selected;

            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < labels.Length; i++)
            {
                bool active = i == selected;
                var style = new GUIStyle(EditorStyles.miniButtonMid)
                {
                    fontSize = 11,
                    fontStyle = active ? FontStyle.Bold : FontStyle.Normal,
                    fixedHeight = 22f,
                    border = new RectOffset(RadiusSm, RadiusSm, RadiusSm, RadiusSm),
                    normal = { textColor = active ? OnAccent : SubTextColor }
                };
                OwnImages(style).normal.background = GetRoundedTexture(
                    active ? AccentColor : FieldBackground,
                    active ? Color.clear : BorderColor,
                    RadiusSm, active ? 0 : 1);
                style.hover.background = active ? style.normal.background : GetRoundedTexture(Lighten(FieldBackground, 0.08f), BorderStrong, RadiusSm, 1);
                style.active.background = style.focused.background = style.normal.background;
                style.hover.textColor = style.active.textColor = style.focused.textColor = active ? OnAccent : TextColor;

                OwnPictures(style);
                if (GUILayout.Button(labels[i], style)) selected = i;
            }
            EditorGUILayout.EndHorizontal();
            return selected;
        }

        /// <summary>Recessed well, e.g. behind a log console.</summary>
        public static void BeginWell()
        {
            Initialize();
            EditorGUILayout.BeginVertical(BoxStyle);
        }

        public static void EndWell() => EditorGUILayout.EndVertical();

        // ─────────────────────────────────────────────────────────────────
        //  PROCEDURAL TEXTURES
        //  Generated, HideAndDontSave, cached: the theme costs nothing on disk
        //  and survives assembly reloads without leaking.
        // ─────────────────────────────────────────────────────────────────
        private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>();

        internal static Texture2D Cached(string key, Func<Texture2D> factory)
        {
            if (TextureCache.TryGetValue(key, out Texture2D tex) && tex != null) return tex;
            tex = factory();
            tex.hideFlags = HideFlags.HideAndDontSave;
            TextureCache[key] = tex;
            return tex;
        }

        private static string Key(Color c) => $"{c.r:F3},{c.g:F3},{c.b:F3},{c.a:F3}";

        public static Texture2D GetVerticalGradient(Color top, Color bottom)
        {
            return Cached($"vgrad|{Key(top)}|{Key(bottom)}", () =>
            {
                const int h = 64;
                var t = new Texture2D(1, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < h; y++)
                    t.SetPixel(0, y, Color.Lerp(bottom, top, y / (float)(h - 1)));
                t.Apply(false, false);
                return t;
            });
        }

        public static Texture2D GetHorizontalGradient(Color left, Color right)
        {
            return Cached($"hgrad|{Key(left)}|{Key(right)}", () =>
            {
                const int w = 64;
                var t = new Texture2D(w, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int x = 0; x < w; x++)
                    t.SetPixel(x, 0, Color.Lerp(left, right, x / (float)(w - 1)));
                t.Apply(false, false);
                return t;
            });
        }

        private static readonly Dictionary<int, GUIStyle> RoundedStyles = new Dictionary<int, GUIStyle>();

        /// <summary>Draws a rounded box at any size with its corners intact (stretching the image would stretch them too).</summary>
        public static void DrawRounded(Rect rect, Color fill, Color rim, int radius, int thickness)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint || rect.width <= 0f || rect.height <= 0f) return;
            if (!RoundedStyles.TryGetValue(radius, out GUIStyle style))
                RoundedStyles[radius] = style = new GUIStyle { border = new RectOffset(radius, radius, radius, radius) };
            style.normal.background = GetRoundedTexture(fill, rim, radius, thickness);
            style.Draw(rect, GUIContent.none, false, false, false, false);
        }

        /// <summary>
        /// A style copied from one of Unity's also copies its images for displays scaled above 100 %, and Unity prefers those to
        /// ours: on such a display our violet buttons came out grey. Called on each copy before our images go in.
        /// </summary>
        private static GUIStyle OwnImages(GUIStyle style)
        {
            foreach (GUIStyleState state in new[] { style.normal, style.hover, style.active, style.focused, style.onNormal, style.onHover, style.onActive, style.onFocused })
            {
                state.scaledBackgrounds = new Texture2D[0];
                state.background = null;
            }
            style.overflow = new RectOffset(0, 0, 0, 0);
            return style;
        }

        /// <summary>
        /// Antialiased rounded rectangle, 9-slice friendly: set style.border to the radius.
        /// </summary>
        public static Texture2D GetRoundedTexture(Color color, Color borderColor, int radius, int borderThickness)
        {
            string key = $"round|{Key(color)}|{Key(borderColor)}|r{radius}|b{borderThickness}";
            return Cached(key, () =>
            {
                const int size = 48;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };

                int rad = Mathf.Clamp(radius, 0, size / 2);
                int bt = Mathf.Clamp(borderThickness, 0, Mathf.Max(1, rad));

                float half = size * 0.5f;
                float innerHalf = half - rad;

                var pixels = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float px = (x + 0.5f) - half;
                        float py = (y + 0.5f) - half;

                        float dx = Mathf.Max(Mathf.Abs(px) - innerHalf, 0f);
                        float dy = Mathf.Max(Mathf.Abs(py) - innerHalf, 0f);
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);

                        float alpha = Mathf.Clamp01(rad - dist + 0.5f);
                        if (alpha <= 0.0001f)
                        {
                            pixels[y * size + x] = Color.clear;
                            continue;
                        }

                        Color c = color;
                        c.a *= alpha;

                        if (bt > 0 && borderColor.a > 0f)
                        {
                            float innerAlpha = Mathf.Clamp01((rad - bt) - dist + 0.5f);
                            float borderA = Mathf.Clamp01(alpha - innerAlpha);
                            if (borderA > 0.0001f)
                            {
                                Color bc = borderColor;
                                bc.a *= borderA;
                                float outA = bc.a + c.a * (1f - bc.a);
                                if (outA > 0.0001f)
                                {
                                    c = new Color(
                                        (bc.r * bc.a + c.r * c.a * (1f - bc.a)) / outA,
                                        (bc.g * bc.a + c.g * c.a * (1f - bc.a)) / outA,
                                        (bc.b * bc.a + c.b * c.a * (1f - bc.a)) / outA,
                                        outA);
                                }
                            }
                        }

                        pixels[y * size + x] = c;
                    }
                }

                tex.SetPixels(pixels);
                tex.Apply(false, false);
                return tex;
            });
        }
    }
}
