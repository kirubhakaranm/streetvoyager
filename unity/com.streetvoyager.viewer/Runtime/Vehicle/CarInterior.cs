using System;
using System.Collections.Generic;
using UnityEngine;

namespace StreetVoyager.Vehicle
{
    /// <summary>
    /// Something the Driver view can sit in: the code-built SimpleCabin or a car model (CarInterior).
    /// The root is placed at the driver's eye, facing along the car (x right, y up, z forward).
    /// </summary>
    public interface IDriverCabin
    {
        Transform transform { get; }
        Transform ScreenAnchor { get; }   // centre of the screen for the bird's-eye monitor (null: no screen)
        float ScreenHeight { get; }
        float EyeHeight { get; }          // driver's eye above the road in this car (metres; <= 0: the default)
    }

    // A car model with an interior (glTF / GLB imported with glTFast), fitted so that its driver's eye is at the
    // root. The package ships none: the Driver view uses the code-built SimpleCabin. To add a model, put it under a
    // Resources folder in the Unity project and add a Definition below with what you measured from it (eye from the driver's headrest and steering wheel,
    // screen from its mesh); the options for hiding parts, glass and doors help with downloaded models.
    // The interior is drawn after the splats (they are composited over ordinary geometry otherwise) and lit by its
    // own light on the UI layer, which only it and the menus use.
    public class CarInterior : MonoBehaviour, IDriverCabin
    {
        [Serializable]
        public class Definition
        {
            public string Name;
            public string Resource;          // Resources path of the imported model
            public bool HasBody;             // the model includes the outside of the car (seen in Walk, Drone, Tabletop)
            public float Scale = 1f;         // model units -> metres
            public float Yaw;                // degrees about y that turn the model's front to +z (after import)
            public Vector3 Eye;              // driver's eye in the imported model (metres, before yaw)
            public float Ground;             // height of the road in the imported model (metres)
            public Vector3 Screen;           // centre of the centre screen (metres, before yaw)
            public float ScreenPitch;        // degrees the screen's top leans away from the driver
            public float ScreenHeight;       // 0: no screen
            public string[] HideMaterials = Array.Empty<string>();
            public string[] HideParts = Array.Empty<string>();      // renderer (node) names to hide, e.g. the car's own display
            public bool Bezel;               // a rounded dark display behind the bird's-eye image
            public string[] GlassMaterials = Array.Empty<string>();   // saved as opaque in the file: made see-through
            public string[] CloseDoors = Array.Empty<string>();   // "open node=closed node": copy the closed one's pose
            public string Credit;
        }

        // Car models with interiors, measured from their files (glTFast flips glTF x to Unity -x). Empty: add your
        // own, e.g. new Definition { Name = "My car", Resource = "MyCars/car", Eye = …, Screen = …, ScreenHeight = … }.
        public static readonly Definition[] Definitions = Array.Empty<Definition>();

        const int Layer = 5;   // UI layer: never filmed by the bird's-eye camera; the cabin light lights only it

        [SerializeField] private Definition _definition;

        public Definition ActiveDefinition => _definition;
        readonly List<Material> _materials = new List<Material>();   // created here: destroyed with the car
        public Transform ScreenAnchor { get; private set; }
        public float ScreenHeight => _definition != null ? _definition.ScreenHeight : 0f;
        public float EyeHeight => _definition != null ? _definition.Eye.y - _definition.Ground : 0f;

        // null when the model is not in the project
        public static CarInterior Create(Definition d)
        {
            var prefab = Resources.Load<GameObject>(d.Resource);
            if (prefab == null)
            {
                Debug.LogWarning($"CarInterior: {d.Name} not found (Resources/{d.Resource}); copy the model into the project to use it.");
                return null;
            }
            var root = new GameObject("Driver Cabin " + d.Name);
            var c = root.AddComponent<CarInterior>();
            c._definition = d;
            c.Build(prefab);
            root.SetActive(false);
            return c;
        }

