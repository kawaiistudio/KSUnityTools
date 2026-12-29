using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using static KawaiiStudio.Desktop.DeskText;

namespace KawaiiStudio.Desktop
{
    /// <summary>A humanoid AnimationClip becomes a .ksmotion: plain JSON with the muscles of a human, the same for every avatar. The clip is
    /// played once on a hidden copy of a humanoid, so every setting of the clip counts the way Unity plays it.</summary>
    public static class MotionExport
    {
        [Serializable] public sealed class Options { public string Name = ""; public float Bpm, Fps = 30f; public bool Loop = true, SmoothLoop = true, InPlace = true, Face = true; }
        const float MaxSeconds = 15 * 60, Exact = 0.003f;

        /// <summary>What is wrong with this clip for us, or null.</summary>
        public static string Problem(AnimationClip clip)
        {
            if (clip == null) return T("Choose an animation first.");
            if (!clip.isHumanMotion) return F("\"{0}\" is not a humanoid animation. Select its file, open the Rig tab, set Animation Type to Humanoid, press Apply, then try again.", clip.name);
            if (clip.length > MaxSeconds) return F("\"{0}\" is longer than 15 minutes.", clip.name);
            return EditorApplication.isPlayingOrWillChangePlaymode ? T("Leave Play mode first.") : null;
        }

        /// <summary>Somebody to play the clip on: the chosen avatar, the model the clip came with, or any human of the project.</summary>
        public static GameObject Dancer(AnimationClip clip, GameObject chosen)
        {
            bool Human(GameObject g) { var a = g != null ? g.GetComponent<Animator>() : null; return a != null && a.isHuman && a.avatar != null && a.avatar.isValid; }
            if (Human(chosen)) return chosen; var own = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GetAssetPath(clip)) as GameObject; if (Human(own)) return own; var there = AvatarExport.InScene(); if (Human(there)) return there;
            int tried = 0; foreach (var id in AssetDatabase.FindAssets("t:Model")) { if (++tried > 400) break; string path = AssetDatabase.GUIDToAssetPath(id); if (AssetImporter.GetAtPath(path) is ModelImporter m && m.animationType == ModelImporterAnimationType.Human) { var g = AssetDatabase.LoadMainAssetAtPath(path) as GameObject; if (Human(g)) return g; } } return null;
        }

        public static bool Export(AnimationClip clip, GameObject body, string path, Options o, List<string> notes, out string error)
        {
            error = Problem(clip); if (error != null) return false; body = Dancer(clip, body); if (body == null) { error = T("A human model is needed to read the animation. Put your avatar in the scene, then try again."); return false; }
            GameObject copy = null; HumanPoseHandler hand = null;
            try
            {
                float fps = Mathf.Clamp(o.Fps, 10f, 60f); int n = Mathf.Max(2, Mathf.RoundToInt(clip.length * fps) + 1); float step = clip.length / (n - 1); var t = new float[n]; var pos = new Vector3[n]; var turn = new Quaternion[n]; var m = new float[n][];
                copy = UnityEngine.Object.Instantiate(body); copy.hideFlags = HideFlags.HideAndDontSave; copy.SetActive(true); copy.transform.SetParent(null); copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); copy.transform.localScale = Vector3.one; foreach (var r in copy.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                var an = copy.GetComponent<Animator>(); an.runtimeAnimatorController = null; hand = new HumanPoseHandler(an.avatar, copy.transform); var pose = new HumanPose();
                for (int f = 0; f < n; f++) { t[f] = f * step; clip.SampleAnimation(copy, Mathf.Min(t[f], clip.length)); hand.GetHumanPose(ref pose); m[f] = (float[])pose.muscles.Clone(); pos[f] = pose.bodyPosition; turn[f] = pose.bodyRotation; }
                Place(pos, turn, o.InPlace, notes); if (o.Loop) Meet(pos, turn, m, fps, o.SmoothLoop, notes);

                int moving = 0; for (int i = 0; i < 95; i++) { float lo = float.MaxValue, hi = float.MinValue; for (int f = 0; f < n; f++) { lo = Mathf.Min(lo, m[f][i]); hi = Mathf.Max(hi, m[f][i]); } if (hi - lo > 0.01f) moving++; }
                if (moving == 0) { error = F("\"{0}\" does not move the body. Is it a face animation, or a single pose?", clip.name); return false; }
                var s = new StringBuilder(1 << 16); s.Append("{\"format\":\"ksmotion\",\"version\":1,\"name\":").Append(Q(o.Name.Trim().Length > 0 ? o.Name.Trim() : clip.name.Replace('_', ' ').Trim())).Append(",\"length\":").Append(N(clip.length)).Append(",\"loop\":").Append(o.Loop ? "true" : "false").Append(",\"bpm\":").Append(N(Mathf.Clamp(o.Bpm, 0f, 400f)));
                s.Append(",\n \"body\":{"); Row(s, "t", t, "0.####"); var v = new float[n]; void B(string key, Func<int, float> get) { for (int f = 0; f < n; f++) v[f] = get(f); s.Append(",\n  "); Row(s, key, v, "0.######"); }
                B("x", f => pos[f].x); B("y", f => pos[f].y); B("z", f => pos[f].z); B("rx", f => turn[f].x); B("ry", f => turn[f].y); B("rz", f => turn[f].z); B("rw", f => turn[f].w);
                s.Append("},\n \"muscles\":{"); bool first = true; for (int i = 0; i < 95; i++) { for (int f = 0; f < n; f++) v[f] = m[f][i]; Line(s, HumanTrait.MuscleName[i], t, v, Exact, ref first); } s.Append('}'); int faces = o.Face ? Faces(s, clip, t, v) : 0;
                File.WriteAllText(path, s.Append("}\n").ToString(), new UTF8Encoding(false)); if (faces > 0) notes.Add(F("Expressions taken over: {0}.", faces)); notes.Add(F("Length: {0} s, moving muscles: {1}, {2} KB.", clip.length.ToString("0.0", CultureInfo.InvariantCulture), moving, Mathf.Max(1, (int)(new FileInfo(path).Length / 1024)))); return true;
            }
            catch (Exception e) { Debug.LogException(e); error = F("This animation could not be written: {0}", e.Message); return false; }
            finally { hand?.Dispose(); if (copy != null) UnityEngine.Object.DestroyImmediate(copy); }
        }

