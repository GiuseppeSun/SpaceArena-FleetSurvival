using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private static readonly string[] MotionLabels = { "Неподвижная", "Движение", "Вращение", "Движение и вращение" };
        private static readonly Vector3 BaseFixtureSize = new(100, 100, 100);
        private bool showBallistics, targetAlly, manualShot, baseBlocker, controlShield;
        private bool pauseOnContact = true;
        private int diagnosticShooter, diagnosticTarget = 1, diagnosticBlocker = -1, diagnosticMount, diagnosticMotion;
        private int scenarioShooter = -1, scenarioTarget, scenarioMount;
        private ulong diagnosticSeed = 41;
        private string seedText = "41", spreadText = "0", speedText = "900", shieldText = "1", hullText = "1";
        private string ballisticMessage = "";
        private readonly int[] flightEnds = new int[4];
        private P3FlightResult? lastContact;
        private GameObject baseFixtureView;

        private void ResetBallisticsMarkers()
        {
            Array.Clear(flightEnds, 0, flightEnds.Length);
            lastContact = null;
            scenarioShooter = -1;
            if (baseFixtureView != null)
            {
                baseFixtureView.SetActive(false);
                Destroy(baseFixtureView);
            }
        }

        private void RecordFlight(P3FlightResult result)
        {
            flightEnds[(int)result.Flight.Reason]++;
            if (result.Flight.Reason is EndReason.Hit or EndReason.Obstacle)
            {
                lastContact = result;
                if (scenarioShooter >= 0 && pauseOnContact)
                    run.Movement.Paused = true;
            }
        }

        private Vector3 DiagnosticPoint(float distance)
        {
            var spec = SurvivalCatalog.Stock.FleetHulls.Ships[diagnosticShooter].Installations[diagnosticMount];
            return spec.Position + spec.Orientation * (spec.TraversePivot + Vector3.forward * distance);
        }

        private ShipKinematics DiagnosticPose(int index, in ShipKinematics original)
        {
            if (index == diagnosticShooter)
                return new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero);
            if (index == diagnosticTarget)
            {
                var heading = (DiagnosticPoint(1800) - DiagnosticPoint(0)).normalized;
                var linear = diagnosticMotion is 1 or 3 ? heading * 18 : Vector3.zero;
                var angular = diagnosticMotion is 2 or 3 ? Vector3.up * 0.3f : Vector3.zero;
                return new ShipKinematics(DiagnosticPoint(1800), Quaternion.identity, linear, angular);
            }
            if (!baseBlocker && index == diagnosticBlocker)
                return new ShipKinematics(DiagnosticPoint(900), Quaternion.identity, Vector3.zero, Vector3.zero);
            return new ShipKinematics(original.Position + Vector3.right * 6000, original.Orientation,
                Vector3.zero, Vector3.zero);
        }

        private ShipSide DiagnosticSide(int index) =>
            index == diagnosticTarget && !targetAlly ? ShipSide.Enemy : ShipSide.Player;

        private void ArmBallisticsScenario()
        {
            scenarioShooter = diagnosticShooter;
            scenarioTarget = diagnosticTarget;
            scenarioMount = diagnosticMount;
            var source = ships[scenarioShooter];
            source.Battery.Mounts[scenarioMount].Target = DiagnosticPoint(1800);
            var targetMotor = ships[diagnosticTarget].Motor;
            var heading = (DiagnosticPoint(1800) - DiagnosticPoint(0)).normalized;
            var translation = diagnosticMotion is 1 or 3 ? heading * 0.1f : Vector3.zero;
            var rotation = diagnosticMotion is 2 or 3 ? Vector3.up * 0.2f : Vector3.zero;
            targetMotor.Command = new MovementCommand(translation, rotation);
            if (baseBlocker)
            {
                var pose = new ShipKinematics(DiagnosticPoint(900), Quaternion.identity, Vector3.zero, Vector3.zero);
                var fixture = run.AddShip(ships[0].Hull.Configuration, pose, ShipSide.Player, BaseFixtureSize);
                baseFixtureView = new GameObject("Диагностическая база");
                baseFixtureView.transform.SetParent(transform, false);
                baseFixtureView.transform.position = fixture.Snapshot.Kinematics.Position;
                Render(baseFixtureView.transform, Silhouette(BaseFixtureSize, FleetHullClass.F), Color.white);
            }
            if (controlShield)
            {
                var target = targetMotor.Snapshot;
                var resources = target.Stats.P3Resources;
                run.TrySetP3Resources(target.Id, new P3ResourceProfile(resources.MaxHullHP, 500, resources.ShieldRecoveryFPerSecond,
                    resources.ShieldRecoveryDelaySeconds, resources.MaxWeaponEnergyMJ, resources.GeneratorPowerMW));
            }
            run.Movement.Paused = true;
        }

        private void FrameBallisticsScenario()
        {
            var start = ships[scenarioShooter].Motor.Snapshot.Kinematics.Position;
            var end = ships[scenarioTarget].Motor.Snapshot.Kinematics.Position;
            var heading = Vector3.ProjectOnPlane(end - start, Vector3.up);
            if (heading.sqrMagnitude < 0.001f)
                heading = Vector3.forward;
            var rotation = Quaternion.LookRotation(Vector3.down, heading);
            float frameHeight = Mathf.Max(1290, 1130 / view.aspect);
            var focus = (start + end) * 0.5f - rotation * Vector3.right * (frameHeight * view.aspect * 0.46f);
            view.transform.SetPositionAndRotation(focus + Vector3.up * 4200, rotation);
        }

        private void DrawBallistics()
        {
            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            GUILayout.BeginArea(new Rect(16, 82, Mathf.Min(630, Screen.width - 32), Mathf.Min(470, Screen.height - 98)), GUI.skin.box);
            GUILayout.Label("Баллистика P3 · тестовый режим");
            GUILayout.BeginHorizontal();
            int shooter = Cycle("Стрелок", diagnosticShooter, hulls.Count, hulls[diagnosticShooter].Configuration.Hull.DisplayName);
            if (shooter != diagnosticShooter)
            {
                diagnosticShooter = shooter;
                diagnosticMount = 0;
            }
            var mounts = hulls[diagnosticShooter].Installations;
            diagnosticMount = Cycle("Установка", diagnosticMount, mounts.Count, mounts[diagnosticMount].Id.Value);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            diagnosticTarget = Cycle("Цель", diagnosticTarget, hulls.Count, hulls[diagnosticTarget].Configuration.Hull.DisplayName);
            targetAlly = GUILayout.Toggle(targetAlly, "Цель союзная");
            manualShot = GUILayout.Toggle(manualShot, "Ручной спуск");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            string blocker = diagnosticBlocker < 0 ? "Нет" : hulls[diagnosticBlocker].Configuration.Hull.DisplayName;
            diagnosticBlocker = Cycle("Союзник на пути", diagnosticBlocker + 1, hulls.Count + 1, blocker) - 1;
            baseBlocker = GUILayout.Toggle(baseBlocker, "Союзная тестовая база");
            pauseOnContact = GUILayout.Toggle(pauseOnContact, "Пауза при контакте");
            GUILayout.EndHorizontal();
            diagnosticMotion = GUILayout.SelectionGrid(diagnosticMotion, MotionLabels, MotionLabels.Length);
            GUILayout.BeginHorizontal();
            seedText = ResourceField("Seed", seedText);
            spreadText = ResourceField("Конус, °", spreadText);
            speedText = ResourceField("Скорость, м/с", speedText);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            shieldText = ResourceField("Урон, Ф", shieldText);
            hullText = ResourceField("Урон, HP", hullText);
            controlShield = GUILayout.Toggle(controlShield, "Цель 500 Ф при сбросе");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Расставить и сбросить"))
            {
                bool rolesValid = diagnosticShooter != diagnosticTarget &&
                    (baseBlocker || (diagnosticBlocker != diagnosticShooter && diagnosticBlocker != diagnosticTarget));
                if (!rolesValid || !ulong.TryParse(seedText, out var seed))
                    ballisticMessage = "Выберите разные корпуса для ролей и целочисленный seed.";
                else
                {
                    diagnosticSeed = seed;
                    ResetFleet(ballistics: true);
                    ballisticMessage = "Сценарий готов и поставлен на паузу.";
                }
            }
            using (new GuiEnabled(scenarioShooter >= 0))
            {
                if (GUILayout.Button("Применить к оружию"))
                    ApplyDiagnosticStats();
                if (GUILayout.Button("Запросить залп"))
                    RequestDiagnosticVolley();
            }
            if (run.Movement.Paused && GUILayout.Button("Тик 0,02 с"))
            {
                run.Movement.Paused = false;
                try { run.AdvanceStep(); }
                finally { run.Movement.Paused = true; }
            }
            GUILayout.EndHorizontal();

            var flights = weaponRun.Flights;
            var metrics = flights.Metrics;
            GUILayout.Label($"Seed {weaponRun.Seed}   |   Выпущено {flights.Created}   |   Активно {flights.Count}   |   Завершено {flights.Finished}");
            GUILayout.Label($"Попадания {flightEnds[(int)EndReason.Hit]}   |   Блоки {flightEnds[(int)EndReason.Obstacle]}   |   " +
                $"Время жизни {flightEnds[(int)EndReason.Lifetime]}   |   Граница {flightEnds[(int)EndReason.Boundary]}");
            GUILayout.Label($"Кандидаты {metrics.Candidates}   |   Геометрические проверки {metrics.Exact}   |   {metrics.Milliseconds:F3} мс за тик");
            if (lastContact is { } hit)
            {
                var end = hit.Flight;
                GUILayout.Label($"{end.Reason} · цель #{end.Target.Value} · тик {end.Tick}, {end.Time:F6} с   |   {hit.ShieldLostF:F2} Ф, {hit.HullLostHP:F2} HP");
                GUILayout.Label($"Точка {FormatPoint(end.Shot.Position)}   |   Нормаль {FormatPoint(end.Normal)}");
            }
            if (scenarioShooter >= 0)
            {
                var source = ships[scenarioShooter];
                var mount = source.Battery.Mounts[scenarioMount];
                GUILayout.Label($"{mount.Definition.Id}   |   {source.Battery.AllowedOrigin(mount)}   |   {Status(mount.AimStatus)}   |   {Status(mount.LastAttempt)}");
            }
            GUILayout.Label(ballisticMessage);
            GUILayout.EndArea();
            if (lastContact is { } contact)
                DrawContactMarker(contact.Flight);
            if (scenarioShooter >= 0)
                DrawWeaponMarkers(ships[scenarioShooter], ships[scenarioShooter].Battery.Mounts[scenarioMount]);
        }

        private static string FormatPoint(double3 point) => $"({point.x:F3}, {point.y:F3}, {point.z:F3})";

        private void DrawContactMarker(in FlightEnd end)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var origin = (Vector3)(float3)end.Shot.Position;
            DrawBarrelSegment((Vector3)(float3)end.Shot.Ordinary.Launch.Position, origin, Color.yellow, 1.5f);
            DrawBarrelSegment(origin, origin + (Vector3)(float3)end.Normal * 70f, Color.magenta, 3f);
            var point = view.WorldToScreenPoint(origin);
            if (point.z > 0)
                GUI.Label(new Rect(point.x - 6, Screen.height - point.y - 10, 25, 22), "+");
        }

        private static int Cycle(string label, int current, int count, string value) =>
            GUILayout.Button($"{label} · {value}") ? (current + 1) % count : current;

        private void ApplyDiagnosticStats()
        {
            var mount = ships[scenarioShooter].Battery.Mounts[scenarioMount];
            if (!TryNumber(spreadText, out float spread) || !TryNumber(speedText, out float speed) ||
                !TryNumber(shieldText, out float shield) || !TryNumber(hullText, out float hull))
            {
                ballisticMessage = "Проверьте параметры тестового оружия.";
                return;
            }
            var replacements = new P3InstalledWeapon[mount.Definition.Barrels];
            for (int i = 0; i < replacements.Length; i++)
            {
                var old = mount.At(i);
                if (old == null) continue;
                var stats = new P3WeaponStats(old.Stats.ShotCostMJ, old.Stats.RoundsPerMinute, old.Stats.RangeMetres,
                    speed, shield, hull, spread);
                replacements[i] = new P3InstalledWeapon(old.Id, old.Model, stats);
            }
            ballisticMessage = mount.TryEquip(replacements)
                ? "Параметры применены к последующим залпам." : "Проверьте скорость, урон и полуугол от 0° до 180°.";
        }

        private void RequestDiagnosticVolley()
        {
            if (pilot != null)
                return;
            var battery = ships[scenarioShooter].Battery;
            battery.Piloted = manualShot;
            var origin = manualShot ? ShotOrigin.Manual : ShotOrigin.Automatic;
            ballisticMessage = battery.Request(scenarioMount, origin)
                ? "Залп запрошен. На паузе продвиньте физические тики." : "Эта установка не допускает выбранный спуск.";
        }
    }
}
