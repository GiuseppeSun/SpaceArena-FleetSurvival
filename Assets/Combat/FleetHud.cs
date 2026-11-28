using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Presentation;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class FleetHud
    {
        private static readonly Color Ally = new(0.31f, 1f, 0.40f);
        private static readonly Color Enemy = new(1f, 0.29f, 0.28f);
        private static readonly Color Shield = new(0.39f, 0.83f, 1f);
        private static readonly Color LabelBackground = new(0.015f, 0.025f, 0.045f, 0.86f);
        private readonly CombatShipView[] views;
        private readonly Readout[] readouts;
        private GUIStyle numberStyle;

        internal sealed class Readout
        {
            internal readonly GUIContent Shield = new(), Hull = new();
            private int previousShield = -1, previousHull = -1;

            internal void Update(ShipResources resources)
            {
                int shield = Mathf.RoundToInt(resources.Shield * 10f);
                int hull = Mathf.RoundToInt(resources.Hull * 10f);
                if (shield != previousShield)
                {
                    Shield.text = $"{shield * 0.1f:0.#} MJ";
                    previousShield = shield;
                }
                if (hull != previousHull)
                {
                    Hull.text = $"{hull * 0.1f:0.#}";
                    previousHull = hull;
                }
            }
        }

        internal FleetHud(CombatShipView[] views)
        {
            this.views = views;
            readouts = new Readout[views.Length];
            for (int i = 0; i < readouts.Length; i++)
                readouts[i] = new Readout();
        }

        internal void Draw(Camera camera, CameraTarget selected, ShipMotor hidden)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            numberStyle ??= new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset()
            };
            var color = GUI.color;
            int selectedIndex = -1;
            for (int i = 0; i < views.Length; i++)
            {
                if (views[i].Target == selected)
                    selectedIndex = i;
                else
                    DrawShip(i, camera, hidden, false);
            }
            if (selectedIndex >= 0)
                DrawShip(selectedIndex, camera, hidden, true);
            GUI.color = color;
        }

        private void DrawShip(int index, Camera camera, ShipMotor hidden, bool selected)
        {
            var view = views[index];
            var ship = view.Motor.Snapshot;
            if (view.Motor == hidden || !TryProject(camera, view.LocalBounds, ship, out var frame))
                return;

            Color team = ship.Side == ShipSide.Player ? Ally : Enemy;
            float thickness = selected ? 2f : 1f;
            float length = Mathf.Min(frame.width, frame.height) * (selected ? 0.39f : 0.27f);
            GUI.color = new Color(team.r, team.g, team.b, selected ? 1f : 0.82f);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side < 0 ? frame.xMin : frame.xMax - thickness;
                float xBar = side < 0 ? x : frame.xMax - length;
                Fill(xBar, frame.yMin, length, thickness);
                Fill(xBar, frame.yMax - thickness, length, thickness);
                Fill(x, frame.yMin, thickness, length);
                Fill(x, frame.yMax - length, thickness, length);
            }

            var readout = readouts[index];
            readout.Update(ship.Resources);
            float shieldWidth = numberStyle.CalcSize(readout.Shield).x;
            float hullWidth = numberStyle.CalcSize(readout.Hull).x;
            float labelWidth = shieldWidth + hullWidth + 14f;
            float labelX = Mathf.Clamp(frame.center.x - labelWidth * 0.5f, 0f, Screen.width - labelWidth);
            float labelY = Mathf.Max(0f, frame.yMin - 20f);
            GUI.color = LabelBackground;
            Fill(labelX, labelY, labelWidth, 17f);
            GUI.color = Color.white;
            numberStyle.normal.textColor = Shield;
            GUI.Label(new Rect(labelX + 4f, labelY + 1f, shieldWidth, 16f), readout.Shield, numberStyle);
            numberStyle.normal.textColor = Ally;
            GUI.Label(new Rect(labelX + shieldWidth + 10f, labelY + 1f, hullWidth, 16f), readout.Hull, numberStyle);
        }

        internal static bool TryProject(Camera camera, Bounds localBounds, ShipSnapshot ship, out Rect frame)
        {
            frame = default;
            if (ship.Resources.LifeStatus != ShipLifeStatus.Alive)
                return false;
            var pose = ship.Kinematics;
            var center = camera.WorldToScreenPoint(pose.Position + pose.Orientation * localBounds.center);
            if (center.z <= camera.nearClipPlane || center.z >= camera.farClipPlane)
                return false;

            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            var extents = localBounds.extents;
            var localToWorld = Matrix4x4.TRS(pose.Position, pose.Orientation, Vector3.one);
            var eye = camera.transform;
            for (int i = 0; i < 8; i++)
            {
                var offset = new Vector3((i & 1) == 0 ? -extents.x : extents.x,
                    (i & 2) == 0 ? -extents.y : extents.y, (i & 4) == 0 ? -extents.z : extents.z);
                var world = localToWorld.MultiplyPoint3x4(localBounds.center + offset);
                float depth = Vector3.Dot(eye.forward, world - eye.position);
                world += eye.forward * Mathf.Max(0f, camera.nearClipPlane - depth);
                var point = (Vector2)camera.WorldToScreenPoint(world);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var screen = camera.pixelRect;
            if (max.x < screen.xMin || min.x > screen.xMax || max.y < screen.yMin || min.y > screen.yMax)
                return false;
            float width = Mathf.Clamp(max.x - min.x + 8f, 20f, 180f);
            float height = Mathf.Clamp(max.y - min.y + 8f, 17f, 140f);
            frame = new Rect((min.x + max.x - width) * 0.5f,
                Screen.height - (min.y + max.y + height) * 0.5f, width, height);
            return true;
        }

        private static void Fill(float x, float y, float width, float height) =>
            GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
    }
}
