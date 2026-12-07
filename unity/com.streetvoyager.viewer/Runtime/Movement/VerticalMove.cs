using UnityEngine;
using UnityEngine.InputSystem;
using StreetVoyager.Views;

namespace StreetVoyager.Movement
{
    /// <summary>
    /// Raise / lower the XR rig with controller buttons (default: right controller B = up, A = down).
    /// Put this on the "XR Origin" object of the rig. Works alongside the Continuous/Dynamic Move Provider
    /// as long as its Use Gravity is off (otherwise gravity pulls you back down).
    /// </summary>
    public class VerticalMove : MonoBehaviour
    {
        [SerializeField] private float _speed = 1.5f;          // metres per second
        [SerializeField] private float _tabletopSpeed = 0.3f;  // in the Tabletop view (a table, not a street)
        [Tooltip("Found automatically when left empty.")]
        [SerializeField] private ViewModeController _viewModes;
        [SerializeField] private float _minHeight = -1f;       // rig origin limits, relative to the road
        [SerializeField] private float _maxHeight = 20f;

        [SerializeField] private InputActionProperty _upAction = new InputActionProperty(
            new InputAction("Up", InputActionType.Button, "<XRController>{RightHand}/secondaryButton"));
        [SerializeField] private InputActionProperty _downAction = new InputActionProperty(
            new InputAction("Down", InputActionType.Button, "<XRController>{RightHand}/primaryButton"));

        CharacterController _controller;

        void Awake()
        {
            _controller = GetComponent<CharacterController>();
            if (_viewModes == null)
                _viewModes = FindObjectOfType<ViewModeController>();
        }

        void OnEnable()
        {
            _upAction.action?.Enable();
            _downAction.action?.Enable();
        }

        void OnDisable()
        {
            _upAction.action?.Disable();
            _downAction.action?.Disable();
        }

        void Update()
        {
            float dir = 0f;
            if (_upAction.action != null && _upAction.action.IsPressed()) dir += 1f;
            if (_downAction.action != null && _downAction.action.IsPressed()) dir -= 1f;
            if (dir == 0f)
                return;

            float y = transform.position.y;
            float v = _viewModes != null && _viewModes.CurrentMode == ViewModeController.Mode.Tabletop ? _tabletopSpeed : _speed;
            float dy = Mathf.Clamp(y + dir * v * Time.deltaTime, _minHeight, _maxHeight) - y;
            // The move providers drive the rig through a CharacterController, which would undo a direct
            // transform change, so move through it when present.
            if (_controller != null && _controller.enabled)
                _controller.Move(new Vector3(0f, dy, 0f));
            else
                transform.position += new Vector3(0f, dy, 0f);
        }
    }
}
