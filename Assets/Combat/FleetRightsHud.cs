using System;
using System.Numerics;
using FleetSurvival.Core;
using UnityEngine;
using Vector2 = UnityEngine.Vector2;

namespace FleetSurvival.Combat
{
    internal sealed class FleetRightsHud
    {
        private Vector2 scroll;

        internal void Draw(MixedRun run, Rect area, bool canInteract)
        {
            bool enabled = GUI.enabled;
            bool canUse = canInteract && enabled;
            var fleet = run.FleetRights;
            var pending = fleet.PendingPurchase;
            Action apply = null;
            string pendingName = null;

            GUILayout.BeginArea(area);
            scroll = GUILayout.BeginScrollView(scroll);
            foreach (var (id, name) in fleet.Hulls)
            {
                var command = DrawHull(fleet, fleet.ReadHull(id), name, canUse, pending.HasValue);
                apply = command ?? apply;
                if (pending?.Quote.Hull == id)
                    pendingName = name;
            }
            if (pending is { } purchase)
                apply = DrawConfirmation(fleet, purchase, pendingName, canUse) ?? apply;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.enabled = enabled;
            apply?.Invoke();
        }

        private static Action DrawHull(FleetRights fleet, HullRightsSnapshot hull, string name, bool canUse, bool pending)
        {
            var id = hull.Hull;
            var kind = hull.Unlocked ? HullPurchaseKind.AdditionalSlot : HullPurchaseKind.Unlock;
            var quote = fleet.QuotePurchase(id, kind);
            bool enabled = GUI.enabled;
            Action apply = null;

            GUILayout.BeginHorizontal();
            GUILayout.Label(hull.Unlocked ? $"{name} · открыт" : $"{name} · закрыт");
            GUI.enabled = canUse && !pending && quote.Availability == HullPurchaseAvailability.Available;
            string button = hull.Unlocked ? "Купить место" : "Разблокировать";
            if (GUILayout.Button($"{button} · {quote.Cost:N0}", GUILayout.ExpandWidth(false)))
                apply = () => fleet.RequestPurchase(Guid.NewGuid(), id, kind);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Места {hull.PurchasedSlots:N0}", GUILayout.Width(135));
            GUILayout.Label("Желаемое", GUILayout.Width(75));
            bool canChange = canUse && fleet.CanManage && hull.Unlocked;
            GUI.enabled = canChange && hull.DesiredCount > BigInteger.Zero;
            if (GUILayout.Button("−", GUILayout.Width(24)))
                apply = () => fleet.TrySetDesired(id, hull.DesiredCount - BigInteger.One);
            GUI.enabled = enabled;
            GUILayout.Label($"{hull.DesiredCount:N0}", GUILayout.ExpandWidth(false));
            GUI.enabled = canChange && hull.DesiredCount < hull.PurchasedSlots;
            if (GUILayout.Button("+", GUILayout.Width(24)))
                apply = () => fleet.TrySetDesired(id, hull.DesiredCount + BigInteger.One);
            GUI.enabled = enabled;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label($"Живых {hull.AliveCount:N0}   Строится {hull.BuildingCount:N0}   Готово {hull.ReadyCount:N0}");
            GUILayout.Label($"Потребность {hull.Deficit:N0}   Свободно {hull.FreeSlots:N0}   Не востребовано {hull.UnusedSlots:N0}");

            string reason = PurchaseReason(quote.Availability);
            if (reason == null && !canUse)
                reason = "Esc освобождает курсор";
            if (reason == null && pending)
                reason = "Ожидается подтверждение покупки";
            GUILayout.Label(reason ?? string.Empty);
            GUILayout.Space(4);
            return apply;
        }

        private static Action DrawConfirmation(FleetRights fleet, (Guid Command, HullPurchaseQuote Quote) pending,
            string name, bool canUse)
        {
            var current = fleet.QuotePurchase(pending.Quote.Hull, pending.Quote.Kind);
            bool priceMatches = pending.Quote.Cost == current.Cost;
            string action = pending.Quote.Kind == HullPurchaseKind.Unlock ? "разблокировка" : "дополнительное место";
            GUILayout.Label($"{name} · {action} · {pending.Quote.Cost:N0}");
            string reason = !priceMatches ? "Цена изменилась. Запросите покупку снова." :
                PurchaseReason(current.Availability);
            GUILayout.Label(reason ?? string.Empty);

            bool enabled = GUI.enabled;
            Action apply = null;
            GUILayout.BeginHorizontal();
            GUI.enabled = canUse && reason == null;
            if (GUILayout.Button("Подтвердить"))
                apply = () => fleet.ConfirmPurchase(pending.Command);
            GUI.enabled = canUse;
            if (GUILayout.Button("Отмена"))
                apply = () => fleet.CancelPurchase(pending.Command);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            return apply;
        }

        private static string PurchaseReason(HullPurchaseAvailability availability) => availability switch
        {
            HullPurchaseAvailability.Available => null,
            HullPurchaseAvailability.RunEnded => "Забег завершён",
            HullPurchaseAvailability.Locked => "Сначала разблокируйте корпус",
            HullPurchaseAvailability.AlreadyUnlocked => "Корпус уже открыт",
            HullPurchaseAvailability.InsufficientScrap => "Недостаточно металлолома",
            _ => "Операция недоступна"
        };
    }
}
