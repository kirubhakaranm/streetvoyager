using System;
using System.Collections.Generic;
using UnityEngine;
using StreetVoyager.Core;
using StreetVoyager.Views;

namespace StreetVoyager.Playback
{
    /// <summary>
    /// Plays back actor motion from the scene's tracks.json (written by the exporters and `streetvoyager ingest`) and applies edits made at runtime
    /// (by CarEditor): moving/rotating a car re-anchors the rest of its path at the new pose and heading,
    /// and a car can follow its recorded timing or drive along its path at a fixed speed (0 = parked, &lt; 0 = reverse).
    /// Every edit takes effect from the frame it was made, so rewind / replay show the original motion before it.
    /// Setup (done by the scene importer): an empty "StreetScene" GameObject with one child per object, named like
    /// its id in scene.json / tracks.json ("car_01", ...), each with a GaussianSplatRenderer. Children marked as
    /// SplatObject (role Object) without a track become static objects that can still be edited.
    /// tracks.json is optional: without it the clock runs over `defaultDurationSeconds`.
    /// </summary>
    public partial class TrackPlayer : MonoBehaviour
    {
        [Serializable]
        public class Track
        {
            public string name;
            public string cls;
            public int[] frames;
            public float[] pos;  // x, y, z per frame (Unity coordinates, relative to this object)
            public float[] rot;  // x, y, z, w per frame
        }

        [Serializable]
        public class TrackFile
        {
            public float fps;
            public int first_frame;
            public int last_frame;
            public Track[] objects;
        }

        // One continuous piece of a car's motion, valid from startFrame until the next segment starts.
        // The path pose is mapped through (q, t) so edits can move and turn the whole rest of the path.
        internal struct Segment
        {
            public float StartFrame;
            public bool Recorded;      // true: recorded timing; false: fixed speed along the path
            public Quaternion Rotation;
            public Vector3 Offset;
            public float StartDistance;           // distance along the path at startFrame (fixed speed only)
            public float Speed;        // metres per second along the path; 0 parked, < 0 reverse
        }

        public class Car
        {
            public string Name;
            public Transform Target;
            public bool Deleted;
            public bool Held;          // being dragged by the editor: the player leaves the transform alone
            public bool IsCopy;        // duplicated or added at runtime (removed by ResetAll)
            public bool IsEgo;         // the recording car: can be moved and turned, never deleted or copied
            internal Track RecordedTrack;      // null for cars added at runtime: their path is a straight line
            internal float[] PathDistance;     // cumulative path length at each track sample
            internal Vector3 SpawnPos; // added cars: where the straight path starts (local)
            internal Quaternion SpawnRot = Quaternion.identity;
            internal List<Segment> Segments = new List<Segment>();
            // added cars dropped on the road (SnapToRoad): they drive along it instead of straight ahead, looping
            internal bool OnRoad;
            internal float RoadStart, RoadDirection = 1f, RoadHeight, RoadSide;   // roadSide: metres right of the road line (its own lane)
            public bool IsAdded => RecordedTrack == null;
        }

        public const float MetresPerSecondPerMph = 0.44704f;

        [Tooltip("Optional. Without tracks every object is static.")]
        [SerializeField] private TextAsset _tracksJson;
        [Tooltip("Clip length used when there is no tracks.json")]
        [SerializeField] private float _defaultDurationSeconds = 20f;
        [SerializeField] private float _speed = 1f;
        [SerializeField] private bool _loop = true;
        [Tooltip("Objects left out of the scene (e.g. badly reconstructed): never shown, played or editable")]
        [SerializeField] private string[] _hide = new string[0];
        [Tooltip("Current frame; drag in Play mode to scrub")]
        [SerializeField] private float _frame;

        [Header("Time control (driven by TimeControls.cs or the Inspector)")]
        [Tooltip("Freeze the traffic. A playback rate other than 1 (rewind / fast-forward) still moves time while paused.")]
        [SerializeField] private bool _paused;
        [Tooltip("1 = normal, negative = backwards, e.g. -2 rewinds at double speed")]
        [SerializeField] private float _playbackRate = 1f;

