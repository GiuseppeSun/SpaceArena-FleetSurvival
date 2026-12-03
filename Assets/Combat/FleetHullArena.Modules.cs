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
        private static readonly string[] ModuleHosts = { "Wasp", "Ural", "Mercury", "Broiler", "Kurdyches", "Viser", "Gautam", "База" };
        private static readonly string[] ModuleModels = { "ПРО 1×1", "ПРО 2×2", "ПРО 3×3", "Ремонт" };
        private static readonly string[] ModuleModelKeys = { "pd.1x1", "pd.2x2", "pd.3x3", "repair" };
        private static readonly DefinitionId FixtureMount = new("diagnostic.b7.launch");
        private readonly Vector3[] modulePositions =
        {
            new(380, 0, 190), new(0, 0, 0), new(560, 0, 460), new(-250, 0, -270),
            new(295, 0, -320), new(2150, 0, 650), new(-1000, 0, 30), new(-180, 0, 350)
        };
        private readonly List<GuidedSnapshot> moduleFlights = new();
        private ShipMotor moduleBase;
        private bool showModules, moduleScenario, moduleFriendly;
        private const int ModuleEnemy = 5;
        private int moduleHost = 1, moduleModel, missileTarget;
        private int pulseCount, interceptedCount, moduleExplosions, repairCount, moduleOrdinaryHits;
        private double repairedHP;
        private string moduleNote = "", moduleRadius = "750", moduleDamage = "60", moduleCharges = "2";
        private string moduleInterval = "5", moduleRate = "300", moduleDamageHull = "300";
        private string moduleX = "0", moduleZ = "0", flightX = "0", flightZ = "420";
        private Vector2 moduleScroll;
        private P3PointDefenseEvent? lastPulse;
        private P3RepairEvent? lastRepair;

        private static ShipKinematics FixturePose(Vector3 position) =>
            new(position, Quaternion.identity, Vector3.zero, Vector3.zero);

        private ShipKinematics ModulePose(int index) => FixturePose(modulePositions[index]);
        private ShipMotor ModuleHost => moduleHost == 7 ? moduleBase : ships[moduleHost].Motor;

        private void ResetModuleMarkers()
        {
            moduleScenario = false;
            moduleBase = null;
            lastPulse = null;
            lastRepair = null;
            pulseCount = interceptedCount = moduleExplosions = repairCount = moduleOrdinaryHits = 0;
            repairedHP = 0;
            moduleFlights.Clear();
        }

        private void ArmModuleScenario()
        {
            moduleScenario = true;
            var pose = ModulePose(7);
            moduleBase = run.AddShip(ships[0].Hull.Configuration, pose, ShipSide.Player, BaseFixtureSize);
            baseFixtureView = new GameObject("Диагностическая база B7");
            baseFixtureView.transform.SetParent(transform, false);
            baseFixtureView.transform.position = pose.Position;
            Render(baseFixtureView.transform, Silhouette(BaseFixtureSize, FleetHullClass.F), Color.white);
            weaponRun.Explosion += _ => moduleExplosions++;
            weaponRun.FlightFinished += result =>
            {
                if (result.Flight.Reason == EndReason.Hit)
                    moduleOrdinaryHits++;
            };
            weaponRun.Modules.Interception += pulse =>
            {
                lastPulse = pulse;
                pulseCount++;
                if (pulse.Destroyed)
                    interceptedCount++;
            };
            weaponRun.Modules.RepairApplied += repair =>
            {
                lastRepair = repair;
                repairCount++;
                repairedHP += repair.Actual;
            };
            run.Movement.Paused = true;
        }

        private P3ModuleModel ModuleModel() => SurvivalCatalog.Stock.DiagnosticModules.Find(
            new DefinitionId("module.b7.test." + ModuleModelKeys[moduleModel]));

        private void StartModuleDemo(bool surface, bool includeFire = false)
        {
            showModules = true;
            ResetFleet(modules: true);
            moduleHost = 3;
            moduleX = $"{modulePositions[moduleHost].x:G}";
            moduleZ = $"{modulePositions[moduleHost].z:G}";
            moduleModel = 3;
            LoadModuleFields();
            moduleRadius = "450";
            EquipModule();
            run.QueueP3DiagnosticHit(ships[6].Motor.Snapshot.Id, float.MaxValue, 600);
            if (!surface)
            {
                moduleHost = 7;
                moduleRate = "700";
                EquipModule();
                moduleHost = 1;
                moduleModel = 0;
                LoadModuleFields();
                EquipModule();
                EquipModule();
                moduleHost = 2;
                moduleModel = 1;
                LoadModuleFields();
                EquipModule();
                LaunchModuleFixture(GuidedFamily.Missile);
                flightX = "150";
                flightZ = "500";
                LaunchModuleFixture(GuidedFamily.Torpedo);
                LaunchModuleFixture(null);
                moduleHost = 3;
                moduleModel = 3;
                LoadModuleFields();
            }
            if (includeFire)
                ArmMixedFireDemo();
            StepGuided(5);
            Select(moduleHost);
            Overview();
            Debug.Log($"FS-P3-B7 demo ready: pulses={pulseCount}, intercepted={interceptedCount}, " +
                $"explosions={moduleExplosions}, repairs={repairCount}, healedHP={repairedHP:G}.");
            if (includeFire)
                Debug.Log($"FS-P3-B8 mixed ready: beam={lastBeam.HasValue}, ordinary={weaponRun.Flights.Count - weaponRun.Flights.GuidedCount}, " +
                    $"pulses={pulseCount}, repairs={repairCount}.");
        }

        private void LoadModuleFields()
        {
            var stats = ModuleModel().Stats;
            moduleRadius = $"{stats.Radius:G}";
            moduleDamage = $"{stats.Damage:G}";
            moduleCharges = $"{stats.MaxCharges}";
            moduleInterval = $"{stats.RechargeSeconds:G}";
            moduleRate = $"{stats.RepairPerSecond:G}";
        }

        private void EquipModule()
        {
            var stock = ModuleModel();
            if (!TryNumber(moduleRadius, out float radius))
            {
                moduleNote = "Проверьте радиус в метрах.";
                return;
            }
            P3ModuleStats stats;
            if (stock.Kind == P3ModuleKind.PointDefense)
            {
                if (!TryNumber(moduleDamage, out float damage) || !int.TryParse(moduleCharges, out int charges) ||
                    !TryNumber(moduleInterval, out double interval))
                {
                    moduleNote = "Проверьте урон, число зарядов и интервал.";
                    return;
                }
                stats = new P3ModuleStats(radius, stock.Stats.LocalPoint, damage, charges, interval);
            }
            else
            {
                if (!TryNumber(moduleRate, out double rate))
                {
                    moduleNote = "Проверьте производительность ремонта.";
                    return;
                }
                stats = new P3ModuleStats(radius, stock.Stats.LocalPoint, repairPerSecond: rate);
            }
            moduleNote = weaponRun.Modules.TryEquip(ModuleHost.Snapshot.Id, stock.WithDiagnosticStats(stats), out var id)
                ? $"Установлен модуль #{id.Value}." : "Оснащение отклонено. Проверьте класс носителя и параметры.";
        }

        private void LaunchModuleFixture(GuidedFamily? family)
        {
            if (!TryNumber(flightX, out double x) || !TryNumber(flightZ, out double z) ||
                !double.IsFinite(x) || !double.IsFinite(z) || Math.Abs(x) > 25000 || Math.Abs(z) > 25000)
            {
                moduleNote = "Проверьте координаты выпуска.";
                return;
            }
            var source = ships[moduleFriendly ? 1 : ModuleEnemy].Motor.Snapshot;
            var position = new double3(x, 0, z);
            var target = ships[moduleFriendly ? ModuleEnemy : missileTarget].Motor.Snapshot;
            var direction = math.normalizesafe((double3)(float3)target.Kinematics.Position - position, new double3(0, 0, 1));
            var issued = new InstanceId[1];
            bool accepted;
            if (family.HasValue)
            {
                var model = SurvivalCatalog.Stock.GuidedWeapons.Models[(int)family.Value];
                var stats = model.BaseStats;
                var launch = new GuidedLaunch(source.Id, source.Side, ShotOrigin.Manual, model.Id, FixtureMount,
                    source.Id, 0, (int)model.Calibre, target.Id, position, direction, default, stats.RangeMetres,
                    stats.ShieldDamageF, stats.HullDamageHP, stats.Guided.Value, stats.ShotCostMJ, stats.RoundsPerMinute);
                accepted = weaponRun.Flights.TryLaunchGuidedBatch(new[] { launch }, issued, () => true);
            }
            else
            {
                var launch = new OrdinaryShot(source.Id, source.Side, ShotOrigin.Manual, new DefinitionId("weapon.b7.fixture"),
                    FixtureMount, source.Id, 0, (int)InstallationCalibre.S, position, direction, default,
                    900, 4000, 0, 0, 50, 50, ProjectileStyle.Cannon);
                accepted = weaponRun.Flights.TryLaunchOrdinaryBatch(new[] { launch }, issued, () => true);
            }
            moduleNote = accepted ? $"Боеприпас #{issued[0].Value} выпущен." : "Выпуск отклонён.";
        }

        private void DrawModules()
        {
            var panel = new Rect(16, 78, Mathf.Min(625, Screen.width - 32), Screen.height - 98);
            Color previous = GUI.color;
            GUI.color = new Color(0.06f, 0.075f, 0.11f, 0.96f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = previous;
            GUILayout.BeginArea(panel, GUI.skin.box);
            moduleScroll = GUILayout.BeginScrollView(moduleScroll);
            if (GUILayout.Button("Расставить корпуса и сбросить сценарий"))
            {
                ResetFleet(modules: true);
                moduleNote = "";
            }
            if (moduleScenario)
            {
                DrawModuleEquipment();
                DrawModuleFixtures();
                DrawModuleReadout();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawModuleEquipment()
        {
            int host = GUILayout.SelectionGrid(moduleHost, ModuleHosts, 4);
            if (host != moduleHost)
            {
                moduleHost = host;
                moduleX = $"{modulePositions[host].x:G}";
                moduleZ = $"{modulePositions[host].z:G}";
            }
            GUILayout.BeginHorizontal();
            moduleX = ResourceField("X, м", moduleX);
            moduleZ = ResourceField("Z, м", moduleZ);
            if (GUILayout.Button("Переставить и сбросить") &&
                TryNumber(moduleX, out double x) && TryNumber(moduleZ, out double z) &&
                Math.Abs(x) <= 12000 && Math.Abs(z) <= 12000)
            {
                modulePositions[moduleHost] = new Vector3((float)x, 0, (float)z);
                ResetFleet(modules: true);
            }
            GUILayout.EndHorizontal();
            int model = GUILayout.Toolbar(moduleModel, ModuleModels);
            if (model != moduleModel)
            {
                moduleModel = model;
                LoadModuleFields();
            }
            GUILayout.BeginHorizontal();
            moduleRadius = ResourceField("Радиус, м", moduleRadius);
            if (moduleModel < 3)
            {
                moduleDamage = ResourceField("HP", moduleDamage);
                moduleCharges = ResourceField("Заряды", moduleCharges);
                moduleInterval = ResourceField("Интервал, с", moduleInterval);
            }
            else
                moduleRate = ResourceField("HP/с", moduleRate);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Установить диагностический модуль"))
                EquipModule();
        }

        private void DrawModuleFixtures()
        {
            var snapshot = ModuleHost.Snapshot;
            var res = snapshot.Resources;
            GUILayout.Label($"{ModuleHosts[moduleHost]} #{snapshot.Id.Value} · {res.Hull:F2} HP · {res.Shield:F2} Ф · " +
                $"{snapshot.P3WeaponEnergyMJ:F2} МДж");
            GUILayout.BeginHorizontal();
            moduleDamageHull = ResourceField("Урон корпуса", moduleDamageHull);
            if (GUILayout.Button("Повредить") && TryNumber(moduleDamageHull, out float amount))
                run.QueueP3DiagnosticHit(snapshot.Id, float.MaxValue, amount);
            if (GUILayout.Button("Уничтожить"))
                run.QueueP3DiagnosticHit(snapshot.Id, float.MaxValue, float.MaxValue);
            if (GUILayout.Button("0 МДж"))
            {
                var old = snapshot.Stats.P3Resources;
                run.TrySetP3Resources(snapshot.Id, new P3ResourceProfile(old.MaxHullHP, old.MaxShieldF,
                    old.ShieldRecoveryFPerSecond, old.ShieldRecoveryDelaySeconds, 0, 0));
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"Цель вражеского пуска · {ModuleHosts[missileTarget]}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Сменить цель"))
            {
                do { missileTarget = (missileTarget + 1) % ships.Count; } while (missileTarget == ModuleEnemy);
            }
            moduleFriendly = GUILayout.Toggle(moduleFriendly, "Союзный пуск");
            flightX = ResourceField("X, м", flightX);
            flightZ = ResourceField("Z, м", flightZ);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Ракета")) LaunchModuleFixture(GuidedFamily.Missile);
            if (GUILayout.Button("Торпеда")) LaunchModuleFixture(GuidedFamily.Torpedo);
            if (GUILayout.Button("Снаряд")) LaunchModuleFixture(null);
            if (GUILayout.Button("1 тик")) StepGuided(1);
            if (GUILayout.Button("5 тиков")) StepGuided(5);
            GUILayout.EndHorizontal();
        }

        private void DrawModuleReadout()
        {
            GUILayout.Label(moduleNote);
            GUILayout.Label($"Импульсы {pulseCount} · Перехвачено {interceptedCount} · Взрывы {moduleExplosions} · " +
                $"Попадания снарядов {moduleOrdinaryHits}");
            GUILayout.Label($"Ремонтных воздействий {repairCount} · Восстановлено {repairedHP:F3} HP");
            if (lastPulse is { } pulse)
                GUILayout.Label($"Тик {pulse.Step} · #{pulse.Module.Value} → {pulse.Family} #{pulse.Ordnance.Value} · " +
                    $"{pulse.HPBefore:G} → {pulse.HPAfter:G} HP · −{pulse.ActualDamage:G} HP");
            if (lastRepair is { } repair)
                GUILayout.Label($"Тик {repair.Step} · #{repair.Module.Value} → корпус #{repair.Target.Value} · {repair.Distance:F1} м · " +
                    $"+{repair.Actual:F3} HP · {repair.HullBefore:F2} → {repair.HullAfter:F2} HP");
            moduleFlights.Clear();
            weaponRun.Flights.CollectGuidedInSphere(default, weaponRun.Flights.ArenaRadius, moduleFlights);
            foreach (var flight in moduleFlights)
                GUILayout.Label($"#{flight.Id.Value} · {flight.Launch.Parameters.Family} · " +
                    $"{(flight.Launch.Side == ShipSide.Player ? "союзный" : "вражеский")} · {flight.HP:G}/{flight.MaxHP:G} HP");
            for (int i = 0; i < weaponRun.Modules.Count; i++)
            {
                var module = weaponRun.Modules.SnapshotAt(i);
                var stats = module.Model.Stats;
                string state = module.Model.Kind == P3ModuleKind.PointDefense
                    ? $"заряды {module.Charges}/{stats.MaxCharges} · {module.RechargeElapsed:F2}/{stats.RechargeSeconds:G} с"
                    : $"{stats.RepairPerSecond:G} HP/с · цель {(module.RepairTarget.IsValid ? module.RepairTarget.Value.ToString() : "—")}";
                GUILayout.BeginHorizontal();
                GUILayout.Label($"#{module.Id.Value} · носитель #{module.Carrier.Value} · {state}" +
                    (module.Active ? "" : " · отключён"));
                bool remove = GUILayout.Button("Снять", GUILayout.ExpandWidth(false));
                GUILayout.EndHorizontal();
                if (remove)
                {
                    weaponRun.Modules.Remove(module.Id);
                    break;
                }
            }
        }
    }
}
