using UnityEngine;
using UnityEngine.InputSystem;
using StreetVoyager.Onboarding;
using StreetVoyager.UI;

namespace StreetVoyager.Playback
{
    /// <summary>
    /// Controller (and keyboard) time controls for TrackPlayer:
    ///   pause / resume   right trigger   (Space)
    ///   rewind (hold)    right grip      (Left arrow)
    ///   fast-fwd (hold)  left grip       (Right arrow)
    ///   replay           left trigger    (R)
    /// Rewind / fast-forward also work while paused, so traffic can be frozen and scrubbed.
    /// Put this on the "StreetScene" object (next to TrackPlayer) or anywhere in the scene.
    /// </summary>
    public class TimeControls : MonoBehaviour
    {
        [Tooltip("Found automatically when left empty.")]
        [SerializeField] private TrackPlayer _player;
        [SerializeField] private float _rewindRate = -2f;
        [SerializeField] private float _fastForwardRate = 3f;
        [Tooltip("Rate while no grip is held; set by the Home menu (1 normal, negative rewinds, > 1 fast-forwards)")]
        [SerializeField] private float _menuRate = 1f;

        [SerializeField] private InputActionProperty _pauseAction = Button("Pause", "<XRController>{RightHand}/triggerPressed", "<Keyboard>/space");
        [SerializeField] private InputActionProperty _rewindAction = Button("Rewind", "<XRController>{RightHand}/gripPressed", "<Keyboard>/leftArrow");
        [SerializeField] private InputActionProperty _fastForwardAction = Button("FastForward", "<XRController>{LeftHand}/gripPressed", "<Keyboard>/rightArrow");
        [SerializeField] private InputActionProperty _replayAction = Button("Replay", "<XRController>{LeftHand}/triggerPressed", "<Keyboard>/r");

        public TrackPlayer Player { get => _player; set => _player = value; }
        public float RewindRate => _rewindRate;
        public float FastForwardRate => _fastForwardRate;
        public float MenuRate { get => _menuRate; set => _menuRate = value; }

        bool _pauseWasHeld;
        bool _replayWasHeld;
        float _lastRate = 1f;

        static InputActionProperty Button(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (var b in bindings)
                action.AddBinding(b);
            return new InputActionProperty(action);
        }

        void Awake()
        {
            if (_player == null)
                _player = FindObjectOfType<TrackPlayer>();
            if (_player == null)
            {
                Debug.LogError("TimeControls: no TrackPlayer in the scene.", this);
                enabled = false;
            }
        }

        void OnEnable()
        {
            foreach (var a in Actions())
                a.action?.Enable();
        }

        void OnDisable()
        {
            foreach (var a in Actions())
                a.action?.Disable();
        }

        InputActionProperty[] Actions() => new[] { _pauseAction, _rewindAction, _fastForwardAction, _replayAction };

        static bool Held(InputActionProperty p) => p.action != null && p.action.IsPressed();

        void Update()
        {
            // presses detected as released -> held transitions (reliable for XR buttons)
            bool pauseHeld = Held(_pauseAction);
            if (pauseHeld && !_pauseWasHeld && !UiPointer.IsPointerOverUi)   // the trigger is pressing a menu button
            {
                _player.Paused = !_player.Paused;
                Debug.Log(_player.Paused ? "Time: paused" : "Time: playing");
            }
            _pauseWasHeld = pauseHeld;

            bool replayHeld = Held(_replayAction);
            if (replayHeld && !_replayWasHeld)
            {
                _player.Restart();
                Debug.Log("Time: replay from start");
            }
            _replayWasHeld = replayHeld;

            // holding a grip overrides the rate; releasing returns to normal speed
            float rate = Held(_rewindAction) ? _rewindRate : Held(_fastForwardAction) ? _fastForwardRate : _menuRate;
            if (!Mathf.Approximately(rate, _lastRate))
                Debug.Log(rate < 0f ? $"Time: rewind {rate}x" : rate > 1f ? $"Time: fast-forward {rate}x" : "Time: normal speed");
            _player.PlaybackRate = rate;
            _lastRate = rate;
        }
    }
}
