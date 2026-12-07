using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// The car editor's controls: controller buttons and sticks, with mouse and keyboard equivalents for desktop
    /// testing. Stick controls are bound both by usage ({Primary2DAxisClick}) and by the common layout names,
    /// because OpenXR controller profiles name them differently (Quest Touch: thumbstickClicked, thumbstick).
    /// </summary>
    [Serializable]
    public class CarEditorInput
    {
        /// <summary>Keyboard shortcuts for the selected car, true on the frame each key goes down.</summary>
        public struct Shortcuts
        {
            public bool Left, Right, Forward, Back, TurnLeft, TurnRight, Faster, Slower, Park, Delete;
        }

        [SerializeField] private InputActionProperty _toggleEdit = Button("ToggleEdit",
            "<XRController>{LeftHand}/{Primary2DAxisClick}", "<XRController>{LeftHand}/thumbstickClicked",
            "<XRController>{LeftHand}/primary2DAxisClick", "<Keyboard>/e");
        [SerializeField] private InputActionProperty _select = Button("Select",
            "<XRController>{RightHand}/triggerPressed", "<XRController>{RightHand}/{TriggerButton}", "<Mouse>/leftButton");
        [SerializeField] private InputActionProperty _grab = Button("Grab",
            "<XRController>{RightHand}/gripPressed", "<XRController>{RightHand}/{GripButton}", "<Mouse>/rightButton");
        [SerializeField] private InputActionProperty _rotate = RotateAxis();
        [SerializeField] private InputActionProperty _pushPull = Axis("PushPull",
            "<XRController>{RightHand}/{Primary2DAxis}/y", "<XRController>{RightHand}/thumbstick/y");
        [SerializeField] private InputActionProperty _slide = Axis("Slide",
            "<XRController>{RightHand}/{Primary2DAxis}/x", "<XRController>{RightHand}/thumbstick/x");
        [SerializeField] private InputActionProperty _scroll = Axis("Scroll", "<Mouse>/scroll/y");

        // the arrows are free in edit mode because the time controls are off then
        [SerializeField] private InputActionProperty _keyLeft = Button("NudgeLeft", "<Keyboard>/leftArrow");
        [SerializeField] private InputActionProperty _keyRight = Button("NudgeRight", "<Keyboard>/rightArrow");
        [SerializeField] private InputActionProperty _keyForward = Button("NudgeForward", "<Keyboard>/upArrow");
        [SerializeField] private InputActionProperty _keyBack = Button("NudgeBack", "<Keyboard>/downArrow");
        [SerializeField] private InputActionProperty _keyTurnLeft = Button("TurnLeft", "<Keyboard>/leftBracket");
        [SerializeField] private InputActionProperty _keyTurnRight = Button("TurnRight", "<Keyboard>/rightBracket");
        [SerializeField] private InputActionProperty _keyFaster = Button("Faster", "<Keyboard>/equals", "<Keyboard>/numpadPlus");
        [SerializeField] private InputActionProperty _keySlower = Button("Slower", "<Keyboard>/minus", "<Keyboard>/numpadMinus");
        [SerializeField] private InputActionProperty _keyPark = Button("Park", "<Keyboard>/p");
        [SerializeField] private InputActionProperty _keyDelete = Button("Delete", "<Keyboard>/delete", "<Keyboard>/backspace");

        // whether each button was held last time it was read, to report a press once (released -> held)
        readonly Dictionary<InputAction, bool> _wasHeld = new Dictionary<InputAction, bool>();

        public float Rotate => Read(_rotate);
        public float PushPull => Read(_pushPull);
        public float Slide => Read(_slide);
        public float Scroll => Read(_scroll);

        public bool ToggleEditPressed() => Pressed(_toggleEdit, out _);
        public bool SelectPressed() => Pressed(_select, out _);
        public bool GrabPressed(out bool held) => Pressed(_grab, out held);

        public Shortcuts ReadShortcuts() => new Shortcuts
        {
            Left = Pressed(_keyLeft, out _), Right = Pressed(_keyRight, out _),
            Forward = Pressed(_keyForward, out _), Back = Pressed(_keyBack, out _),
            TurnLeft = Pressed(_keyTurnLeft, out _), TurnRight = Pressed(_keyTurnRight, out _),
            Faster = Pressed(_keyFaster, out _), Slower = Pressed(_keySlower, out _),
            Park = Pressed(_keyPark, out _), Delete = Pressed(_keyDelete, out _),
        };

        public void Enable()
        {
            foreach (var a in All())
                a.action?.Enable();
        }

        public void Disable()
        {
            foreach (var a in All())
                a.action?.Disable();
        }

        IEnumerable<InputActionProperty> All() => new[]
        {
            _toggleEdit, _select, _grab, _rotate, _pushPull, _slide, _scroll,
            _keyLeft, _keyRight, _keyForward, _keyBack, _keyTurnLeft, _keyTurnRight, _keyFaster, _keySlower, _keyPark, _keyDelete,
        };

        bool Pressed(InputActionProperty p, out bool held)
        {
            held = p.action != null && p.action.IsPressed();
            if (p.action == null)
                return false;
            _wasHeld.TryGetValue(p.action, out bool was);
            _wasHeld[p.action] = held;
            return held && !was;
        }

        static float Read(InputActionProperty p) => p.action != null ? p.action.ReadValue<float>() : 0f;

        static InputActionProperty Button(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (var b in bindings)
                action.AddBinding(b);
            return new InputActionProperty(action);
        }

        static InputActionProperty Axis(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Value);
            foreach (var b in bindings)
                action.AddBinding(b);
            return new InputActionProperty(action);
        }

        static InputActionProperty RotateAxis()
        {
            var action = new InputAction("Rotate", InputActionType.Value);
            action.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}/x");
            action.AddBinding("<XRController>{LeftHand}/thumbstick/x");
            action.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/z").With("Positive", "<Keyboard>/c");
            return new InputActionProperty(action);
        }
    }
}
