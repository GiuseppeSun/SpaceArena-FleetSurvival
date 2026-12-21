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
        private Vector3 eye, right, up, forward;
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
            forward = camera.transform.forward;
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
            float start=end==2 ? 2 : -end;
            uv.Add(new Vector2(-1,start)); uv.Add(new Vector2(1,start));
            uv.Add(new Vector2(1,end)); uv.Add(new Vector2(-1,end));
            indices.Add(n); indices.Add(n+1); indices.Add(n+2);
            indices.Add(n); indices.Add(n+2); indices.Add(n+3);
        }

        internal float Pixel(Vector3 point) => camera.orthographic ? camera.orthographicSize * 2 / Mathf.Max(1,camera.pixelHeight) : Mathf.Max(camera.nearClipPlane,Vector3.Dot(point-eye,forward))*pixel;

        internal void Flare(Vector3 p, float radius, Color tint, float min = 0)
        {
            radius = Mathf.Max(radius, Pixel(p) * min);
            var x = right * radius;
            var y = up * radius;
            Quad(p-x-y,p+x-y,p+x+y,p-x+y,tint,1);
        }

        internal void Line(Vector3 a, Vector3 b, float width, Color tint, float min = 0, float fade = 1)
        {
            var side=Vector3.Cross(b-a,camera.orthographic ? -forward : eye-a).normalized;
            if(side.sqrMagnitude<.5f)
            {
                Flare(a,width,tint,min);
                return;
            }
            var axis = side * Mathf.Max(width, Pixel(b)*min);
            Quad(a-axis,a+axis,b+axis,b-axis,tint,0,fade);
        }

        // Shared edge between consecutive sections eliminates seams on curved paths.
        internal void Ribbon(Vector3 p, Vector3 q, Vector3 a, Vector3 b, Color tint, float fade)
        {
            Quad(p-a,p+a,q+b,q-b,tint,0,fade);
        }

        internal void Face(Vector3 a, Vector3 b, Vector3 c, Color tint) => Quad(a,b,c,c,tint);

        private static readonly Vector3[] Circle = MakeCircle();
        private static Vector3[] MakeCircle()
        {
            var points = new Vector3[13];
            for (int i=0;i<=12;i++)
                points[i]=Quaternion.AngleAxis(i*30,Vector3.forward)*Vector3.right;
            return points;
        }

        // Two parallel cross sections. Equal radii form a tube, zero closes a cap.
        internal void Tube(Vector3 a, Vector3 b, Quaternion q, float r, float end, Color tint, int stride=1)
        {
            var u=q*Circle[0];
            for (int i=stride;i<=12;i+=stride)
            {
                var v=q*Circle[i];
                Quad(a+r*u,a+r*v,b+end*v,b+end*u,tint);
                u=v;
            }
        }

        internal void Shell(Vector3 p,Quaternion q,Vector3 radii,Color tint,int stride=1)
        {
            var x=q*Vector3.right*radii.x;
            var y=q*Vector3.up*radii.y;
            var z=q*Vector3.forward*radii.z;
            Vector3 Point(int i,int j) => p+z*Circle[i].x+
                (x*Circle[j].x+y*Circle[j].y)*Circle[i].y;
            for(int i=0;i<6;i+=stride)
            for(int j=0;j<12;j+=stride)
                Quad(Point(i,j),Point(i,j+stride),Point(i+stride,j+stride),Point(i+stride,j),tint,2);
        }

        internal int VertexCount => vertices.Count;

        internal void Hull(Vector3 p,Quaternion q,Vector3 size,Vector2[] outline,Color col)
        {
            var y=q*Vector3.up*(size.y*.5f);
            Vector3 Point(Vector2 v) => p+q*new Vector3(v.x*size.x,0,v.y*size.z);
            for(int i=0;i<outline.Length;i++)
            {
                var a=Point(outline[i]);
                var b=Point(outline[(i+1)%outline.Length]);
                Face(a+y,b+y,p+y,col);
                Face(a-y,b-y,p-y,col*.68f);
                Quad(a-y,b-y,b+y,a+y,col*.87f);
            }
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
