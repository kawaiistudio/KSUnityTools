using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using ValueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType;
using Driver = VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver;
using DriverChange = VRC.SDKBase.VRC_AvatarParameterDriver.ChangeType;

namespace KawaiiStudio.RadialMenu
{
    /// <summary>
    /// Plays the menu on the avatar in the scene without entering Play mode. A hidden, empty animator runs the avatar's own FX
    /// controller; what its active states write is shown on the avatar through Unity's animation preview, which gives every value
    /// back when the test ends. Nothing of the scene or of the project is changed.
    ///
    /// Created by WiLLi, developer at Kawaii Studio.
    /// </summary>
    public sealed class RadialMenuLiveTest : IDisposable
    {
        private struct Written { public float value; public UnityEngine.Object file; public bool isFile; }

        private readonly VRCAvatarDescriptor _avatar;
        private readonly AnimatorController _fx;
        private readonly GameObject _host;
        private readonly Animator _animator;
        private readonly AnimationClip _pose;
        private readonly Dictionary<string, float> _values = new Dictionary<string, float>();
        private readonly Dictionary<int, AnimatorState>[] _states;
        private readonly AnimatorState[] _current;
        private readonly Dictionary<string, AnimatorControllerParameterType> _types;
        private bool _open;

        public VRCAvatarDescriptor Avatar => _avatar;

        /// <summary>True while the preview is ours. Unity's own Animation window can take it over at any time.</summary>
        public bool Running => _open && _avatar != null && AnimationMode.InAnimationMode();

        public static string CannotStart(VRCAvatarDescriptor avatar)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return KawaiiStudioLocalization.T("Unity is in Play mode: use Gesture Manager there. This test works in Edit mode.");
            if (AnimationMode.InAnimationMode()) return KawaiiStudioLocalization.T("The Animation window is showing a preview: close it first.");
            AnimatorController fx = RadialMenuEngine.FindFx(avatar, out _);
            return fx == null ? KawaiiStudioLocalization.T("This avatar has no FX controller yet: add a toggle first.") : null;
        }

        public RadialMenuLiveTest(VRCAvatarDescriptor avatar)
        {
            _avatar = avatar;
            _fx = RadialMenuEngine.FindFx(avatar, out _);
            _types = _fx.parameters.GroupBy(p => p.name).ToDictionary(g => g.Key, g => g.First().type);
            _host = new GameObject("KS Radial Menu Test") { hideFlags = HideFlags.HideAndDontSave };
            _animator = _host.AddComponent<Animator>();
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _animator.fireEvents = false;
            _animator.runtimeAnimatorController = _fx;
            _pose = new AnimationClip { hideFlags = HideFlags.HideAndDontSave };

            AnimatorControllerLayer[] layers = _fx.layers;
            _current = new AnimatorState[layers.Length];
            _states = new Dictionary<int, AnimatorState>[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                _states[i] = new Dictionary<int, AnimatorState>();
                Collect(layers[i].stateMachine, layers[i].name, _states[i]);
            }

            foreach (AnimatorControllerParameter p in _fx.parameters)
                _values[p.name] = p.type == AnimatorControllerParameterType.Bool ? (p.defaultBool ? 1f : 0f) : p.type == AnimatorControllerParameterType.Int ? p.defaultInt : p.defaultFloat;
            // what VRChat itself says while somebody stands still and looks at their own avatar
            foreach (KeyValuePair<string, float> known in new Dictionary<string, float> { { "IsLocal", 1f }, { "Grounded", 1f }, { "Upright", 1f }, { "TrackingType", 3f }, { "ScaleFactor", 1f }, { "ScaleFactorInverse", 1f }, { "AvatarVersion", 3f } })
                if (_values.ContainsKey(known.Key)) _values[known.Key] = known.Value;
            if (avatar.expressionParameters != null && avatar.expressionParameters.parameters != null)
                foreach (var p in avatar.expressionParameters.parameters)
                    if (p != null && !string.IsNullOrEmpty(p.name)) _values[p.name] = p.defaultValue;

            AnimationMode.StartAnimationMode();
            _open = true;
            Show();
        }

        private static void Collect(AnimatorStateMachine machine, string path, Dictionary<int, AnimatorState> into)
        {
            if (machine == null) return;
            foreach (ChildAnimatorState s in machine.states) into[Animator.StringToHash(path + "." + s.state.name)] = s.state;
            foreach (ChildAnimatorStateMachine c in machine.stateMachines) Collect(c.stateMachine, path + "." + c.stateMachine.name, into);
        }

        public float Get(string parameter) => !string.IsNullOrEmpty(parameter) && _values.TryGetValue(parameter, out float v) ? v : 0f;

        public void Set(string parameter, float value)
        {
            if (string.IsNullOrEmpty(parameter)) return;
            _values[parameter] = InRange(parameter, value);
            Show();
        }

        // a menu value is stored the way its parameter can hold it
        private float InRange(string parameter, float value)
        {
            var p = RadialMenuEngine.FindParameter(_avatar, parameter);
            if (p == null) return value;
            return p.valueType == ValueType.Bool ? (value != 0f ? 1f : 0f) : p.valueType == ValueType.Int ? Mathf.Clamp(Mathf.RoundToInt(value), 0, 255) : Mathf.Clamp(value, -1f, 1f);
        }

