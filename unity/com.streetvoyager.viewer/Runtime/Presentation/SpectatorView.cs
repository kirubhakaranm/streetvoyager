using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using StreetVoyager.Core;
using StreetVoyager.Views;

namespace StreetVoyager.Presentation
{
    /// <summary>
    /// The audience view on the desktop window (the monitor / projector) while someone is in the headset.
    /// Unity's default mirror shows the headset eye as is, with every small head movement: steady for the wearer,
    /// jittery for people watching a flat screen. Instead, a separate camera draws the window: it follows the head
    /// smoothly (small movements and quick glances are filtered out, deliberate turns come through), keeps the
    /// horizon level (no head tilt) and has a wider view. Riding in a car or drone passes through unsmoothed: only
    /// the head's motion relative to the rig is smoothed, so the view never lags behind the vehicle.
    /// It costs a second render of the scene, kept small: 1280 x 720 at most, every third frame (every other one
    /// while riding, when the street moves past quickly).
    /// The camera is placed just before it renders (Camera.onPreCull), when the car has moved the rig for this frame
    /// and the headset pose is final: placed earlier, it could be a frame behind the car (in the Driver view that is
    /// enough to put it into the seat behind the eye).
    ///   Off by default (it costs VR frame rate on a 4 GB laptop GPU; StreetVoyagerConfig.spectatorOnByDefault);
    ///   the Settings panel or F2 switches it (remembered in UserSettings)
    /// Not active without a headset (the window is then the normal desktop view).
    /// </summary>
    public class SpectatorView : MonoBehaviour
    {
        [SerializeField] private float _positionSmoothing = 0.35f;   // seconds (time constant)
        [SerializeField] private float _rotationSmoothing = 0.45f;
        [SerializeField] private float _fieldOfView = 70f;           // vertical, degrees (about 105 degrees across on a 16:9 screen)
        [SerializeField] private int _maxHeight = 720;
        [SerializeField] private int _renderEvery = 3;               // frames (its motion is smoothed, so ~25-30 fps reads as smooth)
        [SerializeField] private int _renderEveryRiding = 2;         // in the Driver and Drone views

        // for testing on a machine without a headset (EditorBridge "setting spectator=test")
        public static bool forceWithoutHeadset;

        static SpectatorView s_instance;

        Camera _cam;
        RenderTexture _texture;
        Transform _head;
        Vector3 _localPos;
        Quaternion _localRot;
        bool _hasPose, _on, _drawing;
        float _lastPlaced;
        ViewModeController _views;   // _drawing: we draw the window (the headset mirror is off)
        GameViewRenderMode _mirrorMode = GameViewRenderMode.LeftEye;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (s_instance != null)
                return;
            var go = new GameObject("SpectatorView");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<SpectatorView>();
        }

        void Awake()
        {
            _on = UserSettings.Spectator;
            _mirrorMode = XRSettings.gameViewRenderMode;
            var go = new GameObject("Spectator camera");
            go.transform.SetParent(transform, false);
            _cam = go.AddComponent<Camera>();
            _cam.stereoTargetEye = StereoTargetEyeMask.None;   // the window only, never the headset
            _cam.enabled = false;
            Camera.onPreCull += OnPreCullCamera;
        }

        bool Active => _on && (XRSettings.isDeviceActive || forceWithoutHeadset);

        // the setting (Settings panel; F2 toggles it too), remembered between runs
        public static bool On
        {
            get => s_instance != null ? s_instance._on : UserSettings.Spectator;
            set
            {
                if (s_instance != null)
                    s_instance._on = value;
                UserSettings.Spectator = value;
            }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f2Key.wasPressedThisFrame)
                On = !_on;
        }

        void LateUpdate()
        {
            var main = Camera.main;
            bool active = Active && main != null && main != _cam;
            // the headset mirror goes off while we draw the window, and comes back when we stop
            if (active != _drawing)
            {
                if (XRSettings.isDeviceActive)
                    XRSettings.gameViewRenderMode = active ? GameViewRenderMode.None : _mirrorMode;
                _drawing = active;
            }
            if (!active)
            {
                _cam.enabled = false;
                _hasPose = false;
                return;
            }

            // look like the main camera (each scene sets its own sky, background and layers)
            _cam.clearFlags = main.clearFlags;
            _cam.backgroundColor = main.backgroundColor;
            _cam.cullingMask = main.cullingMask;
            _cam.nearClipPlane = main.nearClipPlane;
            _cam.farClipPlane = main.farClipPlane;
            _cam.fieldOfView = _fieldOfView;

            int h = Mathf.Min(Screen.height, _maxHeight), w = Mathf.Max(1, Mathf.RoundToInt(h * (float)Screen.width / Mathf.Max(Screen.height, 1)));
            if (_texture == null || _texture.width != w || _texture.height != h)
            {
                if (_texture != null)
                    _texture.Release();
                _texture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "Spectator view", antiAliasing = 2 };
                _cam.targetTexture = _texture;
            }
            if (_views == null || _views.gameObject.scene != main.gameObject.scene)
                _views = FindObjectOfType<ViewModeController>();
            bool riding = _views != null && (_views.CurrentMode == ViewModeController.Mode.Driver || _views.CurrentMode == ViewModeController.Mode.Drone);
            _cam.enabled = Time.frameCount % Mathf.Max(riding ? _renderEveryRiding : _renderEvery, 1) == 0;
        }

        // Place the camera right before it renders: the rig and the headset pose are final by then.
        void OnPreCullCamera(Camera cam)
        {
            if (cam != _cam)
                return;
            var main = Camera.main;
            if (main == null)
                return;
            // smooth the head relative to the rig (its parent), so riding along is not delayed
            var head = main.transform;
            var frame = head.parent;
            var pos = frame != null ? frame.InverseTransformPoint(head.position) : head.position;
            var rot = frame != null ? Quaternion.Inverse(frame.rotation) * head.rotation : head.rotation;
            float now = Time.unscaledTime;
            if (head != _head || !_hasPose)
            {
                _head = head;
                _localPos = pos;
                _localRot = rot;
                _hasPose = true;
                _lastPlaced = now;
            }
            float dt = Mathf.Clamp(now - _lastPlaced, 0f, 0.25f);
            _lastPlaced = now;
            _localPos = Vector3.Lerp(_localPos, pos, 1f - Mathf.Exp(-dt / _positionSmoothing));
            _localRot = Quaternion.Slerp(_localRot, rot, 1f - Mathf.Exp(-dt / _rotationSmoothing));
            var worldPos = frame != null ? frame.TransformPoint(_localPos) : _localPos;
            var worldRot = frame != null ? frame.rotation * _localRot : _localRot;
            // level horizon: keep where it looks, drop the roll
            var fwd = worldRot * Vector3.forward;
            if (Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) < 0.99f)
                worldRot = Quaternion.LookRotation(fwd, Vector3.up);
            _cam.transform.SetPositionAndRotation(worldPos, worldRot);
        }

        // the window: the spectator image, stretched over it (drawn to the desktop window only)
        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !_drawing || !_hasPose || _texture == null)
                return;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _texture, ScaleMode.StretchToFill, false);
        }

        void OnDestroy()
        {
            Camera.onPreCull -= OnPreCullCamera;
            if (_drawing && XRSettings.isDeviceActive)
                XRSettings.gameViewRenderMode = _mirrorMode;
            if (_texture != null)
                _texture.Release();
        }
    }
}
