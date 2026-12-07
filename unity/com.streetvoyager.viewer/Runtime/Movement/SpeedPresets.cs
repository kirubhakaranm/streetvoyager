using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using StreetVoyager.Views;

namespace StreetVoyager.Movement
{
    /// <summary>
    /// Step the thumbstick movement speed through presets with controller buttons
    /// (default: left controller Y = faster, X = slower; the first preset is the default speed).
    /// The Tabletop view uses its own, much slower presets (same step): you walk around a table, not a street.
    /// Put this on the "XR Origin" object; it finds the rig's move provider automatically.
    /// </summary>
    public class SpeedPresets : MonoBehaviour
    {
        [Tooltip("Rig's Continuous/Dynamic Move Provider. Found automatically when left empty.")]
        [SerializeField] private ContinuousMoveProviderBase _moveProvider;

        [Tooltip("Speeds in metres per second, slowest first. The first one is the default.")]
        [SerializeField] private float[] _presets = { 2f, 5f, 10f, 20f };
        [Tooltip("Speeds in the Tabletop view, one per preset above")]
        [SerializeField] private float[] _tabletopPresets = { 0.3f, 0.6f, 1f, 1.5f };
        [Tooltip("Found automatically when left empty.")]
        [SerializeField] private ViewModeController _viewModes;

        [SerializeField] private InputActionProperty _fasterAction = new InputActionProperty(
            new InputAction("Faster", InputActionType.Button, "<XRController>{LeftHand}/secondaryButton"));
        [SerializeField] private InputActionProperty _slowerAction = new InputActionProperty(
            new InputAction("Slower", InputActionType.Button, "<XRController>{LeftHand}/primaryButton"));

        int _index;
        bool _tabletop;
        bool _fasterWasHeld;
        bool _slowerWasHeld;

        void Awake()
        {
            if (_moveProvider == null)
                _moveProvider = GetComponentInChildren<ContinuousMoveProviderBase>(true);
            if (_moveProvider == null)
                _moveProvider = FindObjectOfType<ContinuousMoveProviderBase>();
            if (_moveProvider == null || _presets == null || _presets.Length == 0)
            {
                Debug.LogError("SpeedPresets: no move provider found, or no presets set.", this);
                enabled = false;
                return;
            }
            if (_viewModes == null)
                _viewModes = FindObjectOfType<ViewModeController>();
            Apply();
        }

        void OnEnable()
        {
            _fasterAction.action?.Enable();
            _slowerAction.action?.Enable();
        }

        void OnDisable()
        {
            _fasterAction.action?.Disable();
            _slowerAction.action?.Disable();
        }

        void Update()
        {
            // Detect presses as released -> held transitions of IsPressed(); WasPressedThisFrame() missed
            // XR button presses here, while the held state (as used by VerticalMove) is reliable.
            bool fasterHeld = _fasterAction.action != null && _fasterAction.action.IsPressed();
            bool slowerHeld = _slowerAction.action != null && _slowerAction.action.IsPressed();
            int index = _index;
            if (fasterHeld && !_fasterWasHeld)
                index = Mathf.Min(index + 1, _presets.Length - 1);
            if (slowerHeld && !_slowerWasHeld)
                index = Mathf.Max(index - 1, 0);
            _fasterWasHeld = fasterHeld;
            _slowerWasHeld = slowerHeld;
            bool tabletop = _viewModes != null && _viewModes.CurrentMode == ViewModeController.Mode.Tabletop;
            if (index == _index && tabletop == _tabletop)
                return;
            _tabletop = tabletop;
            _index = index;
            Apply();
        }

        public float CurrentSpeed
        {
            get
            {
                var p = _tabletop && _tabletopPresets != null && _tabletopPresets.Length > 0 ? _tabletopPresets : _presets;
                return p != null && p.Length > 0 ? p[Mathf.Min(_index, p.Length - 1)] : 0f;
            }
        }

        // next preset, wrapping round to the slowest (Home menu)
        public void Cycle()
        {
            if (!enabled)
                return;
            _index = (_index + 1) % _presets.Length;
            Apply();
        }

        void Apply()
        {
            _moveProvider.moveSpeed = CurrentSpeed;
            Debug.Log($"Move speed: {CurrentSpeed} m/s{(_tabletop ? " (tabletop)" : "")}");
        }
    }
}
