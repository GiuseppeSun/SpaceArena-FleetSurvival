using System;
using BigInteger = System.Numerics.BigInteger;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class EquipmentStockHud
    {
        private static readonly string[] Filters = { "Всё", "Оружие", "Модули" };
        private Vector2 scroll;
        private int filter;
        private EquipmentItemDefinition selected;
        private BigInteger quantity = BigInteger.One;
        private bool rejected;

        internal void Draw(EquipmentStock stock, Rect area, bool canInteract)
        {
            bool enabled = GUI.enabled;
            bool canUse = enabled && canInteract;
            var pending = stock.PendingCraft;
            Action apply = null;

            GUILayout.BeginArea(area);
            GUI.enabled = canUse;
            int next = GUILayout.Toolbar(filter, Filters, GUILayout.Height(28));
            if (next != filter)
            {
                filter = next;
                scroll = Vector2.zero;
            }
            GUI.enabled = enabled;
            scroll = GUILayout.BeginScrollView(scroll, false, true);
            foreach (var item in stock.Catalog)
            {
                if (filter != 0 && (int)item.Category + 1 != filter)
                    continue;
                GUI.enabled = canUse;
                string type = item.Category == EquipmentCategory.Weapon ? "Оружие" : "Модуль";
                if (GUILayout.Button($"{(item == selected ? "▸ " : "")}{item.Name}  ·  {type}  ·  {item.Price:N0}  ·  На складе {stock.Count(item.Id):N0}",
                    GUILayout.Height(27)))
                    apply = () =>
                    {
                        selected = item;
                        quantity = BigInteger.One;
                        rejected = false;
                    };
                GUI.enabled = enabled;
                GUILayout.Label(Describe(item), GUI.skin.label);
                if (item == selected)
                    DrawDetails(item);
                GUILayout.Space(3);
            }
            GUILayout.EndScrollView();

            if (pending is { } request)
            {
                GUILayout.Label($"Подтвердите изготовление {request.Item.Name} × {request.Quantity:N0} за {request.Price:N0}");
                var reason = Reason(stock.Availability(request.Item.Id, request.Quantity));
                if (reason != null)
                    GUILayout.Label(reason);
                GUILayout.BeginHorizontal();
                GUI.enabled = canUse && reason == null;
                if (GUILayout.Button("Подтвердить"))
                    apply = () => rejected = !stock.ConfirmCraft(request.Command);
                GUI.enabled = canUse;
                if (GUILayout.Button("Отмена"))
                    apply = () => stock.CancelCraft(request.Command);
                GUI.enabled = enabled;
                GUILayout.EndHorizontal();
            }
            else if (selected != null)
            {
                var maximum = stock.MaxQuantity(selected);
                var availability = stock.Availability(selected.Id, quantity);
                GUILayout.BeginHorizontal();
                GUI.enabled = canUse && quantity > BigInteger.One;
                if (GUILayout.Button("−", GUILayout.Width(32)))
                    apply = () => quantity--;
                GUI.enabled = enabled;
                GUILayout.Label($"Количество {quantity:N0}", GUILayout.ExpandWidth(false));
                GUI.enabled = canUse && quantity < maximum;
                if (GUILayout.Button("+", GUILayout.Width(32)))
                    apply = () => quantity++;
                GUI.enabled = canUse && maximum > 0;
                if (GUILayout.Button("Макс.", GUILayout.Width(62)))
                    apply = () => quantity = maximum;
                GUILayout.FlexibleSpace();
                GUI.enabled = enabled;
                GUILayout.Label($"Итого {selected.Price * quantity:N0}", GUILayout.ExpandWidth(false));
                GUI.enabled = canUse && availability == CraftAvailability.Available;
                if (GUILayout.Button("Изготовить", GUILayout.Width(108)))
                    apply = () => rejected = stock.RequestCraft(Guid.NewGuid(), selected.Id, quantity) == CraftResult.Rejected;
                GUI.enabled = enabled;
                GUILayout.EndHorizontal();
                GUILayout.Label(Reason(availability) ?? (rejected ? "Изготовление отклонено" : " "));
            }
            else
                GUILayout.Label("Выберите предмет для изготовления");
            GUILayout.EndArea();
            apply?.Invoke();
        }

        private static void DrawDetails(EquipmentItemDefinition item)
        {
            if (item.Weapon is not FixedGun gun)
            {
                GUILayout.Label($"Область действия · весь корабль");
                return;
            }

            double rate = 1000d / gun.IntervalMilliseconds;
            GUILayout.Label($"DPS · {gun.HullDamage * rate:N2} по корпусу / {gun.ShieldDamageMegajoules * rate:N2} МДж/с по щитам");
            GUILayout.Label($"Скорость снаряда {gun.Speed:N0} м/с · Расход {gun.CostJoules / Laser.JoulesPerMegajoule:N2} МДж/выстр.");
            GUILayout.Label($"Среднее потребление {gun.CostJoules * rate / Laser.JoulesPerMegajoule:N2} МВт");
            GUILayout.Label("Совместимость · оружейные ячейки истребителя и фрегата");
        }

        internal static string Describe(EquipmentItemDefinition item)
        {
            if (item.Weapon is FixedGun weapon)
                return $"{weapon.HullDamage:G} по корпусу · {weapon.ShieldDamageMegajoules:G} МДж по щитам · " +
                    $"{weapon.Range:N0} м · {60_000d / weapon.IntervalMilliseconds:N0} выстр./мин";

            var module = item.Module.Value;
            string effect = module.Effect == EquipmentEffect.WeaponDamage
                ? "к урону всех орудий по корпусу и щиту"
                : "к максимальной ёмкости щита";
            return $"{module.Width}×{module.Height} · +{module.BonusFraction:P0} {effect}";
        }

        private static string Reason(CraftAvailability availability) => availability switch
        {
            CraftAvailability.Available => null,
            CraftAvailability.RunEnded => "Забег завершён",
            CraftAvailability.InsufficientScrap => "Недостаточно металлолома",
            CraftAvailability.InvalidQuantity => "Выберите положительное количество",
            CraftAvailability.StockCapacity => "На складе недостаточно места для всей партии",
            _ => "Предмет недоступен"
        };
    }
}
