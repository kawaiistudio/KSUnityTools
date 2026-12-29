#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>
    /// Writes any shader back as ShaderLab, from what Unity itself parsed and not from the author's file. That is what makes
    /// the tool work on every shader: a pass borrowed with UsePass, a surface shader, a generated .lilcontainer or the
    /// built-in Standard (which has no file at all) all come out the same way, as a plain pass with its state and its code.
    /// </summary>
    internal static class KSShaderLab
    {
        internal sealed class PassInfo
        {
            public string Name = "";
            public string LightMode = "";
            public bool Grab;
            public string GrabTexture = "";
            public string State = "";                 // the ShaderLab lines, tags included
            public string Code = "";                  // the program, relative includes made absolute
            public ShaderData.Pass Data;              // to preprocess and compile the original
            public SerializedProperty Parsed;         // to check the copy against
        }

        internal sealed class ShaderInfo
        {
            public Shader Shader;
            public string Properties = "", Tags = "", Fallback = "";
            public int Lod;
            public List<PassInfo> Passes = new List<PassInfo>();
            public int SubShader;
        }

        private static readonly string[] BlendModes = { "Zero", "One", "DstColor", "SrcColor", "OneMinusDstColor", "SrcAlpha",
            "OneMinusSrcColor", "DstAlpha", "OneMinusDstAlpha", "SrcAlphaSaturate", "OneMinusSrcAlpha" };
        private static readonly string[] BlendOps = { "Add", "Sub", "RevSub", "Min", "Max" };
        private static readonly string[] Compares = { "Never", "Never", "Less", "Equal", "LEqual", "Greater", "NotEqual", "GEqual", "Always" };
        private static readonly string[] StencilOps = { "Keep", "Zero", "Replace", "IncrSat", "DecrSat", "Invert", "IncrWrap", "DecrWrap" };
        private static readonly string[] Culls = { "Off", "Front", "Back" };
        private static readonly string[] OnOff = { "Off", "On" };
        private static readonly string[] TrueFalse = { "False", "True" };

        /// <summary>Everything needed to write the shader again. Throws with a readable reason when it cannot be read.</summary>
        internal static ShaderInfo Read(Shader shader)
        {
            if (shader == null) throw new InvalidOperationException("no shader");
            var data = ShaderUtil.GetShaderData(shader);
            var so = new SerializedObject(shader);
            var form = so.FindProperty("m_ParsedForm");
            var subs = form?.FindPropertyRelative("m_SubShaders");
            if (data == null || subs == null || subs.arraySize == 0) throw new InvalidOperationException("Unity has no source for this shader");
            // only the version of the shader this PC (and VRChat on PC) really runs: the others would double the work
            int active = Mathf.Clamp(data.ActiveSubshaderIndex, 0, subs.arraySize - 1);
            var sub = subs.GetArrayElementAtIndex(active);

            var info = new ShaderInfo { Shader = shader, SubShader = active };
            info.Properties = WriteProperties(shader);
            info.Tags = WriteTags(sub.FindPropertyRelative("m_Tags.tags"), null);
            info.Lod = sub.FindPropertyRelative("m_LOD").intValue;
            info.Fallback = form.FindPropertyRelative("m_FallbackName").stringValue;
            var passes = sub.FindPropertyRelative("m_Passes");
            for (int i = 0; i < passes.arraySize; i++) info.Passes.Add(ReadPass(shader, active, i, passes.GetArrayElementAtIndex(i), 0));
            return info;
        }

        private static PassInfo ReadPass(Shader shader, int sub, int index, SerializedProperty pass, int depth)
        {
            int type = pass.FindPropertyRelative("m_Type").intValue;
            if (type == 1)                                                      // UsePass "Other shader/PASS NAME"
            {
                string use = pass.FindPropertyRelative("m_UseName").stringValue;
                int slash = use.LastIndexOf('/');
                var other = slash > 0 ? Shader.Find(use.Substring(0, slash)) : null;
                if (other == null || depth > 4) throw new InvalidOperationException("the pass it borrows is missing: " + use);
                string wanted = use.Substring(slash + 1);
                var subs = new SerializedObject(other).FindProperty("m_ParsedForm.m_SubShaders");
                int first = Mathf.Clamp(ShaderUtil.GetShaderData(other).ActiveSubshaderIndex, 0, subs.arraySize - 1);
                foreach (int s in new[] { first }.Concat(Enumerable.Range(0, subs.arraySize)))
                {
                    var list = subs.GetArrayElementAtIndex(s).FindPropertyRelative("m_Passes");
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var p = list.GetArrayElementAtIndex(i);
                        if (string.Equals(p.FindPropertyRelative("m_State.m_Name").stringValue, wanted, StringComparison.OrdinalIgnoreCase))
                            return ReadPass(other, s, i, p, depth + 1);
                    }
                }
                throw new InvalidOperationException("the pass it borrows is missing: " + use);
            }

            var info = new PassInfo { Parsed = pass };
            if (type == 2)
            {
                info.Grab = true;
                info.GrabTexture = pass.FindPropertyRelative("m_TextureName").stringValue;
                info.State = WriteTags(pass.FindPropertyRelative("m_Tags.tags"), null);
                return info;
            }
            var state = pass.FindPropertyRelative("m_State");
            info.Name = state.FindPropertyRelative("m_Name").stringValue;
            info.Data = ShaderUtil.GetShaderData(shader).GetSubshader(sub).GetPass(index);
            info.LightMode = (info.Data.FindTagValue(new ShaderTagId("LightMode")).name ?? "").ToUpperInvariant();
            info.State = WriteState(state);
            // Unity writes the switches of "#pragma dynamic_branch" at the top, and writes them again when the copy is read
            string code = info.Data.SourceCode ?? "";
            code = Regex.Replace(code, @"\bcbuffer UnityDynamicKeywords \{[^}]*\};", "");
            if (string.IsNullOrEmpty(code)) throw new InvalidOperationException("Unity has no source for its pass " + index);
            info.Code = CleanCode(code, AssetDatabase.GetAssetPath(shader));
            return info;
        }

        // ------------------------------------------------------------------ program text

        /// <summary>The program as Unity keeps it, without the lines it adds itself, its includes findable from another folder.</summary>
        private static string CleanCode(string code, string shaderPath)
        {
            code = code.Replace("\r\n", "\n");
            code = Regex.Replace(code, @"^[ \t]*#line\b[^\n]*\n(?:#ifdef DUMMY_PREPROCESSOR_TO_WORK_AROUND_HLSL_COMPILER_LINE_HANDLING\n#endif\n)?", "", RegexOptions.Multiline);
            code = Regex.Replace(code, @"^#define \w+_KEYWORD_DECLARED 1\n", "", RegexOptions.Multiline);
            string folder = shaderPath.StartsWith("Assets/") || shaderPath.StartsWith("Packages/") ? Path.GetDirectoryName(shaderPath).Replace('\\', '/') : null;
            if (folder == null) return code;
            return Regex.Replace(code, "(#\\s*include(?:_with_pragmas)?\\s+\")([^\"]+)\"", m =>
            {
                string path = m.Groups[2].Value.Replace('\\', '/');
                if (path.StartsWith("Assets/") || path.StartsWith("Packages/")) return m.Value;
                string full = Normalize(folder + "/" + path);
                string disk = FileUtil.GetPhysicalPath(full);
                return File.Exists(string.IsNullOrEmpty(disk) ? full : disk) ? m.Groups[1].Value + full + "\"" : m.Value;
            });
        }

        internal static string Normalize(string path)
        {
            var parts = new List<string>();
            foreach (string p in path.Split('/'))
            {
                if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else if (p != "." && p.Length > 0) parts.Add(p);
            }
            return string.Join("/", parts);
        }

        // ------------------------------------------------------------------ properties and tags

        private static string WriteProperties(Shader shader)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                var flags = shader.GetPropertyFlags(i);
                sb.Append("        ");
                foreach (ShaderPropertyFlags f in Enum.GetValues(typeof(ShaderPropertyFlags)))
                    if (f != ShaderPropertyFlags.None && (flags & f) == f) sb.Append('[').Append(f).Append("] ");
                sb.Append(name).Append(" (\"").Append(name).Append("\", ");
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color: sb.Append("Color) = ").Append(Vector(shader.GetPropertyDefaultVectorValue(i))); break;
                    case ShaderPropertyType.Vector: sb.Append("Vector) = ").Append(Vector(shader.GetPropertyDefaultVectorValue(i))); break;
                    case ShaderPropertyType.Range:
                        var r = shader.GetPropertyRangeLimits(i);
                        sb.Append("Range(").Append(Number(r.x)).Append(", ").Append(Number(r.y)).Append(")) = ").Append(Number(shader.GetPropertyDefaultFloatValue(i)));
                        break;
                    case ShaderPropertyType.Int: sb.Append("Integer) = ").Append(shader.GetPropertyDefaultIntValue(i).ToString(CultureInfo.InvariantCulture)); break;
                    case ShaderPropertyType.Texture:
                        sb.Append(Dimension(shader.GetPropertyTextureDimension(i))).Append(") = \"").Append(shader.GetPropertyTextureDefaultName(i)).Append("\" {}");
                        break;
                    default: sb.Append("Float) = ").Append(Number(shader.GetPropertyDefaultFloatValue(i))); break;
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string Dimension(TextureDimension d)
        {
            switch (d)
            {
                case TextureDimension.Tex3D: return "3D";
                case TextureDimension.Cube: return "Cube";
                case TextureDimension.Tex2DArray: return "2DArray";
                case TextureDimension.CubeArray: return "CubeArray";
                case TextureDimension.Any: return "Any";
                default: return "2D";
            }
        }

        private static string Number(float f) => f.ToString("R", CultureInfo.InvariantCulture).Replace("E", "e").Contains("e")
            ? ((decimal)f).ToString(CultureInfo.InvariantCulture) : f.ToString("R", CultureInfo.InvariantCulture);
        private static string Vector(Vector4 v) => $"({Number(v.x)}, {Number(v.y)}, {Number(v.z)}, {Number(v.w)})";

        private static string WriteTags(SerializedProperty tags, HashSet<string> skip)
        {
            if (tags == null || tags.arraySize == 0) return "";
            var sb = new StringBuilder("Tags { ");
            for (int i = 0; i < tags.arraySize; i++)
            {
                var t = tags.GetArrayElementAtIndex(i);
                string key = t.FindPropertyRelative("first").stringValue;
                if (skip != null && skip.Contains(key)) continue;
                sb.Append('"').Append(key).Append("\" = \"").Append(t.FindPropertyRelative("second").stringValue).Append("\" ");
            }
            return sb.Append("}\n").ToString();
        }

        // ------------------------------------------------------------------ render state

        private static string Value(SerializedProperty v, string[] names)
        {
            string prop = v.FindPropertyRelative("name").stringValue;
            if (!string.IsNullOrEmpty(prop) && prop != "<noninit>") return "[" + prop + "]";
            float f = v.FindPropertyRelative("val").floatValue;
            if (names == null) return Number(f);
            int i = Mathf.RoundToInt(f);
            if (i < 0 || i >= names.Length) throw new InvalidOperationException("an unknown render state (" + v.propertyPath + " = " + f + ")");
            return names[i];
        }

        private static string Mask(SerializedProperty v)
        {
            string prop = v.FindPropertyRelative("name").stringValue;
            if (!string.IsNullOrEmpty(prop) && prop != "<noninit>") return "[" + prop + "]";
            int m = Mathf.RoundToInt(v.FindPropertyRelative("val").floatValue);
            string s = ((m & 8) != 0 ? "R" : "") + ((m & 4) != 0 ? "G" : "") + ((m & 2) != 0 ? "B" : "") + ((m & 1) != 0 ? "A" : "");
            return s.Length == 0 ? "0" : s;
        }

        private static string WriteState(SerializedProperty st)
        {
            var sb = new StringBuilder();
            SerializedProperty P(string n) => st.FindPropertyRelative(n);
            sb.Append(WriteTags(P("m_Tags.tags"), null));
            if (P("m_LOD").intValue > 0) sb.Append("LOD ").Append(P("m_LOD").intValue).Append('\n');

            int targets = P("rtSeparateBlend").boolValue ? 8 : 1;
            for (int i = 0; i < targets; i++)
            {
                var b = P("rtBlend" + i);
                string rt = targets > 1 ? i + " " : "";
                string s = Value(b.FindPropertyRelative("srcBlend"), BlendModes), d = Value(b.FindPropertyRelative("destBlend"), BlendModes);
                string sa = Value(b.FindPropertyRelative("srcBlendAlpha"), BlendModes), da = Value(b.FindPropertyRelative("destBlendAlpha"), BlendModes);
                if (s != "One" || d != "Zero" || sa != "One" || da != "Zero") sb.Append($"Blend {rt}{s} {d}, {sa} {da}\n");
                string op = Value(b.FindPropertyRelative("blendOp"), BlendOps), opa = Value(b.FindPropertyRelative("blendOpAlpha"), BlendOps);
                if (op != "Add" || opa != "Add") sb.Append($"BlendOp {rt}{op}, {opa}\n");
                string mask = Mask(b.FindPropertyRelative("colMask"));
                if (mask != "RGBA") sb.Append("ColorMask ").Append(mask).Append(targets > 1 ? " " + i : "").Append('\n');
            }
            sb.Append("Cull ").Append(Value(P("culling"), Culls)).Append('\n');
            sb.Append("ZWrite ").Append(Value(P("zWrite"), OnOff)).Append('\n');
            sb.Append("ZTest ").Append(Value(P("zTest"), Compares)).Append('\n');
            if (Value(P("zClip"), TrueFalse) != "True") sb.Append("ZClip ").Append(Value(P("zClip"), TrueFalse)).Append('\n');
            if (Value(P("conservative"), TrueFalse) != "False") sb.Append("Conservative ").Append(Value(P("conservative"), TrueFalse)).Append('\n');
            if (Value(P("alphaToMask"), OnOff) != "Off") sb.Append("AlphaToMask ").Append(Value(P("alphaToMask"), OnOff)).Append('\n');
            string of = Value(P("offsetFactor"), null), ou = Value(P("offsetUnits"), null);
            if (of != "0" || ou != "0") sb.Append($"Offset {of}, {ou}\n");

            var stencil = new StringBuilder();
            void S(string label, string path, string[] names, string normal)
            {
                string v = Value(P(path), names);
                if (v != normal) stencil.Append("    ").Append(label).Append(' ').Append(v).Append('\n');
            }
            S("Ref", "stencilRef", null, "0");
            S("ReadMask", "stencilReadMask", null, "255");
            S("WriteMask", "stencilWriteMask", null, "255");
            foreach (var side in new[] { ("", "stencilOp"), ("Front", "stencilOpFront"), ("Back", "stencilOpBack") })
            {
                S("Comp" + side.Item1, side.Item2 + ".comp", Compares, "Always");
                S("Pass" + side.Item1, side.Item2 + ".pass", StencilOps, "Keep");
                S("Fail" + side.Item1, side.Item2 + ".fail", StencilOps, "Keep");
                S("ZFail" + side.Item1, side.Item2 + ".zFail", StencilOps, "Keep");
            }
            if (stencil.Length > 0) sb.Append("Stencil {\n").Append(stencil).Append("}\n");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ the check

        /// <summary>
        /// What differs between the original shader and its copy, besides the code: render states, tags, properties. Empty
        /// when they are the same. A copy that differs is never used.
        /// </summary>
        internal static List<string> Compare(ShaderInfo original, List<PassInfo> kept, Shader copy)
        {
            var diffs = new List<string>();
            var form = new SerializedObject(copy).FindProperty("m_ParsedForm");
            var passes = form.FindPropertyRelative("m_SubShaders").GetArrayElementAtIndex(0).FindPropertyRelative("m_Passes");
            if (passes.arraySize != kept.Count) { diffs.Add($"{passes.arraySize} passes instead of {kept.Count}"); return diffs; }
            for (int i = 0; i < passes.arraySize; i++)
            {
                var a = kept[i].Parsed;
                var b = passes.GetArrayElementAtIndex(i);
                if (kept[i].Grab)
                {
                    if (b.FindPropertyRelative("m_Type").intValue != 2 || b.FindPropertyRelative("m_TextureName").stringValue != kept[i].GrabTexture)
                        diffs.Add($"pass {i}: grab pass");
                    continue;
                }
                var va = Flatten(a.FindPropertyRelative("m_State"));
                var vb = Flatten(b.FindPropertyRelative("m_State"));
                // a pass takes the tags of the shader around it: one that was borrowed takes them from its new place (they say nothing there)
                var ta = va["tags"].Split(';'); var tb = vb["tags"].Split(';');
                var missing = ta.Where(t => t.Length > 0 && !tb.Contains(t)).ToList();
                var added = tb.Where(t => t.Length > 0 && !ta.Contains(t) && original.Tags.IndexOf(t.Substring(t.IndexOf('=') + 1), StringComparison.OrdinalIgnoreCase) < 0).ToList();
                foreach (string t in missing.Concat(added)) diffs.Add($"pass {i} tag {t}");
                va.Remove("tags");
                foreach (var kv in va)
                    if (!vb.TryGetValue(kv.Key, out string other) || other != kv.Value) diffs.Add($"pass {i} {kv.Key}: {kv.Value} -> {other}");
            }
            var shader = original.Shader;
            var byName = Enumerable.Range(0, copy.GetPropertyCount()).GroupBy(k => copy.GetPropertyName(k)).ToDictionary(g => g.Key, g => g.First());   // lilToon declares one twice
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string n = shader.GetPropertyName(i);
                if (shader.FindPropertyIndex(n) != i) continue;
                if (!byName.TryGetValue(n, out int j)) { diffs.Add("property " + n + " missing"); continue; }
                if (shader.GetPropertyType(i) != copy.GetPropertyType(j) || shader.GetPropertyFlags(i) != copy.GetPropertyFlags(j)) diffs.Add("property " + n + " type");
                else if (DefaultOf(shader, i) != DefaultOf(copy, j)) diffs.Add($"property {n}: {DefaultOf(shader, i)} -> {DefaultOf(copy, j)}");
            }
            return diffs;
        }

        private static string DefaultOf(Shader s, int i)
        {
            switch (s.GetPropertyType(i))
            {
                case ShaderPropertyType.Texture: return s.GetPropertyTextureDefaultName(i) + " " + s.GetPropertyTextureDimension(i);
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Vector: return s.GetPropertyDefaultVectorValue(i).ToString("R");
                case ShaderPropertyType.Int: return s.GetPropertyDefaultIntValue(i).ToString();
                default: return s.GetPropertyDefaultFloatValue(i).ToString("R");
            }
        }

        private static Dictionary<string, string> Flatten(SerializedProperty state)
        {
            var d = new Dictionary<string, string>();
            var it = state.Copy();
            var end = state.GetEndProperty();
            string root = state.propertyPath;
            var tags = new List<string>();
            bool enter = true;
            while (it.Next(enter) && !SerializedProperty.EqualContents(it, end))
            {
                enter = it.propertyType == SerializedPropertyType.Generic;
                string p = it.propertyPath.Substring(root.Length);
                if (p.Contains("gpuProgramID") || p.Contains(".fog") || p.Contains("m_Name")) continue;
                if (p.Contains("m_Tags"))
                {
                    if (p.EndsWith(".first") || p.EndsWith(".second")) tags.Add(it.stringValue);
                    continue;
                }
                switch (it.propertyType)
                {
                    case SerializedPropertyType.Float: d[p] = it.floatValue.ToString("R"); break;
                    case SerializedPropertyType.Integer: d[p] = it.intValue.ToString(); break;
                    case SerializedPropertyType.Boolean: d[p] = it.boolValue.ToString(); break;
                    case SerializedPropertyType.String: d[p] = it.stringValue; break;
                }
            }
            var pairs = new List<string>();
            for (int i = 0; i + 1 < tags.Count; i += 2) pairs.Add(tags[i].ToUpperInvariant() + "=" + tags[i + 1]);
            pairs.Sort(StringComparer.Ordinal);
            d["tags"] = string.Join(";", pairs);
            return d;
        }
    }
}
#endif