        /// <summary>Everybody starts at the same spot, looking at the user.</summary>
        static void Place(Vector3[] pos, Quaternion[] turn, bool inPlace, List<string> notes)
        {
            var front = turn[0] * Vector3.forward; front.y = 0f; var back = front.sqrMagnitude > 0.05f ? Quaternion.Inverse(Quaternion.LookRotation(front)) : Quaternion.identity; var from = new Vector3(pos[0].x, 0f, pos[0].z);
            for (int f = 0; f < pos.Length; f++) { pos[f] = back * (pos[f] - from); turn[f] = back * turn[f]; if (f > 0 && Quaternion.Dot(turn[f - 1], turn[f]) < 0f) turn[f] = new Quaternion(-turn[f].x, -turn[f].y, -turn[f].z, -turn[f].w); }
            var gone = pos[pos.Length - 1]; gone.y = 0f; if (inPlace && gone.magnitude > 0.15f) { for (int f = 0; f < pos.Length; f++) pos[f] -= gone * (f / (float)(pos.Length - 1)); notes.Add(T("It walks away while it plays: that was taken out, the avatar stays in its place.")); }
            float far = 0f, low = float.MaxValue, high = float.MinValue; foreach (var p in pos) { far = Mathf.Max(far, new Vector2(p.x, p.z).magnitude); low = Mathf.Min(low, p.y); high = Mathf.Max(high, p.y); }
            if (far > 1.5f) notes.Add(T("It moves far to the sides: on the desktop only a part of that is seen.")); if (low < -0.2f || high > 2.5f) notes.Add(T("The body goes far below or above the floor: check Root Transform Position (Y) in the settings of the clip."));
        }
        /// <summary>The end flows into the beginning.</summary>
        static void Meet(Vector3[] pos, Quaternion[] turn, float[][] m, float fps, bool smooth, List<string> notes)
        {
            int n = pos.Length; if (n < 8) return; float worst = 0f; for (int i = 0; i < 95; i++) worst = Mathf.Max(worst, Mathf.Abs(m[n - 1][i] - m[0][i]) - 2f * Mathf.Abs(m[1][i] - m[0][i])); if (worst < 0.12f && Quaternion.Angle(turn[n - 1], turn[0]) < 12f && (pos[n - 1] - pos[0]).magnitude < 0.08f) return;
            if (!smooth) { notes.Add(T("The last moment does not meet the first one: the loop will jump. Switch \"Smooth the loop\" on, or let it play once.")); return; }
            int k = Mathf.Clamp(Mathf.RoundToInt(fps * 0.5f), 2, n / 3); for (int j = 1; j <= k; j++) { int f = n - 1 - k + j; float t = j / (float)k; t = t * t * (3f - 2f * t); pos[f] = Vector3.Lerp(pos[f], pos[0], t); turn[f] = Quaternion.Slerp(turn[f], turn[0], t); for (int i = 0; i < 95; i++) m[f][i] = Mathf.Lerp(m[f][i], m[0][i], t); }
            notes.Add(T("The end did not meet the beginning: the last half second now flows into it."));
        }

