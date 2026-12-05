using System;
using System.Globalization;
using FleetSurvival.Ballistics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private P3WeaponRun weaponRun;
        private GunTrails weaponTrails;
        private bool showWeapons;
        private int selectedMount, selectedCalibre;
        private string aimAzimuth = "0", aimElevation = "0", equipMessage = "";
        private Vector2 weaponScroll;

        private void InitializeWeapons(Entry entry)
        {
            entry.Battery = weaponRun.Attach(entry.Motor, entry.Hull.Class, entry.Hull.Installations);
            var models = SurvivalCatalog.Stock.DiagnosticWeapons.Models;
            foreach (var mount in entry.Battery.Mounts)
                for (int i = 0; i < mount.Definition.Barrels; i++)
                    weaponRun.Equip(mount, i, models[(int)mount.Definition.Calibre]);
        }

        private void DisposeWeapons()
        {
            if (weaponTrails != null)
            {
                weaponRun.FlightsAdvanced -= weaponTrails.Capture;
                weaponTrails.Dispose();
                weaponTrails = null;
            }
            weaponRun?.Dispose();
            weaponRun = null;
        }

        private void ResetWeaponPanel()
        {
            selectedMount = 0;
            weaponScroll = Vector2.zero;
            equipMessage = "";
            aimAzimuth = aimElevation = "0";
        }

        private void OnApplicationFocus(bool focused)
        {
            if (previewTraceUnattended)
                return;
            if (pilot != null)
            {
                if (!focused)
                    previewPanelSteps = 0;
                pilot.SetFocus(focused);
                return;
            }
            if (!focused)
            {
                fireHeld = false;
                weaponRun?.CancelManual(loseControl: true);
            }
        }

        private void TogglePause()
        {
            fireHeld = false;
            if (pilot != null)
            {
                previewPanelSteps = 0;
                pilot.SetPaused(!run.Movement.Paused);
                return;
            }
            weaponRun.CancelManual();
            run.Movement.Paused = !run.Movement.Paused;
        }

        private void DrawWeapons(Entry ship)
        {
            var mounts = ship.Battery.Mounts;
            var mount = mounts[selectedMount];
            var definition = mount.Definition;
            var snapshot = ship.Motor.Snapshot;
            float height = Mathf.Min(455, Screen.height - 155);
            GUILayout.BeginArea(new Rect(16, 82, Mathf.Min(560, Screen.width - 32), height), GUI.skin.box);
            GUILayout.Label($"Диагностическое вооружение   |   {snapshot.P3WeaponEnergyMJ:F2} МДж");
            weaponScroll = GUILayout.BeginScrollView(weaponScroll, GUILayout.Height(Mathf.Min(115, height * 0.24f)));
            for (int i = 0; i < mounts.Count; i++)
            {
                var item = mounts[i];
                var spec = item.Definition;
                if (GUILayout.Button($"{(i == selectedMount ? "●" : "○")} {spec.Id}   {Kind(spec.Kind)} {spec.Calibre}   " +
                    $"{item.EquippedCount}/{spec.Barrels}   {spec.DegreesPerSecond:g}°/с") && i != selectedMount)
                {
                    selectedMount = i;
                    equipMessage = "";
                }
            }
            GUILayout.EndScrollView();

            var models = SurvivalCatalog.Stock.DiagnosticWeapons.Models;
            selectedCalibre = GUILayout.SelectionGrid(selectedCalibre, new[] { "S", "M", "L", "XL" }, 4);
            GUILayout.Label($"Слоты {definition.Id}   |   занято {mount.EquippedCount}, свободно {definition.Barrels - mount.EquippedCount}");
            for (int slot = 0; slot < definition.Barrels; slot++)
            {
                GUILayout.BeginHorizontal();
                var installed = mount.At(slot);
                GUILayout.Label($"{slot + 1}. {installed?.Model.Name ?? "Свободен"}");
                if (GUILayout.Button("Оснастить", GUILayout.Width(90)))
                    equipMessage = weaponRun.Equip(mount, slot, models[selectedCalibre])
                        ? "Орудие установлено" : "Оснащение отклонено: проверьте калибр и однородность";
                if (GUILayout.Button("Снять", GUILayout.Width(65)))
                {
                    weaponRun.Equip(mount, slot, null);
                    equipMessage = "Слот освобождён";
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(equipMessage);

            GUILayout.BeginHorizontal();
            aimAzimuth = ResourceField("Азимут", aimAzimuth);
            aimElevation = ResourceField("Угол места", aimElevation);
            if (pilot == null && GUILayout.Button("Навести", GUILayout.Width(75)))
            {
                if (TryAimAngles(aimAzimuth, aimElevation, out var desiredAngles))
                {
                    mount.Geometry(snapshot.Kinematics, out var pivot, out var frame);
                    mount.Target = pivot + frame * P3MountAim.Direction(desiredAngles.x, desiredAngles.y) * 950f;
                }
                else
                    mount.Target = null;
            }
            GUILayout.EndHorizontal();

            var angles = P3MountAim.Angles(mount.LocalAim);
            GUILayout.Label($"Наведение {angles.x:F1}°, {angles.y:F1}°   |   {Status(mount.AimStatus)}   |   " +
                $"{(mount.Ready(run.Movement.StepNumber) ? "Готов" : "Не готов")}   |   залп {mount.CostMJ:g} МДж");
            GUILayout.BeginHorizontal();
            bool manual = GUILayout.Toggle(ship.Battery.Piloted, "Ручной режим");
            if (manual != ship.Battery.Piloted)
            {
                if (pilot != null)
                    TogglePilot(ship);
                else
                    ship.Battery.Piloted = manual;
            }
            var origin = ship.Battery.AllowedOrigin(mount);
            using (new GuiEnabled(pilot == null && origin == ShotOrigin.Automatic))
                mount.RepeatAutomatic = GUILayout.Toggle(mount.RepeatAutomatic, "Автоогонь");
            if (pilot == null && GUILayout.Button(origin == ShotOrigin.Manual ? "Ручной спуск" : "Авто: один залп"))
                if (origin != ShotOrigin.Manual || !run.Movement.Paused)
                    ship.Battery.Request(selectedMount, origin);
            if (run.Movement.Paused && GUILayout.Button("Оружейный шаг"))
                StepWeapons();
            GUILayout.EndHorizontal();
            GUILayout.Label($"Попытка: {Status(mount.LastAttempt)}   |   последний залп: {mount.LastVolley?.Projectiles.Count ?? 0} снар.");
            GUILayout.EndArea();

            DrawWeaponMarkers(ship, mount);
        }

        internal static bool TryAimAngles(string azimuth, string elevation, out Vector2 angles)
        {
            angles = default;
            if (!TryNumber(azimuth, out double yaw) || !TryNumber(elevation, out double pitch) ||
                !double.IsFinite(yaw) || !double.IsFinite(pitch) || Math.Abs(yaw) > 180 || Math.Abs(pitch) > 90)
                return false;
            angles = new Vector2((float)yaw, (float)pitch);
            return true;
        }

        private void StepWeapons()
        {
            if (pilot is { Focused: false })
                return;
            pilot?.SetInterfaceCapture(true);
            run.Movement.Paused = false;
            try
            {
                do { run.AdvanceStep(); }
                while (!run.Movement.Paused && run.Movement.StepNumber % WeaponBattery.UpdateTicks != 0);
            }
            finally { run.Movement.Paused = true; }
        }

        private void DrawWeaponMarkers(Entry ship, P3Mount mount)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var pose = ship.Motor.Snapshot.Kinematics;
            for (int slot = 0; slot < mount.Definition.Barrels; slot++)
            {
                var (breech, muzzle, direction) = mount.Barrel(pose, slot);
                bool equipped = mount.At(slot) != null;
                DrawBarrelSegment(breech, muzzle, equipped ? Color.cyan : Color.gray, 3f);
                if (equipped)
                    DrawBarrelSegment(muzzle, muzzle + direction * 45f, new Color(0.35f, 0.85f, 1f, 0.6f), 1f);
            }
            if (mount.Target is Vector3 target)
            {
                var point = view.WorldToScreenPoint(target);
                if (point.z > 0)
                    GUI.Label(new Rect(point.x - 6, Screen.height - point.y - 10, 25, 22), "+");
            }
        }

        private void DrawBarrelSegment(Vector3 start, Vector3 end, Color color, float width)
        {
            var a = view.WorldToScreenPoint(start);
            var b = view.WorldToScreenPoint(end);
            if (a.z <= 0 || b.z <= 0)
                return;
            var from = new Vector2(a.x, Screen.height - a.y);
            var line = new Vector2(b.x, Screen.height - b.y) - from;
            var matrix = GUI.matrix;
            var oldColor = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(line.y, line.x) * Mathf.Rad2Deg, from);
            GUI.color = color;
            GUI.DrawTexture(new Rect(from.x, from.y - width * 0.5f, line.magnitude, width), Texture2D.whiteTexture);
            GUI.color = oldColor;
            GUI.matrix = matrix;
        }

        private static string Kind(InstallationKind kind) => kind == InstallationKind.Gimbal ? "Кардан" : "Турель";

        private static string Status(P3ShotStatus status) => status switch
        {
            P3ShotStatus.None => "—",
            P3ShotStatus.Fired => "Залп выполнен",
            P3ShotStatus.Empty => "Установка пуста",
            P3ShotStatus.InvalidLoadout => "Некорректное оснащение",
            P3ShotStatus.Cooldown => "Перезарядка",
            P3ShotStatus.InvalidTarget => "Нет допустимой цели",
            P3ShotStatus.OutsideSector => "Цель вне сектора",
            P3ShotStatus.Traversing => "Поворот к цели",
            P3ShotStatus.SelfBlocked => "Свой корпус блокирует огонь",
            P3ShotStatus.NoEnergy => "Недостаточно энергии",
            P3ShotStatus.InvalidLaunch => "Снаряды не могут быть созданы",
            P3ShotStatus.InvalidOrigin => "Недопустимый источник спуска",
            _ => status.ToString()
        };

        private readonly struct GuiEnabled : IDisposable
        {
            private readonly bool previous;
            internal GuiEnabled(bool enabled)
            {
                previous = GUI.enabled;
                GUI.enabled = enabled && previous;
            }
            public void Dispose() => GUI.enabled = previous;
        }
    }
}
