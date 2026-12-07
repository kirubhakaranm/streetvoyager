using System.Collections.Generic;
using UnityEngine;

namespace StreetVoyager.UI
{
    /// <summary>
    /// A world-space menu panel. It opens in front of the viewer and then stays where it is: walking away leaves
    /// it behind, and while riding (Driver / Drone) it travels with the vehicle like a car's screen (Carrier).
    /// Opening it again while it is out of view brings it back in front (see InView). Walking further than
    /// autoHideDistance away fades it out, so it never hangs in the scene as unreadably small text.
    /// lazyFollow = true gives the older tag-along behaviour: it glides back beside the gaze once the viewer
    /// turns or walks away from it.
    /// </summary>
    public class UiPanel : MonoBehaviour
    {
        [Tooltip("Glide back beside the gaze when the viewer turns or walks away (tag-along) instead of staying put")]
        [SerializeField] private bool _lazyFollow;
        [Tooltip("Fade out once the head is this far away (metres); 0 = never")]
        [SerializeField] private float _autoHideDistance = 2f;
        [Tooltip("Resting place relative to the head (yaw only): x right, y up, z forward, metres")]
        [SerializeField] private Vector3 _headOffset = new Vector3(0f, -0.15f, 0.8f);
        [Tooltip("Re-centre once the panel is this far (degrees) from its resting direction")]
        [SerializeField] private float _followAngle = 35f;
        [Tooltip("...or this far (metres) from its resting place")]
        [SerializeField] private float _followDistance = 0.45f;
        [SerializeField] private float _followSpeed = 4f;
        [Tooltip("Open just to the right of this panel while it is open (e.g. Help beside the Home menu), instead of at headOffset")]
        [SerializeField] private UiPanel _beside;
        [Tooltip("Stays put, but glides back to its place beside the gaze when the viewer has turned well away from it for a moment (the editing menus)")]
        [SerializeField] private bool _comeBack;
        [Tooltip("Gap to the beside panel (metres)")]
        [SerializeField] private float _besideGap = 0.04f;

        public bool LazyFollow { get => _lazyFollow; set => _lazyFollow = value; }
        public float AutoHideDistance { get => _autoHideDistance; set => _autoHideDistance = value; }
        public Vector3 HeadOffset { get => _headOffset; set => _headOffset = value; }
        public UiPanel Beside { get => _beside; set => _beside = value; }
        public bool ComesBack { get => _comeBack; set => _comeBack = value; }

        public static readonly List<UiPanel> Visible = new List<UiPanel>();

        // What panels ride along with: null = the world (they stay put), the XR rig while riding in a vehicle.
        // Set by ViewModeController.
        public static Transform Carrier;

        // Where panels open instead of in front of the head (Driver view: over the passenger seat, keeping the
        // windshield clear); null = in front of the head. Set by ViewModeController.
        public static Transform SeatAnchor;

        readonly List<UiButton> _buttons = new List<UiButton>();
        bool _moving, _turning, _returning;
        float _awayFor;
        float _fade = 1f;
        CanvasGroup _group;

        public IReadOnlyList<UiButton> Buttons => _buttons;
        public RectTransform Rect => (RectTransform)transform;
        public bool IsOpen => gameObject.activeSelf;

        public void Register(UiButton b) => _buttons.Add(b);

        static Transform Head => Camera.main != null ? Camera.main.transform : null;

        public void Show()
        {
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            DrawOnTop();
            SnapToRest();
        }

        static Material s_onTop;

        // Panels are never hidden by geometry: in the Driver view one floats over the passenger seat, where the
        // dashboard and doors of the car interior would otherwise cut through it (shader StreetVoyager/UIOnTop).
        void DrawOnTop() => DrawGraphicsOnTop(gameObject);

