using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Presentation;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class FleetHud
    {
        private const float Opacity = 0.7f;
        private static readonly Color Ally = new(0.31f, 1f, 0.40f, Opacity);
        private static readonly Color Enemy = new(1f, 0.29f, 0.28f, Opacity);
        private static readonly Color Shield = new(0.39f, 0.83f, 1f, Opacity);
        private static readonly Color Hull = new(0.20f, 1f, 0.22f, Opacity);
        private static readonly Color Track = new(0.04f, 0.07f, 0.11f, Opacity);
        private GUIStyle distanceStyle;

        private readonly struct Projection
        {
            internal readonly Camera Camera;
            internal readonly Vector3 EyePosition, EyeForward;
            internal readonly float Near, Far;
            internal readonly Rect PixelRect;
            internal readonly int ScreenHeight;

            internal Projection(Camera camera)
            {
                Camera = camera;
                var eye = camera.transform;
                EyePosition = eye.position;
                EyeForward = eye.forward;
                Near = camera.nearClipPlane;
                Far = camera.farClipPlane;
                PixelRect = camera.pixelRect;
                ScreenHeight = Screen.height;
            }
        }

        internal void Draw(CombatShipView[] views, Camera camera, CameraTarget selected, ShipMotor hidden,
            string distance = null, FleetCommand commands = null, InstanceId controlled = default)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var color = GUI.color;
            var projection = new Projection(camera);
            int selectedIndex = -1;
            for (int i = 0; i < views.Length; i++)
            {
                if (views[i] == null)
                    continue;
                if (views[i].Target == selected)
                    selectedIndex = i;
                else
                    DrawShip(views[i], projection, hidden, false, null, commands, controlled);
            }
            if (selectedIndex >= 0)
                DrawShip(views[selectedIndex], projection, hidden, true, distance, commands, controlled);
            GUI.color = color;
        }

        private void DrawShip(CombatShipView view, in Projection projection, ShipMotor hidden, bool selected, string distance,
            FleetCommand commands, InstanceId controlled)
        {
            var ship = view.Motor.Snapshot;
            if (view.Motor == hidden || ship.Resources.LifeStatus != ShipLifeStatus.Alive ||
                !TryProject(projection, view.LocalBounds, ship.Kinematics, out var frame))
                return;

            float thickness = selected ? 2f : 1f;
            float length = Mathf.Min(frame.width, frame.height) * (selected ? 0.39f : 0.27f);
            GUI.color = ship.Side == ShipSide.Player ? Ally : Enemy;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side < 0 ? frame.xMin : frame.xMax - thickness;
                float xBar = side < 0 ? x : frame.xMax - length;
                Fill(xBar, frame.yMin, length, thickness);
                Fill(xBar, frame.yMax - thickness, length, thickness);
                Fill(x, frame.yMin, thickness, length);
                Fill(x, frame.yMax - length, thickness, length);
            }

            var fractions = ResourceFractions(ship);
            float width = Mathf.Clamp(frame.width * 0.7f, 18f, 56f);
            float xMin = frame.center.x - width * 0.5f;
            DrawBar(xMin, frame.yMin - 10f, width, fractions.x, Shield);
            DrawBar(xMin, frame.yMin - 6f, width, fractions.y, Hull);
            if (commands != null)
            {
                if (commands.IsSelected(ship.Id))
                {
                    GUI.color = new Color(0.26f, 0.92f, 1f);
                    Fill(frame.xMin, frame.yMax + 2f, frame.width, 2f);
                }
                if (selected || ship.Id == controlled)
                {
                    GUI.color = ship.Id == controlled ? new Color(1f, 0.8f, 0.36f) : Color.white;
                    string marker = ship.Id == controlled ? selected ? "Цель · Пилот" : "Пилот" : "Цель";
                    GUI.Box(new Rect(frame.center.x - 44f, frame.yMin - 32f, 88f, 20f), marker);
                }
            }
            if (distance == null)
                return;
            distanceStyle ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter };
            GUI.color = Color.white;
            GUI.Box(new Rect(frame.center.x - 42f, frame.yMax + 5f, 84f, 21f), distance, distanceStyle);
        }

        internal static Vector2 ResourceFractions(in ShipSnapshot ship) =>
            new(ship.Stats.MaxShield > 0f ? Mathf.Clamp01(ship.Resources.Shield / ship.Stats.MaxShield) : 0f,
                Mathf.Clamp01(ship.Resources.Hull / ship.Stats.MaxHull));

        private static void DrawBar(float x, float y, float width, float fraction, Color fill)
        {
            float filled = width * fraction;
            if (filled > 0f)
            {
                GUI.color = fill;
                Fill(x, y, filled, 3f);
            }
            if (filled < width)
            {
                GUI.color = Track;
                Fill(x + filled, y, width - filled, 3f);
            }
        }

        internal static bool TryProject(Camera camera, Bounds localBounds, ShipSnapshot ship, out Rect frame)
        {
            if (ship.Resources.LifeStatus != ShipLifeStatus.Alive)
            {
                frame = default;
                return false;
            }
            return TryProject(new Projection(camera), localBounds, ship.Kinematics, out frame);
        }

        private static bool TryProject(in Projection projection, Bounds localBounds, in ShipKinematics pose, out Rect frame)
        {
            frame = default;
            var camera = projection.Camera;
            var center = camera.WorldToScreenPoint(pose.Position + pose.Orientation * localBounds.center);
            if (center.z <= projection.Near || center.z >= projection.Far)
                return false;

            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            var extents = localBounds.extents;
            var localToWorld = Matrix4x4.TRS(pose.Position, pose.Orientation, Vector3.one);
            for (int i = 0; i < 8; i++)
            {
                var offset = new Vector3((i & 1) == 0 ? -extents.x : extents.x,
                    (i & 2) == 0 ? -extents.y : extents.y, (i & 4) == 0 ? -extents.z : extents.z);
                var world = localToWorld.MultiplyPoint3x4(localBounds.center + offset);
                float depth = Vector3.Dot(projection.EyeForward, world - projection.EyePosition);
                world += projection.EyeForward * Mathf.Max(0f, projection.Near - depth);
                var point = (Vector2)camera.WorldToScreenPoint(world);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var screen = projection.PixelRect;
            if (max.x < screen.xMin || min.x > screen.xMax || max.y < screen.yMin || min.y > screen.yMax)
                return false;
            float width = Mathf.Clamp(max.x - min.x + 8f, 20f, 180f);
            float height = Mathf.Clamp(max.y - min.y + 8f, 17f, 140f);
            frame = new Rect((min.x + max.x - width) * 0.5f,
                projection.ScreenHeight - (min.y + max.y + height) * 0.5f, width, height);
            return true;
        }

        private static void Fill(float x, float y, float width, float height) =>
            GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
    }
}
