#if UNITY_2022_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using KawaiiStudio.VRC.TouchFolds;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// A temporary copy of the avatar where the chosen garments slide with a slider. It builds the very step meshes the
    /// upload builds, so what is seen here is what ships. Nothing is saved, and the real avatar is only read.
    /// </summary>
    internal sealed class KSSlidePreview : IDisposable
    {
        internal GameObject Copy;
        internal KSTouchBuilder.Skeleton Skeleton;
        internal KSSlideReport Report;
        internal Func<KSSlideReport.Item, KSSlideReport.Side, string> Called;        // what a side is called in the window

        private readonly GameObject _original;
        private readonly bool _hidden;
        private readonly List<UnityEngine.Object> _made = new List<UnityEngine.Object>();
        private readonly List<(Transform t, Quaternion rest)> _pose = new List<(Transform, Quaternion)>();
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly KSSlideRig.Carrier _carrier;          // sleeves with bones of their own go with the arm

        internal KSSlidePreview(GameObject avatar, KSClothesSlide settings, bool hideOriginal = true)
        {
            _original = avatar;
            Copy = UnityEngine.Object.Instantiate(avatar, avatar.transform.parent);
            Copy.name = avatar.name + " (Clothes Slide preview)";
            Copy.transform.SetPositionAndRotation(avatar.transform.position, avatar.transform.rotation);
            var noted = KSSlideStash.Note(Copy, KSSlideAuto.Of(Copy));
            var lost = new List<string>();
            var inCopy = KSSlideStash.Rebuild(Copy, noted.Json, lost);
            // as in an upload: Clothes Folds first, on what the avatar asks for and on the garments that slide
            var own = Copy.GetComponent<KSTouchFolds>();
            var sliding = KSSlideFolds.Surfaces(Copy);
            _sliding.AddRange(sliding.Select(x => x.renderer).Distinct());
            var folds = sliding.Count > 0 ? KSTouchStash.With(own != null && own.clothes ? KSTouchStash.Note(own) : null, sliding) : null;
            // only what is drawn is needed: no script of the avatar runs on the copy
            foreach (var b in Copy.GetComponentsInChildren<MonoBehaviour>(true).Reverse()) if (b != null) UnityEngine.Object.DestroyImmediate(b);
            // before anything is built: what the slide puts on the shoulder stays with the shoulder
            _carrier = new KSSlideRig.Carrier(KSTouchBuilder.ReadSkeleton(Copy));
            inCopy.addMenu = false;
            try
            {
                if (folds != null) Fold(folds);
                // no descriptor on the copy any more: the meshes and the handles are built, and no asset is written
                Report = KSSlideBuilder.Apply(Copy, inCopy, o => { o.hideFlags = HideFlags.DontSave; _made.Add(o); }, null);
            }
            finally { UnityEngine.Object.DestroyImmediate(inCopy.gameObject); }
            Report.Warnings.AddRange(_foldWarnings);
            string expected = KSSlideText.Say("No avatar descriptor: the slide meshes are built, but nothing drives them.");
            Report.Warnings.RemoveAll(w => w == expected);
            foreach (var t in Copy.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;
            // shown even when a menu of the avatar has them off
            foreach (var item in Report.Items)
            {
                item.Renderer.updateWhenOffscreen = true;
                item.Renderer.enabled = true;
                for (var t = item.Renderer.transform; t != null && t != Copy.transform; t = t.parent) t.gameObject.SetActive(true);
            }
            foreach (var r in Copy.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.forceMatrixRecalculationPerRender = true;

            Skeleton = KSTouchBuilder.ReadSkeleton(Copy);
            if (Skeleton.Humanoid) foreach (var t in Copy.GetComponentsInChildren<Transform>(true)) _pose.Add((t, t.localRotation));
            if (hideOriginal) { SceneVisibilityManager.instance.Hide(avatar, true); _hidden = true; }
            Apply();
        }

        private Transform _hips, _chest;
        private Transform[] _lower, _upper;

        // only the garments that slide: the rest of the avatar shows as it is
        private void Fold(KSTouchStash.Noted noted)
        {
            var holder = new GameObject("KS Folds settings") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var settings = holder.AddComponent<KSTouchFolds>();
                JsonUtility.FromJsonOverwrite(noted.Json, settings);
                var sliding = new HashSet<Renderer>(_sliding);
                noted.Surfaces.RemoveAll(x => !sliding.Contains(x.renderer));
                foreach (var x in noted.Surfaces) x.surface.touch = false;
                var parts = KSTouchStash.Find(Copy, noted, new List<string>());
                var report = KSTouchBuilder.Apply(Copy, settings, parts, o => { o.hideFlags = HideFlags.DontSave; _made.Add(o); });
                foreach (string w in report.Warnings) _foldWarnings.Add(w);
                var sk = report.Skeleton;
                if (!sk.Humanoid) return;
                Transform A(Transform b) => KSTouchBuilder.Anchor(b, Copy.transform, "KS Preview");
                _hips = A(sk.Hips); _chest = A(sk.Chest);
                _lower = sk.LegUpper.Concat(sk.LegLower).Select(A).ToArray();
                _upper = sk.ArmUpper.Concat(sk.ArmLower).Select(A).ToArray();
            }
            finally { UnityEngine.Object.DestroyImmediate(holder); }
        }
        private readonly List<string> _foldWarnings = new List<string>();
        private readonly List<Renderer> _sliding = new List<Renderer>();

        /// <summary>0 (as worn) to 1 (all the way).</summary>
        internal void SetSlide(float t) { foreach (var side in Sides) side.Shown = Mathf.Clamp01(t); Apply(); }
        internal void SetSlide(KSSlideReport.Side side, float t) { side.Shown = Mathf.Clamp01(t); Apply(); }
        internal IEnumerable<KSSlideReport.Side> Sides => Report.Items.SelectMany(x => x.Sides);
        internal string Name(KSSlideReport.Side side) => Called != null ? Called(Report.Items.First(x => x.Sides.Contains(side)), side) : KSSlideBuilder.MenuName(side, true);

        // what the animator and VRChat's constraints do in game, at this point of the slide
        private void Apply()
        {
            foreach (var item in Report.Items)
            {
                if (item.Renderer == null) continue;
                foreach (var side in item.Sides) KSSlideBuilder.Show(item, side, side.Shown);
                if (_hips == null || !item.Folds) continue;
                item.Renderer.GetPropertyBlock(_block);
                KSTouchPreview.WriteBones(_block, "KSFoldLower", _hips, _lower, true);
                KSTouchPreview.WriteBones(_block, "KSFoldUpper", _chest, _upper, true);
                item.Renderer.SetPropertyBlock(_block);
            }
            SceneView.RepaintAll();
        }

        /// <summary>Each value 0..1; the pose starts from the one the avatar has in the scene.</summary>
        internal void Pose(float hips, float knees, float elbows, float armsDown)
        {
            if (!Skeleton.Humanoid) return;
            foreach (var (t, rest) in _pose) if (t != null) t.localRotation = rest;
            var root = Copy.transform;
            void Bend(Transform bone, Vector3 axis, float angle) { if (bone != null) bone.rotation = Quaternion.AngleAxis(angle, root.TransformDirection(axis)) * bone.rotation; }
            for (int i = 0; i < 2; i++)
            {
                float s = i == 0 ? 1f : -1f;
                Bend(Skeleton.LegUpper[i], Vector3.right, -hips * 100f);
                Bend(Skeleton.LegLower[i], Vector3.right, knees * 125f);
                var arm = Skeleton.Joints[i].Axis;
                float up = Mathf.Asin(Mathf.Clamp(-arm.y, -1f, 1f)) * Mathf.Rad2Deg;
                Bend(Skeleton.ArmUpper[i], Vector3.forward, s * armsDown * Mathf.Max(0f, 78f - up));
                var fore = (Skeleton.Hand[i].position - Skeleton.ArmLower[i].position).normalized;
                var hinge = Vector3.Cross(fore, root.forward);
                if (hinge.sqrMagnitude > 1e-4f) Skeleton.ArmLower[i].rotation = Quaternion.AngleAxis(elbows * 125f, hinge.normalized) * Skeleton.ArmLower[i].rotation;
            }
            _carrier.Apply();
            Apply();
        }

        /// <summary>The ball of each side in the Scene view: dragged with the mouse, it pulls the garment. Whether one was moved.</summary>
        internal bool OnScene()
        {
            var e = Event.current;
            bool moved = false;
            foreach (var side in Sides)
            {
                if (side.HandlePlace == null) continue;
                int id = GUIUtility.GetControlID("KS Slide Ball".GetHashCode(), FocusType.Passive);
                var at = KSSlideBuilder.Ball(side, side.Shown);
                float size = Mathf.Max(0.022f * Skeleton.Size, HandleUtility.GetHandleSize(at) * 0.06f);
                switch (e.GetTypeForControl(id))
                {
                    case EventType.MouseMove: HandleUtility.Repaint(); goto case EventType.Layout;          // the one under the mouse lights up
                    case EventType.Layout: HandleUtility.AddControl(id, HandleUtility.DistanceToCircle(at, size)); break;
                    case EventType.MouseDown when HandleUtility.nearestControl == id && e.button == 0 && !e.alt: GUIUtility.hotControl = id; e.Use(); break;
                    case EventType.MouseUp when GUIUtility.hotControl == id: GUIUtility.hotControl = 0; e.Use(); break;
                    case EventType.MouseDrag when GUIUtility.hotControl == id:
                        side.Shown = Nearest(side, e.mousePosition);
                        moved = true;
                        e.Use();
                        break;
                    case EventType.Repaint:
                        bool lit = GUIUtility.hotControl == id || (GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id);
                        Handles.color = new Color(0.66f, 0.3f, 0.96f, lit ? 1f : 0.8f);
                        Handles.SphereHandleCap(0, at, Quaternion.identity, size * (lit ? 2.4f : 2f), EventType.Repaint);
                        if (lit) KSScenePanel.Tag(HandleUtility.WorldToGUIPoint(at) + new Vector2(18f, 14f), Name(side));
                        break;
                }
            }
            if (moved) Apply();
            return moved;
        }

        // the part of the slide whose ball is the closest to the mouse
        private static float Nearest(KSSlideReport.Side side, Vector2 mouse)
        {
            const int N = 40;
            float best = 0f, near = float.MaxValue;
            var from = HandleUtility.WorldToGUIPoint(KSSlideBuilder.Ball(side, 0f));
            for (int i = 1; i <= N; i++)
            {
                var to = HandleUtility.WorldToGUIPoint(KSSlideBuilder.Ball(side, i / (float)N));
                float along = Mathf.Clamp01(Vector2.Dot(mouse - from, to - from) / Mathf.Max((to - from).sqrMagnitude, 1e-4f));
                float d = (Vector2.Lerp(from, to, along) - mouse).sqrMagnitude;
                if (d < near) { near = d; best = (i - 1 + along) / N; }
                from = to;
            }
            return best;
        }

        public void Dispose()
        {
            if (Copy != null) UnityEngine.Object.DestroyImmediate(Copy);
            foreach (var o in _made) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            if (_hidden && _original != null) SceneVisibilityManager.instance.Show(_original, true);
        }
    }
}
#endif
