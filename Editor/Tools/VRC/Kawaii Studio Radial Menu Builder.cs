using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KawaiiStudio.RadialMenu;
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

namespace KawaiiStudio
{
    /// <summary>
    /// Radial Menu Builder (window): the avatar's expressions menu as the wheel of the game. Drag an object onto it to get a working
    /// toggle, arrange pages and buttons, then try the menu on the avatar without entering Play mode.
    ///
    /// Created by WiLLi, developer at Kawaii Studio. The work on the avatar is done by RadialMenuEngine.
    /// </summary>
    public class KawaiiStudioRadialMenuWindow : EditorWindow
    {
        private const string TITLE = "Radial Menu Builder";
        private const float SideWidth = 336f;

        [SerializeField] private VRCAvatarDescriptor _avatar;
        [SerializeField] private List<VRCExpressionsMenu> _path = new List<VRCExpressionsMenu>();   // main menu .. page shown
        [SerializeField] private int _picked = -1;
        [SerializeField] private bool _more;

        private readonly RadialMenuWheel _wheel = new RadialMenuWheel();
        private readonly List<RadialSlice> _slices = new List<RadialSlice>();
        private readonly List<RadialWiring> _wirings = new List<RadialWiring>();
        private RadialMenuLiveTest _test;
        private int _puppet = -1;                  // the puppet open during a test
        private int _held = -1;                    // the button held down during a test
        private Vector2 _stick;

        private bool _stale = true;
        private long _stamp;
        private int _bits;
        private string _fxProblem;
        private string _message;
        private bool _messageOk;
        private int _newSlot = -1;                 // the parameter field that asks for a new name
        private string _newName = "";
        private Vector2 _scroll;
        private int _lastHover = -99;
        private bool _dropping;
        private Action _deferred;

        private static string T(string key) => KawaiiStudioLocalization.T(key);
        private static string TF(string key, params object[] args) => string.Format(T(key), args);
        private static string Loc(string key, string english) { string v = T(key); return v == key ? english : v; }

        private VRCExpressionsMenu Page => _path.Count > 0 ? _path[_path.Count - 1] : null;
        private List<Control> Controls => Page != null && Page.controls != null ? Page.controls : new List<Control>();
        private Control Picked => _picked >= 0 && _picked < Controls.Count ? Controls[_picked] : null;

        [MenuItem("Kawaii Studio/VRC/Radial Menu Builder")]
        public static void ShowWindow()
        {
            var w = GetWindow<KawaiiStudioRadialMenuWindow>(TITLE);
            w.minSize = new Vector2(880, 640);
            w.Show();
        }

        [MenuItem("GameObject/Kawaii Studio/Add a Toggle to the Radial Menu", false, 3)]
        private static void AddFromHierarchy(MenuCommand command)
        {
            if (command.context != null && command.context != Selection.activeGameObject) return;   // Unity calls once per selected object
            GameObject[] targets = Selection.gameObjects;
            var avatar = Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>();
            ShowWindow();
            var w = GetWindow<KawaiiStudioRadialMenuWindow>(TITLE);
            w.Take(avatar);
            w.AddToggles(targets, false);
        }

        [MenuItem("GameObject/Kawaii Studio/Add a Toggle to the Radial Menu", true)]
        private static bool AddFromHierarchyValidate() => Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>() != null
            && Selection.activeGameObject.GetComponent<VRCAvatarDescriptor>() == null;

        // ── life ─────────────────────────────────────────────────────────────────────────────────────────────────

        private void OnEnable()
        {
            titleContent = new GUIContent(TITLE);
            wantsMouseMove = true;
            KawaiiStudioLocalization.Reload();
            Undo.undoRedoPerformed += OnUndo;
            EditorApplication.playModeStateChanged += OnPlayMode;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            if (_avatar == null) Take(FindAvatar());
            _stale = true;
        }

        private void OnDisable()
        {
            StopTest();
            Undo.undoRedoPerformed -= OnUndo;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
            RadialMenuEngine.Save(_avatar);
        }

        private void OnLostFocus() => RadialMenuEngine.Save(_avatar);
        private void OnFocus() => _stale = true;
        private void OnHierarchyChange() { _stale = true; Repaint(); }
        private void OnProjectChange() { _stale = true; Repaint(); }
        private void OnUndo() { _stale = true; Repaint(); }
        private void OnPlayMode(PlayModeStateChange change) { StopTest(); Repaint(); }
        private void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path) => StopTest();   // a test must never be written into the scene

        private static VRCAvatarDescriptor FindAvatar()
        {
            GameObject selected = Selection.activeGameObject;
            VRCAvatarDescriptor on = selected != null && !EditorUtility.IsPersistent(selected) ? selected.GetComponentInParent<VRCAvatarDescriptor>() : null;
            return on != null ? on : FindObjectsOfType<VRCAvatarDescriptor>().OrderBy(a => a.transform.GetSiblingIndex()).FirstOrDefault();
        }

        private void Take(VRCAvatarDescriptor avatar)
        {
            if (avatar != null && EditorUtility.IsPersistent(avatar))
            {
                Say(RadialResult.Refused(T("This is a file of the project: place the object in the scene first.")));
                return;
            }
            if (avatar == _avatar) return;
            StopTest();
            RadialMenuEngine.Save(_avatar);
            _avatar = avatar;
            _path.Clear();
            _picked = -1;
            _newSlot = -1;
            _message = null;
            _stale = true;
        }

        private void Later(Action action) => _deferred += action;

        private void Say(RadialResult r)
        {
            _message = r.message;
            _messageOk = r.ok;
        }

        /// <summary>One action of the user: the test ends, the work is one undo step, the message says what happened.</summary>
        private void Do(string undoName, Func<RadialResult> work) => Later(() => Now(undoName, work));

        private void Now(string undoName, Func<RadialResult> work)
        {
            StopTest();
            Say(RadialMenuEngine.Step(undoName, work));
            _stale = true;
        }

        // ── what is shown ────────────────────────────────────────────────────────────────────────────────────────

        private static long Count(UnityEngine.Object file) => file == null ? 0 : ((long)file.GetInstanceID() << 20) ^ EditorUtility.GetDirtyCount(file);

