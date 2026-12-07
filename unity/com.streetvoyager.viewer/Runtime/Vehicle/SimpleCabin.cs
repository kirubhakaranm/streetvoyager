using UnityEngine;

namespace StreetVoyager.Vehicle
{
    /// <summary>
    /// A 3D car interior for the Driver view, built from code (no third-party assets), with typical sedan
    /// proportions: dashboard with a trim band and an accent light line, steering wheel, centre screen for the
    /// bird's-eye monitor, console and seats, and (cabinFrame) the body around you: windshield pillars and header,
    /// roof with visors and a rear-view mirror, front and rear doors with tinted side windows, B / C pillars and
    /// outside mirrors. The frame covers some sky and building edges like a real car; cabinFrame = false leaves
    /// only what sits below the dashboard line.
    /// ViewModeController places the root at the driver's eye each frame, facing along the car; the parking monitor goes to
    /// ScreenAnchor. Local frame: x right, y up, z forward, metres, origin = the driver's eye.
    /// </summary>
    public class SimpleCabin : MonoBehaviour, IDriverCabin
    {
        [Tooltip("Driver's eye to the car's centre line (metres, to the right)")]
        [SerializeField] private float _carCentre = 0.4f;
        [Tooltip("Inside width of the cabin (metres)")]
        [SerializeField] private float _carWidth = 1.5f;
        [Tooltip("Height of the dashboard top relative to the eye (metres; negative = below)")]
        [SerializeField] private float _dashTop = -0.32f;
        [Tooltip("Distance from the eye to the dashboard's front face (metres)")]
        [SerializeField] private float _dashDistance = 0.85f;
        [Tooltip("Centre screen size (metres); the bird's-eye image fills its height. Its bottom edge stays in the dash, so a taller screen rises above the dash top.")]
        [SerializeField] private float _screenWidth = 0.54f;
        [SerializeField] private float _screenHeight = 0.33f;
        [Tooltip("Roof, pillars, doors and windows around the driver")]
        [SerializeField] private bool _cabinFrame = true;

        [SerializeField] private Color _body = new Color(0.11f, 0.11f, 0.12f);
        [SerializeField] private Color _panel = new Color(0.17f, 0.17f, 0.18f);
        [SerializeField] private Color _trim = new Color(0.42f, 0.42f, 0.44f);
        [SerializeField] private Color _headliner = new Color(0.3f, 0.3f, 0.31f);
        [SerializeField] private Color _seat = new Color(0.07f, 0.07f, 0.075f);
        [SerializeField] private Color _accent = new Color(1f, 0.42f, 0.18f);
        [SerializeField] private Color _glass = new Color(0.55f, 0.7f, 0.8f, 0.07f);

        // where the parking monitor goes: centre of the screen, facing the driver
        public Transform ScreenAnchor { get; private set; }
        public float ScreenHeight { get; private set; }
        public float EyeHeight => 0f;   // the Driver view's default

        const int Layer = 5;   // the UI layer: never filmed by the bird's-eye camera

        // cabin outline (set in Build): inner sides, roof, belt line (window sills), floor, and the z of the
        // windshield base, roof front, B pillar and C pillar
        float _left, _right, _roof, _belt, _floor, _cowl, _header, _bPillar, _cPillar;
        Shader _solidShader, _glassShader;
        Transform _frame;

        public static SimpleCabin Create(string name = "Driver Cockpit")
        {
            var go = new GameObject(name);
            go.layer = Layer;
            var c = go.AddComponent<SimpleCabin>();
            c.Build();
            go.SetActive(false);
            return c;
        }

        void Update()
        {
            if (_frame != null && _frame.gameObject.activeSelf != _cabinFrame)
                _frame.gameObject.SetActive(_cabinFrame);
        }

