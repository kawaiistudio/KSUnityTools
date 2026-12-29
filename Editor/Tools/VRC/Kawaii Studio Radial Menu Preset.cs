using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Control = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control;
using ControlType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType;
using MenuParameter = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.Parameter;
using ExpressionParameter = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.Parameter;
using ValueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType;

namespace KawaiiStudio.RadialMenu
{
    /// <summary>
    /// A whole menu in one file, to put on another avatar: pages, buttons, parameters, and the objects each toggle shows or hides.
    /// Plain JSON, so it survives an update of the package and can be sent to somebody.
    ///
    /// Loading a preset never touches what the avatar already has: a parameter it knows keeps its type and its start value, a
    /// toggle its animator already plays is left alone, and the old menu file stays in the project.
    /// </summary>
    [Serializable]
    public sealed class RadialMenuPreset
    {
        public const string Extension = "ksmenu.json";
        private const string Format = "ks-radial-menu/1";

        [Serializable] public sealed class FileRef { public string guid = "", path = "", name = ""; }
        [Serializable] public sealed class Switched { public string path; public bool shown; }
        [Serializable] public sealed class AxisLabel { public string name; public FileRef icon; }
        [Serializable] public sealed class Button
        {
            public string name; public int type; public string parameter; public float value; public string[] axes;
            public AxisLabel[] labels; public FileRef icon; public int page = -1; public FileRef sharedPage; public List<Switched> objects = new List<Switched>();
        }
        [Serializable] public sealed class Page { public string name; public List<Button> buttons = new List<Button>(); }
        [Serializable] public sealed class Param { public string name; public int type; public float start; public bool saved, synced; }

        public string format = Format, avatar = "";
        public List<Page> pages = new List<Page>();
        public List<Param> parameters = new List<Param>();

        private static string T(string key) => KawaiiStudioLocalization.T(key);
        private static string TF(string key, params object[] args) => string.Format(T(key), args);

        private static FileRef Ref(UnityEngine.Object file)
        {
            string path = file != null ? AssetDatabase.GetAssetPath(file) : null;
            return string.IsNullOrEmpty(path) ? new FileRef() : new FileRef { guid = AssetDatabase.AssetPathToGUID(path), path = path, name = file.name };
        }

        private static A Load<A>(FileRef file) where A : UnityEngine.Object
        {
            if (file == null || string.IsNullOrEmpty(file.guid)) return null;
            foreach (string path in new[] { AssetDatabase.GUIDToAssetPath(file.guid), file.path })
            {
                if (string.IsNullOrEmpty(path)) continue;
                A found = AssetDatabase.LoadAllAssetsAtPath(path).OfType<A>().OrderBy(a => a.name == file.name ? 0 : 1).FirstOrDefault();
                if (found != null) return found;
            }
            return null;
        }

        // ── save ─────────────────────────────────────────────────────────────────────────────────────────────────

        public static RadialMenuPreset FromAvatar(VRCAvatarDescriptor avatar)
        {
            var preset = new RadialMenuPreset { avatar = avatar.gameObject.name };
            // a menu that belongs to a package (GoGo Loco...) is pointed at, not copied
            List<VRCExpressionsMenu> pages = KawaiiMenuColorizerOps.CollectMenus(avatar.expressionsMenu).Where(m => m == avatar.expressionsMenu || !RadialMenuEngine.IsLocked(m)).ToList();
            var used = new HashSet<string>();
            foreach (VRCExpressionsMenu menu in pages)
            {
                var page = new Page { name = menu.name };
                foreach (Control c in menu.controls ?? new List<Control>())
                {
                    if (c == null) continue;
                    var b = new Button
                    {
                        name = c.name, type = (int)c.type, value = c.value, icon = Ref(c.icon), parameter = c.parameter != null ? c.parameter.name : "",
                        axes = (c.subParameters ?? new MenuParameter[0]).Select(p => p != null ? p.name : "").ToArray(),
                        labels = (c.labels ?? new Control.Label[0]).Select(l => new AxisLabel { name = l.name, icon = Ref(l.icon) }).ToArray(),
                        page = c.type == ControlType.SubMenu && c.subMenu != null ? pages.IndexOf(c.subMenu) : -1
                    };
                    b.sharedPage = b.page < 0 && c.type == ControlType.SubMenu ? Ref(c.subMenu) : new FileRef();
                    b.objects = ObjectsOf(avatar, c);
                    used.Add(b.parameter ?? "");
                    used.UnionWith(b.axes);
                    page.buttons.Add(b);
                }
                preset.pages.Add(page);
            }
            foreach (ExpressionParameter p in (avatar.expressionParameters != null ? avatar.expressionParameters.parameters : null) ?? new ExpressionParameter[0])
                if (p != null && !string.IsNullOrEmpty(p.name) && used.Contains(p.name))
                    preset.parameters.Add(new Param { name = p.name, type = (int)p.valueType, start = p.defaultValue, saved = p.saved, synced = RadialMenuEngine.IsSynced(p) });
            return preset;
        }

