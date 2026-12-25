#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace KawaiiStudio.VRC.ClothesSlide
{
    /// <summary>
    /// Only in Play mode in the editor, on the avatar that is played: lets VRChat's PhysBones and the avatar's own FX controller run,
    /// marks what the mouse can grab, and has the sliders of the avatar's menu in the Game view. Never saved, never uploaded.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-30000)]
    public sealed class KSSlidePlay : MonoBehaviour, IEditorOnly
    {
        public sealed class Row
        {
            public string Label, Value, At, On;
            public global::VRC.Dynamics.VRCPhysBoneBase Bone;
            public Transform Ball;
        }

        [NonSerialized] public readonly List<Row> Rows = new List<Row>();
        [NonSerialized] public RuntimeAnimatorController Fx;
        [NonSerialized] public RuntimeAnimatorController[] Before = new RuntimeAnimatorController[0];
        [NonSerialized] public Func<bool> Elsewhere;
        /// <summary>The parameters of the emulator that plays the avatar, when it lets them be used.</summary>
        [NonSerialized] public Func<string, float?> ReadThere;
        [NonSerialized] public Action<string, float> WriteThere;
        [NonSerialized] public string[] Texts;
        [NonSerialized] public string All, Reset;
        [NonSerialized] public bool HasMenu;
        [NonSerialized] public float ArmsDown, Elbows;

        private Animator _animator;
        private bool _ours, _elsewhere, _forced, _over;
        private readonly List<(Transform bone, Quaternion turn)> _rest = new List<(Transform, Quaternion)>();
        private Vector3 _hips;
        private readonly Transform[] _upper = new Transform[2], _lower = new Transform[2], _hand = new Transform[2];
        private Behaviour _grabber;
        private global::VRC.Dynamics.PhysBoneManager.Grab _held;
        private Plane _plane;
        private Vector3 _offset;
        private GUIStyle _window;
        private Texture2D _dot;
        private Rect _panel = new Rect(10f, 10f, Wide, 10f);
        private const float Wide = 340f, Label = 165f;
        private Camera _camera;
        private Vector3 _centre;
        private float _yaw, _pitch, _far;

        private bool There => _elsewhere && ReadThere != null && Rows.Count > 0 && ReadThere(Rows[0].Value).HasValue;
        private bool Runs => _ours && !_elsewhere && _animator != null && _animator.runtimeAnimatorController != null;

        private void OnEnable()
        {
            _animator = GetComponent<Animator>();
            if (_rest.Count == 0 && _animator != null && _animator.isHuman)
            {
                for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++) { var t = _animator.GetBoneTransform(b); if (t != null) _rest.Add((t, t.localRotation)); }
                _hips = _animator.GetBoneTransform(HumanBodyBones.Hips).localPosition;
                for (int i = 0; i < 2; i++)
                {
                    _upper[i] = _animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                    _lower[i] = _animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                    _hand[i] = _animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                }
            }
            VRC_AvatarParameterDriver.OnApplySettings += Drive;
        }

        private void OnDisable() { VRC_AvatarParameterDriver.OnApplySettings -= Drive; Release(); if (_grabber != null) _grabber.enabled = true; }

        private void Update()
        {
            _elsewhere = Elsewhere != null && Elsewhere();
            if (!_elsewhere && _animator != null && _animator.runtimeAnimatorController != Fx)
            {
                var now = _animator.runtimeAnimatorController;
                // a dance somebody is testing goes on, until they ask
                _ours = now == null || _forced || Array.IndexOf(Before, now) >= 0;
                if (_ours)
                {
                    _animator.runtimeAnimatorController = Fx;
                    _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    if (Has("IsLocal", AnimatorControllerParameterType.Bool)) _animator.SetBool("IsLocal", true);
                    // PhysBones and contacts look for their parameters once, when they start: they had another controller, or none
                    foreach (var bone in GetComponentsInChildren<global::VRC.Dynamics.VRCPhysBoneBase>(true)) global::VRC.Dynamics.VRCPhysBoneBase.OnInitialize?.Invoke(bone);
                    foreach (var contact in GetComponentsInChildren<global::VRC.Dynamics.ContactBase>(true)) global::VRC.Dynamics.ContactBase.OnInitialize?.Invoke(contact);
                }
            }
            Look();
        }

        private void LateUpdate()
        {
            if (Runs && _rest.Count > 0)
            {
                // a controller without any body animation folds a humanoid up: it stands as it does in the scene
                foreach (var (bone, turn) in _rest) if (bone != null) bone.localRotation = turn;
                _rest[0].bone.localPosition = _hips;
                Pose();
            }
            // an emulator poses the avatar at each frame, and this comes on top
            else if (_elsewhere && (ArmsDown > 0f || Elbows > 0f)) { Undo(); Pose(); for (int i = 0; i < 4; i++) if (Bent(i) != null) _bent[i] = Bent(i).localRotation; }
        }

        // a bone that nothing has moved since would be turned again and again
        private readonly Quaternion[] _straight = new Quaternion[4], _bent = new Quaternion[4];
        private Transform Bent(int i) => i < 2 ? _upper[i] : _lower[i - 2];
        private void Undo()
        {
            for (int i = 0; i < 4; i++)
            {
                var bone = Bent(i);
                if (bone == null) continue;
                if (bone.localRotation == _bent[i]) bone.localRotation = _straight[i]; else _straight[i] = bone.localRotation;
            }
        }

        private void Pose()
        {
            for (int i = 0; i < 2; i++)
            {
                if (_upper[i] == null || _lower[i] == null || _hand[i] == null) continue;
                var arm = (_lower[i].position - _upper[i].position).normalized;
                float up = Mathf.Asin(Mathf.Clamp(-Vector3.Dot(arm, transform.up), -1f, 1f)) * Mathf.Rad2Deg;
                _upper[i].rotation = Quaternion.AngleAxis((i == 0 ? 1f : -1f) * ArmsDown * Mathf.Max(0f, 78f - up), transform.forward) * _upper[i].rotation;
                var hinge = Vector3.Cross((_hand[i].position - _lower[i].position).normalized, transform.forward);
                if (hinge.sqrMagnitude > 1e-4f) _lower[i].rotation = Quaternion.AngleAxis(Elbows * 125f, hinge.normalized) * _lower[i].rotation;
            }
        }

        // ------------------------------------------------------------------ parameters

        private bool Has(string name, AnimatorControllerParameterType type)
        {
            foreach (var p in _animator.parameters) if (p.name == name && p.type == type) return true;
            return false;
        }

        // what the game does with the parameter drivers of a controller
        private void Drive(VRC_AvatarParameterDriver driver, Animator animator)
        {
            if (animator != _animator || !Runs || driver.parameters == null) return;
            foreach (var x in driver.parameters)
                switch (x.type)
                {
                    case VRC_AvatarParameterDriver.ChangeType.Set: Write(x.name, x.value); break;
                    case VRC_AvatarParameterDriver.ChangeType.Add: Write(x.name, Read(x.name) + x.value); break;
                    case VRC_AvatarParameterDriver.ChangeType.Random: Write(x.name, UnityEngine.Random.Range(x.valueMin, x.valueMax)); break;
                    case VRC_AvatarParameterDriver.ChangeType.Copy:
                        // as in the game: what an animation writes cannot be copied
                        float v = _animator.IsParameterControlledByCurve(x.source) ? 0f : Read(x.source);
                        Write(x.name, x.convertRange ? x.destMin + (v - x.sourceMin) / Mathf.Max(x.sourceMax - x.sourceMin, 1e-6f) * (x.destMax - x.destMin) : v);
                        break;
                }
        }

        public float Read(string name)
        {
            if (_elsewhere) return ReadThere?.Invoke(name) ?? 0f;
            foreach (var p in _animator.parameters)
                if (p.name == name)
                    return p.type == AnimatorControllerParameterType.Float ? _animator.GetFloat(name) : p.type == AnimatorControllerParameterType.Int ? _animator.GetInteger(name) : _animator.GetBool(name) ? 1f : 0f;
            return 0f;
        }

        public void Write(string name, float value)
        {
            if (_elsewhere) { WriteThere?.Invoke(name, value); return; }
            foreach (var p in _animator.parameters)
            {
                if (p.name != name) continue;
                if (p.type == AnimatorControllerParameterType.Float) _animator.SetFloat(name, value);
                else if (p.type == AnimatorControllerParameterType.Int) _animator.SetInteger(name, Mathf.RoundToInt(value));
                else _animator.SetBool(name, value > 0.5f);
            }
        }

        // ------------------------------------------------------------------ the Game view

        private float Zoom => Mathf.Max(1f, Screen.height / 1000f);

        private void Look()
        {
            if (_camera == null || !_camera.isActiveAndEnabled)
            {
                _camera = null;
                foreach (var c in Camera.allCameras) if (c.cameraType == CameraType.Game && c.targetTexture == null && c.targetDisplay == 0) _camera = c;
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
            _over = _panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y) / Zoom);
            Hand(mouse);

            bool inside = mouse.x >= 0f && mouse.y >= 0f && mouse.x <= Screen.width && mouse.y <= Screen.height;
            float wheel = inside && !_over ? Input.mouseScrollDelta.y : 0f;
            bool turn = Input.GetMouseButton(1) && !Input.GetMouseButton(0), move = Input.GetMouseButton(2);
            if (!turn && !move && Mathf.Abs(wheel) < 0.01f) return;
            var at = _camera.transform;
            if (_far <= 0f)
            {
                var chest = _rest.Count > 0 && _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Spine).position : transform.position + transform.up;
                _far = Mathf.Max(0.3f, Vector3.Dot(chest - at.position, at.forward));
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

        /// <summary>
        /// The mouse on a ball holds it as a hand does, however small the avatar is on the screen. Everywhere else the SDK's own mouse
        /// grab works as usual, for the hair and the ears, but not through the panel.
        /// </summary>
        private void Hand(Vector3 mouse)
        {
            var manager = global::VRC.Dynamics.PhysBoneManager.Inst;
            if (manager == null) return;
            if (_grabber == null) _grabber = manager.GetComponent("PhysBoneGrabHelper") as Behaviour;
            bool pressed = Input.GetMouseButtonDown(0);
            var row = _over || _held != null ? null : Under(mouse);
            if (_grabber != null && (pressed || !Input.GetMouseButton(0))) _grabber.enabled = !_over && row == null;
            var at = _camera.transform;
            if (pressed && row != null)
            {
                var ball = row.Ball.position;
                _held = manager.AttemptGrab(row.Bone.playerId, new Ray(at.position, (ball - at.position).normalized), out _);
                _plane = new Plane(-at.forward, ball);
                _offset = Vector3.zero;
                if (_held != null && On(mouse, out var hit)) _offset = ball - hit;
            }
            if (_held == null) return;
            if (!Input.GetMouseButton(0)) Release();
            else if (On(mouse, out var to)) _held.GlobalPosition = to + _offset;
        }

        private bool On(Vector3 mouse, out Vector3 hit)
        {
            var ray = _camera.ScreenPointToRay(mouse);
            bool ok = _plane.Raycast(ray, out float far);
            hit = ray.GetPoint(far);
            return ok;
        }

        private void Release()
        {
            var manager = global::VRC.Dynamics.PhysBoneManager.Inst;
            if (_held != null && manager != null) manager.ReleaseGrab(_held);
            _held = null;
        }

        private Row Under(Vector3 mouse)
        {
            Row best = null;
            float near = 15f * Zoom;
            foreach (var row in Rows)
            {
                if (row.Ball == null || row.Bone == null || !row.Ball.gameObject.activeInHierarchy) continue;
                var p = _camera.WorldToScreenPoint(row.Ball.position);
                float d = p.z > 0f ? ((Vector2)p - (Vector2)mouse).magnitude : float.MaxValue;
                if (d < near) { near = d; best = row; }
            }
            return best;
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
            _panel = GUILayout.Window(0x4B53, _panel, Panel, "Clothes Slide", _window, GUILayout.Width(Wide));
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
            foreach (var row in Rows)
            {
                if (row.Ball == null || !row.Ball.gameObject.activeInHierarchy) continue;
                var p = _camera.WorldToScreenPoint(row.Ball.position);
                if (p.z <= 0f) continue;
                var at = new Vector2(p.x, Screen.height - p.y) / Zoom;
                bool held = row.Bone != null && row.Bone.IsGrabbed, near = held || (!_over && (mouse - at).magnitude < 15f);
                float size = near ? 26f : 20f;
                GUI.color = held ? new Color(1f, 0.45f, 0.85f) : new Color(0.72f, 0.38f, 1f, near ? 1f : 0.85f);
                GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), _dot);
                GUI.color = Color.white;
                if (near) GUI.Label(new Rect(at.x + 16f, at.y - 11f, 260f, 22f), row.Label);
            }
        }

        private void Panel(int id)
        {
            GUILayout.Label(Texts[0]);
            GUILayout.Label(Texts[1]);
            if (_elsewhere && !There) GUILayout.Label(Texts[6]);
            else if (!_elsewhere && !Runs)
            {
                GUILayout.Label(Texts[7]);
                if (GUILayout.Button(Texts[8])) _forced = true;
            }
            else
            {
                foreach (var row in Rows)
                {
                    GUILayout.BeginHorizontal();
                    if (HasMenu)
                    {
                        bool on = Read(row.On) > 0.5f, now = GUILayout.Toggle(on, "", GUILayout.Width(18f));
                        if (now != on) Write(row.On, now ? 1f : 0f);
                    }
                    GUILayout.Label(row.Label, GUILayout.Width(Label));
                    bool held = row.Bone != null && row.Bone.IsGrabbed;
                    float was = Mathf.Clamp01(Read(held ? row.At : row.Value)), to = GUILayout.HorizontalSlider(was, 0f, 1f);
                    if (!held && !Mathf.Approximately(was, to)) Write(row.Value, to);
                    GUILayout.EndHorizontal();
                }
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(Texts[2])) foreach (var row in Rows) Write(row.Value, 0f);
                if (HasMenu) { bool on = Read(All) > 0.5f, now = GUILayout.Toggle(on, Texts[3], "button"); if (now != on) Write(All, now ? 1f : 0f); }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Label(Texts[4], GUILayout.Width(Label)); ArmsDown = GUILayout.HorizontalSlider(ArmsDown, 0f, 1f); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Label(Texts[5], GUILayout.Width(Label)); Elbows = GUILayout.HorizontalSlider(Elbows, 0f, 1f); GUILayout.EndHorizontal();
            }
            GUI.DragWindow();
        }
    }
}
#endif