        public TextAsset TracksJson { get => _tracksJson; set => _tracksJson = value; }
        public string[] Hide { get => _hide; set => _hide = value; }
        public float Frame { get => _frame; set => _frame = value; }
        public bool Paused { get => _paused; set => _paused = value; }
        public float PlaybackRate { get => _playbackRate; set => _playbackRate = value; }

        TrackFile _data;
        readonly List<Car> _cars = new List<Car>();
        int _copyCount;

        public bool IsReady => _data != null;
        public IReadOnlyList<Car> Cars => _cars;
        /// <summary>The recording car, once added with AddEgo; null without ego.json.</summary>
        public Car Ego { get; private set; }
        public float FirstFrame => _data != null ? _data.first_frame : 0f;
        public float LastFrame => _data != null ? _data.last_frame : 0f;
        public float Fps => _data != null ? _data.fps : 10f;

        public void Restart()
        {
            if (_data != null)
                _frame = _data.first_frame;
        }

        void Start()
        {
            var data = _tracksJson != null ? JsonUtility.FromJson<TrackFile>(_tracksJson.text) : null;
            if (_tracksJson != null && (data == null || data.objects == null))
                Debug.LogWarning($"TrackPlayer: {_tracksJson.name} has no tracks; all objects are static.", this);
            if (data == null || data.objects == null)
            {
                data = new TrackFile { fps = 10f, objects = new Track[0] };
                data.last_frame = Mathf.Max(1, Mathf.RoundToInt(_defaultDurationSeconds * data.fps));
            }
            if (data.fps <= 0f)
                data.fps = 10f;
            foreach (var hiddenName in _hide)
            {
                var hidden = transform.Find(hiddenName);
                if (hidden != null)
                    hidden.gameObject.SetActive(false);
            }
            foreach (var track in data.objects)
            {
                if (track.frames == null || track.frames.Length == 0 || Array.IndexOf(_hide, track.name) >= 0)
                    continue;
                var target = transform.Find(track.name);
                if (target == null)
                {
                    Debug.LogWarning($"TrackPlayer: no child named {track.name}");
                    continue;
                }
                _cars.Add(new Car { Name = track.name, Target = target, RecordedTrack = track, PathDistance = PathLengths(track) });
            }
            // objects without a track: parked where they were placed, editable like added cars
            foreach (var obj in GetComponentsInChildren<SplatObject>(true))
            {
                if (obj.ObjectRole != SplatObject.Role.Object || FindCar(obj.transform) != null || Array.IndexOf(_hide, obj.name) >= 0)
                    continue;
                var t = obj.transform;
                _cars.Add(new Car
                {
                    Name = obj.name, Target = t,
                    SpawnPos = transform.InverseTransformPoint(t.position),
                    SpawnRot = Quaternion.Inverse(transform.rotation) * t.rotation,
                });
            }
            _data = data;
            _frame = _data.first_frame;
            BuildRoad();
        }

        // ---------------------------------------------------------------- the road (the recorded drive)

        List<Vector3> _road;   // local to this object, points at least 0.3 m apart
        float[] _roadDist;
        float RoadLength => _roadDist[_roadDist.Length - 1];
        public bool HasRoad => _road != null && _road.Count > 1;

        void BuildRoad()
        {
            var views = FindObjectOfType<ViewModeController>();
            if (views == null || views.EgoJson == null)
                return;
            var ego = JsonUtility.FromJson<EgoPath.EgoFile>(views.EgoJson.text);
            if (ego?.pos == null || ego.pos.Length < 6)
                return;
            _road = new List<Vector3>();
            for (int i = 0; i + 2 < ego.pos.Length; i += 3)
            {
                var p = transform.InverseTransformPoint(views.transform.TransformPoint(new Vector3(ego.pos[i], ego.pos[i + 1], ego.pos[i + 2])));
                if (_road.Count == 0 || (p - _road[_road.Count - 1]).sqrMagnitude > 0.09f)
                    _road.Add(p);
            }
            _roadDist = new float[_road.Count];
            for (int i = 1; i < _road.Count; i++)
                _roadDist[i] = _roadDist[i - 1] + Vector3.Distance(_road[i - 1], _road[i]);
            if (_road.Count < 2)
                _road = null;
        }

