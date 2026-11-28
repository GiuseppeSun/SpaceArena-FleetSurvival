using System;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class EquipmentStockHud
    {
        private Vector2 scroll;

        internal void Draw(EquipmentStock stock, Rect area, bool canInteract)
        {
            bool enabled = GUI.enabled;
            bool canUse = enabled && canInteract;
            var pending = stock.PendingCraft;
            Action apply = null;

            GUILayout.BeginArea(area, GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label("Каталог оборудования · в подписи указаны остатки склада");
            foreach (var item in stock.Catalog)
            {
                var availability = stock.Availability(item.Id);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{item.Name} · на складе {stock.Count(item.Id):N0}");
                GUI.enabled = canUse && !pending.HasValue && availability == CraftAvailability.Available;
                if (GUILayout.Button($"Изготовить · {item.Price:N0}", GUILayout.ExpandWidth(false)))
                    apply = () => stock.RequestCraft(Guid.NewGuid(), item.Id);
                GUI.enabled = enabled;
                GUILayout.EndHorizontal();
                GUILayout.Label(Describe(item));
                GUILayout.Label(Reason(availability) ?? (!canUse ? "Esc освобождает курсор" : string.Empty));
            }

            if (pending is { } request)
            {
                GUILayout.Label($"{request.Item.Name} · {request.Price:N0}");
                var reason = Reason(stock.Availability(request.Item.Id));
                GUILayout.Label(reason ?? string.Empty);
                GUILayout.BeginHorizontal();
                GUI.enabled = canUse && reason == null;
                if (GUILayout.Button("Подтвердить"))
                    apply = () => stock.ConfirmCraft(request.Command);
                GUI.enabled = canUse;
                if (GUILayout.Button("Отмена"))
                    apply = () => stock.CancelCraft(request.Command);
                GUI.enabled = enabled;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            apply?.Invoke();
        }

        private static string Describe(EquipmentItemDefinition item)
        {
            if (item.Weapon is FixedGun weapon)
                return $"Оружие · {weapon.HullDamage:G} по корпусу · {weapon.ShieldDamageMegajoules:G} МДж по щиту · " +
                    $"{weapon.Range:N0} м · {60_000d / weapon.IntervalMilliseconds:N0} выстр./мин";

            var module = item.Module.Value;
            string effect = module.Effect == EquipmentEffect.WeaponDamage
                ? "к урону всех орудий по корпусу и щиту"
                : "к максимальной ёмкости щита";
            return $"Модуль {module.Width}×{module.Height} · глобальный эффект +{module.BonusFraction:P0} {effect}";
        }

        private static string Reason(CraftAvailability availability) => availability switch
        {
            CraftAvailability.Available => null,
            CraftAvailability.RunEnded => "Забег завершён",
            CraftAvailability.InsufficientScrap => "Недостаточно металлолома",
            _ => "Предмет недоступен"
        };
    }
}
