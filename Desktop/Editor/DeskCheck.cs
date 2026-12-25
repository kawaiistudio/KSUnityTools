using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using static KawaiiStudio.Desktop.DeskText;

namespace KawaiiStudio.Desktop
{
    /// <summary>What the desktop avatar will do with this avatar, told before anything is built. The face is looked for the way the player
    /// does it: the avatar's own settings first, then the usual names. A blink or a mouth that is not found can be chosen by
    /// hand; the choice goes into the copy that is built, never into the scene.</summary>
    public static class DeskCheck
    {
        public enum State { Good, Better, Missing, Stops }
        public sealed class Line { public string Name, Text; public State State; public string Pick; public Line(string name, State state, string text, string pick = null) { Name = name; State = state; Text = text; Pick = pick; } }
        public sealed class Result { public readonly List<Line> Lines = new List<Line>(); public string[] Shapes = new string[0]; public bool Ready => Lines.All(l => l.State != State.Stops); public int Count(State s) => Lines.Count(l => l.State == s); }

        // the player's own list (VrcaLoader.cs, ShapeFace.Names): keep the two in step
        static readonly string[] BlinkNames = { "vrc.blink", "blink", "eyes_closed", "eye_close", "eyeclose", "eyesclosed", "\u307e\u3070\u305f\u304d", "fcl_eye_close", "vrc.blink_both", "eye_blink", "\u76ee\u3092\u9589\u3058\u308b" };
        static readonly string[] LeftNames = { "vrc.blink_left", "blink_l", "blinkleft", "eyeblinkleft", "\u30a6\u30a3\u30f3\u30af", "wink_l", "fcl_eye_close_l", "eye_close_l", "blink_left", "wink", "winkleft" };
        static readonly string[] MouthNames = { "vrc.v_aa", "v_aa", "aa", "\u3042", "mouth_a", "fcl_mth_a", "mth_a", "jawopen", "a" };
        static readonly string[][] Moods =
        {
            new[] { "joy", "happy", "smile", "fcl_all_joy", "\u7b11\u3044", "\u306b\u3053\u308a", "mouth_smile", "mouthsmile", "eye_joy", "\u306b\u3063\u3053\u308a", "smile1", "grin" }, new[] { "angry", "anger", "mad", "fcl_all_angry", "\u6012\u308a", "brow_angry" },
            new[] { "sad", "sorrow", "fcl_all_sorrow", "\u56f0\u308b", "\u60b2\u3057\u3044", "brow_sad", "cry" }, new[] { "fun", "relaxed", "fcl_all_fun", "\u306a\u3054\u307f", "laugh" },
            new[] { "surprised", "surprise", "fcl_all_surprised", "\u3073\u3063\u304f\u308a", "shock", "shocked" }, new[] { "shy", "blush", "cheek", "\u7167\u308c", "\u983c\u67d3\u3081", "embarrassed", "tere" }
        };
        static string Plain(string s) { s = s.Trim().ToLowerInvariant(); int at = s.LastIndexOf('/'); return at >= 0 ? s.Substring(at + 1) : s; }

        // ------------------------------------------------------------------------------------------ what was chosen by hand
        /// <summary>Which avatar this is, from one day to the next. One that was never saved in a scene has no number yet: its name stands for it.</summary>
        public static string Key(GameObject avatar) { var id = GlobalObjectId.GetGlobalObjectIdSlow(avatar); return id.targetObjectId != 0 ? id.ToString() : "name:" + avatar.scene.path + "/" + avatar.name; }
        static string Id(GameObject avatar, string what) { return "KawaiiStudio.Desktop." + what + "." + Key(avatar); }
        public static string Chosen(GameObject avatar, string what) { return avatar == null ? "" : EditorUserSettings.GetConfigValue(Id(avatar, what)) ?? ""; }
        public static void Choose(GameObject avatar, string what, string shape) { if (avatar != null) EditorUserSettings.SetConfigValue(Id(avatar, what), string.IsNullOrEmpty(shape) ? null : shape); }

