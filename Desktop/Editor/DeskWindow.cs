using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static KawaiiStudio.Desktop.DeskText;

namespace KawaiiStudio.Desktop
{
    /// <summary>Kawaii Studio / Desktop Avatar: the avatar itself, dances and gestures from the project's animations, and packs.</summary>
    public sealed class DeskWindow : EditorWindow
    {
        const string K = "KawaiiStudio.Desktop.";
        [SerializeField] int tab; [SerializeField] AnimationClip clip; [SerializeField] bool gesture; [SerializeField] string folder = ""; Vector2 roll; [SerializeField] MotionExport.Options motion = new MotionExport.Options(); [SerializeField] PackBuilder pack = new PackBuilder();   // kept when Unity loads its scripts anew
        string done = "", failed = "", file = ""; readonly List<string> notes = new List<string>(); [System.NonSerialized] bool busy, linked, typed; [System.NonSerialized] double wrongAt, wrongCost; [System.NonSerialized] List<string> wrong = new List<string>();

        [MenuItem("Kawaii Studio/Desktop Avatar", priority = 2)] static void Menu() { DeskMode.On = true; Open(0); }
        public static DeskWindow Open(int at = 0) { var w = GetWindow<DeskWindow>(); w.titleContent = new GUIContent("Desktop Avatar"); w.minSize = new Vector2(460f, 560f); w.tab = at; w.Clear(); w.Show(); return w; }
        [MenuItem("Assets/Kawaii Studio/Dance for my desktop avatar", false, 1200)] static void QuickClip() { var c = Selection.activeObject as AnimationClip; var w = Open(1); w.clip = c; w.motion.Name = ""; }
        [MenuItem("Assets/Kawaii Studio/Dance for my desktop avatar", true)] static bool CanClip() { return Selection.activeObject is AnimationClip; }

        void OnEnable() { wantsMouseMove = true; if (pack.Author.Length == 0) pack.Author = EditorPrefs.GetString(K + "author", ""); if (folder.Length > 0 && Directory.Exists(folder)) pack.Read(folder); }
        void Clear() { done = failed = file = ""; notes.Clear(); }

