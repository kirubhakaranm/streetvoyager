using System;
using System.Collections.Generic;
using UnityEngine;
using StreetVoyager.Core;
using StreetVoyager.Views;

namespace StreetVoyager.Playback
{
    /// <summary>Edits made in the car editor, all from the current frame on: move, turn, speed, duplicate, add, delete and reset.</summary>
    public partial class TrackPlayer
    {
        // ---------------------------------------------------------------- edits (all at the current frame)

        public Car FindCar(Transform t)
        {
            for (; t != null; t = t.parent)
                foreach (var car in _cars)
                    if (car.Target == t)
                        return car;
            return null;
        }

        // Re-anchor the rest of the car's path so that, from now on, it starts at this pose (local to this object).
        public void Reanchor(Car car, Vector3 localPos, Quaternion localRot)
        {
            var seg = Current(car, _frame);
            float s = DistanceNow(car, seg, _frame);
            BasePose(car, seg, _frame, s, out var bp, out var br);
            var q = localRot * Quaternion.Inverse(br);
            AddSegment(car, new Segment
            {
                StartFrame = _frame, Recorded = seg.Recorded, Rotation = q, Offset = localPos - q * bp, StartDistance = s, Speed = seg.Speed,
            });
        }

        // mph: a fixed speed along the path (0 parks, negative reverses); null returns to the recorded timing.
        public void SetSpeedMph(Car car, float? mph)
        {
            var seg = Current(car, _frame);
            float s = DistanceNow(car, seg, _frame);
            if (mph == null && car.IsAdded)
                mph = 0f;  // added cars have no recorded motion: "Recorded" parks them
            if (mph == null)
            {
                // recorded timing from the recorded state at this frame, re-anchored at the current pose
                Evaluate(car, _frame, out var p, out var r);
                TrackPose(car.RecordedTrack, _frame, out var bp, out var br);
                var q = r * Quaternion.Inverse(br);
                AddSegment(car, new Segment { StartFrame = _frame, Recorded = true, Rotation = q, Offset = p - q * bp });
            }
            else
            {
                AddSegment(car, new Segment
                {
                    StartFrame = _frame, Recorded = false, Rotation = seg.Rotation, Offset = seg.Offset, StartDistance = s,
                    Speed = mph.Value * MetresPerSecondPerMph,
                });
            }
        }

        // Current fixed speed in mph, or null while the car follows its recorded timing.
        public float? SpeedMph(Car car)
        {
            var seg = Current(car, _frame);
            return seg.Recorded ? (float?)null : seg.Speed / MetresPerSecondPerMph;
        }

        // Recorded speed around the current frame (for display and as the start of the speed ladder).
        public float RecordedSpeedMph(Car car)
        {
            if (car.IsAdded)
                return 0f;
            float ds = DistanceAtFrame(car, _frame + 1f) - DistanceAtFrame(car, _frame - 1f);
            return ds * 0.5f * _data.fps / MetresPerSecondPerMph;
        }

        public Car Duplicate(Car car, Vector3 localOffset)
        {
            if (car.IsEgo)
                return null;   // one recording car only
            var go = Instantiate(car.Target.gameObject, car.Target.parent);
            go.name = $"{car.Name}_copy{++_copyCount}";
            var copy = new Car
            {
                Name = go.name, Target = go.transform, RecordedTrack = car.RecordedTrack, PathDistance = car.PathDistance, IsCopy = true,
                SpawnPos = car.SpawnPos, SpawnRot = car.SpawnRot,
                OnRoad = car.OnRoad, RoadStart = car.RoadStart, RoadDirection = car.RoadDirection, RoadHeight = car.RoadHeight, RoadSide = car.RoadSide,
            };
            if (car.Segments.Count == 0)
            {
                var initial = Current(car, float.NegativeInfinity);
                initial.Offset += localOffset;
                copy.Segments.Add(initial);
            }
            foreach (var seg in car.Segments)
            {
                var s = seg;
                s.Offset += localOffset;
                copy.Segments.Add(s);
            }
            _cars.Add(copy);
            return copy;
        }

        // Add a new car that looks like `template`, parked at this pose (local) for the whole clip until given a speed.
        public Car Spawn(Car template, Vector3 localPos, Quaternion localRot)
        {
            var go = Instantiate(template.Target.gameObject, template.Target.parent);
            go.name = $"{template.Name}_added{++_copyCount}";
            go.SetActive(true);
            var car = new Car { Name = go.name, Target = go.transform, IsCopy = true, SpawnPos = localPos, SpawnRot = localRot };
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            _cars.Add(car);
            return car;
        }

        /// <summary>
        /// Adds the recording car as a car on its recorded path (`target` is its body, placed at the rear axle on
        /// the ground), so it is selected, moved and reset like the others. Call once the player is ready.
        /// </summary>
        public Car AddEgo(Transform target, int[] frames, float[] pos, float[] rot)
        {
            if (Ego != null || frames == null || frames.Length == 0)
                return Ego;
            var track = new Track { name = target.name, cls = "ego", frames = frames, pos = pos, rot = rot };
            Ego = new Car { Name = target.name, Target = target, RecordedTrack = track, PathDistance = PathLengths(track), IsEgo = true };
            _cars.Add(Ego);
            return Ego;
        }

        /// <summary>Hides a car for the rest of the session (Reset brings it back). The recording car stays.</summary>
        public void Delete(Car car)
        {
            if (!car.IsEgo)
                car.Deleted = true;
        }

        public void ResetCar(Car car)
        {
            car.Segments.Clear();
            car.Deleted = false;
            car.Held = false;
        }

        public void ResetAll()
        {
            for (int i = _cars.Count - 1; i >= 0; i--)
            {
                if (_cars[i].IsCopy)
                {
                    Destroy(_cars[i].Target.gameObject);
                    _cars.RemoveAt(i);
                }
                else
                    ResetCar(_cars[i]);
            }
        }
    }
}
