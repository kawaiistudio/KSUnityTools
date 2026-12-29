#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDKBase;

namespace KawaiiStudio.VRC.IKGrab
{
    /// <summary>
    /// Only in Play mode in the editor, on the avatar that is played: a friend's hand on the mouse. VRChat's own PhysBones and the avatar's
    /// own FX controller do the rest, as in the game. Never saved, never uploaded.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-29000)]             // after the one of Clothes Slide, which then looks after the avatar and the camera
    public sealed class KSGrabPlay : MonoBehaviour, IEditorOnly
    {
        public sealed class Place
        {
            public string Label;
            public VRCPhysBoneBase Bone;
            public Transform On;
            public Vector3 Offset;
            public Vector3 At => On.TransformPoint(Offset);
        }

        [NonSerialized] public readonly List<Place> Places = new List<Place>();
        [NonSerialized] public RuntimeAnimatorController Fx;
        [NonSerialized] public RuntimeAnimatorController[] Before = new RuntimeAnimatorController[0];
        [NonSerialized] public Func<bool> Elsewhere;
        [NonSerialized] public string[] Texts;
        [NonSerialized] public string[] Switches = new string[0];           // the parameters, then what they are called
        [NonSerialized] public string[] Labels = new string[0];
        [NonSerialized] public string Pose;

        /// <summary>Someone else in the room: the avatar's own hands are not asked.</summary>
        public const int Friend = 7777;

        private Animator _animator;
        private MonoBehaviour _slide;           // Clothes Slide plays this avatar too
        private bool _ours, _elsewhere, _forced, _over, _mouse;
        private readonly List<(Transform bone, Quaternion turn)> _rest = new List<(Transform, Quaternion)>();
        private Vector3 _hips;
        private Behaviour _grabber;
        private PhysBoneManager.Grab _held;
        private Place _place;
        private Plane _plane;
        private Vector3 _offset;
        private GUIStyle _window;
        private Texture2D _dot;
        private Rect _panel = new Rect(10f, 10f, Wide, 10f);
        private const float Wide = 340f;
        private Camera _camera;
        private Vector3 _centre;
        private float _yaw, _pitch, _far;

        private bool Runs => !_elsewhere && _animator != null && _animator.runtimeAnimatorController == Fx;
        public bool Holding => _held != null;

        private void OnEnable()
        {
            _animator = GetComponent<Animator>();
            _slide = GetComponent("KSSlidePlay") as MonoBehaviour;
            if (_slide != null) _panel.y = 420f;
            if (_rest.Count > 0 || _animator == null || !_animator.isHuman) return;
            for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++) { var t = _animator.GetBoneTransform(b); if (t != null) _rest.Add((t, t.localRotation)); }
            _hips = _rest[0].bone.localPosition;
        }

        private void OnDisable() { Release(false); if (_grabber != null) _grabber.enabled = true; }

        private void Update()
        {
            _elsewhere = Elsewhere != null && Elsewhere();
            if (_slide == null && !_elsewhere && _animator != null && _animator.runtimeAnimatorController != Fx)
            {
                var now = _animator.runtimeAnimatorController;
                // a dance somebody is testing goes on, until they ask
                _ours = now == null || _forced || Array.IndexOf(Before, now) >= 0;
                if (_ours)
                {
                    _animator.runtimeAnimatorController = Fx;
                    _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    foreach (var p in _animator.parameters) if (p.name == "IsLocal" && p.type == AnimatorControllerParameterType.Bool) _animator.SetBool("IsLocal", true);
                    // PhysBones and contacts look for their parameters once, when they start: they had another controller, or none
                    foreach (var bone in GetComponentsInChildren<VRCPhysBoneBase>(true)) VRCPhysBoneBase.OnInitialize?.Invoke(bone);
                    foreach (var contact in GetComponentsInChildren<ContactBase>(true)) ContactBase.OnInitialize?.Invoke(contact);
                }
            }
            if (_slide == null) Look(); else _camera = Seen();
            if (_camera != null) Hand(Input.mousePosition);
        }

        private void LateUpdate()
        {
            // a controller without any body animation folds a humanoid up: it stands as it does in the scene
            if (_slide != null || !Runs || _rest.Count == 0) return;
            foreach (var (bone, turn) in _rest) if (bone != null) bone.localRotation = turn;
            _rest[0].bone.localPosition = _hips;
        }

