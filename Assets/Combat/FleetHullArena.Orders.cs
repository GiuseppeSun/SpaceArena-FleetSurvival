using System;
using System.Collections.Generic;
using System.Globalization;
using FleetSurvival.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FleetSurvival.Combat
{
    internal sealed partial class FleetHullArena
    {
        private static readonly string[] OrderDemos = { "queue", "move", "follow", "protect", "retreat", "mixed" };
        private static readonly string[] OrderDemoLabels = { "Очередь", "Перелёт", "Сопровождение", "Защита", "Отход", "Смешанный" };
        private static readonly string[] OrderLabels = { "AttackEnemies", "AttackTarget", "MoveTo", "Follow", "Protect" };
        private readonly List<int> orderTargets = new();
        private string currentOrderDemo, orderX = "0", orderY = "0", orderZ = "0";
        private int orderKind, orderTarget;
        private Vector2 orderScroll;
        private bool showOrders;

        private void StartOrderDemo(string scenario)
        {
            if (Array.IndexOf(OrderDemos, scenario) < 0)
                scenario = "queue";
            if (scenario == "mixed")
                StartAiDemo("mixed");
            else
            {
                var fixture = scenario switch
                {
                    "move" => new P3ManeuverFixture[]
                    {
                        new(FleetHullClass.F, new(0, 0, -1800), speed: new Vector3(0, 0, 80)),
                        new(FleetHullClass.O, new(-420, 0, -300), false)
                    },
                    "follow" => new P3ManeuverFixture[]
                    {
                        new(FleetHullClass.F, new(0, 0, -1550), speed: new Vector3(0, 0, 75)),
                        new(FleetHullClass.A, Vector3.zero, false, speed: new Vector3(0, 0, 24))
                    },
                    "protect" => new P3ManeuverFixture[]
                    {
                        new(FleetHullClass.U, new(0, 0, -1100)),
                        new(FleetHullClass.A, Vector3.zero, false),
                        new(FleetHullClass.D, new(2300, 0, 3600), false, ShipSide.Enemy),
                        new(FleetHullClass.C, new(-2300, 0, 5000), false, ShipSide.Enemy)
                    },
                    _ => new P3ManeuverFixture[]
                    {
                        new(FleetHullClass.F, new(-400, 0, -1800)),
                        new(FleetHullClass.O, new(950, 0, -300), false),
                        new(FleetHullClass.C, new(-400, 0, 4000), false, ShipSide.Enemy)
                    }
                };
                ResetFleet(maneuvers: fixture);
                aiRating = new P3AiDiagnosticRating();
                var controller = weaponRun.EnableAi(aiRating);
                for (int i = 0; i < fixture.Length; i++)
                {
                    var entry = ships[i];
                    var ship = entry.Motor.Snapshot;
                    aiRating.Set(ship.Id, fixture[i].Automatic ? 400 : 1000);
                    if (fixture[i].Automatic)
                        controller.Configure(entry.Battery, SurvivalCatalog.Stock.AiProfiles.DefaultFor(entry.Hull.Class));
                    else if (ship.Kinematics.LinearVelocity != Vector3.zero)
                        entry.Motor.Command = P3ManeuverFlight.Command(new P3MotionIntent(ship.Kinematics.LinearVelocity,
                            ship.Kinematics.Orientation), ship);
                }
            }

            var ai = weaponRun.Ai;
            weaponRun.EnableManeuvers((int)diagnosticSeed);
            Select(scenario == "mixed" ? 3 : 0);
            var carrier = ships[selected].Motor.Snapshot;
            var ally = ships[1].Motor.Snapshot.Id;
            var enemy = scenario is "queue" or "retreat" ? ships[2].Motor.Snapshot.Id
                : scenario == "mixed" ? ships[5].Motor.Snapshot.Id : default;
            var destination = new Vector3(450, 180, 400);
            if (scenario == "retreat")
            {
                ai.SetForcedAttackTarget(carrier.Id, enemy);
                run.TrySetDiagnosticP3Shield(carrier.Id, 0.12f * carrier.Stats.MaxShield);
                StepGuided(10);
            }
            var first = scenario switch
            {
                "follow" => new P3OrderRequest(P3OrderKind.Follow, ally),
                "protect" or "mixed" => new P3OrderRequest(P3OrderKind.Protect, ally),
                _ => new P3OrderRequest(P3OrderKind.MoveTo, point: destination)
            };
            if (!ai.IssueOrder(carrier.Id, first, P3OrderMode.Replace))
                throw new InvalidOperationException("The selected order fixture rejected its initial task.");
            if (scenario == "queue")
            {
                ai.IssueOrder(carrier.Id, new P3OrderRequest(P3OrderKind.AttackTarget, enemy), P3OrderMode.Append);
                ai.IssueOrder(carrier.Id, new P3OrderRequest(P3OrderKind.Protect, ally), P3OrderMode.Append);
            }
            if (scenario == "mixed")
            {
                ai.IssueOrder(ships[0].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.MoveTo, point: destination), P3OrderMode.Replace);
                ai.IssueOrder(ships[1].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.AttackTarget, enemy), P3OrderMode.Replace);
                ai.IssueOrder(ships[2].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.Follow, enemy), P3OrderMode.Replace);
                ai.IssueOrder(ships[4].Motor.Snapshot.Id, new P3OrderRequest(P3OrderKind.AttackEnemies), P3OrderMode.Replace);
            }
            currentOrderDemo = scenario;
            orderKind = (int)first.Kind;
            orderTarget = 0;
            orderX = destination.x.ToString(CultureInfo.InvariantCulture);
            orderY = destination.y.ToString(CultureInfo.InvariantCulture);
            orderZ = destination.z.ToString(CultureInfo.InvariantCulture);
            showOrders = true;
            showManeuvers = showAi = showEquipment = showModules = showFire = showWeapons = showBallistics = showGuided = false;
            StepGuided(scenario switch { "move" => 75, "follow" => 150, _ => 10 });
            Overview();
            var result = ai.CaptureOrders(carrier.Id).Value;
            Debug.Log(FormattableString.Invariant(
                $"FS-P3-C3 {scenario} ready: tick={run.Movement.StepNumber}, active={result.Active.Kind}, queue={result.Queue.Count}, suppression={result.Suppression}, checks={ai.OrderMetrics.Checks}, threat={result.ProtectThreat.Value}."));
        }

        private void ResetOrderDemo()
        {
            if (currentOrderDemo != null)
                StartOrderDemo(currentOrderDemo);
            else if (weaponRun.Maneuvers != null)
                StartManeuverDemo(currentManeuverDemo);
            else if (showAi && weaponRun.Ai != null)
                StartAiDemo(currentAiDemo);
            else
                ResetFleet();
        }

        private void FrameOrders()
        {
            float radius = currentOrderDemo switch { "protect" => 6200, "queue" or "retreat" => 3800, _ => 3300 };
            var origin = ships[selected].Motor.Snapshot.Kinematics.Position;
            if (currentOrderDemo is "queue" or "retreat")
                origin.z = 1000;
            view.orthographicSize = radius;
            origin -= Vector3.right * (radius * view.aspect * 0.38f);
            view.transform.SetPositionAndRotation(origin + Vector3.up * 10000, Quaternion.LookRotation(Vector3.down, Vector3.forward));
        }

        private void DrawOrders()
        {
            var entry = previewBattle == null ? ships[selected] : PreviewSelection;
            var ship = entry?.Motor.Snapshot ?? default;
            var ai = weaponRun.Ai;
            var orders = entry == null ? null : ai.CaptureOrders(ship.Id);
            if (orders is { } visible && Event.current.type == EventType.Repaint)
            {
                ai.TryGetIntent(ship.Id, out var intent);
                DrawOrderVectors(ship, visible, intent.Target);
            }
            string start = null;
            GUILayout.BeginArea(new Rect(16, 79, Mathf.Min(630, Screen.width - 32), Screen.height - 98), GUI.skin.box);
            orderScroll = GUILayout.BeginScrollView(orderScroll);
            GUILayout.Label("Тактические приказы");
            GUILayout.BeginHorizontal();
            for (int i = 0; previewDraft == null && i < OrderDemos.Length; i++)
                if (GUILayout.Button(OrderDemoLabels[i]))
                    start = OrderDemos[i];
            GUILayout.EndHorizontal();
            if (orders is { } available)
                DrawOrderControls(ship, ai, available);
            else
            {
                GUILayout.Label(entry == null ? "Нет выбранного живого корабля" : "Этот объект не принимает приказы.");
                if (pilot == null && ship.Resources.LifeStatus == ShipLifeStatus.Alive &&
                    GUILayout.Button(entry.Battery.Piloted ? "Прекратить ручное движение" : "Ручное движение объекта"))
                {
                    entry.Battery.Piloted = !entry.Battery.Piloted;
                    entry.Motor.Command = default;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (start != null)
                StartOrderDemo(start);
        }

        private void DrawOrderControls(in ShipSnapshot ship, P3AiRun ai, in P3OrderSnapshot orders)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1 тик")) StepFromPanel(1);
            if (GUILayout.Button("50 тиков")) StepFromPanel(50);
            var state = ai.Capture(ship.Id);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && (previewBattle == null || ship.Side == ShipSide.Player);
            if (GUILayout.Button(state.ManualOverride ? "Вернуть автоматику" : "Ручное управление"))
            {
                if (pilot != null)
                    TogglePilot(previewBattle == null ? ships[selected] : PreviewSelection);
                else
                    ai.SetManualOverride(ship.Id, !state.ManualOverride);
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            orderKind = GUILayout.SelectionGrid(orderKind, OrderLabels, OrderLabels.Length);
            var kind = (P3OrderKind)orderKind;
            Vector3 point = default;
            InstanceId target = default;
            bool validPoint = true;
            if (kind == P3OrderKind.MoveTo)
            {
                GUILayout.BeginHorizontal();
                orderX = OrderCoordinate("X", orderX);
                orderY = OrderCoordinate("Y", orderY);
                orderZ = OrderCoordinate("Z", orderZ);
                GUILayout.EndHorizontal();
                validPoint = TryOrderPoint(out point);
                var reason = validPoint ? ai.ValidateOrderPoint(ship.Id, point) : P3OrderReason.InvalidPoint;
                GUILayout.Label(reason == P3OrderReason.None ? "Точка в пределах арены" : "Недопустимая точка");
            }
            else if (kind != P3OrderKind.AttackEnemies)
            {
                orderTargets.Clear();
                for (int i = 0; i < ships.Count; i++)
                {
                    var candidate = ships[i].Motor.Snapshot;
                    if (candidate.Id != ship.Id && candidate.Resources.LifeStatus == ShipLifeStatus.Alive &&
                        (kind == P3OrderKind.Follow || (candidate.Side == ship.Side) == (kind == P3OrderKind.Protect)))
                        orderTargets.Add(i);
                }
                if (orderTargets.Count > 0)
                {
                    orderTarget %= orderTargets.Count;
                    var choice = ships[orderTargets[orderTarget]];
                    orderTarget = Cycle("Цель", orderTarget, orderTargets.Count,
                        previewBattle == null ? choice.View.Identifier : AiName(choice.Motor.Snapshot.Id));
                    target = ships[orderTargets[orderTarget]].Motor.Snapshot.Id;
                }
                else
                    GUILayout.Label("Нет подходящей цели");
            }

            var request = new P3OrderRequest(kind, target, validPoint ? point : Vector3.one * float.NaN);
            GUILayout.BeginHorizontal();
            bool shift = Keyboard.current?.shiftKey.isPressed ?? false;
            if (GUILayout.Button(shift ? "Добавить (Shift)" : "Заменить") && SelectedOrderCarrierIsValid(ship.Id))
                ai.IssueOrder(ship.Id, request, shift ? P3OrderMode.Append : P3OrderMode.Replace);
            if (GUILayout.Button("Добавить") && SelectedOrderCarrierIsValid(ship.Id))
                ai.IssueOrder(ship.Id, request, P3OrderMode.Append);
            if (GUILayout.Button("Очистить очередь") && SelectedOrderCarrierIsValid(ship.Id))
                ai.CancelOrders(ship.Id);
            GUILayout.EndHorizontal();

            GUILayout.Label($"{orders.Active.Source} · {orders.Active.Kind} · {orders.Suppression} · версия {orders.Version}");
            GUILayout.Label($"Переход {orders.LastTransition} · отклонение {orders.LastRejection} · скорость {ship.Kinematics.LinearVelocity.magnitude:F1} м/с");
            bool held = false;
            foreach (var queued in orders.Queue)
            {
                string destination = queued.Kind == P3OrderKind.MoveTo ? queued.Point.ToString("F0") : AiName(queued.Target);
                GUILayout.Label($"{(queued == orders.Active ? "▶" : "　")} #{queued.Id} {queued.Kind} {destination}" +
                    (held ? " · ждёт постоянного приказа" : ""));
                held |= queued.Kind is P3OrderKind.AttackEnemies or P3OrderKind.Follow or P3OrderKind.Protect;
            }
            DrawOrderReadout(ship, orders);
        }

        private bool SelectedOrderCarrierIsValid(InstanceId id) =>
            previewBattle == null || PreviewSelection?.Motor.Snapshot.Id == id;

        private static string OrderCoordinate(string axis, string value)
        {
            GUILayout.Label(axis, GUILayout.Width(14));
            return GUILayout.TextField(value, 24);
        }

        private bool TryOrderPoint(out Vector3 point)
        {
            bool x = float.TryParse(orderX, NumberStyles.Float, CultureInfo.InvariantCulture, out float px);
            bool y = float.TryParse(orderY, NumberStyles.Float, CultureInfo.InvariantCulture, out float py);
            bool z = float.TryParse(orderZ, NumberStyles.Float, CultureInfo.InvariantCulture, out float pz);
            point = new Vector3(px, py, pz);
            return x && y && z;
        }

        private void DrawOrderReadout(in ShipSnapshot ship, in P3OrderSnapshot orders)
        {
            var active = orders.Active;
            if (active.Kind == P3OrderKind.MoveTo)
                GUILayout.Label($"До точки {Vector3.Distance(ship.Kinematics.Position, active.Point):F1} м" +
                    (orders.Constrained ? " · движение ограничено" : ""));
            if (active.Kind == P3OrderKind.Follow && run.TryGetAiContact(active.Target, out var anchor))
            {
                GUILayout.Label($"Зазор {orders.SurfaceGap:F1} / {orders.DesiredGap:F0} м" +
                    (orders.Constrained ? " · скорость или путь ограничены" : ""));
                GUILayout.Label($"Относительная скорость {(ship.Kinematics.LinearVelocity - anchor.Ship.Kinematics.LinearVelocity).magnitude:F1} м/с");
            }
            if (active.Kind == P3OrderKind.Protect)
                GUILayout.Label($"Зона {P3AiRun.ProtectRadius:F0} м · угроза {AiName(orders.ProtectThreat)} · " +
                        (orders.ProtectEngaged ? "Перехват" : "Сопровождение"));
        }

        private void DrawOrderVectors(in ShipSnapshot ship, in P3OrderSnapshot orders, InstanceId primary)
        {
            var origin = ship.Kinematics.Position;
            var active = orders.Active;
            if ((P3OrderKind)orderKind == P3OrderKind.MoveTo && TryOrderPoint(out var preview) &&
                (active.Kind != P3OrderKind.MoveTo || !active.Point.Equals(preview)) &&
                weaponRun.Ai.ValidateOrderPoint(ship.Id, preview) == P3OrderReason.None)
                DrawOrderPoint(origin, preview, new Color(0.65f, 0.65f, 1));
            if (active.Kind == P3OrderKind.MoveTo)
                DrawOrderPoint(origin, active.Point, Color.cyan);
            if (active.Kind is P3OrderKind.Follow or P3OrderKind.Protect &&
                run.TryGetAiContact(active.Target, out var anchor))
            {
                var center = anchor.Ship.Kinematics.Position;
                DrawBarrelSegment(origin, center, Color.green, 3);
                if (active.Kind == P3OrderKind.Protect)
                {
                    var previous = center + Vector3.right * P3AiRun.ProtectRadius;
                    for (int i = 1; i <= 40; i++)
                    {
                        float angle = i * (2 * Mathf.PI / 40);
                        var next = center + P3AiRun.ProtectRadius * new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                        DrawBarrelSegment(previous, next, Color.green, 1);
                        previous = next;
                    }
                }
            }
            if (run.TryGetAiContact(primary, out var enemy))
                DrawBarrelSegment(origin, enemy.Ship.Kinematics.Position, Color.red, 2);
        }

        private void DrawOrderPoint(Vector3 origin, Vector3 point, Color color)
        {
            DrawBarrelSegment(origin, point, color, 3);
            DrawBarrelSegment(point - Vector3.right * 90, point + Vector3.right * 90, color, 3);
            DrawBarrelSegment(point - Vector3.forward * 90, point + Vector3.forward * 90, color, 3);
        }
    }
}
