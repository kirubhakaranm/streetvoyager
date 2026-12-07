using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using StreetVoyager.Capture;
using StreetVoyager.Core;
using StreetVoyager.Editing;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Vehicle;

namespace StreetVoyager.Views
{
    /// <summary>
    /// The ways of seeing a street, cycled with a right-stick click (V on the keyboard) or picked in the Home menu:
    /// Walk (free locomotion), Driver (in the recording car's seat, in step with the traffic clock), Drone (above
    /// and behind the recording car), Top-down (a large screen showing the bird's-eye camera) and Tabletop (the
    /// whole street as a miniature on a table).
    /// </summary>
    /// <remarks>
    /// The recording car's path comes from ego.json (EgoPath); without it only Walk and Tabletop are offered. The
    /// views on offer come from StreetVoyagerConfig. Time controls and the car editor work in every view. Lives on
    /// the "StreetScene" object next to TrackPlayer.
    /// </remarks>
    public class ViewModeController : MonoBehaviour
    {
        public enum Mode { Walk, Driver, Drone, TopDown, Tabletop }

        /// <summary>Screens, the fade and labels live on the built-in "UI" layer, so the theater view can show only them.</summary>
        internal const int ScreenLayer = 5;

        [Tooltip("Optional. Needed for the Driver, Drone and Top-down views.")]
        [SerializeField] private TextAsset _egoJson;
        [Tooltip("Found automatically when left empty.")]
        [SerializeField] private TrackPlayer _player;
        [Tooltip("The XR rig root (XR Origin). Found automatically when left empty.")]
        [SerializeField] private Transform _rig;
        [Tooltip("Found automatically (main camera) when left empty.")]
        [SerializeField] private Transform _head;

        [Header("Driver seat (metres, in the recording car's frame: x right, y up, z forward)")]
        [SerializeField] private Vector3 _seatOffset = new Vector3(-0.4f, 0f, 1.3f);
        [Tooltip("Eye height when the interior does not set its own")]
        [SerializeField] private float _driverEyeHeight = 1.25f;
        [Tooltip("Where menus open in the Driver view, from the driver's eye: over the passenger seat, right of the centre display")]
        [SerializeField] private Vector3 _passengerMenuPosition = new Vector3(1.2f, -0.1f, 0.42f);
        [SerializeField] private DriverCabins _cabins = new DriverCabins();

        [Header("Drone")]
        [SerializeField] private float _droneHeight = 20f;
        [SerializeField] private float _droneBehind = 15f;
        [Header("Recording car")]
        [Tooltip("Show the recording car from outside in the Walk, Drone and Tabletop views; it can be moved like the other cars")]
        [SerializeField] private bool _showEgoCar = true;

        [Header("Bird's-eye camera and screens")]
        [SerializeField] private BirdsEyeCamera _birdsEye = new BirdsEyeCamera();

        [Header("Tabletop")]
        [SerializeField] private TabletopView _tabletop = new TabletopView();

        [Header("Keys")]
        [SerializeField] private InputActionProperty _switchAction = Button("SwitchView",
            "<XRController>{RightHand}/{Primary2DAxisClick}", "<XRController>{RightHand}/thumbstickClicked",
            "<XRController>{RightHand}/primary2DAxisClick", "<Keyboard>/v");
        [SerializeField] private InputActionProperty _cabinAction = Button("NextCabin", "<Keyboard>/i");
        [SerializeField] private InputActionProperty _captureAction = Button("CaptureBirdsEye", "<Keyboard>/k");
        [SerializeField] private InputActionProperty _recordAction = Button("RecordBirdsEye", "<Keyboard>/l");

        EgoPath _ego;
        EgoCar _egoCar;
        EgoDrive _drive;
        ViewOverlay _overlay;
        CarEditor _editor;
        Transform _passengerMenu;
        Behaviour[] _locomotion = new Behaviour[0];
        CharacterController _controller;
        Vector3 _walkPos;
        Quaternion _walkRot;
        Vector3 _headLocal;     // head position inside the rig when the ride started
        Quaternion _yawAlign;   // turns the rig so the viewer's gaze matched the car's heading at the start
        bool _busy;

        public TextAsset EgoJson { get => _egoJson; set => _egoJson = value; }
        public TrackPlayer Player { get => _player; set => _player = value; }
        public Transform Rig { get => _rig; set => _rig = value; }
        public Mode CurrentMode { get; private set; } = Mode.Walk;
        public EgoDrive Drive => _drive;
        public string CabinName => _cabins.CurrentName;
        public bool HasCabinChoice => _cabins.HasChoice;