        // ------------------------------------------------------------------------------------------ the face
        static readonly (string name, string[] shapes)[] face =
        {
            ("Blink", new[] { "vrc.blink", "blink", "eye_close", "eyeclose", "close", "まばたき", "wink_both" }), ("BlinkL", new[] { "blink_l", "blink_left", "wink_l", "wink_left", "eyeblinkleft", "ウィンク" }), ("BlinkR", new[] { "blink_r", "blink_right", "wink_r", "wink_right", "eyeblinkright", "ウィンク右" }),
            ("A", new[] { "vrc.v_aa", "v_aa", "mouth_a", "あ" }), ("I", new[] { "vrc.v_ih", "v_ih", "mouth_i", "い" }), ("U", new[] { "vrc.v_ou", "v_ou", "mouth_u", "う" }), ("E", new[] { "vrc.v_e", "v_e", "mouth_e", "え" }), ("O", new[] { "vrc.v_oh", "v_oh", "mouth_o", "お" }),
            ("Joy", new[] { "joy", "smile", "happy", "笑い", "にこり" }), ("Angry", new[] { "angry", "anger", "怒り" }), ("Sad", new[] { "sad", "sorrow", "困る", "悲しい" }), ("Fun", new[] { "fun", "relaxed", "grin" }), ("Surprised", new[] { "surprised", "surprise", "びっくり" }), ("Shy", new[] { "shy", "blush", "照れ" })
        };
        /// <summary>Shapes of a face have other names on each avatar: only those that say what they are.</summary>
        static int Faces(StringBuilder s, AnimationClip clip, float[] t, float[] v)
        {
            int found = 0; bool first = true; foreach (var f in face)
            {
                AnimationCurve c = null; int best = 99; foreach (var b in AnimationUtility.GetCurveBindings(clip)) { if (b.type != typeof(SkinnedMeshRenderer) || !b.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue; int at = Array.IndexOf(f.shapes, b.propertyName.Substring(11).ToLowerInvariant()); if (at < 0 || at >= best) continue; best = at; c = AnimationUtility.GetEditorCurve(clip, b); }
                if (c == null) continue; float most = 0f; for (int i = 0; i < t.Length; i++) { v[i] = Mathf.Clamp01(c.Evaluate(t[i]) / 100f); most = Mathf.Max(most, v[i]); } if (most < 0.02f) continue; if (found++ == 0) s.Append(",\n \"face\":{"); Line(s, f.name, t, v, 0.01f, ref first);
            }
            if (found > 0) s.Append('}'); return found;
        }

        // ------------------------------------------------------------------------------------------ writing
        /// <summary>One value over time; keys that a straight line already tells are left out, and lines that stay at 0.</summary>
        static void Line(StringBuilder s, string name, float[] t, float[] v, float exact, ref bool first)
        {
            float lo = float.MaxValue, hi = float.MinValue; foreach (float x in v) { lo = Mathf.Min(lo, x); hi = Mathf.Max(hi, x); } bool still = hi - lo < exact; if (still && Mathf.Abs(hi) < exact) return; s.Append(first ? "\n  " : ",\n  ").Append(Q(name)).Append(":{"); first = false; if (still) { Row(s, "v", new[] { (lo + hi) * 0.5f }, "0.#####"); s.Append('}'); return; }
            var keep = new SortedSet<int> { 0, v.Length - 1 }; var todo = new Stack<(int, int)>(); todo.Push((0, v.Length - 1));
            while (todo.Count > 0) { var (a, b) = todo.Pop(); if (b - a < 2) continue; float worst = exact; int at = -1; for (int i = a + 1; i < b; i++) { float e = Mathf.Abs(v[i] - Mathf.Lerp(v[a], v[b], (t[i] - t[a]) / (t[b] - t[a]))); if (e > worst) { worst = e; at = i; } } if (at < 0) continue; keep.Add(at); todo.Push((a, at)); todo.Push((at, b)); }
            var kt = new List<float>(); var kv = new List<float>(); foreach (int i in keep) { kt.Add(t[i]); kv.Add(v[i]); } Row(s, "t", kt, "0.####"); s.Append(','); Row(s, "v", kv, "0.#####"); s.Append('}');
        }
        static void Row(StringBuilder s, string key, IReadOnlyList<float> v, string format) { s.Append('"').Append(key).Append("\":["); for (int i = 0; i < v.Count; i++) { if (i > 0) s.Append(','); s.Append(v[i].ToString(format, CultureInfo.InvariantCulture)); } s.Append(']'); }
        static string N(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        static string Q(string s) { var b = new StringBuilder("\""); foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append(' '); else b.Append(c); return b.Append('"').ToString(); }
    }
}