        static Component Descriptor(GameObject go) { return go.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "VRCAvatarDescriptor"); }
        /// <summary>The tools at the head of a sentence: the project's own scripts come last, or with a capital when they are alone.</summary>
        static string Names(List<string> tools) { string own = T("scripts of this project"); if (tools.Count == 1 && tools[0] == own) return Capital(own); return List(tools.OrderBy(x => x == own ? 1 : 0), 6); }
        static string Path(Transform t, Transform root) { return AnimationUtility.CalculateTransformPath(t, root); }

        public static Result Look(GameObject go)
        {
            var r = new Result(); foreach (var p in AvatarExport.Problems(go)) r.Lines.Add(new Line(T("To fix first"), State.Stops, p)); if (go == null || !r.Ready) return r;
            var an = go.GetComponent<Animator>(); var d = Descriptor(go); var so = d != null ? new SerializedObject(d) : null; SerializedProperty Get(string path) { return so != null ? so.FindProperty(path) : null; }

            // the body
            int bones = 0; for (int i = 0; i < (int)HumanBodyBones.LastBone; i++) if (an.GetBoneTransform((HumanBodyBones)i) != null) bones++;
            bool eyes = an.GetBoneTransform(HumanBodyBones.LeftEye) != null && an.GetBoneTransform(HumanBodyBones.RightEye) != null, fingers = an.GetBoneTransform(HumanBodyBones.LeftIndexProximal) != null;
            r.Lines.Add(new Line(T("Body"), eyes ? State.Good : State.Better, Say(F("Human bones: {0}.", bones), T(eyes ? "Head and eyes follow the mouse." : "No eye bones in the Rig: only the head follows the mouse."), fingers ? "" : T("No finger bones."))));

            // the face
            var meshes = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(m => m.sharedMesh != null && m.sharedMesh.blendShapeCount > 0).ToArray(); var names = new Dictionary<string, string>(); var all = new List<string>();
            foreach (var m in meshes) for (int i = 0; i < m.sharedMesh.blendShapeCount; i++) { string n = m.sharedMesh.GetBlendShapeName(i); all.Add(Path(m.transform, go.transform) + "|" + n); if (!names.ContainsKey(Plain(n))) names[Plain(n)] = n; } r.Shapes = all.ToArray();
            string First(string[] list) { foreach (var n in list) if (names.ContainsKey(n)) return names[n]; return null; }
            string Picked(string what) { string c = Chosen(go, what); return c.Length > 0 && all.Contains(c) ? c.Substring(c.LastIndexOf('|') + 1) : null; }
            string blink = Picked("blink"); if (blink == null && so != null && Get("enableEyeLook") != null && Get("enableEyeLook").boolValue) { var type = Get("customEyeLookSettings.eyelidType"); var lids = Get("customEyeLookSettings.eyelidsBlendshapes"); var on = Get("customEyeLookSettings.eyelidsSkinnedMesh"); if (type != null && type.intValue == 2 && lids != null && lids.arraySize > 0 && on != null) { var m = on.objectReferenceValue as SkinnedMeshRenderer; int at = lids.GetArrayElementAtIndex(0).intValue; if (m != null && m.sharedMesh != null && at >= 0 && at < m.sharedMesh.blendShapeCount) blink = m.sharedMesh.GetBlendShapeName(at); } }
            blink = blink ?? First(BlinkNames) ?? First(LeftNames); r.Lines.Add(blink != null ? new Line(T("Blinks"), State.Good, F("With \"{0}\".", blink), "blink") : new Line(T("Blinks"), State.Missing, T(all.Count == 0 ? "This avatar has no blend shapes: the eyes stay open." : d == null ? "No blink found. Name a shape \"blink\" and it will be." : "No blink found. Choose its shape here."), all.Count > 0 && d != null ? "blink" : null));
            string mouth = Picked("mouth"); bool talks = false; if (mouth == null && so != null && Get("lipSync") != null && Get("lipSync").intValue == 3) { var list = Get("VisemeBlendShapes"); var on = Get("VisemeSkinnedMesh"); var m = on != null ? on.objectReferenceValue as SkinnedMeshRenderer : null; if (list != null && list.arraySize >= 15 && m != null && m.sharedMesh != null) { string s = list.GetArrayElementAtIndex(10).stringValue; if (!string.IsNullOrEmpty(s) && m.sharedMesh.GetBlendShapeIndex(s) >= 0) { mouth = s; talks = true; } } }
            mouth = mouth ?? First(MouthNames); r.Lines.Add(mouth != null ? new Line(T("Talks and eats"), State.Good, talks ? T("The mouth forms the words (visemes).") : F("The mouth opens with \"{0}\".", mouth), "mouth") : new Line(T("Talks and eats"), State.Missing, T(all.Count == 0 ? "No blend shapes: the mouth stays closed." : d == null ? "No mouth shape found. Name one \"v_aa\" and it will be." : "No mouth shape found. Choose the one that opens it."), all.Count > 0 && d != null ? "mouth" : null));
            int moods = Moods.Count(l => First(l) != null); r.Lines.Add(new Line(T("Feelings"), moods > 0 ? State.Good : State.Better, moods > 0 ? F("Found on the face: {0} of 6 (joy, anger, sadness, fun, surprise, shy).", moods) : T("No known expression on the face: feelings show with the body and with little signs.")));

            // what moves by itself
            var comps = go.GetComponentsInChildren<Component>(true).Where(c => c != null).ToArray(); int Of(params string[] types) { return comps.Count(c => types.Contains(c.GetType().Name)); }
            int phys = Of("VRCPhysBone"), dyn = Of("DynamicBone"), col = Of("VRCPhysBoneCollider", "DynamicBoneCollider", "DynamicBonePlaneCollider"), cons = comps.Count(c => c is UnityEngine.Animations.IConstraint || c.GetType().Name.StartsWith("VRC") && c.GetType().Name.EndsWith("Constraint"));
            r.Lines.Add(new Line(T("Hair and clothes"), phys + dyn > 0 ? State.Good : State.Better, phys + dyn > 0 ? Say(F(phys > 0 ? "PhysBones: {0}." : "Dynamic Bones: {0}.", phys > 0 ? phys : dyn), col > 0 ? F("Colliders: {0}.", col) : "", cons > 0 ? F("Constraints: {0}.", cons) : "", T("They move like in VRChat.")) : T("No PhysBones here: hair and clothes stay stiff, unless a tool of the project adds some.")));

            // its menu
            if (d != null)
            {
                int toggles = 0, pages = 0; var seen = new HashSet<UnityEngine.Object>(); void Walk(UnityEngine.Object menu, int depth) { if (menu == null || depth > 8 || !seen.Add(menu)) return; pages++; var ms = new SerializedObject(menu); var cs = ms.FindProperty("controls"); if (cs == null) return; for (int i = 0; i < cs.arraySize; i++) { var c = cs.GetArrayElementAtIndex(i); var sub = c.FindPropertyRelative("subMenu"); var type = c.FindPropertyRelative("type"); if (type != null && type.intValue == 103) Walk(sub != null ? sub.objectReferenceValue : null, depth + 1); else toggles++; } }
                var top = Get("expressionsMenu"); Walk(top != null ? top.objectReferenceValue : null, 0); r.Lines.Add(new Line(T("Menu"), State.Good, toggles > 0 ? F("Entries: {0}, pages: {1}. Right click your avatar to change outfits and more.", toggles, pages) : T("No expression menu of its own. Right click still gives dances, food and the rest.")));
            }

            // the materials
            var shaders = new HashSet<string>(); foreach (var rd in go.GetComponentsInChildren<Renderer>(true)) foreach (var m in rd.sharedMaterials) if (m != null && m.shader != null) { string n = m.shader.name; n = n.StartsWith("Hidden/") ? n.Substring(7) : n; int cut = n.IndexOf('/'); string first = (cut > 0 ? n.Substring(0, cut) : n).Trim('.', ' '); if (first.StartsWith("Locked")) first = T("Poiyomi (locked)"); shaders.Add(first); }
            var remarks = AvatarExport.Remarks(go); if (!remarks.Any(x => x.What == AvatarExport.About.Shaders)) r.Lines.Add(shaders.Count > 0 ? new Line(T("Look"), State.Good, F("Its own shaders come along: {0}.", List(shaders.OrderBy(x => x), 6))) : new Line(T("Look"), State.Better, T("No material on this avatar: it would be pink. Put its materials back first.")));
            foreach (var x in remarks) r.Lines.Add(new Line(T(x.What == AvatarExport.About.Shaders ? "Look" : x.What == AvatarExport.About.Meshes ? "Meshes" : x.What == AvatarExport.About.Colours ? "Colours" : x.What == AvatarExport.About.Platform ? "Platform" : "Weight"), x.What == AvatarExport.About.Shaders || x.What == AvatarExport.About.Meshes || x.What == AvatarExport.About.Platform ? State.Missing : State.Better, x.Text));

            // shows and tools
            var songs = comps.OfType<AudioSource>().Where(a => a.clip != null && a.clip.length >= 20f).Select(a => a.clip).Distinct().ToArray(); if (songs.Length > 0) r.Lines.Add(new Line(T("Big shows"), State.Good, F("Songs: {0} ({1} min). They and their stages are left to VRChat: on your desktop your avatar keeps you company.", songs.Length, Mathf.Max(1, Mathf.RoundToInt(songs.Sum(s => s.length) / 60f)))));
            var run = new List<string>(); var skip = new List<string>(); AvatarExport.ToolNames(go, run, skip); if (run.Count > 0 || skip.Count > 0) r.Lines.Add(new Line(T("Building tools"), State.Good, Say(run.Count > 0 ? F("{0}: used on the copy, as for an upload.", Names(run)) : "", skip.Count > 0 ? F("Left out: {0}. This file is for you.", List(skip, 6)) : "")));
            return r;
        }

