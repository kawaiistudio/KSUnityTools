using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using static KawaiiStudio.Desktop.DeskText;

namespace KawaiiStudio.Desktop
{
    /// <summary>A folder with dances, gestures, sounds, food and things to wear becomes one .kspack that a user drops on their avatar.</summary>
    [Serializable] public sealed class PackBuilder
    {
        [Serializable] public sealed class Item { public string File = "", Kind = "", Name = "", Extra = "", Bone = "Head", Problem = ""; public float Bpm, Scale = 1f; public UnityEngine.Vector3 Pos, Turn; public bool Loop = true, On = true; public long Stamp; }
        public static readonly string[] Kinds = { "dance", "gesture", "sound", "food", "accessory" };
        public static readonly string[] Bones = { "Head", "Neck", "Chest", "UpperChest", "Spine", "Hips", "LeftHand", "RightHand", "LeftUpperArm", "RightUpperArm", "LeftFoot", "RightFoot" };
        /// <summary>The sounds of the player that a pack can replace.</summary>
        public static readonly string[] Sounds = { "pat", "pop", "giggle", "munch", "drop", "land", "step", "click", "chime", "alarm", "heart", "spark", "zzz", "whoosh", "sneeze", "poof", "notify", "grab", "open", "close", "photo", "tick" };
        const long MaxOne = 256L << 20, MaxAll = 512L << 20;

        public string Folder = "", Name = "", Author = "", Version = "1.0", About = "", Icon = ""; public List<Item> Items = new List<Item>(); public List<string> Ignored = new List<string>();

        static string KindOf(string rel, string ext)
        {
            string top = rel.ToLowerInvariant(); switch (ext) { case ".vmd": case ".ksmotion": return top.Contains("gesture") || top.Contains("emote") ? "gesture" : "dance"; case ".ogg": case ".wav": case ".mp3": return "sound"; case ".glb": return top.Contains("food") ? "food" : "accessory"; default: return ""; }
        }
        /// <summary>What a file of this type can be.</summary>
        public static string[] KindsOf(string file) { switch (Path.GetExtension(file).ToLowerInvariant()) { case ".vmd": case ".ksmotion": return new[] { "dance", "gesture" }; case ".glb": return new[] { "accessory", "food" }; default: return new[] { "sound" }; } }
        static string Nice(string file) { string s = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Replace('-', ' ').Trim(); return s.Length == 0 ? "?" : char.ToUpperInvariant(s[0]) + (s.Length > 48 ? s.Substring(1, 47) : s.Substring(1)); }

        /// <summary>Another folder: nothing stays of the one before, but who makes the packs.</summary>
        public void Open(string folder) { Folder = Name = About = ""; Version = "1.0"; Items.Clear(); Read(folder); }
        /// <summary>Reads the folder; what an earlier pack.json said is kept, and what was typed in the window since, for the files that are still the same.</summary>
        public void Read(string folder)
        {
            var typed = folder == Folder ? Items.ToArray() : new Item[0]; bool again = typed.Length > 0; Folder = folder; Items.Clear(); Ignored.Clear(); Icon = ""; if (!Directory.Exists(folder)) return; if (Name.Length == 0) Name = Nice(folder.TrimEnd('/', '\\')); string root = Path.GetFullPath(folder).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string rel = Path.GetFullPath(f).Substring(root.Length).Replace('\\', '/'), ext = Path.GetExtension(f).ToLowerInvariant(); if (rel == "pack.json" || ext == ".meta" || ext == ".kspack") continue; if (rel.ToLowerInvariant() == "icon.png") { Icon = rel; continue; }
                string kind = KindOf(rel, ext); if (kind.Length == 0) { if (ext != ".txt" && ext != ".md") Ignored.Add(rel); continue; } var i = new Item { File = rel, Kind = kind, Name = Nice(f), Stamp = File.GetLastWriteTimeUtc(f).Ticks }; if (kind == "sound") { string s = Path.GetFileNameWithoutExtension(f).ToLowerInvariant(); i.Name = Array.IndexOf(Sounds, s) >= 0 ? s : ""; } i.Problem = Problem(f, ext); if (ext == ".ksmotion" && i.Problem.Length == 0) { string t = File.ReadAllText(f); t = t.Substring(0, Math.Min(t.Length, 1500)); i.Name = Str(t, "name") ?? i.Name; if (float.TryParse(Num(t, "bpm"), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) i.Bpm = v; i.Loop = Num(t, "loop") != "false"; if (!i.Loop) i.Kind = "gesture"; } Items.Add(i);
            }
            string info = Path.Combine(folder, "pack.json"); if (File.Exists(info)) try { Take(File.ReadAllText(info), !again); } catch (Exception e) { Ignored.Add("pack.json (" + e.Message + ")"); }
            foreach (var o in typed) { int at = Items.FindIndex(i => i.File == o.File && i.Stamp == o.Stamp); if (at >= 0) { o.Problem = Items[at].Problem; Items[at] = o; } }
        }

        /// <summary>Is the file what its name says?</summary>
        static string Problem(string f, string ext)
        {
            var i = new FileInfo(f); if (i.Length == 0) return T("This file is empty."); if (i.Length > MaxOne) return T("This file is larger than 256 MB."); var h = new byte[64]; int n; using (var s = File.OpenRead(f)) n = s.Read(h, 0, 64); string a = Encoding.ASCII.GetString(h, 0, n);
            switch (ext)
            {
                case ".vmd": return a.StartsWith("Vocaloid Motion Data") ? "" : T("This is not a MikuMikuDance motion.");
                case ".ksmotion": { string t = File.ReadAllText(f); return t.TrimStart().StartsWith("{") && t.Contains("\"ksmotion\"") && t.TrimEnd().EndsWith("}") ? "" : T("This motion was not made with this window."); }
                case ".glb": return a.StartsWith("glTF") && n >= 12 && BitConverter.ToUInt32(h, 4) == 2 && BitConverter.ToUInt32(h, 8) <= i.Length ? "" : T("This is not a glTF 2 binary model (.glb).");
                case ".ogg": return a.StartsWith("OggS") ? "" : T("This is not an Ogg sound."); case ".wav": return a.StartsWith("RIFF") ? "" : T("This is not a Wave sound."); case ".mp3": return a.StartsWith("ID3") || n > 1 && h[0] == 0xFF && (h[1] & 0xE0) == 0xE0 ? "" : T("This is not an MP3 sound.");
            }
            return "";
        }

        /// <summary>Everything that stops the pack, or an empty list.</summary>
        public List<string> Problems()
        {
            var l = new List<string>(); if (Folder.Length == 0 || !Directory.Exists(Folder)) { l.Add(T("Choose the folder that holds the files of your pack.")); return l; } if (Name.Trim().Length == 0) l.Add(T("Give your pack a name.")); var on = Items.Where(i => i.On).ToList(); if (on.Count == 0) l.Add(T("There is nothing to pack in this folder: put .vmd, .ksmotion, .glb, .ogg, .wav or .mp3 files in it."));
            foreach (var i in on) { if (i.Problem.Length > 0) l.Add(i.File + ": " + i.Problem); else if (i.Name.Trim().Length == 0) l.Add(F(i.Kind == "sound" ? "{0}: choose which sound it replaces." : "{0}: give it a name.", i.File)); if (i.File.Length > 150 || i.File.Count(c => c == '/') > 5 || i.File.Any(c => c < 32 || "<>:\"|?*".IndexOf(c) >= 0)) l.Add(F("{0}: this path is too long or has a character that Windows does not take.", i.File)); }
            foreach (var g in on.Where(i => i.Problem.Length == 0 && i.Name.Trim().Length > 0).GroupBy(i => (i.Kind, i.Name.Trim().ToLowerInvariant())).Where(g => g.Count() > 1)) l.Add(F("Two files of the same kind ({0}) are both called \"{1}\".", T(g.Key.Item1), g.First().Name)); long all = 0; foreach (var i in on) try { all += new FileInfo(Path.Combine(Folder, i.File)).Length; } catch { l.Add(F("{0} is gone. Press Refresh.", i.File)); } if (all > MaxAll) l.Add(T("The pack is larger than 512 MB.")); return l;
        }

        static string Q(string s) { var b = new StringBuilder("\""); foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c == '\n') b.Append("\\n"); else if (c < 32) b.Append(' '); else b.Append(c); return b.Append('"').ToString(); }
        static string N(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        static string V(UnityEngine.Vector3 v) => "[" + N(v.x) + ", " + N(v.y) + ", " + N(v.z) + "]";
        public string Info()
        {
            var b = new StringBuilder("{\n  \"name\": ").Append(Q(Name.Trim())).Append(",\n  \"author\": ").Append(Q(Author.Trim())).Append(",\n  \"version\": ").Append(Q(Version.Trim())).Append(",\n  \"description\": ").Append(Q(About.Trim())); if (Icon.Length > 0) b.Append(",\n  \"icon\": ").Append(Q(Icon));
            void L(string key, string kind, Func<Item, string> more) { var l = Items.Where(i => i.On && i.Kind == kind).ToList(); if (l.Count > 0) b.Append(",\n  \"").Append(key).Append("\": [\n    ").Append(string.Join(",\n    ", l.Select(i => "{ \"file\": " + Q(i.File) + ", \"name\": " + Q(i.Name.Trim()) + more(i) + " }"))).Append("\n  ]"); }
            L("dances", "dance", i => (i.Bpm > 0f ? ", \"bpm\": " + N(i.Bpm) : "") + ", \"loop\": " + (i.Loop ? "true" : "false")); L("gestures", "gesture", i => ""); L("foods", "food", i => ""); L("accessories", "accessory", i => ", \"bone\": " + Q(i.Bone) + ", \"pos\": " + V(i.Pos) + ", \"rot\": " + V(i.Turn) + ", \"scale\": " + N(i.Scale));
            var s = Items.Where(i => i.On && i.Kind == "sound").ToList(); if (s.Count > 0) b.Append(",\n  \"sounds\": { ").Append(string.Join(", ", s.Select(i => Q(i.Name.Trim()) + ": " + Q(i.File)))).Append(" }"); var off = Items.Where(i => !i.On).ToList(); if (off.Count > 0) b.Append(",\n  \"skip\": [").Append(string.Join(", ", off.Select(i => Q(i.File)))).Append("]"); return b.Append("\n}\n").ToString();
        }
        static string Str(string src, string key) { var m = System.Text.RegularExpressions.Regex.Match(src, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""); return m.Success ? m.Groups[1].Value.Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\\\", "\\") : null; }
        static string Num(string src, string key) { var m = System.Text.RegularExpressions.Regex.Match(src, "\"" + key + "\"\\s*:\\s*(true|false|[-0-9.eE]+)"); return m.Success ? m.Groups[1].Value : null; }
        static string S(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) ? v as string : null; }
        static float Number(Dictionary<string, object> d, string key, float or) { object v; return d.TryGetValue(key, out v) && v is double ? (float)(double)v : or; }
        static UnityEngine.Vector3 Three(Dictionary<string, object> d, string key) { object v; var r = UnityEngine.Vector3.zero; if (d.TryGetValue(key, out v) && v is List<object> l && l.Count == 3 && l.All(n => n is double)) for (int i = 0; i < 3; i++) r[i] = (float)(double)l[i]; return r; }
        /// <summary>An earlier pack.json of ours: names, tempos and so on come back.</summary>
        void Take(string json, bool head)
        {
            var d = Json.Read(json) as Dictionary<string, object>; if (d == null) return; if (head) { Name = S(d, "name") ?? Name; Author = S(d, "author") ?? Author; Version = S(d, "version") ?? Version; About = S(d, "description") ?? About; } object v;
            foreach (var (key, kind) in new[] { ("dances", "dance"), ("gestures", "gesture"), ("foods", "food"), ("accessories", "accessory") }) if (d.TryGetValue(key, out v) && v is List<object> rows) foreach (var r in rows.OfType<Dictionary<string, object>>())
            {
                string f = S(r, "file"); var i = Items.FirstOrDefault(x => x.File == f); if (i == null || !KindsOf(f).Contains(kind)) continue; i.Kind = kind; i.Name = S(r, "name") ?? i.Name; string bone = S(r, "bone"); if (Array.IndexOf(Bones, bone) >= 0) i.Bone = bone; i.Bpm = Number(r, "bpm", i.Bpm); i.Scale = Number(r, "scale", i.Scale); object loop; i.Loop = !(r.TryGetValue("loop", out loop) && loop is bool && !(bool)loop); i.Pos = Three(r, "pos"); i.Turn = Three(r, "rot");
            }
            if (d.TryGetValue("sounds", out v) && v is Dictionary<string, object> sounds) foreach (var one in sounds) { var i = Items.FirstOrDefault(x => x.Kind == "sound" && x.File == one.Value as string); if (i != null && Array.IndexOf(Sounds, one.Key) >= 0) i.Name = one.Key; }
            if (d.TryGetValue("skip", out v) && v is List<object> skip) foreach (var i in Items) if (skip.Contains(i.File)) i.On = false;
        }

        public bool Build(string file, out string error)
        {
            var p = Problems(); if (p.Count > 0) { error = string.Join("\n", p); return false; } error = null; try
            {
                string info = Info(); File.WriteAllText(Path.Combine(Folder, "pack.json"), info, new UTF8Encoding(false)); string half = file + ".new"; try { using (var z = new Zip(half)) { z.Add("pack.json", Encoding.UTF8.GetBytes(info)); if (Icon.Length > 0) z.Add(Icon, File.ReadAllBytes(Path.Combine(Folder, Icon))); foreach (var i in Items) if (i.On) z.Add(i.File, File.ReadAllBytes(Path.Combine(Folder, i.File))); } } catch { AvatarExport.Forget(half); throw; }
                AvatarExport.Swap(half, file); return true;
            }
            catch (Exception e) { UnityEngine.Debug.LogException(e); error = F("The pack could not be written: {0}", e.Message); return false; }
        }

        /// <summary>A small JSON reader: the names of files and dances hold any character, and Unity's own reader has no list with free names (the sounds).</summary>
        sealed class Json
        {
            readonly string s; int i; Json(string text) { s = text; }
            public static object Read(string text) { var j = new Json(text.TrimStart('\uFEFF')); var v = j.Value(0); j.Blank(); if (j.i < j.s.Length) throw j.Bad(); return v; }
            Exception Bad() { return new FormatException("not JSON at character " + i); }
            void Blank() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
            char Next() { Blank(); if (i >= s.Length) throw Bad(); return s[i]; }
            void Eat(char c) { if (Next() != c) throw Bad(); i++; }
            object Value(int depth)
            {
                if (depth > 40) throw Bad(); char c = Next(); if (c == '"') return Text();
                if (c == '{') { i++; var d = new Dictionary<string, object>(); if (Next() == '}') { i++; return d; } while (true) { Next(); string k = Text(); Eat(':'); d[k] = Value(depth + 1); if (Next() == ',') { i++; continue; } Eat('}'); return d; } }
                if (c == '[') { i++; var l = new List<object>(); if (Next() == ']') { i++; return l; } while (true) { l.Add(Value(depth + 1)); if (Next() == ',') { i++; continue; } Eat(']'); return l; } }
                int from = i; while (i < s.Length && ",]}".IndexOf(s[i]) < 0 && !char.IsWhiteSpace(s[i])) i++; string w = s.Substring(from, i - from); if (w == "true") return true; if (w == "false") return false; if (w == "null") return null; double n; if (double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return n; throw Bad();
            }
            string Text()
            {
                if (s[i] != '"') throw Bad(); i++; var b = new StringBuilder(); while (i < s.Length)
                {
                    char c = s[i++]; if (c == '"') return b.ToString(); if (c != '\\') { b.Append(c); continue; } if (i >= s.Length) break; c = s[i++]; int u;
                    if (c != 'u') b.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c); else if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out u)) { b.Append((char)u); i += 4; } else throw Bad();
                }
                throw Bad();
            }
        }

        /// <summary>A small zip writer: Unity's own is not there with every setting of a project.</summary>
        sealed class Zip : IDisposable
        {
            readonly BinaryWriter w; readonly List<(byte[] name, uint crc, int size, int packed, int at, bool deflated)> all = new List<(byte[], uint, int, int, int, bool)>(); static uint[] table;
            public Zip(string f) { w = new BinaryWriter(File.Create(f)); }
            static uint Crc(byte[] d) { if (table == null) { var t = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[i] = c; } table = t; } uint x = ~0u; foreach (byte b in d) x = table[(x ^ b) & 255] ^ (x >> 8); return ~x; }
            public void Add(string name, byte[] data)
            {
                byte[] body; using (var m = new MemoryStream()) { using (var d = new DeflateStream(m, CompressionMode.Compress, true)) d.Write(data, 0, data.Length); body = m.ToArray(); } bool small = body.Length < data.Length; if (!small) body = data; var n = Encoding.UTF8.GetBytes(name); int at = (int)w.BaseStream.Position; uint crc = Crc(data);
                w.Write(0x04034b50); Head(small, crc, body.Length, data.Length, n.Length); w.Write((ushort)0); w.Write(n); w.Write(body); all.Add((n, crc, data.Length, body.Length, at, small));
            }
            void Head(bool small, uint crc, int packed, int size, int name) { w.Write((ushort)20); w.Write((ushort)0x0800); w.Write((ushort)(small ? 8 : 0)); w.Write((ushort)0); w.Write((ushort)0x21); w.Write(crc); w.Write(packed); w.Write(size); w.Write((ushort)name); }
            public void Dispose()
            {
                int start = (int)w.BaseStream.Position; foreach (var e in all) { w.Write(0x02014b50); w.Write((ushort)20); Head(e.deflated, e.crc, e.packed, e.size, e.name.Length); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0); w.Write(e.at); w.Write(e.name); }
                int size = (int)w.BaseStream.Position - start; w.Write(0x06054b50); w.Write(0); w.Write((ushort)all.Count); w.Write((ushort)all.Count); w.Write(size); w.Write(start); w.Write((ushort)0); w.Dispose();
            }
        }
    }
}
