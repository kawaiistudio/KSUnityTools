using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    /// <summary>What an action did, or why it did nothing.</summary>
    public struct RadialResult
    {
        public bool ok;
        public string message;
        public static RadialResult Done(string message) => new RadialResult { ok = true, message = message };
        public static RadialResult Refused(string message) => new RadialResult { ok = false, message = message };
    }

    /// <summary>
    /// The on/off layer this tool made for one button: two states, "Off" and "On", whose clips switch objects.
    /// </summary>
    public sealed class RadialToggleLayer
    {
        public AnimatorController controller;
        public string layerName;
        public AnimatorStateMachine machine;
        public AnimatorState off, on;
        public AnimationClip offClip, onClip;

        /// <summary>Each object of the toggle (path from the avatar) and whether it is shown while the button is on.</summary>
        public List<KeyValuePair<string, bool>> Objects()
        {
            var list = new List<KeyValuePair<string, bool>>();
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(onClip))
                if (RadialMenuEngine.IsActiveBinding(b))
                    list.Add(new KeyValuePair<string, bool>(b.path, RadialMenuEngine.EndValue(onClip, b) > 0.5f));
            return list;
        }
    }

    /// <summary>What the FX controller does for one button.</summary>
    public sealed class RadialWiring
    {
        public RadialToggleLayer own;                             // the layer this tool made, or null
        public readonly List<string> others = new List<string>(); // every other layer that reads the parameter
        public readonly List<string> shown = new List<string>();  // objects switched on by this value
        public readonly List<string> missing = new List<string>();// objects of the clips that are no longer on the avatar
    }

    /// <summary>
    /// Radial Menu Builder (engine): reads and edits the expressions menu, the parameters and the FX controller of an avatar.
    ///
    /// One rule above all: it only ever writes to the animator layers it made itself ("KS Menu/..."). A layer made by hand or by
    /// another tool is read, never changed, whatever its name or its parameter.
    ///
    /// Created by WiLLi, developer at Kawaii Studio.
    /// </summary>
    public static class RadialMenuEngine
    {
        public const string LayerPrefix = "KS Menu/";
        private const string OutputRoot = "Radial Menus";

        /// <summary>Parameters VRChat fills in by itself: a button must not take one of these names.</summary>
        private static readonly HashSet<string> Reserved = new HashSet<string>
        {
            "IsLocal", "PreviewMode", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight", "AngularY",
            "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude", "Upright", "Grounded", "Seated", "AFK", "TrackingType", "VRMode",
            "MuteSelf", "InStation", "Earmuffs", "IsOnFriendsList", "AvatarVersion", "IsAnimatorEnabled", "ScaleModified", "ScaleFactor",
            "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent"
        };

        private static string T(string key) => KawaiiStudioLocalization.T(key);
        private static string TF(string key, params object[] args) => string.Format(T(key), args);

        // ── one action, one Ctrl+Z ───────────────────────────────────────────────────────────────────────────────

        public static RadialResult Step(string name, Func<RadialResult> work)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(name);
            int group = Undo.GetCurrentGroup();
            try { return work(); }
            finally { Undo.CollapseUndoOperations(group); }
        }

        /// <summary>Writes to disk the menu, parameter and controller files of this avatar, and nothing else of the project.</summary>
        public static void Save(VRCAvatarDescriptor avatar)
        {
            if (avatar == null) return;
            var files = new List<UnityEngine.Object>(KawaiiMenuColorizerOps.CollectMenus(avatar.expressionsMenu).Cast<UnityEngine.Object>());
            if (avatar.expressionParameters != null) files.Add(avatar.expressionParameters);
            AnimatorController fx = FindFx(avatar, out _);
            if (fx != null) files.Add(fx);
            foreach (UnityEngine.Object file in files) SaveFile(file);
        }

        private static void SaveFile(UnityEngine.Object file)
        {
            if (IsLocked(file)) return;
#if UNITY_2020_3_OR_NEWER
            AssetDatabase.SaveAssetIfDirty(file);
#else
            if (EditorUtility.IsDirty(file)) AssetDatabase.SaveAssets();
#endif
        }

        // ── the avatar's files ───────────────────────────────────────────────────────────────────────────────────

        public static string FolderOf(VRCAvatarDescriptor avatar) => KawaiiStudioPaths.OutputFolder(OutputRoot, avatar.gameObject.name);

        /// <summary>The FX controller of the avatar. <paramref name="problem"/> says why it cannot be edited; both null means there is none yet.</summary>
        public static AnimatorController FindFx(VRCAvatarDescriptor avatar, out string problem)
        {
            problem = null;
            if (avatar == null || avatar.baseAnimationLayers == null) return null;
            foreach (VRCAvatarDescriptor.CustomAnimLayer layer in avatar.baseAnimationLayers)
            {
                if (layer.type != VRCAvatarDescriptor.AnimLayerType.FX || layer.isDefault || layer.animatorController == null) continue;
                var controller = layer.animatorController as AnimatorController;
                if (controller == null)
                    problem = TF("The FX slot of this avatar holds '{0}', which is not a plain Animator Controller. Nothing can be added to it.", layer.animatorController.name);
                else if (IsLocked(controller))
                    problem = LockedText(controller);
                return controller;
            }
            return null;
        }

        /// <summary>Gives the avatar the menu and the parameter list it lacks (VRChat wants both or none).</summary>
        public static RadialResult CreateFiles(VRCAvatarDescriptor avatar)
        {
            Undo.RecordObject(avatar, "Create the menu");
            string folder = FolderOf(avatar);
            avatar.customExpressions = true;
            if (avatar.expressionsMenu == null) avatar.expressionsMenu = CreateAsset<VRCExpressionsMenu>(folder, "Menu");
            if (avatar.expressionParameters == null)
            {
                var list = CreateAsset<VRCExpressionParameters>(folder, "Parameters");
                list.parameters = new ExpressionParameter[0];
                EditorUtility.SetDirty(list);
                avatar.expressionParameters = list;
            }
            Changed(avatar);
            return RadialResult.Done(T("The menu is ready."));
        }

        private static T CreateAsset<T>(string folder, string name) where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + KawaiiStudioPaths.SafeName(name) + ".asset"));
            return asset;
        }

        private static void Changed(UnityEngine.Object target)
        {
            EditorUtility.SetDirty(target);
            if (!EditorUtility.IsPersistent(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }

        private static AnimatorController EnsureFx(VRCAvatarDescriptor avatar, out string problem)
        {
            AnimatorController fx = FindFx(avatar, out problem);
            if (fx != null || problem != null) return problem == null ? fx : null;

            fx = AnimatorController.CreateAnimatorControllerAtPath(AssetDatabase.GenerateUniqueAssetPath(FolderOf(avatar) + "/FX.controller"));
            Undo.RecordObject(avatar, "Create the FX controller");
            avatar.customizeAnimationLayers = true;
            var layers = new List<VRCAvatarDescriptor.CustomAnimLayer>(avatar.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]);
            if (layers.Count == 0)
            {
                var animator = avatar.GetComponent<Animator>();
                bool human = animator != null && animator.isHuman;
                layers.Add(DefaultLayer(VRCAvatarDescriptor.AnimLayerType.Base));
                if (human) { layers.Add(DefaultLayer(VRCAvatarDescriptor.AnimLayerType.Additive)); layers.Add(DefaultLayer(VRCAvatarDescriptor.AnimLayerType.Gesture)); }
                layers.Add(DefaultLayer(VRCAvatarDescriptor.AnimLayerType.Action));
            }
            int at = layers.FindIndex(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            VRCAvatarDescriptor.CustomAnimLayer slot = at >= 0 ? layers[at] : DefaultLayer(VRCAvatarDescriptor.AnimLayerType.FX);
            slot.isDefault = false;
            slot.animatorController = fx;
            if (at >= 0) layers[at] = slot; else layers.Add(slot);
            avatar.baseAnimationLayers = layers.ToArray();
            Changed(avatar);
            return fx;
        }

        private static VRCAvatarDescriptor.CustomAnimLayer DefaultLayer(VRCAvatarDescriptor.AnimLayerType type)
            => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = true, isEnabled = true };

        // ── parameters ───────────────────────────────────────────────────────────────────────────────────────────

        public static int MaxBits => VRCExpressionParameters.MAX_PARAMETER_COST;
        public static int Bits(ValueType type) => type == ValueType.Bool ? 1 : 8;
        public static int UsedBits(VRCExpressionParameters list) => list == null || list.parameters == null ? 0 : list.parameters.Where(p => p != null && !string.IsNullOrEmpty(p.name) && IsSynced(p)).Sum(p => Bits(p.valueType));

        // older avatar SDKs have no "synced" choice: every parameter is synced there
        private static readonly FieldInfo SyncedField = typeof(ExpressionParameter).GetField("networkSynced");
        public static bool IsSynced(ExpressionParameter p) => SyncedField == null || (bool)SyncedField.GetValue(p);
        private static void SetSyncedField(ExpressionParameter p, bool value) { if (SyncedField != null) SyncedField.SetValue(p, value); }

        public static ExpressionParameter FindParameter(VRCAvatarDescriptor avatar, string name)
        {
            VRCExpressionParameters list = avatar != null ? avatar.expressionParameters : null;
            return list == null || list.parameters == null || string.IsNullOrEmpty(name) ? null : list.parameters.FirstOrDefault(p => p != null && p.name == name);
        }

        private static string NoRoom(VRCAvatarDescriptor avatar, int wanted)
        {
            int free = MaxBits - UsedBits(avatar.expressionParameters);
            return wanted <= free ? null : TF("Not enough parameter memory: {0} bit(s) needed, {1} left out of {2}. Make a parameter local, or remove one.", wanted, Mathf.Max(0, free), MaxBits);
        }

        public static RadialResult AddParameter(VRCAvatarDescriptor avatar, string name, ValueType type, float start, bool saved, bool synced)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0) return RadialResult.Refused(T("Give the parameter a name."));
            if (Reserved.Contains(name)) return RadialResult.Refused(TF("'{0}' is a name VRChat keeps for itself.", name));
            VRCExpressionParameters list = avatar.expressionParameters;
            if (list == null) { CreateFiles(avatar); list = avatar.expressionParameters; }
            if (IsLocked(list)) return RadialResult.Refused(LockedText(list));
            if (FindParameter(avatar, name) != null) return RadialResult.Refused(TF("The parameter '{0}' already exists.", name));
            string full = synced ? NoRoom(avatar, Bits(type)) : null;
            if (full != null) return RadialResult.Refused(full);

            Undo.RecordObject(list, "Add a parameter");
            var added = new ExpressionParameter { name = name, valueType = type, defaultValue = start, saved = saved };
            SetSyncedField(added, synced);
            list.parameters = (list.parameters ?? new ExpressionParameter[0]).Concat(new[] { added }).ToArray();
            EditorUtility.SetDirty(list);
            return RadialResult.Done(TF("Parameter '{0}' added.", name));
        }

        public static RadialResult SetSaved(VRCAvatarDescriptor avatar, string name, bool saved) => EditParameter(avatar, name, p => p.saved = saved);

        public static RadialResult SetSynced(VRCAvatarDescriptor avatar, string name, bool synced)
        {
            ExpressionParameter p = FindParameter(avatar, name);
            string full = p != null && synced && !IsSynced(p) ? NoRoom(avatar, Bits(p.valueType)) : null;
            return full != null ? RadialResult.Refused(full) : EditParameter(avatar, name, x => SetSyncedField(x, synced));
        }

        /// <summary>
        /// The value the avatar starts with. When this tool made the toggle, its layer and the objects in the scene follow, so the
        /// avatar looks the same before and after its animator starts.
        /// </summary>
        public static RadialResult SetStart(VRCAvatarDescriptor avatar, string name, float start)
        {
            RadialResult r = EditParameter(avatar, name, p => p.defaultValue = start);
            AnimatorController fx = FindFx(avatar, out string problem);
            if (!r.ok || fx == null || problem != null) return r;

            List<RadialToggleLayer> mine = OwnLayers(fx, name);
            if (mine.Count == 0) return r;
            SetAnimatorStart(fx, name, start);
            foreach (RadialToggleLayer layer in mine)
            {
                bool isOn = Mathf.Abs(ValueOf(layer) - start) < 0.01f;
                Undo.RegisterCompleteObjectUndo(layer.machine, "Start value");
                layer.machine.defaultState = isOn ? layer.on : layer.off;
                EditorUtility.SetDirty(layer.machine);
                foreach (KeyValuePair<string, bool> o in layer.Objects()) ShowInScene(avatar.transform.Find(o.Key), o.Value == isOn);
            }
            return r;
        }

        private static void ShowInScene(Transform t, bool shown)
        {
            if (t == null || t.gameObject.activeSelf == shown) return;
            Undo.RecordObject(t.gameObject, "Start value");
            t.gameObject.SetActive(shown);
            Changed(t.gameObject);
        }

        private static RadialResult EditParameter(VRCAvatarDescriptor avatar, string name, Action<ExpressionParameter> edit)
        {
            ExpressionParameter p = FindParameter(avatar, name);
            if (p == null) return RadialResult.Refused(TF("'{0}' is not in the avatar's parameter list.", name));
            VRCExpressionParameters list = avatar.expressionParameters;
            if (IsLocked(list)) return RadialResult.Refused(LockedText(list));
            Undo.RecordObject(list, "Change a parameter");
            edit(p);
            EditorUtility.SetDirty(list);
            return RadialResult.Done(null);
        }

        /// <summary>A file of a package (SDK, GoGo Loco...) is shared by every avatar and replaced by the next update: it is never written to.</summary>
        public static bool IsLocked(UnityEngine.Object file)
        {
            string path = file != null ? AssetDatabase.GetAssetPath(file) : null;
            return !string.IsNullOrEmpty(path) && !path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase);
        }

        internal static string LockedText(UnityEngine.Object file) => TF("'{0}' belongs to a package: the next update would erase the change. Copy it into Assets and use the copy.", file.name);

        /// <summary>A name nothing uses yet: not the parameter list, not a controller of the avatar, not VRChat, not one of our layers.</summary>
        public static string FreeName(VRCAvatarDescriptor avatar, string wanted)
        {
            wanted = string.IsNullOrWhiteSpace(wanted) ? "Toggle" : wanted.Trim();
            var taken = new HashSet<string>(Reserved, StringComparer.OrdinalIgnoreCase) { "VRCEmote", "VRCFaceBlendH", "VRCFaceBlendV" };
            if (avatar.expressionParameters != null && avatar.expressionParameters.parameters != null)
                foreach (ExpressionParameter p in avatar.expressionParameters.parameters) if (p != null && p.name != null) taken.Add(p.name);
            foreach (AnimatorController c in Controllers(avatar))
            {
                foreach (AnimatorControllerParameter p in c.parameters) taken.Add(p.name);
                foreach (AnimatorControllerLayer l in c.layers) if (l.name.StartsWith(LayerPrefix, StringComparison.Ordinal)) taken.Add(l.name.Substring(LayerPrefix.Length));
            }
            string name = wanted;
            for (int i = 2; taken.Contains(name); i++) name = wanted + " " + i;
            return name;
        }

        /// <summary>Every plain controller of the avatar, FX and the others.</summary>
        private static IEnumerable<AnimatorController> Controllers(VRCAvatarDescriptor avatar)
            => (avatar.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]).Concat(avatar.specialAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0])
                .Where(l => !l.isDefault).Select(l => l.animatorController as AnimatorController).Where(c => c != null).Distinct();

        // ── reading the animator ─────────────────────────────────────────────────────────────────────────────────

        internal static bool IsActiveBinding(EditorCurveBinding b) => b.type == typeof(GameObject) && b.propertyName == "m_IsActive";

        internal static float EndValue(AnimationClip clip, EditorCurveBinding b)
        {
            AnimationCurve curve = AnimationUtility.GetEditorCurve(clip, b);
            return curve == null || curve.length == 0 ? 0f : curve.keys[curve.length - 1].value;
        }

        internal static IEnumerable<AnimatorStateMachine> Machines(AnimatorStateMachine machine)
        {
            if (machine == null) yield break;
            yield return machine;
            foreach (ChildAnimatorStateMachine child in machine.stateMachines)
                foreach (AnimatorStateMachine m in Machines(child.stateMachine)) yield return m;
        }

        private static IEnumerable<AnimatorTransitionBase> Transitions(AnimatorStateMachine machine)
        {
            foreach (AnimatorStateMachine m in Machines(machine))
            {
                foreach (AnimatorStateTransition t in m.anyStateTransitions) yield return t;
                foreach (AnimatorTransition t in m.entryTransitions) yield return t;
                foreach (ChildAnimatorState s in m.states) foreach (AnimatorStateTransition t in s.state.transitions) yield return t;
                foreach (ChildAnimatorStateMachine c in m.stateMachines) foreach (AnimatorTransition t in m.GetStateMachineTransitions(c.stateMachine)) yield return t;
            }
        }

        private static bool Reads(Motion motion, string parameter)
        {
            var tree = motion as BlendTree;
            if (tree == null) return false;
            if (tree.blendType != BlendTreeType.Direct && (tree.blendParameter == parameter || (tree.blendType != BlendTreeType.Simple1D && tree.blendParameterY == parameter))) return true;
            return tree.children.Any(c => (tree.blendType == BlendTreeType.Direct && c.directBlendParameter == parameter) || Reads(c.motion, parameter));
        }

        private static bool Reads(AnimatorStateMachine machine, string parameter)
        {
            if (Transitions(machine).Any(t => t != null && t.conditions.Any(c => c.parameter == parameter))) return true;
            foreach (AnimatorStateMachine m in Machines(machine))
                foreach (ChildAnimatorState child in m.states)
                {
                    AnimatorState s = child.state;
                    if ((s.timeParameterActive && s.timeParameter == parameter) || (s.speedParameterActive && s.speedParameter == parameter) ||
                        (s.mirrorParameterActive && s.mirrorParameter == parameter) || (s.cycleOffsetParameterActive && s.cycleOffsetParameter == parameter) || Reads(s.motion, parameter))
                        return true;
                }
            return false;
        }

        private static bool Fits(AnimatorCondition c, float value)
        {
            switch (c.mode)
            {
                case AnimatorConditionMode.If: return value > 0.5f;
                case AnimatorConditionMode.IfNot: return value <= 0.5f;
                case AnimatorConditionMode.Greater: return value > c.threshold;
                case AnimatorConditionMode.Less: return value < c.threshold;
                case AnimatorConditionMode.Equals: return Mathf.Abs(value - c.threshold) < 0.01f;
                default: return Mathf.Abs(value - c.threshold) >= 0.01f;
            }
        }

        /// <summary>The states a layer can be in because the parameter has this value.</summary>
        private static IEnumerable<AnimatorState> StatesFor(AnimatorStateMachine machine, string parameter, float value)
        {
            var seen = new HashSet<AnimatorState>();
            foreach (AnimatorTransitionBase t in Transitions(machine))
            {
                if (t == null) continue;
                AnimatorCondition[] about = t.conditions.Where(c => c.parameter == parameter).ToArray();
                if (about.Length == 0 || !about.All(c => Fits(c, value))) continue;
                AnimatorState state = t.destinationState != null ? t.destinationState : t.destinationStateMachine != null ? t.destinationStateMachine.defaultState : null;
                if (state != null && seen.Add(state)) yield return state;
            }
        }

        /// <summary>What the FX controller does when this button is on.</summary>
        public static RadialWiring Wiring(VRCAvatarDescriptor avatar, Control control)
        {
            var wiring = new RadialWiring();
            AnimatorController fx = FindFx(avatar, out _);
            string parameter = MainParameter(control);
            if (fx == null || string.IsNullOrEmpty(parameter)) return wiring;
            wiring.own = OwnLayer(fx, parameter, control.value);
            bool onOff = control.type == ControlType.Toggle || control.type == ControlType.Button;
            foreach (AnimatorControllerLayer layer in fx.layers)
            {
                AnimatorStateMachine machine = MachineOf(fx, layer);
                if (machine == null || !Reads(machine, parameter)) continue;
                if (AsOwn(fx, layer) == null) wiring.others.Add(layer.name);
                if (!onOff) continue;
                foreach (AnimatorState state in StatesFor(machine, parameter, control.value))
                {
                    var clip = state.motion as AnimationClip;
                    if (clip == null) continue;
                    foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (!IsActiveBinding(b)) continue;
                        if (avatar.transform.Find(b.path) == null) { if (!wiring.missing.Contains(b.path)) wiring.missing.Add(b.path); }
                        else if (EndValue(clip, b) > 0.5f && !wiring.shown.Contains(b.path)) wiring.shown.Add(b.path);
                    }
                }
            }
            return wiring;
        }

        /// <summary>The parameter that matters for a button: the dial of a radial, the value of the others.</summary>
        public static string MainParameter(Control control)
        {
            if (control == null) return null;
            if (control.type == ControlType.RadialPuppet || control.type == ControlType.TwoAxisPuppet || control.type == ControlType.FourAxisPuppet)
                return control.subParameters != null && control.subParameters.Length > 0 && control.subParameters[0] != null ? control.subParameters[0].name : null;
            return control.parameter != null ? control.parameter.name : null;
        }

        private static AnimatorStateMachine MachineOf(AnimatorController fx, AnimatorControllerLayer layer)
            => layer.syncedLayerIndex >= 0 && layer.syncedLayerIndex < fx.layers.Length ? fx.layers[layer.syncedLayerIndex].stateMachine : layer.stateMachine;

        // ── our own toggle layers ────────────────────────────────────────────────────────────────────────────────

        private static string OwnName(string parameter, AnimatorControllerParameterType type, float value)
            => LayerPrefix + parameter + (type == AnimatorControllerParameterType.Bool ? string.Empty : " = " + Mathf.RoundToInt(value));

        /// <summary>
        /// The layer as one of ours, or null. The name is not enough: it must still be the two states and the two clips this tool
        /// made. A layer somebody rebuilt by hand is theirs from then on.
        /// </summary>
        private static RadialToggleLayer AsOwn(AnimatorController fx, AnimatorControllerLayer layer)
        {
            AnimatorStateMachine machine = layer.stateMachine;
            if (machine == null || layer.syncedLayerIndex >= 0 || !layer.name.StartsWith(LayerPrefix, StringComparison.Ordinal)) return null;
            ChildAnimatorState[] states = machine.states;
            if (states.Length != 2 || machine.stateMachines.Length != 0 || machine.anyStateTransitions.Length != 0 || machine.entryTransitions.Length != 0) return null;
            AnimatorState off = states.Select(s => s.state).FirstOrDefault(s => s.name == "Off"), on = states.Select(s => s.state).FirstOrDefault(s => s.name == "On");
            if (off == null || on == null || off.transitions.Length != 1 || on.transitions.Length != 1) return null;
            if (off.transitions[0].conditions.Length != 1 || on.transitions[0].conditions.Length != 1) return null;
            var offClip = off.motion as AnimationClip;
            var onClip = on.motion as AnimationClip;
            string file = AssetDatabase.GetAssetPath(fx);
            if (offClip == null || onClip == null || AssetDatabase.GetAssetPath(offClip) != file || AssetDatabase.GetAssetPath(onClip) != file) return null;
            return new RadialToggleLayer { controller = fx, layerName = layer.name, machine = machine, off = off, on = on, offClip = offClip, onClip = onClip };
        }

        private static float ValueOf(RadialToggleLayer layer)
        {
            AnimatorCondition c = layer.off.transitions[0].conditions[0];
            return c.mode == AnimatorConditionMode.If ? 1f : c.threshold;
        }

        private static List<RadialToggleLayer> OwnLayers(AnimatorController fx, string parameter)
            => fx.layers.Select(l => AsOwn(fx, l)).Where(o => o != null && o.off.transitions[0].conditions[0].parameter == parameter).ToList();

        public static RadialToggleLayer OwnLayer(AnimatorController fx, string parameter, float value)
            => fx == null ? null : OwnLayers(fx, parameter).FirstOrDefault(o => Mathf.Abs(ValueOf(o) - value) < 0.01f);

        /// <summary>The Write Defaults choice most of the avatar's states already use: a toggle has to follow it.</summary>
        public static bool WriteDefaults(AnimatorController fx)
        {
            int on = 0, off = 0;
            foreach (AnimatorControllerLayer layer in fx.layers)
            {
                if (layer.syncedLayerIndex >= 0 || layer.blendingMode == AnimatorLayerBlendingMode.Additive || layer.stateMachine == null) continue;
                foreach (AnimatorStateMachine m in Machines(layer.stateMachine))
                    foreach (ChildAnimatorState s in m.states)
                    {
                        // a direct blend tree is on in every setup, it says nothing about the avatar
                        if (s.state.motion is BlendTree) continue;
                        if (s.state.writeDefaultValues) on++; else off++;
                    }
            }
            return on > off;
        }

        private static AnimatorControllerParameter AnimatorParameter(AnimatorController fx, string name) => fx.parameters.FirstOrDefault(p => p.name == name);

        private static void SetAnimatorStart(AnimatorController fx, string name, float start)
        {
            AnimatorControllerParameter[] all = fx.parameters;
            AnimatorControllerParameter p = all.FirstOrDefault(x => x.name == name);
            if (p == null) return;
            Undo.RegisterCompleteObjectUndo(fx, "Start value");
            p.defaultBool = start > 0.5f;
            p.defaultInt = Mathf.RoundToInt(start);
            p.defaultFloat = start;
            fx.parameters = all;
            EditorUtility.SetDirty(fx);
        }

        private static RadialToggleLayer BuildLayer(AnimatorController fx, string parameter, AnimatorControllerParameterType type, float value, float start, IEnumerable<KeyValuePair<string, bool>> objects)
        {
            bool writeDefaults = WriteDefaults(fx);
            Undo.RegisterCompleteObjectUndo(fx, "Add a toggle");
            if (AnimatorParameter(fx, parameter) == null)
                fx.AddParameter(new AnimatorControllerParameter { name = parameter, type = type, defaultBool = start > 0.5f, defaultInt = Mathf.RoundToInt(start), defaultFloat = start });
            fx.AddLayer(OwnName(parameter, type, value));
            AnimatorControllerLayer[] layers = fx.layers;
            layers[layers.Length - 1].defaultWeight = 1f;
            fx.layers = layers;
            AnimatorStateMachine machine = layers[layers.Length - 1].stateMachine;

            AnimationClip offClip = NewClip(fx, parameter, type, value, "Off"), onClip = NewClip(fx, parameter, type, value, "On");
            // the state the avatar starts in is added first: Unity takes the first one as the default when Ctrl+Y rebuilds the layer
            bool startsOn = Mathf.Abs(value - start) < 0.01f;
            AnimatorState first = machine.AddState(startsOn ? "On" : "Off", new Vector3(300f, startsOn ? 160f : 60f));
            AnimatorState second = machine.AddState(startsOn ? "Off" : "On", new Vector3(300f, startsOn ? 60f : 160f));
            AnimatorState on = startsOn ? first : second, off = startsOn ? second : first;
            Editing(machine, off, on);
            off.motion = offClip; on.motion = onClip;
            off.writeDefaultValues = on.writeDefaultValues = writeDefaults;
            bool isBool = type == AnimatorControllerParameterType.Bool;
            Link(off, on, parameter, isBool ? AnimatorConditionMode.If : AnimatorConditionMode.Equals, isBool ? 0f : value);
            Link(on, off, parameter, isBool ? AnimatorConditionMode.IfNot : AnimatorConditionMode.NotEqual, isBool ? 0f : value);
            machine.defaultState = first;
            var layer = new RadialToggleLayer { controller = fx, layerName = layers[layers.Length - 1].name, machine = machine, off = off, on = on, offClip = offClip, onClip = onClip };
            foreach (KeyValuePair<string, bool> o in objects) WriteObject(layer, o.Key, o.Value);
            foreach (UnityEngine.Object part in new UnityEngine.Object[] { off, on, machine, fx }) EditorUtility.SetDirty(part);
            return layer;
        }

        // Ctrl+Y brings a new object back as it was when Unity registered it, empty: what is written afterwards needs its own record
        private static void Editing(params UnityEngine.Object[] made) => Undo.RegisterCompleteObjectUndo(made, "Add a toggle");

        // the clips live inside the controller file: they come and go with the toggle, and Ctrl+Z takes them back too
        private static AnimationClip NewClip(AnimatorController fx, string parameter, AnimatorControllerParameterType type, float value, string state)
        {
            var clip = new AnimationClip { name = OwnName(parameter, type, value).Substring(LayerPrefix.Length) + " " + state };
            AssetDatabase.AddObjectToAsset(clip, fx);
            Undo.RegisterCreatedObjectUndo(clip, "Add a toggle");
            return clip;
        }

        private static void Link(AnimatorState from, AnimatorState to, string parameter, AnimatorConditionMode mode, float threshold)
        {
            AnimatorStateTransition t = from.AddTransition(to);
            Editing(t);
            t.hasExitTime = false;
            t.exitTime = 0f;
            t.duration = 0f;
            t.hasFixedDuration = true;
            t.AddCondition(mode, threshold, parameter);
        }

        private static void WriteObject(RadialToggleLayer layer, string path, bool? shownWhenOn)
        {
            // a float curve, like the ones Unity records: a "discrete" one is saved without complaint and then never played
            EditorCurveBinding b = EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive");
            Undo.RegisterCompleteObjectUndo(new UnityEngine.Object[] { layer.onClip, layer.offClip }, "Change a toggle");
            AnimationUtility.SetEditorCurve(layer.onClip, b, shownWhenOn == null ? null : AnimationCurve.Constant(0f, 1f / 60f, shownWhenOn.Value ? 1f : 0f));
            AnimationUtility.SetEditorCurve(layer.offClip, b, shownWhenOn == null ? null : AnimationCurve.Constant(0f, 1f / 60f, shownWhenOn.Value ? 0f : 1f));
            EditorUtility.SetDirty(layer.onClip);
            EditorUtility.SetDirty(layer.offClip);
        }

        private static void DeleteLayer(RadialToggleLayer own)
        {
            AnimatorController fx = own.controller;
            int at = Array.FindIndex(fx.layers, l => l.stateMachine == own.machine);
            if (at < 0) return;
            AnimationClip off = own.offClip, on = own.onClip;
            Undo.RegisterCompleteObjectUndo(fx, "Remove a toggle");
            fx.RemoveLayer(at);
            foreach (AnimationClip clip in new[] { off, on }) if (clip != null) Undo.DestroyObjectImmediate(clip);
            EditorUtility.SetDirty(fx);
        }

        // ── toggles ──────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The path of an object the avatar can show and hide, or null with the reason.</summary>
        private static string PathOf(VRCAvatarDescriptor avatar, GameObject target, out string problem)
        {
            problem = null;
            if (target == null) { problem = T("Choose an object of the avatar."); return null; }
            if (EditorUtility.IsPersistent(target)) { problem = T("This is a file of the project: place the object in the scene first."); return null; }
            if (target.transform == avatar.transform) { problem = T("The avatar itself cannot be switched off."); return null; }
            if (!target.transform.IsChildOf(avatar.transform)) { problem = TF("'{0}' is not inside the avatar.", target.name); return null; }
            string path = AnimationUtility.CalculateTransformPath(target.transform, avatar.transform);
            if (avatar.transform.Find(path) != target.transform) problem = TF("Another object has the same path as '{0}': rename one of them first.", target.name);
            return problem == null ? path : null;
        }

        /// <summary>Adds a button that shows and hides these objects, with its parameter and its animator layer.</summary>
        public static RadialResult AddObjectToggle(VRCAvatarDescriptor avatar, VRCExpressionsMenu menu, IList<GameObject> targets, out int index)
        {
            index = -1;
            string refused = CannotAdd(menu);
            if (refused != null) return RadialResult.Refused(refused);
            var paths = new List<string>();
            foreach (GameObject target in targets)
            {
                string path = PathOf(avatar, target, out string problem);
                if (path == null) return RadialResult.Refused(problem);
                if (!paths.Contains(path)) paths.Add(path);
            }
            if (paths.Count == 0) return RadialResult.Refused(T("Choose an object of the avatar."));
            FindFx(avatar, out string fxProblem);
            if (fxProblem != null) return RadialResult.Refused(fxProblem);

            bool shown = targets[0].activeSelf;
            string label = targets[0].name.Trim(), name = FreeName(avatar, label);
            RadialResult added = AddParameter(avatar, name, ValueType.Bool, shown ? 1f : 0f, true, true);
            if (!added.ok) return added;
            AnimatorController fx = EnsureFx(avatar, out _);
            BuildLayer(fx, name, AnimatorControllerParameterType.Bool, 1f, shown ? 1f : 0f, paths.Select(p => new KeyValuePair<string, bool>(p, true)));
            foreach (string path in paths) ShowInScene(avatar.transform.Find(path), shown);
            index = Insert(menu, new Control { name = label, type = ControlType.Toggle, value = 1f, parameter = new MenuParameter { name = name } });
            return RadialResult.Done(TF("'{0}' is on the menu: its parameter and its animator layer are made.", label));
        }

        /// <summary>
        /// Adds an object to what a toggle shows or hides. A toggle without any layer gets one; a parameter another layer already
        /// uses is left alone.
        /// </summary>
        public static RadialResult LinkObject(VRCAvatarDescriptor avatar, Control control, GameObject target, bool shownWhenOn)
        {
            if (control == null || (control.type != ControlType.Toggle && control.type != ControlType.Button)) return RadialResult.Refused(T("Only a toggle or a button can switch an object."));
            string path = PathOf(avatar, target, out string problem);
            if (path == null) return RadialResult.Refused(problem);
            string parameter = control.parameter != null ? control.parameter.name : null;
            FindFx(avatar, out problem);
            if (problem != null) return RadialResult.Refused(problem);
            if (string.IsNullOrEmpty(parameter))
            {
                // an empty button gets its own parameter, and the object keeps the look it has now
                VRCExpressionsMenu page = KawaiiMenuColorizerOps.CollectMenus(avatar.expressionsMenu).FirstOrDefault(m => m.controls != null && m.controls.Contains(control));
                if (page == null || IsLocked(page)) return RadialResult.Refused(T("Choose the parameter of this button first."));
                parameter = FreeName(avatar, KawaiiMenuRichText.StripTags(control.name));
                RadialResult made = AddParameter(avatar, parameter, ValueType.Bool, target.activeSelf == shownWhenOn ? 1f : 0f, true, true);
                if (!made.ok) return made;
                Undo.RegisterCompleteObjectUndo(page, "Change a button");
                control.parameter = new MenuParameter { name = parameter };
                control.value = 1f;
                EditorUtility.SetDirty(page);
            }

            RadialWiring wiring = Wiring(avatar, control);
            if (wiring.own == null)
            {
                if (wiring.others.Count > 0)
                    return RadialResult.Refused(TF("'{0}' already drives the layer '{1}', made by hand or by another tool: it is left as it is. Add the object there, or give this button a new parameter.", parameter, wiring.others[0]));
                ExpressionParameter p = FindParameter(avatar, parameter);
                if (p == null) return RadialResult.Refused(TF("'{0}' is not in the avatar's parameter list.", parameter));
                if (p.valueType == ValueType.Float) return RadialResult.Refused(T("This parameter is a Float: an object needs a Bool or an Int."));
                var type = p.valueType == ValueType.Bool ? AnimatorControllerParameterType.Bool : AnimatorControllerParameterType.Int;
                AnimatorController fx = EnsureFx(avatar, out _);
                AnimatorControllerParameter known = AnimatorParameter(fx, parameter);
                if (known != null && known.type != type)
                    return RadialResult.Refused(TF("'{0}' is a {1} in the FX controller and a {2} in the menu parameters: give this button a new parameter.", parameter, known.type, p.valueType));
                BuildLayer(fx, parameter, type, control.value, p.defaultValue, new[] { new KeyValuePair<string, bool>(path, shownWhenOn) });
            }
            else WriteObject(wiring.own, path, shownWhenOn);

            ExpressionParameter list = FindParameter(avatar, parameter);
            if (list != null) ShowInScene(target.transform, shownWhenOn == Mathf.Abs(list.defaultValue - control.value) < 0.01f);
            return RadialResult.Done(TF("'{0}' now follows this button.", target.name));
        }

        /// <summary>Shown when on, hidden when on, or (null) no longer part of the toggle.</summary>
        public static RadialResult SetObject(VRCAvatarDescriptor avatar, RadialToggleLayer own, string path, bool? shownWhenOn)
        {
            WriteObject(own, path, shownWhenOn);
            string parameter = own.off.transitions[0].conditions[0].parameter;
            ExpressionParameter p = FindParameter(avatar, parameter);
            if (p != null && shownWhenOn != null) ShowInScene(avatar.transform.Find(path), shownWhenOn.Value == Mathf.Abs(p.defaultValue - ValueOf(own)) < 0.01f);
            return RadialResult.Done(null);
        }

        // ── menu pages ───────────────────────────────────────────────────────────────────────────────────────────

        public static int MaxControls => VRCExpressionsMenu.MAX_CONTROLS;

        public static string CannotAdd(VRCExpressionsMenu menu)
        {
            if (menu == null) return T("This avatar has no menu yet.");
            if (IsLocked(menu)) return LockedText(menu);
            return menu.controls != null && menu.controls.Count >= MaxControls ? TF("This page is full: VRChat allows {0} buttons. Add a submenu to have more.", MaxControls) : null;
        }

        private static int Insert(VRCExpressionsMenu menu, Control control)
        {
            Undo.RegisterCompleteObjectUndo(menu, "Add a button");
            if (menu.controls == null) menu.controls = new List<Control>();
            Shape(control);
            menu.controls.Add(control);
            EditorUtility.SetDirty(menu);
            return menu.controls.Count - 1;
        }

        /// <summary>Gives a control the number of parameters and labels VRChat's own editor gives its type.</summary>
        public static void Shape(Control control)
        {
            int parameters = control.type == ControlType.RadialPuppet ? 1 : control.type == ControlType.TwoAxisPuppet ? 2 : control.type == ControlType.FourAxisPuppet ? 4 : 0;
            int labels = control.type == ControlType.TwoAxisPuppet || control.type == ControlType.FourAxisPuppet ? 4 : 0;
            if (control.parameter == null) control.parameter = new MenuParameter { name = string.Empty };
            MenuParameter[] p = control.subParameters ?? new MenuParameter[0];
            if (p.Length != parameters) Array.Resize(ref p, parameters);
            for (int i = 0; i < p.Length; i++) if (p[i] == null) p[i] = new MenuParameter { name = string.Empty };
            control.subParameters = p;
            Control.Label[] l = control.labels ?? new Control.Label[0];
            if (l.Length != labels) Array.Resize(ref l, labels);
            control.labels = l;
        }

        public static RadialResult AddControl(VRCExpressionsMenu menu, string label, ControlType type, out int index)
        {
            index = -1;
            string refused = CannotAdd(menu);
            if (refused != null) return RadialResult.Refused(refused);
            index = Insert(menu, new Control { name = label, type = type, value = 1f });
            return RadialResult.Done(null);
        }

        /// <summary>Adds a submenu: an existing menu file, or a new empty one when <paramref name="page"/> is null.</summary>
        public static RadialResult AddSubmenu(VRCAvatarDescriptor avatar, VRCExpressionsMenu menu, string label, VRCExpressionsMenu page, out int index)
        {
            index = -1;
            string refused = CannotAdd(menu);
            if (refused != null) return RadialResult.Refused(refused);
            if (page != null && KawaiiMenuColorizerOps.CollectMenus(page).Contains(menu)) return RadialResult.Refused(T("This menu already leads here: it would open itself."));
            if (page == null) page = NewPage(avatar, label);
            index = Insert(menu, new Control { name = label, type = ControlType.SubMenu, value = 1f, subMenu = page });
            return RadialResult.Done(null);
        }

        public static VRCExpressionsMenu NewPage(VRCAvatarDescriptor avatar, string name) => CreateAsset<VRCExpressionsMenu>(FolderOf(avatar), name);

        public static RadialResult EditControl(VRCExpressionsMenu menu, int index, Action<Control> edit)
        {
            if (menu == null || menu.controls == null || index < 0 || index >= menu.controls.Count) return RadialResult.Refused(null);
            if (IsLocked(menu)) return RadialResult.Refused(LockedText(menu));
            Undo.RegisterCompleteObjectUndo(menu, "Change a button");
            edit(menu.controls[index]);
            Shape(menu.controls[index]);
            EditorUtility.SetDirty(menu);
            return RadialResult.Done(null);
        }

        public static RadialResult Move(VRCExpressionsMenu menu, int from, int to)
        {
            if (menu == null || menu.controls == null || from == to || from < 0 || to < 0 || from >= menu.controls.Count || to >= menu.controls.Count) return RadialResult.Refused(null);
            if (IsLocked(menu)) return RadialResult.Refused(LockedText(menu));
            Undo.RegisterCompleteObjectUndo(menu, "Move a button");
            Control moved = menu.controls[from];
            menu.controls.RemoveAt(from);
            menu.controls.Insert(to, moved);
            EditorUtility.SetDirty(menu);
            return RadialResult.Done(null);
        }

        /// <summary>Takes a button to another page of the menu.</summary>
        public static RadialResult MoveToPage(VRCExpressionsMenu from, int index, VRCExpressionsMenu to)
        {
            string refused = CannotAdd(to);
            if (refused != null) return RadialResult.Refused(refused);
            if (from == null || from.controls == null || index < 0 || index >= from.controls.Count || from == to) return RadialResult.Refused(null);
            if (IsLocked(from)) return RadialResult.Refused(LockedText(from));
            Control moved = from.controls[index];
            if (moved.type == ControlType.SubMenu && moved.subMenu != null && KawaiiMenuColorizerOps.CollectMenus(moved.subMenu).Contains(to))
                return RadialResult.Refused(T("This menu already leads here: it would open itself."));
            Undo.RegisterCompleteObjectUndo(from, "Move a button");
            from.controls.RemoveAt(index);
            EditorUtility.SetDirty(from);
            Insert(to, moved);
            return RadialResult.Done(TF("'{0}' moved to '{1}'.", KawaiiMenuRichText.StripTags(moved.name), to.name));
        }

        /// <summary>True when no other button of the avatar uses the parameter.</summary>
        private static bool LastUser(VRCAvatarDescriptor avatar, Control control, string parameter)
            => !KawaiiMenuColorizerOps.CollectMenus(avatar.expressionsMenu).Where(m => m.controls != null).SelectMany(m => m.controls)
                .Any(c => c != null && c != control && ((c.parameter != null && c.parameter.name == parameter) || (c.subParameters != null && c.subParameters.Any(p => p != null && p.name == parameter))));

        /// <summary>
        /// Removes a button. With <paramref name="withToggle"/>, the layer this tool made for it goes too, and its parameter when
        /// nothing else uses it.
        /// </summary>
        public static RadialResult RemoveControl(VRCAvatarDescriptor avatar, VRCExpressionsMenu menu, int index, bool withToggle)
        {
            if (menu == null || menu.controls == null || index < 0 || index >= menu.controls.Count) return RadialResult.Refused(null);
            if (IsLocked(menu)) return RadialResult.Refused(LockedText(menu));
            Control control = menu.controls[index];
            string parameter = MainParameter(control), label = KawaiiMenuRichText.StripTags(control.name);
            if (withToggle && !string.IsNullOrEmpty(parameter))
            {
                AnimatorController fx = FindFx(avatar, out string problem);
                RadialToggleLayer own = problem == null ? OwnLayer(fx, parameter, control.value) : null;
                if (own != null)
                {
                    bool last = LastUser(avatar, control, parameter);
                    DeleteLayer(own);
                    VRCExpressionParameters list = avatar.expressionParameters;
                    if (last && list != null && !IsLocked(list) && !fx.layers.Any(l => MachineOf(fx, l) != null && Reads(MachineOf(fx, l), parameter)))
                    {
                        Undo.RecordObject(list, "Remove a toggle");
                        list.parameters = list.parameters.Where(p => p == null || p.name != parameter).ToArray();
                        EditorUtility.SetDirty(list);
                        int at = Array.FindIndex(fx.parameters, p => p.name == parameter);
                        if (at >= 0) fx.RemoveParameter(at);
                    }
                }
            }
            Undo.RegisterCompleteObjectUndo(menu, "Remove a button");
            menu.controls.RemoveAt(index);
            EditorUtility.SetDirty(menu);
            return RadialResult.Done(TF("'{0}' removed. Ctrl+Z brings it back.", label));
        }

        // ── icons ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The VRChat SDK's own rule: a menu icon is at most 256 px and compressed, or the avatar does not upload.</summary>
        public static bool IconRefused(Texture2D icon)
        {
            if (icon == null) return false;
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(icon)) as TextureImporter;
            return importer != null && (importer.textureCompression == TextureImporterCompression.Uncompressed || (Mathf.Max(icon.width, icon.height) > 256 && importer.maxTextureSize > 256));
        }

        public static void FixIcon(Texture2D icon)
        {
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(icon)) as TextureImporter;
            if (importer == null) return;
            importer.maxTextureSize = Mathf.Min(importer.maxTextureSize, 256);
            if (importer.textureCompression == TextureImporterCompression.Uncompressed) importer.textureCompression = TextureImporterCompression.Compressed;
            importer.SaveAndReimport();
        }
    }
}
