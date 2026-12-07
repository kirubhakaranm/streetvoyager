using UnityEngine;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Vehicle;

namespace StreetVoyager.Views
{
    /// <summary>
    /// The recording car, seen from outside in the Walk, Drone and Tabletop views, so other cars can be placed
    /// around it (a car cutting in, a near miss). It looks like the car chosen for the Driver view: the model's own
    /// body where it has one, otherwise a body built in code (CarBody). An "EGO" tag floats above it. It is a car
    /// in the TrackPlayer like the others, so the car editor selects, drags, turns and resets it, and moving it
    /// moves its whole drive; it cannot be deleted or copied.
    /// </summary>
    public class EgoCar
    {
        public const string ObjectName = "Ego car";
        const float LabelHeight = 2.4f;               // metres above the ground
        const float LabelCharacterSize = 0.05f;
        const float MinLabelWorldSize = 0.006f;       // on the Tabletop the tag shrinks with the car, but not below this
        const float ColliderPadding = 0.1f;

        readonly Transform _root;
        readonly int _layer;
        readonly BoxCollider _collider;
        readonly TextMesh _label;
        GameObject _body;
        Transform _shown;        // the visual on show: a built body or a car model's interior
        bool _visible;

        /// <summary>The car in the TrackPlayer; null until registered (and without ego.json).</summary>
        public TrackPlayer.Car Car { get; private set; }
        public Transform Root => _root;

        public EgoCar(Transform scene, int layer)
        {
            _layer = layer;
            _root = new GameObject(ObjectName) { layer = layer }.transform;
            _root.SetParent(scene, false);
            _collider = _root.gameObject.AddComponent<BoxCollider>();
            _collider.isTrigger = true;   // the editor's ray hits it; it never pushes the player
            _collider.enabled = false;
            _label = MakeLabel(_root, layer);
        }

        /// <summary>Adds the recording car to the player, on the recorded drive. Once the player is ready.</summary>
        public void Register(TrackPlayer player, EgoPath.EgoFile file)
        {
            if (Car == null && file != null)
                Car = player.AddEgo(_root, file.frames, file.pos, file.rot);
        }

        /// <summary>
        /// Shows or hides the car. `model` is the chosen interior when it has its own body (it is moved under this
        /// car at the driver's seat, `seat` from the rear axle); otherwise the built body (CarBody) is shown.
        /// </summary>
        public void Show(bool on, IDriverCabin model, Vector3 seat)
        {
            Transform visual = null;
            if (on && model != null)
            {
                visual = model.transform;
                if (visual.parent != _root)
                    visual.SetParent(_root, false);
                visual.localPosition = seat;
                visual.localRotation = Quaternion.identity;
                visual.localScale = Vector3.one;
            }
            else if (on)
                visual = BuiltBody();
            SetActive(_body, visual != null && _body != null && visual == _body.transform);
            if (visual != _shown && visual != null)
                FitCollider(visual);
            _shown = visual;
            _collider.enabled = on;
            _label.gameObject.SetActive(on);
            if (on && !_visible)
                HintSystem.Show("ego", "The car marked EGO is the recording car. In edit mode you can move or turn it; its cameras and the Driver view follow.", 7f);
            _visible = on;
        }

        /// <summary>
        /// True while the viewer's head is inside the car. The Walk view starts where the recording car starts, and
        /// from inside, its body would fill the view, so it is hidden until the car drives off or the viewer steps out.
        /// </summary>
        public bool HeadInside(Transform head) => head != null && _collider.size != Vector3.zero && Inside(head.position);

        bool Inside(Vector3 world)
        {
            var local = _root.InverseTransformPoint(world) - _collider.center;
            var half = _collider.size * 0.5f;
            return Mathf.Abs(local.x) < half.x && Mathf.Abs(local.y) < half.y + 0.5f && Mathf.Abs(local.z) < half.z;
        }

        /// <summary>Takes a car model back for the Driver view (it was the body here).</summary>
        public void Release(Transform model)
        {
            if (model != null && model.parent == _root)
            {
                model.SetParent(null, false);
                model.localScale = Vector3.one;
            }
            if (_shown == model)
                _shown = null;
        }

        /// <summary>Call every frame while shown: the tag faces the viewer and stays readable on the Tabletop.</summary>
        public void UpdateLabel(Transform head)
        {
            if (!_visible || head == null)
                return;
            var t = _label.transform;
            t.rotation = Quaternion.LookRotation(t.position - head.position, Vector3.up);
            float sceneScale = _root.lossyScale.x;
            float worldSize = LabelCharacterSize * sceneScale;
            t.localScale = Vector3.one * Mathf.Max(1f, MinLabelWorldSize / Mathf.Max(worldSize, 1e-6f));
        }

        Transform BuiltBody()
        {
            if (_body == null)
            {
                _body = CarBody.Build(_layer);
                _body.transform.SetParent(_root, false);
            }
            return _body.transform;
        }

        static void SetActive(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on)
                go.SetActive(on);
        }

        // the box the editor's ray hits: the visual's renderers, in this car's own space
        void FitCollider(Transform visual)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                var c = b.center;
                var e = b.extents;
                for (int i = 0; i < 8; i++)
                {
                    var corner = _root.InverseTransformPoint(c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any)
                        bounds = new Bounds(corner, Vector3.zero);
                    else
                        bounds.Encapsulate(corner);
                    any = true;
                }
            }
            if (!any)
                bounds = new Bounds(new Vector3(0f, 0.75f, DriverCabins.CentreAheadOfAxle), new Vector3(1.9f, 1.5f, 4.6f));
            _collider.center = bounds.center;
            _collider.size = bounds.size + Vector3.one * ColliderPadding;
        }

        static TextMesh MakeLabel(Transform parent, int layer)
        {
            var go = new GameObject("EGO tag") { layer = layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, LabelHeight, DriverCabins.CentreAheadOfAxle);
            var tm = go.AddComponent<TextMesh>();
            tm.text = "EGO";
            tm.fontSize = 64;
            tm.characterSize = LabelCharacterSize;
            tm.anchor = TextAnchor.LowerCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = Theme.Teal;
            tm.font = UiKit.TextFont;
            go.GetComponent<MeshRenderer>().material = tm.font.material;
            go.SetActive(false);
            return tm;
        }
    }
}
