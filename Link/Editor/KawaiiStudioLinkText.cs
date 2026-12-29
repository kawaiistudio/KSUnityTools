// The words of the Link windows, in the language of Kawaii Studio. The Link package does not reference KS Unity Tools:
// its language files are reached by reflection, and without them (a world project with the Link alone) the English
// sentence, which is the key, is shown. Main thread only: the socket thread of KawaiiStudioLink keeps its messages in
// English and the window translates them when it draws.
using System;
using System.Reflection;

namespace KawaiiStudio
{
    internal static class KawaiiStudioLinkText
    {
        private static Func<string, string> _say;
        private static bool _looked;

        /// <summary>The English sentence in the chosen language.</summary>
        internal static string T(string english)
        {
            if (!_looked)
            {
                _looked = true;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    MethodInfo m = a.GetType("KawaiiStudio.KawaiiStudioLocalization", false)?.GetMethod("T",
                        BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                    if (m == null) continue;
                    _say = (Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), m);
                    break;
                }
            }
            return _say == null || string.IsNullOrEmpty(english) ? english : _say(english);
        }

        /// <summary>The same for a sentence with values: {0}, {1}...</summary>
        internal static string TF(string english, params object[] values) => string.Format(T(english), values);

        /// <summary>A reason the Link wrote in English, "what happened: the detail" included.</summary>
        internal static string Reason(string english)
        {
            string whole = T(english);
            int colon = string.IsNullOrEmpty(english) ? -1 : english.IndexOf(": ", StringComparison.Ordinal);
            if (whole != english || colon < 0) return whole;
            string head = english.Substring(0, colon) + ": {0}", said = T(head);
            return said == head ? english : string.Format(said, T(english.Substring(colon + 2)));
        }
    }
}
