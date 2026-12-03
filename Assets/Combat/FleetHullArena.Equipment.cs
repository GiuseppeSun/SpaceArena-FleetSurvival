using System;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private bool showEquipment, equipmentBase;
        private int equipmentModel, equipmentRotation, equipmentMount;
        private InstanceId equipmentSelection;
        private Vector2 equipmentScroll;
        private string equipmentX = "0", equipmentY = "0", equipmentNote = "";
        private string equipmentShield = "0", equipmentHull = "0", equipmentEnergy = "0";

        private static P3EquipmentModel EquipmentModel(string suffix) =>
            SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b9.test." + suffix));

        private void StartEquipmentDemo(bool mixed)
        {
            if (mixed)
                StartModuleDemo(surface: false, includeFire: true);
            else
                ResetFleet(modules: true);
            showModules = false;
            showEquipment = true;
            Select(3);
            Overview();
            var ship = ships[3].Motor.Snapshot;
            var resources = ship.Stats.P3Resources;
            run.TrySetP3Resources(ship.Id, resources.WithMaximums(resources.MaxHullHP, 200000, resources.MaxWeaponEnergyMJ));
            var equipment = weaponRun.Equipment;
            var draft = equipment.Read(ship.Id).Grid.Placements.ToList();
            draft.AddRange(new[]
            {
                new P3EquipmentPlacement(default, EquipmentModel("shield"), new Vector2Int(3, 1), 0),
                new P3EquipmentPlacement(default, EquipmentModel("coupler"), new Vector2Int(5, 0), 0),
                new P3EquipmentPlacement(default, EquipmentModel("regenerator"), new Vector2Int(4, 2), 0),
                new P3EquipmentPlacement(default, EquipmentModel("reserve"), new Vector2Int(5, 3), 0)
            });
            if (!equipment.TryApplyDiagnostic(ship.Id, draft, out equipmentNote))
                throw new InvalidOperationException(equipmentNote);
            run.QueueP3DiagnosticHit(ship.Id, float.MaxValue, 0);
            StepWeapons();
            var state = equipment.Read(ship.Id);
            equipmentSelection = state.Grid.Placements[^1].Id;
            int active = state.Conditions.Values.Count(condition => condition.Phase == P3ConditionPhase.Active);
            Debug.Log(FormattableString.Invariant($"FS-P3-B9 demo ready: mixed={mixed}, modules={state.Grid.Placements.Count}, occupied={state.Grid.OccupiedCount}, permanentShield={state.Permanent.MaxShield}, effectiveShield={state.Effective.MaxShield}, active={active}."));
        }

        private void DrawEquipment()
        {
            var motor = equipmentBase && moduleBase != null ? moduleBase : ships[selected].Motor;
            var ship = motor.Snapshot;
            var state = weaponRun.Equipment.Read(ship.Id);
            GUILayout.BeginArea(new Rect(16, 79, Mathf.Min(920, Screen.width - 32), Screen.height - 98), GUI.skin.box);
            equipmentScroll = GUILayout.BeginScrollView(equipmentScroll);
            if (moduleBase == null && GUILayout.Button("Развернуть диагностическую базу"))
            {
                ResetFleet(modules: true);
                equipmentBase = true;
            }
            else if (moduleBase != null)
                equipmentBase = GUILayout.Toggle(equipmentBase, "Сетка дредноута-базы");
            if (state == null || ship.Resources.LifeStatus != ShipLifeStatus.Alive)
                GUILayout.Label("Носитель недоступен.");
            else
            {
                var grid = state.Grid;
                GUILayout.Label($"{(motor == moduleBase ? "Дредноут-база" : ship.Configuration.Hull.DisplayName)}  {grid.Size.x} × {grid.Size.y}  ·  " +
                    $"занято {grid.OccupiedCount} клеток, {grid.Placements.Count} модулей  ·  ревизия {state.Version}");
                DrawEquipmentGrid(grid);
                DrawEquipmentCommands(ship, state);
                DrawEquipmentResources(ship, state);
                DrawEquipmentEffects(ship, state);
                if (motor != moduleBase)
                    DrawEquipmentWeapons(ships[selected].Battery);
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawEquipmentGrid(P3EquipmentGrid grid)
        {
            for (int y = 0; y < grid.Size.y; y++)
            {
                GUILayout.BeginHorizontal();
                for (int x = 0; x < grid.Size.x; x++)
                {
                    var cell = new Vector2Int(x, y);
                    var occupant = grid.At(cell);
                    GUI.backgroundColor = occupant == equipmentSelection && occupant.IsValid ? Color.cyan :
                        occupant.IsValid ? new Color(0.65f, 0.85f, 1) : Color.white;
                    if (GUILayout.Button(occupant.IsValid ? $"{occupant.Value}" : "·", GUILayout.Width(37)))
                    {
                        if (occupant.IsValid)
                        {
                            var placement = grid.Placements.First(module => module.Id == occupant);
                            equipmentSelection = occupant;
                            equipmentX = $"{placement.Anchor.x}";
                            equipmentY = $"{placement.Anchor.y}";
                            equipmentRotation = placement.Rotation;
                        }
                        else
                        {
                            equipmentX = $"{x}";
                            equipmentY = $"{y}";
                        }
                    }
                }
                GUI.backgroundColor = Color.white;
                GUILayout.EndHorizontal();
            }
        }

        private void DrawEquipmentCommands(in ShipSnapshot ship, P3EquipmentState state)
        {
            var models = SurvivalCatalog.Stock.EquipmentModules.Models;
            var model = models[equipmentModel];
            var selectedModule = state.Grid.Placements.FirstOrDefault(module => module.Id == equipmentSelection);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("‹", GUILayout.Width(34))) equipmentModel = (equipmentModel + models.Count - 1) % models.Count;
            GUILayout.Label(model.Name, GUILayout.Width(190));
            if (GUILayout.Button("›", GUILayout.Width(34))) equipmentModel = (equipmentModel + 1) % models.Count;
            equipmentX = ResourceField("X", equipmentX);
            equipmentY = ResourceField("Y", equipmentY);
            if (GUILayout.Button($"{equipmentRotation * 90}°", GUILayout.Width(64))) equipmentRotation = (equipmentRotation + 1) % 4;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = run.Movement.Paused;
            if (GUILayout.Button("Установить")) UpdateEquipment(ship.Id, state, model, null, equipmentRotation);
            GUI.enabled = run.Movement.Paused && selectedModule != null;
            if (GUILayout.Button("Переместить")) UpdateEquipment(ship.Id, state, selectedModule.Model, selectedModule, equipmentRotation);
            if (GUILayout.Button("Повернуть на 90°"))
            {
                equipmentX = $"{selectedModule.Anchor.x}";
                equipmentY = $"{selectedModule.Anchor.y}";
                UpdateEquipment(ship.Id, state, selectedModule.Model, selectedModule, (selectedModule.Rotation + 1) % 4);
            }
            if (GUILayout.Button("Снять"))
                equipmentNote = weaponRun.Equipment.Remove(ship.Id, selectedModule.Id) ? "Модуль снят." : "Снятие отклонено.";
            GUI.enabled = run.Movement.Paused;
            if (GUILayout.Button("Очистить сетку"))
                weaponRun.Equipment.TryApplyDiagnostic(ship.Id, Array.Empty<P3EquipmentPlacement>(), out equipmentNote);
            GUI.enabled = true;
            if (GUILayout.Button("1 физ. тик")) StepGuided(1);
            if (GUILayout.Button("1 рабочий тик")) StepWeapons();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(equipmentNote)) GUILayout.Label(equipmentNote);
        }

        private void UpdateEquipment(InstanceId id, P3EquipmentState state, P3EquipmentModel model,
            P3EquipmentPlacement previous, int rotation)
        {
            if (!int.TryParse(equipmentX, out int x) || !int.TryParse(equipmentY, out int y))
            {
                equipmentNote = "Введите целые координаты X и Y.";
                return;
            }
            var draft = state.Grid.Placements.Where(placement => placement != previous).ToList();
            draft.Add(new P3EquipmentPlacement(previous?.Id ?? default, model, new Vector2Int(x, y), rotation));
            if (!weaponRun.Equipment.TryApplyDiagnostic(id, draft, out equipmentNote))
                return;
            equipmentSelection = previous?.Id ?? weaponRun.Equipment.Read(id).Grid.Placements[^1].Id;
            equipmentRotation = rotation;
            equipmentNote = $"Размещён {model.Name}, #{equipmentSelection.Value}.";
        }

        private void DrawEquipmentResources(in ShipSnapshot ship, P3EquipmentState state)
        {
            var b = state.Base.P3Resources;
            var p = state.Permanent.P3Resources;
            var e = state.Effective.P3Resources;
            GUILayout.Label("Характеристики   Base → Permanent → Effective");
            GUILayout.Label($"HP {b.MaxHullHP:G} → {p.MaxHullHP:G} → {e.MaxHullHP:G}   |   Щит {b.MaxShieldF:G} → {p.MaxShieldF:G} → {e.MaxShieldF:G} Ф");
            GUILayout.Label($"Регенерация {b.ShieldRecoveryFPerSecond:G} → {p.ShieldRecoveryFPerSecond:G} → {e.ShieldRecoveryFPerSecond:G} Ф/с   |   Задержка {b.ShieldRecoveryDelaySeconds:G} → {p.ShieldRecoveryDelaySeconds:G} → {e.ShieldRecoveryDelaySeconds:G} с");
            GUILayout.Label($"Энергия {b.MaxWeaponEnergyMJ:G} → {p.MaxWeaponEnergyMJ:G} → {e.MaxWeaponEnergyMJ:G} МДж   |   Генерация {b.GeneratorPowerMW:G} → {p.GeneratorPowerMW:G} → {e.GeneratorPowerMW:G} МВт");
            if (state.Base.Motion.Flight is HullFlightProfile bf && state.Permanent.Motion.Flight is HullFlightProfile pf &&
                state.Effective.Motion.Flight is HullFlightProfile ef && !equipmentBase)
            {
                GUILayout.Label($"Вперёд {bf.ForwardSpeed:G5} → {pf.ForwardSpeed:G5} → {ef.ForwardSpeed:G5}   |   Боком {bf.LateralSpeed:G5} → {pf.LateralSpeed:G5} → {ef.LateralSpeed:G5}   |   Назад {bf.ReverseSpeed:G5} → {pf.ReverseSpeed:G5} → {ef.ReverseSpeed:G5} м/с");
                GUILayout.Label($"Ускорение {bf.ForwardAcceleration:G5} → {pf.ForwardAcceleration:G5} → {ef.ForwardAcceleration:G5} м/с²   |   Поворот {bf.MaxAngularSpeed:G5} → {pf.MaxAngularSpeed:G5} → {ef.MaxAngularSpeed:G5} рад/с");
            }
            GUILayout.Label($"Текущие ресурсы   {ship.Resources.Hull:G}/{e.MaxHullHP:G} HP   |   " +
                $"{ship.Resources.Shield:G}/{e.MaxShieldF:G} Ф   |   {ship.P3WeaponEnergyMJ:G}/{e.MaxWeaponEnergyMJ:G} МДж");
            GUILayout.BeginHorizontal();
            GUI.enabled = run.Movement.Paused;
            equipmentShield = ResourceField("Урон Ф", equipmentShield);
            equipmentHull = ResourceField("Урон HP", equipmentHull);
            if (GUILayout.Button("Поставить попадание в очередь") && TryNumber(equipmentShield, out float ds) && TryNumber(equipmentHull, out float dh))
                equipmentNote = run.QueueP3DiagnosticHit(ship.Id, ds, dh) ? "Попадание на следующем физическом тике." : "Попадание отклонено.";
            equipmentEnergy = ResourceField("МДж", equipmentEnergy);
            if (GUILayout.Button("Задать") && TryNumber(equipmentEnergy, out double energy))
                equipmentNote = run.TrySetDiagnosticP3Energy(ship.Id, energy) ? "Текущая энергия установлена." : "Проверьте диапазон энергии.";
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        private void DrawEquipmentEffects(in ShipSnapshot ship, P3EquipmentState state)
        {
            var selection = state.Grid.Placements.FirstOrDefault(module => module.Id == equipmentSelection);
            if (selection == null)
                return;
            var id = selection.Id;
            GUILayout.Label($"#{id.Value}   {selection.Model.Name}   {selection.Anchor}   {selection.Rotation * 90}°");
            foreach (var edge in state.Grid.Neighbors)
                if (edge.First == id || edge.Second == id)
                    GUILayout.Label($"#{(edge.First == id ? edge.Second : edge.First).Value}   общих сторон {edge.Sides}, углов {edge.Corners}");
            foreach (var local in state.Grid.Adjustments)
                if (local.Source == id || local.Target == id)
                    GUILayout.Label($"#{local.Source.Value} → #{local.Target.Value}   {local.TargetEffect} × {local.Applications}");
            foreach (var effect in selection.Model.Permanent)
                GUILayout.Label($"{effect.Id}   {effect.Kind}   {effect.Value:G5} → {state.Grid.Effect(id, effect.Id).Value:G5}");
            foreach (var effect in selection.Model.Local)
                GUILayout.Label($"{effect.Id}   {effect.Mode}   исходящее {effect.Fraction:P0}   |   " +
                    $"с учётом соседей {state.Grid.LocalMagnitude(id, effect.Id):P0}");
            foreach (var condition in selection.Model.Conditions)
            {
                var progress = state.Conditions[(id, condition.Id)];
                var ratio = condition.ReadRatio(ship, state.Permanent.P3Resources);
                double remaining = Math.Max(0, progress.Until - weaponRun.Equipment.WorkingTick) / 10d;
                GUILayout.Label($"{condition.Resource} {condition.Operator} {condition.Threshold:P0}   |   " +
                    $"{(ratio.HasValue ? ratio.Value.ToString("P2") : "—")}   |   {progress.Phase} {remaining:F1} с");
                foreach (var effect in condition.Effects)
                    GUILayout.Label($"   {effect.Id}   {effect.Kind}   " +
                        $"{(progress.Phase == P3ConditionPhase.Active ? state.Grid.Effect(id, effect.Id).Value : 0):G5}");
            }
            if (weaponRun.Modules.Read(id) is { } functional)
                GUILayout.Label($"Заряды {functional.Charges} / {functional.Model.Stats.MaxCharges}   |   " +
                    $"восстановление {functional.RechargeElapsed:F2} с   |   HP/с {functional.Model.Stats.RepairPerSecond:G}");
        }

        private void DrawEquipmentWeapons(P3Battery battery)
        {
            if (battery.Mounts.Count == 0)
                return;
            equipmentMount %= battery.Mounts.Count;
            var mount = battery.Mounts[equipmentMount];
            if (GUILayout.Button($"Установка {mount.Definition.Id}   ›", GUILayout.Width(200)))
                equipmentMount = (equipmentMount + 1) % battery.Mounts.Count;
            for (int i = 0; i < mount.Definition.Barrels; i++)
                if (mount.At(i) is { } weapon)
                {
                    string Line(in P3WeaponStats stats) => $"{stats.ShieldDamageF:G5} Ф, {stats.HullDamageHP:G5} HP, " +
                        $"{stats.RangeMetres:G5} м, {stats.ShotCostMJ:G5} {(stats.Pattern?.Mode == P3FireMode.Continuous ? "МВт" : "МДж")}, " +
                        $"{(stats.Pattern is { } pattern ? 60 / pattern.CooldownSeconds : stats.RoundsPerMinute):G5}/мин, {stats.SpreadDegrees:G5}°";
                    GUILayout.Label($"#{weapon.Id.Value}   {weapon.Model.Name}   ·   {mount.Phase(run.Movement.StepNumber)}");
                    GUILayout.Label($"Base {Line(weapon.BaseStats)}\nPermanent {Line(weaponRun.Equipment.PermanentWeapon(mount, weapon))}\nEffective {Line(weapon.Stats)}");
                }
        }
    }
}