        private static List<Switched> ObjectsOf(VRCAvatarDescriptor avatar, Control c)
        {
            if (c.type != ControlType.Toggle && c.type != ControlType.Button) return new List<Switched>();
            RadialWiring wiring = RadialMenuEngine.Wiring(avatar, c);
            if (wiring.own != null) return wiring.own.Objects().Select(o => new Switched { path = o.Key, shown = o.Value }).ToList();
            return wiring.shown.Select(p => new Switched { path = p, shown = true }).ToList();
        }

        public void Write(string file) => File.WriteAllText(file, JsonUtility.ToJson(this, true));

        /// <summary>Reads a preset file; null when it is something else.</summary>
        public static RadialMenuPreset Read(string file)
        {
            try
            {
                var preset = JsonUtility.FromJson<RadialMenuPreset>(File.ReadAllText(file));
                bool valid = preset != null && preset.format == Format && preset.pages != null && preset.pages.Count > 0 && preset.parameters != null
                    && preset.pages.All(p => p != null && p.buttons != null && p.buttons.All(b => b != null));
                return valid ? preset : null;
            }
            catch (Exception) { return null; }
        }

        // ── load ─────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Puts the menu on the avatar: as its whole menu, or as one submenu of <paramref name="under"/>.
        /// </summary>
        public RadialResult Apply(VRCAvatarDescriptor avatar, VRCExpressionsMenu under)
        {
            if (under != null)
            {
                string full = RadialMenuEngine.CannotAdd(under);
                if (full != null) return RadialResult.Refused(full);
            }
            AnimatorController fx = RadialMenuEngine.FindFx(avatar, out string problem);
            if (problem != null) return RadialResult.Refused(problem);

            // everything that could refuse is checked before anything is written
            List<Param> added = parameters.Where(p => !string.IsNullOrEmpty(p.name) && RadialMenuEngine.FindParameter(avatar, p.name) == null).ToList();
            int need = added.Where(p => p.synced).Sum(p => RadialMenuEngine.Bits((ValueType)p.type)), free = RadialMenuEngine.MaxBits - RadialMenuEngine.UsedBits(avatar.expressionParameters);
            if (need > free) return RadialResult.Refused(TF("Not enough parameter memory: {0} bit(s) needed, {1} left out of {2}. Make a parameter local, or remove one.", need, Mathf.Max(0, free), RadialMenuEngine.MaxBits));
            string clash = parameters.Select(p => p.name).FirstOrDefault(n => RadialMenuEngine.FindParameter(avatar, n) != null && (int)RadialMenuEngine.FindParameter(avatar, n).valueType != parameters.First(p => p.name == n).type);
            if (clash != null) return RadialResult.Refused(TF("This avatar already has a parameter '{0}' of another type: rename it on one side first.", clash));
            if (avatar.expressionParameters != null && RadialMenuEngine.IsLocked(avatar.expressionParameters) && added.Count > 0)
                return RadialResult.Refused(RadialMenuEngine.LockedText(avatar.expressionParameters));

            RadialMenuEngine.CreateFiles(avatar);
            foreach (Param p in added)
            {
                RadialResult r = RadialMenuEngine.AddParameter(avatar, p.name, (ValueType)p.type, p.start, p.saved, p.synced);
                if (!r.ok) return r;
            }

            string folder = RadialMenuEngine.FolderOf(avatar);
            var files = new List<VRCExpressionsMenu>();
            foreach (Page page in pages)
            {
                var menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                AssetDatabase.CreateAsset(menu, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + KawaiiStudioPaths.SafeName(page.name) + ".asset"));
                files.Add(menu);
            }

