using System;
using UnityEngine;
using StreetVoyager.Core;

namespace StreetVoyager.Capture
{
    /// <summary>
    /// A surround-view camera rig on the recording car, as a self-driving dataset defines it: one entry per camera
    /// with its mounting (camera-to-ego translation and rotation) and its lens (pinhole intrinsics in pixels).
    /// Presets live in Resources/StreetVoyager/Rigs/*.json, in the dataset's own convention (nuScenes ego frame:
    /// origin at the rear axle on the ground, x forward, y left, z up; camera axes x right, y down, z forward), so a
    /// capture can export the calibration exactly as the dataset would. The default, nuscenes_6cam, is the real
    /// calibration of the car that recorded the parking scene (nuScenes scene-0916, vehicle n015). Also: waymo_5cam
    /// (approximate published Waymo layout) and tesla_8cam (approximate public Tesla layout); which one is used is a
    /// setting (UserSettings.Rig, "auto" = the scene's dataset).
    /// This class converts to Unity: poses relative to the ego car (x right, y up, z forward) and a projection
    /// matrix that reproduces the intrinsics (including an off-centre principal point).
    /// </summary>
    [Serializable]
    public class CameraRig
    {
        [Serializable]
        public class Cam
        {
            public string name;
            public float[] translation;   // metres, ego frame (x forward, y left, z up)
            public float[] rotation;      // camera -> ego, (w, x, y, z)
            public float fx, fy, cx, cy;  // pixels
            public int width, height;
        }

        public string name;
        public string source;
        public string frame;
        public int columns;        // how the car display and the viewer lay the cameras out (rows of this many)
        public string[] layout;    // camera names in display order ("" = an empty slot)
        public Cam[] cameras;

        public const string DefaultPreset = "nuscenes_6cam";

        // The preset in use: the chosen one (UserSettings.Rig), or for "auto" the rig of the dataset the
        // scene comes from (Waymo scenes: Waymo's 5 cameras; nuScenes scenes: nuScenes' 6).
        public static string ActivePreset
        {
            get
            {
                string p = UserSettings.Rig;
                if (p != "auto" && Resources.Load<TextAsset>("StreetVoyager/Rigs/" + p) != null)
                    return p;
                string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.ToLowerInvariant();
                return scene.Contains("waymo") ? "waymo_5cam" : DefaultPreset;
            }
        }

        public static void Select(string preset)
        {
            UserSettings.Rig = preset;
            Changed?.Invoke();
        }

        // Display order: the layout's cameras (index into cameras, -1 = empty slot), else the file order.
        public int[] DisplayOrder(out int cols)
        {
            if (layout != null && layout.Length > 0)
            {
                cols = columns > 0 ? columns : Mathf.CeilToInt(layout.Length / 2f);
                var order = new int[layout.Length];
                for (int i = 0; i < layout.Length; i++)
                    order[i] = string.IsNullOrEmpty(layout[i]) ? -1 : Array.FindIndex(cameras, c => c.name == layout[i]);
                return order;
            }
            cols = Mathf.CeilToInt(cameras.Length / 2f);
            var all = new int[cameras.Length];
            for (int i = 0; i < all.Length; i++)
                all[i] = i;
            return all;
        }

        // The rig in use: an adjusted copy (saved per machine) if there is one, else the preset.
        public static CameraRig Load(string preset = null)
        {
            preset = preset ?? ActivePreset;
            string saved = OverridePath(preset);
            if (System.IO.File.Exists(saved))
            {
                var edited = JsonUtility.FromJson<CameraRig>(System.IO.File.ReadAllText(saved));
                if (edited != null && edited.cameras != null && edited.cameras.Length > 0)
                {
                    if (edited.layout == null || edited.layout.Length == 0)
                    {
                        var preset0 = LoadPreset(preset);   // saved before rigs had a layout
                        if (preset0 != null)
                        {
                            edited.layout = preset0.layout;
                            edited.columns = preset0.columns;
                        }
                    }
                    return edited;
                }
            }
            return LoadPreset(preset);
        }

