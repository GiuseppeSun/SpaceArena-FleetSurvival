using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private static readonly string[] ManeuverDemos =
        {
            "attack-run", "orbit", "retreat", "avoidance", "evasion", "guided", "mixed"
        };
        private static readonly string[] ManeuverLabels =
        {
            "Заходы", "Орбита", "Отход", "Препятствия", "Снаряд", "Ракета и торпеда", "Смешанный бой"
        };

        private string currentManeuverDemo;
        private bool showManeuvers;
        private Vector2 maneuverScroll;
        private readonly List<Vector3> maneuverThreatPath = new();
        private string maneuverNote;

        private void StartManeuverDemo(string name)
        {
            if (Array.IndexOf(ManeuverDemos, name) < 0 && name is not ("attack-edge" or "evasion-control" or "evasion-safe" or "evasion-late"))
                name = "attack-run";
            currentManeuverDemo = name;
            maneuverNote = "";
            if (name == "mixed")
            {
                StartAiDemo("mixed");
                weaponRun.EnableManeuvers((int)diagnosticSeed);
            }
            else
            {
                var fixture = P3ManeuverFixture.For(name);
                ResetFleet(maneuvers: fixture);
                aiRating = new P3AiDiagnosticRating();
                var ai = weaponRun.EnableAi(aiRating);
                weaponRun.EnableManeuvers((int)diagnosticSeed, evasion: name != "evasion-control");
                for (int i = 0; i < fixture.Length; i++)
                {
                    var entry = ships[i];
                    var ship = entry.Motor.Snapshot;
                    aiRating.Set(ship.Id, fixture[i].Automatic ? 400 : 1000);
                    if (fixture[i].Automatic)
                    {
                        if (!ai.Configure(entry.Battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(entry.Hull.Class)))
                            throw new InvalidOperationException("Could not assign a diagnostic C2 profile.");
                    }
                    else if (ship.Kinematics.LinearVelocity != Vector3.zero)
                        entry.Motor.Command = P3ManeuverFlight.Command(new P3MotionIntent(ship.Kinematics.LinearVelocity,
                            ship.Kinematics.Orientation), ship);
                    if (name == "retreat" && fixture[i].Automatic)
                        run.TrySetDiagnosticP3Shield(ship.Id, 0.12f * ship.Stats.MaxShield);
                }

                if (name.StartsWith("evasion", StringComparison.Ordinal))
                {
                    float x = name == "evasion-safe" ? 90 : 0;
                    float z = name == "evasion-late" ? -160 : -2505;
                    P3ManeuverFixture.LaunchOrdinary(weaponRun.Flights, ships[1].Motor.Snapshot.Id, ShipSide.Player,
                        ShotOrigin.Manual, new Vector3(x, 0, z), Vector3.forward);
                }
                if (name == "guided")
                {
                    var source = ships[1].Motor.Snapshot.Id;
                    var target = ships[0].Motor.Snapshot.Id;
                    P3ManeuverFixture.LaunchGuided(weaponRun.Flights, source, target, ShipSide.Enemy,
                        new Vector3(-80, 0, -900), GuidedFamily.Missile);
                    P3ManeuverFixture.LaunchGuided(weaponRun.Flights, source, target, ShipSide.Enemy,
                        new Vector3(80, 0, -1150), GuidedFamily.Torpedo);
                }
                Select(0);
            }

            showAi = showEquipment = showModules = showFire = showWeapons = showBallistics = showGuided = false;
            showManeuvers = true;
            aiEdited = default;
            StepGuided(10);
            Overview();
            var maneuvers = weaponRun.Maneuvers;
            if (!maneuvers.TryCapture(ships[selected].Motor.Snapshot.Id, out var state))
                throw new InvalidOperationException("The selected C2 diagnostic carrier has no maneuver state.");
            Debug.Log(FormattableString.Invariant(
                $"FS-P3-C2 {name} ready: participants={maneuvers.Count}, tick={run.Movement.StepNumber}, mode={state.Mode}, priority={state.Priority}, threat={state.Threat.Value}, plans={maneuvers.Metrics.Plans}, queries={maneuvers.Metrics.Queries}."));
        }

        private void FrameManeuvers()
        {
            var center = ships[selected].Motor.Snapshot.Kinematics.Position;
            if (center.magnitude < 12000)
                center = currentManeuverDemo == "orbit" ? new Vector3(0, 0, -2050) : new Vector3(0, 0, -500);
            float size = currentManeuverDemo == "orbit" ? 4500 : 2950;
            center -= Vector3.right * (size * view.aspect * 0.4f);
            view.orthographicSize = size;
            view.transform.SetPositionAndRotation(center + Vector3.up * 8000, Quaternion.LookRotation(Vector3.down, Vector3.forward));
        }

        private void DrawManeuvers()
        {
            var entry = ships[selected];
            var ship = entry.Motor.Snapshot;
            var maneuvers = weaponRun.Maneuvers;
            GUILayout.BeginArea(new Rect(16, 79, Mathf.Min(700, Screen.width - 32), Screen.height - 98), GUI.skin.box);
            maneuverScroll = GUILayout.BeginScrollView(maneuverScroll);
            GUILayout.BeginHorizontal();
            string start = null;
            for (int i = 0; i < ManeuverDemos.Length; i++)
                if (GUILayout.Button(ManeuverLabels[i]))
                    start = ManeuverDemos[i];
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1 физический тик")) StepGuided(1);
            if (GUILayout.Button("50 физических тиков")) StepGuided(50);
            if (GUILayout.Button("Сброс сценария")) start = currentManeuverDemo;
            GUILayout.EndHorizontal();
            if (currentManeuverDemo == "guided" && GUILayout.Button("Развернуть ПРО на выбранном корпусе"))
                AddManeuverDefense(ship.Id);

            GUILayout.Label($"Боевые манёвры · {currentManeuverDemo} · seed {diagnosticSeed} · тик {run.Movement.StepNumber}");
            bool captured = maneuvers.TryCapture(ship.Id, out var state);
            var desired = Vector3.zero;
            if (captured)
            {
                var speed = ship.Kinematics.LinearVelocity;
                var motion = ship.Stats.Motion;
                var flight = motion.Flight;
                desired = P3ManeuverFlight.Limit(state.Applied.Velocity, ship.Kinematics.Orientation, flight);
                var tactic = state.Behavior == P3AiBehavior.AttackRun ? $"{state.Phase} · циклы {state.Cycles}" :
                    state.OrbitActive ? "Орбитальное движение" : state.Target.IsValid ? "Сближение" : "Ожидание цели";
                GUILayout.Label($"{state.Behavior} · {tactic} · цель {AiName(state.Target)}");
                GUILayout.Label($"{state.Mode} · {state.Priority} · {state.Reason}");
                GUILayout.Label($"Дистанция {state.Distance:F0} м · рабочая {state.Range:F0} м · выход {state.ExitDistance:F0} м");
                GUILayout.Label($"Скорость {speed.magnitude:F1} → {desired.magnitude:F1} м/с · " +
                    $"вперёд {flight.ForwardSpeed:F1} · вбок {flight.LateralSpeed:F1} · назад {flight.ReverseSpeed:F1}");
                GUILayout.Label($"Ускорение {flight.ForwardAcceleration:F1} м/с² · поворот {motion.MaxAngularSpeed * Mathf.Rad2Deg:F1}°/с");
                GUILayout.Label($"Орбита {(state.OrbitActive ? state.OrbitSign : 0)} · нормаль {state.OrbitNormal:F2} · " +
                    $"рабочая дальность {(state.RangeUnreachable ? "недостижима" : "достижима")}");
                GUILayout.Label($"Препятствие {AiName(state.Obstacle)} · граница {state.BoundaryActive} · " +
                    $"контакт {(state.Obstacle.IsValid ? $"{state.ContactTime:F2} с" : "—")}");
                GUILayout.Label($"Боеприпас #{state.Threat.Value} · контакт " +
                    (state.Threat.IsValid ? $"{state.ThreatTime:F2} с" : "—"));
                if (weaponRun.Ai.Capture(ship.Id) is { } aiState)
                {
                    if (aiEdited != ship.Id)
                        LoadAiInputs(aiState, ship);
                    DrawAiControls(entry, aiState, ship, weaponRun.Ai);
                }
            }
            else
                GUILayout.Label("Этот корпус вне автоматического управления C2.");
            if (!string.IsNullOrEmpty(maneuverNote))
                GUILayout.Label(maneuverNote);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (captured)
                DrawManeuverVectors(ship, state, desired);
            if (start != null)
                StartManeuverDemo(start);
        }

        private void AddManeuverDefense(InstanceId id)
        {
            var equipment = weaponRun.Equipment;
            var current = equipment.Read(id);
            if (current == null)
                return;
            var model = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b7.test.pd.1x1"));
            var draft = current.Grid.Placements.ToList();
            if (draft.Any(placement => placement.Model == model))
            {
                maneuverNote = "ПРО уже развёрнута.";
                return;
            }
            draft.Add(new P3EquipmentPlacement(default, model, Vector2Int.zero, 0));
            if (equipment.TryApplyDiagnostic(id, draft, out maneuverNote))
                maneuverNote = "ПРО развёрнута. Перехват произойдёт при входе боеприпаса в рабочую дальность.";
        }

        private void DrawManeuverVectors(in ShipSnapshot ship, in P3ManeuverSnapshot state, Vector3 desired)
        {
            var origin = ship.Kinematics.Position;
            DrawBarrelSegment(origin, origin + desired * 4f, Color.green, 4);
            DrawBarrelSegment(origin, origin + ship.Kinematics.LinearVelocity * 4f, Color.white, 2);
            if (state.Applied.Heading is { } heading)
                DrawBarrelSegment(origin, origin + heading * Vector3.forward * 550f, Color.cyan, 3);
            if (state.Obstacle.IsValid && run.TryGetLivingP3Target(state.Obstacle, out var obstacle))
                DrawBarrelSegment(origin, obstacle.Kinematics.Position, Color.yellow, 2);
            weaponRun.Maneuvers.CopyThreatPath(state, maneuverThreatPath);
            for (int i = 1; i < maneuverThreatPath.Count; i++)
                DrawBarrelSegment(maneuverThreatPath[i - 1], maneuverThreatPath[i], Color.red, 4);
        }
    }
}