        void OnGUI()
        {
            if (Event.current.type == EventType.Layout) linked = KawaiiStudioLink.IsLinked && KawaiiStudioLink.Status != null && KawaiiStudioLink.Status.desktopAvatar;
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }
        void DrawWindow()
        {
            roll = EditorGUILayout.BeginScrollView(roll); KawaiiStudioGUI.DrawBanner("DESKTOP AVATAR", T("Your avatar, alive on your desktop"), KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner);
            int t = KawaiiStudioGUI.Tabs(tab, new[] { T("Avatar"), T("Dance or gesture"), T("Pack") }); if (t != tab) { tab = t; Clear(); GUI.FocusControl(null); } GUILayout.Space(4f); EditorGUIUtility.labelWidth = 170f;
            if (tab == 0) DeskMode.Panel(this).DrawAll(); else if (tab == 1) KawaiiStudioGUI.DrawSection(T("A dance or a gesture"), KawaiiStudioGUI.AccentPink, MotionTab); else KawaiiStudioGUI.DrawSection(T("A pack"), KawaiiStudioGUI.AccentCyan, PackTab);
            if (tab > 0 && (failed.Length > 0 || done.Length > 0)) KawaiiStudioGUI.DrawSection(T("Result"), KawaiiStudioGUI.AccentGreen, () => { if (failed.Length > 0) KawaiiStudioGUI.Banner(failed, KawaiiStudioGUI.MessageKind.Error); if (done.Length > 0) KawaiiStudioGUI.Banner(done + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""), KawaiiStudioGUI.MessageKind.Success); if (file.Length > 0 && File.Exists(file) && KawaiiStudioGUI.SecondaryButton(T("Show the file"), Fit(T("Show the file"), 110f))) EditorUtility.RevealInFinder(file); });
            KawaiiStudioGUI.DrawFooter(); EditorGUILayout.EndScrollView();
        }
        static string LastDir(string key) { string d = EditorPrefs.GetString(K + key, ""); return Directory.Exists(d) ? d : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments); }
        static string Ask(string what, string name, string ext, string key) { string f = EditorUtility.SaveFilePanel(what, LastDir(key), name, ext); if (f.Length > 0) EditorPrefs.SetString(K + key, Path.GetDirectoryName(f)); return f; }

        /// <summary>Two buttons: to my desktop, or to a file.</summary>
        void Buttons(bool ready, string name, string ext, string key, System.Func<string, string> make)
        {
            GUILayout.Space(8f); using (new EditorGUI.DisabledScope(!ready || busy))
            {
                using (new EditorGUI.DisabledScope(!linked)) if (KawaiiStudioGUI.ActionButton(T("SEND TO MY DESKTOP AVATAR"), KawaiiStudioGUI.AccentPink, GUILayout.Height(44f))) EditorApplication.delayCall += () => Go(Path.Combine(DeskPanel.Folder, AvatarExport.FileName(name) + "." + ext), name, true, make);
                if (KawaiiStudioGUI.SecondaryButton(T("Save as a file..."), Fit(T("Save as a file..."), 130f))) EditorApplication.delayCall += () => { string f = Ask(T("Save"), AvatarExport.FileName(name), ext, key); if (f.Length > 0) Go(f, name, false, make); };
            }
            if (!linked) GUILayout.Label(T("Open the Kawaii Studio app with this project linked to send it straight there."), KawaiiStudioGUI.InfoLabelStyle);
        }
        void Go(string f, string name, bool send, System.Func<string, string> make)
        {
            Clear(); string e; try { Directory.CreateDirectory(Path.GetDirectoryName(f)); e = make(f); } catch (System.Exception x) { Debug.LogException(x); e = F("The export stopped: {0}", x.Message); } if (e != null) { failed = e; Repaint(); return; } if (!send) { file = f; done = T("Finished. Drop the file on the desktop avatar."); Repaint(); return; }
            busy = true; KawaiiStudioLink.SendToDesktop(f, name, "", (ok, text) => { busy = false; AvatarExport.Forget(f); if (ok) done = Reason(text); else failed = F("Kawaii Studio did not take it: {0}", Reason(text)); Repaint(); });
        }

        // ------------------------------------------------------------------------------------------ dance or gesture
        void MotionTab()
        {
            GUILayout.Label(T("A humanoid animation of this project becomes a dance or a gesture that every desktop avatar can play."), KawaiiStudioGUI.InfoLabelStyle); GUILayout.Space(6f);
            var c = (AnimationClip)EditorGUILayout.ObjectField(T("Animation"), clip, typeof(AnimationClip), false); if (c != clip) { clip = c; motion.Name = ""; Clear(); } int k = GUILayout.Toolbar(gesture ? 1 : 0, new[] { T("Dance (repeats)"), T("Gesture (once)") }); gesture = k == 1; motion.Loop = !gesture;
            motion.Name = EditorGUILayout.TextField(T("Name"), motion.Name.Length > 0 || clip == null ? motion.Name : ObjectNames.NicifyVariableName(clip.name).Replace('_', ' ')); if (!gesture) { motion.Bpm = Mathf.Clamp(EditorGUILayout.FloatField(new GUIContent(T("Tempo (BPM)"), T("Beats per minute the dance was made for. The avatar then keeps to the beat of the music. 0 = its own speed.")), motion.Bpm), 0f, 400f); motion.SmoothLoop = EditorGUILayout.Toggle(new GUIContent(T("Smooth the loop"), T("The last half second flows into the beginning when they do not meet.")), motion.SmoothLoop); }
            motion.InPlace = EditorGUILayout.Toggle(new GUIContent(T("Stay in place"), T("Takes out walking away.")), motion.InPlace); motion.Face = EditorGUILayout.Toggle(new GUIContent(T("With the face"), T("Blinks, mouth and expressions, when the animation has them under known names.")), motion.Face);
            string p = MotionExport.Problem(clip); if (p != null) KawaiiStudioGUI.Banner(p, clip == null ? KawaiiStudioGUI.MessageKind.Info : KawaiiStudioGUI.MessageKind.Error);
            Buttons(p == null, clip == null ? "" : motion.Name.Length > 0 ? motion.Name : clip.name, "ksmotion", "motionDir", f => { string e; return MotionExport.Export(clip, DeskMode.Panel(this).Avatar, f, motion, notes, out e) ? null : e; });
        }

        // ------------------------------------------------------------------------------------------ pack
        void PackTab()
        {
            GUILayout.Label(T("A folder with dances (.vmd, .ksmotion), things to wear and food (.glb) and sounds (.ogg, .wav, .mp3) becomes one .kspack file."), KawaiiStudioGUI.InfoLabelStyle); GUILayout.Space(6f);
            using (new EditorGUILayout.HorizontalScope()) { EditorGUILayout.TextField(T("Folder"), folder); if (GUILayout.Button(T("Choose"), GUILayout.MinWidth(64f), GUILayout.ExpandWidth(false))) { string f = EditorUtility.OpenFolderPanel(T("The folder of your pack"), LastDir("packDir"), ""); if (f.Length > 0) { EditorPrefs.SetString(K + "packDir", f); folder = f; pack.Open(f); typed = true; Clear(); } GUIUtility.ExitGUI(); } using (new EditorGUI.DisabledScope(folder.Length == 0)) if (GUILayout.Button(T("Refresh"), GUILayout.MinWidth(64f), GUILayout.ExpandWidth(false))) { pack.Read(folder); typed = true; Clear(); GUIUtility.ExitGUI(); } }
            if (folder.Length == 0) return; pack.Name = EditorGUILayout.TextField(T("Name"), pack.Name); string au = EditorGUILayout.TextField(T("Made by"), pack.Author); if (au != pack.Author) { pack.Author = au; EditorPrefs.SetString(K + "author", au); } pack.Version = EditorGUILayout.TextField(T("Version"), pack.Version); pack.About = EditorGUILayout.TextField(T("About"), pack.About);
            using (new EditorGUILayout.HorizontalScope()) { EditorGUILayout.PrefixLabel(T("Icon")); GUILayout.Label(pack.Icon.Length > 0 ? pack.Icon : T("Put a square icon.png in the folder."), EditorStyles.wordWrappedLabel); } GUILayout.Space(4f);
            foreach (var i in pack.Items)
            {
                KawaiiStudioGUI.BeginWell(); using (new EditorGUILayout.HorizontalScope()) { i.On = EditorGUILayout.ToggleLeft(i.File, i.On, EditorStyles.boldLabel); var choices = PackBuilder.KindsOf(i.File); if (choices.Length > 1) i.Kind = choices[EditorGUILayout.Popup(Mathf.Max(0, System.Array.IndexOf(choices, i.Kind)), choices.Select(T).ToArray(), GUILayout.Width(110f))]; else GUILayout.Label(T(i.Kind), GUILayout.Width(70f)); }
                if (i.Problem.Length > 0) KawaiiStudioGUI.Banner(i.Problem, KawaiiStudioGUI.MessageKind.Error);
                else if (i.On && i.Kind == "sound") { int at = System.Array.IndexOf(PackBuilder.Sounds, i.Name), n = EditorGUILayout.Popup(T("Replaces the sound"), at, PackBuilder.Sounds); if (n >= 0) i.Name = PackBuilder.Sounds[n]; else KawaiiStudioGUI.Banner(T("Choose which sound of the avatar this one replaces."), KawaiiStudioGUI.MessageKind.Warning); }
                else if (i.On)
                {
                    i.Name = EditorGUILayout.TextField(T("Name"), i.Name); if (i.Kind == "dance") { i.Bpm = Mathf.Clamp(EditorGUILayout.FloatField(T("Tempo (BPM), 0 = its own"), i.Bpm), 0f, 400f); i.Loop = EditorGUILayout.Toggle(T("Repeats"), i.Loop); }
                    if (i.Kind == "accessory") { i.Bone = PackBuilder.Bones[EditorGUILayout.Popup(T("Hangs on"), Mathf.Max(0, System.Array.IndexOf(PackBuilder.Bones, i.Bone)), PackBuilder.Bones.Select(b => T(ObjectNames.NicifyVariableName(b))).ToArray())]; i.Pos = EditorGUILayout.Vector3Field(T("Moved by (metres)"), i.Pos); i.Turn = EditorGUILayout.Vector3Field(T("Turned by (degrees)"), i.Turn); i.Scale = Mathf.Clamp(EditorGUILayout.FloatField(T("Size"), i.Scale), 0.001f, 1000f); }
                }
                KawaiiStudioGUI.EndWell();
            }
            if (pack.Ignored.Count > 0) GUILayout.Label(F("Left out: {0}", List(pack.Ignored, 12)), KawaiiStudioGUI.InfoLabelStyle);
            // it asks the disk about each file: again when something was typed, else at most a twentieth of the time
            double now = EditorApplication.timeSinceStartup; if (Event.current.type == EventType.Layout && (typed || now - wrongAt > wrongCost * 20.0)) { typed = false; wrong = pack.Problems(); wrongAt = EditorApplication.timeSinceStartup; wrongCost = wrongAt - now; } if (GUI.changed) typed = true; var p = wrong; foreach (var x in p.Take(6)) KawaiiStudioGUI.Banner(x, KawaiiStudioGUI.MessageKind.Error);
            Buttons(p.Count == 0, pack.Name, "kspack", "packOut", f => { string e; if (!pack.Build(f, out e)) return e; notes.Add(F("Files: {0}, {1} KB.", pack.Items.Count(i => i.On), Mathf.Max(1, (int)(new FileInfo(f).Length / 1024)))); return null; });
        }
    }
}