        private void Refresh()
        {
            VRCExpressionsMenu root = _avatar != null ? _avatar.expressionsMenu : null;
            bool valid = root != null && _path.Count > 0 && _path[0] == root;
            for (int i = 1; valid && i < _path.Count; i++) valid = _path[i] != null && _path[i - 1].controls != null && _path[i - 1].controls.Any(c => c != null && c.subMenu == _path[i]);
            if (!valid)
            {
                _path.Clear();
                if (root != null) _path.Add(root);
                _picked = -1;
                _stale = true;
            }

            AnimatorController fx = RadialMenuEngine.FindFx(_avatar, out _fxProblem);
            long stamp = unchecked(Count(Page) * 31 + Count(_avatar != null ? _avatar.expressionParameters : null) * 17 + Count(fx));
            if (!_stale && stamp == _stamp && _slices.Count == Mathf.Min(Controls.Count, 8)) return;
            _stale = false;
            _stamp = stamp;
            _slices.Clear();
            _wirings.Clear();
            _bits = _avatar != null ? RadialMenuEngine.UsedBits(_avatar.expressionParameters) : 0;
            foreach (Control c in Controls.Take(8)) { RadialWiring w = RadialMenuEngine.Wiring(_avatar, c); _wirings.Add(w); _slices.Add(Slice(c, w)); }
            if (_picked >= Controls.Count) _picked = -1;
        }

        private RadialSlice Slice(Control c, RadialWiring wiring)
        {
            var s = new RadialSlice { label = c.name ?? "", icon = c.icon, type = c.type };
            string name = RadialMenuEngine.MainParameter(c);
            ExpressionParameter p = RadialMenuEngine.FindParameter(_avatar, name);
            if (c.type == ControlType.SubMenu)
            {
                s.warning = c.subMenu == null;
                s.note = s.warning ? T("no page") : (c.subMenu.controls != null ? c.subMenu.controls.Count : 0) + " / " + RadialMenuEngine.MaxControls;
                return s;
            }
            s.on = c.type == ControlType.Toggle && p != null && Mathf.Abs(p.defaultValue - c.value) < 0.01f;
            s.amount = c.type == ControlType.RadialPuppet && p != null ? p.defaultValue : 0f;
            // VRChat's own parameters (VRCEmote...) work without being in the list
            s.warning = (string.IsNullOrEmpty(name) && !RadialMenuWheel.IsTitle(c.name)) || (!string.IsNullOrEmpty(name) && p == null && !name.StartsWith("VRC", StringComparison.Ordinal)) || wiring.missing.Count > 0;
            if (s.warning) s.note = wiring.missing.Count > 0 ? T("object missing") : T("no parameter");
            return s;
        }

        private string PageName(VRCExpressionsMenu page)
        {
            if (_avatar != null && page == _avatar.expressionsMenu) return T("Main menu");
            foreach (VRCExpressionsMenu m in KawaiiMenuColorizerOps.CollectMenus(_avatar != null ? _avatar.expressionsMenu : null))
                foreach (Control c in m.controls ?? new List<Control>())
                    if (c != null && c.type == ControlType.SubMenu && c.subMenu == page) return Plain(c.name);
            return page != null ? page.name : "";
        }

        private static string Plain(string label)
        {
            string plain = KawaiiMenuRichText.StripTags(label).Replace('\n', ' ').Trim();
            return plain.Length > 0 ? plain : T("(no name)");
        }

        private void OpenPage(VRCExpressionsMenu page) { if (page != null) { _path.Add(page); _picked = -1; _stale = true; } }
        private void GoTo(int depth) { if (depth >= 0 && depth < _path.Count - 1) { _path.RemoveRange(depth + 1, _path.Count - depth - 1); _picked = -1; _stale = true; } }
        private void Pick(int index) { _picked = index; _newSlot = -1; GUI.FocusControl(null); }

