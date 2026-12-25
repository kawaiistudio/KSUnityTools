using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static KawaiiStudio.Desktop.DeskText;

namespace KawaiiStudio.Desktop
{
    /// <summary>The desktop avatar inside KS Unity Tools: one big switch at the top of the Studio Manager and of the Link window. On, the
    /// window shows the avatar, what the desktop will do with it, and one button that builds it and puts it on the desktop
    /// through the Kawaii Studio app. The two windows know nothing of this folder: they leave a place, this fills it.</summary>
    [InitializeOnLoad]
    public static class DeskMode
    {
        const string Pref = "KawaiiStudio.Desktop.On"; static readonly Dictionary<EditorWindow, DeskPanel> panels = new Dictionary<EditorWindow, DeskPanel>();
        static DeskMode() { KawaiiStudioManager.Top = Draw; KawaiiStudioLinkWindow.Top = Draw; KawaiiStudioLink.Changed += Repaint; Selection.selectionChanged += () => { foreach (var p in Alive()) p.Value.Follow(); }; EditorApplication.hierarchyChanged += Stir; EditorApplication.projectChanged += Stir; }
        /// <summary>Something moved in the scene or in the project: worth another look the next time a window is drawn.</summary>
        static void Stir() { foreach (var p in Alive()) p.Value.Stirred = true; }

        /// <summary>Kept with the project.</summary>
        public static bool On { get { return EditorUserSettings.GetConfigValue(Pref) == "1"; } set { EditorUserSettings.SetConfigValue(Pref, value ? "1" : "0"); Repaint(); } }
        static KeyValuePair<EditorWindow, DeskPanel>[] Alive() { foreach (var w in panels.Keys.Where(w => w == null).ToArray()) { panels[w].Close(); panels.Remove(w); } return panels.ToArray(); }
        static void Repaint() { foreach (var p in Alive()) p.Key.Repaint(); }
        public static DeskPanel Panel(EditorWindow w) { DeskPanel p; if (!panels.TryGetValue(w, out p)) { Alive(); panels[w] = p = new DeskPanel(w); } return p; }
        static void Draw(EditorWindow w) { Panel(w).DrawAll(); }

        // Before the domain goes (a script changed, Play mode) the picture's little scene must go too
        [InitializeOnLoadMethod] static void Leave() { AssemblyReloadEvents.beforeAssemblyReload += () => { foreach (var p in panels.Values) { p.Keep(); p.Close(); } }; }

        [MenuItem("GameObject/Kawaii Studio/Put on my desktop", false, 1)]
        static void FromScene(MenuCommand c) { On = true; var w = DeskWindow.Open(); Panel(w).Choose(AvatarExport.AvatarOf(c.context as GameObject ?? Selection.activeGameObject)); }
    }

    /// <summary>The switch, and what it opens. One of these for each window that shows it.</summary>
    public sealed class DeskPanel
    {
        readonly EditorWindow window; GameObject avatar, looked; DeskCheck.Result check; public bool Old, Stirred; bool here, met; double lookedAt, cost; int seen; float knob = -1f; double knobAt; string name = "", said = "", failed = "", file = ""; readonly List<string> notes = new List<string>(); bool busy, linked, can, known; string pickFor = "", find = "", tongue = ""; Vector2 pickRoll;
        PreviewRenderUtility stage; Texture picture; GameObject pictured; static readonly Color Pink = new Color(1f, 0.31f, 0.66f), Violet = new Color(0.52f, 0.25f, 0.95f);
        public DeskPanel(EditorWindow w) { window = w; }
        public GameObject Avatar { get { return avatar; } }

