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
        private readonly MaterialPropertyBlock flash = new();
        private float flashUntil;
        private Color flashColor;

        public ShipMotor Motor { get; }
        public CameraTarget Target { get; }
        public Color SideColor { get; }
        internal Bounds LocalBounds => mesh.bounds;

        public CombatShipView(Transform parent, Material unlit, ShipMotor motor, Color sideColor,
            bool bluntHull = false)
        {
            Motor = motor;
            SideColor = sideColor;
            var snapshot = motor.Snapshot;
            var profile = snapshot.Stats.Motion;
            root = new GameObject($"{snapshot.Side} hull");
            root.transform.SetParent(parent, false);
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
            renderer.sharedMaterials = palette;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var target = new GameObject($"{snapshot.Side} #{snapshot.Id.Value}");
            target.transform.SetParent(root.transform, false);
            target.transform.localScale = new Vector3(profile.RadiusMetres * 2f, profile.RadiusMetres * 2f,
                profile.LengthMetres);
            Target = target.AddComponent<CameraTarget>();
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