        public static CameraRig LoadPreset(string preset = null)
        {
            preset = preset ?? ActivePreset;
            var text = Resources.Load<TextAsset>("StreetVoyager/Rigs/" + preset);
            if (text == null)
                return null;
            var rig = JsonUtility.FromJson<CameraRig>(text.text);
            return rig != null && rig.cameras != null && rig.cameras.Length > 0 ? rig : null;
        }

        static string OverridePath(string preset) => System.IO.Path.Combine(Application.persistentDataPath, $"rig_{preset}.json");

        // Raised when the rig is edited, so the capture and its view cones pick it up.
        public static event Action Changed;

        public void Save(string preset = null)
        {
            System.IO.File.WriteAllText(OverridePath(preset ?? ActivePreset), JsonUtility.ToJson(this, true));
            Changed?.Invoke();
        }

        public static void ResetToPreset(string preset = null)
        {
            string saved = OverridePath(preset ?? ActivePreset);
            if (System.IO.File.Exists(saved))
                System.IO.File.Delete(saved);
            Changed?.Invoke();
        }

        // ---------------------------------------------------------------- editing

        // move a camera in the ego frame (metres: forward, left, up)
        public static void Move(Cam c, Vector3 delta)
        {
            c.translation[0] += delta.x;
            c.translation[1] += delta.y;
            c.translation[2] += delta.z;
        }

        // turn a camera: yaw about the car's up axis, pitch about the camera's own horizontal axis (degrees)
        public static void Turn(Cam c, float yaw, float pitch)
        {
            LocalPose(c, out _, out var rot);
            rot = Quaternion.AngleAxis(yaw, Vector3.up) * rot * Quaternion.AngleAxis(-pitch, Vector3.right);
            SetLocalRotation(c, rot);
        }

        // widen / narrow the vertical field of view (degrees), keeping square pixels and the principal point
        public static void Zoom(Cam c, float fovDelta)
        {
            float fov = Mathf.Clamp(VerticalFov(c) + fovDelta, 10f, 150f);
            float f = c.height * 0.5f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            c.fx = c.fy = f;
        }

