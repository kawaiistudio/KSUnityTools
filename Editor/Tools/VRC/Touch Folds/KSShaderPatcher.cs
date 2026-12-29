#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace KawaiiStudio.VRC.TouchFolds
{
    /// <summary>Which UV channels of a mesh carry the tool's 8 numbers per vertex.</summary>
    internal sealed class KSChannels
    {
        // slot 0..7 -> channel (0..7) and component (0..3)
        public readonly int[] Channel = new int[8], Component = new int[8];
        /// <summary>The avatar is closed by KS Anti-Rip: its copies leave the eighth channel to it.</summary>
        public bool Protected;
        public string Key => string.Join("", Enumerable.Range(0, 8).Select(i => Channel[i] + "xyzw".Substring(Component[i], 1))) + (Protected ? "p" : "");
        public IEnumerable<int> Used => Channel.Distinct();

        /// <summary>
        /// Channels the mesh leaves empty. One the shader already reads can be shared (HLSL lets two inputs have the same
        /// semantic when they have the same type), and the shader then gets the zeros it was getting before.
        /// The eighth comes last, and never on a protected avatar: KS Anti-Rip keeps its own numbers there.
        /// </summary>
        internal static KSChannels Pick(Mesh mesh, IEnumerable<Dictionary<int, string>> shaderInputs, bool isProtected = false)
        {
            var inputs = shaderInputs.ToList();
            var room = new List<(int channel, int size, bool shared)>();
            for (int c = isProtected ? 6 : 7; c >= 1; c--)
            {
                if (mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0 + c)) continue;
                int size = 4;
                bool shared = false;
                foreach (var map in inputs)
                    if (map.TryGetValue(c, out string type)) { shared = true; size = Mathf.Min(size, new KSHlsl.Field { Type = type }.Floats); }
                if (size > 0) room.Add((c, size, shared));
            }
            var result = new KSChannels { Protected = isProtected };
            int slot = 0;
            foreach (var r in room.OrderBy(r => r.shared).ThenByDescending(r => r.size).ThenBy(r => r.channel == 7).ThenByDescending(r => r.channel))
                for (int k = 0; k < r.size && slot < 8; k++, slot++) { result.Channel[slot] = r.channel; result.Component[slot] = k; }
            return slot == 8 ? result : null;
        }
    }

    internal enum KSPatchLevel { None, Shape, Full }

    internal sealed class KSPatch
    {
        public Shader Original, Patched;
        public KSPatchLevel Level;
        public string Source = "", Problem = "";
        public readonly List<string> Notes = new List<string>();
        public readonly List<string> Passes = new List<string>();
    }

    /// <summary>
    /// Makes a copy of a shader with Touch and Folds in it. The author's code is kept as it is: only the two entry points of
    /// each pass are wrapped, by new ones that move the vertex before it, bend the normal it lights with, and colour what
    /// it returns. Each pass is compiled with the keywords the avatar uses, and steps down to less when it refuses.
    /// </summary>
    internal static class KSShaderPatcher
    {
        internal const string Folder = "Assets/Kawaii Studio/Generated/Touch & Folds";
        internal const string NamePrefix = "Hidden/KS Touch & Folds/";
        private const ShaderCompilerPlatform Platform = ShaderCompilerPlatform.D3D;
        private const BuildTarget Target = BuildTarget.StandaloneWindows64;

        internal static string IncludePath => KawaiiStudioPaths.PackageRoot + "/Editor/Tools/VRC/Touch Folds/KSTouchFolds.cginc";

        private static readonly Dictionary<Shader, KSShaderLab.ShaderInfo> Infos = new Dictionary<Shader, KSShaderLab.ShaderInfo>();

        internal static void ClearCache() => Infos.Clear();

        /// <summary>Told while shaders are made, which takes minutes for the big ones: which it is, and how far it all is, 0 to 1.</summary>
        internal static Action<Shader, float> Progress;
        /// <summary>The shader being made is this one of so many.</summary>
        internal static int Index, Count = 1;
        private static void Step(Shader shader, float within) => Progress?.Invoke(shader, (Index + within) / Math.Max(Index + 1, Count));

        // What a copy depends on besides the shader: this code. A new version of the tool that changes nothing here keeps the copies there are.
        private static string _rules;
        private static string Rules
        {
            get
            {
                if (_rules != null) return _rules;
                var sb = new StringBuilder();
                foreach (string name in new[] { "KSShaderPatcher.cs", "KSShaderLab.cs", "KSHlsl.cs", "KSSeventh.cs" })
                {
                    string file = FileUtil.GetPhysicalPath(KawaiiStudioPaths.PackageRoot + "/Editor/Tools/VRC/Touch Folds/" + name);
                    if (!File.Exists(file)) return _rules = KawaiiStudioVersion.Current;
                    sb.Append(File.ReadAllText(file).Replace("\r\n", "\n"));
                }
                return _rules = sb.ToString();
            }
        }

        internal static KSShaderLab.ShaderInfo Info(Shader shader)
        {
            if (Infos.TryGetValue(shader, out var info)) return info;
            return Infos[shader] = Timed("read", () => KSShaderLab.Read(shader));
        }

        // ------------------------------------------------------------------ what to compile

        // The passes the built-in pipeline draws on an avatar in VRChat. The others (META, DEFERRED, URP...) are copied as they are.
        private static readonly HashSet<string> Drawn = new HashSet<string>
            { "", "ALWAYS", "FORWARDBASE", "FORWARDADD", "SHADOWCASTER", "VERTEX", "VERTEXLM", "VERTEXLMRGBM" };

        internal static readonly Dictionary<string, long> Times = new Dictionary<string, long>();
        private static T Timed<T>(string what, Func<T> f)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            try { return f(); }
            finally { Times.TryGetValue(what, out long t); Times[what] = t + w.ElapsedMilliseconds; }
        }

        // the other way to draw both eyes: the SDK uploads each shader for the two. It gives the vertex program one more output
        private const string Instanced = "STEREO_INSTANCING_ON";

        private static IEnumerable<string[]> Variants(string lightMode, IEnumerable<string[]> materials)
        {
            string[][] lights;
            switch (lightMode)
            {
                case "FORWARDBASE": lights = new[] { new[] { "DIRECTIONAL" }, new[] { "DIRECTIONAL", "SHADOWS_SCREEN", "LIGHTPROBE_SH", "VERTEXLIGHT_ON", "UNITY_SINGLE_PASS_STEREO" }, new[] { "DIRECTIONAL", "INSTANCING_ON" },
                    new[] { "DIRECTIONAL", "SHADOWS_SCREEN", "LIGHTPROBE_SH", "VERTEXLIGHT_ON", "FOG_LINEAR", Instanced } }; break;
                case "FORWARDADD": lights = new[] { new[] { "POINT" }, new[] { "SPOT", "SHADOWS_DEPTH" }, new[] { "DIRECTIONAL", "UNITY_SINGLE_PASS_STEREO" }, new[] { "POINT", "SHADOWS_CUBE" },
                    new[] { "SPOT", "SHADOWS_DEPTH", "FOG_LINEAR", Instanced } }; break;
                case "SHADOWCASTER": lights = new[] { new[] { "SHADOWS_DEPTH" }, new[] { "SHADOWS_CUBE" }, new[] { "SHADOWS_DEPTH", "INSTANCING_ON" },
                    new[] { "SHADOWS_DEPTH", Instanced }, new[] { "SHADOWS_CUBE", Instanced } }; break;
                default: lights = new[] { new string[0], new[] { "UNITY_SINGLE_PASS_STEREO" }, new[] { "INSTANCING_ON" }, new[] { "FOG_LINEAR", Instanced } }; break;
            }
            var seen = new HashSet<string>();
            foreach (var m in materials.DefaultIfEmpty(new string[0]))
                foreach (var l in lights)
                {
                    var all = l.Concat(m).Distinct().ToArray();
                    if (seen.Add(string.Join(" ", all))) yield return all;
                }
        }

        private static string Entry(string code, string stage)
        {
            var names = Regex.Matches(KSHlsl.StripComments(code), @"^[ \t]*#[ \t]*pragma[ \t]+" + stage + @"[ \t]+(\w+)", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            return names.Count == 1 ? names[0] : names.Count == 0 ? null : throw new InvalidOperationException("two " + stage + " programs in one pass");
        }

        /// <summary>One pass as the compiler sees it, for one set of keywords.</summary>
        private sealed class View
        {
            public string[] Keywords;
            public KSHlsl.Function Vert, Frag;
            public string VertCode, FragCode;
        }

        private sealed class Analysis
        {
            public string Vert, Frag;
            public bool Stages;                       // geometry or tessellation in between
            public List<View> Views = new List<View>();
            public string Problem;
        }

        private static readonly Dictionary<string, Analysis> Analyses = new Dictionary<string, Analysis>();

        private static Analysis Analyse(KSShaderLab.PassInfo pass, List<string[]> variants)
        {
            var a = new Analysis();
            try
            {
                string code = KSHlsl.StripComments(pass.Code);
                a.Vert = Entry(pass.Code, "vertex");
                a.Frag = Entry(pass.Code, "fragment");
                a.Stages = Regex.IsMatch(code, @"^[ \t]*#[ \t]*pragma[ \t]+(geometry|hull|domain)[ \t]+\w", RegexOptions.Multiline);
                if (a.Vert == null) { a.Problem = "no vertex program"; return a; }
                foreach (var kw in variants)
                {
                    var v = Timed("preprocess", () => pass.Data.PreprocessVariant(ShaderType.Vertex, kw, Platform, Target, true));
                    if (!v.Success || string.IsNullOrEmpty(v.PreprocessedCode)) continue;
                    var view = new View { Keywords = kw, VertCode = v.PreprocessedCode, Vert = KSHlsl.FindFunction(v.PreprocessedCode, a.Vert) };
                    if (view.Vert == null) continue;
                    if (a.Frag != null)
                    {
                        var f = Timed("preprocess", () => pass.Data.PreprocessVariant(ShaderType.Fragment, kw, Platform, Target, true));
                        if (f.Success && !string.IsNullOrEmpty(f.PreprocessedCode)) { view.FragCode = f.PreprocessedCode; view.Frag = KSHlsl.FindFunction(f.PreprocessedCode, a.Frag); }
                    }
                    a.Views.Add(view);
                }
                if (a.Views.Count == 0) a.Problem = "its vertex program could not be read";
            }
            catch (Exception e) { a.Problem = e.Message; }
            return a;
        }

        /// <summary>The TEXCOORD inputs the shader's vertex programs read, with their type.</summary>
        internal static Dictionary<int, string> Inputs(Shader shader, List<string[]> materials)
        {
            var map = new Dictionary<int, string>();
            foreach (var pass in Info(shader).Passes.Where(p => !p.Grab && Drawn.Contains(p.LightMode)))
                foreach (var view in Analyse(pass, Variants(pass.LightMode, materials).ToList()).Views)
                    foreach (var f in VertexInputs(view))
                    {
                        var m = Regex.Match(f.field.Semantic, @"^TEXCOORD([0-7])?$", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        int c = m.Groups[1].Success ? m.Groups[1].Value[0] - '0' : 0;
                        // two passes that read a channel with two types: the smaller is what fits both
                        if (!map.TryGetValue(c, out string t) || new KSHlsl.Field { Type = t }.Floats > f.field.Floats) map[c] = f.field.Type;
                    }
            return map;
        }

        /// <summary>Every value the vertex program takes, with the expression that names it inside the wrapper.</summary>
        private static List<(string path, KSHlsl.Field field)> VertexInputs(View view) => Flatten(view.Vert.Parameters.Where(p => p.In), view.VertCode);

        private static List<(string path, KSHlsl.Field field)> Flatten(IEnumerable<KSHlsl.Field> parameters, string code)
        {
            var list = new List<(string, KSHlsl.Field)>();
            void Add(string path, KSHlsl.Field f, int depth)
            {
                var members = f.Floats == 0 && f.Semantic.Length == 0 && depth < 4 ? KSHlsl.FindStruct(code, f.Type) : null;
                if (members == null) { list.Add((path, f)); return; }
                foreach (var m in members) Add(path + "." + m.Name, m, depth + 1);
            }
            foreach (var p in parameters) Add(p.Name, p, 0);
            return list;
        }

        // ------------------------------------------------------------------ the wrappers

        private static readonly Regex NormalName = new Regex(@"norm|nrm|^_?n$|^wn$|^nw$", RegexOptions.IgnoreCase);
        private static readonly Regex NotNormal = new Regex(@"map|uv|tex|view|light|_?os$|object|^onormal|normalos|normallocal|vs$", RegexOptions.IgnoreCase);
        private static readonly Regex FrameName = new Regex(@"tspace|ttow|tangenttoworld|tangentspace|ntb|tbn|t2w|tanspace|tspac", RegexOptions.IgnoreCase);
        private static readonly Regex WorldName = new Regex(@"^(world_?pos(ition)?|pos_?world|position_?world|position_?ws|wpos|pos_?ws|world_?position|wpos)$", RegexOptions.IgnoreCase);

        /// <summary>Lines that bend, in the pixel program's own input, whatever carries the world normal.</summary>
        private static List<string> NormalLines(List<(string path, KSHlsl.Field field)> members)
        {
            var lines = new List<string>();
            string Simple(string path) => path.Substring(path.LastIndexOf('.') + 1);
            foreach (var (path, f) in members)
            {
                if (!Regex.IsMatch(f.Semantic, @"^(TEXCOORD|NORMAL|COLOR|TANGENT|BINORMAL|[A-Z_]+)\d*$", RegexOptions.IgnoreCase) || f.Semantic.StartsWith("SV_", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Simple(path);
                bool frame = FrameName.IsMatch(name);
                if (f.Array == 0 && f.Floats >= 3 && NormalName.IsMatch(name) && !NotNormal.IsMatch(name))
                    lines.Add($"{{ float3 ksn = {path}.xyz; if (ksBendNormal(ksn, ksk.n.xyz)) {{ {path}.xyz = ksn; ksbent = 1.0; }} }}");
                else if (f.Array == 3 && f.Floats >= 3 && (frame || NormalName.IsMatch(name)))
                {
                    // either three axes one after the other, the normal last (Standard) or first (ntb), or the three rows
                    foreach (int k in new[] { 2, 0 })
                        lines.Add($"{{ float3 ksn = {path}[{k}].xyz; if (ksbent < 0.5 && ksBendNormal(ksn, ksk.n.xyz)) {{ {path}[{k}].xyz = ksn; ksbent = 1.0; }} }}");
                    lines.Add($"{{ float3 ksn = float3({path}[0].z, {path}[1].z, {path}[2].z); if (ksbent < 0.5 && ksBendNormal(ksn, ksk.n.xyz)) {{ {path}[0].z = ksn.x; {path}[1].z = ksn.y; {path}[2].z = ksn.z; ksbent = 1.0; }} }}");
                }
                else if (f.Array == 0 && f.Floats >= 3 && frame && name.EndsWith("0"))
                {
                    string stem = path.Substring(0, path.Length - 1);
                    if (!members.Any(m => m.path == stem + "1") || !members.Any(m => m.path == stem + "2")) continue;
                    lines.Add($"{{ float3 ksn = float3({stem}0.z, {stem}1.z, {stem}2.z); if (ksBendNormal(ksn, ksk.n.xyz)) {{ {stem}0.z = ksn.x; {stem}1.z = ksn.y; {stem}2.z = ksn.z; ksbent = 1.0; }} }}");
                    lines.Add($"{{ float3 ksn = {stem}2.xyz; if (ksbent < 0.5 && ksBendNormal(ksn, ksk.n.xyz)) {{ {stem}2.xyz = ksn; ksbent = 1.0; }} }}");
                }
                else if (f.Array == 0 && Regex.IsMatch(f.Type, "^(float|half|fixed)3x3$") && (frame || NormalName.IsMatch(name)))
                {
                    lines.Add($"{{ float3 ksn = {path}[2]; if (ksBendNormal(ksn, ksk.n.xyz)) {{ {path}[2] = ksn; ksbent = 1.0; }} }}");
                    lines.Add($"{{ float3 ksn = float3({path}[0].z, {path}[1].z, {path}[2].z); if (ksbent < 0.5 && ksBendNormal(ksn, ksk.n.xyz)) {{ {path}[0].z = ksn.x; {path}[1].z = ksn.y; {path}[2].z = ksn.z; ksbent = 1.0; }} }}");
                }
            }
            return lines;
        }

        private static string Parameter(KSHlsl.Field p) =>
            (p.Modifiers.Length > 0 ? p.Modifiers + " " : "") + (p.Out ? p.In ? "inout " : "out " : "") + p.Type + " " + p.Name +
            (p.Array > 0 ? "[" + p.Array + "]" : "") + (p.Semantic.Length > 0 ? " : " + p.Semantic : "");

        private static string Args(KSHlsl.Function f) => string.Join(", ", f.Parameters.Select(p => p.Name));

        // only what every variant has can be written once for all of them
        private static List<(string path, KSHlsl.Field field)> Common(IEnumerable<List<(string path, KSHlsl.Field field)>> all)
        {
            var sets = all.ToList();
            return sets[0].Where(m => sets.All(s => s.Any(o => o.path == m.path && o.field.Type == m.field.Type && o.field.Array == m.field.Array))).ToList();
        }

        private static string VertexWrapper(Analysis a, KSChannels channels, bool full, List<string> notes)
        {
            var first = a.Views[0].Vert;
            var inputs = Common(a.Views.Select(VertexInputs));
            var pos = inputs.FirstOrDefault(i => i.field.Is("POSITION"));
            var nor = inputs.FirstOrDefault(i => i.field.Is("NORMAL"));
            if (pos.path == null || pos.field.Floats < 3) throw new InvalidOperationException("its vertices do not come from the mesh");

            var sb = new StringBuilder();
            var extra = new List<string>();
            foreach (int c in channels.Used)
            {
                string type = a.Views.SelectMany(VertexInputs).Where(i => Regex.IsMatch(i.field.Semantic, "^TEXCOORD" + c + "$", RegexOptions.IgnoreCase)).Select(i => i.field.Type).FirstOrDefault() ?? "float4";
                extra.Add($"{type} ksT{c} : TEXCOORD{c}");
            }
            if (nor.path == null)
            {
                string type = a.Views.SelectMany(VertexInputs).Where(i => i.field.Is("NORMAL")).Select(i => i.field.Type).FirstOrDefault() ?? "float3";
                extra.Add(type + " ksN : NORMAL");
            }
            bool isVoid = first.Return == "void";
            string slot(int i) => "ksT" + channels.Channel[i] + "." + "xyzw"[channels.Component[i]];

            string ret = full && !isVoid ? "KsTfOut" : first.Return;
            if (full && !isVoid) sb.Append("struct KsTfOut { KsTfExtra x; ").Append(first.Return).Append(" o").Append(first.Semantic.Length > 0 ? " : " + first.Semantic : "").Append("; };\n");
            var pars = first.Parameters.Where(p => p.In).Select(Parameter).Concat(extra).ToList();
            if (full && isVoid) pars.Add("out KsTfExtra ksx");
            pars.AddRange(first.Parameters.Where(p => !p.In).Select(Parameter));
            sb.Append(ret).Append(" ks_tf_vert(").Append(string.Join(", ", pars)).Append(")").Append(!full && first.Semantic.Length > 0 ? " : " + first.Semantic : "").Append("\n{\n");

            // instanced copies: which one this is must be known before any matrix is read
            foreach (var p in first.Parameters.Where(p => p.In && p.Floats == 0))
                if (a.Views.Any(v => (KSHlsl.FindStruct(v.VertCode, p.Type) ?? new List<KSHlsl.Field>()).Any(m => m.Is("SV_InstanceID") && m.Name == "instanceID")))
                    sb.Append("#ifdef UNITY_SETUP_INSTANCE_ID\n    UNITY_SETUP_INSTANCE_ID(").Append(p.Name).Append(");\n#endif\n");

            sb.Append("    float3 ksp = ").Append(pos.path).Append(".xyz;\n");
            sb.Append("    float3 ksn = ").Append(nor.path != null ? nor.path + ".xyz" : "ksN.xyz").Append(";\n");
            sb.Append($"    KsVary ksk = ksVertex(ksp, ksn, float4({slot(0)}, {slot(1)}, {slot(2)}, {slot(3)}), float4({slot(4)}, {slot(5)}, {slot(6)}, {slot(7)}), {(full ? "false" : "true")});\n");
            sb.Append("    ").Append(pos.path).Append(".xyz = ksp;\n");
            if (nor.path != null && nor.field.Floats >= 3) sb.Append("    ").Append(nor.path).Append(".xyz = ksn;\n");
            // a channel the shader reads too was empty in this mesh: it goes on reading zeros
            foreach (var i in inputs)
                if (channels.Used.Any(c => Regex.IsMatch(i.field.Semantic, "^TEXCOORD" + c + "$", RegexOptions.IgnoreCase))) sb.Append("    ").Append(i.path).Append(" = 0;\n");

            string call = a.Vert + "(" + Args(first) + ")";
            if (!full) sb.Append(isVoid ? "    " : "    return ").Append(call).Append(";\n}\n");
            else if (isVoid) sb.Append("    ksx = ksPack(ksk);\n    ").Append(call).Append(";\n}\n");
            else sb.Append("    KsTfOut kso;\n    kso.x = ksPack(ksk);\n    kso.o = ").Append(call).Append(";\n    return kso;\n}\n");
            return sb.ToString();
        }

        private static string PixelWrapper(KSShaderLab.PassInfo pass, Analysis a, bool interpolated, List<string> notes)
        {
            var views = a.Views.Where(v => v.Frag != null).ToList();
            if (views.Count == 0) throw new InvalidOperationException("its pixel program could not be read");
            var f = views[0].Frag;
            var members = Common(views.Select(v => Flatten(v.Frag.Parameters.Where(p => p.In), v.FragCode)));
            bool add = pass.LightMode == "FORWARDADD";

            // where the colour comes out
            string colour = null;
            int floats = 0;
            var outs = f.Parameters.Where(p => p.Out).ToList();
            bool isVoid = f.Return == "void";
            if (!isVoid && new KSHlsl.Field { Type = f.Return }.Floats >= 3) { colour = "ksc.rgb"; floats = new KSHlsl.Field { Type = f.Return }.Floats; }
            else if (!isVoid)
            {
                var c = Common(views.Select(v => Flatten(new[] { new KSHlsl.Field { Type = f.Return, Name = "ksc" } }, v.FragCode))).FirstOrDefault(IsColour);
                if (c.path != null) { colour = c.path + ".rgb"; floats = c.field.Floats; }
            }
            else
            {
                var c = Common(views.Select(v => Flatten(v.Frag.Parameters.Where(p => p.Out), v.FragCode))).FirstOrDefault(IsColour);
                if (c.path != null) { colour = c.path + ".rgb"; floats = c.field.Floats; }
            }
            if (colour == null) throw new InvalidOperationException("it does not return a colour");

            var sb = new StringBuilder();
            sb.Append(f.Return).Append(" ks_tf_frag(");
            sb.Append(string.Join(", ", (interpolated ? new[] { "KsTfExtra ksx" } : new string[0]).Concat(f.Parameters.Select(Parameter)))).Append(")");
            if (f.Semantic.Length > 0) sb.Append(" : ").Append(f.Semantic);
            sb.Append("\n{\n");
            string call = (isVoid ? "    " : "    " + f.Return + " ksc = ") + a.Frag + "(" + Args(f) + ");\n";
            // where the colour already carries its own alpha, the light must too: under a sheer layer it would show twice
            string light = add ? "0.0" : floats >= 4 ? "lerp(1.0, saturate(" + colour.Substring(0, colour.Length - 4) + ".a), _KSTF_Premul)" : "1.0";
            if (interpolated)
            {
                var lines = NormalLines(members);
                if (lines.Count == 0) notes.Add("no normal to bend: the folds show in the shading only");
                sb.Append("    KsVary ksk = ksUnpack(ksx);\n    ksPixel(ksk);\n    float ksbent = 0.0;\n");
                foreach (string l in lines) sb.Append("    ").Append(l).Append('\n');
                sb.Append(call);
                sb.Append($"    {{ float3 ksrgb = {colour}; ksColour(ksrgb, ksk, ksbent, {light}); {colour} = ksrgb; }}\n");
            }
            else
            {
                var world = members.FirstOrDefault(m => m.field.Floats >= 3 && WorldName.IsMatch(m.path.Substring(m.path.LastIndexOf('.') + 1)));
                if (world.path == null) throw new InvalidOperationException("it does not say where its pixels are");
                sb.Append("    float3 ksw = ").Append(world.path).Append(".xyz;\n").Append(call);
                sb.Append($"    {{ float3 ksrgb = {colour}; ksGlowPixel(ksrgb, ksw, {light}); {colour} = ksrgb; }}\n");
            }
            if (!isVoid) sb.Append("    return ksc;\n");
            return sb.Append("}\n").ToString();
        }

        private static bool IsColour((string path, KSHlsl.Field field) m) => m.field.Floats >= 3 &&
            (m.field.Is("SV_Target") || m.field.Is("COLOR"));

        private static string Program(string code, string wrapper, string vert, string frag, bool includeFirst, bool target5)
        {
            string include = "#include \"" + IncludePath + "\"\n";
            string Swap(string c, string stage, string to) => to == null ? c :
                Regex.Replace(c, @"^([ \t]*#[ \t]*pragma[ \t]+" + stage + @"[ \t]+)\w+", "$1" + to, RegexOptions.Multiline);
            code = Swap(Swap(code, "vertex", vert), "fragment", frag);
            if (target5)
            {
                code = Regex.Replace(code, @"^[ \t]*#[ \t]*pragma[ \t]+target[ \t]+\S+[^\n]*\n", "", RegexOptions.Multiline);
                code = "#pragma target 5.0\n" + code;
            }
            return includeFirst ? AfterUnityIncludes(code, include) + "\n" + wrapper : code + "\n" + include + wrapper;
        }

        /// <summary>
        /// The ways to put the wrappers in, best first: (include at the top, shader model 5, code). Below model 5 a vertex has 16
        /// outputs, and ours are four of them: too many for some shaders, in some variants only. A shader for less than model 3
        /// keeps its own first, since Unity's code has a simpler branch there.
        /// </summary>
        private static IEnumerable<(bool first, bool five, string code)> Ways(string code)
        {
            bool modern = Regex.Matches(KSHlsl.StripComments(code), @"^[ \t]*#[ \t]*pragma[ \t]+target[ \t]+(\d)", RegexOptions.Multiline).Cast<Match>().Any(m => m.Groups[1].Value[0] >= '3');
            return new[] { (false, modern, code), (true, modern, code), (false, !modern, code), (true, !modern, code) };
        }

        private static string AfterUnityIncludes(string code, string include)
        {
            var m = Regex.Match(code, "^#include \"UnityShaderVariables.cginc\"[^\\n]*\\n", RegexOptions.Multiline);
            return m.Success ? code.Insert(m.Index + m.Length, include) : include + code;
        }

        // ------------------------------------------------------------------ trying a pass

        /// <summary>The first way of patching this pass that compiles with every set of keywords the original compiles with.</summary>
        private static string PatchPass(KSShaderLab.ShaderInfo info, KSShaderLab.PassInfo pass, List<string[]> materials, KSChannels channels,
            out KSPatchLevel level, out string note)
        {
            level = KSPatchLevel.None;
            note = "";
            var variants = Variants(pass.LightMode, materials).ToList();
            var a = Timed("analyse", () => Analyse(pass, variants));
            if (a.Problem != null) { note = a.Problem; return null; }
            bool colours = pass.LightMode != "SHADOWCASTER" && a.Frag != null;
            var refusals = new List<string>();

            foreach (int step in new[] { 2, 1, 0 })              // 2: everything, 1: glow without folds (extra stages), 0: shape only
            {
                if (step == 2 && (!colours || a.Stages)) continue;
                if (step == 1 && (!colours || !a.Stages)) continue;
                var notes = new List<string>();
                string wrapper;
                try { wrapper = Wrappers(pass, a, channels, step, notes); }
                catch (InvalidOperationException e) { refusals.Add(e.Message); continue; }

                string freed = channels.Protected ? KSSeventh.Free(pass.Code) : pass.Code;
                foreach (var (first, five, code) in new[] { freed, pass.Code }.Distinct().SelectMany(c => Ways(c)))
                {
                    string program = Program(code, wrapper, "ks_tf_vert", step > 0 ? "ks_tf_frag" : null, first, five);
                    string error = Compile(info, pass, program, a, step > 0);
                    if (error == null)
                    {
                        level = step == 2 || !colours ? KSPatchLevel.Full : KSPatchLevel.Shape;
                        if (colours && step == 1) notes.Add("touch and glow only: its geometry or tessellation stage does not carry the folds");
                        if (colours && step == 0) notes.Add("touch shape only (" + string.Join("; ", refusals.Distinct().Take(2)) + ")");
                        note = string.Join("; ", notes);
                        return program;
                    }
                    refusals.Add(error);
                }
            }
            note = string.Join("; ", refusals.Distinct().Take(2));
            return null;
        }

        /// <summary>
        /// The wrappers of a pass. Some programs change what they take and return with a keyword (a shadow pass does it for
        /// point lights): then there is one pair for each case, chosen by that keyword.
        /// </summary>
        private static string Wrappers(KSShaderLab.PassInfo pass, Analysis a, KSChannels channels, int step, List<string> notes)
        {
            string Of(Analysis part)
            {
                string w = VertexWrapper(part, channels, step == 2, notes);
                return step > 0 ? w + PixelWrapper(pass, part, step == 2, notes) : w;
            }
            string Shape(KSHlsl.Function f) => f == null ? "" : f.Return + ":" + f.Semantic + "(" + string.Join(",", f.Parameters.Select(Parameter)) + ")";
            string Case(View v) => Shape(v.Vert) + (step > 0 ? Shape(v.Frag) : "");
            int Cases(IEnumerable<View> views) => views.Select(Case).Distinct().Count();
            string Tree(List<View> views)
            {
                if (Cases(views) == 1) return Of(new Analysis { Vert = a.Vert, Frag = a.Frag, Stages = a.Stages, Views = views });
                // the keyword that tells the cases apart best, then the same on each side of it
                string key = views.SelectMany(v => v.Keywords).Distinct().Where(k => views.Any(v => !v.Keywords.Contains(k)))
                    .OrderBy(k => Cases(views.Where(v => v.Keywords.Contains(k))) + Cases(views.Where(v => !v.Keywords.Contains(k)))).FirstOrDefault();
                if (key == null) throw new InvalidOperationException("its programs change with the keywords in a way that cannot be followed");
                return "#if defined(" + key + ")\n" + Tree(views.Where(v => v.Keywords.Contains(key)).ToList()) +
                       "#else\n" + Tree(views.Where(v => !v.Keywords.Contains(key)).ToList()) + "#endif\n";
            }
            string all = Tree(a.Views);
            notes.RemoveAll(n => notes.IndexOf(n) != notes.LastIndexOf(n));
            return all;
        }

        /// <summary>Null when the program compiles wherever the original did, else the compiler's first complaint.</summary>
        private static string Compile(KSShaderLab.ShaderInfo info, KSShaderLab.PassInfo pass, string program, Analysis a, bool pixel)
        {
            string source = "Shader \"Hidden/KS Touch & Folds/Test\" {\nProperties {\n" + info.Properties + OwnProperties + "}\nSubShader {\nPass {\nHLSLPROGRAM\n" + program + "\nENDHLSL\n}\n}\n}\n";
            Shader test = null;
            try
            {
                test = Timed("create", () => ShaderUtil.CreateShaderAsset(source, false));
                var data = ShaderUtil.GetShaderData(test);
                if (data.SubshaderCount == 0 || data.GetSubshader(0).PassCount == 0) return FirstMessage(ShaderUtil.GetShaderMessages(test)) ?? "Unity could not read the copy";
                var p = data.GetSubshader(0).GetPass(0);
                foreach (var view in a.Views)
                    foreach (var stage in pixel ? new[] { ShaderType.Vertex, ShaderType.Fragment } : new[] { ShaderType.Vertex })
                    {
                        var c = Timed("compile " + stage, () => p.CompileVariant(stage, view.Keywords, Platform, Target));
                        if (!c.Success && Hiccup(c.Messages)) c = p.CompileVariant(stage, view.Keywords, Platform, Target);
                        if (c.Success) continue;
                        if (!pass.Data.CompileVariant(stage, view.Keywords, Platform, Target).Success) continue;      // it never worked
                        return FirstMessage(c.Messages) ?? "it does not compile (" + string.Join(" ", view.Keywords) + ")";
                    }
                return null;
            }
            finally { if (test != null) UnityEngine.Object.DestroyImmediate(test, true); }
        }

        /// <summary>Unity's compiler is a program of its own, which now and then stops and is started again: that says nothing
        /// about the shader.</summary>
        private static bool Hiccup(ShaderMessage[] messages) =>
            messages != null && messages.Any(m => m.message != null && m.message.IndexOf("communicating with the shader compiler", StringComparison.OrdinalIgnoreCase) >= 0);

        private static string FirstMessage(ShaderMessage[] messages)
        {
            if (messages == null) return null;
            foreach (var m in messages) if (m.severity == ShaderCompilerMessageSeverity.Error) return m.message + (string.IsNullOrEmpty(m.file) ? "" : " (" + Path.GetFileName(m.file) + ":" + m.line + ")");
            return null;
        }

        // ------------------------------------------------------------------ the whole shader

        internal const string OwnProperties = @"        [HideInInspector] _KSTF_Touch ("""", Float) = 0
        [HideInInspector] _KSTF_Depth ("""", Float) = 0.012
        [HideInInspector] _KSTF_Radius ("""", Float) = 0.03
        [HideInInspector] _KSTF_Bulge ("""", Float) = 0.12
        [HideInInspector] _KSTF_Elastic ("""", Float) = 0.5
        [HideInInspector] _KSTF_Finger ("""", Float) = 0.0085
        [HideInInspector] _KSTF_Palm ("""", Float) = 0.0175
        [HideInInspector] _KSTF_Own ("""", Vector) = (0.0175, 0.0175, 0.0085, 0)
        [HideInInspector] _KSTF_OwnFinger ("""", Vector) = (0, 1, 0, 0.04)
        [HideInInspector] _KSTF_RestScale ("""", Float) = 1
        [HideInInspector] _KSTF_Thick ("""", Float) = 0.08
        [HideInInspector] _KSTF_Lift ("""", Float) = 0
        [HideInInspector] _KSTF_Premul ("""", Float) = 0
        [HideInInspector] _KSTF_Glow ("""", Vector) = (0, 0, 0, 0)
        [HideInInspector] _KSTF_Tint ("""", Color) = (1, 1, 1, 0)
        [HideInInspector] _KSTF_GlowSize ("""", Float) = 1
        [HideInInspector] _KSTF_Fold ("""", Float) = 0
        [HideInInspector] _KSTF_FoldDensity ("""", Float) = 6
        [HideInInspector] _KSTF_FoldWidth ("""", Float) = 0.5
        [HideInInspector] _KSTF_FoldSpread ("""", Float) = 1.2
        [HideInInspector] _KSTF_FoldBreak ("""", Float) = 0.6
        [HideInInspector] _KSTF_FoldShade ("""", Float) = 0.35
        [HideInInspector] _KSTF_P0 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P1 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P2 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P3 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P4 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P5 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P6 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P7 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_PH ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_PC ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_P8 ("""", Vector) = (0, 0, 0, 1)
        [HideInInspector] _KSTF_A0 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A1 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A2 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A3 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A4 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A5 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A6 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A7 ("""", Vector) = (0, -1, 0, 0)
        [HideInInspector] _KSTF_A8 ("""", Vector) = (0, 1, 0, 0)
";

        /// <summary>
        /// The patched copy of a shader, saved in the project so an avatar can be uploaded with it. The same shader with the
        /// same keywords and channels gives the same file: it is only made once.
        /// </summary>
        internal static KSPatch Patch(Shader shader, List<string[]> materials, KSChannels channels)
        {
            var patch = new KSPatch { Original = shader };
            try
            {
                var info = Info(shader);
                string id = Hash(info, materials, channels);
                string path = Folder + "/" + id + ".shader";
                string report = Folder + "/" + id + ".txt";
                if (File.Exists(KawaiiStudioPaths.ToAbsolute(path)) && File.Exists(KawaiiStudioPaths.ToAbsolute(report)))
                {
                    var ready = AssetDatabase.LoadAssetAtPath<Shader>(path);
                    var lines = File.ReadAllLines(KawaiiStudioPaths.ToAbsolute(report));
                    if (ready != null && lines.Length > 0 && Enum.TryParse(lines[0], out KSPatchLevel l))
                    {
                        patch.Patched = ready; patch.Level = l; patch.Passes.AddRange(lines.Skip(1));
                        return patch;
                    }
                }

                var body = new StringBuilder();
                bool anyColour = false, allFull = true, any = false;
                // what VRChat never draws on an avatar (baking, other pipelines, lilToon's pass that is there for the editor) stays out
                var passes = info.Passes.Where(p => p.Grab || Drawn.Contains(p.LightMode)).ToList();
                foreach (var pass in passes)
                {
                    Step(shader, 0.75f * passes.IndexOf(pass) / passes.Count);
                    if (pass.Grab)
                    {
                        body.Append("GrabPass {\n").Append(pass.State).Append(pass.GrabTexture.Length > 0 ? "\"" + pass.GrabTexture + "\"\n" : "").Append("}\n");
                        continue;
                    }
                    string program = null, note = "";
                    var level = KSPatchLevel.None;
                    program = PatchPass(info, pass, materials, channels, out level, out note);
                    string label = pass.Name.Length > 0 ? pass.Name : pass.LightMode.Length > 0 ? pass.LightMode : "pass";
                    patch.Passes.Add(label + ": " + (level == KSPatchLevel.Full ? "OK" : level == KSPatchLevel.Shape ? "partly" : "NO") + (note.Length > 0 ? " - " + note : ""));
                    bool colour = pass.LightMode != "SHADOWCASTER";
                    if (level != KSPatchLevel.None) any = true;
                    if (colour && level == KSPatchLevel.Full) anyColour = true;
                    if (colour && level != KSPatchLevel.Full) allFull = false;
                    // a pass left behind would show the undented surface through the dent
                    if (level == KSPatchLevel.None && colour) throw new InvalidOperationException(label + ": " + note);
                    body.Append("Pass {\n").Append(pass.Name.Length > 0 ? "Name \"" + pass.Name + "\"\n" : "").Append(pass.State)
                        .Append("HLSLPROGRAM\n").Append(program ?? pass.Code).Append("\nENDHLSL\n}\n");
                }
                if (!any) throw new InvalidOperationException("nothing in it could be changed");

                var sb = new StringBuilder();
                sb.Append("// Made by KS Unity Tools (Touch & Folds) from \"").Append(shader.name).Append("\". It can be deleted: it is made again when needed.\n");
                sb.Append("Shader \"").Append(NamePrefix).Append(id).Append('/').Append(shader.name).Append("\" {\nProperties {\n").Append(info.Properties).Append(OwnProperties).Append("}\n");
                sb.Append("SubShader {\n").Append(info.Tags);
                if (info.Lod > 0) sb.Append("LOD ").Append(info.Lod).Append('\n');
                sb.Append(body).Append("}\n");
                if (info.Fallback.Length > 0) sb.Append("Fallback \"").Append(info.Fallback).Append("\"\n");
                sb.Append("}\n");
                patch.Source = sb.ToString();

                Step(shader, 0.75f);
                KawaiiStudioPaths.EnsureFolder(Folder);
                File.WriteAllText(KawaiiStudioPaths.ToAbsolute(path), patch.Source, new UTF8Encoding(false));
                Timed("import", () => { AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport); return 0; });
                patch.Patched = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (patch.Patched == null) throw new InvalidOperationException("Unity could not import the copy");
                if (Hiccup(ShaderUtil.GetShaderMessages(patch.Patched)))
                {
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    patch.Patched = AssetDatabase.LoadAssetAtPath<Shader>(path);
                }
                string message = FirstMessage(ShaderUtil.GetShaderMessages(patch.Patched));
                var differences = message != null ? new List<string> { message } : Timed("compare", () => KSShaderLab.Compare(info, passes, patch.Patched));
                if (differences.Count > 0)
                {
                    AssetDatabase.DeleteAsset(path);
                    patch.Patched = null;
                    throw new InvalidOperationException("the copy is not the same as the original (" + string.Join("; ", differences.Take(3)) + ")");
                }
                patch.Level = anyColour && allFull ? KSPatchLevel.Full : KSPatchLevel.Shape;
                File.WriteAllLines(KawaiiStudioPaths.ToAbsolute(report), new[] { patch.Level.ToString() }.Concat(patch.Passes));
            }
            catch (Exception e)
            {
                patch.Level = KSPatchLevel.None;
                patch.Problem = e is InvalidOperationException ? e.Message : e.GetType().Name + ": " + e.Message;
            }
            return patch;
        }

        private static string Hash(KSShaderLab.ShaderInfo info, List<string[]> materials, KSChannels channels)
        {
            var sb = new StringBuilder();
            sb.Append(Rules).Append(info.Shader.name).Append(channels.Key).Append(info.Properties).Append(info.Tags).Append(info.Fallback);
            foreach (var p in info.Passes) sb.Append(p.Name).Append(p.State).Append(p.Code);
            foreach (string m in materials.Select(m => string.Join(" ", m.OrderBy(k => k, StringComparer.Ordinal))).Distinct().OrderBy(k => k, StringComparer.Ordinal)) sb.Append(m).Append('|');
            string include = FileUtil.GetPhysicalPath(IncludePath);
            if (File.Exists(include)) sb.Append(File.ReadAllText(include));
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())).Take(8).Select(b => b.ToString("x2")));
        }
    }
}
#endif
