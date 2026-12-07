using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;
using StreetVoyager.Core;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Views;

namespace StreetVoyager.Capture
{
    /// <summary>capture.json (docs/capture-format.md): each frame's recording-car pose, camera poses and intrinsics, and the boxes of the cars in view.</summary>
    public partial class RigCapture
    {
        // ---------------------------------------------------------------- capture.json (docs/capture-format.md)

        static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        static string V3(Vector3 v) => $"[{F(v.x)}, {F(v.y)}, {F(v.z)}]";
        static string V4(Vector4 q) => $"[{F(q.x)}, {F(q.y)}, {F(q.z)}, {F(q.w)}]";

        string FrameJson(int index, float frame, Vector3 egoPos, Quaternion egoRot, List<string> images)
        {
            var sb = new StringBuilder();
            sb.Append($"    {{\"index\": {index}, \"time_s\": {F((frame - _player.FirstFrame) / Mathf.Max(_player.Fps, 1f))}, \"scene_frame\": {F(frame)},\n");
            sb.Append($"     \"ego_pose\": {{\"translation\": {V3(CameraRig.UnityToGlobal(egoPos))}, \"rotation\": {V4(CameraRig.UnityToGlobal(egoRot))}}},\n");
            sb.Append($"     \"images\": {{{string.Join(", ", images)}}},\n");
            sb.Append("     \"objects\": [");
            bool first = true;
            foreach (var car in _player.Cars)
            {
                if (car.Deleted || car.Target == null || !car.Target.gameObject.activeInHierarchy)
                    continue;
                if (!Box(car.Target, out var centre, out var size))
                    continue;
                var mark = car.Target.GetComponent<SplatObject>();
                string cls = mark != null && !string.IsNullOrEmpty(mark.ObjectClass) ? mark.ObjectClass : "vehicle";
                sb.Append(first ? "\n" : ",\n");
                first = false;
                // nuScenes box: centre, size (width, length, height), rotation (w, x, y, z), all in the global frame
                sb.Append($"       {{\"track_id\": \"{car.Name}\", \"class\": \"{cls}\", \"added\": {(car.IsCopy ? "true" : "false")}, ");
                sb.Append($"\"translation\": {V3(CameraRig.UnityToGlobal(centre))}, \"size_wlh\": [{F(size.x)}, {F(size.z)}, {F(size.y)}], ");
                sb.Append($"\"rotation\": {V4(CameraRig.UnityToGlobal(car.Target.rotation))}}}");
            }
            sb.Append(first ? "]}" : "\n     ]}");
            return sb.ToString();
        }

        // the car's box in world space: its collider (fitted to the splats), else the splat bounds
        static bool Box(Transform t, out Vector3 centre, out Vector3 size)
        {
            var box = t.GetComponent<BoxCollider>();
            Vector3 c, s;
            if (box != null)
            {
                c = box.center;
                s = box.size;
            }
            else
            {
                var r = t.GetComponent<GaussianSplatting.Runtime.GaussianSplatRenderer>();
                if (r == null || r.asset == null)
                {
                    centre = size = default;
                    return false;
                }
                c = (r.asset.boundsMin + r.asset.boundsMax) * 0.5f;
                s = r.asset.boundsMax - r.asset.boundsMin;
            }
            centre = t.TransformPoint(c);
            size = Vector3.Scale(s, t.lossyScale);
            return true;
        }

        string CaptureJson(string scene, List<string> frames)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"format\": \"streetvoyager-capture\",\n  \"version\": 1,\n");
            sb.Append($"  \"scene\": \"{scene}\",\n  \"created\": \"{DateTime.Now:yyyy-MM-ddTHH:mm:ss}\",\n");
            sb.Append("  \"frame\": \"global: x forward, y left, z up (right-handed, metres), the scene's start pose; rotations (w, x, y, z)\",\n");
            sb.Append($"  \"rig\": {{\"name\": \"{_rig.name}\", \"source\": \"{_rig.source}\"}},\n");
            sb.Append("  \"sensors\": {\n");
            for (int i = 0; i < _rig.cameras.Length; i++)
            {
                var c = _rig.cameras[i];
                sb.Append($"    \"{c.name}\": {{\"translation\": [{F(c.translation[0])}, {F(c.translation[1])}, {F(c.translation[2])}], ");
                sb.Append($"\"rotation\": [{F(c.rotation[0])}, {F(c.rotation[1])}, {F(c.rotation[2])}, {F(c.rotation[3])}], ");
                sb.Append($"\"camera_intrinsic\": [[{F(c.fx)}, 0, {F(c.cx)}], [0, {F(c.fy)}, {F(c.cy)}], [0, 0, 1]], \"width\": {c.width}, \"height\": {c.height}}}");
                sb.Append(i + 1 < _rig.cameras.Length ? ",\n" : "\n");
            }
            sb.Append("  },\n  \"frames\": [\n");
            sb.Append(string.Join(",\n", frames));
            sb.Append("\n  ]\n}\n");
            return sb.ToString();
        }
    }
}