        void Build()
        {
            // drawn after the splats (see Cockpit.shader / CockpitGlass.shader), so it covers the street behind it
            _solidShader = Resources.Load<Shader>("StreetVoyager/Shaders/Cockpit");
            _glassShader = Resources.Load<Shader>("StreetVoyager/Shaders/CockpitGlass");
            float cx = _carCentre, w = _carWidth;
            _left = cx - w * 0.5f;
            _right = cx + w * 0.5f;
            _roof = 0.3f;
            _belt = -0.22f;
            _floor = -1f;
            _cowl = _dashDistance + 0.23f;
            _header = 0.3f;
            _bPillar = -0.4f;
            _cPillar = -1.35f;

            BuildDashboard(transform);
            BuildSeats(transform);
            _frame = new GameObject("Cabin frame").transform;
            _frame.gameObject.layer = Layer;
            _frame.SetParent(transform, false);
            BuildFrame(_frame);
            BuildDoors(_frame, -1f);
            BuildDoors(_frame, 1f);
        }

        void BuildDashboard(Transform p)
        {
            float cx = _carCentre, z = _dashDistance, w = _carWidth;
            // upper shelf reaching to the windshield, a face toward the driver, and a grey trim band across it
            Box(p, "Dash top", new Vector3(cx, _dashTop - 0.05f, (z + _cowl) * 0.5f + 0.01f), new Vector3(w, 0.1f, _cowl - z + 0.04f), _body);
            Box(p, "Dash face", new Vector3(cx, _dashTop - 0.2f, z), new Vector3(w, 0.3f, 0.06f), _body);
            Box(p, "Trim band", new Vector3(cx, _dashTop - 0.13f, z - 0.035f), new Vector3(w - 0.02f, 0.09f, 0.012f), _trim);
            Box(p, "Accent light", new Vector3(cx, _dashTop - 0.075f, z - 0.04f), new Vector3(w - 0.02f, 0.006f, 0.006f), _body, _accent);
            Box(p, "Lower dash", new Vector3(cx, _dashTop - 0.45f, z + 0.08f), new Vector3(w, 0.22f, 0.25f), _body);
            Box(p, "Floor", new Vector3(cx, _floor, (_cowl + _cPillar) * 0.5f), new Vector3(w, 0.02f, _cowl - _cPillar), _seat);

            // centre console between the seats
            Box(p, "Console", new Vector3(cx, _dashTop - 0.62f, z - 0.35f), new Vector3(0.24f, 0.22f, 0.7f), _body);
            Box(p, "Console top", new Vector3(cx, _dashTop - 0.505f, z - 0.35f), new Vector3(0.22f, 0.01f, 0.66f), _trim);

            // centre screen in landscape, set into the dash face; its top leans away from the driver. Its bottom edge
            // sits 0.24 m below the dash top, so a larger screen grows upward, clear of the steering wheel.
            const float ScreenBottomBelowDash = 0.24f;
            float sw = _screenWidth, sh = _screenHeight;
            var screen = Group(p, "Screen", new Vector3(cx, _dashTop - ScreenBottomBelowDash + sh * 0.5f, z - 0.07f), Quaternion.Euler(12f, 0f, 0f));
            Box(screen, "Bezel", Vector3.zero, new Vector3(sw + 0.02f, sh + 0.02f, 0.02f), new Color(0.03f, 0.03f, 0.035f));
            var anchor = new GameObject("Screen Anchor").transform;
            anchor.SetParent(screen, false);
            anchor.localPosition = new Vector3(0f, 0f, -0.012f);
            ScreenAnchor = anchor;
            ScreenHeight = sh;

            // steering wheel in front of the driver, its face turned up toward them, on a column into the dash
            var wheel = Group(p, "Steering wheel", new Vector3(0f, _dashTop - 0.12f, z - 0.33f), Quaternion.Euler(25f, 0f, 0f));
            Part(wheel, "Rim", TorusMesh(0.175f, 0.018f, 48, 10), Vector3.zero, Quaternion.Euler(90f, 0f, 0f), Vector3.one, Solid(_body));
            Box(wheel, "Spoke", new Vector3(0f, -0.04f, 0f), new Vector3(0.33f, 0.035f, 0.025f), _body);
            Part(wheel, "Hub", Primitive(PrimitiveType.Cylinder), new Vector3(0f, -0.03f, 0.01f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(0.11f, 0.02f, 0.09f), Solid(new Color(0.07f, 0.07f, 0.08f)));
            Part(wheel, "Column", Primitive(PrimitiveType.Cylinder), new Vector3(0f, -0.03f, 0.17f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(0.05f, 0.16f, 0.05f), Solid(_body));
        }

        void BuildSeats(Transform p)
        {
            // driver: only the cushion (a backrest would sit inside the viewer's head when they look back)
            Box(p, "Driver seat", new Vector3(0f, -0.82f, 0.1f), new Vector3(0.5f, 0.12f, 0.5f), _seat);
            float px = _carCentre * 2f;   // passenger, mirrored across the centre line
            Box(p, "Passenger seat", new Vector3(px, -0.82f, 0.1f), new Vector3(0.5f, 0.12f, 0.5f), _seat);
            Beam(p, "Passenger backrest", new Vector3(px, -0.8f, -0.17f), new Vector3(px, -0.08f, -0.3f), 0.5f, 0.12f, _seat);
            Box(p, "Passenger headrest", new Vector3(px, 0.06f, -0.32f), new Vector3(0.26f, 0.17f, 0.1f), _seat);
            // rear bench
            float rz = _cPillar + 0.2f;
            Box(p, "Rear bench", new Vector3(_carCentre, -0.7f, rz + 0.3f), new Vector3(_carWidth - 0.1f, 0.12f, 0.5f), _seat);
            Box(p, "Rear backrest", new Vector3(_carCentre, -0.38f, rz), new Vector3(_carWidth - 0.1f, 0.6f, 0.12f), _seat);
        }

        void BuildFrame(Transform p)
        {
            float cx = _carCentre, w = _carWidth;
            // windshield pillars, leaning back and slightly inward toward the roof
            Beam(p, "A pillar L", new Vector3(_left + 0.02f, _dashTop, _cowl), new Vector3(_left + 0.08f, _roof - 0.02f, _header), 0.07f, 0.05f, _panel);
            Beam(p, "A pillar R", new Vector3(_right - 0.02f, _dashTop, _cowl), new Vector3(_right - 0.08f, _roof - 0.02f, _header), 0.07f, 0.05f, _panel);
            Box(p, "Header", new Vector3(cx, _roof - 0.03f, _header), new Vector3(w - 0.12f, 0.06f, 0.08f), _panel);

            // roof
            Box(p, "Headliner", new Vector3(cx, _roof + 0.015f, (_header + _cPillar) * 0.5f), new Vector3(w + 0.1f, 0.03f, _header - _cPillar), _headliner);
            Beam(p, "Roof rail L", new Vector3(_left + 0.08f, _roof - 0.02f, _header), new Vector3(_left + 0.06f, _roof - 0.02f, _cPillar), 0.07f, 0.05f, _panel);
            Beam(p, "Roof rail R", new Vector3(_right - 0.08f, _roof - 0.02f, _header), new Vector3(_right - 0.06f, _roof - 0.02f, _cPillar), 0.07f, 0.05f, _panel);
            Box(p, "Rear header", new Vector3(cx, _roof - 0.03f, _cPillar), new Vector3(w, 0.06f, 0.08f), _panel);
            Box(p, "Visor driver", new Vector3(0f, _roof - 0.025f, _header - 0.13f), new Vector3(0.36f, 0.015f, 0.16f), _headliner);
            Box(p, "Visor passenger", new Vector3(cx * 2f, _roof - 0.025f, _header - 0.13f), new Vector3(0.36f, 0.015f, 0.16f), _headliner);

            // rear-view mirror hanging from the header
            Beam(p, "Mirror stem", new Vector3(cx, _roof, _header + 0.06f), new Vector3(cx, _roof - 0.08f, _header + 0.09f), 0.02f, 0.02f, _body);
            Box(p, "Rear-view mirror", new Vector3(cx, _roof - 0.11f, _header + 0.09f), new Vector3(0.26f, 0.07f, 0.025f), _body);

            // rear parcel shelf under the rear window
            Box(p, "Parcel shelf", new Vector3(cx, _belt - 0.02f, _cPillar - 0.1f), new Vector3(w, 0.03f, 0.25f), _body);
        }

        // Front and rear door with windows, B and C pillars and the outside mirror. side: -1 left, +1 right.
        void BuildDoors(Transform p, float side)
        {
            string s = side < 0f ? "L" : "R";
            float x = side < 0f ? _left - 0.04f : _right + 0.04f;   // door inner surface
            float inward = -side;

            // front door (B pillar to dashboard) and rear door (C pillar to B pillar)
            Door(p, "Front door " + s, x, inward, _bPillar + 0.04f, _cowl - 0.15f, true);
            Door(p, "Rear door " + s, x, inward, _cPillar + 0.1f, _bPillar - 0.04f, false);

            // pillars from the belt line up to the roof, leaning inward (tumblehome)
            Beam(p, "B pillar " + s, new Vector3(x, _belt, _bPillar), new Vector3(x + inward * 0.08f, _roof - 0.02f, _bPillar + 0.02f), 0.09f, 0.12f, _panel);
            Beam(p, "C pillar " + s, new Vector3(x, _belt, _cPillar), new Vector3(x + inward * 0.08f, _roof - 0.02f, _cPillar + 0.15f), 0.12f, 0.2f, _panel);

            // side windows: the front one follows the windshield pillar at its front edge
            var g = new Material(_glassShader != null ? _glassShader : Shader.Find("Sprites/Default")) { color = _glass };
            Part(p, "Front window " + s, QuadMesh(
                    new Vector3(x, _belt, _bPillar), new Vector3(x, _belt, _cowl - 0.12f),
                    new Vector3(x + inward * 0.07f, _roof - 0.04f, _header + 0.02f), new Vector3(x + inward * 0.07f, _roof - 0.04f, _bPillar)),
                Vector3.zero, Quaternion.identity, Vector3.one, g);
            Part(p, "Rear window " + s, QuadMesh(
                    new Vector3(x, _belt, _cPillar), new Vector3(x, _belt, _bPillar),
                    new Vector3(x + inward * 0.07f, _roof - 0.04f, _bPillar), new Vector3(x + inward * 0.07f, _roof - 0.04f, _cPillar + 0.1f)),
                Vector3.zero, Quaternion.identity, Vector3.one, g);

            // outside mirror just behind the windshield pillar
            Beam(p, "Mirror arm " + s, new Vector3(x, _belt + 0.02f, _cowl - 0.14f), new Vector3(x - inward * 0.12f, _belt + 0.03f, _cowl - 0.12f), 0.03f, 0.02f, _body);
            Box(p, "Side mirror " + s, new Vector3(x - inward * 0.2f, _belt + 0.05f, _cowl - 0.12f), new Vector3(0.17f, 0.11f, 0.06f), _body);
            Box(p, "Side mirror glass " + s, new Vector3(x - inward * 0.2f, _belt + 0.05f, _cowl - 0.155f), new Vector3(0.15f, 0.09f, 0.005f), new Color(0.25f, 0.3f, 0.35f));
        }

        void Door(Transform p, string name, float x, float inward, float z0, float z1, bool front)
        {
            float zc = (z0 + z1) * 0.5f, len = z1 - z0;
            Box(p, name, new Vector3(x, (_floor + _belt) * 0.5f, zc), new Vector3(0.06f, _belt - _floor, len), _panel);
            Box(p, name + " sill", new Vector3(x + inward * 0.02f, _belt, zc), new Vector3(0.1f, 0.03f, len), _trim);
            Box(p, name + " accent", new Vector3(x + inward * 0.031f, _belt - 0.09f, zc), new Vector3(0.004f, 0.006f, len - 0.06f), _body, _accent);
            Box(p, name + " armrest", new Vector3(x + inward * 0.07f, _belt - 0.27f, zc - (front ? 0.05f : 0f)), new Vector3(0.09f, 0.05f, len * 0.6f), _body);
            Box(p, name + " handle", new Vector3(x + inward * 0.035f, _belt - 0.15f, zc + len * 0.25f), new Vector3(0.012f, 0.025f, 0.12f), _trim);
        }

        // ---------------------------------------------------------------- building blocks

        Material Solid(Color color, Color? emission = null)
        {
            var mat = _solidShader != null ? new Material(_solidShader) : new Material(Shader.Find("Unlit/Color")) { renderQueue = 3100 };
            mat.color = color;
            if (emission != null && mat.HasProperty("_Emission"))
                mat.SetColor("_Emission", emission.Value);
            return mat;
        }

        static Transform Group(Transform parent, string name, Vector3 pos, Quaternion rot)
        {
            var t = new GameObject(name).transform;
            t.gameObject.layer = Layer;
            t.SetParent(parent, false);
            t.localPosition = pos;
            t.localRotation = rot;
            return t;
        }

        void Box(Transform parent, string name, Vector3 pos, Vector3 size, Color color, Color? emission = null) =>
            Part(parent, name, Primitive(PrimitiveType.Cube), pos, Quaternion.identity, size, Solid(color, emission));

        // a box from a to b (its length), w wide and d deep
        void Beam(Transform parent, string name, Vector3 a, Vector3 b, float w, float d, Color color)
        {
            var dir = b - a;
            var up = Mathf.Abs(Vector3.Dot(dir.normalized, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
            Part(parent, name, Primitive(PrimitiveType.Cube), (a + b) * 0.5f, Quaternion.LookRotation(dir, up),
                new Vector3(w, d, dir.magnitude), Solid(color));
        }

        static void Part(Transform parent, string name, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
        {
            var go = new GameObject(name);
            go.layer = Layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        static Mesh Primitive(PrimitiveType type)
        {
            var tmp = GameObject.CreatePrimitive(type);
            var mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
            return mesh;
        }

        // flat four-cornered panel (corners in order around the edge)
        static Mesh QuadMesh(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var mesh = new Mesh { name = "Panel", vertices = new[] { a, b, c, d }, triangles = new[] { 0, 1, 2, 0, 2, 3 } };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // Ring in the XZ plane (rotate to stand it up): major radius r, tube radius t.
        static Mesh TorusMesh(float r, float t, int segments, int sides)
        {
            var verts = new Vector3[(segments + 1) * (sides + 1)];
            var normals = new Vector3[verts.Length];
            var tris = new int[segments * sides * 6];
            for (int i = 0; i <= segments; i++)
            {
                float u = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(u), 0f, Mathf.Sin(u));
                for (int j = 0; j <= sides; j++)
                {
                    float v = j * Mathf.PI * 2f / sides;
                    var n = dir * Mathf.Cos(v) + Vector3.up * Mathf.Sin(v);
                    verts[i * (sides + 1) + j] = dir * r + n * t;
                    normals[i * (sides + 1) + j] = n;
                }
            }
            int k = 0;
            for (int i = 0; i < segments; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a = i * (sides + 1) + j, b = a + sides + 1;
                    tris[k++] = a; tris[k++] = a + 1; tris[k++] = b;
                    tris[k++] = b; tris[k++] = a + 1; tris[k++] = b + 1;
                }
            var mesh = new Mesh { name = "Torus", vertices = verts, normals = normals, triangles = tris };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
