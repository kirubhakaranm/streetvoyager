using UnityEngine;
using UnityEngine.InputSystem;
using StreetVoyager.Editing;

namespace StreetVoyager.Movement
{
    /// <summary>
    /// Desktop navigation when no VR headset is active (e.g. on a Mac):
    ///   look   hold right mouse and drag, or hold Option/Alt and move the mouse / glide on the trackpad (no click),
    ///          or keys F / H (turn left / right), T / G (look up / down)
    ///   move   W A S D along the view, Shift = faster
    /// Right mouse belongs to the car editor while editing (drag a car), so mouse look pauses then.
    /// The importer puts this on the desktop camera it creates when the XR rig is missing.
    /// </summary>
    public class DesktopFly : MonoBehaviour
    {
        [SerializeField] private float _speed = 5f;            // metres per second
        [SerializeField] private float _fastMultiplier = 4f;
        [SerializeField] private float _lookSensitivity = 0.15f;
        [SerializeField] private float _keyTurnSpeed = 90f;     // degrees per second for F / H / T / G

        CarEditor _editor;
        float _yaw, _pitch;

        void Start()
        {
            _editor = FindObjectOfType<CarEditor>();
            var e = transform.eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180f ? e.x - 360f : e.x;
        }

        void Update()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive)
                return;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool editing = _editor != null && _editor.IsEditing;
            bool altLook = kb != null && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed);
            bool looked = false;
            if (mouse != null && ((mouse.rightButton.isPressed && !editing) || altLook))
            {
                var d = mouse.delta.ReadValue() * _lookSensitivity;
                _yaw += d.x;
                _pitch = Mathf.Clamp(_pitch - d.y, -89f, 89f);
                looked = true;
            }
            if (kb == null)
                return;
            float turn = _keyTurnSpeed * Time.unscaledDeltaTime;
            if (kb.fKey.isPressed) { _yaw -= turn; looked = true; }
            if (kb.hKey.isPressed) { _yaw += turn; looked = true; }
            if (kb.tKey.isPressed) { _pitch = Mathf.Clamp(_pitch - turn, -89f, 89f); looked = true; }
            if (kb.gKey.isPressed) { _pitch = Mathf.Clamp(_pitch + turn, -89f, 89f); looked = true; }
            if (looked)          // only while looking, so view modes that move the camera are not overridden
                transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            else
            {
                var e = transform.eulerAngles;   // follow changes made by others (e.g. leaving the driver's seat)
                _yaw = e.y;
                _pitch = e.x > 180f ? e.x - 360f : e.x;
            }
            var move = Vector3.zero;
            if (kb.wKey.isPressed) move += transform.forward;
            if (kb.sKey.isPressed) move -= transform.forward;
            if (kb.dKey.isPressed) move += transform.right;
            if (kb.aKey.isPressed) move -= transform.right;
            float v = _speed * (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? _fastMultiplier : 1f);
            transform.position += move.normalized * v * Time.unscaledDeltaTime;
        }
    }
}
