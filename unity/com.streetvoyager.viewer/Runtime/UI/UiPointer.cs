using UnityEngine;
using UnityEngine.InputSystem;

namespace StreetVoyager.UI
{
    /// <summary>
    /// The one pointer for all menus: a ray from the right controller (or the mouse on desktop) against the open
    /// panels. Runs before the other scripts each frame, so they can ask IsPointerOverUi and leave the trigger
    /// alone while it is pressing a button (e.g. TimeControls' pause, CarEditor's car selection).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class UiPointer : MonoBehaviour
    {
        public static UiPointer Instance { get; private set; }
        public static bool IsPointerOverUi => Instance != null && Instance.OverUi;

        [Tooltip("Found automatically (an object named like 'Right Controller') when left empty.")]
        [SerializeField] private Transform _rightController;
        [SerializeField] private float _rayLength = 20f;
        [SerializeField] private InputActionProperty _pressAction = new InputActionProperty(Press());

        [Tooltip("Set by tools that draw their own ray (CarEditor in edit mode)")]
        [SerializeField] private bool _externalRay;

        public bool ExternalRay { get => _externalRay; set => _externalRay = value; }

        public bool OverUi { get; private set; }
        public Vector3 HitPoint { get; private set; }
        public UiButton HoverButton { get; private set; }

        UiButton _pressed;
        bool _wasHeld;
        LineRenderer _line;

        static InputAction Press()
        {
            var a = new InputAction("UiPress", InputActionType.Button);
            a.AddBinding("<XRController>{RightHand}/triggerPressed");
            a.AddBinding("<XRController>{RightHand}/{TriggerButton}");
            a.AddBinding("<Mouse>/leftButton");
            return a;
        }

        // null while shutting down (never spawns objects then)
        public static UiPointer Ensure()
        {
            if (Instance == null && !UiFeedback.ShuttingDown)
                new GameObject("UiPointer").AddComponent<UiPointer>();
            return Instance;
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            if (_rightController == null)
                _rightController = FindRightController();
            var go = new GameObject("UiRay") { layer = UiKit.Layer };
            go.transform.SetParent(transform, false);
            _line = go.AddComponent<LineRenderer>();
            _line.widthMultiplier = 0.004f;
            _line.material = new Material(Shader.Find("Sprites/Default"));
            _line.startColor = UiKit.WithAlpha(Theme.Teal, 0.9f);
            _line.endColor = UiKit.WithAlpha(Theme.Teal, 0.2f);
            _line.positionCount = 2;
            _line.enabled = false;
        }

        void OnEnable() => _pressAction.action?.Enable();
        void OnDisable() => _pressAction.action?.Disable();

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        public static Transform FindRightController()
        {
            foreach (var t in FindObjectsOfType<Transform>())
                if (t.name.Contains("Right") && (t.name.Contains("Controller") || t.name.Contains("Hand")))
                    return t;
            return null;
        }

        static bool XrActive => UnityEngine.XR.XRSettings.isDeviceActive;

        // right controller in VR, the mouse otherwise
        public bool GetRay(out Ray ray)
        {
            if (XrActive && _rightController != null)
            {
                ray = new Ray(_rightController.position, _rightController.forward);
                return true;
            }
            if (Camera.main != null && Mouse.current != null)
            {
                ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
                return true;
            }
            ray = default;
            return false;
        }

        void Update()
        {
            OverUi = false;
            UiButton hover = null;
            bool hasRay = GetRay(out var ray);
            if (hasRay && UiPanel.Visible.Count > 0)
            {
                float best = _rayLength;
                foreach (var panel in UiPanel.Visible)
                    if (panel.Raycast(ray, out float d, out var point, out var button) && d < best)
                    {
                        best = d;
                        HitPoint = point;
                        hover = button;
                        OverUi = true;
                    }
            }

            if (hover != HoverButton)
            {
                if (HoverButton != null)
                    HoverButton.Hover = false;
                HoverButton = hover;
                if (hover != null)
                {
                    hover.Hover = true;
                    UiFeedback.Play(UiFeedback.Sound.Hover);
                }
            }

            bool held = _pressAction.action != null && _pressAction.action.IsPressed();
            if (held && !_wasHeld && hover != null)
            {
                _pressed = hover;
                UiFeedback.Play(hover.Sound);
                if (hover.OnScrub == null)
                    hover.Press();
            }
            if (held && _pressed != null && _pressed.OnScrub != null && hasRay)
                Scrub(_pressed, ray);
            if (!held)
                _pressed = null;
            _wasHeld = held;

            // our ray only in VR (the mouse cursor is enough on desktop), only while a menu is open
            bool show = !_externalRay && hasRay && XrActive && UiPanel.Visible.Count > 0;
            _line.enabled = show;
            if (show)
            {
                _line.SetPosition(0, ray.origin);
                _line.SetPosition(1, OverUi ? HitPoint : ray.GetPoint(_rayLength * 0.25f));
            }
        }

        // slider: position along the button while the trigger is held, also when the ray slips off its edges
        static void Scrub(UiButton b, Ray ray)
        {
            var plane = new Plane(b.transform.forward, b.transform.position);
            if (!plane.Raycast(ray, out float d))
                return;
            var local = b.Rect.InverseTransformPoint(ray.GetPoint(d));
            var r = b.Rect.rect;
            b.OnScrub(Mathf.Clamp01((local.x - r.xMin) / r.width));
        }
    }
}
