using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.MovementTestArena;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed class FleetHullArena : MonoBehaviour
    {
        private static readonly Color[] Colours =
        {
            new(0.98f, 0.78f, 0.37f), new(0.51f, 0.84f, 1f), new(0.59f, 0.96f, 0.76f),
            new(0.86f, 0.71f, 1f), new(1f, 0.57f, 0.44f), new(0.48f, 0.79f, 0.89f), new(0.61f, 0.69f, 0.93f)
        };

        private readonly List<(FleetHull Hull, ShipMotor Motor, CameraTarget View)> ships = new();
        private readonly List<Mesh> meshes = new();
        private CombatRun run;
        private Camera view;
        private ObserverCamera observer;
        private Material material;
        private int selected;
        private Quaternion? heading;
        private bool overview;
        private GUIStyle nameStyle;

        internal int ShipCount => ships.Count;

        internal void Initialize(Material unlit)
        {
            material = unlit;
            run = new CombatRun();
            var eye = new GameObject("Hull observer");
            eye.transform.SetParent(transform, false);
            view = eye.AddComponent<Camera>();
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(0.04f, 0.055f, 0.085f);
            view.nearClipPlane = 0.1f;
            view.farClipPlane = 30000;
            observer = eye.AddComponent<ObserverCamera>();
            observer.ExternalViewCommands = true;
            ResetFleet();
            Debug.Log($"FS-P3-B2 hull diagnostic ready: {ships.Count} ships, 50 Hz.");
        }

        private void ResetFleet()
        {
            foreach (var ship in ships)
            {
                ship.View.gameObject.SetActive(false);
                Destroy(ship.View.gameObject);
            }
            ships.Clear();
            foreach (var mesh in meshes)
                Destroy(mesh);
            meshes.Clear();
            run.BeginNewRun();

            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            float totalWidth = 0;
            const float gap = 125;
            foreach (var hull in hulls)
                totalWidth += hull.Flight.Size.x + gap;
            float x = -(totalWidth - gap) * 0.5f;
            for (int i = 0; i < hulls.Count; i++)
            {
                var hull = hulls[i];
                var size = hull.Flight.Size;
                var position = new Vector3(x + size.x * 0.5f, 0, 900 - size.z * 0.5f);
                x += size.x + gap;
                var motor = hull.Spawn(run, new ShipKinematics(position, Quaternion.identity, Vector3.zero, Vector3.zero));
                var model = new GameObject(hull.Configuration.Hull.DisplayName);
                model.transform.SetParent(transform, false);
                model.transform.position = position;
                Render(model.transform, Silhouette(size, i), Colours[i]);
                AddMark(model.transform, new Vector3(0, size.y * 0.5f, size.z * 0.28f),
                    Quaternion.identity, size.y * 0.22f, Color.white);
                foreach (var mount in hull.Installations)
                    AddMark(model.transform, mount.Position, mount.Orientation, size.y * 0.16f,
                        mount.Kind == InstallationKind.Gimbal ? new Color(1f, 0.63f, 0.13f) : new Color(0.2f, 1f, 1f));

                var target = model.AddComponent<CameraTarget>();
                target.SetLocalBounds(new Bounds(Vector3.zero, size));
                ships.Add((hull, motor, target));
            }
            Select(0);
            Overview();
        }

        private void Select(int index)
        {
            if (ships.Count == 0)
                return;
            ships[selected % ships.Count].Motor.Command = default;
            selected = index;
            heading = null;
            observer.SetTarget(ships[selected].View);
            view.orthographic = false;
            observer.enabled = true;
            observer.FocusSelected();
            overview = false;
        }

        private void Overview()
        {
            observer.enabled = false;
            view.orthographic = true;
            view.transform.SetPositionAndRotation(new Vector3(0, 4200, -900),
                Quaternion.LookRotation(new Vector3(0, -4200, 900), Vector3.forward));
            overview = true;
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.rKey.wasPressedThisFrame)
                    ResetFleet();
                if (keyboard.spaceKey.wasPressedThisFrame)
                    run.Movement.Paused = !run.Movement.Paused;
                if (keyboard.tabKey.wasPressedThisFrame)
                    Select((selected + 1) % ships.Count);
                if (keyboard.fKey.wasPressedThisFrame)
                    Select(selected);
                if (keyboard.escapeKey.wasPressedThisFrame)
                    Overview();

                var motor = ships[selected].Motor;
                if (keyboard.hKey.wasPressedThisFrame)
                    heading = motor.Body.rotation * new Quaternion(0, 1, 0, 0);
                var manual = MovementArena.ReadCommand(keyboard);
                if (manual.Rotation != Vector3.zero)
                    heading = null;
                motor.Command = new MovementCommand(manual.Translation, manual.Rotation, manual.Brake, heading);
            }

            run.AdvanceFrame(Time.unscaledDeltaTime);
            foreach (var ship in ships)
            {
                var pose = ship.Motor.Snapshot.Kinematics;
                ship.View.transform.SetPositionAndRotation(pose.Position, pose.Orientation);
            }
            if (overview)
                view.orthographicSize = Mathf.Max(1290, 1130 / view.aspect);
        }

        private void OnGUI()
        {
            if (ships.Count == 0)
                return;
            var ship = ships[selected];
            var pose = ship.Motor.Snapshot.Kinematics;
            var speed = Quaternion.Inverse(pose.Orientation) * pose.LinearVelocity;
            GUILayout.BeginArea(new Rect(16, 16, Screen.width - 32, 99), GUI.skin.box);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < ships.Count; i++)
            {
                GUI.color = Colours[i];
                if (GUILayout.Button(ships[i].View.Identifier))
                    Select(i);
            }
            GUI.color = Color.white;
            if (GUILayout.Button("Масштаб"))
                Overview();
            GUILayout.EndHorizontal();
            var size = ship.Hull.Flight.Size;
            GUILayout.Label($"{ship.View.Identifier}   {size.z:g} × {size.x:g} × {size.y:g} м   |   " +
                $"Вперёд {speed.z:F1}   Боком {speed.x:F1}   Вверх {speed.y:F1} м/с   |   " +
                $"{pose.AngularVelocity.magnitude * Mathf.Rad2Deg:F1}°/с   |   {run.Movement.TimeSeconds:F2} с" +
                (run.Movement.Paused ? "   Пауза" : ""));
            GUILayout.Label("I/K вперёд/назад, J/L вбок, U/O вниз/вверх, B тормоз, стрелки и Z/C поворот, H разворот на 180°");
            GUILayout.Label("Tab выбрать, F следить, ПКМ и колесо орбита/зум, Esc общий масштаб, Space пауза, R сброс");
            GUILayout.EndArea();

            if (!overview)
                return;
            nameStyle ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            for (int i = 0; i < ships.Count; i++)
            {
                var entry = ships[i];
                var label = entry.View.transform.position + Vector3.forward * (entry.Hull.Flight.Size.z * 0.5f + 48f);
                var point = view.WorldToScreenPoint(label);
                GUI.color = Colours[i];
                GUI.Label(new Rect(point.x - 56, Screen.height - point.y - 20, 112, 22), entry.View.Identifier, nameStyle);
            }
            GUI.color = Color.white;
        }

        private Mesh Silhouette(Vector3 size, int shape)
        {
            // Different bow tapers retain the same X, Y and Z extents as the physical box.
            float bow = 0.18f + (shape % 4) * 0.15f;
            float shoulder = 0.42f - (shape / 2) * 0.12f;
            var outline = new Vector2[]
            {
                new(-0.4f, -0.5f), new(-0.5f, -0.25f), new(-0.5f, shoulder), new(-bow * 0.5f, 0.5f),
                new(bow * 0.5f, 0.5f), new(0.5f, shoulder), new(0.5f, -0.25f), new(0.4f, -0.5f)
            };
            var vertices = new Vector3[16];
            var triangles = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                var p = outline[i];
                vertices[i] = new Vector3(p.x * size.x, -size.y * 0.5f, p.y * size.z);
                vertices[i + 8] = new Vector3(p.x * size.x, size.y * 0.5f, p.y * size.z);
                int next = (i + 1) % 8;
                triangles.AddRange(new[] { i, next + 8, i + 8, i, next, next + 8 });
            }
            for (int i = 1; i < 7; i++)
                triangles.AddRange(new[] { 0, i + 1, i, 8, i + 8, i + 9 });
            var mesh = new Mesh { name = "Diagnostic hull", vertices = vertices, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            meshes.Add(mesh);
            return mesh;
        }

        private void AddMark(Transform parent, Vector3 position, Quaternion rotation, float size, Color colour)
        {
            var mark = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var collider = mark.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            mark.transform.SetParent(parent, false);
            mark.transform.SetLocalPositionAndRotation(position, rotation);
            mark.transform.localScale = new Vector3(size, size, size * 2.5f);
            Paint(mark.GetComponent<MeshRenderer>(), colour);
        }

        private void Render(Transform parent, Mesh mesh, Color colour)
        {
            parent.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            Paint(parent.gameObject.AddComponent<MeshRenderer>(), colour);
        }

        private void Paint(MeshRenderer renderer, Color colour)
        {
            renderer.sharedMaterial = material;
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", colour);
            renderer.SetPropertyBlock(properties);
        }

        private void OnDestroy()
        {
            run?.Dispose();
            foreach (var mesh in meshes)
                Destroy(mesh);
        }
    }
}
