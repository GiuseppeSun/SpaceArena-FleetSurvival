using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool pickingTarget;
        private void DrawTactics()
        {
            var ev = Event.current;
            var point = ev.mousePosition;
            bool canvas = point.x > Deck.xMax && point.y > Deck.y;
            Vector2 ScreenPoint(Entry e)
            {
                var p = view.WorldToScreenPoint(e.View.Center);
                return p.z <= 0 ? new Vector2(-10000, -10000) : new Vector2(p.x, Screen.height - p.y) / UiScale;
            }
            if (planning && Living(anchorId) == null) planning = false;
            if (ev.type == EventType.MouseDown && canvas)
            {
                if (ev.button == 1) planning = dragging = pickingTarget = false;
                else if (ev.button == 0 && planning)
                {
                    var plane = new Plane(Vector3.up, Living(anchorId).View.Center);
                    var ray = view.ScreenPointToRay(new Vector3(point.x * UiScale, Screen.height - point.y * UiScale));
                    positioned = plane.Raycast(ray, out float distance);
                    if (positioned) destination = ray.GetPoint(distance);
                    else feedback = T("layers.1");
                }
                else if (ev.button == 0) { boxStart = point; dragging = true; }
            }
            if (dragging)
            {
                var min = Vector2.Min(boxStart, point);
                var size = Vector2.Max(boxStart, point) - min;
                var box = new Rect(min, size);
                Fill(min.x, min.y, size.x, size.y, new Color(.2f, .8f, 1, .2f));
                if (ev.type == EventType.MouseUp)
                {
                    dragging = false;
                    if (size.magnitude > 6) Choose(AlliesAlive.Where(e => box.Contains(ScreenPoint(e))));
                    else
                    {
                        var nearest = ships.Where(e => e.View.isActiveAndEnabled)
                            .OrderBy(e => Vector2.Distance(point, ScreenPoint(e))).FirstOrDefault();
                        if (nearest != null && Vector2.Distance(point, ScreenPoint(nearest)) < 22)
                        {
                            targetId = Number(nearest);
                            if (!pickingTarget && nearest.Motor.Snapshot.Side == ShipSide.Player) Choose(new[] { nearest });
                            pickingTarget = false;
                        }
                    }
                }
            }
            if (planning && positioned) destination.y = Living(anchorId).View.Center.y + altitude;
            if (ev.type != EventType.Repaint) return;
            foreach (var e in Chosen)
            {
                Vector2 p = ScreenPoint(e);
                Fill(p.x - 12, p.y - 14, 24, 2, Aqua);
            }
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            if (planning)
            {
                Vector3 center = Living(anchorId).View.Center;
                for (int i = -10; i <= 10; i++)
                {
                    var h = center + Vector3.right * (500 * i);
                    var v = center + Vector3.forward * (500 * i);
                    var c = new Color(.25f, .65f, .9f, .28f);
                    DrawBarrelSegment(h - Vector3.forward * 5000, h + Vector3.forward * 5000, c, 1);
                    DrawBarrelSegment(v - Vector3.right * 5000, v + Vector3.right * 5000, c, 1);
                }
                if (positioned)
                {
                    var flat = destination - altitude * Vector3.up;
                    DrawOrderPoint(center, flat, Aqua);
                    DrawOrderPoint(flat, destination, Amber);
                }
            }
            foreach (var e in Chosen)
            {
                var ship = e.Motor.Snapshot;
                var rotation = ship.Kinematics.Orientation;
                foreach (var mount in e.Battery.Mounts)
                {
                    if (mount.EquippedCount == 0) continue;
                    var m = mount.Definition;
                    var origin = e.View.Center + rotation * m.Position;
                    float radius = mount.EquippedWeapon.Stats.RangeMetres;
                    if (ranges) Ring(origin, radius, Aqua);
                    if (!cones) continue;
                    var basis = rotation * m.Orientation;
                    bool gun = m.Kind == InstallationKind.Gimbal;
                    float angle = gun ? m.ConeHalfAngle : m.AzimuthLimit;
                    for (int axis = 0; axis < 2; axis++)
                    {
                        var prev = origin;
                        for (int i = 0; i <= 24; i++)
                        {
                            float a = axis == 0 || gun ? Mathf.Lerp(-angle, angle, i / 24f) :
                                Mathf.Lerp(m.MinimumElevation, m.MaximumElevation, i / 24f);
                            var next = origin + basis * Quaternion.AngleAxis(a, axis == 0 ? Vector3.up : Vector3.left)
                                * Vector3.forward * radius;
                            DrawBarrelSegment(prev, next, Amber, 1);
                            prev = next;
                        }
                        DrawBarrelSegment(prev, origin, Amber, 1);
                    }
                }
                for (int i = 0; i < weaponRun.Modules.Count; i++)
                {
                    var module = weaponRun.Modules.SnapshotAt(i);
                    if (!module.Active || module.Carrier != ship.Id) continue;
                    bool pd = module.Model.Kind == P3ModuleKind.PointDefense;
                    if (pd ? defense : repairs) Ring(ship.Kinematics.Position + rotation * module.Model.Stats.LocalPoint, module.Model.Stats.Radius, pd ? Color.magenta : Color.green);
                }
            }
            GUI.matrix = matrix;

            void Ring(Vector3 center, float radius, Color c)
            {
                var prev = center + Vector3.right * radius;
                for (int i = 1; i <= 48; i++)
                {
                    var next = center + Quaternion.Euler(0, i * 7.5f, 0) * Vector3.right * radius;
                    DrawBarrelSegment(prev, next, c, 1);
                    prev = next;
                }
            }
        }
    }
}
