using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GaussianSplatting.Runtime;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using StreetVoyager.Capture;
using StreetVoyager.Core;
using StreetVoyager.Editing;
using StreetVoyager.Editor;
using StreetVoyager.Menus;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.Presentation;
using StreetVoyager.Vehicle;
using StreetVoyager.Views;

namespace StreetVoyager.Editor.Dev
{
    /// <summary>Diagnostics for tests: frame-rate statistics, a height crop of the splats, and window checks.</summary>
    public static partial class EditorBridge
    {
        // One box cutout around everything below the height: the splats above are skipped when drawing (they are
        // still sorted), the same saving a per-camera height cut would give.
        static string Crop(string arg)
        {
            const string name = "Bridge crop";
            var old = GameObject.Find(name);
            if (old != null)
                UnityEngine.Object.Destroy(old);
            bool off = arg.Trim().Equals("off", StringComparison.OrdinalIgnoreCase);
            GaussianCutout box = null;
            if (!off)
            {
                float top = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
                const float bottom = -100f, half = 1000f;
                box = new GameObject(name).AddComponent<GaussianCutout>();
                box.m_Type = GaussianCutout.Type.Box;
                box.transform.position = new Vector3(0f, (top + bottom) * 0.5f, 0f);
                box.transform.localScale = new Vector3(half, (top - bottom) * 0.5f, half);
            }
            int n = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<GaussianSplatRenderer>())
                if (r.GetComponent<SplatObject>()?.ObjectRole == SplatObject.Role.Background)
                {
                    r.m_Cutouts = box != null ? new[] { box } : null;
                    n++;
                }
            return off ? $"crop off ({n} background renderers)" : $"background splats above y = {arg} hidden ({n} renderers)";
        }

        static string Stats()
        {
            var sb = new StringBuilder();
            if (s_frames.Count > 1)
            {
                double sum = 0, worst = 0;
                int slow = 0;
                foreach (var f in s_frames)
                {
                    sum += f.dt;
                    worst = Math.Max(worst, f.dt);
                    if (f.dt > 1.0 / 60.0)
                        slow++;
                }
                sb.Append($"last {sum:0.0} s: {s_frames.Count / sum:0.0} fps avg, worst frame {worst * 1000:0} ms, " +
                          $"{100.0 * slow / s_frames.Count:0}% of frames slower than 60 fps. ");
            }
            else
                sb.Append("not playing (no frame data). ");
            var views = UnityEngine.Object.FindObjectOfType<ViewModeController>();
            if (views != null)
                sb.Append($"View mode: {views.CurrentMode}{(views.CurrentMode == ViewModeController.Mode.Walk || views.CurrentMode == ViewModeController.Mode.Tabletop ? "" : " (stick movement off; bird's-eye camera may render too)")}. ");
            sb.Append($"XR device active: {UnityEngine.XR.XRSettings.isDeviceActive} ({UnityEngine.XR.XRSettings.loadedDeviceName}), " +
                      $"refresh {UnityEngine.XR.XRDevice.refreshRate:0} Hz, eye image {UnityEngine.XR.XRSettings.eyeTextureWidth}x{UnityEngine.XR.XRSettings.eyeTextureHeight} " +
                      $"(scale {UnityEngine.XR.XRSettings.eyeTextureResolutionScale:0.00}). ");
            long splats = 0;
            var parts = new List<string>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<GaussianSplatRenderer>())
            {
                if (!r.isActiveAndEnabled || r.m_Asset == null)
                    continue;
                splats += r.m_Asset.splatCount;
                if (r.m_Asset.splatCount > 100000)
                    parts.Add($"{r.name}: {r.m_Asset.splatCount:N0} splats, SH {r.m_SHOrder}, sort every {r.m_SortNthFrame}");
            }
            sb.Append($"rendering {splats:N0} splats ({string.Join("; ", parts)}). ");
            int visibleSceneViews = 0;
            foreach (SceneView v in SceneView.sceneViews)
                if (v != null && v.hasFocus | IsVisible(v))
                    visibleSceneViews++;
            sb.Append($"Scene views visible: {visibleSceneViews} (each one renders all splats again).");
            return sb.ToString();
        }

        static bool IsVisible(EditorWindow w)
        {
            // a docked tab that is not selected is not drawn
            var prop = typeof(EditorWindow).GetProperty("docked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            bool docked = prop != null && (bool)prop.GetValue(w);
            if (!docked)
                return true;
            var parentField = typeof(EditorWindow).GetField("m_Parent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var parent = parentField?.GetValue(w);
            var actualView = parent?.GetType().GetProperty("actualView", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            return actualView == null || ReferenceEquals(actualView.GetValue(parent), w);
        }
    }
}