        public static void DrawGraphicsOnTop(GameObject root)
        {
            if (s_onTop == null)
            {
                var shader = Resources.Load<Shader>("StreetVoyager/Shaders/UIOnTop");
                if (shader == null)
                    return;
                s_onTop = new Material(shader) { name = "UI on top" };
            }
            foreach (var g in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                if (g.material == g.defaultMaterial)
                    g.material = s_onTop;
        }

        void SetFade(float alpha)
        {
            _fade = alpha;
            if (_group == null)
                _group = GetComponent<CanvasGroup>();
            if (_group == null)
                _group = gameObject.AddComponent<CanvasGroup>();
            _group.alpha = alpha;
        }

        // Open exactly where another panel is (one panel replaces another in the same spot), else in front.
        public void ShowAt(UiPanel other)
        {
            if (other == null || !other.IsOpen)
            {
                Show();
                return;
            }
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            transform.SetParent(other.transform.parent, false);
            transform.SetPositionAndRotation(other.transform.position, other.transform.rotation);
            _moving = false;
        }

        // Comfortably visible: within maxAngle of the gaze (horizontally) and maxDistance of the head.
        public bool InView(float maxAngle = 40f, float maxDistance = 2f)
        {
            var head = Head;
            if (head == null || !IsOpen)
                return false;
            var to = transform.position - head.position;
            if (SeatAnchor != null && !_lazyFollow)
                return to.magnitude <= maxDistance;   // over the seat on purpose: off to the side is fine
            var flat = Vector3.ProjectOnPlane(to, Vector3.up);
            var gaze = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            return to.magnitude <= maxDistance && (flat.sqrMagnitude < 1e-4f || Vector3.Angle(flat, gaze) <= maxAngle);
        }

        // Bring every open panel back in front of the viewer, e.g. after the view mode moved them elsewhere.
        public static void RecentreVisible()
        {
            // panels placed beside another go after it, so they line up with its new place
            var panels = Visible.ToArray();
            foreach (var p in panels)
                if (p._beside == null)
                    p.SnapToRest();
            foreach (var p in panels)
                if (p._beside != null)
                    p.SnapToRest();
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
                gameObject.SetActive(false);
        }

        public void Toggle()
        {
            if (IsOpen)
                Hide();
            else
                Show();
        }

        void OnEnable()
        {
            DrawOnTop();
            Visible.Add(this);
            SetFade(1f);
        }
        void OnDisable() => Visible.Remove(this);

        public void SnapToRest()
        {
            if (!_lazyFollow && transform.parent != Carrier)
                transform.SetParent(Carrier, false);
            if (RestPose(out var pos, out var rot))
                transform.SetPositionAndRotation(pos, rot);
            _moving = false;
        }

        bool RestPose(out Vector3 pos, out Quaternion rot)
        {
            pos = default;
            rot = default;
            var head = Head;
            if (head == null)
                return false;
            if (_beside != null && _beside != this && _beside.IsOpen)
            {
                // edge to edge with the other panel, wherever it actually is (it may be off to the side by now)
                float half(UiPanel p) => p.Rect.rect.width * p.transform.lossyScale.x * 0.5f;
                var other = _beside.transform;
                pos = other.position + other.right * (half(_beside) + _besideGap + half(this));
                rot = Facing(pos, head.position);
                return true;
            }
            if (SeatAnchor != null && !_lazyFollow)
            {
                // side by side over the seat (a panel meant for the right of the menu stays to its right)
                pos = SeatAnchor.position + SeatAnchor.right * (_headOffset.x * 0.6f);
                rot = Facing(pos, head.position);
                return true;
            }
            var fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f)
                fwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
            var yaw = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            pos = head.position + yaw * _headOffset;
            rot = Facing(pos, head.position);
            return true;
        }

        // the canvas is readable from the side its forward axis points away from
        static Quaternion Facing(Vector3 panelPos, Vector3 headPos)
        {
            var away = panelPos - headPos;
            away.y *= 0.5f;   // tilt only partly toward the head, like a lectern
            return Quaternion.LookRotation(away.sqrMagnitude > 1e-6f ? away : Vector3.forward, Vector3.up);
        }

