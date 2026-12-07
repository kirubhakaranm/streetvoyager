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
    /// <summary>The rig on the car: a view cone per camera, and numbered badges that point out which camera took which photo right after a snapshot.</summary>
    public partial class RigCapture
    {
        // ---------------------------------------------------------------- the rig on the car

        public void SetConesVisible(bool on)
        {
            _showCones = on;
            if (_showButton != null)
                _showButton.Selected = on;
            if (on && _cones.Count == 0 && _rig != null)
                foreach (var c in _rig.cameras)
                    _cones.Add(MakeCone(c.name));
            foreach (var lr in _cones)
                lr.gameObject.SetActive(on);
        }

        LineRenderer MakeCone(string name)
        {
            var go = new GameObject("Cone " + name) { layer = UiKit.Layer };   // never in the captured images
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.widthMultiplier = 0.012f;
            var onTop = Resources.Load<Shader>("StreetVoyager/Shaders/UIOnTop");   // seen through the car and the splats
            lr.material = new Material(onTop != null ? onTop : Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = new Color(1f, 0.75f, 0.2f, 0.9f);
            lr.positionCount = 10;
            return lr;
        }

        // Right after a snapshot the car's cameras are pointed out for a few seconds, so the six photos make sense:
        // each camera's cone glows teal, long enough to reach out of the car, with its
        // number at the far end; the photos carry the same numbers.
        const float PointOut = 6f;
        float _pointOutUntil = -1f;
        readonly List<Text> _coneNumbers = new List<Text>();

        void LateUpdate()
        {
            bool pointOut = Time.unscaledTime < _pointOutUntil;
            if (pointOut && _cones.Count == 0 && _rig != null)
                foreach (var c in _rig.cameras)
                    _cones.Add(MakeCone(c.name));
            bool show = _showCones || pointOut;
            for (int i = 0; i < _cones.Count; i++)
                if (_cones[i].gameObject.activeSelf != show)
                    _cones[i].gameObject.SetActive(show);
            if (!pointOut)
                foreach (var n in _coneNumbers)
                    if (n != null && n.transform.parent.gameObject.activeSelf)
                        n.transform.parent.gameObject.SetActive(false);   // the whole badge: hiding the number left its circle up for good
            if (!show || _rig == null || _views == null || !_views.HasEgo || _player == null)
                return;
            _views.EgoWorldAt(_player.Frame, out var egoPos, out var egoRot);
            float scale = _views.transform.lossyScale.x;   // the Tabletop view shrinks the whole scene
            float left = _pointOutUntil - Time.unscaledTime;
            float fade = Mathf.Clamp01(left / 0.8f);
            var teal = Theme.Teal;
            var glow = new Color(teal.r, teal.g, teal.b, (0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f)) * fade);
            var head = Camera.main != null ? Camera.main.transform : null;
            for (int i = 0; i < _cones.Count && i < _rig.cameras.Length; i++)
            {
                _cones[i].widthMultiplier = Mathf.Max((pointOut ? 0.03f : 0.012f) * scale, 0.0015f);
                _cones[i].startColor = _cones[i].endColor = pointOut ? glow : new Color(1f, 0.75f, 0.2f, 0.9f);
                var far = DrawCone(_cones[i], _rig.cameras[i], egoPos, egoRot, scale, pointOut ? 3f : 0.8f);
                if (!pointOut || head == null)
                    continue;
                while (_coneNumbers.Count <= i)
                    _coneNumbers.Add(null);
                if (_coneNumbers[i] == null)
                    _coneNumbers[i] = ConeNumber(i);
                var n = _coneNumbers[i];
                n.transform.parent.gameObject.SetActive(true);
                var t = n.transform.parent;   // the badge (its canvas reads null while hidden)
                t.position = far;
                t.rotation = Quaternion.LookRotation(far - head.position);
                t.localScale = Vector3.one * 0.002f * Mathf.Max(scale, 0.15f) * Mathf.Max(1f, Vector3.Distance(far, head.position) / 8f);
                n.color = new Color(1f, 1f, 1f, fade);
            }
        }

        // a big number on its own small canvas, drawn over everything
        Text ConeNumber(int i)
        {
            var go = new GameObject("Cone number " + (i + 1), typeof(RectTransform)) { layer = UiKit.Layer };
            go.transform.SetParent(transform, false);
            ((RectTransform)go.transform).sizeDelta = new Vector2(120f, 120f);
            go.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = UiKit.TextDetail;
            UiKit.Box(go.transform, Vector2.zero, new Vector2(100f, 100f), UiKit.WithAlpha(Theme.TealDeep, 0.85f), 0.3f);   // round
            var text = UiKit.Label(go.transform, (i + 1).ToString(), Vector2.zero, new Vector2(100f, 100f), 64, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiPanel.DrawGraphicsOnTop(go);
            return text;
        }

        // a pyramid `depth` m deep (0.8) in the camera's view direction, with its image's aspect and field of view; returns
        // the far rectangle's centre
        static Vector3 DrawCone(LineRenderer lr, CameraRig.Cam c, Vector3 egoPos, Quaternion egoRot, float scale, float depthM = 0.8f)
        {
            CameraRig.LocalPose(c, out var lp, out var lrot);
            var pos = egoPos + egoRot * (lp * scale);
            var rot = egoRot * lrot;
            float depth = depthM * scale;
            float l = -c.cx / c.fx * depth, r = (c.width - c.cx) / c.fx * depth, t = c.cy / c.fy * depth, b = -(c.height - c.cy) / c.fy * depth;
            Vector3 P(float x, float y) => pos + rot * new Vector3(x, y, depth);
            Vector3 tl = P(l, t), tr = P(r, t), br = P(r, b), bl = P(l, b);
            var pts = new[] { tl, tr, br, bl, tl, pos, tr, br, pos, bl };   // the image rectangle and the 4 edges to the lens
            lr.SetPositions(pts);
            return P(0.5f * (l + r), 0.5f * (t + b));
        }
    }
}