        public bool Read(string name)
        {
            if (_animator != null) foreach (var p in _animator.parameters) if (p.name == name && p.type == AnimatorControllerParameterType.Bool) return _animator.GetBool(name);
            return false;
        }

        public void Write(string name, bool on)
        {
            if (_animator != null) foreach (var p in _animator.parameters) if (p.name == name && p.type == AnimatorControllerParameterType.Bool) _animator.SetBool(name, on);
        }

        // ------------------------------------------------------------------ the hand

        /// <summary>A friend's hand closes on one place.</summary>
        public bool Take(Place place)
        {
            var manager = PhysBoneManager.Inst;
            if (manager == null || place.Bone == null || !place.Bone.isActiveAndEnabled) return false;
            Release(false);
            // as a hand does in the game, by nearness
            var at = place.At;
            _held = manager.AttemptGrab(Friend, at, 0.001f, at);
            if (_held != null && manager.FindPhysBone(_held.chainId) != place.Bone) { manager.ReleaseGrab(_held); _held = null; }
            _place = _held != null ? place : null;
            return _held != null;
        }

        public void Move(Vector3 to) { if (_held != null) _held.GlobalPosition = to; }

        public void Release(bool leave)
        {
            var manager = PhysBoneManager.Inst;
            if (_held != null && manager != null) manager.ReleaseGrab(_held, leave);
            _held = null; _place = null; _mouse = false;
        }