        void LateUpdate()
        {
            if (!_lazyFollow)
            {
                // ride along with the vehicle, or stay put in the world; never turn with the head
                if (transform.parent != Carrier)
                    transform.SetParent(Carrier, true);
                if (_comeBack)
                    ComeBack();
                var h = Head;
                bool far = _autoHideDistance > 0f && h != null && Vector3.Distance(transform.position, h.position) > _autoHideDistance;
                if (far || _fade < 1f)
                {
                    // fade over 0.3 s; coming back within reach before it is gone restores it
                    SetFade(Mathf.MoveTowards(_fade, far ? 0f : 1f, Time.unscaledDeltaTime / 0.3f));
                    if (_fade <= 0f)
                        Hide();
                }
                return;
            }
            var head = Head;
            if (head == null || !RestPose(out var restPos, out _))
                return;
            var fromHead = Vector3.ProjectOnPlane(transform.position - head.position, Vector3.up);
            var restDir = Vector3.ProjectOnPlane(restPos - head.position, Vector3.up);
            float angle = Vector3.Angle(fromHead, restDir);
            float dist = Vector3.Distance(transform.position, restPos);
            if (!_moving && (angle > _followAngle || dist > _followDistance))
                _moving = true;
            if (_moving)
            {
                // faster when far behind (e.g. riding in the car), gentle otherwise
                float k = 1f - Mathf.Exp(-_followSpeed * (1f + dist) * Time.unscaledDeltaTime);
                transform.position = Vector3.Lerp(transform.position, restPos, k);
                if (angle < 2f && dist < 0.02f)
                    _moving = false;
            }
            // turn to face the head only while gliding, or when well off (more than 6 degrees): turning with every
            // small head movement made the text swim
            var facing = Facing(transform.position, head.position);
            if (_moving || Quaternion.Angle(transform.rotation, facing) > 6f)
                _turning = true;
            if (_turning)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, facing, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
                if (!_moving && Quaternion.Angle(transform.rotation, facing) < 0.5f)
                    _turning = false;
            }
        }

        // turned more than 70 degrees away from where it would open, for 0.8 s: glide there (in about half a second)
        void ComeBack()
        {
            var head = Head;
            if (head == null || SeatAnchor != null || !RestPose(out var restPos, out var restRot))
                return;
            var fromHead = Vector3.ProjectOnPlane(transform.position - head.position, Vector3.up);
            var restDir = Vector3.ProjectOnPlane(restPos - head.position, Vector3.up);
            float angle = Vector3.Angle(fromHead, restDir);
            _awayFor = angle > 70f ? _awayFor + Time.unscaledDeltaTime : 0f;
            if (!_returning && _awayFor > 0.8f)
                _returning = true;
            if (!_returning)
                return;
            float k = 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime);
            transform.position = Vector3.Lerp(transform.position, restPos, k);
            transform.rotation = Quaternion.Slerp(transform.rotation, restRot, k);
            if (Vector3.Distance(transform.position, restPos) < 0.02f)
            {
                _returning = false;
                _awayFor = 0f;
            }
        }

        // Ray against the panel's rectangle. Returns the hit point and the button under it (if any).
        public bool Raycast(Ray ray, out float distance, out Vector3 point, out UiButton button)
        {
            button = null;
            point = default;
            distance = 0f;
            var plane = new Plane(transform.forward, transform.position);
            if (!plane.Raycast(ray, out distance) || distance <= 0f)
                return false;
            point = ray.GetPoint(distance);
            var local = (Vector2)Rect.InverseTransformPoint(point);
            if (!Rect.rect.Contains(local))
                return false;
            foreach (var b in _buttons)
            {
                if (!b.isActiveAndEnabled || !b.Interactable)
                    continue;
                var rt = b.Rect;
                if (rt.rect.Contains((Vector2)rt.InverseTransformPoint(point)))
                {
                    button = b;
                    break;
                }
            }
            return true;
        }
    }
}
