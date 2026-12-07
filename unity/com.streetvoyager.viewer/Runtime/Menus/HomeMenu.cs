using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using StreetVoyager.Capture;
using StreetVoyager.Core;
using StreetVoyager.Editing;
using StreetVoyager.Movement;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Views;

namespace StreetVoyager.Menus
{
    /// <summary>
    /// The Home menu: everything a user can do, without knowing the button shortcuts.
    ///   Left menu button (M on the keyboard) opens / closes it; point with the right controller, pull the trigger.
    ///   It opens in front of you and stays put (rides along in Driver / Drone); if it is out of view, the button
    ///   brings it back in front instead of closing it. While editing cars, the button shows / hides the edit panel.
    ///   Time      replay, rewind, play / pause, fast-forward, and a bar to scrub through the clip
    ///   View      the views on offer (StreetVoyagerConfig.offeredViews; riding ones greyed out without ego.json)
    ///   Edit cars (opens the car editor), movement speed, car interior for the Driver view, volume, help;
    ///             each tool only in the views where it applies (LayoutTools)
    /// The button shortcuts keep working alongside it. Put this on the "StreetScene" object.
    /// </summary>
    public class HomeMenu : MonoBehaviour
    {
        [Tooltip("Found automatically when left empty.")]
        [SerializeField] private TrackPlayer _player;
        [SerializeField] private TimeControls _timeControls;
        [SerializeField] private ViewModeController _viewModes;
        [SerializeField] private CarEditor _carEditor;
        [SerializeField] private SpeedPresets _moveSpeed;
        [Tooltip("Where the menu rests relative to the head: x right, y up, z forward (metres)")]
        [SerializeField] private Vector3 _menuOffset = new Vector3(0f, -0.2f, 0.75f);
        [SerializeField] private bool _openAtStart = true;

        [SerializeField] private InputActionProperty _openAction = new InputActionProperty(OpenBinding());

        static readonly float[] Volumes = { 1f, 0.5f, 0f };

        UiPanel _panel;
        ControlsCard _controls;
        RigCapture _rigCapture;
        UiButton _snapshot, _clip, _driveButton;
        UiButton _play, _rewind, _fastForward, _scrub, _edit, _speed, _cabin, _volume, _helpButton;
        readonly UiButton[] _views = new UiButton[5];
        Text _time, _sceneName;
        RectTransform _scrubFill;
        bool _openWasHeld;
        bool _wasEditing, _openOutsideEdit, _reopenAfterEdit;
        // opened from the start screen: the session switches to the chosen starting view once the traffic is loaded;
        // the menu comes back in front once the scene has faded in, and again whenever the traffic is paused
        bool _wasPaused, _startViewPending;
        float _recentreAt = -1f;
        int _volumeIndex;

        static InputAction OpenBinding()
        {
            var a = new InputAction("HomeMenu", InputActionType.Button);
            a.AddBinding("<XRController>{LeftHand}/menu");
            a.AddBinding("<XRController>{LeftHand}/{MenuButton}");
            a.AddBinding("<XRController>{LeftHand}/menuButton");
            a.AddBinding("<Keyboard>/m");
            return a;
        }

        void Awake()
        {
            if (_player == null) _player = FindObjectOfType<TrackPlayer>();
            if (_timeControls == null) _timeControls = FindObjectOfType<TimeControls>();
            if (_viewModes == null) _viewModes = FindObjectOfType<ViewModeController>();
            if (_carEditor == null) _carEditor = FindObjectOfType<CarEditor>();
            if (_moveSpeed == null) _moveSpeed = FindObjectOfType<SpeedPresets>();
            if (_player == null)
            {
                Debug.LogError("HomeMenu: no TrackPlayer in the scene.", this);
                enabled = false;
                return;
            }
            UiPointer.Ensure();
            _rigCapture = GetComponent<RigCapture>();
            if (_rigCapture == null)
                _rigCapture = gameObject.AddComponent<RigCapture>();
        }

        void OnEnable() => _openAction.action?.Enable();
        void OnDisable() => _openAction.action?.Disable();

