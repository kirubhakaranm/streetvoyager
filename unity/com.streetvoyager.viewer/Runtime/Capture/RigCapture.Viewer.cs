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
    /// <summary>The viewer that opens after a capture: every camera's photo side by side, a clip played back frame by frame, and the photos developing in with a shutter sound.</summary>
    public partial class RigCapture
    {
        // ---------------------------------------------------------------- viewer

        const int PreviewW = 256;

        static RenderTexture Preview(RenderTexture full)
        {
            int h = Mathf.Max(16, Mathf.RoundToInt(PreviewW * (float)full.height / full.width));
            var small = new RenderTexture(PreviewW, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Capture preview" };
            Graphics.Blit(full, small);
            return small;
        }

        void ClearPreviews()
        {
            foreach (var frame in _previews)
                foreach (var rt in frame)
                    if (rt != null)
                        rt.Release();
            _previews.Clear();
        }

        // The last capture right away: the six cameras as nuScenes shows them (front row FL F FR, back row BL B BR);
        // a clip plays in a loop, with play / pause and a bar to scrub.
        public void OpenViewer()
        {
            if (_previews.Count == 0)
                return;
            // laid out for the rig of this capture (rebuilt when the rig changed)
            if (_viewer != null && _viewerRig != _captureRig)
            {
                Destroy(_viewer.gameObject);
                _viewer = null;
            }
            if (_viewer == null)
                BuildViewer();
            _viewerT = 0f;
            _viewerPlaying = _previews.Count > 1;
            _playButton.gameObject.SetActive(_previews.Count > 1);
            _viewerScrub.gameObject.SetActive(_previews.Count > 1);
            ShowViewerFrame(0);
            if (_viewer.IsOpen)
                return;   // already showing (Snapshot again from the photo): the menus are already put away
            // the viewer takes the place of the menus while it is open (CloseViewer brings them back)
            _menusHidden.Clear();
            foreach (var p in UiPanel.Visible.ToArray())
                if (p != _viewer && p.IsOpen)
                {
                    _menusHidden.Add(p);
                    p.Hide();
                }
            _viewer.Show();
        }

        readonly List<UiPanel> _menusHidden = new List<UiPanel>();

        public void CloseViewer()
        {
            _viewer.Hide();
            foreach (var p in _menusHidden)
                p.Show();
            _menusHidden.Clear();
        }

        CameraRig _viewerRig;

        void BuildViewer()
        {
            var rig = _captureRig ?? _rig;
            _viewerRig = _captureRig;
            var order = rig.DisplayOrder(out int cols);
            cols = Mathf.Max(1, cols);
            int rows = Mathf.Max(1, Mathf.CeilToInt(order.Length / (float)cols));
            float tileW = cols > 3 ? 240f : 300f, gap = 12f;
            float tileH = tileW * 9f / 16f;   // slots are 16:9; each image keeps its own shape inside
            float width = cols * tileW + (cols + 1) * gap, height = rows * tileH + (rows - 1) * gap + 190f;
            _viewer = UiKit.CreatePanel("CaptureViewer", width, height, new Vector3(0f, -0.05f, 1.1f));
            var t = _viewer.transform;
            float top = height * 0.5f;
            UiKit.Label(t, "What the car's cameras saw", new Vector2(-width * 0.5f + 190f, top - 34f), new Vector2(360f, 40f), 24, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiKit.Button(_viewer, new Vector2(width * 0.5f - 310f, top - 34f), new Vector2(170f, 48f), UiKit.Icons.Camera, "Snapshot", Snapshot, UiKit.Style.Accent, UiFeedback.Sound.Confirm);
            UiKit.Button(_viewer, new Vector2(width * 0.5f - 150f, top - 34f), new Vector2(120f, 48f), UiKit.Icons.Video, "Clip", Clip, UiKit.Style.Normal, UiFeedback.Sound.Confirm);
            UiKit.Button(_viewer, new Vector2(width * 0.5f - 44f, top - 36f), new Vector2(44f, 44f), UiKit.Icons.Close, null, CloseViewer, UiKit.Style.Quiet);
            _tiles.Clear();
            _tileCamera.Clear();
            for (int i = 0; i < order.Length; i++)
            {
                int cam = order[i];
                if (cam < 0 || cam >= rig.cameras.Length)
                    continue;
                var c = rig.cameras[cam];
                var pos = new Vector2((i % cols - (cols - 1) * 0.5f) * (tileW + gap), top - 80f - tileH * 0.5f - (i / cols) * (tileH + gap));
                float w = tileW, h = tileW * c.height / c.width;
                if (h > tileH)
                {
                    h = tileH;
                    w = tileH * c.width / c.height;
                }
                UiKit.Box(t, pos, new Vector2(w + 6f, h + 6f), new Color(0.5f, 0.6f, 0.7f, 0.5f), 1f);   // a thin frame around the image
                var go = new GameObject("Tile " + c.name, typeof(RectTransform)) { layer = UiKit.Layer };
                go.transform.SetParent(t, false);
                var rt = (RectTransform)go.transform;
                rt.anchoredPosition = pos;
                rt.sizeDelta = new Vector2(w, h);
                var img = go.AddComponent<RawImage>();
                img.raycastTarget = false;
                _tiles.Add(img);
                _tileCamera.Add(cam);
                UiKit.Label(t, $"{cam + 1}  {c.name}", pos + new Vector2(0f, h * 0.5f - 16f), new Vector2(w - 16f, 24f), 14, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            }
            float span = cols * tileW + (cols - 1) * gap;
            float rowY = -top + 50f;
            _playButton = UiKit.Button(_viewer, new Vector2(-span * 0.5f + 40f, rowY), new Vector2(64f, 52f), UiKit.Icons.Pause, null, () => _viewerPlaying = !_viewerPlaying, UiKit.Style.Accent);
            _viewerScrub = UiKit.Button(_viewer, new Vector2(40f, rowY), new Vector2(span - 260f, 22f), null, null, null, UiKit.Style.Quiet, UiFeedback.Sound.Click);
            _viewerScrub.OnScrub = x =>
            {
                _viewerPlaying = false;
                _viewerT = x * (_previews.Count - 1) / Mathf.Max(_clipHz, 0.1f);
            };
            var fill = UiKit.Box(_viewerScrub.transform, Vector2.zero, new Vector2(0f, 22f), Theme.Accent, 4f);
            _viewerFill = fill.rectTransform;
            _viewerFill.anchorMin = new Vector2(0f, 0f);
            _viewerFill.anchorMax = new Vector2(0f, 1f);
            _viewerFill.pivot = new Vector2(0f, 0.5f);
            _viewerFill.anchoredPosition = Vector2.zero;
            _viewerTime = UiKit.Label(t, "", new Vector2(span * 0.5f - 60f, rowY), new Vector2(150f, 40f), 18, Theme.Text, TextAnchor.MiddleRight);
        }

        // the photo "develops": the viewer starts white and fades to its usual colour
        IEnumerator Develop()
        {
            var bg = _viewer != null ? _viewer.GetComponent<Image>() : null;
            if (bg == null)
                yield break;
            // a teal border pulses round the photo as it develops (four edges: an Outline would tint the glass)
            var size = _viewer.Rect.rect.size;
            var edges = new List<Image>();
            foreach (var (pos, sz) in new[] {
                (new Vector2(0f, size.y * 0.5f), new Vector2(size.x + 16f, 8f)), (new Vector2(0f, -size.y * 0.5f), new Vector2(size.x + 16f, 8f)),
                (new Vector2(-size.x * 0.5f, 0f), new Vector2(8f, size.y + 16f)), (new Vector2(size.x * 0.5f, 0f), new Vector2(8f, size.y + 16f)) })
            {
                var e = UiKit.Box(_viewer.transform, pos, sz, Theme.Teal, 1f);
                e.raycastTarget = false;
                edges.Add(e);
            }
            var normal = bg.color;
            for (float t = 0f; t < 1.4f; t += Time.unscaledDeltaTime)
            {
                bg.color = Color.Lerp(Color.white, normal, Mathf.Clamp01(t / 0.45f));
                float a = Mathf.Clamp01(1.4f - t) * (0.75f + 0.25f * Mathf.Sin(t * 14f));
                foreach (var e in edges)
                    e.color = UiKit.WithAlpha(Theme.Teal, a);
                yield return null;
            }
            bg.color = normal;
            foreach (var e in edges)
                Destroy(e.gameObject);
        }

        static AudioClip s_shutter;

        // a camera shutter: two short clicks of filtered noise
        static AudioClip Shutter()
        {
            if (s_shutter != null)
                return s_shutter;
            const int rate = 22050;
            int n = rate / 5;
            var data = new float[n];
            var rng = new System.Random(3);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Exp(-t * 90f) + 0.7f * (t > 0.07f ? Mathf.Exp(-(t - 0.07f) * 110f) : 0f);
                lp += 0.35f * ((float)rng.NextDouble() * 2f - 1f - lp);
                data[i] = 0.6f * lp * env;
            }
            s_shutter = AudioClip.Create("Shutter", n, 1, rate, false);
            s_shutter.SetData(data, 0);
            return s_shutter;
        }

        void ShowViewerFrame(int f)
        {
            if (_previews.Count == 0)
                return;
            f = Mathf.Clamp(f, 0, _previews.Count - 1);
            var frame = _previews[f];
            for (int i = 0; i < _tiles.Count; i++)
                if (_tiles[i] != null)
                    _tiles[i].texture = _tileCamera[i] < frame.Length ? frame[_tileCamera[i]] : null;
            float total = (_previews.Count - 1) / Mathf.Max(_clipHz, 0.1f);
            if (_viewerTime != null)
                _viewerTime.text = _previews.Count > 1 ? $"{f / Mathf.Max(_clipHz, 0.1f):0.0} / {total:0.0} s" : "snapshot";
            if (_viewerFill != null)
                _viewerFill.sizeDelta = new Vector2(_viewerScrub.Rect.rect.width * (_previews.Count > 1 ? (float)f / (_previews.Count - 1) : 1f), 0f);
            if (_playButton != null)
                _playButton.SetIcon(_viewerPlaying ? UiKit.Icons.Pause : UiKit.Icons.Play);
        }

        void PlayViewer()
        {
            if (_viewer == null || !_viewer.IsOpen || _previews.Count < 2)
                return;
            float total = _previews.Count / Mathf.Max(_clipHz, 0.1f);
            if (_viewerPlaying)
                _viewerT = Mathf.Repeat(_viewerT + Time.unscaledDeltaTime, total);
            ShowViewerFrame(Mathf.FloorToInt(_viewerT * _clipHz));
        }
    }
}
