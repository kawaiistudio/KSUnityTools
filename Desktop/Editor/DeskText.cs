using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace KawaiiStudio.Desktop
{
    /// <summary>What the desktop avatar's windows say, in the language of Kawaii Studio. The English sentence is the key; one that has no
    /// translation is shown in English. "DESKTOP AVATAR" is the name of the switch: the app calls it that in every language.</summary>
    internal static class DeskText
    {
        internal static string T(string english) { return KawaiiStudioLocalization.T(english); }
        /// <summary>The same for a sentence with values: {0}, {1}...</summary>
        internal static string F(string english, params object[] values) { return string.Format(T(english), values); }
        /// <summary>What the app answers, in English, with the avatar's name in it.</summary>
        static readonly string[] Told = { "{0}: the new version is on your desktop.", "{0} is on your desktop.", "{0} is in your avatars, but it could not be put on the desktop: {1}" };
        /// <summary>What the app or the Link says, in this language. They write English, "what happened: the detail" included.</summary>
        internal static string Reason(string said)
        {
            if (string.IsNullOrEmpty(said)) return ""; string whole = T(said); if (whole != said) return whole;
            foreach (var s in Told) { var m = Regex.Match(said, "^" + Regex.Escape(s).Replace(@"\{0}", "(.+?)").Replace(@"\{1}", "(.+)") + "$", RegexOptions.Singleline); if (m.Success) return string.Format(T(s), m.Groups.Cast<Group>().Skip(1).Select(g => (object)g.Value).ToArray()); }
            int at = said.IndexOf(": ", StringComparison.Ordinal); if (at < 0) return said;
            string head = said.Substring(0, at) + ": {0}", known = T(head); return known == head ? said : string.Format(known, T(said.Substring(at + 2)));
        }
        internal static string Capital(string s) { return s.Length > 0 && char.IsLower(s[0]) ? char.ToUpper(s[0]) + s.Substring(1) : s; }
        internal static string List(IEnumerable<string> names, int most) { var l = names.ToList(); return string.Join(", ", l.Take(most)) + (l.Count > most ? "..." : ""); }
        /// <summary>Sentences one after the other: Japanese and Chinese put no space between them.</summary>
        internal static string Say(params string[] sentences) { string s = ""; foreach (var x in sentences) if (!string.IsNullOrEmpty(x)) s += (s.Length == 0 || s.EndsWith("\u3002", StringComparison.Ordinal) ? "" : " ") + x; return s; }
        /// <summary>A button as wide as its word needs in this language, never narrower than least.</summary>
        internal static GUILayoutOption Fit(string word, float least) { return GUILayout.Width(Mathf.Max(least, Mathf.Ceil(KawaiiStudioGUI.ButtonStyle.CalcSize(new GUIContent(word)).x) + 14f)); }
    }
}
