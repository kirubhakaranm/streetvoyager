using System.Collections.Generic;
using UnityEngine;
using StreetVoyager.Playback;
using StreetVoyager.UI;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// Where a car picked in the Add menu lands: on the road where the ray meets it, facing the traffic, tilted
    /// with a sloping street, wheels on the ground, and never on top of the recording car. The road height comes
    /// from the bottoms of the scene's own cars, since the splat scene has no ground mesh.
    /// </summary>
    public class CarPlacement
    {
        const float FallbackCentreHeight = 0.8f;   // centre above the road for a car without a box (metres)
        const float MaxTiltCos = 0.94f;            // follow the neighbours' tilt up to about 20 degrees
        const float EgoClearance = 3.5f;           // metres kept free around the recording car
        const float MarkerRadius = 1.2f;
        const float MarkerWidth = 0.05f, MinMarkerWidth = 0.002f;
        const int MarkerSegments = 32;
        const int NearestCars = 3;

        readonly CarEditor _editor;
        readonly List<TrackPlayer.Car> _sceneCars = new List<TrackPlayer.Car>();   // the recorded cars, not copies
        readonly LineRenderer _marker;

        public CarPlacement(CarEditor editor)
        {
            _editor = editor;
            foreach (var car in editor.Player.Cars)
                if (!car.IsCopy && !car.IsEgo)
                    _sceneCars.Add(car);
            _marker = CarSelection.MakeLine("PlaceMarker", MarkerWidth, Theme.Teal);
        }

        /// <summary>The recorded cars, in the order the Add menu offers them.</summary>
        public IReadOnlyList<TrackPlayer.Car> SceneCars => _sceneCars;

        float Scale => _editor.SceneScale;

        /// <summary>Where the ray meets the road, or false if it points above the horizon or too far.</summary>
        public bool TryRoadPoint(Vector3 origin, Vector3 dir, float rayLength, out Vector3 point)
        {
            point = default;
            float y = AverageRoadHeight();
            // meet the average road height, then once more the road height near that point
            for (int pass = 0; pass < 2; pass++)
            {
                if (dir.y > -0.01f || origin.y <= y)
                    return false;
                float t = (y - origin.y) / dir.y;
                if (t <= 0f || t > rayLength * 2f)
                    return false;
                point = origin + dir * t;
                y = RoadHeightNear(point);
            }
            return true;
        }

        /// <summary>
        /// Adds a copy of `template` at `worldPoint`. Dropped near the road (the recorded drive) it drives along
        /// it at `roadSpeedMph`; elsewhere it is parked.
        /// </summary>
        public TrackPlayer.Car Place(TrackPlayer.Car template, Vector3 worldPoint, float roadSnapDistance, float roadSpeedMph)
        {
            var player = _editor.Player;
            worldPoint = ClearOfEgo(worldPoint);
            var worldRot = Facing(worldPoint);
            // wheels on the road here: the road height near the point plus this car's own centre height above its
            // bottom (a bus's centre is far higher than a car's)
            worldPoint.y = RoadHeightNear(worldPoint) + (template.Target.position.y - Bottom(template));
            var parent = template.Target.parent;
            _editor.DetachOutlines();
            var added = player.Spawn(template, parent.InverseTransformPoint(worldPoint), Quaternion.Inverse(parent.rotation) * worldRot);
            CarSelection.EnsureCollider(added);
            if (player.SnapToRoad(added, roadSnapDistance * Scale))
                player.SetSpeedMph(added, roadSpeedMph);
            UiFeedback.Play(UiFeedback.Sound.Confirm);
            return added;
        }

        /// <summary>The ring on the road where the car would land; null hides it.</summary>
        public void ShowMarker(Vector3? point)
        {
            if (point == null)
            {
                if (_marker.gameObject.activeSelf)
                    _marker.gameObject.SetActive(false);
                return;
            }
            _marker.widthMultiplier = Mathf.Max(MarkerWidth * Scale, MinMarkerWidth);
            _marker.positionCount = MarkerSegments + 1;
            for (int i = 0; i <= MarkerSegments; i++)
            {
                float a = i * Mathf.PI * 2f / MarkerSegments;
                _marker.SetPosition(i, point.Value + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * MarkerRadius * Scale);
            }
            if (!_marker.gameObject.activeSelf)
                _marker.gameObject.SetActive(true);
        }

        /// <summary>The height of a car's bottom (its box's lowest face).</summary>
        public static float Bottom(TrackPlayer.Car car)
        {
            var box = car.Target.GetComponent<BoxCollider>();
            return box != null
                ? car.Target.TransformPoint(box.center - Vector3.up * box.size.y * 0.5f).y
                : car.Target.position.y - FallbackCentreHeight;
        }

        /// <summary>
        /// The road height at a point: the bottoms of the nearest recorded cars, averaged. The lot or street may
        /// slope, so the average over the whole scene can be well off where the car goes.
        /// </summary>
        public float RoadHeightNear(Vector3 p)
        {
            var nearest = new List<(float distance, float bottom)>();
            foreach (var car in VisibleSceneCars())
            {
                var q = car.Target.position;
                nearest.Add(((q.x - p.x) * (q.x - p.x) + (q.z - p.z) * (q.z - p.z), Bottom(car)));
            }
            if (nearest.Count == 0)
                return AverageRoadHeight();
            nearest.Sort((a, b) => a.distance.CompareTo(b.distance));
            int n = Mathf.Min(NearestCars, nearest.Count);
            float sum = 0f;
            for (int i = 0; i < n; i++)
                sum += nearest[i].bottom;
            return sum / n;
        }

        IEnumerable<TrackPlayer.Car> VisibleSceneCars()
        {
            foreach (var car in _sceneCars)
                if (car.Target.gameObject.activeInHierarchy)
                    yield return car;
        }

        // The road height averaged over every recorded car in view (the bottoms of their boxes).
        float AverageRoadHeight()
        {
            float sum = 0f;
            int n = 0;
            foreach (var car in VisibleSceneCars())
            {
                sum += Bottom(car);
                n++;
            }
            if (n > 0)
                return sum / n;
            return _sceneCars.Count > 0 ? Bottom(_sceneCars[0]) : 0f;
        }

        // Faces the traffic: the heading of the nearest recorded car (else away from the viewer), and its tilt: on a
        // sloping street the cars sit tilted with it, so a level car would hang nose-down above the road at one end.
        Quaternion Facing(Vector3 worldPoint)
        {
            Vector3 fwd = Vector3.zero, up = Vector3.up;
            float best = float.MaxValue;
            foreach (var car in VisibleSceneCars())
            {
                float d = (car.Target.position - worldPoint).sqrMagnitude;
                if (d >= best)
                    continue;
                best = d;
                fwd = Vector3.ProjectOnPlane(car.Target.forward, Vector3.up);
                up = Vector3.Dot(car.Target.up, Vector3.up) > MaxTiltCos ? car.Target.up : Vector3.up;
            }
            if (fwd.sqrMagnitude < 1e-4f)
                fwd = Vector3.ProjectOnPlane(worldPoint - _editor.Head.position, Vector3.up);
            return Quaternion.LookRotation(Vector3.ProjectOnPlane(fwd, up).normalized, up);
        }

        // Never on the recording car: a car dropped on it would block its drive. Close to where it is now, the drop
        // moves out to its side (the side it was nearer).
        Vector3 ClearOfEgo(Vector3 point)
        {
            var views = _editor.Views;
            if (views == null || !views.HasEgo)
                return point;
            views.EgoWorldAt(_editor.Player.Frame, out var ego, out var rot);
            float clear = EgoClearance * Scale;
            var flat = Vector3.ProjectOnPlane(point - ego, Vector3.up);
            if (flat.magnitude >= clear)
                return point;
            var right = Vector3.ProjectOnPlane(rot * Vector3.right, Vector3.up).normalized;
            var fwd = Vector3.ProjectOnPlane(rot * Vector3.forward, Vector3.up).normalized;
            float side = Vector3.Dot(flat, right) >= 0f ? 1f : -1f;
            var moved = ego + right * side * clear + fwd * Mathf.Clamp(Vector3.Dot(flat, fwd), -1f, 1f);
            return new Vector3(moved.x, point.y, moved.z);
        }
    }
}
