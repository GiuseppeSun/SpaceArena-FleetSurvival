using System;
using System.Globalization;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool showFire, fireMoving, fireAlly, fireManual, fireBase, fireRepeat, fireHeld;
        private int fireSource = 1, fireMount, fireTarget, fireBlocker, fireFamily = 4, fireModel;
        private int fireBarrels = 1, fireCaseSource = -1, fireCaseMount;
        private string fireCost = "", fireTime = "", fireCount = "", fireInterval = "", fireCooldown = "";
        private string fireEnergy = "1800", fireMessage = "";
        private P3BeamEvent? lastBeam;
        private P3WeaponActionEvent? fireAction;
        private Vector2 fireScroll;

        private void ResetFireMarkers()
        {
            fireCaseSource = -1;
            fireHeld = false;
            lastBeam = null;
            fireAction = null;
        }

        private void RecordBeam(P3BeamEvent beam) => lastBeam = beam;
        private void RecordFireAction(P3WeaponActionEvent action) => fireAction = action;

        private void RequestFireHold(int step)
        {
            if (pilot != null || !showFire || !fireHeld || fireCaseSource < 0 || (step + 1) % WeaponBattery.UpdateTicks != 0)
                return;
            var battery = ships[fireCaseSource].Battery;
            if (battery.AllowedOrigin(battery.Mounts[fireCaseMount]) == ShotOrigin.Manual)
                battery.Request(fireCaseMount, ShotOrigin.Manual);
        }

        private P3WeaponModel[] FireModels() => SurvivalCatalog.Stock.P3Weapons.Models
            .Where(model => (int)model.Family == fireFamily)
            .OrderByDescending(model => model.BaseStats.Pattern.HasValue).ToArray();

        private void LoadFireSettings(P3WeaponModel model)
        {
            var stats = model.BaseStats;
            var pattern = stats.Pattern;
            string Format(double value) => value.ToString("G", CultureInfo.InvariantCulture);
            fireCost = Format(stats.ShotCostMJ);
            fireTime = Format(pattern?.DurationSeconds ?? 0);
            fireCount = Format(pattern?.Shots ?? 0);
            fireInterval = Format(pattern?.Sequence == P3BarrelSequence.Sequential ? pattern.Value.BarrelIntervalSeconds
                : pattern?.ShotIntervalSeconds ?? 0);
            fireCooldown = Format(pattern?.CooldownSeconds ?? 60 / stats.RoundsPerMinute);
        }

        private bool ConfigureFire(P3WeaponModel model)
        {
            var source = ships[fireCaseSource];
            var mount = source.Battery.Mounts[fireCaseMount];
            var stats = model.BaseStats;
            if (stats.Pattern is P3FirePattern pattern)
            {
                if (!TryNumber(fireCost, out double cost) || !TryNumber(fireTime, out double duration) ||
                    !int.TryParse(fireCount, out int shots) || !TryNumber(fireInterval, out double interval) ||
                    !TryNumber(fireCooldown, out double cooldown))
                    return false;
                bool sequential = pattern.Sequence == P3BarrelSequence.Sequential;
                var effective = new P3FirePattern(pattern.Mode, cooldown, duration, shots, sequential ? 0 : interval,
                    pattern.Sequence, sequential ? interval : 0);
                stats = new P3WeaponStats(cost, 0, stats.RangeMetres, stats.SpeedMetresPerSecond,
                    stats.ShieldDamageF, stats.HullDamageHP, stats.SpreadDegrees, pattern: effective);
            }
            return weaponRun.EquipVolley(mount, model, stats, Math.Min(fireBarrels, mount.Definition.Barrels));
        }

        private bool SetFireEnergy(ShipMotor motor)
        {
            if (!TryNumber(fireEnergy, out double value) || !double.IsFinite(value) || value < 0 || value > 1e9)
                return false;
            var resource = weaponRun.Equipment.Read(motor.Snapshot.Id)?.Base.P3Resources ?? motor.Snapshot.Stats.P3Resources;
            if (!run.TrySetP3Resources(motor.Snapshot.Id, new P3ResourceProfile(resource.MaxHullHP, resource.MaxShieldF,
                    resource.ShieldRecoveryFPerSecond, resource.ShieldRecoveryDelaySeconds,
                    (float)Math.Max(resource.MaxWeaponEnergyMJ, Math.Ceiling(value)), 0)))
                return false;
            return run.TrySetDiagnosticP3Energy(motor.Snapshot.Id, value);
        }

        private void PrepareFire(P3WeaponModel model)
        {
            if (fireSource == fireTarget || fireBlocker != 0 && (fireBlocker - 1 == fireTarget || fireBlocker - 1 == fireSource))
            {
                fireMessage = "Выберите разные корпуса для стрелка, цели и препятствия.";
                return;
            }
            diagnosticShooter = fireSource;
            diagnosticMount = fireMount;
            diagnosticTarget = fireTarget;
            diagnosticBlocker = fireBlocker - 1;
            diagnosticMotion = fireMoving ? 3 : 0;
            targetAlly = fireAlly;
            baseBlocker = fireBase;
            controlShield = true;
            ResetFleet(ballistics: true);
            // B5's fixture provides the same barrel-aligned geometry and a 500 F shield target.
            FrameBallisticsScenario();
            scenarioShooter = -1;
            fireCaseSource = fireSource;
            fireCaseMount = fireMount;
            var source = ships[fireCaseSource];
            var mount = source.Battery.Mounts[fireCaseMount];
            source.Battery.Piloted = fireManual;
            mount.LockedTarget = ships[fireTarget].Motor.Snapshot.Id;
            mount.RepeatAutomatic = fireRepeat;
            fireMessage = ConfigureFire(model) && SetFireEnergy(source.Motor)
                ? "Сценарий готов. Симуляция на паузе." : "Проверьте параметры, калибр и доступную энергию.";
        }

        private void StartFireDemo(string name)
        {
            if (name == "mixed")
            {
                StartModuleDemo(surface: false, includeFire: true);
                return;
            }
            showFire = true;
            var models = FireModels();
            int index = Array.FindIndex(models, model => model.Id.Value == $"weapon.b8.test.beam.{name}");
            fireModel = Math.Max(0, index);
            var model = models[fireModel];
            LoadFireSettings(model);
            PrepareFire(model);
            var source = ships[fireCaseSource];
            source.Battery.Request(fireCaseMount, ShotOrigin.Automatic);
            StepWeapons();
            if (model.BaseStats.Pattern?.Mode == P3FireMode.Charged)
                StepGuided(100);
            Debug.Log(FormattableString.Invariant($"FS-P3-B8 demo ready: mode={lastBeam?.Mode}, contact={lastBeam?.Contact}, shield={lastBeam?.ShieldLostF}, hull={lastBeam?.HullLostHP}, cost={lastBeam?.CostMJ}."));
        }

        private void ArmMixedFireDemo()
        {
            var models = SurvivalCatalog.Stock.P3Weapons.B8Models;
            int[] carriers = { 0, 1, 2 };
            string[] keys = { "energy", "ballistic", "beam.pulse" };
            for (int i = 0; i < carriers.Length; i++)
            {
                var ship = ships[carriers[i]];
                var mount = ship.Battery.Mounts[0];
                var model = models.Single(entry => entry.Id.Value == $"weapon.b8.test.{keys[i]}");
                if (!weaponRun.EquipVolley(mount, model, model.BaseStats, 1))
                    throw new InvalidOperationException("Could not equip the B8 mixed demo.");
                mount.Geometry(ship.Motor.Snapshot.Kinematics, out var pivot, out var frame);
                mount.Target = pivot + frame * Vector3.forward * 1800;
                ship.Battery.Request(0, ShotOrigin.Automatic);
            }
        }

        private void DrawFire()
        {
            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            var names = hulls.Select(hull => hull.Configuration.Hull.DisplayName).ToArray();
            GUILayout.BeginArea(new Rect(16, 82, Mathf.Min(630, Screen.width - 32), Screen.height - 155), GUI.skin.box);
            if (fireCaseSource >= 0) DrawPreparedFire();
            fireScroll = GUILayout.BeginScrollView(fireScroll);
            GUILayout.Label("Лучи / серии");
            GUILayout.Label("Носитель");
            int source = GUILayout.SelectionGrid(fireSource, names, 4);
            if (source != fireSource) { fireSource = source; fireMount = 0; }
            var mounts = hulls[fireSource].Installations;
            fireMount = GUILayout.SelectionGrid(fireMount, mounts.Select(mount => mount.Id.Value).ToArray(), 3);
            GUILayout.Label("Цель");
            fireTarget = GUILayout.SelectionGrid(fireTarget, names, 4);
            fireMoving = GUILayout.Toggle(fireMoving, "Движение и вращение цели");
            fireAlly = GUILayout.Toggle(fireAlly, "Союзная цель");
            fireBase = GUILayout.Toggle(fireBase, "Союзная база на линии луча");
            if (!fireBase)
            {
                GUILayout.Label("Союзное препятствие");
                fireBlocker = GUILayout.SelectionGrid(fireBlocker, new[] { "Свободно" }.Concat(names).ToArray(), 4);
            }
            int family = GUILayout.SelectionGrid(fireFamily, Enum.GetNames(typeof(P3WeaponFamily)), 5);
            bool reload = family != fireFamily;
            if (reload) { fireFamily = family; fireModel = 0; }
            var models = FireModels();
            int choice = GUILayout.SelectionGrid(fireModel, models.Select(model => model.Name).ToArray(), 2);
            if (choice != fireModel || reload || fireCost.Length == 0)
            {
                fireModel = choice;
                LoadFireSettings(models[fireModel]);
            }
            var chosen = models[fireModel];
            var pattern = chosen.BaseStats.Pattern;
            if (pattern.HasValue)
            {
                GUILayout.BeginHorizontal();
                fireCost = ResourceField(pattern.Value.Mode == P3FireMode.Continuous ? "МДж/с" : "Стоимость, МДж", fireCost);
                fireCooldown = ResourceField("Перезарядка, с", fireCooldown);
                GUILayout.EndHorizontal();
                if (pattern.Value.Mode is P3FireMode.Continuous or P3FireMode.Charged)
                    fireTime = ResourceField(pattern.Value.Mode == P3FireMode.Charged ? "Зарядка, с" : "Длительность, с", fireTime);
                if (pattern.Value.Mode == P3FireMode.Burst)
                    fireCount = ResourceField("Выстрелов в серии", fireCount);
                if (pattern.Value.Mode == P3FireMode.Burst || pattern.Value.Sequence == P3BarrelSequence.Sequential)
                    fireInterval = ResourceField("Интервал, с", fireInterval);
            }
            fireBarrels = GUILayout.SelectionGrid(fireBarrels - 1, new[] { "1 ствол", "2 ствола", "3 ствола" }, 3) + 1;
            fireEnergy = ResourceField("Энергия, МДж", fireEnergy);
            fireManual = GUILayout.Toggle(fireManual, "Ручной режим носового кардана");
            fireRepeat = GUILayout.Toggle(fireRepeat, "Повторять автоматический огонь");
            if (GUILayout.Button("Расставить корпуса и оснастить установку")) PrepareFire(chosen);
            GUILayout.Label(fireMessage);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (Event.current.type == EventType.Repaint && lastBeam is { } beam)
                DrawBarrelSegment((Vector3)(float3)beam.Start, (Vector3)(float3)beam.End,
                    beam.Contact == P3BeamContact.Blocked ? Color.yellow : Color.cyan, 2);
        }

        private void DrawPreparedFire()
        {
            if (pilot != null)
                return;
            var source = ships[fireCaseSource];
            var mount = source.Battery.Mounts[fireCaseMount];
            var motor = source.Motor;
            source.Battery.Piloted = fireManual;
            var origin = source.Battery.AllowedOrigin(mount);
            mount.RepeatAutomatic = fireRepeat;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Спуск")) source.Battery.Request(fireCaseMount, origin);
            if (origin == ShotOrigin.Manual)
                fireHeld = GUILayout.Toggle(fireHeld, "Удерживать");
            if (GUILayout.Button("1 тик")) StepGuided(1);
            if (GUILayout.Button("Оружейный тик")) StepWeapons();
            if (GUILayout.Button("Применить энергию")) fireMessage = SetFireEnergy(motor) ? "Энергия задана" : "Недостаточно энергии для установки значения";
            if (GUILayout.Button("Переоснастить")) fireMessage = ConfigureFire(FireModels()[fireModel]) ? "Орудия установлены" : "Оснащение отклонено";
            GUILayout.EndHorizontal();
            int step = run.Movement.StepNumber;
            var state = mount.Snapshot(motor.Snapshot.Id, step);
            GUILayout.Label($"{state.Phase} · {origin} · {Status(mount.LastAttempt)} · {motor.Snapshot.P3WeaponEnergyMJ:G9} МДж");
            GUILayout.Label($"Заряд {state.ChargeSeconds:g3} с · Остаток луча {state.BeamSecondsRemaining:g3} с · " +
                $"Следующее действие через {Math.Max(0, state.NextStep - step) * MovementSimulation.StepSeconds:g3} с");
            GUILayout.Label($"Выполнено {state.Fired} · осталось {state.Remaining} · следующий ствол {state.NextBarrel + 1} · цель {state.LockedTarget.Value}");
            if (lastBeam is { } beam)
                GUILayout.Label($"{beam.Contact} {beam.End} · {beam.CostMJ:G6} МДж/ствол\n" +
                    $"Номинально {beam.ShieldF:G6} Ф / {beam.HullHP:G6} HP · фактически {beam.ShieldLostF:G6} Ф / {beam.HullLostHP:G6} HP");
            if (fireAction is { } action)
                GUILayout.Label($"{action.Phase} · {action.Kind} · {Status(action.Reason)} · тик {action.Step}");
        }
    }
}