            var lost = new List<string>();
            var links = new List<KeyValuePair<Control, Button>>();
            for (int i = 0; i < pages.Count; i++)
            {
                files[i].controls = new List<Control>();
                foreach (Button b in pages[i].buttons.Take(RadialMenuEngine.MaxControls))
                {
                    var c = new Control
                    {
                        name = b.name, type = (ControlType)b.type, value = b.value, icon = Load<Texture2D>(b.icon), parameter = new MenuParameter { name = b.parameter ?? "" },
                        subParameters = (b.axes ?? new string[0]).Select(a => new MenuParameter { name = a ?? "" }).ToArray(),
                        labels = (b.labels ?? new AxisLabel[0]).Select(l => new Control.Label { name = l.name, icon = Load<Texture2D>(l.icon) }).ToArray(),
                        subMenu = b.page >= 0 && b.page < files.Count ? files[b.page] : Load<VRCExpressionsMenu>(b.sharedPage)
                    };
                    RadialMenuEngine.Shape(c);
                    files[i].controls.Add(c);
                    if (b.objects != null && b.objects.Count > 0 && !string.IsNullOrEmpty(b.parameter)) links.Add(new KeyValuePair<Control, Button>(c, b));
                }
                EditorUtility.SetDirty(files[i]);
            }

            if (under == null)
            {
                Undo.RecordObject(avatar, "Load a menu preset");
                avatar.expressionsMenu = files[0];
                EditorUtility.SetDirty(avatar);
                PrefabUtility.RecordPrefabInstancePropertyModifications(avatar);
            }
            else RadialMenuEngine.AddSubmenu(avatar, under, string.IsNullOrEmpty(this.avatar) ? pages[0].name : this.avatar, files[0], out _);

            int made = 0;
            var driven = new HashSet<string>(links.Select(l => l.Value.parameter).Distinct().Where(p => fx != null && Driven(avatar, p)));
            foreach (KeyValuePair<Control, Button> link in links)
            {
                if (driven.Contains(link.Value.parameter)) continue;   // the avatar's own animator already plays it
                bool any = false;
                foreach (Switched o in link.Value.objects)
                {
                    Transform t = Find(avatar.transform, o.path);
                    if (t == null) { if (!lost.Contains(o.path)) lost.Add(o.path); continue; }
                    any |= RadialMenuEngine.LinkObject(avatar, link.Key, t.gameObject, o.shown).ok;
                }
                if (any) made++;
            }
            string message = TF("Menu loaded: {0} page(s), {1} new parameter(s), {2} toggle(s) connected.", pages.Count, added.Count, made);
            if (lost.Count > 0) message += " " + TF("Not on this avatar: {0}.", string.Join(", ", lost.Take(4).Select(LastName)) + (lost.Count > 4 ? "..." : ""));
            return RadialResult.Done(message);
        }

        private static bool Driven(VRCAvatarDescriptor avatar, string parameter)
        {
            RadialWiring w = RadialMenuEngine.Wiring(avatar, new Control { type = ControlType.Toggle, parameter = new MenuParameter { name = parameter }, value = 1f });
            return w.others.Count > 0 || w.own != null;
        }

        private static string LastName(string path) => path.Substring(path.LastIndexOf('/') + 1);

        /// <summary>The object at this path, or the only one of the avatar with that name whose parents match best.</summary>
        private static Transform Find(Transform avatar, string path)
        {
            Transform exact = avatar.Find(path);
            if (exact != null || string.IsNullOrEmpty(path)) return exact;
            string[] wanted = path.Split('/');
            int best = 0;
            var found = new List<Transform>();
            foreach (Transform t in avatar.GetComponentsInChildren<Transform>(true))
            {
                int same = 0;
                for (Transform up = t; up != null && up != avatar && same < wanted.Length && string.Equals(up.name.Trim(), wanted[wanted.Length - 1 - same].Trim(), StringComparison.OrdinalIgnoreCase); up = up.parent) same++;
                if (same == 0 || same < best) continue;
                if (same > best) { best = same; found.Clear(); }
                found.Add(t);
            }
            return found.Count == 1 ? found[0] : null;
        }
    }
}
