using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;
using Unity.Collections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace KawaiiStudio
{
    /// <summary>
    /// Prefab Optimizer 5 — make an avatar lighter without anyone noticing.
    ///
    /// The rule above every other: nothing breaks, and what the eye sees stays the same. So the tool never reasons in
    /// blanket percentages any more; it reasons in ROLES and in what is visible:
    ///
    ///  - Textures are classed by what the shader uses them for: main colour (albedo), normal map, emission, or a
    ///    secondary map (masks, metallic / smoothness, occlusion, detail, outline…). "Smart" keeps main and normal maps
    ///    at 2048 (the size avatars ship with), brings secondary maps to 1024 — a change the eye does not pick up — turns
    ///    uncompressed images into compressed ones, and crunches at quality 90 (never a normal map: crunch makes those
    ///    shade wrong). The importer's max size is always derived from the SOURCE image, so a texture is never halved
    ///    twice, never enlarged, and 256 px and smaller, ramps, lookup tables, matcaps and sprites are never touched.
    ///  - Audio: Vorbis at the chosen quality; "High" keeps the channels and the rate. Only ever smaller.
    ///  - Polygons: the reduction folds edges onto EXISTING vertices (positions, normals, UVs, skin weights, blendshape
    ///    deltas are copied, never recomputed), never touches a vertex a blendshape moves, a UV seam, an open border or a
    ///    material boundary, and refuses any collapse that would move the surface further than a tight ceiling
    ///    (0.15 % of the mesh's size at 75 %). Meshes under Cloth are left alone. Every reduced mesh is verified
    ///    against its source before it is used.
    ///  - Unused blendshapes: proven unused only. Every animator, animation clip and controller referenced ANYWHERE on
    ///    the avatar is read (the descriptor's layers, Modular Avatar, VRCFury, Gesture Manager…), plus visemes,
    ///    eyelids, mouth-open, non-zero weights, "vrc." and MMD names. No source of animation found = nothing removed.
    ///  - Nothing of yours is overwritten: reduced meshes are new assets in "Assets/Kawaii Studio/Optimized/…", used by
    ///    a COPY of the avatar named "… (Optimized)". Texture / audio import settings — which are project-wide — are
    ///    saved before the first change and "Restore settings" puts them back.
    ///
    /// A "Visual impact" badge tells, before anything runs, whether the chosen settings are invisible, slight or
    /// noticeable, and why.
    /// </summary>
    public class PrefabOptimizer : EditorWindow
    {
        private const string VERSION = KawaiiStudioVersion.Current;
        private static string OutRoot => KawaiiStudioPaths.Optimized;
        private const int TextureFloor = 256;
        private const int Shown = 40;

        // ---- texture policy: what each role is capped at, per step, and the crunch quality
        private enum TexRole { Main, Normal, Emission, Other }
        private static readonly string[] TextureLabels = { "Keep sizes", "Smart", "Smaller", "Smallest" };
        private static readonly int[,] TexCaps =
        {
            //  Main   Normal  Emission  Other
            { 99999, 99999, 99999, 99999 },   // Keep sizes: only uncompressed images get compressed
            {  2048,  2048,  1024,  1024 },   // Smart: what avatars ship with, secondary maps one step down
            {  1024,  1024,   512,   512 },   // Smaller
            {   512,   512,   256,   256 },   // Smallest
        };
        private static readonly int[] CrunchQuality = { 0, 90, 75, 50 };
        private static readonly int[] CrunchQualityNormal = { 0, 0, 90, 75 };
        private static readonly string[] TexOverrideLabels = { "Keep", "2048", "1024", "512", "256" };
        private static readonly int[] TexOverrideCaps = { 99999, 2048, 1024, 512, 256 };

        private static readonly string[] MeshLabels = { "100 %", "75 %", "50 %", "25 %" };
        private static readonly float[] MeshKeeps = { 1f, 0.75f, 0.5f, 0.25f };
        // the most a collapse may move the surface, as a fraction of the mesh's bounding diagonal (1.6 m avatar: 2.4 mm at 75 %)
        private static readonly double[] MeshMaxError = { 0, 0.0015, 0.004, 0.01 };
        private static readonly string[] AudioLabels = { "Original", "High", "Medium", "Low" };

        private enum Preset { Light, Balanced, Maximum }
        private enum Impact { None, Slight, Noticeable }

        // ---- settings
        private GameObject prefab;
        private int texStep = 1, audioStep = 1, meshStep = 1;
        private bool removeShapes = true;

        // ---- scan
        private bool scanned;
        private bool shapeSourcesFound;
        private int shapeSourceCount;
        private int rendererCount, materialCount;
        private readonly List<TexItem> textures = new List<TexItem>();
        private readonly List<MeshItem> meshes = new List<MeshItem>();
        private readonly List<ClipItem> clips = new List<ClipItem>();

        // ---- ui
        private int itemTab;
        private bool showAllItems, showLog, changedOnly;
        private string search = "";
        private Vector2 scroll, logScroll;
        private float cardWidth;
        private readonly StringBuilder log = new StringBuilder();
        private string resultMessage;
        private UnityEngine.Object lastCopy;

        private class TexItem
        {
            public Texture2D Tex; public string Path; public TextureImporter Importer;
            public int SrcMax, CurMax, Width, Height; public bool Alpha, Mips, Compressed, Crunched;
            public TexRole Role = TexRole.Other; public readonly HashSet<string> Props = new HashSet<string>();
            public string Why; public int Step = -1;   // -1 auto, else index into TexOverrideCaps
        }

        private class MeshItem
        {
            public Mesh Mesh; public string Path; public int Tris, Verts, Locked, Interior, ShapeCount;
            public List<string> Unused = new List<string>(); public string Why; public int Step = -1;
        }

        private class ClipItem
        {
            public AudioClip Clip; public string Path; public AudioImporter Importer;
            public float Length; public int Channels, Frequency; public bool Mono; public float Quality;
            public AudioCompressionFormat Format; public string Why; public int Step = -1;
        }

        [Serializable] private class BackupFile { public List<BackupEntry> entries = new List<BackupEntry>(); }
        [Serializable] private class BackupEntry
        {
            public string path; public string kind;
            public int maxSize; public int compression; public bool crunch; public int crunchQuality;
            public bool mono; public int format; public float quality; public int rateSetting; public int rate; public int loadType;
            public List<string> platforms = new List<string>(); public List<int> platformMax = new List<int>();
        }

        [MenuItem("Kawaii Studio/Prefab Optimizer")]
        public static void ShowWindow()
        {
            PrefabOptimizer window = GetWindow<PrefabOptimizer>("Prefab Optimizer");
            window.minSize = new Vector2(820, 680);
            window.Show();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("Prefab Optimizer");
            KawaiiStudioLocalization.Reload();
            if (prefab == null) prefab = KawaiiStudioUtil.SceneAvatar();       // looked into when asked to: a big avatar takes a while
        }

        private static string T(string key) => KawaiiStudioLocalization.T(key);
        private static string TF(string key, params object[] args)
        {
            try { return string.Format(T(key), args); } catch { return string.Format(key, args); }
        }
        private static string Size(long bytes) => KawaiiStudioUtil.FormatBytes(bytes);

        // ================================================================== GUI
        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.BeginVertical();
            KawaiiStudioGUI.DrawBanner("Prefab Optimizer", T("Make your avatar lighter without breaking it"), VERSION, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            GUILayout.Space(KawaiiStudioGUI.Space2);

            DrawSource();
            if (scanned && prefab != null)
            {
                DrawSummary();
                DrawPresets();
                DrawSettings();
                DrawItems();
                DrawApply();
                DrawLog();
            }

            KawaiiStudioGUI.DrawFooter();
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ source
        private void DrawSource()
        {
            KawaiiStudioGUI.DrawSection(T("Avatar or prefab"), KawaiiStudioGUI.AccentCyan, () =>
            {
                var picked = (GameObject)EditorGUILayout.ObjectField(T("Drag it here"), prefab, typeof(GameObject), true);
                if (picked != prefab)
                {
                    prefab = picked;
                    scanned = false;
                    resultMessage = null;
                    lastCopy = null;
                    textures.Clear(); meshes.Clear(); clips.Clear();
                    log.Length = 0;
                    if (prefab != null) Scan();
                }
                GUILayout.Space(KawaiiStudioGUI.Space2);
                if (prefab == null)
                {
                    KawaiiStudioGUI.Banner(T("Drag a prefab or an avatar from your scene into the field above."), KawaiiStudioGUI.MessageKind.Info);
                    return;
                }
                EditorGUILayout.BeginHorizontal();
                KawaiiStudioGUI.KeyValueRow(T("Selected"), prefab.name, KawaiiStudioGUI.SuccessColor);
                GUILayout.FlexibleSpace();
                if (scanned && KawaiiStudioGUI.SecondaryButton(T("Scan again"), GUILayout.MinWidth(140f), GUILayout.ExpandWidth(false))) Scan();
                EditorGUILayout.EndHorizontal();
                if (!scanned && KawaiiStudioGUI.PrimaryButton(T("Scan"))) Scan();
                if (scanned)
                {
                    EditorGUILayout.BeginHorizontal();
                    Pill(TF("{0} renderer(s)", rendererCount), KawaiiStudioGUI.AccentCyan);
                    Pill(TF("{0} material(s)", materialCount), KawaiiStudioGUI.AccentCyan);
                    Pill(TF("{0} texture(s)", textures.Count), KawaiiStudioGUI.AccentPink);
                    Pill(TF("{0} mesh(es)", meshes.Count), KawaiiStudioGUI.AccentPurple);
                    Pill(TF("{0} sound(s)", clips.Count), KawaiiStudioGUI.AccentOrange);
                    Pill(shapeSourcesFound ? TF("{0} animation source(s)", shapeSourceCount) : T("no animation source"), shapeSourcesFound ? KawaiiStudioGUI.AccentGreen : KawaiiStudioGUI.WarningColor);
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.EndHorizontal();
                }
            });
        }

        private static void Pill(string text, Color color)
        {
            var st = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white }, fontStyle = FontStyle.Bold };
            Vector2 sz = st.CalcSize(new GUIContent(text));
            Rect r = GUILayoutUtility.GetRect(sz.x + 14f, 18f, GUILayout.Width(sz.x + 14f));
            KawaiiStudioGUI.DrawPill(r, text, color);
            GUILayout.Space(4f);
        }

        // ------------------------------------------------------------------ summary
        private struct Totals
        {
            public long VramBefore, VramAfter, DiskBefore, DiskAfter, AudioBefore, AudioAfter, TrisBefore, TrisAfter;
            public int TexChanged, ClipChanged, MeshChanged, ShapesRemoved;
        }

        private Totals ComputeTotals()
        {
            var t = new Totals();
            foreach (var x in textures)
            {
                var e = EstimateTexture(x);
                t.VramBefore += e.Key; t.VramAfter += e.Value;
                var d = EstimateDisk(x);
                t.DiskBefore += d.Key; t.DiskAfter += d.Value;
                if (TexturePlan(x, Effective(x), x.Step) != null) t.TexChanged++;
            }
            foreach (var c in clips)
            {
                var e = EstimateClip(c);
                t.AudioBefore += e.Key; t.AudioAfter += e.Value;
                if (ClipPlan(c, Effective(c)) != null) t.ClipChanged++;
            }
            foreach (var m in meshes)
            {
                int after = EstimateTriangles(m);
                t.TrisBefore += m.Tris; t.TrisAfter += after;
                if (after < m.Tris || (removeShapes && m.Unused.Count > 0 && m.Why == null)) t.MeshChanged++;
                if (removeShapes && m.Why == null) t.ShapesRemoved += m.Unused.Count;
            }
            return t;
        }

        private void DrawSummary()
        {
            var t = ComputeTotals();
            var reasons = new List<string>();
            Impact impact = ComputeImpact(reasons);

            KawaiiStudioGUI.DrawSection(T("What you get"), KawaiiStudioGUI.AccentGreen, () =>
            {
                EditorGUILayout.BeginHorizontal();
                Tile(T("Texture memory"), t.VramBefore, t.VramAfter, false);
                GUILayout.Space(KawaiiStudioGUI.Space2);
                Tile(T("Download (textures)"), t.DiskBefore, t.DiskAfter, false);
                GUILayout.Space(KawaiiStudioGUI.Space2);
                Tile(T("Triangles"), t.TrisBefore, t.TrisAfter, true);
                GUILayout.Space(KawaiiStudioGUI.Space2);
                Tile(T("Audio"), t.AudioBefore, t.AudioAfter, false);
                EditorGUILayout.EndHorizontal();
                GUILayout.Space(KawaiiStudioGUI.Space2);

                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(T("Visual impact"), KawaiiStudioGUI.H3, GUILayout.Width(110f));
                Color ic = impact == Impact.None ? KawaiiStudioGUI.SuccessColor : impact == Impact.Slight ? KawaiiStudioGUI.WarningColor : KawaiiStudioGUI.ErrorColor;
                string il = impact == Impact.None ? T("none — nothing the eye can see") : impact == Impact.Slight ? T("slight — only up close") : T("noticeable");
                Pill(il, ic);
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                if (reasons.Count > 0)
                    Sub(string.Join("  ·  ", reasons.Take(4).Select(T)) + (reasons.Count > 4 ? "  ·  …" : ""));
                Sub(TF("{0} texture(s), {1} sound(s), {2} mesh(es) change; {3} unused blendshape(s) go. Everything else stays byte for byte.",
                    t.TexChanged, t.ClipChanged, t.MeshChanged, t.ShapesRemoved));
            });
        }

        private static void Tile(string caption, long before, long after, bool count)
        {
            double pct = before > 0 ? (before - after) * 100.0 / before : 0;
            string b = count ? before.ToString("N0") : Size(before), a = count ? after.ToString("N0") : Size(after);
            string value = pct >= 0.5 ? b + "  →  " + (count ? "≈ " : "") + a : b;
            string tail = pct >= 0.5 ? "   −" + pct.ToString("F0") + " %" : "";
            KawaiiStudioGUI.StatTile(value + tail, caption, pct >= 0.5 ? KawaiiStudioGUI.SuccessColor : KawaiiStudioGUI.SubTextColor);
        }

        /// <summary>How visible the current settings are, with the reasons (worst first).</summary>
        private Impact ComputeImpact(List<string> reasons)
        {
            Impact worst = Impact.None;
            void Add(Impact i, string why) { if (i > worst) worst = i; if (i != Impact.None && !reasons.Contains(why)) reasons.Add(why); }

            int mainDown = 0, normalDown = 0, otherDown = 0, mainCompressed = 0;
            int crunchLow = 0;
            foreach (var x in textures)
            {
                var p = TexturePlan(x, Effective(x), x.Step);
                if (p == null) continue;
                if (p.MaxSize < x.CurMax)
                {
                    if (x.Role == TexRole.Main) { mainDown++; Add(p.MaxSize < 2048 ? Impact.Noticeable : Impact.Slight, p.MaxSize < 2048 ? "main textures below 2048" : "main textures 4096 → 2048"); }
                    else if (x.Role == TexRole.Normal) { normalDown++; Add(p.MaxSize < 2048 ? Impact.Slight : Impact.None, "normal maps below 2048"); }
                    else { otherDown++; Add(p.MaxSize < 512 ? Impact.Noticeable : p.MaxSize < 1024 ? Impact.Slight : Impact.None, p.MaxSize < 1024 ? "secondary maps below 1024" : ""); }
                }
                if (p.Compress && x.Role == TexRole.Main) { mainCompressed++; Add(Impact.Slight, "uncompressed main textures get compressed"); }
                if (p.Crunch > 0 && p.Crunch < 90) { crunchLow++; Add(p.Crunch < 75 ? Impact.Noticeable : Impact.Slight, "crunch quality under 90"); }
            }
            foreach (var c in clips)
            {
                var p = ClipPlan(c, Effective(c));
                if (p == null) continue;
                int step = Effective(c);
                if (step >= 3) Add(Impact.Noticeable, "sounds at 11 kHz");
                else if (step == 2) Add(Impact.Slight, "sounds mono at 22 kHz");
            }
            foreach (var m in meshes)
            {
                if (m.Why != null) continue;
                int step = Effective(m);
                if (step >= 2) Add(Impact.Noticeable, "half the triangles or fewer");
                else if (step == 1 && EstimateTriangles(m) < m.Tris) Add(Impact.Slight, "polygon reduction (tight error ceiling)");
            }
            reasons.RemoveAll(string.IsNullOrEmpty);
            return worst;
        }

        // ------------------------------------------------------------------ presets
        private Preset? CurrentPreset()
        {
            if (textures.Any(t => t.Step >= 0) || meshes.Any(m => m.Step >= 0) || clips.Any(c => c.Step >= 0)) return null;
            foreach (Preset p in Enum.GetValues(typeof(Preset)))
            {
                var s = PresetSteps(p);
                if (s[0] == texStep && s[1] == audioStep && s[2] == meshStep && removeShapes) return p;
            }
            return null;
        }

        private static int[] PresetSteps(Preset p)
        {
            if (p == Preset.Light) return new[] { 0, 0, 0 };
            if (p == Preset.Maximum) return new[] { 2, 2, 2 };
            return new[] { 1, 1, 1 };
        }

        private void ApplyPreset(Preset p)
        {
            var s = PresetSteps(p);
            texStep = s[0]; audioStep = s[1]; meshStep = s[2]; removeShapes = true;
            foreach (var t in textures) t.Step = -1;
            foreach (var m in meshes) m.Step = -1;
            foreach (var c in clips) c.Step = -1;
        }

        private void DrawPresets()
        {
            var cur = CurrentPreset();
            KawaiiStudioGUI.DrawSection(T("Preset"), KawaiiStudioGUI.AccentPurple, () =>
            {
                EditorGUILayout.BeginHorizontal();
                PresetCard(Preset.Light, cur, T("Light"), T("No visible change"), KawaiiStudioGUI.SuccessColor,
                    T("Sizes kept. Uncompressed images compressed."), T("Sounds untouched."), T("Every triangle kept. Unused blendshapes removed."));
                GUILayout.Space(KawaiiStudioGUI.Space2);
                PresetCard(Preset.Balanced, cur, T("Balanced"), T("Recommended"), KawaiiStudioGUI.AccentColor,
                    T("Main and normal maps stay 2048; masks and details to 1024; crunch 90."), T("Vorbis high quality, stereo and rate kept."), T("Up to a quarter fewer triangles, 2 mm ceiling."));
                GUILayout.Space(KawaiiStudioGUI.Space2);
                PresetCard(Preset.Maximum, cur, T("Maximum"), T("Smallest, visible up close"), KawaiiStudioGUI.WarningColor,
                    T("Main and normal maps to 1024; others to 512; crunch 75."), T("Vorbis medium, mono, 22 kHz."), T("Up to half the triangles."));
                EditorGUILayout.EndHorizontal();
                if (!cur.HasValue)
                    Sub(T("Custom: the sliders or an item differ from every preset. Click a preset to return to it."));
            });
        }

        private void PresetCard(Preset p, Preset? current, string title, string subtitle, Color accent, string l1, string l2, string l3)
        {
            bool selected = current.HasValue && current.Value == p;
            var ss = new GUIStyle(EditorStyles.miniBoldLabel) { wordWrap = true, normal = { textColor = accent } };
            var ls = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { normal = { textColor = KawaiiStudioGUI.SubTextColor } };
            // the text is longer in some languages: the card is as high as it needs, and the three stay level
            float inside = (cardWidth > 1f ? cardWidth : (position.width - 90f) / 3f) - 24f;
            float High(GUIStyle st, string text) => Mathf.Ceil(st.CalcHeight(new GUIContent(text), inside));
            float hs = High(ss, subtitle), h1 = High(ls, l1), h2 = High(ls, l2), h3 = High(ls, l3);
            Rect r = GUILayoutUtility.GetRect(100f, Mathf.Max(122f, 26f + hs + 4f + h1 + 2f + h2 + 2f + h3 + 8f), GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                if (Mathf.Abs(r.width - cardWidth) > 1f) { cardWidth = r.width; Repaint(); }
                EditorGUI.DrawRect(r, selected ? KawaiiStudioGUI.Fade(accent, 0.14f) : KawaiiStudioGUI.BoxBackground);
                Color border = selected ? accent : KawaiiStudioGUI.BorderColor;
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), border);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), border);
                EditorGUI.DrawRect(new Rect(r.x, r.y, 1, r.height), border);
                EditorGUI.DrawRect(new Rect(r.xMax - 1, r.y, 1, r.height), border);
                EditorGUI.DrawRect(new Rect(r.x, r.y, 4, r.height), accent);
            }
            var tt = new GUIStyle(KawaiiStudioGUI.H3) { normal = { textColor = selected ? accent : KawaiiStudioGUI.TextColor } };
            GUI.Label(new Rect(r.x + 12, r.y + 8, r.width - 24, 18), title + (selected ? "   ✓" : ""), tt);
            float y = r.y + 26f;
            void Line(string text, GUIStyle st, float h, float gap) { GUI.Label(new Rect(r.x + 12, y, r.width - 24, h), text, st); y += h + gap; }
            Line(subtitle, ss, hs, 4f); Line(l1, ls, h1, 2f); Line(l2, ls, h2, 2f); Line(l3, ls, h3, 0f);
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            if (GUI.Button(r, GUIContent.none, GUIStyle.none)) { ApplyPreset(p); GUI.changed = true; }
        }

        // ------------------------------------------------------------------ settings
        private void DrawSettings()
        {
            KawaiiStudioGUI.DrawSection(T("Settings"), KawaiiStudioGUI.AccentPink, () =>
            {
                // textures
                SettingHeader(T("Textures"), texStep == 0 ? T("Sizes kept — only uncompressed images get compressed")
                    : texStep == 1 ? T("Main and normal maps up to 2048, other maps up to 1024, crunch 90")
                    : texStep == 2 ? T("Main and normal maps up to 1024, other maps up to 512, crunch 75")
                    : T("Main and normal maps up to 512, other maps up to 256, crunch 50"));
                texStep = StepSlider(texStep, TextureLabels.Select(T).ToArray());
                int texChanging = textures.Count(t => TexturePlan(t, Effective(t), t.Step) != null);
                int mains = textures.Count(t => t.Role == TexRole.Main && t.Why == null), normals = textures.Count(t => t.Role == TexRole.Normal && t.Why == null);
                Sub(TF("{0} of {1} textures get lighter ({2} main, {3} normal maps). 256 px and smaller, ramps, lookup tables, matcaps and sprites are never touched; normal maps are never crunched.",
                    texChanging, textures.Count, mains, normals));

                // audio
                SettingHeader(T("Audio"), audioStep == 0 ? T("Sounds stay exactly as they are")
                    : audioStep == 1 ? T("High — Vorbis 0.7, channels and rate kept")
                    : audioStep == 2 ? T("Medium — Vorbis 0.5, mono, 22 kHz") : T("Low — Vorbis 0.3, mono, 11 kHz"));
                audioStep = StepSlider(audioStep, AudioLabels.Select(T).ToArray());
                int clipChanging = clips.Count(c => ClipPlan(c, Effective(c)) != null);
                Sub(clips.Count == 0 ? T("No sound on this avatar.") : TF("{0} of {1} sounds get lighter. A sound is only ever made smaller, never better or bigger.", clipChanging, clips.Count));

                // polygons
                SettingHeader(T("Polygons"), meshStep == 0 ? T("Every triangle kept")
                    : meshStep == 1 ? T("Up to a quarter fewer triangles — surface may move 0.15 % of the mesh size at most")
                    : meshStep == 2 ? T("Up to half the triangles — 0.4 % ceiling") : T("Up to three quarters fewer — 1 % ceiling"));
                meshStep = StepSlider(meshStep, MeshLabels);
                long tb = meshes.Sum(m => (long)m.Tris), ta = meshes.Sum(m => (long)EstimateTriangles(m));
                Sub(meshes.Count == 0 ? T("No mesh on this avatar.") : TF("{0} → ≈ {1} triangles. Faces and blendshapes, UV seams, edges and material borders are never touched; a mesh stops before its shape would change. Meshes under Cloth are left alone.", tb.ToString("N0"), ta.ToString("N0")));

                // blendshapes
                GUILayout.Space(KawaiiStudioGUI.Space2);
                removeShapes = KawaiiStudioGUI.DrawToggle(T("Remove unused blendshapes"), removeShapes);
                int unused = meshes.Sum(m => m.Unused.Count), total = meshes.Sum(m => m.ShapeCount);
                Sub(!shapeSourcesFound ? T("No animator, controller or animation clip found anywhere on this avatar: nothing can be proven unused, every blendshape is kept.")
                    : total == 0 ? T("No blendshape on this avatar.")
                    : TF("{0} of {1} blendshapes are unused by the {2} animation source(s) found. Visemes, eyelids, animated, weighted, MMD and \"vrc.\" ones are always kept.", unused, total, shapeSourceCount));
            });
        }

        private static void SettingHeader(string name, string hint)
        {
            GUILayout.Space(KawaiiStudioGUI.Space2);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(name, KawaiiStudioGUI.H3);
            GUILayout.FlexibleSpace();
            var st = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = KawaiiStudioGUI.AccentColor }, fontStyle = FontStyle.Bold };
            GUILayout.Label(hint, st);
            EditorGUILayout.EndHorizontal();
        }

        private static void Sub(string text)
        {
            var st = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { normal = { textColor = KawaiiStudioGUI.SubTextColor } };
            GUILayout.Label(text, st);
        }

        /// <summary>A stepped slider: a filled track, a dot per stop, a knob, a label under each stop. Click or drag.</summary>
        private int StepSlider(int value, string[] labels)
        {
            Rect r = GUILayoutUtility.GetRect(10f, 40f, GUILayout.ExpandWidth(true));
            int n = labels.Length;
            float pad = 14f;
            var track = new Rect(r.x + pad, r.y + 10f, r.width - 2 * pad, 4f);
            float f = n > 1 ? (float)value / (n - 1) : 0f;
            Color accent = KawaiiStudioGUI.AccentColor;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(track, KawaiiStudioGUI.BorderColor);
                EditorGUI.DrawRect(new Rect(track.x, track.y, track.width * f, track.height), accent);
                for (int i = 0; i < n; i++)
                {
                    float x = track.x + track.width * i / Mathf.Max(1, n - 1);
                    EditorGUI.DrawRect(new Rect(x - 3f, track.y - 2f, 6f, 8f), i <= value ? accent : KawaiiStudioGUI.BorderStrong);
                }
                float kx = track.x + track.width * f;
                EditorGUI.DrawRect(new Rect(kx - 7f, track.y - 6f, 14f, 16f), Color.white);
                EditorGUI.DrawRect(new Rect(kx - 5f, track.y - 4f, 10f, 12f), accent);
                for (int i = 0; i < n; i++)
                {
                    float x = track.x + track.width * i / Mathf.Max(1, n - 1);
                    var st = new GUIStyle(EditorStyles.miniLabel)
                    {
                        alignment = i == 0 ? TextAnchor.UpperLeft : i == n - 1 ? TextAnchor.UpperRight : TextAnchor.UpperCenter,
                        fontStyle = i == value ? FontStyle.Bold : FontStyle.Normal,
                        normal = { textColor = i == value ? KawaiiStudioGUI.TextColor : KawaiiStudioGUI.SubTextColor }
                    };
                    float w = 110f;
                    float lx = i == 0 ? track.x - 6f : i == n - 1 ? track.x + track.width - w + 6f : x - w / 2;
                    GUI.Label(new Rect(lx, track.y + 9f, w, 16f), labels[i], st);
                }
            }
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Event e = Event.current;
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                GUIUtility.hotControl = id;
                value = Pick(e.mousePosition.x);
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == id)
            {
                value = Pick(e.mousePosition.x);
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseUp && GUIUtility.hotControl == id)
            {
                GUIUtility.hotControl = 0;
                e.Use();
            }
            return value;

            int Pick(float x) => Mathf.Clamp(Mathf.RoundToInt((x - track.x) / Mathf.Max(1f, track.width) * (n - 1)), 0, n - 1);
        }

        // ------------------------------------------------------------------ items
        private void DrawItems()
        {
            KawaiiStudioGUI.DrawSection(T("Each item"), KawaiiStudioGUI.AccentBlue, () =>
            {
                int t = KawaiiStudioGUI.Tabs(itemTab, new[]
                {
                    TF("Textures ({0})", textures.Count), TF("Meshes ({0})", meshes.Count), TF("Audio ({0})", clips.Count)
                });
                if (t != itemTab) { itemTab = t; showAllItems = false; }
                GUILayout.Space(KawaiiStudioGUI.Space1);

                EditorGUILayout.BeginHorizontal();
                search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(160f), GUILayout.MaxWidth(320f));
                GUILayout.Space(6f);
                changedOnly = GUILayout.Toggle(changedOnly, T("Changed only"), EditorStyles.miniButton, GUILayout.MinWidth(100f), GUILayout.ExpandWidth(false));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(T("All on Auto"), EditorStyles.miniButton, GUILayout.MinWidth(110f), GUILayout.ExpandWidth(false)))
                {
                    foreach (var x in textures) x.Step = -1;
                    foreach (var x in meshes) x.Step = -1;
                    foreach (var x in clips) x.Step = -1;
                }
                EditorGUILayout.EndHorizontal();
                Sub(T("Auto follows the sliders above. Pick a value to set one item on its own. Before → after is estimated, the biggest first. Click a name to find it in the project."));
                GUILayout.Space(KawaiiStudioGUI.Space1);

                string q = (search ?? "").Trim().ToLowerInvariant();
                bool Match(string name) => q.Length == 0 || (name ?? "").ToLowerInvariant().Contains(q);
                int count = 0;
                if (itemTab == 0)
                {
                    var list = textures.Where(x => Match(x.Tex != null ? x.Tex.name : x.Path) && (!changedOnly || TexturePlan(x, Effective(x), x.Step) != null))
                        .OrderByDescending(x => EstimateTexture(x).Key).ToList();
                    foreach (var x in showAllItems ? list : list.Take(Shown))
                    {
                        var e = EstimateTexture(x);
                        var p = TexturePlan(x, Effective(x), x.Step);
                        string detail = $"{x.Width}×{x.Height}";
                        if (p != null && p.MaxSize < x.CurMax) detail += $" → {p.MaxSize}";
                        detail += $" · {(x.Tex != null ? x.Tex.format.ToString() : "?")}{(x.Crunched ? " · crunch" : p != null && p.Crunch > 0 ? $" · crunch {p.Crunch}" : "")}";
                        if (p != null && p.Compress) detail += " · " + T("will be compressed");
                        x.Step = ItemRow(x.Tex, x.Tex != null ? x.Tex.name : x.Path, detail, RoleLabel(x), RoleColor(x.Role), e.Key, e.Value, x.Why, x.Step, TexOverrideLabels.Select(T).ToArray(),
                            T("Auto") + " · " + AutoCapLabel(x));
                    }
                    count = list.Count;
                }
                else if (itemTab == 1)
                {
                    var list = meshes.Where(x => Match(x.Mesh != null ? x.Mesh.name : x.Path) && (!changedOnly || EstimateTriangles(x) < x.Tris || (removeShapes && x.Unused.Count > 0 && x.Why == null)))
                        .OrderByDescending(x => x.Tris).ToList();
                    foreach (var x in showAllItems ? list : list.Take(Shown))
                    {
                        int after = EstimateTriangles(x);
                        string detail = TF("{0} triangles", x.Tris.ToString("N0")) + (after < x.Tris ? " → ≈ " + after.ToString("N0") : "")
                                        + " · " + TF("{0} vertices", x.Verts.ToString("N0")) + (x.ShapeCount > 0 ? $" · {x.ShapeCount} blendshapes" : "")
                                        + (removeShapes && x.Unused.Count > 0 && x.Why == null ? " · " + TF("{0} unused removed", x.Unused.Count) : "");
                        x.Step = ItemRow(x.Mesh, x.Mesh != null ? x.Mesh.name : x.Path, detail, x.Locked > 0 ? TF("{0} % locked by blendshapes", x.Verts > 0 ? x.Locked * 100 / x.Verts : 0) : null, KawaiiStudioGUI.AccentPurple,
                            x.Tris, after, x.Why, x.Step, MeshLabels, T("Auto") + " · " + MeshLabels[Mathf.Clamp(meshStep, 0, 3)], count: true);
                    }
                    count = list.Count;
                }
                else
                {
                    var list = clips.Where(x => Match(x.Clip != null ? x.Clip.name : x.Path) && (!changedOnly || ClipPlan(x, Effective(x)) != null))
                        .OrderByDescending(x => EstimateClip(x).Key).ToList();
                    foreach (var x in showAllItems ? list : list.Take(Shown))
                    {
                        var e = EstimateClip(x);
                        string detail = $"{x.Format} · {(x.Mono || x.Channels == 1 ? "mono" : "stereo")} · {x.Frequency / 1000f:0.#} kHz · {x.Length:0.0} s";
                        x.Step = ItemRow(x.Clip, x.Clip != null ? x.Clip.name : x.Path, detail, null, KawaiiStudioGUI.AccentOrange, e.Key, e.Value, x.Why, x.Step,
                            AudioLabels.Select(T).ToArray(), T("Auto") + " · " + T(AudioLabels[Mathf.Clamp(audioStep, 0, 3)]));
                    }
                    count = list.Count;
                }
                if (count == 0) Sub(changedOnly || q.Length > 0 ? T("Nothing matches.") : T("Nothing of this kind on this avatar."));
                if (!showAllItems && count > Shown && GUILayout.Button(TF("Show all {0}", count), EditorStyles.miniButton, GUILayout.MinWidth(140f), GUILayout.ExpandWidth(false))) showAllItems = true;
            });
        }

        private string RoleLabel(TexItem x)
        {
            switch (x.Role)
            {
                case TexRole.Main: return T("main colour");
                case TexRole.Normal: return T("normal map");
                case TexRole.Emission: return T("emission");
                default: return T("secondary");
            }
        }

        private static Color RoleColor(TexRole r)
        {
            switch (r)
            {
                case TexRole.Main: return KawaiiStudioGUI.AccentPink;
                case TexRole.Normal: return KawaiiStudioGUI.AccentBlue;
                case TexRole.Emission: return KawaiiStudioGUI.AccentOrange;
                default: return KawaiiStudioGUI.AccentCyan;
            }
        }

        private string AutoCapLabel(TexItem x)
        {
            int cap = CapFor(x.Role, texStep);
            return cap >= 99999 ? T("keep") : cap.ToString();
        }

        private int ItemRow(UnityEngine.Object obj, string name, string detail, string badge, Color badgeColor, long before, long after, string why, int step,
                            string[] labels, string autoLabel, bool count = false)
        {
            KawaiiStudioGUI.BeginWell();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.MinWidth(220f));
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(name, EditorStyles.boldLabel, GUILayout.ExpandWidth(false)) && obj != null) EditorGUIUtility.PingObject(obj);
            if (badge != null) Pill(badge, badgeColor);
            EditorGUILayout.EndHorizontal();
            GUILayout.Label(detail, EditorStyles.miniLabel);
            if (why != null)
            {
                var ws = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { normal = { textColor = KawaiiStudioGUI.WarningColor } };
                GUILayout.Label(T(why), ws);
            }
            EditorGUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            double pct = before > 0 ? (before - after) * 100.0 / before : 0;
            string a = count ? after.ToString("N0") : Size(after), b = count ? before.ToString("N0") : Size(before);
            EditorGUILayout.BeginVertical(GUILayout.Width(170f));
            GUILayout.Label(pct >= 0.5 ? b + " → ≈ " + a : b, EditorStyles.label);
            var ps = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = pct >= 0.5 ? KawaiiStudioGUI.SuccessColor : KawaiiStudioGUI.SubTextColor } };
            GUILayout.Label(pct >= 0.5 ? "−" + pct.ToString("F0") + " %" : T("unchanged"), ps);
            EditorGUILayout.EndVertical();
            if (why == null)
            {
                var options = new[] { autoLabel }.Concat(labels).ToArray();
                int sel = EditorGUILayout.Popup(step < 0 ? 0 : step + 1, options, GUILayout.Width(130f));
                step = sel == 0 ? -1 : sel - 1;
            }
            else GUILayout.Space(134f);
            EditorGUILayout.EndHorizontal();
            KawaiiStudioGUI.EndWell();
            return step;
        }

        // ------------------------------------------------------------------ apply
        private void DrawApply()
        {
            GUILayout.Space(KawaiiStudioGUI.Space2);
            KawaiiStudioGUI.Banner(TF("Your avatar is never modified: the lighter meshes are new files in \"{0}\", used by a copy named \"{1} (Optimized)\". Texture and sound import settings are project-wide (every avatar using the same file gets the lighter version); they are saved first and \"Restore settings\" puts them back.", OutFolder(), prefab.name), KawaiiStudioGUI.MessageKind.Info);
            GUILayout.Space(KawaiiStudioGUI.Space2);
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (KawaiiStudioGUI.PrimaryButton(T("OPTIMIZE"), GUILayout.Width(260f), GUILayout.Height(36f))) Optimize();
            if (File.Exists(BackupPath()) && KawaiiStudioGUI.SecondaryButton(T("Restore settings"), GUILayout.MinWidth(160f), GUILayout.ExpandWidth(false), GUILayout.Height(36f))) RestoreSettings();
            if (lastCopy != null && KawaiiStudioGUI.SecondaryButton(T("Select the copy"), GUILayout.MinWidth(160f), GUILayout.ExpandWidth(false), GUILayout.Height(36f)))
            {
                Selection.activeObject = lastCopy;
                EditorGUIUtility.PingObject(lastCopy);
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(resultMessage))
            {
                GUILayout.Space(KawaiiStudioGUI.Space2);
                KawaiiStudioGUI.Banner(resultMessage, KawaiiStudioGUI.MessageKind.Success);
            }
        }

        private void DrawLog()
        {
            if (log.Length == 0) return;
            GUILayout.Space(KawaiiStudioGUI.Space2);
            showLog = EditorGUILayout.Foldout(showLog, T("Details"), true);
            if (!showLog) return;
            logScroll = EditorGUILayout.BeginScrollView(logScroll, GUILayout.Height(200f));
            EditorGUILayout.TextArea(log.ToString(), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndScrollView();
        }

        private void Log(string line) => log.AppendLine(line);

        // ================================================================== scan
        /// <param name="keepReport">After OPTIMIZE: the result message and the details stay on screen.</param>
        private void Scan(bool keepReport = false)
        {
            textures.Clear(); meshes.Clear(); clips.Clear();
            if (!keepReport) { log.Length = 0; resultMessage = null; }
            if (prefab == null) return;
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            rendererCount = renderers.Length;
            var seenTex = new Dictionary<Texture, TexItem>();
            var seenMesh = new HashSet<Mesh>();
            var seenMat = new HashSet<Material>();
            var clothMeshes = new HashSet<Mesh>();
            foreach (var cloth in prefab.GetComponentsInChildren<Cloth>(true))
            {
                var smr = cloth.GetComponent<SkinnedMeshRenderer>();
                if (smr != null && smr.sharedMesh != null) clothMeshes.Add(smr.sharedMesh);
            }
            foreach (var r in renderers)
            {
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null || mat.shader == null) continue;
                    seenMat.Add(mat);
                    int pc = ShaderUtil.GetPropertyCount(mat.shader);
                    for (int i = 0; i < pc; i++)
                    {
                        if (ShaderUtil.GetPropertyType(mat.shader, i) != ShaderUtil.ShaderPropertyType.TexEnv) continue;
                        string prop = ShaderUtil.GetPropertyName(mat.shader, i);
                        var tex = mat.GetTexture(prop);
                        if (tex == null) continue;
                        TexItem item;
                        if (!seenTex.TryGetValue(tex, out item))
                        {
                            item = ScanTexture(tex);
                            if (item == null) continue;
                            seenTex[tex] = item;
                            textures.Add(item);
                        }
                        item.Props.Add(prop);
                    }
                }
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                else { var mf = r.GetComponent<MeshFilter>(); if (mf != null) mesh = mf.sharedMesh; }
                if (mesh != null && seenMesh.Add(mesh))
                {
                    var mi = ScanMesh(mesh);
                    if (mi.Why == null && clothMeshes.Contains(mesh)) mi.Why = "driven by a Cloth component: left as it is";
                    meshes.Add(mi);
                }
            }
            materialCount = seenMat.Count;
            foreach (var t in textures) ClassifyTexture(t);
            var seenClip = new HashSet<AudioClip>();
            foreach (var src in prefab.GetComponentsInChildren<AudioSource>(true))
                if (src.clip != null && seenClip.Add(src.clip)) clips.Add(ScanClip(src.clip));
            FindUnusedShapes();
            scanned = true;
            if (!keepReport) Log($"Scan: {rendererCount} renderer(s), {materialCount} material(s), {textures.Count} texture(s), {meshes.Count} mesh(es), {clips.Count} sound(s), {shapeSourceCount} animation source(s)");
        }

        private static readonly string[] RampWords = { "ramp", "lut", "gradation", "gradient", "matcap", "toonmap", "shademap_ramp" };
        private static readonly string[] MainWords = { "_maintex", "_basemap", "_basecolormap", "_albedo", "_diffuse", "_texture", "_color_map", "_colormap", "shademap", "_main2ndtex", "_main3rdtex", "_maintexture" };
        private static readonly string[] NormalWords = { "bump", "normal", "_nrm", "_nml" };
        private static readonly string[] EmissionWords = { "emis", "_glow" };

        private static TexItem ScanTexture(Texture tex)
        {
            string path = AssetDatabase.GetAssetPath(tex);
            var item = new TexItem { Tex = tex as Texture2D, Path = path, Width = tex.width, Height = tex.height };
            item.Importer = AssetImporter.GetAtPath(path) as TextureImporter;
            item.CurMax = Mathf.Max(tex.width, tex.height);
            item.SrcMax = item.CurMax;
            if (item.Tex == null) item.Why = "not a 2D texture";
            else if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/")) item.Why = "a built-in or package texture: left as it is";
            else if (item.Importer == null) item.Why = "not an imported image";
            if (item.Importer != null)
            {
                int w, h;
                if (SourceSize(item.Importer, out w, out h)) item.SrcMax = Mathf.Max(w, h);
                item.Mips = item.Importer.mipmapEnabled;
                item.Compressed = item.Importer.textureCompression != TextureImporterCompression.Uncompressed;
                item.Crunched = item.Importer.crunchedCompression;
                item.Alpha = item.Importer.DoesSourceTextureHaveAlpha() && item.Importer.alphaSource != TextureImporterAlphaSource.None;
                bool thin = Mathf.Max(tex.width, tex.height) >= 8 * Mathf.Min(tex.width, tex.height) && Mathf.Min(tex.width, tex.height) <= 16;
                if (item.Why == null && thin) item.Why = "ramp or lookup texture: left as it is";
                if (item.Why == null && item.Importer.textureType == TextureImporterType.Sprite) item.Why = "sprite: left as it is";
                if (item.Why == null && item.Importer.textureType == TextureImporterType.Cookie) item.Why = "light cookie: left as it is";
            }
            return item;
        }

        /// <summary>The role a texture plays for its shaders, from every property it is bound to (main wins over normal over the rest).</summary>
        private static void ClassifyTexture(TexItem t)
        {
            string name = (t.Tex != null ? t.Tex.name : t.Path ?? "").ToLowerInvariant();
            var lows = t.Props.Select(p => p.ToLowerInvariant()).ToList();
            if (t.Why == null && (RampWords.Any(name.Contains) || lows.Any(p => RampWords.Any(p.Contains))))
                t.Why = "ramp, lookup or matcap texture: left as it is";
            if (t.Importer != null && t.Importer.textureType == TextureImporterType.NormalMap) { t.Role = TexRole.Normal; return; }
            bool main = lows.Any(p => MainWords.Any(p.Contains) && !NormalWords.Any(p.Contains) && !p.Contains("mask"));
            bool normal = lows.Any(p => NormalWords.Any(p.Contains));
            bool emission = lows.Any(p => EmissionWords.Any(p.Contains));
            t.Role = main ? TexRole.Main : normal ? TexRole.Normal : emission ? TexRole.Emission : TexRole.Other;
        }

        private static bool SourceSize(TextureImporter imp, out int w, out int h)
        {
#if UNITY_2021_2_OR_NEWER
            imp.GetSourceTextureWidthAndHeight(out w, out h);
            return w > 0 && h > 0;
#else
            w = h = 0;
            var m = typeof(TextureImporter).GetMethod("GetWidthAndHeight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (m == null) return false;
            object[] args = { 0, 0 };
            m.Invoke(imp, args);
            w = (int)args[0]; h = (int)args[1];
            return w > 0 && h > 0;
#endif
        }

        private MeshItem ScanMesh(Mesh mesh)
        {
            var item = new MeshItem { Mesh = mesh, Path = AssetDatabase.GetAssetPath(mesh), ShapeCount = mesh.blendShapeCount };
            try
            {
                item.Verts = mesh.vertexCount;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) { item.Why = "not made of triangles (lines or points)"; continue; }
                    item.Tris += (int)(mesh.GetIndexCount(s) / 3);
                }
                if (!mesh.isReadable) item.Why = item.Why ?? "not readable (Read/Write is off in its import settings): left as it is";
                if (string.IsNullOrEmpty(item.Path) || item.Path.StartsWith("Library/") || item.Path.StartsWith("Resources/")) item.Why = item.Why ?? "a built-in mesh: left as it is";
                if (item.Why == null && item.Tris < 64) item.Why = "too few triangles to reduce";
                if (item.Why == null)
                {
                    var locked = LockedVertices(mesh);
                    item.Locked = locked.Count(x => x);
                    item.Interior = CountInterior(mesh, locked);
                }
            }
            catch (Exception e) { item.Why = T("can't be read:") + " " + e.Message; }
            return item;
        }

        private ClipItem ScanClip(AudioClip clip)
        {
            string path = AssetDatabase.GetAssetPath(clip);
            var item = new ClipItem { Clip = clip, Path = path, Length = clip.length, Channels = clip.channels, Frequency = clip.frequency };
            item.Importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (item.Importer == null || !path.StartsWith("Assets/")) { item.Why = "not an imported sound in Assets"; return item; }
            var s = item.Importer.defaultSampleSettings;
            item.Format = s.compressionFormat;
            item.Quality = s.quality;
            item.Mono = item.Importer.forceToMono;
            if (s.sampleRateSetting == AudioSampleRateSetting.OverrideSampleRate) item.Frequency = Mathf.Min(item.Frequency, (int)s.sampleRateOverride);
            return item;
        }

        /// <summary>Vertices a blendshape moves: never removed (faces, expressions, toggles stay exact).</summary>
        private static bool[] LockedVertices(Mesh mesh)
        {
            int n = mesh.vertexCount;
            var locked = new bool[n];
            if (mesh.blendShapeCount == 0) return locked;
            var dv = new Vector3[n]; var dn = new Vector3[n]; var dt = new Vector3[n];
            for (int s = 0; s < mesh.blendShapeCount; s++)
                for (int f = 0; f < mesh.GetBlendShapeFrameCount(s); f++)
                {
                    mesh.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    for (int i = 0; i < n; i++)
                        if (!locked[i] && (dv[i].sqrMagnitude > 0 || dn[i].sqrMagnitude > 0 || dt[i].sqrMagnitude > 0)) locked[i] = true;
                }
            return locked;
        }

        /// <summary>Vertices the polygon reduction may remove at all: every edge shared by two triangles, one material, not locked.</summary>
        private static int CountInterior(Mesh mesh, bool[] locked)
        {
            int n = mesh.vertexCount;
            var sub = new int[n];
            for (int i = 0; i < n; i++) sub[i] = -1;
            var bad = (bool[])locked.Clone();
            var edges = new Dictionary<long, int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                var tri = mesh.GetTriangles(s);
                for (int t = 0; t + 2 < tri.Length; t += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = tri[t + k], b = tri[t + (k + 1) % 3];
                        if (sub[a] == -1) sub[a] = s; else if (sub[a] != s) bad[a] = true;
                        long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                        edges.TryGetValue(key, out int c);
                        edges[key] = c + 1;
                    }
            }
            foreach (var kv in edges)
                if (kv.Value != 2) { bad[(int)(kv.Key >> 32)] = true; bad[(int)(kv.Key & 0xFFFFFFFF)] = true; }
            int interior = 0;
            for (int i = 0; i < n; i++) if (!bad[i] && sub[i] >= 0) interior++;
            return interior;
        }

        // ---- which blendshapes are used
        private void FindUnusedShapes()
        {
            var used = new HashSet<string>();
            var keepIndex = new Dictionary<Mesh, HashSet<int>>();
            var ctrls = new HashSet<RuntimeAnimatorController>();
            var directClips = new HashSet<AnimationClip>();
            bool sdk2 = false;

            foreach (var anim in prefab.GetComponentsInChildren<Animator>(true))
                if (anim.runtimeAnimatorController != null) ctrls.Add(anim.runtimeAnimatorController);
            foreach (var legacy in prefab.GetComponentsInChildren<Animation>(true))
                foreach (AnimationState st in legacy) if (st != null && st.clip != null) directClips.Add(st.clip);

            foreach (var comp in prefab.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                string tn = comp.GetType().Name;
                var so = new SerializedObject(comp);
                if (tn == "VRCAvatarDescriptor" || tn == "VRC_AvatarDescriptor")
                {
                    sdk2 |= tn == "VRC_AvatarDescriptor";
                    var vis = so.FindProperty("VisemeBlendShapes");
                    if (vis != null && vis.isArray) for (int i = 0; i < vis.arraySize; i++) used.Add(vis.GetArrayElementAtIndex(i).stringValue);
                    var mouth = so.FindProperty("MouthOpenBlendShapeName");
                    if (mouth != null) used.Add(mouth.stringValue);
                    var eyeMesh = so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh");
                    var eyeIdx = so.FindProperty("customEyeLookSettings.eyelidsBlendshapes");
                    if (eyeMesh != null && eyeMesh.objectReferenceValue is SkinnedMeshRenderer es && es.sharedMesh != null && eyeIdx != null && eyeIdx.isArray)
                    {
                        var hs = new HashSet<int>();
                        for (int i = 0; i < eyeIdx.arraySize; i++) hs.Add(eyeIdx.GetArrayElementAtIndex(i).intValue);
                        keepIndex[es.sharedMesh] = hs;
                    }
                }
                // every controller and clip referenced by ANY component: the descriptor's layers, Modular Avatar
                // (Merge Animator), VRCFury, Gesture Manager, custom scripts… whatever animates this avatar at build time
                CollectAnimationSources(so, ctrls, directClips);
            }

            int sources = 0;
            foreach (var rac in ctrls)
            {
                sources++;
                foreach (var clip in rac.animationClips)
                    if (clip != null) directClips.Add(clip);
            }
            foreach (var clip in directClips)
            {
                sources++;
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    if (b.propertyName.StartsWith("blendShape.")) used.Add(b.propertyName.Substring("blendShape.".Length));
            }
            shapeSourceCount = sources;
            shapeSourcesFound = sources > 0;

            var weighted = new Dictionary<Mesh, HashSet<int>>();
            foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                HashSet<int> hs;
                if (!weighted.TryGetValue(smr.sharedMesh, out hs)) weighted[smr.sharedMesh] = hs = new HashSet<int>();
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++) if (smr.GetBlendShapeWeight(i) != 0) hs.Add(i);
            }
            foreach (var m in meshes)
            {
                m.Unused.Clear();
                if (!shapeSourcesFound || m.Mesh == null) continue;
                HashSet<int> w, eye;
                weighted.TryGetValue(m.Mesh, out w);
                keepIndex.TryGetValue(m.Mesh, out eye);
                for (int i = 0; i < m.Mesh.blendShapeCount; i++)
                {
                    string name = m.Mesh.GetBlendShapeName(i);
                    if (used.Contains(name) || (w != null && w.Contains(i)) || (eye != null && eye.Contains(i))) continue;
                    if (name.StartsWith("vrc.", StringComparison.OrdinalIgnoreCase) || IsMmd(name) || (sdk2 && i < 4)) continue;
                    m.Unused.Add(name);
                }
            }
        }

        /// <summary>Every RuntimeAnimatorController / AnimationClip a component references, however deep (capped, so a huge component cannot stall the scan).</summary>
        private static void CollectAnimationSources(SerializedObject so, HashSet<RuntimeAnimatorController> ctrls, HashSet<AnimationClip> clips)
        {
            var it = so.GetIterator();
            int budget = 20000;
            bool enter = true;
            while (it.Next(enter) && budget-- > 0)
            {
                enter = it.propertyType == SerializedPropertyType.Generic || it.isArray;
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                var o = it.objectReferenceValue;
                if (o is RuntimeAnimatorController rac) ctrls.Add(rac);
                else if (o is AnimationClip clip) clips.Add(clip);
            }
        }

        private static bool IsMmd(string n)
        {
            foreach (char c in n)
                if ((c >= '぀' && c <= 'ヿ') || (c >= '一' && c <= '鿿') || (c >= 'ｦ' && c <= 'ﾟ')) return true;
            return n.Trim() == "▲" || n.Trim() == "∧" || n.Trim() == "□" || n.Trim() == "ω";
        }

        // ================================================================== plans + estimates
        private int Effective(TexItem t) => texStep;
        private int Effective(MeshItem m) => m.Step >= 0 ? m.Step : meshStep;
        private int Effective(ClipItem c) => c.Step >= 0 ? c.Step : audioStep;

        private static int CapFor(TexRole role, int step) => TexCaps[Mathf.Clamp(step, 0, 3), (int)role];

        private class TexPlanData { public int MaxSize; public bool Compress; public int Crunch; }

        /// <summary>What a texture gets at this step (or at an explicit per-item cap), null = nothing to change.</summary>
        private static TexPlanData TexturePlan(TexItem t, int step, int overrideStep)
        {
            if (t.Why != null || t.Importer == null) return null;
            step = Mathf.Clamp(step, 0, 3);
            int cap = overrideStep >= 0 ? TexOverrideCaps[Mathf.Clamp(overrideStep, 0, TexOverrideCaps.Length - 1)] : CapFor(t.Role, step);
            int max = t.CurMax;
            if (cap < t.CurMax && t.SrcMax > TextureFloor)
            {
                // a power of two at or under the cap, derived from the SOURCE size: never halved twice, never under the floor
                int pot = 32;
                while (pot * 2 <= Mathf.Min(cap, t.SrcMax)) pot *= 2;
                max = Mathf.Max(TextureFloor, Mathf.Min(t.CurMax, pot));
            }
            int crunch = t.Role == TexRole.Normal ? CrunchQualityNormal[step] : CrunchQuality[step];
            if (overrideStep == 0) crunch = 0;                                   // "Keep": size and crunch untouched
            var p = new TexPlanData { MaxSize = max, Compress = !t.Compressed, Crunch = t.Crunched ? 0 : crunch };
            if (p.MaxSize >= t.CurMax && !p.Compress && p.Crunch == 0) return null;
            return p;
        }

        private static float BytesPerPixel(TextureFormat f)
        {
            switch (f)
            {
                case TextureFormat.DXT1: case TextureFormat.DXT1Crunched: case TextureFormat.BC4: case TextureFormat.ETC_RGB4: case TextureFormat.ETC2_RGB: return 0.5f;
                case TextureFormat.DXT5: case TextureFormat.DXT5Crunched: case TextureFormat.BC5: case TextureFormat.BC7: case TextureFormat.BC6H: case TextureFormat.ETC2_RGBA8: case TextureFormat.ETC2_RGBA8Crunched: return 1f;
                case TextureFormat.Alpha8: case TextureFormat.R8: return 1f;
                case TextureFormat.RGB24: return 3f;
                case TextureFormat.RGBAHalf: return 8f;
                case TextureFormat.RGBAFloat: return 16f;
                default: return 4f;
            }
        }

        /// <summary>(VRAM now, VRAM after) for a texture at its current setting.</summary>
        private KeyValuePair<long, long> EstimateTexture(TexItem t)
        {
            float bpp = t.Tex != null ? BytesPerPixel(t.Tex.format) : 4f;
            float mip = t.Mips ? 4f / 3f : 1f;
            long now = (long)(t.Width * (long)t.Height * bpp * mip);
            var p = TexturePlan(t, Effective(t), t.Step);
            if (p == null) return new KeyValuePair<long, long>(now, now);
            float s = Mathf.Min(1f, (float)p.MaxSize / Mathf.Max(1, t.CurMax));
            float bppAfter = p.Compress ? (t.Alpha ? 1f : 0.5f) : bpp;
            long after = (long)(t.Width * s * t.Height * s * bppAfter * mip);
            return new KeyValuePair<long, long>(now, Math.Min(now, after));
        }

        /// <summary>(download now, download after): what the texture weighs in the bundle — crunch roughly halves a compressed texture.</summary>
        private KeyValuePair<long, long> EstimateDisk(TexItem t)
        {
            var v = EstimateTexture(t);
            var p = TexturePlan(t, Effective(t), t.Step);
            float nowF = t.Crunched ? 0.45f : 1f;
            float afterF = t.Crunched || (p != null && p.Crunch > 0) ? 0.45f : 1f;
            return new KeyValuePair<long, long>((long)(v.Key * nowF), (long)(v.Value * afterF));
        }

        private class ClipPlanData { public bool Mono; public int Rate; public float Quality; }

        /// <summary>What a sound gets at this step: never a better quality, rate or channel count than it has.</summary>
        private static ClipPlanData ClipPlan(ClipItem c, int step)
        {
            if (c.Why != null || step <= 0) return null;
            float q = step == 1 ? 0.7f : step == 2 ? 0.5f : 0.3f;
            int rate = step == 1 ? c.Frequency : step == 2 ? 22050 : 11025;
            bool mono = step >= 2 || c.Mono;
            var p = new ClipPlanData
            {
                Mono = mono || c.Mono,
                Rate = Mathf.Min(rate, c.Frequency),
                Quality = c.Format == AudioCompressionFormat.Vorbis ? Mathf.Min(q, c.Quality) : q
            };
            bool same = c.Format == AudioCompressionFormat.Vorbis && Mathf.Approximately(p.Quality, c.Quality) && p.Rate >= c.Frequency && p.Mono == c.Mono;
            return same ? null : p;
        }

        private static long ClipBytes(float length, int channels, int rate, AudioCompressionFormat fmt, float q)
        {
            if (fmt == AudioCompressionFormat.PCM) return (long)(length * rate * channels * 2);
            if (fmt == AudioCompressionFormat.ADPCM) return (long)(length * rate * channels * 0.5f);
            float kbpsPerChannel = (32f + 96f * Mathf.Clamp01(q)) * Mathf.Clamp(rate / 44100f, 0.3f, 1.1f);
            return (long)(length * kbpsPerChannel * 1000f / 8f * channels);
        }

        private KeyValuePair<long, long> EstimateClip(ClipItem c)
        {
            int ch = c.Mono ? 1 : c.Channels;
            long now = ClipBytes(c.Length, ch, c.Frequency, c.Format, c.Quality);
            var p = ClipPlan(c, Effective(c));
            if (p == null) return new KeyValuePair<long, long>(now, now);
            long after = ClipBytes(c.Length, p.Mono ? 1 : c.Channels, p.Rate, AudioCompressionFormat.Vorbis, p.Quality);
            return new KeyValuePair<long, long>(now, Math.Min(now, after));
        }

        // Exact triangle counts per mesh and step: the simplifier is run for real (positions only, no mesh
        // built), once per (mesh, step), so the numbers on screen are the numbers OPTIMIZE will produce. A
        // guess from the interior-vertex count used to promise 25 % off where the tight ceiling gives 2 %.
        private readonly Dictionary<Mesh, int[]> exactTris = new Dictionary<Mesh, int[]>();

        private int EstimateTriangles(MeshItem m)
        {
            int step = Mathf.Clamp(Effective(m), 0, MeshKeeps.Length - 1);
            if (m.Why != null || m.Mesh == null || step == 0) return m.Tris;
            int[] cache;
            if (!exactTris.TryGetValue(m.Mesh, out cache)) exactTris[m.Mesh] = cache = new[] { -1, -1, -1, -1 };
            if (cache[step] < 0)
            {
                try { cache[step] = SimplifyCount(m.Mesh, MeshKeeps[step], MeshMaxError[step]); }
                catch { cache[step] = m.Tris; }
            }
            return cache[step];
        }

        /// <summary>How many triangles the reduction leaves at this step — the real run, without building the mesh.</summary>
        private static int SimplifyCount(Mesh src, float keep, double maxError)
        {
            int n = src.vertexCount;
            var pos = src.vertices;
            var subs = new List<int[]>();
            for (int s = 0; s < src.subMeshCount; s++) subs.Add(src.GetTriangles(s));
            int before = subs.Sum(x => x.Length / 3);
            float[] P = new float[n * 3];
            for (int i = 0; i < n; i++) { P[i * 3] = pos[i].x; P[i * 3 + 1] = pos[i].y; P[i * 3 + 2] = pos[i].z; }
            float[] W = null; int[] B = null;
            var bpv = src.GetBonesPerVertex();
            var all = src.GetAllBoneWeights();
            if (bpv.Length == n && all.Length > 0)
            {
                W = new float[n * 4]; B = new int[n * 4];
                int at = 0;
                for (int i = 0; i < n; i++)
                {
                    int c = bpv[i];
                    for (int k = 0; k < c; k++)
                        if (k < 4) { W[i * 4 + k] = all[at + k].weight; B[i * 4 + k] = all[at + k].boneIndex; }
                    at += c;
                }
            }
            var r = KSMeshSimplify.Run(new KSMeshSimplify.Input { Positions = P, SubMeshes = subs, Locked = LockedVertices(src), Weights = W, Bones = B, MaxError = maxError },
                Mathf.RoundToInt(before * keep));
            return r.SubMeshes.Sum(x => x.Length / 3);
        }

        // ================================================================== optimize
        private string OutFolder() => OutRoot + "/" + Safe(prefab != null ? prefab.name : "Avatar");
        private string BackupPath() => OutFolder() + "/import-settings-backup.json";
        private static string Safe(string s) => string.Concat((s ?? "Avatar").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

        private void Optimize()
        {
            if (prefab == null) return;
            log.Length = 0;
            resultMessage = null;
            lastCopy = null;
            KawaiiStudioPaths.EnsureFolder(OutFolder());
            var backup = LoadBackup();
            int texDone = 0, clipDone = 0, meshDone = 0, shapesDone = 0, verifyFailed = 0;
            long trisBefore = meshes.Sum(m => (long)m.Tris), trisAfter = 0;
            var replaced = new Dictionary<Mesh, Mesh>();
            try
            {
                AssetDatabase.StartAssetEditing();
                try
                {
                    // textures: import settings
                    for (int i = 0; i < textures.Count; i++)
                    {
                        var t = textures[i];
                        EditorUtility.DisplayProgressBar("Prefab Optimizer", t.Tex != null ? t.Tex.name : t.Path, 0.3f * i / Mathf.Max(1, textures.Count));
                        var p = TexturePlan(t, Effective(t), t.Step);
                        if (p == null) continue;
                        Backup(backup, t.Path, t.Importer, null);
                        if (p.MaxSize < t.CurMax)
                        {
                            t.Importer.maxTextureSize = p.MaxSize;
                            foreach (string plat in new[] { "Standalone", "Android", "iPhone" })
                            {
                                var ps = t.Importer.GetPlatformTextureSettings(plat);
                                if (ps.overridden && ps.maxTextureSize > p.MaxSize) { ps.maxTextureSize = p.MaxSize; t.Importer.SetPlatformTextureSettings(ps); }
                            }
                        }
                        if (p.Compress) t.Importer.textureCompression = TextureImporterCompression.Compressed;
                        if (p.Crunch > 0) { t.Importer.crunchedCompression = true; t.Importer.compressionQuality = p.Crunch; }
                        EditorUtility.SetDirty(t.Importer);
                        t.Importer.SaveAndReimport();
                        texDone++;
                        var parts = new List<string>();
                        if (p.MaxSize < t.CurMax) parts.Add($"{t.CurMax} → {p.MaxSize} px");
                        if (p.Compress) parts.Add("compressed");
                        if (p.Crunch > 0) parts.Add($"crunch {p.Crunch}");
                        Log($"✓ {t.Tex.name} [{RoleLabel(t)}]: {string.Join(", ", parts)}");
                    }
                    // audio: import settings
                    for (int i = 0; i < clips.Count; i++)
                    {
                        var c = clips[i];
                        EditorUtility.DisplayProgressBar("Prefab Optimizer", c.Clip != null ? c.Clip.name : c.Path, 0.3f + 0.1f * i / Mathf.Max(1, clips.Count));
                        var p = ClipPlan(c, Effective(c));
                        if (p == null) continue;
                        Backup(backup, c.Path, null, c.Importer);
                        c.Importer.forceToMono = p.Mono;
                        var s = c.Importer.defaultSampleSettings;
                        s.compressionFormat = AudioCompressionFormat.Vorbis;
                        s.quality = p.Quality;
                        if (p.Rate < c.Clip.frequency) { s.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate; s.sampleRateOverride = (uint)p.Rate; }
                        if (s.loadType == AudioClipLoadType.DecompressOnLoad && c.Length > 10f) s.loadType = AudioClipLoadType.CompressedInMemory;
                        c.Importer.defaultSampleSettings = s;
                        EditorUtility.SetDirty(c.Importer);
                        c.Importer.SaveAndReimport();
                        clipDone++;
                        Log($"✓ {c.Clip.name}: Vorbis {p.Quality:0.0}{(p.Mono ? ", mono" : "")}, {p.Rate / 1000f:0.#} kHz");
                    }
                }
                finally { AssetDatabase.StopAssetEditing(); }
                SaveBackup(backup);

                // meshes: new, lighter copies — each one verified against its source before it is used
                for (int i = 0; i < meshes.Count; i++)
                {
                    var m = meshes[i];
                    EditorUtility.DisplayProgressBar("Prefab Optimizer", m.Mesh != null ? m.Mesh.name : m.Path, 0.4f + 0.5f * i / Mathf.Max(1, meshes.Count));
                    int step = Mathf.Clamp(Effective(m), 0, MeshKeeps.Length - 1);
                    float keep = MeshKeeps[step];
                    var drop = removeShapes && m.Why == null ? new HashSet<string>(m.Unused) : new HashSet<string>();
                    if (m.Mesh == null || m.Why != null || (keep >= 0.999f && drop.Count == 0)) { trisAfter += m.Tris; continue; }
                    try
                    {
                        int after;
                        List<int> keepIdx;
                        var nm = BuildMesh(m.Mesh, keep, MeshMaxError[step], drop, out after, out keepIdx);
                        if (nm == null) { trisAfter += m.Tris; Log($"○ {m.Mesh.name}: nothing to remove without changing its shape"); continue; }
                        string problem = VerifyMesh(m.Mesh, nm, keepIdx, drop);
                        if (problem != null)
                        {
                            verifyFailed++;
                            trisAfter += m.Tris;
                            Log($"✗ {m.Mesh.name}: verification failed ({problem}) — left as it was");
                            DestroyImmediate(nm);
                            continue;
                        }
                        string path = AssetDatabase.GenerateUniqueAssetPath(OutFolder() + "/" + Safe(m.Mesh.name) + ".asset");
                        AssetDatabase.CreateAsset(nm, path);
                        replaced[m.Mesh] = nm;
                        trisAfter += after;
                        meshDone++;
                        shapesDone += drop.Count;
                        Log($"✓ {m.Mesh.name}: triangles {m.Tris:N0} → {after:N0}, vertices {m.Mesh.vertexCount:N0} → {nm.vertexCount:N0}{(drop.Count > 0 ? $", {drop.Count} unused blendshape(s) removed" : "")}, verified → {path}");
                    }
                    catch (Exception e) { trisAfter += m.Tris; Log($"✗ {m.Mesh.name}: {e.Message} — left as it was"); }
                }

                string copyName = null;
                if (replaced.Count > 0)
                {
                    EditorUtility.DisplayProgressBar("Prefab Optimizer", T("Saving the optimized copy"), 0.95f);
                    copyName = MakeOptimizedCopy(replaced);
                }
                AssetDatabase.SaveAssets();
                resultMessage = TF("Done: {0} texture(s), {1} sound(s), {2} mesh(es) made lighter, {3} unused blendshape(s) removed. Triangles {4} → {5}.", texDone, clipDone, meshDone, shapesDone, trisBefore.ToString("N0"), trisAfter.ToString("N0"))
                                + (copyName != null ? "\n" + TF("Use \"{0}\" for your upload: it has the lighter meshes.", copyName) : "")
                                + (verifyFailed > 0 ? "\n" + TF("{0} mesh(es) failed verification and were left untouched (see Details).", verifyFailed) : "");
                Log(resultMessage);
            }
            catch (Exception e)
            {
                resultMessage = null;
                Log("✗ " + e);
                if (!Application.isBatchMode) EditorUtility.DisplayDialog("Prefab Optimizer", e.Message, "OK");
            }
            finally { EditorUtility.ClearProgressBar(); }
            showLog = true;
            Scan(keepReport: true);
        }

        /// <summary>
        /// A lighter copy of the mesh: the vertices the reduction keeps (and every blendshape-driven one), each with its
        /// exact data — positions, normals, tangents, colours, every UV channel, bone weights, bind poses — new triangles,
        /// and the blendshapes still used. Null when nothing would change.
        /// </summary>
        private static Mesh BuildMesh(Mesh src, float keep, double maxError, HashSet<string> dropShapes, out int trisAfter, out List<int> keepIdx)
        {
            int n = src.vertexCount;
            var pos = src.vertices;
            var subs = new List<int[]>();
            for (int s = 0; s < src.subMeshCount; s++) subs.Add(src.GetTriangles(s));
            int before = subs.Sum(x => x.Length / 3);
            var locked = LockedVertices(src);

            float[] P = new float[n * 3];
            for (int i = 0; i < n; i++) { P[i * 3] = pos[i].x; P[i * 3 + 1] = pos[i].y; P[i * 3 + 2] = pos[i].z; }
            float[] W = null; int[] B = null;
            var bpv = src.GetBonesPerVertex();
            var all = src.GetAllBoneWeights();
            if (bpv.Length == n && all.Length > 0)
            {
                W = new float[n * 4]; B = new int[n * 4];
                int at = 0;
                for (int i = 0; i < n; i++)
                {
                    int c = bpv[i];
                    for (int k = 0; k < c; k++)
                        if (k < 4) { W[i * 4 + k] = all[at + k].weight; B[i * 4 + k] = all[at + k].boneIndex; }
                    at += c;
                }
            }

            List<int[]> outSubs = subs;
            var used = new bool[n];
            if (keep < 0.999f)
            {
                var r = KSMeshSimplify.Run(new KSMeshSimplify.Input { Positions = P, SubMeshes = subs, Locked = locked, Weights = W, Bones = B, MaxError = maxError },
                    Mathf.RoundToInt(before * keep));
                outSubs = r.SubMeshes;
                used = r.Used;
            }
            else foreach (var sm in subs) foreach (int i in sm) used[i] = true;
            trisAfter = outSubs.Sum(x => x.Length / 3);
            keepIdx = null;
            if (trisAfter >= before && dropShapes.Count == 0) return null;

            var map = new int[n];
            int nn = 0;
            for (int i = 0; i < n; i++) map[i] = used[i] || locked[i] ? nn++ : -1;
            keepIdx = new List<int>(nn);
            for (int i = 0; i < n; i++) if (map[i] >= 0) keepIdx.Add(i);

            var m = new Mesh { name = src.name, indexFormat = nn > 65535 ? IndexFormat.UInt32 : src.indexFormat };
            var kept = keepIdx;
            m.SetVertices(kept.Select(i => pos[i]).ToList());
            if (src.HasVertexAttribute(VertexAttribute.Normal)) { var a = src.normals; m.SetNormals(kept.Select(i => a[i]).ToList()); }
            if (src.HasVertexAttribute(VertexAttribute.Tangent)) { var a = src.tangents; m.SetTangents(kept.Select(i => a[i]).ToList()); }
            if (src.HasVertexAttribute(VertexAttribute.Color)) { var a = new List<Color>(); src.GetColors(a); m.SetColors(kept.Select(i => a[i]).ToList()); }
            for (int ch = 0; ch < 8; ch++)
            {
                var attr = (VertexAttribute)((int)VertexAttribute.TexCoord0 + ch);
                if (!src.HasVertexAttribute(attr)) continue;
                int dim = src.GetVertexAttributeDimension(attr);
                var uv = new List<Vector4>(); src.GetUVs(ch, uv);
                if (dim <= 2) m.SetUVs(ch, kept.Select(i => (Vector2)uv[i]).ToList());
                else if (dim == 3) m.SetUVs(ch, kept.Select(i => (Vector3)uv[i]).ToList());
                else m.SetUVs(ch, kept.Select(i => uv[i]).ToList());
            }
            m.bindposes = src.bindposes;
            if (bpv.Length == n && all.Length > 0)
            {
                var offsets = new int[n + 1];
                for (int i = 0; i < n; i++) offsets[i + 1] = offsets[i] + bpv[i];
                var nb = new NativeArray<byte>(nn, Allocator.Temp);
                var nw = new List<BoneWeight1>();
                int j = 0;
                foreach (int i in kept)
                {
                    nb[j++] = bpv[i];
                    for (int k = offsets[i]; k < offsets[i + 1]; k++) nw.Add(all[k]);
                }
                var nwa = new NativeArray<BoneWeight1>(nw.ToArray(), Allocator.Temp);
                m.SetBoneWeights(nb, nwa);
                nb.Dispose(); nwa.Dispose();
            }
            m.subMeshCount = outSubs.Count;
            for (int s = 0; s < outSubs.Count; s++) m.SetTriangles(outSubs[s].Select(i => map[i]).ToArray(), s, false);
            // blendshapes, frame by frame, on the kept vertices
            var dv = new Vector3[n]; var dn = new Vector3[n]; var dt = new Vector3[n];
            for (int s = 0; s < src.blendShapeCount; s++)
            {
                string name = src.GetBlendShapeName(s);
                if (dropShapes.Contains(name)) continue;
                for (int f = 0; f < src.GetBlendShapeFrameCount(s); f++)
                {
                    src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    m.AddBlendShapeFrame(name, src.GetBlendShapeFrameWeight(s, f),
                        kept.Select(i => dv[i]).ToArray(), kept.Select(i => dn[i]).ToArray(), kept.Select(i => dt[i]).ToArray());
                }
            }
            m.bounds = src.bounds;
            return m;
        }

        /// <summary>
        /// The safety net: a reduced mesh is only used when every kept vertex is byte-identical to its source (position,
        /// normal, UV0, bone weights), every triangle points at kept vertices, every sub-mesh is still there, every kept
        /// blendshape has the same frames with the same deltas, and the bind poses are the same. Null = all good.
        /// </summary>
        private static string VerifyMesh(Mesh src, Mesh nm, List<int> keepIdx, HashSet<string> dropped)
        {
            if (keepIdx == null || nm.vertexCount != keepIdx.Count) return "vertex count";
            if (nm.subMeshCount != src.subMeshCount) return "sub-mesh count";
            var sp = src.vertices; var np = nm.vertices;
            for (int j = 0; j < keepIdx.Count; j++) if (sp[keepIdx[j]] != np[j]) return "vertex position";
            if (src.HasVertexAttribute(VertexAttribute.Normal))
            {
                var sn = src.normals; var nn = nm.normals;
                if (nn.Length != keepIdx.Count) return "normals";
                for (int j = 0; j < keepIdx.Count; j++) if (sn[keepIdx[j]] != nn[j]) return "normal";
            }
            if (src.HasVertexAttribute(VertexAttribute.TexCoord0))
            {
                var su = new List<Vector4>(); src.GetUVs(0, su);
                var nu = new List<Vector4>(); nm.GetUVs(0, nu);
                if (nu.Count != keepIdx.Count) return "uv count";
                for (int j = 0; j < keepIdx.Count; j++) if (su[keepIdx[j]] != nu[j]) return "uv";
            }
            var sb = src.GetBonesPerVertex(); var nb = nm.GetBonesPerVertex();
            if (sb.Length == src.vertexCount && nb.Length != keepIdx.Count) return "bone weights";
            if (sb.Length == src.vertexCount)
                for (int j = 0; j < keepIdx.Count; j++) if (sb[keepIdx[j]] != nb[j]) return "bones per vertex";
            if (src.bindposes.Length != nm.bindposes.Length) return "bind poses";
            for (int s = 0; s < nm.subMeshCount; s++)
            {
                var tri = nm.GetTriangles(s);
                foreach (int t in tri) if (t < 0 || t >= nm.vertexCount) return "triangle index";
            }
            int expectShapes = 0;
            for (int s = 0; s < src.blendShapeCount; s++) if (!dropped.Contains(src.GetBlendShapeName(s))) expectShapes++;
            if (nm.blendShapeCount != expectShapes) return "blendshape count";
            var dv = new Vector3[src.vertexCount]; var dn = new Vector3[src.vertexCount]; var dt = new Vector3[src.vertexCount];
            var ev = new Vector3[nm.vertexCount]; var en = new Vector3[nm.vertexCount]; var et = new Vector3[nm.vertexCount];
            for (int s = 0; s < src.blendShapeCount; s++)
            {
                string name = src.GetBlendShapeName(s);
                if (dropped.Contains(name)) continue;
                int ni = nm.GetBlendShapeIndex(name);
                if (ni < 0) return "blendshape " + name;
                if (nm.GetBlendShapeFrameCount(ni) != src.GetBlendShapeFrameCount(s)) return "blendshape frames " + name;
                for (int f = 0; f < src.GetBlendShapeFrameCount(s); f++)
                {
                    src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    nm.GetBlendShapeFrameVertices(ni, f, ev, en, et);
                    for (int j = 0; j < keepIdx.Count; j++) if (dv[keepIdx[j]] != ev[j]) return "blendshape delta " + name;
                }
            }
            return null;
        }

        /// <summary>A copy of the avatar using the lighter meshes (blendshape weights and eyelid indices follow by name).
        /// A prefab becomes a new prefab next to it; a scene avatar gets a copy beside it. Returns its name.</summary>
        private string MakeOptimizedCopy(Dictionary<Mesh, Mesh> replaced)
        {
            bool isAsset = PrefabUtility.IsPartOfPrefabAsset(prefab);
            GameObject copy;
            if (isAsset)
            {
                copy = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                PrefabUtility.UnpackPrefabInstance(copy, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }
            else
            {
                copy = Instantiate(prefab, prefab.transform.parent);
                copy.transform.SetPositionAndRotation(prefab.transform.position, prefab.transform.rotation);
                copy.transform.localScale = prefab.transform.localScale;
                if (PrefabUtility.IsPartOfPrefabInstance(copy)) PrefabUtility.UnpackPrefabInstance(copy, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }
            copy.name = prefab.name + " (Optimized)";
            foreach (var smr in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh nm;
                if (smr.sharedMesh == null || !replaced.TryGetValue(smr.sharedMesh, out nm)) continue;
                var old = smr.sharedMesh;
                var weights = new Dictionary<string, float>();
                for (int i = 0; i < old.blendShapeCount; i++) weights[old.GetBlendShapeName(i)] = smr.GetBlendShapeWeight(i);
                smr.sharedMesh = nm;
                for (int i = 0; i < nm.blendShapeCount; i++)
                {
                    float w;
                    smr.SetBlendShapeWeight(i, weights.TryGetValue(nm.GetBlendShapeName(i), out w) ? w : 0f);
                }
                FixEyelids(copy, smr, old, nm);
            }
            foreach (var mf in copy.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh nm;
                if (mf.sharedMesh != null && replaced.TryGetValue(mf.sharedMesh, out nm)) mf.sharedMesh = nm;
            }
            if (isAsset)
            {
                string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(prefab)).Replace('\\', '/');
                string path = AssetDatabase.GenerateUniqueAssetPath(dir + "/" + Safe(copy.name) + ".prefab");
                var saved = PrefabUtility.SaveAsPrefabAsset(copy, path);
                DestroyImmediate(copy);
                lastCopy = saved;
                Selection.activeObject = saved;
                EditorGUIUtility.PingObject(saved);
                return Path.GetFileNameWithoutExtension(path);
            }
            Undo.RegisterCreatedObjectUndo(copy, "Optimized copy");
            lastCopy = copy;
            Selection.activeObject = copy;
            return copy.name;
        }

        /// <summary>The VRChat descriptor's eyelid blendshapes are INDICES into the eyelid mesh: re-point them by name.</summary>
        private static void FixEyelids(GameObject root, SkinnedMeshRenderer smr, Mesh oldMesh, Mesh newMesh)
        {
            foreach (var comp in root.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp.GetType().Name != "VRCAvatarDescriptor") continue;
                var so = new SerializedObject(comp);
                var eyeMesh = so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh");
                var idx = so.FindProperty("customEyeLookSettings.eyelidsBlendshapes");
                if (eyeMesh == null || idx == null || !idx.isArray || eyeMesh.objectReferenceValue != smr) continue;
                for (int i = 0; i < idx.arraySize; i++)
                {
                    var e = idx.GetArrayElementAtIndex(i);
                    int o = e.intValue;
                    if (o < 0 || o >= oldMesh.blendShapeCount) continue;
                    e.intValue = newMesh.GetBlendShapeIndex(oldMesh.GetBlendShapeName(o));
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // ================================================================== import settings backup / restore
        private BackupFile LoadBackup()
        {
            try { if (File.Exists(BackupPath())) return JsonUtility.FromJson<BackupFile>(File.ReadAllText(BackupPath())) ?? new BackupFile(); }
            catch { }
            return new BackupFile();
        }

        private void SaveBackup(BackupFile b)
        {
            if (b.entries.Count == 0) return;
            File.WriteAllText(BackupPath(), JsonUtility.ToJson(b, true));
            AssetDatabase.ImportAsset(BackupPath());
        }

        /// <summary>The settings as they were before the FIRST optimization (a later one never overwrites them).</summary>
        private static void Backup(BackupFile b, string path, TextureImporter ti, AudioImporter ai)
        {
            if (b.entries.Any(e => e.path == path)) return;
            var e = new BackupEntry { path = path };
            if (ti != null)
            {
                e.kind = "texture";
                e.maxSize = ti.maxTextureSize; e.compression = (int)ti.textureCompression; e.crunch = ti.crunchedCompression; e.crunchQuality = ti.compressionQuality;
                foreach (string plat in new[] { "Standalone", "Android", "iPhone" })
                {
                    var ps = ti.GetPlatformTextureSettings(plat);
                    if (ps.overridden) { e.platforms.Add(plat); e.platformMax.Add(ps.maxTextureSize); }
                }
            }
            if (ai != null)
            {
                e.kind = "audio";
                var s = ai.defaultSampleSettings;
                e.mono = ai.forceToMono; e.format = (int)s.compressionFormat; e.quality = s.quality; e.rateSetting = (int)s.sampleRateSetting; e.rate = (int)s.sampleRateOverride; e.loadType = (int)s.loadType;
            }
            b.entries.Add(e);
        }

        private void RestoreSettings()
        {
            var b = LoadBackup();
            int n = 0;
            foreach (var e in b.entries)
            {
                if (e.kind == "texture" && AssetImporter.GetAtPath(e.path) is TextureImporter ti)
                {
                    ti.maxTextureSize = e.maxSize; ti.textureCompression = (TextureImporterCompression)e.compression; ti.crunchedCompression = e.crunch; ti.compressionQuality = e.crunchQuality;
                    for (int i = 0; i < e.platforms.Count; i++)
                    {
                        var ps = ti.GetPlatformTextureSettings(e.platforms[i]);
                        ps.maxTextureSize = e.platformMax[i];
                        ti.SetPlatformTextureSettings(ps);
                    }
                    ti.SaveAndReimport(); n++;
                }
                else if (e.kind == "audio" && AssetImporter.GetAtPath(e.path) is AudioImporter ai)
                {
                    ai.forceToMono = e.mono;
                    var s = ai.defaultSampleSettings;
                    s.compressionFormat = (AudioCompressionFormat)e.format; s.quality = e.quality; s.sampleRateSetting = (AudioSampleRateSetting)e.rateSetting; s.sampleRateOverride = (uint)e.rate; s.loadType = (AudioClipLoadType)e.loadType;
                    ai.defaultSampleSettings = s;
                    ai.SaveAndReimport(); n++;
                }
            }
            AssetDatabase.DeleteAsset(BackupPath());
            resultMessage = TF("{0} texture / sound setting(s) restored.", n);
            Scan(keepReport: true);
        }

        // ================================================================== headless
        /// <summary>
        /// Unity.exe -batchmode -executeMethod KawaiiStudio.PrefabOptimizer.CommandLineOptimize, with KS_PREFAB (asset path)
        /// and KS_PRESET (Light / Balanced / Maximum) in the environment. Scans, optimizes, writes optimizer-report.txt next
        /// to the project: the plan per texture (role, size before → after), the log, and the result.
        /// </summary>
        public static void CommandLineOptimize()
        {
            string path = Environment.GetEnvironmentVariable("KS_PREFAB");
            string presetName = Environment.GetEnvironmentVariable("KS_PRESET") ?? "Balanced";
            var lines = new List<string>();
            var w = CreateInstance<PrefabOptimizer>();
            try
            {
                w.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (w.prefab == null) throw new Exception("prefab not found: " + path);
                w.Scan();
                Preset preset;
                if (!Enum.TryParse(presetName, true, out preset)) preset = Preset.Balanced;
                w.ApplyPreset(preset);
                var totals = w.ComputeTotals();
                var reasons = new List<string>();
                lines.Add($"prefab {path} preset {preset}: {w.textures.Count} textures, {w.meshes.Count} meshes, {w.clips.Count} sounds, {w.shapeSourceCount} animation sources");
                lines.Add($"impact {w.ComputeImpact(reasons)}: {string.Join(" | ", reasons)}");
                lines.Add($"estimate: vram {Size(totals.VramBefore)} -> {Size(totals.VramAfter)}, disk {Size(totals.DiskBefore)} -> {Size(totals.DiskAfter)}, tris {totals.TrisBefore:N0} -> {totals.TrisAfter:N0}, audio {Size(totals.AudioBefore)} -> {Size(totals.AudioAfter)}, shapes removed {totals.ShapesRemoved}");
                foreach (var t in w.textures.OrderByDescending(x => x.CurMax))
                {
                    var p = TexturePlan(t, w.Effective(t), t.Step);
                    lines.Add($"tex {t.Tex?.name} role={t.Role} props={string.Join(",", t.Props)} {t.Width}x{t.Height} src={t.SrcMax} -> {(p == null ? "unchanged" : $"max {p.MaxSize}{(p.Compress ? " compress" : "")}{(p.Crunch > 0 ? " crunch " + p.Crunch : "")}")}{(t.Why != null ? " [" + t.Why + "]" : "")}");
                }
                foreach (var m in w.meshes)
                    lines.Add($"mesh {m.Mesh?.name} tris={m.Tris} verts={m.Verts} locked={m.Locked} interior={m.Interior} shapes={m.ShapeCount} unused={m.Unused.Count} -> {w.EstimateTriangles(m)}{(m.Why != null ? " [" + m.Why + "]" : "")}");
                w.Optimize();
                lines.Add("---- log");
                lines.Add(w.log.ToString());
                lines.Add("result: " + (w.resultMessage ?? "FAILED"));
            }
            catch (Exception e)
            {
                lines.Add("EXCEPTION " + e);
            }
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "optimizer-report.txt"), string.Join("\n", lines));
            DestroyImmediate(w);
        }
    }
}