        public bool HasEgo => _ego != null && _ego.HasPath;
        /// <summary>Offered by the app (StreetVoyagerConfig.offeredViews).</summary>
        public bool IsOffered(Mode m) => StreetVoyagerConfig.Current.Offers(m.ToString());
        /// <summary>Offered and possible in this scene (riding needs ego.json).</summary>
        public bool IsAvailable(Mode m) => IsOffered(m) && (HasEgo || m == Mode.Walk || m == Mode.Tabletop);

        public int EgoFrameCount => _ego != null ? _ego.PointCount : 0;
        public Vector3 EgoLocal(int i) => _ego.Point(i);
        /// <summary>The recording car's scene-local pose at a frame, as shown now (the driven path where there is one).</summary>
        public void EgoLocalAt(float frame, out Vector3 pos, out Quaternion rot) => EgoPose(frame, out pos, out rot);
        /// <summary>The recorded drive's closest point to a scene-local point (horizontally).</summary>
        public Vector3 NearestOnPath(Vector3 local) => _ego.NearestPoint(local);
        /// <summary>Road height near a scene-local point: the recorded drive's height at its closest point.</summary>
        public float RoadHeightNear(Vector3 local) => _ego.NearestPoint(local).y;

        /// <summary>The recording car's world pose at a traffic frame, with its full rotation (the camera rig rides on it).</summary>
        public void EgoWorldAt(float frame, out Vector3 pos, out Quaternion rot)
        {
            EgoPose(frame, out var p, out var r);
            pos = transform.TransformPoint(p);
            rot = transform.rotation * r;
        }

        /// <summary>Switches to a view (Home menu); ignored while a switch is in progress.</summary>
        public void SetMode(Mode m)
        {
            if (isActiveAndEnabled && !_busy && m != CurrentMode && IsAvailable(m))
                StartCoroutine(SwitchTo(m));
        }


        public void NextCabin()
        {
            _cabins.Next();
            OnCabinChanged();
        }

        /// <summary>An interior by name ("Simple cabin" or a CarInterior definition); false if it is not in the project.</summary>
        public bool SetCabin(string name)
        {
            bool found = _cabins.Select(name);
            if (found)
                OnCabinChanged();
            return found;
        }

        public void SetCabin(int index)
        {
            _cabins.Select(index);
            OnCabinChanged();
        }

        void OnCabinChanged()
        {
            if (CurrentMode != Mode.Driver)
                return;
            LateUpdate();   // the eye height may change with the car
            _overlay.ShowLabel(CabinName);
        }

        // ---------------------------------------------------------------- setup

        void Awake()
        {
            _drive = GetComponent<EgoDrive>();
            if (_drive == null)
                _drive = gameObject.AddComponent<EgoDrive>();
            UiPanel.Carrier = null;   // static: may still hold the rig of an earlier play session
            UiPanel.SeatAnchor = null;
            _passengerMenu = new GameObject("Passenger seat menu anchor").transform;
            if (_player == null)
                _player = GetComponent<TrackPlayer>();
            if (_player == null)
                _player = FindObjectOfType<TrackPlayer>();
            if (_head == null && Camera.main != null)
                _head = Camera.main.transform;
            if (_rig == null)
            {
                var cc = FindObjectOfType<CharacterController>();
                _rig = cc != null ? cc.transform : _head != null ? _head.root : null;
            }
            _ego = new EgoPath(_egoJson, _drive);
            if (_rig == null || _head == null || _player == null)
            {
                Debug.LogError("ViewModeController: needs a TrackPlayer and an XR rig / main camera in the scene.", this);
                enabled = false;
                return;
            }
            _controller = _rig.GetComponent<CharacterController>();
            _overlay = new ViewOverlay(_head, ScreenLayer);
            _birdsEye.Build(ScreenLayer);
            _cabins.Initialise();
            _egoCar = new EgoCar(transform, ScreenLayer);
            StartCoroutine(_birdsEye.SaveLoop(() => _player.Frame, _overlay.ShowLabel));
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
            _birdsEye.SetActive(false);
            _birdsEye.SetTheater(_head, false);
        }


        InputActionProperty[] Actions() => new[] { _switchAction, _cabinAction, _captureAction, _recordAction };

        static InputActionProperty Button(string name, params string[] bindings)
        {
            var action = new InputAction(name, InputActionType.Button);
            foreach (var b in bindings)
                action.AddBinding(b);
            return new InputActionProperty(action);
        }

        static bool Pressed(InputActionProperty p) => p.action != null && p.action.WasPressedThisFrame();

        // ---------------------------------------------------------------- every frame

        void Update()
        {
            if (Pressed(_switchAction) && !_busy)
                StartCoroutine(SwitchTo(NextMode(CurrentMode)));
            if (Pressed(_captureAction))
                _birdsEye.CaptureNext();
            if (Pressed(_cabinAction))
                NextCabin();
            if (Pressed(_recordAction))
                _overlay.ShowLabel(_birdsEye.ToggleRecording() ? "Bird's-eye recording ON" : "Bird's-eye recording OFF");
            _overlay.Tick();
        }

