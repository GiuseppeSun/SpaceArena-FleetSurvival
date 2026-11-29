using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class EquipmentLoadoutHud
    {
        private readonly Dictionary<DefinitionId, EquipmentDraft> drafts = new();
        private DefinitionId hull;
        private int selected, movingFrom = -1;
        private string message, tooltip;
        private Vector2 stockScroll, slotsScroll, previewScroll;

        internal void Draw(MixedRun run, Rect area, bool canInteract)
        {
            bool enabled = GUI.enabled;
            bool canUse = canInteract && enabled;
            var loadouts = run.Loadouts;
            var hulls = run.FleetRights.Hulls;
            if (!hull.IsValid)
                hull = hulls[0].Id;
            var current = loadouts.ReadConfirmed(hull);
            if (current == null)
                return;
            if (!drafts.TryGetValue(hull, out var draft) && loadouts.CanEdit)
            {
                draft = loadouts.BeginDraft(hull);
                drafts.Add(hull, draft);
            }
            var pending = draft?.Preview ?? current;
            var layout = pending.Layout;
            var availability = loadouts.Availability(draft);
            var items = pending.Items;
            Action edit = null;
            bool apply = false;

            GUILayout.BeginArea(area);
            GUILayout.BeginHorizontal();
            foreach (var option in hulls)
            {
                GUI.enabled = canUse && hull != option.Id && loadouts.ReadConfirmed(option.Id) != null;
                if (GUILayout.Button(option.Name, GUILayout.Height(28)))
                    edit = () =>
                    {
                        hull = option.Id;
                        selected = 0;
                        movingFrom = -1;
                        stockScroll = slotsScroll = previewScroll = Vector2.zero;
                        message = null;
                    };
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            bool canEdit = canUse && loadouts.CanEdit && draft != null && current == draft.Original;
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(area.width * 0.22f));
            GUILayout.Label("Склад");
            stockScroll = GUILayout.BeginScrollView(stockScroll);
            foreach (var item in run.Equipment.Catalog)
            {
                int available = run.Equipment.Count(item.Id);
                foreach (var assigned in items)
                    if (assigned?.Definition == item && assigned.Location == EquipmentLocation.Stock)
                        available--;
                string type = item.Weapon.HasValue ? "Оружие" : "Модуль";
                GUI.enabled = canEdit && available > 0 && layout.Accepts(selected, item);
                string marker = items[selected]?.Definition == item ? "▸ " : "";
                var content = new GUIContent($"{marker}{item.Name}\n{type} · {available:N0}", EquipmentStockHud.Describe(item));
                if (GUILayout.Button(content, GUILayout.Height(38)))
                    edit = () =>
                    {
                        foreach (var instance in run.Equipment.Stock)
                            if (instance.Definition == item && !Contains(draft.Items, instance))
                            {
                                Assign(loadouts, draft, instance);
                                break;
                            }
                    };
            }
            GUI.enabled = enabled;
            if (draft?.Changed == true)
            {
                foreach (var item in current.Items)
                {
                    if (item == null || Contains(items, item) || !layout.Accepts(selected, item.Definition))
                        continue;
                    GUI.enabled = canEdit;
                    if (GUILayout.Button(new GUIContent($"{item.Definition.Name}\nСнято в черновике",
                        EquipmentStockHud.Describe(item.Definition))))
                        edit = () => Assign(loadouts, draft, item);
                }
                GUI.enabled = enabled;
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            float slotsWidth = area.width * 0.40f;
            GUILayout.BeginVertical(GUILayout.Width(slotsWidth));
            GUILayout.Label("Оружейные ячейки");
            slotsScroll = GUILayout.BeginScrollView(slotsScroll);
            GUI.enabled = canUse;
            for (int row = 0; row < layout.Weapons.Count; row += 2)
            {
                GUILayout.BeginHorizontal();
                for (int i = row; i < Mathf.Min(row + 2, layout.Weapons.Count); i++)
                {
                    if (PositionButton(i, layout.Weapons[i].Name, items[i]?.Definition.Name))
                        edit = Select(loadouts, draft, i);
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = enabled;
            GUILayout.Label($"Модульная сетка {layout.Width}×{layout.Height}");
            var moduleWidth = GUILayout.Width((slotsWidth - 36f) / layout.Width);
            GUI.enabled = canUse;
            for (int row = 0; row < layout.Height; row++)
            {
                GUILayout.BeginHorizontal();
                for (int column = 0; column < layout.Width; column++)
                {
                    int position = layout.Weapons.Count + row * layout.Width + column;
                    var module = items[position]?.Definition;
                    string label = module == null ? "—" :
                        module.Module.Value.Effect == EquipmentEffect.WeaponDamage ? "Урон" : "Щит";
                    if (PositionButton(position, $"{row + 1}.{column + 1}", label, moduleWidth))
                        edit = Select(loadouts, draft, position);
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = enabled;
            string selectedName = selected < layout.Weapons.Count ? layout.Weapons[selected].Name :
                $"Модуль {(selected - layout.Weapons.Count) / layout.Width + 1}." +
                $"{(selected - layout.Weapons.Count) % layout.Width + 1}";
            GUILayout.Label($"{selectedName} · {items[selected]?.Definition.Name ?? "Пусто"}");
            GUILayout.BeginHorizontal();
            GUI.enabled = canEdit && items[selected] != null;
            if (GUILayout.Button("Снять"))
                edit = () => Assign(loadouts, draft, null);
            if (GUILayout.Button(movingFrom < 0 ? "Переместить" : "Отменить перенос"))
                edit = () =>
                {
                    movingFrom = movingFrom < 0 ? selected : -1;
                    message = movingFrom >= 0 ? "Выберите ячейку назначения" : null;
                };
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.BeginVertical(GUILayout.Width(area.width - slotsWidth - area.width * 0.22f - 16f));
            GUILayout.Label("Характеристики");
            previewScroll = GUILayout.BeginScrollView(previewScroll);
            DrawPreview(current, pending);
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            if (Event.current.type == EventType.Repaint)
                tooltip = GUI.tooltip;
            GUILayout.Label(string.IsNullOrEmpty(tooltip) ? " " : tooltip, GUILayout.Height(25));
            GUILayout.BeginHorizontal();
            GUILayout.Label(draft?.Changed == true ? "Есть неподтверждённые изменения" :
                current.Mounts.IsEmpty ? "Подтверждённый пресет · без оружия" : "Подтверждённый пресет");
            GUI.enabled = canUse && draft != null && (draft.Changed || availability == RefitAvailability.StaleDraft);
            if (GUILayout.Button("Отменить", GUILayout.Width(105)))
                edit = () => ResetDraft(loadouts, draft);
            GUI.enabled = canUse && availability == RefitAvailability.Available;
            apply = GUILayout.Button("Применить", GUILayout.Width(105));
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            string hint = availability == RefitAvailability.NoChanges && current.Mounts.IsEmpty
                ? "Изготовьте орудие в «Каталоге», установите его и нажмите «Применить»"
                : Reason(availability);
            GUILayout.Label(message ?? hint ?? $"Живых кораблей этого класса · {run.FleetRights.ReadHull(hull).AliveCount}");
            GUILayout.EndArea();

            edit?.Invoke();
            if (!apply)
                return;
            var result = loadouts.Apply(draft);
            if (result != RefitAvailability.Available)
            {
                message = Reason(result);
                return;
            }

            ResetDraft(loadouts, draft);
            message = "Оснащение применено";
        }

        private bool PositionButton(int position, string name, string item, params GUILayoutOption[] options)
        {
            string marker = selected == position ? "▸ " : "";
            return GUILayout.Button($"{marker}{name}\n{item ?? "—"}", options);
        }

        private Action Select(EquipmentLoadouts loadouts, EquipmentDraft draft, int to) => () =>
        {
            if (movingFrom >= 0 && to != movingFrom)
            {
                if (!loadouts.Move(draft, movingFrom, to))
                {
                    message = "Предмет не подходит к выбранной ячейке";
                    return;
                }
                movingFrom = -1;
            }
            selected = to;
            message = movingFrom < 0 ? null : "Выберите ячейку назначения";
        };

        private static bool Contains(IReadOnlyList<EquipmentInstance> items, EquipmentInstance item)
        {
            foreach (var installed in items)
                if (installed == item)
                    return true;
            return false;
        }

        private void Assign(EquipmentLoadouts loadouts, EquipmentDraft draft, EquipmentInstance item)
        {
            if (loadouts.Assign(draft, selected, item))
            {
                movingFrom = -1;
                message = null;
            }
            else
                message = "Предмет недоступен для выбранной ячейки";
        }

        private void ResetDraft(EquipmentLoadouts loadouts, EquipmentDraft draft)
        {
            loadouts.Cancel(draft);
            drafts.Remove(hull);
            movingFrom = -1;
            message = null;
        }

        private static void DrawPreview(EquipmentPreset current, EquipmentPreset pending)
        {
            var a = current.Stats;
            var b = pending.Stats;
            GUILayout.Label("Сейчас → после применения");
            Metric("Фактическая BR", current.Rating.Actual, pending.Rating.Actual);
            Metric("Установленные стволы", current.Mounts.Length, pending.Mounts.Length, "N0");
            GUILayout.Label("При полной скорострельности");
            Metric("Суммарный DPS по корпусу", current.TotalHullDps, pending.TotalHullDps);
            Metric("Суммарный DPS по щитам", current.TotalShieldDps, pending.TotalShieldDps);
            Metric("Потребление, МВт", current.WeaponPowerWatts / Laser.JoulesPerMegajoule,
                pending.WeaponPowerWatts / Laser.JoulesPerMegajoule);
            double horizon = BattleRatingCalculator.Stock.HorizonSeconds;
            Metric($"Энергия на {horizon:G} с огня", current.Rating.Energy, pending.Rating.Energy, "P0");
            if (pending.Rating.Energy < 1d)
                GUILayout.Label("Доступная энергия ограничивает BR");
            GUILayout.Space(5);
            Metric("Корпус, HP", a.MaxHull, b.MaxHull, "N0");
            Metric("Щиты, МДж", a.MaxShield, b.MaxShield);
            Metric("Восстановление щитов, МДж/с", a.ShieldRecoveryPerSecond, b.ShieldRecoveryPerSecond);
            Metric("Оружейная энергия, МДж", a.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule,
                b.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule);
            Metric("Генерация энергии, МВт", a.WeaponEnergyRecoveryPerSecond / Laser.JoulesPerMegajoule,
                b.WeaponEnergyRecoveryPerSecond / Laser.JoulesPerMegajoule);
            Metric("Скорость, м/с", a.Motion.NominalSpeed, b.Motion.NominalSpeed);
            Metric("Ускорение, м/с²", a.Motion.ForwardThrust / a.Motion.MassKilograms,
                b.Motion.ForwardThrust / b.Motion.MassKilograms);
            Metric("Разворот, °/с", a.Motion.MaxAngularSpeed * Mathf.Rad2Deg, b.Motion.MaxAngularSpeed * Mathf.Rad2Deg);
            for (int i = 0; i < current.Layout.Weapons.Count; i++)
            {
                var oldGun = current.GunAt(i);
                var newGun = pending.GunAt(i);
                if (oldGun == null && newGun == null)
                    continue;
                GUILayout.Space(5);
                GUILayout.Label($"{current.Layout.Weapons[i].Name} · {current.Items[i]?.Definition.Name ?? "—"} → " +
                    $"{pending.Items[i]?.Definition.Name ?? "—"}");
                double aRate = oldGun is FixedGun first ? 1000d / first.IntervalMilliseconds : 0d;
                double bRate = newGun is FixedGun next ? 1000d / next.IntervalMilliseconds : 0d;
                Metric("Урон по корпусу", oldGun?.HullDamage ?? 0, newGun?.HullDamage ?? 0);
                Metric("Урон по щитам, МДж", oldGun?.ShieldDamageMegajoules ?? 0, newGun?.ShieldDamageMegajoules ?? 0);
                Metric("DPS по корпусу", (oldGun?.HullDamage ?? 0) * aRate, (newGun?.HullDamage ?? 0) * bRate);
                Metric("DPS по щитам", (oldGun?.ShieldDamageMegajoules ?? 0) * aRate,
                    (newGun?.ShieldDamageMegajoules ?? 0) * bRate);
                Metric("Дальность, м", oldGun?.Range ?? 0, newGun?.Range ?? 0, "N0");
            }
        }

        private static void Metric(string name, double current, double next, string format = "N2")
        {
            var color = GUI.contentColor;
            string before = current.ToString(format);
            string after = next.ToString(format);
            if (before != after)
                GUI.contentColor = next > current ? new Color(0.46f, 1f, 0.63f) : new Color(1f, 0.48f, 0.45f);
            GUILayout.Label($"{name}\n{before} → {after}");
            GUI.contentColor = color;
        }

        private static string Reason(RefitAvailability reason) => reason switch
        {
            RefitAvailability.Available => null,
            RefitAvailability.NoChanges => "Нет изменений для применения",
            RefitAvailability.ActiveBattle => "Применение доступно после боя в фазе подготовки",
            RefitAvailability.RunEnded => "Забег завершён",
            RefitAvailability.BaseDestroyed => "База уничтожена",
            RefitAvailability.HullUnavailable => "Корпус недоступен",
            RefitAvailability.StaleDraft => "Пресет уже изменился. Отмените устаревший черновик",
            _ => "Один или несколько экземпляров недоступны или размещены неверно"
        };
    }
}