        public static float Yaw(Cam c)
        {
            LocalPose(c, out _, out var rot);
            var f = rot * Vector3.forward;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        public static float Pitch(Cam c)
        {
            LocalPose(c, out _, out var rot);
            return Mathf.Asin(Mathf.Clamp((rot * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        // Unity ego-local rotation of a camera -> the dataset's camera-to-ego quaternion (w, x, y, z)
        static void SetLocalRotation(Cam c, Quaternion rot)
        {
            Vector3 UnityToEgo(Vector3 u) => new Vector3(u.z, -u.x, u.y);
            // camera axes in the ego frame: x right, y down, z forward (the columns of the camera-to-ego rotation)
            Vector3 x = UnityToEgo(rot * Vector3.right), y = UnityToEgo(rot * Vector3.down), z = UnityToEgo(rot * Vector3.forward);
            var q = MatrixToQuaternion(x, y, z);
            c.rotation = new[] { q.x, q.y, q.z, q.w };   // MatrixToQuaternion returns (w, x, y, z) in x..w order
        }

        // ego frame (x forward, y left, z up) -> Unity ego-local (x right, y up, z forward)
        public static Vector3 EgoToUnity(Vector3 v) => new Vector3(-v.y, v.z, v.x);

        // Unity world (x right, y up, z forward, left-handed) -> dataset global frame (x forward, y left, z up)
        public static Vector3 UnityToGlobal(Vector3 u) => new Vector3(u.z, -u.x, u.y);

        // the same change of axes for a rotation (R_global = C R_unity C^T); returned as (w, x, y, z)
        public static Vector4 UnityToGlobal(Quaternion q)
        {
            Vector3 x = q * Vector3.right, y = q * Vector3.up, z = q * Vector3.forward;
            // columns of the global rotation: images of the global axes (x forward = unity z, y left = -unity x, z up = unity y)
            Vector3 c0 = UnityToGlobal(z), c1 = UnityToGlobal(-x), c2 = UnityToGlobal(y);
            return MatrixToQuaternion(c0, c1, c2);
        }

        // Pose of a camera relative to the ego car, in Unity axes (camera looking along +z, y up).
        public static void LocalPose(Cam c, out Vector3 pos, out Quaternion rot)
        {
            pos = EgoToUnity(new Vector3(c.translation[0], c.translation[1], c.translation[2]));
            var q = new Quaternion(c.rotation[1], c.rotation[2], c.rotation[3], c.rotation[0]);   // (x, y, z, w)
            // this quaternion is a right-handed rotation; apply it as a matrix to the camera's own axes
            Vector3 fwd = Rotate(q, new Vector3(0f, 0f, 1f)), up = Rotate(q, new Vector3(0f, -1f, 0f));
            rot = Quaternion.LookRotation(EgoToUnity(fwd), EgoToUnity(up));
        }

        // Vertical field of view (degrees), for display.
        public static float VerticalFov(Cam c) => 2f * Mathf.Atan(c.height * 0.5f / c.fy) * Mathf.Rad2Deg;

        // A projection matrix with exactly these intrinsics (image y down, principal point anywhere).
        public static Matrix4x4 Projection(Cam c, float near, float far)
        {
            float left = -c.cx * near / c.fx, right = (c.width - c.cx) * near / c.fx;
            float top = c.cy * near / c.fy, bottom = -(c.height - c.cy) * near / c.fy;
            return Matrix4x4.Frustum(left, right, bottom, top, near, far);
        }

        // rotate v by the unit quaternion q, using the right-handed (matrix) convention of the dataset
        static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            float w = q.w, x = q.x, y = q.y, z = q.z;
            return new Vector3(
                (1 - 2 * (y * y + z * z)) * v.x + 2 * (x * y - w * z) * v.y + 2 * (x * z + w * y) * v.z,
                2 * (x * y + w * z) * v.x + (1 - 2 * (x * x + z * z)) * v.y + 2 * (y * z - w * x) * v.z,
                2 * (x * z - w * y) * v.x + 2 * (y * z + w * x) * v.y + (1 - 2 * (x * x + y * y)) * v.z);
        }

        // rotation matrix given by its columns -> quaternion (w, x, y, z)
        static Vector4 MatrixToQuaternion(Vector3 c0, Vector3 c1, Vector3 c2)
        {
            float m00 = c0.x, m10 = c0.y, m20 = c0.z, m01 = c1.x, m11 = c1.y, m21 = c1.z, m02 = c2.x, m12 = c2.y, m22 = c2.z;
            float tr = m00 + m11 + m22, w, x, y, z;
            if (tr > 0f)
            {
                float s = Mathf.Sqrt(tr + 1f) * 2f;
                w = 0.25f * s; x = (m21 - m12) / s; y = (m02 - m20) / s; z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = Mathf.Sqrt(1f + m00 - m11 - m22) * 2f;
                w = (m21 - m12) / s; x = 0.25f * s; y = (m01 + m10) / s; z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = Mathf.Sqrt(1f + m11 - m00 - m22) * 2f;
                w = (m02 - m20) / s; x = (m01 + m10) / s; y = 0.25f * s; z = (m12 + m21) / s;
            }
            else
            {
                float s = Mathf.Sqrt(1f + m22 - m00 - m11) * 2f;
                w = (m10 - m01) / s; x = (m02 + m20) / s; y = (m12 + m21) / s; z = 0.25f * s;
            }
            return new Vector4(w, x, y, z);
        }
    }
}