        // After TrackPlayer.Update has advanced the clock: the rig rides with the car, and the screens follow.
        void LateUpdate()
        {
            if (_drive != null && _drive.Active && CurrentMode != Mode.Driver)
                _drive.Stop();   // driving belongs to the Driver view
            if (!_busy && !IsAvailable(CurrentMode))
            {
                var next = NextMode(CurrentMode);   // a view not on offer gives way to the next one that is
                if (next != CurrentMode)
                    SetMode(next);
            }
            UpdateEgoCar();
            bool driver = CurrentMode == Mode.Driver, drone = CurrentMode == Mode.Drone;
            bool dashboard = _birdsEye.ParkingMonitor && driver;
            bool monitorOn = dashboard || CurrentMode == Mode.TopDown;
            _birdsEye.SetActive(monitorOn || _birdsEye.Capturing);

            EgoWorld(out var egoPos, out var egoYaw);
            var eye = egoPos + egoYaw * _seatOffset + Vector3.up * DriverEyeHeight;
            if (driver)
                _passengerMenu.SetPositionAndRotation(eye + egoYaw * _passengerMenuPosition, egoYaw);
            RideAlong(driver ? eye : egoPos + egoYaw * new Vector3(0f, _droneHeight, -_droneBehind), egoYaw);

            _birdsEye.Render(egoPos, egoYaw);
            _birdsEye.ShowOnMonitor(monitorOn, null);

            var cabin = _cabins.Current;
            bool cabinShown = _cabins.ShowCockpit && driver && cabin != null;
            bool egoShown = _showEgoCar && _egoCar.Car != null && (CurrentMode == Mode.Walk || drone || CurrentMode == Mode.Tabletop)
                && !_egoCar.HeadInside(_head);
            bool modelBody = egoShown && cabin != null && DriverCabins.HasBody(cabin);   // the chosen car model is its own body
            _cabins.ShowOnly(cabinShown || modelBody ? cabin : null);
            if (cabinShown)
            {
                _egoCar.Release(cabin.transform);
                cabin.transform.SetPositionAndRotation(eye, egoYaw);
            }
            _egoCar.Show(egoShown, modelBody ? cabin : null, _seatOffset + Vector3.up * DriverEyeHeight);
            _egoCar.UpdateLabel(_head);
            if (cabinShown && cabin.ScreenAnchor != null)
                _birdsEye.PlaceOnScreen(cabin.ScreenAnchor, cabin.ScreenHeight);
            else if (cabinShown)
                _birdsEye.HideMonitor();   // this car has no screen
            _birdsEye.UpdateCarIcon(monitorOn, false, cabinShown ? cabin : null, egoPos, egoYaw, _seatOffset);
            if (dashboard && !cabinShown)
                _birdsEye.PlaceOnDashboard(eye, egoYaw, _head);
        }

        // Driver and Drone: the rig follows the car, keeping the viewer's own head offset. While editing in the
        // Drone view the viewer stays put, so Preview can play the cars without carrying them along.
        void RideAlong(Vector3 viewpoint, Quaternion egoYaw)
        {
            if (CurrentMode != Mode.Driver && CurrentMode != Mode.Drone)
                return;
            if (_editor == null)
                _editor = FindObjectOfType<CarEditor>();
            if (CurrentMode == Mode.Drone && _editor != null && _editor.IsEditing)
                return;
            _rig.rotation = egoYaw * _yawAlign;
            _rig.position = viewpoint - _rig.rotation * _headLocal;
        }

        // Eye height in the Driver view: each car model has its own.
        float DriverEyeHeight
        {
            get
            {
                var c = _cabins.Current;
                return c != null && _cabins.ShowCockpit && c.EyeHeight > 0f ? c.EyeHeight : _driverEyeHeight;
            }
        }

        // The recording car's pose (scene-local) at a frame: live or driven by the user (EgoDrive) where they
        // drove, otherwise its path in the player, with every edit made to it; the recording before it is added.
        void EgoPose(float frame, out Vector3 pos, out Quaternion rot)
        {
            if (_drive != null && _drive.TryPose(frame, out pos, out rot))
                return;
            var car = _egoCar != null ? _egoCar.Car : null;
            if (car == null)
            {
                _ego.PoseAt(frame, out pos, out rot);
                return;
            }
            if (car.Held && Mathf.Approximately(frame, _player.Frame))
            {
                pos = car.Target.localPosition;   // being dragged right now
                rot = car.Target.localRotation;
                return;
            }
            _player.Evaluate(car, frame, out pos, out rot);
        }