        /// <summary>The shapes chosen by hand, written into the copy where the player looks first.</summary>
        public static void Apply(GameObject avatar, GameObject copy, List<string> notes)
        {
            var d = Descriptor(copy); if (d == null) return; SkinnedMeshRenderer mesh; string shape;
            bool Find(string what) { mesh = null; shape = null; string c = Chosen(avatar, what); int at = c.LastIndexOf('|'); if (at < 0) return false; var t = c.Substring(0, at).Length == 0 ? copy.transform : copy.transform.Find(c.Substring(0, at)); mesh = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null; shape = c.Substring(at + 1); if (mesh != null && mesh.sharedMesh != null && mesh.sharedMesh.GetBlendShapeIndex(shape) >= 0) return true; notes.Add(T(what == "blink" ? "The shape chosen for the blink is not on the avatar any more." : "The shape chosen for the mouth is not on the avatar any more.")); return false; }
            var so = new SerializedObject(d);
            if (Find("blink")) { so.FindProperty("enableEyeLook").boolValue = true; so.FindProperty("customEyeLookSettings.eyelidType").intValue = 2; so.FindProperty("customEyeLookSettings.eyelidsSkinnedMesh").objectReferenceValue = mesh; var l = so.FindProperty("customEyeLookSettings.eyelidsBlendshapes"); l.arraySize = 3; l.GetArrayElementAtIndex(0).intValue = mesh.sharedMesh.GetBlendShapeIndex(shape); l.GetArrayElementAtIndex(1).intValue = -1; l.GetArrayElementAtIndex(2).intValue = -1; }
            if (Find("mouth")) { so.FindProperty("lipSync").intValue = 3; so.FindProperty("VisemeSkinnedMesh").objectReferenceValue = mesh; var l = so.FindProperty("VisemeBlendShapes"); l.arraySize = 15; for (int i = 0; i < 15; i++) l.GetArrayElementAtIndex(i).stringValue = i >= 10 ? shape : ""; }
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
