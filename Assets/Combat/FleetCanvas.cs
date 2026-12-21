using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    // One dynamic vertex stream per blend mode. All positions are in world space.
    internal sealed class FleetCanvas : IDisposable
    {
        private readonly GameObject root;
        private readonly Mesh mesh = new() { indexFormat = IndexFormat.UInt32 };
        private readonly Material material;
        private readonly List<Vector3> vertices = new();
        private readonly List<Color> colors = new();
        private readonly List<Vector2> uv = new();
        private readonly List<int> indices = new();
        private readonly Camera camera;
        private Vector3 eye, right, up;
        private float pixel;

        internal FleetCanvas(Camera view, Transform parent, Shader shader)
        {
            camera = view;
            root = new GameObject(shader.name);
            root.transform.SetParent(parent, true);
            mesh.MarkDynamic();
            material = new Material(shader);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal void Begin()
        {
            vertices.Clear(); colors.Clear(); uv.Clear(); indices.Clear();
            eye = camera.transform.position;
            right = camera.transform.right;
            up = camera.transform.up;
            pixel = 2 * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f) / Mathf.Max(1, camera.pixelHeight);
        }

        internal void End()
        {
            mesh.Clear();
            if (vertices.Count == 0) return;
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color tint, float end = 0, float fade = 1)
        {
            int n = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            var first = tint;
            first.a *= fade;
            colors.Add(first); colors.Add(first); colors.Add(tint); colors.Add(tint);
            uv.Add(new Vector2(-1,-end)); uv.Add(new Vector2(1,-end));
            uv.Add(new Vector2(1,end)); uv.Add(new Vector2(-1,end));
            indices.Add(n); indices.Add(n+1); indices.Add(n+2);
            indices.Add(n); indices.Add(n+2); indices.Add(n+3);
        }

        internal float Pixel(Vector3 point) => (eye - point).magnitude * pixel;

        internal void Flare(Vector3 p, float radius, Color tint, float min = 0)
        {
            radius = Mathf.Max(radius, Pixel(p) * min);
            var x = right * radius;
            var y = up * radius;
            Quad(p-x-y,p+x-y,p+x+y,p-x+y,tint,1);
        }

        internal void Line(Vector3 a, Vector3 b, float width, Color tint, float min = 0, float fade = 1)
        {
            var axis = Vector3.Cross(b-a, eye-a).normalized * Mathf.Max(width, Pixel(b)*min);
            Quad(a-axis,a+axis,b+axis,b-axis,tint,0,fade);
        }

        // Shared edge between consecutive sections eliminates seams on curved paths.
        internal void Ribbon(Vector3 p, Vector3 q, Vector3 a, Vector3 b, Color tint, float fade)
        {
            Quad(p-a,p+a,q+b,q-b,tint,0,fade);
        }

        internal void Box(Vector3 p, Quaternion q, Vector3 size, Color tint)
        {
            Vector3 x = q * Vector3.right * (.5f * size.x), y = q * Vector3.up * (.5f * size.y),
                z = q * Vector3.forward * (.5f * size.z);
            Quad(p-x+y-z,p+x+y-z,p+x+y+z,p-x+y+z,tint);
            Quad(p-x-y-z,p+x-y-z,p+x-y+z,p-x-y+z,tint*.47f);
            Quad(p-x-y-z,p-x+y-z,p-x+y+z,p-x-y+z,tint*.68f);
            Quad(p+x-y-z,p+x+y-z,p+x+y+z,p+x-y+z,tint*.74f);
            Quad(p-x-y+z,p+x-y+z,p+x+y+z,p-x+y+z,tint*.87f);
            Quad(p-x-y-z,p+x-y-z,p+x+y-z,p-x+y-z,tint*.39f);
        }

        public void Dispose()
        {
            root.SetActive(false);
            Object.Destroy(mesh); Object.Destroy(material); Object.Destroy(root);
        }
    }
}