        // Adds the recording car to the player once it is ready, and keeps it on the path the user drove.
        void UpdateEgoCar()
        {
            if (_egoCar.Car == null && HasEgo && _player.IsReady)
                _egoCar.Register(_player, _ego.File);
            var car = _egoCar.Car;
            if (car != null && !car.Held && _drive != null && _drive.TryPose(_player.Frame, out var p, out var r))
                car.Target.SetLocalPositionAndRotation(p, r);
        }

        // The recording car's world position and heading (yaw only) at the current traffic frame.
        void EgoWorld(out Vector3 egoPos, out Quaternion egoYaw)
        {
            EgoPose(_player.Frame, out var p, out var r);
            egoPos = transform.TransformPoint(p);
            var fwd = Vector3.ProjectOnPlane(transform.rotation * r * Vector3.forward, Vector3.up);
            egoYaw = Quaternion.LookRotation(fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward, Vector3.up);
        }

        // ---------------------------------------------------------------- switching

        // The next view on offer; Driver, Drone and Top-down need the recording car's path.
        Mode NextMode(Mode m)
        {
            int count = Enum.GetValues(typeof(Mode)).Length;
            var start = m;
            for (int i = 0; i < count; i++)
            {
                m = (Mode)(((int)m + 1) % count);
                if (IsAvailable(m))
                    return m;
            }
            return start;
        }

        IEnumerator SwitchTo(Mode next)
        {
            _busy = true;
            UiFeedback.Play(UiFeedback.Sound.Whoosh);
            yield return _overlay.Fade(0f, 1f);

            // leave the current view
            if (CurrentMode == Mode.Walk)
            {
                _walkPos = _rig.position;
                _walkRot = _rig.rotation;
            }
            else if (CurrentMode == Mode.Tabletop)
                _tabletop.Exit(transform);
            else if (CurrentMode == Mode.TopDown)
                _birdsEye.HideTopDownScreen(_head);

            // enter the next one
            CurrentMode = next;
            ShowHint(next);
            bool riding = next == Mode.Driver || next == Mode.Drone;
            SetLocomotion(!riding);
            if (riding)
            {
                // keep the viewer's own head offset and gaze: they look forward along the car when the ride starts
                _headLocal = _rig.InverseTransformPoint(_head.position);
                var headLocalFwd = Vector3.ProjectOnPlane(Quaternion.Inverse(_rig.rotation) * _head.forward, Vector3.up);
                _yawAlign = headLocalFwd.sqrMagnitude > 1e-6f
                    ? Quaternion.Inverse(Quaternion.LookRotation(headLocalFwd.normalized, Vector3.up))
                    : Quaternion.identity;
                LateUpdate();
            }
            else
            {
                _rig.SetPositionAndRotation(_walkPos, _walkRot);
                if (next == Mode.Tabletop)
                {
                    EgoPose(_player.Frame, out var egoPos, out var egoRot);
                    _tabletop.Enter(transform, _head, egoPos, egoRot);
                }
                else if (next == Mode.TopDown)
                    _birdsEye.ShowTopDownScreen(_head, _rig);
            }

            // open menus ride along with the vehicle while riding and stay put otherwise; bring them to the new view
            UiPanel.Carrier = riding ? _rig : null;
            UiPanel.SeatAnchor = next == Mode.Driver ? _passengerMenu : null;
            UiPanel.RecentreVisible();

            _overlay.ShowLabel(LabelFor(next));
            yield return _overlay.Fade(1f, 0f);
            _busy = false;
        }

        static string LabelFor(Mode m) => m switch
        {
            Mode.Driver => "Driver's seat",
            Mode.Drone => "Drone view",
            Mode.TopDown => "Top-down (bird's-eye camera)",
            _ => m.ToString(),
        };

        static void ShowHint(Mode m)
        {
            if (m == Mode.Driver)
                HintSystem.Show("driver", "You're in the recording car. The screen shows the street from above; Drive takes the wheel.");
            else if (m == Mode.Drone)
                HintSystem.Show("drone", "Drone: you follow the recording car from above. Your car is the one below you.");
            else if (m == Mode.Tabletop)
                HintSystem.Show("tabletop", "The whole street as a model on a table. Walk around it, or move with the left stick.");
        }

        void SetLocomotion(bool on)
        {
            if (!on)
            {
                _locomotion = FindObjectsOfType<LocomotionProvider>();
                foreach (var p in _locomotion)
                    p.enabled = false;
            }
            else
            {
                foreach (var p in _locomotion)
                    if (p != null)
                        p.enabled = true;
                _locomotion = new Behaviour[0];
            }
            if (_controller != null)
                _controller.enabled = on;   // the ride sets the rig transform directly
        }
    }
}
