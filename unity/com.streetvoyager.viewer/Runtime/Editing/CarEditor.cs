using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Views;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// Edit the traffic in VR (Phase 1): select, move/rotate, change speed, park, duplicate, delete, reset.
    ///   Left stick click (E)   toggle Explore / Edit. Edit pauses the traffic and turns off the time controls.
    ///   One edit panel at a time, in one spot: it opens to the left of the gaze, a little low (menuOffset), and
    ///   stays put; the Home menu closes meanwhile. Selecting a car swaps in the car panel there; Back deselects it and swaps the scene panel back.
    ///   Hide (eye) clears the panel to look around (still paused, still editing); the left menu button (≡)
    ///   or selecting a car brings it back. Preview plays / pauses the clip with the edits; Done leaves edit
    ///   mode and restores the play state from before.
    ///   Right trigger (mouse L) point at a car to select it; also presses panel buttons (UiPointer).
    ///   Right grip (mouse R)   hold while pointing at a car to drag it; left stick X (Z / C) rotates it,
    ///                          right stick Y (mouse scroll) pushes it away / pulls it closer, right stick X
    ///                          slides it left / right (fine positioning without moving the arm).
    ///   Menu nudge buttons move the selected car 0.5 m (Left / Fwd / Back / Right, relative to its heading)
    ///   or turn it 15 degrees, without grabbing.
    ///   Keyboard (selected car): arrows nudge, [ ] turn, = / - speed, P park, Delete / Backspace delete.
    ///   With nothing selected the scene panel shows: car_01.. -&gt; point at the road and pull the trigger to add a
    ///   parked copy of that car facing the traffic (+ makes it drive straight ahead); Reset scene; Exit edit.
    /// Moving or rotating a car re-anchors the rest of its path at the new pose and heading (TrackPlayer).
    /// Without a tracked right controller (desktop testing) the ray follows the mouse.
    /// Put this on the "StreetScene" object next to TrackPlayer and TimeControls.
    /// </summary>
    public partial class CarEditor : MonoBehaviour
    {
        const float StickDeadZone = 0.15f;
        const float ScrollUnitsPerMetre = 120f;   // one mouse-wheel notch moves a dragged car about a metre
        const float MinGrabDistance = 0.1f;

        [Tooltip("Found automatically when left empty.")]
        [SerializeField] private TrackPlayer _player;
        [Tooltip("Found automatically when left empty; disabled while editing.")]
        [SerializeField] private TimeControls _timeControls;
        [Tooltip("Ray origin. Found automatically (an object named like 'Right Controller') when left empty.")]
        [SerializeField] private Transform _rightController;
        [Tooltip("Found automatically (main camera) when left empty.")]
        [SerializeField] private Transform _head;
        [SerializeField] private float _rayLength = 80f;
        [Tooltip("Degrees per second at full stick deflection while dragging")]
        [SerializeField] private float _rotateSpeed = 90f;
        [Tooltip("Push away / pull closer while dragging, as a fraction of the current distance per second at full right-stick deflection")]
        [SerializeField] private float _pushPullRate = 1f;

        // A panel used while pointing at cars sits to the left of the gaze (the non-pointing hand) and a little
        // low, so the centre and right of the view stay free for the cars.
        [Tooltip("Where the panels open relative to your head: x right, y up, z forward (metres)")]
        [SerializeField] private Vector3 _menuOffset = new Vector3(-0.35f, -0.25f, 0.7f);
        [Tooltip("Tabletop view: the panels open well to the left, beside the table, so the miniature stays clear")]
        [SerializeField] private Vector3 _tabletopMenuOffset = new Vector3(-0.8f, -0.1f, 0.5f);

        [Header("Car panel (distances in scene metres: they shrink with the Tabletop)")]
        [Tooltip("Metres per nudge")]
        [SerializeField] private float _nudgeStep = 0.5f;
        [Tooltip("Degrees per turn")]
        [SerializeField] private float _turnStep = 15f;
        [Tooltip("Metres to the side of the original")]
        [SerializeField] private float _duplicateOffset = 3.5f;

        [Header("Add menu")]
        [Tooltip("Complete cars offered first in the Add menu (StreetVoyager > Import Car Library)")]
        [SerializeField] private CarLibrary _library;
        [Tooltip("Thumbnails of the scene's own cars for the Add menu (made with the car library import)")]
        [SerializeField] private List<CarThumbnail> _thumbnails = new List<CarThumbnail>();
        [Tooltip("A car dropped this close (metres) to the road (the recorded drive) drives along it, looping")]
        [SerializeField] private float _roadSnapDistance = 3f;
        [Tooltip("Speed of a car dropped on the road")]
        [SerializeField] private float _roadSpeedMph = 12f;

        [Header("Input")]
        [SerializeField] private CarEditorInput _input = new CarEditorInput();

        TrackPlayer.Car _selected, _grabbed;
        bool _editing, _wasPaused, _initialised;
        bool _panelsHidden;   // the viewer hid the panel to look around
        float _grabDistance, _grabHeight;
        Vector3 _grabOffset;
        readonly List<Behaviour> _disabledLocomotion = new List<Behaviour>();
        readonly List<UiButton> _previewButtons = new List<UiButton>();

        CarSelection _selection;
        CarPlacement _placement;
        CarEditMenu _carMenu;
        CarAddMenu _addMenu;
        ViewModeController _views;

        public TrackPlayer Player { get => _player; set => _player = value; }
        public CarLibrary Library { get => _library; set => _library = value; }
        public List<CarThumbnail> Thumbnails { get => _thumbnails; set => _thumbnails = value; }

        public bool IsEditing => _editing;
        public bool HasSelection => _selected != null;
        /// <summary>A car was picked in the Add menu and waits to be dropped on the road.</summary>
        public bool Placing => _addMenu != null && _addMenu.Template != null;

        internal TrackPlayer.Car Selected => _selected;
        internal float NudgeStep => _nudgeStep;
        internal float TurnStep => _turnStep;
        internal float DuplicateOffset => _duplicateOffset;
        internal ViewModeController Views => _views != null ? _views : (_views = FindObjectOfType<ViewModeController>());
        internal Transform Head => _head != null ? _head : transform;

        /// <summary>World size of one scene metre: 1 normally, the table scale (e.g. 0.005) on the Tabletop.</summary>
        internal float SceneScale => _player.transform.lossyScale.x;

        // ---------------------------------------------------------------- setup

        void Awake()
        {
            if (_player == null)
                _player = FindObjectOfType<TrackPlayer>();
            if (_timeControls == null)
                _timeControls = FindObjectOfType<TimeControls>();
            if (_head == null && Camera.main != null)
                _head = Camera.main.transform;
            if (_rightController == null)
                _rightController = FindRightController();
            if (_player == null)
            {
                Debug.LogError("CarEditor: no TrackPlayer in the scene.", this);
                enabled = false;
            }
        }

        static Transform FindRightController()
        {
            foreach (var t in FindObjectsOfType<Transform>())
                if (t.name.Contains("Right") && (t.name.Contains("Controller") || t.name.Contains("Hand")))
                    return t;
            return null;
        }

        void OnEnable() => _input.Enable();

        void OnDisable()
        {
            _input.Disable();
            if (_editing)
                SetEditing(false, quiet: true);   // also runs while Play stops: no sounds, no new objects
        }

        // Built on the first frame the tracks are loaded, so every car exists.
        void Initialise()
        {
            foreach (var car in _player.Cars)
                CarSelection.EnsureCollider(car);
            UiPointer.Ensure();
            _selection = new CarSelection();
            _placement = new CarPlacement(this);
            _carMenu = new CarEditMenu(this, _menuOffset);
            _addMenu = new CarAddMenu(this, _library, _thumbnails, _menuOffset);
            _initialised = true;
        }

        // ---------------------------------------------------------------- main loop

        void Update()
        {
            if (!_player.IsReady)
                return;
            if (!_initialised)
                Initialise();
            if (_input.ToggleEditPressed())
                SetEditing(!_editing);
            if (!_editing)
                return;

            GetRay(out var origin, out var dir);
            // a panel in front of the car takes the ray (UiPointer presses its buttons); cars behind it are ignored
            var ui = UiPointer.Ensure();
            bool overUi = ui != null && ui.OverUi && _grabbed == null;
            bool hitSomething = _selection.Raycast(_player, origin, dir, _rayLength, _grabbed, out var hit, out var hitCar);
            if (overUi)
                hitCar = null;
            bool onRoad = false;
            var roadPoint = Vector3.zero;
            if (_addMenu.Template != null && !overUi)
                onRoad = _placement.TryRoadPoint(origin, dir, _rayLength, out roadPoint);
            _placement.ShowMarker(onRoad ? roadPoint : (Vector3?)null);
            var rayEnd = overUi ? ui.HitPoint : onRoad ? roadPoint : hitSomething ? hit.point : origin + dir * _rayLength;
            _selection.ShowRay(origin, rayEnd);
            _selection.ShowOutlines(_grabbed == null ? hitCar : null, _selected, SceneScale);

            if (_input.SelectPressed() && !overUi)
            {
                if (onRoad)
                    Select(_placement.Place(_addMenu.Template, roadPoint, _roadSnapDistance, _roadSpeedMph));
                else
                {
                    if (hitCar != null)
                        UiFeedback.Play(UiFeedback.Sound.Click);
                    Select(hitCar);
                }
            }

            bool grabStarted = _input.GrabPressed(out bool grabHeld);
            if (grabStarted && hitCar != null && !overUi)
                BeginGrab(hitCar, hit);
            else if (grabHeld && _grabbed != null)
                Drag(origin, dir);
            else if (!grabHeld && _grabbed != null)
                EndGrab();

            HandleShortcuts();
            if (_selected != null)
                _carMenu.Refresh(_selected);
            foreach (var b in _previewButtons)
                b.SetIcon(_player.Paused ? UiKit.Icons.Play : UiKit.Icons.Pause);
        }

        void HandleShortcuts()
        {
            var keys = _input.ReadShortcuts();   // every frame, so press detection stays in step
            if (_selected == null || _grabbed != null)
                return;
            if (keys.Left) _carMenu.Nudge(-1f, 0f, 0f);
            if (keys.Right) _carMenu.Nudge(1f, 0f, 0f);
            if (keys.Forward) _carMenu.Nudge(0f, 1f, 0f);
            if (keys.Back) _carMenu.Nudge(0f, -1f, 0f);
            if (keys.TurnLeft) _carMenu.Nudge(0f, 0f, -_turnStep);
            if (keys.TurnRight) _carMenu.Nudge(0f, 0f, _turnStep);
            if (keys.Faster) _carMenu.StepSpeed(+1);
            if (keys.Slower) _carMenu.StepSpeed(-1);
            if (keys.Park) _player.SetSpeedMph(_selected, 0f);
            if (keys.Delete) DeleteSelected();
        }

        // ---------------------------------------------------------------- edit mode

        public void SetEditing(bool on) => SetEditing(on, false);

        void SetEditing(bool on, bool quiet)
        {
            if (_grabbed != null)
                EndGrab();
            // one panel at a time: other menus (e.g. the Home menu) close while editing
            var others = new List<UiPanel>();
            if (on && !_editing)
                foreach (var p in UiPanel.Visible)
                    if (_carMenu == null || (p != _carMenu.Panel && p != _addMenu.Panel))
                        others.Add(p);
            _editing = on;
            if (on)
            {
                HintSystem.Show("edit", "Point at a car and pull the trigger to select it. Hold grip to drag it; the left stick turns it.", 7f);
                _wasPaused = _player.Paused;
                _player.Paused = true;   // moving cars are easier to pick when frozen
                _player.PlaybackRate = 1f;
            }
            else
                _player.Paused = _wasPaused;
            if (_timeControls != null)
                _timeControls.enabled = !on;
            if (_carMenu != null)
            {
                _addMenu.SetPlacing(null);
                _panelsHidden = false;
                Select(null);   // shows the scene panel in edit mode, hides both panels otherwise
            }
            foreach (var p in others)
                p.Hide();
            if (UiPointer.Instance != null)
                UiPointer.Instance.ExternalRay = on;   // our ray (with car hits) replaces the menu ray while editing
            if (!quiet)
                UiFeedback.Play(on ? UiFeedback.Sound.Confirm : UiFeedback.Sound.Click);
            _selection?.SetActive(on);
        }

        // ---------------------------------------------------------------- pointing and dragging

        void GetRay(out Vector3 origin, out Vector3 dir)
        {
            bool xr = UnityEngine.XR.XRSettings.isDeviceActive && _rightController != null;
            if (!xr && Camera.main != null && Mouse.current != null)
            {
                var ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
                origin = ray.origin;
                dir = ray.direction;
                return;
            }
            var t = _rightController != null ? _rightController : Head;
            origin = t.position;
            dir = t.forward;
        }

        void BeginGrab(TrackPlayer.Car car, RaycastHit hit)
        {
            _grabbed = car;
            car.Held = true;
            _grabDistance = hit.distance;
            _grabOffset = car.Target.position - hit.point;
            _grabHeight = car.Target.position.y;
            // the left stick turns the car while dragging, so it stops moving the player meanwhile
            foreach (var p in FindObjectsOfType<LocomotionProvider>())
                if (p.enabled)
                {
                    p.enabled = false;
                    _disabledLocomotion.Add(p);
                }
            Select(car);
        }

        void Drag(Vector3 origin, Vector3 dir)
        {
            var t = _grabbed.Target;
            // push / pull along the ray in proportion to the distance, so it feels the same for a far car and for
            // one on the Tabletop
            float push = DeadZone(_input.PushPull);
            _grabDistance += push * _pushPullRate * _grabDistance * Time.deltaTime + _input.Scroll / ScrollUnitsPerMetre * SceneScale;
            _grabDistance = Mathf.Clamp(_grabDistance, MinGrabDistance, _rayLength);
            float slide = DeadZone(_input.Slide);
            var flat = Vector3.ProjectOnPlane(dir, Vector3.up);
            if (slide != 0f && flat.sqrMagnitude > 1e-6f)
                _grabOffset += Vector3.Cross(Vector3.up, flat.normalized) * (slide * _pushPullRate * _grabDistance * Time.deltaTime);
            var p = origin + dir * _grabDistance + _grabOffset;
            p.y = _grabHeight;   // stays on the road
            t.position = p;
            float turn = DeadZone(_input.Rotate);
            if (turn != 0f)
                t.rotation = Quaternion.AngleAxis(turn * _rotateSpeed * Time.deltaTime, Vector3.up) * t.rotation;
        }

        static float DeadZone(float stick)
        {
            stick = Mathf.Clamp(stick, -1f, 1f);
            return Mathf.Abs(stick) < StickDeadZone ? 0f : stick;
        }

        void EndGrab()
        {
            var car = _grabbed;
            _grabbed = null;
            _player.Reanchor(car, car.Target.localPosition, car.Target.localRotation);
            car.Held = false;
            foreach (var p in _disabledLocomotion)
                if (p != null)
                    p.enabled = true;
            _disabledLocomotion.Clear();
        }

        // ---------------------------------------------------------------- panels

        /// <summary>Selecting a car shows the car panel; selecting nothing shows the scene panel (while editing).</summary>
        internal void Select(TrackPlayer.Car car)
        {
            if (car != null)
            {
                _addMenu.SetPlacing(null);
                _panelsHidden = false;
            }
            _selected = car;
            // the next panel replaces the open one in the same spot; it opens in front when none is open
            var offset = Views != null && Views.CurrentMode == ViewModeController.Mode.Tabletop ? _tabletopMenuOffset : _menuOffset;
            _carMenu.Panel.HeadOffset = _addMenu.Panel.HeadOffset = offset;
            var current = OpenPanel;
            var next = !_editing || (car == null && _panelsHidden) ? null : car != null ? _carMenu.Panel : _addMenu.Panel;
            if (next != null && next != current)
                next.ShowAt(current);
            if (current != null && current != next)
                current.Hide();
            if (car != null)
                _carMenu.Refresh(car);
        }

        UiPanel OpenPanel => _carMenu.Panel.IsOpen ? _carMenu.Panel : _addMenu.Panel.IsOpen ? _addMenu.Panel : null;

        /// <summary>Left menu button while editing: hide the panel if it is in view, bring it back in front otherwise.</summary>
        public void TogglePanel()
        {
            if (!_editing || _carMenu == null)
                return;
            var current = OpenPanel;
            if (current != null && current.InView())
                HidePanels();
            else if (current != null)
                current.SnapToRest();
            else
            {
                _panelsHidden = false;
                (_selected != null ? _carMenu.Panel : _addMenu.Panel).Show();
            }
            UiFeedback.Play(UiFeedback.Sound.Click);
        }

        void HidePanels()
        {
            _panelsHidden = true;
            _carMenu.Panel.Hide();
            _addMenu.Panel.Hide();
        }

        /// <summary>Hide, Reset, Preview and Done: the controls both panels share.</summary>
        internal void AddPanelControls(UiPanel panel, float hideX, float rowY, string resetLabel, Action reset)
        {
            var size = new Vector2(172f, 52f);
            UiKit.Button(panel, new Vector2(hideX, 175f), new Vector2(44f, 44f), UiKit.Icons.Hide, null, HidePanels, UiKit.Style.Quiet);
            UiKit.Button(panel, new Vector2(-185f, rowY), size, UiKit.Icons.Reset, resetLabel, reset, UiKit.Style.Normal, UiFeedback.Sound.Danger);
            _previewButtons.Add(UiKit.Button(panel, new Vector2(0f, rowY), size, UiKit.Icons.Play, "Preview", Preview));
            UiKit.Button(panel, new Vector2(185f, rowY), size, UiKit.Icons.Done, "Done", () => SetEditing(false), UiKit.Style.Accent, UiFeedback.Sound.None);
        }

        // Plays the clip with the edits (or pauses it again) without leaving edit mode.
        void Preview()
        {
            _player.PlaybackRate = 1f;
            _player.Paused = !_player.Paused;
        }

        internal void DeleteSelected()
        {
            if (_selected == null || _selected.IsEgo)
                return;   // the recording car cannot be deleted
            _player.Delete(_selected);
            Select(null);
        }

        /// <summary>Unhooks the outlines before cars are copied, removed or reset, so they are not copied along.</summary>
        internal void DetachOutlines() => _selection.ShowOutlines(null, null, SceneScale);
    }
}
