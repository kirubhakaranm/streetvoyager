using System;
using UnityEngine;
using StreetVoyager.Vehicle;

namespace StreetVoyager.Views
{
    /// <summary>
    /// The recording car's drive, read from the scene's ego.json: its pose at any traffic frame, relative to the
    /// StreetScene object like the other cars. When a user drives the car themselves (EgoDrive), their path is
    /// used instead. Without ego.json the path is empty and every pose is the scene origin.
    /// </summary>
    public class EgoPath
    {
        /// <summary>The ego.json file (the field names are its keys).</summary>
        [Serializable]
        public class EgoFile
        {
            public float fps;
            public int[] frames;
            public float[] pos;   // x, y, z per frame (Unity, relative to the StreetScene object)
            public float[] rot;   // x, y, z, w per frame
        }

        readonly EgoFile _file;
        readonly EgoDrive _drive;

        public EgoPath(TextAsset json, EgoDrive drive)
        {
            _file = json != null ? JsonUtility.FromJson<EgoFile>(json.text) : null;
            _drive = drive;
        }

        /// <summary>The file as read; null without ego.json.</summary>
        public EgoFile File => _file;

        public bool HasPath => _file != null && _file.frames != null && _file.frames.Length > 0;
        public int PointCount => HasPath ? _file.frames.Length : 0;

        /// <summary>The recorded drive's point `i` (scene-local).</summary>
        public Vector3 Point(int i) => new Vector3(_file.pos[3 * i], _file.pos[3 * i + 1], _file.pos[3 * i + 2]);

        Quaternion Rotation(int i) => new Quaternion(_file.rot[4 * i], _file.rot[4 * i + 1], _file.rot[4 * i + 2], _file.rot[4 * i + 3]);

        /// <summary>The pose at a traffic frame (scene-local), interpolated and clamped to the recording.</summary>
        public void PoseAt(float frame, out Vector3 pos, out Quaternion rot)
        {
            if (_drive != null && _drive.TryPose(frame, out pos, out rot))
                return;
            if (!HasPath)
            {
                pos = Vector3.zero;
                rot = Quaternion.identity;
                return;
            }
            int[] frames = _file.frames;
            frame = Mathf.Clamp(frame, frames[0], frames[frames.Length - 1]);
            int k = 0;
            while (k < frames.Length - 2 && frames[k + 1] <= frame)
                k++;
            int k1 = Mathf.Min(k + 1, frames.Length - 1);
            float a = k1 == k ? 0f : Mathf.Clamp01((frame - frames[k]) / (frames[k1] - frames[k]));
            pos = Vector3.Lerp(Point(k), Point(k1), a);
            rot = Quaternion.Slerp(Rotation(k), Rotation(k1), a);
        }

        /// <summary>The recorded drive's point closest to a scene-local point (horizontally).</summary>
        public Vector3 NearestPoint(Vector3 local)
        {
            if (!HasPath)
                return local;
            float best = float.MaxValue;
            var near = local;
            for (int i = 0; i < _file.frames.Length; i++)
            {
                var p = Point(i);
                float d = (p.x - local.x) * (p.x - local.x) + (p.z - local.z) * (p.z - local.z);
                if (d < best)
                {
                    best = d;
                    near = p;
                }
            }
            return near;
        }
    }
}