        private void Hand(Vector3 mouse)
        {
            var manager = PhysBoneManager.Inst;
            if (manager == null) return;
            if (_grabber == null) _grabber = manager.GetComponent("PhysBoneGrabHelper") as Behaviour;
            bool pressed = Input.GetMouseButtonDown(0);
            _over = _panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y) / Zoom);
            var under = _over || _held != null ? null : Under(mouse);
            // everywhere else the SDK's own mouse grab works as usual, for the hair and the ears
            if (_grabber != null)
            {
                if ((pressed || _slide == null) && (_over || under != null)) _grabber.enabled = false;
                else if (_slide == null && (pressed || !Input.GetMouseButton(0))) _grabber.enabled = true;
            }
            if (pressed && under != null)
            {
                var at = under.At;
                if (Take(under))
                {
                    _mouse = true;
                    _plane = new Plane(-_camera.transform.forward, at);
                    _offset = On(mouse, out var hit) ? at - hit : Vector3.zero;
                }
            }
            if (_held == null || !_mouse) return;
            if (!Input.GetMouseButton(0)) Release(Read(Pose));
            else if (On(mouse, out var to)) Move(to + _offset);
        }

        private bool On(Vector3 mouse, out Vector3 hit)
        {
            var ray = _camera.ScreenPointToRay(mouse);
            bool ok = _plane.Raycast(ray, out float far);
            hit = ray.GetPoint(far);
            return ok;
        }

        private Place Under(Vector3 mouse)
        {
            Place best = null;
            float near = 15f * Zoom;
            foreach (var place in Places)
            {
                if (place.On == null || place.Bone == null || !place.Bone.isActiveAndEnabled) continue;
                var p = _camera.WorldToScreenPoint(place.At);
                float d = p.z > 0f ? ((Vector2)p - (Vector2)mouse).magnitude : float.MaxValue;
                if (d < near) { near = d; best = place; }
            }
            return best;
        }

        // ------------------------------------------------------------------ the Game view

        private float Zoom => Mathf.Max(1f, Screen.height / 1000f);

        private static Camera Seen()
        {
            Camera found = null;
            foreach (var c in Camera.allCameras) if (c.cameraType == CameraType.Game && c.targetTexture == null && c.targetDisplay == 0) found = c;
            return found;
        }

        private void Look()
        {
            if (_camera == null || !_camera.isActiveAndEnabled)
            {
                _camera = Seen();
                if (_camera == null)
                {
                    _camera = new GameObject("KS Camera").AddComponent<Camera>();
                    _camera.fieldOfView = 40f;
                    _camera.nearClipPlane = 0.02f;
                    _camera.transform.SetPositionAndRotation(transform.position + transform.forward * 3f + transform.up * 0.9f, Quaternion.LookRotation(-transform.forward, Vector3.up));
                }
                _far = 0f;
            }
            var mouse = Input.mousePosition;
            bool inside = mouse.x >= 0f && mouse.y >= 0f && mouse.x <= Screen.width && mouse.y <= Screen.height;
            float wheel = inside && !_over ? Input.mouseScrollDelta.y : 0f;
            bool turn = Input.GetMouseButton(1) && !Input.GetMouseButton(0), move = Input.GetMouseButton(2);
            if (!turn && !move && Mathf.Abs(wheel) < 0.01f) return;
            var at = _camera.transform;
            if (_far <= 0f)
            {
                var middle = _rest.Count > 0 ? _rest[0].bone.position : transform.position + transform.up;
                _far = Mathf.Max(0.3f, Vector3.Dot(middle - at.position, at.forward));
                _centre = at.position + at.forward * _far;
                _yaw = at.eulerAngles.y; _pitch = Mathf.DeltaAngle(0f, at.eulerAngles.x);
            }
            var by = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
            if (turn) { _yaw += by.x * 4f; _pitch = Mathf.Clamp(_pitch - by.y * 4f, -85f, 85f); }
            if (move) _centre -= (at.right * by.x + at.up * by.y) * _far * 0.04f;
            _far = Mathf.Clamp(_far * Mathf.Pow(0.88f, wheel), 0.15f, 30f);
            at.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            at.position = _centre - at.forward * _far;
        }

        private void OnGUI()
        {
            if (Texts == null) return;
            GUI.matrix = Matrix4x4.Scale(new Vector3(Zoom, Zoom, 1f));
            Balls();
            if (_window == null || _window.normal.background == null)
            {
                var dark = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                dark.SetPixel(0, 0, new Color(0.13f, 0.09f, 0.2f, 0.94f));
                dark.Apply();
                _window = new GUIStyle(GUI.skin.window) { border = new RectOffset(), padding = new RectOffset(12, 12, 24, 10), fontStyle = FontStyle.Bold };
                foreach (var state in new[] { _window.normal, _window.onNormal }) { state.background = dark; state.textColor = new Color(0.85f, 0.7f, 1f); }
            }
            _panel = GUILayout.Window(0x4B47, _panel, Panel, "IK Grab", _window, GUILayout.Width(Wide));
        }

        private void Balls()
        {
            if (_camera == null || Event.current.type != EventType.Repaint) return;
            if (_dot == null)
            {
                _dot = new Texture2D(48, 48, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++) { float d = new Vector2(x - 23.5f, y - 23.5f).magnitude; _dot.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(23f - d) * (d > 18f ? 1f : 0.55f))); }
                _dot.Apply();
            }
            var mouse = Event.current.mousePosition;
            foreach (var place in Places)
            {
                if (place.On == null || place.Bone == null || !place.Bone.isActiveAndEnabled) continue;
                var p = _camera.WorldToScreenPoint(place.At);
                if (p.z <= 0f) continue;
                var at = new Vector2(p.x, Screen.height - p.y) / Zoom;
                bool held = _place == place, near = held || (!_over && _held == null && (mouse - at).magnitude < 15f);
                float size = near ? 26f : 20f;
                GUI.color = held ? new Color(1f, 0.45f, 0.85f) : new Color(0.72f, 0.38f, 1f, near ? 1f : 0.85f);
                GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), _dot);
                GUI.color = Color.white;
                if (near) GUI.Label(new Rect(at.x + 16f, at.y - 11f, 260f, 22f), place.Label);
            }
        }

        private void Panel(int id)
        {
            GUILayout.Label(Texts[0]);
            if (_slide == null) GUILayout.Label(Texts[1]);
            if (_elsewhere) GUILayout.Label(Texts[2]);
            else if (!Runs && _slide == null)
            {
                GUILayout.Label(Texts[3]);
                if (GUILayout.Button(Texts[4])) _forced = true;
            }
            else
            {
                GUILayout.BeginHorizontal();
                for (int i = 0; i < Switches.Length; i++) { bool on = Read(Switches[i]), now = GUILayout.Toggle(on, Labels[i], "button"); if (now != on) Write(Switches[i], now); }
                GUILayout.EndHorizontal();
            }
            GUI.DragWindow();
        }
    }
}
#endif
