using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FleetSurvival.MovementTestArena
{
    internal sealed class MovementArenaView : IDisposable
    {
        private static readonly Color VelocityColor = new(0.19f, 0.91f, 1f);
        private static readonly Color ForwardColor = new(1f, 0.76f, 0.30f);
        private readonly List<Object> resources = new();
        private readonly Transform hull;
        private readonly LineRenderer forwardArrow;
        private readonly LineRenderer velocityArrow;
        private readonly LineRenderer forwardHead;
        private readonly LineRenderer velocityHead;

        public GameObject Root { get; }

        public MovementArenaView(Transform parent, Material unlit, HullMotion motion)
        {
            Root = new GameObject("Movement presentation");
            Root.transform.SetParent(parent, false);
            hull = Child("Diagnostic Light Hull", Root.transform);
            var mesh = CreateHull(motion);
            DrawMesh(hull, mesh, new[]
            {
                ColorMaterial(unlit, new Color(0.83f, 0.93f, 0.99f)),
                ColorMaterial(unlit, new Color(0.30f, 0.53f, 0.77f)),
                ColorMaterial(unlit, new Color(0.14f, 0.26f, 0.44f)),
                ColorMaterial(unlit, new Color(0.25f, 0.76f, 0.89f)),
                ColorMaterial(unlit, new Color(1f, 0.49f, 0.21f))
            });

            var target = Child("Diagnostic Light Hull", hull);
            float diameter = 2f * motion.RadiusMetres;
            target.localScale = new Vector3(diameter, diameter, motion.LengthMetres);
            target.gameObject.AddComponent<CameraTarget>();

            Material forward = ColorMaterial(unlit, ForwardColor);
            Material velocity = ColorMaterial(unlit, VelocityColor);
            forwardArrow = MakeLine("Forward", forward, 0.18f);
            forwardHead = MakeLine("Forward head", forward, 0.18f);
            velocityArrow = MakeLine("World velocity", velocity, 0.23f);
            velocityHead = MakeLine("World velocity head", velocity, 0.23f);
            CreateCourse(unlit);
        }

        public void Read(ShipSnapshot snapshot)
        {
            var kinematics = snapshot.Kinematics;
            hull.SetPositionAndRotation(kinematics.Position, kinematics.Orientation);
            var forward = kinematics.Orientation * Vector3.forward;
            float length = snapshot.Stats.Motion.LengthMetres;
            Arrow(forwardArrow, forwardHead, kinematics.Position + forward * (length / 2f), forward * length);
            Arrow(velocityArrow, velocityHead, kinematics.Position - kinematics.Orientation * Vector3.up * snapshot.Stats.Motion.RadiusMetres,
                kinematics.LinearVelocity * 0.25f);
        }

        public void Dispose()
        {
            foreach (var resource in resources)
                Object.Destroy(resource);
        }

        private void CreateCourse(Material unlit)
        {
            var faint = ColorMaterial(unlit, new Color(0.11f, 0.17f, 0.25f));
            var grid = ColorMaterial(unlit, new Color(0.24f, 0.33f, 0.44f));
            var marks = ColorMaterial(unlit, new Color(0.51f, 0.64f, 0.76f));
            var edge = ColorMaterial(unlit, new Color(0.23f, 0.47f, 0.58f));
            var warning = ColorMaterial(unlit, new Color(0.83f, 0.42f, 0.20f));
            var obstacle = Child("Obstacle visual", Root.transform);
            obstacle.localPosition = MovementArena.ObstacleCenter;

            var half = MovementArena.ObstacleSize / 2f;
            var box = new Mesh { name = "Static obstacle" };
            box.vertices = Corners(half);
            box.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6,
                0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2, 2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0 };
            box.RecalculateBounds();
            DrawMesh(obstacle, box, new[] { warning });
            DrawEdges(obstacle.localPosition, half, marks, 0.42f);

            const float deck = -9f;
            CourseLine("Z axis", grid, 0.22f, new Vector3(0, deck, -2000), new Vector3(0, deck, 16000));
            const float width = 60f;
            for (int distance = -500; distance <= 15000; distance += 250)
            {
                bool major = distance % 1000 == 0;
                float extent = major ? width : 22f;
                CourseLine($"Z {distance} m", major ? marks : faint, major ? 0.32f : 0.24f,
                    new Vector3(-extent, deck, distance), new Vector3(extent, deck, distance));
            }

            for (int x = -(int)width; x <= 60; x += 15)
                if (x != 0)
                    CourseLine("Origin grid", faint, 0.12f, new Vector3(x, deck, -45), new Vector3(x, deck, 75));
            for (int z = -45; z <= 75; z += 15)
                if (z != 0)
                    CourseLine("Origin grid", faint, 0.12f, new Vector3(-width, deck, z), new Vector3(width, deck, z));

            DrawEdges(Vector3.zero, Vector3.one * MovementArena.BoundaryHalfExtent, edge, 16f);
        }

        private void DrawEdges(Vector3 center, Vector3 half, Material material, float width)
        {
            var corners = Corners(half);
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                CourseLine("Edge", material, width, center + corners[i], center + corners[next]);
                CourseLine("Edge", material, width, center + corners[i + 4], center + corners[next + 4]);
                CourseLine("Edge", material, width, center + corners[i], center + corners[i + 4]);
            }
        }

        private static Vector3[] Corners(Vector3 half) => new[]
        {
            new Vector3(-half.x, -half.y, -half.z), new Vector3(-half.x, half.y, -half.z),
            new Vector3(half.x, half.y, -half.z), new Vector3(half.x, -half.y, -half.z),
            new Vector3(-half.x, -half.y, half.z), new Vector3(-half.x, half.y, half.z),
            new Vector3(half.x, half.y, half.z), new Vector3(half.x, -half.y, half.z)
        };

        private Material ColorMaterial(Material source, Color color)
        {
            var material = new Material(source);
            material.SetColor("_BaseColor", color);
            resources.Add(material);
            return material;
        }

        private static Transform Child(string name, Transform parent)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        private void DrawMesh(Transform target, Mesh mesh, Material[] materials)
        {
            resources.Add(mesh);
            target.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = target.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        private LineRenderer MakeLine(string name, Material material, float width)
        {
            var line = Child(name, Root.transform).gameObject.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.shadowCastingMode = ShadowCastingMode.Off;
            return line;
        }

        private void CourseLine(string name, Material material, float width, Vector3 first, Vector3 second)
        {
            var line = MakeLine(name, material, width);
            line.positionCount = 2;
            line.SetPosition(0, first);
            line.SetPosition(1, second);
        }

        private static void Arrow(LineRenderer shaft, LineRenderer head, Vector3 origin, Vector3 vector)
        {
            float length = vector.magnitude;
            shaft.enabled = head.enabled = length >= 0.1f;
            if (!shaft.enabled)
                return;

            var direction = vector / length;
            var end = origin + vector;
            var side = Vector3.Cross(direction, Mathf.Abs(direction.y) < 0.95f ? Vector3.up : Vector3.forward);
            float size = Mathf.Min(2f, length * 0.3f);
            shaft.positionCount = 2;
            shaft.SetPosition(0, origin);
            shaft.SetPosition(1, end);
            head.positionCount = 3;
            head.SetPosition(0, end - direction * size + side * (size / 2f));
            head.SetPosition(1, end);
            head.SetPosition(2, end - direction * size - side * (size / 2f));
        }

        internal static Mesh CreateHull(HullMotion motion, bool blunt = false)
        {
            float length = motion.LengthMetres;
            float radius = motion.RadiusMetres;
            var section = new[]
            {
                new Vector2(-0.34f, 0.65f), new Vector2(0.34f, 0.65f), new Vector2(1f, 0.05f),
                new Vector2(0.52f, -0.60f), new Vector2(-0.52f, -0.60f), new Vector2(-1f, 0.05f)
            };
            var stations = blunt
                ? new[] { (-0.5f, 0.80f), (-0.39f, 1f), (0.32f, 1f), (0.5f, 0.77f) }
                : new[] { (-0.5f, 0.54f), (-0.27f, 1f), (0.11f, 0.90f), (0.36f, 0.43f) };
            var vertices = new List<Vector3>();
            foreach (var (distance, scale) in stations)
                foreach (var point in section)
                    vertices.Add(new Vector3(point.x * radius * scale, point.y * radius * scale, distance * length));
            int nose = vertices.Count;
            vertices.Add(Vector3.forward * (length / 2f));
            int stern = vertices.Count;
            vertices.Add(Vector3.back * (length / 2f));

            var faces = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            var paint = new[] { 0, 1, 2, 2, 2, 1 };
            int sides = section.Length;
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                for (int station = 0; station < stations.Length - 1; station++)
                {
                    int rear = station * sides;
                    int front = rear + sides;
                    faces[paint[i]].AddRange(new[] { rear + i, front + i, front + next, rear + i, front + next, rear + next });
                }
                faces[3].AddRange(new[] { nose - sides + i, nose, nose - sides + next });
                faces[4].AddRange(new[] { stern, i, next });
            }

            var mesh = new Mesh { name = blunt ? "Diagnostic frigate hull" : "Diagnostic light hull", subMeshCount = faces.Length };
            mesh.SetVertices(vertices);
            for (int i = 0; i < faces.Length; i++)
                mesh.SetTriangles(faces[i], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