        private void Show()
        {
            if (!Running) return;
            _animator.gameObject.SetActive(true);
            // a state may set other parameters when it starts (parameter drivers): follow them until nothing moves
            for (int round = 0; round < 8; round++)
            {
                foreach (KeyValuePair<string, AnimatorControllerParameterType> p in _types)
                {
                    float v = Get(p.Key);
                    if (p.Value == AnimatorControllerParameterType.Bool) _animator.SetBool(p.Key, v > 0.5f);
                    else if (p.Value == AnimatorControllerParameterType.Int) _animator.SetInteger(p.Key, Mathf.RoundToInt(v));
                    else if (p.Value == AnimatorControllerParameterType.Float) _animator.SetFloat(p.Key, v);
                }
                for (int i = 0; i < 6; i++) _animator.Update(0.5f);
                if (!Drivers()) break;
            }
            Paint();
        }

        private AnimatorState StateOf(int layer)
            => _states[layer].TryGetValue(_animator.GetCurrentAnimatorStateInfo(layer).fullPathHash, out AnimatorState s) ? s : null;

        /// <summary>Applies the parameter drivers of the states that were just entered. True when a value changed.</summary>
        private bool Drivers()
        {
            bool changed = false;
            for (int i = 0; i < _current.Length && i < _animator.layerCount; i++)
            {
                AnimatorState now = StateOf(i);
                if (now == _current[i]) continue;
                _current[i] = now;
                if (now == null) continue;
                foreach (Driver driver in now.behaviours.OfType<Driver>())
                    foreach (var p in driver.parameters)
                    {
                        if (p == null || string.IsNullOrEmpty(p.name)) continue;
                        float before = Get(p.name);
                        if (p.type == DriverChange.Set) _values[p.name] = p.value;
                        else if (p.type == DriverChange.Add) _values[p.name] = InRange(p.name, before + p.value);
                        else if (p.type == DriverChange.Copy) _values[p.name] = Get(p.source);
                        changed |= !Mathf.Approximately(before, Get(p.name));
                    }
            }
            return changed;
        }

        private float TimeIn(AnimatorState state, AnimationClip clip)
        {
            if (state != null && state.timeParameterActive) return Mathf.Clamp01(Get(state.timeParameter)) * clip.length;
            return clip.isLooping ? 0f : clip.length;   // a clip that plays once is shown where it ends
        }

        /// <summary>Works out every value the layers write, in their order and with their weight, and shows the result.</summary>
        private void Paint()
        {
            var written = new Dictionary<EditorCurveBinding, Written>();
            AnimatorControllerLayer[] layers = _fx.layers;
            for (int i = 0; i < layers.Length && i < _animator.layerCount; i++)
            {
                float weight = i == 0 ? 1f : layers[i].defaultWeight;
                if (weight <= 0f || layers[i].blendingMode == AnimatorLayerBlendingMode.Additive) continue;
                AnimatorClipInfo[] playing = _animator.GetCurrentAnimatorClipInfo(i);
                if (playing.Length == 0) continue;
                AnimatorState state = StateOf(i);
                var sum = new Dictionary<EditorCurveBinding, Vector2>();
                float strongest = 0f;
                foreach (AnimatorClipInfo info in playing.OrderByDescending(p => p.weight))
                {
                    if (info.clip == null || info.weight <= 0f) continue;
                    strongest = Mathf.Max(strongest, info.weight);
                    float time = TimeIn(state, info.clip);
                    foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(info.clip))
                    {
                        if (b.type == typeof(Animator)) continue;   // body muscles and parameters: not the FX layer's business here
                        AnimationCurve curve = AnimationUtility.GetEditorCurve(info.clip, b);
                        if (curve == null || curve.length == 0) continue;
                        sum.TryGetValue(b, out Vector2 total);
                        sum[b] = total + new Vector2(curve.Evaluate(time) * info.weight, info.weight);
                    }
                    if (info.weight < strongest) continue;
                    foreach (EditorCurveBinding b in AnimationUtility.GetObjectReferenceCurveBindings(info.clip))
                    {
                        ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(info.clip, b);
                        if (keys == null || keys.Length == 0) continue;
                        ObjectReferenceKeyframe key = keys.Where(k => k.time <= time + 0.0001f).DefaultIfEmpty(keys[0]).Last();
                        written[b] = new Written { file = key.value, isFile = true };
                    }
                }
                foreach (KeyValuePair<EditorCurveBinding, Vector2> s in sum)
                {
                    float value = s.Value.x / s.Value.y;
                    if (weight < 1f)
                    {
                        float under = written.TryGetValue(s.Key, out Written w) ? w.value : AnimationUtility.GetFloatValue(_avatar.gameObject, s.Key, out float scene) ? scene : value;
                        value = Mathf.Lerp(under, value, weight);
                    }
                    written[s.Key] = new Written { value = value };
                }
            }

            _pose.ClearCurves();
            var curves = written.Where(w => !w.Value.isFile).ToArray();
            foreach (KeyValuePair<EditorCurveBinding, Written> w in curves) AnimationUtility.SetEditorCurve(_pose, w.Key, AnimationCurve.Constant(0f, 1f, w.Value.value));
            foreach (KeyValuePair<EditorCurveBinding, Written> w in written.Where(w => w.Value.isFile))
                AnimationUtility.SetObjectReferenceCurve(_pose, w.Key, new[] { new ObjectReferenceKeyframe { time = 0f, value = w.Value.file } });
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(_avatar.gameObject, _pose, 0f);
            AnimationMode.EndSampling();
            SceneView.RepaintAll();
        }

        public void Dispose()
        {
            if (_open && AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            _open = false;
            if (_host != null) UnityEngine.Object.DestroyImmediate(_host);
            if (_pose != null) UnityEngine.Object.DestroyImmediate(_pose);
            SceneView.RepaintAll();
        }
    }
}
