using UnityEngine;
using StreetVoyager.UI;

namespace StreetVoyager.Views
{
    /// <summary>
    /// The car you sit in, drawn on the bird's-eye parking display (ViewModeController): the recording car is not part of the
    /// reconstruction, so without it the middle of the display is an empty gap in the road. A car model's own top view
    /// is rendered once from straight above (orthographic, against a key colour that becomes transparent: car shaders
    /// do not write a usable alpha); cabins without a body (the
    /// code-built one) get a drawn car instead. The icon is placed where the car really is in the
    /// image and at its true size, so the display reads as "this is you, seen from above".
    /// </summary>
    public static class BevCarIcon
    {
        public struct Icon
        {
            public Texture Texture;
            public Vector2 Footprint;      // footprint (width, length) in metres
            public Vector3 FootprintCentre; // footprint centre relative to the cabin root (x right, z forward)
        }

        // Top view of a cabin's car model; null when it has no body to show from above.
        public static Icon? Render(Transform cabin, int layer)
        {
            if (!LocalBounds(cabin, out var b) || b.size.z < 2.5f || b.size.x < 1.2f)
                return null;   // not a whole car (an interior only)
            const int height = 512;
            int width = Mathf.Clamp(Mathf.RoundToInt(height * b.size.x / b.size.z), 64, height);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "Car top view" };
            var go = new GameObject("Car icon camera");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.orthographic = true;
            cam.orthographicSize = b.size.z * 0.5f;
            cam.aspect = (float)width / height;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Key;
            cam.cullingMask = 1 << layer;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 50f;
            cam.targetTexture = rt;
            // straight down on the car, its front at the top of the image
            var centre = cabin.TransformPoint(b.center);
            go.transform.SetPositionAndRotation(centre + cabin.up * 20f, Quaternion.LookRotation(-cabin.up, cabin.forward));
            // only the car: menus and screens share its layer, so they step aside for this one render
            var hidden = new System.Collections.Generic.List<GameObject>();
            foreach (var p in UiPanel.Visible.ToArray())
            {
                hidden.Add(p.gameObject);
                p.gameObject.SetActive(false);
            }
            cam.Render();
            foreach (var h in hidden)
                h.SetActive(true);
            Object.Destroy(go);
            var tex = KeyOut(rt, out float coverage);
            rt.Release();
            if (coverage < 0.15f)
            {
                Object.Destroy(tex);
                return null;   // hardly anything seen from above: not a car body
            }
            return new Icon { Texture = tex, Footprint = new Vector2(b.size.x, b.size.z), FootprintCentre = b.center };
        }

        static readonly Color Key = new Color(1f, 0f, 1f, 1f);

        // the rendered top view with the key colour made transparent (soft at the edges); coverage = opaque share
        static Texture2D KeyOut(RenderTexture rt, out float coverage)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false) { name = "Car top view", wrapMode = TextureWrapMode.Clamp };
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = prev;
            var px = tex.GetPixels32();
            int solid = 0;
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                // distance from magenta: green high or red / blue low
                float d = Mathf.Max(c.g, 255 - c.r, 255 - c.b) / 255f;
                byte a = (byte)(Mathf.Clamp01(d * 4f) * 255f);
                px[i] = new Color32(c.r, c.g, c.b, a);
                if (a > 128)
                    solid++;
            }
            tex.SetPixels32(px);
            tex.Apply();
            coverage = (float)solid / px.Length;
            return tex;
        }

        // A plain car seen from above, for cabins without a body: rounded body, dark windows, light roof.
        public static Icon Drawn(Vector2 sizeWL, Vector3 localCentre)
        {
            const int w = 96, h = 224;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Car icon", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            Color body = new Color(0.86f, 0.88f, 0.92f), glass = new Color(0.12f, 0.16f, 0.22f), roof = new Color(0.95f, 0.96f, 0.98f), edge = new Color(0.15f, 0.2f, 0.3f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // rounded-rectangle body with an outline
                    float u = (x + 0.5f) / w * 2f - 1f, v = (y + 0.5f) / h * 2f - 1f;
                    float d = RoundedBox(u * w * 0.5f, v * h * 0.5f, w * 0.5f - 2f, h * 0.5f - 2f, 26f);
                    Color c = Color.clear;
                    if (d < 0f)
                    {
                        c = d > -3f ? edge : body;
                        float t = (v + 1f) * 0.5f;   // 0 rear, 1 front
                        bool inside = Mathf.Abs(u) < 0.78f;
                        if (inside && t > 0.62f && t < 0.76f)
                            c = glass;               // windshield
                        else if (inside && t > 0.2f && t < 0.3f)
                            c = glass;               // rear window
                        else if (inside && t >= 0.3f && t <= 0.62f && Mathf.Abs(u) < 0.7f)
                            c = roof;
                        if (Mathf.Abs(u) > 0.82f && (Mathf.Abs(t - 0.68f) < 0.02f))
                            c = edge;                // mirrors' line
                    }
                    px[y * w + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            return new Icon { Texture = tex, Footprint = sizeWL, FootprintCentre = localCentre };
        }

        static float RoundedBox(float x, float y, float hw, float hh, float r)
        {
            float qx = Mathf.Abs(x) - (hw - r), qy = Mathf.Abs(y) - (hh - r);
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        // The cabin's visible meshes as a box in the cabin's own frame.
        static bool LocalBounds(Transform cabin, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (var r in cabin.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer))
                    continue;
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer s)
                    mesh = s.sharedMesh;
                else
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null)
                        mesh = mf.sharedMesh;
                }
                if (mesh == null)
                    continue;
                var mb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = cabin.InverseTransformPoint(r.transform.TransformPoint(corner));
                    if (!any)
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                        bounds.Encapsulate(p);
                }
            }
            return any;
        }
    }
}
