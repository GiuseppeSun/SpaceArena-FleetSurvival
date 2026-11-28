using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed class GunTrails : IDisposable
    {
        private const int HistoryTicks = 7;
        private readonly Queue<(int tick, Vector3 start, Vector3 end)> history = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<int> indices = new();
        private readonly ProjectileRun flight;
        private readonly GunRun gunRun;
        private readonly GameObject root;
        private readonly Mesh mesh = new();
        private readonly Material material;
        internal bool Visible => root.activeSelf;
        internal Mesh Mesh => mesh;

        internal GunTrails(Transform parent, Material unlit, GunRun run)
            : this(parent, unlit, run.Flights)
        {
            gunRun = run;
            gunRun.FlightAdvanced += Capture;
        }

        internal GunTrails(Transform parent, Material unlit, ProjectileRun flight)
        {
            this.flight = flight;
            root = new GameObject("Flight segments");
            root.transform.SetParent(parent, false);
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(unlit);
            material.SetColor("_BaseColor", new Color(1f, 0.87f, 0.33f));
            root.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        internal void SetVisible(bool enabled)
        {
            root.SetActive(enabled);
            history.Clear();
            mesh.Clear();
        }

        internal void Capture()
        {
            if (!Visible)
                return;
            while (history.Count > 0 && flight.Tick - history.Peek().tick >= HistoryTicks)
                history.Dequeue();
            for (int i = 0; i < flight.Count; i++)
                Segment(flight.At(i), ContinuousContact.Step);
            for (int i = 0; i < flight.EventCount; i++)
                Segment(flight.Events[i].Shot, flight.Events[i].Time);
        }

        private void Segment(in Projectile shot, double duration)
        {
            history.Enqueue((flight.Tick, (Vector3)(float3)(shot.Position - shot.Velocity * duration),
                (Vector3)(float3)shot.Position));
        }

        internal void Render()
        {
            if (!Visible)
                return;
            vertices.Clear();
            indices.Clear();
            foreach (var segment in history)
            {
                vertices.Add(segment.start);
                vertices.Add(segment.end);
                indices.Add(indices.Count);
                indices.Add(indices.Count);
            }
            mesh.Clear();
            if (vertices.Count == 0)
                return;
            mesh.SetVertices(vertices);
            mesh.SetIndices(indices, MeshTopology.Lines, 0);
        }

        public void Dispose()
        {
            if (gunRun != null)
                gunRun.FlightAdvanced -= Capture;
            root.SetActive(false);
            Object.Destroy(root);
            Object.Destroy(material);
            Object.Destroy(mesh);
        }
    }
}
