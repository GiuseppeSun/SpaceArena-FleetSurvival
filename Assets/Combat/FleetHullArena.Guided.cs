using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool showGuided, guidedManual, guidedMoving, withBackup, withThird, withAlly, withBase;
        private int guidedModel, guidedShooter = 1, guidedMount, guidedTarget = 2,
            guidedBackup, guidedThird = 3, guidedAlly = 4;
        private int armedGuidedShooter = -1, armedGuidedMount, armedGuidedTarget, guidedSelected;
        private int guidedExplosions;
        private GuidedFuse guidedFuse = GuidedFuse.Proximity;
        private string guidedNote = "", guidedDamage = "25", guidedStart = "0", guidedSideSpeed = "18";
        private string guidedRadius = "300", guidedProximity = "65", guidedShield = "6000",
            guidedHull = "12000", guidedLife = "10", guidedPath = "4800";
        private readonly string[] guidedZ = { "1250", "1550", "2200", "1160", "1160" };
        private readonly string[] guidedX = { "0", "35", "-70", "125", "-145" };
        private readonly List<GuidedSnapshot> inspectedFlights = new();
        private readonly List<GuidedImpact> guidedImpacts = new();
        private readonly Vector3[] guidedOffsets = new Vector3[5];
        private Vector3 guidedCarrierPosition, guidedTargetVelocity;
        private Vector2 guidedScroll;
        private float guidedOverviewSize;
        private FlightEnd? lastGuidedEnd;
        private GuidedExplosion? lastGuidedExplosion;

        private void ResetGuidedMarkers()
        {
            armedGuidedShooter = -1;
            guidedSelected = guidedExplosions = 0;
            lastGuidedEnd = null;
            lastGuidedExplosion = null;
            guidedImpacts.Clear();
            inspectedFlights.Clear();
        }

        private int GuidedRole(int index)
        {
            if (index == guidedTarget) return 0;
            if (withBackup && index == guidedBackup) return 1;
            if (withThird && index == guidedThird) return 2;
            if (withAlly && index == guidedAlly) return 3;
            return -1;
        }

        private Vector3 GuidedPoint(int role)
        {
            var definition = SurvivalCatalog.Stock.FleetHulls.Ships[guidedShooter].Installations[guidedMount];
            return guidedCarrierPosition + definition.Position +
                definition.Orientation * (definition.TraversePivot + guidedOffsets[role]);
        }

        private ShipKinematics GuidedPose(int index, in ShipKinematics original)
        {
            if (index == guidedShooter)
                return new ShipKinematics(guidedCarrierPosition, Quaternion.identity, Vector3.zero, Vector3.zero);
            int role = GuidedRole(index);
            var position = role >= 0 ? GuidedPoint(role) : original.Position + Vector3.right * 8500;
            return new ShipKinematics(position, original.Orientation,
                role == 0 ? guidedTargetVelocity : Vector3.zero, Vector3.zero);
        }

        private ShipSide GuidedSide(int index) => GuidedRole(index) is >= 0 and <= 2 ? ShipSide.Enemy : ShipSide.Player;

        private void ArmGuidedScenario()
        {
            armedGuidedShooter = guidedShooter;
            armedGuidedMount = guidedMount;
            armedGuidedTarget = guidedTarget;
            weaponRun.GuidedFinished += end => lastGuidedEnd = end;
            weaponRun.Explosion += explosion =>
            {
                guidedExplosions++;
                lastGuidedExplosion = explosion;
                guidedImpacts.Clear();
            };
            weaponRun.ExplosionImpact += impact => guidedImpacts.Add(impact);
            if (guidedMoving)
                ships[guidedTarget].Motor.Command = new MovementCommand(
                    Vector3.right * Math.Sign(guidedTargetVelocity.x) * 0.4f, Vector3.zero);
            if (withBase)
            {
                var pose = new ShipKinematics(GuidedPoint(4), Quaternion.identity, Vector3.zero, Vector3.zero);
                run.AddShip(ships[0].Hull.Configuration, pose, ShipSide.Player, BaseFixtureSize);
                baseFixtureView = new GameObject("Диагностическая база");
                baseFixtureView.transform.SetParent(transform, false);
                baseFixtureView.transform.position = pose.Position;
                Render(baseFixtureView.transform, Silhouette(BaseFixtureSize, FleetHullClass.F), Color.white);
            }
            ApplyGuidedStats();
            ArmedGuidedMount.LockedTarget = ships[armedGuidedTarget].Motor.Snapshot.Id;
            run.Movement.Paused = true;
        }

        private P3Mount ArmedGuidedMount => ships[armedGuidedShooter].Battery.Mounts[armedGuidedMount];

        private void ResetGuidedScenario()
        {
            var roles = new HashSet<int> { guidedShooter };
            if (!roles.Add(guidedTarget) || withBackup && !roles.Add(guidedBackup) ||
                withThird && !roles.Add(guidedThird) || withAlly && !roles.Add(guidedAlly))
            {
                guidedNote = "Выберите отдельный корпус для каждой активной роли.";
                return;
            }
            if (!TryGuidedStats(out _) || !TryNumber(guidedStart, out double z) || !double.IsFinite(z) ||
                Math.Abs(z) >= weaponRun.Flights.ArenaRadius ||
                !TryNumber(guidedSideSpeed, out double speed) || !float.IsFinite((float)speed))
            {
                guidedNote = "Проверьте параметры боеприпаса и начальные условия.";
                return;
            }
            for (int i = 0; i < guidedOffsets.Length; i++)
            {
                if (!TryNumber(guidedX[i], out double x) || !TryNumber(guidedZ[i], out double distance) ||
                    !float.IsFinite((float)x) || !float.IsFinite((float)distance) ||
                    Math.Abs(x) > weaponRun.Flights.ArenaRadius || Math.Abs(distance) > weaponRun.Flights.ArenaRadius)
                {
                    guidedNote = "Введите координаты участников в метрах.";
                    return;
                }
                guidedOffsets[i] = new Vector3((float)x, 0, (float)distance);
            }

            guidedCarrierPosition = new Vector3(0, 0, (float)z);
            guidedTargetVelocity = guidedMoving ? Vector3.right * (float)speed : Vector3.zero;
            ResetFleet(guided: true);
        }

        private void FrameGuidedScenario()
        {
            var source = ships[armedGuidedShooter];
            var target = ships[armedGuidedTarget];
            var start = source.Motor.Snapshot.Kinematics.Position;
            var end = target.Motor.Snapshot.Kinematics.Position;
            var heading = Vector3.ProjectOnPlane(end - start, Vector3.up);
            var rotation = Quaternion.LookRotation(Vector3.down, heading.sqrMagnitude > 0.001f ? heading : Vector3.forward);
            float hullRadius = Mathf.Max(source.Hull.Flight.Size.magnitude, target.Hull.Flight.Size.magnitude) / 2;
            float sceneRadius = Vector3.Distance(start, end) / 2 + hullRadius;
            guidedOverviewSize = Mathf.Max(1290, 1130 / view.aspect, sceneRadius * 1.12f);
            var focus = (start + end) / 2 - rotation * Vector3.right * (guidedOverviewSize * view.aspect * 0.46f);
            view.transform.SetPositionAndRotation(focus + Vector3.up * 4200, rotation);
        }

        private bool TryGuidedStats(out P3WeaponStats stats)
        {
            stats = default;
            if (!TryNumber(guidedRadius, out float blast) || !TryNumber(guidedProximity, out float near) ||
                !TryNumber(guidedShield, out float shield) || !TryNumber(guidedHull, out float hull) ||
                !TryNumber(guidedLife, out float life) || !TryNumber(guidedPath, out float path))
                return false;
            var original = GuidedModel.BaseStats;
            var p = original.Guided.Value;
            var settings = new GuidedParameters(p.Family, guidedFuse, p.InitialSpeed, p.MaxSpeed, p.Acceleration,
                p.TurnRate, life, path, p.MaxHP, guidedFuse == GuidedFuse.Contact ? 0 : near, blast,
                p.ReacquireAngle, p.SaveWhenActive);
            stats = new P3WeaponStats(original.ShotCostMJ, original.RoundsPerMinute, original.RangeMetres,
                original.SpeedMetresPerSecond, shield, hull, guided: settings);
            return stats.IsValid;
        }

        private P3WeaponModel GuidedModel => SurvivalCatalog.Stock.GuidedWeapons.Models[guidedModel];

        private void ApplyGuidedStats()
        {
            if (!TryGuidedStats(out var stats))
            {
                guidedNote = "Проверьте параметры боеприпаса.";
                return;
            }
            var mount = ArmedGuidedMount;
            var model = GuidedModel;
            var ids = run.Movement.RunIds;
            var replacement = new P3InstalledWeapon[mount.Definition.Barrels];
            if (replacement.Length > long.MaxValue - ids.LastReserved)
            {
                guidedNote = "Исчерпан диапазон runtime ID.";
                return;
            }
            for (int i = 0; i < replacement.Length; i++)
                replacement[i] = new P3InstalledWeapon(new InstanceId(ids.LastReserved + 1 + i), model, stats);
            if (mount.TryEquip(replacement))
            {
                ids.Register(replacement[replacement.Length - 1].Id);
                guidedNote = $"Оснащено · {model.Name} · стволов {replacement.Length}";
            }
            else
                guidedNote = "Эта установка не совместима с калибром выбранной модели.";
        }

        private void DrawGuided()
        {
            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            GUILayout.BeginArea(new Rect(16, 82, Mathf.Min(630, Screen.width - 32),
                Mathf.Max(100, Screen.height - 98)), GUI.skin.box);
            guidedScroll = GUILayout.BeginScrollView(guidedScroll);
            GUILayout.Label("Управляемые боеприпасы P3");
            GUILayout.BeginHorizontal();
            int choice = Cycle("Модель", guidedModel, 2, GuidedModel.Name);
            if (choice != guidedModel)
            {
                guidedModel = choice;
                var p = GuidedModel.BaseStats.Guided.Value;
                guidedFuse = p.Fuse;
                guidedProximity = (p.ProximityRadius > 0 ? p.ProximityRadius : 65).ToString("G");
                guidedLife = p.Lifetime.ToString("G");
                guidedPath = p.MaxPath.ToString("G");
                if (guidedModel == 1 && guidedShooter < 4)
                {
                    guidedShooter = 4;
                    guidedMount = 7;
                }
            }
            int source = Cycle("Носитель", guidedShooter, hulls.Count, HullName(guidedShooter));
            if (source != guidedShooter)
            {
                guidedShooter = source;
                guidedMount = 0;
            }
            var mounts = hulls[guidedShooter].Installations;
            guidedMount = Cycle("Установка", guidedMount, mounts.Count, mounts[guidedMount].Id.Value);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            guidedStart = ResourceField("Носитель Z", guidedStart);
            guidedMoving = GUILayout.Toggle(guidedMoving, "Цель движется");
            guidedSideSpeed = ResourceField("Боковая, м/с", guidedSideSpeed);
            GUILayout.EndHorizontal();
            DrawGuidedRole("Цель", ref guidedTarget, 0);
            DrawGuidedOptionalRole("Вторая цель", ref guidedBackup, ref withBackup, 1);
            DrawGuidedOptionalRole("Третья цель", ref guidedThird, ref withThird, 2);
            DrawGuidedOptionalRole("Союзник", ref guidedAlly, ref withAlly, 3);
            GUILayout.BeginHorizontal();
            withBase = GUILayout.Toggle(withBase, "Союзная база");
            DrawGuidedOffset(4);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(guidedFuse == GuidedFuse.Contact ? "Контактный" : "По близости"))
                guidedFuse = guidedFuse == GuidedFuse.Contact ? GuidedFuse.Proximity : GuidedFuse.Contact;
            guidedProximity = ResourceField("Близость, м", guidedProximity);
            guidedRadius = ResourceField("AoE, м", guidedRadius);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            guidedShield = ResourceField("Урон, Ф", guidedShield);
            guidedHull = ResourceField("Урон, HP", guidedHull);
            guidedLife = ResourceField("TTL, с", guidedLife);
            guidedPath = ResourceField("Путь, м", guidedPath);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Расставить и оснастить"))
                ResetGuidedScenario();

            if (armedGuidedShooter >= 0)
                DrawGuidedControls();
            GUILayout.Label(guidedNote);
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            DrawGuidedMarkers();
        }

        private static string HullName(int index) =>
            SurvivalCatalog.Stock.FleetHulls.Ships[index].Configuration.Hull.DisplayName;

        private void DrawGuidedRole(string label, ref int hull, int role)
        {
            GUILayout.BeginHorizontal();
            hull = Cycle(label, hull, ships.Count, HullName(hull));
            DrawGuidedOffset(role);
            GUILayout.EndHorizontal();
        }

        private void DrawGuidedOptionalRole(string label, ref int hull, ref bool enabled, int role)
        {
            GUILayout.BeginHorizontal();
            enabled = GUILayout.Toggle(enabled, label, GUILayout.Width(110));
            using (new GuiEnabled(enabled))
            {
                hull = Cycle("Корпус", hull, ships.Count, HullName(hull));
                DrawGuidedOffset(role);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawGuidedOffset(int role)
        {
            guidedZ[role] = ResourceField("Вперёд, м", guidedZ[role]);
            guidedX[role] = ResourceField("Вбок, м", guidedX[role]);
        }

        private void DrawGuidedControls()
        {
            var mount = ArmedGuidedMount;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Обновить параметры залпа"))
                ApplyGuidedStats();
            if (GUILayout.Button(mount.LockedTarget.IsValid ? "Снять захват" : "Захватить цель"))
                mount.LockedTarget = mount.LockedTarget.IsValid ? default : ships[armedGuidedTarget].Motor.Snapshot.Id;
            guidedManual = GUILayout.Toggle(guidedManual, "Ручной спуск");
            if (pilot == null && GUILayout.Button("Пуск"))
            {
                var battery = ships[armedGuidedShooter].Battery;
                battery.Piloted = guidedManual;
                var origin = guidedManual ? ShotOrigin.Manual : ShotOrigin.Automatic;
                guidedNote = battery.Request(armedGuidedMount, origin) ? "Пуск запрошен."
                    : "Эта установка не допускает выбранный спуск.";
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            using (new GuiEnabled(run.Movement.Paused))
            {
                if (GUILayout.Button("Тик 0,02 с"))
                    StepGuided(1);
                if (GUILayout.Button("5 тиков"))
                    StepGuided(5);
            }
            if (GUILayout.Button("Уничтожить текущую цель"))
            {
                var id = SelectedGuided()?.Target ?? mount.LockedTarget;
                if (!run.QueueP3DiagnosticHit(id, float.MaxValue, float.MaxValue))
                    guidedNote = "Активная цель отсутствует.";
            }
            GUILayout.EndHorizontal();
            double energy = ships[armedGuidedShooter].Motor.Snapshot.P3WeaponEnergyMJ;
            GUILayout.Label($"Установка {mount.Definition.Id} · {Status(mount.AimStatus)} · {Status(mount.LastAttempt)}");
            GUILayout.Label($"Энергия {energy:F1} МДж · стоимость залпа {mount.CostMJ:F1} МДж");

            RefreshGuidedSelection();
            int missiles = 0;
            foreach (var active in inspectedFlights)
                if (active.Launch.Parameters.Family == GuidedFamily.Missile)
                    missiles++;
            GUILayout.Label($"Активно · ракет {missiles} · торпед {inspectedFlights.Count - missiles} · взрывов {guidedExplosions}");
            if (SelectedGuided() is { } shot)
            {
                GUILayout.BeginHorizontal();
                guidedSelected = Cycle("Боеприпас", guidedSelected, inspectedFlights.Count, $"#{shot.Id.Value}");
                guidedDamage = ResourceField("Урон, HP", guidedDamage);
                if (GUILayout.Button("Повредить") && TryNumber(guidedDamage, out float hp))
                    weaponRun.DamageGuided(inspectedFlights[guidedSelected].Id, hp);
                GUILayout.EndHorizontal();
                GUILayout.Label($"Цель #{shot.Target.Value} · {math.length(shot.Velocity):F1} м/с · направление {FormatPoint(shot.Direction)}");
                GUILayout.Label($"TTL {shot.Lifetime:F2} с · путь {shot.Path:F1} м · HP {shot.HP:F1}/{shot.MaxHP:F1}" +
                    $" · повторный захват {(shot.ReacquireUsed ? "использован" : "доступен")}");
            }
            if (lastGuidedEnd is { } end)
                GUILayout.Label($"Завершение #{end.Shot.Id.Value} · {end.Reason} · тик {end.Tick}, {end.Time:F6} с");
            foreach (var impact in guidedImpacts)
                GUILayout.Label($"#{impact.Target.Value} · {impact.Side} · {impact.Distance:F2} м · ×{impact.Factor:F3}" +
                    $" · потери {impact.ShieldLostF:F1} Ф / {impact.HullLostHP:F1} HP");
        }

        private void StepGuided(int ticks)
        {
            if (pilot is { Focused: false })
                return;
            pilot?.SetInterfaceCapture(true);
            run.Movement.Paused = false;
            try
            {
                for (int i = 0; i < ticks && previewBattle is not { Result: not P3PreviewResult.Running }; i++)
                    run.AdvanceStep();
            }
            finally
            {
                run.Movement.Paused = true;
            }
        }

        private void RefreshGuidedSelection()
        {
            inspectedFlights.Clear();
            var flights = weaponRun.Flights;
            flights.CollectGuidedInSphere(default, flights.ArenaRadius, inspectedFlights);
            guidedSelected = Mathf.Clamp(guidedSelected, 0, Math.Max(0, inspectedFlights.Count - 1));
        }

        private GuidedSnapshot? SelectedGuided() => inspectedFlights.Count == 0
            ? null : inspectedFlights[guidedSelected];

        private void DrawGuidedMarkers()
        {
            if (Event.current.type != EventType.Repaint)
                return;
            foreach (var shot in inspectedFlights)
            {
                var point = (Vector3)(float3)shot.Position;
                var color = shot.Launch.Parameters.Family == GuidedFamily.Missile ? Color.cyan : Color.yellow;
                DrawBarrelSegment(point, point + (Vector3)(float3)shot.Direction * 42, color, 3f);
                if (run.TryGetLivingP3Target(shot.Target, out var target))
                    DrawBarrelSegment(point, target.Kinematics.Position, color * 0.55f, 1f);
            }
            if (lastGuidedExplosion is not { } blast)
                return;

            var center = (Vector3)(float3)blast.Position;
            const int segments = 36;
            var previous = center + Vector3.forward * blast.Radius;
            for (int i = 1; i <= segments; i++)
            {
                float angle = 2 * Mathf.PI * i / segments;
                var point = center + new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * blast.Radius;
                DrawBarrelSegment(previous, point, Color.yellow, 1f);
                previous = point;
            }
        }
    }
}