        void Build(GameObject prefab)
        {
            var d = _definition;
            var turn = Quaternion.Euler(0f, d.Yaw, 0f);
            // the fit goes on a parent: the model's own root already carries a transform (e.g. Z-up to Y-up)
            var model = new GameObject("Fit").transform;
            model.SetParent(transform, false);
            model.localRotation = turn;
            model.localScale = Vector3.one * d.Scale;
            model.localPosition = -(turn * d.Eye);   // the model's driver's eye lands on the root
            Instantiate(prefab, model, false);

            foreach (var pair in d.CloseDoors)
            {
                var names = pair.Split('=');
                Transform open = Find(model, names[0]), closed = Find(model, names[1]);
                if (open != null && closed != null)
                {
                    open.localPosition = closed.localPosition;
                    open.localRotation = closed.localRotation;
                    open.localScale = closed.localScale;
                }
            }

            var hide = new HashSet<string>(d.HideMaterials);
            var hideParts = new HashSet<string>(d.HideParts);
            var glass = new HashSet<string>(d.GlassMaterials);
            var glassShader = Resources.Load<Shader>("StreetVoyager/Shaders/CockpitGlass");
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                r.gameObject.layer = Layer;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                var mats = r.materials;   // instances: the imported materials stay untouched
                bool visible = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    string name = m.name.Replace(" (Instance)", "");
                    if (!hide.Contains(name))
                        visible = true;
                    if (glass.Contains(name) && glassShader != null)
                    {
                        // a light tint, like the windows of the code-built cabin (drawn after the splats)
                        mats[i] = new Material(glassShader) { name = name, color = new Color(0.55f, 0.65f, 0.7f, 0.1f), renderQueue = 3200 };
                        continue;
                    }
                    // after the splats: opaque parts first (they write depth), then glass and other transparent parts
                    int q = m.renderQueue;
                    m.renderQueue = q >= 3000 ? 3200 + Mathf.Min(q - 3000, 500) : 3100 + Mathf.Clamp((q - 2000) / 10, 0, 50);
                }
                r.materials = mats;
                _materials.AddRange(mats);
                if (!visible || hideParts.Contains(r.name))
                    r.enabled = false;
            }

            LogExtent(model);

            // a soft key light from above the windshield, for this car only
            var lightGo = new GameObject("Cabin light");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localRotation = Quaternion.Euler(55f, 20f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << Layer;

            if (d.ScreenHeight > 0f)
            {
                var anchor = new GameObject("Screen Anchor").transform;
                anchor.SetParent(transform, false);
                // just in front of the car's screen; a display of our own stands a little further out, clear of the dash
                anchor.localPosition = turn * (d.Screen - d.Eye) + Vector3.back * (d.Bezel ? 0.03f : 0.008f);
                anchor.localRotation = Quaternion.Euler(d.ScreenPitch, 0f, 0f);
                ScreenAnchor = anchor;
                if (d.Bezel)
                    AddBezel(anchor, d.ScreenHeight);
            }
        }

        // A display bezel: a dark slab with smooth rounded corners, just behind the bird's-eye image
        // (which is ViewModeController.bevAspect = 1.6 wide per unit of height), with a thin margin around it.
        void AddBezel(Transform anchor, float height)
        {
            const float aspect = 1.6f, margin = 0.008f, depth = 0.016f, radius = 0.014f;
            var go = new GameObject("Display");
            go.layer = Layer;
            go.transform.SetParent(anchor, false);
            go.transform.localPosition = new Vector3(0f, 0f, 0.004f + depth * 0.5f);   // the image's front is the anchor
            go.AddComponent<MeshFilter>().sharedMesh = RoundedSlab(height * aspect + 2f * margin, height + 2f * margin, depth, radius);
            var shader = Resources.Load<Shader>("StreetVoyager/Shaders/Cockpit");
            var mat = new Material(shader) { name = "Display", color = new Color(0.012f, 0.012f, 0.015f), renderQueue = 3100 };
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _materials.Add(mat);
        }