        // ── window ───────────────────────────────────────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            using (KawaiiStudioSkin.Window(this)) DrawWindow();
        }

        private void DrawWindow()
        {
            if (Event.current.type == EventType.Layout)
            {
                if (_test != null && (!_test.Running || _test.Avatar != _avatar)) StopTest();   // Unity's Animation window took the preview over
                Refresh();
            }

            EditorGUILayout.BeginVertical(new GUIStyle { padding = new RectOffset(12, 12, 6, 10) });
            KawaiiStudioGUI.DrawBanner("RADIAL MENU BUILDER", T("Build your avatar's menu on the wheel of the game") + "  ·  by WiLLi",
                KawaiiStudioVersion.Current, KawaiiStudioBranding.Logo, KawaiiStudioBranding.Banner, 88f);
            DrawTopRow();
            if (_avatar == null) DrawNoAvatar();
            else if (Page == null) DrawNoMenu();
            else
            {
                EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
                EditorGUILayout.BeginVertical();
                DrawCrumbs();
                Rect stage = GUILayoutUtility.GetRect(200f, 10000f, 260f, 10000f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                DrawStage(stage);
                EditorGUILayout.EndVertical();
                GUILayout.Space(8);
                EditorGUILayout.BeginVertical(GUILayout.Width(SideWidth));
                if (KawaiiStudioGUI.ActionButton(_test != null ? T("Stop the test") : T("Test on the avatar"), _test != null ? KawaiiStudioGUI.AccentPink : KawaiiStudioGUI.AccentColor, GUILayout.Height(30f))) Later(ToggleTest);
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                float label = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 112f;
                if (_test != null) DrawTestSide(); else if (Picked != null) DrawButtonSide(Picked); else DrawPageSide();
                EditorGUIUtility.labelWidth = label;
                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
            }
            if (_fxProblem != null) KawaiiStudioGUI.Banner(_fxProblem, KawaiiStudioGUI.MessageKind.Warning);
            if (!string.IsNullOrEmpty(_message)) KawaiiStudioGUI.Banner(_message, _messageOk ? KawaiiStudioGUI.MessageKind.Success : KawaiiStudioGUI.MessageKind.Warning);
            GUILayout.Label(T("Created by WiLLi, developer at Kawaii Studio"),
                new GUIStyle(KawaiiStudioGUI.InfoLabelStyle) { alignment = TextAnchor.MiddleCenter, normal = { textColor = KawaiiStudioGUI.AccentSoft } });
            EditorGUILayout.EndVertical();

            if (_deferred != null && Event.current.type != EventType.Layout)
            {
                Action run = _deferred;
                _deferred = null;
                run();
                Repaint();
            }
        }

        private void DrawTopRow()
        {
            EditorGUILayout.BeginHorizontal();
            float label = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 58f;
            var avatar = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(T("Avatar"), _avatar, typeof(VRCAvatarDescriptor), true, GUILayout.Height(22f));
            EditorGUIUtility.labelWidth = label;
            if (avatar != _avatar) Later(() => Take(avatar));
            using (new EditorGUI.DisabledScope(Selection.activeGameObject == null))
                if (GUILayout.Button(T("Use the selection"), GUILayout.Height(22f), GUILayout.ExpandWidth(false))) Later(() => { VRCAvatarDescriptor found = FindAvatar(); if (found != null) Take(found); });
            GUILayout.Space(8);
            using (new EditorGUI.DisabledScope(_avatar == null))
                if (GUILayout.Button(T("Presets"), new GUIStyle(EditorStyles.popup) { fixedHeight = 22f }, GUILayout.Width(110f))) PresetMenu();
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(4);
        }

        private void DrawNoAvatar()
        {
            KawaiiStudioGUI.EmptyState(T("No avatar in this scene"), T("Open the scene of your avatar, or choose it above."));
            GUILayout.FlexibleSpace();
        }

        private void DrawNoMenu()
        {
            KawaiiStudioGUI.EmptyState(T("This avatar has no menu yet."), T("A menu and a parameter list are made in Assets/Kawaii Studio/Radial Menus."),
                T("Create the menu"), () => Do("Create the menu", () => RadialMenuEngine.CreateFiles(_avatar)));
            GUILayout.FlexibleSpace();
        }

        private void DrawCrumbs()
        {
            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < _path.Count; i++)
            {
                if (i > 0) GUILayout.Label("›", KawaiiStudioGUI.InfoLabelStyle, GUILayout.ExpandWidth(false));
                int depth = i;
                bool last = i == _path.Count - 1;
                var style = new GUIStyle(last ? KawaiiStudioGUI.LabelStyle : KawaiiStudioGUI.LinkButtonStyle) { fontStyle = last ? FontStyle.Bold : FontStyle.Normal };
                if (GUILayout.Button(PageName(_path[i]), style, GUILayout.ExpandWidth(false)) && !last) Later(() => GoTo(depth));
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        // ── the wheel ────────────────────────────────────────────────────────────────────────────────────────────

        private bool CanEditPage => !RadialMenuEngine.IsLocked(Page);

        private void DrawStage(Rect area)
        {
            Event e = Event.current;
            bool testing = _test != null, first = _path.Count <= 1;
            if (testing)
                for (int i = 0; i < _slices.Count && i < Controls.Count; i++)
                {
                    Control c = Controls[i];
                    float v = _test.Get(RadialMenuEngine.MainParameter(c));
                    _slices[i].on = c.type == ControlType.Toggle ? Same(c, v) : i == _held;
                    _slices[i].amount = c.type == ControlType.RadialPuppet ? v : 0f;
                }

            bool puppet = testing && _puppet >= 0 && _puppet < Controls.Count;
            _wheel.Place(puppet ? new Rect(area.x, area.y, area.width, area.height - 26f) : area, _slices.Count, first, !testing && CanEditPage && Controls.Count < RadialMenuEngine.MaxControls);
            if (puppet) { DrawPuppet(area, Controls[_puppet]); return; }

            RadialHit hit = area.Contains(e.mousePosition) && mouseOverWindow == this ? _wheel.At(e.mousePosition, out int slice) : None(out slice);
            _wheel.Draw(_slices, testing ? -1 : _picked, hit, slice, PageName(Page), Controls.Count + " / " + RadialMenuEngine.MaxControls, first, _dropping, testing);
            if (e.type == EventType.MouseMove)
            {
                int now = (int)hit * 100 + slice;
                if (now != _lastHover) { _lastHover = now; Repaint(); }
            }
            if (e.type == EventType.Repaint && _wheel.Fading) Repaint();
            if (testing) { TestInput(area, hit, slice); return; }
            EditInput(area, hit, slice);
        }

        private static RadialHit None(out int slice) { slice = -1; return RadialHit.None; }

        private void EditInput(Rect area, RadialHit hit, int slice)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && area.Contains(e.mousePosition))
            {
                e.Use();
                if (hit == RadialHit.Slice && e.clickCount == 2 && Controls[slice].type == ControlType.SubMenu) Later(() => OpenPage(Controls[slice].subMenu));
                else if (hit == RadialHit.Back && _path.Count > 1) Later(() => GoTo(_path.Count - 2));
                else if (hit == RadialHit.Add) AddMenu();
                else Later(() => Pick(hit == RadialHit.Slice ? slice : -1));
            }
            else if (e.type == EventType.ContextClick && area.Contains(e.mousePosition))
            {
                e.Use();
                if (hit == RadialHit.Slice) { Later(() => Pick(slice)); ButtonMenu(slice); }
                else if (CanEditPage) AddMenu();
            }
            else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Delete && Picked != null && !EditorGUIUtility.editingTextField)
            {
                e.Use();
                Later(() => Remove(_picked));
            }
            else if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && area.Contains(e.mousePosition)) Drop(hit, slice);
            else if (e.type == EventType.DragExited) { _dropping = false; Repaint(); }
        }

        private void Drop(RadialHit hit, int slice)
        {
            Event e = Event.current;
            UnityEngine.Object[] dragged = DragAndDrop.objectReferences;
            GameObject[] objects = dragged.OfType<GameObject>().Where(o => !EditorUtility.IsPersistent(o)).ToArray();
            var menu = dragged.OfType<VRCExpressionsMenu>().FirstOrDefault();
            var icon = dragged.OfType<Texture2D>().FirstOrDefault();
            string preset = DragAndDrop.paths != null ? DragAndDrop.paths.FirstOrDefault(p => p.EndsWith(RadialMenuPreset.Extension, StringComparison.OrdinalIgnoreCase)) : null;
            bool onButton = hit == RadialHit.Slice && slice < Controls.Count;
            bool onSwitch = onButton && (Controls[slice].type == ControlType.Toggle || Controls[slice].type == ControlType.Button);
            bool useful = preset != null || (CanEditPage && (objects.Length > 0 || menu != null || (icon != null && onButton)));
            DragAndDrop.visualMode = useful ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
            _dropping = useful;
            Repaint();
            if (e.type == EventType.DragPerform)
            {
                _dropping = false;
                if (useful)
                {
                    DragAndDrop.AcceptDrag();
                    if (preset != null) Later(() => LoadPreset(preset));
                    else if (objects.Length > 0 && onSwitch) Do("Add to a toggle", () => LinkAll(slice, objects));
                    else if (objects.Length > 1) ToggleChoice(objects);
                    else if (objects.Length == 1) Later(() => AddToggles(objects, false));
                    else if (menu != null) Do("Add a submenu", () => Added(RadialMenuEngine.AddSubmenu(_avatar, Page, ObjectNames.NicifyVariableName(menu.name), menu, out int at), at));
                    else Do("Change an icon", () => RadialMenuEngine.EditControl(Page, slice, c => c.icon = icon));
                }
            }
            e.Use();
        }

        private RadialResult LinkAll(int index, GameObject[] objects)
        {
            _picked = index;
            RadialResult r = RadialResult.Refused(null);
            foreach (GameObject o in objects)
            {
                r = RadialMenuEngine.LinkObject(_avatar, Controls[index], o, true);
                if (!r.ok) return r;
            }
            return r;
        }

        private RadialResult Added(RadialResult r, int index)
        {
            if (r.ok && index >= 0) _picked = index;
            return r;
        }

        // ── adding ───────────────────────────────────────────────────────────────────────────────────────────────

        private GameObject[] SelectedObjects() => _avatar == null ? new GameObject[0]
            : Selection.gameObjects.Where(o => o.transform != _avatar.transform && o.transform.IsChildOf(_avatar.transform)).ToArray();

        private void AddToggles(GameObject[] objects, bool together)
        {
            if (_avatar == null || objects.Length == 0) return;
            Refresh();
            Now("Add a toggle", () =>
            {
                if (_avatar.expressionsMenu == null) RadialMenuEngine.CreateFiles(_avatar);
                VRCExpressionsMenu page = Page != null ? Page : _avatar.expressionsMenu;
                if (together) return Added(RadialMenuEngine.AddObjectToggle(_avatar, page, objects, out int at), at);
                RadialResult r = RadialResult.Refused(null);
                foreach (GameObject o in objects)
                {
                    r = Added(RadialMenuEngine.AddObjectToggle(_avatar, page, new[] { o }, out int one), one);
                    if (!r.ok) return r;
                }
                return objects.Length > 1 ? RadialResult.Done(TF("{0} toggles added.", objects.Length)) : r;
            });
        }

        private void ToggleChoice(GameObject[] objects)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(TF("One button for each object ({0})", objects.Length)), false, () => { AddToggles(objects, false); Repaint(); });
            menu.AddItem(new GUIContent(T("One button for all of them")), false, () => { AddToggles(objects, true); Repaint(); });
            menu.ShowAsContext();
        }

        private void AddMenu()
        {
            var menu = new GenericMenu();
            GameObject[] selected = SelectedObjects();
            var toggle = new GUIContent(T("Toggle for the selected object"));
            if (selected.Length > 0) menu.AddItem(toggle, false, () => { if (selected.Length > 1) ToggleChoice(selected); else AddToggles(selected, false); Repaint(); });
            else menu.AddDisabledItem(toggle);
            menu.AddSeparator("");
            foreach (ControlType type in Types)
            {
                ControlType wanted = type;
                menu.AddItem(new GUIContent(TypeName(type)), false, () => { Now("Add a button", () => AddKind(wanted)); Repaint(); });
            }
            menu.ShowAsContext();
        }

        private RadialResult AddKind(ControlType type)
        {
            int at;
            RadialResult r = type == ControlType.SubMenu ? RadialMenuEngine.AddSubmenu(_avatar, Page, T("New page"), null, out at)
                : RadialMenuEngine.AddControl(Page, TypeName(type), type, out at);
            return Added(r, at);
        }

        private static readonly ControlType[] Types = { ControlType.SubMenu, ControlType.Toggle, ControlType.Button, ControlType.RadialPuppet, ControlType.TwoAxisPuppet, ControlType.FourAxisPuppet };

        private static string TypeName(ControlType type)
        {
            switch (type)
            {
                case ControlType.SubMenu: return Loc("mc_type_submenu", "Sub Menu");
                case ControlType.Toggle: return Loc("mc_type_toggle", "Toggle");
                case ControlType.Button: return Loc("mc_type_button", "Button");
                case ControlType.RadialPuppet: return Loc("mc_type_radial", "Radial Puppet");
                case ControlType.TwoAxisPuppet: return Loc("mc_type_two_axis", "Two Axis Puppet");
                default: return Loc("mc_type_four_axis", "Four Axis Puppet");
            }
        }

        // ── a button's own menu ──────────────────────────────────────────────────────────────────────────────────

        private void ButtonMenu(int index)
        {
            var menu = new GenericMenu();
            Control c = Controls[index];
            if (c.type == ControlType.SubMenu && c.subMenu != null) { menu.AddItem(new GUIContent(T("Open this page")), false, () => { OpenPage(c.subMenu); Repaint(); }); menu.AddSeparator(""); }
            if (CanEditPage)
            {
                MoveItems(menu, index, T("Move to the page") + "/");
                menu.AddItem(new GUIContent(T("Remove")), false, () => { Remove(index); Repaint(); });
            }
            menu.ShowAsContext();
        }

        private void MoveItems(GenericMenu menu, int index, string prefix)
        {
            VRCExpressionsMenu from = Page;
            foreach (VRCExpressionsMenu page in KawaiiMenuColorizerOps.CollectMenus(_avatar.expressionsMenu))
            {
                if (page == from || page == Controls[index].subMenu) continue;
                var name = new GUIContent(prefix + PageName(page).Replace("/", "\u2215"));
                VRCExpressionsMenu to = page;
                if (RadialMenuEngine.CannotAdd(page) != null) menu.AddDisabledItem(name);
                else menu.AddItem(name, false, () => { _picked = -1; Now("Move a button", () => RadialMenuEngine.MoveToPage(from, index, to)); Repaint(); });
            }
        }

        private void Remove(int index)
        {
            if (index < 0 || index >= Controls.Count) return;
            bool withToggle = false;
            Control c = Controls[index];
            RadialWiring wiring = RadialMenuEngine.Wiring(_avatar, c);
            if (wiring.own != null && CanEditPage)
            {
                int choice = EditorUtility.DisplayDialogComplex(TITLE, TF("Remove '{0}'? This tool also made its animator layer and its parameter.", Plain(c.name)),
                    T("Remove everything"), T("Cancel"), T("Only the button"));
                if (choice == 1) return;
                withToggle = choice == 0;
            }
            _picked = -1;
            Now("Remove a button", () => RadialMenuEngine.RemoveControl(_avatar, Page, index, withToggle));
        }

        // ── right side: the page ─────────────────────────────────────────────────────────────────────────────────

        private void DrawPageSide()
        {
            if (!CanEditPage) KawaiiStudioGUI.Banner(T("This page belongs to a package: you can look at it and test it, not change it."));
            else
                KawaiiStudioGUI.DrawSection(T("Add to this page"), KawaiiStudioGUI.AccentPurple, () =>
                {
                    GUILayout.Label(T("Drag an object of the avatar onto the wheel: its button, its parameter and its animator layer are made for you. Drop it on an existing toggle to add it there."), KawaiiStudioGUI.InfoLabelStyle);
                    GUILayout.Space(6);
                    GameObject[] selected = SelectedObjects();
                    using (new EditorGUI.DisabledScope(Controls.Count >= RadialMenuEngine.MaxControls))
                    {
                        using (new EditorGUI.DisabledScope(selected.Length == 0))
                            if (KawaiiStudioGUI.PrimaryButton(selected.Length == 1 ? TF("Add a toggle for '{0}'", Short(selected[0].name)) : T("Toggle for the selected object"), GUILayout.Height(30f)))
                                Later(() => { if (selected.Length > 1) ToggleChoice(selected); else AddToggles(selected, false); });
                        GUILayout.Space(4);
                        for (int i = 0; i < Types.Length; i += 2)
                        {
                            Rect line = GUILayoutUtility.GetRect(0f, 26f, GUILayout.ExpandWidth(true));
                            for (int j = 0; j < 2; j++)
                            {
                                ControlType type = Types[i + j];
                                if (GUI.Button(new Rect(line.x + j * (line.width + 4f) * 0.5f, line.y, (line.width - 4f) * 0.5f, 23f), TypeName(type))) Do("Add a button", () => AddKind(type));
                            }
                        }
                    }
                });

            KawaiiStudioGUI.DrawSection(T("Parameter memory"), KawaiiStudioGUI.AccentCyan, () =>
            {
                float used = _bits / (float)RadialMenuEngine.MaxBits;
                KawaiiStudioGUI.ProgressBar(Mathf.Clamp01(used), null, used > 1f ? KawaiiStudioGUI.ErrorColor : used > 0.9f ? KawaiiStudioGUI.WarningColor : KawaiiStudioGUI.AccentCyan);
                GUILayout.Space(5);
                KawaiiStudioGUI.KeyValueRow(T("Synced with the others"), TF("{0} of {1} bits", _bits, RadialMenuEngine.MaxBits), used > 1f ? KawaiiStudioGUI.ErrorColor : KawaiiStudioGUI.AccentCyan);
                GUILayout.Label(T("A toggle costs 1 bit, a number or a dial costs 8."), KawaiiStudioGUI.InfoLabelStyle);
            });
        }

        private static string Short(string name) => name.Length > 22 ? name.Substring(0, 21) + "…" : name;

        // ── right side: one button ───────────────────────────────────────────────────────────────────────────────

        private void DrawButtonSide(Control c)
        {
            int index = _picked;
            RadialWiring wiring = index < _wirings.Count ? _wirings[index] : new RadialWiring();
            bool editable = CanEditPage;
            if (!editable) KawaiiStudioGUI.Banner(T("This page belongs to a package: you can look at it and test it, not change it."));

            using (new EditorGUI.DisabledScope(!editable))
            {
                KawaiiStudioGUI.DrawSection(T("Button"), KawaiiStudioGUI.AccentPurple, () => DrawLook(index, c));
                if (c.type == ControlType.SubMenu) KawaiiStudioGUI.DrawSection(T("Page it opens"), KawaiiStudioGUI.AccentCyan, () => DrawSubmenu(index, c));
                else if (c.type == ControlType.Toggle || c.type == ControlType.Button)
                {
                    KawaiiStudioGUI.DrawSection(T("Parameter"), KawaiiStudioGUI.AccentCyan, () => DrawSwitch(index, c));
                    KawaiiStudioGUI.DrawSection(T("Objects it switches"), KawaiiStudioGUI.AccentPink, () => DrawObjects(index, c, wiring));
                }
                else KawaiiStudioGUI.DrawSection(T("Parameters"), KawaiiStudioGUI.AccentCyan, () => DrawPuppetSetup(index, c, wiring));

                KawaiiStudioGUI.DrawSection(T("Place in the menu"), KawaiiStudioGUI.AccentPurple, () =>
                {
                    EditorGUILayout.BeginHorizontal();
                    using (new EditorGUI.DisabledScope(index <= 0))
                        if (GUILayout.Button(T("Earlier"), GUILayout.Height(24f))) Do("Move a button", () => Moved(index, index - 1));
                    using (new EditorGUI.DisabledScope(index >= Controls.Count - 1))
                        if (GUILayout.Button(T("Later"), GUILayout.Height(24f))) Do("Move a button", () => Moved(index, index + 1));
                    if (GUILayout.Button(T("Other page"), GUILayout.Height(24f)))
                    {
                        var menu = new GenericMenu();
                        MoveItems(menu, index, "");
                        if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent(T("There is no other page yet.")));
                        menu.ShowAsContext();
                    }
                    EditorGUILayout.EndHorizontal();
                    GUILayout.Space(4);
                    if (KawaiiStudioGUI.ActionButton(T("Remove this button"), KawaiiStudioGUI.ErrorColor, GUILayout.Height(24f))) Later(() => Remove(index));
                });
            }
        }

        private RadialResult Moved(int from, int to)
        {
            RadialResult r = RadialMenuEngine.Move(Page, from, to);
            if (r.ok) _picked = to;
            return r;
        }

        private void Edit(int index, Action<Control> edit) => Later(() => { RadialResult r = RadialMenuEngine.EditControl(Page, index, edit); if (!r.ok) Say(r); _stale = true; });

        private void DrawLook(int index, Control c)
        {
            // a label coloured by the Menu Colorizer keeps its colours while its text is typed; any other tagged label is edited as it is
            string raw = c.name ?? "", plain = KawaiiMenuRichText.StripTags(raw);
            KSLabelStyle look = KawaiiMenuRichText.Guess(raw);
            bool simple = KawaiiMenuRichText.Build(plain, look) == raw;
            EditorGUI.BeginChangeCheck();
            string typed = EditorGUILayout.TextField(T("Name"), simple ? plain : raw);
            if (EditorGUI.EndChangeCheck()) Edit(index, x => x.name = simple ? KawaiiMenuRichText.Build(typed, look) : typed);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(T("Colours"));
            if (GUILayout.Button(T("Open the Menu Colorizer"), GUILayout.Height(20f))) Later(() => KawaiiMenuColorizer.Open(_avatar, _path, index));
            EditorGUILayout.EndHorizontal();

            var icon = (Texture2D)EditorGUILayout.ObjectField(T("Icon"), c.icon, typeof(Texture2D), false, GUILayout.Height(18f));
            if (icon != c.icon) Edit(index, x => x.icon = icon);
            if (RadialMenuEngine.IconRefused(c.icon))
            {
                KawaiiStudioGUI.Banner(T("VRChat refuses this icon: it must be compressed and at most 256 px."), KawaiiStudioGUI.MessageKind.Warning);
                Texture2D picture = c.icon;
                if (GUILayout.Button(T("Set this picture to 256 px, compressed"), GUILayout.Height(22f))) Later(() => { RadialMenuEngine.FixIcon(picture); _stale = true; });
            }

            int kind = Array.IndexOf(Types, c.type);
            int now = EditorGUILayout.Popup(T("Kind"), kind, Types.Select(TypeName).ToArray());
            if (now != kind && now >= 0) Edit(index, x => x.type = Types[now]);
        }

        private void DrawSubmenu(int index, Control c)
        {
            var page = (VRCExpressionsMenu)EditorGUILayout.ObjectField(T("Page"), c.subMenu, typeof(VRCExpressionsMenu), false);
            if (page != c.subMenu)
            {
                if (page != null && KawaiiMenuColorizerOps.CollectMenus(page).Contains(Page)) Say(RadialResult.Refused(T("This menu already leads here: it would open itself.")));
                else Edit(index, x => x.subMenu = page);
            }
            if (c.subMenu != null)
            {
                using (new EditorGUI.DisabledScope(false))
                    if (KawaiiStudioGUI.PrimaryButton(T("Open this page"), GUILayout.Height(26f))) Later(() => OpenPage(c.subMenu));
            }
            else if (KawaiiStudioGUI.PrimaryButton(T("Create an empty page"), GUILayout.Height(26f)))
                Do("Create a page", () => { VRCExpressionsMenu made = RadialMenuEngine.NewPage(_avatar, Plain(c.name)); return RadialMenuEngine.EditControl(Page, index, x => x.subMenu = made); });
            DrawWhileOpen(index, c);
        }

        // submenus and puppets can also set a parameter for as long as they are open: rarely used, so folded away
        private void DrawWhileOpen(int index, Control c)
        {
            bool used = c.parameter != null && !string.IsNullOrEmpty(c.parameter.name);
            _more = EditorGUILayout.Foldout(_more || used, T("Parameter while it is open"), true);
            if (!_more && !used) return;
            ParameterField(T("Parameter"), c.parameter != null ? c.parameter.name : "", 9, false, name => Edit(index, x => x.parameter = new MenuParameter { name = name }));
            if (used) DrawValue(index, c);
        }

        private void DrawValue(int index, Control c)
        {
            ExpressionParameter p = RadialMenuEngine.FindParameter(_avatar, c.parameter.name);
            if (p == null || p.valueType == ValueType.Bool) return;
            EditorGUI.BeginChangeCheck();
            float value = p.valueType == ValueType.Int ? Mathf.Clamp(EditorGUILayout.IntField(T("Value"), Mathf.RoundToInt(c.value)), 0, 255) : EditorGUILayout.Slider(T("Value"), c.value, -1f, 1f);
            if (EditorGUI.EndChangeCheck()) Edit(index, x => x.value = value);
        }

        private void DrawSwitch(int index, Control c)
        {
            string name = c.parameter != null ? c.parameter.name : "";
            ParameterField(T("Parameter"), name, 0, false, chosen => Edit(index, x => { x.parameter = new MenuParameter { name = chosen }; if (IsBool(chosen)) x.value = 1f; }));
            ExpressionParameter p = RadialMenuEngine.FindParameter(_avatar, name);
            if (p == null) return;
            bool wired = index < _wirings.Count && _wirings[index].own != null;
            using (new EditorGUI.DisabledScope(wired)) DrawValue(index, c);   // our layer answers to this very value
            if (c.type == ControlType.Toggle)
            {
                bool on = Mathf.Abs(p.defaultValue - c.value) < 0.01f;
                if (KawaiiStudioGUI.DrawToggle(T("On when the avatar loads"), on) != on) Do("Start value", () => RadialMenuEngine.SetStart(_avatar, name, on ? 0f : c.value));
            }
            DrawKeep(p);
        }

        private bool IsBool(string parameter)
        {
            ExpressionParameter p = RadialMenuEngine.FindParameter(_avatar, parameter);
            return p != null && p.valueType == ValueType.Bool;
        }

        private void DrawKeep(ExpressionParameter p)
        {
            bool saved = p.saved, synced = RadialMenuEngine.IsSynced(p);
            if (KawaiiStudioGUI.DrawToggle(T("Remembered from one world to the next"), saved) != saved) Do("Change a parameter", () => RadialMenuEngine.SetSaved(_avatar, p.name, !saved));
            if (KawaiiStudioGUI.DrawToggle(TF("Seen by the others ({0} bit(s))", RadialMenuEngine.Bits(p.valueType)), synced) != synced) Do("Change a parameter", () => RadialMenuEngine.SetSynced(_avatar, p.name, !synced));
        }

        private void DrawObjects(int index, Control c, RadialWiring wiring)
        {
            foreach (string path in wiring.missing)
                KawaiiStudioGUI.Banner(TF("'{0}' is no longer at this place of the avatar.", path), KawaiiStudioGUI.MessageKind.Warning);
            if (wiring.own != null)
            {
                foreach (KeyValuePair<string, bool> o in wiring.own.Objects())
                {
                    Transform t = _avatar.transform.Find(o.Key);
                    EditorGUILayout.BeginHorizontal();
                    using (new EditorGUI.DisabledScope(t == null))
                        if (GUILayout.Button(new GUIContent(Short(o.Key.Substring(o.Key.LastIndexOf('/') + 1)), o.Key), GUILayout.Height(20f), GUILayout.Width(136f))) EditorGUIUtility.PingObject(t);
                    int state = EditorGUILayout.Popup(o.Value ? 0 : 1, new[] { T("shown when on"), T("hidden when on") }, GUILayout.MinWidth(80f));
                    if (state != (o.Value ? 0 : 1)) Do("Change a toggle", () => RadialMenuEngine.SetObject(_avatar, wiring.own, o.Key, state == 0));
                    if (GUILayout.Button(new GUIContent("×", T("Take it out of this toggle")), GUILayout.Height(20f), GUILayout.Width(22f))) Do("Change a toggle", () => RadialMenuEngine.SetObject(_avatar, wiring.own, o.Key, null));
                    EditorGUILayout.EndHorizontal();
                }
            }
            else if (wiring.others.Count > 0)
            {
                GUILayout.Label(TF("Played by the animator layer '{0}', made by hand or by another tool. It is left as it is.", string.Join("', '", wiring.others.Take(3))), KawaiiStudioGUI.InfoLabelStyle);
                if (wiring.shown.Count > 0) KawaiiStudioGUI.KeyValueRow(T("Shows"), Short(string.Join(", ", wiring.shown.Select(p => p.Substring(p.LastIndexOf('/') + 1)))));
                return;
            }
            else GUILayout.Label(T("Nothing yet: drop an object on this button, or choose one here."), KawaiiStudioGUI.InfoLabelStyle);

            var added = (GameObject)EditorGUILayout.ObjectField(T("Add an object"), null, typeof(GameObject), true);
            if (added != null) Do("Add to a toggle", () => RadialMenuEngine.LinkObject(_avatar, Controls[index], added, true));
        }

        private void DrawPuppetSetup(int index, Control c, RadialWiring wiring)
        {
            bool radial = c.type == ControlType.RadialPuppet;
            string[] axes = radial ? new[] { T("Dial") } : c.type == ControlType.TwoAxisPuppet ? new[] { T("Left and right"), T("Up and down") } : new[] { T("Up"), T("Right"), T("Down"), T("Left") };
            for (int i = 0; i < axes.Length && c.subParameters != null && i < c.subParameters.Length; i++)
            {
                int at = i;
                ParameterField(axes[i], c.subParameters[i] != null ? c.subParameters[i].name : "", 1 + i, true, name => Edit(index, x => x.subParameters[at] = new MenuParameter { name = name }));
            }
            ExpressionParameter p = RadialMenuEngine.FindParameter(_avatar, RadialMenuEngine.MainParameter(c));
            if (p != null)
            {
                if (radial)
                {
                    EditorGUI.BeginChangeCheck();
                    float start = EditorGUILayout.Slider(T("At the start"), p.defaultValue, 0f, 1f);
                    if (EditorGUI.EndChangeCheck()) Later(() => { Say(RadialMenuEngine.SetStart(_avatar, p.name, start)); _stale = true; });
                }
                DrawKeep(p);
                GUILayout.Label(wiring.others.Count > 0 ? TF("Played by the animator layer '{0}'.", string.Join("', '", wiring.others.Take(3)))
                    : T("No animator layer uses this parameter yet: the button moves nothing."), KawaiiStudioGUI.InfoLabelStyle);
            }
            if (!radial && c.labels != null)
            {
                string[] sides = { T("Up"), T("Right"), T("Down"), T("Left") };
                GUILayout.Space(4);
                for (int i = 0; i < 4 && i < c.labels.Length; i++)
                {
                    int at = i;
                    EditorGUI.BeginChangeCheck();
                    string text = EditorGUILayout.TextField(TF("Text: {0}", sides[i]), c.labels[i].name ?? "");
                    if (EditorGUI.EndChangeCheck()) Edit(index, x => x.labels[at].name = text);
                }
            }
            DrawWhileOpen(index, c);
        }

        // ── choosing a parameter ─────────────────────────────────────────────────────────────────────────────────

        private void ParameterField(string label, string current, int slot, bool floats, Action<string> set)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(label);
            Rect r = GUILayoutUtility.GetRect(GUIContent.none, EditorStyles.popup, GUILayout.ExpandWidth(true));
            if (GUI.Button(r, string.IsNullOrEmpty(current) ? T("None") : current, EditorStyles.popup))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent(T("New parameter...")), false, () => { _newSlot = slot; _newName = RadialMenuEngine.FreeName(_avatar, Plain(Picked != null ? Picked.name : "")); Repaint(); });
                menu.AddItem(new GUIContent(T("None")), string.IsNullOrEmpty(current), () => { set(""); Repaint(); });
                menu.AddSeparator("");
                foreach (ExpressionParameter p in _avatar.expressionParameters != null && _avatar.expressionParameters.parameters != null ? _avatar.expressionParameters.parameters : new ExpressionParameter[0])
                {
                    if (p == null || string.IsNullOrEmpty(p.name) || (floats && p.valueType != ValueType.Float)) continue;
                    string name = p.name;
                    // "/" would open a submenu in this list
                    menu.AddItem(new GUIContent(name.Replace("/", "\u2215") + "   " + p.valueType), name == current, () => { set(name); Repaint(); });
                }
                menu.DropDown(r);
            }
            EditorGUILayout.EndHorizontal();

            var type = floats ? ValueType.Float : ValueType.Bool;
            if (_newSlot == slot)
            {
                _newName = EditorGUILayout.TextField(T("New name"), _newName);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(EditorGUIUtility.labelWidth + 4f);
                if (GUILayout.Button(T("Create it"), GUILayout.Height(20f)))
                {
                    string name = _newName.Trim();
                    Do("Add a parameter", () => { RadialResult r2 = RadialMenuEngine.AddParameter(_avatar, name, type, 0f, true, true); if (r2.ok) { _newSlot = -1; set(name); } return r2; });
                }
                if (GUILayout.Button(T("Cancel"), GUILayout.Height(20f))) Later(() => _newSlot = -1);
                EditorGUILayout.EndHorizontal();
            }
            else if (!string.IsNullOrEmpty(current) && RadialMenuEngine.FindParameter(_avatar, current) == null && !current.StartsWith("VRC", StringComparison.Ordinal))
            {
                KawaiiStudioGUI.Banner(TF("'{0}' is not in the avatar's parameter list: this button does nothing in VRChat.", current), KawaiiStudioGUI.MessageKind.Warning);
                if (GUILayout.Button(T("Add it to the list"), GUILayout.Height(20f))) Do("Add a parameter", () => RadialMenuEngine.AddParameter(_avatar, current, type, 0f, true, true));
            }
        }

        // ── presets ──────────────────────────────────────────────────────────────────────────────────────────────

        private void PresetMenu()
        {
            var menu = new GenericMenu();
            var save = new GUIContent(T("Save this menu as a preset..."));
            if (Page != null) menu.AddItem(save, false, SavePreset); else menu.AddDisabledItem(save);
            menu.AddItem(new GUIContent(T("Load a preset...")), false, () =>
            {
                string file = EditorUtility.OpenFilePanel(T("Load a preset..."), PresetFolder(false), "json");
                if (!string.IsNullOrEmpty(file)) LoadPreset(file);
            });
            string[] known = AssetDatabase.FindAssets("ksmenu t:TextAsset").Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(RadialMenuPreset.Extension, StringComparison.OrdinalIgnoreCase)).Take(20).ToArray();
            if (known.Length > 0) menu.AddSeparator("");
            foreach (string path in known)
            {
                string name = Path.GetFileName(path), asset = path;
                menu.AddItem(new GUIContent(name.Substring(0, name.Length - RadialMenuPreset.Extension.Length - 1)), false, () => LoadPreset(asset));
            }
            menu.ShowAsContext();
        }

        private static string PresetFolder(bool create)
        {
            string folder = KawaiiStudioPaths.WorkspaceRoot + "/Radial Menus/Presets";
            if (create) KawaiiStudioPaths.EnsureFolder(folder);
            return AssetDatabase.IsValidFolder(folder) ? KawaiiStudioPaths.ToAbsolute(folder) : Application.dataPath;
        }

        private void SavePreset()
        {
            string file = EditorUtility.SaveFilePanel(T("Save this menu as a preset..."), PresetFolder(true), KawaiiStudioPaths.SafeName(_avatar.gameObject.name) + ".ksmenu", "json");
            if (string.IsNullOrEmpty(file)) return;
            // a name typed without ".ksmenu" would not be found again by this menu
            if (!file.EndsWith(RadialMenuPreset.Extension, StringComparison.OrdinalIgnoreCase)) file = file.Substring(0, file.Length - ".json".Length) + "." + RadialMenuPreset.Extension;
            RadialMenuPreset.FromAvatar(_avatar).Write(file);
            AssetDatabase.Refresh();
            Say(RadialResult.Done(TF("Preset saved: {0}", Path.GetFileName(file))));
            Repaint();
        }

        private void LoadPreset(string file)
        {
            RadialMenuPreset preset = RadialMenuPreset.Read(file);
            if (preset == null) { Say(RadialResult.Refused(T("This file is not a menu preset."))); Repaint(); return; }
            VRCExpressionsMenu page = Page;
            int choice = page == null ? 0 : EditorUtility.DisplayDialogComplex(TITLE,
                TF("Put the menu of '{0}' on '{1}'?", preset.avatar, _avatar.gameObject.name) + "\n\n" + T("The menu file the avatar uses now stays in the project, and its parameters keep their settings."),
                T("Replace the menu"), T("Cancel"), T("Add it as a submenu"));
            if (choice == 1) return;
            _picked = -1;
            Now("Load a menu preset", () => preset.Apply(_avatar, choice == 2 ? page : null));
            Repaint();
        }

        // ── test on the avatar ───────────────────────────────────────────────────────────────────────────────────

        private void ToggleTest()
        {
            if (_test != null) { StopTest(); return; }
            string why = RadialMenuLiveTest.CannotStart(_avatar);
            if (why != null) { Say(RadialResult.Refused(why)); return; }
            _message = null;
            _puppet = _held = -1;
            _test = new RadialMenuLiveTest(_avatar);
        }

        private void StopTest()
        {
            if (_test == null) return;
            _test.Dispose();
            _test = null;
            _puppet = _held = -1;
            _stale = true;
        }

        private static bool Same(Control c, float value) => Mathf.Abs(value - c.value) < 0.01f;

        private void DrawTestSide()
        {
            KawaiiStudioGUI.DrawSection(T("Test on the avatar"), KawaiiStudioGUI.AccentPink, () =>
            {
                GUILayout.Label(T("Click the wheel as in the game and look at your avatar in the Scene view. Everything goes back as it was when the test stops."), KawaiiStudioGUI.InfoLabelStyle);
                GUILayout.Space(6);
                foreach (string name in Controls.Where(c => c != null).SelectMany(c => new[] { c.parameter != null ? c.parameter.name : null }.Concat((c.subParameters ?? new MenuParameter[0]).Select(p => p != null ? p.name : null)))
                             .Where(n => !string.IsNullOrEmpty(n)).Distinct())
                    KawaiiStudioGUI.KeyValueRow(Short(name), _test.Get(name).ToString("0.##"), KawaiiStudioGUI.AccentCyan);
            });
        }

        private void TestInput(Rect area, RadialHit hit, int slice)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID("KSRadialTest".GetHashCode(), FocusType.Passive);
            if (e.GetTypeForControl(id) == EventType.MouseUp && _held >= 0)
            {
                Control held = _held < Controls.Count ? Controls[_held] : null;
                _held = -1;
                GUIUtility.hotControl = 0;
                if (held != null) _test.Set(held.parameter.name, 0f);
                e.Use();
                Repaint();
            }
            if (e.type != EventType.MouseDown || e.button != 0 || !area.Contains(e.mousePosition)) return;
            e.Use();
            if (hit == RadialHit.Back) { Later(() => { if (_path.Count > 1) { Release(_path[_path.Count - 2], Page); GoTo(_path.Count - 2); } }); return; }
            if (hit != RadialHit.Slice) return;
            Control c = Controls[slice];
            string name = c.parameter != null ? c.parameter.name : null;
            switch (c.type)
            {
                case ControlType.Toggle: _test.Set(name, Same(c, _test.Get(name)) ? 0f : c.value); break;
                case ControlType.Button: _held = slice; GUIUtility.hotControl = id; _test.Set(name, c.value); break;
                case ControlType.SubMenu: Later(() => { if (c.subMenu == null) return; _test.Set(name, c.value); OpenPage(c.subMenu); }); break;
                default: _puppet = slice; _stick = Vector2.zero; _test.Set(name, c.value); break;
            }
            Repaint();
        }

        private void Release(VRCExpressionsMenu parent, VRCExpressionsMenu page)
        {
            Control opener = parent.controls != null ? parent.controls.FirstOrDefault(c => c != null && c.subMenu == page) : null;
            if (opener != null && opener.parameter != null) _test.Set(opener.parameter.name, 0f);
        }

        private void DrawPuppet(Rect area, Control c)
        {
            Event e = Event.current;
            int id = GUIUtility.GetControlID("KSRadialPuppet".GetHashCode(), FocusType.Passive);
            string[] names = (c.subParameters ?? new MenuParameter[0]).Select(p => p != null ? p.name : null).ToArray();
            bool radial = c.type == ControlType.RadialPuppet;
            Vector2 d = (e.mousePosition - _wheel.Centre) / _wheel.Radius;
            EventType type = e.GetTypeForControl(id);
            if (type == EventType.MouseDown && e.button == 0 && area.Contains(e.mousePosition))
            {
                e.Use();
                bool close = radial ? d.magnitude < _wheel.HubRadius / _wheel.Radius : d.magnitude > 1.05f;
                if (close) { Later(() => { if (c.parameter != null) _test.Set(c.parameter.name, 0f); _puppet = -1; }); return; }
                GUIUtility.hotControl = id;
                Turn(c, names, d, true);
            }
            else if (type == EventType.MouseDrag && GUIUtility.hotControl == id) { e.Use(); Turn(c, names, d, false); }
            else if (type == EventType.MouseUp && GUIUtility.hotControl == id)
            {
                e.Use();
                GUIUtility.hotControl = 0;
                if (!radial) { _stick = Vector2.zero; Push(c, names); }   // a stick comes back to the middle when it is let go
                Repaint();
            }

            if (radial) _wheel.DrawDial(c.name, names.Length > 0 ? _test.Get(names[0]) : 0f);
            else _wheel.DrawStick(_stick, (c.labels ?? new Control.Label[0]).Select(l => l.name ?? "").ToArray());
            GUI.Label(new Rect(area.x, area.yMax - 20f, area.width, 18f), Plain(c.name) + "  ·  " + (radial ? T("Drag around the dial. Click the middle to close it.") : T("Drag the stick. Click outside the wheel to close it.")),
                new GUIStyle(KawaiiStudioGUI.InfoLabelStyle) { alignment = TextAnchor.MiddleCenter });
        }

        private void Turn(Control c, string[] names, Vector2 d, bool jump)
        {
            if (c.type == ControlType.RadialPuppet)
            {
                if (names.Length == 0) return;
                float before = _test.Get(names[0]), now = Mathf.Repeat(Mathf.Atan2(d.x, -d.y) / (2f * Mathf.PI), 1f);
                // dragging past the top stops at the end instead of jumping to the other one
                if (!jump && Mathf.Abs(now - before) > 0.5f) now = before > 0.5f ? 1f : 0f;
                _test.Set(names[0], now);
            }
            else
            {
                _stick = Vector2.ClampMagnitude(new Vector2(d.x, -d.y) / 0.62f, 1f);
                Push(c, names);
            }
            Repaint();
        }

        private void Push(Control c, string[] names)
        {
            float[] values = c.type == ControlType.TwoAxisPuppet ? new[] { _stick.x, _stick.y }
                : new[] { Mathf.Max(0f, _stick.y), Mathf.Max(0f, _stick.x), Mathf.Max(0f, -_stick.y), Mathf.Max(0f, -_stick.x) };
            for (int i = 0; i < names.Length && i < values.Length; i++) _test.Set(names[i], values[i]);
        }
    }
}
