#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// KS Anti-Rip keeps its own numbers in the eighth UV channel (TEXCOORD7) and leaves alone a shader whose vertices read
    /// it. lilToon names that channel in a file all its shaders share, for its ID mask and its own encryption. On a
    /// protected avatar the copy gets its own files, where the channel is not named any more: what KS Anti-Rip does itself
    /// when it copies a lilToon shader. The author's files are not touched.
    /// </summary>
    internal static class KSSeventh
    {
        private static readonly Regex IncludeLine = new Regex("^([ \\t]*#[ \\t]*include[ \\t]*\")((?:Packages|Assets)/[^\"\\n]+)/([^/\"\\n]+)\"", RegexOptions.Multiline);
        private static readonly Regex Struct = new Regex(@"struct\s+\w+\s*\{[^{}]*\}");
        private static readonly Regex Field = new Regex(@"^[ \t]*\w+[ \t]+\w+[ \t]*:[ \t]*TEXCOORD7[ \t]*;[^\n]*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        private static readonly Regex Switch = new Regex(@"^([ \t]*)#[ \t]*define[ \t]+LIL_APP_TEXCOORD7\b", RegexOptions.Multiline);
        private static readonly Regex Position = new Regex(@":\s*POSITION\b", RegexOptions.IgnoreCase);

        /// <summary>
        /// What the upload says about a lilToon material. KS Anti-Rip reads lilToon in a way of its own; one that does not know
        /// these copies yet takes them for any other shader, and that way leaves most of lilToon's textures as they are.
        /// </summary>
        internal static string Cost(UnityEngine.Shader shader) => AssetDatabase.GetAssetPath(shader).IndexOf("liltoon", StringComparison.OrdinalIgnoreCase) < 0 || !OlderAntiRip() ? null :
            "this version of the Kawaii Studio app closes its mesh, but leaves most of its textures readable while the effect is on, the main one included. Update the app, or switch the effect off on this material";

        /// <summary>Whether the KS Anti-Rip loaded in this editor (none before the first upload) is from before it knew these copies.</summary>
        private static bool OlderAntiRip() => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("KawaiiStudio.VRC.AntiRip.KSAntiRipLilToon", false)).Any(t => t != null && t.GetMethod("IsTouchCopy") == null);

        /// <summary>The same code without the eighth channel among its vertex inputs. The caller checks that it compiles.</summary>
        internal static string Free(string code)
        {
            code = Text(code);
            var folders = new Dictionary<string, string>();
            return IncludeLine.Replace(code, m =>
            {
                string folder = m.Groups[2].Value;
                if (folder.StartsWith(KSShaderPatcher.Folder, StringComparison.Ordinal)) return m.Value;
                if (!folders.TryGetValue(folder, out string copy)) copy = folders[folder] = Copy(folder);
                return copy == null ? m.Value : m.Groups[1].Value + copy + "/" + m.Groups[3].Value + "\"";
            });
        }

        private static string Text(string text)
        {
            string freed = Struct.Replace(text, s => Position.IsMatch(s.Value) ? Field.Replace(s.Value, "") : s.Value);
            return freed == text ? text : Switch.Replace(freed, "$1//#define LIL_APP_TEXCOORD7");
        }

        /// <summary>A copy of the folder where that channel is free, or null when none of its files names it.</summary>
        private static string Copy(string folder)
        {
            string from = FileUtil.GetPhysicalPath(folder);
            if (string.IsNullOrEmpty(from) || !Directory.Exists(from)) return null;
            var files = Directory.GetFiles(from).Where(f => f.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cginc", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal).ToDictionary(Path.GetFileName, File.ReadAllText);
            var freed = files.ToDictionary(f => f.Key, f => Text(f.Value));
            if (files.All(f => freed[f.Key] == f.Value)) return null;

            string id;
            using (var sha = SHA256.Create())
                id = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", freed.Select(f => f.Key + "\n" + f.Value)))).Take(8).Select(b => b.ToString("x2")));
            string copy = KSShaderPatcher.Folder + "/Code " + id;
            string to = KawaiiStudioPaths.ToAbsolute(copy);
            if (Directory.Exists(to) && freed.Keys.All(f => File.Exists(Path.Combine(to, f)))) return copy;
            KawaiiStudioPaths.EnsureFolder(copy);
            foreach (var f in freed) File.WriteAllText(Path.Combine(to, f.Key), f.Value, new UTF8Encoding(false));
            // the author's terms stay with the copy
            foreach (string name in new[] { "LICENSE", "LICENSE.md", "LICENSE.txt" })
                for (var d = new DirectoryInfo(from); d != null && d.Parent != null; d = d.Parent)
                {
                    string l = Path.Combine(d.FullName, name);
                    if (File.Exists(l)) { File.Copy(l, Path.Combine(to, "LICENSE.txt"), true); break; }
                    if (File.Exists(Path.Combine(d.FullName, "package.json"))) break;
                }
            AssetDatabase.ImportAsset(copy, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
            return copy;
        }
    }
}
#endif