        public void Choose(GameObject g) { if (g == null || g == avatar) return; avatar = g; name = AvatarExport.FileName(g.name); said = failed = file = pickFor = ""; notes.Clear(); Old = true; window.Repaint(); }
        /// <summary>A click on another avatar of the scene shows that one.</summary>
        public void Follow() { if (busy) return; Stirred = true; var a = Clicked(false); if (a != null) Choose(a); }
        /// <summary>The avatar of what is selected. A model of the Project window counts only when it is asked for: a click on it, to set its Rig, must not take the place of the avatar in the scene.</summary>
        static GameObject Clicked(bool asset) { var g = Selection.activeGameObject; return g == null || EditorUtility.IsPersistent(g) != asset ? null : AvatarExport.AvatarOf(g); }
        // Unity loads its scripts anew (one changed, Play mode): the avatar on show comes back
        string Slot { get { return "KawaiiStudio.Desktop.Shown." + window.GetType().Name; } }
        public void Keep() { if (window == null || avatar == null) return; var id = GlobalObjectId.GetGlobalObjectIdSlow(avatar); SessionState.SetString(Slot, id.targetObjectId != 0 ? id.ToString() : "#" + avatar.GetInstanceID()); SessionState.SetString(Slot + ".name", name); }
        void Back()
        {
            string s = SessionState.GetString(Slot, ""), n = SessionState.GetString(Slot + ".name", ""); SessionState.EraseString(Slot); SessionState.EraseString(Slot + ".name"); if (s.Length == 0) return; GlobalObjectId id; int at;
            var g = (s[0] == '#' ? int.TryParse(s.Substring(1), out at) ? EditorUtility.InstanceIDToObject(at) : null : GlobalObjectId.TryParse(s, out id) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) : null) as GameObject; if (g == null) return; Choose(g); if (n.Length > 0) name = n;
        }
        public void Close() { if (stage != null) { stage.Cleanup(); stage = null; } if (picture != null) UnityEngine.Object.DestroyImmediate(picture); picture = null; pictured = null; }

        public void DrawAll() { bool on = Switch(DeskMode.On); if (on != DeskMode.On) { DeskMode.On = on; Old = true; GUIUtility.ExitGUI(); } if (on) Draw(); }

