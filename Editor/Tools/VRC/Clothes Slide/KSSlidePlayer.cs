#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// Plays the .anim files of a ready avatar in the Scene view, on a temporary copy: the pose of the avatar stays as it is,
    /// and nothing of it is changed. (Unity's own Animation window folds a humanoid up while it plays, and leaves out
    /// VRChat's constraints.)
    /// </summary>
    internal sealed class KSSlidePlayer : IDisposable
    {
        internal readonly GameObject Copy;
        private readonly GameObject _original;
        private readonly List<(AnimationCurve curve, float length, SkinnedMeshRenderer renderer, int shape)> _shapes = new List<(AnimationCurve, float, SkinnedMeshRenderer, int)>();
        private readonly List<(Transform band, Transform[] anchors, (AnimationCurve curve, float length)[] weights)> _bands = new List<(Transform, Transform[], (AnimationCurve, float)[])>();
        private readonly List<(SkinnedMeshRenderer renderer, int shape, float covered, float bare, float from)> _skin = new List<(SkinnedMeshRenderer, int, float, float, float)>();

        internal KSSlidePlayer(KSSlideSaved saved)
        {
            _original = saved.gameObject;
            Copy = UnityEngine.Object.Instantiate(_original, _original.transform.parent);
            Copy.name = _original.name + " (playing)";
            Copy.transform.SetPositionAndRotation(_original.transform.position, _original.transform.rotation);
            foreach (var clip in saved.clips.Where(c => c != null))
                foreach (var of in AnimationUtility.GetCurveBindings(clip).GroupBy(b => (b.path, b.type)))
                {
                    var t = Copy.transform.Find(of.Key.path);
                    if (t == null) continue;
                    if (of.Key.type == typeof(SkinnedMeshRenderer)) foreach (var b in of) Shape(t, b, (r, i) => _shapes.Add((AnimationUtility.GetEditorCurve(clip, b), clip.length, r, i)));
                    else if (of.Key.type == typeof(VRCParentConstraint) && t.TryGetComponent<VRCParentConstraint>(out var follow))
                    {
                        var anchors = new Transform[follow.Sources.Count];
                        var weights = new (AnimationCurve, float)[anchors.Length];
                        for (int i = 0; i < anchors.Length; i++)
                        {
                            anchors[i] = follow.Sources[i].SourceTransform;
                            string name = $"Sources.source{i}.Weight";
                            var b = of.FirstOrDefault(x => x.propertyName == name);
                            weights[i] = (b.propertyName == name ? AnimationUtility.GetEditorCurve(clip, b) : AnimationCurve.Constant(0f, 1f, follow.Sources[i].Weight), clip.length);
                        }
                        if (anchors.Length > 0 && anchors.All(a => a != null)) _bands.Add((t, anchors, weights));
                    }
                }
            Skin();
            foreach (var b in Copy.GetComponentsInChildren<MonoBehaviour>(true).Reverse()) if (b != null) UnityEngine.Object.DestroyImmediate(b);
            foreach (var t in Copy.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
            // an outfit that is off shows while it plays
            foreach (var r in _shapes.Select(x => x.renderer).Distinct())
            {
                r.enabled = true;
                r.updateWhenOffscreen = true;
                for (var t = r.transform; t != null && t != Copy.transform; t = t.parent) t.gameObject.SetActive(true);
            }
            foreach (var r in Copy.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.forceMatrixRecalculationPerRender = true;
            SceneVisibilityManager.instance.Hide(_original, true);
        }

        private static void Shape(Transform t, EditorCurveBinding b, Action<SkinnedMeshRenderer, int> found)
        {
            const string start = "blendShape.";
            if (!b.propertyName.StartsWith(start, StringComparison.Ordinal) || !t.TryGetComponent<SkinnedMeshRenderer>(out var r) || r.sharedMesh == null) return;
            int i = r.sharedMesh.GetBlendShapeIndex(b.propertyName.Substring(start.Length));
            if (i >= 0) found(r, i);
        }

        // the skin that comes back once a garment has gone past it: the controller says from where
        private void Skin()
        {
            var descriptor = Copy.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null || !(descriptor.baseAnimationLayers.FirstOrDefault(l => l.type == VRCAvatarDescriptor.AnimLayerType.FX).animatorController is AnimatorController fx)) return;
            foreach (var layer in fx.layers.Where(l => l.name.StartsWith("KS Slide Skin ", StringComparison.Ordinal)))
            {
                var states = layer.stateMachine.states.Select(s => s.state).ToList();
                var past = states.Where(s => s.name == "covered").SelectMany(s => s.transitions).SelectMany(x => x.conditions).Where(c => c.mode == AnimatorConditionMode.Greater).Select(c => c.threshold).ToList();
                if (past.Count == 0 || !(states.FirstOrDefault(s => s.name == "bare")?.motion is AnimationClip clip)) continue;
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    var t = Copy.transform.Find(b.path);
                    if (t != null) Shape(t, b, (r, i) => _skin.Add((r, i, r.GetBlendShapeWeight(i), AnimationUtility.GetEditorCurve(clip, b).Evaluate(0f), past.Min())));
                }
            }
        }

        /// <summary>All the files at once, from 0 (as worn) to 1 (all the way).</summary>
        internal void Show(float t)
        {
            t = Mathf.Clamp01(t);
            foreach (var x in _shapes) x.renderer.SetBlendShapeWeight(x.shape, x.curve.Evaluate(t * x.length));
            foreach (var x in _bands) KSSlideBuilder.Place(x.band, x.anchors, x.weights.Select(w => w.curve.Evaluate(t * w.length)).ToArray());
            foreach (var x in _skin) x.renderer.SetBlendShapeWeight(x.shape, t > x.from ? x.bare : x.covered);
            SceneView.RepaintAll();
        }

        public void Dispose()
        {
            if (_original != null) SceneVisibilityManager.instance.Show(_original, true);
            if (Copy != null) UnityEngine.Object.DestroyImmediate(Copy);
        }
    }
}
#endif
