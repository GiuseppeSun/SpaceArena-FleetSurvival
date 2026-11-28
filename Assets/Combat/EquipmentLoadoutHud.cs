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
        private string message;
        private Vector2 scroll;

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

            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.BeginHorizontal();
            foreach (var option in hulls)
            {
                GUI.enabled = canUse && hull != option.Id && loadouts.ReadConfirmed(option.Id) != null;
                if (GUILayout.Button(option.Name))
                    edit = () =>
                    {
                        hull = option.Id;
                        selected = 0;
                        movingFrom = -1;
                        scroll = Vector2.zero;
                        message = null;
                    };
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            bool canEdit = canUse && loadouts.CanEdit && draft != null && current == draft.Original;
            GUILayout.BeginHorizontal();
            GUI.enabled = canUse && availability == RefitAvailability.Available;
            apply = GUILayout.Button("Применить");
            GUI.enabled = canUse && loadouts.CanEdit && draft != null &&
                (draft.Changed || availability == RefitAvailability.StaleDraft);
            if (GUILayout.Button("Отменить"))
                edit = () => ResetDraft(loadouts, draft);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            GUILayout.Label(draft?.Changed == true ? "Есть неподтверждённые изменения" : "Подтверждённое оснащение");
            GUILayout.Label(message ?? Reason(availability) ?? (canUse
                ? $"Применится к кораблям: {run.FleetRights.ReadHull(hull).AliveCount}"
                : "Esc освобождает курсор"));

            scroll = GUILayout.BeginScrollView(scroll, false, true);
            GUILayout.Label("Оружейные ячейки");
            GUI.enabled = canUse;
            for (int row = 0; row < layout.Weapons.Count; row += 2)
            {
                GUILayout.BeginHorizontal();
                for (int i = row; i < Mathf.Min(row + 2, layout.Weapons.Count); i++)
                {
                    var name = layout.Weapons[i].Name;
                    if (PositionButton(i, name, items[i]?.Definition.Name))
                        edit = Select(loadouts, draft, i);
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = enabled;
            GUILayout.Label($"Модули {layout.Width}×{layout.Height}");
            var moduleWidth = GUILayout.Width(Mathf.Max(30f, (area.width - 50f) / layout.Width));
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

            GUILayout.Label("Со склада в выбранную ячейку");
            bool listed = DrawItems(loadouts, draft, layout, run.Equipment.Stock, canEdit, ref edit);
            if (!listed)
                GUILayout.Label("Нет подходящих свободных предметов");
            if (draft?.Changed == true)
            {
                bool heading = false;
                foreach (var item in current.Items)
                {
                    if (item == null || !loadouts.CanAssign(draft, selected, item) || item == items[selected])
                        continue;
                    if (!heading)
                    {
                        GUILayout.Label("Снято в черновике");
                        heading = true;
                    }
                    GUI.enabled = canEdit;
                    if (GUILayout.Button(item.Definition.Name))
                        edit = () => Assign(loadouts, draft, item);
                    GUI.enabled = enabled;
                }
            }
            DrawPreview(current, pending);
            GUILayout.EndScrollView();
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

        private bool DrawItems(EquipmentLoadouts loadouts, EquipmentDraft draft, EquipmentLayout layout,
            IReadOnlyList<EquipmentInstance> stock, bool canEdit, ref Action edit)
        {
            bool enabled = GUI.enabled;
            bool listed = false;
            foreach (var item in stock)
            {
                if (!layout.Accepts(selected, item.Definition))
                    continue;
                // Draft items still belong to the warehouse. Show only unassigned ones here.
                if (draft != null && Contains(draft.Items, item))
                    continue;
                listed = true;
                GUI.enabled = canEdit && loadouts.CanAssign(draft, selected, item);
                if (GUILayout.Button($"{item.Definition.Name} · {item.Id.ToString("N").Substring(0, 8)}"))
                    edit = () => Assign(loadouts, draft, item);
                GUI.enabled = enabled;
            }
            return listed;
        }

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
            GUILayout.Label("Характеристики · сейчас → после применения");
            GUILayout.Label($"Корпус, HP   {a.MaxHull:N0} → {b.MaxHull:N0}");
            GUILayout.Label($"Щит, МДж   {a.MaxShield:N2} → {b.MaxShield:N2}");
            GUILayout.Label($"Восстановление щита, МДж/с   {a.ShieldRecoveryPerSecond:N2} → {b.ShieldRecoveryPerSecond:N2}");
            GUILayout.Label($"Оружейная энергия, МДж   {a.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule:N0} → " +
                $"{b.MaxWeaponEnergyJoules / Laser.JoulesPerMegajoule:N0}");
            GUILayout.Label($"Генерация энергии, МВт   {a.WeaponEnergyRecoveryPerSecond / Laser.JoulesPerMegajoule:N0} → " +
                $"{b.WeaponEnergyRecoveryPerSecond / Laser.JoulesPerMegajoule:N0}");
            GUILayout.Label($"Скорость, м/с   {a.Motion.NominalSpeed:N0} → {b.Motion.NominalSpeed:N0}");
            GUILayout.Label($"Ускорение, м/с²   {a.Motion.ForwardThrust / a.Motion.MassKilograms:N1} → " +
                $"{b.Motion.ForwardThrust / b.Motion.MassKilograms:N1}");
            GUILayout.Label($"Разворот, °/с   {a.Motion.MaxAngularSpeed * Mathf.Rad2Deg:N1} → " +
                $"{b.Motion.MaxAngularSpeed * Mathf.Rad2Deg:N1}");
            GUILayout.Label($"Фактическая BR   {current.Rating.Actual:N2} → {pending.Rating.Actual:N2}");
            GUILayout.Label("Урон и DPS указаны по корпусу / щиту");
            for (int i = 0; i < current.Layout.Weapons.Count; i++)
            {
                var oldGun = current.GunAt(i);
                var newGun = pending.GunAt(i);
                if (oldGun == null && newGun == null)
                    continue;
                GUILayout.Label($"{current.Layout.Weapons[i].Name} · {current.Items[i]?.Definition.Name ?? "—"} → " +
                    $"{pending.Items[i]?.Definition.Name ?? "—"}");
                GUILayout.Label($"За выстрел   {Damage(oldGun)} → {Damage(newGun)}");
                GUILayout.Label($"DPS   {Damage(oldGun, true)} → {Damage(newGun, true)}");
                GUILayout.Label($"Дальность, м   {Range(oldGun)} → {Range(newGun)}");
            }
        }

        private static string Damage(FixedGun? value, bool perSecond = false)
        {
            if (value is not FixedGun gun)
                return "—";
            double rate = perSecond ? 1000d / gun.IntervalMilliseconds : 1d;
            return $"{gun.HullDamage * rate:N2} / {gun.ShieldDamageMegajoules * rate:N2}";
        }

        private static string Range(FixedGun? gun) => gun is FixedGun value ? $"{value.Range:N0}" : "—";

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