        // ------------------------------------------------------------------------------------------ the switch
        bool Switch(bool on)
        {
            Rect r = GUILayoutUtility.GetRect(10f, 92f, GUILayout.ExpandWidth(true)); r.x += 8f; r.width -= 16f; r.height -= 8f; var e = Event.current; bool over = r.Contains(e.mousePosition); EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            if (knob < 0f) knob = on ? 1f : 0f; float goal = on ? 1f : 0f; if (e.type == EventType.Repaint && !Mathf.Approximately(knob, goal)) { float dt = Mathf.Clamp((float)(EditorApplication.timeSinceStartup - knobAt), 0f, 0.05f); knob = Mathf.MoveTowards(knob, goal, dt * 6f + 0.02f); window.Repaint(); } knobAt = EditorApplication.timeSinceStartup;
            if (e.type == EventType.Repaint)
            {
                bool pro = EditorGUIUtility.isProSkin; Color a = Color.Lerp(pro ? new Color(0.36f, 0.1f, 0.36f) : new Color(0.93f, 0.89f, 0.99f), Pink, knob), b = Color.Lerp(pro ? new Color(0.17f, 0.08f, 0.36f) : new Color(0.97f, 0.95f, 1f), Violet, knob); Color white = pro || knob > 0.5f ? Color.white : new Color(0.12f, 0.1f, 0.15f);
                if (knob > 0f) for (int i = 3; i > 0; i--) Fill(new Rect(r.x - i * 2f, r.y - i * 2f, r.width + i * 4f, r.height + i * 4f), KawaiiStudioGUI.Fade(Pink, 0.07f * knob), 14f + i * 2f);
                GUI.DrawTexture(r, KawaiiStudioGUI.GetHorizontalGradient(a, b), ScaleMode.StretchToFill, true, 0f, Color.white, 0f, 14f); if (over) Fill(r, new Color(1f, 1f, 1f, 0.05f), 14f);
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Color.Lerp(KawaiiStudioGUI.Fade(Pink, 0.75f), new Color(1f, 0.85f, 0.95f, 0.9f), knob), on || over ? 2f : 1.5f, 14f);
                Figure(new Rect(r.x + 18f, r.y + 14f, 58f, 56f), white, knob);
                float w = r.width - 92f - 116f; GUI.Label(new Rect(r.x + 90f, r.y + 14f, w, 28f), w > 210f ? "DESKTOP AVATAR" : "DESKTOP", new GUIStyle(EditorStyles.boldLabel) { fontSize = 20, clipping = TextClipping.Clip, normal = { textColor = white } });
                GUI.Label(new Rect(r.x + 91f, r.y + 42f, w, 34f), T(on ? "Check your avatar below, then put it on your desktop." : "Switch on: this avatar comes to live on your desktop."), new GUIStyle(EditorStyles.label) { fontSize = 11, wordWrap = true, alignment = TextAnchor.UpperLeft, normal = { textColor = KawaiiStudioGUI.Fade(white, 0.88f) } });
                var t = new Rect(r.xMax - 104f, r.y + 23f, 86f, 38f); Fill(t, Color.Lerp(new Color(0f, 0f, 0f, pro ? 0.5f : 0.28f), Color.white, knob), 19f); GUI.DrawTexture(t, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(1f, 1f, 1f, 0.35f), 1f, 19f);
                float x = Mathf.Lerp(t.x + 4f, t.xMax - 34f, Mathf.SmoothStep(0f, 1f, knob)); GUI.Label(new Rect(on ? t.x + 10f : t.x + 36f, t.y, 42f, t.height), on ? "ON" : "OFF", new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, alignment = TextAnchor.MiddleCenter, normal = { textColor = on ? new Color(0.85f, 0.12f, 0.5f) : new Color(1f, 1f, 1f, 0.85f) } });
                Fill(new Rect(x, t.y + 4f, 30f, 30f), Color.Lerp(new Color(0.82f, 0.76f, 0.9f), Pink, knob), 15f); Fill(new Rect(x + 7f, t.y + 9f, 9f, 6f), new Color(1f, 1f, 1f, 0.55f), 3f);
            }
            if (e.type == EventType.MouseMove && over) window.Repaint(); if (e.type == EventType.MouseDown && e.button == 0 && over) { e.Use(); return !on; } return on;
        }
        static void Fill(Rect r, Color c, float round) { GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, round); }
        /// <summary>A little person who sits on a screen; the heart comes with the switch.</summary>
        static void Figure(Rect r, Color c, float on)
        {
            Color s = KawaiiStudioGUI.Fade(c, 0.92f), dark = new Color(0.1f, 0.03f, 0.16f, 0.55f); float cx = r.x + r.width * 0.42f; GUI.DrawTexture(new Rect(r.x, r.y + 26f, 50f, 27f), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, s, 3f, 5f); Fill(new Rect(r.x + 17f, r.y + 54f, 16f, 3f), s, 1.5f);
            Fill(new Rect(cx - 9f, r.y + 1f, 18f, 17f), s, 8f); Fill(new Rect(cx - 13f, r.y + 5f, 5f, 15f), s, 2.5f); Fill(new Rect(cx + 8f, r.y + 5f, 5f, 15f), s, 2.5f); Fill(new Rect(cx - 5f, r.y + 8f, 3f, 5f), dark, 1.5f); Fill(new Rect(cx + 2f, r.y + 8f, 3f, 5f), dark, 1.5f);
            Fill(new Rect(cx - 7f, r.y + 18f, 14f, 13f), s, 4f); Fill(new Rect(cx - 6f, r.y + 29f, 5f, 13f), s, 2.5f); Fill(new Rect(cx + 1f, r.y + 29f, 5f, 13f), s, 2.5f);
            if (on > 0.01f) { float k = on; var h = new Rect(r.x + 44f, r.y - 1f, 14f * k, 14f * k); Color p = new Color(1f, 1f, 1f, k); Fill(new Rect(h.x, h.y, h.width * 0.56f, h.width * 0.56f), p, h.width * 0.28f); Fill(new Rect(h.x + h.width * 0.44f, h.y, h.width * 0.56f, h.width * 0.56f), p, h.width * 0.28f); var m = GUI.matrix; GUIUtility.RotateAroundPivot(45f, new Vector2(h.x + h.width * 0.5f, h.y + h.width * 0.5f)); Fill(new Rect(h.x + h.width * 0.22f, h.y + h.width * 0.22f, h.width * 0.58f, h.width * 0.58f), p, 1.5f * k); GUI.matrix = m; }
        }

        // ------------------------------------------------------------------------------------------ what it opens
        void Capture()
        {
            // the link's thread changes these at any time: one look for each Layout, so Repaint draws the same controls
            if (Event.current.type != EventType.Layout) return; linked = KawaiiStudioLink.IsLinked; var s = KawaiiStudioLink.Status; known = s != null; can = s != null && s.desktopAvatar;
            if (tongue != KawaiiStudioLocalization.CurrentLanguage) { tongue = KawaiiStudioLocalization.CurrentLanguage; Old = true; } if (!met) { met = true; if (avatar == null) Back(); }
            if (avatar == null && !ReferenceEquals(avatar, null)) { avatar = null; Old = true; } bool at = EditorWindow.focusedWindow == window || EditorWindow.mouseOverWindow == window; if (at && !here) Stirred = true; here = at;   // back from the Rig tab or the Project Settings
            // what stirs often (Play mode, an animation, a big scene) costs a few percent of the time at most
            double now = EditorApplication.timeSinceStartup; if (!busy && (looked != avatar || Old || check == null || Stirred && now - lookedAt > cost * 12.0))
            {
                if (avatar == null) { var g = Clicked(false) ?? AvatarExport.InScene() ?? Clicked(true); if (g != null) Choose(g); }
                looked = avatar; Old = Stirred = false; try { check = DeskCheck.Look(avatar); } catch (Exception x) { Debug.LogException(x); check = new DeskCheck.Result(); check.Lines.Add(new DeskCheck.Line(T("Check"), DeskCheck.State.Better, F("This avatar could not be looked at: {0}", x.Message))); }
                int s1 = Looks(avatar); if (s1 != seen) { seen = s1; pictured = null; } lookedAt = EditorApplication.timeSinceStartup; cost = lookedAt - now;
            }
        }
        /// <summary>A number for what can be seen of an avatar: a new picture only when it changed. Taking one stirs the scene itself, so without this each picture would call the next.</summary>
        static int Looks(GameObject g)
        {
            if (g == null) return 0; int h = 17; void Add(int v) { unchecked { h = h * 31 + v; } } bool off = !g.activeInHierarchy;
            foreach (var r in g.GetComponentsInChildren<Renderer>(true))
            {
                bool on = r.enabled && (off || r.gameObject.activeInHierarchy); Add(r.GetInstanceID()); Add(on ? 1 : 0); if (!on) continue; foreach (var mat in r.sharedMaterials) Add(mat != null ? mat.ComputeCRC() : 0);
                var k = r as SkinnedMeshRenderer; if (k == null || k.sharedMesh == null) continue; Add(k.sharedMesh.GetInstanceID()); for (int i = 0; i < k.sharedMesh.blendShapeCount; i++) Add(k.GetBlendShapeWeight(i).GetHashCode());
            }
            return h == 0 ? 1 : h;
        }
        public void Draw()
        {
            Capture(); if (check == null) return;
            KawaiiStudioGUI.DrawSection(T("Your avatar"), Pink, () =>
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var r = GUILayoutUtility.GetRect(170f, 240f, GUILayout.Width(170f), GUILayout.Height(240f)); Portrait(r); GUILayout.Space(10f);
                    using (new EditorGUILayout.VerticalScope())
                    {
                        using (new EditorGUILayout.HorizontalScope()) { GUILayout.Label(T("Avatar"), KawaiiStudioGUI.LabelStyle, GUILayout.Width(62f)); var g = (GameObject)EditorGUILayout.ObjectField(avatar, typeof(GameObject), true); if (g != avatar && g != null) Choose(AvatarExport.AvatarOf(g) ?? g); }
                        using (new EditorGUI.DisabledScope(avatar == null)) using (new EditorGUILayout.HorizontalScope()) { GUILayout.Label(T("Name"), KawaiiStudioGUI.LabelStyle, GUILayout.Width(62f)); name = EditorGUILayout.TextField(name); }
                        GUILayout.Space(6f); int bad = check.Count(DeskCheck.State.Stops), missing = check.Count(DeskCheck.State.Missing), better = check.Count(DeskCheck.State.Better);
                        KawaiiStudioGUI.Banner(avatar == null ? T("Click your avatar in the scene, or drag it here.") : bad == 1 ? T("Not ready: one thing to fix first.") : bad > 0 ? F("Not ready: {0} things to fix first.", bad) : missing == 1 ? T("It will work, but one thing is missing. See below.") : missing > 0 ? F("It will work, but {0} things are missing. See below.", missing) : T("Ready for your desktop."), avatar == null ? KawaiiStudioGUI.MessageKind.Info : bad > 0 ? KawaiiStudioGUI.MessageKind.Error : missing > 0 ? KawaiiStudioGUI.MessageKind.Warning : KawaiiStudioGUI.MessageKind.Success);
                        GUILayout.Label(T("Your avatar walks, sits on your windows, dances and talks to you, with its own shaders, hair and menu. Nothing changes in your scene: everything happens on a copy."), KawaiiStudioGUI.InfoLabelStyle); GUILayout.FlexibleSpace();
                    }
                }
            });
            if (avatar != null) KawaiiStudioGUI.DrawSection(T("Before the build"), KawaiiStudioGUI.AccentCyan, () => { names = 118f; foreach (var l in check.Lines) names = Mathf.Clamp(Mathf.Ceil(KawaiiStudioGUI.H3.CalcSize(new GUIContent(l.Name)).x) + 6f, names, 180f); for (int i = 0; i < check.Lines.Count; i++) { if (i > 0) KawaiiStudioGUI.Separator(); Row(check.Lines[i]); } });
            Send();
        }
        static readonly Color[] Lights = { new Color(0.36f, 0.92f, 0.7f), new Color(0.45f, 0.75f, 1f), new Color(1f, 0.66f, 0.28f), new Color(0.95f, 0.27f, 0.4f) };
        float names = 118f;
        void Row(DeskCheck.Line l)
        {
            GUILayout.Space(5f); using (new EditorGUILayout.HorizontalScope())
            {
                var r = GUILayoutUtility.GetRect(16f, 16f, GUILayout.Width(16f)); if (Event.current.type == EventType.Repaint) { Color c = Lights[(int)l.State]; Fill(new Rect(r.x + 1f, r.y + 2f, 13f, 13f), KawaiiStudioGUI.Fade(c, 0.22f), 6.5f); Fill(new Rect(r.x + 4f, r.y + 5f, 7f, 7f), c, 3.5f); }
                GUILayout.Space(4f); GUILayout.Label(l.Name, KawaiiStudioGUI.H3, GUILayout.Width(names)); GUILayout.Label(l.Text, KawaiiStudioGUI.Body, GUILayout.ExpandWidth(true), GUILayout.MinWidth(80f));
                string word = T(pickFor == l.Pick ? "Close" : l.State == DeskCheck.State.Missing ? "Choose" : "Change"); if (l.Pick != null && KawaiiStudioGUI.SecondaryButton(word, Fit(word, 86f))) { pickFor = pickFor == l.Pick ? "" : l.Pick; find = ""; }
            }
            if (l.Pick != null && pickFor == l.Pick) Pick(l.Pick); GUILayout.Space(5f);
        }
        /// <summary>The avatar's blend shapes, to say which one closes the eyes or opens the mouth.</summary>
        void Pick(string what)
        {
            KawaiiStudioGUI.BeginWell(); using (new EditorGUILayout.HorizontalScope()) { GUILayout.Label(T(what == "blink" ? "Which shape closes both eyes?" : "Which shape opens the mouth?"), KawaiiStudioGUI.LabelStyle); find = EditorGUILayout.TextField(find, EditorStyles.toolbarSearchField); }
            string now = DeskCheck.Chosen(avatar, what), set = null; var list = check.Shapes.Where(s => find.Length == 0 || s.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0).Take(200).ToArray();
            pickRoll = EditorGUILayout.BeginScrollView(pickRoll, GUILayout.Height(150f)); if (now.Length > 0 && GUILayout.Button(T("Find it by itself again"), KawaiiStudioGUI.LinkButtonStyle)) set = ""; foreach (var s in list) { int at = s.LastIndexOf('|'); if (GUILayout.Button(new GUIContent((s == now ? "\u2713  " : "    ") + s.Substring(at + 1), s.Substring(0, at)), EditorStyles.label)) set = s; } if (list.Length == 0) GUILayout.Label(T("No shape with this name."), KawaiiStudioGUI.InfoLabelStyle); EditorGUILayout.EndScrollView(); KawaiiStudioGUI.EndWell();
            if (set != null) { DeskCheck.Choose(avatar, what, set); pickFor = ""; Old = true; GUIUtility.ExitGUI(); }
        }

        // ------------------------------------------------------------------------------------------ build and send
        void Send()
        {
            KawaiiStudioGUI.DrawSection(T("On your desktop"), KawaiiStudioGUI.AccentPurple, () =>
            {
                bool ready = avatar != null && check.Ready && !busy; using (new EditorGUI.DisabledScope(!ready || !linked || !can)) if (KawaiiStudioGUI.ActionButton(T(busy ? "BUILDING..." : "PUT ON MY DESKTOP"), Pink, GUILayout.Height(52f))) Start("");
                if (!linked) { KawaiiStudioGUI.Banner(T(KawaiiStudioLink.Enabled ? "Waiting for the Kawaii Studio app: open it, this project links itself." : "Connect this project to the Kawaii Studio app: the avatar goes straight onto your desktop."), KawaiiStudioGUI.MessageKind.Info); if (!KawaiiStudioLink.Enabled && KawaiiStudioGUI.PrimaryButton(T("Connect"), Fit(T("Connect"), 120f))) KawaiiStudioLink.Connect(); }
                else if (known && !can) KawaiiStudioGUI.Banner(T("This Kawaii Studio does not have AI MATE, the avatar on your desktop, yet. Update the app."), KawaiiStudioGUI.MessageKind.Warning);
                if (failed.Length > 0) KawaiiStudioGUI.Banner(failed, KawaiiStudioGUI.MessageKind.Error); if (said.Length > 0) KawaiiStudioGUI.Banner(said + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""), KawaiiStudioGUI.MessageKind.Success);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!ready)) if (KawaiiStudioGUI.SecondaryButton(T("Build to a file..."), Fit(T("Build to a file..."), 130f))) EditorApplication.delayCall += ToFile;
                    if (file.Length > 0 && File.Exists(file) && KawaiiStudioGUI.SecondaryButton(T("Show the file"), Fit(T("Show the file"), 110f))) EditorUtility.RevealInFinder(file); GUILayout.FlexibleSpace(); if (!(window is DeskWindow) && KawaiiStudioGUI.SecondaryButton(T("Dances and packs"), Fit(T("Dances and packs"), 130f))) DeskWindow.Open(1);
                }
                GUILayout.Label(T("The first build of an avatar takes a few minutes, the next ones are quicker. A file is not protected: share it only if you may share the model."), KawaiiStudioGUI.InfoLabelStyle);
            });
        }
        void ToFile()   // a file window has no business in the middle of a window's drawing either
        {
            if (avatar == null || busy) return; string dir = EditorPrefs.GetString("KawaiiStudio.Desktop.Dir", ""), f = EditorUtility.SaveFilePanel(T("Build the avatar"), Directory.Exists(dir) ? dir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AvatarExport.FileName(name.Length > 0 ? name : avatar.name), "ksavatar"); if (f.Length > 0) { EditorPrefs.SetString("KawaiiStudio.Desktop.Dir", Path.GetDirectoryName(f)); Start(f); }
        }
        void Start(string to) { busy = true; said = failed = file = ""; notes.Clear(); window.Repaint(); EditorApplication.delayCall += () => { Action<bool, string, string> end = (ok, text, f) => { busy = false; Old = true; file = ok && to.Length > 0 ? f : ""; if (ok) said = text; else failed = text; if (window != null) { window.ShowNotification(new GUIContent(T(ok ? to.Length > 0 ? "Built" : "On your desktop" : "Not built"))); window.Repaint(); } }; try { Build(avatar, name, to, notes, end); } catch (Exception x) { Debug.LogException(x); end(false, F("The export stopped: {0}", x.Message), ""); } }; }

        public static string Folder { get { return Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Library", "KawaiiStudio", "DesktopAvatar"); } }
        /// <summary>to: a file of the user's choice, or "" = straight onto the desktop.</summary>
        public static void Build(GameObject avatar, string name, string to, List<string> notes, Action<bool, string, string> done)
        {
            if (avatar == null) { done(false, T("The avatar is not in the scene any more."), ""); return; } if (string.IsNullOrEmpty(name)) name = avatar.name; name = AvatarExport.FileName(name);
            bool send = to.Length == 0; string f = send ? Path.Combine(Folder, name + ".ksavatar") : to, error; if (!AvatarExport.Export(avatar, f, notes, out error)) { done(false, error, ""); return; } if (!send) { done(true, T("Built. It can be dropped on any Kawaii Studio desktop avatar."), f); return; }
            KawaiiStudioLink.SendToDesktop(f, name, DeskCheck.Key(avatar), (ok, text) => { try { File.Delete(f); } catch (Exception) { } done(ok, ok ? Reason(text) : F("The avatar was built, but Kawaii Studio did not take it: {0}", Reason(text)), ""); });
        }

        // ------------------------------------------------------------------------------------------ the picture
        void Portrait(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return; GUI.DrawTexture(r, KawaiiStudioGUI.GetVerticalGradient(new Color(0.36f, 0.13f, 0.5f), new Color(0.1f, 0.04f, 0.18f)), ScaleMode.StretchToFill, true, 0f, Color.white, 0f, 10f);
            if (avatar != null && pictured != avatar && !EditorApplication.isPlayingOrWillChangePlaymode) { pictured = avatar; EditorApplication.delayCall += Shoot; }   // a camera has no business in the middle of a window's drawing
            if (picture != null && avatar != null) GUI.DrawTexture(r, picture, ScaleMode.StretchToFill, true, 0f, Color.white, 0f, 10f); else GUI.Label(r, T(avatar == null ? "No avatar yet" : "No picture"), new GUIStyle(EditorStyles.centeredGreyMiniLabel) { normal = { textColor = new Color(1f, 1f, 1f, 0.6f) } }); GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, KawaiiStudioGUI.Fade(Pink, 0.55f), 1.5f, 10f);
        }
        public void Shoot() { if (avatar == null || window == null || EditorApplication.isPlayingOrWillChangePlaymode) return; /* in Play mode a copy would come alive: its sounds, its scripts */ try { Take(340, 480); } catch (Exception x) { Debug.LogWarning("[Kawaii Studio] no picture of the avatar: " + x.Message); if (picture != null) UnityEngine.Object.DestroyImmediate(picture); picture = null; } window.Repaint(); }
        void Take(int w, int h)
        {
            if (stage != null) stage.Cleanup(); stage = new PreviewRenderUtility(); GameObject copy = null; try
            {
                copy = UnityEngine.Object.Instantiate(avatar); copy.hideFlags = HideFlags.HideAndDontSave; foreach (var b in copy.GetComponentsInChildren<Behaviour>(true)) if (b != null && !(b is Animator)) b.enabled = false; copy.SetActive(true); copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); stage.AddSingleGO(copy);
                var an = copy.GetComponent<Animator>(); var head = an != null && an.isHuman ? an.GetBoneTransform(HumanBodyBones.Head) : null; var foot = an != null && an.isHuman ? an.GetBoneTransform(HumanBodyBones.LeftFoot) : null; if (an != null && an.isHuman) foreach (var side in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm }) { var arm = an.GetBoneTransform(side); var fore = an.GetBoneTransform(side == HumanBodyBones.LeftUpperArm ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); if (arm != null && fore != null) arm.rotation = Quaternion.FromToRotation(fore.position - arm.position, new Vector3(side == HumanBodyBones.LeftUpperArm ? -0.32f : 0.32f, -1f, 0.05f)) * arm.rotation; }
                float low = foot != null ? Mathf.Min(0f, foot.position.y) : 0f, up = head != null ? head.position.y - low : 1.5f, top = copy.GetComponentsInChildren<Renderer>().Where(x => !(x is ParticleSystemRenderer)).Select(x => x.bounds.max.y).DefaultIfEmpty(0f).Max(), high = low + Mathf.Clamp(top - low, up * 1.14f, up * 1.42f); /* ears and hats too, not wings and stages */ float tall = Mathf.Max(0.1f, high - low), middle = (high + low) * 0.5f; var cam = stage.camera; cam.fieldOfView = 22f; float away = tall * 1.12f * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad); cam.nearClipPlane = away * 0.2f; cam.farClipPlane = away * 3f; cam.transform.position = Quaternion.Euler(0f, 14f, 0f) * new Vector3(0f, 0f, away) + new Vector3(0f, middle, 0f); cam.transform.LookAt(new Vector3(0f, middle, 0f)); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.2f, 0.08f, 0.32f, 1f);
                stage.lights[0].intensity = 1.1f; stage.lights[0].color = new Color(1f, 0.97f, 0.95f); stage.lights[0].transform.rotation = Quaternion.Euler(28f, 205f, 0f); if (stage.lights.Length > 1) { stage.lights[1].intensity = 0.5f; stage.lights[1].color = new Color(1f, 0.6f, 0.9f); stage.lights[1].transform.rotation = Quaternion.Euler(10f, 60f, 0f); } stage.ambientColor = new Color(0.5f, 0.46f, 0.55f);
                stage.BeginStaticPreview(new Rect(0f, 0f, w, h)); stage.Render(false, false); var t = stage.EndStaticPreview(); if (picture != null) UnityEngine.Object.DestroyImmediate(picture); t.hideFlags = HideFlags.HideAndDontSave; picture = t;
            }
            finally { if (copy != null) UnityEngine.Object.DestroyImmediate(copy); stage.Cleanup(); stage = null; }
        }
        public Texture Picture { get { return picture; } }
    }
}
