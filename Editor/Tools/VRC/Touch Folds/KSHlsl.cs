#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// Reads what an entry point takes and gives back, from HLSL that Unity's own preprocessor has already expanded: no
    /// macro, no #if and no include is left, so whatever a shader author wrote, this only ever sees plain declarations.
    /// </summary>
    internal static class KSHlsl
    {
        internal sealed class Field
        {
            public string Type = "", Name = "", Semantic = "";
            public int Array;                       // 0: not an array
            public bool In = true, Out;
            public string Modifiers = "";           // nointerpolation, centroid...

            /// <summary>Components of a float vector (float3 = 3), 0 for anything else.</summary>
            public int Floats
            {
                get
                {
                    var m = Regex.Match(Type, @"^(?:float|half|fixed|min16float|min10float|real)([1-4])?$");
                    return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value[0] - '0' : 1) : 0;
                }
            }

            public bool Is(string semantic) => string.Equals(Semantic, semantic, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(Semantic, semantic + "0", StringComparison.OrdinalIgnoreCase);
        }

        internal sealed class Function
        {
            public string Return = "", Name = "", Semantic = "";
            public List<Field> Parameters = new List<Field>();
        }

        private static readonly HashSet<string> InterpolationWords = new HashSet<string>
            { "nointerpolation", "centroid", "linear", "noperspective", "sample", "precise", "const", "uniform" };

        internal static string StripComments(string code) =>
            Regex.Replace(code, @"/\*.*?\*/|//[^\n]*", m => m.Value.StartsWith("/*") ? " " : "", RegexOptions.Singleline);

        /// <summary>The definition of <paramref name="name"/> (not a prototype, not a call), or null.</summary>
        internal static Function FindFunction(string code, string name)
        {
            Function found = null;
            foreach (Match m in Regex.Matches(code, @"(?<![\w.])([A-Za-z_]\w*)\s+" + Regex.Escape(name) + @"\s*\("))
            {
                if (m.Groups[1].Value == "return" || m.Groups[1].Value == "else") continue;
                int open = m.Index + m.Length - 1;
                int close = Match(code, open, '(', ')');
                if (close < 0) continue;
                int body = close + 1;
                var tail = Regex.Match(code.Substring(body, Math.Min(200, code.Length - body)), @"^\s*(?::\s*([A-Za-z_]\w*)\s*)?\{");
                if (!tail.Success) continue;
                found = new Function { Return = m.Groups[1].Value, Name = name, Semantic = tail.Groups[1].Value };
                foreach (string p in Split(code.Substring(open + 1, close - open - 1), ','))
                {
                    var f = ParseField(p);
                    if (f != null) found.Parameters.Add(f);
                }
            }
            return found;
        }

        /// <summary>The members of struct <paramref name="name"/>, or null when there is no such struct.</summary>
        internal static List<Field> FindStruct(string code, string name)
        {
            var m = Regex.Match(code, @"\bstruct\s+" + Regex.Escape(name) + @"\s*\{");
            if (!m.Success) return null;
            int open = m.Index + m.Length - 1, close = Match(code, open, '{', '}');
            if (close < 0) return null;
            var fields = new List<Field>();
            foreach (string line in Split(code.Substring(open + 1, close - open - 1), ';'))
            {
                // "float a : X, b : Y" declares two
                var parts = Split(line, ',');
                Field first = null;
                foreach (string part in parts)
                {
                    var f = first == null ? ParseField(part) : ParseField(first.Modifiers + " " + first.Type + " " + part);
                    if (f == null) continue;
                    first = first ?? f;
                    fields.Add(f);
                }
            }
            return fields;
        }

        private static Field ParseField(string text)
        {
            text = text.Trim();
            if (text.Length == 0 || text == "void") return null;
            int eq = text.IndexOf('=');                       // a default value
            if (eq >= 0) text = text.Substring(0, eq).Trim();
            var f = new Field();
            int colon = text.IndexOf(':');
            if (colon >= 0) { f.Semantic = text.Substring(colon + 1).Trim(); text = text.Substring(0, colon).Trim(); }
            var array = Regex.Match(text, @"\[\s*(\w+)\s*\]\s*$");
            if (array.Success)
            {
                f.Array = int.TryParse(array.Groups[1].Value, out int n) ? n : -1;
                text = text.Substring(0, array.Index).Trim();
            }
            var words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).ToList();
            var kept = new List<string>();
            while (words.Count > 2 || (words.Count > 0 && (IsDirection(words[0]) || InterpolationWords.Contains(words[0]))))
            {
                string w = words[0];
                if (w == "in") { }
                else if (w == "out") { f.In = false; f.Out = true; }
                else if (w == "inout") f.Out = true;
                else if (InterpolationWords.Contains(w)) kept.Add(w);
                else break;
                words.RemoveAt(0);
            }
            if (words.Count < 2) return null;
            f.Modifiers = string.Join(" ", kept);
            f.Type = string.Join(" ", words.Take(words.Count - 1));
            f.Name = words[words.Count - 1];
            return Regex.IsMatch(f.Name, @"^[A-Za-z_]\w*$") ? f : null;
        }

        private static bool IsDirection(string w) => w == "in" || w == "out" || w == "inout";

        private static int Match(string s, int open, char a, char b)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == a) depth++;
                else if (s[i] == b && --depth == 0) return i;
            }
            return -1;
        }

        private static List<string> Split(string s, char by)
        {
            var parts = new List<string>();
            var cur = new StringBuilder();
            int depth = 0;
            foreach (char c in s)
            {
                if (c == '(' || c == '[' || c == '{' || c == '<') depth++;
                else if (c == ')' || c == ']' || c == '}' || c == '>') depth--;
                if (c == by && depth == 0) { parts.Add(cur.ToString()); cur.Clear(); }
                else cur.Append(c);
            }
            if (cur.ToString().Trim().Length > 0) parts.Add(cur.ToString());
            return parts;
        }
    }
}
#endif
