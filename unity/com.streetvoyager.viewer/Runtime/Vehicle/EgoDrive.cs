using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.Views;

namespace StreetVoyager.Vehicle
{
    /// <summary>
    /// Drive the recording car yourself (Driver view → Drive), to see a scene through a driver's eyes and compare
    /// with what the recording (or a driving model) did. A kinematic bicycle model, the standard description of a
    /// car's motion at street speeds: the car turns about its rear axle by its steering angle and never slides
    /// sideways. The road height follows the nearest point of the recorded drive.
    ///   right trigger  throttle            left trigger  brake, then reverse once stopped      left stick  steer
    ///   keyboard: W throttle, S brake / reverse, A / D steer
    /// Your path is recorded against the traffic clock: after you stop driving, the car follows your path for the
    /// time you drove (so a capture of that stretch uses it) and the original recording elsewhere. A new drive clears it.
    /// Note: 3DGS scenes look their best near the recorded path; a full lane change away from it shows artifacts.
    /// </summary>
    public class EgoDrive : MonoBehaviour
    {
        [SerializeField] private float _wheelbase = 2.6f;         // metres (rear axle = the car's origin, as in the datasets)
        [SerializeField] private float _maxSteer = 35f;           // degrees at the front wheels
        [SerializeField] private float _steerRate = 120f;         // degrees per second
        [SerializeField] private float _acceleration = 3f;        // m/s²
        [SerializeField] private float _braking = 7f;
        [SerializeField] private float _maxSpeed = 10f;           // m/s (about 22 mph)
        [SerializeField] private float _maxReverse = 3f;
        [SerializeField] private float _rolling = 0.4f;           // slowing down without throttle (m/s²)
        [SerializeField] private float _maxLateral = 4f;          // sideways acceleration the tyres allow in normal driving (m/s²)
        [SerializeField] private float _maxOffPath = 8f;          // the reconstruction only exists near the recorded drive (metres)

        InputAction _throttle, _brake, _steerInput;
        ViewModeController _views;
        TrackPlayer _player;
        TimeControls _time;
        bool _timeWasEnabled;
        Vector3 _pos;          // scene-local, on the road
        float _yaw, _speed, _steer;
        readonly List<float> _frames = new List<float>();
        readonly List<Vector3> _positions = new List<Vector3>();
        readonly List<float> _yaws = new List<float>();

        // for tests without controllers (EditorBridge "drive"): added to the inputs
        [SerializeField] [System.NonSerialized] private float _testThrottle;
        [SerializeField] [System.NonSerialized] private float _testBrake;
        [SerializeField] [System.NonSerialized] private float _testSteer;

        public float TestThrottle { get => _testThrottle; set => _testThrottle = value; }
        public float TestBrake { get => _testBrake; set => _testBrake = value; }
        public float TestSteer { get => _testSteer; set => _testSteer = value; }

        public bool Active { get; private set; }
        public float SpeedMph => _speed / TrackPlayer.MetresPerSecondPerMph;
        public bool HasPath => _frames.Count > 1;
        public float Heading => _yaw;
        public bool AtEdge { get; private set; }   // stopped at the edge of the reconstructed area

        void Awake()
        {
            _views = GetComponent<ViewModeController>();
            _player = GetComponent<TrackPlayer>();
            if (_player == null)
                _player = FindObjectOfType<TrackPlayer>();
            _time = FindObjectOfType<TimeControls>();
            _throttle = new InputAction("Throttle", InputActionType.Value);
            _throttle.AddBinding("<XRController>{RightHand}/trigger");
            _throttle.AddBinding("<Keyboard>/w");
            _brake = new InputAction("Brake", InputActionType.Value);
            _brake.AddBinding("<XRController>{LeftHand}/trigger");
            _brake.AddBinding("<Keyboard>/s");
            _steerInput = new InputAction("Steer", InputActionType.Value);
            _steerInput.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}/x");
            _steerInput.AddBinding("<XRController>{LeftHand}/thumbstick/x");
            _steerInput.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
        }

        void OnDestroy()
        {
            _throttle?.Dispose();
            _brake?.Dispose();
            _steerInput?.Dispose();
        }

        public void Toggle()
        {
            if (Active)
                Stop();
            else
                Begin();
        }

        // take over from the recording at its current pose and speed
        public void Begin()
        {
            if (Active || _views == null || !_views.HasEgo || _player == null)
                return;
            _views.EgoLocalAt(_player.Frame, out var p, out var r);
            _views.EgoLocalAt(_player.Frame + 1f, out var p1, out _);
            _pos = p;
            var fwd = r * Vector3.forward;
            _yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            _speed = _player.Paused ? 0f : Vector3.Distance(p, p1) * _player.Fps;
            _steer = 0f;
            _frames.Clear();
            _positions.Clear();
            _yaws.Clear();
            _throttle.Enable();
            _brake.Enable();
            _steerInput.Enable();
            if (_time != null)
            {
                _timeWasEnabled = _time.enabled;
                _time.enabled = false;   // the triggers drive now
            }
            if (_player.Paused)
                _player.Paused = false;   // the world moves while you drive
            Active = true;
            HintSystem.Show("drive", "Right trigger: throttle · left trigger: brake, then reverse · left stick: steer. Drive again to stop.", 7f);
        }