        void Start()
        {
            UiFeedback.Volume = UserSettings.Volume;   // the nearest step of the Volume button
            _volumeIndex = System.Array.FindIndex(Volumes, v => v <= UserSettings.Volume + 0.01f);
            if (_volumeIndex < 0)
                _volumeIndex = Volumes.Length - 1;
            Build();
            _controls = ControlsCard.Create(transform, _panel, _menuOffset + ControlsCardOffset);
            if (_openAtStart)
                _panel.Show();
            // first time in a street this session: the controls beside the menu, and where the menu is
            if (HintSystem.FirstTime("controls"))
                _controls.Show();
            HintSystem.Show("welcome", "The left menu button opens and closes this menu: time, views, editing cars and help.", 8f);
            if (Session.FromStartScreen)
            {
                _startViewPending = true;
                // the menu stays open on arrival, so the user sees it is there;
                // once the scene has faded in, it comes back in front of the (by then settled) head
                _recentreAt = Time.unscaledTime + 1.8f;
            }
        }

        // Start asks first, so a stray press does not end the session
        UiPanel _leave;

        void AskLeave()
        {
            if (_leave == null)
            {
                _leave = UiKit.CreatePanel(LeaveConfirm, 540f, 230f, _menuOffset);
                var t = _leave.transform;
                UiKit.Label(t, "Leave this street?", new Vector2(0f, 40f), new Vector2(500f, 40f), 28, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
                UiKit.Button(_leave, new Vector2(-120f, -58f), new Vector2(210f, 64f), UiKit.Icons.Back, "Stay", () => _leave.Hide(), UiKit.Style.Accent);
                UiKit.Button(_leave, new Vector2(120f, -58f), new Vector2(210f, 64f), UiKit.Icons.Exit, "Leave", () => { _leave.Hide(); Session.BackToStart(); }, UiKit.Style.Danger);
            }
            // in front of the Home menu, a little closer, so it is the one thing to answer
            _leave.ShowAt(_panel);
            var head = Camera.main != null ? Camera.main.transform : null;
            if (head != null)
                _leave.transform.position = Vector3.MoveTowards(_leave.transform.position, head.position, 0.08f);
        }

        public const string LeaveConfirm = "LeaveConfirm";

        // where the Controls card opens, relative to the menu's own place (metres: right, up, forward)
        static readonly Vector3 ControlsCardOffset = new Vector3(0.65f, 0f, -0.12f);

        // open it if it is closed
        public void Open()
        {
            if (!_panel.IsOpen)
                _panel.Show();
        }

        public bool IsOpen => _panel != null && _panel.IsOpen;

        public void Toggle()
        {
            if (_panel.IsOpen && !_panel.InView())
            {
                // left behind (walked away, turned around): bring it back instead of closing it
                _panel.SnapToRest();
                if (_controls.IsOpen)
                    _controls.SnapToRest();
                UiFeedback.Play(UiFeedback.Sound.Click);
                return;
            }
            _panel.Toggle();
            if (!_panel.IsOpen && _leave != null)
                _leave.Hide();
            if (!_panel.IsOpen)
                _controls.Hide();
            UiFeedback.Play(UiFeedback.Sound.Click);
        }

        // ---------------------------------------------------------------- layout (millimetres, panel centre = 0, 0)

        void Build()
        {
            _panel = UiKit.CreatePanel("HomeMenu", 700f, 410f, _menuOffset);
            var t = _panel.transform;
            UiKit.Label(t, UiKit.AppTitle(Theme.Highlight), new Vector2(-150f, 158f), new Vector2(300f, 40f), 30, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold).supportRichText = true;
            _sceneName = UiKit.Label(t, Session.Title(gameObject.scene.name), new Vector2(20f, 158f), new Vector2(180f, 40f), 20, Theme.Muted, TextAnchor.MiddleRight);
            if (Session.HasStartScreen)
                UiKit.Button(_panel, new Vector2(185f, 158f), new Vector2(120f, 48f), UiKit.Icons.Exit, "Start", AskLeave, UiKit.Style.Quiet);
            UiKit.Button(_panel, new Vector2(305f, 158f), new Vector2(44f, 44f), UiKit.Icons.Close, null, Toggle, UiKit.Style.Quiet, UiFeedback.Sound.None);

            // time
            UiKit.Label(t, "TIME", new Vector2(-266f, 118f), new Vector2(100f, 24f), 16, Theme.Muted, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiKit.Button(_panel, new Vector2(-280f, 78f), new Vector2(64f, 56f), UiKit.Icons.Replay, null, Replay);
            _rewind = UiKit.Button(_panel, new Vector2(-208f, 78f), new Vector2(64f, 56f), UiKit.Icons.Rewind, null, () => ToggleRate(_timeControls != null ? _timeControls.RewindRate : -2f));
            _play = UiKit.Button(_panel, new Vector2(-128f, 78f), new Vector2(80f, 56f), UiKit.Icons.Pause, null, PlayPause, UiKit.Style.Accent);
            _fastForward = UiKit.Button(_panel, new Vector2(-48f, 78f), new Vector2(64f, 56f), UiKit.Icons.FastForward, null, () => ToggleRate(_timeControls != null ? _timeControls.FastForwardRate : 3f));
            _time = UiKit.Label(t, "", new Vector2(160f, 78f), new Vector2(280f, 56f), 26, Theme.Text, TextAnchor.MiddleRight);

            _scrub = UiKit.Button(_panel, new Vector2(0f, 30f), new Vector2(600f, 24f), null, null, null, UiKit.Style.Quiet, UiFeedback.Sound.Click);
            _scrub.OnScrub = Scrub;
            var fill = UiKit.Box(_scrub.transform, Vector2.zero, new Vector2(0f, 24f), Theme.Accent, 4f);
            _scrubFill = fill.rectTransform;
            _scrubFill.anchorMin = new Vector2(0f, 0f);
            _scrubFill.anchorMax = new Vector2(0f, 1f);
            _scrubFill.pivot = new Vector2(0f, 0.5f);
            _scrubFill.anchoredPosition = Vector2.zero;

            // views
            UiKit.Label(t, "VIEW", new Vector2(-266f, -8f), new Vector2(100f, 24f), 16, Theme.Muted, TextAnchor.MiddleLeft, FontStyle.Bold);
            string[] icons = { UiKit.Icons.Walk, UiKit.Icons.Car, UiKit.Icons.Drone, UiKit.Icons.Parking, UiKit.Icons.Table };
            string[] names = { "Walk", "Driver", "Drone", "Top-down", "Tabletop" };
            // only the views this scene offers (e.g. no Top-down), centred in the row
            var offered = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 5; i++)
                if (_viewModes == null || _viewModes.IsOffered((ViewModeController.Mode)i))
                    offered.Add(i);
            for (int k = 0; k < offered.Count; k++)
            {
                int i = offered[k];
                var mode = (ViewModeController.Mode)i;
                _views[i] = UiKit.Button(_panel, new Vector2(-60f * (offered.Count - 1) + 120f * k, -60f), new Vector2(110f, 80f), icons[i], names[i],
                    () => _viewModes?.SetMode(mode), UiKit.Style.Normal, UiFeedback.Sound.None);   // the switch plays its own whoosh
            }

            // tools
            // icon over label (stacked: the label follows the button's width when the row narrows); Snapshot
            // and Clip capture straight away, no panel to choose in first; LayoutTools places them
            var size = new Vector2(110f, 76f);
            _edit = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Edit, "Edit", ToggleEdit);
            _speed = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Speed, "Move", () => _moveSpeed?.Cycle());
            _cabin = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Car, "Car", () => _viewModes?.NextCabin());
            _volume = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.VolumeUp, "Volume", CycleVolume);
            _helpButton = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Help, "Help", () => _controls.Toggle());
            _snapshot = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Camera, "Snapshot", () => { _controls.Hide(); _rigCapture.Snapshot(); }, UiKit.Style.Normal, UiFeedback.Sound.Confirm);
            _clip = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Video, "Clip", () => { _controls.Hide(); _rigCapture.Clip(); }, UiKit.Style.Normal, UiFeedback.Sound.Confirm);
            _driveButton = UiKit.Button(_panel, Vector2.zero, size, UiKit.Icons.Speed, "Drive", () => _viewModes?.Drive?.Toggle());
        }

        // ---------------------------------------------------------------- actions

        void Replay()
        {
            _player.Restart();
            SetRate(1f);
            _player.Paused = false;
        }

        void PlayPause()
        {
            if (!Mathf.Approximately(CurrentMenuRate, 1f))
            {
                SetRate(1f);        // leaving rewind / fast-forward plays normally
                _player.Paused = false;
            }
            else
                _player.Paused = !_player.Paused;
        }

        void ToggleRate(float rate) => SetRate(Mathf.Approximately(CurrentMenuRate, rate) ? 1f : rate);

        float CurrentMenuRate => _timeControls != null && _timeControls.isActiveAndEnabled ? _timeControls.MenuRate : _player.PlaybackRate;

        void SetRate(float rate)
        {
            if (_timeControls != null)
                _timeControls.MenuRate = rate;
            _player.PlaybackRate = rate;   // also applies while TimeControls is off (edit mode)
        }

        void Scrub(float t) => _player.Frame = Mathf.Lerp(_player.FirstFrame, _player.LastFrame, t);

        void ToggleEdit()
        {
            if (_carEditor == null)
                return;
            _controls.Hide();
            _carEditor.SetEditing(!_carEditor.IsEditing);   // the edit panel opens to the left; this menu closes meanwhile
        }

        void CycleVolume()
        {
            _volumeIndex = (_volumeIndex + 1) % Volumes.Length;
            UiFeedback.Volume = UserSettings.Volume = Volumes[_volumeIndex];
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            bool editing = _carEditor != null && _carEditor.IsEditing;
            var view = _viewModes != null ? _viewModes.CurrentMode : ViewModeController.Mode.Walk;
            _controls.Refresh(editing ? ControlsCard.Context.Edit
                : view == ViewModeController.Mode.Driver || view == ViewModeController.Mode.Drone ? ControlsCard.Context.Ride : ControlsCard.Context.Foot);
            bool held = _openAction.action != null && _openAction.action.IsPressed();
            if (held && !_openWasHeld && _panel != null)
            {
                if (editing)
                    _carEditor.TogglePanel();
                else
                    Toggle();
            }
            _openWasHeld = held;
            ArrivalBehaviour(editing);

            // the edit panel replaces this menu while editing (entered from here or with the stick click);
            // after Done the menu comes back if it was open before
            if (_panel != null)
            {
                if (editing && !_wasEditing)
                    _reopenAfterEdit = _openOutsideEdit;
                if (editing)
                {
                    _panel.Hide();
                    _controls.Hide();
                }
                else if (_wasEditing && _reopenAfterEdit)
                    _panel.Show();
                if (!editing)
                    _openOutsideEdit = _panel.IsOpen;
            }
            _wasEditing = editing;
            if (_panel != null && _panel.IsOpen)
                Refresh();
        }

        void ArrivalBehaviour(bool editing)
        {
            if (_startViewPending && _player.IsReady && _viewModes != null)
            {
                _startViewPending = false;
                if (System.Enum.TryParse<ViewModeController.Mode>(UserSettings.StartView, out var startView))
                    _viewModes.SetMode(startView);   // ignored if this scene cannot offer it
            }
            if (!Session.FromStartScreen || _panel == null)
                return;
            if (_recentreAt > 0f && (UiPointer.IsPointerOverUi || !_panel.IsOpen))
                _recentreAt = -1f;   // the viewer is using it (or closed it): leave it alone
            if (_recentreAt > 0f && Time.unscaledTime > _recentreAt)
            {
                _recentreAt = -1f;
                _panel.SnapToRest();
            }
            if (!editing && _player.Paused && !_wasPaused && !_panel.IsOpen)
                _panel.Show();   // paused: the controls come up in front
            _wasPaused = _player.Paused;
        }

        void Refresh()
        {
            float rate = CurrentMenuRate;
            bool normal = Mathf.Approximately(rate, 1f);
            _play.SetIcon(normal && !_player.Paused ? UiKit.Icons.Pause : UiKit.Icons.Play);
            _rewind.Selected = rate < 0f;
            _fastForward.Selected = rate > 1f;

            float fps = Mathf.Max(_player.Fps, 1f);
            float now = (_player.Frame - _player.FirstFrame) / fps, total = (_player.LastFrame - _player.FirstFrame) / fps;
            string state = rate < 0f ? $"  ◀◀ {-rate:0}x" : rate > 1f ? $"  ▶▶ {rate:0}x" : _player.Paused ? "  paused" : "";
            _time.text = $"{Clock(now)} / {Clock(total)}<size=18><color=#9fb0c0>{state}</color></size>";
            _time.supportRichText = true;
            float span = Mathf.Max(_player.LastFrame - _player.FirstFrame, 1e-3f);
            _scrubFill.sizeDelta = new Vector2(600f * Mathf.Clamp01((_player.Frame - _player.FirstFrame) / span), 0f);

            for (int i = 0; i < _views.Length; i++)
            {
                if (_views[i] == null)
                    continue;   // not on offer (no button)
                var mode = (ViewModeController.Mode)i;
                _views[i].Interactable = _viewModes != null && _viewModes.isActiveAndEnabled && _viewModes.IsAvailable(mode);
                _views[i].Selected = _viewModes != null && _viewModes.CurrentMode == mode;
            }

            LayoutTools();
            _edit.Interactable = _carEditor != null && _carEditor.isActiveAndEnabled;
            _edit.Selected = _carEditor != null && _carEditor.IsEditing;
            _speed.Interactable = _moveSpeed != null && _moveSpeed.isActiveAndEnabled;
            _speed.SetLabel(_speed.Interactable ? $"{_moveSpeed.CurrentSpeed:0.#} m/s" : "Move");
            _cabin.Interactable = _viewModes != null && _viewModes.isActiveAndEnabled;
            _cabin.SetLabel(_cabin.Interactable ? _viewModes.CabinName.Replace("Simple cabin", "Simple") : "Car");
            _sceneName.text = Session.Title(gameObject.scene.name);
            float vol = UiFeedback.Volume;
            _volume.SetIcon(vol <= 0f ? UiKit.Icons.VolumeOff : UiKit.Icons.VolumeUp);
            _volume.SetLabel(vol <= 0f ? "Muted" : $"{vol * 100f:0}%");
            _helpButton.Selected = _controls.IsOpen;
            _snapshot.Interactable = _clip.Interactable = _rigCapture != null && !_rigCapture.Busy;
        }

        // Only the tools that make sense in the current view, centred in the bottom row:
        //   Edit cars   not in Driver (you sit in the recording car's cabin, which hides the road around you)
        //   Move speed  Walk and Tabletop only (in Driver and Drone you ride along, you do not move yourself)
        //   Car         Driver only (the interior you sit in)
        //   Drive       Driver only: drive the car yourself (EgoDrive); shows your speed while driving
        //   Display     Driver only: the car's display shows the bird's-eye view or the six rig cameras
        //   Snapshot, Clip  when the scene has the recording car's path (the camera rig rides on it)
        //   Volume, Help always
        void LayoutTools()
        {
            var view = _viewModes != null ? _viewModes.CurrentMode : ViewModeController.Mode.Walk;
            bool driver = view == ViewModeController.Mode.Driver, riding = driver || view == ViewModeController.Mode.Drone;
            _edit.gameObject.SetActive(!driver);
            _speed.gameObject.SetActive(!riding);
            _cabin.gameObject.SetActive(driver && _viewModes != null && _viewModes.HasCabinChoice);
            bool capture = _rigCapture != null && _rigCapture.Available;
            _snapshot.gameObject.SetActive(capture);
            _clip.gameObject.SetActive(capture);
            bool canDrive = driver && _viewModes != null && _viewModes.Drive != null;
            _driveButton.gameObject.SetActive(canDrive);
            if (canDrive)
            {
                _driveButton.Selected = _viewModes.Drive.Active;
                _driveButton.SetLabel(!_viewModes.Drive.Active ? "Drive" : _viewModes.Drive.AtEdge ? "Edge" : $"{Mathf.Abs(_viewModes.Drive.SpeedMph):0} mph");
            }
            var shown = new System.Collections.Generic.List<UiButton>();
            foreach (var b in new[] { _edit, _speed, _cabin, _driveButton, _snapshot, _clip, _volume, _helpButton })
                if (b.gameObject.activeSelf)
                    shown.Add(b);
            // up to six at full width; more (Driver view: seven) share the 660 mm row
            float step = Mathf.Min(112f, 660f / Mathf.Max(1, shown.Count)), width = step - 6f;
            for (int i = 0; i < shown.Count; i++)
            {
                shown[i].Rect.anchoredPosition = new Vector2(-step * 0.5f * (shown.Count - 1) + step * i, -152f);
                shown[i].Rect.sizeDelta = new Vector2(width, 76f);
            }
        }

        static string Clock(float seconds)
        {
            seconds = Mathf.Max(seconds, 0f);
            int m = (int)(seconds / 60f);
            return $"{m}:{seconds - 60f * m:00.0}";
        }
    }
}
