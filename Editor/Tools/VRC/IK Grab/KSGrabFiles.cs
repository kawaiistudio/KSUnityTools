#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using static KawaiiStudio.VRC.IKGrab.KSGrabText;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>The controller, the menu and the parameters of the copy that is built: always copies in the build folder, never the avatar's own files.</summary>
    internal sealed class KSGrabFiles
    {
        internal readonly AnimatorController Fx;
        private readonly bool _writeDefaults;
        private readonly VRCAvatarDescriptor _avatar;
        private readonly Action<UnityEngine.Object> _keep;

        private KSGrabFiles(VRCAvatarDescriptor avatar, AnimatorController fx, Action<UnityEngine.Object> keep) { _avatar = avatar; Fx = fx; _keep = keep; _writeDefaults = WriteDefaults(fx); }

        /// <summary>Null when the avatar's FX cannot take more layers: <paramref name="why"/> says so.</summary>
        internal static KSGrabFiles Open(VRCAvatarDescriptor avatar, string folder, Action<UnityEngine.Object> keep, out string why)
        {
            why = null;
            var layers = avatar.baseAnimationLayers;
            int index = layers == null ? -1 : Array.FindIndex(layers, l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
            if (index < 0) { why = Say("This avatar has no FX playable layer: open its descriptor once, then try again."); return null; }
            var mine = !layers[index].isDefault ? layers[index].animatorController : null;
            if (mine != null && !(mine is AnimatorController)) { why = Say("The avatar's FX is an override controller, which cannot take more layers."); return null; }

            KawaiiStudioPaths.EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/IK Grab FX.controller"), source = mine != null ? AssetDatabase.GetAssetPath(mine) : "";
            AnimatorController fx;
            if (source.Length > 0 && AssetDatabase.IsMainAsset(mine) && AssetDatabase.CopyAsset(source, path)) fx = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            else if (mine != null) { fx = (AnimatorController)UnityEngine.Object.Instantiate(mine); fx.name = mine.name; AssetDatabase.CreateAsset(fx, path); }
            else { fx = AnimatorController.CreateAnimatorControllerAtPath(path); if (fx.layers.Length == 0) fx.AddLayer("Base Layer"); }
            layers[index].animatorController = fx;
            layers[index].isDefault = false;
            layers[index].isEnabled = true;
            avatar.customizeAnimationLayers = true;
            avatar.baseAnimationLayers = layers;
            EditorUtility.SetDirty(avatar);
            return new KSGrabFiles(avatar, fx, keep);
        }

        // ------------------------------------------------------------------ the controller

        /// <summary>The way most states of the avatar already write: a mix of the two breaks poses.</summary>
        private static bool WriteDefaults(AnimatorController c)
        {
            int on = 0, off = 0;
            void Walk(AnimatorStateMachine m)
            {
                if (m == null) return;
                foreach (var st in m.states) { if (st.state == null) continue; if (st.state.writeDefaultValues) on++; else off++; }
                foreach (var sub in m.stateMachines) Walk(sub.stateMachine);
            }
            foreach (var l in c.layers) Walk(l.stateMachine);
            return on >= off;
        }

        internal void Bool(string name, bool worth)
        {
            if (Fx.parameters.All(p => p.name != name)) Fx.AddParameter(new AnimatorControllerParameter { name = name, type = AnimatorControllerParameterType.Bool, defaultBool = worth });
        }

        private T Own<T>(T o) where T : UnityEngine.Object
        {
            o.hideFlags |= HideFlags.HideInHierarchy;
            if (!AssetDatabase.Contains(o)) AssetDatabase.AddObjectToAsset(o, Fx);
            return o;
        }

        internal AnimatorStateMachine Layer(string name)
        {
            var machine = Own(new AnimatorStateMachine { name = name });
            Fx.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = machine, defaultWeight = 1f });
            return machine;
        }

        /// <summary>A state that holds values: each is a component of the avatar, one of its properties, and a number.</summary>
        internal AnimatorState State(AnimatorStateMachine machine, string name, IEnumerable<(Component on, string property, float value)> values)
        {
            var clip = new AnimationClip { name = machine.name + " " + name, frameRate = 60f };
            foreach (var (on, property, value) in values)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(on.transform, _avatar.transform), on.GetType(), property), AnimationCurve.Constant(0f, 1f, value));
            var state = Own(machine.AddState(name, new Vector3(320f, 70f * machine.states.Length, 0f)));
            state.motion = Own(clip);
            state.writeDefaultValues = _writeDefaults;
            if (machine.defaultState == null) machine.defaultState = state;
            return state;
        }

        /// <summary>From any state, at once, when all of these are so.</summary>
        internal void Goes(AnimatorStateMachine machine, AnimatorState to, params (string parameter, bool on)[] when)
        {
            var t = Own(machine.AddAnyStateTransition(to));
            t.hasExitTime = false; t.duration = 0f; t.canTransitionToSelf = false;
            foreach (var (parameter, on) in when) t.AddCondition(on ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, parameter);
        }

        internal void Goes(AnimatorState from, AnimatorState to, float seconds, params (string parameter, bool on)[] when)
        {
            var t = Own(from.AddTransition(to));
            t.hasExitTime = seconds > 0f; t.exitTime = seconds; t.hasFixedDuration = true; t.duration = 0f;         // the clips last one second
            foreach (var (parameter, on) in when) t.AddCondition(on ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, parameter);
        }

        // ------------------------------------------------------------------ parameters and menu

        internal static int Cost(VRCExpressionParameters p)
        {
            int c = 0;
#pragma warning disable 618      // the replacement is not in the older SDKs this tool still compiles with
            if (p != null && p.parameters != null) foreach (var x in p.parameters) if (x.networkSynced) c += VRCExpressionParameters.TypeCost(x.valueType);
#pragma warning restore 618
            return c;
        }

        internal static bool Room(VRCAvatarDescriptor avatar, int more) => Cost(avatar.expressionParameters) + more <= VRCExpressionParameters.MAX_PARAMETER_COST;

        /// <summary>The switches, saved and seen by everyone, behind a GRAB button in the avatar's menu. Returns the bits the avatar now uses.</summary>
        internal int Switches(List<(string parameter, bool worth, string name)> switches, List<string> notes)
        {
            var had = _avatar.expressionParameters;
            var parameters = had != null ? UnityEngine.Object.Instantiate(had) : ScriptableObject.CreateInstance<VRCExpressionParameters>();
            parameters.name = had != null ? had.name : "Parameters";
            var list = (parameters.parameters ?? new VRCExpressionParameters.Parameter[0]).Where(p => p != null).ToList();
            // a new list comes with VRChat's three examples
            if (had == null) list.Clear();
            foreach (var x in switches)
                if (list.All(p => p.name != x.parameter))
                    list.Add(new VRCExpressionParameters.Parameter { name = x.parameter, valueType = VRCExpressionParameters.ValueType.Bool, saved = true, networkSynced = true, defaultValue = x.worth ? 1f : 0f });
            parameters.parameters = list.ToArray();
            _keep(parameters);
            _avatar.expressionParameters = parameters;

            // the menu is read in VRChat, by everyone who wears the avatar: always in English, whatever the language of the tool
            var page = Page(Button);
            foreach (var x in switches)
                page.controls.Add(new VRCExpressionsMenu.Control { name = x.name, icon = Icon(x.name), type = VRCExpressionsMenu.Control.ControlType.Toggle, value = 1f, parameter = new VRCExpressionsMenu.Control.Parameter { name = x.parameter } });
            Attach(page, notes);
            _avatar.customExpressions = true;
            EditorUtility.SetDirty(_avatar);
            return Cost(parameters);
        }

        internal const string Button = "GRAB", Logo = "Logo";
        internal static Texture2D Icon(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(KawaiiStudioPaths.References + "/IK Grab/" + name + ".png");

        private VRCExpressionsMenu Page(string name, VRCExpressionsMenu from = null)
        {
            var m = from != null ? UnityEngine.Object.Instantiate(from) : ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            m.name = name;
            m.controls = from != null ? new List<VRCExpressionsMenu.Control>(from.controls) : new List<VRCExpressionsMenu.Control>();
            _keep(m);
            return m;
        }

        private void Attach(VRCExpressionsMenu page, List<string> notes)
        {
            const int most = VRCExpressionsMenu.MAX_CONTROLS;
            var root = _avatar.expressionsMenu;
            var copy = Page(root != null ? root.name : "Menu", root);
            var mine = new VRCExpressionsMenu.Control { name = Button, icon = Icon(Logo), type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = page };
            if (copy.controls.Count < most) copy.controls.Add(mine);
            else
            {
                var last = copy.controls[most - 1];
                bool leads = copy.controls.Count == most && last.type == VRCExpressionsMenu.Control.ControlType.SubMenu && last.subMenu != null && last.subMenu.controls.Count < most;
                VRCExpressionsMenu more;
                if (leads)
                {
                    // the first page is full and its last button already leads to another page, with room: this one goes there
                    more = Page(last.subMenu.name, last.subMenu);
                    copy.controls[most - 1] = new VRCExpressionsMenu.Control { name = last.name, icon = last.icon, type = last.type, parameter = last.parameter, value = last.value, style = last.style, subMenu = more, subParameters = last.subParameters, labels = last.labels };
                }
                else
                {
                    // its last button moves to a second page, next to this one
                    more = Page("More");
                    more.controls.AddRange(copy.controls.Skip(most - 1));
                    copy.controls.RemoveRange(most - 1, copy.controls.Count - most + 1);
                    copy.controls.Add(new VRCExpressionsMenu.Control { name = "More", type = VRCExpressionsMenu.Control.ControlType.SubMenu, subMenu = more });
                }
                more.controls.Add(mine);
                notes.Add(Say("The avatar's first menu page is full: \"GRAB\" is in \"{0}\".", System.Text.RegularExpressions.Regex.Replace(copy.controls[most - 1].name ?? "", "<[^>]*>", "").Trim()));
                EditorUtility.SetDirty(more);
            }
            _avatar.expressionsMenu = copy;
            EditorUtility.SetDirty(copy);
            EditorUtility.SetDirty(page);
        }
    }
}
#endif