        public void Stop()
        {
            if (!Active)
                return;
            Active = false;
            _speed = 0f;
            _throttle.Disable();
            _brake.Disable();
            _steerInput.Disable();
            if (_time != null)
                _time.enabled = _timeWasEnabled;
        }

        void Update()
        {
            if (!Active)
                return;
            float dt = Time.deltaTime;
            float throttle = Mathf.Clamp01(_throttle.ReadValue<float>() + _testThrottle);
            float brake = Mathf.Clamp01(_brake.ReadValue<float>() + _testBrake);
            float steerIn = Mathf.Clamp(_steerInput.ReadValue<float>() + _testSteer, -1f, 1f);
            if (Mathf.Abs(steerIn) < 0.1f)
                steerIn = 0f;
            _steer = Mathf.MoveTowards(_steer, steerIn * _maxSteer, _steerRate * dt);

            float accel = throttle * _acceleration;
            if (brake > 0.05f)
                accel -= _speed > 0.2f ? brake * _braking : brake * _acceleration * 0.6f;   // brake, then reverse
            if (throttle < 0.05f && brake < 0.05f)
                accel -= Mathf.Sign(_speed) * Mathf.Min(_rolling, Mathf.Abs(_speed) / Mathf.Max(dt, 1e-4f));
            _speed = Mathf.Clamp(_speed + accel * dt, -_maxReverse, _maxSpeed);

            // bicycle model about the rear axle; the scene's own frame may be flipped relative to the world, so a
            // right turn in the world can be a left turn in scene coordinates
            var s = transform.lossyScale;
            float hand = (transform.up.y >= 0f ? 1f : -1f) * (s.x * s.y * s.z >= 0f ? 1f : -1f);
            float yawRate = _speed / _wheelbase * Mathf.Tan(_steer * Mathf.Deg2Rad);   // rad/s
            // grip: at speed the same steering would need more sideways force than the tyres give (v * yawRate)
            float limit = _maxLateral / Mathf.Max(Mathf.Abs(_speed), 1f);
            yawRate = Mathf.Clamp(yawRate, -limit, limit);
            _yaw = Mathf.Repeat(_yaw + hand * yawRate * Mathf.Rad2Deg * dt, 360f);
            _pos += Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward * (_speed * dt);
            // stay where the scene exists: within maxOffPath of the recorded drive; at the edge the car brushes along it
            // (slowing, still steerable) instead of leaving
            var near = _views.NearestOnPath(_pos);
            var off = new Vector3(_pos.x - near.x, 0f, _pos.z - near.z);
            if (off.magnitude > _maxOffPath)
            {
                _pos = new Vector3(near.x, _pos.y, near.z) + off.normalized * _maxOffPath;
                _speed *= Mathf.Exp(-3f * dt);
                AtEdge = true;
            }
            else
                AtEdge = false;
            _pos.y = near.y;

            // the path against the traffic clock (one sample per clip frame)
            float f = _player.Frame;
            if (_frames.Count == 0 || f > _frames[_frames.Count - 1] + 0.5f)
            {
                _frames.Add(f);
                _positions.Add(_pos);
                _yaws.Add(_yaw);
            }
            else if (f < _frames[_frames.Count - 1] - 0.5f)
            {
                // the clip looped: what came before belongs to another pass; start the path again
                _frames.Clear();
                _positions.Clear();
                _yaws.Clear();
            }
        }

        // The car's pose (scene-local) at a traffic frame: live while driving; afterwards along the driven path
        // where it covers that frame. False: use the recording.
        public bool TryPose(float frame, out Vector3 pos, out Quaternion rot)
        {
            if (Active)
            {
                pos = _pos;
                rot = Quaternion.Euler(0f, _yaw, 0f);
                return true;
            }
            pos = default;
            rot = Quaternion.identity;
            int n = _frames.Count;
            if (n < 2 || frame < _frames[0] || frame > _frames[n - 1])
                return false;
            int k = 0;
            while (k < n - 2 && _frames[k + 1] <= frame)
                k++;
            float a = Mathf.InverseLerp(_frames[k], _frames[k + 1], frame);
            pos = Vector3.Lerp(_positions[k], _positions[k + 1], a);
            rot = Quaternion.Euler(0f, Mathf.LerpAngle(_yaws[k], _yaws[k + 1], a), 0f);
            return true;
        }
    }
}
