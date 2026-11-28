using System;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.MovementTestArena;
using FleetSurvival.Presentation;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed class CombatShipView : IDisposable
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material[] palette;
        private readonly MeshRenderer renderer;
        private readonly bool bluntHull;
        private readonly Mesh weaponMesh;
        private readonly Vector3? box;
        private WeaponMount[] mounts;
        private Transform[] barrels;
        private GameObject weapons;
        private readonly MaterialPropertyBlock flash = new();
        private float flashUntil;
        private Color flashColor;

        public ShipMotor Motor { get; }
        public CameraTarget Target { get; }
        public Color SideColor { get; }
        internal Bounds LocalBounds => mesh.bounds;

        public CombatShipView(Transform parent, Material unlit, ShipMotor motor, Color sideColor,
            bool bluntHull = false, WeaponMount[] mounts = null, Mesh weaponMesh = null, Vector3? box = null)
        {
            Motor = motor;
            SideColor = sideColor;
            this.bluntHull = bluntHull;
            this.weaponMesh = weaponMesh;
            this.box = box;
            var snapshot = motor.Snapshot;
            var profile = snapshot.Stats.Motion;
            root = new GameObject($"{snapshot.Side} hull");
            root.transform.SetParent(parent, false);
            if (box is Vector3 size)
            {
                mesh = CreateWeaponMesh();
                mesh.name = "Dreadnought hull";
                var vertices = mesh.vertices;
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] = Vector3.Scale(vertices[i], size);
                mesh.vertices = vertices;
                mesh.RecalculateBounds();
            }
            else
                mesh = MovementArenaView.CreateHull(profile, bluntHull);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;

            palette = new[]
            {
                Paint(unlit, Color.Lerp(sideColor, Color.white, 0.55f)),
                Paint(unlit, sideColor),
                Paint(unlit, sideColor * 0.48f),
                Paint(unlit, Color.Lerp(sideColor, Color.white, 0.25f)),
                Paint(unlit, sideColor * 0.65f)
            };
            renderer = root.AddComponent<MeshRenderer>();
            if (box.HasValue)
                renderer.sharedMaterial = palette[1];
            else
                renderer.sharedMaterials = palette;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var target = new GameObject($"{snapshot.Side} #{snapshot.Id.Value}");
            target.transform.SetParent(root.transform, false);
            target.transform.localScale = box ?? new Vector3(profile.RadiusMetres * 2f, profile.RadiusMetres * 2f,
                profile.LengthMetres);
            Target = target.AddComponent<CameraTarget>();
            SetWeapons(mounts);
        }

        internal void SetWeapons(WeaponMount[] mounts)
        {
            if (this.mounts == mounts)
                return;
            if (weapons != null)
            {
                weapons.SetActive(false);
                Object.Destroy(weapons);
                weapons = null;
            }
            this.mounts = mounts;
            if (mounts == null || mounts.Length == 0)
                return;

            weapons = new GameObject("Weapon mounts");
            weapons.transform.SetParent(root.transform, false);
            barrels = new Transform[mounts.Length];
            for (int i = 0; i < mounts.Length; i++)
            {
                var spec = mounts[i].Spec;
                bool turret = spec.Traverse == WeaponTraverse.Turret;
                if (!spec.AdditionalBarrel)
                {
                    var baseSize = turret ? new Vector3(3.5f, 2.7f, 3.5f)
                        : Vector3.one * (bluntHull ? 2f : 1.05f);
                    if (box.HasValue)
                        baseSize = new Vector3(45f, 20f, 34f);
                    var basePosition = box.HasValue
                        ? spec.Pivot + Vector3.right * 8f
                        : spec.InstallationPivot - (turret ? Vector3.up * 1.25f : Vector3.zero);
                    AddWeaponPart(turret ? "Turret base" : "Gimbal base", basePosition, baseSize, weaponMesh, palette[2]);
                }
                float width = box.HasValue ? 6f : turret ? 0.85f : bluntHull ? 0.65f : 0.42f;
                barrels[i] = AddWeaponPart("Barrel", spec.Pivot, new Vector3(width, width, spec.BarrelLength),
                    weaponMesh, palette[0]);
            }
        }

        private Transform AddWeaponPart(string name, Vector3 position, Vector3 scale, Mesh shape, Material paint)
        {
            var part = new GameObject(name);
            var transform = part.transform;
            transform.SetParent(weapons.transform, false);
            transform.localPosition = position;
            transform.localScale = scale;
            part.AddComponent<MeshFilter>().sharedMesh = shape;
            var display = part.AddComponent<MeshRenderer>();
            display.sharedMaterial = paint;
            display.shadowCastingMode = ShadowCastingMode.Off;
            return transform;
        }

        internal static Mesh CreateWeaponMesh()
        {
            var mesh = new Mesh { name = "Weapon mount box" };
            mesh.vertices = new[]
            {
                new Vector3(-.5f, -.5f, -.5f), new Vector3(.5f, -.5f, -.5f),
                new Vector3(.5f, .5f, -.5f), new Vector3(-.5f, .5f, -.5f),
                new Vector3(-.5f, -.5f, .5f), new Vector3(.5f, -.5f, .5f),
                new Vector3(.5f, .5f, .5f), new Vector3(-.5f, .5f, .5f)
            };
            mesh.triangles = new[]
            {
                0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4,
                3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Flash(bool hull)
        {
            flashColor = hull ? new Color(1f, 0.18f, 0.12f) : new Color(0.1f, 1f, 1f);
            flashUntil = Time.unscaledTime + 0.45f;
        }

        public void Render(bool hideHull = false)
        {
            renderer.enabled = !hideHull;
            var snapshot = Motor.Snapshot;
            root.transform.SetPositionAndRotation(snapshot.Kinematics.Position, snapshot.Kinematics.Orientation);
            if (weapons != null)
            {
                if (weapons.activeSelf == hideHull)
                    weapons.SetActive(!hideHull);
                if (!hideHull)
                    for (int i = 0; i < barrels.Length; i++)
                    {
                        var mount = mounts[i];
                        var direction = mount.HullDirection;
                        barrels[i].SetLocalPositionAndRotation(mount.Spec.Pivot +
                            direction * (mount.Spec.BarrelLength * 0.5f), Quaternion.LookRotation(direction, mount.Spec.Frame * Vector3.up));
                    }
            }
            bool alive = snapshot.Resources.LifeStatus == ShipLifeStatus.Alive;
            Target.enabled = alive;
            if (!alive)
            {
                flash.SetColor(BaseColor, new Color(0.25f, 0.073f, 0.064f));
                renderer.SetPropertyBlock(flash);
            }
            else if (Time.unscaledTime < flashUntil)
            {
                flash.SetColor(BaseColor, flashColor);
                renderer.SetPropertyBlock(flash);
            }
            else
            {
                renderer.SetPropertyBlock(null);
            }
        }

        public void Dispose()
        {
            root.SetActive(false);
            Object.Destroy(root);
            Object.Destroy(mesh);
            foreach (var material in palette)
                Object.Destroy(material);
        }

        private static Material Paint(Material source, Color color)
        {
            var material = new Material(source);
            material.SetColor(BaseColor, color);
            return material;
        }
    }
}
