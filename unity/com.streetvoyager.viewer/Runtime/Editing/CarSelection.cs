using GaussianSplatting.Runtime;
using UnityEngine;
using StreetVoyager.Playback;
using StreetVoyager.UI;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// What the car editor shows while pointing: the ray, a wire box around the car under it (hover) and one around
    /// the selected car. Also finds the car a ray hits, through a trigger box fitted around each car's splats.
    /// </summary>
    public class CarSelection
    {
        const float RayWidth = 0.008f;
        const float HoverWidth = 0.04f, SelectWidth = 0.05f;
        // on the Tabletop the outlines shrink with the scene, but no thinner than this (metres)
        const float MinHoverWidth = 0.0015f, MinSelectWidth = 0.002f;
        static readonly Vector3 FallbackCarSize = new Vector3(2f, 1.6f, 4.5f);

        // one continuous line strip over all 12 edges of a box (corners in units of the half size)
        static readonly Vector3[] BoxStrip =
        {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, -1, 1), new Vector3(-1, -1, 1),
            new Vector3(-1, -1, -1), new Vector3(-1, 1, -1), new Vector3(1, 1, -1), new Vector3(1, -1, -1),
            new Vector3(1, 1, -1), new Vector3(1, 1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1),
            new Vector3(-1, 1, 1), new Vector3(-1, -1, 1), new Vector3(-1, 1, 1), new Vector3(-1, 1, -1),
        };

        readonly LineRenderer _ray, _hoverBox, _selectBox;

        public CarSelection()
        {
            _ray = MakeLine("EditRay", RayWidth, Theme.Teal);
            _hoverBox = MakeLine("HoverBox", HoverWidth, Theme.Warn);
            _selectBox = MakeLine("SelectBox", SelectWidth, Theme.Good);
        }

        /// <summary>Shows the ray (edit mode on) or hides the ray and both outlines.</summary>
        public void SetActive(bool on)
        {
            _ray.gameObject.SetActive(on);
            ShowBox(_hoverBox, null);
            ShowBox(_selectBox, null);
        }

        public void ShowRay(Vector3 from, Vector3 to)
        {
            _ray.positionCount = 2;
            _ray.SetPosition(0, from);
            _ray.SetPosition(1, to);
        }

        /// <summary>Outlines the hovered car (unless it is the selected one) and the selected car; null hides one.</summary>
        public void ShowOutlines(TrackPlayer.Car hover, TrackPlayer.Car selected, float sceneScale)
        {
            _hoverBox.widthMultiplier = Mathf.Max(HoverWidth * sceneScale, MinHoverWidth);
            _selectBox.widthMultiplier = Mathf.Max(SelectWidth * sceneScale, MinSelectWidth);
            ShowBox(_hoverBox, hover != null && hover != selected ? hover : null);
            ShowBox(_selectBox, selected);
        }

        /// <summary>The nearest car along the ray, other than `ignore` (the one being dragged).</summary>
        public bool Raycast(TrackPlayer player, Vector3 origin, Vector3 dir, float length, TrackPlayer.Car ignore,
            out RaycastHit best, out TrackPlayer.Car car)
        {
            best = default;
            car = null;
            float nearest = float.MaxValue;
            foreach (var h in Physics.RaycastAll(origin, dir, length, ~0, QueryTriggerInteraction.Collide))
            {
                if (h.distance >= nearest)
                    continue;
                var c = player.FindCar(h.collider.transform);
                if (c != null && c != ignore)
                {
                    nearest = h.distance;
                    best = h;
                    car = c;
                }
            }
            return car != null;
        }

        /// <summary>A trigger box around the car's splats, so the ray can hit it (a trigger does not push the player).</summary>
        public static void EnsureCollider(TrackPlayer.Car car)
        {
            if (car.Target.GetComponent<BoxCollider>() != null)
                return;
            var box = car.Target.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            var r = car.Target.GetComponent<GaussianSplatRenderer>();
            if (r != null && r.asset != null)
            {
                box.center = (r.asset.boundsMin + r.asset.boundsMax) * 0.5f;
                box.size = r.asset.boundsMax - r.asset.boundsMin;
            }
            else
                box.size = FallbackCarSize;
        }

        internal static LineRenderer MakeLine(string name, float width, Color color)
        {
            var go = new GameObject(name);
            var lr = go.AddComponent<LineRenderer>();
            lr.widthMultiplier = width;
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = color;
            lr.positionCount = 0;
            go.SetActive(false);
            return lr;
        }

        // A wire box around the car's collider, drawn in the car's own space so it follows the car.
        static void ShowBox(LineRenderer lr, TrackPlayer.Car car)
        {
            if (car == null || car.Target == null || !car.Target.gameObject.activeInHierarchy)
            {
                // detached, so it is not copied or destroyed together with a car
                if (lr.transform.parent != null)
                    lr.transform.SetParent(null, false);
                if (lr.gameObject.activeSelf)
                    lr.gameObject.SetActive(false);
                return;
            }
            var box = car.Target.GetComponent<BoxCollider>();
            if (box == null)
                return;
            if (lr.transform.parent != car.Target)
            {
                lr.transform.SetParent(car.Target, false);
                lr.useWorldSpace = false;
                var points = new Vector3[BoxStrip.Length];
                for (int i = 0; i < points.Length; i++)
                    points[i] = box.center + Vector3.Scale(box.size * 0.5f, BoxStrip[i]);
                lr.positionCount = points.Length;
                lr.SetPositions(points);
            }
            if (!lr.gameObject.activeSelf)
                lr.gameObject.SetActive(true);
        }
    }
}
