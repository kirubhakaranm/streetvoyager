using System.Collections.Generic;
using UnityEngine;

namespace StreetVoyager.Vehicle
{
    /// <summary>
    /// The outer body of the recording car, built in code, so it can be seen from outside in the Walk, Drone and
    /// Tabletop views (the code-built SimpleCabin is an interior only): a regular three-box sedan, extruded from a side
    /// outline across the car's width and narrowing towards the roof, with a painted roof, dark windows, lights and four wheels. The
    /// root is the rear axle on the ground, facing +z, like the recording car's pose.
    /// </summary>
    public static class CarBody
    {
        // side outlines (z forward, y up), convex, counter-clockwise; half-widths at the bottom and top of each
        static readonly Vector2[] BodyOutline =
        {
            new Vector2(-0.8f, 0.18f), new Vector2(3.5f, 0.18f), new Vector2(3.72f, 0.3f), new Vector2(3.75f, 0.55f),
            new Vector2(3.6f, 0.76f), new Vector2(2.7f, 0.9f), new Vector2(-0.35f, 0.97f), new Vector2(-0.88f, 0.95f),
            new Vector2(-0.97f, 0.7f), new Vector2(-0.95f, 0.35f),
        };
        static readonly Vector2[] GlassOutline =
        {
            new Vector2(-0.3f, 0.95f), new Vector2(2.5f, 0.91f), new Vector2(1.5f, 1.42f), new Vector2(0.25f, 1.44f),
        };
        const float BodyBottomHalfWidth = 0.92f, BodyTopHalfWidth = 0.86f;
        const float GlassBottomHalfWidth = 0.84f, GlassTopHalfWidth = 0.64f;
        const float WheelRadius = 0.33f, WheelWidth = 0.23f, WheelX = 0.8f, Wheelbase = 2.8f;
        static readonly Color Paint = new Color(0.78f, 0.8f, 0.83f);   // silver
        static readonly Color Glass = new Color(0.08f, 0.1f, 0.14f);
        static readonly Color Tyre = new Color(0.05f, 0.05f, 0.05f);
        static readonly Color Headlight = new Color(0.95f, 0.95f, 0.85f);
        static readonly Color Taillight = new Color(0.75f, 0.08f, 0.08f);

        /// <summary>Builds the body; its renderers use `layer`.</summary>
        public static GameObject Build(int layer)
        {
            var root = new GameObject("Car body") { layer = layer };
            var shader = Resources.Load<Shader>("StreetVoyager/Shaders/Cockpit");
            Material Mat(Color c) => new Material(shader != null ? shader : Shader.Find("Unlit/Color")) { color = c };

            Part(root, "Body", Prism(BodyOutline, BodyBottomHalfWidth, BodyTopHalfWidth), Mat(Paint), layer);
            Part(root, "Glass", Prism(GlassOutline, GlassBottomHalfWidth, GlassTopHalfWidth), Mat(Glass), layer);
            var tyre = Mat(Tyre);
            foreach (float x in new[] { -WheelX, WheelX })
                foreach (float z in new[] { 0f, Wheelbase })
                {
                    var wheel = Primitive(root, "Wheel", PrimitiveType.Cylinder, tyre, layer);
                    wheel.transform.localPosition = new Vector3(x, WheelRadius, z);
                    wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);   // the cylinder's axis along x
                    wheel.transform.localScale = new Vector3(WheelRadius * 2f, WheelWidth * 0.5f, WheelRadius * 2f);
                }
            // a painted roof over the glass, so from above it reads as a car with windows, not a glass box
            var roof = Primitive(root, "Roof", PrimitiveType.Cube, Mat(Paint), layer);
            roof.transform.localPosition = new Vector3(0f, 1.445f, 0.87f);
            roof.transform.localScale = new Vector3(1.24f, 0.04f, 1.2f);
            Material head = Mat(Headlight), tail = Mat(Taillight);
            foreach (float x in new[] { -0.62f, 0.62f })
            {
                var h = Primitive(root, "Headlight", PrimitiveType.Cube, head, layer);
                h.transform.localPosition = new Vector3(x, 0.62f, 3.69f);
                h.transform.localScale = new Vector3(0.38f, 0.1f, 0.06f);
                var t = Primitive(root, "Taillight", PrimitiveType.Cube, tail, layer);
                t.transform.localPosition = new Vector3(x, 0.78f, -0.95f);
                t.transform.localScale = new Vector3(0.34f, 0.1f, 0.06f);
            }
            return root;
        }

        static GameObject Primitive(GameObject root, string name, PrimitiveType type, Material material, int layer)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.layer = layer;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(root.transform, false);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        static void Part(GameObject root, string name, Mesh mesh, Material material, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        // A convex side outline extruded across the width, narrowing linearly from the bottom half-width to the top
        // one. Flat-shaded: every face has its own vertices.
        static Mesh Prism(Vector2[] outline, float bottomHalfWidth, float topHalfWidth)
        {
            float minY = float.MaxValue, maxY = float.MinValue;
            foreach (var p in outline)
            {
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
            }
            float HalfWidth(float y) => Mathf.Lerp(bottomHalfWidth, topHalfWidth, Mathf.InverseLerp(minY, maxY, y));
            Vector3 Point(Vector2 p, float side) => new Vector3(side * HalfWidth(p.y), p.y, p.x);

            var centre = Vector3.zero;
            foreach (var p in outline)
                centre += new Vector3(0f, p.y, p.x) / outline.Length;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            // every face points away from the centre (the prism is convex), whatever order its corners come in
            void Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), (a + b + c) / 3f - centre) < 0f)
                    (b, c) = (c, b);
                int i = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                triangles.Add(i);
                triangles.Add(i + 1);
                triangles.Add(i + 2);
            }

            int n = outline.Length;
            // the two sides, as fans (the outline is convex)
            for (int i = 1; i + 1 < n; i++)
            {
                Triangle(Point(outline[0], 1f), Point(outline[i], 1f), Point(outline[i + 1], 1f));
                Triangle(Point(outline[0], -1f), Point(outline[i + 1], -1f), Point(outline[i], -1f));
            }
            // the band around the outline
            for (int i = 0; i < n; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % n];
                Triangle(Point(a, -1f), Point(b, 1f), Point(a, 1f));
                Triangle(Point(a, -1f), Point(b, -1f), Point(b, 1f));
            }
            var mesh = new Mesh { name = "Car body" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