        Vector3 RoadPoint(float s)
        {
            s = Mathf.Clamp(s, 0f, RoadLength);
            int k = 0;
            while (k < _road.Count - 2 && _roadDist[k + 1] <= s)
                k++;
            float len = _roadDist[k + 1] - _roadDist[k];
            return Vector3.Lerp(_road[k], _road[k + 1], len > 1e-4f ? (s - _roadDist[k]) / len : 0f);
        }

        Vector3 RoadTangent(float s)
        {
            var d = RoadPoint(s + 1.5f) - RoadPoint(s - 1.5f);
            d.y = 0f;
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
        }

        // An added car dropped within maxDistance (metres, horizontally) of the road joins it: it is put on the
        // road, facing along it the way closer to how it was dropped, and from then on follows it (looping).
        public bool SnapToRoad(Car car, float maxDistance)
        {
            if (!HasRoad || !car.IsAdded)
                return false;
            var at = car.SpawnPos;
            float best = float.MaxValue, bestS = 0f;
            for (int k = 0; k + 1 < _road.Count; k++)
            {
                Vector3 a = _road[k], b = _road[k + 1];
                var ab = new Vector2(b.x - a.x, b.z - a.z);
                var ap = new Vector2(at.x - a.x, at.z - a.z);
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
                float d = (ap - ab * t).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    bestS = Mathf.Lerp(_roadDist[k], _roadDist[k + 1], t);
                }
            }
            if (best > maxDistance * maxDistance)
                return false;
            var tangent = RoadTangent(bestS);
            car.OnRoad = true;
            car.RoadStart = bestS;
            car.RoadDirection = Vector3.Dot(car.SpawnRot * Vector3.forward, tangent) >= 0f ? 1f : -1f;
            car.RoadHeight = car.SpawnPos.y - RoadPoint(bestS).y;   // the car's centre above the road line
            var side = at - RoadPoint(bestS);
            car.RoadSide = Mathf.Clamp(Vector3.Dot(side, Vector3.Cross(Vector3.up, RoadTangent(bestS))), -maxDistance, maxDistance);   // stays in the lane it was dropped in
            PathPose(car, 0f, out car.SpawnPos, out car.SpawnRot);
            car.Target.localPosition = car.SpawnPos;
            car.Target.localRotation = car.SpawnRot;
            return true;
        }

        void Update()
        {
            if (_data == null)
                return;
            // paused at normal rate = frozen; rewinding / fast-forwarding moves time even while paused
            float rate = _paused && Mathf.Approximately(_playbackRate, 1f) ? 0f : _playbackRate;
            _frame += Time.deltaTime * _speed * rate * _data.fps;
            if (_frame > _data.last_frame)
                _frame = _loop && rate > 0f && !_paused ? _data.first_frame : _data.last_frame;
            if (_frame < _data.first_frame)
                _frame = _data.first_frame;  // rewinding stops at the start

            foreach (var car in _cars)
            {
                if (car.Held)
                    continue;
                bool onScreen = Evaluate(car, _frame, out var p, out var r);
                bool visible = !car.Deleted && onScreen;
                if (car.Target.gameObject.activeSelf != visible)
                    car.Target.gameObject.SetActive(visible);
                if (visible)
                {
                    car.Target.localPosition = p;
                    car.Target.localRotation = r;
                }
            }
        }

        // for tests: the road's slope where an added car is (degrees, + = uphill in its direction)
        public string RoadSlopeForTest(Car car)
        {
            if (!car.OnRoad || !HasRoad)
                return "off road";
            float s = Mathf.Repeat(car.RoadStart, RoadLength);
            var d = RoadPoint(s + 2f) - RoadPoint(s - 2f);
            float pitch = Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg * car.RoadDirection;
            return $"road pitch {pitch:0.0} side {car.RoadSide:0.0}";
        }

    }
}