        // A box w x h x d (centred) whose four edges along z are rounded with radius r.
        static Mesh RoundedSlab(float w, float h, float d, float r, int segments = 8)
        {
            var outline = new List<Vector2>();
            Vector2[] centres = { new Vector2(w / 2 - r, h / 2 - r), new Vector2(-w / 2 + r, h / 2 - r), new Vector2(-w / 2 + r, -h / 2 + r), new Vector2(w / 2 - r, -h / 2 + r) };
            for (int c = 0; c < 4; c++)
                for (int i = 0; i <= segments; i++)
                {
                    float a = (c * 90f + 90f * i / segments) * Mathf.Deg2Rad;
                    outline.Add(centres[c] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
                }
            int n = outline.Count;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            foreach (float z in new[] { -d / 2, d / 2 })
            {
                int centre = verts.Count;
                var normal = z < 0 ? Vector3.back : Vector3.forward;
                verts.Add(new Vector3(0f, 0f, z));
                normals.Add(normal);
                foreach (var p in outline)
                {
                    verts.Add(new Vector3(p.x, p.y, z));
                    normals.Add(normal);
                }
                for (int i = 0; i < n; i++)
                {
                    int a = centre + 1 + i, b = centre + 1 + (i + 1) % n;
                    if (z < 0) tris.AddRange(new[] { centre, b, a });
                    else tris.AddRange(new[] { centre, a, b });
                }
            }
            int side = verts.Count;
            for (int i = 0; i < n; i++)
            {
                var p = outline[i];
                var normal = new Vector3(p.x, p.y, 0f);   // flat sides have this along the axis, rounded ones outward
                for (int c = 0; c < 4; c++)
                    if (Mathf.Abs(p.x - centres[c].x) <= r + 1e-5f && Mathf.Abs(p.y - centres[c].y) <= r + 1e-5f)
                        normal = new Vector3(p.x - centres[c].x, p.y - centres[c].y, 0f);
                normal.Normalize();
                verts.Add(new Vector3(p.x, p.y, -d / 2));
                verts.Add(new Vector3(p.x, p.y, d / 2));
                normals.Add(normal);
                normals.Add(normal);
            }
            for (int i = 0; i < n; i++)
            {
                int a = side + 2 * i, b = side + 2 * ((i + 1) % n);
                tris.AddRange(new[] { a, b, a + 1, b, b + 1, a + 1 });
            }
            var mesh = new Mesh { name = "Rounded display" };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        // Where the car ended up relative to the driver's eye (x right, y up, z forward): for checking a new model.
        void LogExtent(Transform model)
        {
            var lo = Vector3.positiveInfinity;
            var hi = Vector3.negativeInfinity;
            foreach (var f in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null)
                    continue;
                var b = f.sharedMesh.bounds;
                var plo = Vector3.positiveInfinity;
                var phi = Vector3.negativeInfinity;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                    var p = transform.InverseTransformPoint(f.transform.TransformPoint(corner));
                    plo = Vector3.Min(plo, p);
                    phi = Vector3.Max(phi, p);
                }
                lo = Vector3.Min(lo, plo);
                hi = Vector3.Max(hi, phi);
            }
            // (bounding boxes of rotated parts: an upper bound, generous for models with tilted pieces)
            Debug.Log($"CarInterior {_definition.Name}: extent from the eye min {lo} max {hi}; model root rotation {model.localRotation.eulerAngles}, first child {(model.childCount > 0 ? model.GetChild(0).name + " " + model.GetChild(0).localRotation.eulerAngles : "-")}");
        }

        void OnDestroy()
        {
            // immediately: ViewModeController unloads the model's textures right after (they must be unreferenced by then)
            foreach (var m in _materials)
                if (m != null)
                    DestroyImmediate(m);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t;
            return null;
        }
    }
}
