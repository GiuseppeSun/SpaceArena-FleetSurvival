using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed class LaserTracers : IDisposable
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private readonly ProjectileRun flights;
        private readonly GameObject root;
        private readonly Mesh mesh = new() { name = "Projectile bolts" };
        private readonly Material head, tail, cannonHead, whiteTail, autocannonHead;
        private readonly List<Vector3> vertices;
        private readonly List<int> heads, tails, cannonHeads, whiteTails, autocannonHeads;

        internal LaserTracers(Transform parent, Material unlit, ProjectileRun flights, int capacity)
        {
            this.flights = flights;
            vertices = new List<Vector3>(7 * capacity);
            heads = new List<int>(6 * capacity);
            tails = new List<int>(3 * capacity);
            cannonHeads = new List<int>();
            whiteTails = new List<int>();
            autocannonHeads = new List<int>();
            root = new GameObject("Laser tracers");
            root.transform.SetParent(parent, false);
            if (7L * capacity > ushort.MaxValue)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            head = new Material(unlit);
            head.SetColor(BaseColor, new Color(0.48f, 1f, 0.32f));
            tail = new Material(unlit);
            tail.SetColor(BaseColor, new Color(0.08f, 0.68f, 0.21f));
            cannonHead = new Material(unlit);
            cannonHead.SetColor(BaseColor, new Color(1f, 0.035f, 0.025f));
            whiteTail = new Material(unlit);
            whiteTail.SetColor(BaseColor, Color.white);
            autocannonHead = new Material(unlit);
            autocannonHead.SetColor(BaseColor, new Color(0.24f, 0.76f, 1f));
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { tail, head, whiteTail, cannonHead, autocannonHead };
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal void SetVisible(bool enabled) => root.SetActive(enabled);

        internal void Render(Camera camera)
        {
            if (!root.activeSelf)
                return;
            vertices.Clear();
            heads.Clear();
            tails.Clear();
            cannonHeads.Clear();
            whiteTails.Clear();
            autocannonHeads.Clear();
            var eye = camera.transform;
            var right = eye.right;
            var up = eye.up;
            float pixelScale = 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) /
                Mathf.Max(1, camera.pixelHeight);
            var worldToLocal = root.transform.worldToLocalMatrix;
            for (int i = 0; i < flights.Count; i++)
            {
                var shot = flights.At(i);
                var position = (Vector3)(float3)shot.Position;
                float depth = Vector3.Dot(eye.forward, position - eye.position);
                if (depth <= camera.nearClipPlane || depth >= camera.farClipPlane)
                    continue;

                bool dreadnought = shot.Style == ProjectileStyle.CannonDreadnought;
                bool cannon = dreadnought || shot.Style == ProjectileStyle.Cannon;
                bool autocannon = shot.Style == ProjectileStyle.Autocannon;
                var headIndices = shot.Style switch
                {
                    ProjectileStyle.Cannon or ProjectileStyle.CannonDreadnought => cannonHeads,
                    ProjectileStyle.Autocannon => autocannonHeads,
                    _ => heads
                };
                var tailIndices = cannon || autocannon ? whiteTails : tails;
                float pixel = depth * pixelScale;
                float radius = (autocannon ? Mathf.Clamp(0.23f / pixel, 1f, 2f)
                    : Mathf.Clamp(0.45f / pixel, 1.65f, 4f)) * pixel;
                if (dreadnought) radius *= 2f;
                var direction = ((Vector3)(float3)shot.Velocity).normalized;
                var ray = position - eye.position;
                // Remove the component along the view ray before shaping the projected streak.
                var silhouette = direction - ray * (Vector3.Dot(direction, eye.forward) / depth);
                var projected = new Vector2(Vector3.Dot(silhouette, right), Vector3.Dot(silhouette, up));
                float length = projected.magnitude;
                if (length > 0.02f)
                {
                    var axis = (right * projected.x + up * projected.y) / length;
                    var cross = Vector3.Cross(eye.forward, axis) * (radius * 0.7f);
                    // Keep the streak short on screen. This geometry never enters the projectile run.
                    float streak = (shot.Style switch
                    {
                        ProjectileStyle.Cannon or ProjectileStyle.CannonDreadnought => Mathf.Clamp(6f * length / pixel, 3f, 8f),
                        ProjectileStyle.Autocannon => Mathf.Clamp(4f * length / pixel, 2f, 6f),
                        _ => Mathf.Clamp(12f * length / pixel, 4f, 14f)
                    }) * pixel * (dreadnought ? 2f : 1f);
                    int start = vertices.Count;
                    vertices.Add(worldToLocal.MultiplyPoint3x4(position - cross));
                    vertices.Add(worldToLocal.MultiplyPoint3x4(position + cross));
                    vertices.Add(worldToLocal.MultiplyPoint3x4(position - axis * streak));
                    tailIndices.Add(start);
                    tailIndices.Add(start + 2);
                    tailIndices.Add(start + 1);
                }

                int first = vertices.Count;
                vertices.Add(worldToLocal.MultiplyPoint3x4(position + up * radius));
                vertices.Add(worldToLocal.MultiplyPoint3x4(position + right * radius));
                vertices.Add(worldToLocal.MultiplyPoint3x4(position - up * radius));
                vertices.Add(worldToLocal.MultiplyPoint3x4(position - right * radius));
                headIndices.Add(first);
                headIndices.Add(first + 1);
                headIndices.Add(first + 2);
                headIndices.Add(first);
                headIndices.Add(first + 2);
                headIndices.Add(first + 3);
            }

            mesh.Clear();
            if (vertices.Count == 0)
                return;
            if (vertices.Count > ushort.MaxValue && mesh.indexFormat == IndexFormat.UInt16)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 5;
            mesh.SetTriangles(tails, 0, false);
            mesh.SetTriangles(heads, 1, false);
            mesh.SetTriangles(whiteTails, 2, false);
            mesh.SetTriangles(cannonHeads, 3, false);
            mesh.SetTriangles(autocannonHeads, 4, true);
        }

        public void Dispose()
        {
            root.SetActive(false);
            Object.Destroy(root);
            Object.Destroy(mesh);
            Object.Destroy(head);
            Object.Destroy(tail);
            Object.Destroy(cannonHead);
            Object.Destroy(whiteTail);
            Object.Destroy(autocannonHead);
        }
    }
}
