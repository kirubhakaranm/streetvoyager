using System;
using System.Collections.Generic;
using UnityEngine;
using StreetVoyager.Core;
using StreetVoyager.Views;

namespace StreetVoyager.Playback
{
    /// <summary>Where a car is at a frame: its recorded track, or a fixed speed along its path, mapped through the segment edits.</summary>
    public partial class TrackPlayer
    {
        // ---------------------------------------------------------------- evaluation

        // Pose at a frame (local to this object). False when the car is not on screen at that frame.
        public bool Evaluate(Car car, float f, out Vector3 pos, out Quaternion rot)
        {
            var seg = Current(car, f);
            bool visible = true;
            if (seg.Recorded && car.RecordedTrack != null)
            {
                var fr = car.RecordedTrack.frames;
                visible = f >= fr[0] && f <= fr[fr.Length - 1];
            }
            BasePose(car, seg, f, DistanceNow(car, seg, f), out var bp, out var br);
            pos = seg.Rotation * bp + seg.Offset;
            rot = seg.Rotation * br;
            return visible;
        }

        void AddSegment(Car car, Segment seg)
        {
            // a new edit replaces anything that was edited later in time (e.g. after rewinding)
            car.Segments.RemoveAll(s => s.StartFrame >= seg.StartFrame);
            car.Segments.Add(seg);
        }

        static Segment Current(Car car, float f)
        {
            // before any edit: recorded cars follow their recording, added cars are parked at their start
            var current = new Segment { StartFrame = float.NegativeInfinity, Recorded = car.RecordedTrack != null, Rotation = Quaternion.identity };
            foreach (var seg in car.Segments)
                if (seg.StartFrame <= f)
                    current = seg;
            return current;
        }

        float DistanceNow(Car car, Segment seg, float f)
        {
            if (seg.Recorded)
                return DistanceAtFrame(car, f);
            if (float.IsNegativeInfinity(seg.StartFrame))
                return seg.StartDistance;   // initial parked state of an added car
            return seg.StartDistance + seg.Speed * (f - seg.StartFrame) / _data.fps;
        }

        void BasePose(Car car, Segment seg, float f, float s, out Vector3 pos, out Quaternion rot)
        {
            if (seg.Recorded)
                TrackPose(car.RecordedTrack, f, out pos, out rot);
            else
                PathPose(car, s, out pos, out rot);
        }

        // Recorded pose, interpolated between samples and clamped to the track's frame range.
        static void TrackPose(Track t, float f, out Vector3 pos, out Quaternion rot)
        {
            int[] fr = t.frames;
            f = Mathf.Clamp(f, fr[0], fr[fr.Length - 1]);
            int k = 0;
            while (k < fr.Length - 2 && fr[k + 1] <= f)
                k++;
            int k1 = Mathf.Min(k + 1, fr.Length - 1);
            float a = k1 == k ? 0f : Mathf.Clamp01((f - fr[k]) / (fr[k1] - fr[k]));
            pos = Vector3.Lerp(Pos(t, k), Pos(t, k1), a);
            rot = Quaternion.Slerp(Rot(t, k), Rot(t, k1), a);
        }

        // Pose at a distance along the recorded path; beyond either end the car continues straight.
        void PathPose(Car car, float s, out Vector3 pos, out Quaternion rot)
        {
            if (car.OnRoad && HasRoad)
            {
                // along the road, starting over at the other end (a loop)
                float r = Mathf.Repeat(car.RoadStart + car.RoadDirection * s, RoadLength);
                pos = RoadPoint(r) + Vector3.up * car.RoadHeight + Vector3.Cross(Vector3.up, RoadTangent(r)) * car.RoadSide;
                // nose up or down with the road's slope, so on a hill it sits on the road, not level above it
                var slope = RoadPoint(r + 2.5f) - RoadPoint(r - 2.5f);
                var flat = RoadTangent(r);
                float rise = slope.sqrMagnitude > 1e-6f ? Mathf.Clamp(slope.y / Mathf.Max(0.1f, new Vector2(slope.x, slope.z).magnitude), -0.3f, 0.3f) : 0f;
                rot = Quaternion.LookRotation((flat + Vector3.up * rise).normalized * car.RoadDirection, Vector3.up);
                return;
            }
            if (car.RecordedTrack == null)
            {
                // added car: straight line along its starting heading
                rot = car.SpawnRot;
                pos = car.SpawnPos + rot * Vector3.forward * s;
                return;
            }
            var t = car.RecordedTrack;
            float[] d = car.PathDistance;
            int n = d.Length;
            if (s <= 0f || n == 1)
            {
                rot = Rot(t, 0);
                pos = Pos(t, 0) + rot * Vector3.forward * s;
                return;
            }
            if (s >= d[n - 1])
            {
                rot = Rot(t, n - 1);
                pos = Pos(t, n - 1) + rot * Vector3.forward * (s - d[n - 1]);
                return;
            }
            int k = 0;
            while (k < n - 2 && d[k + 1] <= s)
                k++;
            float len = d[k + 1] - d[k];
            float a = len > 1e-4f ? (s - d[k]) / len : 0f;
            pos = Vector3.Lerp(Pos(t, k), Pos(t, k + 1), a);
            rot = Quaternion.Slerp(Rot(t, k), Rot(t, k + 1), a);
        }

        // Distance along the recorded path reached at a frame (recorded timing), clamped to the track.
        static float DistanceAtFrame(Car car, float f)
        {
            int[] fr = car.RecordedTrack.frames;
            f = Mathf.Clamp(f, fr[0], fr[fr.Length - 1]);
            int k = 0;
            while (k < fr.Length - 2 && fr[k + 1] <= f)
                k++;
            int k1 = Mathf.Min(k + 1, fr.Length - 1);
            float a = k1 == k ? 0f : Mathf.Clamp01((f - fr[k]) / (fr[k1] - fr[k]));
            return Mathf.Lerp(car.PathDistance[k], car.PathDistance[k1], a);
        }

        static float[] PathLengths(Track t)
        {
            int n = t.frames.Length;
            var d = new float[n];
            for (int i = 1; i < n; i++)
                d[i] = d[i - 1] + Vector3.Distance(Pos(t, i - 1), Pos(t, i));
            return d;
        }

        static Vector3 Pos(Track t, int i) => new Vector3(t.pos[3 * i], t.pos[3 * i + 1], t.pos[3 * i + 2]);
        static Quaternion Rot(Track t, int i) => new Quaternion(t.rot[4 * i], t.rot[4 * i + 1], t.rot[4 * i + 2], t.rot[4 * i + 3]);
    }
}
