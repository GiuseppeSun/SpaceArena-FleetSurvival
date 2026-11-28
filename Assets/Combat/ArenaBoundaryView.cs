using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed class ArenaBoundaryView : IDisposable
    {
        private readonly GameObject root;
        private readonly Mesh mesh = new() { name = "Spherical arena grid" };
        private readonly Material material;

        internal ArenaBoundaryView(Transform parent, Material unlit, float radius)
        {
            const int segments = 144;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            for (int latitude = -75; latitude <= 75; latitude += 15)
            {
                float angle = latitude * Mathf.Deg2Rad;
                AddRing(Vector3.up * (radius * Mathf.Sin(angle)), Vector3.right, Vector3.forward,
                    radius * Mathf.Cos(angle));
            }
            for (int longitude = 0; longitude < 180; longitude += 15)
            {
                var direction = Quaternion.Euler(0f, longitude, 0f) * Vector3.right;
                AddRing(Vector3.zero, direction, Vector3.up, radius);
            }

            mesh.SetVertices(vertices);
            mesh.SetIndices(indices, MeshTopology.Lines, 0);
            material = new Material(unlit);
            material.SetColor("_BaseColor", new Color(0.065f, 0.095f, 0.125f));
            root = new GameObject("Arena boundary");
            root.transform.SetParent(parent, false);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            void AddRing(Vector3 center, Vector3 x, Vector3 y, float ringRadius)
            {
                int start = vertices.Count;
                for (int segment = 0; segment < segments; segment++)
                {
                    float angle = 2f * Mathf.PI * segment / segments;
                    vertices.Add(center + (x * Mathf.Cos(angle) + y * Mathf.Sin(angle)) * ringRadius);
                    indices.Add(start + segment);
                    indices.Add(start + (segment + 1) % segments);
                }
            }
        }

        public void Dispose()
        {
            root.SetActive(false);
            Object.Destroy(root);
            Object.Destroy(mesh);
            Object.Destroy(material);
        }
    }
}
